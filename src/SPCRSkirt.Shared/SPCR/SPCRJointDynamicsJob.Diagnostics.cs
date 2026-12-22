using System.Diagnostics;
using System.Text;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using UnityEngine;
#if KKS
using Unity.Collections;
#else
using SPCR.KKCompat;
#endif

namespace SPCR
{
    public partial class SPCRJointDynamicsJob
    {
        // Main thread only. The scheduled copy receives only the enable bit and Owned buffers.
        private L1History _history;
        internal int InitializationGeneration => _generation;
        private L1Record _record;
        private int _generation;
        private bool _tracing;
        private long _settleStart;

        private static long Timestamp() => Stopwatch.GetTimestamp();

        internal void BeginTrace(L1History history, L1Key call, L1Time time)
        {
            _history = history;
            _record = new L1Record { Key = call, Time = time };
            _tracing = true;
            if (call.Kind == L1Kind.Settle) _settleStart = Timestamp();
        }

        // Only after the existing wait. Settle calls this once, outside its iteration loop.
        private void PrepareTrace()
        {
            _owned.Execution[0] = new L1Execution { Key = _record.Key };
            for (int slot = 0; slot < MaxGrabPins; ++slot)
                _owned.TracePins[slot] = InputSample(_owned.GrabPins[slot]);
        }

        private static L1Pin InputSample(GrabPinR pin)
        {
            var v = pin.TargetPosition;
            return new L1Pin { Point = pin.PointIndex, TargetId = pin.TargetId, Input = new Vec3f(v.x, v.y, v.z) };
        }

        private void ObserveBone(int slot, L1Pin sample)
        {
            if ((uint)sample.Point >= (uint)_PointTransforms.Length) return;
            var transform = _PointTransforms[sample.Point];
            if (transform == null) return;
            var v = transform.position;
            sample.Bone = new Vec3f(v.x, v.y, v.z);
            sample.Displayed = 1;
            if (sample.Resolved != 0 && sample.Error > 1e-6f) sample.Causes |= PinCause.BoneShift;
            _record.SetPin(slot, sample);
        }

        // Early / reset delay: do not touch NativeArrays, even for a previously published pin.
        internal void SkipTrace(GrabPinR[] inputs)
        {
            if (!_tracing) return;
            for (int slot = 0; slot < MaxGrabPins; ++slot)
                if (inputs[slot].Active != 0) ObserveBone(slot, InputSample(inputs[slot]));
            _record.NanResets = _nanResets.Total;
            _history.Commit(ref _record);
            _tracing = false;
        }

        private void CompleteTrace()
        {
            if (_record.Key.Kind == L1Kind.Settle) _record.SettleTicks = Timestamp() - _settleStart;
            if (_record.Key.Frame != Time.frameCount || _record.Key.Generation != _generation)
            {
                _history.Cancel();
                _tracing = false;
                return;
            }
            _record.Job = _owned.Execution[0];
            _record.Applications = 1;
            _record.NanResets = _nanResets.Observe(_owned.NanResetCounter[0]);
            for (int slot = 0; slot < MaxGrabPins; ++slot)
                if (_owned.GrabPins[slot].Active != 0) ObserveBone(slot, _owned.TracePins[slot]);
            _record.Bone = Measure(new Bones { Transforms = _PointTransforms }, _owned.PointsR, _owned.Work,
                _owned.Constraints, _owned.PointCount, _owned.ConstraintCount);
            _history.Commit(ref _record);
            _tracing = false;
        }

        private void RetireTrace()
        {
            if (_owned.NanResetCounter.IsCreated)
                _nanResets.Retire(_owned.NanResetCounter[0]);
            if (_tracing) _history.Cancel();
            _tracing = false;
        }

        private interface IPositions { Vector3 At(int i); }

        private struct Bones : IPositions
        {
            public Transform[] Transforms;
            public Vector3 At(int i) => Transforms[i] == null ? Vector3.zero : Transforms[i].position;
        }

        private struct Positions : IPositions
        {
            public NativeArray<PointRW> Points;
            public Vector3 At(int i) => Points[i].Position_Current;
        }

