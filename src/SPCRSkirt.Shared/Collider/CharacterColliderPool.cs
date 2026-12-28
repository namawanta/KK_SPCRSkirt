using System;
using System.Collections.Generic;
using System.Text;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using SPCR;
using UnityEngine;

namespace SPCRSkirt.Collider
{
    /// <summary>
    /// 1 回の <see cref="CharacterColliderPool.SyncToInstance"/> が返す第 2 層コライダーの構築結果。
    /// 共有トークンなら確定済みスロット配列をそのまま公開参照にできる。
    /// 私有トークンならプールの作業配列なので、呼び出し側は必ず自分の私有バッファへ複写する。
    /// </summary>
    internal struct SurfaceColliderSyncResult
    {
        /// <summary>構築したコライダー。有効なのは先頭から <see cref="Count"/> 件。</summary>
        public SurfaceColliderInfo[] Colliders;
        /// <summary><see cref="Colliders"/> の各要素が四肢（太もも・ふくらはぎ・OuterPusher）か。</summary>
        public bool[] IsLimb;
        /// <summary>有効なコライダー数。</summary>
        public int Count;
        /// <summary>公開結果の有効性を確認するトークン。未公開の場合は既定値。</summary>
        public SurfacePublicationToken Token;
    }

    /// <summary>
    /// キャラ単位の共有コライダープール。
    ///
    /// 契約（全登録 + Enabled 切替）:
    /// - プールは最大 <see cref="SkirtGroupLogic.BodyPartCount"/>（23）部位の固定インデックス順で
    ///   <see cref="SPCRJointDynamicsCollider"/> プロキシを生成する。
    /// - 生成された全プロキシは例外なく全 <c>SkirtSpcrInstance</c> の
    ///   <c>Controller._ColliderTbl</c> へ同一インデックス順で登録される
    ///   （<c>SPCRJointDynamicsJob</c> は <c>Initialize</c> 時に固定長配列を捕捉するため、
    ///   ランタイムで配列長を変更できない）。
    /// - 各インスタンスは自分のグループの <c>ColliderMask &amp; ~DisabledParts</c> に応じて
    ///   毎フレーム <c>Enabled</c> フラグだけを切り替える。
    /// - <c>IsOuterPusher</c> は <see cref="BodyColliderPartMask.OuterPusherParts"/>
    ///   （ForearmL/R・HandL/R のみ）による明示判定。名前文字列検索は使用しない。
    /// </summary>
    public sealed class CharacterColliderPool : IDisposable
    {
        /// <summary>プール内の 1 部位分のエントリ。</summary>
        public sealed class Entry
        {
            /// <summary>担当する部位（1 ビットのみ）。</summary>
            public BodyColliderPartMask Part;
            /// <summary>診断用の名前。フィットできなかった部位では部位名。</summary>
            public string Name = string.Empty;
            /// <summary>形状の基準になるボーン。フィットできなかった部位では null。</summary>
            public Transform HostBone;
            /// <summary>全インスタンスで共有する L1 用のプロキシコライダー。</summary>
            public SPCRJointDynamicsCollider Proxy;

            /// <summary>フィット済み形状仕様（再フィット時に差し替える）。</summary>
            public BodyMeshColliderFitter.FittedColliderSpec Spec;

            /// <summary>この部位が OuterPusher 対象（前腕・手のみ）。</summary>
            public bool IsOuterPusher;

            // 毎フレーム更新される解決済みジオメトリ。
            /// <summary>ワールド空間の中心。</summary>
            public Vector3 Center;
            /// <summary>ワールド空間の回転。ローカル Y がカプセルの軸になる。</summary>
            public Quaternion Rotation = Quaternion.identity;
            /// <summary>Head 側のワールド半径。</summary>
            public float WorldRadius;
            /// <summary>Head 側の半径に対する Tail 側の半径の比率。</summary>
            public float RadiusTailScale = 1.0f;
            /// <summary>両端の球の中心間の距離。</summary>
            public float WorldHeight;

            /// <summary>ホスト骨が有効か（第 1 層・第 2 層の共通前提条件）。</summary>
            public bool HostBoneActive;

