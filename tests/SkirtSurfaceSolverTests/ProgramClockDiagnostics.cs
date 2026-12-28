extern alias JobOffline;
extern alias PoolOffline;

using System;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using SPCRSkirt.Timeline;

internal static partial class Program
{
    private static int _afChecks;

    private static void Af(string name, bool ok, string detail = "clock diagnostics")
    {
        _afChecks++;
        Check(name, ok, detail);
    }

    private static void TestClockDiagnosticsAf6()
    {
        _afChecks = 0;
        Af6.TimelineDllContract();
        Af6.TimelineClock();
        Af6.Playback();
        Af6.InputRate();
        Af6.SettleReasons();
        Af6.ZeroIntegration();
        Af6.LayerClock();
        Af6.SessionsAndRing();
        Af6.Allocations();
        Af6.RealDeformer();
        Af6.SourceContracts();
        TestStepClockAf6();

        var parity = JobOffline::SPCRSkirt.JobOfflineTests.JobOfflineVerification.RunClockParity();
        Af(parity.Name, parity.Passed, parity.Detail);
        var snap = JobOffline::SPCRSkirt.JobOfflineTests.JobOfflineVerification.RunPoseSnapReasons();
        Af(snap.Name, snap.Passed, snap.Detail);
        var wiring = PoolOffline::SPCRSkirt.ColliderPoolOfflineTests.ColliderPoolVerification.RunLayerClockWiring();
        Af(wiring.Name, wiring.Passed, wiring.Detail);
        var shared = PoolOffline::SPCRSkirt.ColliderPoolOfflineTests.ColliderPoolVerification.RunLayerClockSupply();
        for (int i = 0; i < shared.Length; i++) Af(shared[i].Name, shared[i].Passed, shared[i].Detail);
        Console.WriteLine("af6 checks=" + _afChecks);
    }

    private static class Af6
    {
        private const TimelinePlaybackState Play = TimelinePlaybackState.Playing, Stop = TimelinePlaybackState.Stopped;

        // ---- Timeline getters ------------------------------------------------------------------

        private static class GoodTimeline
        {
            public static int Calls;
            public static bool Playing, Throw;
            public static float Now;
            public static float playbackTime { get { Calls++; if (Throw) throw new NullReferenceException(); return Now; } }
            public static bool isPlaying { get { Calls++; return Playing; } }
            public static float duration => 1000f;
        }
        private static class WrongReturn { public static double playbackTime => 0; public static bool isPlaying => true; }
        private static class NotPublic { public static float playbackTime => 0; internal static bool isPlaying => true; }
        private sealed class NotStatic { public float playbackTime => 0; public bool isPlaying => true; }

        // Installed DLLs are optional: a machine without the game reports NOT MEASURED instead of failing.
        public static void TimelineDllContract()
        {
            string root = Path.GetDirectoryName(RepoFile("Directory.Build.props"));
            DllContract("KKS", Environment.GetEnvironmentVariable("KKS_TIMELINE_DLL") ??
                Path.Combine(root, "../kks/BepInEx/plugins/Timeline.dll"));
            DllContract("KK", Environment.GetEnvironmentVariable("KK_TIMELINE_DLL") ?? "E:/koikatsu/BepInEx/plugins/Timeline.dll");
        }

        private static void DllContract(string game, string path)
        {
            if (!File.Exists(path))
            {
                Console.WriteLine("NOT MEASURED af6-timeline-dll-" + game + " :: set " + game + "_TIMELINE_DLL");
                return;
            }
            bool time = false, playing = false;
            string version;
            using (var pe = new PEReader(File.OpenRead(path)))
            {
                var md = pe.GetMetadataReader();
                version = md.GetAssemblyDefinition().Version.ToString();
                foreach (var th in md.TypeDefinitions)
                {
                    var type = md.GetTypeDefinition(th);
                    if (md.GetString(type.Namespace) != "Timeline" || md.GetString(type.Name) != "Timeline") continue;
                    foreach (var mh in type.GetMethods())
                    {
                        var m = md.GetMethodDefinition(mh);
                        const System.Reflection.MethodAttributes PublicStatic =
                            System.Reflection.MethodAttributes.Public | System.Reflection.MethodAttributes.Static;
                        if ((m.Attributes & PublicStatic) != PublicStatic) continue;
                        // Signature blob: default convention, 0 parameters, return element type.
                        byte[] sig = md.GetBlobBytes(m.Signature);
                        if (sig.Length != 3 || sig[0] != 0 || sig[1] != 0) continue;
                        string name = md.GetString(m.Name);
                        time |= name == "get_playbackTime" && sig[2] == (byte)SignatureTypeCode.Single;
                        playing |= name == "get_isPlaying" && sig[2] == (byte)SignatureTypeCode.Boolean;
                    }
                }
            }
            Af("af6-timeline-dll-" + game + "-getter-signatures", time && playing, "assembly " + version);
        }

