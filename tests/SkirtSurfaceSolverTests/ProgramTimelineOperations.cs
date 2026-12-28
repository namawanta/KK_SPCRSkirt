using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using HarmonyLib;
using KKAPI.Studio.SaveLoad;
using SPCRSkirt.Core;
using SPCRSkirt.Timeline;
using Studio;
using Fake = FakeStudioTimeline;
using Op = SPCRSkirt.Timeline.SkirtTimelineOperation;
using Time = UnityEngine.Time;

internal static partial class Program
{
    /// <summary>af7 / Wave 3A-2B: product hooks, runtime clock and per-controller consumption, driven through a fake Timeline.</summary>
    private static void TestTimelineOperationsAf7()
    {
        _afChecks = 0;
        Af7.DllSignatures();
        Af7.DurationIsolation();
        Af7.CyclicPolling();
        Af7.HooksInstalled();
        Af7.StopVersusPause();
        Af7.SeekSequences();
        Af7.PausedClockAndDelay();
        Af7.Autoplay();
        Af7.FrameSteps();
        Af7.Scrub();
        Af7.LateArrival();
        Af7.DegradedMode();
        Af7.Controllers();
        Af7.Ownership();
        Af7.StopReproduction();
        Af7.ResetTogether();
        Af7.Recheck();
        Af7.ManualSettleOff();
        Af7.SessionsAndScenes();
        Af7.Allocations();
        Af7.SourceContracts();
        Console.WriteLine("af7 checks=" + _afChecks);
    }

    private static class Af7
    {
        private const float Dt = 1f / 60f;
        private const TimelinePlaybackState Playing = TimelinePlaybackState.Playing, Stopped = TimelinePlaybackState.Stopped;

        /// <summary>
        /// One controller frame around the shared logic, in the order of ExecuteSimulation (pinned by af7-controller-order).
        /// Only the Job is replaced: Snap says whether the pose moved beyond the threshold since the last settle.
        /// </summary>
        private sealed class Lane
        {
            public SkirtTimelineConsumer Timeline;
            public SkirtWarpState Warp;
            public float Rest, Delay, Scale = 1f, BlendRatio, CollisionScale = .3f, FakeWave = 5f, Integrated;
            public bool Paused, Fk, Snap, Auto = true, Cooling;
            public int Stops, Seeks, Warps, Snaps, Rechecks, Resets, Duplicates;
            public float SettledCollisionScale, SettledWave;
            public SkirtTimelineDecision Last;
            public int Settles => Stops + Seeks + Warps + Snaps;

            public Lane() { Timeline.Bind(SpcrSkirtTimeline.OperationSnapshot); }

            private void ApplyStopBaseline()
            {
                FakeWave = 0;
                CollisionScale = SkirtTimelineArbitration.StopCollisionScale(BlendRatio, .5f);
            }

            private void Settle(L1Reason reason)
            {
                var follow = Timeline.ClassifySettle(reason);
                if (follow == L1SettleFollowUp.PostActionRecheck) Rechecks++;
                if (follow == L1SettleFollowUp.Duplicate) Duplicates++;
                SettledCollisionScale = CollisionScale;
                SettledWave = FakeWave;
                Rest = 0;
                Warp.Clear();
                Snap = false;
                Cooling = true;
            }

            public void Reset(SkirtTimelineOperationSnapshot ops)
            {
                if (Timeline.ConsumeWithReset(ops, Auto)) ApplyStopBaseline();
                Rest = Delay = 0;
                Warp.Clear();
                Snap = false;
                Resets++;
            }

            public void Run(float dt = Dt) => Run(SpcrSkirtTimeline.OperationSnapshot, dt);

            public void Run(SkirtTimelineOperationSnapshot ops, float dt = Dt)
            {
                Last = default;
                if (Fk) return;
                var input = SkirtStepClock.Accept(dt, Scale, .05f, Paused, true, 0);
                if (Delay > 0)
                {
                    Delay -= input.Accepted;
                    if (Delay <= 0) Reset(ops);
                    return;
                }
                Last = Timeline.Resolve(ops, input.UserPaused, input.ClockStopped, Auto);
                if (Last.Action == SkirtTimelineAction.SettleStop)
                {
                    ApplyStopBaseline();
                    Settle(L1Reason.Seek);
                    Stops++;
                    return;
                }
                if (Last.DropRest) Rest = 0;
                var plan = SkirtStepClock.Plan(input, Rest, 60, 2, 2);
                Rest = plan.NextRest;
                switch (SkirtTimelineArbitration.ResolveAction(plan, Warp, Auto, Last))
                {
                    case SkirtStepAction.SettleWarp: Settle(L1Reason.Warp); Warps++; return;
                    case SkirtStepAction.SettleSeek: Settle(L1Reason.Seek); Seeks++; return;
                    case SkirtStepAction.CheckPoseSnap:
                        if (Snap && (!Cooling || Last.BypassCooldown)) { Settle(L1Reason.RootMove); Snaps++; return; }
                        break;
                }
                if (!plan.HasIntegration) return;
                Integrated += plan.ProcTime;
                FakeWave += plan.ProcTime;
                Snap = false; // integration follows the pose and re-bases the detector
            }
        }

        /// <summary>Starts from a clean scene, stopped at <paramref name="at"/>, with one consumed observation as the baseline.</summary>
        private static Lane Begin(float at = 0f, bool playing = false, float length = 10f)
        {
            Harmony.Active = true;
            UnityEngine.Input.Held = false;
            Fake.Interpolating = null;
            Fake.Playing = false;
            Fake.Length = length;
            Fake.Rate = 60f;
            Fake.Now = at;
            SpcrSkirtTimeline.OnSceneChanged();
            if (playing) Fake.Hooked("Play");
            Observe();
            Observe(); // the first scene frame only sets the baseline; Play itself is consumed here
            return new Lane();
        }

        private static SkirtPlaybackObservation Observe(float dt = 0f)
        {
            Fake.Advance(dt);
            return SpcrSkirtTimeline.ObserveRuntimeClock();
        }

        private static void Frame(params Lane[] lanes)
        {
            Observe(Dt);
            foreach (var lane in lanes) lane.Run();
        }

        private static void Seek(float t) => Fake.Hooked("SeekPlaybackTime", t);
        private static void Grid(float t) => Fake.Hooked("OnGridTopMouse", t);
        private static SkirtTimelineOperationSnapshot Ops => SpcrSkirtTimeline.OperationSnapshot;

        // ---- Timeline.dll and getters ----------------------------------------------------------

        public static void DllSignatures()
        {
            string root = Path.GetDirectoryName(CleanupRepoFile("Directory.Build.props"));
            Signatures("KKS", Environment.GetEnvironmentVariable("KKS_TIMELINE_DLL") ?? Path.Combine(root, "../kks/BepInEx/plugins/Timeline.dll"));
            Signatures("KK", Environment.GetEnvironmentVariable("KK_TIMELINE_DLL") ?? "E:/koikatsu/BepInEx/plugins/Timeline.dll");
        }

