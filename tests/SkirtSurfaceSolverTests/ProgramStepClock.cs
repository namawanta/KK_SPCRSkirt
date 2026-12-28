using System;
using System.Text;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;

internal static partial class Program
{
    /// <summary>af6 / Wave 3A-2A: the time budget, warp / reset life cycle and L1 to L2 clock that the product shares with this suite.</summary>
    private static void TestStepClockAf6()
    {
        Af6Step.BudgetMatrix();
        Af6Step.UnchangedPathBits();
        Af6Step.CapacityBoundary();
        Af6Step.CarryAndInitialAddition();
        Af6Step.InvalidAndExtremeInputs();
        Af6Step.RandomInvariant();
        Af6Step.ExactCapture();
        Af6Step.DiagnosticsContract();
        Af6Step.WarpMatrix();
        Af6Step.WarpLifetime();
        Af6Step.ResetMatrix();
        Af6Step.RuntimeSample();
        Af6Step.Layer2Resolution();
        Af6Step.PureCoreAndAllocations();
        Af6Step.SynchronizedDeformer();
    }

    private static class Af6Step
    {
        private const float H = 1f / 120f;

        private static SkirtClockInput Input(float dt, float scale = 1f, float cap = .05f, bool paused = false, int capture = 0, bool exact = true)
            => SkirtStepClock.Accept(dt, scale, cap, paused, exact, capture);

        private static int Bits(float v) => BitConverter.SingleToInt32Bits(v);

        /// <summary>The ordinary-frame invariant. Capture frames and mode switches are checked separately.</summary>
        private static bool Balanced(float rest, SkirtClockInput input, SkirtStepPlan p)
        {
            double left = (double)rest + input.Accepted, right = (double)p.ProcTime + p.NextRest + p.StepLoss;
            return Math.Abs(left - right) <= Math.Max(1e-7, left * 1e-6) && p.NextRest >= 0 && p.StepLoss >= 0 && p.ProcTime >= 0;
        }

        // ---- budget ----------------------------------------------------------------------------

        public static void BudgetMatrix()
        {
            int[] rates = { 15, 20, 24, 25, 30, 60, 120, 144, 240 };
            int[][] configs = { new[] { 60, 2, 2 }, new[] { 15, 1, 1 }, new[] { 60, 1, 1 }, new[] { 240, 8, 10 }, new[] { 30, 4, 32 } };
            bool balanced = true, bounded = true, defaultLossless = true, noDebtGrowth = true, inputSeparated = true;
            int frames = 0;
            foreach (int[] c in configs)
            {
                float h = 1f / (c[0] * c[1]);
                int max = c[1] * c[2];
                foreach (int fps in rates)
                foreach (float start in new[] { 0f, .007f, MathF.BitDecrement(h) })
                {
                    float rest = Math.Min(start, MathF.BitDecrement(h)), seconds = 0, accepted = 0, first = rest;
                    for (int f = 0; f < fps * 3; f++)
                    {
                        var input = Input(1f / fps);
                        var p = SkirtStepClock.Plan(input, rest, c[0], c[1], c[2]);
                        balanced &= Balanced(rest, input, p);
                        bounded &= p.Steps <= max && p.ScheduledSteps >= 1 && p.NextRest <= h * 1.0001f &&
                            (p.Steps == 0 || p.ProcTime / p.Steps <= Math.Max(h, Math.Min(1.5f * h, .025f)) * 1.0001f) &&
                            p.IsZeroStep == (p.ProcTime == 0) && p.HasIntegration == (p.Steps > 0);
                        inputSeparated &= (input.InputLoss > 0) == (fps < 20);
                        if (c == configs[0]) defaultLossless &= p.StepLoss == 0;
                        rest = p.NextRest;
                        seconds += p.ProcTime + p.StepLoss;
                        accepted += input.Accepted;
                        frames++;
                    }
                    noDebtGrowth &= Math.Abs(first + accepted - seconds - rest) < .002f;
                }
            }
            Af("af6-step-budget-balance-all-rates-and-settings", balanced && bounded && noDebtGrowth, "frames=" + frames);
            Af("af6-step-budget-default-15-to-240-loses-no-step-time", defaultLossless && inputSeparated);
        }

        /// <summary>The accounting before this wave, kept only to prove that untouched paths did not move by one bit.</summary>
        private static void Legacy(ref float rest, float dt, out int steps, out float processed)
        {
            rest += Math.Min(dt, .05f);
            float h = 1.0f / (float)(60 * 2);
            steps = (int)Math.Floor((double)(float)(rest / h));
            if (steps > 4) { steps = 4; processed = steps * h; rest = 0; }
            else if (steps > 0) { processed = steps * h; rest -= processed; }
            else processed = 0;
        }

        public static void UnchangedPathBits()
        {
            bool same = true;
            int frames = 0;
            var random = new Random(20261228);
            foreach (int fps in new[] { 60, 120, 144, 240 })
            foreach (bool jitter in new[] { false, true })
            {
                float a = 0, b = 0;
                for (int f = 0; f < 5000; f++, frames++)
                {
                    float dt = 1f / fps * (jitter ? .8f + .4f * (float)random.NextDouble() : 1f);
                    Legacy(ref a, dt, out int steps, out float processed);
                    var p = SkirtStepClock.Plan(Input(dt), b, 60, 2, 2);
                    b = p.NextRest;
                    same &= p.Steps == steps && Bits(p.ProcTime) == Bits(processed) && Bits(a) == Bits(b) && !p.AdaptiveStep;
                }
            }
            Af("af6-step-default-60-to-240-bit-identical-to-previous-path", same, "frames=" + frames);
        }