        public static void TimelineClock()
        {
            var clock = new SkirtTimelineClock();
            bool before = clock.ReadState() == TimelinePlaybackState.Unknown && !clock.IsReady;
            GoodTimeline.Calls = 0;
            GoodTimeline.Now = 2.5f;
            int resolves = 0;
            bool ready = clock.Prepare(() => { resolves++; return typeof(GoodTimeline); });
            bool noReads = GoodTimeline.Calls == 0;
            clock.Prepare(() => { resolves++; return typeof(GoodTimeline); });
            GoodTimeline.Playing = true;
            bool playing = clock.Read(out float t) == Play && t == 2.5f && clock.ReadState() == Play;
            GoodTimeline.Playing = false;
            Af("af6-timeline-clock-three-states-prepared-once", before && ready && noReads && resolves == 1 && playing &&
                clock.ReadState() == Stop && clock.Error == null);

            GoodTimeline.Throw = true;
            bool failed = clock.Read(out t) == TimelinePlaybackState.Unknown && t == 0 && !clock.IsReady && clock.Error != null;
            int calls = GoodTimeline.Calls;
            for (int i = 0; i < 100; i++) clock.Read(out t);
            GoodTimeline.Throw = false;
            Af("af6-timeline-clock-read-failure-becomes-unknown-without-retry", failed && GoodTimeline.Calls == calls);

            bool isolated = true;
            foreach (Type type in new[] { null, typeof(WrongReturn), typeof(NotPublic), typeof(NotStatic), typeof(object) })
            {
                var bad = new SkirtTimelineClock();
                int attempts = 0;
                isolated &= !bad.Prepare(() => { attempts++; return type; }) && !bad.Prepare(() => { attempts++; return typeof(GoodTimeline); });
                isolated &= attempts == 1 && bad.Error != null && bad.Read(out t) == TimelinePlaybackState.Unknown;
            }
            var thrown = new SkirtTimelineClock();
            isolated &= !thrown.Prepare(() => throw new TypeLoadException("x")) && thrown.Error.Contains("TypeLoadException");
            Af("af6-timeline-clock-prepare-failures-isolated", isolated);
        }

        // ---- Playback discontinuities ----------------------------------------------------------

        /// <summary>The runtime monitor feeding the diagnostic counters, as the pipeline runner does while recording.</summary>
        private sealed class PlaybackRig
        {
            private SkirtPlaybackMonitor _monitor;
            private SkirtPlaybackCounts _counts;
            public long Frames => _counts.Frames;
            public long UnknownFrames => _counts.UnknownFrames;
            public long StopTransitions => _counts.StopTransitions;
            public long JumpsBackward => _counts.JumpsBackward;
            public long JumpsForward => _counts.JumpsForward;
            public long LoopWraps => _counts.LoopWraps;
            public void DiscardPrevious() { _monitor.DiscardPrevious(); }
            public PlaybackDiscontinuity Observe(TimelinePlaybackState state, float playback, float game, float duration = 10f)
            {
                var seen = _monitor.Observe(state, playback, duration, game, false);
                _counts.Add(seen);
                return seen.Kind;
            }
        }

        public static void Playback()
        {
            const PlaybackDiscontinuity None = PlaybackDiscontinuity.None, Back = PlaybackDiscontinuity.JumpBackward,
                Forward = PlaybackDiscontinuity.JumpForward, Halt = PlaybackDiscontinuity.StopTransition, Wrap = PlaybackDiscontinuity.LoopWrap;

            var m = new PlaybackRig();
            Af("af6-playback-first-frame-and-same-time-seek", m.Observe(Stop, 7f, 1f) == None && m.Observe(Stop, 7f, 1.5f) == None &&
                m.Frames == 2 && m.JumpsForward + m.JumpsBackward + m.StopTransitions == 0);

            // Stopped: expected progress is 0, so game time never hides a one-frame seek.
            m = new PlaybackRig();
            m.Observe(Stop, 1f, 1f);
            Af("af6-playback-stopped-expects-zero", m.Observe(Stop, 1.0049f, 2f) == None && m.Observe(Stop, 1.0100f, 3f) == Forward &&
                m.Observe(Stop, 1.0266f, 3.0166f) == Forward && m.Observe(Stop, 1.02f, 4f) == Back);

            m = new PlaybackRig();
            m.Observe(Play, 1f, 10f);
            bool inside = m.Observe(Play, 1.0209f, 10.016f) == None;
            m.DiscardPrevious();
            m.Observe(Play, 1f, 10f);
            bool outside = m.Observe(Play, 1.0212f, 10.016f) == Forward;
            m.DiscardPrevious();
            m.Observe(Play, 1f, 10f);
            bool slow = m.Observe(Play, 1.5f, 10.5f) == None; // long frame: Time.time advanced equally
            Af("af6-playback-continuing-tolerance-both-sides", inside && outside && slow);

            m = new PlaybackRig();
            m.Observe(Play, 9.99f, 20f);
            bool loop = m.Observe(Play, 0.006f, 20.016f) == Wrap; // expected progress across the end is not a jump
            bool halt = m.Observe(Stop, 0f, 20.032f) == Halt; // stop wins over the simultaneous rewind
            bool resume = m.Observe(Play, .9f, 21f) == None && m.Observe(Play, .916f, 21.016f) == None;
            bool seek = m.Observe(Play, 6f, 21.032f) == Forward;
            Af("af6-playback-exclusive-order-loop-stop-resume", loop && halt && resume && seek &&
                m.StopTransitions == 1 && m.LoopWraps == 1 && m.JumpsBackward == 0 && m.JumpsForward == 1);

            m = new PlaybackRig();
            m.Observe(Play, 5f, 1f);
            m.DiscardPrevious(); // scene change
            bool scene = m.Observe(Play, 90f, 1.016f) == None;
            bool unknown = m.Observe(TimelinePlaybackState.Unknown, 0f, 1.03f) == None && m.Observe(Stop, 0f, 1.05f) == None;
            m.Observe(Stop, float.NaN, 1.06f);
            Af("af6-playback-scene-and-unknown-discard-baseline", scene && unknown && m.UnknownFrames == 2 && m.Frames == 3 && m.StopTransitions == 0);

            m = new PlaybackRig();
            float start = 80000f - 3f;
            for (int i = 0; i < 2000; i++)
            {
                float now = (float)(80000.0 + i / 144.0);
                m.Observe(Play, (now - start) % 1000f, now, 1000f);
            }
            Af("af6-playback-long-uptime-float-rounding", m.JumpsForward == 0 && m.JumpsBackward == 0 && m.LoopWraps == 0 && m.Frames == 2000);
        }

