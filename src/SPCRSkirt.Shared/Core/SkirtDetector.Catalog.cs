using System;
using System.Collections.Generic;
using System.Text;
using SPCRSkirt.Config;
using UnityEngine;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// 全候補スキャン結果（UI 表示用）。系統 A（体側共用 sk_*）と系統 B（独立ボーン群）を別コレクションで保持する。
    /// <c>hasAnyExcludedSlot</c> 等の実行系判定は必ず <see cref="SharedBodySlots"/> のみを参照すること。
    /// </summary>
    public sealed class SkirtSlotCatalog
    {
        public readonly List<SkirtSlotInfo> SharedBodySlots = new List<SkirtSlotInfo>();
        public readonly List<SkirtSlotInfo> IndependentSlots = new List<SkirtSlotInfo>();

        internal readonly List<DynamicBone> CandidateDbs = new List<DynamicBone>();
        internal readonly HashSet<DynamicBone> StandardDbs = new HashSet<DynamicBone>();

        /// <summary>系統 A → 系統 B の順の統合ビュー。</summary>
        public List<SkirtSlotInfo> GetAllSlots()
        {
            var all = new List<SkirtSlotInfo>(SharedBodySlots.Count + IndependentSlots.Count);
            all.AddRange(SharedBodySlots);
            all.AddRange(IndependentSlots);
            return all;
        }
    }

    public static partial class SkirtDetector
    {
        private sealed class OwnerInfo
        {
            public GameObject Root;
            public SkirtSlotKind Kind;
            public int Index;
            public string Label;
        }

        /// <summary>
        /// 1 パス統合スキャン。<paramref name="managedDbs"/> は SPCR 自身が休止させている DynamicBone 集合
        /// （「元から無効」と誤認しないために使用。null 可）。
        /// </summary>
        public static SkirtSlotCatalog BuildCatalog(ChaControl chaControl, SPCRSkirtConfig config, HashSet<DynamicBone> managedDbs)
        {
            var catalog = new SkirtSlotCatalog();
            if (chaControl == null || config == null) return catalog;

            Transform waistBone = ResolveWaistRootBone(chaControl);
            Transform headBone = ResolveHeadBone(chaControl);
            var hairRoots = CollectHairTransforms(chaControl);

            // ---- 候補 DynamicBone 収集 ------------------------------------------------------
            var seenDbs = new HashSet<DynamicBone>();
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
                        if (dbs[i] != null && seenDbs.Add(dbs[i])) catalog.CandidateDbs.Add(dbs[i]);
                    }
                }
            }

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
                        if (!config.IncludeTopClothes && IsUnderClothSlot(chaControl, db.transform, 0)) continue;
                        if (!config.IncludeBotClothes && IsUnderClothSlot(chaControl, db.transform, 1)) continue;
                        if (seenDbs.Add(db)) catalog.CandidateDbs.Add(db);
                    }
                }
            }

            for (int i = 0; i < catalog.CandidateDbs.Count; i++)
            {
                var db = catalog.CandidateDbs[i];
                if (db != null && db.m_Root != null && HasSkirtBoneName(db.m_Root))
                    catalog.StandardDbs.Add(db);
            }

            // ---- 系統 A ----------------------------------------------------------------------
            var shared = SkirtSlotScanner.ScanSkirtSlots(chaControl);
            for (int i = 0; i < shared.Count; i++)
            {
                if (shared[i] != null) catalog.SharedBodySlots.Add(shared[i]);
            }

            // ---- 系統 B ----------------------------------------------------------------------
            var attachMap = BuildAttachNodeMap(chaControl);
            var buckets = new Dictionary<GameObject, List<DynamicBone>>();
            var ownerOrder = new List<GameObject>();
            var ownerInfos = new Dictionary<GameObject, OwnerInfo>();

            for (int i = 0; i < catalog.CandidateDbs.Count; i++)
            {
                var db = catalog.CandidateDbs[i];
                if (db == null || db.m_Root == null || catalog.StandardDbs.Contains(db)) continue;
                if (db.m_Root.childCount == 0) continue;
                // 非アクティブな GameObject（非表示スロット等）は完全除外
                if (!db.gameObject.activeInHierarchy) continue;
                if (IsUnderAnyRoot(db.transform, hairRoots)) continue;

                var owner = ResolveOwnerInfo(chaControl, db);
                if (owner == null) continue;

                List<DynamicBone> list;
                if (!buckets.TryGetValue(owner.Root, out list))
                {
                    list = new List<DynamicBone>();
                    buckets[owner.Root] = list;
                    ownerOrder.Add(owner.Root);
                    ownerInfos[owner.Root] = owner;
                }
                list.Add(db);
            }

            int minRadial = Mathf.Max(2, config.ModMinRadialChains);
            var usedKeys = new HashSet<string>(StringComparer.Ordinal);

            for (int o = 0; o < ownerOrder.Count; o++)
            {
                var ownerRoot = ownerOrder[o];
                var owner = ownerInfos[ownerRoot];
                var dbs = buckets[ownerRoot];

                var singleChainDbs = new List<DynamicBone>();
                for (int i = 0; i < dbs.Count; i++)
                {
                    var db = dbs[i];
                    var validChildren = CollectValidChildChains(db, config);
                    if (validChildren.Count >= 2)
                    {
                        // 4a: 単一ルート多チェーン
                        var slot = CreateIndependentSlot(owner, new List<DynamicBone> { db }, validChildren, db.m_Root, db.m_Root,
                            chaControl, waistBone, headBone, attachMap, config, managedDbs, minRadial, usedKeys);
                        if (slot != null) catalog.IndependentSlots.Add(slot);
                    }
                    else if (!IsExcludedByKeyword(db.m_Root.name, config.ExcludedBoneKeywords))
                    {
                        // 4a でキーワード除外された DB は 4b へ漏らさない。
                        singleChainDbs.Add(db);
                    }
                }

                // 4b: 複数 DB の親グループ
                var groups = new Dictionary<Transform, List<DynamicBone>>();
                var groupOrder = new List<Transform>();
                for (int i = 0; i < singleChainDbs.Count; i++)
                {
                    var db = singleChainDbs[i];
                    // 検出時に DB 単位の m_Exclusions を適用（自分の m_Root を除外指定している DB は候補から外す）
                    if (IsExcludedByDb(db, db.m_Root)) continue;
                    if (IsExcludedByKeyword(db.m_Root.name, config.ExcludedBoneKeywords)) continue;
                    Transform parent = ResolveModBucketParent(db.m_Root, ownerRoot);
                    Transform keyParent = parent != null ? parent : ownerRoot.transform;
                    List<DynamicBone> list;
                    if (!groups.TryGetValue(keyParent, out list))
                    {
                        list = new List<DynamicBone>();
                        groups[keyParent] = list;
                        groupOrder.Add(keyParent);
                    }
                    list.Add(db);
                }

                for (int g = 0; g < groupOrder.Count; g++)
                {
                    var groupParent = groupOrder[g];
                    var members = groups[groupParent];
                    // 1 本鎖も手動登録できるようカタログへ含める。
                    // 1 本鎖は既定 OFF（DefaultExclude = true / reason = "SingleChain"）とし、
                    // ユーザーがグループへ明示登録したときのみ動作させる。
                    var roots = new List<Transform>(members.Count);
                    for (int i = 0; i < members.Count; i++) roots.Add(members[i].m_Root);
                    var slot = CreateIndependentSlot(owner, members, roots, groupParent, groupParent,
                        chaControl, waistBone, headBone, attachMap, config, managedDbs, minRadial, usedKeys);
                    if (slot != null)
                    {
                        if (members.Count == 1)
                        {
                            slot.DefaultExclude = true;
                            slot.DiagnosticReason = "SingleChain";
                        }
                        catalog.IndependentSlots.Add(slot);
                    }
                }
            }

            return catalog;
        }

        private static List<Transform> CollectValidChildChains(DynamicBone db, SPCRSkirtConfig config)
        {
            var result = new List<Transform>();
            if (db == null || db.m_Root == null) return result;
            if (IsExcludedByDb(db, db.m_Root)) return result;
            if (IsExcludedByKeyword(db.m_Root.name, config.ExcludedBoneKeywords)) return result;
            for (int c = 0; c < db.m_Root.childCount; c++)
            {
                var ch = db.m_Root.GetChild(c);
                if (ch == null || ch.childCount == 0) continue;
                if (IsExcludedByDb(db, ch)) continue;
                if (IsExcludedByKeyword(ch.name, config.ExcludedBoneKeywords)) continue;
                result.Add(ch);
            }
            return result;
        }

        /// <summary>DynamicBone の m_Exclusions に含まれる Transform（自 DB の木の内側のみ有効）か。</summary>
        private static bool IsExcludedByDb(DynamicBone db, Transform bone)
        {
            if (db == null || bone == null || db.m_Exclusions == null) return false;
            for (int i = 0; i < db.m_Exclusions.Count; i++)
            {
                if (db.m_Exclusions[i] == bone) return true;
            }
            return false;
        }

        private static SkirtSlotInfo CreateIndependentSlot(
            OwnerInfo owner,
            List<DynamicBone> dbs,
            List<Transform> chainRoots,
            Transform keyTarget,
            Transform attachProbe,
            ChaControl chaControl,
            Transform waistBone,
            Transform headBone,
            Dictionary<Transform, SkirtAttachRegion> attachMap,
            SPCRSkirtConfig config,
            HashSet<DynamicBone> managedDbs,
            int minRadial,
            HashSet<string> usedKeys)
        {
            if (chainRoots == null || chainRoots.Count == 0) return null;

            string relPath = BuildRelativePath(owner.Root.transform, keyTarget);
            string kindTag = owner.Kind == SkirtSlotKind.IndependentCloth ? "Cloth" : "Acc";
            string baseKey = "Mod:" + kindTag + ":" + owner.Index + ":" + relPath;
            string key = baseKey;
            int dup = 2;
            while (!usedKeys.Add(key))
            {
                key = baseKey + "#" + dup;
                dup++;
            }

            var slot = new SkirtSlotInfo
            {
                SlotKey = key,
                SlotRoot = owner.Root,
                Kind = owner.Kind,
                OwnerSlotIndex = owner.Index,
                ItemName = owner.Kind == SkirtSlotKind.IndependentCloth
                    ? SkirtSlotScanner.ResolveClothItemName(chaControl, owner.Index)
                    : SkirtSlotScanner.ResolveAccessoryItemName(chaControl, owner.Index)
            };
            slot.ChainCount = chainRoots.Count;
            slot.ChainRoots.AddRange(chainRoots);
            slot.SourceDynamicBones.AddRange(dbs);

            string tail = keyTarget != null ? keyTarget.name : "root";
            slot.DisplayName = owner.Label + " / " + tail + " (" + chainRoots.Count + "ch)";

            // アタッチ領域（最も近い登録済み祖先）
            slot.AttachRegion = ResolveAttachRegion(attachProbe != null ? attachProbe : keyTarget, attachMap);

            // 元から有効な DB が 1 つでもあるか（自管理休止は「元から有効」として扱う）
            bool anyEnabled = false;
            for (int i = 0; i < dbs.Count; i++)
            {
                var db = dbs[i];
                if (db == null) continue;
                if (db.enabled || (managedDbs != null && managedDbs.Contains(db))) { anyEnabled = true; break; }
            }
            slot.DbEnabled = anyEnabled;

            // トポロジ・広がり（純 2D ロジックへ投影を渡す）
            var temp = new List<Transform>(chainRoots);
            bool autoLoop;
            string summary;
            bool hasSpread;
            SkirtChainTopology topo;
            AnalyzeChains(temp, waistBone != null ? waistBone : chaControl.transform, out autoLoop, out summary, out hasSpread, out topo);
            slot.Topology = topo;
            slot.HasSpread = hasSpread;

            // 3D 腰近傍（系統 B-2 でのみ判定結果を使用するが、診断用に常に算出）
            bool nearWaist = true;
            string nearReason = string.Empty;
            if (waistBone != null)
            {
                Vector3 c = Vector3.zero;
                int cnt = 0;
                for (int i = 0; i < chainRoots.Count; i++)
                {
                    if (chainRoots[i] == null) continue;
                    c += chainRoots[i].position;
                    cnt++;
                }
                if (cnt > 0)
                {
                    c /= cnt;
                    var wp = ToV3(waistBone.position);
                    bool hasHead = headBone != null;
                    var hp = hasHead ? ToV3(headBone.position) : new SkirtV3();
                    float L = SkirtSlotClassifier.ComputeTrunkLength(hasHead, hp, wp);
                    var wr = waistBone.rotation;
                    nearWaist = SkirtSlotClassifier.IsNearWaist3DNormalized(
                        ToV3(c), wp, new SkirtQuat(wr.x, wr.y, wr.z, wr.w), L, hasHead, hp, out nearReason);
                }
            }

            var decision = SkirtSlotClassifier.ResolveDefaultMode(
                owner.Kind, config.EnableModHeuristic, anyEnabled, slot.AttachRegion,
                chainRoots.Count, minRadial, nearWaist, nearReason);
            bool exclude = decision.Exclude;
            string reason = decision.Reason;
            if (!exclude && !hasSpread)
            {
                exclude = true;
                reason = "NoRadialSpread";
            }
            slot.DefaultExclude = exclude;
            slot.DiagnosticReason = reason;
            return slot;
        }

        private static SkirtV3 ToV3(Vector3 v)
        {
            return new SkirtV3(v.x, v.y, v.z);
        }

        private static SkirtAttachRegion ResolveAttachRegion(Transform probe, Dictionary<Transform, SkirtAttachRegion> map)
        {
            var cur = probe;
            int guard = 0;
            while (cur != null && guard++ < 256)
            {
                SkirtAttachRegion r;
                if (map.TryGetValue(cur, out r)) return r;
                cur = cur.parent;
            }
            return SkirtAttachRegion.Unknown;
        }

        private static readonly HashSet<string> ValidAccessoryParentKeys =
            new HashSet<string>(Enum.GetNames(typeof(ChaAccessoryDefine.AccessoryParentKey)), StringComparer.Ordinal);

        private static bool TryCheckPartsOfHead(string keyName)
        {
            if (string.IsNullOrEmpty(keyName) || !ValidAccessoryParentKeys.Contains(keyName)) return false;
            try
            {
                return ChaAccessoryDefine.CheckPartsOfHead(keyName);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// ChaReference.RefObjKey の実 Transform を領域へ分類したキャラ単位マップ。
        /// 文字列プレフィックスではなく実 Transform 集合を使うため ClothesToAccessories 等のリネームにも耐性がある。
        /// </summary>
        public static Dictionary<Transform, SkirtAttachRegion> BuildAttachNodeMap(ChaControl chaControl)
        {
            var map = new Dictionary<Transform, SkirtAttachRegion>();
            if (chaControl == null) return map;

            var names = Enum.GetNames(typeof(ChaReference.RefObjKey));
            var values = Enum.GetValues(typeof(ChaReference.RefObjKey));
            for (int i = 0; i < names.Length; i++)
            {
                string n = names[i];
                SkirtAttachRegion region = SkirtSlotClassifier.ClassifyAttachKey(n);
                if (n == "HeadParent" || n == "HairParent") region = SkirtAttachRegion.Head;
                if (region == SkirtAttachRegion.Unknown && TryCheckPartsOfHead(n)) region = SkirtAttachRegion.Head;
                if (region == SkirtAttachRegion.Unknown) continue;

                GameObject go = null;
                try
                {
                    go = chaControl.GetReferenceInfo((ChaReference.RefObjKey)values.GetValue(i));
                }
                catch (Exception)
                {
                    go = null;
                }
                if (go == null) continue;
                RegisterAttach(map, go.transform, region);
            }

            RegisterAttach(map, chaControl.objHead != null ? chaControl.objHead.transform : null, SkirtAttachRegion.Head);
            RegisterAttach(map, chaControl.objHeadBone != null ? chaControl.objHeadBone.transform : null, SkirtAttachRegion.Head);
            if (chaControl.objBodyBone != null)
            {
                string[] bones =
                {
                    "cf_j_head", "cm_j_head",
                    "cf_j_neck", "cm_j_neck", "cf_j_spine02", "cm_j_spine02", "cf_j_spine03", "cm_j_spine03",
                    "cf_j_waist01", "cm_j_waist01", "cf_j_waist02", "cm_j_waist02", "cf_j_hips", "cm_j_hips"
                };
                for (int i = 0; i < bones.Length; i++)
                {
                    var t = FindChildRecursive(chaControl.objBodyBone.transform, bones[i]);
                    if (t != null) RegisterAttach(map, t, SkirtSlotClassifier.ClassifyAttachKey(bones[i]));
                }
            }
            return map;
        }

        private static void RegisterAttach(Dictionary<Transform, SkirtAttachRegion> map, Transform t, SkirtAttachRegion region)
        {
            if (t == null || region == SkirtAttachRegion.Unknown) return;
            SkirtAttachRegion existing;
            if (map.TryGetValue(t, out existing)) map[t] = SkirtSlotClassifier.Merge(existing, region);
            else map[t] = region;
        }

        private static bool IsUnderClothSlot(ChaControl chaControl, Transform tr, int slot)
        {
            if (chaControl.objClothes == null || chaControl.objClothes.Length <= slot) return false;
            var c = chaControl.objClothes[slot];
            return c != null && tr.IsChildOf(c.transform);
        }

        private static OwnerInfo ResolveOwnerInfo(ChaControl chaControl, DynamicBone db)
        {
            var tr = db.transform;
            if (chaControl.objClothes != null)
            {
                for (int i = 0; i < chaControl.objClothes.Length; i++)
                {
                    var c = chaControl.objClothes[i];
                    if (c != null && tr.IsChildOf(c.transform))
                    {
                        string kindName = Enum.IsDefined(typeof(ChaFileDefine.ClothesKind), i)
                            ? ((ChaFileDefine.ClothesKind)i).ToString()
                            : ("Cloth" + i);
                        return new OwnerInfo { Root = c, Kind = SkirtSlotKind.IndependentCloth, Index = i, Label = kindName };
                    }
                }
            }

            // objAccessory は MoreAccessories 導入時に 20 枠超へ拡張されるため .Length で走査する。
            if (chaControl.objAccessory != null)
            {
                for (int i = 0; i < chaControl.objAccessory.Length; i++)
                {
                    var a = chaControl.objAccessory[i];
                    if (a != null && tr.IsChildOf(a.transform))
                        return new OwnerInfo { Root = a, Kind = SkirtSlotKind.IndependentAccessory, Index = i, Label = "Acc #" + i.ToString("00") };
                }
            }

            // 逆引きフォールバック（DBDE 方式）: ChaAccessoryComponent → objAccessory / ca_slotNN 命名
            var comps = db.m_Root != null
                ? db.m_Root.GetComponentsInParent<ChaAccessoryComponent>(true)
                : db.GetComponentsInParent<ChaAccessoryComponent>(true);
            if (comps != null && comps.Length > 0 && comps[0] != null)
            {
                var accRoot = comps[0].gameObject;
                int idx = chaControl.objAccessory != null ? Array.IndexOf(chaControl.objAccessory, accRoot) : -1;
                if (idx < 0) idx = ParseAccessorySlotIndex(accRoot.name);
                if (idx >= 0)
                    return new OwnerInfo { Root = accRoot, Kind = SkirtSlotKind.IndependentAccessory, Index = idx, Label = "Acc #" + idx.ToString("00") };
            }
            return null;
        }

        private static int ParseAccessorySlotIndex(string name)
        {
            const string prefix = "ca_slot";
            if (string.IsNullOrEmpty(name) || !name.StartsWith(prefix, StringComparison.Ordinal)) return -1;
            int i = prefix.Length;
            int value = 0;
            int digits = 0;
            while (i < name.Length && name[i] >= '0' && name[i] <= '9' && digits < 6)
            {
                value = value * 10 + (name[i] - '0');
                i++;
                digits++;
            }
            return digits > 0 ? value : -1;
        }

        /// <summary>root から target までの '/' 区切り相対パス（root 自身は "root"）。net35 互換の自前ヘルパー。</summary>
        public static string BuildRelativePath(Transform root, Transform target)
        {
            if (root == null || target == null || root == target) return "root";
            var parts = new List<string>(8);
            var cur = target;
            int guard = 0;
            while (cur != null && cur != root && guard++ < 256)
            {
                parts.Add(cur.name);
                cur = cur.parent;
            }
            if (cur != root) return target.name; // root の外側
            parts.Reverse();
            var sb = new StringBuilder(64);
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) sb.Append('/');
                sb.Append(parts[i]);
            }
            return sb.ToString();
        }

        /// <summary>
        /// referenceFrame ローカル空間で 2D 投影を作り、純 2D の <see cref="SkirtChainSorter"/> でトポロジ判別とソートを行う。
        /// </summary>
        private static void AnalyzeChains(
            List<Transform> chains,
            Transform referenceFrame,
            out bool autoLoop,
            out string summary,
            out bool hasSpread,
            out SkirtChainTopology topology)
        {
            autoLoop = false;
            summary = string.Empty;
            hasSpread = false;
            topology = SkirtChainTopology.Unknown;
            if (chains == null || chains.Count == 0 || referenceFrame == null) return;

            int n = chains.Count;
            var localPoints = new Vector3[n];
            Vector3 centroid = Vector3.zero;
            for (int i = 0; i < n; i++)
            {
                localPoints[i] = referenceFrame.InverseTransformPoint(chains[i].position);
                centroid += localPoints[i];
            }
            centroid /= n;

            float maxDistSq = 0f;
            for (int i = 0; i < n; i++)
            {
                float dSq = (localPoints[i] - centroid).sqrMagnitude;
                if (dSq > maxDistSq) maxDistSq = dSq;
            }

            // 全チェーン根が 1 点に重なる場合は最初の子の位置へフォールバック。
            if (maxDistSq < 2.5e-5f)
            {
                Vector3 childCentroid = Vector3.zero;
                int childValid = 0;
                var childPoints = new Vector3[n];
                for (int i = 0; i < n; i++)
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
                    centroid = childCentroid / n;
                }
            }

            Vector3 basisU, basisV;
            ComputeRadialProjectionBasis(chains, referenceFrame, out basisU, out basisV);

            var u = new float[n];
            var v = new float[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 d = localPoints[i] - centroid;
                u[i] = Vector3.Dot(d, basisU);
                v[i] = Vector3.Dot(d, basisV);
            }

            var res = SkirtChainSorter.Sort(u, v);
            hasSpread = res.HasSpread;
            topology = res.Topology;
            autoLoop = res.AutoLoop;

            var ordered = new List<Transform>(n);
            for (int i = 0; i < n; i++) ordered.Add(chains[res.Order[i]]);
            chains.Clear();
            chains.AddRange(ordered);

            var sb = new StringBuilder(128);
            sb.Append("count=").Append(n)
              .Append(" topo=").Append(res.Topology)
              .Append(" ratio=").Append(res.FlatnessRatio.ToString("F2"))
              .Append(" maxGap=").Append(res.MaxGapDegrees.ToString("F1"))
              .Append("deg autoLoop=").Append(autoLoop).Append(" [");
            for (int i = 0; i < n; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(chains[i] != null ? chains[i].name : "<null>");
                sb.Append('(').Append(res.Keys[i].ToString("F1")).Append(')');
            }
            sb.Append(']');
            summary = sb.ToString();
        }

        /// <summary>系統 B のスロットから実行対象グループ（クローン無し）を構築する。</summary>
        private static DetectedSkirtGroup BuildIndependentGroup(
            SkirtSlotInfo slot,
            SPCRSkirtConfig config,
            Transform fallbackRootBone)
        {
            var group = new DetectedSkirtGroup
            {
                GroupId = "ModSkirt_" + slot.SlotKey,
                SlotKey = slot.SlotKey,
                ClothObject = slot.SlotRoot,
                IsStandardSkirt = false,
                Kind = slot.Kind,
                AttachRegion = slot.AttachRegion,
                ExplicitMaxDepth = config.GetSlotMaxDepth(slot.SlotKey),
                PhysicsGroupId = config.ResolveSlotGroupId(slot.SlotKey, slot.DefaultGroupId)
            };
            group.SlotKeys.Add(slot.SlotKey);
            if (slot.SlotRoot != null) group.ClothObjects.Add(slot.SlotRoot);

            var seenCols = new HashSet<DynamicBoneCollider>();
            for (int i = 0; i < slot.SourceDynamicBones.Count; i++)
            {
                var db = slot.SourceDynamicBones[i];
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

            group.RootChainTransforms.AddRange(slot.ChainRoots);
            if (group.RootChainTransforms.Count < 2)
            {
                // 1 本鎖は手動登録解禁のため RootBone を必ず解決する（N4）。
                if (group.RootChainTransforms.Count == 1)
                {
                    var chainRoot = group.RootChainTransforms[0];
                    var parent = chainRoot != null ? chainRoot.parent : null;
                    group.RootBone = parent ?? fallbackRootBone;
                    group.AutoIsLoop = false;
                }
                return group;
            }

            group.RootBone = ResolveGroupRootBone(group.RootChainTransforms, fallbackRootBone);
            SortChainsRadially(group.RootChainTransforms, group.RootBone, out bool autoLoop, out string sortSummary);
            group.AutoIsLoop = autoLoop;
            group.RadialSortSummary = sortSummary;
            return group;
        }
    }
}
