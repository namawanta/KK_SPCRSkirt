using System;
using System.Collections.Generic;
using SPCR;
using SPCRSkirt.Core;
using UnityEngine;
using Xpbd = SPCRSkirt.Core.SkirtXpbdSolverLogic;

namespace SPCRSkirt.JobOfflineTests
{
    public sealed class CheckResult
    {
        public string Name;
        public bool Passed;
        public string Detail;
    }

    public sealed class EquivalenceOutcome
    {
        public bool RealJobExecuted;
        public int FramesCompared;
        public int MismatchCount;
        public string FirstMismatch;
        public int ContactEventsObserved;
        public int SettleEventsObserved;
        public int PauseEventsObserved;
        public int LimitEventsObserved;
    }

    public sealed class OfflineVerificationReport
    {
        public bool DefinesValid;
        public bool ForceNet35ShimsActive;
        public CheckResult[] Checks;
    }

    public static partial class JobOfflineVerification
    {
        public const int RequiredFrames = 5193;

        private static readonly float[] R10Radii =
        {
            0.01999f,
            0.02000f,
            0.02001f,
            0.02500f,
            0.02999f,
            0.03000f,
            0.03001f
        };

        public static bool EvaluateEquivalence(EquivalenceOutcome outcome, int requiredFrames, out string reason)
        {
            if (outcome == null)
            {
                reason = "outcome is null";
                return false;
            }
            if (!outcome.RealJobExecuted)
            {
                reason = "real SPCRJointDynamicsJob was not executed";
                return false;
            }
            if (outcome.FramesCompared < requiredFrames)
            {
                reason = $"insufficient frames compared: {outcome.FramesCompared} < {requiredFrames}";
                return false;
            }
            if (outcome.MismatchCount > 0 || !string.IsNullOrEmpty(outcome.FirstMismatch))
            {
                reason = $"mismatches={outcome.MismatchCount} first={outcome.FirstMismatch}";
                return false;
            }
            reason = $"frames={outcome.FramesCompared} mismatches=0 contacts={outcome.ContactEventsObserved} settles={outcome.SettleEventsObserved} pauses={outcome.PauseEventsObserved} limits={outcome.LimitEventsObserved}";
            return true;
        }

        public static OfflineVerificationReport RunAll()
        {
            bool savedP2a = SPCRJointDynamicsJob.SkipRedundantInitialBroadphase;
            bool savedP2b = SPCRJointDynamicsJob.CompactActiveColliders;
            bool savedForceMain = SPCRJointDynamicsJob.ForceMainThread;
            int savedFrame = Time.frameCount;

            var checks = new List<CheckResult>();
            bool definesValid = false;
            bool forceNet35 = false;

#if KK && SPCRSKIRT_OFFLINE_TEST
            definesValid = true;
#endif
#if FORCE_NET35_SHIMS
            forceNet35 = true;
#endif

            try
            {
                SPCRJointDynamicsJob.ForceMainThread = true;
                Time.frameCount = 1;

                checks.Add(new CheckResult
                {
                    Name = "ad6-job-offline-defines",
                    Passed = definesValid,
                    Detail = $"KK&SPCRSKIRT_OFFLINE_TEST={definesValid} FORCE_NET35_SHIMS={forceNet35}"
                });

                checks.Add(RunOwnedNativeArrayLifecycle());
                checks.Add(RunR10RadiusBoundaries());
                checks.Add(RunFourConfig5193FrameEquivalence(out var sampleSnapA, out var sampleSnapB));
                checks.Add(RunNegativePropagationChecks(sampleSnapA, sampleSnapB));
                checks.Add(RunL1HistoryRealJobVerification());
                checks.Add(RunInitialDegenerateParentOffset());
                checks.Add(RunClothPathStretchContrast());
                checks.Add(RunStepClockAndPoseSnapRealJob());
            }
            finally
            {
                SPCRJointDynamicsJob.SkipRedundantInitialBroadphase = savedP2a;
                SPCRJointDynamicsJob.CompactActiveColliders = savedP2b;
                SPCRJointDynamicsJob.ForceMainThread = savedForceMain;
                Time.frameCount = savedFrame;
            }

            return new OfflineVerificationReport
            {
                DefinesValid = definesValid,
                ForceNet35ShimsActive = forceNet35,
                Checks = checks.ToArray()
            };
        }

        public static CheckResult RunNegativeExitCodeProbe(string mode)
        {
            var outcome = new EquivalenceOutcome();
            if (string.Equals(mode, "unexec", StringComparison.OrdinalIgnoreCase))
            {
                outcome.RealJobExecuted = false;
                outcome.FramesCompared = RequiredFrames;
            }
            else if (string.Equals(mode, "short", StringComparison.OrdinalIgnoreCase))
            {
                outcome.RealJobExecuted = true;
                outcome.FramesCompared = RequiredFrames - 1;
            }
            else if (string.Equals(mode, "diff", StringComparison.OrdinalIgnoreCase))
            {
                var root = new Transform { position = Vector3.zero, rotation = Quaternion.identity };
                var rigA = CreateSkirtRig(4, 0.015f, true, chainCount: 4, depth: 3);
                var rigB = CreateSkirtRig(4, 0.015f, true, chainCount: 4, depth: 3);
                var jobA = new SPCRJointDynamicsJob();
                var jobB = new SPCRJointDynamicsJob();
                try
                {
                    InitializeJob(jobA, root, rigA);
                    InitializeJob(jobB, root, rigB);
                    SPCRJointDynamicsJob.SkipRedundantInitialBroadphase = false;
                    SPCRJointDynamicsJob.CompactActiveColliders = false;
                    jobA.PreSimulation();
                    jobA.Simulation(root, -1f, -1f, 1f / 60f, 1, Vector3.zero, true, 0f, false, 0f, 0f, 1f, 2, 0.35f);
                    jobA.PostSimulation(0f);
                    SPCRJointDynamicsJob.SkipRedundantInitialBroadphase = true;
                    SPCRJointDynamicsJob.CompactActiveColliders = true;
                    jobB.PreSimulation();
                    jobB.Simulation(root, -1f, -1f, 1f / 60f, 1, Vector3.zero, true, 0f, false, 0f, 0f, 1f, 2, 0.35f);
                    jobB.PostSimulation(0f);
                    var snapA = default(SPCRJointDynamicsJob.FrameSnapshot);
                    var snapB = default(SPCRJointDynamicsJob.FrameSnapshot);
                    jobA.CaptureSnapshot(ref snapA);
                    jobB.CaptureSnapshot(ref snapB);
                    snapB.Points[5].Current.x += 1e-4f;
                    string diff = CompareSnapshots(0, "11", ref snapA, ref snapB);
                    outcome.RealJobExecuted = true;
                    outcome.FramesCompared = RequiredFrames;
                    outcome.MismatchCount = string.IsNullOrEmpty(diff) ? 0 : 1;
                    outcome.FirstMismatch = diff;
                }
                finally
                {
                    jobA.Uninitialize();
                    jobB.Uninitialize();
                }
            }
            else
            {
                return new CheckResult { Name = "ad6-negative-probe", Passed = false, Detail = "unknown mode: " + mode };
            }

            bool ok = EvaluateEquivalence(outcome, RequiredFrames, out string reason);
            return new CheckResult { Name = "ad6-negative-probe-" + mode, Passed = ok, Detail = reason };
        }

