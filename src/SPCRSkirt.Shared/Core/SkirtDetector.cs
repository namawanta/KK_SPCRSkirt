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
        /// <summary>B2 / B3: 停止・姿勢復元・FK 再停止の所有権を持つ DB 集合（保護集合外）。</summary>
        public List<DynamicBone> OwnedDynamicBones = new List<DynamicBone>();
        public bool HasExplicitOwnedDynamicBones;
        /// <summary>B1: 最近接スロット境界で駆動許可された SMR 集合。</summary>
        public List<SkinnedMeshRenderer> PermittedRenderers = new List<SkinnedMeshRenderer>();
        public bool HasPermittedRenderers;
        public List<Transform> RootChainTransforms = new List<Transform>();
        public List<DynamicBoneCollider> Colliders = new List<DynamicBoneCollider>();
        public bool AutoIsLoop;
        public SkirtChainTopology DetectedTopology = SkirtChainTopology.Unknown;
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
            var includeFlags = new SkirtIncludeFlags(
                config.IncludeTopClothes,
                config.IncludeBotClothes,
                config.IncludeAccessorySkirts);

            // 1 パス統合スキャン（系統 A / 系統 B を別コレクションで保持、観測用と駆動許可済みを分離）。
            // prebuiltCatalog の IncludeFlags が現在設定と食い違う場合は安全側で再スキャンする。
            var catalog = (prebuiltCatalog != null && prebuiltCatalog.IncludeFlags == includeFlags)
                ? prebuiltCatalog
                : BuildCatalog(chaControl, config, null);

            // 許可済み標準 DB を最近接所有者単位で集計する（B1）。
            var permittedStandardDbs = new List<DynamicBone>();
            var stdBucketsByOwner = new Dictionary<SkirtSlotOwner, List<DynamicBone>>();
            for (int i = 0; i < catalog.CandidateDbs.Count; i++)
            {
                var db = catalog.CandidateDbs[i];
                if (db == null || db.m_Root == null || !catalog.StandardDbs.Contains(db)) continue;
                SkirtSlotOwner dbOwner;
                if (!catalog.DbOwners.TryGetValue(db, out dbOwner) || !includeFlags.IsOwnerIncluded(dbOwner)) continue;

                permittedStandardDbs.Add(db);
                List<DynamicBone> list;
                if (!stdBucketsByOwner.TryGetValue(dbOwner, out list))
                {
                    list = new List<DynamicBone>();
                    stdBucketsByOwner[dbOwner] = list;
                }
                list.Add(db);
            }
            SkirtDetectionMergeLogic.SortByOrderKey(permittedStandardDbs, BuildComponentOrderKey);

            // 系統 A の駆動許可スロットと保護観測スロットを分離し、SkirtGroupLogic の分離判定入力を構築する（B1 / B2）。
            var permittedSharedSlots = new List<SkirtSlotInfo>(catalog.SharedBodySlots.Count);
            var sharedSlotGroupIds = new List<string>(catalog.SharedBodySlots.Count + catalog.ObservedProtectedSharedSlots.Count);
            var offReferencedBones = new HashSet<Transform>();

            for (int i = 0; i < catalog.SharedBodySlots.Count; i++)
            {
                var s = catalog.SharedBodySlots[i];
                if (s == null) continue;
                bool permitted = !s.ExcludedByInclude && includeFlags.IsOwnerIncluded(s.Owner);
                string gid = permitted ? config.ResolveSlotGroupId(s.SlotKey, s.DefaultGroupId) : string.Empty;
                sharedSlotGroupIds.Add(gid);

                if (permitted && !string.IsNullOrEmpty(gid))
                {
                    permittedSharedSlots.Add(s);
                }
                else
                {
                    foreach (var b in s.ReferencedSkirtBones)
                    {
                        if (b != null) offReferencedBones.Add(b);
                    }
                }
            }

            // Include OFF・非表示 OFF・不明所有者の保護観測スロットは空所属として分離入力へ渡し、原骨を保護集合へ登録する。
            for (int i = 0; i < catalog.ObservedProtectedSharedSlots.Count; i++)
            {
                var obs = catalog.ObservedProtectedSharedSlots[i];
                if (obs == null) continue;
                sharedSlotGroupIds.Add(string.Empty);
                foreach (var b in obs.ReferencedSkirtBones)
                {
                    if (b != null) offReferencedBones.Add(b);
                }
            }

            // 系統 B の Include OFF / 未所属スロットの骨も保護集合へ含める。
            foreach (var b in catalog.ObservedProtectedIndependentBones)
            {
                if (b != null) offReferencedBones.Add(b);
            }
            for (int i = 0; i < catalog.IndependentSlots.Count; i++)
            {
                var ind = catalog.IndependentSlots[i];
                if (ind == null) continue;
                bool permitted = !ind.ExcludedByInclude && includeFlags.IsOwnerIncluded(ind.Owner);
                string gid = permitted ? config.ResolveSlotGroupId(ind.SlotKey, ind.DefaultGroupId) : string.Empty;
                if (!permitted || string.IsNullOrEmpty(gid))
                {
                    for (int r = 0; r < ind.ChainRoots.Count; r++)
                    {
                        if (ind.ChainRoots[r] != null) offReferencedBones.Add(ind.ChainRoots[r]);
                    }
                }
            }

            var sharedPlan = SkirtGroupLogic.ResolveSharedBodyPlan(sharedSlotGroupIds);
            bool requiresCloneSeparation = sharedPlan.RequiresCloneSeparation;

            // B2: 保護原骨集合と保護 DB 集合（設置場所＋実駆動先の両方で検証）を確定する。
            HashSet<Transform> protectedBones;
            HashSet<DynamicBone> protectedDbs;
            SkirtDetectionMergeLogic.ComputeProtectionSets(
                offReferencedBones,
                t => t != null ? t.parent : null,
                t => t != null && IsDirectSkirtBoneName(t.name),
                catalog.AllObservedDbs,
                db =>
                {
                    SkirtSlotOwner o;
                    return catalog.DbOwners.TryGetValue(db, out o) ? o : SkirtSlotOwner.Unknown;
                },
                includeFlags,
                db => db != null ? db.m_Root : null,
                db => CollectDbDrivenList(db),
                out protectedBones,
                out protectedDbs);

            // R04: Detect 途中で例外が発生しても生成済み DetachedSlotHandle を全件解放する。
            using (var detectHandleScope = new SkirtHandleTransferScope<DetachedSlotHandle>())
            {
                if (requiresCloneSeparation)
                {
                    // グループごとに所属系統 A スロット群をまとめて 1 つの DetachedSlotHandle.CreateCombined へまとめる。
                    // これにより OFF スロットの原骨および唯一共有 DB は 100% 保護される。
                    var groupsById = new Dictionary<string, List<SkirtSlotInfo>>(StringComparer.Ordinal);
                    var groupOrder = new List<string>();
                    var groupDepth = new Dictionary<string, int>(StringComparer.Ordinal);
                    var handledSharedSlots = new HashSet<string>(StringComparer.Ordinal);

                    for (int i = 0; i < permittedSharedSlots.Count; i++)
                    {
                        var s = permittedSharedSlots[i];
                        string gid = config.ResolveSlotGroupId(s.SlotKey, s.DefaultGroupId);
                        if (string.IsNullOrEmpty(gid)) continue;

                        List<SkirtSlotInfo> slotList;
                        if (!groupsById.TryGetValue(gid, out slotList))
                        {
                            slotList = new List<SkirtSlotInfo>();
                            groupsById[gid] = slotList;
                            groupOrder.Add(gid);
                            groupDepth[gid] = 0;
                        }
                        slotList.Add(s);

                        int d = config.GetSlotMaxDepth(s.SlotKey);
                        if (d >= 2 && d > groupDepth[gid]) groupDepth[gid] = d;
                    }

                    groupOrder.Sort(StringComparer.Ordinal);

                    for (int gi = 0; gi < groupOrder.Count; gi++)
                    {
                        string gid = groupOrder[gi];
                        var slotList = groupsById[gid];
                        if (slotList.Count == 0) continue;
                        slotList.Sort((a, b) => string.CompareOrdinal(a.SlotKey, b.SlotKey));

                        var origRoots = ExtractReferencedRootSkirtBones(slotList);
                        List<DynamicBone> refDbs;
                        List<DynamicBone> ownedDbs;
                        ResolveDetachedReferenceAndOwnedDbs(
                            slotList, origRoots, stdBucketsByOwner, catalog.AllStandardDbs, protectedDbs,
                            out refDbs, out ownedDbs);

                        int groupDeepest = SkirtSlotScanner.ComputeDeepestReferencedSkirtDepth(slotList);
                        int minCloneDepth = SkirtChainBuildLogic.ResolveMinCloneDepth(
                            groupDepth[gid], config.AutoTrimUnweightedTail, groupDeepest);
                        var origTop = ResolveSkirtTopTransform(slotList[0], refDbs);
                        var combinedHandle = DetachedSlotHandle.CreateCombined("Group_" + gid, slotList, origTop, minCloneDepth);
                        if (combinedHandle == null)
                        {
                            SpcrSkirtPlugin.Log?.LogInfo(
                                $"[Detect] CreateCombined failed for group '{gid}'; falling back to per-slot detached check.");
                            continue;
                        }
                        detectHandleScope.Track(combinedHandle);

                        var sg = BuildDetachedGroup(
                            slotList, combinedHandle, origTop, rootBone, refDbs, ownedDbs, chaControl,
                            "SharedSkirt_" + gid, gid, groupDepth[gid]);
                        if (sg != null && sg.RootChainTransforms.Count >= 1)
                        {
                            for (int i = 0; i < slotList.Count; i++) handledSharedSlots.Add(slotList[i].SlotKey);
                            result.Add(sg);
                        }
                        else
                        {
                            detectHandleScope.MarkTransferred(combinedHandle);
                            combinedHandle.Dispose();
                        }
                    }

                    // CreateCombined 失敗時の個別再試行（B2 / R03: 保護検査＋原根からの担当 DB 解決を必ず通す）。
                    for (int i = 0; i < permittedSharedSlots.Count; i++)
                    {
                        var slotInfo = permittedSharedSlots[i];
                        if (slotInfo == null || handledSharedSlots.Contains(slotInfo.SlotKey)) continue;
                        string slotGroupId = config.ResolveSlotGroupId(slotInfo.SlotKey, slotInfo.DefaultGroupId);
                        if (string.IsNullOrEmpty(slotGroupId)) continue;

                        var singleList = new List<SkirtSlotInfo> { slotInfo };
                        var slotOrigRoots = ExtractReferencedRootSkirtBones(singleList);
                        List<DynamicBone> slotRefDbs;
                        List<DynamicBone> slotOwnedDbs;
                        ResolveDetachedReferenceAndOwnedDbs(
                            singleList, slotOrigRoots, stdBucketsByOwner, catalog.AllStandardDbs, protectedDbs,
                            out slotRefDbs, out slotOwnedDbs);

                        int slotExplicitDepth = config.GetSlotMaxDepth(slotInfo.SlotKey);
                        int slotDeepest = SkirtSlotScanner.ComputeDeepestReferencedSkirtDepth(slotInfo);
                        int minCloneDepth = SkirtChainBuildLogic.ResolveMinCloneDepth(
                            slotExplicitDepth, config.AutoTrimUnweightedTail, slotDeepest);
                        var origTop = ResolveSkirtTopTransform(slotInfo, slotRefDbs);
                        var detached = DetachedSlotHandle.Create(slotInfo, origTop, minCloneDepth);
                        if (detached == null)
                        {
                            SpcrSkirtPlugin.Log?.LogWarning(
                                $"[Detect] Skipped shared slot '{slotInfo.SlotKey}' because safe clone separation failed.");
                            continue;
                        }
                        detectHandleScope.Track(detached);

                        var dg = BuildDetachedGroup(
                            singleList, detached, origTop, rootBone, slotRefDbs, slotOwnedDbs, chaControl,
                            "DetachedSkirt_" + slotInfo.SlotKey, slotGroupId, slotExplicitDepth);
                        if (dg != null && dg.RootChainTransforms.Count >= 1)
                        {
                            handledSharedSlots.Add(slotInfo.SlotKey);
                            result.Add(dg);
                        }
                        else
                        {
                            detectHandleScope.MarkTransferred(detached);
                            detached.Dispose();
                        }
                    }
                }
                else
                {
                    // B3 / B4: 未分離共有スロットは DB なしも含め先に根集合を算出し、
                    // 同一 PhysicsGroupId 内の連結成分を 1 回で統合・決定論的全順序で集約する。
                    // stdGroups[0] 先頭依存と standardSet 全件集中を完全に廃止。
                    var mergeUnits = new List<SkirtMergeUnit<Transform, GameObject, SkinnedMeshRenderer, DynamicBone, DynamicBoneCollider>>();
                    for (int i = 0; i < permittedSharedSlots.Count; i++)
                    {
                        var slotInfo = permittedSharedSlots[i];
                        if (slotInfo == null) continue;
                        string slotGroupId = config.ResolveSlotGroupId(slotInfo.SlotKey, slotInfo.DefaultGroupId);
                        if (string.IsNullOrEmpty(slotGroupId)) continue;

                        List<DynamicBone> ownerDbs;
                        stdBucketsByOwner.TryGetValue(slotInfo.Owner, out ownerDbs);

                        var slotRoots = ExtractStandardSlotRoots(slotInfo, ownerDbs);
                        if (slotRoots.Count == 0) continue;

                        // B2 防御チェック: 保護原骨と交差する未分離スロットは安全のためスキップ。
                        bool hitsProtected = false;
                        for (int r = 0; r < slotRoots.Count; r++)
                        {
                            if (protectedBones.Contains(slotRoots[r]))
                            {
                                hitsProtected = true;
                                break;
                            }
                        }
                        if (hitsProtected)
                        {
                            SpcrSkirtPlugin.Log?.LogWarning(
                                $"[Detect] Skipped unseparated shared slot '{slotInfo.SlotKey}' because it references a protected bone.");
                            continue;
                        }

                        var unit = new SkirtMergeUnit<Transform, GameObject, SkinnedMeshRenderer, DynamicBone, DynamicBoneCollider>
                        {
                            SlotKey = slotInfo.SlotKey,
                            PhysicsGroupId = slotGroupId,
                            ExplicitMaxDepth = config.GetSlotMaxDepth(slotInfo.SlotKey),
                            ClothObject = slotInfo.SlotRoot
                        };
                        unit.Roots.AddRange(slotRoots);
                        unit.Renderers.AddRange(slotInfo.SkirtRenderers);
                        if (ownerDbs != null) unit.DirectDbs.AddRange(ownerDbs);
                        mergeUnits.Add(unit);
                    }

                    var mergedComponents = SkirtDetectionMergeLogic.MergeConnectedComponents(
                        mergeUnits,
                        permittedStandardDbs,
                        protectedDbs,
                        db => db != null ? db.m_Root : null,
                        db => db != null ? db.m_Colliders : null,
                        t => t != null ? t.parent : null,
                        BuildTransformOrderKey,
                        BuildGameObjectOrderKey,
                        BuildComponentOrderKey,
                        BuildComponentOrderKey,
                        BuildComponentOrderKey);

                    for (int c = 0; c < mergedComponents.Count; c++)
                    {
                        var comp = mergedComponents[c];
                        if (comp == null || comp.Roots.Count == 0) continue;

                        var g = BuildMergedStandardGroup(chaControl, comp, rootBone);
                        if (g != null && g.RootChainTransforms.Count >= 1)
                        {
                            result.Add(g);
                        }
                    }
                }

                // 4. System B: independent bone groups (clothes / accessory slots). Never re-merged with System A.
                for (int i = 0; i < catalog.IndependentSlots.Count; i++)
                {
                    var slot = catalog.IndependentSlots[i];
                    if (slot == null || slot.ExcludedByInclude || !includeFlags.IsOwnerIncluded(slot.Owner)) continue;
                    string slotGroupId = config.ResolveSlotGroupId(slot.SlotKey, slot.DefaultGroupId);
                    if (string.IsNullOrEmpty(slotGroupId)) continue;
                    var modGroup = BuildIndependentGroup(slot, config, rootBone, protectedBones, protectedDbs);
                    if (modGroup != null && modGroup.RootChainTransforms.Count >= 1)
                    {
                        result.Add(modGroup);
                    }
                }

                detectHandleScope.MarkAllTransferred();
            }

            return result;
        }

        private static List<Transform> CollectDbDrivenList(DynamicBone db)
        {
            var set = new HashSet<Transform>();
            CollectDbDrivenTransforms(db, set);
            return new List<Transform>(set);
        }

        private static List<Transform> ExtractReferencedRootSkirtBones(IList<SkirtSlotInfo> slots)
        {
            var rootSet = new HashSet<Transform>();
            var roots = new List<Transform>();
            if (slots == null) return roots;
            for (int s = 0; s < slots.Count; s++)
            {
                var slot = slots[s];
                if (slot == null) continue;
                foreach (var bone in slot.ReferencedSkirtBones)
                {
                    var cur = bone;
                    while (cur != null && cur.parent != null && SkirtSlotScanner.IsBodySkirtBoneName(cur.parent.name))
                    {
                        cur = cur.parent;
                    }
                    if (cur != null && cur.childCount > 0 && rootSet.Add(cur))
                    {
                        roots.Add(cur);
                    }
                }
            }
            SkirtDetectionMergeLogic.SortByOrderKey(roots, BuildTransformOrderKey);
            return roots;
        }

        private static List<Transform> ExtractStandardSlotRoots(SkirtSlotInfo slotInfo, List<DynamicBone> ownerDbs)
        {
            var seenRoots = new HashSet<Transform>();
            var roots = new List<Transform>();

            if (ownerDbs != null && ownerDbs.Count > 0)
            {
                for (int d = 0; d < ownerDbs.Count; d++)
                {
                    var db = ownerDbs[d];
                    if (db == null || db.m_Root == null) continue;

                    if (!IsDirectSkirtBoneName(db.m_Root.name) && db.m_Root.childCount >= 2)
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
                                if (HasSkirtBoneName(child) && seenRoots.Add(child)) roots.Add(child);
                            }
                            continue;
                        }
                    }

                    var root = UnwrapDummySkirtRoot(db.m_Root);
                    if (root != null && seenRoots.Add(root)) roots.Add(root);
                }
            }

            if (roots.Count == 0 && slotInfo != null)
            {
                var refRoots = ExtractReferencedRootSkirtBones(new List<SkirtSlotInfo> { slotInfo });
                for (int i = 0; i < refRoots.Count; i++)
                {
                    if (seenRoots.Add(refRoots[i])) roots.Add(refRoots[i]);
                }
            }

            SkirtDetectionMergeLogic.SortByOrderKey(roots, BuildTransformOrderKey);
            return roots;
        }

        /// <summary>
        /// B2 / R03: 複製グループ（CreateCombined および個別再試行）の原根から参照用 DB と停止所有 DB を分離決定する。
        /// 保護 DB はフィルタ／コライダー参照のみに含め、停止・復元・FK 再停止の所有権から除外する。
        /// </summary>
        private static void ResolveDetachedReferenceAndOwnedDbs(
            IList<SkirtSlotInfo> slotList,
            IList<Transform> origRoots,
            Dictionary<SkirtSlotOwner, List<DynamicBone>> stdBucketsByOwner,
            List<DynamicBone> allStandardDbs,
            HashSet<DynamicBone> protectedDbs,
            out List<DynamicBone> refDbs,
            out List<DynamicBone> ownedDbs)
        {
            refDbs = new List<DynamicBone>();
            ownedDbs = new List<DynamicBone>();
            var seenRef = new HashSet<DynamicBone>();

            // 1. 該当スロット自身が所有する許可済み標準 DB を優先収集。
            if (slotList != null && stdBucketsByOwner != null)
            {
                for (int i = 0; i < slotList.Count; i++)
                {
                    var s = slotList[i];
                    if (s == null) continue;
                    List<DynamicBone> ownerDbs;
                    if (!stdBucketsByOwner.TryGetValue(s.Owner, out ownerDbs)) continue;
                    for (int k = 0; k < ownerDbs.Count; k++)
                    {
                        var db = ownerDbs[k];
                        if (db != null && seenRef.Add(db)) refDbs.Add(db);
                    }
                }
            }

            // 2. 原根を駆動する標準 DB（別スロット所有・保護 DB 含む）をフィルタ／コライダー参照用に補完する（R03）。
            if (allStandardDbs != null && origRoots != null && origRoots.Count > 0)
            {
                for (int d = 0; d < allStandardDbs.Count; d++)
                {
                    var db = allStandardDbs[d];
                    if (db == null || db.m_Root == null || seenRef.Contains(db)) continue;
                    bool coversAny = false;
                    for (int r = 0; r < origRoots.Count; r++)
                    {
                        if (SkirtDetectionMergeLogic.IsSameOrDescendant(origRoots[r], db.m_Root, t => t != null ? t.parent : null))
                        {
                            coversAny = true;
                            break;
                        }
                    }
                    if (coversAny && seenRef.Add(db)) refDbs.Add(db);
                }
            }

            SkirtDetectionMergeLogic.SortByOrderKey(refDbs, BuildComponentOrderKey);

            // 3. 停止・復元所有 DB は保護集合外かつ原根と交差する DB のみ（B2）。
            for (int i = 0; i < refDbs.Count; i++)
            {
                var db = refDbs[i];
                if (db == null || (protectedDbs != null && protectedDbs.Contains(db))) continue;
                bool coversAny = false;
                if (origRoots != null && db.m_Root != null)
                {
                    for (int r = 0; r < origRoots.Count; r++)
                    {
                        if (SkirtDetectionMergeLogic.IsSameOrDescendant(origRoots[r], db.m_Root, t => t != null ? t.parent : null))
                        {
                            coversAny = true;
                            break;
                        }
                    }
                }
                if (coversAny) ownedDbs.Add(db);
            }
            SkirtDetectionMergeLogic.SortByOrderKey(ownedDbs, BuildComponentOrderKey);
        }

        private static DetectedSkirtGroup BuildMergedStandardGroup(
            ChaControl chaControl,
            SkirtMergedComponent<Transform, GameObject, SkinnedMeshRenderer, DynamicBone, DynamicBoneCollider> comp,
            Transform fallbackRootBone)
        {
            string groupId = string.IsNullOrEmpty(comp.RepresentativeSlotKey)
                ? "StandardSkirt"
                : ("StandardSkirt_" + comp.RepresentativeSlotKey);

            var group = new DetectedSkirtGroup
            {
                GroupId = groupId,
                SlotKey = comp.RepresentativeSlotKey,
                PhysicsGroupId = comp.PhysicsGroupId,
                ExplicitMaxDepth = comp.ExplicitMaxDepth,
                ClothObject = comp.RepresentativeClothObject,
                IsStandardSkirt = true,
                Kind = SkirtSlotKind.SharedBodySkirt,
                HasExplicitOwnedDynamicBones = true,
                HasPermittedRenderers = true
            };

            group.SlotKeys.AddRange(comp.SlotKeys);
            group.ClothObjects.AddRange(comp.ClothObjects);
            group.PermittedRenderers.AddRange(comp.Renderers);
            group.SourceDynamicBones.AddRange(comp.ReferenceDbs);
            group.OwnedDynamicBones.AddRange(comp.OwnedDbs);
            group.RootChainTransforms.AddRange(comp.Roots);
            group.Colliders.AddRange(comp.Colliders);

            if (group.Colliders.Count == 0 && chaControl != null && chaControl.objBodyBone != null)
            {
                var bodyCols = chaControl.objBodyBone.GetComponentsInChildren<DynamicBoneCollider>(true);
                if (bodyCols != null)
                {
                    var seenCols = new HashSet<DynamicBoneCollider>();
                    for (int i = 0; i < bodyCols.Length; i++)
                    {
                        if (bodyCols[i] != null && seenCols.Add(bodyCols[i])) group.Colliders.Add(bodyCols[i]);
                    }
                    SkirtDetectionMergeLogic.SortByOrderKey(group.Colliders, BuildComponentOrderKey);
                }
            }

            if (group.RootChainTransforms.Count < 2)
            {
                if (group.RootChainTransforms.Count == 1)
                {
                    var chainRoot = group.RootChainTransforms[0];
                    var parent = chainRoot != null ? chainRoot.parent : null;
                    group.RootBone = parent ?? fallbackRootBone;
                    group.AutoIsLoop = false;
                    group.DetectedTopology = SkirtChainTopology.OpenSheet;
                }
                return group;
            }

            group.RootBone = ResolveGroupRootBone(group.RootChainTransforms, fallbackRootBone);
            AnalyzeChains(group.RootChainTransforms, group.RootBone, out bool autoLoop, out string sortSummary, out _, out SkirtChainTopology topo);
            group.AutoIsLoop = autoLoop;
            group.DetectedTopology = topo;
            group.RadialSortSummary = sortSummary;
            return group;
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
            IList<SkirtSlotInfo> slots,
            DetachedSlotHandle detached,
            Transform origTop,
            Transform fallbackRootBone,
            List<DynamicBone> refDbs,
            List<DynamicBone> ownedDbs,
            ChaControl chaControl,
            string groupId,
            string physicsGroupId,
            int explicitMaxDepth)
        {
            if (slots == null || slots.Count == 0 || detached == null) return null;

            var slotKeys = new List<string>();
            var clothObjects = new List<GameObject>();
            var clothByKey = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            var seenCloths = new HashSet<GameObject>();

            for (int i = 0; i < slots.Count; i++)
            {
                var s = slots[i];
                if (s == null) continue;
                if (!string.IsNullOrEmpty(s.SlotKey) && seenKeys.Add(s.SlotKey))
                {
                    slotKeys.Add(s.SlotKey);
                    if (s.SlotRoot != null && !clothByKey.ContainsKey(s.SlotKey))
                        clothByKey[s.SlotKey] = s.SlotRoot;
                }
                if (s.SlotRoot != null && seenCloths.Add(s.SlotRoot))
                {
                    clothObjects.Add(s.SlotRoot);
                }
            }

            slotKeys.Sort(StringComparer.Ordinal);
            SkirtDetectionMergeLogic.SortByOrderKey(clothObjects, BuildGameObjectOrderKey);

            string repKey = slotKeys.Count > 0 ? slotKeys[0] : string.Empty;
            GameObject repCloth = null;
            if (!string.IsNullOrEmpty(repKey)) clothByKey.TryGetValue(repKey, out repCloth);
            if (repCloth == null && clothObjects.Count > 0) repCloth = clothObjects[0];

            var group = new DetectedSkirtGroup
            {
                GroupId = groupId,
                SlotKey = repKey,
                PhysicsGroupId = physicsGroupId,
                ExplicitMaxDepth = explicitMaxDepth >= 2 ? explicitMaxDepth : 0,
                ClothObject = repCloth,
                DetachedHandle = detached,
                IsStandardSkirt = true,
                Kind = SkirtSlotKind.SharedBodySkirt,
                HasExplicitOwnedDynamicBones = true,
                HasPermittedRenderers = true
            };
            group.SlotKeys.AddRange(slotKeys);
            group.ClothObjects.AddRange(clothObjects);
            group.PermittedRenderers.AddRange(detached.Renderers);

            var seenCols = new HashSet<DynamicBoneCollider>();
            if (refDbs != null)
            {
                for (int i = 0; i < refDbs.Count; i++)
                {
                    var db = refDbs[i];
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
            if (ownedDbs != null)
            {
                for (int i = 0; i < ownedDbs.Count; i++)
                {
                    if (ownedDbs[i] != null) group.OwnedDynamicBones.Add(ownedDbs[i]);
                }
            }
            if (group.Colliders.Count == 0 && chaControl != null && chaControl.objBodyBone != null)
            {
                var bodyCols = chaControl.objBodyBone.GetComponentsInChildren<DynamicBoneCollider>(true);
                if (bodyCols != null)
                {
                    for (int i = 0; i < bodyCols.Length; i++)
                    {
                        if (bodyCols[i] != null && seenCols.Add(bodyCols[i])) group.Colliders.Add(bodyCols[i]);
                    }
                }
            }
            SkirtDetectionMergeLogic.SortByOrderKey(group.Colliders, BuildComponentOrderKey);

            for (int i = 0; i < detached.ChainRoots.Count; i++)
            {
                var chainRoot = detached.ChainRoots[i];
                if (chainRoot != null && chainRoot.childCount > 0)
                {
                    group.RootChainTransforms.Add(chainRoot);
                }
            }
            SkirtDetectionMergeLogic.SortByOrderKey(group.RootChainTransforms, BuildTransformOrderKey);

            if (group.RootChainTransforms.Count < 2)
            {
                if (group.RootChainTransforms.Count == 1)
                {
                    var chainRoot = group.RootChainTransforms[0];
                    var parent = chainRoot != null ? chainRoot.parent : null;
                    group.RootBone = origTop ?? parent ?? fallbackRootBone;
                    group.AutoIsLoop = false;
                    group.DetectedTopology = SkirtChainTopology.OpenSheet;
                }
                return group;
            }

            group.RootBone = origTop != null ? origTop : ResolveGroupRootBone(group.RootChainTransforms, fallbackRootBone);
            AnalyzeChains(group.RootChainTransforms, group.RootBone, out bool autoLoop, out string sortSummary, out _, out SkirtChainTopology topo);
            group.AutoIsLoop = autoLoop;
            group.DetectedTopology = topo;
            group.RadialSortSummary = sortSummary;
            return group;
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

        internal static Transform ResolveWaistRootBone(ChaControl chaControl)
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
