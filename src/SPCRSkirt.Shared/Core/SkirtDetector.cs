using System;
using System.Collections.Generic;
using System.Text;
using SPCRSkirt.Config;
using UnityEngine;

namespace SPCRSkirt.Core
{
    public class DetectedSkirtGroup
    {
        public string GroupId;
        public string SlotKey;

        /// <summary>所属する物理グループの安定識別子（"skirt" / "grp_1" 等）。</summary>
        public string PhysicsGroupId = PhysicsGroupIds.Default;

        public List<string> SlotKeys = new List<string>();
        public int ExplicitMaxDepth;
        public GameObject ClothObject;
        public List<GameObject> ClothObjects = new List<GameObject>();
        public Transform RootBone;
        public List<DynamicBone> SourceDynamicBones = new List<DynamicBone>();
        public List<Transform> RootChainTransforms = new List<Transform>();
        public List<DynamicBoneCollider> Colliders = new List<DynamicBoneCollider>();
        public bool AutoIsLoop;
        public bool IsStandardSkirt;
        public DetachedSlotHandle DetachedHandle;
        public string RadialSortSummary = string.Empty;
        public SkirtSlotKind Kind = SkirtSlotKind.SharedBodySkirt;
        public SkirtAttachRegion AttachRegion = SkirtAttachRegion.Unknown;
    }

    public static partial class SkirtDetector
    {
        public static List<DetectedSkirtGroup> Detect(ChaControl chaControl, SPCRSkirtConfig config)
        {
            return Detect(chaControl, config, null);
        }