        // -----------------------------------------------------------------------------------------
        // E3: NativeArray<int> 0 -> 1 -> 23 -> 0, same-count replace, rollback, double dispose, re-init
        // -----------------------------------------------------------------------------------------
        private static CheckResult RunOwnedNativeArrayLifecycle()
        {
            var job = new SPCRJointDynamicsJob();
            var root = new Transform { position = Vector3.zero, rotation = Quaternion.identity };
            bool ok = true;
            string detail = string.Empty;

            try
            {
                // 0 colliders
                var rig0 = CreateSkirtRig(0, 0.01f, true);
                bool init0 = InitializeJob(job, root, rig0);
                ok &= init0 && job.IsInitialized && job.OwnedColliderCount == 0
                    && job.HasActiveCollidersCreated && job.ActiveCollidersPhysicalLength == 1;
                StepAllFourConfigsOnce(job, root, rig0);

                // 0 -> 1 collider
                var rig1 = CreateSkirtRig(1, 0.01f, true);
                bool init1 = InitializeJob(job, root, rig1);
                ok &= init1 && job.IsInitialized && job.OwnedColliderCount == 1
                    && job.HasActiveCollidersCreated && job.ActiveCollidersPhysicalLength == 2;
                StepAllFourConfigsOnce(job, root, rig1);

                // 1 -> 23 colliders
                var rig23a = CreateSkirtRig(23, 0.01f, true);
                bool init23a = InitializeJob(job, root, rig23a);
                int gen23a = job.InitializationGeneration;
                ok &= init23a && job.IsInitialized && job.OwnedColliderCount == 23
                    && job.HasActiveCollidersCreated && job.ActiveCollidersPhysicalLength == 46;
                StepAllFourConfigsOnce(job, root, rig23a);

                // Same-count replacement 23 -> 23
                var rig23b = CreateSkirtRig(23, 0.015f, true);
                bool init23b = InitializeJob(job, root, rig23b);
                int gen23b = job.InitializationGeneration;
                ok &= init23b && gen23b == gen23a + 1 && job.OwnedColliderCount == 23
                    && job.HasActiveCollidersCreated && job.ActiveCollidersPhysicalLength == 46;

                // Rollback 1: exception in BuildTable AFTER AllocatePoints allocated pending.ActiveColliders
                bool threwInvalidTable = false;
                var badTableRig = CreateSkirtRig(5, 0.01f, true);
                badTableRig.Table.NonVerticalCount = badTableRig.Table.Edges.Length + 1;
                try
                {
                    InitializeJob(job, root, badTableRig);
                }
                catch (ArgumentException)
                {
                    threwInvalidTable = true;
                }
                ok &= threwInvalidTable && job.IsInitialized && job.InitializationGeneration == gen23b
                    && job.OwnedColliderCount == 23 && job.HasActiveCollidersCreated
                    && job.ActiveCollidersPhysicalLength == 46;
                StepAllFourConfigsOnce(job, root, rig23b);

                // Rollback 2: null collider returns false AFTER AllocatePoints + BuildTable
                var nullColRig = CreateSkirtRig(4, 0.01f, true);
                nullColRig.Colliders[2] = null;
                bool initNull = InitializeJob(job, root, nullColRig);
                ok &= !initNull && job.IsInitialized && job.InitializationGeneration == gen23b
                    && job.OwnedColliderCount == 23 && job.HasActiveCollidersCreated
                    && job.ActiveCollidersPhysicalLength == 46;
                StepAllFourConfigsOnce(job, root, rig23b);

                // 23 -> 0 colliders
                var rig0b = CreateSkirtRig(0, 0.01f, true);
                bool init0b = InitializeJob(job, root, rig0b);
                ok &= init0b && job.IsInitialized && job.OwnedColliderCount == 0
                    && job.HasActiveCollidersCreated && job.ActiveCollidersPhysicalLength == 1;
                StepAllFourConfigsOnce(job, root, rig0b);

                // Double Uninitialize
                job.Uninitialize();
                bool disposed1 = !job.IsInitialized && !job.HasActiveCollidersCreated
                    && job.ActiveCollidersPhysicalLength == 0 && !job.HasPointsCreated;
                job.Uninitialize(); // idempotent second call
                bool disposed2 = !job.IsInitialized && !job.HasActiveCollidersCreated
                    && job.ActiveCollidersPhysicalLength == 0;
                ok &= disposed1 && disposed2;

                // Re-initialize after Uninitialize
                var rigReinit = CreateSkirtRig(23, 0.01f, true);
                bool reinitOk = InitializeJob(job, root, rigReinit);
                ok &= reinitOk && job.IsInitialized && job.OwnedColliderCount == 23
                    && job.HasActiveCollidersCreated && job.ActiveCollidersPhysicalLength == 46;
                StepAllFourConfigsOnce(job, root, rigReinit);

                detail = $"0->1->23->23->rollback(exc={threwInvalidTable},null={!initNull})->0->doubleDispose({disposed1},{disposed2})->reinit({reinitOk})";
            }
            finally
            {
                job.Uninitialize();
            }

            return new CheckResult
            {
                Name = "ad6-e3-nativearray-int-lifecycle",
                Passed = ok,
                Detail = detail
            };
        }

        private static void StepAllFourConfigsOnce(SPCRJointDynamicsJob job, Transform root, SkirtRig rig)
        {
            var history = new L1History(16, 1);
            for (int cfg = 0; cfg < 4; ++cfg)
            {
                SPCRJointDynamicsJob.SkipRedundantInitialBroadphase = (cfg & 2) != 0;
                SPCRJointDynamicsJob.CompactActiveColliders = (cfg & 1) != 0;
                Time.frameCount++;
                var key = history.Begin(Time.frameCount, 1, job.InitializationGeneration, 0, L1Kind.Normal);
                var l1Time = new L1Time { Input = 1f / 60f, Before = 0f, Initial = 0f };
                var input = SkirtStepClock.Accept(1f / 60f, 1f, 0.05f, false, false, 0);
                l1Time.Accept(input);
                l1Time.Process(SkirtStepClock.Plan(input, 0f, 60, 1, 2));
                job.BeginTrace(history, key, l1Time);
                job.PreSimulation();
                job.Simulation(root, -1f, -1f, 1f / 60f, 1, Vector3.zero, true, 0f, false, 0f, 0f, 1f, 2, 0.35f);
                job.PostSimulation(0f);
            }
            SPCRJointDynamicsJob.SkipRedundantInitialBroadphase = true;
            SPCRJointDynamicsJob.CompactActiveColliders = true;
            Time.frameCount++;
            var settleKey = history.Begin(Time.frameCount, 1, job.InitializationGeneration, 0, L1Kind.Settle);
            job.BeginTrace(history, settleKey, new L1Time { Input = 1f / 60f, Before = 0f, Initial = 0f, Reasons = L1Reason.Explicit });
            job.Settle(root, 1, 0f, 0.7f, 1f / 60f, true, 1.0f, 2, 0.35f);
        }

