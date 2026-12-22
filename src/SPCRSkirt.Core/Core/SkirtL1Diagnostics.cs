using System;
using SPCRSkirt.Deform;

namespace SPCRSkirt.Core
{
    internal enum L1Kind { Normal, Settle }

    [Flags]
    internal enum L1Reason
    {
        None = 0, Recording = 1, ExactCapture = 2, Paused = 4, Early = 8, Delay = 16,
        Seek = 32, Warp = 64, Cooldown = 128, RootMove = 256, RootRotation = 512,
        ColliderRotation = 1024, Initial = 2048, Explicit = 4096, InputCap = 8192, StepCap = 16384,
        StoppedClock = 32768
    }

    internal struct L1Time
    {
        public L1Reason Reasons;
        public float Input, Scaled, Accepted, Initial, Before, After, InputLoss, StepLoss;
        public int Requested, Steps;
        public float Seconds;

        public void Accept(float scaled, float accepted)
        {
            Scaled = scaled;
            Accepted = accepted;
            InputLoss = Math.Max(0f, scaled - accepted);
            if (InputLoss > 0) Reasons |= L1Reason.InputCap;
        }

        // Observe the controller's actual decision, including the placeholder substep.
        public void Process(int requested, int scheduled, float available, float processed, float remaining)
        {
            Requested = requested;
            After = remaining;
            if ((Reasons & L1Reason.ExactCapture) == 0 && requested > scheduled)
            {
                StepLoss = Math.Max(0f, available - processed - remaining);
                Reasons |= L1Reason.StepCap;
            }
            if (processed > 0 && (Reasons & L1Reason.Paused) == 0)
            {
                Steps = scheduled;
                Seconds = processed;
            }
        }
    }

    internal struct L1Key
    {
        public int Frame, Instance, Generation, Sequence, Order;
        public L1Kind Kind;

        public bool Matches(L1Key other)
        {
            return Sequence != 0 && Sequence == other.Sequence && Generation == other.Generation &&
                Frame == other.Frame && Instance == other.Instance && Kind == other.Kind && Order == other.Order;
        }
    }

    [Flags]
    internal enum PinCause
    {
        None = 0, Interpolation = 1, Reach = 2, Contact = 4, Incompatible = 8,
        FinalShift = 16, Blend = 32, Wave = 64, Singular = 128, BoneShift = 256, Partial = 512
    }

    // Numeric only. Four independent slots, with no references inside the Job buffers.
    internal struct L1Pin
    {
        public int Point, TargetId, Displayed, Resolved;
        public PinCause Causes;
        public Vec3f Input, Interpolated, Reach, Contact, Final, Bone;
        public float PeakInterpolation, PeakReach, PeakContact, PeakFinal;
        public float DisplayError => (Bone - Input).Magnitude;
        public float Error => (Bone - Final).Magnitude;

        public void Solve(Vec3f interpolated, Vec3f reach, Vec3f contact, Vec3f final, PinCause causes)
        {
            Interpolated = interpolated;
            Reach = reach;
            Contact = contact;
            Final = final;
            Resolved = 1;
            Causes |= causes;
            Observe((Input - interpolated).Magnitude, ref PeakInterpolation, PinCause.Interpolation);
            Observe((interpolated - reach).Magnitude, ref PeakReach, PinCause.Reach);
            Observe((reach - contact).Magnitude, ref PeakContact, PinCause.Contact);
            Observe((contact - final).Magnitude, ref PeakFinal, PinCause.FinalShift);
        }

        private void Observe(float difference, ref float peak, PinCause cause)
        {
            if (difference > 1e-6f) Causes |= cause;
            peak = Math.Max(peak, difference);
        }
    }

    internal struct L1Stretch
    {
        public float Vertical, Ratio, Excess;
        public int ZeroLength;

        public void AddVertical(float distance, float length, float allocation)
        {
            Vertical = Math.Max(Vertical, distance - Math.Max(length, allocation));
        }

        public void AddHorizontal(float distance, float length, float slack)
        {
            if (length > 0f) Ratio = Math.Max(Ratio, distance / length);
            else ++ZeroLength;
            Excess = Math.Max(Excess, distance - length - slack);
        }