            /// <summary>ホスト骨が null / 非活動の場合に有効判定から除外する。</summary>
            public bool Usable;
        }

        private readonly List<Entry> _entries = new List<Entry>();
        private GameObject _containerGo;

        /// <summary>全部位プロキシ（全インスタンスへ同一インデックス順で登録される）。</summary>
        public SPCRJointDynamicsCollider[] AllProxies { get; private set; } = new SPCRJointDynamicsCollider[0];

        /// <summary>部位順（固定インデックス）のプロキシ配列。</summary>
        public SPCRJointDynamicsCollider[] Proxies => AllProxies;

        /// <summary>エントリ数。</summary>
        public int EntryCount => _entries.Count;
        /// <summary>固定インデックス順のエントリ一覧。</summary>
        public List<Entry> Entries => _entries;

        /// <summary>直近のフィット診断サマリ。</summary>
        public string LastFitSummary { get; private set; } = string.Empty;

        /// <summary>Pool の初期化済みか。</summary>
        public bool IsInitialized { get; private set; }

        private static readonly SurfaceColliderInfo[] EmptySurfaceColliders = new SurfaceColliderInfo[0];
        private int _initSequence;
        private int _fitSequence;
        private PoolGeometryFreshnessKey _lastTickKey = PoolGeometryFreshnessKey.Invalid;
        private SurfaceColliderInfo[] _sharedLimbColliders = EmptySurfaceColliders;
        private int _sharedLimbColliderCount;
        private int _sharedLimbOuterPusherCount;
        private PoolGeometryFreshnessKey _sharedLimbBuiltKey = PoolGeometryFreshnessKey.Invalid;
        private BodyColliderPartMask _sharedLimbBuiltDisabledParts;

        /// <summary><see cref="Initialize"/> のたびに増える初期化世代。</summary>
        public int InitGeneration { get; private set; }
        /// <summary>初期化または再フィットのたびに増える形状世代。</summary>
        public int FitGeneration { get; private set; }
        /// <summary>最後にジオメトリ更新を完了したフレーム番号。未更新なら -1。</summary>
        public int LastTickFrame { get; private set; } = -1;
        /// <summary>最後にジオメトリ更新を完了した時点のフレーム番号と世代の組。</summary>
        public PoolGeometryFreshnessKey LastTickKey => _lastTickKey;

        /// <summary>
        /// 他キャラ向け公開四肢コライダー配列（outer 先頭: Forearm/Hand=outer, Thigh/Calf=通常, collisionScale=1.0f 固定）。
        /// 1 人シーンや他キャラ消費者 0 件時は未構築（長さ 0）。
        /// </summary>
        public SurfaceColliderInfo[] SharedLimbColliders => _sharedLimbColliders;
        /// <summary><see cref="SharedLimbColliders"/> の有効件数。</summary>
        public int SharedLimbColliderCount => _sharedLimbColliderCount;
        /// <summary><see cref="SharedLimbColliders"/> の先頭に並ぶ OuterPusher の件数。</summary>
        public int SharedLimbOuterPusherCount => _sharedLimbOuterPusherCount;
        /// <summary>他キャラ向けの四肢コライダーを構築済みか。</summary>
        public bool IsSharedLimbBuilt => _sharedLimbBuiltKey.FrameCount >= 0 && _sharedLimbColliders.Length > 0;

        private static readonly bool[] EmptySurfaceColliderIsLimb = new bool[0];

        // 私有経路（P-3b OFF / 溢れ）の作業配列。次の構築で上書きされるため公開参照にはしない。
        private SurfaceColliderInfo[] _surfaceColliders = EmptySurfaceColliders;
        private bool[] _surfaceColliderIsLimb = EmptySurfaceColliderIsLimb;

        // P-3b: 確定専用の共有スロット配列（初期化時に事前確保）。世代・スロット版は _surfaceCache が管理する。
        private readonly SurfaceColliderCacheState _surfaceCache = new SurfaceColliderCacheState();
        private readonly SurfaceColliderInfo[][] _sharedSurfaceColliders =
            new SurfaceColliderInfo[SurfaceColliderCacheState.DefaultSharedSurfaceCacheSlots][];
        private readonly bool[][] _sharedSurfaceColliderIsLimb =
            new bool[SurfaceColliderCacheState.DefaultSharedSurfaceCacheSlots][];