        // ---- Input rate ------------------------------------------------------------------------

        public static void InputRate()
        {
            int[] fps = { 20, 35, 50, 75, 115, 170 };
            bool edges = SkirtInputRateHistogram.BandOf(0f) == 0 && SkirtInputRateHistogram.BandOf(-1f) == 0 &&
                SkirtInputRateHistogram.BandOf(float.NaN) == 0 && SkirtInputRateHistogram.BandOf(float.Epsilon) == 7;
            for (int i = 0; i < fps.Length; i++)
            {
                float dt = 1f / fps[i];
                edges &= SkirtInputRateHistogram.BandOf(MathF.BitIncrement(dt)) == i + 1 && SkirtInputRateHistogram.BandOf(dt) == i + 2;
            }
            Af("af6-input-fps-seven-bands-and-nonpositive", edges);

            var h = new SkirtInputRateHistogram();
            foreach (float dt in new[] { 0f, 1f / 10, 1f / 24, 1f / 40, 1f / 60, 1f / 90, 1f / 144, 1f / 240 }) h.Observe(dt, 0);
            bool one = h.CaptureFrames == 0 && h.LastCaptureFramerate == 0 && h.Count(SkirtInputRateHistogram.BandCount) == 0;
            for (int i = 0; i < SkirtInputRateHistogram.BandCount; i++) one &= h.Count(i) == 1;
            h.Observe(1f / 60, 60);
            h.Observe(1f / 24, 24);
            h.Observe(1f / 60, 0);
            Af("af6-input-fps-counts-and-capture-last-max", one && h.CaptureFrames == 2 && h.LastCaptureFramerate == 24 && h.MaxCaptureFramerate == 60);

            var clock = new SkirtFrameClockDiagnostics { InputRate = h };
            var sb = new StringBuilder();
            clock.Append(sb, "ready", 3);
            string dump = sb.ToString();
            clock = default;
            Af("af6-frame-clock-dump-and-reset", dump.Contains("入力換算") && dump.Contains("frames=2 last=24 max=60") &&
                dump.Contains("clock=ready") && clock.InputRate.CaptureFrames == 0 && clock.InputRate.Count(4) == 0 && clock.Playback.Frames == 0);
        }

        // ---- L1 history ------------------------------------------------------------------------

        private static L1Time Clock(float dt, float processed, L1Reason reasons = L1Reason.None)
        {
            var t = new L1Time { Input = dt, Scaled = dt, Reasons = reasons };
            if (dt <= 0) t.Reasons |= L1Reason.StoppedClock;
            t.Accept(new SkirtClockInput { Scaled = dt, Accepted = dt });
            t.Process(new SkirtStepPlan
            {
                Mode = (reasons & L1Reason.Paused) != 0 ? SkirtStepMode.UserPaused : SkirtStepMode.Fixed,
                Requested = processed > 0 ? 1 : 0, Steps = processed > 0 ? 1 : 0, ProcTime = processed
            });
            return t;
        }

        private static L1Record Begin(L1History h, int frame, L1Time time, L1Kind kind = L1Kind.Normal, int generation = 1)
        {
            var key = h.Begin(frame, 1, generation, 0, kind);
            var r = new L1Record { Key = key, Time = time, Applications = 1 };
            r.Job.Key = key;
            r.Job.FinishIteration(1, time.Steps, time.Seconds);
            return r;
        }

        public static void SettleReasons()
        {
            var h = new L1History(4);
            L1Reason[] all = { L1Reason.Initial, L1Reason.RootMove, L1Reason.RootRotation, L1Reason.ColliderRotation, L1Reason.Warp, L1Reason.Explicit, L1Reason.Seek, L1Reason.ColliderMove };
            for (int i = 0; i < all.Length; i++)
                for (int n = 0; n <= i; n++) h.CountSettle(all[i]);
            // A pending Warp flag OR-ed into the clock must not re-label the settle; only the passed reason counts.
            var r = Begin(h, 1, Clock(.016f, 0, L1Reason.Warp | L1Reason.Explicit), L1Kind.Settle);
            h.Commit(ref r);
            h.CountSettle(L1Reason.Cooldown);
            h.CountSettle(L1Reason.Warp | L1Reason.RootMove);
            var s = h.Settles;
            Af("af6-settle-all-real-reasons-exclusive", s.Initial == 1 && s.RootMove == 2 && s.RootRotation == 3 && s.ColliderRotation == 4 &&
                s.Warp == 5 && s.Explicit == 6 && s.Seek == 7 && s.ColliderMove == 8 && s.Other == 2 && s.Total == 38);
        }