        public static void CapacityBoundary()
        {
            float capacity = 4 * H;
            var below = SkirtStepClock.Plan(Input(MathF.BitDecrement(capacity)), 0, 60, 2, 2);
            var at = SkirtStepClock.Plan(Input(capacity), 0, 60, 2, 2);
            var above = SkirtStepClock.Plan(Input(MathF.BitIncrement(capacity)), 0, 60, 2, 2);
            bool ok = below.Mode == SkirtStepMode.Fixed && at.Mode == SkirtStepMode.Fixed && above.Mode == SkirtStepMode.Adaptive &&
                at.Steps == 4 && Bits(at.ProcTime) == Bits(capacity) && at.NextRest == 0 && !at.AdaptiveStep &&
                above.Steps == 4 && above.AdaptiveStep && Bits(above.ProcTime) == Bits(MathF.BitIncrement(capacity)) && above.NextRest == 0 &&
                below.StepLoss + at.StepLoss + above.StepLoss == 0;
            // 25 fps lies between the fixed capacity (33.3 ms) and the adaptive one (50 ms): everything is consumed.
            var p25 = SkirtStepClock.Plan(Input(.04f), 0, 60, 2, 2);
            ok &= p25.Requested == 4 && p25.Steps == 4 && p25.AdaptiveStep && p25.ProcTime == .04f && p25.NextRest == 0;
            Af("af6-step-capacity-plus-minus-one-ulp-and-25fps", ok);

            // Base steps wider than 25 ms must not be stretched any further.
            var coarse = SkirtStepClock.Plan(Input(.2f, cap: 1f), 0, 15, 1, 1);
            Af("af6-step-wide-base-is-never-stretched", coarse.Steps == 1 && !coarse.AdaptiveStep && coarse.ProcTime == 1f / 15f &&
                coarse.StepLoss > 0 && coarse.NextRest <= coarse.FixedStep && Balanced(0, Input(.2f, cap: 1f), coarse));
        }

        public static void CarryAndInitialAddition()
        {
            float rest = .007f;
            bool ok = true, carried = true;
            for (int f = 0; f < 600; f++)
            {
                var input = Input(f / 20 % 2 == 0 ? 1f / 60f : 1f / 20f);
                var p = SkirtStepClock.Plan(input, rest, 60, 2, 2);
                ok &= Balanced(rest, input, p) && p.StepLoss == 0;
                rest = p.NextRest;
            }
            var steady = SkirtStepClock.Plan(Input(.05f), .007f, 60, 2, 2);
            carried = steady.StepLoss == 0 && Math.Abs(steady.NextRest - .007f) < 1e-7f;
            Af("af6-step-60-20-switch-and-7ms-carry-without-loss", ok && carried && rest < H * 1.0001f, "rest=" + rest);

            // Activation adds one uncapped frame to the rest. Only that frame may lose time, in whole fixed steps.
            var first = SkirtStepClock.Plan(Input(.05f), .05f, 60, 2, 2);
            double wholeSteps = first.StepLoss / H;
            var next = SkirtStepClock.Plan(Input(.05f), first.NextRest, 60, 2, 2);
            Af("af6-step-initial-addition-separated-from-steady-frames", first.StepLoss > 0 && Balanced(.05f, Input(.05f), first) &&
                Math.Abs(wholeSteps - Math.Round(wholeSteps)) < 1e-3 && first.NextRest <= H * 1.0001f && next.StepLoss == 0,
                $"loss={first.StepLoss} rest={first.NextRest}");
        }

        public static void InvalidAndExtremeInputs()
        {
            float[] bad = { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1f };
            bool ok = true;
            foreach (float v in bad)
            {
                var dt = Input(v);
                var scale = Input(.016f, v);
                ok &= dt.Invalid && dt.ClockStopped && dt.Accepted == 0 && dt.InputLoss == 0 && scale.Invalid && scale.ClockStopped && scale.Scaled == 0;
                var cap = Input(.2f, 1f, v);
                ok &= SkirtStepClock.IsValidSeconds(cap.Accepted) && cap.Accepted > 0 && cap.Accepted <= .05f && cap.Invalid == (v != -1f);
                var rest = SkirtStepClock.Plan(Input(.016f), v, 60, 2, 2);
                ok &= rest.Invalid && rest.ProcTime == H && SkirtStepClock.IsValidSeconds(rest.NextRest);
            }
            ok &= Input(float.MaxValue, 2f).Invalid && Input(-1f, -1f).Accepted == 0;
            Af("af6-step-non-finite-and-negative-inputs-normalized", ok);

            ok = true;
            foreach (int f in new[] { int.MinValue, 0, 60, int.MaxValue })
            foreach (int s in new[] { int.MinValue, 0, 2, int.MaxValue })
            foreach (int l in new[] { int.MinValue, 0, 2, int.MaxValue })
            foreach (float r in new[] { 0f, 1e6f, 1e30f, float.MaxValue })
            {
                var input = Input(.05f);
                var p = SkirtStepClock.Plan(input, r, f, s, l);
                ok &= p.FixedStep > 0 && p.Steps >= 0 && p.ScheduledSteps >= 1 && p.Requested >= 0 && Balanced(r, input, p) &&
                    SkirtStepClock.IsValidSeconds(p.StepLoss) && SkirtStepClock.IsValidSeconds(p.NextRest);
                var exact = SkirtStepClock.Plan(Input(.05f, capture: 20), r, f, s, l);
                ok &= exact.Steps >= 1 && exact.ProcTime == .05f && exact.StepLoss == 0 && exact.ModeSwitchLoss == r;
            }
            Af("af6-step-integer-overflow-and-huge-rest-stay-finite", ok);
        }

