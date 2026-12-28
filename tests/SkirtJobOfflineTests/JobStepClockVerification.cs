using System;
using System.Collections.Generic;
using SPCR;
using SPCRSkirt.Core;
using UnityEngine;

namespace SPCRSkirt.JobOfflineTests
{
    /// <summary>
    /// Ninth RunAll check (Wave 3A-2A): the adaptive step budget against a fixed-width reference, and the pose snap baseline, on the real Job.
    /// </summary>
    public static partial class JobOfflineVerification
    {
        // Pass criteria fixed by the plan before measuring. The absolute vertical limit gates slow shallow contact, pins and free motion.
        // "fast-contact-pins" exceeds it even with fixed-width substeps, and stretched substeps raise it further because every
        // substep covers more collider motion. It is gated relative to the fixed-width reference instead, to catch divergence.
        private const float MaxVerticalResidual = 0.003f, MaxHorizontalRateDifference = 0.05f, MaxFastVerticalRatio = 1.8f;

        private struct StepMotion
        {
            /// <summary>Largest vertical excess over the allowed length, and mean horizontal excess ratio per edge and frame.</summary>
            public float Vertical, HorizontalRate;
            public float EarlySpeed, LateSpeed, EarlyOffset, LateOffset, FakeWave;
            public double Seconds;
            public long NanResets;
            public int NonFinite, Adaptive, QualityEligible, QualityFailed, Contacts;
            public float StepLoss, WorstRaw;
            public bool Valid;
        }

        private static CheckResult RunStepClockAndPoseSnapRealJob()
        {
            const string Name = "t2-step-clock-and-pose-snap-real-job";
            int savedFrame = Time.frameCount;
            var failures = new List<string>();
            var detail = new System.Text.StringBuilder();
            try
            {
                foreach (string pattern in new[] { "24fps", "60-20-60" })
                    foreach (string scene in new[] { "thin-contact", "pins", "free", "fast-contact-pins" })
                    {
                        var adaptive = RunStepMotion(pattern, scene, 2);
                        var reference = RunStepMotion(pattern, scene, 32);
                        CompareStepMotion(pattern + "/" + scene, adaptive, reference, failures, detail);
                    }
                CheckPinQuality(failures, detail);
                CheckPoseSnapAccumulation(failures);
                CheckPoseSnapColliders(failures);
                CheckPoseSnapCooldownAndReset(failures);
            }
            finally { Time.frameCount = savedFrame; }
            return new CheckResult
            {
                Name = Name, Passed = failures.Count == 0,
                Detail = failures.Count == 0 ? detail.ToString() : string.Join("; ", failures.ToArray()) + " | " + detail
            };
        }

        private static float PatternDelta(string pattern, int frame)
            => pattern == "24fps" ? 1f / 24f : frame / 30 % 2 == 0 ? 1f / 60f : 1f / 20f;