        public static List<DetectedSkirtGroup> Detect(
            ChaControl chaControl,
            SPCRSkirtConfig config,
            SkirtSlotCatalog prebuiltCatalog)
        {
            var result = new List<DetectedSkirtGroup>();
            if (chaControl == null || config == null) return result;

            Transform rootBone = ResolveWaistRootBone(chaControl);

            // 1 パス統合スキャン（系統 A / 系統 B を別コレクションで保持）。
            // ON RebuildNow が BuildCatalog を 1 回だけ呼んで得た catalog を共有する場合は再構築しない（2 回→1 回）。
            // prebuiltCatalog は Detect 内の全分岐で読み取り専用（非破壊）であることをレビュー論点 4 で確認済み。
            var catalog = prebuiltCatalog ?? BuildCatalog(chaControl, config, null);
            var candidateDbs = catalog.CandidateDbs;
            // 3. Standard skirt detection (cf_d_sk_ / cf_j_sk_) grouped by slot, merging only if bone chains overlap
            var standardSet = new HashSet<DynamicBone>();
            var stdBuckets = new Dictionary<GameObject, List<DynamicBone>>();
            var stdOrder = new List<GameObject>();

            for (int i = 0; i < candidateDbs.Count; i++)
            {
                var db = candidateDbs[i];
                if (db == null || db.m_Root == null) continue;
                if (HasSkirtBoneName(db.m_Root))
                {
                    standardSet.Add(db);
                    GameObject owner = ResolveOwningSlotObject(chaControl, db.gameObject);
                    if (!stdBuckets.TryGetValue(owner, out var list))
                    {
                        list = new List<DynamicBone>();
                        stdBuckets[owner] = list;
                        stdOrder.Add(owner);
                    }
                    list.Add(db);
                }
            }

            var slotByGo = new Dictionary<GameObject, SkirtSlotInfo>();
            var scannedSlots = new List<SkirtSlotInfo>(catalog.SharedBodySlots);
            for (int i = 0; i < scannedSlots.Count; i++)
            {
                if (scannedSlots[i].SlotRoot != null)
                    slotByGo[scannedSlots[i].SlotRoot] = scannedSlots[i];
            }

            var stdGroups = new List<DetectedSkirtGroup>();
            var handledDetachedSlots = new HashSet<string>(StringComparer.Ordinal);
            var handledSharedSlots = new HashSet<string>(StringComparer.Ordinal);

            // 系統 A の全スロットが同じグループに属し、かつ未所属（OFF）が 1 つも無い場合のみ
            // クローン分離不要（体側 sk_* を直接 1 つの共有インスタンスとして駆動）できる。
            var sharedSlotGroupIds = new List<string>(scannedSlots.Count);
            for (int i = 0; i < scannedSlots.Count; i++)
            {
                var s = scannedSlots[i];
                sharedSlotGroupIds.Add(s != null ? config.ResolveSlotGroupId(s.SlotKey, s.DefaultGroupId) : string.Empty);
            }
            var sharedPlan = SkirtGroupLogic.ResolveSharedBodyPlan(sharedSlotGroupIds);
            bool requiresCloneSeparation = sharedPlan.RequiresCloneSeparation;
            string sharedPrimaryGroupId = sharedPlan.PrimaryGroupId;

            for (int i = 0; i < stdOrder.Count; i++)
            {
                var owner = stdOrder[i];
                var dbs = stdBuckets[owner];
                if (!slotByGo.TryGetValue(owner, out var slotInfo))
                {
                    // Owner has DynamicBone on cf_j_sk_* but no active renderer with weighted skirt bones at depth >= 1 (e.g. underwear).
                    continue;
                }

                // 未所属（OFF）スロットは SPCR の対象外。
                string slotGroupId = config.ResolveSlotGroupId(slotInfo.SlotKey, slotInfo.DefaultGroupId);
                if (string.IsNullOrEmpty(slotGroupId)) continue;

                if (requiresCloneSeparation)
                {
                    // クローン分離生成は直後の CreateCombined ブロックへ一本化する。
                    // ここで DetachedSlotHandle.Create を呼ぶと二重生成になるため行わない。
                    continue;
                }

                string gId = stdOrder.Count == 1 ? "StandardSkirt" : ("StandardSkirt_" + owner.name);
                var g = BuildGroup(gId, owner, rootBone, dbs, true);
                if (g != null && g.RootChainTransforms.Count >= 1)
                {
                    g.SlotKey = slotInfo.SlotKey;
                    if (!g.SlotKeys.Contains(slotInfo.SlotKey)) g.SlotKeys.Add(slotInfo.SlotKey);
                    g.ExplicitMaxDepth = config.GetSlotMaxDepth(slotInfo.SlotKey);
                    g.PhysicsGroupId = slotGroupId;
                    if (owner != null && !g.ClothObjects.Contains(owner)) g.ClothObjects.Add(owner);
                    stdGroups.Add(g);
                    handledSharedSlots.Add(slotInfo.SlotKey);
                }
            }

            if (requiresCloneSeparation)
            {
                // グループごとに所属系統 A スロット群をまとめて 1 つの DetachedSlotHandle.CreateCombined へまとめる。
                // これにより未所属スロットは 100% バニラ DynamicBone のまま保護される。
                var groupsBySlot = new Dictionary<string, List<SkirtSlotInfo>>(StringComparer.Ordinal);
                var groupOrder = new List<string>();
                var groupDbs = new Dictionary<string, List<DynamicBone>>(StringComparer.Ordinal);
                var groupDepth = new Dictionary<string, int>(StringComparer.Ordinal);

                for (int i = 0; i < scannedSlots.Count; i++)
                {
                    var s = scannedSlots[i];
                    if (s == null) continue;
                    string gid = config.ResolveSlotGroupId(s.SlotKey, s.DefaultGroupId);
                    if (string.IsNullOrEmpty(gid)) continue;

                    List<SkirtSlotInfo> slotList;
                    if (!groupsBySlot.TryGetValue(gid, out slotList))
                    {
                        slotList = new List<SkirtSlotInfo>();
                        groupsBySlot[gid] = slotList;
                        groupOrder.Add(gid);
                        groupDbs[gid] = new List<DynamicBone>();
                        groupDepth[gid] = 0;
                    }
                    slotList.Add(s);

                    int d = config.GetSlotMaxDepth(s.SlotKey);
                    if (d >= 2 && d > groupDepth[gid]) groupDepth[gid] = d;

                    if (s.SlotRoot != null && stdBuckets.TryGetValue(s.SlotRoot, out var ownerDbs))
                    {
                        var dbList = groupDbs[gid];
                        for (int k = 0; k < ownerDbs.Count; k++)
                        {
                            if (ownerDbs[k] != null && !dbList.Contains(ownerDbs[k])) dbList.Add(ownerDbs[k]);
                        }
                    }
                }

                for (int gi = 0; gi < groupOrder.Count; gi++)
                {
                    string gid = groupOrder[gi];
                    var slotList = groupsBySlot[gid];
                    if (slotList.Count == 0) continue;

                    int groupDeepest = SkirtSlotScanner.ComputeDeepestReferencedSkirtDepth(slotList);
                    int minCloneDepth = SkirtChainBuildLogic.ResolveMinCloneDepth(
                        groupDepth[gid], config.AutoTrimUnweightedTail, groupDeepest);
                    var origTop = ResolveSkirtTopTransform(slotList[0], groupDbs[gid]);
                    var combinedHandle = DetachedSlotHandle.CreateCombined("Group_" + gid, slotList, origTop, minCloneDepth);
                    if (combinedHandle == null) continue;

                    var sg = BuildDetachedGroup(slotList[0], combinedHandle, origTop, rootBone, groupDbs[gid]);
                    if (sg != null && sg.RootChainTransforms.Count >= 1)
                    {
                        sg.GroupId = "SharedSkirt_" + gid;
                        sg.PhysicsGroupId = gid;
                        sg.ExplicitMaxDepth = groupDepth[gid];
                        for (int i = 0; i < slotList.Count; i++)
                        {
                            var s = slotList[i];
                            if (!sg.SlotKeys.Contains(s.SlotKey)) sg.SlotKeys.Add(s.SlotKey);
                            if (s.SlotRoot != null && !sg.ClothObjects.Contains(s.SlotRoot)) sg.ClothObjects.Add(s.SlotRoot);
                            handledSharedSlots.Add(s.SlotKey);
                        }
                        if (sg.Colliders.Count == 0 && chaControl.objBodyBone != null)
                        {
                            var bodyCols = chaControl.objBodyBone.GetComponentsInChildren<DynamicBoneCollider>(true);
                            if (bodyCols != null) sg.Colliders.AddRange(bodyCols);
                        }
                        result.Add(sg);
                    }
                    else
                    {
                        combinedHandle.Dispose();
                    }
                }
            }
            else
            {
                // Handle Shared slots that reference cf_j_sk_* without owning a DynamicBone (e.g. Cloth:4 Gloves jacket)
                for (int i = 0; i < scannedSlots.Count; i++)
                {
                    var slotInfo = scannedSlots[i];
                    if (slotInfo == null || handledSharedSlots.Contains(slotInfo.SlotKey)) continue;
                    string slotGroupId = config.ResolveSlotGroupId(slotInfo.SlotKey, slotInfo.DefaultGroupId);
                    if (string.IsNullOrEmpty(slotGroupId)) continue;

                    if (stdGroups.Count > 0 && stdGroups[0] != null && stdGroups[0].PhysicsGroupId == slotGroupId)
                    {
                        if (slotInfo.SlotRoot != null && !stdGroups[0].ClothObjects.Contains(slotInfo.SlotRoot))
                            stdGroups[0].ClothObjects.Add(slotInfo.SlotRoot);
                        if (!stdGroups[0].SlotKeys.Contains(slotInfo.SlotKey))
                            stdGroups[0].SlotKeys.Add(slotInfo.SlotKey);
                        int d = config.GetSlotMaxDepth(slotInfo.SlotKey);
                        if (d >= 2 && (stdGroups[0].ExplicitMaxDepth == 0 || d > stdGroups[0].ExplicitMaxDepth))
                            stdGroups[0].ExplicitMaxDepth = d;
                        handledSharedSlots.Add(slotInfo.SlotKey);
                    }
                    else
                    {
                        var sg = BuildSharedSlotGroupWithoutDb(chaControl, slotInfo, rootBone);
                        if (sg != null && sg.RootChainTransforms.Count >= 1)
                        {
                            sg.ExplicitMaxDepth = config.GetSlotMaxDepth(slotInfo.SlotKey);
                            sg.PhysicsGroupId = slotGroupId;
                            stdGroups.Add(sg);
                            handledSharedSlots.Add(slotInfo.SlotKey);
                        }
                    }
                }
            }

            // Also handle slots without their own DynamicBone that belong to a group (clone-separated).
            for (int i = 0; i < scannedSlots.Count; i++)
            {
                var slotInfo = scannedSlots[i];
                if (slotInfo == null || handledDetachedSlots.Contains(slotInfo.SlotKey)) continue;
                if (handledSharedSlots.Contains(slotInfo.SlotKey)) continue;
                string slotGroupId = config.ResolveSlotGroupId(slotInfo.SlotKey, slotInfo.DefaultGroupId);
                if (string.IsNullOrEmpty(slotGroupId)) continue;

                int slotExplicitDepth = config.GetSlotMaxDepth(slotInfo.SlotKey);
                int slotDeepest = SkirtSlotScanner.ComputeDeepestReferencedSkirtDepth(slotInfo);
                int minCloneDepth = SkirtChainBuildLogic.ResolveMinCloneDepth(
                    slotExplicitDepth, config.AutoTrimUnweightedTail, slotDeepest);
                var origTop = ResolveSkirtTopTransform(slotInfo, null);
                var detached = DetachedSlotHandle.Create(slotInfo, origTop, minCloneDepth);
                if (detached == null) continue;

                var dg = BuildDetachedGroup(slotInfo, detached, origTop, rootBone, null);
                if (dg != null && dg.RootChainTransforms.Count >= 1)
                {
                    dg.ExplicitMaxDepth = config.GetSlotMaxDepth(slotInfo.SlotKey);
                    dg.PhysicsGroupId = slotGroupId;
                    if (stdGroups.Count > 0 && stdGroups[0] != null && stdGroups[0].Colliders.Count > 0)
                    {
                        dg.Colliders.AddRange(stdGroups[0].Colliders);
                    }
                    else if (chaControl.objBodyBone != null)
                    {
                        var bodyCols = chaControl.objBodyBone.GetComponentsInChildren<DynamicBoneCollider>(true);
                        if (bodyCols != null) dg.Colliders.AddRange(bodyCols);
                    }
                    result.Add(dg);
                    handledDetachedSlots.Add(slotInfo.SlotKey);
                }
                else
                {
                    detached.Dispose();
                }
            }

            // Merge standard groups that share any root skirt bone Transform (e.g. Top+Bot sharing objBodyBone cf_j_sk_*)
            DetectedSkirtGroup firstMergedShared = null;
            for (int i = 0; i < stdGroups.Count; i++)
            {
                var gA = stdGroups[i];
                if (gA == null) continue;
                var setA = new HashSet<Transform>(gA.RootChainTransforms);

                for (int j = i + 1; j < stdGroups.Count; j++)
                {
                    var gB = stdGroups[j];
                    if (gB == null) continue;
                    bool sharesBone = false;
                    for (int k = 0; k < gB.RootChainTransforms.Count; k++)
                    {
                        if (setA.Contains(gB.RootChainTransforms[k]))
                        {
                            sharesBone = true;
                            break;
                        }
                    }

                    if (sharesBone)
                    {
                        MergeGroups(gA, gB, rootBone);
                        stdGroups[j] = null;
                        setA = new HashSet<Transform>(gA.RootChainTransforms);
                    }
                }
                if (firstMergedShared == null) firstMergedShared = gA;
                result.Add(gA);
            }

            // If SPCR drives body cf_j_sk_*/cm_j_sk_* directly via a Shared group, ensure no Exclude/filtered slot's
            // DynamicBone fights it. Only when such a non-cloned group exists: adding the whole standardSet to a
            // clone-driven group would also stop the vanilla DynamicBone of a slot the user set to Exclude.
            if (firstMergedShared != null)
            {
                var existingDbs = new HashSet<DynamicBone>(firstMergedShared.SourceDynamicBones);
                foreach (var db in standardSet)
                {
                    if (db != null && existingDbs.Add(db))
                    {
                        firstMergedShared.SourceDynamicBones.Add(db);
                    }
                }
            }

            // 4. System B: independent bone groups (clothes / accessory slots). No bone cloning is required;
            // Custom (internal Detach) only selects a per-slot preset / physics override. Default Exclude slots
            // (including EnableModHeuristic=false) can still be opted in explicitly by the user.
            {
                for (int i = 0; i < catalog.IndependentSlots.Count; i++)
                {
                    var slot = catalog.IndependentSlots[i];
                    if (slot == null) continue;
                    string slotGroupId = config.ResolveSlotGroupId(slot.SlotKey, slot.DefaultGroupId);
                    if (string.IsNullOrEmpty(slotGroupId)) continue;
                    var modGroup = BuildIndependentGroup(slot, config, rootBone);
                    if (modGroup != null && modGroup.RootChainTransforms.Count >= 1)
                    {
                        result.Add(modGroup);
                    }
                }
            }

            return result;
        }

