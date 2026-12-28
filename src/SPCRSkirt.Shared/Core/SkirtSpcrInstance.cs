using System.Collections.Generic;
using System.Reflection;
using System.Text;
using SPCRSkirt.Collider;
using SPCRSkirt.Config;
using SPCRSkirt.Deform;
using SPCRSkirt.Timeline;
using SPCR;
using UnityEngine;

namespace SPCRSkirt.Core
{
    /// <summary>ボーンの初期ローカル姿勢（位置と回転）。再構築時に揺れた姿勢を基準長へ焼き込まないためのキャッシュに使う。</summary>
    public struct BoneLocalPose
    {
        /// <summary>ローカル位置。</summary>
        public Vector3 LocalPosition;
        /// <summary>ローカル回転。</summary>
        public Quaternion LocalRotation;
    }

    /// <summary>
    /// 検出済みスカートグループ 1 件分の SPCR 物理を実行するインスタンス。
    /// 元の DynamicBone の休止、ポイントの構築、L1 物理、L2 の Surface Deform、Weight Cleanup、Grab、FK 休止/復帰、
    /// および <see cref="Teardown"/> での復元までを受け持つ。
    /// </summary>
    public class SkirtSpcrInstance
    {
        /// <summary>このインスタンスを構築した時点の衣装世代。SMR の複製メッシュ貸し出しを照合するために使う。</summary>
        internal int OutfitGeneration { get; set; }
        /// <summary>所有キャラの Timeline の上書き値。設定を Controller へ反映するたびに合成する。null なら合成しない。</summary>
        internal SkirtTimelineOverrideState TimelineOverrides { get; set; }
        /// <summary>Rest 姿勢の採取時に基準値を保存する、キャラの体型ボーン。Build より前に設定する。</summary>
        internal List<Transform> BodyShapeBones { get; set; }
        private bool _retryMeshReservation;
        private bool _retryWeightReservation;
        /// <summary>複製メッシュの予約枠不足により、L2 デフォーマの構築を再試行する必要があるか。</summary>
        internal bool HasPendingMeshReservationRetry => !_tornDown && _retryMeshReservation;
        /// <summary>複製メッシュの予約枠不足により、Weight Cleanup の適用を再試行する必要があるか。</summary>
        internal bool HasPendingWeightReservationRetry => !_tornDown && _retryWeightReservation;
        /// <summary>L2 と Weight Cleanup のどちらかに、予約枠不足による再試行が残っているか。</summary>
        internal bool HasPendingReservationRetry => !_tornDown && (_retryMeshReservation || _retryWeightReservation);

