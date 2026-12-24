using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using SPCRSkirt.Core;

namespace SPCRSkirt.Deform
{
    public enum Layer2AvailabilityState
    {
        Disabled = 0,
        Undetermined = 1,
        ConfirmedZero = 2,
        Operational = 3
    }

    public struct OuterPusherResolution
    {
        public Layer2AvailabilityState Availability;
        public int OperationalDeformerCount;
        public bool EffectiveLayer2Enabled;
        public bool HasOperationalDeformer;
        public bool EffectiveUseHandArmOuterPusher;
        public bool FallbackToLayer1;
    }

    public enum OtherCharacterSupplyMode
    {
        None = 0,
        SharedPool = 1,
        VanillaDynamicBone = 2
    }

    public struct PoolGeometryFreshnessKey : IEquatable<PoolGeometryFreshnessKey>
    {
        public int FrameCount;
        public int InitGeneration;
        public int FitGeneration;

        public PoolGeometryFreshnessKey(int frameCount, int initGeneration, int fitGeneration)
        {
            FrameCount = frameCount;
            InitGeneration = initGeneration;
            FitGeneration = fitGeneration;
        }

        public static PoolGeometryFreshnessKey Invalid
        {
            get { return new PoolGeometryFreshnessKey(-1, 0, 0); }
        }

        public bool IsFreshFor(int currentFrame, int currentInitGeneration, int currentFitGeneration)
        {
            return currentFrame >= 0
                && currentInitGeneration > 0
                && currentFitGeneration > 0
                && FrameCount == currentFrame
                && InitGeneration == currentInitGeneration
                && FitGeneration == currentFitGeneration;
        }

        public bool Equals(PoolGeometryFreshnessKey other)
        {
            return FrameCount == other.FrameCount
                && InitGeneration == other.InitGeneration
                && FitGeneration == other.FitGeneration;
        }