        private static void Signatures(string game, string path)
        {
            if (!File.Exists(path))
            {
                Console.WriteLine("NOT MEASURED af7-timeline-dll-" + game + "-hook-signatures :: set " + game + "_TIMELINE_DLL");
                return;
            }
            var found = new List<string>();
            using (var pe = new PEReader(File.OpenRead(path)))
            {
                var md = pe.GetMetadataReader();
                foreach (var th in md.TypeDefinitions)
                {
                    var type = md.GetTypeDefinition(th);
                    if (md.GetString(type.Namespace) != "Timeline" || md.GetString(type.Name) != "Timeline") continue;
                    foreach (var mh in type.GetMethods())
                    {
                        var m = md.GetMethodDefinition(mh);
                        bool isStatic = (m.Attributes & System.Reflection.MethodAttributes.Static) != 0;
                        bool isPublic = (m.Attributes & System.Reflection.MethodAttributes.MemberAccessMask) == System.Reflection.MethodAttributes.Public;
                        byte[] sig = md.GetBlobBytes(m.Signature);
                        string shape = sig[1] + ":" + (SignatureTypeCode)sig[2] + (sig[1] == 1 && sig.Length == 4 ? ":" + (SignatureTypeCode)sig[3] : "");
                        found.Add((isPublic ? "public " : "private ") + (isStatic ? "static " : "instance ") + md.GetString(m.Name) + " " + shape);
                    }
                }
            }
            bool ok = found.Contains("public static get_duration 0:Single");
            foreach (string name in new[] { "Stop", "Play", "Pause", "NextFrame", "PreviousFrame" }) ok &= found.Contains("public static " + name + " 0:Void");
            foreach (string name in new[] { "SeekPlaybackTime", "ApplyPlaybackTime" }) ok &= found.Contains("private instance " + name + " 1:Void:Single");
            ok &= found.FindAll(f => f.StartsWith("private instance OnGridTopMouse 1:Void")).Count == 1;
            Af("af7-timeline-dll-" + game + "-hook-signatures", ok);
        }