        private static L1Stretch Measure<T>(T positions, NativeArray<PointR> points, NativeArray<PointWork> work,
            NativeArray<Constraint> edges, int count, int edgeCount) where T : struct, IPositions
        {
            var stretch = new L1Stretch();
            for (int i = 0; i < count; ++i)
            {
                var p = points[i];
                if (p.Weight <= 0 || p.Parent < 0) continue;
                stretch.AddVertical((positions.At(i) - positions.At(p.Parent)).magnitude,
                    p.ParentLength, work[i].Stretch.Allocation);
            }
            for (int i = 0; i < edgeCount; ++i)
            {
                var edge = edges[i];
                if (edge.Type != SPCRJointDynamicsController.ConstraintType.Structural_Horizontal) continue;
                int a = edge.IndexA, b = edge.IndexB;
                stretch.AddHorizontal((positions.At(a) - positions.At(b)).magnitude, edge.Length,
                    (points[a].HorizontalSlack + points[b].HorizontalSlack) * .5f);
            }
            return stretch;
        }

        partial struct JobExecuteSimulation
        {
            private void TraceStretch(bool contact)
            {
                var value = Measure(new Positions { Points = PointsRW }, PointsR, Work, Constraints, PointCount, ConstraintCount);
                var execution = Execution[0];
                if (contact)
                {
                    execution.Contact.Merge(value);
                    for (int i = 0; i < MaxGrabPins; ++i)
                    {
                        var pin = TracePins[i];
                        pin.Resolved = 0;
                        pin.Contact = ToCore(Pins[i].Target);
                        TracePins[i] = pin;
                    }
                }
                else execution.Limit.Merge(value);
                Execution[0] = execution;
            }

            private void TraceContact(int slot, Vector3 target)
            {
                var pin = TracePins[slot];
                pin.Causes |= PinCause.Contact;
                pin.PeakContact = Mathf.Max(pin.PeakContact, (ToCore(target) - pin.Reach).Magnitude);
                TracePins[slot] = pin;
            }

            private void TraceResolved()
            {
                var execution = Execution[0];
                for (int i = 0; i < MaxGrabPins; ++i)
                {
                    var pin = Pins[i];
                    if (pin.Valid == 0) continue;
                    var sample = TracePins[i];
                    var point = PointsR[sample.Point];
                    PinCause cause = pin.Missed != 0 ? PinCause.Incompatible : PinCause.None;
                    if (pin.Weight < 1f) cause |= PinCause.Partial;
                    if (BlendRatio > 0 || point.ForceFadeRatio > 0) cause |= PinCause.Blend;
                    if (IsFakeWave && point.Child == -1) cause |= PinCause.Wave;
                    if (point.HasSingularParentScale != 0) cause |= PinCause.Singular;
                    sample.Solve(ToCore(pin.Raw), sample.Reach, sample.Contact, ToCore(pin.Target), cause);
                    TracePins[i] = sample;
                    ++execution.Resolutions;
                }
                Execution[0] = execution;
            }
        }

