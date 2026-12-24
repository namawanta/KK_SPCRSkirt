extern alias PoolOffline;

using System;
using System.Collections.Generic;
using System.Text;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using UnityEngine;

internal static partial class Program
{
    private static void TestLayer2FallbackAndOtherCharaAe5Part1()
    {
        TestAe5BuildPathsAndInitialSettle();
        TestAe5RecoveryTimingAndReservation();
        TestAe5MixMaskFkGlobalAndPriorityHandoff();
        TestAe5OtherCharacterSupplyModesAndFkDedup();
        TestAe5InvarianceOrderAndSteadyZeroGc();
    }

    // -------------------------------------------------------------------------
    // Wave 2B-A (Task 2B-1): Layer 2 diagnostics, percentiles, sessions and GC.
    // Synthetic ticks are microseconds. The product runner / manager / pool wiring
    // is not linked here; only the recorder contract and SkirtMeshDeformer.Step are.
    // -------------------------------------------------------------------------
    private static void TestLayer2DiagnosticsAe5Part2()
    {
        try
        {
            TestAe5DiagOffAddsNothing();
            TestAe5DiagPercentilesAndOverflow();
            TestAe5DiagWarmupReset();
            TestAe5DiagSessionBoundary();
            TestAe5DiagFrameAggregation();
            TestAe5DiagRealDeformerWiringAndZeroGc();
        }
        finally
        {
            SkirtLayer2Diagnostics.Recorder.Disable();
        }
    }

    private static void Ae5DiagFrame(Layer2DiagnosticsRecorder r, int session, long chara, long manager)
    {
        r.BeginFrame(session, 0);
        r.AddCharaColliderSync(session, chara, 0, 0, 0);
        r.RecordManagerFrame(session, manager, 0, 0, 0, 0, 0);
        r.CommitFrame(session);
    }

    private static bool Ae5DiagCountersAre(Layer2Counters c, long expected)
    {
        return c.WorkUploads == expected && c.OriginalUploads == expected && c.SettleSkips == expected &&
            c.RestSkips == expected && c.ActiveGroupsSum == expected && c.CulledClustersSum == expected &&
            c.CandidateGroupsSum == expected && c.SkippedSmrs == expected && c.SurfaceBuildCount == expected &&
            c.SurfaceCopyCount == expected && c.SharedCacheHits == expected && c.SharedCacheOverflows == expected;
    }

    private static void Ae5DiagCountAll(Layer2DiagnosticsRecorder r)
    {
        for (int k = 0; k <= (int)Layer2Counter.SharedCacheOverflows; k++)
            r.Count((Layer2Counter)k);
    }

    private static string Ae5DiagDump(Layer2DiagnosticsRecorder r)
    {
        var sb = new StringBuilder();
        r.AppendSummary(sb, 0.001);
        return sb.ToString();
    }

    private static void Ae5DiagEveryRecordCall(Layer2DiagnosticsRecorder r, int session)
    {
        r.BeginFrame(session);
        r.AddCharaColliderSync(session, 30, 10, 10, 10);
        r.AddCharaColliderSync(session, 30, 10, 10, 10);
        r.RecordManagerFrame(session, 100, 10, 10, 10, 10, 50);
        r.AddDeformerBreakdown(session, 5, 5, 5, 5, 5);
        Ae5DiagCountAll(r);
        r.CommitFrame(session);
    }

    private static void TestAe5DiagOffAddsNothing()
    {
        var r = new Layer2DiagnosticsRecorder();
        Ae5DiagEveryRecordCall(r, 0); // JIT warm-up, never enabled
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int f = 0; f < 256; f++) Ae5DiagEveryRecordCall(r, 0);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        bool neverEnabled = !r.Enabled && r.SampleCount == 0 && Ae5DiagCountersAre(r.Counters, 0);

        // Turned off again: collected data stays readable but nothing is added.
        r.ResetForSession(1, 0, 0, 0);
        Ae5DiagEveryRecordCall(r, 1);
        r.Disable();
        Ae5DiagEveryRecordCall(r, 1);
        bool retained = r.SampleCount == 1 && Ae5DiagCountersAre(r.Counters, 1) &&
            r.Breakdown.DeformerStep == 50;