        public static HashSet<Transform> CollectHairTransforms(ChaControl chaControl)
        {
            var set = new HashSet<Transform>();
            if (chaControl.objHair != null)
            {
                for (int i = 0; i < chaControl.objHair.Length; i++)
                {
                    if (chaControl.objHair[i] != null) set.Add(chaControl.objHair[i].transform);
                }
            }
            return set;
        }

        public static bool IsUnderAnyRoot(Transform tr, HashSet<Transform> roots)
        {
            if (tr == null || roots == null || roots.Count == 0) return false;
            foreach (var r in roots)
            {
                if (r != null && tr.IsChildOf(r)) return true;
            }
            return false;
        }

        private static GameObject ResolveOwningSlotObject(ChaControl chaControl, GameObject dbGo)
        {
            if (chaControl.objClothes != null)
            {
                for (int i = 0; i < chaControl.objClothes.Length; i++)
                {
                    var c = chaControl.objClothes[i];
                    if (c != null && dbGo.transform.IsChildOf(c.transform)) return c;
                }
            }
            if (chaControl.objAccessory != null)
            {
                for (int i = 0; i < chaControl.objAccessory.Length; i++)
                {
                    var a = chaControl.objAccessory[i];
                    if (a != null && dbGo.transform.IsChildOf(a.transform)) return a;
                }
            }
            return dbGo;
        }