        public static void RandomInvariant()
        {
            var random = new Random(3);
            bool ok = true;
            int adaptive = 0, capped = 0;
            for (int i = 0; i < 200000; i++)
            {
                int f = 15 + random.Next(226), s = 1 + random.Next(4), l = 1 + random.Next(4);
                float rest = (float)(random.NextDouble() * (i % 3 == 0 ? .3 : .008));
                var input = Input((float)random.NextDouble() * .12f, 1f, .02f + (float)random.NextDouble() * .1f);
                var p = SkirtStepClock.Plan(input, rest, f, s, l);
                ok &= Balanced(rest, input, p) && p.NextRest <= p.FixedStep * 1.0001f && p.AdaptiveStep == (p.ProcTime > s * l * p.FixedStep);
                if (p.AdaptiveStep) adaptive++;
                if (p.StepLoss > 0) capped++;
            }
            Af("af6-step-random-balance-and-non-negative-carry", ok && adaptive > 1000 && capped > 1000, $"adaptive={adaptive} capped={capped}");
        }

        public static void ExactCapture()
        {
            bool ok = true;
            foreach (int fps in new[] { 5, 24, 30, 60, 120 })
            foreach (float scale in new[] { 0f, .1f, .5f, 1f, 2f })
            {
                var input = Input(1f / fps, scale, capture: fps);
                var p = SkirtStepClock.Plan(input, 0, 60, 2, 2);
                float scaled = 1f / fps * scale;
                if (scale == 0f)
                {
                    ok &= p.ClockStopped && !p.HasIntegration && !p.IsZeroStep && !p.IsExactTinySkip;
                    continue;
                }
                ok &= p.Mode == SkirtStepMode.ExactCapture && Bits(p.ProcTime) == Bits(scaled) && p.NextRest == 0 && p.StepLoss == 0 &&
                    !p.AdaptiveStep && input.InputLoss == 0 && p.Requested == (int)Math.Round((double)(float)(scaled / H)) &&
                    p.Steps == Math.Clamp(p.Requested, 1, 8);
            }
            Af("af6-exact-24-30-60-120-and-timescales", ok);

            // Normal -> capture discards the old rest under its own name; capture -> normal starts from zero.
            var enter = SkirtStepClock.Plan(Input(1f / 60f, capture: 60), .006f, 60, 2, 2);
            var leave = SkirtStepClock.Plan(Input(1f / 60f), enter.NextRest, 60, 2, 2);
            var time = new L1Time();
            time.Process(enter);
            var stopped = SkirtStepClock.Plan(Input(0, capture: 60), .006f, 60, 2, 2);
            var notExact = SkirtStepClock.Plan(Input(1f / 60f, capture: 60, exact: false), .006f, 60, 2, 2);
            Af("af6-exact-mode-switch-loss-is-not-step-loss", enter.ModeSwitchLoss == .006f && enter.StepLoss == 0 && enter.NextRest == 0 &&
                leave.Mode == SkirtStepMode.Fixed && leave.ModeSwitchLoss == 0 && time.Reasons == L1Reason.ModeSwitchDiscard && time.StepLoss == 0 &&
                stopped.NextRest == .006f && stopped.ModeSwitchLoss == 0 && notExact.Mode == SkirtStepMode.Fixed && notExact.ModeSwitchLoss == 0);

            var tinyInput = Input(5e-7f, capture: 60);
            var tiny = SkirtStepClock.Plan(tinyInput, 0, 60, 2, 2);
            time = new L1Time { Reasons = L1Reason.Recording | L1Reason.ExactCapture };
            time.Accept(tinyInput);
            time.Process(tiny);
            Af("af6-exact-tiny-step-is-other-but-running", tiny.IsExactTinySkip && !tiny.IsZeroStep && !tiny.ClockStopped && !tiny.HasIntegration &&
                tiny.ScheduledSteps == 1 && time.ClassifyZeroIntegration() == L1ZeroIntegration.Other &&
                SkirtStepExecutionLogic.ResolveAction(tiny, default, true) == SkirtStepAction.CheckPoseSnap);
        }

        public static void DiagnosticsContract()
        {
            var input = Input(1f / 24f);
            var time = new L1Time();
            time.Accept(input);
            time.Process(SkirtStepClock.Plan(input, .0005f, 60, 2, 2));
            bool ok = time.Requested == 5 && time.Steps == 4 && time.Reasons == L1Reason.AdaptiveStep && time.StepLoss == 0;
            var small = SkirtStepClock.Plan(input, 0, 60, 2, 1);
            time = new L1Time();
            time.Accept(input);
            time.Process(small);
            ok &= time.Reasons == (L1Reason.AdaptiveStep | L1Reason.StepCap) && time.StepLoss > 0;
            var paused = Input(1f / 24f, paused: true);
            time = new L1Time { Reasons = L1Reason.Paused };
            time.Accept(paused);
            time.Process(SkirtStepClock.Plan(paused, .004f, 60, 2, 2));
            ok &= time.Reasons == L1Reason.Paused && time.After == .004f && time.InputLoss == 0 && time.Requested == 0;
            Af("af6-adaptive-step-is-not-step-cap", ok);
        }