        // -----------------------------------------------------------------------------------------
        // P2-09 / P1-05 / P2-10: real Job L1History auto pass/fail
        //   call counts, iteration counts, applied counts, Missing/Rejected, first-call-only loss,
        //   generation switch, diagnostics OFF/ON, 1mm eligible-sample gate, per-config separation
        //   and active/broadphase/contact counts.
        // -----------------------------------------------------------------------------------------
        private static CheckResult RunL1HistoryRealJobVerification()
        {
            const string Name = "ad6-p209-l1-history-real-job-auto-check";

            SPCRJointDynamicsJob.SkipRedundantInitialBroadphase = false;
            SPCRJointDynamicsJob.CompactActiveColliders = false;

            var job = new SPCRJointDynamicsJob();
            var root = new Transform { position = Vector3.zero, rotation = Quaternion.identity };
            var rig = CreateSkirtRig(23, 0.015f, true, chainCount: 6, depth: 4);
            ConfigureRich23Colliders(rig);

            bool ok = true;
            string detail = string.Empty;

            try
            {
                if (!InitializeJob(job, root, rig))
                {
                    return new CheckResult { Name = Name, Passed = false, Detail = "init failed" };
                }

                var history = new L1History(256, 1);
                int generation1 = job.InitializationGeneration;

                // ---- 1. Normal 4 calls (no active colliders -> quality-eligible samples) ----
                for (int i = 0; i < 4; ++i)
                {
                    RecordNormalCall(job, root, rig, history, generation1, maskMode: 0);
                }
                int countAfterNormal = history.Count;
                var afterNormal = history.Summarize();

                // ---- 2. Settle 1 + 3 + 3 iterations on the same frame ----
                RecordSettleCall(job, root, history, generation1, steps: 1, L1Reason.Initial);
                RecordSettleCall(job, root, history, generation1, steps: 3, L1Reason.Explicit);
                RecordSettleCall(job, root, history, generation1, steps: 3, L1Reason.Explicit);
                var afterSettle = history.Summarize();

                bool callCountsOk =
                    countAfterNormal == 4 &&
                    history.Count == 7 &&
                    afterSettle.Normal == 4 &&
                    afterSettle.Settles == 3 &&
                    afterSettle.Applications == 7 &&
                    afterSettle.Executions == 4 + 1 + 3 + 3 &&
                    afterSettle.SettleExecutions == 7 &&
                    afterSettle.SettleApplications == 3 &&
                    afterSettle.SettleSteps == 7 &&
                    afterNormal.Executions == 4 &&
                    afterNormal.Settles == 0;

                // ---- 3. Missing / Rejected and contiguous sequence (catches a first-call-only loss) ----
                bool sequenceOk = history.Missing == 0 && history.Rejected == 0;
                for (int i = 0; i < history.Count; ++i)
                {
                    if (history.At(i).Key.Sequence != i + 1) sequenceOk = false;
                }

                // ---- 4. Diagnostics OFF then ON again: OFF must not touch the history ----
                int countBeforeOff = history.Count;
                long missingBeforeOff = history.Missing;
                for (int i = 0; i < 2; ++i)
                {
                    Time.frameCount++;
                    job.PreSimulation();
                    job.Simulation(root, -1f, -1f, 1f / 60f, 1, Vector3.zero, true, 0f, false, 0f, 0f, 1f, 2, 0.35f);
                    job.PostSimulation(0f);
                }
                bool offOk = history.Count == countBeforeOff && history.Missing == missingBeforeOff;
                RecordNormalCall(job, root, rig, history, generation1, maskMode: 0);
                bool onAgainOk = history.Count == countBeforeOff + 1;

                // ---- 5. Generation switch: re-initialize and keep recording into the same history ----
                job.Uninitialize();
                if (!InitializeJob(job, root, rig))
                {
                    return new CheckResult { Name = Name, Passed = false, Detail = "re-init failed" };
                }
                int generation2 = job.InitializationGeneration;
                bool generationAdvanced = generation2 == generation1 + 1;
                RecordNormalCall(job, root, rig, history, generation2, maskMode: 0);
                bool generationOk = generationAdvanced &&
                    history.Count == countBeforeOff + 2 &&
                    history.At(history.Count - 1).Key.Generation == generation2 &&
                    history.Missing == 0 && history.Rejected == 0;

                // ---- 6. P1-05: eligible samples come only from the non-contact phase ----
                var eligibleHistory = new L1History(64, 2);
                for (int i = 0; i < 4; ++i) RecordNormalCall(job, root, rig, eligibleHistory, generation2, maskMode: 0);
                var eligibleSummary = eligibleHistory.Summarize();

                var contactHistory = new L1History(64, 3);
                for (int i = 0; i < 4; ++i) RecordNormalCall(job, root, rig, contactHistory, generation2, maskMode: 3);
                var contactSummary = contactHistory.Summarize();

                // Contact samples stay execution-valid but are excluded from the 1mm quality gate.
                bool qualityGateOk =
                    eligibleSummary.QualityEligible > 0 &&
                    eligibleSummary.QualityFailed <= eligibleSummary.QualityEligible &&
                    contactSummary.Valid > 0 &&
                    contactSummary.QualityEligible == 0 &&
                    eligibleSummary.QualityEligible <= eligibleSummary.Valid;

                // ---- 7. P2-10: per-config separated sessions and recorded collider counts ----
                var denseHistory = new L1History(64, 4);
                RecordNormalCall(job, root, rig, denseHistory, generation2, maskMode: 3);
                var denseSummary = denseHistory.Summarize();

                var emptyHistory = new L1History(64, 5);
                RecordNormalCall(job, root, rig, emptyHistory, generation2, maskMode: 0);
                var emptySummary = emptyHistory.Summarize();

                bool configSeparationOk =
                    denseHistory.Session != emptyHistory.Session &&
                    denseSummary.Normal == 1 && emptySummary.Normal == 1 &&
                    denseSummary.ActiveColliders == 23 &&
                    emptySummary.ActiveColliders == 0 &&
                    denseSummary.BroadphasePassed > 0 &&
                    denseSummary.BroadphasePassed <= denseSummary.ActiveColliders &&
                    emptySummary.BroadphasePassed == 0 &&
                    (denseSummary.PointContacts + denseSummary.EdgeContacts + denseSummary.FaceContacts) > 0 &&
                    (emptySummary.PointContacts + emptySummary.EdgeContacts + emptySummary.FaceContacts) == 0;

                // ---- 8. The dump must expose the new gate and count lines ----
                var sb = new System.Text.StringBuilder();
                job.AppendTrace(sb, denseHistory);
                string dump = sb.ToString();
                bool dumpOk =
                    dump.Contains("quality(1mm) gate=") &&
                    dump.Contains("final-solution difference") &&
                    dump.Contains("colliders active=");

                ok = callCountsOk && sequenceOk && offOk && onAgainOk && generationOk &&
                     qualityGateOk && configSeparationOk && dumpOk;

                detail = $"calls={history.Count}/7 normal={afterSettle.Normal} settle={afterSettle.Settles} " +
                         $"executions={afterSettle.Executions} applied={afterSettle.Applications} " +
                         $"settleExec={afterSettle.SettleExecutions} settleApplied={afterSettle.SettleApplications} " +
                         $"missing={history.Missing} rejected={history.Rejected} seq={sequenceOk} " +
                         $"off={offOk} on={onAgainOk} gen={generation1}->{generation2} " +
                         $"quality(eligible={eligibleSummary.QualityEligible} failed={eligibleSummary.QualityFailed} " +
                         $"contactValid={contactSummary.Valid} contactEligible={contactSummary.QualityEligible}) " +
                         $"config(active={denseSummary.ActiveColliders}/{emptySummary.ActiveColliders} " +
                         $"bp={denseSummary.BroadphasePassed}/{emptySummary.BroadphasePassed} " +
                         $"contacts={denseSummary.PointContacts + denseSummary.EdgeContacts + denseSummary.FaceContacts}/" +
                         $"{emptySummary.PointContacts + emptySummary.EdgeContacts + emptySummary.FaceContacts}) " +
                         $"dump={dumpOk}";
            }
            finally
            {
                job.Uninitialize();
            }

            return new CheckResult { Name = Name, Passed = ok, Detail = detail };
        }

        private static void RecordNormalCall(
            SPCRJointDynamicsJob job, Transform root, SkirtRig rig, L1History history,
            int generation, int maskMode)
        {
            Time.frameCount++;
            ApplyFrameScenario(job, root, rig, 0, 0f, Vector3.zero, Quaternion.identity, maskMode);
            var key = history.Begin(Time.frameCount, 1, generation, 0, L1Kind.Normal);
            var time = new L1Time { Input = 1f / 60f, Before = 0f, Initial = 0f };
            var input = SkirtStepClock.Accept(1f / 60f, 1f, 0.05f, false, false, 0);
            time.Accept(input);
            time.Process(SkirtStepClock.Plan(input, 0f, 60, 1, 2));
            job.BeginTrace(history, key, time);
            job.PreSimulation();
            job.Simulation(root, -1f, -1f, 1f / 60f, 1, Vector3.zero, true, 0f, false, 0f, 0f, 1f, 2, 0.35f);
            job.PostSimulation(0f);
        }

        private static void RecordSettleCall(
            SPCRJointDynamicsJob job, Transform root, L1History history,
            int generation, int steps, L1Reason reason)
        {
            var key = history.Begin(Time.frameCount, 1, generation, 0, L1Kind.Settle);
            job.BeginTrace(history, key, new L1Time { Input = 1f / 60f, Before = 0f, Initial = 0f, Reasons = reason });
            job.Settle(root, steps, 0f, 0.7f, 1f / 60f, true, 1.0f, 2, 0.35f);
        }

