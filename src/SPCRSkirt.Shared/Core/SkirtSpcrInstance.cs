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
    public class SkirtSpcrInstance
    {
        private static readonly MethodInfo DynamicBoneInitTransformsMethod =
            typeof(DynamicBone).GetMethod("InitTransforms", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo DynamicBoneParticlesField =
            typeof(DynamicBone).GetField("m_Particles", BindingFlags.Instance | BindingFlags.NonPublic);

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

        public string GroupId { get; private set; }
        public string SlotKey { get; private set; }
        public IList<string> SlotKeys => _slotKeys;
        public int EffectiveMaxDepth { get; private set; }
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

        private GameObject _controllerGo;
        private readonly ColliderBridge _colliderBridge = new ColliderBridge();
        private readonly List<SPCRJointDynamicsPoint> _addedPoints = new List<SPCRJointDynamicsPoint>();
        private readonly List<SavedDynamicBoneState> _savedDynamicBones = new List<SavedDynamicBoneState>();
        private readonly List<string> _slotKeys = new List<string>();
        private DetachedSlotHandle _detachedHandle;
        private SPCRSkirtConfig _effectiveConfig;
        private bool _tornDown = false;
        private ChaControl _chaControl;
        private DetectedSkirtGroup _group;
        private bool _deformersBuiltForCurrentConfig;
        private readonly List<SkirtMeshDeformer> _deformers = new List<SkirtMeshDeformer>();
        private readonly List<SkirtSurfaceDeformManager.Registration> _deformerRegistrations =
            new List<SkirtSurfaceDeformManager.Registration>();
        private int[][] _grabChains;
        private readonly bool[] _grabSlotApplied = new bool[SPCRSkirtConfig.MaxGrabSlots];

        public int GrabChainCount => _grabChains != null ? _grabChains.Length : 0;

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

        public bool Build(ChaControl chaControl, DetectedSkirtGroup group, SPCRSkirtConfig config)
        {
            _chaControl = chaControl;
            _group = group;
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
            EffectiveMaxDepth = group.ExplicitMaxDepth;
            _detachedHandle = group.DetachedHandle;
            AutoIsLoop = group.AutoIsLoop;
            IsStandardSkirt = group.IsStandardSkirt;
            Kind = group.Kind;
            AttachRegion = group.AttachRegion;
            RadialSortSummary = group.RadialSortSummary ?? string.Empty;
            _effectiveConfig = ResolveEffectiveConfig(config, SlotKey);

            var slotOverride = string.IsNullOrEmpty(SlotKey) ? null : config.FindSlotOverride(SlotKey);
            UsesCustomSlotPhysics = slotOverride != null && slotOverride.Mode == SkirtSlotMode.Detach;

            // Collect exclusions & notRolls per source DynamicBone (never union them across the whole group).
            var unionFilter = new DbBoneFilter();
            var filterByDb = new Dictionary<DynamicBone, DbBoneFilter>();
            foreach (var db in group.SourceDynamicBones)
            {
                if (db == null) continue;
                _savedDynamicBones.Add(new SavedDynamicBoneState
                {
                    Component = db,
                    OriginalEnabled = db.enabled
                });
                db.enabled = false;

                var filter = new DbBoneFilter();
                if (db.m_Exclusions != null)
                {
                    foreach (var ex in db.m_Exclusions)
                    {
                        if (ex == null) continue;
                        filter.Exclusions.Add(ex);
                        unionFilter.Exclusions.Add(ex);
                    }
                }
                if (db.m_notRolls != null)
                {
                    foreach (var nr in db.m_notRolls)
                    {
                        if (nr == null) continue;
                        filter.NotRolls.Add(nr);
                        unionFilter.NotRolls.Add(nr);
                    }
                }
                filterByDb[db] = filter;
            }

            // Restore initial/bind local poses before sorting & capturing SPCR rest lengths so
            // rebuilding mid-animation never bakes swayed bone transforms into rest constraints.
            RestoreInitialBonePoses(group, unionFilter.Exclusions);
            if (group.RootChainTransforms.Count >= 2 && group.RootBone != null)
            {
                SkirtDetector.SortChainsRadially(group.RootChainTransforms, group.RootBone, out bool refreshedAutoLoop, out string refreshedSummary);
                group.AutoIsLoop = refreshedAutoLoop;
                AutoIsLoop = refreshedAutoLoop;
                group.RadialSortSummary = refreshedSummary;
                RadialSortSummary = refreshedSummary;
            }

            // Build SPCRJointDynamicsPoint hierarchy on skirt bones
            HashSet<Transform> weightedBones = null;
            bool hasMeshWeightInfo = false;
            if (_effectiveConfig.AutoTrimUnweightedTail)
            {
                if (group.ClothObjects != null && group.ClothObjects.Count > 0)
                {
                    weightedBones = CollectWeightedBones(group.ClothObjects, out hasMeshWeightInfo);
                }
                else if (group.ClothObject != null)
                {
                    weightedBones = CollectWeightedBones(new List<GameObject> { group.ClothObject }, out hasMeshWeightInfo);
                }
            }

            var rootPoints = new List<SPCRJointDynamicsPoint>();
            var visitedBones = new HashSet<Transform>();
            int trimmedCount = 0;
            for (int i = 0; i < group.RootChainTransforms.Count; i++)
            {
                var rootTr = group.RootChainTransforms[i];
                if (rootTr == null) continue;

                // Apply only the exclusions / notRolls owned by the DynamicBone that drives this chain.
                var filter = ResolveChainFilter(rootTr, group.SourceDynamicBones, filterByDb, unionFilter);

                int maxAllowedDepth = int.MaxValue;
                if (EffectiveMaxDepth >= 2)
                {
                    maxAllowedDepth = EffectiveMaxDepth - 1;
                }
                else if (hasMeshWeightInfo && weightedBones != null)
                {
                    int deepest = FindDeepestWeightedDepth(rootTr, 0, filter.Exclusions, new HashSet<Transform>(), weightedBones);
                    if (deepest >= 0)
                    {
                        maxAllowedDepth = Mathf.Max(1, deepest + 1);
                    }
                }

                BuildPointTreeRecursive(rootTr, 0, maxAllowedDepth, filter, visitedBones, _effectiveConfig.PointRadius, null, rootPoints, ref trimmedCount);
            }
            TrimmedBoneCount = trimmedCount;

            if (rootPoints.Count < 2)
            {
                Teardown(true);
                return false;
            }

            // Upper-body / head attached independent groups: head, neck and upper-chest colliders do not exist in
            // BodyMesh mode, so prefer the original DynamicBoneColliders and stop Settle from unburying on thighs.
            bool isUpperAttach = Kind != SkirtSlotKind.SharedBodySkirt &&
                                 (AttachRegion == SkirtAttachRegion.Head || AttachRegion == SkirtAttachRegion.UpperBody);

            var colliderProxies = _colliderBridge.Initialize(chaControl, group.Colliders, _effectiveConfig, isUpperAttach);

            _controllerGo = new GameObject("SPCR_SkirtCtrl_" + GroupId);
            _controllerGo.SetActive(false);
            _controllerGo.transform.SetParent(chaControl.transform, false);

            Controller = _controllerGo.AddComponent<SPCRJointDynamicsController>();
            Controller._DeferAutoInitialize = true;
            Controller.Name = GroupId;
            Controller._RootTransform = group.RootBone != null ? group.RootBone : chaControl.transform;
            Controller._RootPointTbl = rootPoints.ToArray();
            Controller._ColliderTbl = colliderProxies;
            Controller._PassThroughBones = unionFilter.NotRolls.Count > 0 ? unionFilter.NotRolls : null;
            Controller._DisableSettleUnbury = isUpperAttach;

            bool resolvedLoop = _effectiveConfig.ResolveIsLoop(group.AutoIsLoop);
            _effectiveConfig.ApplyTo(Controller, resolvedLoop);

            Controller.UpdateJointConnection();
            BuildGrabChainMap();
            _controllerGo.SetActive(true);
            Controller.enabled = true;
            Controller.ActivateRuntime();

            if (!Controller.IsJobInitialized || !Controller.isActiveAndEnabled)
            {
                Teardown(true);
                return false;
            }

            _colliderBridge.SyncEveryFrame(Controller, _effectiveConfig);
            if (_effectiveConfig.AutoSettleOnInit)
            {
                Controller.SettlePhysics();
            }

            RebuildDeformers(chaControl, group, _effectiveConfig);
            return true;
        }

        private void RebuildDeformers(ChaControl chaControl, DetectedSkirtGroup group, SPCRSkirtConfig config)
        {
            DisposeDeformers();

            if (chaControl == null || group == null || config == null || !config.EnableSurfaceDeform)
                return;
            if (Controller == null || Controller.PointTbl == null || Controller.PointTbl.Length == 0)
                return;

            _deformersBuiltForCurrentConfig = true;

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
                if (!HasDrivenBoneWeight(smr, drivenBones))
                {
                    skipped++;
                    continue;
                }

                var deformer = new SkirtMeshDeformer();
                if (!deformer.Initialize(smr, drivenBones, chaControl))
                {
                    deformer.Dispose();
                    skipped++;
                    continue;
                }

                var registration = SkirtSurfaceDeformManager.Register(
                    deformer, _colliderBridge, Controller, config, chaControl, GetDeformerPriority(group));
                if (registration == null)
                {
                    deformer.Dispose();
                    skipped++;
                    continue;
                }

                if (createdNames.Length > 0) createdNames.Append(", ");
                createdNames.Append(smr.gameObject.name);

                _deformers.Add(deformer);
                _deformerRegistrations.Add(registration);
                created++;
            }

            if (created == 0)
            {
                SpcrSkirtPlugin.Log?.LogWarning(
                    $"[SurfaceDeform] No deformable skirt SMR in group '{group.GroupId}' (skipped {skipped} SMRs).");
            }
            else
            {
                SpcrSkirtPlugin.Log?.LogInfo(
                    $"[SurfaceDeform] Initialized {created} SMR deformer(s) in group '{group.GroupId}': {createdNames} (skipped {skipped} SMRs).");
            }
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

        private static void RestoreInitialBonePoses(DetectedSkirtGroup group, HashSet<Transform> exclusions)
        {
            if (group == null || group.DetachedHandle != null) return;

            // 1. Prefer source DynamicBone's captured initial local transforms (exact prefab/attach pose).
            // Only fall back to mesh bindposes if no source DynamicBone holds initialized particles.
            // DBs loaded with enabled=false have no particles yet and must not force the bindpose fallback.
            int validDbCount = 0;
            int restoredDbCount = 0;
            if (DynamicBoneInitTransformsMethod != null && group.SourceDynamicBones != null)
            {
                for (int i = 0; i < group.SourceDynamicBones.Count; i++)
                {
                    var db = group.SourceDynamicBones[i];
                    if (db == null) continue;
                    try
                    {
                        var particles = DynamicBoneParticlesField?.GetValue(db) as System.Collections.ICollection;
                        if (particles == null || particles.Count == 0) continue;

                        validDbCount++;
                        DynamicBoneInitTransformsMethod.Invoke(db, null);
                        restoredDbCount++;
                    }
                    catch
                    {
                        // Ignore uninitialized DynamicBone instances.
                    }
                }
            }

            if (validDbCount > 0 && restoredDbCount == validDbCount)
            {
                return;
            }

            // 2. Fallback: restore from mesh bindposes only when DynamicBone had no captured initial transforms.
            var renderers = new List<SkinnedMeshRenderer>(8);
            CollectDeformRenderers(group, renderers);
            if (renderers.Count == 0) return;

            var bindPoses = new Dictionary<Transform, Matrix4x4>();
            for (int r = 0; r < renderers.Count; r++)
            {
                var smr = renderers[r];
                if (smr == null || smr.sharedMesh == null) continue;
                var bones = smr.bones;
                var poses = smr.sharedMesh.bindposes;
                if (bones == null || poses == null) continue;
                int count = Mathf.Min(bones.Length, poses.Length);
                for (int b = 0; b < count; b++)
                {
                    var bone = bones[b];
                    if (bone != null && !bindPoses.ContainsKey(bone))
                    {
                        bindPoses[bone] = poses[b];
                    }
                }
            }
            if (bindPoses.Count == 0) return;

            var visited = new HashSet<Transform>();
            for (int i = 0; i < group.RootChainTransforms.Count; i++)
            {
                RestoreSubtreeFromBindPoses(group.RootChainTransforms[i], 0, bindPoses, exclusions, visited);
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

        private static bool HasDrivenBoneWeight(SkinnedMeshRenderer smr, HashSet<Transform> drivenBones)
        {
            if (smr == null || smr.sharedMesh == null || !smr.sharedMesh.isReadable) return false;

            Transform[] bones = smr.bones;
            Matrix4x4[] bindposes = smr.sharedMesh.bindposes;
            if (bones == null || bindposes == null || bones.Length == 0 || bones.Length != bindposes.Length)
                return false;

            BoneWeight[] weights = smr.sharedMesh.boneWeights;
            if (weights == null || weights.Length == 0) return false;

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
            if (group.DetachedHandle != null)
            {
                var detached = group.DetachedHandle.Renderers;
                for (int i = 0; i < detached.Count; i++)
                {
                    if (detached[i] != null && !output.Contains(detached[i])) output.Add(detached[i]);
                }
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

        private void DisposeDeformers()
        {
            _deformersBuiltForCurrentConfig = false;

            for (int i = 0; i < _deformerRegistrations.Count; i++)
            {
                var registration = _deformerRegistrations[i];
                if (registration != null) SkirtSurfaceDeformManager.Unregister(registration.Deformer);
            }
            _deformerRegistrations.Clear();

            for (int i = 0; i < _deformers.Count; i++)
            {
                _deformers[i]?.Dispose();
            }
            _deformers.Clear();
        }

        private void SyncDeformerConfig(SPCRSkirtConfig config)
        {
            if (config == null) return;
            if (!config.EnableSurfaceDeform)
            {
                DisposeDeformers();
                return;
            }

            if (!_deformersBuiltForCurrentConfig)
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
                _deformers[i]?.SetPaused(true);
            }
        }

        private void ResumeDeformers()
        {
            for (int i = 0; i < _deformers.Count; i++)
            {
                var deformer = _deformers[i];
                if (deformer == null) continue;
                deformer.ResyncBones();
                deformer.SetPaused(false);
            }
        }

        private void ResetDeformerResiduals()
        {
            for (int i = 0; i < _deformers.Count; i++)
            {
                SkirtSurfaceDeformManager.RequestForceResetResidual(_deformers[i]);
            }
        }

        private static SPCRSkirtConfig ResolveEffectiveConfig(SPCRSkirtConfig baseConfig, string slotKey)
        {
            if (baseConfig == null || string.IsNullOrEmpty(slotKey)) return baseConfig;
            var ov = baseConfig.FindSlotOverride(slotKey);
            if (ov == null || ov.Mode != SkirtSlotMode.Detach) return baseConfig;

            SPCRSkirtConfig source = ov.CustomPhysics;
            if (source == null && !string.IsNullOrEmpty(ov.PresetName))
            {
                source = PresetManager.LoadPreset(ov.PresetName);
            }
            if (source == null) return baseConfig;

            var merged = source.ClonePhysicsSnapshot();
            merged.CopyCharacterGlobalFrom(baseConfig);
            return merged;
        }

        private static HashSet<Transform> CollectWeightedBones(List<GameObject> clothObjs, out bool hasMeshInfo)
        {
            var set = new HashSet<Transform>();
            hasMeshInfo = false;
            if (clothObjs == null || clothObjs.Count == 0) return set;

            for (int c = 0; c < clothObjs.Count; c++)
            {
                var clothObj = clothObjs[c];
                if (clothObj == null) continue;
                var smrs = clothObj.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                if (smrs == null || smrs.Length == 0) continue;

            for (int s = 0; s < smrs.Length; s++)
            {
                var smr = smrs[s];
                if (smr == null || smr.bones == null || smr.bones.Length == 0) continue;

                Transform[] bones = smr.bones;
                Mesh mesh = smr.sharedMesh;
                if (mesh != null && mesh.isReadable)
                {
                    BoneWeight[] weights = mesh.boneWeights;
                    if (weights != null && weights.Length > 0)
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
                                set.Add(bones[b]);
                                hasMeshInfo = true;
                            }
                        }
                        continue;
                    }
                }

                for (int b = 0; b < bones.Length; b++)
                {
                    if (bones[b] != null)
                    {
                        set.Add(bones[b]);
                        hasMeshInfo = true;
                    }
                }
            }
            }

            return set;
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
        /// このチェーン根を駆動する DynamicBone のフィルタを返す。該当する DB が無ければグループ和集合へフォールバックする
        /// （DetachedSlotHandle のクローンボーンは元 DB の Transform と一致しないため）。
        /// </summary>
        private static DbBoneFilter ResolveChainFilter(
            Transform chainRoot,
            List<DynamicBone> sourceDbs,
            Dictionary<DynamicBone, DbBoneFilter> filterByDb,
            DbBoneFilter fallback)
        {
            if (chainRoot == null || sourceDbs == null) return fallback;
            for (int i = 0; i < sourceDbs.Count; i++)
            {
                var db = sourceDbs[i];
                if (db == null || db.m_Root == null) continue;
                if (chainRoot != db.m_Root && !chainRoot.IsChildOf(db.m_Root)) continue;
                DbBoneFilter filter;
                if (filterByDb.TryGetValue(db, out filter)) return filter;
            }
            return fallback;
        }

        /// <summary>
        /// m_Exclusions はサブツリーごと打ち切り、m_notRolls はそのボーン自体にポイントを作らず子孫を
        /// 直近の親ポイントへ再ペアレントする（vanilla DynamicBone 互換）。
        /// </summary>
        private void BuildPointTreeRecursive(
            Transform bone,
            int depth,
            int maxAllowedDepth,
            DbBoneFilter filter,
            HashSet<Transform> visited,
            float pointRadius,
            SPCRJointDynamicsPoint parentPoint,
            List<SPCRJointDynamicsPoint> rootPoints,
            ref int trimmedCount)
        {
            if (bone == null || filter.Exclusions.Contains(bone) || !visited.Add(bone))
            {
                return;
            }

            if (depth > maxAllowedDepth)
            {
                trimmedCount += CountSubtree(bone, filter.Exclusions);
                return;
            }

            if (filter.NotRolls.Contains(bone))
            {
                // Pass-through: no point on this bone; descendants re-parent to parentPoint.
                for (int i = 0; i < bone.childCount; i++)
                {
                    BuildPointTreeRecursive(bone.GetChild(i), depth + 1, maxAllowedDepth, filter, visited, pointRadius, parentPoint, rootPoints, ref trimmedCount);
                }
                return;
            }

            var pt = bone.GetComponent<SPCRJointDynamicsPoint>();
            if (pt == null)
            {
                pt = bone.gameObject.AddComponent<SPCRJointDynamicsPoint>();
                _addedPoints.Add(pt);
            }

            if (parentPoint == null) rootPoints.Add(pt);
            pt._IsFixed = parentPoint == null;
            pt._PointRadius = Mathf.Max(0f, pointRadius);
            pt._ForceChildPoint = null;

            for (int i = 0; i < bone.childCount; i++)
            {
                BuildPointTreeRecursive(bone.GetChild(i), depth + 1, maxAllowedDepth, filter, visited, pointRadius, pt, rootPoints, ref trimmedCount);
            }
        }

        private static int CountSubtree(Transform bone, HashSet<Transform> exclusions)
        {
            if (bone == null || exclusions.Contains(bone)) return 0;
            int count = 1;
            for (int i = 0; i < bone.childCount; i++)
            {
                count += CountSubtree(bone.GetChild(i), exclusions);
            }
            return count;
        }

        private void BuildGrabChainMap()
        {
            _grabChains = null;
            if (Controller == null || Controller._RootPointTbl == null || Controller._RootPointTbl.Length == 0)
                return;

            var chains = new List<int[]>(Controller._RootPointTbl.Length);
            for (int i = 0; i < Controller._RootPointTbl.Length; i++)
            {
                var root = Controller._RootPointTbl[i];
                if (root == null)
                {
                    chains.Add(new int[0]);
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
                chains.Add(path.ToArray());
            }
            _grabChains = chains.ToArray();
        }

        public int ResolveGrabPointIndexForChain(int chainIndex, float depthRatio)
        {
            if (_grabChains == null || _grabChains.Length == 0) return -1;

            int ci = Mathf.Clamp(chainIndex, 0, _grabChains.Length - 1);
            var path = _grabChains[ci];
            if (path == null || path.Length == 0) return -1;

            int pos = SkirtGrabMath.ResolveChainDepthIndex(path.Length, depthRatio);
            if (pos < 0 || pos >= path.Length) return -1;
            return path[pos];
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

        public void SetGrabSlot(int slot, int pointIndex, Vector3 targetPosition, float weight, float pinchSharpness, float releaseHardnessScale, bool explicitChain)
        {
            if (_tornDown || Controller == null) return;
            if (slot < 0 || slot >= _grabSlotApplied.Length) return;

            Controller.SetGrabPin(slot, pointIndex, targetPosition, weight, releaseHardnessScale);

            Transform anchorBone = null;
            if (explicitChain && pointIndex >= 0)
            {
                var points = Controller.PointTbl;
                if (points != null && pointIndex < points.Length && points[pointIndex] != null)
                {
                    anchorBone = points[pointIndex].transform;
                }
            }

            for (int i = 0; i < _deformers.Count; i++)
            {
                var deformer = _deformers[i];
                if (deformer == null) continue;
                int anchorGroup = anchorBone != null ? deformer.ResolveAnchorGroupForBone(anchorBone) : -1;
                deformer.SetGrabInput(slot, anchorGroup, targetPosition, weight, pinchSharpness);
            }
            _grabSlotApplied[slot] = true;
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
                if (deformer != null) deformer.SetGrabInput(slot, -1, Vector3.zero, 0f, 0f);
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

        public void SetRuntimeGravity(Vector3 gravity)
        {
            if (_tornDown || Controller == null) return;
            Controller.SetGravityInPlace(gravity);
        }

        public void SetRuntimeBlendRatio(float blendRatio)
        {
            if (_tornDown || Controller == null) return;
            Controller._BlendRatio = Mathf.Clamp01(blendRatio);
        }

        public void SetAllShrinkInPlace(float allShrink)
        {
            if (_tornDown || Controller == null) return;
            Controller.SetAllShrinkInPlace(allShrink);
        }

        public void SetAllStretchInPlace(float allStretch)
        {
            if (_tornDown || Controller == null) return;
            Controller.SetAllStretchInPlace(allStretch);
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

        public void SyncColliders(SPCRSkirtConfig config)
        {
            if (_tornDown || Controller == null) return;
            _colliderBridge.SyncEveryFrame(Controller, _effectiveConfig ?? config);
        }

        public bool RefitBodyMeshColliders(ChaControl chaControl, SPCRSkirtConfig config)
        {
            if (_tornDown || Controller == null) return false;
            return _colliderBridge.RefitBodyMeshInPlace(chaControl, _effectiveConfig ?? config);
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
            sb.AppendLine($"    SurfaceDeform: Enabled={enabled} Deformers={_deformers.Count}");

            for (int i = 0; i < _deformers.Count; i++)
            {
                var deformer = _deformers[i];
                if (deformer == null)
                {
                    sb.AppendLine("      * (null deformer)");
                    continue;
                }

                var smr = deformer.Renderer;
                string mesh = smr != null && smr.gameObject != null ? smr.gameObject.name : "?";
                sb.AppendLine($"      * '{mesh}' verts={deformer.VertexCount} groups={deformer.GroupCount} clusters={deformer.ClusterCount}" +
                              $" state={deformer.State} activeVerts={deformer.ActiveVertexCount} clone={deformer.IsCloneActive} residual={deformer.HasResidual}" +
                              $" maxOffset={deformer.MaxLocalOffsetMm:F1}mm");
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
        }

        public void ApplyConfigInPlace(SPCRSkirtConfig config)
        {
            if (_tornDown || Controller == null || config == null) return;
            var slotOverride = string.IsNullOrEmpty(SlotKey) ? null : config.FindSlotOverride(SlotKey);
            UsesCustomSlotPhysics = slotOverride != null && slotOverride.Mode == SkirtSlotMode.Detach;
            _effectiveConfig = ResolveEffectiveConfig(config, SlotKey);
            var cfg = _effectiveConfig;
            bool resolvedLoop = cfg.ResolveIsLoop(AutoIsLoop);
            bool topologyChanged =
                Controller._IsLoopRootPoints != resolvedLoop ||
                Controller._IsComputeStructuralVertical != cfg.IsComputeStructuralVertical ||
                Controller._IsComputeStructuralHorizontal != cfg.IsComputeStructuralHorizontal ||
                Controller._IsComputeShear != cfg.IsComputeShear ||
                Controller._IsComputeBendingVertical != cfg.IsComputeBendingVertical ||
                Controller._IsComputeBendingHorizontal != cfg.IsComputeBendingHorizontal;

            cfg.ApplyTo(Controller, resolvedLoop);
            if (topologyChanged)
            {
                Controller.UpdateJointConnection();
                Controller.ImmediateParameterReflection();
            }
            else
            {
                Controller.RefreshRuntimeParametersInPlace();
            }
            _colliderBridge.SyncEveryFrame(Controller, cfg);
            SyncDeformerConfig(cfg);
        }

        public void SetPausedForFk(bool fkActive)
        {
            if (_tornDown || Controller == null || !Controller.HasValidPoints()) return;

            if (fkActive)
            {
                PauseDeformers();
                Controller.DeactivateRuntime();
                Controller.enabled = false;
                _detachedHandle?.SetTemporarilyRestored(true);
            }
            else
            {
                _detachedHandle?.SetTemporarilyRestored(false);
                ResumeDeformers();
                // Keep vanilla DynamicBones disabled so Studio's ActiveFK(false) doesn't re-enable them
                for (int i = 0; i < _savedDynamicBones.Count; i++)
                {
                    var db = _savedDynamicBones[i].Component;
                    if (db != null) db.enabled = false;
                }
                Controller.enabled = true;
                Controller.ActivateRuntime();
            }
        }

        public void Warp()
        {
            if (!_tornDown && Controller != null)
            {
                Controller.Warp();
                ResetDeformerResiduals();
            }
        }

        public void SettlePhysics(SPCRSkirtConfig config)
        {
            if (!_tornDown && Controller != null)
            {
                if (config != null) _colliderBridge.SyncEveryFrame(Controller, config);
                Controller.SettlePhysics();
                ResetDeformerResiduals();
            }
        }

        public void ResetPhysics(SPCRSkirtConfig config = null)
        {
            if (!_tornDown && Controller != null)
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

            _grabChains = null;
            for (int i = 0; i < _grabSlotApplied.Length; i++)
            {
                _grabSlotApplied[i] = false;
            }

            DisposeDeformers();
            _chaControl = null;
            _group = null;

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