        private static DetectedSkirtGroup BuildGroup(
            string groupId,
            GameObject clothObj,
            Transform rootBone,
            List<DynamicBone> dbs,
            bool isStandard)
        {
            var group = new DetectedSkirtGroup
            {
                GroupId = groupId,
                ClothObject = clothObj,
                RootBone = rootBone,
                IsStandardSkirt = isStandard
            };

            var seenRoots = new HashSet<Transform>();
            var seenColliders = new HashSet<DynamicBoneCollider>();

            foreach (var db in dbs)
            {
                if (db == null || db.m_Root == null) continue;
                group.SourceDynamicBones.Add(db);

                if (isStandard && !IsDirectSkirtBoneName(db.m_Root.name) && db.m_Root.childCount >= 2)
                {
                    int skirtChildCount = 0;
                    for (int c = 0; c < db.m_Root.childCount; c++)
                    {
                        if (HasSkirtBoneName(db.m_Root.GetChild(c))) skirtChildCount++;
                    }
                    if (skirtChildCount >= 2)
                    {
                        for (int c = 0; c < db.m_Root.childCount; c++)
                        {
                            var child = UnwrapDummySkirtRoot(db.m_Root.GetChild(c));
                            if (HasSkirtBoneName(child) && seenRoots.Add(child))
                            {
                                group.RootChainTransforms.Add(child);
                            }
                        }
                    }
                    else
                    {
                        var root = UnwrapDummySkirtRoot(db.m_Root);
                        if (seenRoots.Add(root))
                        {
                            group.RootChainTransforms.Add(root);
                        }
                    }
                }
                else
                {
                    var root = isStandard ? UnwrapDummySkirtRoot(db.m_Root) : db.m_Root;
                    if (seenRoots.Add(root))
                    {
                        group.RootChainTransforms.Add(root);
                    }
                }

                if (db.m_Colliders != null)
                {
                    for (int i = 0; i < db.m_Colliders.Count; i++)
                    {
                        var col = db.m_Colliders[i];
                        if (col != null && seenColliders.Add(col))
                        {
                            group.Colliders.Add(col);
                        }
                    }
                }
            }

            if (group.RootChainTransforms.Count < 2)
            {
                // 1 本鎖（ChainCount == 1）は手動登録解禁のため RootBone を必ず解決する。
                // 横拘束・SurfaceFace・RingAntiTwist・_IsLoopRootPoints は SkirtSpcrInstance 側で強制 OFF。
                if (group.RootChainTransforms.Count == 1)
                {
                    var chainRoot = group.RootChainTransforms[0];
                    var parent = chainRoot != null ? chainRoot.parent : null;
                    group.RootBone = parent ?? rootBone;
                    group.AutoIsLoop = false;
                }
                return group;
            }

            group.RootBone = ResolveGroupRootBone(group.RootChainTransforms, rootBone);
            SortChainsRadially(group.RootChainTransforms, group.RootBone, out bool autoLoop, out string sortSummary);
            group.AutoIsLoop = autoLoop;
            group.RadialSortSummary = sortSummary;
            return group;
        }