        public void Merge(L1Stretch other)
        {
            Vertical = Math.Max(Vertical, other.Vertical);
            Ratio = Math.Max(Ratio, other.Ratio);
            Excess = Math.Max(Excess, other.Excess);
            ZeroLength += other.ZeroLength;
        }
    }

    // The native counter is cumulative within an Owned allocation, not a per-frame delta.
    internal struct L1NanResets
    {
        private long _retired;
        public long Total { get; private set; }

        public long Observe(int current)
        {
            return Total = _retired + current;
        }

        public void Retire(int final)
        {
            _retired = Observe(final);
        }
    }

    internal struct L1Execution
    {
        public L1Key Key;
        public long Ticks, PeakTicks;
        public int Executions, Steps, Resolutions;
        public float Seconds;
        public L1Stretch Contact, Limit;

        // P2-10: 有効コライダー数・広域通過数・実接触数（点 / 辺 / 面）。実行内の累積。
        public int ActiveColliders, BroadphasePassed;
        public int PointContacts, EdgeContacts, FaceContacts;

        public void FinishIteration(long ticks, int steps, float seconds)
        {
            ++Executions;
            Ticks += ticks;
            PeakTicks = Math.Max(PeakTicks, ticks);
            Steps += steps;
            Seconds += seconds;
        }

        public void AddColliderStats(int active, int broadphasePassed, int pointContacts, int edgeContacts, int faceContacts)
        {
            ActiveColliders += active;
            BroadphasePassed += broadphasePassed;
            PointContacts += pointContacts;
            EdgeContacts += edgeContacts;
            FaceContacts += faceContacts;
        }
    }

    internal struct L1Record
    {
        public L1Key Key;
        public L1Time Time;
        public L1Execution Job;
        public long WaitTicks, BoneTicks, SettleTicks, NanResets;
        public int Applications;
        public L1Stretch Bone;
        private L1Pin _a, _b, _c, _d;

        public L1Pin Pin(int slot) => slot == 0 ? _a : slot == 1 ? _b : slot == 2 ? _c : _d;

        public void SetPin(int slot, L1Pin pin)
        {
            switch (slot)
            {
                case 0: _a = pin; break;
                case 1: _b = pin; break;
                case 2: _c = pin; break;
                case 3: _d = pin; break;
            }
        }

        public bool Valid(L1Pin pin)
        {
            return Key.Kind == L1Kind.Normal && Applications == 1 && Job.Key.Matches(Key) &&
                Job.Executions == 1 && Job.Steps > 0 && Time.Steps > 0 && pin.Resolved != 0 && pin.Displayed != 0 &&
                (Time.Reasons & (L1Reason.Early | L1Reason.Delay | L1Reason.Paused | L1Reason.Seek | L1Reason.Warp)) == 0;
        }

        // P1-05: 1 mm 品質判定の対象条件（非接触・到達可能・完全固定・制限やブレンド等なし）。
        // 実行上の有効性（Valid）とは別軸で、測定量も |Bone - Input| を使う。
        private const PinCause QualityExcludedCauses =
            PinCause.Contact | PinCause.Reach | PinCause.Incompatible | PinCause.Partial |
            PinCause.Blend | PinCause.Wave | PinCause.Singular | PinCause.FinalShift;

        public bool QualityEligible(L1Pin pin)
        {
            return Valid(pin) && (pin.Causes & QualityExcludedCauses) == 0;
        }
    }

    internal struct L1Capture
    {
        public bool Enabled { get; private set; }
        public int Session { get; private set; }

        public bool Configure(bool enabled)
        {
            if (Enabled == enabled) return false;
            Enabled = enabled;
            if (enabled) ++Session;
            return true;
        }

        // Allocate only on activation / settings change. A reinitialization in the same
        // session keeps sequence numbers, history and retired generations intact.
        public void Attach(ref L1History history)
        {
            if (Enabled && (history == null || history.Session != Session))
                history = new L1History(L1History.Capacity, Session);
        }
    }

    // The history belongs to one controller. Only the main thread starts and commits calls.
    internal sealed class L1History
    {
        public const int Capacity = 9216;
        private readonly L1Record[] _records;
        private int _next, _sequence, _last;
        private L1Key _pending;
        public int Count { get; private set; }
        public long Wraps { get; private set; }
        public long Overwritten { get; private set; }
        public long Missing { get; private set; }
        public long Rejected { get; private set; }

