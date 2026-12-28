using System;
using System.Collections.Generic;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;

internal static partial class Program
{
    private static void TestL1DiagnosticsAd6()
    {
        Ad6.SessionAndOwnership();
        Ad6.Settle();
        Ad6.ClockAndGate();
        Ad6.BranchesAndStretch();
        Ad6.Allocations();
        TestColliderCompactAndRealJobAd6();
    }

    private static class Ad6
    {
        private const float Dt = 1f / 144, Step = 1f / 120;

        // The accounting a real 120 Hz controller would produce for one call.
        private static L1Time OneStep(L1Time time)
        {
            var input = SkirtStepClock.Accept(Step, 1f, .05f, false, false, 0);
            time.Process(SkirtStepClock.Plan(input, 0, 60, 2, 2));
            return time;
        }

        private static L1Record Call(L1History h, int frame, int id = 12, int order = 0,
            int generation = 1, L1Kind kind = L1Kind.Normal, int iterations = 1)
        {
            var key = h.Begin(frame, id, generation, order, kind);
            var r = new L1Record { Key = key, Applications = 1, WaitTicks = 3, BoneTicks = 7 };
            r.Job.Key = key;
            r.Time.Input = Dt;
            r.Time.Accept(SkirtStepClock.Accept(Dt, 1f, .05f, false, false, 0));
            if (kind == L1Kind.Normal) r.Time = OneStep(r.Time);
            var pin = new L1Pin { Displayed = 1, Input = new Vec3f(.002f, 0, 0), Point = 2, TargetId = 7 };
            for (int i = 0; i < iterations; ++i)
            {
                r.Job.FinishIteration(10 + i, 1, Step);
                // Only the first non-final pass encounters the obstacle.
                var contact = i == 0 && iterations > 1 ? Vec3f.Zero : pin.Input;
                pin.Solve(pin.Input, pin.Input, contact, contact, PinCause.None);
                ++r.Job.Resolutions;
            }
            pin.Bone = pin.Final;
            r.SetPin(0, pin);
            return r;
        }

        public static void SessionAndOwnership()
        {
            L1History first = null, second = null;
            var capture = new L1Capture();
            capture.Attach(ref first);
            bool off = first == null && !capture.Enabled;
            capture.Configure(true);
            capture.Attach(ref first);
            capture.Attach(ref second);
            bool empty = first.Count == 0 && first.Summarize().Valid == 0 && second.Count == 0;
            var a = Call(first, 1);
            var b = Call(second, 1, 13, 1);
            bool ok = !a.Job.Key.Matches(b.Key) && second.Commit(ref b) && first.Commit(ref a);
            capture.Attach(ref first);
            ok &= first.Count == 1 && first.At(0).Key.Order == 0 && second.At(0).Key.Order == 1;
            capture.Configure(false);
            capture.Attach(ref first);
            ok &= first.Count == 1 && capture.Session == 1;
            capture.Configure(true);
            capture.Attach(ref first);
            Check("ad6 OFF/ON, empty, Default/AfterDefault", off && empty && ok && first.Count == 0 &&
                second.Count == 1 && first.Session == 2, "independent histories, reverse completion");

            var h = new L1History(3);
            for (int i = 0; i < 8; ++i)
            {
                var r = Call(h, i);
                ok &= h.Commit(ref r);
            }
            var duplicate = h.At(2);
            ok &= !h.Commit(ref duplicate);
            var stale = Call(h, 8, generation: 2);
            stale.Job.Key.Generation = 1;
            ok &= !stale.Valid(stale.Pin(0)) && !h.Commit(ref stale);
            stale.Job.Key = stale.Key;
            --stale.Job.Key.Sequence;
            ok &= !stale.Valid(stale.Pin(0)) && !h.Commit(ref stale);
            h.Cancel();
            Check("ad6 wrap, duplicate, stale and missing", ok && h.Wraps == 2 && h.Overwritten == 5 &&
                h.At(0).Key.Frame == 5 && h.At(2).Key.Frame == 7 && h.Rejected == 3 && h.Missing == 1,
                $"wraps={h.Wraps} overwritten={h.Overwritten} rejected={h.Rejected} missing={h.Missing}");
        }