        Ae("ae5-diag-off-zero-samples-counters-gc", neverEnabled && retained && allocated == 0);
    }

    private static void TestAe5DiagPercentilesAndOverflow()
    {
        // N11: 200 slow frames first, then 3,400 fast ones. A short ring would forget the slow tail.
        var r = new Layer2DiagnosticsRecorder();
        r.ResetForSession(1, 0, 0, 0);
        for (int f = 0; f < 3600; f++) Ae5DiagFrame(r, 1, f < 200 ? 20000 : 5000, 0);
        Layer2SeriesSummary total = r.Summarize(Layer2Series.L2Total);
        Layer2SeriesSummary chara = r.Summarize(Layer2Series.CharaColliderSync);
        Ae("ae5-diag-3600-skewed-nearest-rank",
            total.P50 == 5000 && total.P95 == 20000 && total.P99 == 20000 &&
            chara.P50 == 5000 && chara.P95 == 20000 && chara.P99 == 20000 &&
            total.Samples == 3600 && total.OverflowCount == 0 && total.MaxTicks == 20000 &&
            r.WindowState == "FULL" && Ae5DiagDump(r).Contains("window=FULL capacity=8192 samples=3600"));

        long[] ten = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
        Ae("ae5-diag-nearest-rank-index-and-clamp",
            Layer2SampleSeries.NearestRank(ten, 10, 50) == 5 &&
            Layer2SampleSeries.NearestRank(ten, 10, 95) == 10 &&
            Layer2SampleSeries.NearestRank(ten, 10, 0) == 1 &&
            Layer2SampleSeries.NearestRank(ten, 10, 200) == 10 &&
            Layer2SampleSeries.NearestRank(ten, 1, 99) == 1 &&
            Layer2SampleSeries.NearestRank(ten, 0, 99) == 0);

        // Distinct values prove the oldest 100 slow samples (>1% of 8192) are overwritten while MaxTicks keeps them.
        r.ResetForSession(2, 0, 0, 0);
        for (int f = 0; f < 8192; f++) Ae5DiagFrame(r, 2, f < 100 ? 99999 : 1000, 0);
        Layer2SeriesSummary fullSummary = r.Summarize(Layer2Series.L2Total);
        bool exactlyFull = r.OverflowCount == 0 && r.WindowState == "FULL" &&
            fullSummary.P99 == 99999 && fullSummary.P50 == 1000 && fullSummary.MaxTicks == 99999;
        for (int f = 0; f < 100; f++) Ae5DiagFrame(r, 2, 1000, 0);
        Layer2SeriesSummary overflowed = r.Summarize(Layer2Series.L2Total);
        string dump = Ae5DiagDump(r);
        Ae("ae5-diag-8200-overflow-window",
            exactlyFull && r.SampleCount == 8192 && r.OverflowCount == 100 && r.WindowState == "OVERFLOW" &&
            overflowed.P99 == 1000 && overflowed.P50 == 1000 && overflowed.MaxTicks == 99999 &&
            dump.Contains("window=OVERFLOW") && dump.Contains("overflow=100"));
    }

    private static void TestAe5DiagWarmupReset()
    {
        var r = new Layer2DiagnosticsRecorder();
        r.ResetForSession(1, 0, 0, 3);
        for (int f = 0; f < 3; f++)
        {
            r.BeginFrame(1, 0);
            r.AddCharaColliderSync(1, 100000, 100000, 0, 0);
            Ae5DiagCountAll(r);
            r.CommitFrame(1);
        }
        bool during = r.WindowState == "WARMUP" && r.SampleCount == 3 && r.WarmupExcludedCount == 3 &&
            Ae5DiagCountersAre(r.Counters, 3);
        for (int f = 0; f < 4; f++) Ae5DiagFrame(r, 1, 5000, 0);
        Layer2SeriesSummary s = r.Summarize(Layer2Series.L2Total);
        Layer2Counters postWarmup = r.Counters;
        // P3-2: SkippedSmrs is counted during build (before warmup ends) and preserved; other 11 counters reset.
        bool countersResetKeepingSkipped =
            postWarmup.SkippedSmrs == 3 &&
            postWarmup.WorkUploads == 0 && postWarmup.OriginalUploads == 0 &&
            postWarmup.SettleSkips == 0 && postWarmup.RestSkips == 0 &&
            postWarmup.ActiveGroupsSum == 0 && postWarmup.CulledClustersSum == 0 &&
            postWarmup.CandidateGroupsSum == 0 && postWarmup.SurfaceBuildCount == 0 &&
            postWarmup.SurfaceCopyCount == 0 && postWarmup.SharedCacheHits == 0 &&
            postWarmup.SharedCacheOverflows == 0;
        Ae("ae5-diag-warmup-frames-discarded",
            during && r.WindowState == "FULL" && s.Samples == 4 && s.MaxTicks == 5000 && s.MeanTicks == 5000.0 &&
            r.WarmupExcludedCount == 3 && r.Breakdown.L1Distribute == 0 && countersResetKeepingSkipped &&
            Ae5DiagDump(r).Contains("warmupExcluded=3"));

        // Tick-based limit (the product uses 30 s of Stopwatch ticks).
        r.ResetForSession(2, 1000, 500, 0);
        r.BeginFrame(2, 1499);
        r.AddCharaColliderSync(2, 100000, 0, 0, 0);
        r.CommitFrame(2);
        bool stillWarm = r.IsWarmingUp;
        r.BeginFrame(2, 1500);
        r.AddCharaColliderSync(2, 5000, 0, 0, 0);
        r.CommitFrame(2);
        bool tickEnded = !r.IsWarmingUp && r.SampleCount == 1 && r.WarmupExcludedCount == 1 &&
            r.Summarize(Layer2Series.L2Total).MaxTicks == 5000;

        // Explicit end, including one issued in the middle of a frame (that frame is dropped).
        r.ResetForSession(3, 0, 0, int.MaxValue);
        Ae5DiagFrame(r, 3, 100000, 0);
        r.BeginFrame(3, 0);
        r.AddCharaColliderSync(3, 100000, 0, 0, 0);
        r.EndWarmup();
        r.CommitFrame(3);
        bool emptied = !r.IsWarmingUp && r.SampleCount == 0;
        Ae5DiagFrame(r, 3, 5000, 0);
        Ae("ae5-diag-warmup-tick-and-explicit-end",
            stillWarm && tickEnded && emptied && r.SampleCount == 1 && r.WarmupExcludedCount == 1 &&
            r.Summarize(Layer2Series.L2Total).MaxTicks == 5000);
    }

    private static void TestAe5DiagSessionBoundary()
    {
        var r = new Layer2DiagnosticsRecorder();
        r.ResetForSession(1, 0, 0, 2);
        for (int f = 0; f < 8200; f++) Ae5DiagFrame(r, 1, 1000, 1000);
        r.ResetForSession(1, 0, 0, 2);
        Ae5DiagFrame(r, 1, 1000, 1000);
        Ae5DiagCountAll(r);

        // The setting changes while a frame is open: the old session's partial frame must vanish.
        r.BeginFrame(1, 0);
        r.AddCharaColliderSync(1, 4000, 4000, 0, 0);
        r.ResetForSession(2, 0, 0, 0);
        bool cleared = r.Session == 2 && r.SampleCount == 0 && r.OverflowCount == 0 &&
            r.WarmupExcludedCount == 0 && !r.IsWarmingUp && r.Breakdown.L1Distribute == 0 &&
            Ae5DiagCountersAre(r.Counters, 0);
        r.AddCharaColliderSync(2, 4000, 0, 0, 0);
        r.RecordManagerFrame(1, 4000, 0, 0, 0, 0, 0);
        r.CommitFrame(1);
        r.CommitFrame(2);
        bool dropped = r.SampleCount == 0;

        r.BeginFrame(1, 0);                        // stale session cannot open a frame
        r.AddCharaColliderSync(1, 4000, 0, 0, 0);
        r.CommitFrame(1);
        r.CommitFrame(2);                          // commit without begin
        r.AddCharaColliderSync(2, 4000, 0, 0, 0);  // outside a frame
        dropped &= r.SampleCount == 0;

        r.BeginFrame(2, 0);
        r.AddCharaColliderSync(1, 4000, 0, 0, 0);  // stale value inside a new frame
        r.AddDeformerBreakdown(1, 9, 9, 9, 9, 9);
        r.AddCharaColliderSync(2, 7000, 0, 0, 0);
        r.CommitFrame(2);
        r.CommitFrame(2);                          // double commit
        Ae("ae5-diag-session-switch-discards-partial",
            cleared && dropped && r.SampleCount == 1 && r.Breakdown.CullGroups == 0 &&
            r.Summarize(Layer2Series.L2Total).MaxTicks == 7000);
    }

    private static void TestAe5DiagFrameAggregation()
    {
        var r = new Layer2DiagnosticsRecorder();
        r.ResetForSession(1, 0, 0, 0);
        r.BeginFrame(1, 0);
        r.AddCharaColliderSync(1, 3000, 1000, 800, 200);
        r.AddCharaColliderSync(1, 4000, 1500, 900, 300);
        r.AddCharaColliderSync(1, 5000, 2000, 1000, 400);
        r.RecordManagerFrame(1, 7000, 100, 200, 300, 400, 5500);
        r.AddDeformerBreakdown(1, 500, 600, 700, 800, 900);
        r.CommitFrame(1);
        Layer2Breakdown b = r.Breakdown;
        Ae("ae5-diag-multi-chara-one-sample-no-double-count",
            r.SampleCount == 1 &&
            r.Summarize(Layer2Series.CharaColliderSync).P50 == 12000 &&
            r.Summarize(Layer2Series.Manager).P50 == 7000 &&
            r.Summarize(Layer2Series.L2Total).P50 == 19000 &&
            b.L1Distribute == 4500 && b.SurfaceBuild == 2700 && b.SurfaceCopy == 900 &&
            b.StudioScan == 100 && b.StudioGeo == 200 && b.OtherGeo == 300 && b.BuildCache == 400 &&
            b.DeformerStep == 5500 && b.CullGroups == 500 && b.Prepare == 600 && b.Smooth == 700 &&
            b.Finalize == 800 && b.Upload == 900);

        // First Build: chara syncs only, no L1 trace work and no Manager record.
        r.ResetForSession(2, 0, 0, 0);
        r.BeginFrame(2, 0);
        r.AddCharaColliderSync(2, 9000, 0, 0, 0);
        r.CommitFrame(2);
        Ae("ae5-diag-build-only-frame-sampled",
            r.SampleCount == 1 && r.Summarize(Layer2Series.L2Total).P50 == 9000 &&
            r.Summarize(Layer2Series.Manager).MaxTicks == 0);
    }

    private static void TestAe5DiagRealDeformerWiringAndZeroGc()
    {
        Layer2DiagnosticsRecorder r = SkirtLayer2Diagnostics.Recorder;
        using (D3Run run = new D3Run(ClusterCullMode.AllInfluences))
        {
            r.ResetForSession(7, 0, 0, 0);
            for (int f = 0; f < D3Frames; f++)
            {
                r.BeginFrame(7);
                long ticks = run.Frame(f);
                r.RecordManagerFrame(7, ticks, 0, 0, 0, 0, ticks);
                r.CommitFrame(7);
            }
            Layer2Counters c = r.Counters;
            SkirtMeshDeformer solver = run.Solver;
            Ae("ae5-diag-real-step-transfer-counters",
                c.WorkUploads > 0 && c.WorkUploads == solver.WorkUploads &&
                c.OriginalUploads > 0 && c.OriginalUploads == solver.OriginalUploads &&
                c.SettleSkips == solver.SettleSkips && c.RestSkips == solver.RestSkips &&
                c.ActiveGroupsSum > 0 && c.CandidateGroupsSum > 0 && c.CulledClustersSum > 0);

            Layer2Breakdown b = r.Breakdown;
            Ae("ae5-diag-real-step-phase-timing",
                r.SampleCount == D3Frames && b.CullGroups > 0 && b.Prepare > 0 && b.Smooth > 0 &&
                b.Finalize > 0 && b.Upload > 0 &&
                b.CullGroups + b.Prepare + b.Smooth + b.Finalize + b.Upload <= b.DeformerStep);

            r.ResetForSession(8, 0, 0, 0);
            for (int f = 0; f < D3Frames; f++) run.Frame(f);
            Ae5DiagEveryRecordCall(r, 8);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int n = 0; n < 384; n++)
            {
                r.BeginFrame(8);
                r.AddCharaColliderSync(8, 30, 10, 10, 10);
                r.AddCharaColliderSync(8, 40, 10, 10, 10);
                r.AddCharaColliderSync(8, 50, 10, 10, 10);
                long ticks = run.Frame(n % D3Frames);
                r.RecordManagerFrame(8, ticks, 0, 0, 0, 0, ticks);
                Ae5DiagCountAll(r);
                r.CommitFrame(8);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Ae("ae5-diag-on-steady-384f-zero-gc", r.SampleCount == 385 && allocated == 0);
            r.Disable();
        }
    }

    // -------------------------------------------------------------------------
    // Recording production-equivalent harness linking real SkirtLayer2Diagnostics,
    // SkirtMeshDeformer, SkirtMeshCloneLease, SkirtSmrSnapshot, SkirtGroupLogic,
    // SkirtGrabMath, and SPCRSkirtConfig.
    // -------------------------------------------------------------------------

    private sealed class Ae5Character : UnityEngine.Object
    {
        public readonly GameObject gameObject = new GameObject();
        public bool visibleAll = true;
        public readonly SkirtMeshDeformer.ChaControl DeformerOwner = new SkirtMeshDeformer.ChaControl();

        public Ae5Character(string charaName)
        {
            name = charaName;
            gameObject.name = charaName;
        }

        public bool IsAlive
        {
            get { return this != null && gameObject != null; }
        }

        public bool IsVisible
        {
            get { return IsAlive && visibleAll && gameObject.activeInHierarchy; }
        }
    }

    private sealed class Ae5VanillaDbc : UnityEngine.Object
    {
        public readonly GameObject gameObject = new GameObject();
        public bool enabled = true;
        public Ae5Character Owner;
        public BodyColliderPartMask Part;
        public float Radius = 0.045f;
        public float Height = 0.22f;
        public Vector3 Center;

        public bool isActiveAndEnabled
        {
            get { return this != null && enabled && gameObject != null && gameObject.activeInHierarchy; }
        }
    }

    private sealed class Ae5PoolEntry
    {
        public BodyColliderPartMask Part;
        public bool Usable = true;
        public bool HostBoneActive = true;
        public Vector3 Center;
        public float BaseRadius = 0.05f;
        public float BaseHeight = 0.20f;
        public float WorldRadius = 0.05f;
        public float WorldHeight = 0.20f;
        public float RadiusTailScale = 1.0f;
    }

    private sealed class Ae5RecordingPool
    {
        private static readonly SurfaceColliderInfo[] Empty = new SurfaceColliderInfo[0];

        public readonly Ae5PoolEntry[] Entries;
        private int _initSeq;
        private int _fitSeq;
        private PoolGeometryFreshnessKey _lastTickKey = PoolGeometryFreshnessKey.Invalid;
        private PoolGeometryFreshnessKey _sharedBuiltKey = PoolGeometryFreshnessKey.Invalid;
        private BodyColliderPartMask _sharedBuiltDisabled;
        private SurfaceColliderInfo[] _sharedLimbs = Empty;
        private int _sharedLimbCount;
        private int _sharedLimbOuterCount;

        public bool IsInitialized { get; private set; }
        public int InitGeneration { get; private set; }
        public int FitGeneration { get; private set; }
        public int LastTickFrame { get; private set; } = -1;
        public PoolGeometryFreshnessKey LastTickKey { get { return _lastTickKey; } }
        public SurfaceColliderInfo[] SharedLimbColliders { get { return _sharedLimbs; } }
        public int SharedLimbColliderCount { get { return _sharedLimbCount; } }
        public int SharedLimbOuterPusherCount { get { return _sharedLimbOuterCount; } }
        public bool IsSharedLimbBuilt { get { return _sharedBuiltKey.FrameCount >= 0 && _sharedLimbs.Length > 0; } }

        public int TickGeometryCalls;
        public int SharedLimbBuildCalls;
        public int SurfaceBuildCalls;
        public Vector3 PoseOffset;
        public readonly SurfaceColliderCacheState SurfaceCache = new SurfaceColliderCacheState(); // product core
        private readonly SurfaceColliderInfo[][] _sharedSurface =
            new SurfaceColliderInfo[SurfaceColliderCacheState.DefaultSharedSurfaceCacheSlots][];

        public Ae5RecordingPool()
        {
            BodyColliderPartMask[] ordered = SkirtGroupLogic.CreateOrderedParts();
            Entries = new Ae5PoolEntry[ordered.Length];
            for (int i = 0; i < ordered.Length; i++)
            {
                Entries[i] = new Ae5PoolEntry
                {
                    Part = ordered[i],
                    Center = new Vector3(i * 0.01f, 0f, 0f),
                    BaseRadius = 0.04f + (i * 0.001f),
                    BaseHeight = 0.16f
                };
            }
            for (int i = 0; i < _sharedSurface.Length; i++) _sharedSurface[i] = new SurfaceColliderInfo[ordered.Length];
        }

        public void Initialize(Ae5SceneManager manager, Ae5Character owner, SPCRSkirtConfig cfg)
        {
            DisposeCore(manager, false);
            InitGeneration = ++_initSeq;
            FitGeneration = ++_fitSeq;
            LastTickFrame = -1;
            _lastTickKey = PoolGeometryFreshnessKey.Invalid;
            InvalidateSharedLimbSlice();
            IsInitialized = true;
            if (manager != null) manager.NotifyPoolInitialized(owner, this);
        }

        public void RefitInPlace(float newBaseRadiusScale)
        {
            if (!IsInitialized) return;
            SurfaceCache.Invalidate();
            for (int i = 0; i < Entries.Length; i++)
            {
                Entries[i].BaseRadius = (0.04f + (i * 0.001f)) * newBaseRadiusScale;
            }
            FitGeneration = ++_fitSeq;
            InvalidateSharedLimbSlice();
        }

        public void TickGeometry(SPCRSkirtConfig cfg, int frameCount)
        {
            if (!IsInitialized || cfg == null) return;
            TickGeometryCalls++;
            SurfaceCache.Invalidate();
            float globalRadiusScale = cfg.Colliders != null ? cfg.Colliders.GlobalRadiusScale : 1.0f;
            float globalRadiusOffset = cfg.Colliders != null ? cfg.Colliders.GlobalRadiusOffset : 0.0f;
            float globalLengthScale = cfg.Colliders != null ? cfg.Colliders.GlobalLengthScale : 1.0f;

            for (int i = 0; i < Entries.Length; i++)
            {
                Ae5PoolEntry e = Entries[i];
                if (!e.Usable)
                {
                    e.HostBoneActive = false;
                    e.WorldRadius = 0.0001f;
                    e.WorldHeight = 0f;
                    continue;
                }
                float r = e.BaseRadius * globalRadiusScale + globalRadiusOffset;
                e.WorldRadius = r > 0.0001f ? r : 0.0001f;
                e.WorldHeight = e.BaseHeight * globalLengthScale;
                e.Center = new Vector3(i * 0.01f + PoseOffset.x, PoseOffset.y, PoseOffset.z);
            }

            LastTickFrame = frameCount;
            _lastTickKey = new PoolGeometryFreshnessKey(frameCount, InitGeneration, FitGeneration);
            InvalidateSharedLimbSlice();
            SurfaceCache.CompleteGeometry();
        }

        public void InvalidateSharedLimbSlice()
        {
            _sharedLimbCount = 0;
            _sharedLimbOuterCount = 0;
            _sharedBuiltKey = PoolGeometryFreshnessKey.Invalid;
        }

        public int EnsureSharedLimbCollidersForTick(
            Ae5Character cha,
            SPCRSkirtConfig cfg,
            bool tickGeometryIfStale,
            int frameCount)
        {
            if (!IsInitialized || cha == null || !cha.IsAlive || cfg == null)
            {
                InvalidateSharedLimbSlice();
                return 0;
            }

            if (tickGeometryIfStale && !_lastTickKey.IsFreshFor(frameCount, InitGeneration, FitGeneration))
            {
                TickGeometry(cfg, frameCount);
            }

            BodyColliderPartMask disabled = cfg.Colliders != null
                ? cfg.Colliders.DisabledParts
                : BodyColliderPartMask.None;

            if (_sharedBuiltKey.IsFreshFor(frameCount, InitGeneration, FitGeneration) &&
                _sharedBuiltDisabled == disabled)
            {
                return _sharedLimbCount;
            }

            if (_sharedLimbs.Length < SkirtLayer2Diagnostics.MaxSharedLimbColliderCount)
            {
                _sharedLimbs = new SurfaceColliderInfo[SkirtLayer2Diagnostics.MaxSharedLimbColliderCount];
            }

            SharedLimbBuildCalls++;
            int w = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                bool wantOuter = pass == 0;
                for (int i = 0; i < Entries.Length; i++)
                {
                    Ae5PoolEntry e = Entries[i];
                    bool isOuter;
                    if (!SkirtLayer2Diagnostics.TryClassifySharedLimbPart(
                            e.Part, disabled, e.Usable, e.HostBoneActive, out isOuter))
                    {
                        continue;
                    }
                    if (isOuter != wantOuter) continue;
                    _sharedLimbs[w++] = BuildInfo(e, isOuter, SkirtLayer2Diagnostics.SharedLimbCollisionScale);
                }
                if (pass == 0) _sharedLimbOuterCount = w;
            }

            _sharedLimbCount = w;
            _sharedBuiltKey = new PoolGeometryFreshnessKey(frameCount, InitGeneration, FitGeneration);
            _sharedBuiltDisabled = disabled;
            return w;
        }

        public static SurfaceColliderInfo BuildInfo(Ae5PoolEntry e, bool isOuter, float collisionScale)
        {
            float half = e.WorldHeight * 0.5f;
            Vector3 head = new Vector3(e.Center.x, e.Center.y - half, e.Center.z);
            Vector3 tail = new Vector3(e.Center.x, e.Center.y + half, e.Center.z);
            float r = e.WorldRadius * collisionScale;
            if (r < 0.0001f) r = 0.0001f;
            Vector3 ext = new Vector3(r, r, r);
            Vector3 axis = new Vector3(tail.x - head.x, tail.y - head.y, tail.z - head.z);
            return new SurfaceColliderInfo
            {
                Head = head,
                Tail = tail,
                AxisDir = axis,
                LengthSq = axis.x * axis.x + axis.y * axis.y + axis.z * axis.z,
                RadiusHead = r,
                RadiusTail = r * e.RadiusTailScale,
                AabbMin = new Vector3(head.x - ext.x, head.y - ext.y, head.z - ext.z),
                AabbMax = new Vector3(tail.x + ext.x, tail.y + ext.y, tail.z + ext.z),
                IsOuterPusher = isOuter
            };
        }

        public void SyncToInstance(
            SPCRSkirtConfig cfg,
            BodyColliderPartMask groupMask,
            bool effectiveGroupL2,
            bool effectiveUseOuter,
            float collisionScale,
            bool buildSurface,
            bool shareSurfaceCache,
            bool[] l1EnabledOut,
            float[] l1RadiusOut,
            float[] l1HeightOut,
            SurfaceColliderInfo[] privateSurface,
            out SurfaceColliderInfo[] published,
            out int surfaceCount,
            out SurfacePublicationToken token)
        {
            published = null;
            surfaceCount = 0;
            token = default(SurfacePublicationToken);
            BodyColliderPartMask disabled = cfg.Colliders != null
                ? cfg.Colliders.DisabledParts
                : BodyColliderPartMask.None;
            bool globalL2 = cfg.EnableSurfaceDeform;
            int sc = 0;

            buildSurface &= SurfaceCache.GeometryCompleted;
            int slot = -1;
            var lookup = SurfaceCacheLookup.Overflow;
            if (buildSurface && shareSurfaceCache)
            {
                lookup = SurfaceCache.Acquire(new SurfaceColliderCacheKey(
                    (ulong)groupMask, (ulong)disabled, globalL2, effectiveGroupL2, effectiveUseOuter,
                    FloatIntUnion.FloatToInt32Bits(collisionScale)), InitGeneration, out slot);
                if (lookup == SurfaceCacheLookup.Overflow)
                    SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.SharedCacheOverflows);
            }
            bool build = buildSurface && lookup != SurfaceCacheLookup.Hit;
            SurfaceColliderInfo[] target = slot >= 0 ? _sharedSurface[slot] : privateSurface;

            for (int i = 0; i < Entries.Length; i++)
            {
                Ae5PoolEntry e = Entries[i];
                ColliderPartState st = SkirtGroupLogic.EvaluateColliderPartState(
                    e.Part, groupMask, disabled, e.HostBoneActive,
                    globalL2, effectiveGroupL2, effectiveUseOuter);
                bool usable = e.Usable && e.HostBoneActive;
                l1EnabledOut[i] = usable && st.Layer1Enabled;
                l1RadiusOut[i] = e.WorldRadius;
                l1HeightOut[i] = e.WorldHeight;

                if (!build) continue;
                if (e.Part == BodyColliderPartMask.Floor) continue;
                if (!usable) continue;
                if (!st.Layer1Enabled && !st.Layer2OuterPusherEnabled) continue;
                target[sc++] = BuildInfo(e, st.TreatAsOuterPusher, collisionScale);
            }
            if (!buildSurface) return;
            if (build)
            {
                SurfaceBuildCalls++;
                SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.SurfaceBuildCount);
                if (slot >= 0) SurfaceCache.Commit(slot, sc);
            }
            else
            {
                sc = SurfaceCache.GetSlot(slot).Count;
                SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.SharedCacheHits);
            }
            published = target;
            surfaceCount = sc;
            token = slot >= 0 ? SurfaceCache.CreateSharedToken(slot) : SurfaceCache.CreatePrivateToken(InitGeneration);
        }

        public void Dispose(Ae5SceneManager manager)
        {
            DisposeCore(manager, true);
        }

        private void DisposeCore(Ae5SceneManager manager, bool notify)
        {
            SurfaceCache.Invalidate();
            IsInitialized = false;
            _sharedLimbs = Empty;
            InvalidateSharedLimbSlice();
            LastTickFrame = -1;
            _lastTickKey = PoolGeometryFreshnessKey.Invalid;
            if (notify && manager != null) manager.NotifyPoolDisposed(this);
        }
    }

    private sealed class Ae5Registration
    {
        public Ae5Instance Owner;
        public SkirtMeshDeformer Deformer;
        public SPCRSkirtConfig Config;
        public Ae5Character Character;
        public bool ForceResetResidual;
        public int Priority;
        public int LastObservedSettleGeneration;
        public bool IsActiveRegistration;
        public SurfaceColliderInfo[] SceneColliders = new SurfaceColliderInfo[32];
        public int SceneColliderCount;
        public int SceneOuterPusherCount;
        public int StepCalls;
        public int StepForceResetTrueCount;
    }

    private sealed class Ae5Instance
    {
        public struct SkippedInfo
        {
            public string Name;
            public string Reason;
        }

        public readonly string GroupId;
        public readonly int Priority;
        public readonly List<SkinnedMeshRenderer> Renderers = new List<SkinnedMeshRenderer>();
        public readonly Transform[] ChainRoots;
        public readonly Transform DrivenBone;
        public string SlotKey = "top";
        public float CollisionScale = 1.0f;
        public bool FailActivation;
        public bool ForcePostReleaseRegisterFail;

        public Ae5Character Cha;
        public Ae5SceneManager Manager;
        public Ae5RecordingPool Pool;
        public SPCRSkirtConfig BaseConfig;
        public PhysicsGroupConfig GroupConfig;
        public bool RuntimeActive;
        public bool TornDown;
        public bool PausedForFk;
        public bool BuiltForCurrentConfig;
        public bool RetryMeshReservation;
        public int OutfitGeneration = 1;

        public int SettleGeneration;
        public int InitialSettleCalls;
        public int ExplicitSettleCalls;
        public int SyncCollidersCalls;
        public bool HandL1AtInitialSettle;
        public bool ForearmL1AtInitialSettle;
        public bool BuildingInProgress;
        public int GrabPinsInjectedDuringBuild;
        public int GrabPinsInjectedInTick;

        public readonly bool[] L1PartEnabled;
        public readonly float[] L1PartRadius;
        public readonly float[] L1PartHeight;
        private readonly SurfaceColliderInfo[] _privateSurface;
        private SurfaceColliderInfo[] _publishedSurface;
        private int _publishedSurfaceCount;
        private SurfacePublicationToken _publishedToken;
        public bool SkipUnusedSurfaceBuild; // P-3a toggle (false = "00" baseline)
        public bool ShareSurfaceCache; // P-3b toggle
        public int ManagerResyncCalls;
        public int SurfaceCopyCalls;

        public readonly List<SkirtMeshDeformer> Deformers = new List<SkirtMeshDeformer>();
        public readonly List<Ae5Registration> Registrations = new List<Ae5Registration>();
        public readonly List<SkippedInfo> Skipped = new List<SkippedInfo>();
        public readonly List<string> Trace;
        public bool RecordTrace = true;

        public Ae5Instance(string groupId, int priority, Transform drivenBone, List<string> sharedTrace = null)
        {
            GroupId = groupId;
            Priority = priority;
            DrivenBone = drivenBone;
            ChainRoots = new[] { drivenBone, new Transform() };
            Trace = sharedTrace ?? new List<string>();
            int partCount = SkirtGroupLogic.CreateOrderedParts().Length;
            L1PartEnabled = new bool[partCount];
            L1PartRadius = new float[partCount];
            L1PartHeight = new float[partCount];
            _privateSurface = new SurfaceColliderInfo[partCount];
        }

        // Mirrors ColliderBridge.TryGetPublishedSurfaceColliders.
        public bool TryGetPublished(out SurfaceColliderInfo[] colliders, out int count)
        {
            bool ok = Pool != null &&
                Pool.SurfaceCache.IsPublicationValid(_publishedToken, Pool.IsInitialized, Pool.InitGeneration);
            colliders = ok ? _publishedSurface : null;
            count = ok ? _publishedSurfaceCount : 0;
            return ok;
        }

        public int BridgeSurfaceCount
        {
            get
            {
                SurfaceColliderInfo[] colliders;
                int count;
                TryGetPublished(out colliders, out count);
                return count;
            }
        }

        private int FindPartIndex(BodyColliderPartMask part)
        {
            for (int i = 0; i < Pool.Entries.Length; i++)
            {
                if (Pool.Entries[i].Part == part) return i;
            }
            return -1;
        }

        public bool IsL1Enabled(BodyColliderPartMask part)
        {
            int idx = FindPartIndex(part);
            return idx >= 0 && L1PartEnabled[idx];
        }

        public int CountBridgeOuterPushers()
        {
            int n = 0;
            SurfaceColliderInfo[] colliders;
            int count;
            TryGetPublished(out colliders, out count);
            for (int i = 0; i < count; i++)
            {
                if (colliders[i].IsOuterPusher) n++;
            }
            return n;
        }

        public bool Build(
            Ae5Character cha,
            SPCRSkirtConfig cfg,
            Ae5RecordingPool pool,
            Ae5SceneManager manager,
            bool deferMeshLayer,
            bool deferInitialSettle = false)
        {
            Cha = cha;
            BaseConfig = cfg;
            GroupConfig = cfg.FindGroup(GroupId);
            Pool = pool;
            Manager = manager;
            PausedForFk = false;
            TornDown = false;

            Trace.Add("Build:" + GroupId);
            BuildingInProgress = true;
            try
            {
                if (FailActivation)
                {
                    RuntimeActive = false;
                    Teardown();
                    return false;
                }

                RuntimeActive = true;
                if (deferMeshLayer)
                {
                    if (!deferInitialSettle)
                    {
                        SyncColliders(BaseConfig);
                        TryRunInitialSettle(PausedForFk);
                    }
                    return true;
                }

                CompleteInitialBuildAfterMeshLayer(BaseConfig, PausedForFk, deferInitialSettle);
                return true;
            }
            finally
            {
                BuildingInProgress = false;
            }
        }

        public void InjectGrabPinFromApplyGrabSlots()
        {
            if (BuildingInProgress) GrabPinsInjectedDuringBuild++;
            else GrabPinsInjectedInTick++;
        }

        public void SettlePhysicsPublicWrapper(SPCRSkirtConfig cfg)
        {
            if (!TornDown && !PausedForFk && RuntimeActive)
            {
                if (cfg != null) SyncColliders(cfg);
                ExplicitSettleCalls++;
                SettleGeneration++;
                for (int i = 0; i < Registrations.Count; i++) Registrations[i].ForceResetResidual = true;
            }
        }

        public void CompleteInitialBuildAfterMeshLayer(SPCRSkirtConfig cfg, bool isFkActive, bool deferInitialSettle)
        {
            if (TornDown) return;
            RebuildDeformersCore();
            SyncColliders(cfg);
            if (!deferInitialSettle)
            {
                TryRunInitialSettle(isFkActive);
            }
        }

        public bool TryRunInitialSettle(bool isFkActive)
        {
            bool autoSettle = BaseConfig != null && BaseConfig.AutoSettleOnInit;
            if (!SkirtLayer2Diagnostics.ShouldRunInitialSettle(
                    RuntimeActive, TornDown, isFkActive, PausedForFk, autoSettle))
            {
                return false;
            }
            InitialSettleCalls++;
            HandL1AtInitialSettle = IsL1Enabled(BodyColliderPartMask.HandL) && IsL1Enabled(BodyColliderPartMask.HandR);
            ForearmL1AtInitialSettle = IsL1Enabled(BodyColliderPartMask.ForearmL) && IsL1Enabled(BodyColliderPartMask.ForearmR);
            SettleGeneration++;
            Trace.Add("InitialSettle:" + GroupId + ":handL1=" + HandL1AtInitialSettle);
            return true;
        }

        public void RebuildDeformers()
        {
            if (TornDown) return;
            RebuildDeformersCore();
            SyncColliders(BaseConfig);
        }

        public void RebuildDeformersCore()
        {
            DisposeDeformers();
            Skipped.Clear();
            Trace.Add("RebuildDeformers:" + GroupId + ":p" + Priority);

            if (BaseConfig == null) return;
            bool groupL2 = GroupConfig == null || GroupConfig.EnableSurfaceDeform;
            bool effectiveL2 = BaseConfig.EnableSurfaceDeform && groupL2;
            if (!effectiveL2) return;

            BuiltForCurrentConfig = true;
            RetryMeshReservation = false;

            if (Cha == null || !RuntimeActive || DrivenBone == null) return;
            HashSet<Transform> driven = new HashSet<Transform> { DrivenBone };

            for (int i = 0; i < Renderers.Count; i++)
            {
                SkinnedMeshRenderer smr = Renderers[i];
                string smrName = smr != null && smr.gameObject != null ? smr.gameObject.name : "?";
                SkirtMeshDeformer deformer = new SkirtMeshDeformer();
                Ae5Registration reg = null;
                bool retained = false;
                string skipReason = "unknown";

                try
                {
                    if (smr == null)
                    {
                        skipReason = "null-smr";
                        continue;
                    }
                    SkirtMeshCloneLease lease;
                    Mesh original;
                    string reason;
                    if (!SkirtMeshCloneLease.TrySource(smr, OutfitGeneration, out lease, out original, out reason))
                    {
                        skipReason = !string.IsNullOrEmpty(reason) ? reason : "source-unavailable";
                        continue;
                    }

                    Ae5Registration previous = Manager != null ? Manager.FindOwner(smr) : null;
                    if (previous != null && previous.Priority >= Priority && previous.Deformer.IsValid)
                    {
                        skipReason = "owned-by-higher-or-equal-priority";
                        continue;
                    }

                    Mesh source = lease == null ? original : lease.Source;
                    SkirtSmrSnapshot snap = SkirtSmrSnapshot.ReadLayer2(smr, original, source, out reason);
                    if (snap == null)
                    {
                        skipReason = !string.IsNullOrEmpty(reason) ? reason : "snapshot-invalid";
                        continue;
                    }

                    if (!deformer.Initialize(smr, snap, driven, Cha.DeformerOwner))
                    {
                        skipReason = "init-failed";
                        continue;
                    }

                    if (!SkirtMeshCloneLease.TryRegister(
                            smr,
                            OutfitGeneration,
                            original,
                            source,
                            delegate
                            {
                                return previous == null || previous.Owner.ReleaseRegistrationForHandoff(previous);
                            },
                            delegate (SkirtMeshCloneLease acquired)
                            {
                                if (ForcePostReleaseRegisterFail)
                                {
                                    throw new InvalidOperationException("post-release-register-fail");
                                }
                                reg = Manager.Register(this, deformer, Cha, Priority);
                                Deformers.Add(deformer);
                                Registrations.Add(reg);
                                deformer.Attach(acquired);
                            },
                            out reason))
                    {
                        skipReason = !string.IsNullOrEmpty(reason) ? reason : "register-failed";
                        if (reason == "retired-queue-full")
                        {
                            RetryMeshReservation = true;
                        }
                        continue;
                    }

                    if (PausedForFk) deformer.SetPaused(true);
                    if (!deformer.IsValid)
                    {
                        skipReason = "invalid-after-attach";
                        continue;
                    }
                    retained = true;
                }
                catch (Exception ex)
                {
                    skipReason = "exception:" + ex.GetType().Name;
                }
                finally
                {
                    if (!retained)
                    {
                        Skipped.Add(new SkippedInfo { Name = smrName, Reason = skipReason });
                        if (reg != null) ReleaseRegistration(reg);
                        else
                        {
                            deformer.ReleasePublication();
                            deformer.Dispose();
                        }
                    }
                }
            }
        }

        private bool ReleaseRegistrationForHandoff(Ae5Registration reg)
        {
            bool ok = ReleaseRegistration(reg);
            if (!TornDown)
            {
                SyncColliders(BaseConfig);
            }
            return ok;
        }

        public bool ReleaseRegistration(Ae5Registration reg)
        {
            if (Manager != null) Manager.Unregister(reg.Deformer);
            Registrations.Remove(reg);
            Deformers.Remove(reg.Deformer);
            bool restored = reg.Deformer.ReleasePublication();
            reg.Deformer.Dispose();
            return restored;
        }

        public void DisposeDeformers()
        {
            BuiltForCurrentConfig = false;
            Skipped.Clear();
            while (Registrations.Count > 0)
            {
                ReleaseRegistration(Registrations[Registrations.Count - 1]);
            }
            for (int i = 0; i < Deformers.Count; i++)
            {
                Deformers[i].ReleasePublication();
                Deformers[i].Dispose();
            }
            Deformers.Clear();
        }

        public OuterPusherResolution ResolveEffectiveOuterPusher(SPCRSkirtConfig cfg)
        {
            SPCRSkirtConfig c = cfg ?? BaseConfig;
            bool globalL2 = c != null && c.EnableSurfaceDeform;
            bool groupL2 = GroupConfig == null || GroupConfig.EnableSurfaceDeform;
            bool configuredOuter = GroupConfig == null || GroupConfig.UseHandArmOuterPusher;
            bool effectiveL2 = globalL2 && groupL2;
            bool charaVisible = Cha == null || Cha.IsVisible;

            int op = 0;
            if (effectiveL2 && BuiltForCurrentConfig)
            {
                for (int i = 0; i < Registrations.Count; i++)
                {
                    Ae5Registration r = Registrations[i];
                    if (r == null || !r.IsActiveRegistration || r.Deformer == null) continue;
                    if (charaVisible && r.Deformer.IsOperationalFor(effectiveL2))
                    {
                        op++;
                    }
                }
            }

            return SkirtLayer2Diagnostics.ResolveOuterPusher(
                globalL2, groupL2, configuredOuter, BuiltForCurrentConfig, op);
        }

        public void SyncColliders(SPCRSkirtConfig cfg)
        {
            if (TornDown || !RuntimeActive || Pool == null) return;
            SyncCollidersCalls++;
            BodyColliderPartMask mask = GroupConfig != null
                ? GroupConfig.ColliderMask
                : BodyColliderPartMask.FullBodyPreset;
            OuterPusherResolution res = ResolveEffectiveOuterPusher(cfg);
            // Mirrors ColliderBridge.SyncEveryFrame: clear the published set, distribute L1, then build/copy.
            bool buildSurface = SkirtLayer2Diagnostics.ShouldBuildSurfaceColliders(
                SkipUnusedSurfaceBuild, SkirtLayer2Diagnostics.HasSurfaceColliderConsumer(res));
            Pool.SyncToInstance(
                cfg ?? BaseConfig,
                mask,
                res.EffectiveLayer2Enabled,
                res.EffectiveUseHandArmOuterPusher,
                CollisionScale,
                buildSurface,
                ShareSurfaceCache,
                L1PartEnabled,
                L1PartRadius,
                L1PartHeight,
                _privateSurface,
                out _publishedSurface,
                out _publishedSurfaceCount,
                out _publishedToken);
            if (_publishedToken.IsPublished && !_publishedToken.IsShared)
            {
                SurfaceCopyCalls++;
                SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.SurfaceCopyCount);
            }
            if (RecordTrace) Trace.Add("SyncColliders:" + GroupId + ":outer=" + (res.EffectiveUseHandArmOuterPusher ? "L2" : "L1"));
        }

        public void ApplyConfigInPlace(SPCRSkirtConfig cfg)
        {
            if (TornDown || !RuntimeActive || PausedForFk) return;
            BaseConfig = cfg;
            GroupConfig = cfg.FindGroup(GroupId);
            bool groupL2 = GroupConfig == null || GroupConfig.EnableSurfaceDeform;
            bool effectiveL2 = cfg.EnableSurfaceDeform && groupL2;
            if (!effectiveL2)
            {
                DisposeDeformers();
            }
            else if (!BuiltForCurrentConfig || RetryMeshReservation)
            {
                RebuildDeformersCore();
            }
            else
            {
                for (int i = 0; i < Registrations.Count; i++) Registrations[i].Config = cfg;
            }
            SyncColliders(cfg);
        }

        public void EnterFkPause()
        {
            PausedForFk = true;
            for (int i = 0; i < Deformers.Count; i++) Deformers[i].SetPaused(true);
        }

        public void Step4ActivateControllerForFkResume(SPCRSkirtConfig cfg)
        {
            PausedForFk = false;
            SyncColliders(cfg);
        }

        public void CompleteDeformersAfterFkResume(SPCRSkirtConfig cfg, bool forceRebuild)
        {
            bool groupL2 = GroupConfig == null || GroupConfig.EnableSurfaceDeform;
            bool effectiveL2 = cfg.EnableSurfaceDeform && groupL2;
            if (!effectiveL2)
            {
                DisposeDeformers();
                SyncColliders(cfg);
                return;
            }
            if (forceRebuild || !BuiltForCurrentConfig || RetryMeshReservation)
            {
                RebuildDeformersCore();
                for (int i = 0; i < Registrations.Count; i++) Registrations[i].ForceResetResidual = true;
                SyncColliders(cfg);
                return;
            }
            for (int i = 0; i < Deformers.Count; i++)
            {
                Deformers[i].ResyncBones();
                Deformers[i].SetPaused(false);
            }
            SyncColliders(cfg);
        }

        public string BuildDiagnosticsText()
        {
            StringBuilder sb = new StringBuilder();
            OuterPusherResolution d = ResolveEffectiveOuterPusher(BaseConfig);
            string owner = d.EffectiveUseHandArmOuterPusher ? "L2" : "L1";
            sb.Append("Availability=").Append(d.Availability)
              .Append(" Operational=").Append(d.OperationalDeformerCount).Append('/').Append(Deformers.Count)
              .Append(" Skipped=").Append(Skipped.Count)
              .Append(" OuterOwner=").Append(owner)
              .Append(" l2FallbackToL1=").Append(d.FallbackToLayer1);
            for (int i = 0; i < Deformers.Count; i++)
            {
                SkirtMeshDeformer def = Deformers[i];
                bool isOp = (Cha == null || Cha.IsVisible) && def.IsOperationalFor(d.EffectiveLayer2Enabled);
                sb.Append(" | '").Append(def.CachedRendererName).Append("' op=").Append(isOp);
                if (!isOp)
                {
                    string reason = (Cha != null && !Cha.IsVisible)
                        ? "chara-hidden"
                        : def.DescribeNonOperationalReason(d.EffectiveLayer2Enabled);
                    sb.Append(" reason=").Append(reason);
                }
            }
            for (int i = 0; i < Skipped.Count; i++)
            {
                sb.Append(" | [skipped] '").Append(Skipped[i].Name).Append("' reason=").Append(Skipped[i].Reason);
            }
            return sb.ToString();
        }

        public void Teardown()
        {
            if (TornDown) return;
            TornDown = true;
            DisposeDeformers();
            RuntimeActive = false;
        }
    }

    private sealed class Ae5CharaController
    {
        public Ae5Character ChaControl;
        public SPCRSkirtConfig Config;
        public Ae5RecordingPool ColliderPool;
        public Ae5SceneManager Manager;
        public bool IsStudioSkirtFkActive;
        public readonly List<Ae5Instance> Instances = new List<Ae5Instance>();
        public readonly List<string> Trace = new List<string>();

        public bool IsConfigEnabled
        {
            get { return Config != null && Config.Enabled; }
        }

        public int ActiveInstanceCount
        {
            get { return Instances.Count; }
        }

        public void RebuildNowDeferred(
            IList<Ae5Instance> groups,
            int frameCount,
            SkirtLiveGrabSlotState grabSlot = null,
            SkirtLiveGrabSlotSnapshot<Transform> grabSnap = null)
        {
            ReleaseAllSafe(false);
            if (!IsConfigEnabled || ChaControl == null || !ChaControl.IsVisible)
            {
                return;
            }

            if (ColliderPool == null || !ColliderPool.IsInitialized)
            {
                if (ColliderPool != null) ColliderPool.Dispose(Manager);
                ColliderPool = new Ae5RecordingPool();
                ColliderPool.Initialize(Manager, ChaControl, Config);
            }
            ColliderPool.TickGeometry(Config, frameCount);

            for (int i = 0; i < groups.Count; i++)
            {
                Ae5Instance inst = groups[i];
                Instances.Add(inst);
                if (!inst.Build(ChaControl, Config, ColliderPool, Manager, deferMeshLayer: true, deferInitialSettle: true))
                {
                    inst.Teardown();
                    Instances.Remove(inst);
                }
            }

            if (grabSlot != null && grabSnap != null && Instances.Count > 0)
            {
                List<SkirtLiveInstanceDescriptor<Transform>> descs = new List<SkirtLiveInstanceDescriptor<Transform>>(Instances.Count);
                for (int i = 0; i < Instances.Count; i++)
                {
                    Ae5Instance inst = Instances[i];
                    descs.Add(new SkirtLiveInstanceDescriptor<Transform>
                    {
                        SlotKey = inst.SlotKey,
                        OriginSlotKey = inst.SlotKey,
                        SlotKeys = new[] { inst.SlotKey },
                        PhysicsGroupId = inst.GroupId,
                        AllowGrab = true,
                        OriginalChainRoots = inst.ChainRoots
                    });
                }
                SkirtGrabMath.RemapLiveGrabSlotAfterRebuild(grabSlot, grabSnap, descs);
                Trace.Add("GrabRemap");
            }

            Trace.Add("WeightCleanup");
            for (int priority = 3; priority >= 1; priority--)
            {
                for (int i = 0; i < Instances.Count; i++)
                {
                    if (Instances[i].Priority == priority) Instances[i].RebuildDeformersCore();
                }
            }

            if (IsStudioSkirtFkActive)
            {
                for (int i = 0; i < Instances.Count; i++) Instances[i].EnterFkPause();
            }

            for (int i = 0; i < Instances.Count; i++)
            {
                Instances[i].SyncColliders(Config);
            }

            if (!IsStudioSkirtFkActive)
            {
                for (int i = 0; i < Instances.Count; i++)
                {
                    Instances[i].TryRunInitialSettle(false);
                }
            }

            if (Manager != null) Manager.SyncCharacterSupplier(this);
            Trace.Add("InitializeBoneWatchers");
        }

        public void TickLateUpdate(int frameCount)
        {
            if (IsConfigEnabled && !IsStudioSkirtFkActive && Instances.Count > 0)
            {
                if (ColliderPool != null)
                {
                    ColliderPool.TickGeometry(Config, frameCount);
                }
                RetryPendingReservationsIfSlotFree();
                for (int i = 0; i < Instances.Count; i++)
                {
                    Instances[i].SyncColliders(Config);
                }
            }
        }

        private void RetryPendingReservationsIfSlotFree()
        {
            bool anyRetry = false;
            for (int i = 0; i < Instances.Count; i++)
            {
                anyRetry |= Instances[i].RetryMeshReservation;
            }
            if (!anyRetry || !SkirtMeshCloneLease.HasFreeSlot) return;

            for (int priority = 3; priority >= 1; priority--)
            {
                for (int i = 0; i < Instances.Count; i++)
                {
                    Ae5Instance inst = Instances[i];
                    if (inst.Priority == priority && inst.RetryMeshReservation)
                    {
                        if (!SkirtMeshCloneLease.HasFreeSlot) return;
                        inst.RebuildDeformersCore();
                    }
                }
            }
        }

        public void Step6ResumeFk()
        {
            for (int priority = 3; priority >= 1; priority--)
            {
                for (int i = 0; i < Instances.Count; i++)
                {
                    if (Instances[i].Priority == priority)
                    {
                        Instances[i].CompleteDeformersAfterFkResume(Config, false);
                    }
                }
            }
            for (int i = 0; i < Instances.Count; i++)
            {
                Instances[i].SyncColliders(Config);
            }
            if (Manager != null) Manager.SyncCharacterSupplier(this);
        }

        public void ReleaseAllSafe(bool disposeColliderPool)
        {
            for (int i = 0; i < Instances.Count; i++) Instances[i].DisposeDeformers();
            for (int i = Instances.Count - 1; i >= 0; i--) Instances[i].Teardown();
            Instances.Clear();
            if (disposeColliderPool && ColliderPool != null)
            {
                ColliderPool.Dispose(Manager);
                ColliderPool = null;
            }
            if (Manager != null) Manager.SyncCharacterSupplier(this);
        }

        public void OnDestroy()
        {
            ReleaseAllSafe(true);
            if (Manager != null) Manager.UnregisterCharacterSupplier(this);
            if (ChaControl != null) UnityEngine.Object.Destroy(ChaControl);
        }
    }

    private sealed class Ae5SupplierRecord
    {
        public Ae5CharaController Controller;
        public Ae5Character Character;
        public Ae5RecordingPool Pool;
        public OtherCharacterSupplyMode LastMode;
        public OtherCharacterSupplyMode CurrentMode;
        public int LastPoolInitGen;
        public SurfaceColliderInfo[] SnapshotColliders;
        public int SnapshotOuterCount;
        public int SnapshotCount;
        public bool SnapshotActive;

        public void ClearSnapshot()
        {
            SnapshotColliders = null;
            SnapshotOuterCount = 0;
            SnapshotCount = 0;
            SnapshotActive = false;
        }
    }

    private sealed class Ae5SceneManager
    {
        public readonly List<Ae5Registration> Registrations = new List<Ae5Registration>(8);
        public readonly List<Ae5SupplierRecord> Suppliers = new List<Ae5SupplierRecord>(8);
        public readonly List<Ae5VanillaDbc> SceneDbcs = new List<Ae5VanillaDbc>(16);

        private Ae5VanillaDbc[] _otherSources = new Ae5VanillaDbc[16];
        private Ae5Character[] _otherSourceOwners = new Ae5Character[16];
        private int _otherSourceCount;
        private SurfaceColliderInfo[] _otherColliders = new SurfaceColliderInfo[16];
        private Ae5Character[] _otherColliderOwners = new Ae5Character[16];
        private int _otherColliderCount;

        public int StudioScanCountdown;
        public int DbScanCalls;

        public static bool IsCharacterAlive(Ae5Character c)
        {
            return !ReferenceEquals(c, null) && c != null && !ReferenceEquals(c.gameObject, null) && c.gameObject != null;
        }

        public static bool IsCharacterVisible(Ae5Character c)
        {
            return IsCharacterAlive(c) && c.visibleAll && c.gameObject.activeInHierarchy;
        }

        public static bool AreDistinctAliveCharacters(Ae5Character a, Ae5Character b)
        {
            return IsCharacterAlive(a) && IsCharacterAlive(b) && !ReferenceEquals(a, b) && a != b;
        }

        public Ae5Registration FindOwner(SkinnedMeshRenderer smr)
        {
            for (int i = 0; i < Registrations.Count; i++)
            {
                Ae5Registration r = Registrations[i];
                if (r.Deformer != null && r.Deformer.Renderer == smr) return r;
            }
            return null;
        }

        public Ae5Registration Register(Ae5Instance owner, SkirtMeshDeformer deformer, Ae5Character cha, int priority)
        {
            Ae5Registration reg = new Ae5Registration
            {
                Owner = owner,
                Deformer = deformer,
                Config = owner.BaseConfig,
                Character = cha,
                Priority = priority,
                LastObservedSettleGeneration = owner.SettleGeneration,
                IsActiveRegistration = true
            };
            deformer.SetRegistered(true);
            Registrations.Add(reg);
            StudioScanCountdown = 0;
            return reg;
        }

        public void Unregister(SkirtMeshDeformer deformer)
        {
            if (deformer == null) return;
            deformer.SetRegistered(false);
            bool removed = false;
            for (int i = Registrations.Count - 1; i >= 0; i--)
            {
                if (Registrations[i].Deformer == deformer)
                {
                    Registrations[i].IsActiveRegistration = false;
                    Registrations.RemoveAt(i);
                    removed = true;
                }
            }
            if (removed) StudioScanCountdown = 0;
        }

        private static OtherCharacterSupplyMode EvaluateSupplier(
            Ae5CharaController ctrl,
            out Ae5Character cha,
            out Ae5RecordingPool pool,
            out int initGen)
        {
            bool ctrlAlive = ctrl != null;
            cha = ctrlAlive ? ctrl.ChaControl : null;
            bool alive = IsCharacterAlive(cha);
            bool vis = alive && IsCharacterVisible(cha);
            pool = ctrlAlive ? ctrl.ColliderPool : null;
            bool poolOk = pool != null && pool.IsInitialized;
            initGen = poolOk ? pool.InitGeneration : 0;
            bool enabled = ctrlAlive && ctrl.IsConfigEnabled;
            bool built = ctrlAlive && ctrl.ActiveInstanceCount > 0;
            return SkirtLayer2Diagnostics.ResolveOtherCharacterSupplyMode(alive, vis, enabled, built, poolOk);
        }

        public void SyncCharacterSupplier(Ae5CharaController ctrl)
        {
            if (ctrl == null) return;
            Ae5SupplierRecord rec = null;
            for (int i = 0; i < Suppliers.Count; i++)
            {
                if (ReferenceEquals(Suppliers[i].Controller, ctrl))
                {
                    rec = Suppliers[i];
                    break;
                }
            }
            if (rec == null)
            {
                rec = new Ae5SupplierRecord { Controller = ctrl, Character = ctrl.ChaControl };
                Suppliers.Add(rec);
            }

            Ae5Character cha;
            Ae5RecordingPool pool;
            int initGen;
            OtherCharacterSupplyMode mode = EvaluateSupplier(ctrl, out cha, out pool, out initGen);
            if (SkirtLayer2Diagnostics.RequiresDbRescanOnSupplyTransition(
                    rec.LastMode, mode, rec.LastPoolInitGen, initGen))
            {
                StudioScanCountdown = 0;
            }
            rec.Character = cha;
            if (mode != OtherCharacterSupplyMode.SharedPool)
            {
                if (rec.Pool != null) rec.Pool.InvalidateSharedLimbSlice();
                if (pool != null) pool.InvalidateSharedLimbSlice();
                rec.Pool = null;
                rec.ClearSnapshot();
            }
            else
            {
                rec.Pool = pool;
            }
        }

        public void UnregisterCharacterSupplier(Ae5CharaController ctrl)
        {
            for (int i = Suppliers.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(Suppliers[i].Controller, ctrl))
                {
                    if (Suppliers[i].Pool != null) Suppliers[i].Pool.InvalidateSharedLimbSlice();
                    Suppliers[i].ClearSnapshot();
                    Suppliers.RemoveAt(i);
                    StudioScanCountdown = 0;
                }
            }
        }

        public void NotifyPoolInitialized(Ae5Character cha, Ae5RecordingPool pool)
        {
            for (int i = 0; i < Suppliers.Count; i++)
            {
                if (Suppliers[i].Character == cha) Suppliers[i].ClearSnapshot();
            }
            StudioScanCountdown = 0;
        }

        public void NotifyPoolDisposed(Ae5RecordingPool pool)
        {
            for (int i = 0; i < Suppliers.Count; i++)
            {
                if (ReferenceEquals(Suppliers[i].Pool, pool))
                {
                    Suppliers[i].Pool = null;
                    Suppliers[i].LastPoolInitGen = 0;
                    Suppliers[i].ClearSnapshot();
                    StudioScanCountdown = 0;
                }
            }
        }

        private bool HasOperationalExternalConsumer(Ae5Character supplierCha)
        {
            if (!IsCharacterAlive(supplierCha)) return false;
            for (int i = 0; i < Registrations.Count; i++)
            {
                Ae5Registration reg = Registrations[i];
                if (reg == null || !reg.IsActiveRegistration || reg.Deformer == null || reg.Config == null) continue;
                if (!AreDistinctAliveCharacters(reg.Character, supplierCha)) continue;
                if (!IsCharacterVisible(reg.Character)) continue;
                bool groupL2 = reg.Owner == null || reg.Owner.GroupConfig == null || reg.Owner.GroupConfig.EnableSurfaceDeform;
                if (reg.Deformer.IsOperationalFor(reg.Config.EnableSurfaceDeform && groupL2)) return true;
            }
            return false;
        }

        private bool IsSuppliedBySharedPool(Ae5Character owner)
        {
            if (!IsCharacterAlive(owner)) return false;
            for (int i = 0; i < Suppliers.Count; i++)
            {
                Ae5SupplierRecord s = Suppliers[i];
                if (s.CurrentMode == OtherCharacterSupplyMode.SharedPool && s.Character == owner) return true;
            }
            return false;
        }

        private int _frame;

        public void TickLateUpdate(int frameCount)
        {
            _frame = frameCount;
            if (Registrations.Count == 0) return;

            for (int i = 0; i < Suppliers.Count; i++)
            {
                Ae5SupplierRecord rec = Suppliers[i];
                Ae5Character cha;
                Ae5RecordingPool pool;
                int initGen;
                OtherCharacterSupplyMode mode = EvaluateSupplier(rec.Controller, out cha, out pool, out initGen);
                if (SkirtLayer2Diagnostics.RequiresDbRescanOnSupplyTransition(
                        rec.LastMode, mode, rec.LastPoolInitGen, initGen))
                {
                    StudioScanCountdown = 0;
                }
                rec.Character = cha;
                rec.CurrentMode = mode;
                rec.LastMode = mode;
                rec.LastPoolInitGen = initGen;
                rec.ClearSnapshot();

                if (mode != OtherCharacterSupplyMode.SharedPool)
                {
                    if (rec.Pool != null) rec.Pool.InvalidateSharedLimbSlice();
                    if (pool != null) pool.InvalidateSharedLimbSlice();
                    rec.Pool = null;
                    continue;
                }

                rec.Pool = pool;
                if (!HasOperationalExternalConsumer(cha)) continue;

                bool tickOnDemand = SkirtLayer2Diagnostics.ShouldTickSupplierPoolOnDemand(
                    mode, true, pool.LastTickKey, frameCount, pool.InitGeneration, pool.FitGeneration);
                int count = pool.EnsureSharedLimbCollidersForTick(cha, rec.Controller.Config, tickOnDemand, frameCount);
                if (count > 0)
                {
                    rec.SnapshotColliders = pool.SharedLimbColliders;
                    rec.SnapshotOuterCount = pool.SharedLimbOuterPusherCount;
                    rec.SnapshotCount = count;
                    rec.SnapshotActive = true;
                }
            }

            if (StudioScanCountdown <= 0)
            {
                StudioScanCountdown = 120;
                ScanDbSources();
            }
            else
            {
                StudioScanCountdown--;
            }

            UpdateOtherDbGeometry();
            for (int i = 0; i < Registrations.Count; i++)
            {
                BuildRegistrationColliders(Registrations[i]);
            }

            for (int i = 0; i < Registrations.Count; i++)
            {
                Ae5Registration reg = Registrations[i];
                SkirtMeshDeformer d = reg.Deformer;
                if (d == null) continue;
                if (d.IsValid && reg.Config != null)
                {
                    int curGen = reg.Owner != null ? reg.Owner.SettleGeneration : 0;
                    bool forceReset = SkirtLayer2Diagnostics.ConsumeSettleAndForceReset(
                        ref reg.ForceResetResidual,
                        ref reg.LastObservedSettleGeneration,
                        reg.Owner != null,
                        curGen);
                    reg.StepCalls++;
                    if (forceReset) reg.StepForceResetTrueCount++;
                    if (reg.Character == null || IsCharacterVisible(reg.Character))
                    {
                        d.Step(reg.SceneColliders, reg.SceneColliderCount, reg.SceneOuterPusherCount, reg.Config, 1f / 60f, forceReset);
                    }
                }
                else if (!d.IsValid)
                {
                    reg.ForceResetResidual = false;
                }
            }
        }

        private void ScanDbSources()
        {
            DbScanCalls++;
            if (_otherSources.Length < SceneDbcs.Count)
            {
                _otherSources = new Ae5VanillaDbc[SceneDbcs.Count];
                _otherSourceOwners = new Ae5Character[SceneDbcs.Count];
            }
            int n = 0;
            for (int i = 0; i < SceneDbcs.Count; i++)
            {
                Ae5VanillaDbc dbc = SceneDbcs[i];
                if (dbc == null || !dbc.isActiveAndEnabled) continue;
                if (dbc.Owner == null) continue;
                if (IsSuppliedBySharedPool(dbc.Owner)) continue;
                if ((dbc.Part & (BodyColliderPartMask.LowerBodyPreset | BodyColliderPartMask.ArmsHandsPreset)) == 0) continue;
                _otherSources[n] = dbc;
                _otherSourceOwners[n] = dbc.Owner;
                n++;
            }
            _otherSourceCount = n;
        }

        private void UpdateOtherDbGeometry()
        {
            if (_otherColliders.Length < _otherSourceCount)
            {
                _otherColliders = new SurfaceColliderInfo[_otherSourceCount];
                _otherColliderOwners = new Ae5Character[_otherSourceCount];
            }
            int c = 0;
            for (int i = 0; i < _otherSourceCount; i++)
            {
                Ae5VanillaDbc dbc = _otherSources[i];
                Ae5Character owner = _otherSourceOwners[i];
                if (dbc == null || !dbc.isActiveAndEnabled) continue;
                if (!IsCharacterVisible(owner) || IsSuppliedBySharedPool(owner)) continue;
                Ae5PoolEntry e = new Ae5PoolEntry
                {
                    Part = dbc.Part,
                    Center = dbc.Center,
                    WorldRadius = dbc.Radius,
                    WorldHeight = dbc.Height,
                    RadiusTailScale = 1.0f
                };
                bool isOuter = (dbc.Part & BodyColliderPartMask.OuterPusherParts) != 0;
                _otherColliders[c] = Ae5RecordingPool.BuildInfo(e, isOuter, 1.0f);
                _otherColliderOwners[c] = owner;
                c++;
            }
            _otherColliderCount = c;
        }

        private void BuildRegistrationColliders(Ae5Registration reg)
        {
            Ae5Character ownCha = reg.Character;
            SurfaceColliderInfo[] ownArr = null;
            int ownCount = 0;
            if (reg.Owner != null && IsCharacterVisible(ownCha) &&
                !reg.Owner.TryGetPublished(out ownArr, out ownCount) &&
                reg.IsActiveRegistration && reg.Deformer != null && reg.Config != null &&
                reg.Owner.Pool != null && reg.Owner.Pool.IsInitialized &&
                reg.Deformer.IsOperationalFor(reg.Config.EnableSurfaceDeform))
            {
                if (!reg.Owner.Pool.SurfaceCache.GeometryCompleted) reg.Owner.Pool.TickGeometry(reg.Config, _frame);
                reg.Owner.ManagerResyncCalls++;
                reg.Owner.SyncColliders(reg.Config);
                reg.Owner.TryGetPublished(out ownArr, out ownCount);
            }

            int needed = ownCount;
            for (int i = 0; i < Suppliers.Count; i++)
            {
                Ae5SupplierRecord s = Suppliers[i];
                if (!s.SnapshotActive || !AreDistinctAliveCharacters(ownCha, s.Character)) continue;
                needed += s.SnapshotCount;
            }
            for (int i = 0; i < _otherColliderCount; i++)
            {
                if (AreDistinctAliveCharacters(ownCha, _otherColliderOwners[i])) needed++;
            }
            if (reg.SceneColliders.Length < needed)
            {
                reg.SceneColliders = new SurfaceColliderInfo[needed * 2];
            }

            int count = 0;
            for (int k = 0; k < ownCount; k++)
            {
                if (ownArr[k].IsOuterPusher) reg.SceneColliders[count++] = ownArr[k];
            }
            for (int i = 0; i < Suppliers.Count; i++)
            {
                Ae5SupplierRecord s = Suppliers[i];
                if (!s.SnapshotActive || !AreDistinctAliveCharacters(ownCha, s.Character)) continue;
                for (int k = 0; k < s.SnapshotOuterCount; k++) reg.SceneColliders[count++] = s.SnapshotColliders[k];
            }
            for (int i = 0; i < _otherColliderCount; i++)
            {
                if (AreDistinctAliveCharacters(ownCha, _otherColliderOwners[i]) && _otherColliders[i].IsOuterPusher)
                {
                    reg.SceneColliders[count++] = _otherColliders[i];
                }
            }
            reg.SceneOuterPusherCount = count;

            for (int k = 0; k < ownCount; k++)
            {
                if (!ownArr[k].IsOuterPusher) reg.SceneColliders[count++] = ownArr[k];
            }
            for (int i = 0; i < Suppliers.Count; i++)
            {
                Ae5SupplierRecord s = Suppliers[i];
                if (!s.SnapshotActive || !AreDistinctAliveCharacters(ownCha, s.Character)) continue;
                for (int k = s.SnapshotOuterCount; k < s.SnapshotCount; k++)
                {
                    reg.SceneColliders[count++] = s.SnapshotColliders[k];
                }
            }
            for (int i = 0; i < _otherColliderCount; i++)
            {
                if (AreDistinctAliveCharacters(ownCha, _otherColliderOwners[i]) && !_otherColliders[i].IsOuterPusher)
                {
                    reg.SceneColliders[count++] = _otherColliders[i];
                }
            }
            reg.SceneColliderCount = count;
        }
    }

    private static SkinnedMeshRenderer NewAe5Smr(string smrName, bool readable = true)
    {
        SkinnedMeshRenderer smr = new SkinnedMeshRenderer { TraceWeights = false };
        smr.gameObject.name = smrName;
        Mesh m = smr.sharedMesh;
        m.isReadable = readable;
        m.BlendDeltas = new Vector3[m.vertexCount];
        for (int i = 0; i < m.normals.Length; i++)
        {
            m.normals[i] = new Vector3(0f, 0f, 1f);
        }
        return smr;
    }

    private static SPCRSkirtConfig NewAe5Config(string groupId, bool globalL2 = true, bool groupL2 = true, bool outer = true)
    {
        SPCRSkirtConfig cfg = new SPCRSkirtConfig
        {
            Enabled = true,
            EnableSurfaceDeform = globalL2,
            AutoSettleOnInit = true,
            Groups = new List<PhysicsGroupConfig>()
        };
        PhysicsGroupConfig grp = new PhysicsGroupConfig
        {
            GroupId = groupId,
            EnableSurfaceDeform = groupL2,
            UseHandArmOuterPusher = outer,
            ColliderMask = BodyColliderPartMask.FullBodyPreset
        };
        cfg.Groups.Add(grp);
        return cfg;
    }

    // 1) Both Build paths (deferred / standalone) + Grab remap + Initial Settle hand Enabled / count / SettleGeneration collapse
    private static void TestAe5BuildPathsAndInitialSettle()
    {
        // 1a. Deferred build (deferMeshLayer:true) + all SMR unreadable -> L1 hand ON inside InitialSettle (1x) + Grab remap
        {
            Ae5SceneManager mgr = new Ae5SceneManager();
            Ae5Character cha = new Ae5Character("CharaDeferredUnreadable");
            SPCRSkirtConfig cfg = NewAe5Config("gLow", true, true, true);
            cfg.Groups.Add(new PhysicsGroupConfig
            {
                GroupId = "gHigh",
                EnableSurfaceDeform = true,
                UseHandArmOuterPusher = true,
                ColliderMask = BodyColliderPartMask.FullBodyPreset
            });

            Ae5CharaController ctrl = new Ae5CharaController { ChaControl = cha, Config = cfg, Manager = mgr };
            SkinnedMeshRenderer smrLow = NewAe5Smr("skirt_low_unreadable", readable: false);
            SkinnedMeshRenderer smrHigh = NewAe5Smr("skirt_high_unreadable", readable: false);
            Ae5Instance instLow = new Ae5Instance("gLow", 1, smrLow.Binding[1], ctrl.Trace);
            instLow.Renderers.Add(smrLow);
            Ae5Instance instHigh = new Ae5Instance("gHigh", 3, smrHigh.Binding[1], ctrl.Trace);
            instHigh.Renderers.Add(smrHigh);

            // Capture live Grab snapshot on old chain order [root0, root1] and remap onto swapped order [root1, root0]
            Transform boneA = new Transform();
            Transform boneB = new Transform();
            SkirtLiveInstanceDescriptor<Transform> oldDesc = new SkirtLiveInstanceDescriptor<Transform>
            {
                SlotKey = "top",
                OriginSlotKey = "top",
                SlotKeys = new[] { "top" },
                PhysicsGroupId = "gLow",
                AllowGrab = true,
                OriginalChainRoots = new[] { boneA, boneB }
            };
            SkirtLiveGrabSlotState grabState = new SkirtLiveGrabSlotState
            {
                TargetGroupId = "gLow",
                ChainIndex = 0,
                PickChainIndex = 0,
                PickOriginSlotKey = "top",
                DepthRatio = 0.75f,
                PickDepthRatio = 0.75f
            };
            grabState.Anchors.Add(new SkirtGrabAnchorView { SlotKey = "top", ChainIndex = 0, DepthRatio = 0.75f });
            SkirtLiveGrabSlotSnapshot<Transform> snap = SkirtGrabMath.CaptureLiveGrabSlotSnapshot(
                grabState, new[] { oldDesc }, 0);
            instLow.ChainRoots[0] = boneB;
            instLow.ChainRoots[1] = boneA;

            ctrl.RebuildNowDeferred(new[] { instLow, instHigh }, 10, grabState, snap);
            instLow.InjectGrabPinFromApplyGrabSlots();

            int idxBuildLow = ctrl.Trace.IndexOf("Build:gLow");
            int idxGrab = ctrl.Trace.IndexOf("GrabRemap");
            int idxCleanup = ctrl.Trace.IndexOf("WeightCleanup");
            int idxRebP3 = ctrl.Trace.IndexOf("RebuildDeformers:gHigh:p3");
            int idxRebP1 = ctrl.Trace.IndexOf("RebuildDeformers:gLow:p1");
            int idxSyncLow = ctrl.Trace.IndexOf("SyncColliders:gLow:outer=L1");
            int idxSettleLow = ctrl.Trace.IndexOf("InitialSettle:gLow:handL1=True");
            int idxWatch = ctrl.Trace.IndexOf("InitializeBoneWatchers");

            Ae("ae5-deferred-order-and-grab-remap",
                idxBuildLow >= 0 && idxBuildLow < idxGrab && idxGrab < idxCleanup &&
                idxCleanup < idxRebP3 && idxRebP3 < idxRebP1 && idxRebP1 < idxSyncLow &&
                idxSyncLow < idxSettleLow && idxSettleLow < idxWatch &&
                grabState.ChainIndex == 1 && grabState.PickChainIndex == 1 &&
                instLow.GrabPinsInjectedDuringBuild == 0 && instLow.GrabPinsInjectedInTick == 1);

            int syncBeforeExplicit = instLow.SyncCollidersCalls;
            instLow.SettlePhysicsPublicWrapper(cfg);
            bool explicitWrapperDistinct = instLow.ExplicitSettleCalls == 1 &&
                instLow.SyncCollidersCalls == syncBeforeExplicit + 1;

            Ae("ae5-deferred-unreadable-initial-settle-hand-on",
                instLow.InitialSettleCalls == 1 && instHigh.InitialSettleCalls == 1 &&
                explicitWrapperDistinct && instHigh.ExplicitSettleCalls == 0 &&
                instLow.HandL1AtInitialSettle && instLow.ForearmL1AtInitialSettle &&
                instHigh.HandL1AtInitialSettle && instHigh.ForearmL1AtInitialSettle);

            ctrl.OnDestroy();
            SkirtMeshCloneLease.PurgeDestroyed();
        }

        // 1b. Deferred build with operational L2 -> L1 hand OFF inside InitialSettle + SettleGeneration & ForceResetResidual collapse to 1 bool
        {
            Ae5SceneManager mgr = new Ae5SceneManager();
            Ae5Character cha = new Ae5Character("CharaDeferredReadable");
            SPCRSkirtConfig cfg = NewAe5Config("gMain", true, true, true);
            Ae5CharaController ctrl = new Ae5CharaController { ChaControl = cha, Config = cfg, Manager = mgr };
            SkinnedMeshRenderer smr = NewAe5Smr("skirt_main_ok", readable: true);
            Ae5Instance inst = new Ae5Instance("gMain", 2, smr.Binding[1], ctrl.Trace);
            inst.Renderers.Add(smr);

            ctrl.RebuildNowDeferred(new[] { inst }, 20);
            Ae5Registration reg = inst.Registrations[0];
            // Registration saw SettleGeneration=0 at Register, then InitialSettle bumped SettleGeneration=1;
            // also request explicit ForceResetResidual=true to confirm single-bool collapse.
            reg.ForceResetResidual = true;
            long origUploadsBefore = reg.Deformer.OriginalUploads;
            mgr.TickLateUpdate(20);

            Ae("ae5-deferred-readable-l2-outer-and-settlegen-collapse",
                inst.InitialSettleCalls == 1 &&
                !inst.HandL1AtInitialSettle && !inst.ForearmL1AtInitialSettle &&
                inst.CountBridgeOuterPushers() == 4 &&
                inst.SettleGeneration == 1 &&
                reg.LastObservedSettleGeneration == 1 &&
                !reg.ForceResetResidual &&
                reg.StepCalls == 1 && reg.StepForceResetTrueCount == 1 &&
                reg.Deformer.OriginalUploads == origUploadsBefore);

            ctrl.OnDestroy();
            SkirtMeshCloneLease.PurgeDestroyed();
        }

        // 1c. Standalone Build (deferMeshLayer:false) + AutoSettleOnInit OFF / FK active / Build failure -> 0 InitialSettle
        {
            Ae5SceneManager mgr = new Ae5SceneManager();
            Ae5Character cha = new Ae5Character("CharaStandalone");
            SPCRSkirtConfig cfg = NewAe5Config("gSolo", true, true, true);
            Ae5RecordingPool pool = new Ae5RecordingPool();
            pool.Initialize(mgr, cha, cfg);
            pool.TickGeometry(cfg, 30);

            SkinnedMeshRenderer smrBad = NewAe5Smr("solo_unreadable", readable: false);
            Ae5Instance soloFallback = new Ae5Instance("gSolo", 1, smrBad.Binding[1]);
            soloFallback.Renderers.Add(smrBad);
            bool ok1 = soloFallback.Build(cha, cfg, pool, mgr, deferMeshLayer: false);

            cfg.AutoSettleOnInit = false;
            SkinnedMeshRenderer smrOk = NewAe5Smr("solo_autosettle_off", readable: true);
            Ae5Instance soloNoSettle = new Ae5Instance("gSolo", 1, smrOk.Binding[1]);
            soloNoSettle.Renderers.Add(smrOk);
            bool ok2 = soloNoSettle.Build(cha, cfg, pool, mgr, deferMeshLayer: false);

            cfg.AutoSettleOnInit = true;
            Ae5Instance soloFail = new Ae5Instance("gSolo", 1, smrOk.Binding[1]) { FailActivation = true };
            bool ok3 = soloFail.Build(cha, cfg, pool, mgr, deferMeshLayer: false);

            Ae("ae5-standalone-build-paths",
                ok1 && soloFallback.InitialSettleCalls == 1 && soloFallback.HandL1AtInitialSettle &&
                ok2 && soloNoSettle.InitialSettleCalls == 0 && !soloNoSettle.IsL1Enabled(BodyColliderPartMask.HandL) &&
                !ok3 && soloFail.InitialSettleCalls == 0);

            soloFallback.Teardown();
            soloNoSettle.Teardown();
            pool.Dispose(mgr);
            UnityEngine.Object.Destroy(cha);
            SkirtMeshCloneLease.PurgeDestroyed();
        }
    }

    // 2) Normal L1, reservation failure ('retired-queue-full') & pre-sync bone loss (frame F) vs post-L1 non-finite/takeover (frame F+1)
    private static void TestAe5RecoveryTimingAndReservation()
    {
        // 2a. Normal L1 (L2 OFF)
        {
            OuterPusherResolution normalL1 = SkirtLayer2Diagnostics.ResolveOuterPusher(
                globalEnableSurfaceDeform: false,
                groupEnableSurfaceDeform: true,
                configuredUseHandArmOuterPusher: true,
                builtForCurrentConfig: false,
                operationalDeformerCount: 0);
            Ae("ae5-normal-l1-no-fallback",
                normalL1.Availability == Layer2AvailabilityState.Disabled &&
                !normalL1.EffectiveUseHandArmOuterPusher && !normalL1.FallbackToLayer1);
        }

        // 2b. 64-slot exhaustion ('retired-queue-full', N02): Wc->D->X shares 1 slot + remaining slots filled to 64/64 -> new D fails on frame F (L1 hand ON) -> purge frees slot -> frame F+1 retries & restores L2
        List<SkinnedMeshRenderer> tempSmrs = new List<SkinnedMeshRenderer>();
        List<SkirtMeshWeightCleaner> tempCleaners = new List<SkirtMeshWeightCleaner>();
        try
        {
            // Shared lineage: O -> Wc -> D -> X shares 1 single slot
            SkinnedMeshRenderer smrShared = NewAe5Smr("lineage_shared");
            tempSmrs.Add(smrShared);
            Mesh oShared = smrShared.sharedMesh;
            SkirtMeshWeightCleaner cleanerShared = new SkirtMeshWeightCleaner();
            tempCleaners.Add(cleanerShared);
            bool cleanedShared = CleanAe(smrShared, cleanerShared);

            // Fill remaining free slots so only smrShared's already-reserved slot exists (leaving 0 free slots)
            int fillIdx = 0;
            while (SkirtMeshCloneLease.HasFreeSlot)
            {
                SkinnedMeshRenderer s = NewAe5Smr("fill_" + fillIdx);
                tempSmrs.Add(s);
                SkirtMeshCloneLease l = AttachAe(s, s.sharedMesh);
                Mesh d = PublishAe(l);
                s.sharedMesh = new Mesh { name = "ext_" + fillIdx + " [SOFT BODY]" };
                l.CheckOwnership(); // retires into its reserved slot
                l.ReleaseDeformer(d);
                fillIdx++;
            }

            // Even with 0 free slots remaining in Pool, attaching D onto smrShared's existing Wc lineage MUST succeed (shares the 1 slot!)
            SkirtMeshCloneLease leaseShared = AttachAe(smrShared, oShared);
            bool sharedOneSlot = cleanedShared && fillIdx > 0 && leaseShared != null && !SkirtMeshCloneLease.HasFreeSlot;
            if (leaseShared != null)
            {
                Mesh dShared = PublishAe(leaseShared);
                smrShared.sharedMesh = new Mesh { name = "x_shared [SOFT BODY]" };
                cleanerShared.Dispose();
                leaseShared.ReleaseDeformer(dShared);
                sharedOneSlot &= !SkirtMeshCloneLease.HasFreeSlot;
            }

            // Now all 64 slots are occupied. Build target character on frame F:
            Ae5SceneManager mgr = new Ae5SceneManager();
            Ae5Character cha = new Ae5Character("CharaFullQueue");
            SPCRSkirtConfig cfg = NewAe5Config("gQueue", true, true, true);
            Ae5CharaController ctrl = new Ae5CharaController { ChaControl = cha, Config = cfg, Manager = mgr };
            SkinnedMeshRenderer targetSmr = NewAe5Smr("target_d_only");
            tempSmrs.Add(targetSmr);
            Ae5Instance inst = new Ae5Instance("gQueue", 1, targetSmr.Binding[1]);
            inst.Renderers.Add(targetSmr);

            ctrl.RebuildNowDeferred(new[] { inst }, 100);
            OuterPusherResolution resF = inst.ResolveEffectiveOuterPusher(cfg);
            bool frameFRecovered =
                inst.RetryMeshReservation &&
                inst.Skipped.Count == 1 && inst.Skipped[0].Reason == "retired-queue-full" &&
                resF.Availability == Layer2AvailabilityState.ConfirmedZero &&
                resF.FallbackToLayer1 &&
                inst.IsL1Enabled(BodyColliderPartMask.HandL) &&
                inst.HandL1AtInitialSettle;

            // Free 1 slot by destroying the first retired filler SMR (tempSmrs[1]) and purging, then run next TickLateUpdate -> automatic retry restores L2!
            UnityEngine.Object.Destroy(tempSmrs[1]);
            SkirtMeshCloneLease.PurgeRetiredClonesIfSafe("Test");
            ctrl.TickLateUpdate(101);
            OuterPusherResolution resRetry = inst.ResolveEffectiveOuterPusher(cfg);
            bool retryRestoredL2 =
                !inst.RetryMeshReservation &&
                resRetry.Availability == Layer2AvailabilityState.Operational &&
                resRetry.EffectiveUseHandArmOuterPusher &&
                !resRetry.FallbackToLayer1 &&
                !inst.IsL1Enabled(BodyColliderPartMask.HandL) &&
                inst.CountBridgeOuterPushers() == 4;

            Ae("ae5-reservation-full-frame-F-fallback-and-slot-free-recovery",
                sharedOneSlot && frameFRecovered && retryRestoredL2);

            ctrl.OnDestroy();
        }
        finally
        {
            for (int i = 0; i < tempCleaners.Count; i++) tempCleaners[i].Dispose();
            for (int i = 0; i < tempSmrs.Count; i++) UnityEngine.Object.Destroy(tempSmrs[i]);
            SkirtMeshCloneLease.PurgeDestroyed();
        }

        // 2c. Pre-sync missing used bone -> immediate frame F L1 hand recovery (N07)
        {
            Ae5SceneManager mgr = new Ae5SceneManager();
            Ae5Character cha = new Ae5Character("CharaPreSyncBoneLoss");
            SPCRSkirtConfig cfg = NewAe5Config("gBoneF", true, true, true);
            Ae5CharaController ctrl = new Ae5CharaController { ChaControl = cha, Config = cfg, Manager = mgr };
            SkinnedMeshRenderer smr = NewAe5Smr("skirt_bone_f");
            Ae5Instance inst = new Ae5Instance("gBoneF", 1, smr.Binding[1]);
            inst.Renderers.Add(smr);
            ctrl.RebuildNowDeferred(new[] { inst }, 200);

            // Destroy used bone BEFORE frame F SyncColliders
            UnityEngine.Object.Destroy(smr.Binding[1]);
            bool aliveBeforeSync = inst.Deformers[0].HasAllUsedBonesAlive();
            bool opBeforeSync = inst.Deformers[0].IsOperational;
            ctrl.TickLateUpdate(201); // Frame F pre-L1 SyncColliders
            bool handOnFrameF = inst.IsL1Enabled(BodyColliderPartMask.HandL) && inst.IsL1Enabled(BodyColliderPartMask.HandR);
            mgr.TickLateUpdate(201);  // Frame F L2 Step suspends cleanly
            bool suspendedCleanly = inst.Deformers[0].State == SkirtMeshDeformer.DeformState.Suspended &&
                inst.Deformers[0].SuspendReason == "missing-used-bone";

            Ae("ae5-presync-missing-bone-frame-F-recovery",
                !aliveBeforeSync && !opBeforeSync && handOnFrameF && suspendedCleanly);

            ctrl.OnDestroy();
            UnityEngine.Object.Destroy(smr);
            SkirtMeshCloneLease.PurgeDestroyed();
        }

        // 2d. Post-L1 non-finite bone matrix & post-L1 external takeover -> frame F+1 L1 hand recovery (N07)
        {
            // Non-finite matrix occurring after frame F SyncColliders
            Ae5SceneManager mgr = new Ae5SceneManager();
            Ae5Character cha = new Ae5Character("CharaPostL1NonFinite");
            SPCRSkirtConfig cfg = NewAe5Config("gMatF1", true, true, true);
            Ae5CharaController ctrl = new Ae5CharaController { ChaControl = cha, Config = cfg, Manager = mgr };
            SkinnedMeshRenderer smr = NewAe5Smr("skirt_mat_f1");
            Ae5Instance inst = new Ae5Instance("gMatF1", 1, smr.Binding[1]);
            inst.Renderers.Add(smr);
            ctrl.RebuildNowDeferred(new[] { inst }, 300);

            ctrl.TickLateUpdate(301); // Frame F SyncColliders: still finite -> L1 hand OFF
            bool handFrameF = inst.IsL1Enabled(BodyColliderPartMask.HandL);
            // Post-L1 bone matrix becomes non-finite before L2 Step
            smr.Binding[1].localToWorldMatrix.Value = float.NaN;
            mgr.TickLateUpdate(301);  // Frame F L2 Step detects non-finite -> Suspended
            bool suspendedAtF = inst.Deformers[0].State == SkirtMeshDeformer.DeformState.Suspended &&
                inst.Deformers[0].SuspendReason == "non-finite-bone-matrix";
            ctrl.TickLateUpdate(302); // Frame F+1 SyncColliders -> L1 hand ON!
            bool handFrameFPlus1 = inst.IsL1Enabled(BodyColliderPartMask.HandL);

            ctrl.OnDestroy();
            UnityEngine.Object.Destroy(smr);
            SkirtMeshCloneLease.PurgeDestroyed();

            // External takeover X occurring after frame F SyncColliders
            Ae5SceneManager mgr2 = new Ae5SceneManager();
            Ae5Character cha2 = new Ae5Character("CharaPostL1Takeover");
            SPCRSkirtConfig cfg2 = NewAe5Config("gTakeF1", true, true, true);
            Ae5CharaController ctrl2 = new Ae5CharaController { ChaControl = cha2, Config = cfg2, Manager = mgr2 };
            SkinnedMeshRenderer smr2 = NewAe5Smr("skirt_take_f1");
            Ae5Instance inst2 = new Ae5Instance("gTakeF1", 1, smr2.Binding[1]);
            inst2.Renderers.Add(smr2);
            ctrl2.RebuildNowDeferred(new[] { inst2 }, 310);

            ctrl2.TickLateUpdate(311); // Frame F SyncColliders -> L1 hand OFF
            bool takeHandF = inst2.IsL1Enabled(BodyColliderPartMask.HandL);
            Mesh externalX = new Mesh { name = "ssb_clone [SOFT BODY]" };
            smr2.sharedMesh = externalX; // External plugin steals display after L1
            mgr2.TickLateUpdate(311);    // Frame F L2 Step detects ownership loss -> Suspended
            bool takeSuspendedF = inst2.Deformers[0].State == SkirtMeshDeformer.DeformState.Suspended &&
                inst2.Deformers[0].SuspendReason == "ownership-lost" && externalX.Reads == 0;
            ctrl2.TickLateUpdate(312);   // Frame F+1 SyncColliders -> L1 hand ON!
            bool takeHandFPlus1 = inst2.IsL1Enabled(BodyColliderPartMask.HandL);

            Ae("ae5-post-l1-nonfinite-and-takeover-frame-F-plus-1-recovery",
                !handFrameF && suspendedAtF && handFrameFPlus1 &&
                !takeHandF && takeSuspendedF && takeHandFPlus1);

            ctrl2.OnDestroy();
            UnityEngine.Object.Destroy(smr2);
            SkirtMeshCloneLease.PurgeDestroyed();
        }
    }

    // 3) All unusable / Mixed (L2 wins + reasons) / Mask OFF / FK pause -> Step 6 resume / global OFF + group ON / Priority handoff failure resync
    private static void TestAe5MixMaskFkGlobalAndPriorityHandoff()
    {
        // 3a. Mixed SMRs (1 operational + 1 unreadable) -> L2 priority + diagnostics, then disable/re-enable SMR 1<->0
        {
            Ae5SceneManager mgr = new Ae5SceneManager();
            Ae5Character cha = new Ae5Character("CharaMixed");
            SPCRSkirtConfig cfg = NewAe5Config("gMix", true, true, true);
            Ae5CharaController ctrl = new Ae5CharaController { ChaControl = cha, Config = cfg, Manager = mgr };
            SkinnedMeshRenderer smrGood = NewAe5Smr("smr_good", readable: true);
            SkinnedMeshRenderer smrBad = NewAe5Smr("smr_bad_unreadable", readable: false);
            Ae5Instance inst = new Ae5Instance("gMix", 2, smrGood.Binding[1]);
            inst.Renderers.Add(smrGood);
            inst.Renderers.Add(smrBad);
            ctrl.RebuildNowDeferred(new[] { inst }, 400);

            string diagMix = inst.BuildDiagnosticsText();
            bool mixL2Wins =
                !inst.IsL1Enabled(BodyColliderPartMask.HandL) &&
                inst.CountBridgeOuterPushers() == 4 &&
                diagMix.Contains("Operational=1/1") &&
                diagMix.Contains("Skipped=1") &&
                diagMix.Contains("OuterOwner=L2") &&
                diagMix.Contains("l2FallbackToL1=False") &&
                diagMix.Contains("[skipped] 'smr_bad_unreadable'");

            // Disable sole active SMR -> immediate frame F fallback to L1 + reason 'smr-disabled'
            smrGood.enabled = false;
            ctrl.TickLateUpdate(401);
            string diagDisabled = inst.BuildDiagnosticsText();
            bool disabledToL1 =
                inst.IsL1Enabled(BodyColliderPartMask.HandL) &&
                inst.CountBridgeOuterPushers() == 0 &&
                diagDisabled.Contains("OuterOwner=L1") &&
                diagDisabled.Contains("l2FallbackToL1=True") &&
                diagDisabled.Contains("reason=smr-disabled");

            // Re-enable SMR -> immediate 0->1 back to L2
            smrGood.enabled = true;
            ctrl.TickLateUpdate(402);
            bool reenabledToL2 = !inst.IsL1Enabled(BodyColliderPartMask.HandL) && inst.CountBridgeOuterPushers() == 4;

            Ae("ae5-mixed-l2-priority-diagnostics-and-smr-toggle",
                mixL2Wins && disabledToL1 && reenabledToL2);

            ctrl.OnDestroy();
            UnityEngine.Object.Destroy(smrGood);
            UnityEngine.Object.Destroy(smrBad);
            SkirtMeshCloneLease.PurgeDestroyed();
        }

        // 3b. Hand mask OFF & DisabledParts hand muted -> never force-enables L1 hand on fallback
        {
            Ae5SceneManager mgr = new Ae5SceneManager();
            Ae5Character cha = new Ae5Character("CharaMaskOff");
            SPCRSkirtConfig cfg = NewAe5Config("gMask", true, true, true);
            cfg.Groups[0].ColliderMask = BodyColliderPartMask.FullBodyPreset & ~BodyColliderPartMask.HandL;
            cfg.Colliders.DisabledParts = BodyColliderPartMask.HandR;
            Ae5CharaController ctrl = new Ae5CharaController { ChaControl = cha, Config = cfg, Manager = mgr };
            SkinnedMeshRenderer smrBad = NewAe5Smr("unreadable_mask", readable: false);
            Ae5Instance inst = new Ae5Instance("gMask", 1, smrBad.Binding[1]);
            inst.Renderers.Add(smrBad);
            ctrl.RebuildNowDeferred(new[] { inst }, 410);

            Ae("ae5-mask-off-and-disabled-parts-preserved-on-fallback",
                !inst.IsL1Enabled(BodyColliderPartMask.HandL) &&
                !inst.IsL1Enabled(BodyColliderPartMask.HandR) &&
                inst.IsL1Enabled(BodyColliderPartMask.ForearmL) &&
                inst.CountBridgeOuterPushers() == 0);

            ctrl.OnDestroy();
            UnityEngine.Object.Destroy(smrBad);
            SkirtMeshCloneLease.PurgeDestroyed();
        }

        // 3c. FK pause -> Step 4 (L1 hand ON while paused) -> Step 6 resume (immediate resync back to L2 outer!)
        //     + global OFF + group ON (Disabled, not Undetermined) + ApplyConfigInPlace order
        {
            Ae5SceneManager mgr = new Ae5SceneManager();
            Ae5Character cha = new Ae5Character("CharaFkAndGlobal");
            SPCRSkirtConfig cfg = NewAe5Config("gFk", true, true, true);
            Ae5CharaController ctrl = new Ae5CharaController { ChaControl = cha, Config = cfg, Manager = mgr };
            SkinnedMeshRenderer smr = NewAe5Smr("skirt_fk");
            Ae5Instance inst = new Ae5Instance("gFk", 2, smr.Binding[1]);
            inst.Renderers.Add(smr);
            ctrl.RebuildNowDeferred(new[] { inst }, 420);

            inst.EnterFkPause();
            inst.Step4ActivateControllerForFkResume(cfg); // Paused during Step 4 -> L1 hand ON temporarily
            bool step4HandL1 = inst.IsL1Enabled(BodyColliderPartMask.HandL);
            ctrl.Step6ResumeFk(); // Step 6 resumes L2 AND resyncs colliders before next physics!
            bool step6HandL1 = inst.IsL1Enabled(BodyColliderPartMask.HandL);
            int step6Outer = inst.CountBridgeOuterPushers();

            // Toggle global OFF while group stays ON via ApplyConfigInPlace (SyncDeformerConfig BEFORE SyncColliders)
            cfg.EnableSurfaceDeform = false;
            inst.ApplyConfigInPlace(cfg);
            OuterPusherResolution globalOffRes = inst.ResolveEffectiveOuterPusher(cfg);
            bool globalOffOk =
                !inst.BuiltForCurrentConfig &&
                globalOffRes.Availability == Layer2AvailabilityState.Disabled &&
                !globalOffRes.HasOperationalDeformer &&
                !globalOffRes.FallbackToLayer1 &&
                inst.IsL1Enabled(BodyColliderPartMask.HandL) &&
                inst.CountBridgeOuterPushers() == 0;

            // Toggle global ON back via ApplyConfigInPlace -> rebuilds deformer first, then syncs to L2 outer!
            cfg.EnableSurfaceDeform = true;
            inst.ApplyConfigInPlace(cfg);
            bool globalOnOk = !inst.IsL1Enabled(BodyColliderPartMask.HandL) && inst.CountBridgeOuterPushers() == 4;

            Ae("ae5-fk-step6-resync-and-global-off-group-on",
                step4HandL1 && !step6HandL1 && step6Outer == 4 && globalOffOk && globalOnOk);

            ctrl.OnDestroy();
            UnityEngine.Object.Destroy(smr);
            SkirtMeshCloneLease.PurgeDestroyed();
        }

        // 3d. Priority handoff failure resync: low-priority L releases SMR, high-priority H fails post-release -> BOTH L and H synced to L1 hand ON!
        {
            Ae5SceneManager mgr = new Ae5SceneManager();
            Ae5Character cha = new Ae5Character("CharaHandoff");
            SPCRSkirtConfig cfg = NewAe5Config("gLowP1", true, true, true);
            cfg.Groups.Add(new PhysicsGroupConfig
            {
                GroupId = "gHighP3",
                EnableSurfaceDeform = true,
                UseHandArmOuterPusher = true,
                ColliderMask = BodyColliderPartMask.FullBodyPreset
            });
            Ae5RecordingPool pool = new Ae5RecordingPool();
            pool.Initialize(mgr, cha, cfg);
            pool.TickGeometry(cfg, 430);

            SkinnedMeshRenderer sharedSmr = NewAe5Smr("shared_skirt");
            Ae5Instance low = new Ae5Instance("gLowP1", 1, sharedSmr.Binding[1]);
            low.Renderers.Add(sharedSmr);
            low.Build(cha, cfg, pool, mgr, deferMeshLayer: false);
            bool lowInitiallyL2 = !low.IsL1Enabled(BodyColliderPartMask.HandL);

            Ae5Instance highFail = new Ae5Instance("gHighP3", 3, sharedSmr.Binding[1])
            {
                ForcePostReleaseRegisterFail = true
            };
            highFail.Renderers.Add(sharedSmr);
            highFail.Build(cha, cfg, pool, mgr, deferMeshLayer: false);

            bool bothResyncedToL1OnFail =
                low.Registrations.Count == 0 && highFail.Registrations.Count == 0 &&
                low.IsL1Enabled(BodyColliderPartMask.HandL) &&
                highFail.IsL1Enabled(BodyColliderPartMask.HandL);

            // Now allow high-priority H to succeed -> H takes L2 outer, L stays on L1 hand
            highFail.ForcePostReleaseRegisterFail = false;
            highFail.RebuildDeformers();
            bool handoffSucceeded =
                low.IsL1Enabled(BodyColliderPartMask.HandL) &&
                !highFail.IsL1Enabled(BodyColliderPartMask.HandL) &&
                highFail.CountBridgeOuterPushers() == 4;

            Ae("ae5-priority-handoff-failure-and-success-both-resync",
                lowInitiallyL2 && bothResyncedToL1OnFail && handoffSucceeded);

            low.Teardown();
            highFail.Teardown();
            pool.Dispose(mgr);
            UnityEngine.Object.Destroy(cha);
            UnityEngine.Object.Destroy(sharedSmr);
            SkirtMeshCloneLease.PurgeDestroyed();
        }
    }

    // 4 & 5) 1<->2 charas, 0-L2-registration active pool vs SPCR OFF leftover pool (DB fallback + rescan),
    //        FK 1 supplier + 2 consumers TickGeometry 1x dedup, RefitInPlace new version, hidden 0 requests,
    //        Dispose/reinit/OnDestroy, null owner safety
    private static void TestAe5OtherCharacterSupplyModesAndFkDedup()
    {
        Ae5SceneManager mgr = new Ae5SceneManager();

        // Character A (supplier/consumer) + vanilla DBCs on A's limbs
        Ae5Character chaA = new Ae5Character("CharaA");
        SPCRSkirtConfig cfgA = NewAe5Config("gA", true, true, true);
        Ae5CharaController ctrlA = new Ae5CharaController { ChaControl = chaA, Config = cfgA, Manager = mgr };
        SkinnedMeshRenderer smrA = NewAe5Smr("skirtA");
        Ae5Instance instA = new Ae5Instance("gA", 2, smrA.Binding[1]);
        instA.Renderers.Add(smrA);
        Ae5VanillaDbc dbcAThigh = new Ae5VanillaDbc
        {
            Owner = chaA,
            Part = BodyColliderPartMask.ThighL,
            Radius = 0.091f,
            Center = new Vector3(1.5f, 0f, 0f)
        };
        Ae5VanillaDbc dbcAHand = new Ae5VanillaDbc
        {
            Owner = chaA,
            Part = BodyColliderPartMask.HandL,
            Radius = 0.037f,
            Center = new Vector3(1.6f, 0f, 0f)
        };
        mgr.SceneDbcs.Add(dbcAThigh);
        mgr.SceneDbcs.Add(dbcAHand);

        // Null-owner DBC must never be mistaken for an other-character limb collider
        mgr.SceneDbcs.Add(new Ae5VanillaDbc
        {
            Owner = null,
            Part = BodyColliderPartMask.HandR,
            Radius = 0.044f
        });

        // 1-person scene: A alone -> SharedLimbColliders must remain UNBUILT!
        ctrlA.RebuildNowDeferred(new[] { instA }, 500);
        ctrlA.TickLateUpdate(501);
        mgr.TickLateUpdate(501);
        bool singleCharaUnbuilt =
            !ctrlA.ColliderPool.IsSharedLimbBuilt &&
            ctrlA.ColliderPool.SharedLimbBuildCalls == 0 &&
            !Ae5SceneManager.IsCharacterVisible(null);

        // 1 -> 2 transition: Add Character B with active L2
        Ae5Character chaB = new Ae5Character("CharaB");
        SPCRSkirtConfig cfgB = NewAe5Config("gB", true, true, true);
        Ae5CharaController ctrlB = new Ae5CharaController { ChaControl = chaB, Config = cfgB, Manager = mgr };
        SkinnedMeshRenderer smrB = NewAe5Smr("skirtB");
        Ae5Instance instB = new Ae5Instance("gB", 2, smrB.Binding[1]);
        instB.Renderers.Add(smrB);
        ctrlB.RebuildNowDeferred(new[] { instB }, 502);

        ctrlA.TickLateUpdate(503);
        ctrlB.TickLateUpdate(503);
        mgr.TickLateUpdate(503);
        Ae5Registration regB = instB.Registrations[0];
        // Own B has 22 non-floor colliders (4 outer + 18 normal); A supplies 8 shared limbs (4 outer + 4 normal); 0 DB duplicates!
        bool twoCharaSharedPool =
            ctrlA.ColliderPool.IsSharedLimbBuilt &&
            ctrlA.ColliderPool.SharedLimbColliderCount == 8 &&
            ctrlA.ColliderPool.SharedLimbOuterPusherCount == 4 &&
            regB.SceneOuterPusherCount == 8 &&
            regB.SceneColliderCount == 22 + 8;

        // Turn A's L2 OFF (0 L2 registrations on A, while A's SPCR L1 & pool remain active!) -> A MUST stay SharedPool (no DB fallback!)
        cfgA.EnableSurfaceDeform = false;
        instA.ApplyConfigInPlace(cfgA);
        mgr.SyncCharacterSupplier(ctrlA);
        ctrlA.TickLateUpdate(504);
        ctrlB.TickLateUpdate(504);
        mgr.TickLateUpdate(504);
        bool zeroL2RegKeepsSharedPool =
            instA.Registrations.Count == 0 &&
            mgr.Suppliers[0].CurrentMode == OtherCharacterSupplyMode.SharedPool &&
            regB.SceneColliderCount == 22 + 8 &&
            regB.SceneOuterPusherCount == 8;

        // Turn A's SPCR OFF via ReleaseAllSafe(disposeColliderPool: false) -> pool object still alive,
        // MUST switch SharedPool -> VanillaDynamicBone, trigger immediate DB rescan, and supply A's 2 vanilla DBCs!
        mgr.StudioScanCountdown = 99;
        int scansBeforeOff = mgr.DbScanCalls;
        cfgA.Enabled = false;
        ctrlA.ReleaseAllSafe(disposeColliderPool: false);
        bool poolLeftoverAlive = ctrlA.ColliderPool != null && ctrlA.ColliderPool.IsInitialized;
        ctrlB.TickLateUpdate(505);
        mgr.TickLateUpdate(505);
        bool offLeftoverPoolFellBackToDb =
            poolLeftoverAlive &&
            mgr.Suppliers[0].CurrentMode == OtherCharacterSupplyMode.VanillaDynamicBone &&
            mgr.DbScanCalls == scansBeforeOff + 1 &&
            !ctrlA.ColliderPool.IsSharedLimbBuilt &&
            regB.SceneOuterPusherCount == 4 + 1 && // B's 4 outer + A's 1 HandL DBC
            regB.SceneColliderCount == 22 + 2;     // B's 22 + A's 2 DBCs (HandL + ThighL)

        // Re-enable A (L1 active, L2 still OFF) + put A into Studio Skirt FK, and add 2nd consumer Character C!
        cfgA.Enabled = true;
        ctrlA.RebuildNowDeferred(new[] { instA }, 506);
        ctrlA.IsStudioSkirtFkActive = true;

        Ae5Character chaC = new Ae5Character("CharaC");
        SPCRSkirtConfig cfgC = NewAe5Config("gC", true, true, true);
        Ae5CharaController ctrlC = new Ae5CharaController { ChaControl = chaC, Config = cfgC, Manager = mgr };
        SkinnedMeshRenderer smrC = NewAe5Smr("skirtC");
        Ae5Instance instC = new Ae5Instance("gC", 2, smrC.Binding[1]);
        instC.Renderers.Add(smrC);
        ctrlC.RebuildNowDeferred(new[] { instC }, 506);

        // Frame 507: A is in FK (ctrlA.TickLateUpdate does NOT tick pool), while B and C both consume A!
        // A.ColliderPool.TickGeometry must run EXACTLY ONCE (not twice!) and build SharedLimbColliders ONCE!
        int aTicksBefore507 = ctrlA.ColliderPool.TickGeometryCalls;
        int aBuildsBefore507 = ctrlA.ColliderPool.SharedLimbBuildCalls;
        ctrlA.ColliderPool.PoseOffset = new Vector3(0.25f, 0f, 0f);
        ctrlA.TickLateUpdate(507);
        ctrlB.TickLateUpdate(507);
        ctrlC.TickLateUpdate(507);
        mgr.TickLateUpdate(507);
        int fkTickDelta = ctrlA.ColliderPool.TickGeometryCalls - aTicksBefore507;
        int fkBuildDelta = ctrlA.ColliderPool.SharedLimbBuildCalls - aBuildsBefore507;

        // RefitInPlace on the SAME frame 507 bumps FitGeneration -> re-ticking manager on frame 507 updates once for new FitGeneration!
        int fitBefore = ctrlA.ColliderPool.FitGeneration;
        ctrlA.ColliderPool.RefitInPlace(1.5f);
        int fitAfter = ctrlA.ColliderPool.FitGeneration;
        mgr.TickLateUpdate(507);
        int refitTickDelta = ctrlA.ColliderPool.TickGeometryCalls - (aTicksBefore507 + fkTickDelta);

        // Hide FK supplier A -> 0 TickGeometry requests & 0 supply!
        chaA.visibleAll = false;
        int ticksBeforeHiddenSupplier = ctrlA.ColliderPool.TickGeometryCalls;
        ctrlB.TickLateUpdate(508);
        ctrlC.TickLateUpdate(508);
        mgr.TickLateUpdate(508);
        bool hiddenSupplierZeroTicks =
            ctrlA.ColliderPool.TickGeometryCalls == ticksBeforeHiddenSupplier &&
            mgr.Suppliers[0].CurrentMode == OtherCharacterSupplyMode.None;

        // Show FK supplier A, but hide consumers B and C -> 0 external operational consumers -> 0 TickGeometry requests!
        chaA.visibleAll = true;
        chaB.visibleAll = false;
        chaC.visibleAll = false;
        int ticksBeforeHiddenConsumers = ctrlA.ColliderPool.TickGeometryCalls;
        mgr.TickLateUpdate(509);
        bool hiddenConsumersZeroTicks = ctrlA.ColliderPool.TickGeometryCalls == ticksBeforeHiddenConsumers;

        // Pool Dispose & re-Initialize monotonic InitGeneration + null-owner registration non-misrecognition
        chaB.visibleAll = true;
        int initGen1 = ctrlA.ColliderPool.InitGeneration;
        ctrlA.ColliderPool.Dispose(mgr);
        ctrlA.ColliderPool.Initialize(mgr, chaA, cfgA);
        int initGen2 = ctrlA.ColliderPool.InitGeneration;

        Ae5Registration nullOwnerReg = new Ae5Registration
        {
            Owner = null,
            Deformer = null,
            Config = cfgB,
            Character = null,
            IsActiveRegistration = true
        };
        mgr.Registrations.Add(nullOwnerReg);
        ctrlB.TickLateUpdate(510);
        mgr.TickLateUpdate(510);
        bool nullOwnerIsolated = nullOwnerReg.SceneColliderCount == 0 && nullOwnerReg.SceneOuterPusherCount == 0;
        mgr.Registrations.Remove(nullOwnerReg);

        // 2 -> 1 transition (1B-#4): once external consumers B and C are destroyed, A stops building SharedLimbColliders.
        ctrlB.OnDestroy();
        ctrlC.OnDestroy();
        cfgA.EnableSurfaceDeform = true;
        ctrlA.IsStudioSkirtFkActive = false;
        instA.ApplyConfigInPlace(cfgA);
        int buildsAfterTwoToOne = ctrlA.ColliderPool.SharedLimbBuildCalls;
        ctrlA.TickLateUpdate(511);
        mgr.TickLateUpdate(511);
        ctrlA.TickLateUpdate(512);
        mgr.TickLateUpdate(512);
        bool twoToOneStoppedSharedLimb =
            ctrlA.ColliderPool.SharedLimbBuildCalls == buildsAfterTwoToOne &&
            !ctrlA.ColliderPool.IsSharedLimbBuilt;

        AeReplica("ae5-other-chara-3way-supply-and-fk-dedup",
            singleCharaUnbuilt &&
            twoCharaSharedPool &&
            zeroL2RegKeepsSharedPool &&
            offLeftoverPoolFellBackToDb &&
            fkTickDelta == 1 && fkBuildDelta == 1 &&
            fitAfter == fitBefore + 1 && refitTickDelta == 1 &&
            hiddenSupplierZeroTicks && hiddenConsumersZeroTicks &&
            initGen2 == initGen1 + 1 && nullOwnerIsolated &&
            twoToOneStoppedSharedLimb);

        ctrlA.OnDestroy();
        UnityEngine.Object.Destroy(smrA);
        UnityEngine.Object.Destroy(smrB);
        UnityEngine.Object.Destroy(smrC);
        SkirtMeshCloneLease.PurgeDestroyed();
    }

    // 6) Self-collision 0, DB duplicate 0, collisionScale=1.0f fixed, group order/asymmetric mask invariance,
    //    deterministic cross-character enumeration order, and steady-state 0 B GC
    private static void TestAe5InvarianceOrderAndSteadyZeroGc()
    {
        Ae5SceneManager mgr = new Ae5SceneManager();

        // Supplier A with asymmetric groups, custom CollisionScale=1.8f/0.4f, group L2 OFF, GlobalRadiusScale=1.25f, DisabledParts=HandR
        Ae5Character chaA = new Ae5Character("OrderA");
        SPCRSkirtConfig cfgA = NewAe5Config("gA0", globalL2: false, groupL2: false, outer: false);
        cfgA.Colliders.GlobalRadiusScale = 1.25f;
        cfgA.Colliders.DisabledParts = BodyColliderPartMask.HandR;
        cfgA.Groups[0].ColliderMask = BodyColliderPartMask.Pelvis; // mutes limbs on group 0
        cfgA.Groups.Add(new PhysicsGroupConfig
        {
            GroupId = "gA1",
            EnableSurfaceDeform = false,
            UseHandArmOuterPusher = false,
            ColliderMask = BodyColliderPartMask.Chest // mutes limbs on group 1 too
        });
        Ae5CharaController ctrlA = new Ae5CharaController { ChaControl = chaA, Config = cfgA, Manager = mgr };
        ctrlA.ColliderPool = new Ae5RecordingPool();
        ctrlA.ColliderPool.Initialize(mgr, chaA, cfgA);
        ctrlA.ColliderPool.PoseOffset = new Vector3(10f, 0f, 0f);
        SkinnedMeshRenderer smrA = NewAe5Smr("order_smrA");
        Ae5Instance instA0 = new Ae5Instance("gA0", 1, smrA.Binding[1]) { CollisionScale = 1.85f };
        Ae5Instance instA1 = new Ae5Instance("gA1", 3, smrA.Binding[1]) { CollisionScale = 0.45f };
        ctrlA.RebuildNowDeferred(new[] { instA0, instA1 }, 600);

        // Consumer B
        Ae5Character chaB = new Ae5Character("OrderB");
        SPCRSkirtConfig cfgB = NewAe5Config("gB0", true, true, true);
        Ae5CharaController ctrlB = new Ae5CharaController { ChaControl = chaB, Config = cfgB, Manager = mgr };
        ctrlB.ColliderPool = new Ae5RecordingPool();
        ctrlB.ColliderPool.Initialize(mgr, chaB, cfgB);
        ctrlB.ColliderPool.PoseOffset = new Vector3(20f, 0f, 0f);
        SkinnedMeshRenderer smrB = NewAe5Smr("order_smrB");
        Ae5Instance instB = new Ae5Instance("gB0", 2, smrB.Binding[1]);
        instB.Renderers.Add(smrB);
        ctrlB.RebuildNowDeferred(new[] { instB }, 600);

        // Supplier/Consumer C
        Ae5Character chaC = new Ae5Character("OrderC");
        SPCRSkirtConfig cfgC = NewAe5Config("gC0", true, true, true);
        Ae5CharaController ctrlC = new Ae5CharaController { ChaControl = chaC, Config = cfgC, Manager = mgr };
        ctrlC.ColliderPool = new Ae5RecordingPool();
        ctrlC.ColliderPool.Initialize(mgr, chaC, cfgC);
        ctrlC.ColliderPool.PoseOffset = new Vector3(30f, 0f, 0f);
        SkinnedMeshRenderer smrC = NewAe5Smr("order_smrC");
        Ae5Instance instC = new Ae5Instance("gC0", 2, smrC.Binding[1]);
        instC.Renderers.Add(smrC);
        ctrlC.RebuildNowDeferred(new[] { instC }, 600);

        // Add vanilla DBCs for A, B, C to prove self-collision == 0 and DB duplicate == 0
        mgr.SceneDbcs.Add(new Ae5VanillaDbc { Owner = chaA, Part = BodyColliderPartMask.ThighL, Center = new Vector3(111f, 0f, 0f) });
        mgr.SceneDbcs.Add(new Ae5VanillaDbc { Owner = chaB, Part = BodyColliderPartMask.ThighL, Center = new Vector3(222f, 0f, 0f) });
        mgr.SceneDbcs.Add(new Ae5VanillaDbc { Owner = chaC, Part = BodyColliderPartMask.ThighL, Center = new Vector3(333f, 0f, 0f) });

        ctrlA.TickLateUpdate(601);
        ctrlB.TickLateUpdate(601);
        ctrlC.TickLateUpdate(601);
        mgr.TickLateUpdate(601);

        // Capture A's SharedLimbColliders (7 active limbs: 3 outer [HandR disabled] + 4 normal, scale = 1.0f * GlobalRadiusScale 1.25f)
        SurfaceColliderInfo[] snapA1 = new SurfaceColliderInfo[ctrlA.ColliderPool.SharedLimbColliderCount];
        Array.Copy(ctrlA.ColliderPool.SharedLimbColliders, snapA1, snapA1.Length);

        // Reverse A's group order and mutate group masks & CollisionScales -> SharedLimbColliders must be bit-identical!
        cfgA.Groups.Reverse();
        instA0.CollisionScale = 0.25f;
        instA1.CollisionScale = 2.50f;
        ctrlA.RebuildNowDeferred(new[] { instA1, instA0 }, 602);
        // Also unregister & re-register C then A deformers to test deterministic A -> C order for B
        instC.RebuildDeformers();
        ctrlA.TickLateUpdate(603);
        ctrlB.TickLateUpdate(603);
        ctrlC.TickLateUpdate(603);
        mgr.TickLateUpdate(603);

        bool scaleAndMaskInvariant = snapA1.Length == 7 &&
            ctrlA.ColliderPool.SharedLimbOuterPusherCount == 3 &&
            ctrlA.ColliderPool.SharedLimbColliderCount == 7;
        for (int i = 0; i < snapA1.Length && scaleAndMaskInvariant; i++)
        {
            SurfaceColliderInfo c1 = snapA1[i];
            SurfaceColliderInfo c2 = ctrlA.ColliderPool.SharedLimbColliders[i];
            scaleAndMaskInvariant &=
                c1.RadiusHead == c2.RadiusHead &&
                c1.Head.x == c2.Head.x &&
                c1.IsOuterPusher == (i < 3);
        }
        // Check exact scale = 1.0f * 1.25f (NOT 1.85f or 0.25f) on first outer limb (ForearmL, index 14 in ordered parts)
        int forearmIdx = -1;
        for (int i = 0; i < ctrlA.ColliderPool.Entries.Length; i++)
        {
            if (ctrlA.ColliderPool.Entries[i].Part == BodyColliderPartMask.ForearmL) { forearmIdx = i; break; }
        }
        float expectedForearmR = (0.04f + forearmIdx * 0.001f) * 1.25f;
        scaleAndMaskInvariant &= Math.Abs(snapA1[0].RadiusHead - expectedForearmR) <= 1e-6f;

        // Check B's SceneColliders: [B own outer (4), A outer (3, x~10), C outer (4, x~30) | B own normal (18), A normal (4, x~10), C normal (4, x~30)]
        // Self-collision from B's shared limbs or any vanilla DBC (x=111,222,333) == 0!
        Ae5Registration regB = instB.Registrations[0];
        bool noDbDupOrSelf = regB.SceneOuterPusherCount == 4 + 3 + 4 && regB.SceneColliderCount == 22 + 7 + 8;
        for (int i = 0; i < regB.SceneColliderCount; i++)
        {
            float hx = regB.SceneColliders[i].Head.x;
            if (hx > 100f) noDbDupOrSelf = false;
            if (i < regB.SceneOuterPusherCount && !regB.SceneColliders[i].IsOuterPusher) noDbDupOrSelf = false;
            if (i >= regB.SceneOuterPusherCount && regB.SceneColliders[i].IsOuterPusher) noDbDupOrSelf = false;
        }
        // Deterministic A (x~10) before C (x~30) in both outer and normal sections
        bool deterministicOrder = noDbDupOrSelf &&
            regB.SceneColliders[4].Head.x < 15f &&
            regB.SceneColliders[7].Head.x > 25f &&
            regB.SceneColliders[11 + 18].Head.x < 15f &&
            regB.SceneColliders[11 + 18 + 4].Head.x > 25f;

        Ae("ae5-scale1-invariance-and-deterministic-order",
            scaleAndMaskInvariant && deterministicOrder);

        // Steady-state zero GC probe (256 frames across 3 characters: IsOperational + SyncColliders + Supplier 3-way + SharedLimb + SceneColliderCache + Step)
        instA0.RecordTrace = false;
        instA1.RecordTrace = false;
        instB.RecordTrace = false;
        instC.RecordTrace = false;
        ctrlA.TickLateUpdate(604);
        ctrlB.TickLateUpdate(604);
        ctrlC.TickLateUpdate(604);
        mgr.TickLateUpdate(604);

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int f = 605; f < 605 + 256; f++)
        {
            ctrlA.TickLateUpdate(f);
            ctrlB.TickLateUpdate(f);
            ctrlC.TickLateUpdate(f);
            mgr.TickLateUpdate(f);
        }
        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        AeReplica("ae5-steady-256f-zero-gc", allocDelta == 0);

        ctrlA.OnDestroy();
        ctrlB.OnDestroy();
        ctrlC.OnDestroy();
        UnityEngine.Object.Destroy(smrA);
        UnityEngine.Object.Destroy(smrB);
        UnityEngine.Object.Destroy(smrC);
        SkirtMeshCloneLease.PurgeDestroyed();
    }

    // -------------------------------------------------------------------------
    // Wave 2B-B1 (Task 2B-2a, P-3a): skip surface collider build/copy without a consumer.
    // The decision helpers and header are product code. The bridge / pool sequence is the
    // recording adapter above: ColliderBridge and CharacterColliderPool are not linked.
    // -------------------------------------------------------------------------
    private static void TestLayer2SkipUnusedSurfaceBuildAe5Part3()
    {
        try
        {
            TestAe5P3aConsumerDecisionMatrix();
            TestAe5P3aRealDeformerStates();
            TestAe5P3aEquivalence(false);
            TestAe5P3aEquivalence(true);
            TestAe5P3aSessionSplitAndHeader();
            TestAe5P3aSteadyZeroGc();
        }
        finally
        {
            SkirtLayer2Diagnostics.Recorder.Disable();
        }
    }

    private static bool Ae5P3aDecision(
        bool globalL2, bool groupL2, bool built, int operational,
        Layer2AvailabilityState expectedState, bool expectedConsumer)
    {
        bool ok = true;
        for (int outer = 0; outer < 2; outer++) // consumption does not depend on the hand outer setting
        {
            OuterPusherResolution res = SkirtLayer2Diagnostics.ResolveOuterPusher(
                globalL2, groupL2, outer == 1, built, operational);
            bool consumer = SkirtLayer2Diagnostics.HasSurfaceColliderConsumer(res);
            ok &= res.Availability == expectedState && consumer == expectedConsumer &&
                SkirtLayer2Diagnostics.ShouldBuildSurfaceColliders(true, consumer) == expectedConsumer &&
                SkirtLayer2Diagnostics.ShouldBuildSurfaceColliders(false, consumer);
        }
        return ok;
    }

    private static void TestAe5P3aConsumerDecisionMatrix()
    {
        Ae("ae5-p3a-consumer-decision-matrix",
            Ae5P3aDecision(false, true, true, 1, Layer2AvailabilityState.Disabled, false) &&
            Ae5P3aDecision(true, false, true, 1, Layer2AvailabilityState.Disabled, false) &&
            Ae5P3aDecision(false, false, false, 0, Layer2AvailabilityState.Disabled, false) &&
            Ae5P3aDecision(true, true, false, 1, Layer2AvailabilityState.Undetermined, false) &&
            Ae5P3aDecision(true, true, true, 0, Layer2AvailabilityState.ConfirmedZero, false) &&
            Ae5P3aDecision(true, true, true, 1, Layer2AvailabilityState.Operational, true) &&
            Ae5P3aDecision(true, true, true, 3, Layer2AvailabilityState.Operational, true));
    }

    // Syncs once with the toggle ON and once OFF, starting each from a non-empty published set.
    private static bool Ae5P3aSyncBoth(Ae5Instance inst, SPCRSkirtConfig cfg, bool expectedConsumer)
    {
        bool ok = SkirtLayer2Diagnostics.HasSurfaceColliderConsumer(
            inst.ResolveEffectiveOuterPusher(cfg)) == expectedConsumer;

        inst.SkipUnusedSurfaceBuild = false;
        int copies = inst.SurfaceCopyCalls, builds = inst.Pool.SurfaceBuildCalls;
        inst.SyncColliders(cfg);
        ok &= inst.BridgeSurfaceCount > 0 &&
            inst.SurfaceCopyCalls == copies + 1 && inst.Pool.SurfaceBuildCalls == builds + 1;

        inst.SkipUnusedSurfaceBuild = true;
        copies = inst.SurfaceCopyCalls;
        builds = inst.Pool.SurfaceBuildCalls;
        inst.SyncColliders(cfg);
        int step = expectedConsumer ? 1 : 0;
        ok &= (inst.BridgeSurfaceCount > 0) == expectedConsumer &&
            inst.SurfaceCopyCalls == copies + step && inst.Pool.SurfaceBuildCalls == builds + step;
        return ok;
    }

    private static int Ae5P3aFillLeaseSlots(List<SkinnedMeshRenderer> fillers)
    {
        int n = 0;
        while (SkirtMeshCloneLease.HasFreeSlot && n < 128)
        {
            SkinnedMeshRenderer s = NewAe5Smr("p3a_fill_" + n);
            fillers.Add(s);
            SkirtMeshCloneLease lease = AttachAe(s, s.sharedMesh);
            Mesh published = PublishAe(lease);
            s.sharedMesh = new Mesh { name = "p3a_ext_" + n + " [SOFT BODY]" };
            lease.CheckOwnership(); // retires into its reserved slot
            lease.ReleaseDeformer(published);
            n++;
        }
        return n;
    }

    private static void Ae5P3aDestroyAll(List<SkinnedMeshRenderer> smrs)
    {
        for (int i = 0; i < smrs.Count; i++) UnityEngine.Object.Destroy(smrs[i]);
        SkirtMeshCloneLease.PurgeRetiredClonesIfSafe("Test");
        SkirtMeshCloneLease.PurgeDestroyed();
    }

    // Disabled / Undetermined / Operational and every ConfirmedZero cause, driven by real deformers.
    private static void TestAe5P3aRealDeformerStates()
    {
        var smrs = new List<SkinnedMeshRenderer>();
        var fillers = new List<SkinnedMeshRenderer>();
        var controllers = new List<Ae5CharaController>();
        bool ok = true;
        try
        {
            var mgr = new Ae5SceneManager();
            var cha = new Ae5Character("P3aStates");
            SPCRSkirtConfig cfg = NewAe5Config("gStates", true, true, true);
            var ctrl = new Ae5CharaController { ChaControl = cha, Config = cfg, Manager = mgr };
            controllers.Add(ctrl);
            SkinnedMeshRenderer smr = NewAe5Smr("p3a_states");
            smrs.Add(smr);
            var inst = new Ae5Instance("gStates", 2, smr.Binding[1]);
            inst.Renderers.Add(smr);
            ctrl.RebuildNowDeferred(new[] { inst }, 700);

            ok &= Ae5P3aSyncBoth(inst, cfg, true);
            inst.Deformers[0].SetPaused(true);
            ok &= Ae5P3aSyncBoth(inst, cfg, false);
            inst.Deformers[0].SetPaused(false);
            ok &= Ae5P3aSyncBoth(inst, cfg, true);
            smr.enabled = false;
            ok &= Ae5P3aSyncBoth(inst, cfg, false);
            smr.enabled = true;
            cha.visibleAll = false;
            ok &= Ae5P3aSyncBoth(inst, cfg, false);
            cha.visibleAll = true;
            ok &= Ae5P3aSyncBoth(inst, cfg, true);
            cfg.EnableSurfaceDeform = false; // global L2 OFF
            ok &= Ae5P3aSyncBoth(inst, cfg, false);
            cfg.EnableSurfaceDeform = true;
            cfg.Groups[0].EnableSurfaceDeform = false; // group L2 OFF
            ok &= Ae5P3aSyncBoth(inst, cfg, false);
            cfg.Groups[0].EnableSurfaceDeform = true;

            // Initial Build in progress: controller built, deformers not yet (Undetermined).
            var unbuiltCha = new Ae5Character("P3aUnbuilt");
            var unbuiltCtrl = new Ae5CharaController { ChaControl = unbuiltCha, Config = cfg, Manager = mgr };
            controllers.Add(unbuiltCtrl);
            unbuiltCtrl.ColliderPool = new Ae5RecordingPool();
            unbuiltCtrl.ColliderPool.Initialize(mgr, unbuiltCha, cfg);
            unbuiltCtrl.ColliderPool.TickGeometry(cfg, 700);
            var unbuilt = new Ae5Instance("gStates", 2, smr.Binding[1]);
            unbuiltCtrl.Instances.Add(unbuilt);
            unbuilt.Build(unbuiltCha, cfg, unbuiltCtrl.ColliderPool, mgr, true, true);
            ok &= unbuilt.ResolveEffectiveOuterPusher(cfg).Availability == Layer2AvailabilityState.Undetermined &&
                Ae5P3aSyncBoth(unbuilt, cfg, false);

            // Every SMR skipped by pre-validation.
            var badCha = new Ae5Character("P3aUnreadable");
            var badCtrl = new Ae5CharaController { ChaControl = badCha, Config = cfg, Manager = mgr };
            controllers.Add(badCtrl);
            SkinnedMeshRenderer badSmr = NewAe5Smr("p3a_unreadable", readable: false);
            smrs.Add(badSmr);
            var bad = new Ae5Instance("gStates", 2, badSmr.Binding[1]);
            bad.Renderers.Add(badSmr);
            badCtrl.RebuildNowDeferred(new[] { bad }, 700);
            ok &= bad.Skipped.Count == 1 &&
                bad.ResolveEffectiveOuterPusher(cfg).Availability == Layer2AvailabilityState.ConfirmedZero &&
                Ae5P3aSyncBoth(bad, cfg, false);

            // All 64 publication slots taken: reservation fails.
            int filled = Ae5P3aFillLeaseSlots(fillers);
            var fullCha = new Ae5Character("P3aQueueFull");
            var fullCtrl = new Ae5CharaController { ChaControl = fullCha, Config = cfg, Manager = mgr };
            controllers.Add(fullCtrl);
            SkinnedMeshRenderer fullSmr = NewAe5Smr("p3a_queue_full");
            smrs.Add(fullSmr);
            var full = new Ae5Instance("gStates", 2, fullSmr.Binding[1]);
            full.Renderers.Add(fullSmr);
            fullCtrl.RebuildNowDeferred(new[] { full }, 700);
            ok &= filled > 0 && full.RetryMeshReservation &&
                full.Skipped.Count == 1 && full.Skipped[0].Reason == "retired-queue-full" &&
                Ae5P3aSyncBoth(full, cfg, false);
        }
        finally
        {
            for (int i = 0; i < controllers.Count; i++) controllers[i].OnDestroy();
            Ae5P3aDestroyAll(fillers);
            Ae5P3aDestroyAll(smrs);
        }

        Ae("ae5-p3a-real-states-skip-and-baseline", ok);
    }

    // Character A: steady / 0->1 / 1->0 consumers plus L2-OFF, unbuilt and reservation-failed groups.
    // Character B: no consumer of its own (global L2 OFF) but supplies its limbs to A.
    private sealed class Ae5P3aWorld
    {
        public readonly Ae5SceneManager Manager = new Ae5SceneManager();
        public SPCRSkirtConfig CfgA;
        public SPCRSkirtConfig CfgB;
        public Ae5CharaController CtrlA;
        public Ae5CharaController CtrlB;
        public Ae5Instance Steady, Up, Down, Off, Unbuilt, QueueFull, Supplier;
        public Ae5Instance[] All;
        public Ae5Instance[] ExtraKeys = new Ae5Instance[0]; // P-3b: consumers with pairwise different keys
        public SkinnedMeshRenderer SmrUp, SmrDown;
        private readonly List<SkinnedMeshRenderer> _smrs = new List<SkinnedMeshRenderer>();
        private readonly List<SkinnedMeshRenderer> _fillers = new List<SkinnedMeshRenderer>();

        private Ae5Instance NewInstance(string groupId, int priority, out SkinnedMeshRenderer smr)
        {
            smr = NewAe5Smr("p3a_" + groupId);
            _smrs.Add(smr);
            var inst = new Ae5Instance(groupId, priority, smr.Binding[1]) { RecordTrace = false };
            inst.Renderers.Add(smr);
            return inst;
        }

        public void SetToggles(bool skip, bool share)
        {
            for (int i = 0; i < All.Length; i++)
            {
                All[i].SkipUnusedSurfaceBuild = skip;
                All[i].ShareSurfaceCache = share;
            }
        }

        public void Build(bool skip, bool share = false, bool extraKeys = false)
        {
            CfgA = NewAe5Config("gSteady", true, true, true);
            string[] extra = { "gUp", "gDown", "gOff", "gUnbuilt", "gQueue" };
            for (int i = 0; i < extra.Length; i++)
            {
                CfgA.Groups.Add(new PhysicsGroupConfig
                {
                    GroupId = extra[i],
                    EnableSurfaceDeform = extra[i] != "gOff",
                    UseHandArmOuterPusher = true,
                    ColliderMask = BodyColliderPartMask.FullBodyPreset
                });
            }
            CtrlA = new Ae5CharaController
            {
                ChaControl = new Ae5Character("P3aConsumer"), Config = CfgA, Manager = Manager
            };

            SkinnedMeshRenderer smr;
            Steady = NewInstance("gSteady", 2, out smr);
            Up = NewInstance("gUp", 2, out SmrUp);
            Down = NewInstance("gDown", 2, out SmrDown);
            Off = NewInstance("gOff", 1, out smr);
            var initial = new List<Ae5Instance> { Steady, Up, Down, Off };
            if (extraKeys)
            {
                float[] scales = { Ae5NextUp(1f), 0.9f, 0.8f, 0.7f };
                ExtraKeys = new Ae5Instance[scales.Length];
                for (int i = 0; i < scales.Length; i++)
                {
                    string id = "gKey" + i;
                    CfgA.Groups.Add(new PhysicsGroupConfig
                    {
                        GroupId = id, EnableSurfaceDeform = true, UseHandArmOuterPusher = true,
                        ColliderMask = BodyColliderPartMask.FullBodyPreset
                    });
                    ExtraKeys[i] = NewInstance(id, 2, out smr);
                    ExtraKeys[i].CollisionScale = scales[i];
                }
                initial.AddRange(ExtraKeys);
            }
            CtrlA.RebuildNowDeferred(initial.ToArray(), 800);

            Unbuilt = NewInstance("gUnbuilt", 1, out smr);
            CtrlA.Instances.Add(Unbuilt);
            Unbuilt.Build(CtrlA.ChaControl, CfgA, CtrlA.ColliderPool, Manager, true, true);

            Ae5P3aFillLeaseSlots(_fillers);
            QueueFull = NewInstance("gQueue", 1, out smr);
            CtrlA.Instances.Add(QueueFull);
            QueueFull.Build(CtrlA.ChaControl, CfgA, CtrlA.ColliderPool, Manager, true, true);
            QueueFull.RebuildDeformersCore();

            CfgB = NewAe5Config("gSupplier", false, true, true);
            CtrlB = new Ae5CharaController
            {
                ChaControl = new Ae5Character("P3aSupplier"), Config = CfgB, Manager = Manager
            };
            Supplier = NewInstance("gSupplier", 2, out smr);
            CtrlB.RebuildNowDeferred(new[] { Supplier }, 800);
            CtrlB.ColliderPool.PoseOffset = new Vector3(40f, 0f, 0f);

            var all = new List<Ae5Instance> { Steady, Up, Down, Off, Unbuilt, QueueFull, Supplier };
            all.AddRange(ExtraKeys);
            All = all.ToArray();
            SetToggles(skip, share);
        }

        public void Tick(int frame)
        {
            CtrlA.TickLateUpdate(frame);
            CtrlB.TickLateUpdate(frame);
        }

        public void Destroy()
        {
            if (CtrlA != null) CtrlA.OnDestroy();
            if (CtrlB != null) CtrlB.OnDestroy();
            Ae5P3aDestroyAll(_fillers);
            Ae5P3aDestroyAll(_smrs);
        }
    }

    private sealed class Ae5P3aSnapshot
    {
        public bool[][] L1Enabled;
        public float[][] L1Radius;
        public float[][] L1Height;
        public int[] BridgeBeforeFlip;
        public int[] BridgeCount;
        public int[] Copies;
        public long BuildCounter;
        public long CopyCounter;
        public SurfaceColliderInfo[] SteadyScene;
        public SurfaceColliderInfo[] UpScene;
        public int SteadyOuter;
        public int UpOuter;
        public SurfaceColliderInfo[] SharedLimbs;
        public int SharedOuter;
        public bool StateShape;
        public string Counters;
        public SurfaceColliderInfo[][] ConsumerScene; // Steady, Up, then the extra keys
        public int[] ConsumerOuter;
        public Vector3[][] DeformedVertices;
        public bool Deformed;
    }

    private static SurfaceColliderInfo[] Ae5P3aCopy(SurfaceColliderInfo[] source, int count)
    {
        var copy = new SurfaceColliderInfo[count];
        Array.Copy(source, copy, count);
        return copy;
    }

    private static Ae5P3aSnapshot Ae5P3aRun(
        bool skip, bool reverseOrder, bool share = false, bool extraKeys = false, string midFrame = null)
    {
        var world = new Ae5P3aWorld();
        try
        {
            world.Build(skip, share, extraKeys);
            world.SmrUp.enabled = false; // Up starts non-operational, Down operational
            world.Tick(801);
            world.Manager.TickLateUpdate(801);

            var snap = new Ae5P3aSnapshot();
            Ae5Instance[] all = world.All;
            snap.BridgeBeforeFlip = new int[all.Length];
            var copiesBefore = new int[all.Length];
            for (int i = 0; i < all.Length; i++) copiesBefore[i] = all[i].SurfaceCopyCalls;

            SkirtLayer2Diagnostics.Recorder.ResetForSession(20, 0, 0, 0);
            world.Tick(802);
            for (int i = 0; i < all.Length; i++) snap.BridgeBeforeFlip[i] = all[i].BridgeSurfaceCount;

            if (midFrame != null) world.SetToggles(midFrame[0] == '1', midFrame[1] == '1');
            // Mid-frame 0->1 and 1->0 transitions, each followed by the product's resync.
            if (reverseOrder)
            {
                world.SmrDown.enabled = false;
                world.Down.SyncColliders(world.CfgA);
                world.SmrUp.enabled = true;
                world.Up.SyncColliders(world.CfgA);
            }
            else
            {
                world.SmrUp.enabled = true;
                world.Up.SyncColliders(world.CfgA);
                world.SmrDown.enabled = false;
                world.Down.SyncColliders(world.CfgA);
            }
            snap.BuildCounter = SkirtLayer2Diagnostics.Recorder.Counters.SurfaceBuildCount;
            snap.CopyCounter = SkirtLayer2Diagnostics.Recorder.Counters.SurfaceCopyCount;
            Layer2Counters counters = SkirtLayer2Diagnostics.Recorder.Counters;
            snap.Counters = counters.SurfaceBuildCount + "/" + counters.SurfaceCopyCount + "/" +
                counters.SharedCacheHits + "/" + counters.SharedCacheOverflows;
            world.Manager.TickLateUpdate(802);

            var consumers = new List<Ae5Instance> { world.Steady, world.Up };
            consumers.AddRange(world.ExtraKeys);
            snap.ConsumerScene = new SurfaceColliderInfo[consumers.Count][];
            snap.ConsumerOuter = new int[consumers.Count];
            snap.DeformedVertices = new Vector3[consumers.Count][];
            snap.Deformed = true;
            for (int i = 0; i < consumers.Count; i++)
            {
                Ae5Registration reg = consumers[i].Registrations[0];
                snap.ConsumerScene[i] = Ae5P3aCopy(reg.SceneColliders, reg.SceneColliderCount);
                snap.ConsumerOuter[i] = reg.SceneOuterPusherCount;
                snap.DeformedVertices[i] = (Vector3[])reg.Deformer.Renderer.sharedMesh.vertices.Clone();
                Vector3[] rest = new Mesh().vertices;
                bool moved = false;
                for (int v = 0; v < rest.Length; v++) moved |= !rest[v].Equals(snap.DeformedVertices[i][v]);
                snap.Deformed &= moved;
            }

            snap.L1Enabled = new bool[all.Length][];
            snap.L1Radius = new float[all.Length][];
            snap.L1Height = new float[all.Length][];
            snap.BridgeCount = new int[all.Length];
            snap.Copies = new int[all.Length];
            for (int i = 0; i < all.Length; i++)
            {
                snap.L1Enabled[i] = (bool[])all[i].L1PartEnabled.Clone();
                snap.L1Radius[i] = (float[])all[i].L1PartRadius.Clone();
                snap.L1Height[i] = (float[])all[i].L1PartHeight.Clone();
                snap.BridgeCount[i] = all[i].BridgeSurfaceCount;
                snap.Copies[i] = all[i].SurfaceCopyCalls - copiesBefore[i];
            }

            Ae5Registration steady = world.Steady.Registrations[0];
            Ae5Registration up = world.Up.Registrations[0];
            snap.SteadyScene = Ae5P3aCopy(steady.SceneColliders, steady.SceneColliderCount);
            snap.UpScene = Ae5P3aCopy(up.SceneColliders, up.SceneColliderCount);
            snap.SteadyOuter = steady.SceneOuterPusherCount;
            snap.UpOuter = up.SceneOuterPusherCount;
            snap.SharedLimbs = Ae5P3aCopy(world.CtrlB.ColliderPool.SharedLimbColliders,
                world.CtrlB.ColliderPool.SharedLimbColliderCount);
            snap.SharedOuter = world.CtrlB.ColliderPool.SharedLimbOuterPusherCount;

            bool supplierSliceReachedConsumer = false;
            for (int i = 0; i < snap.SteadyScene.Length; i++)
                supplierSliceReachedConsumer |= snap.SteadyScene[i].Head.x > 30f;
            snap.StateShape = supplierSliceReachedConsumer &&
                world.Steady.Deformers[0].IsOperational && world.Up.Deformers[0].IsOperational &&
                !world.Down.Deformers[0].IsOperational &&
                world.Unbuilt.ResolveEffectiveOuterPusher(world.CfgA).Availability == Layer2AvailabilityState.Undetermined &&
                world.QueueFull.Skipped.Count == 1 && world.QueueFull.Skipped[0].Reason == "retired-queue-full";
            return snap;
        }
        finally
        {
            world.Destroy();
            SkirtLayer2Diagnostics.Recorder.Disable();
        }
    }

    private static bool Ae5P3aSameColliders(SurfaceColliderInfo[] a, SurfaceColliderInfo[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
        {
            if (!a[i].Head.Equals(b[i].Head) || !a[i].Tail.Equals(b[i].Tail) ||
                !a[i].AxisDir.Equals(b[i].AxisDir) || !a[i].AabbMin.Equals(b[i].AabbMin) ||
                !a[i].AabbMax.Equals(b[i].AabbMax) || a[i].LengthSq != b[i].LengthSq ||
                a[i].RadiusHead != b[i].RadiusHead || a[i].RadiusTail != b[i].RadiusTail ||
                a[i].IsOuterPusher != b[i].IsOuterPusher)
            {
                return false;
            }
        }
        return true;
    }

    // "00" (toggle OFF) vs "10" (toggle ON) with mid-frame transitions in either order.
    private static void TestAe5P3aEquivalence(bool reverseOrder)
    {
        Ae5P3aSnapshot off = Ae5P3aRun(false, reverseOrder);
        Ae5P3aSnapshot on = Ae5P3aRun(true, reverseOrder);

        // (1) L1 per-part enabled / parameters for every instance.
        bool l1Same = true;
        for (int i = 0; i < off.L1Enabled.Length; i++)
        {
            for (int p = 0; p < off.L1Enabled[i].Length; p++)
            {
                l1Same &= off.L1Enabled[i][p] == on.L1Enabled[i][p] &&
                    off.L1Radius[i][p] == on.L1Radius[i][p] &&
                    off.L1Height[i][p] == on.L1Height[i][p] && on.L1Radius[i][p] > 0f;
            }
        }
        // (2) operational registrations and (3) other-character shared limbs.
        bool consumersSame = off.SteadyScene.Length > 0 && off.UpScene.Length > 0 &&
            off.SteadyOuter == on.SteadyOuter && off.UpOuter == on.UpOuter &&
            Ae5P3aSameColliders(off.SteadyScene, on.SteadyScene) &&
            Ae5P3aSameColliders(off.UpScene, on.UpScene);
        bool limbsSame = off.SharedLimbs.Length > 0 && off.SharedOuter == on.SharedOuter &&
            Ae5P3aSameColliders(off.SharedLimbs, on.SharedLimbs);

        // Per-configuration expectations. Order: Steady, Up, Down, Off, Unbuilt, QueueFull, Supplier.
        int[] offCopies = { 1, 2, 2, 1, 1, 1, 1 };
        int[] onCopies = { 1, 1, 1, 0, 0, 0, 0 };
        bool[] onPublished = { true, true, false, false, false, false, false };
        bool perConfig = off.BuildCounter == 9 && off.CopyCounter == 9 &&
            on.BuildCounter == 3 && on.CopyCounter == 3 &&
            on.BridgeBeforeFlip[1] == 0 && on.BridgeBeforeFlip[2] > 0; // Down is later cleared 1->0
        for (int i = 0; i < offCopies.Length; i++)
        {
            perConfig &= off.Copies[i] == offCopies[i] && on.Copies[i] == onCopies[i] &&
                off.BridgeCount[i] > 0 && (on.BridgeCount[i] > 0) == onPublished[i] &&
                (onPublished[i] || on.BridgeCount[i] == 0);
        }

        Ae(reverseOrder ? "ae5-p3a-00-vs-10-down-then-up" : "ae5-p3a-00-vs-10-up-then-down",
            off.StateShape && on.StateShape && l1Same && consumersSame && limbsSame && perConfig);
    }

    // Recorder contract on a flag change (the product calls NotifyOptimizationFlagsChanged, which
    // restarts the recorder session) plus the product header formatter.
    private static void TestAe5P3aSessionSplitAndHeader()
    {
        var world = new Ae5P3aWorld();
        bool ok = false;
        try
        {
            world.Build(true);
            Layer2DiagnosticsRecorder r = SkirtLayer2Diagnostics.Recorder;
            r.ResetForSession(30, 0, 0, 0);
            r.BeginFrame(30, 0);
            world.Tick(810);
            r.AddCharaColliderSync(30, 100, 10, 10, 10);
            r.CommitFrame(30);
            bool first = r.SampleCount == 1 && r.Counters.SurfaceBuildCount > 0 &&
                r.Counters.SurfaceCopyCount == r.Counters.SurfaceBuildCount;
            long skippedBuilds = r.Counters.SurfaceBuildCount;

            r.BeginFrame(30, 0); // toggle arrives while a frame is open
            for (int i = 0; i < world.All.Length; i++) world.All[i].SkipUnusedSurfaceBuild = false;
            r.ResetForSession(31, 0, 0, 0);
            r.CommitFrame(30);
            bool split = r.Session == 31 && r.SampleCount == 0 && Ae5DiagCountersAre(r.Counters, 0);
            world.Tick(811);
            bool second = r.Counters.SurfaceBuildCount == world.All.Length &&
                r.Counters.SurfaceCopyCount == world.All.Length && skippedBuilds < world.All.Length;

            bool header =
                SkirtLayer2Diagnostics.FormatL2Header(true, 30, "11", true, false) ==
                    "L2 recording=True session=30 opt_l1=11 opt_l2=10 (P3a=True P3b=False)" &&
                SkirtLayer2Diagnostics.FormatL2Header(true, 31, "11", false, false) ==
                    "L2 recording=True session=31 opt_l1=11 opt_l2=00 (P3a=False P3b=False)";
            ok = first && split && second && header;
        }
        finally
        {
            world.Destroy();
            SkirtLayer2Diagnostics.Recorder.Disable();
        }

        Ae("ae5-p3a-session-split-and-header", ok);
    }

    private static void TestAe5P3aSteadyZeroGc()
    {
        var world = new Ae5P3aWorld();
        bool ok = false;
        try
        {
            world.Build(true);
            world.Tick(820);
            world.Manager.TickLateUpdate(820);
            SkirtLayer2Diagnostics.Recorder.ResetForSession(40, 0, 0, 0);
            world.Tick(821);
            world.Manager.TickLateUpdate(821);
            long buildsBefore = SkirtLayer2Diagnostics.Recorder.Counters.SurfaceBuildCount;
            long copiesBefore = SkirtLayer2Diagnostics.Recorder.Counters.SurfaceCopyCount;

            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int f = 822; f < 822 + 256; f++)
            {
                world.Tick(f);
                world.Manager.TickLateUpdate(f);
            }
            long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

            // Three consumers (Steady, Up, Down) stay operational; four instances are skipped.
            ok = allocDelta == 0 &&
                SkirtLayer2Diagnostics.Recorder.Counters.SurfaceBuildCount - buildsBefore == 256 * 3 &&
                SkirtLayer2Diagnostics.Recorder.Counters.SurfaceCopyCount - copiesBefore == 256 * 3 &&
                world.Steady.BridgeSurfaceCount > 0 && world.Off.BridgeSurfaceCount == 0 &&
                world.Unbuilt.BridgeSurfaceCount == 0 && world.QueueFull.BridgeSurfaceCount == 0;
        }
        finally
        {
            world.Destroy();
            SkirtLayer2Diagnostics.Recorder.Disable();
        }

        AeReplica("ae5-p3a-steady-256f-zero-gc", ok);
    }

    // -------------------------------------------------------------------------
    // Wave 2B-B2 (Task 2B-2b, P-3b / N09). Three layers of evidence:
    //  1) the product key / slot / token core, directly;
    //  2) the real CharacterColliderPool, ColliderBridge and SkirtSurfaceDeformManager, linked into
    //     SkirtColliderPoolOfflineTests with recording Unity stubs;
    //  3) the recording adapters above with real SkirtMeshDeformer.Step output in all four configurations.
    // -------------------------------------------------------------------------
    private static void TestLayer2SurfaceCacheAndFourConfigAe5Part4()
    {
        try
        {
            TestAe5P3bKeyBits();
            TestAe5P3bSlotAndTokenCore();
            TestAe5P3bRealPoolBridgeManager();
            TestAe5P3bFourConfigurations(false);
            TestAe5P3bFourConfigurations(true);
            TestAe5P3bMidFrameToggle();
            TestAe5P3bHeaderAndSessionSplit();
            TestAe5P3bSteadyZeroGc(true);
            TestAe5P3bSteadyZeroGc(false);
        }
        finally
        {
            SkirtLayer2Diagnostics.Recorder.Disable();
        }
    }

    private static float Ae5NextUp(float value)
    {
        return BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(value) + 1);
    }

    private static SurfaceColliderCacheKey Ae5Key(
        ulong mask = 1UL, ulong disabled = 0UL, bool global = true, bool group = true, bool outer = true, float scale = 1f)
    {
        return new SurfaceColliderCacheKey(mask, disabled, global, group, outer, FloatIntUnion.FloatToInt32Bits(scale));
    }

    private static void TestAe5P3bKeyBits()
    {
        float[] samples = { 0f, -0f, 1f, Ae5NextUp(1f), -1f, float.Epsilon, float.MaxValue, float.NaN, float.PositiveInfinity };
        bool bits = true;
        for (int i = 0; i < samples.Length; i++)
        {
            bits &= FloatIntUnion.FloatToInt32Bits(samples[i]) == BitConverter.SingleToInt32Bits(samples[i]);
            for (int k = i + 1; k < samples.Length; k++)
                bits &= FloatIntUnion.FloatToInt32Bits(samples[i]) != FloatIntUnion.FloatToInt32Bits(samples[k]);
        }
        Ae("ae5-p3b-float-bits-distinguish-ulp-and-signed-zero", bits);

        SurfaceColliderCacheKey baseline = Ae5Key();
        SurfaceColliderCacheKey[] different =
        {
            Ae5Key(mask: 2UL), Ae5Key(disabled: 1UL), Ae5Key(global: false), Ae5Key(group: false),
            Ae5Key(outer: false), Ae5Key(scale: Ae5NextUp(1f))
        };
        bool fields = baseline == Ae5Key() && !(baseline != Ae5Key()) && baseline.Equals((object)Ae5Key()) &&
            baseline.GetHashCode() == Ae5Key().GetHashCode() && Ae5Key(scale: 0f) != Ae5Key(scale: -0f);
        for (int i = 0; i < different.Length; i++)
            fields &= baseline != different[i] && !baseline.Equals(different[i]) && !baseline.Equals((object)different[i]);
        Ae("ae5-p3b-key-compares-every-field", fields);

        // The 64-bit mask is folded into 32 bits, so these two keys collide by construction.
        SurfaceColliderCacheKey low = Ae5Key(mask: 1UL), high = Ae5Key(mask: 1UL << 32);
        var cache = new SurfaceColliderCacheState();
        cache.CompleteGeometry();
        int a, b, again;
        SurfaceCacheLookup first = cache.Acquire(low, 1, out a);
        cache.Commit(a, 3);
        SurfaceCacheLookup second = cache.Acquire(high, 1, out b);
        cache.Commit(b, 5);
        Ae("ae5-p3b-same-hash-different-key-not-shared",
            low.GetHashCode() == high.GetHashCode() && low != high &&
            first == SurfaceCacheLookup.AllocatedNew && second == SurfaceCacheLookup.AllocatedNew && a != b &&
            cache.Acquire(low, 1, out again) == SurfaceCacheLookup.Hit && again == a && cache.GetSlot(again).Count == 3);
    }

    private static void TestAe5P3bSlotAndTokenCore()
    {
        var cache = new SurfaceColliderCacheState();
        int slot;
        bool incomplete = SurfaceColliderCacheState.DefaultSharedSurfaceCacheSlots == 4 && cache.SlotCount == 4 &&
            cache.CompletedGeometryGeneration == 0 &&
            cache.Acquire(Ae5Key(), 1, out slot) == SurfaceCacheLookup.GeometryIncomplete && slot == -1 &&
            !cache.IsPublicationValid(cache.CreatePrivateToken(1), true, 1) &&
            !cache.IsPublicationValid(default(SurfacePublicationToken), true, 0);

        cache.CompleteGeometry();
        long generation = cache.CompletedGeometryGeneration;
        SurfacePublicationToken privateToken = cache.CreatePrivateToken(1);
        cache.Acquire(Ae5Key(), 1, out slot);
        // Reserved but not committed: neither published nor visible to another lookup.
        int retry;
        bool reserve = !cache.CreateSharedToken(slot).IsPublished && cache.OccupiedSlotCount == 0 &&
            cache.Acquire(Ae5Key(), 1, out retry) == SurfaceCacheLookup.AllocatedNew && retry == slot;
        cache.Commit(slot, 7);
        SurfacePublicationToken shared = cache.CreateSharedToken(slot);
        bool valid = cache.IsPublicationValid(shared, true, 1) && cache.IsPublicationValid(privateToken, true, 1) &&
            !cache.IsPublicationValid(shared, false, 1) && !cache.IsPublicationValid(shared, true, 2) &&
            !cache.IsPublicationValid(privateToken, false, 1) && !cache.IsPublicationValid(privateToken, true, 2);
        SurfacePublicationToken wrongRevision = shared, wrongSlot = shared;
        wrongRevision.SlotRevision--;
        wrongSlot.SlotIndex = 4;
        valid &= !cache.IsPublicationValid(wrongRevision, true, 1) && !cache.IsPublicationValid(wrongSlot, true, 1);

        // Another init generation never hits; the fifth key overflows without touching the slots.
        int other;
        bool overflow = cache.Acquire(Ae5Key(), 2, out other) == SurfaceCacheLookup.AllocatedNew && other != slot;
        cache.Commit(other, 1);
        for (int i = 0; i < 2; i++)
        {
            overflow &= cache.Acquire(Ae5Key(mask: 10UL + (ulong)i), 1, out other) == SurfaceCacheLookup.AllocatedNew;
            cache.Commit(other, 1);
        }
        long revision = cache.GetSlot(slot).SlotRevision;
        overflow &= cache.Acquire(Ae5Key(mask: 99UL), 1, out other) == SurfaceCacheLookup.Overflow && other == -1 &&
            cache.OccupiedSlotCount == 4 && cache.GetSlot(slot).SlotRevision == revision &&
            cache.IsPublicationValid(shared, true, 1) &&
            cache.Acquire(Ae5Key(), 1, out other) == SurfaceCacheLookup.Hit && other == slot;

        cache.Invalidate();
        bool revoked = !cache.GeometryCompleted && cache.CompletedGeometryGeneration == 0 && cache.OccupiedSlotCount == 0 &&
            !cache.IsPublicationValid(shared, true, 1) && !cache.IsPublicationValid(privateToken, true, 1);
        cache.CompleteGeometry();
        cache.Acquire(Ae5Key(mask: 2UL), 1, out other);
        cache.Commit(other, 1);
        revoked &= other == slot && cache.CompletedGeometryGeneration > generation &&
            cache.GetSlot(slot).SlotRevision > revision &&
            !cache.IsPublicationValid(shared, true, 1) && !cache.IsPublicationValid(privateToken, true, 1);
        Ae("ae5-p3b-slot-and-token-core", incomplete && reserve && valid && overflow && revoked);
    }

    private static void TestAe5P3bRealPoolBridgeManager()
    {
        var checks = PoolOffline::SPCRSkirt.ColliderPoolOfflineTests.ColliderPoolVerification.RunAll();
        Ae("ae5-p3b-real-assembly-contract",
            checks.Length == PoolOffline::SPCRSkirt.ColliderPoolOfflineTests.ColliderPoolVerification.ExpectedCheckCount);
        for (int i = 0; i < checks.Length; i++)
        {
            _aeChecks++;
            Check(checks[i].Name, checks[i].Passed, checks[i].Detail);
        }
    }

    private static string Ae5P3bDifference(Ae5P3aSnapshot expected, Ae5P3aSnapshot actual)
    {
        if (!expected.StateShape || !actual.StateShape) return "scene premise";
        if (!expected.Deformed) return "baseline did not deform";
        for (int i = 0; i < expected.L1Enabled.Length; i++)
            for (int p = 0; p < expected.L1Enabled[i].Length; p++)
                if (expected.L1Enabled[i][p] != actual.L1Enabled[i][p] || expected.L1Radius[i][p] != actual.L1Radius[i][p] ||
                    expected.L1Height[i][p] != actual.L1Height[i][p])
                    return "L1 of instance " + i;
        for (int i = 0; i < expected.ConsumerScene.Length; i++)
        {
            if (expected.ConsumerScene[i].Length == 0 || expected.ConsumerOuter[i] != actual.ConsumerOuter[i] ||
                !Ae5P3aSameColliders(expected.ConsumerScene[i], actual.ConsumerScene[i]))
                return "colliders of consumer " + i;
            for (int v = 0; v < expected.DeformedVertices[i].Length; v++)
                if (!expected.DeformedVertices[i][v].Equals(actual.DeformedVertices[i][v]))
                    return "deformed vertex of consumer " + i;
        }
        if (expected.SharedLimbs.Length == 0 || expected.SharedOuter != actual.SharedOuter ||
            !Ae5P3aSameColliders(expected.SharedLimbs, actual.SharedLimbs))
            return "other-character limbs";
        return null;
    }

    private static readonly string[] Ae5Configurations = { "00", "10", "01", "11" };

    private static void TestAe5P3bFourConfigurations(bool reverseOrder)
    {
        // build / copy / hit / overflow: 11 instances plus the two mid-frame resyncs.
        string[] expected = { "13/13/0/0", "7/7/0/0", "8/3/5/3", "5/1/2/1" };
        string detail = null;
        Ae5P3aSnapshot baseline = null;
        for (int n = 0; n < Ae5Configurations.Length && detail == null; n++)
        {
            string cfg = Ae5Configurations[n];
            Ae5P3aSnapshot run = Ae5P3aRun(cfg[0] == '1', reverseOrder, cfg[1] == '1', true);
            if (baseline == null) baseline = run;
            detail = run.Counters != expected[n] ? "counters " + run.Counters : Ae5P3bDifference(baseline, run);
            // Unused instances (Down after 1->0, Off, Unbuilt, QueueFull, Supplier) publish only without P-3a.
            for (int i = 2; i < 7 && detail == null; i++)
                if ((run.BridgeCount[i] > 0) == (cfg[0] == '1')) detail = "unused instance " + i;
            if (detail != null) detail = cfg + ": " + detail;
        }
        _aeChecks++;
        Check(reverseOrder ? "ae5-p3b-four-config-real-deform-down-then-up" : "ae5-p3b-four-config-real-deform-up-then-down",
            detail == null, detail ?? "real SkirtMeshDeformer.Step output identical in 00/10/01/11");
    }

    private static void TestAe5P3bMidFrameToggle()
    {
        Ae5P3aSnapshot baseline = Ae5P3aRun(false, false, false, true);
        string detail = null;
        for (int from = 0; from < Ae5Configurations.Length; from++)
        {
            for (int to = 0; to < Ae5Configurations.Length && detail == null; to++)
            {
                string f = Ae5Configurations[from];
                if (from == to) continue;
                detail = Ae5P3bDifference(baseline, Ae5P3aRun(f[0] == '1', false, f[1] == '1', true, Ae5Configurations[to]));
                if (detail != null) detail = f + "->" + Ae5Configurations[to] + ": " + detail;
            }
        }
        _aeChecks++;
        Check("ae5-p3b-mid-frame-toggle-real-deform", detail == null, detail ?? "12 transitions");
    }

    private static void TestAe5P3bHeaderAndSessionSplit()
    {
        bool header = true;
        for (int n = 0; n < Ae5Configurations.Length; n++)
        {
            string cfg = Ae5Configurations[n];
            bool skip = cfg[0] == '1', share = cfg[1] == '1';
            header &= SkirtLayer2Diagnostics.FormatL2Header(true, n, "11", skip, share) ==
                "L2 recording=True session=" + n + " opt_l1=11 opt_l2=" + cfg + " (P3a=" + skip + " P3b=" + share + ")";
        }

        var world = new Ae5P3aWorld();
        bool split = false;
        try
        {
            world.Build(true, false, true);
            Layer2DiagnosticsRecorder r = SkirtLayer2Diagnostics.Recorder;
            r.ResetForSession(50, 0, 0, 0);
            world.Tick(830);
            bool before = r.Counters.SharedCacheHits == 0 && r.Counters.SurfaceCopyCount > 0;
            world.SetToggles(true, true);
            r.ResetForSession(51, 0, 0, 0); // what NotifyOptimizationFlagsChanged does through Configure
            bool cleared = r.Session == 51 && Ae5DiagCountersAre(r.Counters, 0);
            world.Tick(831);
            split = before && cleared && r.Counters.SharedCacheHits > 0 && r.Counters.SharedCacheOverflows > 0;
        }
        finally
        {
            world.Destroy();
            SkirtLayer2Diagnostics.Recorder.Disable();
        }
        Ae("ae5-p3b-header-and-session-split", header && split);
    }

    private static void TestAe5P3bSteadyZeroGc(bool skip)
    {
        var world = new Ae5P3aWorld();
        bool ok = false;
        try
        {
            world.Build(skip, true, true);
            for (int f = 840; f < 842; f++)
            {
                world.Tick(f);
                world.Manager.TickLateUpdate(f);
            }
            SkirtLayer2Diagnostics.Recorder.ResetForSession(60, 0, 0, 0);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int f = 842; f < 842 + 256; f++)
            {
                world.Tick(f);
                world.Manager.TickLateUpdate(f);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Layer2Counters c = SkirtLayer2Diagnostics.Recorder.Counters;
            ok = allocated == 0 && c.SharedCacheHits >= 256 && c.SharedCacheOverflows >= 256 &&
                c.SurfaceCopyCount == c.SharedCacheOverflows && world.Steady.ManagerResyncCalls == 0;
        }
        finally
        {
            world.Destroy();
            SkirtLayer2Diagnostics.Recorder.Disable();
        }
        AeReplica(skip ? "ae5-p3b-11-steady-256f-zero-gc" : "ae5-p3b-01-steady-256f-zero-gc", ok);
    }
}