        /// <summary>直近に構築した第 2 層コライダーの数（診断表示用）。</summary>
        public int SurfaceColliderCount { get; private set; }

        /// <summary>現在の形状仕様で <see cref="TickGeometry(ChaControl, SPCRSkirtConfig)"/> が全件完走済みか。</summary>
        public bool GeometryCompleted => _surfaceCache.GeometryCompleted;

        /// <summary>完了済みジオメトリ世代（単調増加、0 = 無効）。</summary>
        public long CompletedGeometryGeneration => _surfaceCache.CompletedGeometryGeneration;

        /// <summary>トークンが指す公開結果を、現在も安全に読み取れるか。</summary>
        internal bool IsPublicationValid(SurfacePublicationToken token)
        {
            return _surfaceCache.IsPublicationValid(token, IsInitialized, InitGeneration);
        }

        /// <summary>
        /// プールを初期化する。静的インデックス順で最大 23 部位のプロキシを生成する。
        /// </summary>
        public void Initialize(ChaControl chaControl, SPCRSkirtConfig config)
        {
            DisposeCore(false);

            LastFitSummary = string.Empty;
            IsInitialized = false;

            _containerGo = new GameObject("SPCR_CharacterColliderPool");
            _containerGo.hideFlags = HideFlags.DontSave;
            _containerGo.transform.position = Vector3.zero;
            _containerGo.transform.rotation = Quaternion.identity;
            _containerGo.transform.localScale = Vector3.one;

            var specs = BodyMeshColliderFitter.FitFromBodyMesh(chaControl, config, out string summary);
            LastFitSummary = summary ?? string.Empty;

            // 固定インデックス順でプロキシを生成する（生成できなかった部位は null 枠を確保）。
            var ordered = SkirtGroupLogic.CreateOrderedParts();
            var proxies = new SPCRJointDynamicsCollider[ordered.Length];

            for (int i = 0; i < ordered.Length; i++)
            {
                var part = ordered[i];
                var spec = FindSpec(specs, part);

                var proxyGo = new GameObject("Pool_" + part);
                proxyGo.transform.SetParent(_containerGo.transform, false);
                proxyGo.transform.localScale = Vector3.one;
                var proxy = proxyGo.AddComponent<SPCRJointDynamicsCollider>();

                var entry = new Entry
                {
                    Part = part,
                    Name = spec != null ? spec.Name : part.ToString(),
                    HostBone = spec != null ? spec.HostBone : null,
                    Proxy = proxy,
                    Spec = spec,
                    // OuterPusher は名前文字列ではなく明示ビット集合で判定する。
                    IsOuterPusher = (part & BodyColliderPartMask.OuterPusherParts) != 0,
                    Usable = spec != null && spec.HostBone != null
                };

                _entries.Add(entry);
                proxies[i] = proxy;
            }

            AllProxies = proxies;
            EnsureSurfaceCapacity();
            InitGeneration = ++_initSequence;
            FitGeneration = ++_fitSequence;
            LastTickFrame = -1;
            _lastTickKey = PoolGeometryFreshnessKey.Invalid;
            InvalidateSharedLimbSlice();
            IsInitialized = true;
            SkirtSurfaceDeformManager.NotifyPoolInitialized(chaControl, this);
        }

        /// <summary>
        /// 体型変化（ABMX 等）に合わせて既存プロキシの形状仕様のみを再フィットする。
        /// プロキシ GameObject と固定インデックスは維持するため、
        /// 各 <c>Controller._ColliderTbl</c> の参照と配列長はそのまま再利用できる。
        /// 実際の形状は次の <see cref="TickGeometry(ChaControl, SPCRSkirtConfig)"/> が反映する。
        /// </summary>
        public void RefitInPlace(ChaControl chaControl, SPCRSkirtConfig config)
        {
            if (!IsInitialized || chaControl == null) return;

            // N09: 形状仕様だけが新しく座標・半径は旧値のままになるため、次の TickGeometry 完走まで公開を失効させる。
            _surfaceCache.Invalidate();

            var specs = BodyMeshColliderFitter.FitFromBodyMesh(chaControl, config, out string summary);
            LastFitSummary = summary ?? string.Empty;

            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry == null || entry.Proxy == null) continue;

