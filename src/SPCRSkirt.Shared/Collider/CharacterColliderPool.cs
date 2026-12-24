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
            public BodyColliderPartMask Part;
            public string Name = string.Empty;
            public Transform HostBone;
            public SPCRJointDynamicsCollider Proxy;

            /// <summary>フィット済み形状仕様（再フィット時に差し替える）。</summary>
            public BodyMeshColliderFitter.FittedColliderSpec Spec;

            /// <summary>この部位が OuterPusher 対象（前腕・手のみ）。</summary>
            public bool IsOuterPusher;

            // 毎フレーム更新される解決済みジオメトリ。
            public Vector3 Center;
            public Quaternion Rotation = Quaternion.identity;
            public float WorldRadius;
            public float RadiusTailScale = 1.0f;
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

        public int EntryCount => _entries.Count;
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

        public int InitGeneration { get; private set; }
        public int FitGeneration { get; private set; }
        public int LastTickFrame { get; private set; } = -1;
        public PoolGeometryFreshnessKey LastTickKey => _lastTickKey;

        /// <summary>
        /// 他キャラ向け公開四肢コライダー配列（outer 先頭: Forearm/Hand=outer, Thigh/Calf=通常, collisionScale=1.0f 固定）。
        /// 1 人シーンや他キャラ消費者 0 件時は未構築（長さ 0）。
        /// </summary>
        public SurfaceColliderInfo[] SharedLimbColliders => _sharedLimbColliders;
        public int SharedLimbColliderCount => _sharedLimbColliderCount;
        public int SharedLimbOuterPusherCount => _sharedLimbOuterPusherCount;
        public bool IsSharedLimbBuilt => _sharedLimbBuiltKey.FrameCount >= 0 && _sharedLimbColliders.Length > 0;

        private SurfaceColliderInfo[] _surfaceColliders = new SurfaceColliderInfo[0];
        private bool[] _surfaceColliderIsLimb = new bool[0];

        /// <summary>第 2 層（メッシュ変形）用コライダー配列（全部位分・未使用はゼロ）。</summary>
        public SurfaceColliderInfo[] SurfaceColliders => _surfaceColliders;

        /// <summary>各 SurfaceCollider が肢体（OuterPusher or Thigh 系）か。</summary>
        public bool[] SurfaceColliderIsLimb => _surfaceColliderIsLimb;

        /// <summary>現在有効な第 2 層コライダーの数。</summary>
        public int SurfaceColliderCount { get; private set; }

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
        /// 実際の形状は次の <see cref="TickGeometry"/> が反映する。
        /// </summary>
        public void RefitInPlace(ChaControl chaControl, SPCRSkirtConfig config)
        {
            if (!IsInitialized || chaControl == null) return;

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
        /// 毎フレーム 1 回だけ(pool 単位)C# 側のジオメトリ計算とプロキシ Transform 更新を行う。
        /// 続く各インスタンスの <c>SyncColliders</c> がこの結果hart を参照する。
        /// </summary>
        public void TickGeometry(ChaControl chaControl, SPCRSkirtConfig config)
        {
            TickGeometry(chaControl, config, Time.frameCount);
        }

        internal void TickGeometry(ChaControl chaControl, SPCRSkirtConfig config, int frameCount)
        {
            if (!IsInitialized || config == null) return;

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
        }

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
        /// </summary>
        public void SyncToInstance(
            SPCRJointDynamicsController controller,
            SPCRSkirtConfig config,
            BodyColliderPartMask groupMask,
            bool groupEnableSurfaceDeform,
            bool useHandArmOuterPusher,
            float collisionScale,
            bool buildSurface,
            ref Layer2ColliderSyncTiming timing,
            out int surfaceColliderCount)
        {
            surfaceColliderCount = 0;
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

            if (record)
            {
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                timing.L1Distribute += now - mark;
                mark = now;
            }

            if (!buildSurface) return;

            surfaceColliderCount = BuildSurfaceColliders(
                groupMask, disabledParts, globalL2, groupEnableSurfaceDeform,
                useHandArmOuterPusher, collisionScale);
            SurfaceColliderCount = surfaceColliderCount;

            if (record)
            {
                timing.SurfaceBuild += System.Diagnostics.Stopwatch.GetTimestamp() - mark;
                SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.SurfaceBuildCount);
            }
        }

        /// <summary>
        /// 第 2 層用コライダー配列を自グループ有効部位のみで再構築する。
        /// 床（Floor）部位は第 2 層には使わないため除外する。
        /// </summary>
        private int BuildSurfaceColliders(
            BodyColliderPartMask groupMask,
            BodyColliderPartMask disabledParts,
            bool globalL2,
            bool groupEnableSurfaceDeform,
            bool useHandArmOuterPusher,
            float collisionScale)
        {
            EnsureSurfaceCapacity();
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

                WriteSurfaceCollider(entry, state.TreatAsOuterPusher, collisionScale, ref count);
            }

            return count;
        }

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

        private void WriteSurfaceCollider(Entry entry, bool treatAsOuterPusher, float collisionScale, ref int writeIndex)
        {
            if (writeIndex >= _surfaceColliders.Length) return;

            _surfaceColliders[writeIndex] = BuildSurfaceColliderInfo(entry, treatAsOuterPusher, collisionScale);
            _surfaceColliderIsLimb[writeIndex] =
                treatAsOuterPusher ||
                entry.Part == BodyColliderPartMask.ThighL ||
                entry.Part == BodyColliderPartMask.ThighR ||
                entry.Part == BodyColliderPartMask.CalfL ||
                entry.Part == BodyColliderPartMask.CalfR;
            writeIndex++;
        }

        private void EnsureSurfaceCapacity()
        {
            int needed = _entries.Count;
            if (_surfaceColliders.Length != needed)
            {
                _surfaceColliders = new SurfaceColliderInfo[needed];
                _surfaceColliderIsLimb = new bool[needed];
            }
        }

        /// <summary>診断情報を追記する。</summary>
        public void AppendDiagnostics(StringBuilder sb, SPCRSkirtConfig config)
        {
            if (sb == null) return;
            sb.AppendLine($"    CharacterColliderPool: Entries={_entries.Count} SurfaceCount={SurfaceColliderCount} Summary=\"{LastFitSummary}\"");
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e == null) continue;
                sb.AppendLine($"      * [{i}] '{e.Name}' part={e.Part} outerPusher={e.IsOuterPusher} usable={e.Usable} hostActive={e.HostBoneActive} worldR={e.WorldRadius:F4} worldH={e.WorldHeight:F4}");
            }
        }

        public void Dispose()
        {
            DisposeCore(true);
        }

        private void DisposeCore(bool notifyManager)
        {
            _entries.Clear();
            AllProxies = new SPCRJointDynamicsCollider[0];
            SurfaceColliderCount = 0;
            _surfaceColliders = new SurfaceColliderInfo[0];
            _surfaceColliderIsLimb = new bool[0];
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