        internal void AppendTrace(StringBuilder sb, L1History h)
        {
            if (h == null) return;
            var s = h.Summarize();
            double ms = 1000.0 / Stopwatch.Frequency;
            sb.AppendLine($"    L1 session={h.Session} calls={h.Count}/{L1History.Capacity} wraps={h.Wraps} overwritten={h.Overwritten} missing={h.Missing} rejected={h.Rejected} normal={s.Normal} settle={s.Settles} executions={s.Executions} applications={s.Applications} NaNResets(last/lifetime)={s.NanResets}/{_nanResets.Total}");
            sb.AppendLine($"      Settle subset executions={s.SettleExecutions} steps={s.SettleSteps} applications={s.SettleApplications} execute={s.SettleExecuteTicks * ms:F3}ms bone={s.SettleBoneTicks * ms:F3}ms");
            sb.AppendLine($"      totals(ms) execute={s.ExecuteTicks * ms:F3} peak={s.PeakTicks * ms:F3} wait={s.WaitTicks * ms:F3} bone={s.BoneTicks * ms:F3} settle(inclusive)={s.SettleTicks * ms:F3}");
            sb.AppendLine($"      reasons={s.Reasons} noIntegration={s.NoIntegration} early={s.Early} delay={s.Delay} paused={s.Paused} recording={s.Recording} seek={s.Seek} loss(s) input={s.InputLoss:F6} step={s.StepLoss:F6}");
            string gate = s.QualityEligible == 0 ? "UNVERIFIED" : s.QualityFailed == 0 ? "PASS" : "FAIL";
            sb.AppendLine($"      frames={s.Frames} no-integration hold samples={s.Held} rawMax={s.WorstHeld * 1000:F3}mm");
            sb.AppendLine($"      requested={s.Requested} integrated={s.Integrated}/{s.IntegratedSeconds:F6}s initial={s.Initial:F6}s exactCapture={s.ExactCapture} inputCaps={s.InputCaps} stepCaps={s.StepCaps}");
            sb.AppendLine($"      peaks(m) interpolation={s.PeakInterpolation:F6} reach={s.PeakReach:F6} contact={s.PeakContact:F6} final={s.PeakFinal:F6}");
            sb.AppendLine($"      pins causes={s.Causes} resolutions={s.Resolutions} displayed={s.Displayed} rawMax={s.WorstDisplay * 1000:F3}mm holdMax={s.LongestHold:F6}s recoveries={s.Recoveries} recoveryRawMax={s.WorstRecovery * 1000:F3}mm");
            sb.AppendLine($"      final-solution difference valid={s.Valid} failed={s.Failed} worst={s.WorstError * 1000:F3}mm (separate from the 1mm quality gate)");
            sb.AppendLine($"      quality(1mm) gate={gate} eligible={s.QualityEligible} failed={s.QualityFailed} rawMax={s.WorstQualityRaw * 1000:F3}mm (eligible = non-contact, reachable, fully pinned, no blend/wave/singular/final shift)");
            sb.AppendLine($"      colliders active={s.ActiveColliders} broadphasePassed={s.BroadphasePassed} contacts point={s.PointContacts} edge={s.EdgeContacts} face={s.FaceContacts}");
            AppendStretch(sb, "contact", s.Contact);
            AppendStretch(sb, "limit", s.Limit);
            AppendStretch(sb, "bone", s.Bone);
            if (h.Count == 0) return;
            var r = h.At(h.Count - 1);
            var t = r.Time;
            sb.AppendLine($"      last frame={r.Key.Frame} instance={r.Key.Instance} generation={r.Key.Generation} seq={r.Key.Sequence} order={(SPCRJointDynamicsController.eExecutionOrder)r.Key.Order} kind={r.Key.Kind} reasons={t.Reasons} dt(s) input={t.Input:F7} scaled={t.Scaled:F7} accepted={t.Accepted:F7} initial={t.Initial:F7} rest={t.Before:F7}->{t.After:F7} requested={t.Requested} steps={r.Job.Steps} integrated={r.Job.Seconds:F7}");
            for (int slot = 0; slot < MaxGrabPins; ++slot)
            {
                var p = r.Pin(slot);
                if (p.Displayed == 0) continue;
                sb.AppendLine($"      pin[{slot}] valid={r.Valid(p)} causes={p.Causes} input={Format(p.Input)} bone={Format(p.Bone)} rawError={p.DisplayError:F6}");
                if (p.Resolved != 0)
                    sb.AppendLine($"        interpolated={Format(p.Interpolated)} reach={Format(p.Reach)} contact={Format(p.Contact)} final={Format(p.Final)} error={p.Error:F6} peaks(m)={p.PeakInterpolation:F6}/{p.PeakReach:F6}/{p.PeakContact:F6}/{p.PeakFinal:F6}");
            }
        }

        private static string Format(Vec3f v) => $"({v.X:F6},{v.Y:F6},{v.Z:F6})";

        private static void AppendStretch(StringBuilder sb, string stage, L1Stretch value)
        {
            sb.AppendLine($"      stretch {stage} vertical={value.Vertical:F6}m horizontal={value.Ratio:F5}x slackExcess={value.Excess:F6}m zeroLength={value.ZeroLength}");
        }
    }
}