        // -----------------------------------------------------------------------------------------
        // R10: 7 point radii (0.01999..0.03001 m, max radius placed at tail) across 00/10/01/11
        // -----------------------------------------------------------------------------------------
        private static CheckResult RunR10RadiusBoundaries()
        {
            bool allOk = true;
            int casesChecked = 0;
            string firstError = string.Empty;

            for (int ri = 0; ri < R10Radii.Length; ++ri)
            {
                float r = R10Radii[ri];
                float expectedColMargin = Mathf.Max(0.03f, r + 0.01f);
                float expectedSkirtPad = Mathf.Max(0.08f, r + 0.05f);
                bool expectProbeActive = r > 0.030005f; // probe sits at maxSkirtX + 0.080005f

                var snaps = new SPCRJointDynamicsJob.FrameSnapshot[4];
                for (int cfg = 0; cfg < 4; ++cfg)
                {
                    bool p2a = (cfg & 2) != 0;
                    bool p2b = (cfg & 1) != 0;
                    SPCRJointDynamicsJob.SkipRedundantInitialBroadphase = p2a;
                    SPCRJointDynamicsJob.CompactActiveColliders = p2b;

                    var root = new Transform { position = Vector3.zero, rotation = Quaternion.identity };
                    // Put max point radius r at the TAIL point (last index) while all other points have 0.005f!
                    var rig = CreateR10TestRig(r, expectedColMargin);
                    var job = new SPCRJointDynamicsJob();
                    try
                    {
                        if (!InitializeJob(job, root, rig))
                        {
                            allOk = false;
                            firstError = $"init failed r={r:F5} cfg={cfg}";
                            break;
                        }
                        Time.frameCount = 100 + ri * 10 + cfg;
                        job.PreSimulation();
                        job.Simulation(root, -1f, -1f, 1f / 60f, 1, Vector3.zero, true, 0f, false, 0f, 0f, 1f, 2, 0.35f);
                        job.PostSimulation(0f);
                        job.CaptureSnapshot(ref snaps[cfg]);
                    }
                    finally
                    {
                        job.Uninitialize();
                    }
                }

                // 1. Verify analytical boundaries on baseline 00:
                // Collider 0: tapered capsule (Radius=0.10, TailScale=1.25, Height=0.20, centered at (0, -0.2, 0))
                var c0 = snaps[0].Colliders[0];
                float expectedHalfX0 = 0.10f * 1.25f + expectedColMargin;
                float actualHalfX0 = (c0.WorldBoundsMax.x - c0.WorldBoundsMin.x) * 0.5f;
                if (Mathf.Abs(actualHalfX0 - expectedHalfX0) > 1e-5f)
                {
                    allOk = false;
                    if (string.IsNullOrEmpty(firstError))
                        firstError = $"r={r:F5} capsuleHalfX={actualHalfX0:F6} expected={expectedHalfX0:F6}";
                }

                // Collider 1: sphere probe positioned at maxSkirtX + colHalfWidth + 0.080005f
                var c1 = snaps[0].Colliders[1];
                bool probeActive = c1.ActiveBroadphase != 0;
                if (probeActive != expectProbeActive)
                {
                    allOk = false;
                    if (string.IsNullOrEmpty(firstError))
                        firstError = $"r={r:F5} probeActive={probeActive} expected={expectProbeActive} skirtPad={expectedSkirtPad:F5}";
                }

                // 2. Verify exact bit-for-bit equality across 00/10/01/11 for WorldBoundsMin/Max and ActiveBroadphase
                for (int cfg = 1; cfg < 4; ++cfg)
                {
                    string diff = CompareSnapshots(ri, ConfigCode(cfg), ref snaps[0], ref snaps[cfg]);
                    if (!string.IsNullOrEmpty(diff))
                    {
                        allOk = false;
                        if (string.IsNullOrEmpty(firstError)) firstError = $"r={r:F5} {diff}";
                    }
                }

                casesChecked++;
            }

            return new CheckResult
            {
                Name = "ad6-r10-radius-7pt-4config-aabb-broadphase",
                Passed = allOk && casesChecked == 7,
                Detail = allOk
                    ? $"checked={casesChecked}/7 radii(0.01999..0.03001m, tail-max) exact match across 00/10/01/11"
                    : $"FAILED: {firstError}"
            };
        }

        private static SkirtRig CreateR10TestRig(float tailPointRadius, float expectedColMargin)
        {
            // 4 chains x 3 depth = 12 points; keep roots at radius 0.10m, tail point (index 11) gets tailPointRadius.
            var rig = CreateSkirtRig(3, 0.005f, true, chainCount: 4, depth: 3);
            // Fix all points except child index 5 (d=1, c=1, parent=1 at x=0) so skirt bounds stay tightly bounded around known X <= 0.10f.
            for (int i = 0; i < rig.Points.Length; ++i)
            {
                rig.Points[i].Weight = (i == 5) ? 0.5f : 0.0f;
                rig.Points[i].Gravity = Vector3.zero;
                rig.Points[i].PointRadius = (i == rig.Points.Length - 1) ? tailPointRadius : 0.005f;
                // Keep all points inside X <= 0.10f
                var pos = rig.PointTransforms[i].position;
                if (pos.x > 0.10f) pos.x = 0.10f;
                rig.PointTransforms[i].position = pos;
                rig.Points[i].Position = pos;
            }
            // Keep movable child point 5 at x = 0 so relaxation never moves it past maxSkirtX = 0.10f
            rig.PointTransforms[5].position = new Vector3(0.0f, -0.16f, 0.14f);
            rig.Points[5].Position = rig.PointTransforms[5].position;

            float maxSkirtX = float.NegativeInfinity;
            for (int i = 0; i < rig.PointTransforms.Length; ++i)
            {
                if (rig.PointTransforms[i].position.x > maxSkirtX) maxSkirtX = rig.PointTransforms[i].position.x;
            }

            // Collider 0: tapered vertical capsule overlapping skirt
            rig.Colliders[0].RadiusRaw = 0.10f;
            rig.Colliders[0].RadiusTailScaleRaw = 1.25f;
            rig.Colliders[0].HeightRaw = 0.20f;
            rig.Colliders[0].transform.position = new Vector3(0f, -0.20f, 0f);
            rig.Colliders[0].transform.rotation = Quaternion.identity;
            rig.Colliders[0].isActiveAndEnabled = true;

            // Collider 1: broadphase boundary probe (sphere r=0.05 -> maxR = 0.05 + expectedColMargin)
            // Place at maxSkirtX + (0.05 + expectedColMargin) + 0.080005f so WorldBoundsMin.x = maxSkirtX + 0.080005f
            float probeColRadius = 0.05f;
            float probeX = maxSkirtX + probeColRadius + expectedColMargin + 0.080005f;
            rig.Colliders[1].RadiusRaw = probeColRadius;
            rig.Colliders[1].RadiusTailScaleRaw = 1.0f;
            rig.Colliders[1].HeightRaw = 0.0f;
            rig.Colliders[1].transform.position = new Vector3(probeX, -0.10f, 0f);
            rig.Colliders[1].transform.rotation = Quaternion.identity;
            rig.Colliders[1].isActiveAndEnabled = true;

            // Collider 2: disabled collider (must still match WorldBoundsMin/Max and ActiveBroadphase=0 across 00/10/01/11)
            rig.Colliders[2].RadiusRaw = 0.08f;
            rig.Colliders[2].RadiusTailScaleRaw = 1.1f;
            rig.Colliders[2].HeightRaw = 0.12f;
            rig.Colliders[2].transform.position = new Vector3(-0.05f, -0.15f, 0.05f);
            rig.Colliders[2].transform.rotation = Quaternion.identity;
            rig.Colliders[2].isActiveAndEnabled = false;

            return rig;
        }