        private static Transform ResolveSkirtTopTransform(SkirtSlotInfo slotInfo, List<DynamicBone> dbs)
        {
            if (slotInfo != null)
            {
                foreach (var bone in slotInfo.ReferencedSkirtBones)
                {
                    var cur = bone;
                    while (cur != null)
                    {
                        if (string.Equals(cur.name, "cf_d_sk_top", StringComparison.Ordinal) ||
                            string.Equals(cur.name, "cm_d_sk_top", StringComparison.Ordinal) ||
                            string.Equals(cur.name, "cf_j_sk_top", StringComparison.Ordinal) ||
                            string.Equals(cur.name, "cm_j_sk_top", StringComparison.Ordinal))
                        {
                            return cur;
                        }
                        cur = cur.parent;
                    }
                }
            }

            if (dbs != null)
            {
                for (int i = 0; i < dbs.Count; i++)
                {
                    var db = dbs[i];
                    if (db == null || db.m_Root == null) continue;
                    var r = UnwrapDummySkirtRoot(db.m_Root);
                    if (r.parent != null)
                    {
                        if ((r.parent.name.StartsWith("cf_d_sk_", StringComparison.Ordinal) ||
                             r.parent.name.StartsWith("cm_d_sk_", StringComparison.Ordinal)) &&
                            !r.parent.name.EndsWith("_top", StringComparison.Ordinal))
                        {
                            return r.parent.parent != null ? r.parent.parent : r.parent;
                        }
                        return r.parent;
                    }
                }
            }

            return null;
        }