        public static void ZeroIntegration()
        {
            const float Dt = 1f / 144;
            Af("af6-zero-integration-classification",
                Clock(Dt, Dt).ClassifyZeroIntegration() == L1ZeroIntegration.None &&
                Clock(Dt, 0).ClassifyZeroIntegration() == L1ZeroIntegration.ZeroStep &&
                Clock(Dt, 0, L1Reason.Recording).ClassifyZeroIntegration() == L1ZeroIntegration.ZeroStep &&
                Clock(Dt, 0, L1Reason.Paused).ClassifyZeroIntegration() == L1ZeroIntegration.Paused &&
                Clock(0, 0).ClassifyZeroIntegration() == L1ZeroIntegration.Paused &&
                Clock(0, 0, L1Reason.Recording | L1Reason.ExactCapture).ClassifyZeroIntegration() == L1ZeroIntegration.Paused &&
                Clock(5e-7f, 0, L1Reason.Recording | L1Reason.ExactCapture).ClassifyZeroIntegration() == L1ZeroIntegration.Other);

            var h = new L1History(64);
            int frame = 0;
            L1Time[] zero = { Clock(Dt, 0, L1Reason.Paused), Clock(Dt, 0), Clock(5e-7f, 0, L1Reason.Recording | L1Reason.ExactCapture) };
            for (int k = 0; k < 3; k++)
                for (int n = 0; n < 2 * (k + 1) + 1; n++)
                {
                    var r = Begin(h, ++frame, zero[k]);
                    h.NoteWarpConsumed(n < k + 1, false);
                    h.Commit(ref r);
                    r = Begin(h, ++frame, zero[k]);
                    h.NoteWarpConsumed(n < k + 1, true);
                    h.Commit(ref r);
                }
            var z = h.ZeroIntegration;
            Af("af6-zero-step-warp-three-kinds-by-auto", z.PausedFrames == 6 && z.ZeroStepFrames == 10 && z.OtherFrames == 14 &&
                z.PausedWarpAuto == 1 && z.PausedWarpManual == 2 && z.ZeroStepWarpAuto == 2 && z.ZeroStepWarpManual == 3 &&
                z.OtherWarpAuto == 3 && z.OtherWarpManual == 4 &&
                z.PausedWarpFollowed == 3 && z.ZeroStepWarpFollowed == 5 && z.OtherWarpFollowed == 7);

            // N8: consumption after a real integration with Auto OFF, and notes on discarded calls, are never counted.
            h = new L1History(64);
            var ok = Begin(h, 1, Clock(Dt, Dt));
            h.NoteWarpConsumed(false, false);
            h.Commit(ref ok);
            var lost = Begin(h, 2, Clock(Dt, 0));
            h.NoteWarpConsumed(true, true);
            h.Cancel();
            h.Commit(ref lost);
            var next = Begin(h, 3, Clock(Dt, 0));
            h.Commit(ref next);
            var skipped = Begin(h, 4, Clock(Dt, 0, L1Reason.Early));
            skipped.Job = default;
            skipped.Applications = 0;
            h.NoteWarpConsumed(true, false);
            h.Commit(ref skipped);
            z = h.ZeroIntegration;
            Af("af6-n8-integrated-cancelled-and-skipped-not-mixed", z.ZeroStepFrames == 1 && z.PausedFrames + z.OtherFrames == 0 &&
                z.PausedWarpFollowed + z.ZeroStepWarpFollowed + z.OtherWarpFollowed == 0 &&
                z.PausedWarpAuto + z.PausedWarpManual + z.ZeroStepWarpAuto + z.ZeroStepWarpManual +
                z.OtherWarpAuto + z.OtherWarpManual == 0 && h.Rejected == 1);
        }

        // ---- L1 / L2 clock ---------------------------------------------------------------------

        private static bool Near(double a, double b) => Math.Abs(a - b) < 1e-12;

        private static string Dump(SkirtLayerClock c)
        {
            var sb = new StringBuilder();
            c.AppendSummary(sb);
            return sb.ToString();
        }

