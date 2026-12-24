using System.Collections.Generic;
using System.Reflection;
using System.Text;
using SPCRSkirt.Collider;
using SPCRSkirt.Config;
using SPCRSkirt.Deform;
using SPCR;
using UnityEngine;

namespace SPCRSkirt.Core
{
    public struct BoneLocalPose
    {
        public Vector3 LocalPosition;
        public Quaternion LocalRotation;
    }

    public class SkirtSpcrInstance
    {
        internal int OutfitGeneration { get; set; }
        private bool _retryMeshReservation;
        private bool _retryWeightReservation;
        internal bool HasPendingMeshReservationRetry => !_tornDown && _retryMeshReservation;
        internal bool HasPendingWeightReservationRetry => !_tornDown && _retryWeightReservation;
        internal bool HasPendingReservationRetry => !_tornDown && (_retryMeshReservation || _retryWeightReservation);

        private struct SkippedSmrDiagnostic
        {
            public string SmrName;
            public string Reason;
        }
        private static readonly MethodInfo DynamicBoneInitTransformsMethod =
            typeof(DynamicBone).GetMethod("InitTransforms", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo DynamicBoneParticlesField =
            typeof(DynamicBone).GetField("m_Particles", BindingFlags.Instance | BindingFlags.NonPublic);
        private static FieldInfo DynamicBoneParticleTransformField;

        private struct SavedDynamicBoneState
        {
            public DynamicBone Component;
            public bool OriginalEnabled;
        }

        /// <summary>1 つの DynamicBone が担当するサブツリーにだけ適用する m_Exclusions / m_notRolls。</summary>
        private sealed class DbBoneFilter
        {
            public readonly HashSet<Transform> Exclusions = new HashSet<Transform>();
            public readonly HashSet<Transform> NotRolls = new HashSet<Transform>();
        }

        private struct TransformChainHierarchy : ISkirtBoneHierarchy<Transform>
        {
            public DbBoneFilter Filter;
            public HashSet<Transform> ReadableWeightedBones;
            public bool HasReadableWeightInfo;

            public bool IsNull(Transform node) { return node == null; }
            public int GetChildCount(Transform node) { return node != null ? node.childCount : 0; }
            public Transform GetChild(Transform node, int index) { return node.GetChild(index); }
            public bool IsExcluded(Transform node) { return Filter != null && Filter.Exclusions.Contains(node); }
            public bool IsNotRoll(Transform node) { return Filter != null && Filter.NotRolls.Contains(node); }
            public bool HasReadableBoneWeight(Transform node)
            {
                return HasReadableWeightInfo && ReadableWeightedBones != null && ReadableWeightedBones.Contains(node);
            }
        }

        public string GroupId { get; private set; }
        public string SlotKey { get; private set; }
        public IList<string> SlotKeys => _slotKeys;
        public int EffectiveMaxDepth { get; private set; }

        /// <summary>所属する物理グループの安定識別子（"skirt" / "grp_1" 等）。</summary>
        public string PhysicsGroupId { get; private set; } = PhysicsGroupIds.Default;

        /// <summary>ボーンクローン（DetachedSlotHandle）を持つインスタンスか。FK 一時復元・Teardown 張り戻し判定用。</summary>
        public bool HasDetachedBones => _detachedHandle != null;
        /// <summary>このスロット専用の個別物理（内部 Detach）を使うか。Timeline / GCT 共通物理 setter のスキップ判定用。</summary>
        public bool UsesCustomSlotPhysics { get; private set; }
        public SkirtSlotKind Kind { get; private set; }
        public SkirtAttachRegion AttachRegion { get; private set; }
        public bool AutoIsLoop { get; private set; }
        public bool IsStandardSkirt { get; private set; }
        public string RadialSortSummary { get; private set; } = string.Empty;
        public SPCRJointDynamicsController Controller { get; private set; }
        public int PointCount => Controller != null && Controller.PointTbl != null ? Controller.PointTbl.Length : 0;
        public int ConstraintCount => Controller != null ? Controller.ActiveConstraintCount : 0;
        public int ColliderCount => _colliderBridge.BridgedCount;
        public int TrimmedBoneCount { get; private set; }
        internal SkirtBranchCounts Branches { get; private set; }
        public int NotRollsSkippedCount { get; private set; }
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
        public bool IsPausedForFk => _pausedForFk;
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
        public HashSet<Transform> MovableBones => _movableBones;
        public HashSet<Transform> FixedRootBones => _fixedRootBones;

        private readonly bool[] _grabSlotApplied = new bool[SPCRSkirtConfig.MaxGrabSlots];
        private readonly bool[] _grabAutoLocked = new bool[SPCRSkirtConfig.MaxGrabSlots];
        private readonly int[] _grabAutoLockedPoint = new int[SPCRSkirtConfig.MaxGrabSlots];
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

        private struct BuiltChainPointSource : ISkirtGrabChainPointSource
        {
            public int[][] Chains;
            public SPCRJointDynamicsPoint[] PointTbl;

            public int GetChainPathLength(int chainIndex)
            {
                if (Chains == null || chainIndex < 0 || chainIndex >= Chains.Length) return 0;
                var path = Chains[chainIndex];
                return path != null ? path.Length : 0;
            }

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

        public string OriginSlotKey { get; private set; } = string.Empty;
        public int GrabChainCount => _grabChains != null ? _grabChains.Length : 0;
        public bool HasValidInitialChainAngles { get; private set; }
        public int InitialChainAngleDepth { get; private set; } = -1;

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

            // Restore initial/bind local poses before sorting & capturing SPCR rest lengths so
            // rebuilding mid-animation never bakes swayed bone transforms into rest constraints.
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

            // Build SPCRJointDynamicsPoint hierarchy on skirt bones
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

            // Upper-body / head attached independent groups: head, neck and upper-chest colliders do not exist in
            // BodyMesh mode, so prefer the original DynamicBoneColliders and stop Settle from unburying on thighs.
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

            // グループの実行順（0=Default / 1=AfterDefault）を反映する。
            if (_groupConfig != null && _groupConfig.ExecutionOrder == 1)
            {
                Controller.ExecutionOrder = SPCRJointDynamicsController.eExecutionOrder.AfterDefault;
            }
            else
            {
                Controller.ExecutionOrder = SPCRJointDynamicsController.eExecutionOrder.Default;
            }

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

        private void BuildMovableDescendants()
        {
            var points = new List<Transform>(_movableBones);
            for (int i = 0; i < points.Count; i++)
                AddMovableDescendants(points[i], _movableBoneDepths[points[i]]);
        }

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

        public Dictionary<Transform, int> BonePointDepth => _pointNormalizedDepths;
        public int DeformerPriority => GetDeformerPriority(_group);

        public void RebuildDeformers()
        {
            if (_tornDown) return;
            RebuildDeformers(_chaControl, _group, _effectiveConfig);
            SyncColliders(_effectiveConfig);
        }

        internal void RebuildDeformersCore()
        {
            if (_tornDown) return;
            RebuildDeformers(_chaControl, _group, _effectiveConfig);
        }

        public float GetWeightCleanupStrength(SPCRSkirtConfig config)
        {
            var gc = config != null ? config.FindGroup(PhysicsGroupId) : null;
            return gc != null ? gc.WeightCleanupStrength : 0f;
        }

        public bool HasPendingWeightCleanupChange(SPCRSkirtConfig config)
        {
            if (_tornDown) return false;
            float next = GetWeightCleanupStrength(config);
            if (float.IsNaN(_appliedWeightCleanupStrength) || _retryWeightReservation) return true;
            return GctValueGate.FloatChanged(_appliedWeightCleanupStrength, next);
        }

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

        private static void DisposeCleaner(SkirtMeshWeightCleaner cleaner)
        {
            try { cleaner?.Dispose(); }
            catch (System.Exception ex) { SpcrSkirtPlugin.Log?.LogWarning("[WeightCleanup] Release failed: " + ex); }
        }

        public void DisposeWeightCleaners()
        {
            for (int i = 0; i < _weightCleaners.Count; i++)
            {
                DisposeCleaner(_weightCleaners[i]);
            }
            _weightCleaners.Clear();
        }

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

                    // No mutation of the previous registration until the whole candidate is ready.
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

        private static void RestoreInitialBonePoses(
            DetectedSkirtGroup group,
            HashSet<Transform> exclusions,
            HashSet<Transform> notRolls,
            Dictionary<Transform, BoneLocalPose> initialPoseCache)
        {
            if (group == null || group.DetachedHandle != null) return;

            // 1. Prefer source DynamicBone's captured initial local transforms (exact prefab/attach pose).
            // Only fall back to mesh bindposes if no source DynamicBone holds initialized particles.
            // DBs loaded with enabled=false have no particles yet and must not force the bindpose fallback.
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
                        // Ignore uninitialized DynamicBone instances.
                    }
                }
            }

