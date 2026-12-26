using System;
using SPCR;
using SPCRSkirt.Core;
using UnityEngine;

namespace SPCRSkirt.JobOfflineTests
{
    /// <summary>
    /// af6 only: real SPCRJointDynamicsJob driven with diagnostics ON and OFF. Not part of RunAll (fixed at 7 checks).
    /// The controller type is not linked offline, so ClockLane repeats its normal-mode time accounting;
    /// the call order inside the real controller is pinned by the af6 source contract instead.
    /// </summary>
    public static partial class JobOfflineVerification
    {
        private sealed class ClockLane
        {
            private const float SubStep = 1f / 60f;
            public readonly SPCRJointDynamicsJob Job = new SPCRJointDynamicsJob();
            public readonly Transform Root = new Transform { position = Vector3.zero, rotation = Quaternion.identity };
            public readonly SkirtRig Rig = CreateSkirtRig(23, 0.015f, true, chainCount: 6, depth: 4);
            public L1History History;
            public float Rest;
            public bool RequireWarp, AutoSettle = true, Paused;
            public int Trials, TrialSideEffects;

            public bool Initialize()
            {
                ConfigureRich23Colliders(Rig);
                return InitializeJob(Job, Root, Rig);
            }

            private void Begin(L1Kind kind, L1Time time)
            {
                Job.BeginTrace(History, History.Begin(Time.frameCount, 1, Job.InitializationGeneration, 0, kind), time);
            }

            public void Tick(float dt)
            {
                bool on = History != null;
                var clock = new L1Time { Input = dt, Scaled = dt, Before = Rest };
                if (RequireWarp) clock.Reasons |= L1Reason.Warp;
                if (Paused) clock.Reasons |= L1Reason.Paused;
                if (dt <= 0) clock.Reasons |= L1Reason.StoppedClock;
                float accepted = Mathf.Min(dt, 0.05f);
                clock.Accept(dt, accepted);
                Rest += accepted;
                Job.PreSimulation();

                float available = Rest;
                int requested = (int)MathF.Floor(Rest / SubStep), steps = Mathf.Min(requested, 2);
                float processed = steps * SubStep;
                if (requested > 2) Rest = 0; else Rest -= processed;
                if (steps == 0) steps = 1;
                bool stopped = Paused || processed <= 0;
                clock.Process(requested, steps, available, processed, Rest);

                L1Reason snap = L1Reason.Warp;
                if (!stopped && AutoSettle && (RequireWarp || Job.DetectPoseSnap(Root, 0.25f, 50f, 55f, out snap)))
                {
                    if (on)
                    {
                        Begin(L1Kind.Settle, clock);
                        History.CountSettle(snap);
                    }
                    Job.Settle(Root, 4, 30f, 0.82f, SubStep, true, 1f, 2, 0.35f);
                    Rest = 0;
                    RequireWarp = false;
                    return;
                }
                if (on)
                {
                    bool detected = false;
                    if (AutoSettle && !RequireWarp && clock.ClassifyZeroIntegration() == L1ZeroIntegration.ZeroStep)
                    {
                        float settleTime = Job.LastSettleTime;
                        detected = Job.DetectPoseSnap(Root, 0.25f, 50f, 55f, out L1Reason first);
                        if (Job.DetectPoseSnap(Root, 0.25f, 50f, 55f, out L1Reason again) != detected || again != first ||
                            Job.LastSettleTime != settleTime) ++TrialSideEffects;
                        ++Trials;
                    }
                    Begin(L1Kind.Normal, clock);
                    if (detected) History.NoteSnapDetected();
                }
                Job.Simulation(Root, RequireWarp ? 0 : -1f, RequireWarp ? 0 : -1f, stopped ? 0 : processed, steps,
                    Vector3.zero, true, 0f, false, 0f, 0f, 1f, 2, 0.35f);
                if (RequireWarp)
                {
                    if (on) History.NoteWarpConsumed(AutoSettle);
                    RequireWarp = false;
                }
                Job.PostSimulation(0f);
            }
        }