        // -----------------------------------------------------------------------------------------
        // 4-config 00/10/01/11 5,193-frame full physical equivalence on real SPCRJointDynamicsJob
        // -----------------------------------------------------------------------------------------
        private static CheckResult RunFourConfig5193FrameEquivalence(
            out SPCRJointDynamicsJob.FrameSnapshot sampleSnap00,
            out SPCRJointDynamicsJob.FrameSnapshot sampleSnap11)
        {
            sampleSnap00 = default(SPCRJointDynamicsJob.FrameSnapshot);
            sampleSnap11 = default(SPCRJointDynamicsJob.FrameSnapshot);

            var outcome = new EquivalenceOutcome();
            var jobs = new SPCRJointDynamicsJob[4];
            var roots = new Transform[4];
            var rigs = new SkirtRig[4];
            var snaps = new SPCRJointDynamicsJob.FrameSnapshot[4];

            try
            {
                // Phase A: frames 0..4592 (4,593 frames) with edge collision ON
                // Phase B: frames 4593..5192 (600 frames) re-initialized with edge collision OFF (and surface OFF/ON)
                SetupFourIdenticalRigs(jobs, roots, rigs, edgeCollisionOn: true);

                for (int frame = 0; frame < RequiredFrames; ++frame)
                {
                    if (frame == 4593)
                    {
                        // Re-initialize all 4 rigs identically with edge collision OFF
                        for (int cfg = 0; cfg < 4; ++cfg) jobs[cfg].Uninitialize();
                        SetupFourIdenticalRigs(jobs, roots, rigs, edgeCollisionOn: false);
                    }

                    Time.frameCount = 1000 + frame;

                    // Determine frame scenario parameters deterministically
                    bool isPauseFrame = (frame >= 1800 && frame < 1825) || (frame >= 3600 && frame < 3615);
                    bool isSettle1Frame = (frame == 900 || frame == 2700 || frame == 4700);
                    bool isSettle3Frame = (frame == 1500 || frame == 3300);
                    bool enableSurface = !((frame >= 2200 && frame < 2450) || (frame >= 4900 && frame < 5193));
                    int subSteps = 1 + (frame % 4); // 1, 2, 3, 4 substeps
                    int relax = (frame % 3 == 0) ? 3 : 2;
                    float dt = isPauseFrame ? 0f : (frame % 5 == 0 ? 1f / 30f : 1f / 60f);

                    // Active collider mask pattern covering 0 / 1 / 9 / 23 / sparse<->dense / inverse mask / move-while-disabled
                    int maskMode = ComputeMaskMode(frame);

                    // Compute deterministic root + collider poses + grab pins
                    float t = frame * 0.047f;
                    Vector3 rootPos = new Vector3(
                        Mathf.Sin(t * 0.7f) * 0.25f,
                        Mathf.Cos(t * 0.5f) * 0.05f,
                        Mathf.Cos(t * 0.9f) * 0.20f);
                    Quaternion rootRot = Quaternion.AngleAxis(Mathf.Sin(t * 0.4f) * 35f, Vector3.up);

                    for (int cfg = 0; cfg < 4; ++cfg)
                    {
                        SPCRJointDynamicsJob.SkipRedundantInitialBroadphase = (cfg & 2) != 0;
                        SPCRJointDynamicsJob.CompactActiveColliders = (cfg & 1) != 0;

                        ApplyFrameScenario(jobs[cfg], roots[cfg], rigs[cfg], frame, t, rootPos, rootRot, maskMode);

                        if (isSettle1Frame || isSettle3Frame)
                        {
                            int sSteps = isSettle3Frame ? 3 : 1;
                            jobs[cfg].Settle(roots[cfg], sSteps, 8f, 0.72f, 1f / 60f, enableSurface, 1.0f, relax, 0.35f);
                        }
                        else
                        {
                            jobs[cfg].PreSimulation();
                            jobs[cfg].Simulation(
                                roots[cfg],
                                RootSlideLimit: 0.4f,
                                RootRotateLimit: 40f,
                                StepTime: dt,
                                SubSteps: subSteps,
                                WindForce: new Vector3(Mathf.Sin(t) * 0.4f, 0f, Mathf.Cos(t * 1.3f) * 0.3f),
                                EnableSurfaceCollision: enableSurface,
                                BlendRatio: 0f,
                                IsFakeWave: (frame % 17 == 0),
                                FakeWaveSpeed: 2.0f,
                                FakeWavePower: 0.01f,
                                CollisionScale: 1.0f,
                                Relaxation: relax,
                                RingAntiTwist: 0.35f);
                            jobs[cfg].PostSimulation(0f);
                        }

                        jobs[cfg].CaptureSnapshot(ref snaps[cfg]);
                    }

                    outcome.RealJobExecuted = true;
                    outcome.FramesCompared++;
                    if (isSettle1Frame || isSettle3Frame) outcome.SettleEventsObserved++;
                    if (isPauseFrame) outcome.PauseEventsObserved++;
                    if (snaps[0].Residual.Contact > 0f || snaps[0].Pins[0].NormalCollider > 0 || snaps[0].Pins[1].NormalCollider > 0)
                        outcome.ContactEventsObserved++;
                    if (snaps[0].Residual.Limit > 0f)
                        outcome.LimitEventsObserved++;

                    for (int cfg = 1; cfg < 4; ++cfg)
                    {
                        string diff = CompareSnapshots(frame, ConfigCode(cfg), ref snaps[0], ref snaps[cfg]);
                        if (!string.IsNullOrEmpty(diff))
                        {
                            outcome.MismatchCount++;
                            if (string.IsNullOrEmpty(outcome.FirstMismatch))
                            {
                                outcome.FirstMismatch = diff;
                            }
                        }
                    }

                    if (frame == 600)
                    {
                        sampleSnap00 = CloneSnapshot(ref snaps[0]);
                        sampleSnap11 = CloneSnapshot(ref snaps[3]);
                    }
                }
            }
            finally
            {
                for (int cfg = 0; cfg < 4; ++cfg)
                {
                    if (jobs[cfg] != null) jobs[cfg].Uninitialize();
                }
            }

            bool passed = EvaluateEquivalence(outcome, RequiredFrames, out string evalDetail);
            // Also verify meaningful physical interaction occurred during the 5,193 frames (non-vacuous).
            bool nonVacuous = outcome.ContactEventsObserved > 100
                && outcome.SettleEventsObserved >= 5
                && outcome.PauseEventsObserved >= 30;
            passed &= nonVacuous;

            return new CheckResult
            {
                Name = "ad6-4config-5193f-real-job-equivalence",
                Passed = passed,
                Detail = evalDetail + $" nonVacuous={nonVacuous}"
            };
        }

        private static int ComputeMaskMode(int frame)
        {
            // Cover: 0 active, 1 active, 9 active (sparse), 23 active (full dense),
            // sparse<->dense transitions, inverse mask, move-while-disabled->re-enable.
            if (frame < 120) return 0;           // 0 active
            if (frame < 240) return 1;           // 1 active
            if (frame < 500) return 9;           // 9 active (sparse with hands + inverse)
            if (frame < 950) return 23;          // 23 active (all dense)
            if (frame < 1100) return 9;          // dense -> sparse
            if (frame < 1200) return 0;          // sparse -> 0
            if (frame < 1300) return 23;         // 0 -> 23
            if (frame < 1450) return 100;        // inverted mask (complement of sparse 9 = 14 active)
            if (frame >= 2000 && frame < 2015) return 200; // disable colliders 0..10 while moving them!
            if (frame >= 2015 && frame < 2100) return 23;  // re-enable after moving while disabled!
            int cycle = (frame / 150) % 5;
            switch (cycle)
            {
                case 0: return 9;
                case 1: return 23;
                case 2: return 100; // inverted mask
                case 3: return 1;
                default: return 0;
            }
        }

        private static void SetupFourIdenticalRigs(
            SPCRJointDynamicsJob[] jobs,
            Transform[] roots,
            SkirtRig[] rigs,
            bool edgeCollisionOn)
        {
            for (int cfg = 0; cfg < 4; ++cfg)
            {
                jobs[cfg] = new SPCRJointDynamicsJob();
                roots[cfg] = new Transform { position = Vector3.zero, rotation = Quaternion.identity };
                rigs[cfg] = CreateSkirtRig(23, 0.015f, edgeCollisionOn, chainCount: 8, depth: 4);
                ConfigureRich23Colliders(rigs[cfg]);
                if (!InitializeJob(jobs[cfg], roots[cfg], rigs[cfg]))
                {
                    throw new InvalidOperationException($"Failed to initialize rig for config {cfg}");
                }
            }
        }

        private static void ConfigureRich23Colliders(SkirtRig rig)
        {
            // 23 colliders mixing: body capsules, spheres, tapered forearms/thighs,
            // SelfLeftHand (idx 5), SelfRightHand (idx 14), inverse sphere (idx 18), inverse capsule (idx 21),
            // out-of-broadphase final contact candidate (idx 22), ForceType Off/Push/Pull.
            for (int i = 0; i < 23; ++i)
            {
                var c = rig.Colliders[i];
                c.isActiveAndEnabled = true;
                c._IsInverseCollider = (i == 18 || i == 21);
                c._MonitorPoseSnap = (i < 4);
                c.FrictionRaw = 0.2f + (i % 5) * 0.15f;
                c.RadiusRaw = 0.045f + (i % 6) * 0.012f;
                c.RadiusTailScaleRaw = (i % 3 == 0) ? 1.0f : (i % 3 == 1 ? 0.72f : 1.32f);
                c.HeightRaw = (i % 4 == 0) ? 0.0f : (0.14f + (i % 4) * 0.05f);
                c._SurfaceColliderForce = (i % 3 == 0)
                    ? SPCRJointDynamicsCollider.ColliderForce.Off
                    : (i % 3 == 1 ? SPCRJointDynamicsCollider.ColliderForce.Push : SPCRJointDynamicsCollider.ColliderForce.Pull);

                if (c._IsInverseCollider)
                {
                    c.RadiusRaw = 0.65f; // bounding volume around skirt
                    c.HeightRaw = (i == 21) ? 0.30f : 0.0f;
                    c.RadiusTailScaleRaw = 1.0f;
                }
            }
        }