        public static void Settle()
        {
            var h = new L1History(4);
            var first = Call(h, 10, kind: L1Kind.Settle);
            first.Time.Reasons = L1Reason.Initial;
            first.SettleTicks = 19;
            var hidden = first.Pin(0);
            hidden.Bone = Vec3f.Zero;
            first.SetPin(0, hidden);
            bool ok = h.Commit(ref first);
            var second = Call(h, 10, kind: L1Kind.Settle, iterations: 3);
            second.Time.Reasons = L1Reason.Explicit;
            second.SettleTicks = 50;
            ok &= h.Commit(ref second);
            var snap = Call(h, 11, kind: L1Kind.Settle);
            snap.Time.Reasons = L1Reason.RootRotation;
            snap.SettleTicks = 20;
            ok &= h.Commit(ref snap);
            var s = h.Summarize();
            var pin = second.Pin(0);
            Check("ad6 Settle 1+3, same frame, pose snap", ok && first.Key.Sequence != second.Key.Sequence &&
                s.Settles == 3 && s.Normal == 0 && s.Valid == 0 && s.Executions == 5 && s.Applications == 3 &&
                s.SettleExecutions == 5 && s.SettleApplications == 3 && s.Frames == 2 && s.Displayed == 2 && s.WorstDisplay == 0 &&
                s.Resolutions == 5 && s.ExecuteTicks == 53 && s.PeakTicks == 12 && s.SettleTicks == 89 &&
                (s.Causes & PinCause.Contact) != 0 && pin.PeakContact == .002f && pin.Contact.X == .002f &&
                (s.Reasons & L1Reason.RootRotation) != 0 && h.Missing == 0 && h.Rejected == 0,
                $"executions={s.Executions} applied={s.Applications} causes={s.Causes}");
        }