        // ---- controller order ------------------------------------------------------------------

        /// <summary>
        /// The controller's call order around the shared logic (pinned to the product by the source contracts), with counters in place of the Job.
        /// </summary>
        private sealed class Lane
        {
            public bool Auto = true, Paused, Snap, Initialized = true;
            public int Capture, Frame, Generation = 1, SettleGeneration;
            public float Scale = 1f, Rest, Delay;
            public int Settles, Runs, Applies, Checks, Waits, ZeroLimits, Followed;
            public SkirtWarpState Warp;
            public SkirtResetCompletion Completion;
            public SkirtRuntimeClockSample Sample;
            public SkirtStepPlan Plan;
            public L1Time Clock;
            private SkirtClockInput _input;
            private bool _settled;

            private bool Suppressed => Completion.Suppresses(Frame, Generation);

            public bool Reset()
            {
                if (!Initialized) return false;
                Delay = Rest = 0;
                Warp.Clear();
                _settled = false;
                SettleGeneration++;
                Completion.Mark(Frame, Generation);
                Sample.Publish(SkirtRuntimeClockKind.Reset, Frame, Generation, 0);
                return true;
            }

            private void Discard(float seconds)
            {
                _input = default;
                Rest = 0;
                Clock.DiscardForReset(seconds);
            }

            private void Get(float dt)
            {
                Clock = new L1Time { Before = Rest };
                _input = SkirtStepClock.Accept(dt, Scale, .05f, Paused, true, Capture);
                Clock.Accept(_input);
                if (Suppressed) { Discard(Rest + _input.Accepted); return; }
                if (Delay > 0)
                {
                    Delay -= _input.Accepted;
                    if (Delay > 0) { Sample.Publish(SkirtRuntimeClockKind.Skipped, Frame, Generation, 0); return; }
                    float discarded = Rest + _input.Accepted;
                    if (Reset()) Discard(discarded);
                }
            }

            private void Execute()
            {
                if (Delay > 0 || Suppressed) return;
                _settled = false;
                Plan = SkirtStepClock.Plan(_input, Rest, 60, 2, 2);
                _input = default;
                Rest = Plan.NextRest;
                var action = SkirtStepExecutionLogic.ResolveAction(Plan, Warp, Auto);
                if (action == SkirtStepAction.CheckPoseSnap) Checks++;
                if (action == SkirtStepAction.SettleWarp || action == SkirtStepAction.CheckPoseSnap && Snap)
                {
                    Settles++;
                    Clock.After = Rest = 0;
                    Warp.Clear();
                    SettleGeneration++;
                    Sample.Publish(SkirtRuntimeClockKind.Settle, Frame, Generation, 0);
                    _settled = true;
                    return;
                }
                Clock.Process(Plan);
                Runs++;
                if (Warp.AbsorbsRootMotion && Plan.HasIntegration) ZeroLimits++;
                Sample.Publish(SkirtRuntimeClockKind.Normal, Frame, Generation, Plan.ProcTime);
                if (Warp.CompleteSimulation(Auto, Plan.HasIntegration) == SkirtWarpOutcome.RigidFollowed) Followed++;
            }

            public void Tick(float dt)
            {
                Frame++;
                Late(dt);
            }

            /// <summary>The LateUpdate half of the current frame; a request made before it stays in the same frame.</summary>
            public void Late(float dt)
            {
                Get(dt);
                Execute();
                if (Delay <= 0 && !Suppressed) { if (_settled) _settled = false; else Applies++; }
                if (Delay <= 0) Waits++;
            }

            public SkirtLayer2Clock Layer2() => SkirtStepExecutionLogic.ResolveLayer2Clock(true, Sample, Frame, Generation);
        }

        public static void WarpMatrix()
        {
            string failed = null;
            foreach (bool warp in new[] { false, true })
            foreach (bool auto in new[] { false, true })
            foreach (string state in new[] { "normal", "zeroStep", "userPaused", "clockStopped", "exactTiny" })
            {
                var lane = new Lane { Auto = auto, Paused = state == "userPaused", Scale = state == "clockStopped" ? 0f : 1f, Capture = state == "exactTiny" ? 60 : 0 };
                if (warp) lane.Warp.Request();
                lane.Tick(state == "zeroStep" ? .004f : state == "exactTiny" ? 5e-7f : 1f / 60f);
                bool running = state != "userPaused" && state != "clockStopped", integrated = state == "normal";
                bool settle = warp && auto && running;
                bool ok = lane.Settles == (settle ? 1 : 0) && lane.Runs == (settle ? 0 : 1) && lane.SettleGeneration == lane.Settles &&
                    lane.Warp.Pending == (warp && auto && !running) &&
                    lane.Checks == (auto && running && !warp ? 1 : 0) &&
                    lane.ZeroLimits == (warp && !auto && integrated ? 1 : 0) &&
                    lane.Followed == (warp && !auto && !integrated ? 1 : 0) &&
                    lane.Sample.Kind == (settle ? SkirtRuntimeClockKind.Settle : SkirtRuntimeClockKind.Normal) && lane.Sample.Valid &&
                    lane.Sample.Seconds == (integrated && !settle ? 2 * H : 0f);
                if (!ok && failed == null) failed = $"warp={warp} auto={auto} state={state}";
            }
            Af("af6-warp-auto-state-matrix-20-cases", failed == null, failed ?? "all combinations");
        }