        /// <summary>Three simulated seconds. MaxLoop 2 may stretch its substeps; MaxLoop 32 is the fixed-width reference for the same input.</summary>
        private static StepMotion RunStepMotion(string pattern, string scene, int maxLoop)
        {
            bool free = scene == "free", grab = scene.EndsWith("pins"), contact = scene.Contains("contact"), fast = scene.StartsWith("fast");
            int colliders = contact ? 3 : 0;
            var lane = new ClockLane
            {
                Rig = CreateSkirtRig(colliders, 0.015f, true, chainCount: 6, depth: 4),
                SubSteps = 2, MaxLoop = maxLoop, AutoSettle = false, FakeWave = !free, History = new L1History(256, 1)
            };
            var result = new StepMotion { Valid = true };
            for (int i = 0; i < colliders; ++i)
            {
                lane.Rig.Colliders[i].RadiusRaw = fast ? 0.03f : 0.01f;
                lane.Rig.Colliders[i].RadiusTailScaleRaw = i == 0 ? 1f : 0.7f;
                lane.Rig.Colliders[i].HeightRaw = 0.18f;
            }
            var pins = new SPCRJointDynamicsJob.GrabPinR[SPCRJointDynamicsJob.MaxGrabPins];
            var outputs = new List<Vector3[]>();
            var times = new List<float>();
            try
            {
                if (!InitializeJob(lane.Job, lane.Root, lane.Rig)) { result.Valid = false; return result; }
                // The product settles right after building, so the cloth does not start inside the colliders.
                PlaceStepColliders(lane.Rig, 0, fast);
                lane.Job.Settle(lane.Root, 24, 30f, 0.82f, 1f / 120f, true, 1f, 2, 0.35f);
                float t = 0;
                double horizontal = 0;
                int edges = 0;
                var snap = default(SPCRJointDynamicsJob.FrameSnapshot);
                for (int f = 0; t < 3f; ++f)
                {
                    float dt = PatternDelta(pattern, f);
                    t += dt;
                    Time.frameCount++;
                    for (int i = 0; i < lane.Rig.PointTransforms.Length; ++i) lane.Rig.PointTransforms[i].position = lane.Rig.InitialPositions[i];
                    PlaceStepColliders(lane.Rig, t, fast);
                    // Free decay is measured only after the external push has ended.
                    lane.Wind = free ? (t < 0.5f ? new Vector3(9f, 0, 4f) : Vector3.zero) : new Vector3(3f * Mathf.Sin(t * 2f), 0, 2f);
                    pins[0] = grab && t < 1.6f ? StepPin(19, lane.Rig.InitialPositions[19] + new Vector3(0.02f * Mathf.Sin(t * 2f), 0.03f, 0.01f), 1f, 1) : default;
                    pins[1] = grab && t < 2.2f ? StepPin(22, lane.Rig.InitialPositions[22] + new Vector3(0, 0.03f, 0.02f * Mathf.Cos(t * 2f)), 0.6f, 2) : default;
                    lane.Job.SetGrabPins(pins);
                    lane.Tick(dt);
                    result.Seconds += lane.Plan.ProcTime;
                    result.StepLoss += lane.Plan.StepLoss;
                    if (lane.Plan.AdaptiveStep) result.Adaptive++;

                    lane.Job.CaptureSnapshot(ref snap);
                    var output = new Vector3[snap.Points.Length];
                    for (int i = 0; i < output.Length; ++i)
                    {
                        output[i] = snap.Points[i].Output;
                        if (!SkirtStepClock.IsFinite(output[i].x + output[i].y + output[i].z)) result.NonFinite++;
                    }
                    outputs.Add(output);
                    times.Add(t);
                    result.Vertical = Mathf.Max(result.Vertical, snap.Residual.Vertical);
                    foreach (var edge in lane.Rig.Table.Edges)
                    {
                        if (edge.Type != SPCRJointDynamicsController.ConstraintType.Structural_Horizontal) continue;
                        float excess = (output[edge.IndexA] - output[edge.IndexB]).magnitude - edge.Length - lane.Rig.Points[edge.IndexA].HorizontalSlack;
                        horizontal += Mathf.Max(0f, excess) / edge.Length;
                        ++edges;
                    }
                    result.NanResets = snap.NanResetCount;
                }
                result.HorizontalRate = (float)(horizontal / edges);
                result.FakeWave = lane.Job.FakeWaveCounter;
                if (free) MeasureDecay(ref result, outputs, times);
                var summary = lane.History.Summarize();
                result.Contacts = summary.PointContacts + summary.EdgeContacts + summary.FaceContacts;
                result.QualityEligible = summary.QualityEligible;
                result.QualityFailed = summary.QualityFailed;
                result.WorstRaw = summary.WorstDisplay;
                result.Valid &= lane.History.Missing == 0 && lane.History.Rejected == 0;
            }
            finally { lane.Job.Uninitialize(); }
            return result;
        }

        /// <summary>Thin capsules that sweep along the cloth surface.</summary>
        private static void PlaceStepColliders(SkirtRig rig, float t, bool fast)
        {
            for (int i = 0; i < rig.Colliders.Length; ++i)
            {
                float angle = i * 2.1f + t * (fast ? 0.8f : 0.3f);
                float ring = 0.15f + (fast ? 0.035f : 0.01f) * Mathf.Sin(t * 2.2f + i);
                rig.Colliders[i].transform.position = new Vector3(Mathf.Cos(angle) * ring, -0.28f, Mathf.Sin(angle) * ring);
                rig.Colliders[i].transform.rotation = Quaternion.AngleAxis(12f * Mathf.Sin(t * 1.3f + i), Vector3.right);
            }
        }