        public static void LayerClock()
        {
            var c = new SkirtLayerClock(5);
            for (int f = 1; f <= 200; f++)
            {
                c.NoteL1Normal(f, 1, f % 2 == 0 ? .016 : 0);
                c.BeginL2(1, f);
                c.NoteL2(.008);
                c.Commit(5, f, false);
            }
            var t = c.Totals;
            Af("af6-layer-clock-zero-second-frames-give-no-drift", t.CommonFrames == 200 && Near(t.DriftSeconds, 0) && Near(t.L1Seconds, 1.6) &&
                Dump(c).Contains("common frames=200"));

            // Two SMRs: first note of the same (session, generation, frame) wins; a new generation or frame is a new note.
            c = new SkirtLayerClock(5);
            bool early = c.NoteL2(1);
            c.BeginL2(1, 1);
            bool first = c.NoteL2(.01);
            c.BeginL2(1, 1);
            bool dup = c.NoteL2(.01);
            c.NoteL1Normal(1, 1, .01);
            c.Commit(5, 1, false);
            c.Commit(5, 1, false);
            bool once = c.Totals.CommonFrames == 1 && c.Totals.L2Seconds == .01;
            c.NoteL1Normal(2, 2, .01);
            c.BeginL2(1, 2);
            c.NoteL2(.01);
            c.Commit(5, 2, false);
            c.BeginL2(1, 3);
            c.NoteL2(.01);
            c.BeginL2(2, 3);
            bool newGeneration = c.NoteL2(.01);
            c.NoteL1Normal(3, 2, .01);
            c.Commit(5, 3, false);
            Af("af6-layer-clock-dedup-by-session-generation-frame", !early && first && !dup && once && newGeneration &&
                c.Totals.MismatchedFrames == 1 && c.Totals.CommonFrames == 2);

            // Every excluded class is listed separately, and an empty common period is not reported as zero drift.
            c = new SkirtLayerClock(5);
            c.Commit(5, 1, false);                                           // nothing ran
            c.NoteL1Normal(2, 1, .02); c.BeginL2(1, 2); c.Commit(5, 2, false); // all SMRs hidden
            c.BeginL2(1, 3); c.NoteL2(.03); c.Commit(5, 3, false);
            c.NoteL1Settle(4, 1); c.NoteL1Normal(4, 1, .04); c.BeginL2(1, 4); c.NoteL2(.04); c.Commit(5, 4, false);
            c.NoteL1Skipped(5, 1); c.BeginL2(1, 5); c.NoteL2(.05); c.Commit(5, 5, false);
            c.NoteL1Normal(6, 1, .06); c.Commit(5, 7, false);                // stale frame
            t = c.Totals;
            Af("af6-layer-clock-missing-settle-and-skip-separated", !t.HasCommonPeriod && t.L1Seconds == 0 && t.L2Seconds == 0 &&
                t.L1OnlyFrames == 1 && t.L1OnlySeconds == .02 && t.L2OnlyFrames == 1 && t.L2OnlySeconds == .03 &&
                t.SettleFrames == 1 && t.SkippedFrames == 1 && Near(t.ExcludedL2Seconds, .09) &&
                Dump(c).Contains("no common period") && !Dump(c).Contains("drift(L2-L1)"));

            // Shared warmup: the L2 recorder's boundary decides for both sides of the same frame.
            c = new SkirtLayerClock(9);
            var r = new Layer2DiagnosticsRecorder();
            r.ResetForSession(9, 0, 100, 0);
            for (int f = 0; f < 20; f++)
            {
                r.BeginFrame(9, f * 10);
                c.NoteL1Normal(f, 1, .5);
                c.BeginL2(1, f);
                c.NoteL2(.5);
                c.Commit(9, f, r.IsWarmingUp);
                r.CommitFrame(9);
            }
            t = c.Totals;
            Af("af6-layer-clock-shared-warmup-boundary", t.WarmupFrames == 10 && t.CommonFrames == 10 && r.WarmupExcludedCount == 10 &&
                r.SampleCount == 10 && t.L1Seconds == 5 && t.L2Seconds == 5);
        }

        public static void SessionsAndRing()
        {
            L1History h = null;
            var capture = new L1Capture();
            capture.Configure(true);
            capture.Attach(ref h);
            int total = L1History.Capacity + 50;
            for (int f = 1; f <= total; f++)
            {
                var r = Begin(h, f, f % 2 == 0 ? Clock(.008f, .016f) : Clock(.008f, 0));
                h.Commit(ref r);
                h.Clock.BeginL2(1, f);
                h.Clock.NoteL2(.008);
                h.Clock.Commit(capture.Session, f, false);
            }
            var t = h.Clock.Totals;
            Af("af6-totals-survive-ring-wrap", h.Wraps == 1 && h.Overwritten == 50 && t.CommonFrames == total &&
                h.ZeroIntegration.ZeroStepFrames == total / 2 && Math.Abs(t.DriftSeconds) < 1e-4);

            // Switch sessions while an L1 call and an L2 note are open. The late commits must not reach the new session.
            var old = h;
            var open = Begin(old, total + 1, Clock(.008f, .016f));
            old.NoteWarpConsumed(true, false);
            old.Clock.BeginL2(1, total + 1);
            old.Clock.NoteL2(.008);
            int oldSession = capture.Session;
            capture.Configure(false);
            capture.Configure(true);
            capture.Attach(ref h);
            old.Commit(ref open);
            old.Clock.Commit(capture.Session, total + 1, false);
            h.Clock.Commit(oldSession, total + 1, false);
            var fresh = h.Clock.Totals;
            Af("af6-session-switch-discards-old-commit", !ReferenceEquals(old, h) && h.Session == oldSession + 1 && h.Clock.Session == h.Session &&
                old.Clock.Totals.CommonFrames == total && fresh.CommonFrames + fresh.L1OnlyFrames + fresh.L2OnlyFrames == 0 &&
                h.Count == 0 && h.Settles.Total == 0 && h.ZeroIntegration.ZeroStepFrames == 0);

            // Re-initialization inside one session keeps the totals and only separates the generation key.
            capture.Attach(ref h);
            for (int g = 1; g <= 2; g++)
            {
                var r = Begin(h, g, Clock(.016f, .016f), generation: g);
                h.Commit(ref r);
                h.Clock.BeginL2(g, g);
                h.Clock.NoteL2(.016f);
                h.Clock.Commit(h.Session, g, false);
            }
            Af("af6-reinitialize-keeps-session-totals", h.Clock.Totals.CommonFrames == 2 && h.Clock.Totals.DriftSeconds == 0);
        }