        public static void WarpLifetime()
        {
            // Requests while stopped fold into one Settle after resuming.
            var lane = new Lane { Paused = true, Rest = .003f };
            for (int i = 0; i < 5; i++) { lane.Warp.Request(); lane.Tick(1f / 60f); }
            bool held = lane.Settles == 0 && lane.Warp.Pending && lane.Rest == .003f;
            lane.Paused = false;
            lane.Tick(.001f);
            lane.Tick(1f / 60f);
            Af("af6-warp-paused-requests-fold-into-one-settle", held && lane.Settles == 1 && !lane.Warp.Pending && lane.Runs == 6);

            // Auto OFF: the rigid follow already reached the latest root, so the first integration keeps its ordinary limits.
            lane = new Lane { Auto = false, Paused = true };
            lane.Warp.Request();
            lane.Tick(1f / 60f);
            lane.Paused = false;
            lane.Tick(1f / 60f);
            bool ordinary = lane.Followed == 1 && lane.ZeroLimits == 0 && !lane.Warp.Pending;
            // Auto switched OFF while the request was still held: the follow is remembered.
            lane = new Lane { Paused = true };
            lane.Warp.Request();
            lane.Tick(1f / 60f);
            bool remembered = lane.Warp.Pending && lane.Warp.RigidFollowed;
            lane.Auto = lane.Paused = false;
            lane.Tick(1f / 60f);
            remembered &= lane.ZeroLimits == 0 && lane.Followed == 1 && !lane.Warp.Pending;
            // A request made after that follow refers to a newer root and is absorbed exactly once.
            lane = new Lane { Paused = true };
            lane.Warp.Request();
            lane.Tick(1f / 60f);
            lane.Warp.Request();
            lane.Auto = lane.Paused = false;
            lane.Tick(1f / 60f);
            lane.Tick(1f / 60f);
            Af("af6-warp-auto-off-rigid-follow-vs-one-absorption", ordinary && remembered && lane.ZeroLimits == 1 && lane.Followed == 0 && lane.Runs == 3);

            lane = new Lane { Paused = true };
            lane.Warp.Request();
            lane.Reset();
            lane.Paused = false;
            lane.Tick(1f / 60f);
            lane.Tick(1f / 60f);
            Af("af6-warp-expires-with-reset", lane.Settles == 0 && lane.ZeroLimits == 0 && lane.SettleGeneration == 1);

            // A snap found on a zero-step frame settles there, and the trial accounting never reaches the Settle record.
            lane = new Lane { Snap = true };
            lane.Tick(.004f);
            bool zero = lane.Settles == 1 && lane.Plan.IsZeroStep;
            lane = new Lane { Snap = true, Rest = .2f };
            lane.Tick(1f / 24f);
            Af("af6-settle-replaces-trial-accounting", zero && lane.Plan.AdaptiveStep && lane.Plan.StepLoss > 0 && lane.Settles == 1 &&
                lane.Clock.StepLoss == 0 && lane.Clock.Steps == 0 && lane.Clock.Seconds == 0 && lane.Clock.Requested == 0 &&
                (lane.Clock.Reasons & (L1Reason.AdaptiveStep | L1Reason.StepCap)) == 0 && lane.Rest == 0);
        }

        public static void ResetMatrix()
        {
            string failed = null;
            foreach (bool delayed in new[] { false, true })
            foreach (int capture in new[] { 0, 24, 60 })
            {
                var lane = new Lane { Capture = capture };
                float dt = capture > 0 ? 1f / capture : 1f / 24f;
                lane.Tick(dt);
                lane.Warp.Request();
                lane.Rest = .007f;
                if (delayed)
                {
                    lane.Delay = dt * 1.5f;
                    lane.Tick(dt);
                    if (lane.Sample.Kind != SkirtRuntimeClockKind.Skipped || !lane.Sample.Valid || lane.Runs != 1) failed = failed ?? "delay wait";
                    lane.Frame++;
                }
                else
                {
                    lane.Frame++;
                    lane.Reset();
                }
                lane.Late(dt);
                bool once = lane.SettleGeneration == 1 && lane.Runs == 1 && lane.Applies == 1 && lane.Settles == 0 && lane.Rest == 0 && !lane.Warp.Pending &&
                    lane.Sample.Kind == SkirtRuntimeClockKind.Reset && lane.Sample.Seconds == 0 && !lane.Layer2().Missing && lane.Layer2().Seconds == 0 &&
                    lane.Waits == 2 && (lane.Clock.Reasons & L1Reason.ResetDiscard) != 0 && lane.Clock.ResetLoss > 0 &&
                    (lane.Clock.Reasons & (L1Reason.StepCap | L1Reason.AdaptiveStep | L1Reason.ModeSwitchDiscard)) == 0 && lane.Clock.StepLoss == 0;
                lane.Tick(dt);
                bool next = lane.Runs == 2 && lane.Applies == 2 && lane.Sample.Kind == SkirtRuntimeClockKind.Normal && lane.Sample.Seconds == lane.Plan.ProcTime &&
                    lane.Plan.ProcTime > 0 && lane.SettleGeneration == 1;
                if (!once || !next) failed = failed ?? $"delayed={delayed} capture={capture} once={once} next={next}";
            }
            Af("af6-reset-delayed-and-immediate-by-exact-matrix", failed == null, failed ?? "one completion, nothing integrated or applied in that frame");

            // The public API may run after L2 has already finished the frame: the generation change waits for the next one.
            var late = new Lane();
            late.Tick(1f / 60f);
            bool force = false;
            int observed = late.SettleGeneration;
            SkirtLayer2Diagnostics.ConsumeSettleAndForceReset(ref force, ref observed, true, late.SettleGeneration);
            late.Reset();
            late.Tick(1f / 60f);
            bool notified = SkirtLayer2Diagnostics.ConsumeSettleAndForceReset(ref force, ref observed, true, late.SettleGeneration);
            bool again = SkirtLayer2Diagnostics.ConsumeSettleAndForceReset(ref force, ref observed, true, late.SettleGeneration);
            Af("af6-reset-after-layer2-notifies-next-frame-once", notified && !again && late.Runs == 2 && late.Layer2().Seconds > 0);

            var dead = new Lane { Initialized = false, Rest = .005f };
            dead.Warp.Request();
            bool refused = !dead.Reset() && dead.SettleGeneration == 0 && dead.Rest == .005f && dead.Warp.Pending && dead.Sample.Kind == SkirtRuntimeClockKind.None &&
                !dead.Completion.Suppresses(dead.Frame, dead.Generation);
            var completion = new SkirtResetCompletion();
            bool scoped = !completion.Suppresses(0, 0);
            completion.Mark(7, 2);
            scoped &= completion.Suppresses(7, 2) && !completion.Suppresses(8, 2) && !completion.Suppresses(7, 3);
            completion.Clear();
            Af("af6-reset-uninitialized-refused-and-scope-by-frame-generation", refused && scoped && !completion.Suppresses(7, 2));

            // Delay does not run down while either clock is stopped.
            var frozen = new Lane { Delay = .01f, Paused = true };
            frozen.Tick(1f / 60f);
            frozen.Paused = false;
            frozen.Scale = 0;
            frozen.Tick(1f / 60f);
            bool waiting = frozen.Delay == .01f && frozen.SettleGeneration == 0;
            frozen.Scale = 1;
            frozen.Tick(1f / 60f);
            Af("af6-reset-delay-frozen-by-both-stops", waiting && frozen.SettleGeneration == 1);
        }