        public override bool Equals(object obj)
        {
            return obj is PoolGeometryFreshnessKey && Equals((PoolGeometryFreshnessKey)obj);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = FrameCount;
                hash = (hash * 397) ^ InitGeneration;
                hash = (hash * 397) ^ FitGeneration;
                return hash;
            }
        }
    }

    public enum Layer2Counter
    {
        WorkUploads = 0,
        OriginalUploads,
        SettleSkips,
        RestSkips,
        ActiveGroupsSum,
        CulledClustersSum,
        CandidateGroupsSum,
        SkippedSmrs,
        SurfaceBuildCount,
        SurfaceCopyCount,
        SharedCacheHits,
        SharedCacheOverflows
    }

    /// <summary>Session-total transfer / build / cache counters.</summary>
    public struct Layer2Counters
    {
        public long WorkUploads;
        public long OriginalUploads;
        public long SettleSkips;
        public long RestSkips;
        public long ActiveGroupsSum;
        public long CulledClustersSum;
        public long CandidateGroupsSum;
        public long SkippedSmrs;
        public long SurfaceBuildCount;
        public long SurfaceCopyCount;
        public long SharedCacheHits;
        public long SharedCacheOverflows;

        public void Add(Layer2Counter counter, long amount)
        {
            switch (counter)
            {
                case Layer2Counter.WorkUploads: WorkUploads += amount; break;
                case Layer2Counter.OriginalUploads: OriginalUploads += amount; break;
                case Layer2Counter.SettleSkips: SettleSkips += amount; break;
                case Layer2Counter.RestSkips: RestSkips += amount; break;
                case Layer2Counter.ActiveGroupsSum: ActiveGroupsSum += amount; break;
                case Layer2Counter.CulledClustersSum: CulledClustersSum += amount; break;
                case Layer2Counter.CandidateGroupsSum: CandidateGroupsSum += amount; break;
                case Layer2Counter.SkippedSmrs: SkippedSmrs += amount; break;
                case Layer2Counter.SurfaceBuildCount: SurfaceBuildCount += amount; break;
                case Layer2Counter.SurfaceCopyCount: SurfaceCopyCount += amount; break;
                case Layer2Counter.SharedCacheHits: SharedCacheHits += amount; break;
                case Layer2Counter.SharedCacheOverflows: SharedCacheOverflows += amount; break;
            }
        }

        public void Add(ref Layer2Counters other)
        {
            WorkUploads += other.WorkUploads;
            OriginalUploads += other.OriginalUploads;
            SettleSkips += other.SettleSkips;
            RestSkips += other.RestSkips;
            ActiveGroupsSum += other.ActiveGroupsSum;
            CulledClustersSum += other.CulledClustersSum;
            CandidateGroupsSum += other.CandidateGroupsSum;
            SkippedSmrs += other.SkippedSmrs;
            SurfaceBuildCount += other.SurfaceBuildCount;
            SurfaceCopyCount += other.SurfaceCopyCount;
            SharedCacheHits += other.SharedCacheHits;
            SharedCacheOverflows += other.SharedCacheOverflows;
        }

        public void Reset()
        {
            this = default(Layer2Counters);
        }
    }

    /// <summary>Collider-sync sub-interval ticks handed from the pool / bridge to the instance.</summary>
    public struct Layer2ColliderSyncTiming
    {
        public long L1Distribute;
        public long SurfaceBuild;
        public long SurfaceCopy;
    }

    /// <summary>Child-interval ticks. Informational only: never added to the parent series.</summary>
    public struct Layer2Breakdown
    {
        public long L1Distribute;
        public long SurfaceBuild;
        public long SurfaceCopy;
        public long StudioScan;
        public long StudioGeo;
        public long OtherGeo;
        public long BuildCache;
        public long DeformerStep;
        public long CullGroups;
        public long Prepare;
        public long Smooth;
        public long Finalize;
        public long Upload;

        public void Add(ref Layer2Breakdown other)
        {
            L1Distribute += other.L1Distribute;
            SurfaceBuild += other.SurfaceBuild;
            SurfaceCopy += other.SurfaceCopy;
            StudioScan += other.StudioScan;
            StudioGeo += other.StudioGeo;
            OtherGeo += other.OtherGeo;
            BuildCache += other.BuildCache;
            DeformerStep += other.DeformerStep;
            CullGroups += other.CullGroups;
            Prepare += other.Prepare;
            Smooth += other.Smooth;
            Finalize += other.Finalize;
            Upload += other.Upload;
        }
    }

    public enum Layer2Series
    {
        CharaColliderSync = 0,
        Manager = 1,
        L2Total = 2
    }

    public struct Layer2SeriesSummary
    {
        public long P50;
        public long P95;
        public long P99;
        public double MeanTicks;
        public long MaxTicks;
        public int Samples;
        public long OverflowCount;
    }

    /// <summary>
    /// Fixed-capacity tick samples. Percentiles cover the retained window; mean and max cover every
    /// recorded sample. Recording never allocates.
    /// </summary>
    public sealed class Layer2SampleSeries
    {
        private readonly long[] _samples;
        private int _next;
        private long _sum;

        public int Count { get; private set; }
        public long OverflowCount { get; private set; }
        public long MaxTicks { get; private set; }
        public int Capacity { get { return _samples.Length; } }

        public Layer2SampleSeries(int capacity)
        {
            _samples = new long[capacity];
        }

        public void Add(long ticks)
        {
            if (Count < _samples.Length) Count++;
            else OverflowCount++;
            _samples[_next] = ticks;
            if (++_next == _samples.Length) _next = 0;
            _sum += ticks;
            if (ticks > MaxTicks) MaxTicks = ticks;
        }

        public void Clear()
        {
            _next = 0;
            _sum = 0;
            Count = 0;
            OverflowCount = 0;
            MaxTicks = 0;
        }

        /// <summary>Dump-time only: copies into <paramref name="work"/> and sorts it.</summary>
        public Layer2SeriesSummary Summarize(long[] work)
        {
            var summary = new Layer2SeriesSummary();
            summary.Samples = Count;
            summary.OverflowCount = OverflowCount;
            summary.MaxTicks = MaxTicks;
            if (Count == 0) return summary;

            Array.Copy(_samples, work, Count);
            Array.Sort(work, 0, Count);
            summary.P50 = NearestRank(work, Count, 50);
            summary.P95 = NearestRank(work, Count, 95);
            summary.P99 = NearestRank(work, Count, 99);
            summary.MeanTicks = (double)_sum / (Count + OverflowCount);
            return summary;
        }

        /// <summary>Nearest-rank percentile: index ceil(p * n) - 1, in exact integer arithmetic.</summary>
        public static long NearestRank(long[] sorted, int count, int percent)
        {
            if (sorted == null || count <= 0) return 0;
            int index = (int)(((long)count * percent + 99) / 100) - 1;
            if (index < 0) index = 0;
            if (index >= count) index = count - 1;
            return sorted[index];
        }
    }

    /// <summary>
    /// Main-thread Layer 2 frame aggregator. One committed frame yields exactly one sample in each of
    /// CharaColliderSync, Manager and L2Total (= the first two; children are never added again).
    /// Samples are only accepted inside an open frame of the current session. Counters are session
    /// totals and also count events raised between frames. Nothing is recorded while disabled, and
    /// recording is allocation-free after <see cref="ResetForSession"/>.
    /// </summary>
    public sealed class Layer2DiagnosticsRecorder
    {
        public const int SampleCapacity = 8192;

        private Layer2SampleSeries _chara, _manager, _total;
        private long[] _sortWork;
        private Layer2Breakdown _pending, _totals;
        private Layer2Counters _counters;
        private long _pendingChara, _pendingManager;
        private bool _frameOpen;
        private int _frameSession;
        private long _warmupStart, _warmupTicks;
        private int _warmupFrames;

        public bool Enabled { get; private set; }
        public int Session { get; private set; }
        public bool IsWarmingUp { get; private set; }
        public int WarmupExcludedCount { get; private set; }
        public Layer2Counters Counters { get { return _counters; } }
        public Layer2Breakdown Breakdown { get { return _totals; } }
        public int SampleCount { get { return _total != null ? _total.Count : 0; } }
        public long OverflowCount { get { return _total != null ? _total.OverflowCount : 0; } }

        public string WindowState
        {
            get { return IsWarmingUp ? "WARMUP" : (OverflowCount > 0 ? "OVERFLOW" : "FULL"); }
        }

        /// <summary>
        /// Enables recording for a new session and discards everything from the previous one, including
        /// an uncommitted frame. Warmup ends at the first BeginFrame reaching either limit; pass 0 for a
        /// limit that does not apply (both 0 = no warmup).
        /// </summary>
        public void ResetForSession(int newSession, long startTimestamp, long warmupTicks, int warmupFrames)
        {
            if (_chara == null)
            {
                _chara = new Layer2SampleSeries(SampleCapacity);
                _manager = new Layer2SampleSeries(SampleCapacity);
                _total = new Layer2SampleSeries(SampleCapacity);
            }
            Session = newSession;
            Enabled = true;
            _frameOpen = false;
            _warmupStart = startTimestamp;
            _warmupTicks = warmupTicks;
            _warmupFrames = warmupFrames;
            IsWarmingUp = warmupTicks > 0 || warmupFrames > 0;
            WarmupExcludedCount = 0;
            ClearMeasurements();
        }

        /// <summary>Stops recording. Collected data stays readable for the dump.</summary>
        public void Disable()
        {
            Enabled = false;
            _frameOpen = false;
        }

        public void EndWarmup()
        {
            if (!Enabled || !IsWarmingUp) return;
            IsWarmingUp = false;
            _frameOpen = false;
            // P3-2: SkippedSmrs is counted during build (typically before warmup ends),
            // so preserve it across warmup completion while clearing per-frame counters.
            long skippedSmrs = _counters.SkippedSmrs;
            ClearMeasurements();
            _counters.SkippedSmrs = skippedSmrs;
        }

        public void BeginFrame(int session)
        {
            if (!Enabled) return;
            BeginFrame(session, Stopwatch.GetTimestamp());
        }

        public void BeginFrame(int session, long timestamp)
        {
            _frameOpen = false;
            if (!Enabled || session != Session) return;

            if (IsWarmingUp &&
                ((_warmupTicks > 0 && timestamp - _warmupStart >= _warmupTicks) ||
                 (_warmupFrames > 0 && WarmupExcludedCount >= _warmupFrames)))
            {
                EndWarmup();
            }

            _pending = default(Layer2Breakdown);
            _pendingChara = 0;
            _pendingManager = 0;
            _frameSession = session;
            _frameOpen = true;
        }

        public void AddCharaColliderSync(
            int session, long totalTicks, long l1DistributeTicks, long surfaceBuildTicks, long surfaceCopyTicks)
        {
            if (!Accepts(session)) return;
            _pendingChara += totalTicks;
            _pending.L1Distribute += l1DistributeTicks;
            _pending.SurfaceBuild += surfaceBuildTicks;
            _pending.SurfaceCopy += surfaceCopyTicks;
        }

        public void RecordManagerFrame(
            int session, long managerOuterTicks, long studioScanTicks, long studioGeoTicks,
            long otherGeoTicks, long buildCacheTicks, long deformerStepTicks)
        {
            if (!Accepts(session)) return;
            _pendingManager += managerOuterTicks;
            _pending.StudioScan += studioScanTicks;
            _pending.StudioGeo += studioGeoTicks;
            _pending.OtherGeo += otherGeoTicks;
            _pending.BuildCache += buildCacheTicks;
            _pending.DeformerStep += deformerStepTicks;
        }

        public void AddDeformerBreakdown(
            int session, long cullTicks, long prepareTicks, long smoothTicks, long finalizeTicks, long uploadTicks)
        {
            if (!Accepts(session)) return;
            _pending.CullGroups += cullTicks;
            _pending.Prepare += prepareTicks;
            _pending.Smooth += smoothTicks;
            _pending.Finalize += finalizeTicks;
            _pending.Upload += uploadTicks;
        }

        public void CommitFrame(int session)
        {
            bool accept = Accepts(session);
            _frameOpen = false;
            if (!accept) return;

            _chara.Add(_pendingChara);
            _manager.Add(_pendingManager);
            _total.Add(_pendingChara + _pendingManager);
            _totals.Add(ref _pending);
            if (IsWarmingUp) WarmupExcludedCount++;
        }

        public void Count(Layer2Counter counter)
        {
            if (Enabled) _counters.Add(counter, 1);
        }

        public void Count(Layer2Counter counter, long amount)
        {
            if (Enabled) _counters.Add(counter, amount);
        }

        /// <summary>Dump-time only (allocates the sort buffer on first use).</summary>
        public Layer2SeriesSummary Summarize(Layer2Series series)
        {
            if (_total == null) return new Layer2SeriesSummary();
            if (_sortWork == null) _sortWork = new long[SampleCapacity];
            Layer2SampleSeries source = series == Layer2Series.CharaColliderSync
                ? _chara
                : (series == Layer2Series.Manager ? _manager : _total);
            return source.Summarize(_sortWork);
        }

        /// <summary>Dump-time only.</summary>
        public void AppendSummary(StringBuilder sb, double msPerTick)
        {
            if (sb == null) return;

            CultureInfo ic = CultureInfo.InvariantCulture;
            sb.AppendLine(string.Format(ic,
                "  L2 window={0} capacity={1} samples={2} overflow={3} warmupExcluded={4}",
                WindowState, SampleCapacity, SampleCount, OverflowCount, WarmupExcludedCount));

            AppendSeries(sb, "CharaColliderSync (includes L1Distribute)", Layer2Series.CharaColliderSync, msPerTick);
            AppendSeries(sb, "Manager", Layer2Series.Manager, msPerTick);
            AppendSeries(sb, "L2Total (= CharaColliderSync + Manager)", Layer2Series.L2Total, msPerTick);

            long frames = SampleCount + OverflowCount;
            double perFrame = frames > 0 ? msPerTick / frames : 0.0;
            Layer2Breakdown b = _totals;
            sb.AppendLine(string.Format(ic,
                "    CharaColliderSync breakdown (mean ms/frame): L1DistributeMs={0:F4} SurfaceBuildMs={1:F4} SurfaceCopyMs={2:F4}",
                b.L1Distribute * perFrame, b.SurfaceBuild * perFrame, b.SurfaceCopy * perFrame));
            sb.AppendLine(string.Format(ic,
                "    Manager breakdown (mean ms/frame): StudioScanMs={0:F4} StudioGeoMs={1:F4} OtherGeoMs={2:F4} BuildCacheMs={3:F4} DeformerStepMs={4:F4}",
                b.StudioScan * perFrame, b.StudioGeo * perFrame, b.OtherGeo * perFrame,
                b.BuildCache * perFrame, b.DeformerStep * perFrame));
            sb.AppendLine(string.Format(ic,
                "    Deformer breakdown (mean ms/frame, inside DeformerStep): CullGroupsMs={0:F4} PrepareMs={1:F4} SmoothMs={2:F4} FinalizeMs={3:F4} UploadMs={4:F4}",
                b.CullGroups * perFrame, b.Prepare * perFrame, b.Smooth * perFrame,
                b.Finalize * perFrame, b.Upload * perFrame));

            Layer2Counters c = _counters;
            sb.AppendLine(string.Format(ic,
                "    Counters (session total): WorkUploads={0} OriginalUploads={1} SettleSkips={2} RestSkips={3} ActiveGroupsSum={4} CulledClustersSum={5}",
                c.WorkUploads, c.OriginalUploads, c.SettleSkips, c.RestSkips, c.ActiveGroupsSum, c.CulledClustersSum));
            sb.AppendLine(string.Format(ic,
                "      CandidateGroupsSum={0} SkippedSmrs={1} SurfaceBuildCount={2} SurfaceCopyCount={3} SharedCacheHits={4} SharedCacheOverflows={5}",
                c.CandidateGroupsSum, c.SkippedSmrs, c.SurfaceBuildCount, c.SurfaceCopyCount,
                c.SharedCacheHits, c.SharedCacheOverflows));
        }

        private void AppendSeries(StringBuilder sb, string label, Layer2Series series, double msPerTick)
        {
            Layer2SeriesSummary s = Summarize(series);
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "    {0}: P50={1:F3} P95={2:F3} P99={3:F3} mean={4:F3} max={5:F3} ms",
                label, s.P50 * msPerTick, s.P95 * msPerTick, s.P99 * msPerTick,
                s.MeanTicks * msPerTick, s.MaxTicks * msPerTick));
        }

        private bool Accepts(int session)
        {
            return Enabled && _frameOpen && session == _frameSession && session == Session;
        }

        private void ClearMeasurements()
        {
            if (_total != null)
            {
                _chara.Clear();
                _manager.Clear();
                _total.Clear();
            }
            _totals = default(Layer2Breakdown);
            _counters.Reset();
        }
    }

    /// <summary>
    /// Allocation-free float to int reinterpretation for net35 / net46 (no <c>BitConverter.GetBytes</c>).
    /// Every bit is significant: +0 / -0 and 1 ULP neighbours stay distinct.
    /// </summary>
    [StructLayout(LayoutKind.Explicit)]
    public struct FloatIntUnion
    {
        [FieldOffset(0)] public float FloatValue;
        [FieldOffset(0)] public int IntValue;

        public static int FloatToInt32Bits(float value)
        {
            var union = default(FloatIntUnion);
            union.FloatValue = value;
            return union.IntValue;
        }
    }

    /// <summary>
    /// P-3b: every effective input of the surface collider build other than the pool geometry itself.
    /// Sharing is decided by comparing all fields; the hash code alone never authorizes sharing.
    /// </summary>
    public struct SurfaceColliderCacheKey : IEquatable<SurfaceColliderCacheKey>
    {
        public readonly ulong EffectiveMask;
        public readonly ulong DisabledParts;
        public readonly bool GlobalL2;
        public readonly bool GroupL2;
        public readonly bool UseOuterPusher;
        public readonly int CollisionScaleBits;

        public SurfaceColliderCacheKey(
            ulong effectiveMask, ulong disabledParts,
            bool globalL2, bool groupL2, bool useOuterPusher, int collisionScaleBits)
        {
            EffectiveMask = effectiveMask;
            DisabledParts = disabledParts;
            GlobalL2 = globalL2;
            GroupL2 = groupL2;
            UseOuterPusher = useOuterPusher;
            CollisionScaleBits = collisionScaleBits;
        }

        public bool Equals(SurfaceColliderCacheKey other)
        {
            return EffectiveMask == other.EffectiveMask
                && DisabledParts == other.DisabledParts
                && GlobalL2 == other.GlobalL2
                && GroupL2 == other.GroupL2
                && UseOuterPusher == other.UseOuterPusher
                && CollisionScaleBits == other.CollisionScaleBits;
        }

        public override bool Equals(object obj)
        {
            return obj is SurfaceColliderCacheKey && Equals((SurfaceColliderCacheKey)obj);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)(EffectiveMask ^ (EffectiveMask >> 32));
                hash = (hash * 397) ^ (int)(DisabledParts ^ (DisabledParts >> 32));
                hash = (hash * 397) ^ ((GlobalL2 ? 1 : 0) | (GroupL2 ? 2 : 0) | (UseOuterPusher ? 4 : 0));
                hash = (hash * 397) ^ CollisionScaleBits;
                return hash;
            }
        }

        public static bool operator ==(SurfaceColliderCacheKey a, SurfaceColliderCacheKey b) { return a.Equals(b); }
        public static bool operator !=(SurfaceColliderCacheKey a, SurfaceColliderCacheKey b) { return !a.Equals(b); }
    }

    public enum SurfaceCacheLookup
    {
        /// <summary>No completed geometry generation exists: nothing may be published.</summary>
        GeometryIncomplete = 0,
        Hit = 1,
        /// <summary>A free slot was reserved; it becomes visible only after <c>Commit</c>.</summary>
        AllocatedNew = 2,
        /// <summary>All slots are taken by other keys: the caller must use its private buffer.</summary>
        Overflow = 3
    }

    /// <summary>Metadata of one shared slot. The collider arrays live in the owning pool.</summary>
    public struct SurfaceColliderCacheSlot
    {
        public SurfaceColliderCacheKey Key;
        public int InitGeneration;
        public long CompletedGeometryGeneration;
        public long SlotRevision;
        public int Count;
        public bool Occupied;
    }

    /// <summary>What a reader has to present to prove that its published reference is still current.</summary>
    public struct SurfacePublicationToken
    {
        public bool IsPublished;
        public bool IsShared;
        public int InitGeneration;
        public long CompletedGeometryGeneration;
        public int SlotIndex;
        public long SlotRevision;
    }

    /// <summary>
    /// P-3b / N09: completed-geometry generation plus shared slot bookkeeping of one collider pool.
    /// Geometry is publishable only between <see cref="CompleteGeometry"/> and the next
    /// <see cref="Invalidate"/>. Sequences only ever grow, so a stale token can never match again.
    /// </summary>
    public sealed class SurfaceColliderCacheState
    {
        public const int DefaultSharedSurfaceCacheSlots = 4;

        private readonly SurfaceColliderCacheSlot[] _slots =
            new SurfaceColliderCacheSlot[DefaultSharedSurfaceCacheSlots];
        private long _completedGeometrySequence;

        public bool GeometryCompleted { get; private set; }

        /// <summary>0 while no completed geometry exists.</summary>
        public long CompletedGeometryGeneration { get; private set; }

        public int SlotCount { get { return _slots.Length; } }

        public int OccupiedSlotCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _slots.Length; i++) if (_slots[i].Occupied) n++;
                return n;
            }
        }

        public SurfaceColliderCacheSlot GetSlot(int index) { return _slots[index]; }

        /// <summary>Initialize / refit / dispose / start of a geometry pass: revokes every publication.</summary>
        public void Invalidate()
        {
            GeometryCompleted = false;
            CompletedGeometryGeneration = 0;
            for (int i = 0; i < _slots.Length; i++)
            {
                _slots[i].Occupied = false;
                _slots[i].Count = 0;
                _slots[i].SlotRevision++;
            }
        }

        /// <summary>Call only after every entry of the geometry pass has been resolved.</summary>
        public void CompleteGeometry()
        {
            Invalidate();
            CompletedGeometryGeneration = ++_completedGeometrySequence;
            GeometryCompleted = true;
        }

        public SurfaceCacheLookup Acquire(SurfaceColliderCacheKey key, int initGeneration, out int slotIndex)
        {
            slotIndex = -1;
            if (!GeometryCompleted) return SurfaceCacheLookup.GeometryIncomplete;

            int free = -1;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Occupied)
                {
                    if (free < 0) free = i;
                    continue;
                }
                if (_slots[i].InitGeneration == initGeneration &&
                    _slots[i].CompletedGeometryGeneration == CompletedGeometryGeneration &&
                    _slots[i].Key.Equals(key))
                {
                    slotIndex = i;
                    return SurfaceCacheLookup.Hit;
                }
            }
            if (free < 0) return SurfaceCacheLookup.Overflow;

            _slots[free].Key = key;
            _slots[free].InitGeneration = initGeneration;
            _slots[free].CompletedGeometryGeneration = CompletedGeometryGeneration;
            _slots[free].Count = 0;
            _slots[free].SlotRevision++;
            slotIndex = free;
            return SurfaceCacheLookup.AllocatedNew;
        }

        /// <summary>Publishes a slot returned as <see cref="SurfaceCacheLookup.AllocatedNew"/> once it is fully built.</summary>
        public void Commit(int slotIndex, int count)
        {
            _slots[slotIndex].Count = count;
            _slots[slotIndex].Occupied = true;
        }

        public SurfacePublicationToken CreateSharedToken(int slotIndex)
        {
            return new SurfacePublicationToken
            {
                IsPublished = _slots[slotIndex].Occupied,
                IsShared = true,
                InitGeneration = _slots[slotIndex].InitGeneration,
                CompletedGeometryGeneration = _slots[slotIndex].CompletedGeometryGeneration,
                SlotIndex = slotIndex,
                SlotRevision = _slots[slotIndex].SlotRevision
            };
        }

        public SurfacePublicationToken CreatePrivateToken(int initGeneration)
        {
            return new SurfacePublicationToken
            {
                IsPublished = GeometryCompleted,
                IsShared = false,
                InitGeneration = initGeneration,
                CompletedGeometryGeneration = CompletedGeometryGeneration,
                SlotIndex = -1
            };
        }

        public bool IsPublicationValid(SurfacePublicationToken token, bool poolInitialized, int poolInitGeneration)
        {
            if (!token.IsPublished || !poolInitialized || !GeometryCompleted) return false;
            if (token.InitGeneration != poolInitGeneration ||
                token.CompletedGeometryGeneration != CompletedGeometryGeneration)
            {
                return false;
            }
            if (!token.IsShared) return true;
            return token.SlotIndex >= 0 && token.SlotIndex < _slots.Length
                && _slots[token.SlotIndex].Occupied
                && _slots[token.SlotIndex].SlotRevision == token.SlotRevision;
        }
    }

    /// <summary>
    /// Pure C# core logic for Layer 2 operational readiness, L1 hand/arm outer-pusher fallback,
    /// initial Settle gating, and cross-character limb collider supply resolution (Task 1B-5).
    /// Zero Unity dependencies and zero steady-state heap allocations.
    /// </summary>
    public static class SkirtLayer2Diagnostics
    {
        public const BodyColliderPartMask SharedLimbNormalParts =
            BodyColliderPartMask.ThighL |
            BodyColliderPartMask.ThighR |
            BodyColliderPartMask.CalfL |
            BodyColliderPartMask.CalfR;

        public const BodyColliderPartMask SharedLimbOuterParts =
            BodyColliderPartMask.OuterPusherParts;

        public const BodyColliderPartMask SharedLimbAllParts =
            SharedLimbNormalParts | SharedLimbOuterParts;

        public const int MaxSharedLimbColliderCount = 8;
        public const float SharedLimbCollisionScale = 1.0f;

        /// <summary>Process-wide recorder, toggled only by the pipeline diagnostics setting.</summary>
        public static readonly Layer2DiagnosticsRecorder Recorder = new Layer2DiagnosticsRecorder();

        /// <summary>
        /// Unified operational predicate matching <c>SkirtMeshDeformer.Step</c> execution gates
        /// plus active manager registration, held publication-series reservation slot, and alive used bones.
        /// </summary>
        public static bool IsDeformerOperational(
            bool effectiveLayer2Enabled,
            bool isRegistered,
            bool hasActiveReservation,
            bool isValid,
            bool isPaused,
            DeformDisplayPhase phase,
            bool smrAlive,
            bool smrEnabled,
            bool smrActiveInHierarchy,
            bool characterNullOrVisible,
            bool hasAllUsedBonesAlive)
        {
            return effectiveLayer2Enabled
                && isRegistered
                && hasActiveReservation
                && isValid
                && !isPaused
                && phase != DeformDisplayPhase.Suspended
                && phase != DeformDisplayPhase.Invalid
                && smrAlive
                && smrEnabled
                && smrActiveInHierarchy
                && characterNullOrVisible
                && hasAllUsedBonesAlive;
        }

        /// <summary>
        /// Diagnostic-only reason classifier for non-operational deformers (not called on steady-state hot path).
        /// </summary>
        public static string DescribeNonOperationalReason(
            bool effectiveLayer2Enabled,
            bool isRegistered,
            bool hasActiveReservation,
            bool isValid,
            bool isPaused,
            DeformDisplayPhase phase,
            bool smrAlive,
            bool smrEnabled,
            bool smrActiveInHierarchy,
            bool characterNullOrVisible,
            bool hasAllUsedBonesAlive,
            string suspendReason)
        {
            if (!effectiveLayer2Enabled) return "effective-l2-off";
            if (!isRegistered) return "unregistered";
            if (!hasActiveReservation)
            {
                if (!string.IsNullOrEmpty(suspendReason)) return suspendReason;
                return "no-reservation";
            }
            if (!isValid || phase == DeformDisplayPhase.Suspended)
            {
                return !string.IsNullOrEmpty(suspendReason) ? suspendReason : "suspended";
            }
            if (phase == DeformDisplayPhase.Invalid) return "invalid";
            if (isPaused) return "paused";
            if (!smrAlive) return "smr-destroyed";
            if (!smrEnabled) return "smr-disabled";
            if (!smrActiveInHierarchy) return "smr-inactive";
            if (!characterNullOrVisible) return "chara-hidden";
            if (!hasAllUsedBonesAlive) return "missing-used-bone";
            return string.Empty;
        }

        /// <summary>
        /// Resolves L2 availability (separating Disabled, Undetermined, ConfirmedZero, and Operational)
        /// and effective hand/arm outer-pusher ownership (L2 wins on mix; falls back to L1 only when
        /// operational L2 count is 0).
        /// </summary>
        public static OuterPusherResolution ResolveOuterPusher(
            bool globalEnableSurfaceDeform,
            bool groupEnableSurfaceDeform,
            bool configuredUseHandArmOuterPusher,
            bool builtForCurrentConfig,
            int operationalDeformerCount)
        {
            bool effectiveL2 = globalEnableSurfaceDeform && groupEnableSurfaceDeform;
            var result = new OuterPusherResolution();
            result.EffectiveLayer2Enabled = effectiveL2;

            if (!effectiveL2)
            {
                result.Availability = Layer2AvailabilityState.Disabled;
                result.OperationalDeformerCount = 0;
                result.HasOperationalDeformer = false;
                result.EffectiveUseHandArmOuterPusher = false;
                result.FallbackToLayer1 = false;
                return result;
            }

            if (!builtForCurrentConfig)
            {
                result.Availability = Layer2AvailabilityState.Undetermined;
                result.OperationalDeformerCount = 0;
                result.HasOperationalDeformer = false;
                result.EffectiveUseHandArmOuterPusher = false;
                result.FallbackToLayer1 = false;
                return result;
            }

            int count = operationalDeformerCount > 0 ? operationalDeformerCount : 0;
            result.OperationalDeformerCount = count;
            if (count > 0)
            {
                result.Availability = Layer2AvailabilityState.Operational;
                result.HasOperationalDeformer = true;
                result.EffectiveUseHandArmOuterPusher = configuredUseHandArmOuterPusher;
                result.FallbackToLayer1 = false;
                return result;
            }

            result.Availability = Layer2AvailabilityState.ConfirmedZero;
            result.HasOperationalDeformer = false;
            result.EffectiveUseHandArmOuterPusher = false;
            result.FallbackToLayer1 = configuredUseHandArmOuterPusher;
            return result;
        }

        /// <summary>
        /// P-3a: true only when an operational L2 registration will read this instance's surface
        /// colliders. Disabled, not yet built (Undetermined) and ConfirmedZero (reservation full,
        /// paused, hidden or skipped SMRs) all mean "no consumer".
        /// </summary>
        public static bool HasSurfaceColliderConsumer(OuterPusherResolution resolution)
        {
            return resolution.EffectiveLayer2Enabled
                && resolution.Availability == Layer2AvailabilityState.Operational
                && resolution.OperationalDeformerCount > 0;
        }

        /// <summary>P-3a: build unless the skip toggle is ON and nobody consumes the result.</summary>
        public static bool ShouldBuildSurfaceColliders(bool skipUnusedSurfaceBuild, bool hasSurfaceConsumer)
        {
            return !skipUnusedSurfaceBuild || hasSurfaceConsumer;
        }

        /// <summary>
        /// P2-1 / N11: shared collider-sync timing &amp; consumer-resolution contract used by both
        /// <c>SkirtSpcrInstance.SyncColliders</c> and offline pool tests.
        /// </summary>
        public static bool BeginCharaColliderSyncTiming(
            bool recordCharaTiming,
            bool diagnosticsEnabled,
            int currentSession,
            out int session,
            out long startTimestamp)
        {
            if (recordCharaTiming && diagnosticsEnabled)
            {
                session = currentSession;
                startTimestamp = Stopwatch.GetTimestamp();
                return true;
            }
            session = 0;
            startTimestamp = 0L;
            return false;
        }

        public static void EndCharaColliderSyncTiming(
            bool active,
            int session,
            long startTimestamp,
            ref Layer2ColliderSyncTiming timing)
        {
            if (!active) return;
            Recorder.AddCharaColliderSync(
                session,
                Stopwatch.GetTimestamp() - startTimestamp,
                timing.L1Distribute,
                timing.SurfaceBuild,
                timing.SurfaceCopy);
        }

        /// <summary>Dump-time only: configuration header of the L2 diagnostics block.</summary>
        public static string FormatL2Header(
            bool recording, int session, string optL1,
            bool skipUnusedSurfaceBuild, bool shareSurfaceColliderCache)
        {
            return $"L2 recording={recording} session={session} opt_l1={optL1} opt_l2={(skipUnusedSurfaceBuild ? "1" : "0")}{(shareSurfaceColliderCache ? "1" : "0")} (P3a={skipUnusedSurfaceBuild} P3b={shareSurfaceColliderCache})";
        }

        public static bool ShouldRunInitialSettle(
            bool buildSucceeded,
            bool isTornDown,
            bool isFkActive,
            bool isPausedForFk,
            bool effectiveAutoSettleOnInit)
        {
            return buildSucceeded
                && !isTornDown
                && !isFkActive
                && !isPausedForFk
                && effectiveAutoSettleOnInit;
        }

        /// <summary>
        /// Collapses post-registration SettleGeneration delta (including post-registration Initial Settle)
        /// and explicit ForceResetResidual into a single per-step reset flag.
        /// </summary>
        public static bool ConsumeSettleAndForceReset(
            ref bool forceResetResidual,
            ref int lastObservedSettleGeneration,
            bool hasController,
            int currentSettleGeneration)
        {
            bool reset = forceResetResidual;
            forceResetResidual = false;
            if (hasController && currentSettleGeneration != lastObservedSettleGeneration)
            {
                lastObservedSettleGeneration = currentSettleGeneration;
                reset = true;
            }
            return reset;
        }

        /// <summary>
        /// Strict 3-way classification for cross-character limb supply:
        /// 1. Alive + visible + SPCR enabled + built active runtime + initialized alive pool -> SharedPool
        /// 2. Alive + visible + (SPCR OFF or awaiting build / 0 instances, even if leftover pool exists) -> VanillaDynamicBone
        /// 3. Destroyed/null or hidden -> None
        /// </summary>
        public static OtherCharacterSupplyMode ResolveOtherCharacterSupplyMode(
            bool characterAlive,
            bool characterVisible,
            bool isSpcrEnabled,
            bool hasBuiltRuntime,
            bool hasInitializedPool)
        {
            if (!characterAlive || !characterVisible)
            {
                return OtherCharacterSupplyMode.None;
            }

            if (isSpcrEnabled && hasBuiltRuntime && hasInitializedPool)
            {
                return OtherCharacterSupplyMode.SharedPool;
            }

            return OtherCharacterSupplyMode.VanillaDynamicBone;
        }

        /// <summary>
        /// Determines whether a supplier mode or pool-init transition requires immediate vanilla DB rescan
        /// (<c>_studioScanCountdown = 0</c>) prior to scanning/filtering.
        /// </summary>
        public static bool RequiresDbRescanOnSupplyTransition(
            OtherCharacterSupplyMode previousMode,
            OtherCharacterSupplyMode currentMode,
            int previousPoolInitGeneration,
            int currentPoolInitGeneration)
        {
            if (currentMode == OtherCharacterSupplyMode.VanillaDynamicBone &&
                previousMode != OtherCharacterSupplyMode.VanillaDynamicBone)
            {
                return true;
            }

            if (currentMode == OtherCharacterSupplyMode.SharedPool &&
                (previousMode != OtherCharacterSupplyMode.SharedPool ||
                 previousPoolInitGeneration != currentPoolInitGeneration))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Determines whether an on-demand <c>TickGeometry</c> should execute for a SharedPool supplier
        /// (e.g. while the supplier is paused in Studio Skirt FK). Suppresses duplicate ticks in the same
        /// frame for the same <c>(InitGeneration, FitGeneration)</c>, while treating <c>RefitInPlace</c>
        /// (<c>FitGeneration</c> bump) or pool re-init (<c>InitGeneration</c> bump) as a distinct version.
        /// </summary>
        public static bool ShouldTickSupplierPoolOnDemand(
            OtherCharacterSupplyMode supplyMode,
            bool hasAliveDistinctExternalConsumer,
            PoolGeometryFreshnessKey lastTickKey,
            int currentFrame,
            int currentInitGeneration,
            int currentFitGeneration)
        {
            if (supplyMode != OtherCharacterSupplyMode.SharedPool || !hasAliveDistinctExternalConsumer)
            {
                return false;
            }

            if (currentFrame < 0 || currentInitGeneration <= 0 || currentFitGeneration <= 0)
            {
                return false;
            }

            return !lastTickKey.IsFreshFor(currentFrame, currentInitGeneration, currentFitGeneration);
        }

        /// <summary>
        /// Classifies a pool entry for <c>SharedLimbColliders</c>:
        /// L/R Thigh &amp; Calf -> normal pushout (<c>isOuterPusher = false</c>);
        /// L/R Forearm &amp; Hand -> outer pusher (<c>isOuterPusher = true</c>);
        /// independent of per-group <c>ColliderMask</c>, <c>EnableSurfaceDeform</c>, and <c>_CollisionScale</c>.
        /// </summary>
        public static bool TryClassifySharedLimbPart(
            BodyColliderPartMask part,
            BodyColliderPartMask disabledParts,
            bool usable,
            bool hostBoneActive,
            out bool isOuterPusher)
        {
            isOuterPusher = false;
            if (!usable || !hostBoneActive)
            {
                return false;
            }

            if ((part & disabledParts) != 0)
            {
                return false;
            }

            if ((part & SharedLimbOuterParts) != 0)
            {
                isOuterPusher = true;
                return true;
            }

            if ((part & SharedLimbNormalParts) != 0)
            {
                isOuterPusher = false;
                return true;
            }

            return false;
        }
    }
}