        /// <summary>Bit-exact comparison of 900 frames at 144 fps with jumps, warps, pauses and Auto toggles.</summary>
        public static CheckResult RunClockParity()
        {
            const string Name = "af6-real-job-on-off-bit-equality";
            const float Dt = 1f / 144f;
            bool savedMain = SPCRJointDynamicsJob.ForceMainThread;
            int savedFrame = Time.frameCount;
            var on = new ClockLane { History = new L1History(64, 3) };
            var off = new ClockLane();
            try
            {
                SPCRJointDynamicsJob.ForceMainThread = true;
                Time.frameCount = 1;
                if (!on.Initialize() || !off.Initialize()) return new CheckResult { Name = Name, Detail = "init failed" };
                var a = default(SPCRJointDynamicsJob.FrameSnapshot);
                var b = default(SPCRJointDynamicsJob.FrameSnapshot);
                double expected = 0;
                for (int f = 0; f < 900; ++f)
                {
                    Time.frameCount++;
                    foreach (var lane in new[] { off, on })
                    {
                        lane.AutoSettle = f < 600;
                        lane.Paused = f >= 400 && f < 420;
                        lane.Root.position = new Vector3((f / 60) * 0.4f + 0.02f * MathF.Sin(f * 0.1f), 0, 0);
                        if (f % 97 == 0 || f == 410 || f == 411 || f >= 700 && f < 705) lane.RequireWarp = true;
                        lane.Tick(f % 200 == 199 ? 0f : Dt);
                    }
                    off.Job.CaptureSnapshot(ref a);
                    on.Job.CaptureSnapshot(ref b);
                    string diff = CompareSnapshots(f, "clock", ref a, ref b);
                    if (!string.IsNullOrEmpty(diff)) return new CheckResult { Name = Name, Detail = diff };
                    if (off.Rest != on.Rest || off.RequireWarp != on.RequireWarp || off.Job.SettleCount != on.Job.SettleCount ||
                        off.Job.LastSettleTime != on.Job.LastSettleTime)
                        return new CheckResult { Name = Name, Detail = "clock, warp or cooldown state differs at f=" + f };
                    var last = on.History.At(on.History.Count - 1);
                    if (last.Key.Kind == L1Kind.Normal) expected += last.Job.Seconds;
                    on.History.Clock.Commit(3, Time.frameCount, false);
                }
                var z = on.History.ZeroIntegration;
                var t = on.History.Clock.Totals;
                bool ok = on.TrialSideEffects == 0 && on.Trials > 0 && z.ZeroStepSnapMissed > 0 && z.ZeroStepSnapMissed <= z.ZeroStepFrames &&
                    z.PausedFrames >= 20 && z.PausedWarpAuto >= 2 && z.ZeroStepWarpAuto > 0 && z.ZeroStepWarpManual > 0 &&
                    z.OtherFrames == 0 && on.History.Settles.Total == on.Job.SettleCount && on.History.Settles.RootMove > 0 &&
                    on.History.Settles.Warp > 0 && on.History.Missing == 0 && on.History.Rejected == 0 && on.History.Wraps > 0 &&
                    t.L1OnlyFrames + t.SettleFrames == 900 && t.SettleFrames == on.Job.SettleCount && t.L1OnlySeconds == expected;
                var dump = new System.Text.StringBuilder();
                on.Job.AppendTrace(dump, on.History);
                string text = dump.ToString();
                ok &= text.Contains("settle reasons total=") && text.Contains("ZeroStepSnapMissed=") &&
                    text.Contains("provisional detections") && text.Contains("no common period (drift not measured)");
                return new CheckResult
                {
                    Name = Name, Passed = ok,
                    Detail = $"frames=900 trials={on.Trials} snapMissed={z.ZeroStepSnapMissed} zero={z.PausedFrames}/{z.ZeroStepFrames}/{z.OtherFrames} " +
                        $"warpAuto={z.PausedWarpAuto}/{z.ZeroStepWarpAuto} warpManual={z.PausedWarpManual}/{z.ZeroStepWarpManual} settles={on.History.Settles.Total}/{on.Job.SettleCount}"
                };
            }
            finally
            {
                on.Job.Uninitialize();
                off.Job.Uninitialize();
                SPCRJointDynamicsJob.ForceMainThread = savedMain;
                Time.frameCount = savedFrame;
            }
        }

        /// <summary>0.35 s cooldown on both sides, and each real detection reason (the offline clock runs at 60 frames per second).</summary>
        public static CheckResult RunPoseSnapReasons()
        {
            bool savedMain = SPCRJointDynamicsJob.ForceMainThread;
            int savedFrame = Time.frameCount;
            var lane = new ClockLane();
            try
            {
                SPCRJointDynamicsJob.ForceMainThread = true;
                Time.frameCount = 1000;
                if (!lane.Initialize()) return new CheckResult { Name = "af6-real-pose-snap-cooldown-and-reasons", Detail = "init failed" };
                lane.Tick(1f / 60f);
                lane.Job.Settle(lane.Root, 1, 0f, 0.82f, 1f / 60f, true, 1f, 2, 0.35f);
                lane.Root.position = new Vector3(1, 0, 0);
                Time.frameCount = 1020;
                bool inside = lane.Job.DetectPoseSnap(lane.Root, 0.25f, 50f, 55f, out L1Reason cooldown);
                Time.frameCount = 1022;
                bool move = lane.Job.DetectPoseSnap(lane.Root, 0.25f, 50f, 55f, out L1Reason moved);
                bool rotate = lane.Job.DetectPoseSnap(lane.Root, 0f, 50f, 55f, out L1Reason still);
                lane.Root.rotation = Quaternion.AngleAxis(80, Vector3.up);
                bool turned = lane.Job.DetectPoseSnap(lane.Root, 0f, 50f, 55f, out L1Reason rotated);
                foreach (var c in lane.Rig.Colliders) c.transform.rotation = Quaternion.AngleAxis(80, Vector3.right) * c.transform.rotation;
                bool limb = lane.Job.DetectPoseSnap(lane.Root, 0f, 0f, 55f, out L1Reason collider);
                bool ok = !inside && cooldown == L1Reason.Cooldown && move && moved == L1Reason.RootMove && !rotate && still == L1Reason.None &&
                    turned && rotated == L1Reason.RootRotation && limb && collider == L1Reason.ColliderRotation;
                return new CheckResult { Name = "af6-real-pose-snap-cooldown-and-reasons", Passed = ok,
                    Detail = $"{cooldown}/{moved}/{still}/{rotated}/{collider}" };
            }
            finally
            {
                lane.Job.Uninitialize();
                SPCRJointDynamicsJob.ForceMainThread = savedMain;
                Time.frameCount = savedFrame;
            }
        }
    }
}