        // ---- L1 to L2 --------------------------------------------------------------------------

        public static void RuntimeSample()
        {
            var s = new SkirtRuntimeClockSample();
            bool ok = !s.Valid && s.Kind == SkirtRuntimeClockKind.None;
            s.Publish(SkirtRuntimeClockKind.Skipped, 1, 1, 0);
            ok &= s.Valid && s.Seconds == 0;
            s.Publish(SkirtRuntimeClockKind.Normal, 1, 1, .01f);
            s.Publish(SkirtRuntimeClockKind.Normal, 1, 1, .02f);
            s.Publish(SkirtRuntimeClockKind.Skipped, 1, 1, 0);
            ok &= s.Kind == SkirtRuntimeClockKind.Normal && s.Seconds == .01f + .02f;
            s.Publish(SkirtRuntimeClockKind.Settle, 1, 1, 9);
            s.Publish(SkirtRuntimeClockKind.Normal, 1, 1, .01f);
            ok &= s.Kind == SkirtRuntimeClockKind.Settle && s.Seconds == 0 && s.Valid;
            s.Publish(SkirtRuntimeClockKind.Reset, 1, 1, 0);
            ok &= s.Kind == SkirtRuntimeClockKind.Reset;
            s.Publish(SkirtRuntimeClockKind.Normal, 1, 2, .03f);
            ok &= s.Kind == SkirtRuntimeClockKind.Normal && s.Seconds == .03f && s.JobInitGeneration == 2;
            s.Publish(SkirtRuntimeClockKind.Normal, 2, 2, .04f);
            ok &= s.Seconds == .04f && s.Frame == 2;
            Af("af6-runtime-clock-priority-and-same-generation-sum", ok);

            ok = true;
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity, -.001f })
            {
                s = default;
                s.Publish(SkirtRuntimeClockKind.Normal, 5, 1, .01f);
                s.Publish(SkirtRuntimeClockKind.Normal, 5, 1, bad);
                s.Publish(SkirtRuntimeClockKind.Normal, 5, 1, .01f);
                ok &= !s.Valid;
                s.Publish(SkirtRuntimeClockKind.Settle, 5, 1, 0);
                ok &= s.Valid && s.Seconds == 0;
            }
            s.Invalidate();
            Af("af6-runtime-clock-invalid-is-not-a-normal-zero", ok && !s.Valid);
        }

        public static void Layer2Resolution()
        {
            var s = new SkirtRuntimeClockSample();
            bool ok = true;
            foreach (float v in new[] { 0f, 1e-5f, .0125f, .2f })
            {
                s.Publish(SkirtRuntimeClockKind.Normal, 10, 3, v);
                var c = SkirtStepExecutionLogic.ResolveLayer2Clock(true, s, 10, 3);
                ok &= c.HasL1Time && !c.Missing && c.Seconds == v;
                s.Invalidate();
            }
            s.Publish(SkirtRuntimeClockKind.Normal, 10, 3, .0125f);
            var stale = SkirtStepExecutionLogic.ResolveLayer2Clock(true, s, 11, 3);
            var old = SkirtStepExecutionLogic.ResolveLayer2Clock(true, s, 10, 4);
            var none = SkirtStepExecutionLogic.ResolveLayer2Clock(true, default, 0, 0);
            var alone = SkirtStepExecutionLogic.ResolveLayer2Clock(false, s, 10, 3);
            foreach (var c in new[] { stale, old, none }) ok &= c.HasL1Time && c.Missing && c.Seconds == 0;
            Af("af6-layer2-clock-synchronized-missing-independent", ok && !alone.HasL1Time && !alone.Missing);

            // Zero drift without a common period proves nothing.
            var clock = new SkirtLayerClock(1);
            clock.NoteL1Reset(1, 1);
            clock.BeginL2(1, 1);
            clock.NoteL2(0);
            clock.Commit(1, 1, false);
            var t = clock.Totals;
            bool Gate(SkirtLayerClockTotals x) => x.HasCommonPeriod && Math.Abs(x.DriftSeconds) < 1e-6;
            bool empty = t.CommonFrames == 0 && t.DriftSeconds == 0 && !Gate(t) && t.SettleFrames == 1;
            var lane = new Lane();
            foreach (int fps in new[] { 20, 36, 60, 240 })
                for (int f = 0; f < fps; f++)
                {
                    lane.Tick(1f / fps);
                    clock.NoteL1Normal(lane.Frame + 1, 1, lane.Plan.ProcTime);
                    clock.BeginL2(1, lane.Frame + 1);
                    clock.NoteL2(lane.Layer2().Seconds);
                    clock.Commit(1, lane.Frame + 1, false);
                }
            t = clock.Totals;
            Af("af6-layer2-common-period-required-and-drift-zero", empty && Gate(t) && t.CommonFrames == 356 && t.DriftSeconds == 0, $"L1={t.L1Seconds} L2={t.L2Seconds}");
        }

        public static void PureCoreAndAllocations()
        {
            bool pure = true;
            foreach (string file in new[] { "SkirtStepClock.cs", "SkirtStepExecutionLogic.cs" })
            {
                string text = CleanupSource("src/SPCRSkirt.Core/Core/" + file);
                pure &= text.Length > 0 && !text.Contains("UnityEngine") && !text.Contains("Mathf") && !text.Contains("MathF") && !text.Contains("SkirtPipelineDiagnostics");
            }
            Af("af6-step-cores-free-of-unity-and-diagnostics", pure);

            var lane = new Lane { Rest = .001f };
            long start = 0;
            float sum = 0;
            for (int f = 0; f < 3000; f++)
            {
                if (f == 500) start = GC.GetAllocatedBytesForCurrentThread();
                lane.Capture = f % 400 < 40 ? 60 : 0;
                lane.Paused = f % 97 == 0;
                lane.Snap = f % 211 == 0;
                if (f % 61 == 0) lane.Warp.Request();
                if (f % 307 == 0) lane.Delay = .03f;
                if (f % 503 == 0) lane.Reset();
                lane.Tick(f % 7 == 0 ? .05f : .004f);
                sum += lane.Layer2().Seconds;
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Af("af6-step-execution-and-layer2-2500f-zero-gc", bytes == 0 && sum > 0 && lane.Settles > 0 && lane.SettleGeneration > lane.Settles, "bytes=" + bytes);
        }

        // ---- real deformer ---------------------------------------------------------------------

        private static float Sum(Vec3f[] values)
        {
            float total = 0;
            foreach (var v in values) total += (float)Math.Sqrt(v.SqrMagnitude);
            return total;
        }

        private static bool Same(Vec3f[] a, Vec3f[] b)
        {
            for (int i = 0; i < a.Length; i++)
                if (Bits(a[i].X) != Bits(b[i].X) || Bits(a[i].Y) != Bits(b[i].Y) || Bits(a[i].Z) != Bits(b[i].Z)) return false;
            return a.Length == b.Length;
        }

        private static bool Finite(Vec3f[] values)
        {
            foreach (var v in values)
                if (!SkirtStepClock.IsFinite(v.X) || !SkirtStepClock.IsFinite(v.Y) || !SkirtStepClock.IsFinite(v.Z)) return false;
            return true;
        }

        public static void SynchronizedDeformer()
        {
            Layer2DiagnosticsRecorder r = SkirtLayer2Diagnostics.Recorder;
            r.Disable();
            using (var alone = new D3Run(ClusterCullMode.AllInfluences))
            using (var synced = new D3Run(ClusterCullMode.AllInfluences) { L1Seconds = 1f / 60f })
            {
                bool same = true;
                for (int f = 0; f < D3Frames; f++)
                {
                    alone.Frame(f);
                    synced.Frame(f);
                    same &= Same(alone.Solver.FinalLocal, synced.Solver.FinalLocal) && Same(alone.Solver.Residual, synced.Solver.Residual);
                }
                Af("af6-synced-step-same-seconds-same-bits", same);
            }

            // Two renderers of one controller, recording ON and OFF: 0 s must be applied as 0 s to both.
            using (var on = new D3Run(ClusterCullMode.AllInfluences) { L1Seconds = 0f })
            using (var off = new D3Run(ClusterCullMode.AllInfluences) { L1Seconds = 0f })
            {
                bool same = true, seconds = true;
                var clock = new SkirtLayerClock(41);
                for (int n = 0; n < D3Frames; n++)
                {
                    r.Disable();
                    off.Frame(n);
                    r.ResetForSession(41, 0, 0, 0);
                    r.BeginFrame(41);
                    on.Solver.LayerClock = clock;
                    clock.BeginL2(1, n);
                    on.Frame(n);
                    clock.Commit(41, n, false);
                    r.CommitFrame(41);
                    same &= Same(on.Solver.FinalLocal, off.Solver.FinalLocal) && Same(on.Solver.Residual, off.Solver.Residual) && on.Solver.State == off.Solver.State;
                }
                seconds &= clock.Totals.L2OnlyFrames > 30 && clock.Totals.L2OnlySeconds == 0;
                foreach (float s in new[] { 5e-4f, .2f })
                {
                    double before = clock.Totals.L2OnlySeconds;
                    r.ResetForSession(41, 0, 0, 0);
                    r.BeginFrame(41);
                    on.L1Seconds = s;
                    clock.BeginL2(1, 1000);
                    on.Frame(2);
                    clock.Commit(41, 1000, false);
                    r.CommitFrame(41);
                    seconds &= Math.Abs(clock.Totals.L2OnlySeconds - before - s) < 1e-9;
                }
                r.Disable();
                Af("af6-synced-zero-second-on-off-and-two-renderers", same && seconds, "frames=" + clock.Totals.L2OnlyFrames);
            }

            using (var hold = new D3Run(ClusterCullMode.AllInfluences) { L1Seconds = 1f / 60f })
            using (var decay = new D3Run(ClusterCullMode.AllInfluences) { L1Seconds = 1f / 60f })
            {
                foreach (var run in new[] { hold, decay }) for (int f = 0; f <= 2; f++) run.Frame(f);
                hold.L1Seconds = 0f;
                hold.Frame(3);
                decay.Frame(3);
                float held = Sum(hold.Solver.Residual), first = held;
                for (int n = 0; n < 30; n++) { hold.Frame(3); decay.Frame(3); }
                held = Sum(hold.Solver.Residual);
                float decayed = Sum(decay.Solver.Residual);
                Af("af6-synced-zero-second-stops-only-decay", first > 0 && held > first * .5f && decayed < held * .1f, $"first={first} held={held} decayed={decayed}");

                // Contact appearing while the clock stands still is still projected.
                float before = Sum(hold.Solver.FinalWorld);
                hold.Frame(5);
                bool contact = hold.Solver.FinalWorld[2].SqrMagnitude > 0 && Sum(hold.Solver.FinalWorld) != before;
                hold.L1Seconds = .2f;
                hold.Frame(3);
                Af("af6-synced-zero-second-still-projects-contact", contact && Sum(hold.Solver.Residual) < held, "after 0.2 s=" + Sum(hold.Solver.Residual));
            }

            using (var grab = new D3Run(ClusterCullMode.AllInfluences) { L1Seconds = 0f })
            {
                grab.Frame(8);
                grab.Frame(9);
                bool pinched = grab.Solver.FinalWorld[7].X > .01f;
                grab.Frame(10);
                bool hidden = grab.Solver.HasResidual;
                float left = (float)Math.Sqrt(grab.Solver.FinalWorld[7].SqrMagnitude);
                Af("af6-synced-zero-second-grab-release", pinched && SkirtStepClock.IsFinite(left) && left <= .0201f, $"left={left} residual={hidden}");
            }

            bool finite = true;
            foreach (float speed in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -30f })
            foreach (float s in new[] { 0f, 1f / 60f })
                using (var run = new D3Run(ClusterCullMode.AllInfluences) { L1Seconds = s })
                {
                    run.Config.SurfaceDeformReturnSpeed = speed;
                    for (int f = 0; f <= 2; f++) run.Frame(f);
                    float hit = Sum(run.Solver.Residual);
                    for (int n = 0; n < 60; n++) run.Frame(3);
                    finite &= Finite(run.Solver.FinalLocal) && Finite(run.Solver.Residual) && Sum(run.Solver.Residual) <= hit * 2f;
                }
            Af("af6-synced-non-finite-return-speed-stays-bounded", finite &&
                SkirtSurfaceSolver.SanitizeDecay(float.NaN, 0f) == 1f && SkirtSurfaceSolver.SanitizeDecay(float.NaN, .1f) == 0f);

            using (var run = new D3Run(ClusterCullMode.AllInfluences) { L1Seconds = 0f })
            {
                for (int f = 0; f <= 2; f++) run.Frame(f);
                long settle = run.Solver.SettleSkips;
                for (int n = 0; n < 20; n++) run.Frame(2);
                bool settled = run.Solver.SettleSkips > settle;

                // Reset requested while hidden is kept until the renderer returns, and no stale residual comes back at 0 s.
                run.Smr.enabled = false;
                run.Frame(4);
                bool hidden = !run.Solver.HasResidual;
                run.Smr.enabled = true;
                run.Frame(1);
                bool shown = !run.Solver.HasResidual && Sum(run.Solver.Residual) == 0;
                long rest = run.Solver.RestSkips;
                for (int n = 0; n < 20; n++) run.Frame(1);
                bool rested = run.Solver.RestSkips > rest;
                Af("af6-synced-zero-second-skips-hidden-reset-and-reshow", settled && hidden && shown && rested);

                // FK pause: neither time nor contact reaches the display; the reset on return starts clean.
                for (int f = 0; f <= 2; f++) run.Frame(f);
                run.Solver.SetPaused(true);
                float frozen = Sum(run.Solver.Residual);
                run.L1Seconds = .2f;
                run.Frame(3);
                bool paused = Sum(run.Solver.Residual) == frozen || !run.Solver.HasResidual;
                run.Solver.SetPaused(false);
                run.L1Seconds = 0f;
                run.Frame(0);
                Af("af6-synced-fk-pause-and-clean-return", paused && Sum(run.Solver.Residual) == 0);
            }
        }
    }
}