        public static void Allocations()
        {
            var probe = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);
            if (probe == null)
            {
                Console.WriteLine("NOT MEASURED af6-steady-zero-gc :: GC.GetAllocatedBytesForCurrentThread is unavailable");
                return;
            }
            var allocated = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), probe);
            var clock = new SkirtTimelineClock();
            GoodTimeline.Playing = true;
            clock.Prepare(() => typeof(GoodTimeline));
            var frameClock = new SkirtFrameClockDiagnostics();
            var monitor = new SkirtPlaybackMonitor();
            var h = new L1History(L1History.Capacity, 1);
            long start = 0;
            for (int f = 0; f < 3000; f++)
            {
                if (f == 500) start = allocated();
                GoodTimeline.Now = f * .008f;
                frameClock.InputRate.Observe(.008f, f % 3 == 0 ? 60 : 0);
                frameClock.Playback.Add(monitor.Observe(clock.Read(out float t), t, clock.ReadDuration(), f * .008f, false));
                var r = Begin(h, f, f % 2 == 0 ? Clock(.008f, .016f) : Clock(.008f, 0), f % 50 == 0 ? L1Kind.Settle : L1Kind.Normal);
                if (f % 50 == 0) h.CountSettle(L1Reason.Warp);
                h.NoteWarpConsumed(f % 4 == 0, f % 8 == 0);
                h.Commit(ref r);
                h.Clock.BeginL2(1, f);
                h.Clock.NoteL2(.008);
                h.Clock.Commit(1, f, f < 100);
            }
            long bytes = allocated() - start;
            Af("af6-steady-2500f-zero-gc", bytes == 0 && h.Clock.Totals.CommonFrames > 0 && frameClock.Playback.Frames == 3000, "bytes=" + bytes);
        }

        // ---- Real deformer ---------------------------------------------------------------------

        private static bool SameBits(Vec3f[] a, Vec3f[] b)
        {
            for (int i = 0; i < a.Length; i++)
                if (BitConverter.SingleToInt32Bits(a[i].X) != BitConverter.SingleToInt32Bits(b[i].X) ||
                    BitConverter.SingleToInt32Bits(a[i].Y) != BitConverter.SingleToInt32Bits(b[i].Y) ||
                    BitConverter.SingleToInt32Bits(a[i].Z) != BitConverter.SingleToInt32Bits(b[i].Z)) return false;
            return a.Length == b.Length;
        }

        private static bool SameBits(UnityEngine.Vector3[] a, UnityEngine.Vector3[] b)
        {
            for (int i = 0; i < a.Length; i++)
                if (BitConverter.SingleToInt32Bits(a[i].x) != BitConverter.SingleToInt32Bits(b[i].x) ||
                    BitConverter.SingleToInt32Bits(a[i].y) != BitConverter.SingleToInt32Bits(b[i].y) ||
                    BitConverter.SingleToInt32Bits(a[i].z) != BitConverter.SingleToInt32Bits(b[i].z)) return false;
            return a.Length == b.Length;
        }

        public static void RealDeformer()
        {
            Layer2DiagnosticsRecorder r = SkirtLayer2Diagnostics.Recorder;
            var clock = new SkirtLayerClock(31);
            using (var on = new D3Run(ClusterCullMode.AllInfluences))
            using (var off = new D3Run(ClusterCullMode.AllInfluences))
            {
                bool equal = true, noted = true;
                int residualOnly = 0, idle = 0;
                for (int n = 0; n < D3Frames * 3; n++)
                {
                    int f = n % D3Frames;
                    long before = clock.Totals.L2OnlyFrames;
                    r.Disable();
                    off.Solver.LayerClock = clock; // stale handle while OFF must stay untouched
                    clock.BeginL2(1, n);
                    off.Frame(f);
                    clock.Commit(31, n, false);
                    noted &= clock.Totals.L2OnlyFrames == before;

                    r.ResetForSession(31, 0, 0, 0);
                    r.BeginFrame(31);
                    on.Solver.LayerClock = clock;
                    clock.BeginL2(1, n);
                    on.Frame(f);
                    clock.Commit(31, n, false);
                    r.CommitFrame(31);
                    bool ran = clock.Totals.L2OnlyFrames == before + 1;
                    if (on.Solver.InitialCount == 0) { if (ran) residualOnly++; else idle++; }
                    else noted &= ran;

                    equal &= SameBits(off.Solver.FinalLocal, on.Solver.FinalLocal) && SameBits(off.Solver.FinalWorld, on.Solver.FinalWorld) &&
                        SameBits(off.Solver.Residual, on.Solver.Residual) && off.Solver.State == on.Solver.State &&
                        SameBits(off.Smr.sharedMesh.vertices, on.Smr.sharedMesh.vertices) &&
                        SameBits(off.Smr.sharedMesh.normals, on.Smr.sharedMesh.normals);
                }
                Af("af6-real-step-on-off-bit-equality", equal, "frames=" + D3Frames * 3);
                double dt = SkirtSurfaceSolver.ResolveEffectiveDt(0, 1f / 60f);
                Af("af6-real-step-notes-applied-dt-including-residual-only", noted && residualOnly > 0 && idle > 0 &&
                    Math.Abs(clock.Totals.L2OnlySeconds - clock.Totals.L2OnlyFrames * dt) < 1e-9,
                    $"noted={clock.Totals.L2OnlyFrames} residualOnly={residualOnly} idle={idle}");

                long visibleFrames = clock.Totals.L2OnlyFrames;
                on.Smr.enabled = false;
                clock.BeginL2(1, 9999);
                on.Frame(2);
                clock.Commit(31, 9999, false);
                Af("af6-real-step-hidden-not-noted", clock.Totals.L2OnlyFrames == visibleFrames);
                r.Disable();
            }
        }

        // ---- Source contracts for types that need the whole runtime ----------------------------

        private static string RepoFile(string relative)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) dir = dir.Parent;
            if (dir == null) throw new InvalidOperationException("Repository root not found.");
            return Path.Combine(dir.FullName, relative);
        }

        /// <summary>Source of one member, from its signature to the closing brace at member indentation.</summary>
        internal static string Body(string file, string signature)
        {
            string text = CleanupSource("src/SPCRSkirt.Shared/" + file).Replace("\r\n", "\n");
            int start = text.IndexOf(signature, StringComparison.Ordinal);
            int end = start < 0 ? -1 : text.IndexOf("\n        }\n", start, StringComparison.Ordinal);
            return end < 0 ? string.Empty : text.Substring(start, end - start);
        }

        internal static bool InOrder(string text, params string[] parts)
        {
            int at = 0;
            foreach (string part in parts)
            {
                at = text.IndexOf(part, at, StringComparison.Ordinal);
                if (at < 0) return false;
                at += part.Length;
            }
            return text.Length > 0;
        }

        internal static int Occurrences(string text, string part) => (text.Length - text.Replace(part, "").Length) / part.Length;

        public static void SourceContracts()
        {
            string run = Body("SPCR/SPCRJointDynamicsController.cs", "public void ExecuteSimulation()");
            const string Controller = "SPCR/SPCRJointDynamicsController.cs";
            Af("af6-controller-one-real-decision-then-simulation-source-contract",
                InOrder(run, "if (_DelayTime > 0.0f || IsSuppressedByReset) return;", "SkirtStepClock.Plan(_clockInput, _RestDeltaTime,",
                    "_clockInput = default(SkirtClockInput);", "_RestDeltaTime = plan.NextRest;",
                    "if (_pendingConstraintLengthRefresh) RefreshConstraintLengthsInPlace();", "SkirtTimelineArbitration.ResolveAction(plan, _warp, _AutoSettleOnPoseSnap, timeline);", "_Job.DetectPoseSnap(", "timeline.BypassCooldown, out snap",
                    "SettlePhysics(-1, snap);", "return;", "if (SkirtPipelineDiagnostics.Enabled)\n            {", "_clock.Process(plan);",
                    "BeginTrace(L1Kind.Normal);", "_Job.Simulation(", "PublishRuntimeClock(SkirtRuntimeClockKind.Normal, plan.ProcTime);",
                    "_warp.CompleteSimulation(_AutoSettleOnPoseSnap, plan.HasIntegration);", "&& SkirtPipelineDiagnostics.Enabled)",
                    "_history?.NoteWarpConsumed(") &&
                Occurrences(run, "DetectPoseSnap(") == 1 && Occurrences(run, "_clock.") == 4 && Occurrences(run, "_history") == 1 &&
                Occurrences(run, "SkirtPipelineDiagnostics.Enabled") == 4 && !run.Contains("_lastSettleTime"));

            string begin = Body(Controller, "public void GetCurrentBoneTransform()");
            Af("af6-controller-input-early-return-and-delay-source-contract",
                InOrder(begin, "if (!isActiveAndEnabled)", "PublishRuntimeClock(SkirtRuntimeClockKind.Skipped, 0.0f);", "return;",
                    "if (_awaitingEarlyUpdate)", "PublishRuntimeClock(SkirtRuntimeClockKind.Skipped, 0.0f);", "RecordSkip(L1Reason.Early);",
                    "_clockInput = SkirtStepClock.Accept(", "if (IsSuppressedByReset)", "DiscardInputForReset(", "return;",
                    "_DelayTime -= DeltaTime;", "PublishRuntimeClock(SkirtRuntimeClockKind.Skipped, 0.0f);", "RecordSkip(L1Reason.Delay);",
                    "if (CompleteResetInPlace())", "DiscardInputForReset(discarded);", "return;", "_Job.PreSimulation();") &&
                Occurrences(begin, "SkirtRuntimeClockKind.Skipped") == 3 && !begin.Contains("_RestDeltaTime +="));

            string reset = Body(Controller, "private bool CompleteResetInPlace()");
            string immediate = Body(Controller, "public void ResetPhysics(float Delay, bool RebuildParameter = false)");
            string apply = Body(Controller, "public void ApplySimulationToBoneTransform()");
            string wait = Body(Controller, "public void WaitBoneTransformJobs()");
            Af("af6-controller-unified-reset-completion-source-contract",
                InOrder(reset, "if (!_Job.IsInitialized || _RootTransform == null) return false;", "_Job.Reset(_ConstraintTable, _grabPins);",
                    "_RestDeltaTime = 0.0f;", "_warp.Clear();", "SettleGeneration++;", "_resetCompletion.Mark(Time.frameCount, _Job.InitializationGeneration);",
                    "PublishRuntimeClock(SkirtRuntimeClockKind.Reset, 0.0f);", "return true;") &&
                Occurrences(immediate, "CompleteResetInPlace();") == 1 &&
                Occurrences(CleanupSource("src/SPCRSkirt.Shared/" + Controller), "_Job.Reset(") == 1 &&
                InOrder(apply, "if (_DelayTime > 0.0f || IsSuppressedByReset) return;", "_Job.PostSimulation(") &&
                wait.Contains("_Job.WaitSimulation();") && !wait.Contains("IsSuppressedByReset"));

            Af("af6-controller-clock-invalidated-on-lifecycle-source-contract",
                InOrder(Body(Controller, "bool TryInitializeJobCore()\n        {"), "InvalidateRuntimeClock();", "_Job.Initialize(") &&
                InOrder(Body(Controller, "void UninitializeAll()"), "InvalidateRuntimeClock();", "_Job.Uninitialize();") &&
                InOrder(Body(Controller, "private void InvalidateRuntimeClock()"), "_runtimeClock.Invalidate();", "_resetCompletion.Clear();", "_warp.Clear();"));

            string settle = Body("SPCR/SPCRJointDynamicsController.cs", "internal void SettlePhysics(int overrideSteps, L1Reason reason)");
            Af("af6-controller-counts-passed-settle-reason-source-contract",
                InOrder(settle, "if (SkirtPipelineDiagnostics.Enabled)", "BeginTrace(L1Kind.Settle);", "_history?.CountSettle(reason, followUp);", "\n            }\n", "_Job.Settle(",
                    "_RestDeltaTime = 0.0f;", "_warp.Clear();", "SettleGeneration++;", "PublishRuntimeClock(SkirtRuntimeClockKind.Settle, 0.0f);") &&
                Occurrences(settle, "CountSettle") == 1);

            string late = Body("Core/SpcrSkirtPipelineRunner.cs", "private void LateUpdate()");
            Af("af6-runner-commit-after-layer2-and-off-guard-source-contract",
                InOrder(late, "Timeline.SpcrSkirtTimeline.ObserveRuntimeClock();", "bool recordL2 = SkirtPipelineDiagnostics.Enabled;",
                    "if (recordL2)\n            {\n                SkirtPipelineDiagnostics.CountFrameClock(playback);",
                    "Recorder.BeginFrame(l2Session);", "SpcrSkirtCharaController.TickAllLateUpdate();",
                    "SPCRJointDynamicsJobManager.TickLateUpdateIfAlive();", "SkirtSurfaceDeformManager.TickLateUpdateIfAlive();",
                    "if (recordL2)\n            {", "SpcrSkirtCharaController.CommitAllLayerClocks(", "Recorder.IsWarmingUp);", "Recorder.CommitFrame(l2Session);") &&
                Occurrences(late, "ObserveRuntimeClock") == 1 && Occurrences(late, "CountFrameClock") == 1 && Occurrences(late, "CommitAllLayerClocks") == 1);

            const string Pipeline = "Core/SkirtPipelineDiagnostics.cs";
            string configure = Body(Pipeline, "internal static void Configure(bool enabled)");
            string notify = Body(Pipeline, "internal static void NotifyOptimizationFlagsChanged()");
            string count = Body(Pipeline, "internal static void CountFrameClock(");
            string changed = Body("Timeline/SpcrSkirtTimeline.cs", "public static void OnSceneChanged(");
            // Sessions reset statistics only; scenes reset the runtime baseline whether or not diagnostics record.
            Af("af6-session-and-scene-reset-source-contract",
                InOrder(configure, "Recorder.ResetForSession(", "_frameClock = default;", "SPCRJointDynamicsJobManager.EnableTraces();") &&
                !configure.Contains("BeginScene") && !configure.Contains("SpcrSkirtTimeline") &&
                InOrder(notify, "if (!Enabled) return;", "Configure(false);", "Configure(true);") &&
                InOrder(count, "_frameClock.InputRate.Observe(", "_frameClock.Playback.Add(playback);") && !count.Contains("SpcrSkirtTimeline") &&
                InOrder(changed, "_operations.BeginScene(keepOperations);", "if (!IsAvailable) return;") &&
                !changed.Contains("SkirtPipelineDiagnostics"));

            string init = Body("Timeline/SpcrSkirtTimeline.cs", "public static void Initialize()");
            string timeline = CleanupSource("src/SPCRSkirt.Shared/Timeline/SpcrSkirtTimeline.cs");
            Af("af6-timeline-initialize-isolation-source-contract",
                InOrder(init, "if (_initialized) return;", "IsTimelineAvailable()) return;", "RegisterModels();", "IsAvailable = true;",
                    "catch (Exception ex)", "IsAvailable = false;", "return;", "_playbackClock.Prepare(", "InstallOperationHooks();") &&
                Occurrences(init, "IsAvailable = false;") == 1 && Occurrences(timeline, "_playbackClock.Prepare(") == 1);
        }
    }
}