        public static void ClockAndGate()
        {
            var time = new L1Time { Input = .1f, Before = .003f, Initial = .002f };
            var input = SkirtStepClock.Accept(time.Input, 2f, .05f, false, false, 0);
            time.Accept(input);
            // 53 ms against 2 x 12.5 ms: 28 ms are left, 3 whole substeps are lost and 3 ms carry over.
            time.Process(SkirtStepClock.Plan(input, time.Before, 60, 2, 1));
            var exact = new L1Time { Reasons = L1Reason.Recording | L1Reason.ExactCapture };
            input = SkirtStepClock.Accept(.1f, 1f, .05f, false, true, 10);
            exact.Accept(input);
            exact.Process(SkirtStepClock.Plan(input, 0, 60, 2, 2));
            Check("ad6 clock modes and losses", time.Requested == 6 && time.Steps == 2 &&
                time.Reasons == (L1Reason.InputCap | L1Reason.StepCap | L1Reason.AdaptiveStep) && Math.Abs(time.InputLoss - .15f) < 1e-6f &&
                Math.Abs(time.StepLoss - 3 * Step) < 1e-6f && Math.Abs(time.After - .003f) < 1e-6f && exact.Steps == 8 &&
                exact.Seconds == .1f && exact.StepLoss == 0 && exact.InputLoss == 0,
                $"inputLoss={time.InputLoss} stepLoss={time.StepLoss}");

            var h = new L1History(12);
            var held = Call(h, 20);
            held.Time = new L1Time { Input = Dt };
            input = SkirtStepClock.Accept(Dt, 1f, .05f, false, false, 0);
            held.Time.Accept(input);
            held.Time.Process(SkirtStepClock.Plan(input, 0, 60, 2, 2));
            held.Job = new L1Execution { Key = held.Key };
            held.Job.FinishIteration(5, 0, 0);
            var pin = held.Pin(0);
            pin.Bone = Vec3f.Zero;
            held.SetPin(0, pin); // Even stale resolved data cannot enter the gate.
            bool ok = h.Commit(ref held);
            var s = h.Summarize();
            ok &= s.NoIntegration == 1 && s.Valid == 0 && s.Failed == 0 && s.WorstDisplay == .002f &&
                held.Time.After == Dt && held.Time.Steps == 0 && held.Time.Requested == 0;
            var recovered = Call(h, 21);
            ok &= h.Commit(ref recovered);
            s = h.Summarize();
            Check("ad6 144 Hz hold and recovery", ok && s.Valid == 1 && s.Failed == 0 && s.Recoveries == 1 &&
                s.Held == 1 && s.WorstHeld == .002f &&
                s.LongestHold == Dt && s.WorstRecovery == 0 && s.WaitTicks == 6 && s.BoneTicks == 14 &&
                s.ExecuteTicks == 15, $"displayMax={s.WorstDisplay} valid={s.Valid} recoveries={s.Recoveries}");

            foreach (var reason in new[] { L1Reason.Paused, L1Reason.Early, L1Reason.Delay, L1Reason.Seek, L1Reason.Warp })
            {
                var excluded = Call(h, 22 + h.Count);
                excluded.Time = new L1Time { Reasons = reason };
                if (reason == L1Reason.Paused)
                    excluded.Time.Process(SkirtStepClock.Plan(SkirtStepClock.Accept(Step, 1f, .05f, true, false, 0), 0, 60, 2, 2));
                else excluded.Time = OneStep(excluded.Time);
                if (reason == L1Reason.Paused) ok &= excluded.Time.Steps == 0 && excluded.Time.Seconds == 0;
                if (reason == L1Reason.Early || reason == L1Reason.Delay)
                {
                    excluded.Applications = 0;
                    excluded.Job = default;
                    excluded.Time.Steps = 0;
                }
                ok &= !excluded.Valid(excluded.Pin(0)) && h.Commit(ref excluded);
            }
            var fail = Call(h, 40);
            fail.SetPin(0, pin);
            ok &= h.Commit(ref fail);
            s = h.Summarize();
            Check("ad6 quality gate excludes skip, pause, Seek and Warp", ok && s.Valid == 2 && s.Failed == 1 &&
                s.Early == 1 && s.Delay == 1 && s.Seek == 1 && s.Paused == 1, $"valid={s.Valid} failed={s.Failed}");

            // P1-05: the 1mm quality gate uses |Bone - Input| of eligible samples only.
            // Contact / Reach / Partial / Blend / Wave / Singular / FinalShift / Incompatible exclude a sample
            // even when it stays execution-valid.
            var qh = new L1History(16);
            foreach (var cause in new[]
            {
                PinCause.Contact, PinCause.Reach, PinCause.Incompatible, PinCause.Partial,
                PinCause.Blend, PinCause.Wave, PinCause.Singular, PinCause.FinalShift
            })
            {
                var excluded = Call(qh, 100 + qh.Count);
                var excludedPin = excluded.Pin(0);
                excludedPin.Causes |= cause;
                excludedPin.Bone = new Vec3f(.5f, 0, 0); // 500 mm raw error, must not enter the gate
                excluded.SetPin(0, excludedPin);
                ok &= qh.Commit(ref excluded);
            }
            var qs = qh.Summarize();
            bool excludedOk = qs.Valid == 8 && qs.QualityEligible == 0 && qs.QualityFailed == 0 &&
                qs.WorstQualityRaw == 0;

            var eligible = Call(qh, 200);
            var eligiblePin = eligible.Pin(0);
            eligiblePin.Bone = new Vec3f(.004f, 0, 0); // 2 mm raw error on an eligible sample
            eligible.SetPin(0, eligiblePin);
            ok &= qh.Commit(ref eligible);
            var passing = Call(qh, 201);
            ok &= qh.Commit(ref passing);
            qs = qh.Summarize();

            Check("ad6 p105 quality gate uses DisplayError of eligible samples only",
                ok && excludedOk && qs.QualityEligible == 2 && qs.QualityFailed == 1 &&
                Math.Abs(qs.WorstQualityRaw - .002f) < 1e-6f && qs.Valid == 10 &&
                Math.Abs(qs.WorstError - .498f) < 1e-5f,
                $"eligible={qs.QualityEligible} qualityFailed={qs.QualityFailed} rawMax={qs.WorstQualityRaw} " +
                $"valid={qs.Valid} finalSolutionWorst={qs.WorstError} excludedEligible={excludedOk}");
        }