        public readonly int Session;
        public L1History(int capacity = Capacity, int session = 0)
        {
            Session = session;
            _records = new L1Record[capacity];
        }

        public L1Key Begin(int frame, int instance, int generation, int order, L1Kind kind)
        {
            if (_pending.Sequence != 0) ++Missing;
            _pending = new L1Key { Frame = frame, Instance = instance, Generation = generation,
                Sequence = ++_sequence, Order = order, Kind = kind };
            return _pending;
        }

        public void Cancel()
        {
            if (_pending.Sequence != 0) ++Missing;
            _pending = default;
        }

        public bool Commit(ref L1Record record)
        {
            bool skipped = (record.Time.Reasons & (L1Reason.Early | L1Reason.Delay)) != 0;
            if (!_pending.Matches(record.Key) || record.Key.Sequence == _last ||
                (skipped ? record.Applications != 0 || record.Job.Executions != 0 :
                    record.Applications != 1 || !record.Job.Key.Matches(record.Key) || record.Job.Executions < 1 ||
                    (record.Key.Kind == L1Kind.Normal && record.Job.Executions != 1)))
            {
                ++Rejected;
                return false;
            }
            _last = _pending.Sequence;
            _pending = default;
            _records[_next++] = record;
            if (Count < _records.Length) ++Count;
            else ++Overwritten;
            if (_next == _records.Length) { _next = 0; ++Wraps; }
            return true;
        }

        public L1Record At(int index) => _records[(_next + _records.Length - Count + index) % _records.Length];

        public L1Summary Summarize()
        {
            var result = new L1Summary();
            for (int i = 0; i < Count; ++i)
            {
                var record = At(i);
                bool lastInFrame = i + 1 == Count || At(i + 1).Key.Frame != record.Key.Frame;
                result.Add(ref record, lastInFrame);
            }
            return result;
        }
    }

    internal struct L1Summary
    {
        public int Normal, Settles, Executions, Applications, NoIntegration, Early, Delay, Paused, Seek, Recording;
        public int Frames, Valid, Failed, Displayed, Recoveries, Resolutions, Held;
        // P1-05: 1 mm 品質ゲートの対象サンプルと失敗数（実行上の Valid / Failed とは別）。
        public int QualityEligible, QualityFailed;
        public float WorstHeld;
        public long NanResets;
        public int SettleExecutions, SettleApplications, SettleSteps;
        public long SettleExecuteTicks, SettleBoneTicks;
        public int Requested, Integrated, InputCaps, StepCaps, ExactCapture;
        public float IntegratedSeconds, Initial, PeakInterpolation, PeakReach, PeakContact, PeakFinal;
        public float WorstError, WorstDisplay, WorstRecovery, LongestHold, InputLoss, StepLoss;
        public float WorstQualityRaw;
        public long ExecuteTicks, WaitTicks, BoneTicks, SettleTicks, PeakTicks;
        public PinCause Causes;
        public L1Reason Reasons;
        public L1Stretch Contact, Limit, Bone;
        // P2-10: 有効コライダー数・広域通過数・実接触数（点 / 辺 / 面）。
        public int ActiveColliders, BroadphasePassed, PointContacts, EdgeContacts, FaceContacts;
        private Hold _a, _b, _c, _d;

        private struct Hold
        {
            public int Generation, Point, Target, Frame;
            public float Duration;
            public bool Pending;
        }