        private static DetectedSkirtGroup BuildDetachedGroup(
            SkirtSlotInfo slotInfo,
            DetachedSlotHandle detached,
            Transform origTop,
            Transform fallbackRootBone,
            List<DynamicBone> dbs)
        {
            var group = new DetectedSkirtGroup
            {
                GroupId = "DetachedSkirt_" + slotInfo.SlotKey,
                SlotKey = slotInfo.SlotKey,
                ClothObject = slotInfo.SlotRoot,
                DetachedHandle = detached,
                IsStandardSkirt = true
            };
            if (!string.IsNullOrEmpty(slotInfo.SlotKey)) group.SlotKeys.Add(slotInfo.SlotKey);
            if (slotInfo.SlotRoot != null) group.ClothObjects.Add(slotInfo.SlotRoot);

            if (dbs != null)
            {
                var seenCols = new HashSet<DynamicBoneCollider>();
                for (int i = 0; i < dbs.Count; i++)
                {
                    var db = dbs[i];
                    if (db == null) continue;
                    group.SourceDynamicBones.Add(db);
                    if (db.m_Colliders != null)
                    {
                        for (int c = 0; c < db.m_Colliders.Count; c++)
                        {
                            var col = db.m_Colliders[c];
                            if (col != null && seenCols.Add(col)) group.Colliders.Add(col);
                        }
                    }
                }
            }

            for (int i = 0; i < detached.ChainRoots.Count; i++)
            {
                var chainRoot = detached.ChainRoots[i];
                if (chainRoot != null && chainRoot.childCount > 0)
                {
                    group.RootChainTransforms.Add(chainRoot);
                }
            }

            if (group.RootChainTransforms.Count < 2)
            {
                // 1 本鎖は手動登録解禁のため RootBone を必ず解決する（N4）。
                if (group.RootChainTransforms.Count == 1)
                {
                    var chainRoot = group.RootChainTransforms[0];
                    var parent = chainRoot != null ? chainRoot.parent : null;
                    group.RootBone = origTop ?? parent ?? fallbackRootBone;
                    group.AutoIsLoop = false;
                }
                return group;
            }

            group.RootBone = origTop != null ? origTop : ResolveGroupRootBone(group.RootChainTransforms, fallbackRootBone);
            SortChainsRadially(group.RootChainTransforms, group.RootBone, out bool autoLoop, out string sortSummary);
            group.AutoIsLoop = autoLoop;
            group.RadialSortSummary = sortSummary;
            return group;
        }