        /// <summary>L2 デフォーマを構築できなかった SMR の名前と理由（診断用）。</summary>
        private struct SkippedSmrDiagnostic
        {
            /// <summary>SMR の GameObject 名。取得できない場合は "?"。</summary>
            public string SmrName;
            /// <summary>スキップ理由を表す識別文字列。</summary>
            public string Reason;
        }
        private static readonly MethodInfo DynamicBoneInitTransformsMethod =
            typeof(DynamicBone).GetMethod("InitTransforms", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo DynamicBoneParticlesField =
            typeof(DynamicBone).GetField("m_Particles", BindingFlags.Instance | BindingFlags.NonPublic);
        private static FieldInfo DynamicBoneParticleTransformField;

        /// <summary>リースレジストリを使わずに休止させた DynamicBone と、休止前の enabled 値。</summary>
        private struct SavedDynamicBoneState
        {
            /// <summary>休止させた DynamicBone。</summary>
            public DynamicBone Component;
            /// <summary>休止前の enabled 値。</summary>
            public bool OriginalEnabled;
        }

        /// <summary>1 つの DynamicBone が担当するサブツリーにだけ適用する m_Exclusions / m_notRolls。</summary>
        private sealed class DbBoneFilter
        {
            /// <summary>サブツリーごと除外するボーン（m_Exclusions 由来）。</summary>
            public readonly HashSet<Transform> Exclusions = new HashSet<Transform>();
            /// <summary>ポイントを作らずに通過するボーンの候補（m_notRolls 由来）。</summary>
            public readonly HashSet<Transform> NotRolls = new HashSet<Transform>();
        }

        /// <summary>Unity の Transform 階層を、純 C# のチェーン構築ロジックへ渡すためのアダプタ。</summary>
        private struct TransformChainHierarchy : ISkirtBoneHierarchy<Transform>
        {
            /// <summary>このチェーンを担当する DynamicBone のフィルタ。</summary>
            public DbBoneFilter Filter;
            /// <summary>読み取り可能なメッシュで実際にウェイトを持つボーン。</summary>
            public HashSet<Transform> ReadableWeightedBones;
            /// <summary>読み取り可能なウェイト情報が 1 件でもあるか。</summary>
            public bool HasReadableWeightInfo;

            /// <summary>ノードが null、または破棄済みか。</summary>
            public bool IsNull(Transform node) { return node == null; }
            /// <summary>子の数を返す。null の場合は 0。</summary>
            public int GetChildCount(Transform node) { return node != null ? node.childCount : 0; }
            /// <summary>指定した番号の子を返す。</summary>
            public Transform GetChild(Transform node, int index) { return node.GetChild(index); }
            /// <summary>m_Exclusions による除外対象か。</summary>
            public bool IsExcluded(Transform node) { return Filter != null && Filter.Exclusions.Contains(node); }
            /// <summary>m_notRolls に含まれるか。</summary>
            public bool IsNotRoll(Transform node) { return Filter != null && Filter.NotRolls.Contains(node); }
            /// <summary>読み取り可能なウェイト情報の上で、実際にウェイトを持つボーンか。</summary>
            public bool HasReadableBoneWeight(Transform node)
            {
                return HasReadableWeightInfo && ReadableWeightedBones != null && ReadableWeightedBones.Contains(node);
            }
        }

        /// <summary>検出グループの識別子。Controller 名や診断にも使う。</summary>
        public string GroupId { get; private set; }
        /// <summary>代表スロットのキー。</summary>
        public string SlotKey { get; private set; }
        /// <summary>このインスタンスが受け持つ全スロットのキー（重複なし。代表スロットを含む）。</summary>
        public IList<string> SlotKeys => _slotKeys;
        /// <summary>スロットに指定された最大深度。2 未満は未指定を表し、深度を自動で決める。</summary>
        public int EffectiveMaxDepth { get; private set; }

        /// <summary>所属する物理グループの安定識別子（"skirt" / "grp_1" 等）。</summary>
        public string PhysicsGroupId { get; private set; } = PhysicsGroupIds.Default;

        /// <summary>ボーンクローン（DetachedSlotHandle）を持つインスタンスか。FK 一時復元・Teardown 張り戻し判定用。</summary>
        public bool HasDetachedBones => _detachedHandle != null;
        /// <summary>このスロット専用の個別物理（内部 Detach）を使うか。Timeline / GCT 共通物理 setter のスキップ判定用。</summary>
        public bool UsesCustomSlotPhysics { get; private set; }
        /// <summary>スロットの種別（系統 A の共有ボディスカート、または系統 B の独立スロット）。</summary>
        public SkirtSlotKind Kind { get; private set; }
        /// <summary>取り付け先の部位分類。</summary>
        public SkirtAttachRegion AttachRegion { get; private set; }
        /// <summary>チェーンの並びから、Ring（環状）と自動判定されたか。</summary>
        public bool AutoIsLoop { get; private set; }
        /// <summary>標準のスカートボーンを使うグループか。</summary>
        public bool IsStandardSkirt { get; private set; }
        /// <summary>チェーンの放射ソート結果の要約（診断用）。</summary>
        public string RadialSortSummary { get; private set; } = string.Empty;
        /// <summary>L1 物理を実行する SPCR コントローラ。構築前と Teardown 後は null。</summary>
        public SPCRJointDynamicsController Controller { get; private set; }
        /// <summary>構築済みポイントの数。</summary>
        public int PointCount => Controller != null && Controller.PointTbl != null ? Controller.PointTbl.Length : 0;
        /// <summary>有効な拘束の数。</summary>
        public int ConstraintCount => Controller != null ? Controller.ActiveConstraintCount : 0;
        /// <summary>ブリッジ経由で使うコライダーの数。</summary>
        public int ColliderCount => _colliderBridge.BridgedCount;
        /// <summary>AutoTrimUnweightedTail により、ポイント化しなかった末端ボーンの数。</summary>
        public int TrimmedBoneCount { get; private set; }
        /// <summary>元の階層と構築後のポイントツリーの分岐集計（診断用）。</summary>
        internal SkirtBranchCounts Branches { get; private set; }
        /// <summary>m_notRolls により、ポイント化せずに通過したボーンの数。</summary>
        public int NotRollsSkippedCount { get; private set; }
        /// <summary>チェーンごとの構築深度をカンマ区切りで並べた文字列（診断用）。</summary>
        public string ChainDepthSummary { get; private set; } = string.Empty;

        /// <summary>今回の Build で実際に適用された最大深度（全チェーンの builtPointDepth 最大値）。ビルド失敗・Teardown 時は 0。</summary>
        public int MaxBuiltDepth { get; private set; }

        /// <summary>チェーン数（1 本鎖の判定に使用）。</summary>
        public int ChainCount => _group != null && _group.RootChainTransforms != null
            ? _group.RootChainTransforms.Count
            : 0;

        private static readonly DbBoneFilter EmptyBoneFilter = new DbBoneFilter();

        private GameObject _controllerGo;
        private readonly ColliderBridge _colliderBridge = new ColliderBridge();
        private readonly List<SPCRJointDynamicsPoint> _addedPoints = new List<SPCRJointDynamicsPoint>();
        private readonly List<SavedDynamicBoneState> _savedDynamicBones = new List<SavedDynamicBoneState>();
        private readonly List<DynamicBone> _leasedDynamicBones = new List<DynamicBone>();
        private SkirtSharedDbLeaseRegistry<DynamicBone> _dbLeaseRegistry;
        private readonly List<string> _slotKeys = new List<string>();
        private DetachedSlotHandle _detachedHandle;
        private SPCRSkirtConfig _effectiveConfig;
        private PhysicsGroupConfig _groupConfig;
        private bool _tornDown = false;
        private bool _pausedForFk = false;
        private bool _hasPendingFkConfig = false;
        /// <summary>Studio の FK により一時停止中か。</summary>
        public bool IsPausedForFk => _pausedForFk;
        /// <summary><see cref="Teardown"/> 済みか。解体後のインスタンスは再利用しない。</summary>
        public bool IsTornDown => _tornDown;
        private ChaControl _chaControl;
        private DetectedSkirtGroup _group;
        private bool _baseEnableSurfaceDeform;
        private bool _appliedGroupEnableSurfaceDeform = true;
        private bool _initialSettleRan;
        private bool _deformersBuiltForCurrentConfig;
        private bool _disposingAllDeformers;
        private readonly List<SkirtMeshDeformer> _deformers = new List<SkirtMeshDeformer>();
        private readonly List<SkirtSurfaceDeformManager.Registration> _deformerRegistrations =
            new List<SkirtSurfaceDeformManager.Registration>();
        private readonly List<SkippedSmrDiagnostic> _skippedDeformerRecords = new List<SkippedSmrDiagnostic>();
        private int[][] _grabChains;
        private readonly Dictionary<Transform, int> _pointNormalizedDepths = new Dictionary<Transform, int>();
        private readonly Dictionary<Transform, int> _movableBoneDepths = new Dictionary<Transform, int>();
        private readonly HashSet<Transform> _movableBones = new HashSet<Transform>();
        private readonly HashSet<Transform> _fixedRootBones = new HashSet<Transform>();
        private readonly List<SkirtMeshWeightCleaner> _weightCleaners = new List<SkirtMeshWeightCleaner>();
        private float _appliedWeightCleanupStrength = float.NaN;
        /// <summary>物理で動くボーン。構築後は、可動ポイント配下の子孫ボーンも含む。</summary>
        public HashSet<Transform> MovableBones => _movableBones;
        /// <summary>チェーンの根として固定するボーン。</summary>
        public HashSet<Transform> FixedRootBones => _fixedRootBones;

        private readonly bool[] _grabSlotApplied = new bool[SPCRSkirtConfig.MaxGrabSlots];
        private readonly bool[] _grabAutoLocked = new bool[SPCRSkirtConfig.MaxGrabSlots];
        private readonly int[] _grabAutoLockedPoint = new int[SPCRSkirtConfig.MaxGrabSlots];
        /// <summary>
        /// Grab スロットの現在の割り当て。L1 で解決した結果を L2 へ渡すときに使う。
        /// Point はポイント番号、TargetId は目標の識別番号、Hand は自キャラの手を表すビット、Weight は固定の強さ、
        /// Sharpness は L2 の尖り具合、Explicit はチェーンを明示指定したかを表す。
        /// </summary>
        private struct GrabBinding
        {
            public int Point, TargetId, Hand;
            public float Weight, Sharpness;
            public bool Explicit;
        }
        private readonly GrabBinding[] _bindings = new GrabBinding[SPCRSkirtConfig.MaxGrabSlots];
        private int _lastGrabGeneration;
        private float[] _initialChainAnglesRad;
        private bool[] _initialChainAnglesValid;

        /// <summary>構築済みチェーンの各ポイント位置を、純 C# の Grab 計算へ渡すアダプタ。</summary>
        private struct BuiltChainPointSource : ISkirtGrabChainPointSource
        {
            /// <summary>チェーンごとの、根から先端へ並べたポイント番号。</summary>
            public int[][] Chains;
            /// <summary>ポイント番号から実体を引く表。</summary>
            public SPCRJointDynamicsPoint[] PointTbl;

            /// <summary>チェーンのポイント数を返す。範囲外や未構築の場合は 0。</summary>
            public int GetChainPathLength(int chainIndex)
            {
                if (Chains == null || chainIndex < 0 || chainIndex >= Chains.Length) return 0;
                var path = Chains[chainIndex];
                return path != null ? path.Length : 0;
            }

            /// <summary>チェーン上の指定位置にあるポイントのワールド座標を取得する。無効な番号や破棄済みのポイントでは false。</summary>
            public bool TryGetChainPointWorldPosition(int chainIndex, int depthIndex, out float wx, out float wy, out float wz)
            {
                wx = 0f;
                wy = 0f;
                wz = 0f;
                if (Chains == null || PointTbl == null || chainIndex < 0 || chainIndex >= Chains.Length)
                    return false;
                var path = Chains[chainIndex];
                if (path == null || depthIndex < 0 || depthIndex >= path.Length) return false;
                int ptIdx = path[depthIndex];
                if (ptIdx < 0 || ptIdx >= PointTbl.Length) return false;
                var pt = PointTbl[ptIdx];
                if (pt == null || pt.transform == null) return false;
                Vector3 p = pt.transform.position;
                wx = p.x;
                wy = p.y;
                wz = p.z;
                return true;
            }
        }

        /// <summary>所属スロットの集合から決まる代表元キー。複数スロットを連結した場合は、全キーを順序固定で連結した値になる。</summary>
        public string OriginSlotKey { get; private set; } = string.Empty;
        /// <summary>Grab の対象になる構築済みチェーンの数。</summary>
        public int GrabChainCount => _grabChains != null ? _grabChains.Length : 0;
        /// <summary>腰ローカルの初期チェーン偏角を算出できたか。</summary>
        public bool HasValidInitialChainAngles { get; private set; }
        /// <summary>初期チェーン偏角の算出に使った深度。未算出の場合は -1。</summary>
        public int InitialChainAngleDepth { get; private set; } = -1;

        /// <summary>指定スロットをこのインスタンスが受け持っているか。</summary>
        public bool ContainsSlotKey(string slotKey)
        {
            if (string.IsNullOrEmpty(slotKey)) return false;
            if (string.Equals(SlotKey, slotKey, System.StringComparison.Ordinal)) return true;
            for (int i = 0; i < _slotKeys.Count; i++)
            {
                if (string.Equals(_slotKeys[i], slotKey, System.StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>R04: Build 開始前に DetachedSlotHandle の所有権を安全に引き取る。</summary>
        internal void AdoptDetachedHandle(DetachedSlotHandle handle)
        {
            if (handle != null) _detachedHandle = handle;
        }

        /// <summary>
        /// 検出グループから L1 物理を構築して起動する。
        /// 所有する DynamicBone を休止し、初期姿勢へ戻してからポイントと拘束を作る。途中で失敗した場合は <see cref="Teardown"/> で復元する。
        /// </summary>
        /// <param name="chaControl">対象キャラ。</param>
        /// <param name="group">構築元の検出グループ。チェーン順や Ring 判定は再ソート結果で更新される。</param>
        /// <param name="config">キャラ共通の設定。</param>
        /// <param name="pool">キャラ単位で共有するコライダープール。null の場合はコライダーなしで構築する。</param>
        /// <param name="initialPoseCache">DynamicBone が初期姿勢を管理しないボーンのローカル姿勢キャッシュ。</param>
        /// <param name="deferMeshLayer">true の場合は L2 の構築、コライダー同期、初回 Settle を行わず、呼び出し側に任せる。</param>
        /// <param name="dbLeaseRegistry">DynamicBone の停止と復元を複数インスタンスで共有管理するレジストリ。null の場合は個別に保存する。</param>
        /// <param name="sharedWaistBone">Grab の偏角計算に使うキャラ共通の腰ボーン。null の場合はキャラから解決する。</param>
        /// <param name="resetRestDeltaTime">起動時に、未処理の残り時間を 0 にするか。</param>
        /// <param name="deferInitialSettle">初回 Settle を呼び出し側に任せるか。</param>
        /// <returns>物理を起動できた場合は true。</returns>
        public bool Build(
            ChaControl chaControl,
            DetectedSkirtGroup group,
            SPCRSkirtConfig config,
            CharacterColliderPool pool,
            Dictionary<Transform, BoneLocalPose> initialPoseCache = null,
            bool deferMeshLayer = false,
            SkirtSharedDbLeaseRegistry<DynamicBone> dbLeaseRegistry = null,
            Transform sharedWaistBone = null,
            bool resetRestDeltaTime = false,
            bool deferInitialSettle = false)
        {
            _chaControl = chaControl;
            _group = group;
            _dbLeaseRegistry = dbLeaseRegistry;
            _baseEnableSurfaceDeform = config != null && config.EnableSurfaceDeform;
            _initialSettleRan = false;
            if (group != null && group.DetachedHandle != null) _detachedHandle = group.DetachedHandle;
            _pausedForFk = false;
            _hasPendingFkConfig = false;
            _pointNormalizedDepths.Clear();
            _movableBoneDepths.Clear();
            _movableBones.Clear();
            _fixedRootBones.Clear();
            TrimmedBoneCount = 0;
            Branches = default;
            NotRollsSkippedCount = 0;
            ChainDepthSummary = string.Empty;
            GroupId = group.GroupId;
            SlotKey = group.SlotKey;
            _slotKeys.Clear();
            if (group.SlotKeys != null)
            {
                for (int i = 0; i < group.SlotKeys.Count; i++)
                {
                    if (!string.IsNullOrEmpty(group.SlotKeys[i]) && !_slotKeys.Contains(group.SlotKeys[i]))
                        _slotKeys.Add(group.SlotKeys[i]);
                }
            }
            if (!string.IsNullOrEmpty(SlotKey) && !_slotKeys.Contains(SlotKey))
                _slotKeys.Add(SlotKey);
            OriginSlotKey = SkirtGrabMath.BuildOriginSlotKey(_slotKeys, SlotKey);
            EffectiveMaxDepth = group.ExplicitMaxDepth;
            PhysicsGroupId = string.IsNullOrEmpty(group.PhysicsGroupId)
                ? PhysicsGroupIds.Default
                : group.PhysicsGroupId;
            AutoIsLoop = group.AutoIsLoop;
            IsStandardSkirt = group.IsStandardSkirt;
            Kind = group.Kind;
            AttachRegion = group.AttachRegion;
            RadialSortSummary = group.RadialSortSummary ?? string.Empty;
            _groupConfig = config != null ? config.FindGroup(PhysicsGroupId) : null;
            _appliedGroupEnableSurfaceDeform = _groupConfig != null
                ? _groupConfig.EnableSurfaceDeform
                : _baseEnableSurfaceDeform;
            _effectiveConfig = ResolveEffectiveConfig(config, PhysicsGroupId);

            UsesCustomSlotPhysics = _groupConfig != null && _groupConfig.CustomPhysics != null;

            // B2 / B3: 停止・復元・FK 再停止の所有権は OwnedDynamicBones のみに限定する（保護集合の DB は決して止めない）。
            var ownedList = group.HasExplicitOwnedDynamicBones ? group.OwnedDynamicBones : group.SourceDynamicBones;
            if (ownedList != null)
            {
                for (int i = 0; i < ownedList.Count; i++)
                {
                    var db = ownedList[i];
                    if (db == null) continue;
                    if (_dbLeaseRegistry != null)
                    {
                        if (_dbLeaseRegistry.Acquire(db))
                        {
                            _leasedDynamicBones.Add(db);
                        }
                    }
                    else
                    {
                        _savedDynamicBones.Add(new SavedDynamicBoneState
                        {
                            Component = db,
                            OriginalEnabled = db.enabled
                        });
                        db.enabled = false;
                    }
                }
            }

            // R03 / B4: フィルタ参照は SourceDynamicBones から構築し、複製骨の場合は origToClone で複製側 Transform へ変換する。
            var origToClone = group.DetachedHandle != null ? group.DetachedHandle.OrigToClone : null;
            var unionFilter = new DbBoneFilter();
            var filterByDb = new Dictionary<DynamicBone, DbBoneFilter>();
            if (group.SourceDynamicBones != null)
            {
                for (int i = 0; i < group.SourceDynamicBones.Count; i++)
                {
                    var db = group.SourceDynamicBones[i];
                    if (db == null || filterByDb.ContainsKey(db)) continue;

                    var filter = new DbBoneFilter();
                    var translatedEx = SkirtDetectionMergeLogic.TranslateFilterSet(db.m_Exclusions, origToClone);
                    foreach (var ex in translatedEx)
                    {
                        filter.Exclusions.Add(ex);
                        unionFilter.Exclusions.Add(ex);
                    }
                    var translatedNr = SkirtDetectionMergeLogic.TranslateFilterSet(db.m_notRolls, origToClone);
                    foreach (var nr in translatedNr)
                    {
                        filter.NotRolls.Add(nr);
                        unionFilter.NotRolls.Add(nr);
                    }
                    filterByDb[db] = filter;
                }
            }

            // SPCR の基準長を取得する前（ソートより前）に、初期姿勢またはバインド姿勢のローカル姿勢へ戻す。
            // アニメーション中に再構築しても、揺れたボーンの姿勢を基準長の拘束へ焼き込まないため。
            RestoreInitialBonePoses(group, unionFilter.Exclusions, unionFilter.NotRolls, initialPoseCache);
            if (group.RootChainTransforms.Count >= 2 && group.RootBone != null)
            {
                // B4: 再ソート前にも決定論的全順序へ揃えてから放射ソートへ渡す。
                SkirtDetectionMergeLogic.SortByOrderKey(group.RootChainTransforms, SkirtDetector.BuildTransformOrderKey);
                SkirtDetector.SortChainsRadially(group.RootChainTransforms, group.RootBone, out bool refreshedAutoLoop, out string refreshedSummary);
                group.AutoIsLoop = refreshedAutoLoop;
                AutoIsLoop = refreshedAutoLoop;
                group.RadialSortSummary = refreshedSummary;
                RadialSortSummary = refreshedSummary;
            }

            // スカートボーン上に SPCRJointDynamicsPoint の階層を構築する。
            HashSet<Transform> readableWeightedBones = null;
            HashSet<Transform> fallbackBoundBones = null;
            bool hasReadableWeightInfo = false;
            bool hasAnyBoneBinding = false;
            bool shouldCollectWeights = _effectiveConfig.AutoTrimUnweightedTail ||
                                        (unionFilter.NotRolls.Count > 0 && EffectiveMaxDepth < 2);
            if (shouldCollectWeights)
            {
                var weightRenderers = new List<SkinnedMeshRenderer>(8);
                CollectDeformRenderers(group, weightRenderers);
                CollectWeightedBonesFromRenderers(
                    weightRenderers,
                    out readableWeightedBones,
                    out fallbackBoundBones,
                    out hasReadableWeightInfo,
                    out hasAnyBoneBinding);
            }

            int rootChainCount = group.RootChainTransforms.Count;
            var chainFilters = new DbBoneFilter[rootChainCount];
            var chainReadableDeepest = new int[rootChainCount];
            var chainEffectiveDeepest = new int[rootChainCount];
            for (int i = 0; i < rootChainCount; i++)
            {
                var rootTr = group.RootChainTransforms[i];
                if (rootTr == null)
                {
                    chainReadableDeepest[i] = -1;
                    chainEffectiveDeepest[i] = -1;
                    continue;
                }

                // R03 / B4: 原根に対して「根完全一致 → 最近祖先 → 決定論的固定順位」で担当 DB フィルタを選ぶ。
                Transform origRoot = rootTr;
                if (group.DetachedHandle != null && group.DetachedHandle.TryGetOriginalBone(rootTr, out var mappedOrig))
                {
                    origRoot = mappedOrig;
                }
                var filter = ResolveChainFilter(origRoot, group.SourceDynamicBones, filterByDb);
                chainFilters[i] = filter;

                int rDeep = hasReadableWeightInfo && readableWeightedBones != null
                    ? FindDeepestWeightedDepth(rootTr, 0, filter.Exclusions, new HashSet<Transform>(), readableWeightedBones)
                    : -1;
                int fDeep = hasAnyBoneBinding && fallbackBoundBones != null
                    ? FindDeepestWeightedDepth(rootTr, 0, filter.Exclusions, new HashSet<Transform>(), fallbackBoundBones)
                    : -1;
                chainReadableDeepest[i] = rDeep;
                chainEffectiveDeepest[i] = rDeep >= 0 ? rDeep : fDeep;
            }

            bool useUniformGroupDepth = SkirtChainBuildLogic.ShouldUseUniformGroupDepth(group.Kind, group.AutoIsLoop);
            int groupReadableDeepest = SkirtChainBuildLogic.ComputeGroupDeepestWeightedDepth(chainReadableDeepest);
            int groupEffectiveDeepest = SkirtChainBuildLogic.ComputeGroupDeepestWeightedDepth(chainEffectiveDeepest);

            var rootPoints = new List<SPCRJointDynamicsPoint>();
            var visitedBones = new HashSet<Transform>();
            var actualPassThroughBones = new HashSet<Transform>();
            var stepsScratch = new List<SkirtBuiltPointStep<Transform>>(16);
            var branches = new SkirtBranchCounts();
            var depthSummarySb = new StringBuilder(32);
            float clampedPointRadius = Mathf.Max(0f, _effectiveConfig.PointRadius);
            int trimmedCount = 0;
            int notRollsSkippedCount = 0;
            int maxBuiltDepth = 0;

            for (int i = 0; i < rootChainCount; i++)
            {
                var rootTr = group.RootChainTransforms[i];
                if (rootTr == null) continue;

                var filter = chainFilters[i];
                int maxAllowedDepth = SkirtChainBuildLogic.ResolveChainMaxAllowedDepth(
                    EffectiveMaxDepth,
                    _effectiveConfig.AutoTrimUnweightedTail,
                    useUniformGroupDepth,
                    chainEffectiveDeepest[i],
                    groupEffectiveDeepest);
                bool chainHasReadableWeightInfo = SkirtChainBuildLogic.ResolveChainHasReadableWeightInfo(
                    hasReadableWeightInfo,
                    useUniformGroupDepth,
                    chainReadableDeepest[i],
                    groupReadableDeepest);

                var hierarchy = new TransformChainHierarchy
                {
                    Filter = filter,
                    ReadableWeightedBones = readableWeightedBones,
                    HasReadableWeightInfo = hasReadableWeightInfo
                };

                stepsScratch.Clear();
                int builtPointDepth;
                SkirtChainBuildLogic.TraverseChainTree(
                    rootTr,
                    maxAllowedDepth,
                    EffectiveMaxDepth,
                    _effectiveConfig.AutoTrimUnweightedTail,
                    chainHasReadableWeightInfo,
                    ref hierarchy,
                    visitedBones,
                    stepsScratch,
                    actualPassThroughBones,
                    ref trimmedCount,
                    ref notRollsSkippedCount,
                    out builtPointDepth);

                for (int s = 0; s < stepsScratch.Count; s++)
                {
                    var step = stepsScratch[s];
                    branches.Add(step);
                    var bone = step.Node;
                    var pt = bone.GetComponent<SPCRJointDynamicsPoint>();
                    if (pt == null)
                    {
                        pt = bone.gameObject.AddComponent<SPCRJointDynamicsPoint>();
                        _addedPoints.Add(pt);
                    }

                    bool isRoot = step.ParentStepIndex < 0;
                    if (isRoot) rootPoints.Add(pt);
                    pt._IsFixed = isRoot;
                    pt._PointRadius = clampedPointRadius;
                    pt._ForceChildPoint = null;

                    int normalizedDepth = step.PointDepth - 1;
                    if (!_pointNormalizedDepths.ContainsKey(bone))
                    {
                        _pointNormalizedDepths[bone] = normalizedDepth;
                        if (isRoot)
                        {
                            _fixedRootBones.Add(bone);
                        }
                        else
                        {
                            _movableBones.Add(bone);
                            _movableBoneDepths[bone] = System.Math.Max(1, normalizedDepth);
                        }
                    }
                }

                if (depthSummarySb.Length > 0) depthSummarySb.Append(',');
                depthSummarySb.Append(builtPointDepth);
                if (builtPointDepth > maxBuiltDepth) maxBuiltDepth = builtPointDepth;
            }
            TrimmedBoneCount = trimmedCount;
            Branches = branches;
            NotRollsSkippedCount = notRollsSkippedCount;
            ChainDepthSummary = depthSummarySb.ToString();
            MaxBuiltDepth = maxBuiltDepth;

            if (rootPoints.Count < 2)
            {
                // 1 本鎖（手動登録解禁・N4 反映）は 1 点でも許可する。
                if (!IsSingleChainAllowed(rootPoints.Count))
                {
                    Teardown(true);
                    return false;
                }
            }

            // 上半身・頭に付く独立グループ: BodyMesh モードには頭・首・胸上部のコライダーが存在しないため、
            // 元の DynamicBoneCollider を優先し、Settle が太ももを基準に持ち上げる（unbury）処理も止める。
            bool isUpperAttach = Kind != SkirtSlotKind.SharedBodySkirt &&
                                 (AttachRegion == SkirtAttachRegion.Head || AttachRegion == SkirtAttachRegion.UpperBody);

            // 共有プール（全 23 部位・固定インデックス順）を全インスタンスへ丸ごと登録する。
            // SPCRJointDynamicsJob は Initialize 時に固定長配列を捕捉するため、
            // グループごとに配列長を変えてはならない（R2 / B1 解消）。
            var colliderProxies = pool != null ? pool.AllProxies : new SPCRJointDynamicsCollider[0];
            _colliderBridge.AttachPool(pool);

            _controllerGo = new GameObject("SPCR_SkirtCtrl_" + GroupId);
            _controllerGo.SetActive(false);
            _controllerGo.transform.SetParent(chaControl.transform, false);

            Controller = _controllerGo.AddComponent<SPCRJointDynamicsController>();
            Controller._DeferAutoInitialize = true;
            Controller.Name = GroupId;
            Controller._RootTransform = group.RootBone != null ? group.RootBone : chaControl.transform;
            Controller._RootPointTbl = rootPoints.ToArray();
            Controller._ColliderTbl = colliderProxies;
            Controller._PassThroughBones = actualPassThroughBones.Count > 0 ? actualPassThroughBones : null;
            Controller._DisableSettleUnbury = isUpperAttach;

            // 1 本鎖は横拘束・SurfaceFace・RingAntiTwist・_IsLoopRootPoints を強制 OFF にする。
            // 判定は純 C# コア（SkirtGroupLogic.ResolveChainConstraintFlags）へ委譲する。
            bool singleChain = IsSingleChainAllowed(rootPoints.Count);
            var chainFlags = SkirtGroupLogic.ResolveChainConstraintFlags(singleChain ? 1 : rootPoints.Count);
            if (chainFlags.DisableHorizontal)
            {
                _effectiveConfig.IsComputeStructuralHorizontal = false;
                _effectiveConfig.IsComputeBendingHorizontal = false;
                _effectiveConfig.IsComputeShear = false;
            }
            if (chainFlags.DisableRingAntiTwist)
            {
                _effectiveConfig.RingAntiTwist = 0f;
            }

            var groupMask = _groupConfig != null ? _groupConfig.ColliderMask : BodyColliderPartMask.None;
            bool groupEnableSurfaceDeform = _groupConfig != null && _groupConfig.EnableSurfaceDeform;
            bool useHandArmOuterPusher = _groupConfig == null || _groupConfig.UseHandArmOuterPusher;

            bool resolvedLoop = singleChain ? false : _effectiveConfig.ResolveIsLoop(group.AutoIsLoop);
            _effectiveConfig.ApplyTo(Controller, resolvedLoop, _groupConfig != null ? _groupConfig.MovableLimitRadius : -1f);
            ComposeTimelineBeforeInit();

            // グループの実行順（0=Default / 1=AfterDefault）を反映する。
            if (_groupConfig != null && _groupConfig.ExecutionOrder == 1)
            {
                Controller.ExecutionOrder = SPCRJointDynamicsController.eExecutionOrder.AfterDefault;
            }
            else
            {
                Controller.ExecutionOrder = SPCRJointDynamicsController.eExecutionOrder.Default;
            }

            AssignRestBaselineBones();
            Controller.UpdateJointConnection();
            if (Controller.PointTbl != null)
            {
                float limitRadius = _groupConfig != null && _groupConfig.MovableLimitRadius >= 0f
                    ? _groupConfig.MovableLimitRadius
                    : -1f;
                for (int i = 0; i < Controller.PointTbl.Length; i++)
                {
                    if (Controller.PointTbl[i] != null)
                    {
                        Controller.PointTbl[i]._MovableLimitRadius = limitRadius;
                    }
                }
            }
            BuildGrabChainMap(sharedWaistBone);
            // P2-07: FK 解除由来の Build では AutoSettleOnInit の有無と独立に残時間を 0 にする。
            Controller.ActivateRuntime(resetRestDeltaTime);

            if (!Controller.IsJobInitialized || !Controller.IsRuntimeActive || !Controller.isActiveAndEnabled)
            {
                Teardown(true);
                return false;
            }

            BuildMovableDescendants();

            if (deferMeshLayer)
            {
                // P1-9 / 1B-#1: deferMeshLayer == true では呼出側が全優先度の RebuildDeformers を確定した後に
                // 最終 SyncColliders -> TryRunInitialSettle を実行する契約。ここでは Initial Settle を先行実行しない。
                return true;
            }

            CompleteInitialBuildAfterMeshLayer(_effectiveConfig, _pausedForFk, deferInitialSettle);
            return true;
        }

        /// <summary>L1 の構築後に L2 デフォーマの構築とコライダー同期を行い、必要なら初回 Settle を実行する。</summary>
        /// <param name="config">キャラ共通の設定。</param>
        /// <param name="isFkActive">Studio の FK が有効か。有効な間は初回 Settle を行わない。</param>
        /// <param name="deferInitialSettle">初回 Settle を呼び出し側に任せるか。</param>
        internal void CompleteInitialBuildAfterMeshLayer(
            SPCRSkirtConfig config,
            bool isFkActive,
            bool deferInitialSettle = false)
        {
            if (_tornDown) return;
            var cfg = _effectiveConfig ?? config;
            RebuildDeformers(_chaControl, _group, cfg);
            SyncColliders(config ?? cfg);
            if (!deferInitialSettle)
            {
                TryRunInitialSettle(isFkActive);
            }
        }

        /// <summary>構築後の初回 Settle を、条件を満たす場合に 1 回だけ実行する。</summary>
        /// <param name="isFkActive">Studio の FK が有効か。</param>
        /// <returns>今回の呼び出しで Settle を実行した場合は true。</returns>
        internal bool TryRunInitialSettle(bool isFkActive)
        {
            if (_initialSettleRan) return false;
            bool autoSettle = _effectiveConfig != null && _effectiveConfig.AutoSettleOnInit;
            if (!SkirtLayer2Diagnostics.ShouldRunInitialSettle(
                    Controller != null && Controller.IsJobInitialized && Controller.IsRuntimeActive,
                    _tornDown,
                    isFkActive,
                    _pausedForFk,
                    autoSettle))
            {
                return false;
            }
            _initialSettleRan = true;
            Controller.SettlePhysics(-1, L1Reason.Initial);
            return true;
        }

        /// <summary>可動ポイント配下のポイント化されていない子孫も可動ボーンに加え、Weight Cleanup 用の深度を割り当てる。</summary>
        private void BuildMovableDescendants()
        {
            var points = new List<Transform>(_movableBones);
            for (int i = 0; i < points.Count; i++)
                AddMovableDescendants(points[i], _movableBoneDepths[points[i]]);
        }

        /// <summary>子孫を再帰的に可動ボーンへ加える。ポイント化済みならその深度を、それ以外は親の深度 + 1 を使う。別チェーンの固定根では打ち切る。</summary>
        private void AddMovableDescendants(Transform bone, int depth)
        {
            for (int i = 0; i < bone.childCount; i++)
            {
                var child = bone.GetChild(i);
                if (_fixedRootBones.Contains(child)) continue;
                int pointDepth;
                int childDepth = _pointNormalizedDepths.TryGetValue(child, out pointDepth) ? pointDepth : depth + 1;
                _movableBones.Add(child);
                _movableBoneDepths[child] = System.Math.Max(1, childDepth);
                AddMovableDescendants(child, childDepth);
            }
        }

        /// <summary>
        /// 1 本鎖を許可するか。1 本鎖はグループへ手動登録された場合のみ許可し、
        /// 横拘束系・SurfaceFace・RingAntiTwist・_IsLoopRootPoints は強制 OFF となる。
        /// </summary>
        private bool IsSingleChainAllowed(int rootPointCount)
        {
            if (rootPointCount >= 2) return false;
            if (rootPointCount < 1) return false;
            // 明示的にグループへ登録された 1 本鎖のみ許可する（未所属スロットはそもそも検出されない）。
            return _groupConfig != null && !string.IsNullOrEmpty(_groupConfig.GroupId);
        }

        /// <summary>ポイント化したボーンと、根を 0 とする深度の対応。</summary>
        public Dictionary<Transform, int> BonePointDepth => _pointNormalizedDepths;
        /// <summary>同じ SMR を取り合うときの優先度。大きいほど優先する。</summary>
        public int DeformerPriority => GetDeformerPriority(_group);

        /// <summary>現在の実効設定で L2 デフォーマを作り直し、コライダーを同期する。</summary>
        public void RebuildDeformers()
        {
            if (_tornDown) return;
            RebuildDeformers(_chaControl, _group, _effectiveConfig);
            SyncColliders(_effectiveConfig);
        }

        /// <summary>L2 デフォーマだけを作り直す。コライダー同期は、全優先度の再構築後に呼び出し側が行う。</summary>
        internal void RebuildDeformersCore()
        {
            if (_tornDown) return;
            RebuildDeformers(_chaControl, _group, _effectiveConfig);
        }

        /// <summary>Weight Cleanup の再適用が必要か。未適用、予約枠不足による保留、強度の変更のいずれかで true。</summary>
        /// <param name="next">所属グループの確定済みの強度。</param>
        public bool HasPendingWeightCleanupChange(float next)
        {
            if (_tornDown) return false;
            if (float.IsNaN(_appliedWeightCleanupStrength) || _retryWeightReservation) return true;
            return GctValueGate.FloatChanged(_appliedWeightCleanupStrength, next);
        }

        /// <summary>
        /// このグループの SMR に Weight Cleanup を適用する。強度が 0 以下なら、適用済みの分を解除する。
        /// SMR 単位で例外を隔離し、対象から外れた SMR の適用も解除する。
        /// </summary>
        /// <param name="allCharaSkirtBones">キャラ全体のスカートボーン。このグループで動かさない分は固定側として扱い、ウェイト削減の対象から守る。</param>
        /// <param name="objBodyBone">体ボーンの根。</param>
        /// <param name="strength">強度。0 以下で解除する。</param>
        /// <returns>1 件以上の SMR に適用できた場合は true。</returns>
        public bool ApplyWeightCleanup(
            HashSet<Transform> allCharaSkirtBones,
            GameObject objBodyBone,
            float strength)
        {
            if (_tornDown || Controller == null || _group == null) return false;
            _appliedWeightCleanupStrength = strength;
            _retryWeightReservation = false;
            if (strength <= 0f)
            {
                DisposeWeightCleaners();
                return false;
            }

            var protectedSister = new HashSet<Transform>(_fixedRootBones);
            if (allCharaSkirtBones != null)
            {
                foreach (var t in allCharaSkirtBones)
                {
                    if (t != null) protectedSister.Add(t);
                }
            }

            var renderers = new List<SkinnedMeshRenderer>(8);
            CollectDeformRenderers(_group, renderers);
            for (int i = _weightCleaners.Count - 1; i >= 0; i--)
                if (!renderers.Contains(_weightCleaners[i].Renderer))
                {
                    DisposeCleaner(_weightCleaners[i]);
                    _weightCleaners.RemoveAt(i);
                }
            int priority = GetDeformerPriority(_group);
            bool anyApplied = false;
            for (int i = 0; i < renderers.Count; i++)
            {
                var smr = renderers[i];
                if (smr == null) continue;
                SkirtMeshWeightCleaner cleaner = null;
                try
                {
                    for (int c = 0; c < _weightCleaners.Count; c++)
                        if (_weightCleaners[c].Renderer == smr) { cleaner = _weightCleaners[c]; break; }
                    if (cleaner == null)
                    {
                        cleaner = new SkirtMeshWeightCleaner();
                        _weightCleaners.Add(cleaner);
                    }
                    string skipped;
                    cleaner.Apply(
                        smr,
                        cleaner,
                        GroupId,
                        priority,
                        _movableBones,
                        _movableBoneDepths,
                        protectedSister,
                        objBodyBone,
                        strength,
                        OutfitGeneration,
                        out skipped);
                    if (cleaner.LastApplied) anyApplied = true;
                    else if (skipped == "retired-queue-full") _retryWeightReservation = true;
                }
                catch (System.Exception ex)
                {
                    DisposeCleaner(cleaner);
                    SpcrSkirtPlugin.Log?.LogWarning("[WeightCleanup] SMR skipped: " + ex);
                }
            }
            return anyApplied;
        }

        /// <summary>Weight Cleanup を 1 件解除する。例外は警告ログに留める。</summary>
        private static void DisposeCleaner(SkirtMeshWeightCleaner cleaner)
        {
            try { cleaner?.Dispose(); }
            catch (System.Exception ex) { SpcrSkirtPlugin.Log?.LogWarning("[WeightCleanup] Release failed: " + ex); }
        }

        /// <summary>適用済みの Weight Cleanup をすべて解除する。</summary>
        public void DisposeWeightCleaners()
        {
            for (int i = 0; i < _weightCleaners.Count; i++)
            {
                DisposeCleaner(_weightCleaners[i]);
            }
            _weightCleaners.Clear();
        }

        /// <summary>Weight Cleanup の適用状態を診断ダンプへ追記する。</summary>
        public void AppendWeightCleanupDiagnostics(StringBuilder sb)
        {
            if (sb == null) return;
            float strength = float.IsNaN(_appliedWeightCleanupStrength) ? 0f : _appliedWeightCleanupStrength;
            sb.AppendLine($"    WeightCleanup: Strength={strength:F2} Cleaners={_weightCleaners.Count}");
            SkirtMeshCloneLease.AppendDiagnostics(sb);
            for (int i = 0; i < _weightCleaners.Count; i++)
            {
                var cleaner = _weightCleaners[i];
                if (cleaner != null) cleaner.AppendDiagnostics(sb);
            }
        }

        /// <summary>
        /// L2 デフォーマを SMR 単位で作り直す。
        /// 所有権、スナップショット、ウェイト、初期化の検証をすべて通った SMR だけを登録し、失敗した SMR は理由を記録して個別に片付ける。
        /// </summary>
        private void RebuildDeformers(ChaControl chaControl, DetectedSkirtGroup group, SPCRSkirtConfig config)
        {
            DisposeDeformers();
            _skippedDeformerRecords.Clear();

            // N5: 第 2 層ゲートはグループ単位の実効値を参照する
            //（ResolveEffectiveConfig で baseConfig.EnableSurfaceDeform && group.EnableSurfaceDeform に確定済み）。
            // グループ側で無効な場合はデフォーマを一切構築しない。
            if (group == null || config == null) return;
            if (!(_effectiveConfig != null ? _effectiveConfig.EnableSurfaceDeform : config.EnableSurfaceDeform))
                return;

            // 実効 L2 ON で構築を試行した時点で「未確定」から「確定」へ遷移させる。
            // 以降の早期終了は「確定 0 件（ConfirmedZero）」として L1 手復帰が確実に成立する。
            _deformersBuiltForCurrentConfig = true;
            _retryMeshReservation = false;

            if (chaControl == null || Controller == null || Controller.PointTbl == null || Controller.PointTbl.Length == 0)
                return;

            var drivenBones = new HashSet<Transform>();
            for (int i = 0; i < Controller.PointTbl.Length; i++)
            {
                var pt = Controller.PointTbl[i];
                if (pt != null) drivenBones.Add(pt.transform);
            }
            if (drivenBones.Count == 0) return;

            var renderers = new List<SkinnedMeshRenderer>(8);
            CollectDeformRenderers(group, renderers);

            int created = 0;
            int skipped = 0;
            var createdNames = new System.Text.StringBuilder();
            for (int i = 0; i < renderers.Count; i++)
            {
                var smr = renderers[i];
                string smrName = smr != null && smr.gameObject != null ? smr.gameObject.name : "?";
                var deformer = new SkirtMeshDeformer();
                SkirtSurfaceDeformManager.Registration registration = null;
                bool retained = false;
                string skipReason = "unknown";
                try
                {
                    if (smr == null)
                    {
                        skipReason = "null-smr";
                        continue;
                    }
                    if (!SkirtMeshCloneLease.TrySource(smr, OutfitGeneration, out var lease, out var original, out var reason))
                    {
                        skipReason = !string.IsNullOrEmpty(reason) ? reason : "source-unavailable";
                        continue;
                    }
                    int priority = GetDeformerPriority(group);
                    var previous = SkirtSurfaceDeformManager.FindOwner(smr);
                    if (previous != null && previous.Priority >= priority && previous.Deformer.IsValid)
                    {
                        skipReason = "owned-by-higher-or-equal-priority";
                        continue;
                    }
                    var source = lease == null ? original : lease.Source;
                    var snapshot = SkirtSmrSnapshot.ReadLayer2(smr, original, source, out reason);
                    if (snapshot == null)
                    {
                        skipReason = !string.IsNullOrEmpty(reason) ? reason : "snapshot-invalid";
                        continue;
                    }
                    if (!HasDrivenBoneWeight(snapshot, drivenBones))
                    {
                        skipReason = "no-driven-bone-weight";
                        continue;
                    }
                    if (!deformer.Initialize(smr, snapshot, drivenBones, chaControl))
                    {
                        skipReason = "init-failed";
                        continue;
                    }

                    // 新しい候補の準備がすべて整うまで、以前の登録には変更を加えない。
                    if (!SkirtMeshCloneLease.TryRegister(smr, OutfitGeneration, original, source,
                        () => previous == null || previous.Owner.ReleaseRegistrationForHandoff(previous),
                        acquired =>
                        {
                            registration = SkirtSurfaceDeformManager.Register(
                                this, deformer, _colliderBridge, Controller, config, chaControl, priority);
                            _deformers.Add(deformer);
                            _deformerRegistrations.Add(registration);
                            deformer.Attach(acquired);
                        }, out reason))
                    {
                        skipReason = !string.IsNullOrEmpty(reason) ? reason : "register-failed";
                        if (reason == "retired-queue-full")
                        {
                            _retryMeshReservation = true;
                            SpcrSkirtPlugin.Log?.LogWarning("[SurfaceDeform] " + reason);
                        }
                        continue;
                    }
                    if (_pausedForFk) deformer.SetPaused(true);
                    if (!deformer.IsValid)
                    {
                        skipReason = "invalid-after-attach";
                        continue;
                    }
                    if (createdNames.Length > 0) createdNames.Append(", ");
                    createdNames.Append(smrName);
                    created++;
                    retained = true;
                }
                catch (System.Exception ex)
                {
                    skipReason = "exception:" + ex.GetType().Name;
                    SpcrSkirtPlugin.Log?.LogWarning("[SurfaceDeform] SMR skipped: " + ex);
                }
                finally
                {
                    if (!retained)
                    {
                        skipped++;
                        if (SkirtPipelineDiagnostics.Enabled)
                        {
                            SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.SkippedSmrs);
                        }
                        _skippedDeformerRecords.Add(new SkippedSmrDiagnostic
                        {
                            SmrName = smrName,
                            Reason = skipReason
                        });
                        if (registration != null) ReleaseRegistration(registration);
                        else DisposeDeformer(deformer);
                    }
                }
            }

            OuterPusherResolution decision = ResolveEffectiveOuterPusher(config);
            string outerOwner = decision.EffectiveUseHandArmOuterPusher ? "L2" : "L1";
            string skippedDetail = FormatSkippedDeformerSummary();

            if (created == 0)
            {
                SpcrSkirtPlugin.Log?.LogWarning(
                    $"[SurfaceDeform] No deformable skirt SMR in group '{group.GroupId}' (skipped {skipped} SMRs{skippedDetail}) outerOwner={outerOwner} l2FallbackToL1={decision.FallbackToLayer1}.");
            }
            else if (skipped > 0)
            {
                SpcrSkirtPlugin.Log?.LogInfo(
                    $"[SurfaceDeform] Initialized {created} SMR deformer(s) in group '{group.GroupId}': {createdNames} (skipped {skipped} SMRs{skippedDetail}; mixed-mode L2 priority active, outerOwner={outerOwner} l2FallbackToL1={decision.FallbackToLayer1}).");
            }
            else
            {
                SpcrSkirtPlugin.Log?.LogInfo(
                    $"[SurfaceDeform] Initialized {created} SMR deformer(s) in group '{group.GroupId}': {createdNames} (skipped 0 SMRs, outerOwner={outerOwner} l2FallbackToL1={decision.FallbackToLayer1}).");
            }
        }

        /// <summary>スキップした SMR の名前と理由を、ログ用の 1 行にまとめる。</summary>
        private string FormatSkippedDeformerSummary()
        {
            if (_skippedDeformerRecords.Count == 0) return string.Empty;
            var sb = new StringBuilder(": ");
            for (int i = 0; i < _skippedDeformerRecords.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('\'').Append(_skippedDeformerRecords[i].SmrName).Append("'(")
                    .Append(_skippedDeformerRecords[i].Reason).Append(')');
            }
            return sb.ToString();
        }

        /// <summary>
        /// 系統 A Detach (3) &gt; 系統 A Shared (2) &gt; 系統 B Custom / Shared (1)。
        /// 同一 SMR を系統 A と系統 B が取り合わない安全優先度。
        /// </summary>
        private static int GetDeformerPriority(DetectedSkirtGroup group)
        {
            if (group.Kind == SkirtSlotKind.SharedBodySkirt)
            {
                return group.DetachedHandle != null ? 3 : 2;
            }
            return 1;
        }

        /// <summary>
        /// 構築前に、グループのボーンを揺れていない初期ローカル姿勢へ戻す。クローン分離済みのグループでは何もしない。
        /// DynamicBone が保持する初期姿勢を優先し、使えない場合だけメッシュのバインド姿勢へフォールバックする。
        /// </summary>
        private static void RestoreInitialBonePoses(
            DetectedSkirtGroup group,
            HashSet<Transform> exclusions,
            HashSet<Transform> notRolls,
            Dictionary<Transform, BoneLocalPose> initialPoseCache)
        {
            if (group == null || group.DetachedHandle != null) return;

            // 1. 元の DynamicBone が保持する初期ローカル姿勢（prefab・取り付け時と完全に一致する姿勢）を優先する。
            // 初期化済みのパーティクルを持つ DynamicBone が 1 件もない場合に限り、メッシュのバインド姿勢へフォールバックする。
            // enabled=false で読み込まれた DB はまだパーティクルを持たないため、それを理由にフォールバックさせてはならない。
            int validDbCount = 0;
            int restoredDbCount = 0;
            var dbRestoredTransforms = new HashSet<Transform>();
            var poseRestoreDbs = group.HasExplicitOwnedDynamicBones ? group.OwnedDynamicBones : group.SourceDynamicBones;
            if (DynamicBoneInitTransformsMethod != null && poseRestoreDbs != null)
            {
                for (int i = 0; i < poseRestoreDbs.Count; i++)
                {
                    var db = poseRestoreDbs[i];
                    if (db == null) continue;
                    try
                    {
                        var particles = DynamicBoneParticlesField?.GetValue(db) as System.Collections.IList;
                        if (particles == null || particles.Count == 0) continue;

                        validDbCount++;
                        DynamicBoneInitTransformsMethod.Invoke(db, null);
                        restoredDbCount++;

                        for (int p = 0; p < particles.Count; p++)
                        {
                            object partObj = particles[p];
                            if (partObj == null) continue;
                            if (DynamicBoneParticleTransformField == null)
                            {
                                DynamicBoneParticleTransformField = partObj.GetType().GetField(
                                    "m_Transform",
                                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                            }
                            if (DynamicBoneParticleTransformField != null)
                            {
                                var partTr = DynamicBoneParticleTransformField.GetValue(partObj) as Transform;
                                if (partTr != null) dbRestoredTransforms.Add(partTr);
                            }
                        }
                    }
                    catch
                    {
                        // 未初期化の DynamicBone は無視する。
                    }
                }
            }

            if (validDbCount > 0 && restoredDbCount == validDbCount)
            {
                // DynamicBone.InitTransforms() が管理しないボーンの初期姿勢を、復元または記録する
                // （例: DynamicBone.m_Particles から除かれた、元の m_notRolls ボーン）。
                if (initialPoseCache != null)
                {
                    var cacheVisited = new HashSet<Transform>();
                    for (int i = 0; i < group.RootChainTransforms.Count; i++)
                    {
                        SyncOrRestoreUnmanagedSubtreePoses(
                            group.RootChainTransforms[i],
                            0,
                            exclusions,
                            notRolls,
                            dbRestoredTransforms,
                            initialPoseCache,
                            cacheVisited);
                    }
                }
                return;
            }

            // 2. フォールバック: DynamicBone が初期姿勢を保持していない場合に限り、メッシュのバインド姿勢から復元する。
            var renderers = new List<SkinnedMeshRenderer>(8);
            CollectDeformRenderers(group, renderers);
            if (renderers.Count > 0)
            {
                var bindPoses = new Dictionary<Transform, Matrix4x4>();
                for (int r = 0; r < renderers.Count; r++)
                {
                    SkirtSmrSnapshot.CollectPose(renderers[r], bindPoses);
                }

                if (bindPoses.Count > 0)
                {
                    var visited = new HashSet<Transform>();
                    for (int i = 0; i < group.RootChainTransforms.Count; i++)
                    {
                        RestoreSubtreeFromBindPoses(group.RootChainTransforms[i], 0, bindPoses, exclusions, visited);
                    }
                }
            }

            if (initialPoseCache != null)
            {
                var fallbackCacheVisited = new HashSet<Transform>();
                for (int i = 0; i < group.RootChainTransforms.Count; i++)
                {
                    SyncOrRestoreFallbackSubtreePoses(
                        group.RootChainTransforms[i],
                        0,
                        exclusions,
                        initialPoseCache,
                        fallbackCacheVisited);
                }
            }
        }

        /// <summary>DynamicBone が姿勢を戻さないボーンを、キャッシュ済みの初期姿勢へ戻す。未登録のボーンは現在の姿勢を記録する。根は対象外。</summary>
        private static void SyncOrRestoreUnmanagedSubtreePoses(
            Transform bone,
            int depth,
            HashSet<Transform> exclusions,
            HashSet<Transform> notRolls,
            HashSet<Transform> dbRestoredTransforms,
            Dictionary<Transform, BoneLocalPose> initialPoseCache,
            HashSet<Transform> visited)
        {
            if (bone == null || (exclusions != null && exclusions.Contains(bone)) || !visited.Add(bone))
                return;

            if (depth >= 1)
            {
                bool unmanagedByDb = (notRolls != null && notRolls.Contains(bone)) ||
                                     (dbRestoredTransforms != null && dbRestoredTransforms.Count > 0 && !dbRestoredTransforms.Contains(bone));
                if (unmanagedByDb)
                {
                    BoneLocalPose cached;
                    if (initialPoseCache.TryGetValue(bone, out cached))
                    {
                        bone.localPosition = cached.LocalPosition;
                        bone.localRotation = cached.LocalRotation;
                    }
                    else
                    {
                        initialPoseCache[bone] = new BoneLocalPose
                        {
                            LocalPosition = bone.localPosition,
                            LocalRotation = bone.localRotation
                        };
                    }
                }
            }

            for (int i = 0; i < bone.childCount; i++)
            {
                SyncOrRestoreUnmanagedSubtreePoses(
                    bone.GetChild(i),
                    depth + 1,
                    exclusions,
                    notRolls,
                    dbRestoredTransforms,
                    initialPoseCache,
                    visited);
            }
        }

        /// <summary>フォールバック経路で、根を除く全ボーンをキャッシュ済みの初期姿勢へ戻す。未登録のボーンは現在の姿勢を記録する。</summary>
        private static void SyncOrRestoreFallbackSubtreePoses(
            Transform bone,
            int depth,
            HashSet<Transform> exclusions,
            Dictionary<Transform, BoneLocalPose> initialPoseCache,
            HashSet<Transform> visited)
        {
            if (bone == null || (exclusions != null && exclusions.Contains(bone)) || !visited.Add(bone))
                return;

            if (depth >= 1)
            {
                BoneLocalPose cached;
                if (initialPoseCache.TryGetValue(bone, out cached))
                {
                    bone.localPosition = cached.LocalPosition;
                    bone.localRotation = cached.LocalRotation;
                }
                else
                {
                    initialPoseCache[bone] = new BoneLocalPose
                    {
                        LocalPosition = bone.localPosition,
                        LocalRotation = bone.localRotation
                    };
                }
            }

            for (int i = 0; i < bone.childCount; i++)
            {
                SyncOrRestoreFallbackSubtreePoses(bone.GetChild(i), depth + 1, exclusions, initialPoseCache, visited);
            }
        }

        /// <summary>根を除くボーンのローカル位置と回転を、バインド姿勢から復元する。スケールが現在値と一致しないボーンは変更しない。</summary>
        private static void RestoreSubtreeFromBindPoses(
            Transform bone,
            int depth,
            Dictionary<Transform, Matrix4x4> bindPoses,
            HashSet<Transform> exclusions,
            HashSet<Transform> visited)
        {
            if (bone == null || (exclusions != null && exclusions.Contains(bone)) || !visited.Add(bone))
                return;

            if (depth >= 1 && bone.parent != null &&
                bindPoses.TryGetValue(bone, out var childBind) &&
                bindPoses.TryGetValue(bone.parent, out var parentBind))
            {
                Matrix4x4 localMat = parentBind * childBind.inverse;
                // 鏡像や負スケールのバインド行列は、LookRotation でボーンが反転するため対象外にする。
                if (localMat.determinant > 1e-6f &&
                    DetachedSlotHandle.TryGetBindPoseLocal(bone, bindPoses, out Vector3 pos, out Quaternion rot, out Vector3 bindScale))
                {
                    Vector3 curScale = bone.localScale;
                    if (Mathf.Abs(curScale.x - bindScale.x) < 0.05f &&
                        Mathf.Abs(curScale.y - bindScale.y) < 0.05f &&
                        Mathf.Abs(curScale.z - bindScale.z) < 0.05f)
                    {
                        bone.localPosition = pos;
                        bone.localRotation = rot;
                    }
                }
            }

            for (int i = 0; i < bone.childCount; i++)
            {
                RestoreSubtreeFromBindPoses(bone.GetChild(i), depth + 1, bindPoses, exclusions, visited);
            }
        }

        /// <summary>物理で動くボーンへのウェイトを持つ頂点が 1 つでもあるか。</summary>
        private static bool HasDrivenBoneWeight(SkirtSmrSnapshot snapshot, HashSet<Transform> drivenBones)
        {
            var bones = snapshot.Bones;
            var weights = snapshot.Weights;

            var drivenIndex = new bool[bones.Length];
            bool anyDriven = false;
            for (int b = 0; b < bones.Length; b++)
            {
                if (bones[b] != null && drivenBones.Contains(bones[b]))
                {
                    drivenIndex[b] = true;
                    anyDriven = true;
                }
            }
            if (!anyDriven) return false;

            for (int v = 0; v < weights.Length; v++)
            {
                BoneWeight bw = weights[v];
                if ((bw.weight0 > 0f && drivenIndex[bw.boneIndex0]) ||
                    (bw.weight1 > 0f && drivenIndex[bw.boneIndex1]) ||
                    (bw.weight2 > 0f && drivenIndex[bw.boneIndex2]) ||
                    (bw.weight3 > 0f && drivenIndex[bw.boneIndex3]))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 変形と Weight Cleanup の対象になる SMR を、重複なく収集する。
        /// クローン分離済みならその SMR、検出時に許可済みの SMR があればその一覧、どちらもなければ衣装オブジェクト配下から集める。
        /// </summary>
        private static void CollectDeformRenderers(DetectedSkirtGroup group, List<SkinnedMeshRenderer> output)
        {
            if (group == null) return;

            if (group.DetachedHandle != null)
            {
                var detached = group.DetachedHandle.Renderers;
                for (int i = 0; i < detached.Count; i++)
                {
                    if (detached[i] != null && !output.Contains(detached[i])) output.Add(detached[i]);
                }
                return;
            }

            // B1: 検出時に最近接境界で許可済みと確定した SMR のみを参照し、入れ子 OFF アクセサリを混入させない。
            if (group.HasPermittedRenderers)
            {
                for (int i = 0; i < group.PermittedRenderers.Count; i++)
                {
                    var smr = group.PermittedRenderers[i];
                    if (smr != null && !output.Contains(smr)) output.Add(smr);
                }
                return;
            }

            if (group.ClothObjects != null)
            {
                for (int i = 0; i < group.ClothObjects.Count; i++)
                {
                    AddRenderersFrom(group.ClothObjects[i], output);
                }
            }
            AddRenderersFrom(group.ClothObject, output);
        }

        /// <summary>オブジェクト配下のアクティブな SMR を、重複なく追加する。</summary>
        private static void AddRenderersFrom(GameObject root, List<SkinnedMeshRenderer> output)
        {
            if (root == null) return;
            var smrs = root.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            for (int i = 0; i < smrs.Length; i++)
            {
                if (smrs[i] != null && !output.Contains(smrs[i])) output.Add(smrs[i]);
            }
        }

        /// <summary>デフォーマの公開メッシュを解放して破棄する。元のメッシュへ戻せた場合は true。例外は警告ログに留める。</summary>
        private static bool DisposeDeformer(SkirtMeshDeformer deformer)
        {
            try
            {
                bool restored = deformer.ReleasePublication();
                deformer.Dispose();
                return restored;
            }
            catch (System.Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning("[SurfaceDeform] Release failed: " + ex);
                return false;
            }
        }

        /// <summary>登録を解除してデフォーマを破棄する。登録解除で例外が起きても、一覧からの除去と破棄は必ず行う。</summary>
        private bool ReleaseRegistration(SkirtSurfaceDeformManager.Registration registration)
        {
            bool released = false;
            try { SkirtSurfaceDeformManager.Unregister(registration.Deformer); }
            catch (System.Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning("[SurfaceDeform] Unregister failed: " + ex);
                return false;
            }
            finally
            {
                _deformerRegistrations.Remove(registration);
                _deformers.Remove(registration.Deformer);
                released = DisposeDeformer(registration.Deformer);
            }
            return released;
        }

        /// <summary>より優先度の高いインスタンスへ SMR を譲るために登録を解除する。解体中や一括破棄中でなければ、コライダーの担当も更新する。</summary>
        private bool ReleaseRegistrationForHandoff(SkirtSurfaceDeformManager.Registration registration)
        {
            bool ok = ReleaseRegistration(registration);
            if (!_tornDown && !_disposingAllDeformers)
            {
                SyncColliders(_effectiveConfig);
            }
            return ok;
        }

        /// <summary>すべての L2 デフォーマを登録解除して破棄し、未構築の状態へ戻す。</summary>
        public void DisposeDeformers()
        {
            _deformersBuiltForCurrentConfig = false;
            _skippedDeformerRecords.Clear();
            _disposingAllDeformers = true;
            try
            {
                while (_deformerRegistrations.Count != 0)
                    ReleaseRegistration(_deformerRegistrations[_deformerRegistrations.Count - 1]);
                for (int i = 0; i < _deformers.Count; i++) DisposeDeformer(_deformers[i]);
                _deformers.Clear();
            }
            finally
            {
                _disposingAllDeformers = false;
            }
        }

        /// <summary>設定変更を L2 へ反映する。実効 OFF なら破棄し、未構築または予約枠の再試行待ちなら再構築し、それ以外は設定だけを差し替える。</summary>
        private void SyncDeformerConfig(SPCRSkirtConfig config)
        {
            if (config == null) return;
            // N5: 第 2 層ゲートはグループ単位の実効値（AND 確定済み）で判定する。
            bool surfaceDeformEnabled = _effectiveConfig != null
                ? _effectiveConfig.EnableSurfaceDeform
                : config.EnableSurfaceDeform;
            if (!surfaceDeformEnabled)
            {
                DisposeDeformers();
                _retryMeshReservation = false;
                return;
            }

            if (!_deformersBuiltForCurrentConfig || _retryMeshReservation)
            {
                RebuildDeformers(_chaControl, _group, config);
                return;
            }

            for (int i = 0; i < _deformerRegistrations.Count; i++)
            {
                var registration = _deformerRegistrations[i];
                if (registration != null) registration.Config = config;
            }
        }

        /// <summary>全デフォーマを FK 用に一時停止する。</summary>
        private void PauseDeformers()
        {
            for (int i = 0; i < _deformers.Count; i++)
            {
                SetFkPause(_deformers[i], true);
            }
        }

        /// <summary>全デフォーマの FK 用一時停止を解除する。</summary>
        private void ResumeDeformers()
        {
            for (int i = 0; i < _deformers.Count; i++)
            {
                SetFkPause(_deformers[i], false);
            }
        }

        /// <summary>デフォーマの一時停止状態を切り替える。解除時は先にボーン参照を取り直し、例外が起きたデフォーマは停止して複製メッシュを手放す。</summary>
        private static void SetFkPause(SkirtMeshDeformer deformer, bool paused)
        {
            if (deformer == null) return;
            try
            {
                if (!paused) deformer.ResyncBones();
                deformer.SetPaused(paused);
            }
            catch (System.Exception ex)
            {
                deformer.SuspendAndReleaseClone();
                SpcrSkirtPlugin.Log?.LogWarning("[SurfaceDeform] FK suspended: " + ex);
            }
        }

        /// <summary>全デフォーマに、残留した変形の強制リセットを要求する。</summary>
        public void ResetDeformerResiduals()
        {
            for (int i = 0; i < _deformers.Count; i++)
            {
                SkirtSurfaceDeformManager.RequestForceResetResidual(_deformers[i]);
            }
        }

        /// <summary>
        /// グループ単位の実効物理を解決する。
        ///
        /// グループに <see cref="PhysicsGroupConfig.CustomPhysics"/> があればそれを基底とし、
        /// 無い場合はプリセット（<see cref="PhysicsGroupConfig.PresetName"/>）または
        /// キャラ共通物理を基底とする。
        ///
        /// N5 反映: <c>EnableSurfaceDeform</c> は
        /// <c>baseConfig.EnableSurfaceDeform &amp;&amp; group.EnableSurfaceDeform</c> の AND で確定させる。
        /// この確定値が、構築・設定同期・FK 復帰の全デフォーマゲートへ一貫して反映される。
        ///
        /// 実行時の値を書き込んでも保存元の設定を汚さないよう、常に独立した複製を返す。
        /// </summary>
        private static SPCRSkirtConfig ResolveEffectiveConfig(SPCRSkirtConfig baseConfig, string groupId)
        {
            if (baseConfig == null) return baseConfig;

            var group = baseConfig.FindGroup(groupId);
            if (group == null)
            {
                // グループ未定義（既定グループ等）はキャラ共通物理の複製を使う。
                return baseConfig.ClonePhysicsSnapshot();
            }

            SPCRSkirtConfig source = PresetManager.Resolve(group, baseConfig);

            var merged = source == baseConfig
                ? baseConfig.ClonePhysicsSnapshot()
                : source.ClonePhysicsSnapshot();
            merged.CopyCharacterGlobalFrom(baseConfig);

            // N5: 第 2 層は「キャラ共通 ON」かつ「グループ ON」のときだけ実効。
            merged.EnableSurfaceDeform = baseConfig.EnableSurfaceDeform && group.EnableSurfaceDeform;

            return merged;
        }

        /// <summary>
        /// SMR 群から、末端トリムの判断に使うボーンを収集する。
        /// ウェイトを読めるメッシュでは 0.05 以上のウェイトを持つボーン、読めないメッシュでは <c>smr.bones</c> の割り当てを別々に集める。
        /// </summary>
        private static void CollectWeightedBonesFromRenderers(
            List<SkinnedMeshRenderer> smrs,
            out HashSet<Transform> readableWeightedBones,
            out HashSet<Transform> fallbackBoundBones,
            out bool hasReadableWeightInfo,
            out bool hasAnyBoneBinding)
        {
            readableWeightedBones = new HashSet<Transform>();
            fallbackBoundBones = new HashSet<Transform>();
            hasReadableWeightInfo = false;
            hasAnyBoneBinding = false;
            if (smrs == null || smrs.Count == 0) return;

            for (int s = 0; s < smrs.Count; s++)
            {
                var smr = smrs[s];
                if (!SkirtSmrSnapshot.TryReadDepth(smr, out var bones, out var weights)) continue;
                if (weights != null)
                {
                    var used = new bool[bones.Length];
                    for (int v = 0; v < weights.Length; v++)
                    {
                        BoneWeight bw = weights[v];
                        if (bw.weight0 >= 0.05f && bw.boneIndex0 >= 0 && bw.boneIndex0 < used.Length) used[bw.boneIndex0] = true;
                        if (bw.weight1 >= 0.05f && bw.boneIndex1 >= 0 && bw.boneIndex1 < used.Length) used[bw.boneIndex1] = true;
                        if (bw.weight2 >= 0.05f && bw.boneIndex2 >= 0 && bw.boneIndex2 < used.Length) used[bw.boneIndex2] = true;
                        if (bw.weight3 >= 0.05f && bw.boneIndex3 >= 0 && bw.boneIndex3 < used.Length) used[bw.boneIndex3] = true;
                    }
                    for (int b = 0; b < bones.Length; b++)
                    {
                        if (used[b] && bones[b] != null)
                        {
                            readableWeightedBones.Add(bones[b]);
                            hasReadableWeightInfo = true;
                            hasAnyBoneBinding = true;
                        }
                    }
                    continue;
                }

                // 読み取り不可メッシュ用のフォールバック: hasReadableWeightInfo を false に保つため、smr.bones の割り当ては別の集合へ入れる（H1）。
                for (int b = 0; b < bones.Length; b++)
                {
                    if (bones[b] != null)
                    {
                        fallbackBoundBones.Add(bones[b]);
                        hasAnyBoneBinding = true;
                    }
                }
            }
        }

        /// <summary>除外ボーンを避けてサブツリーをたどり、ウェイトを持つ最も深い階層を返す。該当なしは -1。</summary>
        private static int FindDeepestWeightedDepth(
            Transform bone,
            int depth,
            HashSet<Transform> exclusions,
            HashSet<Transform> visited,
            HashSet<Transform> weightedBones)
        {
            if (bone == null || exclusions.Contains(bone) || !visited.Add(bone))
            {
                return -1;
            }

            int deepest = weightedBones.Contains(bone) ? depth : -1;
            for (int i = 0; i < bone.childCount; i++)
            {
                int childDeepest = FindDeepestWeightedDepth(bone.GetChild(i), depth + 1, exclusions, visited, weightedBones);
                if (childDeepest > deepest) deepest = childDeepest;
            }
            return deepest;
        }

        /// <summary>
        /// B4 / R03: 原根に対する担当 DB のフィルタを「根完全一致 → 最近祖先 → 決定論的固定順位」で返す。
        /// 該当 DB が無ければ空フィルタを返す（他 DB の誤混入を防ぐ）。
        /// </summary>
        private static DbBoneFilter ResolveChainFilter(
            Transform originalChainRoot,
            List<DynamicBone> orderedSourceDbs,
            Dictionary<DynamicBone, DbBoneFilter> filterByDb)
        {
            if (originalChainRoot == null || orderedSourceDbs == null || orderedSourceDbs.Count == 0)
                return EmptyBoneFilter;

            int idx = SkirtDetectionMergeLogic.SelectResponsibleDbIndex(
                originalChainRoot,
                orderedSourceDbs,
                db => db != null ? db.m_Root : null,
                t => t != null ? t.parent : null);
            if (idx >= 0 && idx < orderedSourceDbs.Count)
            {
                DbBoneFilter filter;
                if (filterByDb.TryGetValue(orderedSourceDbs[idx], out filter))
                    return filter;
            }
            return EmptyBoneFilter;
        }

        /// <summary>
        /// 根から先端までのポイント番号をチェーンごとに記録し、腰ローカル座標での初期チェーン偏角を算出する。
        /// 腰ボーンがない場合や、スケールが特異または非有限の場合は、偏角を無効のままにする。
        /// </summary>
        private void BuildGrabChainMap(Transform sharedWaistBone)
        {
            _grabChains = null;
            _initialChainAnglesRad = null;
            _initialChainAnglesValid = null;
            HasValidInitialChainAngles = false;
            InitialChainAngleDepth = -1;
            if (Controller == null || Controller._RootPointTbl == null || Controller._RootPointTbl.Length == 0)
                return;

            int builtCount = Controller._RootPointTbl.Length;
            var chains = new int[builtCount][];
            for (int i = 0; i < builtCount; i++)
            {
                var root = Controller._RootPointTbl[i];
                if (root == null)
                {
                    chains[i] = new int[0];
                    continue;
                }

                var path = new List<int>(8);
                var cur = root;
                int guard = 0;
                while (cur != null && guard++ < 64)
                {
                    if (cur._Index >= 0) path.Add(cur._Index);
                    cur = cur._RefChildPoint;
                }
                chains[i] = path.ToArray();
            }
            _grabChains = chains;

            // C1: キャラ共通腰 W ローカル座標上で構築済み各鎖の環重心偏角と有効性フラグを算出する（復元後・Settle 前）。
            var angles = new float[builtCount];
            var valid = new bool[builtCount];
            for (int i = 0; i < builtCount; i++)
            {
                angles[i] = float.NaN;
                valid[i] = false;
            }

            Transform waist = sharedWaistBone != null
                ? sharedWaistBone
                : (_chaControl != null ? SkirtDetector.ResolveWaistRootBone(_chaControl) : null);

            if (waist != null)
            {
                Vector3 ws = waist.lossyScale;
                bool nonSingularScale =
                    IsFinite(ws.x) && IsFinite(ws.y) && IsFinite(ws.z) &&
                    Mathf.Abs(ws.x) >= SkirtGrabMath.MinAxisScale &&
                    Mathf.Abs(ws.y) >= SkirtGrabMath.MinAxisScale &&
                    Mathf.Abs(ws.z) >= SkirtGrabMath.MinAxisScale;

                if (nonSingularScale)
                {
                    Matrix4x4 m = waist.worldToLocalMatrix;
                    var worldToWaist = new SkirtMatrix3x4
                    {
                        M00 = m.m00, M01 = m.m01, M02 = m.m02, M03 = m.m03,
                        M10 = m.m10, M11 = m.m11, M12 = m.m12, M13 = m.m13,
                        M20 = m.m20, M21 = m.m21, M22 = m.m22, M23 = m.m23
                    };
                    var ptSource = new BuiltChainPointSource
                    {
                        Chains = chains,
                        PointTbl = Controller.PointTbl
                    };
                    int usedDepth;
                    HasValidInitialChainAngles = SkirtGrabMath.TryComputeWaistLocalChainAngles(
                        worldToWaist,
                        builtCount,
                        ref ptSource,
                        angles,
                        valid,
                        out usedDepth);
                    InitialChainAngleDepth = usedDepth;
                }
            }

            _initialChainAnglesRad = angles;
            _initialChainAnglesValid = valid;
        }

        /// <summary>指定チェーンに、つかめる可動ポイントが 1 つでもあるか。範囲外のチェーン番号では false。</summary>
        public bool HasMovableGrabPointOnChain(int chainIndex)
        {
            if (_grabChains == null || chainIndex < 0 || chainIndex >= _grabChains.Length ||
                chainIndex > SkirtGrabMath.MaxManualChainIndex)
            {
                return false;
            }
            var path = _grabChains[chainIndex];
            if (path == null || path.Length == 0) return false;
            for (int i = 0; i < path.Length; i++)
            {
                if (IsValidGrabPoint(path[i])) return true;
            }
            return false;
        }

        /// <summary>C3/R06: 生存中 Rebuild での原根引き直し用。複製骨の場合は原骨 Transform を返す。</summary>
        public Transform[] CaptureOriginalChainRoots()
        {
            int n = GrabChainCount;
            var roots = new Transform[n];
            if (Controller == null || Controller._RootPointTbl == null) return roots;
            int count = Mathf.Min(n, Controller._RootPointTbl.Length);
            for (int i = 0; i < count; i++)
            {
                var pt = Controller._RootPointTbl[i];
                var tr = pt != null ? pt.transform : null;
                if (tr != null && _detachedHandle != null && _detachedHandle.TryGetOriginalBone(tr, out Transform orig))
                {
                    tr = orig;
                }
                roots[i] = tr;
            }
            return roots;
        }

        /// <summary>チェーン番号と深さの比率から、つかむポイントの番号を求める。範囲外や、固定ポイントに当たる場合は -1。</summary>
        public int ResolveGrabPointIndexForChain(int chainIndex, float depthRatio)
        {
            // R05/C1: 構築鎖数（_grabChains.Length）および保存上限（0..63）で厳密検証し、丸め（Clamp）を行わない。
            if (_grabChains == null || chainIndex < 0 || chainIndex >= _grabChains.Length ||
                chainIndex > SkirtGrabMath.MaxManualChainIndex)
            {
                return -1;
            }

            var path = _grabChains[chainIndex];
            if (path == null || path.Length == 0) return -1;

            int pos = SkirtGrabMath.ResolveChainDepthIndex(path.Length, depthRatio);
            if (pos < 0 || pos >= path.Length) return -1;
            int pointIndex = path[pos];
            return IsValidGrabPoint(pointIndex) ? pointIndex : -1;
        }

        /// <summary>ポイント番号から、所属チェーンとその中での深さの比率を逆引きする。</summary>
        public bool TryGetGrabChainAndDepthForPoint(int pointIndex, out int chainIndex, out float depthRatio)
        {
            chainIndex = -1;
            depthRatio = 0f;
            if (_grabChains == null || pointIndex < 0) return false;

            for (int c = 0; c < _grabChains.Length; c++)
            {
                var path = _grabChains[c];
                if (path == null) continue;
                for (int d = 0; d < path.Length; d++)
                {
                    if (path[d] != pointIndex) continue;
                    chainIndex = c;
                    depthRatio = SkirtGrabMath.ComputeChainDepthRatio(path.Length, d);
                    return true;
                }
            }
            return false;
        }

        /// <summary>目標位置に最も近い可動ポイントの番号を返す。見つからない場合は -1。</summary>
        /// <param name="worldTarget">目標のワールド位置。</param>
        /// <param name="distanceSq">見つかったポイントまでの距離の 2 乗。見つからない場合は <c>float.MaxValue</c>。</param>
        public int FindNearestGrabPointIndex(Vector3 worldTarget, out float distanceSq)
        {
            distanceSq = float.MaxValue;
            int best = -1;
            if (Controller == null || Controller.PointTbl == null) return -1;

            var pts = Controller.PointTbl;
            for (int i = 0; i < pts.Length; i++)
            {
                var pt = pts[i];
                if (pt == null || pt._IsFixed) continue;
                float sq = (pt.transform.position - worldTarget).sqrMagnitude;
                if (sq >= distanceSq) continue;
                distanceSq = sq;
                best = i;
            }
            return best;
        }

        /// <summary>つかめるポイントか（番号が範囲内で、固定点ではない）。</summary>
        public bool IsValidGrabPoint(int pointIndex)
        {
            if (Controller == null || Controller.PointTbl == null) return false;
            if (pointIndex < 0 || pointIndex >= Controller.PointTbl.Length) return false;
            var pt = Controller.PointTbl[pointIndex];
            return pt != null && !pt._IsFixed;
        }

        /// <summary>
        /// チェーンのトポロジ（Ring / OpenSheet / 1 本鎖）。構築鎖数（GrabChainCount）と AutoIsLoop を基準に判定する。
        /// </summary>
        public SkirtChainTopology SkirtChainTopology
        {
            get
            {
                if (GrabChainCount <= 1) return SkirtChainTopology.OpenSheet;
                return AutoIsLoop ? SkirtChainTopology.Ring : SkirtChainTopology.OpenSheet;
            }
        }

        /// <summary>
        /// ビルド時に記録した各チェーンの腰ローカル重心偏角（Ring トポロジの角度差マッピング用）。
        /// </summary>
        public float[] InitialChainAnglesRad => _initialChainAnglesRad;

        /// <summary>
        /// 各チェーンの腰ローカル重心偏角が有効か（退化・特異スケール・中心上では false）。
        /// </summary>
        public bool[] InitialChainAnglesValid => _initialChainAnglesValid;

        /// <summary>
        /// インスタンス個別の Auto ロック状態を記録する（A3 反映）。
        /// コントローラ側からは各インスタンスが自分のロックを保持する。
        /// </summary>
        public void SetGrabAutoLock(int slot, int pointIndex)
        {
            if (slot < 0 || slot >= _grabAutoLocked.Length) return;
            _grabAutoLocked[slot] = true;
            _grabAutoLockedPoint[slot] = pointIndex;
        }

        /// <summary>指定スロットの Auto ロックだけを解除する。適用済みのピンはそのまま残る。範囲外の番号は無視する。</summary>
        public void ClearGrabMapping(int slot)
        {
            if (slot < 0 || slot >= _grabAutoLocked.Length) return;
            _grabAutoLocked[slot] = false;
            _grabAutoLockedPoint[slot] = -1;
        }

        /// <summary>
        /// スロットに対応する解決済みポイント番号を返す。
        /// Auto ロック済みならロック済みポイントを使い、異なるチェーン数でも
        /// グループ内全インスタンスが同時に掴めるようにする（A3 反映）。
        /// </summary>
        public int ResolveGrabPointIndexForSlot(int slot)
        {
            if (slot >= 0 && slot < _grabAutoLocked.Length && _grabAutoLocked[slot] &&
                IsValidGrabPoint(_grabAutoLockedPoint[slot]))
            {
                return _grabAutoLockedPoint[slot];
            }
            return -1;
        }

        /// <summary>全 Grab スロットのロック（Auto ロック含む）を一括解除する（N9 反映）。</summary>
        public void ResetGrabLocks()
        {
            for (int i = 0; i < _grabAutoLocked.Length; i++)
            {
                _grabAutoLocked[i] = false;
                _grabAutoLockedPoint[i] = -1;
            }
            ClearAllGrabSlots();
        }

        /// <summary>単一 Grab スロットの Auto ロックと第 1/第 2 層ピンを解除する（TargetGroupId 切替時の旧解決キャッシュ残留を防ぐ）。</summary>
        public void ResetGrabSlotLock(int slot)
        {
            if (slot < 0 || slot >= _grabAutoLocked.Length) return;
            _grabAutoLocked[slot] = false;
            _grabAutoLockedPoint[slot] = -1;
            ClearGrabSlot(slot);
        }

        /// <summary>Grab 全体の最大到達倍率と、横方向の伝播ホップ数を設定する。</summary>
        public void SetGrabGlobalTuning(float maxReachScale, int spreadHops)
        {
            if (!_tornDown && Controller != null) Controller.SetGrabGlobalTuning(maxReachScale, spreadHops);
        }

        /// <summary>Grab スロットのピンを L1 へ設定し、L2 へ渡す割り当てを記録する。つかむ対象が変わった場合は、先に以前のピンを解除する。</summary>
        /// <param name="slot">スロット番号。</param>
        /// <param name="pointIndex">つかむポイントの番号。</param>
        /// <param name="targetPosition">目標のワールド位置。</param>
        /// <param name="weight">固定の強さ。</param>
        /// <param name="pinchSharpness">L2 の尖り具合。</param>
        /// <param name="releaseHardnessScale">Grab の影響範囲で、元の姿勢へ戻す硬さに掛ける倍率。</param>
        /// <param name="explicitChain">チェーンを明示指定したか。</param>
        /// <param name="selfHand">つかんでいる自キャラの手を表すビット。</param>
        /// <param name="targetId">目標の識別番号。</param>
        public void SetGrabSlot(int slot, int pointIndex, Vector3 targetPosition, float weight,
            float pinchSharpness, float releaseHardnessScale, bool explicitChain, int selfHand, int targetId)
        {
            if (_tornDown || Controller == null || (uint)slot >= _grabSlotApplied.Length) return;
            var prior = _bindings[slot];
            if (_grabSlotApplied[slot] && (prior.Point != pointIndex || prior.TargetId != targetId ||
                prior.Hand != selfHand || prior.Explicit != explicitChain)) ClearGrabSlot(slot);
            Controller.SetGrabPin(slot, pointIndex, targetPosition, weight, releaseHardnessScale, selfHand, targetId);
            _bindings[slot] = new GrabBinding
            {
                Point = pointIndex, Weight = weight, Sharpness = pinchSharpness,
                Explicit = explicitChain, Hand = selfHand, TargetId = targetId
            };
            _grabSlotApplied[slot] = true;
        }

        /// <summary>L1 で解決した Grab の目標位置を L2 デフォーマへ渡す。新しい計算結果がない場合は無効な入力として渡し、一時停止中に保持された Grab は最後の入力を維持する。</summary>
        public void SyncResolvedGrabs()
        {
            if (_tornDown || Controller == null || _deformers.Count == 0) return;
            int generation = Controller.GrabGeneration;
            for (int s = 0; s < _bindings.Length; ++s)
            {
                if (!_grabSlotApplied[s]) continue;
                var binding = _bindings[s];
                bool completed = Controller.TryGetGrabPinDebugInfo(s, out _, out Vector3 target, out bool valid);
                bool usable = IsValidGrabPoint(binding.Point) && Controller.IsJobInitialized;
                // 一時停止中のフレームには新しい計算結果がない。この割り当てで最後に解決した入力を維持する。
                if (usable && generation == _lastGrabGeneration && Controller.HasHeldGrab(s)) continue;
                valid &= completed && usable && generation != _lastGrabGeneration;
                Transform bone = valid ? Controller.PointTbl[binding.Point].transform : null;
                for (int i = 0; i < _deformers.Count; ++i)
                {
                    var deformer = _deformers[i];
                    if (deformer == null) continue;
                    deformer.SetGrabInput(s, generation, valid, bone, binding.Explicit, target,
                        binding.Weight, binding.Sharpness);
                }
            }
            _lastGrabGeneration = generation;
        }

        /// <summary>指定スロットのピンを、L1 と L2 の両方から解除する。未適用なら何もしない。</summary>
        public void ClearGrabSlot(int slot)
        {
            if (slot < 0 || slot >= _grabSlotApplied.Length) return;
            if (!_grabSlotApplied[slot]) return;
            _grabSlotApplied[slot] = false;

            if (Controller != null) Controller.SetGrabPin(slot, -1, Vector3.zero, 0f, 0f);
            for (int i = 0; i < _deformers.Count; i++)
            {
                var deformer = _deformers[i];
                if (deformer != null) deformer.ClearGrabInput(slot);
            }
        }

        /// <summary>全スロットのピンを L1 と L2 から解除する。Auto ロックは残る。</summary>
        public void ClearAllGrabSlots()
        {
            for (int i = 0; i < _grabSlotApplied.Length; i++)
            {
                ClearGrabSlot(i);
            }
        }

        /// <summary>風の力を設定値を書き換えずに変更する。</summary>
        public void SetRuntimeWind(Vector3 wind)
        {
            if (_tornDown || Controller == null) return;
            Controller._WindForce = wind;
        }

        /// <summary>
        /// ランタイム実値の取得（F3 / ISSUE-004 対応）。
        /// 該当パラメータをインスタンスが保持していない場合は false を返す。
        /// </summary>
        public bool TryGetRuntimeFloat(string paramId, out float value)
        {
            value = 0f;
            if (_tornDown || Controller == null) return false;

            switch (paramId)
            {
            case "phys.blendRatio": value = Controller._BlendRatio; return true;
            case "phys.horizontalTension": value = Controller._HorizontalTension; return true;
            case "phys.horizontalCompression": value = Controller._HorizontalCompression; return true;
            case "phys.fakeWavePower": value = Controller._FakeWavePower; return true;
            case "phys.fakeWaveSpeed": value = Controller._FakeWaveSpeed; return true;
            case "deform.maxOffset":
                if (_effectiveConfig == null) return false;
                value = _effectiveConfig.SurfaceDeformMaxOffset;
                return true;
            case "deform.margin":
                if (_effectiveConfig == null) return false;
                value = _effectiveConfig.SurfaceDeformMargin;
                return true;
            }
            return false;
        }

        /// <summary>ランタイムの風・重力の実値を取得する。対応しないパラメータでは false。</summary>
        public bool TryGetRuntimeVector(string paramId, out Vector3 value)
        {
            value = Vector3.zero;
            if (_tornDown || Controller == null) return false;

            switch (paramId)
            {
            case "phys.wind": value = Controller._WindForce; return true;
            case "phys.gravity": value = Controller._Gravity; return true;
            }
            return false;
        }

        private static bool IsFinite(float v)
        {
            // net35 / net46 には float.IsFinite が存在しないため、NaN と Infinity を個別に判定する（P2-2）。
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }

        /// <summary>重力を設定値を書き換えずに変更する。非有限値は無視する。</summary>
        public void SetRuntimeGravity(Vector3 gravity)
        {
            if (_tornDown || Controller == null) return;
            if (!IsFinite(gravity.x) || !IsFinite(gravity.y) || !IsFinite(gravity.z)) return;
            // ジョブ初期化済みかつ現在値と同値なら、WaitJob() と全 PointRead 書込みを伴う再適用をスキップする
            // （Timeline の定数区間で毎フレーム同じ重力を書き続ける問題への B-5 一部対応）。
            if (Controller.IsJobInitialized &&
                !GctValueGate.VectorChanged(Controller._Gravity.x, Controller._Gravity.y, Controller._Gravity.z, gravity.x, gravity.y, gravity.z))
            {
                return;
            }
            Controller.SetGravityInPlace(gravity);
        }

        /// <summary>物理のブレンド率を変更する。0..1 に制限する。</summary>
        public void SetRuntimeBlendRatio(float blendRatio)
        {
            if (_tornDown || Controller == null) return;
            Controller._BlendRatio = Mathf.Clamp01(blendRatio);
        }

        /// <summary>横方向の伸び剛性を、再初期化せずに変更する。0..1 に制限し、非有限値は 0.65 とする。</summary>
        public void SetHorizontalTensionInPlace(float horizontalTension)
        {
            if (_tornDown || Controller == null) return;
            horizontalTension = IsFinite(horizontalTension) ? Mathf.Clamp01(horizontalTension) : 0.65f;
            if (Controller.IsJobInitialized && !GctValueGate.FloatChanged(Controller._HorizontalTension, horizontalTension)) return;
            Controller.SetHorizontalTensionInPlace(horizontalTension);
        }

        /// <summary>横方向の縮み剛性を、再初期化せずに変更する。0..1 に制限し、非有限値は 0.45 とする。</summary>
        public void SetHorizontalCompressionInPlace(float horizontalCompression)
        {
            if (_tornDown || Controller == null) return;
            horizontalCompression = IsFinite(horizontalCompression) ? Mathf.Clamp01(horizontalCompression) : 0.45f;
            if (Controller.IsJobInitialized && !GctValueGate.FloatChanged(Controller._HorizontalCompression, horizontalCompression)) return;
            Controller.SetHorizontalCompressionInPlace(horizontalCompression);
        }

        /// <summary>疑似的な波の強さを変更する。</summary>
        public void SetFakeWavePowerInPlace(float power)
        {
            if (_tornDown || Controller == null) return;
            Controller._FakeWavePower = power;
        }

        /// <summary>疑似的な波の速さを変更する。</summary>
        public void SetFakeWaveSpeedInPlace(float speed)
        {
            if (_tornDown || Controller == null) return;
            Controller._FakeWaveSpeed = speed;
        }

        /// <summary>L2 の余白を、デフォーマを再構築せずに変更する。0..0.015 に制限する。</summary>
        public void SetSurfaceDeformMarginInPlace(float value)
        {
            if (_tornDown || _effectiveConfig == null) return;
            _effectiveConfig.SurfaceDeformMargin = Mathf.Clamp(value, 0f, 0.015f);
            for (int i = 0; i < _deformerRegistrations.Count; i++)
            {
                var registration = _deformerRegistrations[i];
                if (registration != null) registration.Config = _effectiveConfig;
            }
        }

        /// <summary>L2 の最大押し出し量を、デフォーマを再構築せずに変更する。0.005..0.08 に制限する。</summary>
        public void SetSurfaceDeformMaxOffsetInPlace(float value)
        {
            if (_tornDown || _effectiveConfig == null) return;
            _effectiveConfig.SurfaceDeformMaxOffset = Mathf.Clamp(value, 0.005f, 0.08f);
            for (int i = 0; i < _deformerRegistrations.Count; i++)
            {
                var registration = _deformerRegistrations[i];
                if (registration != null) registration.Config = _effectiveConfig;
            }
        }

        /// <summary>数値項目の実行時の値を読み出す。未構築などで取得できない場合は false。</summary>
        internal bool TryGetRuntimeField(SkirtTimelineField field, out float x, out float y, out float z)
        {
            x = y = z = 0f;
            if (_tornDown || Controller == null) return false;
            switch (field)
            {
            case SkirtTimelineField.BlendRatio: x = Controller._BlendRatio; return true;
            case SkirtTimelineField.HorizontalTension: x = Controller._HorizontalTension; return true;
            case SkirtTimelineField.HorizontalCompression: x = Controller._HorizontalCompression; return true;
            case SkirtTimelineField.FakeWavePower: x = Controller._FakeWavePower; return true;
            case SkirtTimelineField.FakeWaveSpeed: x = Controller._FakeWaveSpeed; return true;
            case SkirtTimelineField.Wind:
                var wind = Controller._WindForce;
                x = wind.x; y = wind.y; z = wind.z;
                return true;
            case SkirtTimelineField.Gravity:
                var gravity = Controller._Gravity;
                x = gravity.x; y = gravity.y; z = gravity.z;
                return true;
            case SkirtTimelineField.DeformMargin:
                if (_effectiveConfig == null) return false;
                x = _effectiveConfig.SurfaceDeformMargin;
                return true;
            case SkirtTimelineField.DeformMaxOffset:
                if (_effectiveConfig == null) return false;
                x = _effectiveConfig.SurfaceDeformMaxOffset;
                return true;
            }
            return false;
        }

        /// <summary>数値項目の実行時の値を、設定を書き換えずに変更する。値の制限は項目ごとの変更処理に従う。</summary>
        /// <param name="field">変更する項目。</param>
        /// <param name="x">スカラー値、または X 成分。</param>
        /// <param name="y">Y 成分。</param>
        /// <param name="z">Z 成分。</param>
        internal void SetRuntimeField(SkirtTimelineField field, float x, float y, float z)
        {
            switch (field)
            {
            case SkirtTimelineField.BlendRatio: SetRuntimeBlendRatio(x); break;
            case SkirtTimelineField.HorizontalTension: SetHorizontalTensionInPlace(x); break;
            case SkirtTimelineField.HorizontalCompression: SetHorizontalCompressionInPlace(x); break;
            case SkirtTimelineField.FakeWavePower: SetFakeWavePowerInPlace(x); break;
            case SkirtTimelineField.FakeWaveSpeed: SetFakeWaveSpeedInPlace(x); break;
            case SkirtTimelineField.Wind: SetRuntimeWind(new Vector3(x, y, z)); break;
            case SkirtTimelineField.Gravity: SetRuntimeGravity(new Vector3(x, y, z)); break;
            case SkirtTimelineField.DeformMargin: SetSurfaceDeformMarginInPlace(x); break;
            case SkirtTimelineField.DeformMaxOffset: SetSurfaceDeformMaxOffsetInPlace(x); break;
            }
        }

        /// <summary>指定した項目の Timeline の上書き値を、稼働中の L1 と L2 へ反映する。</summary>
        /// <param name="fields"><see cref="SkirtTimelineField"/> のマスク。</param>
        internal void ApplyTimelineFields(int fields)
        {
            if (fields == 0 || TimelineOverrides == null) return;
            for (int f = 0; f < SkirtTimelineOverrideState.FieldCount; f++)
            {
                if ((fields & (1 << f)) != 0 &&
                    TimelineOverrides.TryGetField(PhysicsGroupId, (SkirtTimelineField)f, out float x, out float y, out float z))
                {
                    SetRuntimeField((SkirtTimelineField)f, x, y, z);
                }
            }
        }

        /// <summary>
        /// ジョブの初期化前に、Timeline の上書き値を Controller のフィールドと実効設定へ直接合成する。
        /// 初期化がこれらのフィールドを読み取るため、ジョブへの反映は行わない。
        /// </summary>
        private void ComposeTimelineBeforeInit()
        {
            int fields = TimelineOverrides != null ? TimelineOverrides.GetActiveFields(PhysicsGroupId) : 0;
            for (int f = 0; fields != 0 && f < SkirtTimelineOverrideState.FieldCount; f++)
            {
                if (!TimelineOverrides.TryGetField(PhysicsGroupId, (SkirtTimelineField)f, out float x, out float y, out float z)) continue;
                switch ((SkirtTimelineField)f)
                {
                case SkirtTimelineField.BlendRatio: Controller._BlendRatio = x; break;
                case SkirtTimelineField.HorizontalTension: Controller._HorizontalTension = x; break;
                case SkirtTimelineField.HorizontalCompression: Controller._HorizontalCompression = x; break;
                case SkirtTimelineField.FakeWavePower: Controller._FakeWavePower = x; break;
                case SkirtTimelineField.FakeWaveSpeed: Controller._FakeWaveSpeed = x; break;
                case SkirtTimelineField.Wind: Controller._WindForce = new Vector3(x, y, z); break;
                case SkirtTimelineField.Gravity: Controller._Gravity = new Vector3(x, y, z); break;
                case SkirtTimelineField.DeformMargin: _effectiveConfig.SurfaceDeformMargin = x; break;
                case SkirtTimelineField.DeformMaxOffset: _effectiveConfig.SurfaceDeformMaxOffset = x; break;
                }
            }
        }

        /// <summary>
        /// 稼働中の設定の再反映に続けて、Timeline の上書き値を合成する。
        /// 設定の反映で Controller のフィールドだけが先に変わっているため、ジョブが持つ重力と剛性は
        /// フィールドとの同値判定を通さず、必ずジョブへ書き込む。
        /// </summary>
        private void ComposeTimelineWhileRunning()
        {
            int fields = TimelineOverrides != null ? TimelineOverrides.GetActiveFields(PhysicsGroupId) : 0;
            for (int f = 0; fields != 0 && f < SkirtTimelineOverrideState.FieldCount; f++)
            {
                var field = (SkirtTimelineField)f;
                if (!TimelineOverrides.TryGetField(PhysicsGroupId, field, out float x, out float y, out float z)) continue;
                switch (field)
                {
                case SkirtTimelineField.Gravity: Controller.SetGravityInPlace(new Vector3(x, y, z)); break;
                case SkirtTimelineField.HorizontalTension: Controller.SetHorizontalTensionInPlace(x); break;
                case SkirtTimelineField.HorizontalCompression: Controller.SetHorizontalCompressionInPlace(x); break;
                default: SetRuntimeField(field, x, y, z); break;
                }
            }
        }

        /// <summary>キャラ共通の L2 の有効状態が、この実体へ適用済みの値と異なるか。</summary>
        internal bool NeedsSurfaceDeformGate(bool enabled)
        {
            return !_tornDown && Controller != null && _effectiveConfig != null && _baseEnableSurfaceDeform != enabled;
        }

        /// <summary>
        /// キャラ共通の L2 の有効状態だけを切り替え、デフォーマを解放または構築する。
        /// グループ側の有効状態は、再構築待ちの未適用の設定ではなく適用済みの値を使う。コライダー同期は呼び出し側が行う。
        /// </summary>
        internal void SetSurfaceDeformGateInPlace(bool enabled)
        {
            if (!NeedsSurfaceDeformGate(enabled)) return;
            _baseEnableSurfaceDeform = enabled;
            if (_groupConfig == null) _appliedGroupEnableSurfaceDeform = enabled;
            _effectiveConfig.EnableSurfaceDeform = enabled && _appliedGroupEnableSurfaceDeform;
            SyncDeformerConfig(_effectiveConfig);
        }

        /// <summary>FK による一時停止中に、復帰時の設定の再反映を要求する。停止中でなければ何もしない。</summary>
        internal void RequestFkResumeConfig()
        {
            if (!_tornDown && _pausedForFk) _hasPendingFkConfig = true;
        }

        /// <summary>実際に稼働できる L2 デフォーマが 1 件以上あるか。</summary>
        public bool HasAnyOperationalDeformer()
        {
            return ResolveEffectiveOuterPusher(_effectiveConfig).HasOperationalDeformer;
        }

        /// <summary>手・前腕の押し込みを L1 と L2 のどちらが担当するかを、適用済みの設定とデフォーマの稼働数から決める。</summary>
        /// <param name="config">実効設定がまだない場合に参照する設定。</param>
        public OuterPusherResolution ResolveEffectiveOuterPusher(SPCRSkirtConfig config = null)
        {
            // P3-1: 再構築待機窓（最大 2s）でも旧登録の registration.Config（_effectiveConfig）と
            // 消費者判定が食い違わないよう、適用済みの _baseEnableSurfaceDeform / _appliedGroupEnableSurfaceDeform を基準にする。
            bool globalL2;
            bool groupL2;
            if (_effectiveConfig != null)
            {
                globalL2 = _baseEnableSurfaceDeform;
                groupL2 = _appliedGroupEnableSurfaceDeform;
            }
            else if (config != null)
            {
                globalL2 = config.EnableSurfaceDeform;
                var liveGroup = config.FindGroup(PhysicsGroupId);
                groupL2 = liveGroup != null ? liveGroup.EnableSurfaceDeform : globalL2;
            }
            else
            {
                globalL2 = _baseEnableSurfaceDeform;
                groupL2 = _appliedGroupEnableSurfaceDeform;
            }
            bool configuredOuter = _groupConfig == null || _groupConfig.UseHandArmOuterPusher;
            bool effectiveL2 = globalL2 && groupL2;

            int operationalCount = 0;
            if (effectiveL2 && _deformersBuiltForCurrentConfig)
            {
                for (int i = 0; i < _deformerRegistrations.Count; i++)
                {
                    var reg = _deformerRegistrations[i];
                    if (reg == null || !reg.IsActiveRegistration) continue;
                    var deformer = reg.Deformer;
                    if (deformer != null && deformer.IsOperationalFor(effectiveL2))
                    {
                        operationalCount++;
                    }
                }
            }

            return SkirtLayer2Diagnostics.ResolveOuterPusher(
                globalL2,
                groupL2,
                configuredOuter,
                _deformersBuiltForCurrentConfig,
                operationalCount);
        }

        /// <summary>グループのコライダー設定と、L1 / L2 の担当を同期する。所要時間は CharaColliderSync として記録する。</summary>
        public void SyncColliders(SPCRSkirtConfig config)
        {
            SyncColliders(config, true);
        }

        /// <summary>グループのコライダー設定と、L1 / L2 の担当を同期する。L2 の利用者がいない場合は、表面コライダーの構築を省く。</summary>
        /// <param name="config">実効設定がまだない場合に使う設定。</param>
        /// <param name="recordCharaTiming">
        /// マネージャの Tick 内から再同期する場合だけ false にする。その時間はすでに "Manager" 区間に含まれるため、
        /// L2Total = CharaColliderSync + Manager を重複なく保つ必要がある（N11）。
        /// </param>
        internal void SyncColliders(SPCRSkirtConfig config, bool recordCharaTiming)
        {
            if (_tornDown || Controller == null) return;
            // L2 診断: すべてのコライダー同期はここを通る（オフラインテストと共有する契約）。
            int l2Session;
            long start;
            bool record = SkirtLayer2Diagnostics.BeginCharaColliderSyncTiming(
                recordCharaTiming, SkirtPipelineDiagnostics.Enabled, SkirtPipelineDiagnostics.Session,
                out l2Session, out start);
            var timing = default(Layer2ColliderSyncTiming);
            // プールは共有。ジオメトリ計算はプール側（キャラあたり 1 回）で行い、
            // ここではグループ別 Enabled フラグの配布のみを行う。
            var groupMask = _groupConfig != null ? _groupConfig.ColliderMask : BodyColliderPartMask.None;
            OuterPusherResolution decision = ResolveEffectiveOuterPusher(config);
            bool hasSurfaceConsumer = SkirtLayer2Diagnostics.HasSurfaceColliderConsumer(decision);
            _colliderBridge.SyncEveryFrame(
                Controller, _effectiveConfig ?? config,
                groupMask, decision.EffectiveLayer2Enabled, decision.EffectiveUseHandArmOuterPusher,
                hasSurfaceConsumer, ref timing);
            SkirtLayer2Diagnostics.EndCharaColliderSyncTiming(record, l2Session, start, ref timing);
        }

        /// <summary>次の計算の前に、拘束の基準長を更新するよう予約する。</summary>
        public void RequestRefreshConstraintLengths()
        {
            if (_tornDown || Controller == null) return;
            Controller.RequestRefreshConstraintLengths();
        }

        /// <summary>SPCR 自身が休止させている DynamicBone を収集する（検出時に「元から無効」と誤認しないため）。</summary>
        public void CollectManagedDynamicBones(HashSet<DynamicBone> target)
        {
            if (target == null) return;
            for (int i = 0; i < _leasedDynamicBones.Count; i++)
            {
                var db = _leasedDynamicBones[i];
                if (db != null) target.Add(db);
            }
            for (int i = 0; i < _savedDynamicBones.Count; i++)
            {
                var db = _savedDynamicBones[i].Component;
                if (db != null) target.Add(db);
            }
        }

        /// <summary>
        /// Rest 姿勢の採取時に基準値を保存するボーンとして、スカートの親ボーンと体型ボーンを物理へ渡す。
        /// 体型ボーンがない場合は、鮮度を確認できないため基準なしとする。
        /// </summary>
        private void AssignRestBaselineBones()
        {
            if (BodyShapeBones == null || BodyShapeBones.Count == 0)
            {
                Controller.SetRestBaselineBones(null);
                return;
            }
            var bones = new List<Transform>();
            var seen = new HashSet<Transform>();
            CollectWatchedParentBones(bones, seen);
            for (int i = 0; i < BodyShapeBones.Count; i++)
                if (BodyShapeBones[i] != null && seen.Add(BodyShapeBones[i])) bones.Add(BodyShapeBones[i]);
            Controller.SetRestBaselineBones(bones.ToArray());
        }

        /// <summary>拘束の基準長を採取した回数（Rest 世代）。物理がなければ 0。</summary>
        internal int RestGeneration => !_tornDown && Controller != null ? Controller.RestGeneration : 0;

        /// <summary>チェーンが環状につながっているか（実際の横拘束の構成に基づく）。</summary>
        internal bool IsGrabChainLoop => Controller != null && Controller._IsLoopRootPoints;

        /// <summary>現在の拘束長が、採取時の親・体型のまま使えるかを判定する。</summary>
        internal SkirtRestFreshness EvaluateRestFreshness()
        {
            return !_tornDown && Controller != null ? Controller.EvaluateRestFreshness() : SkirtRestFreshness.Unknown;
        }

        /// <summary>有効な構造辺と固定ポイントを布長グラフへ書き込む。</summary>
        /// <param name="graph">書き込み先。以前の内容は消去される。</param>
        /// <param name="maxReachScale">縦方向の最大到達倍率。</param>
        /// <returns>物理が構築済みで、書き込めた場合は true。</returns>
        internal bool TryFillClothPathGraph(SkirtClothPathGraph graph, float maxReachScale)
        {
            return !_tornDown && Controller != null && Controller.TryFillClothPathGraph(graph, maxReachScale);
        }

        /// <summary>ポイントの現在のワールド位置を返す。番号は構築済みの範囲内であること。</summary>
        internal Vector3 GetGrabPointPosition(int pointIndex)
        {
            return Controller.PointTbl[pointIndex].transform.position;
        }

        /// <summary>変化を監視するボーンとして、基準ボーン、チェーンの根、根から最大 6 階層上までの親を収集する。基準ボーンに達したらそこで止める。</summary>
        /// <param name="target">収集先。</param>
        /// <param name="seen">重複を防ぐための収集済み集合。複数インスタンスで共有できる。</param>
        public void CollectWatchedParentBones(List<Transform> target, HashSet<Transform> seen)
        {
            if (_tornDown || Controller == null || target == null || seen == null) return;
            if (Controller._RootTransform != null && seen.Add(Controller._RootTransform))
                target.Add(Controller._RootTransform);

            var roots = Controller._RootPointTbl;
            if (roots == null) return;
            for (int i = 0; i < roots.Length; i++)
            {
                var pt = roots[i];
                if (pt == null) continue;
                var tr = pt.transform;
                if (seen.Add(tr)) target.Add(tr);

                Transform cur = tr.parent;
                for (int hops = 0; hops < 6 && cur != null; hops++)
                {
                    if (seen.Add(cur)) target.Add(cur);
                    if (cur == Controller._RootTransform) break;
                    cur = cur.parent;
                }
            }
        }

        /// <summary>コライダーの状態を診断ダンプへ追記する。</summary>
        public void AppendColliderDiagnostics(StringBuilder sb, SPCRSkirtConfig config)
        {
            _colliderBridge.AppendDiagnostics(sb, _effectiveConfig ?? config);
        }

        /// <summary>L2 の稼働状況、デフォーマごとの状態、スキップ理由、マネージャの集計を診断ダンプへ追記する。</summary>
        public void AppendSurfaceDeformDiagnostics(StringBuilder sb)
        {
            if (sb == null) return;

            var cfg = _effectiveConfig;
            bool enabled = cfg != null && cfg.EnableSurfaceDeform;
            OuterPusherResolution decision = ResolveEffectiveOuterPusher(cfg);
            string outerOwner = decision.EffectiveUseHandArmOuterPusher ? "L2" : "L1";
            sb.AppendLine(
                $"    SurfaceDeform: Enabled={enabled} Availability={decision.Availability}" +
                $" Operational={decision.OperationalDeformerCount}/{_deformers.Count}" +
                $" Skipped={_skippedDeformerRecords.Count} OuterOwner={outerOwner}" +
                $" l2FallbackToL1={decision.FallbackToLayer1}");

            for (int i = 0; i < _deformers.Count; i++)
            {
                var deformer = _deformers[i];
                if (deformer == null)
                {
                    sb.AppendLine("      * (null deformer)");
                    continue;
                }

                var smr = deformer.Renderer;
                string mesh = smr != null && smr.gameObject != null
                    ? smr.gameObject.name
                    : (!string.IsNullOrEmpty(deformer.CachedRendererName) ? deformer.CachedRendererName : "?");
                bool isOp = deformer.IsOperationalFor(decision.EffectiveLayer2Enabled);
                string reasonSuffix = isOp
                    ? string.Empty
                    : $" reason={deformer.DescribeNonOperationalReason(decision.EffectiveLayer2Enabled)}";
                sb.AppendLine($"      * '{mesh}' verts={deformer.VertexCount} groups={deformer.GroupCount} clusters={deformer.ClusterCount}" +
                              $" state={deformer.State} operational={isOp}{reasonSuffix}" +
                              $" activeVerts={deformer.ActiveVertexCount} clone={deformer.IsCloneActive} residual={deformer.HasResidual}" +
                              $" maxOffset={deformer.MaxLocalOffsetMm:F1}mm" +
                              $" maxWorld={deformer.MaxWorldOffsetMm:F1}mm invFallback={deformer.InverseFallbackCount}");
            }

            for (int i = 0; i < _skippedDeformerRecords.Count; i++)
            {
                var rec = _skippedDeformerRecords[i];
                sb.AppendLine($"      * [skipped] '{rec.SmrName}' reason={rec.Reason}");
            }

            var manager = SkirtSurfaceDeformManager.Instance;
            if (manager == null)
            {
                sb.AppendLine("      Manager: not created");
            }
            else
            {
                sb.AppendLine($"      Manager: Last={manager.LastFrameMs:F3}ms Avg={manager.AvgFrameMs:F3}ms Registered={manager.RegisteredCount}" +
                              $" SceneCols={manager.SceneColliderCount} Outer={manager.SceneOuterPusherCount} StudioCols={manager.StudioColliderCount}" +
                              $" ActiveVerts={manager.ActiveVertexCount} Rest={manager.StateRestCount} Active={manager.StateActiveCount}" +
                              $" Settled={manager.StateSettledCount} Susp={manager.StateSuspendedCount}" +
                              $" L1ClockMissing={manager.L1ClockMissingCount}");
            }

            var l2 = SkirtLayer2Diagnostics.Recorder;
            var counters = l2.Counters;
            sb.AppendLine($"      L2Diag(all instances): recording={l2.Enabled} session={l2.Session} window={l2.WindowState}" +
                          $" samples={l2.SampleCount} workUploads={counters.WorkUploads} originalUploads={counters.OriginalUploads}" +
                          $" settleSkips={counters.SettleSkips} restSkips={counters.RestSkips} skippedSmrs={counters.SkippedSmrs}");
        }

        /// <summary>グループの実効設定を解決し直して Controller へ反映する。1 本鎖の横拘束などは強制的に OFF にする。</summary>
        /// <param name="config">キャラ共通の設定。</param>
        /// <param name="resolvedCfg">解決した実効設定。</param>
        /// <param name="topologyChanged">拘束の有無や環状設定が変わり、接続の再構築が必要か。</param>
        private void ApplyConfigToControllerCore(
            SPCRSkirtConfig config,
            out SPCRSkirtConfig resolvedCfg,
            out bool topologyChanged)
        {
            _baseEnableSurfaceDeform = config.EnableSurfaceDeform;
            _groupConfig = config.FindGroup(PhysicsGroupId);
            _appliedGroupEnableSurfaceDeform = _groupConfig != null
                ? _groupConfig.EnableSurfaceDeform
                : _baseEnableSurfaceDeform;
            UsesCustomSlotPhysics = _groupConfig != null && _groupConfig.CustomPhysics != null;
            _effectiveConfig = ResolveEffectiveConfig(config, PhysicsGroupId);
            var cfg = _effectiveConfig;
            resolvedCfg = cfg;

            // 1 本鎖は横拘束・SurfaceFace・RingAntiTwist・_IsLoopRootPoints を常に強制 OFF する。
            // 判定は純 C# コア（SkirtGroupLogic.ResolveChainConstraintFlags）へ委譲する。
            // チェーン数が 0 の場合はゲート処理を行わない（未ビルド状態）。
            int effectiveChainCount = ChainCount;
            bool singleChain = IsSingleChainAllowed(effectiveChainCount);
            if (effectiveChainCount >= 1)
            {
                var chainFlags = SkirtGroupLogic.ResolveChainConstraintFlags(effectiveChainCount);
                if (chainFlags.DisableHorizontal)
                {
                    cfg.IsComputeStructuralHorizontal = false;
                    cfg.IsComputeBendingHorizontal = false;
                    cfg.IsComputeShear = false;
                }
                if (chainFlags.DisableRingAntiTwist)
                {
                    cfg.RingAntiTwist = 0f;
                }
            }

            bool resolvedLoop = singleChain ? false : cfg.ResolveIsLoop(AutoIsLoop);
            topologyChanged =
                Controller._IsLoopRootPoints != resolvedLoop ||
                Controller._IsComputeStructuralVertical != cfg.IsComputeStructuralVertical ||
                Controller._IsComputeStructuralHorizontal != cfg.IsComputeStructuralHorizontal ||
                Controller._IsComputeShear != cfg.IsComputeShear ||
                Controller._IsComputeBendingVertical != cfg.IsComputeBendingVertical ||
                Controller._IsComputeBendingHorizontal != cfg.IsComputeBendingHorizontal;

            cfg.ApplyTo(Controller, resolvedLoop, _groupConfig != null ? _groupConfig.MovableLimitRadius : -1f);
            ComposeTimelineWhileRunning();
            Controller.ExecutionOrder = _groupConfig != null && _groupConfig.ExecutionOrder == 1
                ? SPCRJointDynamicsController.eExecutionOrder.AfterDefault
                : SPCRJointDynamicsController.eExecutionOrder.Default;
        }

        /// <summary>インスタンスを作り直さずに設定を反映する。接続が変わる場合だけ再初期化し、FK による一時停止中は復帰まで保留する。</summary>
        public void ApplyConfigInPlace(SPCRSkirtConfig config)
        {
            if (_tornDown || Controller == null || config == null) return;
            if (_pausedForFk)
            {
                // FK2 / R07: FK 中は接続再初期化（InitializeAll 姿勢書戻し）や新規 L2 非休止登録を行わず保留する。
                _hasPendingFkConfig = true;
                return;
            }

            ApplyConfigToControllerCore(config, out var cfg, out bool topologyChanged);
            if (topologyChanged)
            {
                Controller.UpdateJointConnection();
                Controller.ImmediateParameterReflection();
            }
            else
            {
                Controller.RefreshRuntimeParametersInPlace();
            }
            SyncDeformerConfig(cfg);
            SyncColliders(config);
        }

        /// <summary>Studio の FK 用に一時停止する。L2 と L1 を止め、クローン分離したボーンの割り当てを一時的に元へ戻す。</summary>
        internal void EnterFkPause()
        {
            if (_tornDown) return;
            _pausedForFk = true;
            PauseDeformers();
            if (Controller != null)
            {
                Controller.PauseRuntimeForFk();
            }
            _detachedHandle?.SetTemporarilyRestored(true);
        }

        /// <summary>FK 用の一時停止状態を保証する。すでに停止中でも、再開してしまった部分を安全に止め直す。</summary>
        internal void RefreshFkPauseIdempotent()
        {
            if (_tornDown) return;
            if (!_pausedForFk)
            {
                EnterFkPause();
                return;
            }
            PauseDeformers();
            if (Controller != null && Controller.IsRuntimeActive)
            {
                Controller.PauseRuntimeForFk();
            }
            _detachedHandle?.SetTemporarilyRestored(true);
        }

        /// <summary>FK からの復帰に備え、一時的に元へ戻していたクローンボーンの割り当てを再接続する。</summary>
        internal void ReconnectDetachedBonesForFkResume()
        {
            if (_tornDown) return;
            _detachedHandle?.SetTemporarilyRestored(false);
        }

        /// <summary>FK 中に保留した設定を、ジョブを初期化せずに反映する。</summary>
        /// <param name="config">キャラ共通の設定。</param>
        /// <param name="forceRefreshConfig">保留がなくても反映するか。</param>
        internal void ApplyConfigWithoutInitBeforeFkResume(SPCRSkirtConfig config, bool forceRefreshConfig)
        {
            if (_tornDown || Controller == null || config == null) return;
            if (!forceRefreshConfig && !_hasPendingFkConfig) return;
            _hasPendingFkConfig = false;
            if (!Controller.HasValidPoints()) return;

            ApplyConfigToControllerCore(config, out _, out bool topologyChanged);
            if (topologyChanged)
            {
                // R07 / FK2: 非稼働時の ImmediateParameterReflection() / InitializeAll() は呼ばず、接続のみ更新する。
                Controller.UpdateJointConnection();
            }
        }

        /// <summary>所有する DynamicBone を休止状態へ戻す。</summary>
        internal void ReapplyOwnedDynamicBonesDisable()
        {
            if (_tornDown) return;
            // Studio の ActiveFK(false) に再有効化されないよう、所有するバニラの DynamicBone を休止状態に保つ
            // （このインスタンスが所有しない B2 の保護対象 DB には決して触れない）。
            if (_dbLeaseRegistry != null)
            {
                for (int i = 0; i < _leasedDynamicBones.Count; i++)
                {
                    _dbLeaseRegistry.ReapplyDisableIfManaged(_leasedDynamicBones[i]);
                }
            }
            for (int i = 0; i < _savedDynamicBones.Count; i++)
            {
                var db = _savedDynamicBones[i].Component;
                if (db != null) db.enabled = false;
            }
        }

        /// <summary>P1-01: この実体が停止・復元権限を持つ DB だけを収集する（保護 DB・未所有 DB は含まない）。</summary>
        internal void CollectOwnedDynamicBones(ICollection<DynamicBone> target)
        {
            if (target == null) return;
            for (int i = 0; i < _leasedDynamicBones.Count; i++)
            {
                var db = _leasedDynamicBones[i];
                if (db != null) target.Add(db);
            }
            for (int i = 0; i < _savedDynamicBones.Count; i++)
            {
                var db = _savedDynamicBones[i].Component;
                if (db != null) target.Add(db);
            }
        }

        /// <summary>FK 停止から Controller を再開する。成功した場合だけ一時停止状態を解除し、コライダーを同期する。</summary>
        /// <returns>ジョブが初期化され、稼働を再開できた場合は true。</returns>
        internal bool TryActivateControllerForFkResume(SPCRSkirtConfig config)
        {
            if (_tornDown || Controller == null || !Controller.HasValidPoints() || Controller._RootTransform == null)
            {
                return false;
            }
            bool activated = Controller.ResumeRuntimeFromFk();
            if (!activated || !Controller.IsJobInitialized || !Controller.IsRuntimeActive)
            {
                return false;
            }
            _pausedForFk = false;
            _hasPendingFkConfig = false;
            if (config != null)
            {
                SyncColliders(config);
            }
            return true;
        }

        /// <summary>FK からの復帰後に L2 を再開または再構築し、コライダーを同期する。実効 OFF ならデフォーマを破棄する。</summary>
        /// <param name="config">キャラ共通の設定。</param>
        /// <param name="forceRebuildDeformers">既存のデフォーマを再利用せず、必ず作り直すか。</param>
        internal void CompleteDeformersAfterFkResume(SPCRSkirtConfig config, bool forceRebuildDeformers)
        {
            if (_tornDown) return;
            var cfg = _effectiveConfig ?? config;
            bool surfaceDeformEnabled = cfg != null && cfg.EnableSurfaceDeform;
            if (!surfaceDeformEnabled)
            {
                DisposeDeformers();
                SyncColliders(config ?? cfg);
                return;
            }
            if (forceRebuildDeformers || !_deformersBuiltForCurrentConfig || _retryMeshReservation)
            {
                RebuildDeformers(_chaControl, _group, cfg);
                ResetDeformerResiduals();
                SyncColliders(config ?? cfg);
                return;
            }
            for (int i = 0; i < _deformerRegistrations.Count; i++)
            {
                var registration = _deformerRegistrations[i];
                if (registration != null) registration.Config = cfg;
            }
            ResumeDeformers();
            SyncColliders(config ?? cfg);
        }

        /// <summary>Studio の FK 状態に合わせて一時停止または復帰する。復帰に失敗した場合は <see cref="Teardown"/> で元の状態へ戻す。</summary>
        public void SetPausedForFk(bool fkActive)
        {
            if (_tornDown) return;
            if (fkActive)
            {
                if (_pausedForFk) RefreshFkPauseIdempotent();
                else EnterFkPause();
                return;
            }

            if (!_pausedForFk)
            {
                ReapplyOwnedDynamicBonesDisable();
                return;
            }

            ReconnectDetachedBonesForFkResume();
            ApplyConfigWithoutInitBeforeFkResume(_effectiveConfig, forceRefreshConfig: false);
            ReapplyOwnedDynamicBonesDisable();
            if (!TryActivateControllerForFkResume(_effectiveConfig))
            {
                Teardown(true);
                return;
            }
            CompleteDeformersAfterFkResume(_effectiveConfig, forceRebuildDeformers: false);
        }

        /// <summary>次の計算でのワープを要求し、L2 の残留変形をリセットする。FK による一時停止中は何もしない。</summary>
        public void Warp()
        {
            if (!_tornDown && !_pausedForFk && Controller != null)
            {
                Controller.Warp();
                ResetDeformerResiduals();
            }
        }

        /// <summary>現在の姿勢に合わせて布を即座に落ち着かせ、L2 の残留変形をリセットする。FK による一時停止中は何もしない。</summary>
        /// <param name="config">事前にコライダーを同期するための設定。null の場合は同期を省く。</param>
        public void SettlePhysics(SPCRSkirtConfig config)
        {
            if (!_tornDown && !_pausedForFk && Controller != null)
            {
                if (config != null) SyncColliders(config);
                Controller.SettlePhysics();
                ResetDeformerResiduals();
            }
        }

        /// <summary>物理をリセットする。設定で AutoSettleOnInit が有効なら Settle を行い、それ以外は再初期化を伴うリセットを行う。</summary>
        public void ResetPhysics(SPCRSkirtConfig config = null)
        {
            if (!_tornDown && !_pausedForFk && Controller != null)
            {
                if (config != null && config.AutoSettleOnInit)
                {
                    SettlePhysics(config);
                }
                else
                {
                    Controller.ResetPhysics(0.01f, true);
                    ResetDeformerResiduals();
                }
            }
        }

        /// <summary>
        /// インスタンスを解体し、L2、Weight Cleanup、L1、追加したコンポーネント、クローンボーンをすべて解放する。繰り返し呼んでも安全。
        /// クローン分離も FK 停止もしていない場合は、可動ボーンを初期ローカル姿勢へ戻す。
        /// </summary>
        /// <param name="restoreDynamicBones">休止させた DynamicBone の enabled を元に戻すか。</param>
        public void Teardown(bool restoreDynamicBones)
        {
            if (_tornDown) return;
            _tornDown = true;
            _hasPendingFkConfig = false;
            _initialSettleRan = false;

            _grabChains = null;
            _initialChainAnglesRad = null;
            _initialChainAnglesValid = null;
            HasValidInitialChainAngles = false;
            InitialChainAngleDepth = -1;
            MaxBuiltDepth = 0;
            for (int i = 0; i < _grabSlotApplied.Length; i++)
            {
                _grabSlotApplied[i] = false;
            }

            DisposeDeformers();
            DisposeWeightCleaners();
            _chaControl = null;
            _group = null;

            if (!HasDetachedBones && !_pausedForFk && Controller != null && Controller.PointTbl != null)
            {
                var pts = Controller.PointTbl;
                for (int i = 0; i < pts.Length; i++)
                {
                    var pt = pts[i];
                    if (pt != null && !pt._IsFixed && pt._HasCapturedInitialLocal && pt.transform != null)
                    {
                        pt.transform.localPosition = pt._LocalPosition;
                        pt.transform.localRotation = pt._LocalRotation;
                    }
                }
            }

            if (Controller != null)
            {
                Controller.DeactivateRuntime();
                Controller = null;
            }

            if (_controllerGo != null)
            {
                Object.DestroyImmediate(_controllerGo);
                _controllerGo = null;
            }

            _colliderBridge.Dispose();

            for (int i = 0; i < _addedPoints.Count; i++)
            {
                if (_addedPoints[i] != null)
                {
                    Object.DestroyImmediate(_addedPoints[i]);
                }
            }
            _addedPoints.Clear();

            _detachedHandle?.Dispose();
            _detachedHandle = null;

            if (_dbLeaseRegistry != null)
            {
                for (int i = 0; i < _leasedDynamicBones.Count; i++)
                {
                    _dbLeaseRegistry.Release(_leasedDynamicBones[i], restoreDynamicBones);
                }
                _leasedDynamicBones.Clear();
                _dbLeaseRegistry = null;
            }
            if (restoreDynamicBones)
            {
                for (int i = 0; i < _savedDynamicBones.Count; i++)
                {
                    var saved = _savedDynamicBones[i];
                    if (saved.Component != null)
                    {
                        saved.Component.enabled = saved.OriginalEnabled;
                    }
                }
            }
            _savedDynamicBones.Clear();
        }
    }
}