            if (validDbCount > 0 && restoredDbCount == validDbCount)
            {
                // Restore/record initial poses for bones unmanaged by DynamicBone.InitTransforms()
                // (e.g. original m_notRolls bones excluded from DynamicBone.m_Particles).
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

            // 2. Fallback: restore from mesh bindposes only when DynamicBone had no captured initial transforms.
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
                // Skip mirrored / negatively-scaled bindpose matrices where LookRotation would flip the bone.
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

        private static void AddRenderersFrom(GameObject root, List<SkinnedMeshRenderer> output)
        {
            if (root == null) return;
            var smrs = root.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            for (int i = 0; i < smrs.Length; i++)
            {
                if (smrs[i] != null && !output.Contains(smrs[i])) output.Add(smrs[i]);
            }
        }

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

        private bool ReleaseRegistrationForHandoff(SkirtSurfaceDeformManager.Registration registration)
        {
            bool ok = ReleaseRegistration(registration);
            if (!_tornDown && !_disposingAllDeformers)
            {
                SyncColliders(_effectiveConfig);
            }
            return ok;
        }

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

        private void PauseDeformers()
        {
            for (int i = 0; i < _deformers.Count; i++)
            {
                SetFkPause(_deformers[i], true);
            }
        }

        private void ResumeDeformers()
        {
            for (int i = 0; i < _deformers.Count; i++)
            {
                SetFkPause(_deformers[i], false);
            }
        }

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
        /// この確定値が全デフォーマゲート（:257 / :531 / :1030 相当）へ一貫して反映される。
        /// </summary>
        private static SPCRSkirtConfig ResolveEffectiveConfig(SPCRSkirtConfig baseConfig, string groupId)
        {
            if (baseConfig == null) return baseConfig;

            var group = baseConfig.FindGroup(groupId);
            if (group == null)
            {
                // グループ未定義（既定グループ等）はキャラ共通物理をそのまま使う。
                return baseConfig;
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

                // Unreadable mesh fallback: keep smr.bones bindings separate so hasReadableWeightInfo stays false (H1).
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

        public void ClearGrabMapping(int slot)
        {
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

        public void SetGrabGlobalTuning(float maxReachScale, int spreadHops)
        {
            if (!_tornDown && Controller != null) Controller.SetGrabGlobalTuning(maxReachScale, spreadHops);
        }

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
                // A paused frame has no new sample. Keep the last resolved input for this binding.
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

        public void ClearAllGrabSlots()
        {
            for (int i = 0; i < _grabSlotApplied.Length; i++)
            {
                ClearGrabSlot(i);
            }
        }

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

        public void SetRuntimeBlendRatio(float blendRatio)
        {
            if (_tornDown || Controller == null) return;
            Controller._BlendRatio = Mathf.Clamp01(blendRatio);
        }

        public void SetHorizontalTensionInPlace(float horizontalTension)
        {
            if (_tornDown || Controller == null) return;
            horizontalTension = IsFinite(horizontalTension) ? Mathf.Clamp01(horizontalTension) : 0.65f;
            if (Controller.IsJobInitialized && !GctValueGate.FloatChanged(Controller._HorizontalTension, horizontalTension)) return;
            Controller.SetHorizontalTensionInPlace(horizontalTension);
        }

        public void SetHorizontalCompressionInPlace(float horizontalCompression)
        {
            if (_tornDown || Controller == null) return;
            horizontalCompression = IsFinite(horizontalCompression) ? Mathf.Clamp01(horizontalCompression) : 0.45f;
            if (Controller.IsJobInitialized && !GctValueGate.FloatChanged(Controller._HorizontalCompression, horizontalCompression)) return;
            Controller.SetHorizontalCompressionInPlace(horizontalCompression);
        }

        public void SetFakeWavePowerInPlace(float power)
        {
            if (_tornDown || Controller == null) return;
            Controller._FakeWavePower = power;
        }

        public void SetFakeWaveSpeedInPlace(float speed)
        {
            if (_tornDown || Controller == null) return;
            Controller._FakeWaveSpeed = speed;
        }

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

        public bool HasAnyOperationalDeformer()
        {
            return ResolveEffectiveOuterPusher(_effectiveConfig).HasOperationalDeformer;
        }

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

        public void SyncColliders(SPCRSkirtConfig config)
        {
            SyncColliders(config, true);
        }

        /// <param name="recordCharaTiming">
        /// false only for the resync issued inside the manager tick: that time already belongs to the
        /// "Manager" interval, and L2Total = CharaColliderSync + Manager must stay non-overlapping (N11).
        /// </param>
        internal void SyncColliders(SPCRSkirtConfig config, bool recordCharaTiming)
        {
            if (_tornDown || Controller == null) return;
            // L2 diagnostics: this is the single choke point of every collider sync (shared contract with offline tests).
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

        public bool RefitBodyMeshColliders(ChaControl chaControl, SPCRSkirtConfig config)
        {
            // プールは共有のため、個別リフィットはここで行わない（プール側の TickGeometry が毎フレーム更新する）。
            return false;
        }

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

        public void AppendColliderDiagnostics(StringBuilder sb, SPCRSkirtConfig config)
        {
            _colliderBridge.AppendDiagnostics(sb, _effectiveConfig ?? config);
        }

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
                              $" Settled={manager.StateSettledCount} Susp={manager.StateSuspendedCount}");
            }

            var l2 = SkirtLayer2Diagnostics.Recorder;
            var counters = l2.Counters;
            sb.AppendLine($"      L2Diag(all instances): recording={l2.Enabled} session={l2.Session} window={l2.WindowState}" +
                          $" samples={l2.SampleCount} workUploads={counters.WorkUploads} originalUploads={counters.OriginalUploads}" +
                          $" settleSkips={counters.SettleSkips} restSkips={counters.RestSkips} skippedSmrs={counters.SkippedSmrs}");
        }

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
            Controller.ExecutionOrder = _groupConfig != null && _groupConfig.ExecutionOrder == 1
                ? SPCRJointDynamicsController.eExecutionOrder.AfterDefault
                : SPCRJointDynamicsController.eExecutionOrder.Default;
        }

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

        internal void ReconnectDetachedBonesForFkResume()
        {
            if (_tornDown) return;
            _detachedHandle?.SetTemporarilyRestored(false);
        }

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

        internal void ReapplyOwnedDynamicBonesDisable()
        {
            if (_tornDown) return;
            // Keep owned vanilla DynamicBones disabled so Studio's ActiveFK(false) doesn't re-enable them
            // (never touch B2 protected DBs that this instance does not own).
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

        public void Warp()
        {
            if (!_tornDown && !_pausedForFk && Controller != null)
            {
                Controller.Warp();
                ResetDeformerResiduals();
            }
        }

        public void SettlePhysics(SPCRSkirtConfig config)
        {
            if (!_tornDown && !_pausedForFk && Controller != null)
            {
                if (config != null) SyncColliders(config);
                Controller.SettlePhysics();
                ResetDeformerResiduals();
            }
        }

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