        /// <summary>
        /// Peak speed and peak distance from the final pose, in the first and second half of the force-free section.
        /// Individual samples of a damped swing may grow, so only the envelopes are compared.
        /// </summary>
        private static void MeasureDecay(ref StepMotion result, List<Vector3[]> outputs, List<float> times)
        {
            var final = outputs[outputs.Count - 1];
            const float Start = 0.5f, Half = 1.75f;
            for (int f = 1; f < outputs.Count; ++f)
            {
                if (times[f - 1] < Start) continue;
                float speed = 0, offset = 0;
                for (int i = 0; i < final.Length; ++i)
                {
                    speed = Mathf.Max(speed, (outputs[f][i] - outputs[f - 1][i]).magnitude / (times[f] - times[f - 1]));
                    offset = Mathf.Max(offset, (outputs[f][i] - final[i]).magnitude);
                }
                if (times[f] < Half)
                {
                    result.EarlySpeed = Mathf.Max(result.EarlySpeed, speed);
                    result.EarlyOffset = Mathf.Max(result.EarlyOffset, offset);
                }
                else
                {
                    result.LateSpeed = Mathf.Max(result.LateSpeed, speed);
                    result.LateOffset = Mathf.Max(result.LateOffset, offset);
                }
            }
        }

        private static void CompareStepMotion(string name, StepMotion a, StepMotion r, List<string> failures, System.Text.StringBuilder detail)
        {
            float verticalLimit = name.EndsWith("/fast-contact-pins")
                ? Math.Max(MaxVerticalResidual, r.Vertical * MaxFastVerticalRatio) : MaxVerticalResidual;
            detail.Append(FormattableString.Invariant(
                $"{name}[v={a.Vertical * 1000:F2}/{r.Vertical * 1000:F2}mm limit={verticalLimit * 1000:F2}mm h={a.HorizontalRate * 100:F2}/{r.HorizontalRate * 100:F2}% adaptive={a.Adaptive}/{r.Adaptive} contacts={a.Contacts}/{r.Contacts} raw={a.WorstRaw * 1000:F2}mm"));
            if (a.EarlySpeed > 0)
                detail.Append(FormattableString.Invariant($" speed={a.EarlySpeed:F3}>{a.LateSpeed:F3} offset={a.EarlyOffset:F4}>{a.LateOffset:F4}"));
            detail.Append("] ");
            void Require(bool ok, string what) { if (!ok) failures.Add(name + ":" + what); }
            Require(a.Valid && r.Valid, "trace or init");
            Require(a.NonFinite + r.NonFinite == 0 && a.NanResets + r.NanResets == 0, "non-finite");
            Require(a.Adaptive > 0 && r.Adaptive == 0, "adaptive path not exercised");
            Require(a.StepLoss == 0 && r.StepLoss == 0 && Math.Abs(a.Seconds - r.Seconds) < 0.01, "time lost");
            bool contact = name.Contains("contact");
            Require(a.Vertical <= verticalLimit, "vertical residual");
            Require(Math.Abs(a.HorizontalRate - r.HorizontalRate) <= MaxHorizontalRateDifference, "horizontal rate");
            if (name.EndsWith("free"))
                Require(a.EarlySpeed > 0 && a.LateSpeed < a.EarlySpeed && a.LateOffset < a.EarlyOffset, "free decay envelope");
            else
            {
                Require(!contact || a.Contacts > 0 && r.Contacts > 0, "no contact");
                Require(a.FakeWave > 0 && Math.Abs(a.FakeWave - r.FakeWave) < 0.1f, "fake wave phase");
            }
        }

        private static SPCRJointDynamicsJob.GrabPinR StepPin(int point, Vector3 target, float weight, int id)
            => new SPCRJointDynamicsJob.GrabPinR
            {
                Active = 1, PointIndex = point, TargetPosition = target, Weight = weight, ReleaseHardnessScale = 1f, TargetId = id
            };