        private void Observe(ref L1Record record, L1Pin pin, ref Hold hold, bool lastInFrame)
        {
            Causes |= pin.Causes;
            PeakInterpolation = Math.Max(PeakInterpolation, pin.PeakInterpolation);
            PeakReach = Math.Max(PeakReach, pin.PeakReach);
            PeakContact = Math.Max(PeakContact, pin.PeakContact);
            PeakFinal = Math.Max(PeakFinal, pin.PeakFinal);
            // All calls contribute to solver statistics. Only the last pose is displayed.
            bool valid = record.Valid(pin);
            if (valid)
            {
                ++Valid;
                float error = pin.Error;
                if (!(error <= 0.001f)) ++Failed;
                WorstError = Math.Max(WorstError, error);
            }
            // P1-05: 品質ゲートは対象条件を満たすサンプルの生目標差（|Bone - Input|）だけで判定する。
            if (record.QualityEligible(pin))
            {
                ++QualityEligible;
                float raw = pin.DisplayError;
                if (!(raw <= 0.001f)) ++QualityFailed;
                WorstQualityRaw = Math.Max(WorstQualityRaw, raw);
            }
            if (!lastInFrame) return;
            if (pin.Displayed == 0) { hold = default; return; }
            ++Displayed;
            WorstDisplay = Math.Max(WorstDisplay, pin.DisplayError);
            if (hold.Generation != record.Key.Generation || hold.Target != pin.TargetId || hold.Point != pin.Point ||
                record.Key.Frame > hold.Frame + 1 || record.Key.Kind == L1Kind.Settle) hold = default;
            if (valid)
            {
                if (hold.Pending)
                {
                    ++Recoveries;
                    WorstRecovery = Math.Max(WorstRecovery, pin.DisplayError);
                }
                hold = default;
            }
            else if (record.Key.Kind == L1Kind.Normal && record.Job.Executions == 1 && record.Job.Steps == 0 &&
                (record.Time.Reasons & (L1Reason.Paused | L1Reason.Seek | L1Reason.Warp | L1Reason.StoppedClock)) == 0)
            {
                ++Held;
                WorstHeld = Math.Max(WorstHeld, pin.DisplayError);
                if (!hold.Pending || record.Key.Frame != hold.Frame) hold.Duration += record.Time.Input;
                hold.Pending = true;
                hold.Generation = record.Key.Generation;
                hold.Point = pin.Point;
                hold.Target = pin.TargetId;
                hold.Frame = record.Key.Frame;
                LongestHold = Math.Max(LongestHold, hold.Duration);
            }
            else hold = default;
        }

        public void Add(ref L1Record r, bool lastInFrame)
        {
            if (lastInFrame) ++Frames;
            var flags = r.Time.Reasons;
            Reasons |= flags;
            NanResets = r.NanResets;
            if (r.Key.Kind == L1Kind.Settle)
            {
                ++Settles;
                SettleExecutions += r.Job.Executions;
                SettleApplications += r.Applications;
                SettleExecuteTicks += r.Job.Ticks;
                SettleBoneTicks += r.BoneTicks;
                SettleSteps += r.Job.Steps;
            }
            else
            {
                ++Normal;
                if (r.Job.Executions > 0 && r.Job.Steps == 0) ++NoIntegration;
            }
            if ((flags & L1Reason.Early) != 0) ++Early;
            if ((flags & L1Reason.Delay) != 0) ++Delay;
            if ((flags & L1Reason.Paused) != 0) ++Paused;
            if ((flags & L1Reason.Seek) != 0) ++Seek;
            if ((flags & L1Reason.Recording) != 0) ++Recording;
            if ((flags & L1Reason.ExactCapture) != 0) ++ExactCapture;
            if ((flags & L1Reason.InputCap) != 0) ++InputCaps;
            if ((flags & L1Reason.StepCap) != 0) ++StepCaps;
            Initial += r.Time.Initial;
            Requested += r.Time.Requested;
            Integrated += r.Job.Steps;
            IntegratedSeconds += r.Job.Seconds;
            InputLoss += r.Time.InputLoss;
            StepLoss += r.Time.StepLoss;
            Executions += r.Job.Executions;
            Applications += r.Applications;
            Resolutions += r.Job.Resolutions;
            ExecuteTicks += r.Job.Ticks;
            PeakTicks = Math.Max(PeakTicks, r.Job.PeakTicks);
            WaitTicks += r.WaitTicks;
            BoneTicks += r.BoneTicks;
            SettleTicks += r.SettleTicks;
            Contact.Merge(r.Job.Contact);
            Limit.Merge(r.Job.Limit);
            Bone.Merge(r.Bone);
            ActiveColliders += r.Job.ActiveColliders;
            BroadphasePassed += r.Job.BroadphasePassed;
            PointContacts += r.Job.PointContacts;
            EdgeContacts += r.Job.EdgeContacts;
            FaceContacts += r.Job.FaceContacts;
            Observe(ref r, r.Pin(0), ref _a, lastInFrame);
            Observe(ref r, r.Pin(1), ref _b, lastInFrame);
            Observe(ref r, r.Pin(2), ref _c, lastInFrame);
            Observe(ref r, r.Pin(3), ref _d, lastInFrame);
        }
    }
}