                var spec = FindSpec(specs, entry.Part);
                entry.Spec = spec;
                entry.Name = spec != null ? spec.Name : entry.Part.ToString();
                entry.HostBone = spec != null ? spec.HostBone : null;
                entry.Usable = spec != null && spec.HostBone != null;
                entry.HostBoneActive = entry.HostBone != null && entry.HostBone.gameObject.activeInHierarchy;
            }

            FitGeneration = ++_fitSequence;
            InvalidateSharedLimbSlice();
        }

        /// <summary>指定した部位の形状仕様を探す。なければ null。</summary>
        private static BodyMeshColliderFitter.FittedColliderSpec FindSpec(
            List<BodyMeshColliderFitter.FittedColliderSpec> specs,
            BodyColliderPartMask part)
        {
            if (specs == null) return null;
            for (int i = 0; i < specs.Count; i++)
            {
                var s = specs[i];
                if (s != null && s.Part == part) return s;
            }
            return null;
        }

        /// <summary>
        /// 毎フレーム 1 回だけ（プール単位で）C# 側のジオメトリ計算とプロキシの Transform 更新を行う。
        /// 続く各インスタンスの <c>SyncColliders</c> がこの結果を参照する。
        /// </summary>
        public void TickGeometry(ChaControl chaControl, SPCRSkirtConfig config)
        {
            TickGeometry(chaControl, config, Time.frameCount);
        }

        /// <summary>フレーム番号を指定してジオメトリを更新する。全エントリを処理し終えた場合だけ、完了済みとして公開可能にする。</summary>
        internal void TickGeometry(ChaControl chaControl, SPCRSkirtConfig config, int frameCount)
        {
            if (!IsInitialized || config == null) return;

            // N09: 途中で例外が出た場合に、混在した座標を完了済みとして公開しない。
            _surfaceCache.Invalidate();

            var colliderConfig = config.Colliders;
            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry == null || entry.Proxy == null) continue;

                var spec = entry.Spec;
                if (spec == null || entry.HostBone == null)
                {
                    entry.Usable = false;
                    entry.HostBoneActive = false;
                    entry.WorldRadius = 0.0001f;
                    entry.WorldHeight = 0f;
                    entry.RadiusTailScale = 1.0f;
                    // 共有プロキシの enabled は書き換えない（グループ別判定はジョブ側で保持する）。
                    continue;
                }

                entry.Usable = true;
                entry.HostBoneActive = spec.HostBone.gameObject.activeInHierarchy;

                BodyMeshColliderFitter.ComputeFittedGeometry(
                    spec, colliderConfig, out Vector3 center, out Quaternion rot,
                    out float worldRadius, out float tailScale, out float worldHeight);

                entry.Center = center;
                entry.Rotation = rot;
                entry.WorldRadius = worldRadius;
                entry.RadiusTailScale = tailScale;
                entry.WorldHeight = worldHeight;

                var proxy = entry.Proxy;
                proxy.transform.SetPositionAndRotation(center, rot);
                proxy._Radius = worldRadius;
                proxy._RadiusTailScale = tailScale;
                proxy._Height = worldHeight;
                proxy._Friction = colliderConfig != null ? colliderConfig.ColliderFriction : 0.12f;
                proxy._IsInverseCollider = false;
                proxy._SurfaceColliderForce = colliderConfig != null
                    ? colliderConfig.SurfaceColliderForce
                    : SPCRJointDynamicsCollider.ColliderForce.Off;
                proxy._MonitorPoseSnap = spec.MonitorPoseSnap;
            }

            LastTickFrame = frameCount;
            _lastTickKey = new PoolGeometryFreshnessKey(frameCount, InitGeneration, FitGeneration);
            InvalidateSharedLimbSlice();
            _surfaceCache.CompleteGeometry();
        }

        /// <summary>他キャラ向け四肢コライダーの構築結果を失効させる。配列は再利用のため保持する。</summary>
        public void InvalidateSharedLimbSlice()
        {
            _sharedLimbColliderCount = 0;
            _sharedLimbOuterPusherCount = 0;
            _sharedLimbBuiltKey = PoolGeometryFreshnessKey.Invalid;
        }

        /// <summary>
        /// 他キャラ消費者が存在するフレームのみ、必要に応じて姿勢を 1 回更新したうえで
        /// <see cref="SharedLimbColliders"/> を遅延構築する（outer 先頭・collisionScale = 1.0f 固定）。
        /// </summary>
        /// <param name="chaControl">プールを所有するキャラ。</param>
        /// <param name="config">所有キャラの設定。</param>
        /// <param name="tickGeometryIfStale">このフレームの姿勢が未更新の場合に、ジオメトリを更新するか。</param>
        /// <param name="frameCount">現在のフレーム番号。</param>
        /// <returns>有効な四肢コライダー数。</returns>
        internal int EnsureSharedLimbCollidersForTick(
            ChaControl chaControl,
            SPCRSkirtConfig config,
            bool tickGeometryIfStale,
            int frameCount)
        {
            if (!IsInitialized || chaControl == null || config == null)
            {
                InvalidateSharedLimbSlice();
                return 0;
            }

            if (tickGeometryIfStale && !_lastTickKey.IsFreshFor(frameCount, InitGeneration, FitGeneration))
            {
                TickGeometry(chaControl, config, frameCount);
            }

            var colliderConfig = config.Colliders;
            BodyColliderPartMask disabledParts = colliderConfig != null
                ? colliderConfig.DisabledParts
                : BodyColliderPartMask.None;

            if (_sharedLimbBuiltKey.IsFreshFor(frameCount, InitGeneration, FitGeneration) &&
                _sharedLimbBuiltDisabledParts == disabledParts)
            {
                return _sharedLimbColliderCount;
            }

            if (_sharedLimbColliders.Length < SkirtLayer2Diagnostics.MaxSharedLimbColliderCount)
            {
                _sharedLimbColliders = new SurfaceColliderInfo[SkirtLayer2Diagnostics.MaxSharedLimbColliderCount];
            }

            int writeIndex = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                bool wantOuter = pass == 0;
                for (int i = 0; i < _entries.Count; i++)
                {
                    var entry = _entries[i];
                    if (entry == null || entry.Proxy == null) continue;
                    bool isOuter;
                    if (!SkirtLayer2Diagnostics.TryClassifySharedLimbPart(
                            entry.Part,
                            disabledParts,
                            entry.Usable,
                            entry.HostBoneActive,
                            out isOuter))
                    {
                        continue;
                    }
                    if (isOuter != wantOuter) continue;
                    if (writeIndex >= _sharedLimbColliders.Length) break;
                    _sharedLimbColliders[writeIndex++] = BuildSurfaceColliderInfo(
                        entry,
                        isOuter,
                        SkirtLayer2Diagnostics.SharedLimbCollisionScale);
                }
                if (pass == 0)
                {
                    _sharedLimbOuterPusherCount = writeIndex;
                }
            }

            _sharedLimbColliderCount = writeIndex;
            _sharedLimbBuiltKey = new PoolGeometryFreshnessKey(frameCount, InitGeneration, FitGeneration);
            _sharedLimbBuiltDisabledParts = disabledParts;
            return writeIndex;
        }

        /// <summary>
        /// 部位 1 件の L1 / L2 有効判定。純粋な判定は <see cref="SkirtGroupLogic"/> に委譲する。
        /// </summary>
        public static ColliderPartState EvaluatePartState(
            Entry entry,
            BodyColliderPartMask groupMask,
            BodyColliderPartMask disabledParts,
            bool globalEnableSurfaceDeform,
            bool groupEnableSurfaceDeform,
            bool useHandArmOuterPusher)
        {
            if (entry == null)
            {
                return default(ColliderPartState);
            }

            return SkirtGroupLogic.EvaluateColliderPartState(
                entry.Part,
                groupMask,
                disabledParts,
                entry.HostBoneActive,
                globalEnableSurfaceDeform,
                groupEnableSurfaceDeform,
                useHandArmOuterPusher);
        }

        /// <summary>
        /// インスタンス単位のコライダー同期。プールは共有なので C# 側の再計算は行わず、
        /// 解決済みジオメトリを各インスタンスの <c>Controller</c> へ配布するだけ。
        /// <paramref name="buildSurface"/> が false（P-3a：消費者なし）の場合も L1 配布は行い、
        /// 第 2 層の構築だけを省略する（プール側の配列・件数は書き換えない）。
        /// ジオメトリ未完了時も L1 配布は行うが、<paramref name="result"/> は未公開のまま返す。
        /// <paramref name="shareSurfaceCache"/> が true（P-3b）なら同一キーの結果を共有スロットから返す。
        /// </summary>
        internal void SyncToInstance(
            SPCRJointDynamicsController controller,
            SPCRSkirtConfig config,
            BodyColliderPartMask groupMask,
            bool groupEnableSurfaceDeform,
            bool useHandArmOuterPusher,
            float collisionScale,
            bool buildSurface,
            bool shareSurfaceCache,
            ref Layer2ColliderSyncTiming timing,
            out SurfaceColliderSyncResult result)
        {
            result = default(SurfaceColliderSyncResult);
            if (controller == null || config == null) return;

            bool record = SkirtPipelineDiagnostics.Enabled;
            long mark = record ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;

            var colliderConfig = config.Colliders;
            BodyColliderPartMask disabledParts = colliderConfig != null
                ? colliderConfig.DisabledParts
                : BodyColliderPartMask.None;
            bool globalL2 = config.EnableSurfaceDeform;

            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry == null || entry.Proxy == null) continue;

                var state = EvaluatePartState(
                    entry, groupMask, disabledParts,
                    globalL2, groupEnableSurfaceDeform, useHandArmOuterPusher);

                bool usable = entry.Usable && entry.HostBoneActive;
                bool layer1 = usable && state.Layer1Enabled;

                // 共有プロキシの enabled は書き換えない。
                // プロキシはキャラ単位で共有されるため、インスタンスごとに enabled を
                // 切り替えると最後のインスタンスの値が全インスタンスへ漏れる。
                // グループ別の有効・無効は Controller.UpdateColliderRuntimeParams 経由で
                // 各ジョブの _ColliderGroupEnabled へ配布する（R2/R3 契約）。
                controller.UpdateColliderRuntimeParams(
                    i,
                    entry.WorldRadius,
                    entry.WorldHeight,
                    colliderConfig != null ? colliderConfig.ColliderFriction : 0.12f,
                    false,
                    colliderConfig != null ? colliderConfig.SurfaceColliderForce : SPCRJointDynamicsCollider.ColliderForce.Off,
                    layer1,
                    entry.RadiusTailScale, ColliderBridge.SelfHandBit(entry.Part));
            }
            // 再フィット後の形状がプロキシと Controller の両方へ届いた時点で、姿勢急変の観測基準を合わせ直す。
            if (_surfaceCache.GeometryCompleted) controller.SyncPoseSnapFitGeneration(InitGeneration, FitGeneration);

            if (record)
            {
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                timing.L1Distribute += now - mark;
                mark = now;
            }

            if (!buildSurface || !_surfaceCache.GeometryCompleted) return;

            int slot = -1;
            var lookup = SurfaceCacheLookup.Overflow;
            if (shareSurfaceCache)
            {
                var key = new SurfaceColliderCacheKey(
                    (ulong)groupMask, (ulong)disabledParts,
                    globalL2, groupEnableSurfaceDeform, useHandArmOuterPusher,
                    FloatIntUnion.FloatToInt32Bits(collisionScale));
                lookup = _surfaceCache.Acquire(key, InitGeneration, out slot);
                if (record && lookup == SurfaceCacheLookup.Overflow)
                {
                    SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.SharedCacheOverflows);
                }
            }

            if (lookup == SurfaceCacheLookup.Hit)
            {
                result.Colliders = _sharedSurfaceColliders[slot];
                result.IsLimb = _sharedSurfaceColliderIsLimb[slot];
                result.Count = _surfaceCache.GetSlot(slot).Count;
                result.Token = _surfaceCache.CreateSharedToken(slot);
                if (record) SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.SharedCacheHits);
            }
            else
            {
                bool shared = lookup == SurfaceCacheLookup.AllocatedNew;
                result.Colliders = shared ? _sharedSurfaceColliders[slot] : _surfaceColliders;
                result.IsLimb = shared ? _sharedSurfaceColliderIsLimb[slot] : _surfaceColliderIsLimb;
                result.Count = BuildSurfaceCollidersInto(
                    result.Colliders, result.IsLimb,
                    groupMask, disabledParts, globalL2, groupEnableSurfaceDeform,
                    useHandArmOuterPusher, collisionScale);
                if (shared) _surfaceCache.Commit(slot, result.Count);
                result.Token = shared
                    ? _surfaceCache.CreateSharedToken(slot)
                    : _surfaceCache.CreatePrivateToken(InitGeneration);
                if (record) SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.SurfaceBuildCount);
            }
            SurfaceColliderCount = result.Count;

            if (record) timing.SurfaceBuild += System.Diagnostics.Stopwatch.GetTimestamp() - mark;
        }

        /// <summary>
        /// 第 2 層用コライダーを自グループ有効部位のみで <paramref name="colliders"/> へ構築する。
        /// 床（Floor）部位は第 2 層には使わないため除外する。
        /// </summary>
        /// <returns>構築したコライダー数。</returns>
        private int BuildSurfaceCollidersInto(
            SurfaceColliderInfo[] colliders,
            bool[] isLimb,
            BodyColliderPartMask groupMask,
            BodyColliderPartMask disabledParts,
            bool globalL2,
            bool groupEnableSurfaceDeform,
            bool useHandArmOuterPusher,
            float collisionScale)
        {
            int count = 0;

            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry == null || entry.Proxy == null) continue;
                if (entry.Part == BodyColliderPartMask.Floor) continue;

                var state = EvaluatePartState(
                    entry, groupMask, disabledParts,
                    globalL2, groupEnableSurfaceDeform, useHandArmOuterPusher);

                if (!state.Layer1Enabled && !state.Layer2OuterPusherEnabled) continue;
                if (!entry.Usable || !entry.HostBoneActive) continue;

                // 第 2 層: OuterPusher 部位は片面押し込み、それ以外の L1 有効部位は通常押し出しとして
                // 必ず登録する（Surface Deform ON 時に体幹・脚の押し出しが消えないようにする）。
                bool activeInLayer2 = state.Layer2OuterPusherEnabled || state.Layer1Enabled;
                if (!activeInLayer2) continue;

                WriteSurfaceCollider(colliders, isLimb, entry, state.TreatAsOuterPusher, collisionScale, ref count);
            }

            return count;
        }

        /// <summary>エントリの解決済みジオメトリに衝突スケールを掛け、軸と AABB を含む L2 用の形状を作る。</summary>
        private static SurfaceColliderInfo BuildSurfaceColliderInfo(
            Entry entry,
            bool treatAsOuterPusher,
            float collisionScale)
        {
            Vector3 up = entry.Rotation * Vector3.up;
            Vector3 halfAxis = up * (entry.WorldHeight * 0.5f);
            Vector3 head = entry.Center - halfAxis;
            Vector3 tail = entry.Center + halfAxis;

            float effHead = Mathf.Max(0.0001f, entry.WorldRadius * collisionScale);
            float effTail = Mathf.Max(0.0001f, effHead * entry.RadiusTailScale);

            Vector3 headExtent = new Vector3(effHead, effHead, effHead);
            Vector3 tailExtent = new Vector3(effTail, effTail, effTail);

            var info = new SurfaceColliderInfo
            {
                Head = head,
                Tail = tail,
                AxisDir = tail - head,
                RadiusHead = effHead,
                RadiusTail = effTail,
                AabbMin = Vector3.Min(head - headExtent, tail - tailExtent),
                AabbMax = Vector3.Max(head + headExtent, tail + tailExtent),
                IsOuterPusher = treatAsOuterPusher
            };
            info.LengthSq = info.AxisDir.sqrMagnitude;
            return info;
        }

        /// <summary>L2 用の形状と四肢フラグを配列の末尾へ書き込む。空きがなければ何もしない。</summary>
        private static void WriteSurfaceCollider(
            SurfaceColliderInfo[] colliders, bool[] isLimb,
            Entry entry, bool treatAsOuterPusher, float collisionScale, ref int writeIndex)
        {
            if (writeIndex >= colliders.Length) return;

            colliders[writeIndex] = BuildSurfaceColliderInfo(entry, treatAsOuterPusher, collisionScale);
            isLimb[writeIndex] =
                treatAsOuterPusher ||
                entry.Part == BodyColliderPartMask.ThighL ||
                entry.Part == BodyColliderPartMask.ThighR ||
                entry.Part == BodyColliderPartMask.CalfL ||
                entry.Part == BodyColliderPartMask.CalfR;
            writeIndex++;
        }

        /// <summary>私有の作業配列と全共有スロットの配列長を、エントリ数に合わせる。</summary>
        private void EnsureSurfaceCapacity()
        {
            int needed = _entries.Count;
            if (_surfaceColliders.Length != needed)
            {
                _surfaceColliders = new SurfaceColliderInfo[needed];
                _surfaceColliderIsLimb = new bool[needed];
            }
            for (int i = 0; i < _sharedSurfaceColliders.Length; i++)
            {
                if (_sharedSurfaceColliders[i] != null && _sharedSurfaceColliders[i].Length == needed) continue;
                _sharedSurfaceColliders[i] = new SurfaceColliderInfo[needed];
                _sharedSurfaceColliderIsLimb[i] = new bool[needed];
            }
        }

        /// <summary>診断情報を追記する。</summary>
        public void AppendDiagnostics(StringBuilder sb, SPCRSkirtConfig config)
        {
            if (sb == null) return;
            sb.AppendLine($"    CharacterColliderPool: Entries={_entries.Count} LastBuiltSurfaceCount={SurfaceColliderCount} GeometryGen={CompletedGeometryGeneration} SharedSlots={_surfaceCache.OccupiedSlotCount}/{_surfaceCache.SlotCount} Summary=\"{LastFitSummary}\"");
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e == null) continue;
                sb.AppendLine($"      * [{i}] '{e.Name}' part={e.Part} outerPusher={e.IsOuterPusher} usable={e.Usable} hostActive={e.HostBoneActive} worldR={e.WorldRadius:F4} worldH={e.WorldHeight:F4}");
            }
        }

        /// <summary>プロキシと全キャッシュを破棄し、L2 マネージャへ破棄を通知する。</summary>
        public void Dispose()
        {
            DisposeCore(true);
        }

        /// <summary>公開結果を失効させ、プロキシと配列を破棄する。</summary>
        /// <param name="notifyManager">L2 マネージャへ破棄を通知するか。再初期化の前処理では false。</param>
        private void DisposeCore(bool notifyManager)
        {
            _surfaceCache.Invalidate();
            _entries.Clear();
            AllProxies = new SPCRJointDynamicsCollider[0];
            SurfaceColliderCount = 0;
            _surfaceColliders = EmptySurfaceColliders;
            _surfaceColliderIsLimb = EmptySurfaceColliderIsLimb;
            for (int i = 0; i < _sharedSurfaceColliders.Length; i++)
            {
                _sharedSurfaceColliders[i] = EmptySurfaceColliders;
                _sharedSurfaceColliderIsLimb[i] = EmptySurfaceColliderIsLimb;
            }
            _sharedLimbColliders = EmptySurfaceColliders;
            InvalidateSharedLimbSlice();
            LastTickFrame = -1;
            _lastTickKey = PoolGeometryFreshnessKey.Invalid;
            IsInitialized = false;
            if (_containerGo != null)
            {
                UnityEngine.Object.DestroyImmediate(_containerGo);
                _containerGo = null;
            }
            if (notifyManager)
            {
                SkirtSurfaceDeformManager.NotifyPoolDisposed(this);
            }
        }
    }
}