        /// <summary>The 1 mm gate needs eligible samples: full pins, no contact, no wave.</summary>
        private static void CheckPinQuality(List<string> failures, System.Text.StringBuilder detail)
        {
            foreach (string pattern in new[] { "24fps", "60-20-60" })
            {
                var lane = new ClockLane
                {
                    Rig = CreateSkirtRig(0, 0.015f, true, chainCount: 6, depth: 4), SubSteps = 2, AutoSettle = false, History = new L1History(256, 1)
                };
                try
                {
                    bool ok = InitializeJob(lane.Job, lane.Root, lane.Rig);
                    var pins = new SPCRJointDynamicsJob.GrabPinR[SPCRJointDynamicsJob.MaxGrabPins];
                    for (int f = 0; f < 90 && ok; ++f)
                    {
                        Time.frameCount++;
                        for (int i = 0; i < lane.Rig.PointTransforms.Length; ++i) lane.Rig.PointTransforms[i].position = lane.Rig.InitialPositions[i];
                        pins[0] = StepPin(13, lane.Rig.InitialPositions[13] + new Vector3(0.01f * Mathf.Sin(f * 0.1f), 0.02f, 0), 1f, 1);
                        lane.Job.SetGrabPins(pins);
                        lane.Tick(PatternDelta(pattern, f));
                    }
                    var s = lane.History.Summarize();
                    if (!ok || s.QualityEligible <= 0 || s.QualityFailed != 0 || s.AdaptiveSteps <= 0 || s.StepCaps != 0)
                        failures.Add($"quality {pattern}: eligible={s.QualityEligible} failed={s.QualityFailed} adaptive={s.AdaptiveSteps} worst={s.WorstQualityRaw}");
                    detail.Append($"quality {pattern}={s.QualityEligible}/{s.QualityFailed} ");
                }
                finally { lane.Job.Uninitialize(); }
            }
        }

        // ---- pose snap -------------------------------------------------------------------------

        private static ClockLane SnapLane(int colliders = 2)
        {
            var lane = new ClockLane { Rig = CreateSkirtRig(colliders, 0.015f, true, chainCount: 4, depth: 3), SubSteps = 2, RootAngle = 45f, ColliderAngle = 45f };
            for (int i = 0; i < colliders; ++i)
            {
                lane.Rig.Colliders[i]._MonitorPoseSnap = true;
                lane.Rig.Colliders[i].RadiusRaw = 0.02f;
                lane.Rig.Colliders[i].RadiusTailScaleRaw = i == 0 ? 1f : 0.7f;
            }
            Time.frameCount += 60; // clear of any earlier Settle
            if (!InitializeJob(lane.Job, lane.Root, lane.Rig)) throw new InvalidOperationException("snap lane init failed");
            return lane;
        }

        private static void Next(ClockLane lane, float dt)
        {
            Time.frameCount++;
            lane.Tick(dt);
        }

        private const float Tiny = 0.002f, Whole = 1f / 60f;

        private static void CheckPoseSnapAccumulation(List<string> failures)
        {
            void Require(bool ok, string what) { if (!ok) failures.Add("snap:" + what); }

            // 0 -> 30 -> 60 degrees over zero-step frames: neither frame alone exceeds 45 degrees.
            foreach (bool limb in new[] { false, true })
            {
                var lane = SnapLane();
                void Turn(float angle)
                {
                    var q = Quaternion.AngleAxis(angle, Vector3.right);
                    if (limb) lane.Rig.Colliders[0].transform.rotation = q; else lane.Root.rotation = q;
                }
                Turn(30);
                Next(lane, Tiny);
                bool first = lane.Settles == 0 && lane.Plan.IsZeroStep;
                Turn(60);
                Next(lane, Tiny);
                Require(first && lane.ZeroStepSettles == 1 && lane.LastSnap == (limb ? L1Reason.ColliderRotation : L1Reason.RootRotation), "two-stage zeroStep limb=" + limb);
                Next(lane, Tiny);
                Require(lane.Settles == 1, "settle did not rebase limb=" + limb);
                lane.Job.Uninitialize();

                // The same motion with an integration after each stage is ordinary movement.
                lane = SnapLane();
                Turn(30);
                Next(lane, Whole);
                Turn(60);
                Next(lane, Whole);
                Require(lane.Settles == 0 && lane.LastSnap == L1Reason.None, "integrated stages misdetected limb=" + limb);
                lane.Job.Uninitialize();
            }

            // Two moves of 0.6 x the distance threshold.
            var move = SnapLane();
            move.Root.position = new Vector3(0.15f, 0, 0);
            Next(move, Tiny);
            bool quiet = move.Settles == 0;
            move.Root.position = new Vector3(0.30f, 0, 0);
            Next(move, Tiny);
            Require(quiet && move.Settles == 1 && move.LastSnap == L1Reason.RootMove, "two-stage move");
            move.Job.Uninitialize();

            // Ordinary motion at 240 fps: 1.5 m/s and 200 deg/s for two seconds.
            var walk = SnapLane();
            for (int f = 1; f <= 480; ++f)
            {
                walk.Root.position = new Vector3(1.5f * f / 240f, 0, 0);
                foreach (var c in walk.Rig.Colliders)
                {
                    c.transform.position = walk.Root.position + new Vector3(0, -0.2f, 0);
                    c.transform.rotation = Quaternion.AngleAxis(40f * Mathf.Sin(f / 240f * 5f), Vector3.right);
                }
                Next(walk, 1f / 240f);
            }
            Require(walk.Settles == 0, "ordinary motion misdetected " + walk.Settles + "/" + walk.LastSnap);
            walk.Job.Uninitialize();
        }