        public static void BranchesAndStretch()
        {
            var chain = CreateLinearChain(4);
            var excluded = new MockBoneNode("excluded");
            chain[0].Children.Add(excluded);
            chain[1].Children.Add(new MockBoneNode("b"));
            chain[1].Children.Add(new MockBoneNode("c"));
            chain[2].Children.Add(new MockBoneNode("trimmed"));
            var hierarchy = new MockBoneHierarchy
            {
                Exclusions = new HashSet<MockBoneNode> { excluded },
                NotRolls = new HashSet<MockBoneNode> { chain[1] },
                HasReadableWeightInfo = true,
                ReadableWeighted = new HashSet<MockBoneNode> { chain[2] }
            };
            int trimmed = 0, skipped = 0;
            var steps = new List<SkirtBuiltPointStep<MockBoneNode>>();
            SkirtChainBuildLogic.TraverseChainTree(chain[0], 2, 0, true, true, ref hierarchy,
                new HashSet<MockBoneNode>(), steps, null, ref trimmed, ref skipped, out _);
            var counts = new SkirtBranchCounts();
            foreach (var step in steps) counts.Add(step);
            Check("ad6 original vs effective branch parents", counts.OriginalChildren == 4 && counts.BuiltChildren == 3 &&
                counts.OriginalBranches == 2 && counts.BuiltBranches == 1 && skipped == 1 && trimmed == 2,
                $"parents={counts.OriginalBranches}->{counts.BuiltBranches} children={counts.OriginalChildren}->{counts.BuiltChildren}");

            var stretch = new L1Stretch();
            stretch.AddVertical(3, 1, 2);
            stretch.AddHorizontal(4, 2, .5f);
            stretch.AddHorizontal(1, 0, 0);
            var h = new L1History(2);
            var counter = new L1NanResets();
            var first = Call(h, 1);
            first.Job.Contact = stretch;
            first.Job.Limit = new L1Stretch { Vertical = .5f };
            first.Job.AddColliderStats(9, 4, 12, 3, 2);
            first.Bone = new L1Stretch { Vertical = .25f };
            first.NanResets = counter.Observe(2);
            h.Commit(ref first);
            counter.Retire(3); // one more reset after the last completed sample
            var next = Call(h, 2, generation: 2);
            next.Job.AddColliderStats(10, 5, 8, 1, 0);
            next.NanResets = counter.Observe(1);
            h.Commit(ref next);
            var s = h.Summarize();
            Check("ad6 stretch, zero length and reset across generations", s.Contact.Vertical == 1 &&
                s.Contact.Ratio == 2 && s.Contact.Excess == 1.5f && s.Contact.ZeroLength == 1 &&
                s.Limit.Vertical == .5f && s.Bone.Vertical == .25f && s.NanResets == 4 && counter.Observe(1) == 4 &&
                s.ActiveColliders == 19 && s.BroadphasePassed == 9 &&
                s.PointContacts == 20 && s.EdgeContacts == 4 && s.FaceContacts == 2,
                $"ratio={s.Contact.Ratio} zero={s.Contact.ZeroLength} resets={s.NanResets} cols={s.ActiveColliders}/{s.BroadphasePassed} contacts={s.PointContacts}/{s.EdgeContacts}/{s.FaceContacts}");
        }

        public static void Allocations()
        {
            var history = new L1History();
            for (int i = 0; i < 500; ++i)
            {
                var r = Call(history, i);
                history.Commit(ref r);
            }
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 500; i < 10000; ++i)
            {
                var r = Call(history, i, iterations: 1);
                history.Commit(ref r);
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Check("ad6 steady recording GC", bytes == 0 && history.Count >= 8640 && history.Wraps == 1 &&
                history.Missing == 0 && history.Rejected == 0, $"bytes={bytes} retained={history.Count}");
        }
    }
}
