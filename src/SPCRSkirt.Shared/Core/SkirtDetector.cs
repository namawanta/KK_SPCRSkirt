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
    }

    public static class SkirtDetector
    {
        private struct ModBucketKey : IEquatable<ModBucketKey>
        {
            public readonly GameObject Owner;
            public readonly Transform Parent;

            public ModBucketKey(GameObject owner, Transform parent)
            {
                Owner = owner;
                Parent = parent;
            }

            public bool Equals(ModBucketKey other)
            {
                return Owner == other.Owner && Parent == other.Parent;
            }

            public override bool Equals(object obj)
            {
                return obj is ModBucketKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h1 = Owner != null ? Owner.GetInstanceID() : 0;
                    int h2 = Parent != null ? Parent.GetInstanceID() : 0;
                    return (h1 * 397) ^ h2;
                }
            }
        }
        public static List<DetectedSkirtGroup> Detect(ChaControl chaControl, SPCRSkirtConfig config)
        {
            var result = new List<DetectedSkirtGroup>();
            if (chaControl == null || config == null) return result;

            Transform rootBone = ResolveWaistRootBone(chaControl);
            var hairRoots = CollectHairTransforms(chaControl);

            var candidateDbs = new List<DynamicBone>();
            var seenDbs = new HashSet<DynamicBone>();

            // 1. Scan objClothes slots
            if (chaControl.objClothes != null)
            {
                for (int slot = 0; slot < chaControl.objClothes.Length; slot++)
                {
                    var go = chaControl.objClothes[slot];
                    if (go == null) continue;
                    if (slot == 0 && !config.IncludeTopClothes) continue;
                    if (slot == 1 && !config.IncludeBotClothes) continue;

                    var dbs = go.GetComponentsInChildren<DynamicBone>(true);
                    if (dbs == null) continue;
                    for (int i = 0; i < dbs.Length; i++)
                    {
                        var db = dbs[i];
                        if (db != null && seenDbs.Add(db))
                        {
                            candidateDbs.Add(db);
                        }
                    }
                }
            }

            // 2. Scan accessories / MoreAccessories / ClothesToAccessories outside objClothes
            if (config.IncludeAccessorySkirts)
            {
                var allDbs = chaControl.GetComponentsInChildren<DynamicBone>(true);
                if (allDbs != null)
                {
                    for (int i = 0; i < allDbs.Length; i++)
                    {
                        var db = allDbs[i];
                        if (db == null || seenDbs.Contains(db)) continue;
                        if (IsUnderAnyRoot(db.transform, hairRoots)) continue;
                        if (!config.IncludeTopClothes && chaControl.objClothes != null && chaControl.objClothes.Length > 0 && chaControl.objClothes[0] != null && db.transform.IsChildOf(chaControl.objClothes[0].transform)) continue;
                        if (!config.IncludeBotClothes && chaControl.objClothes != null && chaControl.objClothes.Length > 1 && chaControl.objClothes[1] != null && db.transform.IsChildOf(chaControl.objClothes[1].transform)) continue;

                        if (seenDbs.Add(db))
                        {
                            candidateDbs.Add(db);
                        }
                    }
                }
            }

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
            var scannedSlots = SkirtSlotScanner.ScanSkirtSlots(chaControl);
            for (int i = 0; i < scannedSlots.Count; i++)
            {
                if (scannedSlots[i].SlotRoot != null)
                    slotByGo[scannedSlots[i].SlotRoot] = scannedSlots[i];
            }

            var stdGroups = new List<DetectedSkirtGroup>();
            var handledDetachedSlots = new HashSet<string>(StringComparer.Ordinal);
            var handledSharedSlots = new HashSet<string>(StringComparer.Ordinal);
            bool hasAnyExcludedSlot = scannedSlots.Exists(s => s != null && config.GetSlotMode(s.SlotKey) == SkirtSlotMode.Exclude);

            for (int i = 0; i < stdOrder.Count; i++)
            {
                var owner = stdOrder[i];
                var dbs = stdBuckets[owner];
                if (!slotByGo.TryGetValue(owner, out var slotInfo))
                {
                    // Owner has DynamicBone on cf_j_sk_* but no active renderer with weighted skirt bones at depth >= 1 (e.g. underwear).
                    continue;
                }
                var slotMode = config.GetSlotMode(slotInfo.SlotKey);

                if (slotMode == SkirtSlotMode.Exclude)
                {
                    continue;
                }

                if (slotMode == SkirtSlotMode.Detach)
                {
                    var origTop = ResolveSkirtTopTransform(slotInfo, dbs);
                    var detached = DetachedSlotHandle.Create(slotInfo, origTop);
                    if (detached != null)
                    {
                        var dg = BuildDetachedGroup(slotInfo, detached, origTop, rootBone, dbs);
                        if (dg != null && dg.RootChainTransforms.Count >= 2)
                        {
                            dg.ExplicitMaxDepth = config.GetSlotMaxDepth(slotInfo.SlotKey);
                            result.Add(dg);
                            handledDetachedSlots.Add(slotInfo.SlotKey);
                            continue;
                        }
                        detached.Dispose();
                    }
                }

                if (hasAnyExcludedSlot)
                {
                    // Shared slots will be isolated together on a combined cloned bone set below so Exclude slots remain untouched.
                    continue;
                }

                string gId = stdOrder.Count == 1 ? "StandardSkirt" : ("StandardSkirt_" + owner.name);
                var g = BuildGroup(gId, owner, rootBone, dbs, true);
                if (g != null && g.RootChainTransforms.Count >= 2)
                {
                    g.SlotKey = slotInfo.SlotKey;
                    if (!g.SlotKeys.Contains(slotInfo.SlotKey)) g.SlotKeys.Add(slotInfo.SlotKey);
                    g.ExplicitMaxDepth = config.GetSlotMaxDepth(slotInfo.SlotKey);
                    if (owner != null && !g.ClothObjects.Contains(owner)) g.ClothObjects.Add(owner);
                    stdGroups.Add(g);
                    handledSharedSlots.Add(slotInfo.SlotKey);
                }
            }

            if (hasAnyExcludedSlot)
            {
                // Isolate all Shared slots onto one combined cloned bone set so Exclude slots stay 100% untouched on body cf_j_sk_*.
                var sharedSlots = new List<SkirtSlotInfo>();
                var sharedDbs = new List<DynamicBone>();
                var seenSharedDb = new HashSet<DynamicBone>();
                int sharedMaxDepth = 0;

                for (int i = 0; i < scannedSlots.Count; i++)
                {
                    var s = scannedSlots[i];
                    if (s == null || config.GetSlotMode(s.SlotKey) != SkirtSlotMode.Shared) continue;
                    sharedSlots.Add(s);
                    int d = config.GetSlotMaxDepth(s.SlotKey);
                    if (d >= 2 && d > sharedMaxDepth) sharedMaxDepth = d;
                    if (s.SlotRoot != null && stdBuckets.TryGetValue(s.SlotRoot, out var ownerDbs))
                    {
                        for (int k = 0; k < ownerDbs.Count; k++)
                        {
                            if (ownerDbs[k] != null && seenSharedDb.Add(ownerDbs[k]))
                                sharedDbs.Add(ownerDbs[k]);
                        }
                    }
                }

                if (sharedSlots.Count > 0)
                {
                    var origTop = ResolveSkirtTopTransform(sharedSlots[0], sharedDbs);
                    var combinedHandle = DetachedSlotHandle.CreateCombined("Shared", sharedSlots, origTop);
                    if (combinedHandle != null)
                    {
                        var sg = BuildDetachedGroup(sharedSlots[0], combinedHandle, origTop, rootBone, sharedDbs);
                        if (sg != null && sg.RootChainTransforms.Count >= 2)
                        {
                            sg.GroupId = sharedSlots.Count == 1 ? ("SharedSkirt_" + sharedSlots[0].SlotKey) : "SharedSkirt_Combined";
                            sg.ExplicitMaxDepth = sharedMaxDepth;
                            for (int i = 0; i < sharedSlots.Count; i++)
                            {
                                var s = sharedSlots[i];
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
            }
            else
            {
                // Handle Shared slots that reference cf_j_sk_* without owning a DynamicBone (e.g. Cloth:4 Gloves jacket)
                for (int i = 0; i < scannedSlots.Count; i++)
                {
                    var slotInfo = scannedSlots[i];
                    if (slotInfo == null || handledSharedSlots.Contains(slotInfo.SlotKey)) continue;
                    if (config.GetSlotMode(slotInfo.SlotKey) != SkirtSlotMode.Shared) continue;

                    if (stdGroups.Count > 0 && stdGroups[0] != null)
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
                        if (sg != null && sg.RootChainTransforms.Count >= 2)
                        {
                            sg.ExplicitMaxDepth = config.GetSlotMaxDepth(slotInfo.SlotKey);
                            stdGroups.Add(sg);
                            handledSharedSlots.Add(slotInfo.SlotKey);
                        }
                    }
                }
            }

            // Also handle any slot configured as Detach that references cf_j_sk_* without owning its own DynamicBone
            for (int i = 0; i < scannedSlots.Count; i++)
            {
                var slotInfo = scannedSlots[i];
                if (slotInfo == null || handledDetachedSlots.Contains(slotInfo.SlotKey)) continue;
                if (config.GetSlotMode(slotInfo.SlotKey) != SkirtSlotMode.Detach) continue;

                var origTop = ResolveSkirtTopTransform(slotInfo, null);
                var detached = DetachedSlotHandle.Create(slotInfo, origTop);
                if (detached == null) continue;

                var dg = BuildDetachedGroup(slotInfo, detached, origTop, rootBone, null);
                if (dg != null && dg.RootChainTransforms.Count >= 2)
                {
                    dg.ExplicitMaxDepth = config.GetSlotMaxDepth(slotInfo.SlotKey);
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

            // If SPCR drives body cf_j_sk_* via a Shared group, ensure no Exclude/filtered slot's DynamicBone fights it.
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

            // 4. MOD heuristic grouped by owning container (clothes or accessory slot)
            if (config.EnableModHeuristic)
            {
                var claimedModDbs = new HashSet<DynamicBone>();
                int minRadial = Mathf.Max(2, config.ModMinRadialChains);

                // 4a. Single-root multi-chain MOD skirts (e.g. MMD-ported kk_maid_skirt_root with 00..07 child chains)
                for (int i = 0; i < candidateDbs.Count; i++)
                {
                    var db = candidateDbs[i];
                    if (db == null || db.m_Root == null || standardSet.Contains(db)) continue;
                    if (IsExcludedByKeyword(db.m_Root.name, config.ExcludedBoneKeywords)) continue;

                    var validChildren = new List<Transform>();
                    for (int c = 0; c < db.m_Root.childCount; c++)
                    {
                        var ch = db.m_Root.GetChild(c);
                        if (ch == null || ch.childCount == 0) continue;
                        if (IsExcludedByKeyword(ch.name, config.ExcludedBoneKeywords)) continue;
                        validChildren.Add(ch);
                    }

                    if (validChildren.Count < minRadial) continue;

                    GameObject owner = ResolveOwningSlotObject(chaControl, db.gameObject);
                    if (!IsClothSlotObject(chaControl, owner) && !IsNearWaistHeightTransforms(validChildren, rootBone, 0.35f)) continue;
                    if (!HasRadialSpreadTransforms(validChildren, rootBone)) continue;

                    var modGroup = new DetectedSkirtGroup
                    {
                        GroupId = "ModSkirt_" + db.m_Root.name,
                        ClothObject = owner,
                        IsStandardSkirt = false
                    };
                    modGroup.SourceDynamicBones.Add(db);
                    modGroup.RootChainTransforms.AddRange(validChildren);
                    if (db.m_Colliders != null)
                    {
                        var seenCols = new HashSet<DynamicBoneCollider>();
                        for (int c = 0; c < db.m_Colliders.Count; c++)
                        {
                            var col = db.m_Colliders[c];
                            if (col != null && seenCols.Add(col)) modGroup.Colliders.Add(col);
                        }
                    }

                    modGroup.RootBone = ResolveGroupRootBone(modGroup.RootChainTransforms, rootBone);
                    SortChainsRadially(modGroup.RootChainTransforms, modGroup.RootBone, out bool autoLoop, out string sortSummary);
                    modGroup.AutoIsLoop = autoLoop;
                    modGroup.RadialSortSummary = sortSummary;
                    result.Add(modGroup);
                    claimedModDbs.Add(db);
                }

                // 4b. Multi-DB MOD skirts grouped by owning container + parent bone
                var modBuckets = new Dictionary<ModBucketKey, List<DynamicBone>>();
                var bucketOrder = new List<ModBucketKey>();

                for (int i = 0; i < candidateDbs.Count; i++)
                {
                    var db = candidateDbs[i];
                    if (db == null || db.m_Root == null || standardSet.Contains(db) || claimedModDbs.Contains(db)) continue;
                    if (db.m_Root.childCount == 0) continue;
                    if (IsExcludedByKeyword(db.m_Root.name, config.ExcludedBoneKeywords)) continue;

                    GameObject owner = ResolveOwningSlotObject(chaControl, db.gameObject);
                    Transform groupParent = ResolveModBucketParent(db.m_Root, owner);
                    var key = new ModBucketKey(owner, groupParent);
                    if (!modBuckets.TryGetValue(key, out var list))
                    {
                        list = new List<DynamicBone>();
                        modBuckets[key] = list;
                        bucketOrder.Add(key);
                    }
                    list.Add(db);
                }

                for (int b = 0; b < bucketOrder.Count; b++)
                {
                    var bucketKey = bucketOrder[b];
                    var owner = bucketKey.Owner;
                    var candidates = modBuckets[bucketKey];
                    if (candidates.Count < minRadial) continue;
                    if (!IsClothSlotObject(chaControl, owner) && !IsNearWaistHeight(candidates, rootBone, 0.35f)) continue;
                    if (!HasRadialSpread(candidates, rootBone)) continue;

                    string groupId = bucketKey.Parent != null
                        ? $"ModSkirt_{owner.name}_{bucketKey.Parent.name}"
                        : ("ModSkirt_" + owner.name);
                    var modGroup = BuildGroup(groupId, owner, rootBone, candidates, false);
                    if (modGroup != null && modGroup.RootChainTransforms.Count >= 2)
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

            if (group.RootChainTransforms.Count < 2) return group;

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

            if (group.RootChainTransforms.Count < 2) return group;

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

            if (group.RootChainTransforms.Count < 2) return group;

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
            autoLoop = false;
            summary = string.Empty;
            if (chains == null || chains.Count == 0 || referenceFrame == null) return;

            var localPoints = new Vector3[chains.Count];
            Vector3 centroid = Vector3.zero;
            for (int i = 0; i < chains.Count; i++)
            {
                localPoints[i] = referenceFrame.InverseTransformPoint(chains[i].position);
                centroid += localPoints[i];
            }
            centroid /= chains.Count;

            float maxDistSq = 0f;
            for (int i = 0; i < chains.Count; i++)
            {
                float dSq = (localPoints[i] - centroid).sqrMagnitude;
                if (dSq > maxDistSq) maxDistSq = dSq;
            }

            // If all chain roots coincide at a single pivot, fall back to their first child positions.
            if (maxDistSq < 2.5e-5f)
            {
                Vector3 childCentroid = Vector3.zero;
                int childValid = 0;
                var childPoints = new Vector3[chains.Count];
                for (int i = 0; i < chains.Count; i++)
                {
                    Transform ch = chains[i];
                    if (ch != null && ch.childCount > 0 && ch.GetChild(0) != null)
                    {
                        childPoints[i] = referenceFrame.InverseTransformPoint(ch.GetChild(0).position);
                        childCentroid += childPoints[i];
                        childValid++;
                    }
                    else
                    {
                        childPoints[i] = localPoints[i];
                        childCentroid += localPoints[i];
                    }
                }
                if (childValid >= 2)
                {
                    localPoints = childPoints;
                    centroid = childCentroid / chains.Count;
                }
            }

            ComputeRadialProjectionBasis(chains, referenceFrame, out Vector3 basisU, out Vector3 basisV);

            var withAngles = new List<KeyValuePair<Transform, float>>(chains.Count);
            for (int i = 0; i < chains.Count; i++)
            {
                Vector3 localPos = localPoints[i] - centroid;
                float u = Vector3.Dot(localPos, basisU);
                float v = Vector3.Dot(localPos, basisV);
                float angle = Mathf.Atan2(v, u) * Mathf.Rad2Deg;
                if (angle < 0f) angle += 360f;
                withAngles.Add(new KeyValuePair<Transform, float>(chains[i], angle));
            }

            withAngles.Sort((a, b) => a.Value.CompareTo(b.Value));
            chains.Clear();
            for (int i = 0; i < withAngles.Count; i++)
            {
                chains.Add(withAngles[i].Key);
            }

            float maxGap = 0f;
            for (int i = 0; i < withAngles.Count; i++)
            {
                float current = withAngles[i].Value;
                float next = (i == withAngles.Count - 1) ? (withAngles[0].Value + 360f) : withAngles[i + 1].Value;
                float gap = next - current;
                if (gap > maxGap) maxGap = gap;
            }

            autoLoop = chains.Count >= 4 && maxGap < 110f;

            var sb = new StringBuilder(128);
            sb.Append($"count={withAngles.Count} maxGap={maxGap:F1}deg autoLoop={autoLoop} [");
            for (int i = 0; i < withAngles.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(withAngles[i].Key != null ? withAngles[i].Key.name : "<null>");
                sb.Append('(');
                sb.Append(withAngles[i].Value.ToString("F1"));
                sb.Append("d)");
            }
            sb.Append(']');
            summary = sb.ToString();
        }

        private static bool IsClothSlotObject(ChaControl chaControl, GameObject owner)
        {
            if (chaControl == null || owner == null || chaControl.objClothes == null) return false;
            for (int i = 0; i < chaControl.objClothes.Length; i++)
            {
                var c = chaControl.objClothes[i];
                if (c != null && (owner == c || owner.transform.IsChildOf(c.transform))) return true;
            }
            return false;
        }

        private static Transform UnwrapDummySkirtRoot(Transform tr)
        {
            if (tr != null && tr.name.StartsWith("cf_d_sk_", StringComparison.OrdinalIgnoreCase) && tr.childCount == 1)
            {
                Transform child = tr.GetChild(0);
                if (child != null && child.name.StartsWith("cf_j_sk_", StringComparison.OrdinalIgnoreCase) && child.childCount > 0)
                {
                    return child;
                }
            }
            return tr;
        }

        private static bool IsNearWaistHeight(List<DynamicBone> candidates, Transform rootBone, float maxVerticalOffset)
        {
            if (candidates == null || candidates.Count == 0) return true;
            var transforms = new List<Transform>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                if (candidates[i] != null && candidates[i].m_Root != null)
                    transforms.Add(candidates[i].m_Root);
            }
            return IsNearWaistHeightTransforms(transforms, rootBone, maxVerticalOffset);
        }

        private static bool IsNearWaistHeightTransforms(List<Transform> transforms, Transform rootBone, float maxVerticalOffset)
        {
            if (rootBone == null || transforms == null || transforms.Count == 0) return true;
            float sumY = 0f;
            int count = 0;
            for (int i = 0; i < transforms.Count; i++)
            {
                if (transforms[i] != null)
                {
                    sumY += rootBone.InverseTransformPoint(transforms[i].position).y;
                    count++;
                }
            }
            if (count == 0) return false;
            return Mathf.Abs(sumY / count) <= maxVerticalOffset;
        }

        private static bool HasRadialSpread(List<DynamicBone> candidates, Transform referenceFrame)
        {
            var transforms = new List<Transform>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                if (candidates[i] != null && candidates[i].m_Root != null)
                    transforms.Add(candidates[i].m_Root);
            }
            return HasRadialSpreadTransforms(transforms, referenceFrame);
        }

        private static bool HasRadialSpreadTransforms(List<Transform> transforms, Transform referenceFrame)
        {
            if (transforms == null || transforms.Count == 0 || referenceFrame == null) return false;

            var localPoints = new Vector3[transforms.Count];
            Vector3 centroid = Vector3.zero;
            for (int i = 0; i < transforms.Count; i++)
            {
                localPoints[i] = referenceFrame.InverseTransformPoint(transforms[i].position);
                centroid += localPoints[i];
            }
            centroid /= transforms.Count;

            float maxDistSq = 0f;
            for (int i = 0; i < transforms.Count; i++)
            {
                float dSq = (localPoints[i] - centroid).sqrMagnitude;
                if (dSq > maxDistSq) maxDistSq = dSq;
            }

            if (maxDistSq < 2.5e-5f)
            {
                Vector3 childCentroid = Vector3.zero;
                int childValid = 0;
                var childPoints = new Vector3[transforms.Count];
                for (int i = 0; i < transforms.Count; i++)
                {
                    Transform ch = transforms[i];
                    if (ch != null && ch.childCount > 0 && ch.GetChild(0) != null)
                    {
                        childPoints[i] = referenceFrame.InverseTransformPoint(ch.GetChild(0).position);
                        childCentroid += childPoints[i];
                        childValid++;
                    }
                    else
                    {
                        childPoints[i] = localPoints[i];
                        childCentroid += localPoints[i];
                    }
                }
                if (childValid >= 2)
                {
                    localPoints = childPoints;
                    centroid = childCentroid / transforms.Count;
                }
            }

            ComputeRadialProjectionBasis(transforms, referenceFrame, out Vector3 basisU, out Vector3 basisV);

            float totalDist = 0f;
            for (int i = 0; i < transforms.Count; i++)
            {
                Vector3 d = localPoints[i] - centroid;
                float u = Vector3.Dot(d, basisU);
                float v = Vector3.Dot(d, basisV);
                totalDist += Mathf.Sqrt(u * u + v * v);
            }

            return (totalDist / transforms.Count) > 0.01f;
        }

        private static bool IsDirectSkirtBoneName(string name)
        {
            return !string.IsNullOrEmpty(name) &&
                   (name.StartsWith("cf_d_sk_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("cf_j_sk_", StringComparison.OrdinalIgnoreCase));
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
                if (waist != null) return waist;
                return chaControl.objBodyBone.transform;
            }
            return chaControl.transform;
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