        private static void CheckPoseSnapColliders(List<string> failures)
        {
            void Require(bool ok, string what) { if (!ok) failures.Add("collider:" + what); }
            var far = new Vector3(0.5f, -0.2f, 0);

            // Equal ends: a flip is the same shape. Tapered ends: it is not.
            var lane = SnapLane();
            lane.Rig.Colliders[0].transform.rotation = Quaternion.AngleAxis(180, Vector3.right);
            Next(lane, Whole);
            bool equalQuiet = lane.Settles == 0 && lane.LastSnap == L1Reason.None;
            lane.Rig.Colliders[1].transform.rotation = Quaternion.AngleAxis(180, Vector3.right);
            Next(lane, Whole);
            Require(equalQuiet && lane.Settles == 1 && lane.LastSnap == L1Reason.ColliderRotation, "taper 180");
            lane.Job.Uninitialize();

            // Centre distance follows the root distance setting, including 0 = off.
            foreach (float distance in new[] { 0.25f, 0f })
                foreach (int index in new[] { 0, 1 })
                {
                    lane = SnapLane();
                    lane.RootDistance = distance;
                    lane.Rig.Colliders[index].transform.position = far;
                    if (distance == 0f) lane.Root.position = new Vector3(3, 0, 0);
                    Next(lane, Whole);
                    Require(distance > 0 ? lane.Settles == 1 && lane.LastSnap == L1Reason.ColliderMove : lane.Settles == 0,
                        "centre distance=" + distance + " index=" + index);
                    lane.Job.Uninitialize();
                }

            // The first active sample only sets the baseline, both for the group switch and for the component.
            foreach (bool group in new[] { true, false })
                foreach (float dt in new[] { Whole, Tiny })
                {
                    lane = SnapLane();
                    var col = lane.Rig.Colliders[0];
                    void Enable(bool on)
                    {
                        if (group) lane.Job.UpdateColliderParams(0, 0.02f, 0.15f, 0.3f, false, SPCRJointDynamicsCollider.ColliderForce.Off, on);
                        else col.isActiveAndEnabled = on;
                    }
                    Enable(false);
                    Next(lane, dt);
                    col.transform.position = far;
                    col.transform.rotation = Quaternion.AngleAxis(80, Vector3.right);
                    Next(lane, dt);
                    Enable(true);
                    Next(lane, dt);
                    bool quiet = lane.Settles == 0;
                    col.transform.rotation = Quaternion.identity;
                    Next(lane, dt);
                    Require(quiet && lane.Settles == 1 && lane.LastSnap == L1Reason.ColliderRotation, "first activation group=" + group + " dt=" + dt);
                    lane.Job.Uninitialize();
                }

            // A body refit moves the proxies: rebasing hides that, and nothing but that.
            foreach (bool refresh in new[] { true, false })
            {
                lane = SnapLane();
                lane.Rig.Colliders[0].transform.position = far;
                if (refresh) lane.Job.RefreshPoseSnapColliderBaselines();
                Next(lane, Whole);
                Require(lane.Settles == (refresh ? 0 : 1), "refit rebase=" + refresh);
                lane.Job.Uninitialize();
            }
            lane = SnapLane();
            lane.Root.position = new Vector3(1, 0, 0);
            lane.Job.RefreshPoseSnapColliderBaselines();
            Next(lane, Whole);
            Require(lane.Settles == 1 && lane.LastSnap == L1Reason.RootMove, "refit must not rebase the root");

            // The baseline follows the collider count of each initialization and is released with the Job.
            bool sized = lane.Job.PoseSnapBaselineCount == 2;
            var bigger = CreateSkirtRig(5, 0.015f, true, chainCount: 4, depth: 3);
            sized &= InitializeJob(lane.Job, lane.Root, bigger) && lane.Job.PoseSnapBaselineCount == 5;
            lane.Job.Uninitialize();
            sized &= lane.Job.PoseSnapBaselineCount == 0 && !lane.Job.DetectPoseSnap(lane.Root, 0.1f, 1f, 1f, true, out L1Reason _);
            Require(sized, "baseline size and release");
        }