        private static void ApplyFrameScenario(
            SPCRJointDynamicsJob job,
            Transform root,
            SkirtRig rig,
            int frame,
            float t,
            Vector3 rootPos,
            Quaternion rootRot,
            int maskMode)
        {
            root.position = rootPos;
            root.rotation = rootRot;

            // Update root/fixed bone transforms to follow root motion
            for (int i = 0; i < rig.Points.Length; ++i)
            {
                if (rig.Points[i].Weight <= 0f)
                {
                    rig.PointTransforms[i].position = rootPos + rootRot * rig.InitialPositions[i];
                }
            }

            // Update all 23 collider transforms & enabled/selfHand flags
            for (int i = 0; i < 23; ++i)
            {
                var col = rig.Colliders[i];
                float angle = i * 0.6283f + t * (0.4f + (i % 5) * 0.15f);
                float ringR;
                float yOff;
                if (i == 18 || i == 21)
                {
                    // Inverse colliders centered near skirt
                    ringR = 0.05f;
                    yOff = -0.22f;
                }
                else if (i == 5 || i == 14)
                {
                    // Left & Right self-hands oscillating directly through skirt and near grab pins
                    ringR = 0.16f + 0.05f * Mathf.Sin(t * 1.9f + i);
                    yOff = -0.25f + 0.08f * Mathf.Cos(t * 1.5f);
                }
                else if (i == 22)
                {
                    // Out-of-broadphase final contact probe oscillating across broadphase edge
                    ringR = 0.34f + 0.16f * Mathf.Sin(t * 2.3f);
                    yOff = -0.35f;
                }
                else
                {
                    ringR = 0.11f + (i % 7) * 0.025f + 0.04f * Mathf.Sin(t + i * 0.7f);
                    yOff = -0.12f - (i % 5) * 0.08f;
                }

                Vector3 localPos = new Vector3(Mathf.Cos(angle) * ringR, yOff, Mathf.Sin(angle) * ringR);
                col.transform.position = rootPos + rootRot * localPos;
                col.transform.rotation = rootRot * Quaternion.AngleAxis(Mathf.Sin(t * 1.1f + i) * 40f, new Vector3(1f, 0.3f, 0.2f));

                bool enabled = IsColliderEnabledInMask(i, maskMode);
                int selfHand = (i == 5) ? SPCRJointDynamicsJob.SelfLeftHand
                    : (i == 14 ? SPCRJointDynamicsJob.SelfRightHand : 0);

                // Even when disabled, col.transform was updated above so JobUpdateColliderTransform
                // maintains Transform history during disabled frames!
                col.isActiveAndEnabled = true;
                job.UpdateColliderParams(
                    i,
                    col.RadiusRaw,
                    col.HeightRaw,
                    col.FrictionRaw,
                    col._IsInverseCollider,
                    col._SurfaceColliderForce,
                    enabled,
                    col.RadiusTailScaleRaw,
                    selfHand);
            }

            // Configure Grab Pins (including self-hand exclusion on edges & surfaces + ResolvePins(true) order!)
            var pins = new SPCRJointDynamicsJob.GrabPinR[SPCRJointDynamicsJob.MaxGrabPins];
            bool pinsActive = (frame % 40) < 30;
            if (pinsActive)
            {
                // Pin 0: full weight on a mid-depth point of chain 1, with SelfLeftHand
                int pt0 = rig.Points.Length > 10 ? 10 : 1;
                Vector3 target0 = rootPos + rootRot * (rig.InitialPositions[pt0] + new Vector3(0.06f * Mathf.Sin(t * 1.7f), 0.07f, 0.06f * Mathf.Cos(t * 1.3f)));
                pins[0] = new SPCRJointDynamicsJob.GrabPinR
                {
                    Active = 1,
                    PointIndex = pt0,
                    TargetPosition = target0,
                    Weight = 1.0f,
                    ReleaseHardnessScale = 1.0f,
                    SelfHand = SPCRJointDynamicsJob.SelfLeftHand,
                    TargetId = 101
                };

                // Pin 1: partial weight on a bottom-depth point of chain 4, with SelfRightHand
                int pt1 = rig.Points.Length > 19 ? 19 : 2;
                Vector3 target1 = rootPos + rootRot * (rig.InitialPositions[pt1] + new Vector3(-0.05f * Mathf.Cos(t * 1.4f), 0.05f, 0.05f * Mathf.Sin(t * 1.6f)));
                pins[1] = new SPCRJointDynamicsJob.GrabPinR
                {
                    Active = 1,
                    PointIndex = pt1,
                    TargetPosition = target1,
                    Weight = 0.65f,
                    ReleaseHardnessScale = 0.8f,
                    SelfHand = SPCRJointDynamicsJob.SelfRightHand,
                    TargetId = 102
                };
            }
            job.SetGrabPins(pins);
        }

        private static bool IsColliderEnabledInMask(int index, int maskMode)
        {
            switch (maskMode)
            {
                case 0: return false;
                case 1: return index == 5; // single active (Left Hand)
                case 9:
                    // 9 sparse active: body(0,1,2), hands(5,14), forearm(7,11), inverse(18), out-of-bp(22)
                    return index == 0 || index == 1 || index == 2 || index == 5 || index == 7
                        || index == 11 || index == 14 || index == 18 || index == 22;
                case 23: return true;
                case 100:
                    // Inverted mask (complement of sparse 9 => 14 active, includes inverse capsule 21!)
                    return !IsColliderEnabledInMask(index, 9);
                case 200:
                    // Disable 0..10 while moving them, keep 11..22 enabled
                    return index >= 11;
                default: return true;
            }
        }

        // -----------------------------------------------------------------------------------------
        // R11: Negative-case propagation verification (unexecuted / short frames / real diff injection)
        // -----------------------------------------------------------------------------------------
        private static CheckResult RunNegativePropagationChecks(
            SPCRJointDynamicsJob.FrameSnapshot snapA,
            SPCRJointDynamicsJob.FrameSnapshot snapB)
        {
            // 1. Unexecuted real job
            var unexec = new EquivalenceOutcome
            {
                RealJobExecuted = false,
                FramesCompared = RequiredFrames,
                MismatchCount = 0
            };
            bool neg1Caught = !EvaluateEquivalence(unexec, RequiredFrames, out string r1);

            // 2. Insufficient frame count (5192 < 5193)
            var shortRun = new EquivalenceOutcome
            {
                RealJobExecuted = true,
                FramesCompared = RequiredFrames - 1,
                MismatchCount = 0
            };
            bool neg2Caught = !EvaluateEquivalence(shortRun, RequiredFrames, out string r2);

            // 3a. Diff injection on point Position_Current
            var modPoint = CloneSnapshot(ref snapB);
            modPoint.Points[5].Current.x += 1e-5f;
            string diffPoint = CompareSnapshots(600, "11", ref snapA, ref modPoint);
            var outcomePoint = new EquivalenceOutcome
            {
                RealJobExecuted = true,
                FramesCompared = RequiredFrames,
                MismatchCount = string.IsNullOrEmpty(diffPoint) ? 0 : 1,
                FirstMismatch = diffPoint
            };
            bool neg3aCaught = !EvaluateEquivalence(outcomePoint, RequiredFrames, out string r3a);

            // 3b. Diff injection on collider WorldBoundsMax
            var modBounds = CloneSnapshot(ref snapB);
            modBounds.Colliders[3].WorldBoundsMax.y += 1e-5f;
            string diffBounds = CompareSnapshots(600, "10", ref snapA, ref modBounds);
            var outcomeBounds = new EquivalenceOutcome
            {
                RealJobExecuted = true,
                FramesCompared = RequiredFrames,
                MismatchCount = string.IsNullOrEmpty(diffBounds) ? 0 : 1,
                FirstMismatch = diffBounds
            };
            bool neg3bCaught = !EvaluateEquivalence(outcomeBounds, RequiredFrames, out string r3b);

            // 3c. Diff injection on post-recovery ActiveBroadphase
            var modBp = CloneSnapshot(ref snapB);
            modBp.Colliders[3].ActiveBroadphase = modBp.Colliders[3].ActiveBroadphase == 0 ? 1 : 0;
            string diffBp = CompareSnapshots(600, "01", ref snapA, ref modBp);
            var outcomeBp = new EquivalenceOutcome
            {
                RealJobExecuted = true,
                FramesCompared = RequiredFrames,
                MismatchCount = string.IsNullOrEmpty(diffBp) ? 0 : 1,
                FirstMismatch = diffBp
            };
            bool neg3cCaught = !EvaluateEquivalence(outcomeBp, RequiredFrames, out string r3c);

            bool ok = neg1Caught && neg2Caught && neg3aCaught && neg3bCaught && neg3cCaught;
            return new CheckResult
            {
                Name = "ad6-r11-negative-propagation-checks",
                Passed = ok,
                Detail = $"unexec={neg1Caught}({r1}) short={neg2Caught}({r2}) diffPt={neg3aCaught} diffBounds={neg3bCaught} diffBp={neg3cCaught}"
            };
        }

        // -----------------------------------------------------------------------------------------
        // Snapshot exact comparison & helpers
        // -----------------------------------------------------------------------------------------
        private static string ConfigCode(int cfg)
        {
            return ((cfg & 2) != 0 ? "1" : "0") + ((cfg & 1) != 0 ? "1" : "0");
        }

        private static bool ExactFloat(float a, float b)
        {
            return !float.IsNaN(a) && !float.IsNaN(b) && a == b;
        }

        private static bool ExactVec(Vector3 a, Vector3 b)
        {
            return ExactFloat(a.x, b.x) && ExactFloat(a.y, b.y) && ExactFloat(a.z, b.z);
        }