        private static string CleanupRepoFile(string name)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, name))) dir = dir.Parent;
            return Path.Combine(dir.FullName, name);
        }

        private static class NoDuration { public static float playbackTime => 3f; public static bool isPlaying => true; }
        private static class WrongDuration { public static float playbackTime => 3f; public static bool isPlaying => true; public static double duration => 9; }
        private static class ThrowingDuration
        {
            public static int Calls;
            public static float playbackTime => 3f;
            public static bool isPlaying => true;
            public static float duration { get { Calls++; throw new NullReferenceException(); } }
        }
        private static class OddDuration
        {
            public static float Value;
            public static float playbackTime => 3f;
            public static bool isPlaying => true;
            public static float duration => Value;
        }

        public static void DurationIsolation()
        {
            bool ok = true;
            foreach (Type type in new[] { typeof(NoDuration), typeof(WrongDuration), typeof(ThrowingDuration) })
            {
                var clock = new SkirtTimelineClock();
                ok &= clock.Prepare(() => type);
                for (int i = 0; i < 50; i++)
                    ok &= clock.ReadDuration() == 0f && clock.Read(out float t) == Playing && t == 3f && clock.ReadState() == Playing;
                ok &= clock.IsReady && clock.Error == null && clock.DurationError != null;
            }
            Af("af7-duration-failure-keeps-both-getters-and-is-not-retried", ok && ThrowingDuration.Calls == 1, "calls=" + ThrowingDuration.Calls);

            var odd = new SkirtTimelineClock();
            odd.Prepare(() => typeof(OddDuration));
            bool sane = true;
            foreach (float v in new[] { 0f, -1f, float.NaN, float.PositiveInfinity }) { OddDuration.Value = v; sane &= odd.ReadDuration() == 0f; }
            OddDuration.Value = 7f;
            Af("af7-duration-non-positive-and-non-finite-read-as-zero", sane && odd.ReadDuration() == 7f && odd.DurationError == null);
        }

        // ---- polling ---------------------------------------------------------------------------

        private static SkirtPlaybackObservation Pair(TimelinePlaybackState a, float t0, float g0, TimelinePlaybackState b, float t1, float g1,
            float length = 10f, float nextLength = -1f, bool toggled = false)
        {
            var m = new SkirtPlaybackMonitor();
            m.Observe(a, t0, length, g0, false);
            return m.Observe(b, t1, nextLength < 0 ? length : nextLength, g1, toggled);
        }

        public static void CyclicPolling()
        {
            const PlaybackDiscontinuity None = PlaybackDiscontinuity.None, Wrap = PlaybackDiscontinuity.LoopWrap,
                Back = PlaybackDiscontinuity.JumpBackward, Forward = PlaybackDiscontinuity.JumpForward;
            var laps = Pair(Playing, .2f, 5f, Playing, .3f, 7.1f, 1f);
            var edge = Pair(Playing, .99f, 5f, Playing, .01f, 5.02f, 1f);
            var lost = Pair(Playing, .2f, 5f, Playing, .6f, 7.1f, 1f);
            Af("af7-poll-multi-lap-and-period-edge-are-natural-wraps", laps.Kind == Wrap && laps.Residual == 0 && edge.Kind == Wrap && edge.Residual == 0 &&
                lost.Residual > .29 && lost.Kind == Forward);

            var tiny = new SkirtPlaybackMonitor();
            bool quiet = true;
            for (int i = 0; i < 300; i++) quiet &= tiny.Observe(Playing, i * Dt % .01f, .01f, i * Dt, false).Kind == None;
            Af("af7-poll-unresolvable-period-only-rebuilds-baseline", quiet);

            bool rebuilt = true;
            foreach (var seen in new[]
            {
                Pair(Playing, 9f, 5f, Playing, 1f, 5.02f, 10f, 4f),            // duration changed
                Pair(Playing, 9f, 5f, Playing, 1f, 5.02f, 0f),                 // duration is 0 or unavailable
                Pair(Playing, 9f, 5f, Playing, 1f, 5.02f, float.NaN, float.NaN),
                Pair(Playing, 9f, 5f, Playing, 1f, 4.9f)                       // game time went backwards
            }) rebuilt &= seen.Known && seen.Kind == None && seen.Residual == 0 && !seen.Wrapped;
            Af("af7-poll-invalid-comparisons-rebuild-baseline", rebuilt);

            var ahead = Pair(Playing, 2f, 5f, Playing, 6f, 5.016f);
            var behind = Pair(Playing, 6f, 5f, Playing, 2f, 5.016f);
            var frozen = Pair(Playing, 2f, 5f, Playing, 2f, 5.1f);
            Af("af7-poll-residual-checked-in-both-directions", ahead.Kind == Forward && behind.Kind == Back && frozen.Kind == Back && frozen.Residual < -.09);

            var pause = Pair(Playing, 2f, 5f, Stopped, 2.01f, 5.016f);
            var halt = Pair(Playing, 8f, 5f, Stopped, 0f, 5.016f);
            var resume = Pair(Stopped, 2f, 5f, Playing, 2.4f, 5.5f);
            var moved = Pair(Stopped, 2f, 5f, Playing, 6f, 5.5f);
            var toggle = Pair(Playing, 2f, 5f, Playing, 2.1f, 5.5f, toggled: true);
            Af("af7-poll-state-changes-allow-only-partial-progress", pause.Kind == PlaybackDiscontinuity.StopTransition && pause.Residual == 0 &&
                halt.Kind == PlaybackDiscontinuity.StopTransition && Math.Abs(halt.Residual) > 1 && resume.Kind == None && moved.Kind == Forward && toggle.Kind == None);

            var up = new SkirtPlaybackMonitor();
            int wraps = 0, jumps = 0;
            for (int i = 0; i < 7200; i++)
            {
                float now = (float)(36000.0 + i / 144.0);
                var seen = up.Observe(Playing, (now - 35990f) % 5f, 5f, now, false);
                if (seen.Wrapped) wraps++;
                if (seen.Residual != 0) jumps++;
            }
            Af("af7-poll-36000s-uptime-no-false-jump", jumps == 0 && wraps >= 9 && wraps <= 20, $"wraps={wraps} jumps={jumps}");
        }

        // ---- operations ------------------------------------------------------------------------

        public static void HooksInstalled()
        {
            bool all = true;
            foreach (string name in new[] { "Stop", "Play", "Pause", "NextFrame", "PreviousFrame", "SeekPlaybackTime", "ApplyPlaybackTime", "OnGridTopMouse" })
                all &= Harmony.Patches.TryGetValue(name, out var p) && p.Prefix != null && p.Postfix.Name == "AfterOperation" && p.Finalizer.Name == "EndOperation";
            Af("af7-hooks-installed-with-prefix-postfix-finalizer", all && Harmony.Patches.Count == 8 && SpcrSkirtTimeline.PlaybackClockStatus == "ready hooks=ready",
                SpcrSkirtTimeline.PlaybackClockStatus);
        }

        public static void StopVersusPause()
        {
            var lane = Begin();
            for (int i = 0; i < 10; i++) Frame(lane);
            bool idle = lane.Settles == 0 && Ops.LatestActionSeq == 0;
            Fake.Hooked("Stop");
            Frame(lane);
            bool again = lane.Stops == 1 && Ops.LatestKind == Op.Stop && Ops.StartTime == 0 && Ops.TargetTime == 0;
            for (int i = 0; i < 10; i++) Frame(lane);
            Af("af7-stopped-zero-to-zero-idle-vs-explicit-stop", idle && again && lane.Settles == 1);

            lane = Begin(.003f, playing: true);
            Fake.Hooked("Stop");
            Frame(lane);
            Af("af7-playing-3ms-stop-is-not-hidden-by-tolerance", lane.Stops == 1 && Ops.LatestStopTargetTime == 0f);

            lane = Begin(2f, playing: true);
            for (int i = 0; i < 5; i++) Frame(lane);
            float rest = lane.Rest = .004f, integrated = lane.Integrated;
            lane.Warp = default;
            Fake.Advance(Dt);
            Fake.Hooked("Pause");
            SpcrSkirtTimeline.ObserveRuntimeClock();
            lane.Run(0.001f);
            Af("af7-pause-after-progress-does-nothing", lane.Settles == 0 && !lane.Last.DropRest && !lane.Last.BypassCooldown && !lane.Last.Consumed &&
                lane.Rest == (float)(rest + .001f) && lane.Integrated == integrated && Ops.LatestKind == Op.Pause);

            lane = Begin(8f, playing: true);
            Fake.Hooked("Play"); // toggles to Pause
            Frame(lane);
            Af("af7-play-toggle-is-recorded-once-as-pause", Ops.LatestKind == Op.Pause && lane.Settles == 0 && !Fake.Playing);
        }

        public static void SeekSequences()
        {
            var lane = Begin(6f, playing: true);
            Seek(2f);
            Fake.Hooked("Pause");
            Frame(lane);
            Frame(lane);
            Af("af7-seek-then-pause-settles-the-seek-once", lane.Seeks == 1 && lane.Settles == 1);

            lane = Begin(1f);
            Seek(8f);
            Fake.Hooked("Play");
            Frame(lane);
            for (int i = 0; i < 5; i++) Frame(lane);
            Af("af7-stopped-seek-then-play-settles-once", lane.Seeks == 1 && lane.Settles == 1 && Fake.Playing);

            lane = Begin(8f, playing: true);
            Fake.Hooked("Stop");
            Fake.Hooked("Play");
            Frame(lane);
            bool kept = lane.Stops == 1 && Ops.LatestKind == Op.Play && Ops.LatestStopSeq > 0 && Ops.LatestActionSeq > Ops.LatestStopSeq;
            for (int i = 0; i < 5; i++) Frame(lane);
            Af("af7-stop-then-play-in-one-cycle-keeps-stop", kept && lane.Settles == 1);

            lane = Begin(8f, playing: true);
            Fake.Hooked("Stop");
            Seek(5f);
            Frame(lane);
            Frame(lane);
            Af("af7-stop-then-seek-initialises-once-at-latest", lane.Stops == 1 && lane.Settles == 1 && Ops.TargetTime == 5f && Ops.LatestStopTargetTime == 0f && Ops.StartTime == 8f);

            lane = Begin(5f);
            Seek(5f);
            Frame(lane);
            bool same = Ops.LatestActionSeq == 0;
            Seek(5.05f);
            lane.Rest = .004f;
            lane.Cooling = lane.Snap = true;
            Observe(Dt);
            lane.Run();
            Af("af7-same-value-seek-ignored-small-seek-delegates-to-pose", same && lane.Seeks == 0 && lane.Snaps == 1 && lane.Last.DropRest && lane.Last.BypassCooldown);

            bool symmetric = true;
            foreach (float target in new[] { 4.89f, 5.11f, 4.91f, 5.09f })
            {
                lane = Begin(5f);
                Seek(target);
                Frame(lane);
                symmetric &= lane.Seeks == (Math.Abs(target - 5f) >= .1f ? 1 : 0) && lane.Last.Consumed;
            }
            Af("af7-single-seek-boundary-is-symmetric-at-100ms", symmetric);

            lane = Begin(1f);
            lane.Warp.Request();
            Seek(8f);
            Frame(lane);
            for (int i = 0; i < 3; i++) Frame(lane);
            Af("af7-warp-and-seek-share-one-settle", lane.Warps == 1 && lane.Settles == 1 && lane.Duplicates == 0);
        }

        public static void PausedClockAndDelay()
        {
            var lane = Begin(4f);
            lane.Scale = 0f;
            lane.Rest = .003f;
            Seek(8f);
            Frame(lane);
            bool held = lane.Settles == 0 && lane.Rest == .003f;
            Fake.Hooked("Stop");
            Frame(lane);
            bool immediate = lane.Stops == 1 && lane.Integrated == 0;
            Frame(lane);
            Af("af7-stopped-clock-runs-stop-immediately-and-holds-seek", held && immediate && lane.Settles == 1);

            lane = Begin(4f);
            lane.Paused = true;
            lane.Rest = .003f;
            Fake.Hooked("Stop");
            for (int i = 0; i < 5; i++) Frame(lane);
            held = lane.Settles == 0 && lane.Rest == .003f && lane.Timeline.HasPendingStop(Ops);
            lane.Paused = false;
            for (int i = 0; i < 5; i++) Frame(lane);
            Af("af7-user-pause-holds-stop-until-resume", held && lane.Stops == 1 && lane.Settles == 1 && !lane.Timeline.HasPendingStop(Ops));

            lane = Begin(4f);
            lane.Fk = true;
            Fake.Hooked("Stop");
            Frame(lane);
            Fake.Hooked("Play");
            for (int i = 0; i < 5; i++) Frame(lane);
            bool overwritten = Ops.LatestKind == Op.Play && lane.Timeline.HasPendingStop(Ops);
            lane.Fk = false;
            lane.Timeline.Bind(Ops); // re-initialisation of the same controller must not drop the pending Stop
            for (int i = 0; i < 5; i++) Frame(lane);
            Af("af7-fk-stop-then-play-next-cycle-restores-stop", overwritten && lane.Stops == 1 && lane.Settles == 1);

            lane = Begin(4f);
            lane.Delay = 5 * Dt;
            Fake.Hooked("Stop");
            Frame(lane);
            Fake.Hooked("Play");
            Frame(lane);
            overwritten = lane.Timeline.HasPendingStop(Ops) && lane.Resets == 0;
            for (int i = 0; i < 8; i++) Frame(lane);
            Af("af7-delay-stop-then-play-consumed-by-reset", overwritten && lane.Resets == 1 && lane.Settles == 0 && lane.CollisionScale == 1f &&
                !lane.Timeline.HasPendingStop(Ops));
        }

        public static void Autoplay()
        {
            // SceneLoad runs 20 frames after the scene event: Yes = Stop + Play, No = Stop, Ignore = interpolation only.
            foreach (string mode in new[] { "Yes", "No", "Ignore" })
            {
                var lane = Begin(7f, playing: true);
                Fake.Hooked("Stop");
                var scene = new SpcrSkirtSceneController();
                scene.Load(SceneOperationKind.Load, null, null);
                int generation = Ops.SceneGeneration;
                bool dropped = Ops.LatestStopSeq == 0;
                for (int i = 0; i < 20; i++) Frame(lane);
                dropped &= lane.Settles == 0;
                if (mode != "Ignore") Fake.Hooked("Stop");
                if (mode == "Yes") Fake.Hooked("Play");
                for (int i = 0; i < 3; i++) Frame(lane);
                Af("af7-autoplay-" + mode.ToLowerInvariant() + "-in-new-scene-generation", dropped && lane.Stops == (mode == "Ignore" ? 0 : 1) &&
                    lane.Settles == lane.Stops && lane.Timeline.SceneGeneration == generation && Fake.Playing == (mode == "Yes"));
            }
        }

        public static void FrameSteps()
        {
            foreach (float rate in new[] { 8f, 10f, 24f, 60f })
            {
                var lane = Begin(5f);
                Fake.Rate = rate;
                bool ok = true;
                foreach (string name in new[] { "NextFrame", "PreviousFrame" })
                {
                    long before = Ops.LatestActionSeq;
                    lane.Rest = .003f;
                    lane.Cooling = true;
                    Fake.Hooked(name);
                    Observe();
                    lane.Run(.001f);
                    // One record per step (the inner SeekPlaybackTime is not a second one), never a forced settle.
                    ok &= (before == 0 || Ops.LatestActionSeq == before + 1) && Ops.LatestKind == Op.Step && lane.Settles == 0 && lane.Last.BypassCooldown &&
                        !lane.Last.DropRest && lane.Rest == .003f + .001f;
                }
                lane.Snap = lane.Cooling = true;
                Fake.Hooked("NextFrame");
                Observe();
                lane.Run(.001f);
                Af("af7-frame-step-" + rate + "hz-bypasses-cooldown-without-forced-settle", ok && lane.Snaps == 1 && lane.Seeks == 0, $"ok={ok} snaps={lane.Snaps} seeks={lane.Seeks} rest={lane.Rest:R} last={lane.Last.BypassCooldown}/{lane.Last.DropRest} kind={Ops.LatestKind}");
            }

            var held = Begin(1f);
            for (int i = 0; i < 288; i++)
            {
                Fake.Hooked("NextFrame");
                Observe(1f / 144f);
                held.Run(1f / 144f);
            }
            Af("af7-repeated-steps-at-144fps-still-integrate", Math.Abs(held.Integrated - 2f) < .02f && held.Settles == 0, "integrated=" + held.Integrated);

            bool wide = true;
            foreach (string name in new[] { "NextFrame", "PreviousFrame" })
            {
                var lane = Begin(10f);
                Fake.Rate = 8f;
                Fake.Hooked(name);
                Frame(lane);
                wide &= lane.Seeks == 1 && Fake.Now < .2f;
            }
            var near = Begin(9.95f);
            Fake.Rate = 8f;
            Fake.Hooked("NextFrame"); // clamped to the end: an ordinary short step
            Frame(near);
            Af("af7-step-from-end-wraps-as-wide-move", wide && near.Seeks == 0 && Fake.Now == 10f);

            var unknown = new SkirtTimelineOperationMonitor();
            bool fallback = true;
            foreach (var c in new[] { (SkirtTimelineHook.NextFrame, 10f, .125f, true), (SkirtTimelineHook.NextFrame, 5f, 5.125f, false),
                (SkirtTimelineHook.PreviousFrame, 10f, 0f, true), (SkirtTimelineHook.PreviousFrame, 5f, 4.875f, false) })
            {
                long jump = unknown.Snapshot.LatestJumpSeq;
                var scope = unknown.Enter(c.Item1, Stopped, c.Item2, 0f);
                unknown.Complete(scope, c.Item3);
                unknown.Exit(scope);
                unknown.Observe(Stopped, c.Item3, 0f, 1f, false);
                fallback &= unknown.Snapshot.LatestJumpSeq > jump == c.Item4;
            }
            Af("af7-wide-step-detected-without-duration", fallback);
        }

        public static void Scrub()
        {
            var lane = Begin(1f);
            UnityEngine.Input.Held = true;
            Grid(5f);
            lane.Rest = .004f;
            Frame(lane);
            bool lead = lane.Seeks == 1 && Ops.ScrubActive && lane.Timeline.ScrubActive;
            for (int i = 1; i <= 20; i++)
            {
                Grid(5f + i * .15f);
                lane.Snap = true;
                lane.Cooling = false;
                Frame(lane);
            }
            bool suppressed = lane.Settles == 1 && lane.Integrated > .2f; // root following and integration continue
            for (int i = 0; i < 30; i++) Frame(lane); // the pointer rests while still held
            bool still = lane.Settles == 1 && Ops.ScrubActive;
            Grid(3f);
            Frame(lane);
            still &= lane.Settles == 1;
            UnityEngine.Input.Held = false;
            Grid(3f); // onEndDrag repeats the same position
            Frame(lane);
            bool final = lane.Seeks == 2 && lane.Settles == 2 && !Ops.ScrubActive;
            for (int i = 0; i < 5; i++) Frame(lane);
            Af("af7-scrub-lead-suppress-rest-and-final", lead && suppressed && still && final && lane.Settles == 2 && lane.Duplicates == 0,
                $"lead={lead} suppressed={suppressed} still={still} final={final} settles={lane.Settles}");

            lane = Begin(1f);
            UnityEngine.Input.Held = true;
            Grid(5f);
            Frame(lane);
            for (int i = 0; i < 10; i++) Frame(lane);
            UnityEngine.Input.Held = false;
            for (int i = 0; i < 5; i++) Frame(lane);
            Af("af7-single-grid-click-settles-once", lane.Seeks == 1 && lane.Settles == 1);

            lane = Begin(1f);
            UnityEngine.Input.Held = true;
            Grid(5f);
            Frame(lane);
            lane.Snap = true; // the pose arrives one frame late while the pointer rests
            Frame(lane);
            bool corrected = lane.Snaps == 1 && lane.Rechecks == 1;
            lane.Snap = true;
            lane.Cooling = false;
            Frame(lane);
            Af("af7-held-click-corrects-late-pose-once", corrected && lane.Settles == 2);

            lane = Begin(1f);
            Grid(5f); // pressed and released within one frame
            Frame(lane);
            Frame(lane);
            Af("af7-same-frame-click-settles-once", lane.Seeks == 1 && lane.Settles == 1 && !Ops.ScrubActive);

            lane = Begin(1f);
            UnityEngine.Input.Held = true;
            for (int i = 1; i <= 40; i++) { Grid(1f + i * .01f); Frame(lane); }
            bool slow = lane.Seeks == 1;
            UnityEngine.Input.Held = false;
            Frame(lane);
            Frame(lane);
            Af("af7-slow-drag-has-one-lead-and-one-final", slow && lane.Seeks == 2 && lane.Settles == 2);

            lane = Begin(1f);
            UnityEngine.Input.Held = true;
            Grid(1.02f);
            lane.Snap = lane.Cooling = true;
            Observe(); lane.Run(.001f);
            bool wait = lane.Settles == 0;
            UnityEngine.Input.Held = false;
            Observe(); lane.Run(.001f);
            Af("af7-tiny-drag-checks-pose-only-on-release", wait && lane.Snaps == 1 && lane.Seeks == 0);

            lane = Begin(1f);
            UnityEngine.Input.Held = true;
            Grid(5f);
            Frame(lane);
            Grid(6f);
            Fake.Hooked("Stop");
            Frame(lane);
            Af("af7-stop-is-never-suppressed-by-scrub", lane.Stops == 1 && lane.Settles == 2 && !Ops.ScrubActive);

            // Sources without a pointer end after one cycle without any operation.
            lane = Begin(1f);
            for (int i = 0; i < 10; i++) { Seek(2f + i * .5f); Frame(lane); }
            bool running = lane.Seeks == 1 && Ops.ScrubActive;
            Frame(lane);
            Af("af7-continuous-seek-without-pointer-ends-after-one-idle-cycle", running && lane.Seeks == 2 && lane.Settles == 2 && !Ops.ScrubActive);

            int reads = UnityEngine.Input.Reads;
            for (int i = 0; i < 100; i++) Frame(lane);
            Af("af7-pointer-is-polled-only-while-scrubbing", UnityEngine.Input.Reads == reads);
        }

        public static void LateArrival()
        {
            // VideoExport: Stop -> Play -> WaitForEndOfFrame -> Stop. The last Stop arrives after the runner of the same frame.
            var lane = Begin(6f, playing: true);
            Fake.Advance(Dt);
            Fake.Hooked("Stop");
            Fake.Hooked("Play");
            SpcrSkirtTimeline.ObserveRuntimeClock();
            lane.Run();
            Fake.Hooked("Stop");
            bool notYet = lane.Stops == 1 && !lane.Timeline.HasPendingStop(Ops);
            Frame(lane);
            bool recovered = lane.Stops == 2;
            for (int i = 0; i < 60; i++) Frame(lane);
            Fake.Hooked("Play");
            for (int i = 0; i < 10; i++) Frame(lane);
            Af("af7-end-of-frame-stop-recovered-next-cycle", notYet && recovered && lane.Settles == 2 && !lane.Timeline.HasPendingStop(Ops));
        }

        public static void DegradedMode()
        {
            var lane = Begin(8f, playing: true);
            Harmony.Active = false;
            for (int i = 0; i < 3; i++) Frame(lane);
            Fake.Hooked("Stop");
            Frame(lane);
            bool estimated = lane.Stops == 0 && lane.Seeks == 1 && Ops.LatestStopSeq == 0 && Ops.LatestKind == Op.Estimated;
            for (int i = 0; i < 3; i++) Frame(lane);
            Fake.Hooked("Stop"); // 0 -> 0 cannot be seen
            for (int i = 0; i < 3; i++) Frame(lane);
            estimated &= lane.Settles == 1;
            lane.Snap = true;
            lane.Cooling = false;
            Frame(lane);
            Af("af7-degraded-never-invents-stop-and-keeps-pose-detection", estimated && lane.Snaps == 1 && Ops.LatestStopSeq == 0);

            lane = Begin(1f);
            Harmony.Active = false;
            for (int i = 0; i < 10; i++) { Grid(2f + i * .5f); Frame(lane); }
            bool lead = lane.Seeks == 1;
            Frame(lane);
            Af("af7-degraded-drag-uses-idle-cycle-end", lead && lane.Seeks == 2 && lane.Settles == 2);

            lane = Begin(4f, playing: true);
            long seq = Ops.LatestActionSeq;
            Harmony.Active = false;
            Fake.Hooked("Pause");
            Frame(lane);
            Fake.Hooked("Play");
            Frame(lane);
            Frame(lane);
            Harmony.Active = true;
            Af("af7-degraded-pause-resume-is-quiet", lane.Settles == 0 && Ops.LatestActionSeq == seq);

            lane = Begin(9.99f, playing: true);
            bool wrapped = false;
            for (int i = 0; i < 3; i++)
            {
                lane.Snap = lane.Cooling = true;
                lane.Rest = .001f;
                wrapped |= Observe(Dt).Wrapped;
                lane.Run(.001f);
            }
            Af("af7-natural-wrap-keeps-rest-and-bypasses-cooldown-once", wrapped && lane.Snaps == 1 && lane.Seeks == 0 && Ops.LatestKind == Op.LoopWrap &&
                Ops.LatestCutSeq == 0);
        }

        // ---- controllers -----------------------------------------------------------------------

        public static void Controllers()
        {
            // Two Default controllers and one AfterDefault: the first consumer must not take the operation from the others.
            Lane a = Begin(4f), b = new Lane(), after = new Lane();
            b.Fk = true;
            after.Paused = true;
            Fake.Hooked("Stop");
            Frame(a, b, after);
            bool first = a.Stops == 1 && b.Stops == 0 && after.Stops == 0 && a.Timeline.LastConsumedStopSeq == Ops.LatestStopSeq &&
                b.Timeline.LastConsumedStopSeq == 0 && after.Timeline.LastConsumedStopSeq == 0;
            Fake.Hooked("Play");
            Frame(a, b, after);
            b.Fk = false;
            Frame(a, b, after);
            first &= b.Stops == 1 && after.Stops == 0;
            after.Paused = false;
            for (int i = 0; i < 3; i++) Frame(a, b, after);
            Af("af7-controllers-consume-stop-individually", first && a.Settles == 1 && b.Settles == 1 && after.Settles == 1);

            var born = new Lane();
            for (int i = 0; i < 3; i++) Frame(born);
            Af("af7-new-controller-ignores-operations-before-its-creation", born.Settles == 0 && Ops.LatestStopSeq > 0);
        }

        public static void Ownership()
        {
            Begin(3f);
            var seen = new List<TimelinePlaybackState>();
            Action read = () => { seen.Add(SpcrSkirtTimeline.GetPlaybackState()); seen.Add(Fake.Playing ? Playing : Stopped); };
            Fake.Interpolating = read;
            Seek(5f);
            Grid(6f);
            Fake.Hooked("NextFrame");
            Fake.Hooked("ApplyPlaybackTime", 2f);
            bool stopped = seen.Count == 8;
            for (int i = 0; i < seen.Count; i += 2) stopped &= seen[i] == Stopped && seen[i + 1] == Playing;
            Fake.Interpolating = null;
            Fake.Hooked("Play");
            seen.Clear();
            Fake.Interpolating = read;
            Seek(7f);
            Af("af7-seek-hides-temporary-playing-from-owner", stopped && seen[0] == Playing && SpcrSkirtTimeline.GetPlaybackState() == Playing);

            // A nested seek restores the outer value, not the temporary one.
            Fake.Interpolating = null;
            Fake.Hooked("Pause");
            seen.Clear();
            int depth = 0;
            Fake.Interpolating = () => { read(); if (depth++ == 0) { Seek(1f); read(); } };
            Observe(); // numbers the Pause, so that only the nested seek remains
            long before = Ops.LatestActionSeq;
            Seek(4f);
            Fake.Interpolating = null;
            Observe();
            bool nested = seen.Count == 6;
            for (int i = 0; i < seen.Count; i += 2) nested &= seen[i] == Stopped;
            Af("af7-nested-seek-keeps-outer-state-and-records-once", nested && SpcrSkirtTimeline.GetPlaybackState() == Stopped && Ops.LatestActionSeq == before + 1,
                $"seen={string.Join(",", seen)} seq={before}->{Ops.LatestActionSeq} state={SpcrSkirtTimeline.GetPlaybackState()}");

            // An exception inside interpolation: nothing is recorded as successful, and the mask is released exactly once.
            Begin(3f);
            Fake.Interpolating = () => throw new InvalidOperationException("injected interpolation failure");
            bool thrown = false;
            try { Fake.Hooked("NextFrame"); } catch (Exception) { thrown = true; }
            Fake.Interpolating = null;
            bool actual = SpcrSkirtTimeline.GetPlaybackState() == Playing && Fake.Playing; // the game itself leaves the flag set
            Fake.Playing = false;
            Fake.Now = 3f;
            Observe();
            bool unrecorded = Ops.LatestActionSeq == 0;
            Seek(3.02f);
            Observe();
            Af("af7-exception-restores-depth-and-records-nothing", thrown && actual && unrecorded && Ops.LatestKind == Op.Seek && SpcrSkirtTimeline.GetPlaybackState() == Stopped);

            // The real controller: a GCT edit made inside a stopped seek must win over the held Timeline value.
            var c = new OCIChar().charInfo.Controller;
            c.Config.EnsureNonNullFields();
            Time.frameCount++;
            c.Overrides.RecordFloat("", "phys.blendRatio", -1, 0.5f, Time.frameCount);
            Time.frameCount++;
            bool masked = false;
            Fake.Interpolating = () => { c.TimelineBlendRatio = 0.1f; masked = !c.Overrides.IsGroupActive("skirt", SkirtTimelineField.BlendRatio); };
            Seek(6f);
            Fake.Interpolating = null;
            Af("af7-owner-priority-not-stolen-during-stopped-seek", masked && c.Config.BlendRatio == 0.1f);

            c.Overrides.RecordFloat("", "phys.blendRatio", -1, 0.7f, Time.frameCount);
            Fake.Hooked("Stop");
            Observe();
            new Lane().Run();
            Af("af7-stop-keeps-the-override-written-at-zero", c.Overrides.IsGroupActive("skirt", SkirtTimelineField.BlendRatio));
        }

        // ---- settle ----------------------------------------------------------------------------

        public static void StopReproduction()
        {
            bool same = true;
            foreach (float blend in new[] { 0f, .49f, .5f, 1f })
            {
                float expected = blend < .5f ? 1f : 0f;
                foreach (float wave in new[] { 0f, 1.7f, 900f })
                foreach (float scale in new[] { 0f, .3f, 1f })
                {
                    var lane = Begin(4f, playing: true);
                    lane.BlendRatio = blend;
                    lane.FakeWave = wave;
                    lane.CollisionScale = scale;
                    Fake.Hooked("Stop");
                    Frame(lane);
                    same &= lane.Stops == 1 && lane.SettledCollisionScale == expected && lane.SettledWave == 0f;
                }
            }
            Af("af7-stop-baseline-confirmed-before-settle", same);

            var snap = Begin();
            snap.Snap = true;
            Frame(snap);
            var seek = Begin(1f);
            Seek(8f);
            Frame(seek);
            Af("af7-pose-snap-and-seek-keep-wave-and-collision-scale", snap.Snaps == 1 && snap.SettledWave == 5f && snap.SettledCollisionScale == .3f &&
                seek.Seeks == 1 && seek.SettledWave == 5f && seek.SettledCollisionScale == .3f);
        }

        public static void ResetTogether()
        {
            var lane = Begin(4f);
            Fake.Hooked("Stop");
            Observe(Dt);
            lane.BlendRatio = .8f;
            lane.Reset(Ops);
            bool strong = lane.FakeWave == 0 && lane.CollisionScale == 0f;
            Fake.Hooked("Stop"); // arrives after the reset completed
            Frame(lane);
            bool kept = lane.Stops == 1;
            for (int i = 0; i < 3; i++) Frame(lane);
            Af("af7-reset-consumes-confirmed-stop-and-keeps-later-one", strong && kept && lane.Settles == 1 && lane.Resets == 1);

            lane = Begin(4f);
            lane.Reset(Ops);
            bool plain = lane.FakeWave == 5f && lane.CollisionScale == .3f && !lane.Timeline.PostActionRecheck;
            lane.Auto = false;
            Fake.Hooked("Stop");
            Observe(Dt);
            lane.Reset(Ops);
            Af("af7-reset-without-stop-or-auto-keeps-baseline", plain && lane.FakeWave == 5f && lane.CollisionScale == .3f && !lane.Timeline.HasPendingStop(Ops));
        }

        public static void Recheck()
        {
            // The pose of the operation arrives one frame late, inside the 0.35 s cooldown.
            var lane = Begin(4f);
            Fake.Hooked("Stop");
            Frame(lane);
            lane.Snap = true;
            Frame(lane);
            bool late = lane.Snaps == 1 && lane.Rechecks == 1 && lane.Duplicates == 0;
            lane.Snap = true;
            Frame(lane);
            Af("af7-late-pose-corrected-once-and-labelled", late && lane.Settles == 2 && lane.Rechecks == 1);

            lane = Begin(4f);
            Seek(8f);
            for (int i = 0; i < 5; i++) Frame(lane);
            bool quiet = lane.Settles == 1 && lane.Rechecks == 0;
            lane = Begin(4f);
            Fake.Hooked("Stop");
            Frame(lane);
            lane.Warp.Request();
            Frame(lane);
            Af("af7-same-pose-does-not-resettle-and-duplicate-is-separate", quiet && lane.Duplicates == 1 && lane.Rechecks == 0);

            lane = Begin(4f);
            lane.Scale = 0;
            Fake.Hooked("Stop");
            Frame(lane);
            for (int i = 0; i < 3; i++) Frame(lane);
            lane.Snap = true;
            lane.Scale = 1;
            Frame(lane);
            Af("af7-recheck-waits-for-the-next-effective-frame", lane.Stops == 1 && lane.Rechecks == 1);

            var counts = new L1SettleCounts();
            counts.Add(L1Reason.Seek);
            counts.Add(L1Reason.RootMove, L1SettleFollowUp.PostActionRecheck);
            counts.Add(L1Reason.Warp, L1SettleFollowUp.Duplicate);
            Af("af7-follow-up-counts-do-not-change-totals", counts.Total == 3 && counts.Seek == 1 && counts.PostActionRechecks == 1 && counts.Duplicates == 1);
        }

        public static void ManualSettleOff()
        {
            var lane = Begin(4f);
            lane.Auto = false;
            lane.Rest = .005f;
            Fake.Hooked("Stop");
            Observe(); lane.Run(.001f);
            bool stop = lane.Last.DropRest && lane.Rest == .001f;
            Seek(8f);
            Observe(); lane.Run(.001f);
            bool seek = lane.Last.DropRest && lane.Rest == .001f;
            Seek(9f);
            Observe(); lane.Run(.001f);
            seek &= !lane.Last.DropRest; // continuing: the start already cut the remainder
            Observe(); lane.Run(.001f);
            float rest = lane.Rest;
            Fake.Hooked("NextFrame");
            Observe(); lane.Run(.001f);
            Af("af7-auto-off-only-trims-rest", stop && seek && !lane.Last.DropRest && lane.Rest > rest && lane.Settles == 0 && !lane.Warp.Pending &&
                lane.FakeWave == 5f && lane.CollisionScale == .3f && !lane.Timeline.HasPendingStop(Ops));

            lane.Auto = true;
            for (int i = 0; i < 3; i++) Frame(lane);
            Af("af7-auto-off-operations-do-not-return-when-enabled", lane.Settles == 0);
        }

        // ---- sessions, scenes, cost ------------------------------------------------------------

        public static void SessionsAndScenes()
        {
            // The same input with diagnostics OFF -> ON -> OFF must yield the same operations and settles.
            var settles = new int[2];
            var counts = default(SkirtFrameClockDiagnostics);
            long sequence = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                var lane = Begin(9.5f, playing: true);
                long start = pass == 0 ? 0 : sequence;
                for (int f = 0; f < 90; f++)
                {
                    if (f == 20) Fake.Hooked("Stop");
                    if (f == 40) Seek(5f);
                    if (f == 60) Fake.Hooked("Play");
                    var seen = Observe(Dt);
                    bool on = pass == 1 && f >= 10 && f < 50;
                    if (pass == 1 && f == 10) counts = default; // Configure(true)
                    if (on) counts.Playback.Add(seen);
                    lane.Run();
                }
                settles[pass] = lane.Settles;
            }
            Af("af7-diagnostic-session-does-not-change-physics", settles[0] == settles[1] && settles[0] == 2 && counts.Playback.Frames == 40 && counts.InputRate.Count(4) == 0);

            var keep = Begin(4f);
            keep.Paused = true;
            Fake.Hooked("Stop");
            Frame(keep);
            int generation = Ops.SceneGeneration;
            long stopSeq = Ops.LatestStopSeq;
            var scene = new SpcrSkirtSceneController();
            scene.Load(SceneOperationKind.Import, null, null);
            Fake.Now = 9f; // the imported scene moved the clock: only the baseline is discarded
            Frame(keep);
            bool import = Ops.SceneGeneration == generation && Ops.LatestStopSeq == stopSeq && Ops.LatestActionSeq == stopSeq;
            keep.Paused = false;
            Frame(keep);
            Af("af7-import-keeps-pending-stop-and-discards-baseline", import && keep.Stops == 1);

            var clear = Begin(4f);
            clear.Paused = true;
            Fake.Hooked("Stop");
            Frame(clear);
            generation = Ops.SceneGeneration;
            stopSeq = Ops.LatestStopSeq;
            scene.Load(SceneOperationKind.Clear, null, null);
            clear.Paused = false;
            Fake.Now = 9f;
            Frame(clear);
            bool cleared = Ops.SceneGeneration == generation + 1 && Ops.LatestStopSeq == 0 && clear.Settles == 0;
            Fake.Hooked("Stop");
            Frame(clear);
            Af("af7-scene-boundary-expires-old-stop-with-diagnostics-off", cleared && clear.Stops == 1 && Ops.LatestStopSeq > stopSeq);
        }

        public static void Allocations()
        {
            var probe = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);
            if (probe == null)
            {
                Console.WriteLine("NOT MEASURED af7-steady-zero-gc :: GC.GetAllocatedBytesForCurrentThread is unavailable");
                return;
            }
            var allocated = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), probe);
            Lane a = Begin(1f, playing: true, length: 3f), b = new Lane();
            var monitor = new SkirtTimelineOperationMonitor();
            long start = 0;
            for (int f = 0; f < 3000; f++)
            {
                if (f == 500) start = allocated();
                Fake.Advance(Dt);
                var seen = SpcrSkirtTimeline.ObserveRuntimeClock();
                a.Run();
                b.Run();
                SpcrSkirtTimeline.GetPlaybackState();
                // Reflection in the fake Harmony allocates, so the hook bodies are measured on the shared monitor directly.
                var hook = (SkirtTimelineHook)(f % 7);
                var scope = monitor.Enter(hook, f % 2 == 0 ? Playing : Stopped, f * .01f, 10f);
                monitor.Complete(scope, f * .01f + .2f);
                monitor.Exit(scope);
                monitor.Observe(Playing, f * .01f, 10f, f * Dt, f % 3 == 0);
                a.Timeline.Resolve(monitor.Snapshot, false, false, true);
                if (f % 100 == 0) a.Timeline.ConsumeWithReset(monitor.Snapshot, true);
                if (!seen.Known) start = long.MinValue;
            }
            long bytes = allocated() - start;
            Fake.Playing = false;
            Af("af7-steady-2500f-zero-gc", bytes == 0, "bytes=" + bytes);
        }

        // ---- source contracts ------------------------------------------------------------------

        public static void SourceContracts()
        {
            const string Controller = "SPCR/SPCRJointDynamicsController.cs", Hooks = "Timeline/SpcrSkirtTimeline.Operations.cs";
            string run = Af6.Body(Controller, "public void ExecuteSimulation()");
            Af("af7-controller-order-source-contract",
                Af6.InOrder(run, "if (_DelayTime > 0.0f || IsSuppressedByReset) return;", "UpdateCurrentBlendRatio();", "if (_Job.IsInitialized && _RootTransform != null)",
                    "_timeline.Resolve(SpcrSkirtTimeline.OperationSnapshot, _clockInput.UserPaused, _clockInput.ClockStopped, _AutoSettleOnPoseSnap);",
                    "if (timeline.Action == SkirtTimelineAction.SettleStop)", "ApplyStopBaseline();", "SettlePhysics(-1, L1Reason.Seek);", "_settledThisFrame = true;", "return;",
                    "if (timeline.DropRest)", "_RestDeltaTime = 0.0f;", "SkirtStepClock.Plan(", "_CollisionScale +=", "SkirtTimelineArbitration.ResolveAction(") &&
                Af6.Occurrences(run, "ApplyStopBaseline") == 1);

            string whole = CleanupSource("src/SPCRSkirt.Shared/" + Controller).Replace("\r\n", "\n");
            string baseline = Af6.Body(Controller, "private void ApplyStopBaseline()");
            string reset = Af6.Body(Controller, "private bool CompleteResetInPlace()");
            Af("af7-stop-baseline-only-from-stop-and-reset-source-contract",
                Af6.InOrder(baseline, "_Job.ResetFakeWaveCounter();", "_CollisionScale = SkirtTimelineArbitration.StopCollisionScale(_CurrentBlendRatio, _CollisionReturn_Start);") &&
                Af6.InOrder(reset, "return false;", "_timeline.ConsumeWithReset(SpcrSkirtTimeline.OperationSnapshot, _AutoSettleOnPoseSnap)", "UpdateCurrentBlendRatio();",
                    "ApplyStopBaseline();", "_Job.Reset(") &&
                Af6.Occurrences(whole, "ApplyStopBaseline();") == 2 && Af6.Occurrences(whole, "ResetFakeWaveCounter") == 1 && !whole.Contains("PublicSeekCalls"));

            Af("af7-controller-binds-but-lifecycle-keeps-pending-source-contract",
                Af6.Body(Controller, "bool TryInitializeJobCore()\n        {").Contains("_timeline.Bind(SpcrSkirtTimeline.OperationSnapshot);") &&
                !Af6.Body(Controller, "private void InvalidateRuntimeClock()").Contains("_timeline"));

            string settle = Af6.Body(Controller, "internal void SettlePhysics(int overrideSteps, L1Reason reason)");
            Af("af7-follow-up-classified-only-while-recording-source-contract",
                Af6.InOrder(settle, "if (SkirtPipelineDiagnostics.Enabled)\n            {", "_timeline.ClassifySettle(reason);", "\n            }\n") &&
                Af6.Occurrences(whole, "ClassifySettle(") == 1);

            string tick = Af6.Body("Core/SpcrSkirtCharaController.cs", "internal void TickLateUpdate()");
            string jobs = Af6.Body("SPCR/SPCRJointDynamicsJobManager.cs", "public void Step4()");
            string late = Af6.Body("Core/SpcrSkirtPipelineRunner.cs", "private void LateUpdate()");
            Af("af7-consumption-after-stage-b-and-grab-source-contract",
                Af6.InOrder(tick, "ConfirmTimelineRequests();", "ApplyTimelineToInstances();", "UpdateGrabTargets(") &&
                Af6.InOrder(late, "ObserveRuntimeClock();", "TickAllLateUpdate();", "TickLateUpdateIfAlive();") &&
                Af6.InOrder(jobs, "eExecutionOrder.AfterDefault", "ctrl.GetCurrentBoneTransform();", "ctrl.ExecuteSimulation();"), "tick=" + tick.Length);

            string hooks = CleanupSource("src/SPCRSkirt.Shared/" + Hooks);
            string nested = hooks.Substring(hooks.IndexOf("private static class OperationHooks", StringComparison.Ordinal));
            bool observing = true;
            foreach (string word in new[] { "SettlePhysics", "ResetPhysics", "Warp", "SpcrSkirtCharaController", "SkirtPipelineDiagnostics", "ref ", "return false" }) observing &= !nested.Contains(word);
            Af("af7-hooks-observe-only-source-contract", observing && !hooks.Contains("SkirtPipelineDiagnostics.") && Af6.Occurrences(nested, "out SkirtTimelineHookScope __state") == 7);

            string core = CleanupSource("src/SPCRSkirt.Core/Timeline/SkirtTimelineOperations.cs") + CleanupSource("src/SPCRSkirt.Core/Core/SkirtFrameClockDiagnostics.cs");
            Af("af7-pure-core-free-of-unity-and-diagnostics-switch", !core.Contains("UnityEngine") && !core.Contains("Mathf") && !core.Contains("MathF") && !core.Contains("SkirtPipelineDiagnostics"));
        }
    }
}