        private static void CheckPoseSnapCooldownAndReset(List<string> failures)
        {
            void Require(bool ok, string what) { if (!ok) failures.Add("cooldown:" + what); }
            var lane = SnapLane();
            Time.frameCount++;
            lane.Job.Settle(lane.Root, 1, 0f, 0.82f, 1f / 120f, true, 1f, 2, 0.35f);
            float settled = lane.Job.LastSettleTime;
            int frame = Time.frameCount;
            lane.Root.position = new Vector3(1, 0, 0);
            Time.frameCount = frame + 20; // 0.333 s
            bool before = lane.Job.DetectPoseSnap(lane.Root, 0.25f, 45f, 45f, false, out L1Reason cooling);
            bool old = lane.Job.DetectPoseSnap(lane.Root, 0.25f, 45f, 45f, out L1Reason same);
            bool bypass = lane.Job.DetectPoseSnap(lane.Root, 0.25f, 45f, 45f, true, out L1Reason forced);
            Time.frameCount = frame + 22; // 0.367 s
            bool after = lane.Job.DetectPoseSnap(lane.Root, 0.25f, 45f, 45f, false, out L1Reason moved);
            Require(!before && cooling == L1Reason.Cooldown && !old && same == L1Reason.Cooldown && bypass && forced == L1Reason.RootMove &&
                after && moved == L1Reason.RootMove && lane.Job.LastSettleTime == settled, "0.35 s sides and bypass");

            // Reset takes over the new pose: no snap and no leftover velocity afterwards.
            for (int f = 0; f < 60; ++f) { lane.Wind = new Vector3(6, 0, 0); lane.AutoSettle = false; Next(lane, Whole); }
            lane.Wind = Vector3.zero;
            var jump = new Vector3(2, 0, 0);
            lane.Root.position += jump;
            for (int i = 0; i < lane.Rig.PointTransforms.Length; ++i) lane.Rig.PointTransforms[i].position = lane.Rig.InitialPositions[i] + lane.Root.position;
            lane.Job.Reset(lane.Rig.Table, new SPCRJointDynamicsJob.GrabPinR[SPCRJointDynamicsJob.MaxGrabPins]);
            bool clean = !lane.Job.DetectPoseSnap(lane.Root, 0.25f, 45f, 45f, true, out L1Reason none) && none == L1Reason.None;
            var a = default(SPCRJointDynamicsJob.FrameSnapshot);
            var b = default(SPCRJointDynamicsJob.FrameSnapshot);
            lane.Job.CaptureSnapshot(ref a);
            lane.Rest = 0;
            lane.AutoSettle = true;
            Next(lane, Whole);
            lane.Job.CaptureSnapshot(ref b);
            float worst = 0;
            for (int i = 0; i < a.Points.Length; ++i) worst = Mathf.Max(worst, (b.Points[i].Current - a.Points[i].Current).magnitude);
            Require(clean && lane.Settles == 0 && b.NanResetCount == 0 && worst < 0.02f, "after reset moved=" + worst);

            // Reset and Settle keep the wave phase; only the explicit call clears it.
            lane.FakeWave = true;
            Next(lane, Whole);
            float phase = lane.Job.FakeWaveCounter;
            lane.Job.Settle(lane.Root, 1, 0f, 0.82f, 1f / 120f, true, 1f, 2, 0.35f);
            lane.Job.Reset(lane.Rig.Table, new SPCRJointDynamicsJob.GrabPinR[SPCRJointDynamicsJob.MaxGrabPins]);
            bool kept = phase > 0 && lane.Job.FakeWaveCounter == phase;
            lane.Job.ResetFakeWaveCounter();
            Require(kept && lane.Job.FakeWaveCounter == 0, "fake wave phase");
            lane.Job.Uninitialize();
        }
    }
}