        private static string CompareSnapshots(
            int frame,
            string cfgCode,
            ref SPCRJointDynamicsJob.FrameSnapshot baseline,
            ref SPCRJointDynamicsJob.FrameSnapshot candidate)
        {
            if (baseline.Points.Length != candidate.Points.Length)
                return $"f={frame} cfg={cfgCode} pointCount {baseline.Points.Length}!={candidate.Points.Length}";
            for (int i = 0; i < baseline.Points.Length; ++i)
            {
                var a = baseline.Points[i];
                var b = candidate.Points[i];
                if (!ExactVec(a.Current, b.Current))
                    return $"f={frame} cfg={cfgCode} pt[{i}].Current {a.Current}!={b.Current}";
                if (!ExactVec(a.Previous, b.Previous))
                    return $"f={frame} cfg={cfgCode} pt[{i}].Previous {a.Previous}!={b.Previous}";
                if (!ExactVec(a.Output, b.Output))
                    return $"f={frame} cfg={cfgCode} pt[{i}].Output {a.Output}!={b.Output}";
                if (!ExactVec(a.TransformPos, b.TransformPos))
                    return $"f={frame} cfg={cfgCode} pt[{i}].TransformPos {a.TransformPos}!={b.TransformPos}";
                if (!ExactFloat(a.Friction, b.Friction))
                    return $"f={frame} cfg={cfgCode} pt[{i}].Friction {a.Friction}!={b.Friction}";
            }

            if (baseline.Colliders.Length != candidate.Colliders.Length)
                return $"f={frame} cfg={cfgCode} colliderCount {baseline.Colliders.Length}!={candidate.Colliders.Length}";
            for (int i = 0; i < baseline.Colliders.Length; ++i)
            {
                var a = baseline.Colliders[i];
                var b = candidate.Colliders[i];
                if (!ExactVec(a.WorldBoundsMin, b.WorldBoundsMin))
                    return $"f={frame} cfg={cfgCode} col[{i}].WorldBoundsMin {a.WorldBoundsMin}!={b.WorldBoundsMin}";
                if (!ExactVec(a.WorldBoundsMax, b.WorldBoundsMax))
                    return $"f={frame} cfg={cfgCode} col[{i}].WorldBoundsMax {a.WorldBoundsMax}!={b.WorldBoundsMax}";
                if (a.ActiveBroadphase != b.ActiveBroadphase)
                    return $"f={frame} cfg={cfgCode} col[{i}].ActiveBroadphase {a.ActiveBroadphase}!={b.ActiveBroadphase}";
                if (a.Enabled != b.Enabled)
                    return $"f={frame} cfg={cfgCode} col[{i}].Enabled {a.Enabled}!={b.Enabled}";
                if (!ExactVec(a.PositionCurrent, b.PositionCurrent))
                    return $"f={frame} cfg={cfgCode} col[{i}].PositionCurrent {a.PositionCurrent}!={b.PositionCurrent}";
                if (!ExactVec(a.DirectionCurrent, b.DirectionCurrent))
                    return $"f={frame} cfg={cfgCode} col[{i}].DirectionCurrent {a.DirectionCurrent}!={b.DirectionCurrent}";
            }

            for (int s = 0; s < SPCRJointDynamicsJob.MaxGrabPins; ++s)
            {
                var a = baseline.Pins[s];
                var b = candidate.Pins[s];
                if (a.Valid != b.Valid || a.Missed != b.Missed || a.Clamped != b.Clamped || a.NormalCollider != b.NormalCollider)
                    return $"f={frame} cfg={cfgCode} pin[{s}].flags ({a.Valid},{a.Missed},{a.Clamped},{a.NormalCollider})!=({b.Valid},{b.Missed},{b.Clamped},{b.NormalCollider})";
                if (!ExactVec(a.Raw, b.Raw) || !ExactVec(a.Target, b.Target) || !ExactVec(a.Normal, b.Normal) || !ExactFloat(a.Weight, b.Weight))
                    return $"f={frame} cfg={cfgCode} pin[{s}].vec target {a.Target}!={b.Target} normal {a.Normal}!={b.Normal}";
            }

            var ra = baseline.Residual;
            var rb = candidate.Residual;
            if (!ExactFloat(ra.Limit, rb.Limit) || !ExactFloat(ra.Pin, rb.Pin)
                || !ExactFloat(ra.Contact, rb.Contact) || !ExactFloat(ra.Vertical, rb.Vertical)
                || ra.AngleHitCount != rb.AngleHitCount || ra.AngleFallbackCount != rb.AngleFallbackCount
                || !ExactFloat(ra.MaxAngleBefore, rb.MaxAngleBefore) || !ExactFloat(ra.MaxAngleShift, rb.MaxAngleShift)
                || !ExactFloat(ra.VResAfterRelax, rb.VResAfterRelax) || !ExactFloat(ra.VResAfterRing, rb.VResAfterRing)
                || !ExactFloat(ra.VResAfterAngle, rb.VResAfterAngle) || !ExactFloat(ra.VResAfterContact, rb.VResAfterContact)
                || !ExactFloat(ra.MaxReconstructedSpeed, rb.MaxReconstructedSpeed))
            {
                return $"f={frame} cfg={cfgCode} residuals mismatch";
            }

            if (baseline.NanResetCount != candidate.NanResetCount)
                return $"f={frame} cfg={cfgCode} NanResetCount {baseline.NanResetCount}!={candidate.NanResetCount}";

            return null;
        }

        private static SPCRJointDynamicsJob.FrameSnapshot CloneSnapshot(ref SPCRJointDynamicsJob.FrameSnapshot src)
        {
            return new SPCRJointDynamicsJob.FrameSnapshot
            {
                Points = src.Points != null ? (SPCRJointDynamicsJob.PointSnapshot[])src.Points.Clone() : null,
                Colliders = src.Colliders != null ? (SPCRJointDynamicsJob.ColliderSnapshot[])src.Colliders.Clone() : null,
                Pins = src.Pins != null ? (SPCRJointDynamicsJob.PinSnapshot[])src.Pins.Clone() : null,
                Residual = src.Residual,
                NanResetCount = src.NanResetCount
            };
        }

        // -----------------------------------------------------------------------------------------
        // Deterministic Skirt Rig Factory (Ring topology, vertical/horizontal/shear/bending/surfaces)
        // -----------------------------------------------------------------------------------------
        private sealed class SkirtRig
        {
            public SPCRJointDynamicsJob.Point[] Points;
            public Transform[] PointTransforms;
            public Vector3[] InitialPositions;
            public SPCRJointDynamicsJob.ConstraintTable Table;
            public SPCRJointDynamicsCollider[] Colliders;
            public SPCRJointDynamicsPointGrabber[] Grabbers;
            public Transform[] FlatPlanes;
            public SPCRJointDynamicsController.SPCRJointDynamicsSurfaceFace[] Surfaces;
            public SPCRJointDynamicsJob.AngleLimitConfig AngleLimit;
        }

        // -----------------------------------------------------------------------------------------
        // F1: on the very first apply, a point collapsed onto its parent must be restored to
        //     parent + (self - parent), i.e. to its rest side and not to the mirrored side.
        // -----------------------------------------------------------------------------------------
        private static CheckResult RunInitialDegenerateParentOffset()
        {
            var root = new Transform { position = Vector3.zero, rotation = Quaternion.identity };
            var rig = CreateSkirtRig(0, 0.015f, false, chainCount: 4, depth: 3);
            for (int i = 0; i < rig.Points.Length; ++i)
            {
                int parent = rig.Points[i].Parent;
                if (parent >= 0)
                    rig.Points[i].Direction = SPCRJointDynamicsJob.ResolveInitialParentOffset(
                        rig.Points[i].Position, rig.Points[parent].Position);
            }

            var job = new SPCRJointDynamicsJob();
            int tested = 0;
            string error = string.Empty;
            try
            {
                if (!InitializeJob(job, root, rig))
                {
                    error = "init failed";
                }
                else
                {
                    // Collapse only depth 1: its parents are fixed roots, so their output stays at the rest position.
                    // No Simulation call precedes this, so only the initial offset can be used.
                    job.ResetOutputsToRest(rig.InitialPositions);
                    for (int i = 0; i < rig.Points.Length; ++i)
                        if (rig.Points[i].Depth == 1) job.CollapseOutputOntoParent(i);

                    job.PostSimulation(0f);
                    var snap = default(SPCRJointDynamicsJob.FrameSnapshot);
                    job.CaptureSnapshot(ref snap);
                    for (int i = 0; i < rig.Points.Length; ++i)
                    {
                        if (rig.Points[i].Depth != 1) continue;
                        tested++;
                        Vector3 parentPos = rig.InitialPositions[rig.Points[i].Parent];
                        Vector3 expected = parentPos + (rig.InitialPositions[i] - parentPos);
                        Vector3 actual = snap.Points[i].Output;
                        if ((actual - expected).magnitude > 1e-5f && string.IsNullOrEmpty(error))
                            error = $"pt={i} output={actual} expected={expected}";
                    }
                }
            }
            finally
            {
                job.Uninitialize();
            }

            return new CheckResult
            {
                Name = "f1-initial-degenerate-parent-offset",
                Passed = tested == 4 && string.IsNullOrEmpty(error),
                Detail = string.IsNullOrEmpty(error)
                    ? $"tested={tested}/4 output == parent + (self - parent)"
                    : "FAILED: " + error
            };
        }