        private static DetectedSkirtGroup BuildSharedSlotGroupWithoutDb(
            ChaControl chaControl,
            SkirtSlotInfo slotInfo,
            Transform fallbackRootBone)
        {
            var group = new DetectedSkirtGroup
            {
                GroupId = "StandardSkirt_" + slotInfo.SlotKey,
                SlotKey = slotInfo.SlotKey,
                ClothObject = slotInfo.SlotRoot,
                IsStandardSkirt = true
            };
            if (!string.IsNullOrEmpty(slotInfo.SlotKey)) group.SlotKeys.Add(slotInfo.SlotKey);
            if (slotInfo.SlotRoot != null) group.ClothObjects.Add(slotInfo.SlotRoot);

            var rootSet = new HashSet<Transform>();
            foreach (var bone in slotInfo.ReferencedSkirtBones)
            {
                var cur = bone;
                while (cur != null && cur.parent != null && SkirtSlotScanner.IsBodySkirtBoneName(cur.parent.name))
                {
                    cur = cur.parent;
                }
                if (cur != null && cur.childCount > 0 && rootSet.Add(cur))
                {
                    group.RootChainTransforms.Add(cur);
                }
            }

            if (group.RootChainTransforms.Count < 2)
            {
                // 1 本鎖は手動登録解禁のため RootBone を必ず解決する（N4）。
                if (group.RootChainTransforms.Count == 1)
                {
                    var chainRoot = group.RootChainTransforms[0];
                    var parent = chainRoot != null ? chainRoot.parent : null;
                    group.RootBone = ResolveSkirtTopTransform(slotInfo, null) ?? parent ?? fallbackRootBone;
                    group.AutoIsLoop = false;
                }
                return group;
            }

            if (chaControl != null && chaControl.objBodyBone != null)
            {
                var bodyCols = chaControl.objBodyBone.GetComponentsInChildren<DynamicBoneCollider>(true);
                if (bodyCols != null) group.Colliders.AddRange(bodyCols);
            }

            group.RootBone = ResolveSkirtTopTransform(slotInfo, null) ?? ResolveGroupRootBone(group.RootChainTransforms, fallbackRootBone);
            SortChainsRadially(group.RootChainTransforms, group.RootBone, out bool autoLoop, out string sortSummary);
            group.AutoIsLoop = autoLoop;
            group.RadialSortSummary = sortSummary;
            return group;
        }

        private static void MergeGroups(DetectedSkirtGroup target, DetectedSkirtGroup source, Transform rootBone)
        {
            for (int i = 0; i < source.SlotKeys.Count; i++)
            {
                var sk = source.SlotKeys[i];
                if (!string.IsNullOrEmpty(sk) && !target.SlotKeys.Contains(sk))
                    target.SlotKeys.Add(sk);
            }
            if (source.ExplicitMaxDepth >= 2 && (target.ExplicitMaxDepth == 0 || source.ExplicitMaxDepth > target.ExplicitMaxDepth))
                target.ExplicitMaxDepth = source.ExplicitMaxDepth;

            for (int i = 0; i < source.ClothObjects.Count; i++)
            {
                var co = source.ClothObjects[i];
                if (co != null && !target.ClothObjects.Contains(co))
                    target.ClothObjects.Add(co);
            }
            if (source.ClothObject != null && !target.ClothObjects.Contains(source.ClothObject))
                target.ClothObjects.Add(source.ClothObject);

            var seenDbs = new HashSet<DynamicBone>(target.SourceDynamicBones);
            for (int i = 0; i < source.SourceDynamicBones.Count; i++)
            {
                var db = source.SourceDynamicBones[i];
                if (db != null && seenDbs.Add(db)) target.SourceDynamicBones.Add(db);
            }

            var seenRoots = new HashSet<Transform>(target.RootChainTransforms);
            for (int i = 0; i < source.RootChainTransforms.Count; i++)
            {
                var r = source.RootChainTransforms[i];
                if (r != null && seenRoots.Add(r)) target.RootChainTransforms.Add(r);
            }

            var seenCols = new HashSet<DynamicBoneCollider>(target.Colliders);
            for (int i = 0; i < source.Colliders.Count; i++)
            {
                var c = source.Colliders[i];
                if (c != null && seenCols.Add(c)) target.Colliders.Add(c);
            }

            if (target.RootChainTransforms.Count >= 2)
            {
                target.RootBone = ResolveGroupRootBone(target.RootChainTransforms, rootBone);
                SortChainsRadially(target.RootChainTransforms, target.RootBone, out bool autoLoop, out string sortSummary);
                target.AutoIsLoop = autoLoop;
                target.RadialSortSummary = sortSummary;
            }
        }

        private static Transform ResolveModBucketParent(Transform root, GameObject owner)
        {
            Transform p = root != null ? root.parent : null;
            if (p != null && p.childCount == 1 && p.parent != null &&
                (owner == null || p != owner.transform) &&
                !p.name.StartsWith("cf_", StringComparison.OrdinalIgnoreCase) &&
                !p.name.StartsWith("cm_", StringComparison.OrdinalIgnoreCase))
            {
                return p.parent;
            }
            return p;
        }

        private static Transform ResolveGroupRootBone(List<Transform> chains, Transform fallback)
        {
            if (chains == null || chains.Count == 0 || chains[0] == null) return fallback;
            Transform commonParent = chains[0].parent;
            if (commonParent == null) return fallback;
            for (int i = 1; i < chains.Count; i++)
            {
                if (chains[i] == null || chains[i].parent != commonParent)
                {
                    return fallback;
                }
            }
            return commonParent;
        }

        private static void ComputeRadialProjectionBasis(List<Transform> chains, Transform referenceFrame, out Vector3 basisU, out Vector3 basisV)
        {
            Vector3 avgDown = Vector3.zero;
            int downCount = 0;
            for (int i = 0; i < chains.Count; i++)
            {
                Transform ch = chains[i];
                if (ch == null || ch.childCount == 0) continue;
                Transform child = ch.GetChild(0);
                if (child == null) continue;
                Vector3 dir = referenceFrame.InverseTransformPoint(child.position) - referenceFrame.InverseTransformPoint(ch.position);
                if (dir.sqrMagnitude > 1e-8f)
                {
                    avgDown += dir.normalized;
                    downCount++;
                }
            }

            if (downCount == 0 || avgDown.sqrMagnitude < 1e-6f)
            {
                basisU = Vector3.right;
                basisV = Vector3.forward;
                return;
            }

            Vector3 axis = avgDown.normalized;
            if (Mathf.Abs(Vector3.Dot(axis, Vector3.up)) >= 0.7f)
            {
                basisU = Vector3.right;
                basisV = Vector3.forward;
                return;
            }

            Vector3 refVec = Mathf.Abs(Vector3.Dot(axis, Vector3.right)) < 0.9f ? Vector3.right : Vector3.up;
            basisU = Vector3.Cross(axis, refVec).normalized;
            basisV = Vector3.Cross(axis, basisU).normalized;
        }

        internal static void SortChainsRadially(List<Transform> chains, Transform referenceFrame, out bool autoLoop, out string summary)
        {
            bool hasSpread;
            SkirtChainTopology topology;
            AnalyzeChains(chains, referenceFrame, out autoLoop, out summary, out hasSpread, out topology);
        }

        private static Transform UnwrapDummySkirtRoot(Transform tr)
        {
            if (tr != null && IsDummySkirtName(tr.name) && tr.childCount == 1)
            {
                Transform child = tr.GetChild(0);
                if (child != null && IsJointSkirtName(child.name) && child.childCount > 0)
                {
                    return child;
                }
            }
            return tr;
        }

        private static bool IsDummySkirtName(string name)
        {
            return !string.IsNullOrEmpty(name) &&
                   (name.StartsWith("cf_d_sk_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("cm_d_sk_", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsJointSkirtName(string name)
        {
            return !string.IsNullOrEmpty(name) &&
                   (name.StartsWith("cf_j_sk_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("cm_j_sk_", StringComparison.OrdinalIgnoreCase));
        }


        private static bool IsDirectSkirtBoneName(string name)
        {
            return !string.IsNullOrEmpty(name) &&
                   (name.StartsWith("cf_d_sk_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("cf_j_sk_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("cm_d_sk_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("cm_j_sk_", StringComparison.OrdinalIgnoreCase));
        }

        private static bool HasSkirtBoneName(Transform t)
        {
            if (t == null) return false;
            if (IsDirectSkirtBoneName(t.name))
            {
                return true;
            }

            for (int i = 0; i < t.childCount; i++)
            {
                if (HasSkirtBoneName(t.GetChild(i))) return true;
            }
            return false;
        }

        private static bool IsExcludedByKeyword(string boneName, List<string> keywords)
        {
            if (string.IsNullOrEmpty(boneName) || keywords == null) return false;
            for (int i = 0; i < keywords.Count; i++)
            {
                string kw = keywords[i];
                if (!string.IsNullOrEmpty(kw) && boneName.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static Transform ResolveWaistRootBone(ChaControl chaControl)
        {
            if (chaControl.objBodyBone != null)
            {
                var waist = FindChildRecursive(chaControl.objBodyBone.transform, "cf_j_waist01");
                if (waist == null) waist = FindChildRecursive(chaControl.objBodyBone.transform, "cm_j_waist01");
                if (waist != null) return waist;
                return chaControl.objBodyBone.transform;
            }
            return chaControl.transform;
        }

        private static Transform ResolveHeadBone(ChaControl chaControl)
        {
            if (chaControl.objBodyBone != null)
            {
                var head = FindChildRecursive(chaControl.objBodyBone.transform, "cf_j_head");
                if (head == null) head = FindChildRecursive(chaControl.objBodyBone.transform, "cm_j_head");
                return head;
            }
            return null;
        }

        private static Transform FindChildRecursive(Transform parent, string name)
        {
            if (parent == null) return null;
            if (string.Equals(parent.name, name, StringComparison.OrdinalIgnoreCase)) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                var found = FindChildRecursive(parent.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