        private static bool InitializeJob(SPCRJointDynamicsJob job, Transform root, SkirtRig rig)
        {
            return job.Initialize(
                root,
                rig.Points,
                rig.PointTransforms,
                new Transform[0],
                rig.Table,
                rig.Colliders,
                rig.Grabbers,
                rig.FlatPlanes,
                rig.Surfaces,
                rig.AngleLimit);
        }

        private static SkirtRig CreateSkirtRig(
            int colliderCount,
            float pointRadius,
            bool edgeCollisionOn,
            int chainCount = 6,
            int depth = 4)
        {
            int n = chainCount * depth;
            var points = new SPCRJointDynamicsJob.Point[n];
            var transforms = new Transform[n];
            var initialPos = new Vector3[n];
            var roots = new int[chainCount];

            // Parent-first order: depth 0 (all roots), then depth 1, depth 2, depth 3
            for (int d = 0; d < depth; ++d)
            {
                float ringR = 0.14f + d * 0.045f;
                float y = -0.05f - d * 0.11f;
                for (int c = 0; c < chainCount; ++c)
                {
                    int idx = d * chainCount + c;
                    if (d == 0) roots[c] = idx;
                    float theta = (2f * MathF.PI * c) / chainCount;
                    Vector3 pos = new Vector3(Mathf.Cos(theta) * ringR, y, Mathf.Sin(theta) * ringR);
                    initialPos[idx] = pos;
                    transforms[idx] = new Transform
                    {
                        name = $"pt_c{c}_d{d}",
                        position = pos,
                        localPosition = pos,
                        rotation = Quaternion.identity,
                        localRotation = Quaternion.identity
                    };

                    int parent = d == 0 ? -1 : (d - 1) * chainCount + c;
                    int child = (d + 1 < depth) ? (d + 1) * chainCount + c : -1;
                    float parentLen = parent >= 0 ? (pos - initialPos[parent]).magnitude : 0f;

                    points[idx] = new SPCRJointDynamicsJob.Point
                    {
                        Parent = parent,
                        Child = child,
                        Depth = d,
                        MovableLimitIndex = -1,
                        AppyInvertCollision = (c % 2 == 0) ? 1 : 0,
                        HasSingularParentScale = 0,
                        MovableLimitRadius = d > 0 ? 0.18f : -1f,
                        Weight = d == 0 ? 0f : 1f,
                        Mass = 1f,
                        Resistance = 0.96f,
                        Hardness = 0.05f,
                        FrictionScale = 0.7f,
                        FakeWavePower = 0.01f,
                        FakeWaveFreq = 1.5f,
                        ParentLength = parentLen,
                        HorizontalTension = 0.65f,
                        HorizontalCompression = 0.45f,
                        HorizontalSlack = 0.004f,
                        ShearStiffness = 0.35f,
                        BendingVertical = 0.25f,
                        BendingHorizontal = 0.20f,
                        VerticalStiffness = 0.95f,
                        WindForceScale = 0.4f,
                        PointRadius = pointRadius,
                        LimitPower = 0.8f,
                        Gravity = new Vector3(0f, -9.81f, 0f),
                        GravityScale = 1f,
                        Position = pos,
                        Direction = Vector3.down,
                        BoneAxis = Vector3.down
                    };
                }
            }

            var nonVertical = new List<SPCRJointDynamicsJob.Constraint>();
            var vertical = new List<SPCRJointDynamicsJob.Constraint>();
            var horizEdges = new List<Xpbd.Edge>();

            // Structural horizontal
            for (int d = 1; d < depth; ++d)
            {
                for (int c = 0; c < chainCount; ++c)
                {
                    int a = d * chainCount + c;
                    int b = d * chainCount + ((c + 1) % chainCount);
                    float len = (initialPos[b] - initialPos[a]).magnitude;
                    nonVertical.Add(new SPCRJointDynamicsJob.Constraint
                    {
                        IsCollision = edgeCollisionOn ? 1 : 0,
                        Type = SPCRJointDynamicsController.ConstraintType.Structural_Horizontal,
                        IndexA = a,
                        IndexB = b,
                        Length = len
                    });
                    horizEdges.Add(new Xpbd.Edge(a, b));
                }
            }

            // Shear
            for (int d = 0; d < depth - 1; ++d)
            {
                for (int c = 0; c < chainCount; ++c)
                {
                    int a = d * chainCount + c;
                    int b = (d + 1) * chainCount + ((c + 1) % chainCount);
                    nonVertical.Add(new SPCRJointDynamicsJob.Constraint
                    {
                        IsCollision = 0,
                        Type = SPCRJointDynamicsController.ConstraintType.Shear,
                        IndexA = a,
                        IndexB = b,
                        Length = (initialPos[b] - initialPos[a]).magnitude
                    });
                }
            }

            // Bending vertical
            for (int d = 0; d < depth - 2; ++d)
            {
                for (int c = 0; c < chainCount; ++c)
                {
                    int a = d * chainCount + c;
                    int b = (d + 2) * chainCount + c;
                    nonVertical.Add(new SPCRJointDynamicsJob.Constraint
                    {
                        IsCollision = 0,
                        Type = SPCRJointDynamicsController.ConstraintType.Bending_Vertical,
                        IndexA = a,
                        IndexB = b,
                        Length = (initialPos[b] - initialPos[a]).magnitude
                    });
                }
            }

            // Structural vertical (must come AFTER NonVerticalCount!)
            for (int d = 0; d < depth - 1; ++d)
            {
                for (int c = 0; c < chainCount; ++c)
                {
                    int a = d * chainCount + c;
                    int b = (d + 1) * chainCount + c;
                    vertical.Add(new SPCRJointDynamicsJob.Constraint
                    {
                        IsCollision = edgeCollisionOn ? 1 : 0,
                        Type = SPCRJointDynamicsController.ConstraintType.Structural_Vertical,
                        IndexA = a,
                        IndexB = b,
                        Length = (initialPos[b] - initialPos[a]).magnitude
                    });
                }
            }

            var allEdges = new SPCRJointDynamicsJob.Constraint[nonVertical.Count + vertical.Count];
            for (int i = 0; i < nonVertical.Count; ++i) allEdges[i] = nonVertical[i];
            for (int i = 0; i < vertical.Count; ++i) allEdges[nonVertical.Count + i] = vertical[i];

            var table = new SPCRJointDynamicsJob.ConstraintTable
            {
                Edges = allEdges,
                NonVerticalCount = nonVertical.Count,
                RestGeneration = 1,
                Horizontal = horizEdges.ToArray(),
                Roots = roots,
                Loop = true,
                ComputeHorizontal = true,
                Rigid = false
            };

            // Surface quad faces (between chains for each depth band)
            var surfaces = new List<SPCRJointDynamicsController.SPCRJointDynamicsSurfaceFace>();
            for (int d = 0; d < depth - 1; ++d)
            {
                for (int c = 0; c < chainCount; ++c)
                {
                    int cNext = (c + 1) % chainCount;
                    surfaces.Add(new SPCRJointDynamicsController.SPCRJointDynamicsSurfaceFace
                    {
                        PointA = new SPCRJointDynamicsPoint { _Index = d * chainCount + c },
                        PointB = new SPCRJointDynamicsPoint { _Index = d * chainCount + cNext },
                        PointC = new SPCRJointDynamicsPoint { _Index = (d + 1) * chainCount + cNext },
                        PointD = new SPCRJointDynamicsPoint { _Index = (d + 1) * chainCount + c }
                    });
                }
            }

            var colliders = new SPCRJointDynamicsCollider[colliderCount];
            for (int i = 0; i < colliderCount; ++i)
            {
                colliders[i] = new SPCRJointDynamicsCollider
                {
                    isActiveAndEnabled = true,
                    RadiusRaw = 0.05f,
                    RadiusTailScaleRaw = 1.0f,
                    HeightRaw = 0.15f,
                    FrictionRaw = 0.3f,
                    transform = new Transform
                    {
                        name = $"col_{i}",
                        position = new Vector3(0f, -0.2f, 0f),
                        rotation = Quaternion.identity
                    }
                };
            }

            return new SkirtRig
            {
                Points = points,
                PointTransforms = transforms,
                InitialPositions = initialPos,
                Table = table,
                Colliders = colliders,
                Grabbers = new SPCRJointDynamicsPointGrabber[0],
                FlatPlanes = new Transform[0],
                Surfaces = surfaces.ToArray(),
                AngleLimit = new SPCRJointDynamicsJob.AngleLimitConfig { angleLimit = 55f, limitFromRoot = false }
            };
        }
    }
}
