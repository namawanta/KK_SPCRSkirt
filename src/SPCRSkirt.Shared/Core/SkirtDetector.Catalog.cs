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
        /// <summary>駆動許可済み（Include ON）の系統 A スロット。</summary>
        public readonly List<SkirtSlotInfo> SharedBodySlots = new List<SkirtSlotInfo>();

        /// <summary>駆動許可済み（Include ON）の系統 B スロット。</summary>
        public readonly List<SkirtSlotInfo> IndependentSlots = new List<SkirtSlotInfo>();

        /// <summary>
        /// 観測専用（Include OFF・非表示 OFF・不明所有者等）の系統 A 保護スロット（B1 / B2）。
        /// UI や描画対象には出さず、SkirtGroupLogic の分離判定と保護集合生成のみに使用する。
        /// </summary>
        internal readonly List<SkirtSlotInfo> ObservedProtectedSharedSlots = new List<SkirtSlotInfo>();

        /// <summary>駆動許可済み（Include ON かつ有効所有者）の候補 DB。</summary>
        internal readonly List<DynamicBone> CandidateDbs = new List<DynamicBone>();
        /// <summary><see cref="CandidateDbs"/> のうち、根またはその子孫が標準スカートボーン名を持つ DB。</summary>
        internal readonly HashSet<DynamicBone> StandardDbs = new HashSet<DynamicBone>();

        /// <summary>保護集合・フィルタ参照用の全非髪 DB と最近接境界所有者マップ（B1 / B2 / R03）。</summary>
        internal readonly List<DynamicBone> AllObservedDbs = new List<DynamicBone>();
        /// <summary><see cref="AllObservedDbs"/> のうち、根またはその子孫が標準スカートボーン名を持つ DB。</summary>
        internal readonly List<DynamicBone> AllStandardDbs = new List<DynamicBone>();
        /// <summary>DB ごとの、最近接スロット境界から決めた所有者。</summary>
        internal readonly Dictionary<DynamicBone, SkirtSlotOwner> DbOwners = new Dictionary<DynamicBone, SkirtSlotOwner>();
        /// <summary>駆動を許可していない独立系 DB が動かすボーン。保護対象として扱う。</summary>
        internal readonly HashSet<Transform> ObservedProtectedIndependentBones = new HashSet<Transform>();
        /// <summary>最近接の所有スロットを引くための境界マップ。</summary>
        internal SkirtSlotBoundaryMap<Transform> BoundaryMap;
        /// <summary>トップス・ボトムス・アクセサリの Include 設定。</summary>
        internal SkirtIncludeFlags IncludeFlags = SkirtIncludeFlags.AllIncluded;

        /// <summary>系統 A → 系統 B の順の駆動許可済み統合ビュー（UI 表示用）。</summary>
        public List<SkirtSlotInfo> GetAllSlots()
        {
            var all = new List<SkirtSlotInfo>(SharedBodySlots.Count + IndependentSlots.Count);
            all.AddRange(SharedBodySlots);
            all.AddRange(IndependentSlots);
            return all;
        }
    }

    /// <summary>スカート検出のうち、全候補スロットのカタログ構築と、系統 B（独立ボーン群）のグループ化を受け持つ部分。</summary>
    public static partial class SkirtDetector
    {
        /// <summary>系統 B の候補を所有する衣装またはアクセサリの情報。</summary>
        private sealed class OwnerInfo
        {
            /// <summary>所有スロットのルート GameObject。</summary>
            public GameObject Root;
            /// <summary>独立スロットの種別（衣装またはアクセサリ）。</summary>
            public SkirtSlotKind Kind;
            /// <summary>境界判定で使う所有者。</summary>
            public SkirtSlotOwner Owner;
            /// <summary>衣装またはアクセサリのスロット番号。</summary>
            public int Index;
            /// <summary>UI 表示用の所有者名。</summary>
            public string Label;
        }

        /// <summary>階層 sibling index 列による決定論的全順序キーを構築する（B4）。</summary>
        internal static SkirtHierarchyOrderKey BuildTransformOrderKey(Transform tr)
        {
            if (tr == null) return new SkirtHierarchyOrderKey(null, 0, string.Empty);
            var rev = new List<int>(8);
            var cur = tr;
            int guard = 0;
            while (cur != null && guard++ < 256)
            {
                rev.Add(cur.GetSiblingIndex());
                cur = cur.parent;
            }
            rev.Reverse();
            return new SkirtHierarchyOrderKey(rev.ToArray(), 0, tr.name ?? string.Empty);
        }

        /// <summary>GameObject の階層順序キーを構築する（B4）。</summary>
        internal static SkirtHierarchyOrderKey BuildGameObjectOrderKey(GameObject go)
        {
            return go != null ? BuildTransformOrderKey(go.transform) : new SkirtHierarchyOrderKey(null, 0, string.Empty);
        }

        /// <summary>Component（DB / SMR / Collider）の階層＋同一 GO 内部品順による決定論的全順序キーを構築する（B4）。</summary>
        internal static SkirtHierarchyOrderKey BuildComponentOrderKey<T>(T comp) where T : Component
        {
            if (comp == null) return new SkirtHierarchyOrderKey(null, 0, string.Empty);
            var tr = comp.transform;
            var baseKey = BuildTransformOrderKey(tr);
            int compOrder = 0;
            var all = comp.gameObject != null ? comp.gameObject.GetComponents<T>() : null;
            if (all != null)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (ReferenceEquals(all[i], comp))
                    {
                        compOrder = i;
                        break;
                    }
                }
            }
            return new SkirtHierarchyOrderKey(baseKey.SiblingPath, compOrder, tr != null ? (tr.name ?? string.Empty) : string.Empty);
        }

        /// <summary>B1: ChaControl の objClothes / objAccessory / ChaAccessoryComponent から最近接スロット境界マップを構築する。</summary>
        internal static SkirtSlotBoundaryMap<Transform> BuildSlotBoundaryMap(ChaControl chaControl)
        {
            var map = new SkirtSlotBoundaryMap<Transform>();
            if (chaControl == null) return map;

            if (chaControl.objClothes != null)
            {
                for (int i = 0; i < chaControl.objClothes.Length; i++)
                {
                    var go = chaControl.objClothes[i];
                    if (go != null)
                        map.Register(go.transform, new SkirtSlotOwner(SkirtSlotOwnerKind.Cloth, i));
                }
            }

            if (chaControl.objAccessory != null)
            {
                for (int i = 0; i < chaControl.objAccessory.Length; i++)
                {
                    var go = chaControl.objAccessory[i];
                    if (go != null)
                        map.Register(go.transform, new SkirtSlotOwner(SkirtSlotOwnerKind.Accessory, i));
                }
            }

            // MoreAccessories 等の逆引き境界: objAccessory に未登録の ChaAccessoryComponent も境界登録する。
            // 既に有効な親 Accessory 境界（ca_slotXX 等）配下の子 GameObject に付いたコンポーネントは
            // Ambiguous で上書きせず親境界へ委譲する。
            var accComps = chaControl.GetComponentsInChildren<ChaAccessoryComponent>(true);
            if (accComps != null)
            {
                for (int i = 0; i < accComps.Length; i++)
                {
                    var ac = accComps[i];
                    if (ac == null) continue;
                    var go = ac.gameObject;
                    int idx = chaControl.objAccessory != null ? Array.IndexOf(chaControl.objAccessory, go) : -1;
                    if (idx < 0) idx = ParseAccessorySlotIndex(go.name);
                    map.RegisterAccessoryComponentBoundary(go.transform, idx, t => t != null ? t.parent : null);
                }
            }

            return map;
        }

        /// <summary>DynamicBone の根から、m_Exclusions のサブツリーを除いた全ボーンを収集する。</summary>
        private static void CollectDbDrivenTransforms(DynamicBone db, HashSet<Transform> output)
        {
            if (db == null || db.m_Root == null || output == null) return;
            HashSet<Transform> exclusions = null;
            if (db.m_Exclusions != null && db.m_Exclusions.Count > 0)
            {
                exclusions = new HashSet<Transform>();
                for (int i = 0; i < db.m_Exclusions.Count; i++)
                {
                    if (db.m_Exclusions[i] != null) exclusions.Add(db.m_Exclusions[i]);
                }
            }
            CollectSubtreeSkippingExclusions(db.m_Root, exclusions, output, 0);
        }

        /// <summary>除外ボーンと収集済みボーンで打ち切りながら、サブツリーを再帰的に収集する。</summary>
        private static void CollectSubtreeSkippingExclusions(
            Transform node,
            HashSet<Transform> exclusions,
            HashSet<Transform> output,
            int depth)
        {
            if (node == null || depth > 256) return;
            if (exclusions != null && exclusions.Contains(node)) return;
            if (!output.Add(node)) return;
            for (int i = 0; i < node.childCount; i++)
            {
                CollectSubtreeSkippingExclusions(node.GetChild(i), exclusions, output, depth + 1);
            }
        }

        /// <summary>
        /// 1 パス統合スキャン。<paramref name="managedDbs"/> は SPCR 自身が休止させている DynamicBone 集合
        /// （「元から無効」と誤認しないために使用。null 可）。
        /// </summary>
        public static SkirtSlotCatalog BuildCatalog(ChaControl chaControl, SPCRSkirtConfig config, HashSet<DynamicBone> managedDbs)
        {
            var catalog = new SkirtSlotCatalog();
            if (chaControl == null || config == null) return catalog;

            var includeFlags = new SkirtIncludeFlags(
                config.IncludeTopClothes,
                config.IncludeBotClothes,
                config.IncludeAccessorySkirts);
            catalog.IncludeFlags = includeFlags;

            Transform waistBone = ResolveWaistRootBone(chaControl);
            Transform headBone = ResolveHeadBone(chaControl);
            var hairRoots = CollectHairTransforms(chaControl);
            var boundaryMap = BuildSlotBoundaryMap(chaControl);
            catalog.BoundaryMap = boundaryMap;

            // ---- 候補 DynamicBone 収集（B1: 最近接スロット境界で所有者を厳密一意化） ----
            var allDbs = chaControl.GetComponentsInChildren<DynamicBone>(true);
            var observedDbs = new List<DynamicBone>();
            if (allDbs != null)
            {
                var seenDbs = new HashSet<DynamicBone>();
                for (int i = 0; i < allDbs.Length; i++)
                {
                    var db = allDbs[i];
                    if (db == null || !seenDbs.Add(db)) continue;
                    if (IsUnderAnyRoot(db.transform, hairRoots)) continue;
                    observedDbs.Add(db);
                }
            }
            SkirtDetectionMergeLogic.SortByOrderKey(observedDbs, BuildComponentOrderKey);

            for (int i = 0; i < observedDbs.Count; i++)
            {
                var db = observedDbs[i];
                var owner = boundaryMap.ResolveNearestOwner(db.transform, t => t != null ? t.parent : null);
                catalog.AllObservedDbs.Add(db);
                catalog.DbOwners[db] = owner;

                bool isStandard = db.m_Root != null && HasSkirtBoneName(db.m_Root);
                if (isStandard) catalog.AllStandardDbs.Add(db);

                if (includeFlags.IsOwnerIncluded(owner))
                {
                    catalog.CandidateDbs.Add(db);
                    if (isStandard) catalog.StandardDbs.Add(db);
                }
                else if (!isStandard && db.m_Root != null)
                {
                    CollectDbDrivenTransforms(db, catalog.ObservedProtectedIndependentBones);
                }
            }

            // ---- 系統 A（駆動許可済みと保護観測専用を完全分離・B1 / B2） ----
            SkirtSlotScanner.ScanSkirtSlots(
                chaControl,
                config,
                boundaryMap,
                catalog.SharedBodySlots,
                catalog.ObservedProtectedSharedSlots);
            catalog.SharedBodySlots.Sort((a, b) => string.CompareOrdinal(a.SlotKey, b.SlotKey));

            // ---- 系統 B（駆動許可済み候補 DB のみ・最近接所有者で構築） ----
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

                SkirtSlotOwner slotOwner;
                if (!catalog.DbOwners.TryGetValue(db, out slotOwner) || !includeFlags.IsOwnerIncluded(slotOwner))
                    continue;

                var owner = ResolveOwnerInfoFromBoundary(chaControl, db, slotOwner);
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
                SkirtDetectionMergeLogic.SortByOrderKey(dbs, BuildComponentOrderKey);

                var singleChainDbs = new List<DynamicBone>();
                for (int i = 0; i < dbs.Count; i++)
                {
                    var db = dbs[i];
                    var validChildren = CollectValidChildChains(db, config);
                    if (validChildren.Count >= 2)
                    {
                        // 4a: 単一ルート多チェーン
                        var slot = CreateIndependentSlot(owner, new List<DynamicBone> { db }, validChildren, db.m_Root, db.m_Root,
                            chaControl, waistBone, headBone, attachMap, boundaryMap, config, managedDbs, minRadial, usedKeys);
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
                    SkirtDetectionMergeLogic.SortByOrderKey(members, BuildComponentOrderKey);
                    // 1 本鎖も手動登録できるようカタログへ含める。
                    // 1 本鎖は既定 OFF（DefaultExclude = true / reason = "SingleChain"）とし、
                    // ユーザーがグループへ明示登録したときのみ動作させる。
                    var roots = new List<Transform>(members.Count);
                    for (int i = 0; i < members.Count; i++) roots.Add(members[i].m_Root);
                    var slot = CreateIndependentSlot(owner, members, roots, groupParent, groupParent,
                        chaControl, waistBone, headBone, attachMap, boundaryMap, config, managedDbs, minRadial, usedKeys);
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

            catalog.IndependentSlots.Sort((a, b) => string.CompareOrdinal(a.SlotKey, b.SlotKey));
            return catalog;
        }

        /// <summary>
        /// DynamicBone の根の直下から、チェーンの根になれる子を収集する。
        /// 子を持たないボーン、m_Exclusions の対象、除外キーワードに一致する名前は対象外。根自体が除外対象なら空を返す。
        /// </summary>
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

        /// <summary>系統 B のスロット情報を作る。安定したキー、許可 SMR、取り付け先、トポロジ、腰との距離を求め、既定で除外するかを決める。</summary>
        /// <param name="owner">所有する衣装またはアクセサリ。</param>
        /// <param name="dbs">スロットを構成する DynamicBone。</param>
        /// <param name="chainRoots">チェーンの根。階層順に並べ替えられる。</param>
        /// <param name="keyTarget">スロットキーと表示名の基準にするボーン。</param>
        /// <param name="attachProbe">取り付け先の判定を始めるボーン。null の場合は <paramref name="keyTarget"/> を使う。</param>
        /// <param name="chaControl">対象キャラ。</param>
        /// <param name="waistBone">腰ボーン。null の場合は腰との距離判定を省く。</param>
        /// <param name="headBone">頭ボーン。null でもよい。</param>
        /// <param name="attachMap">取り付け先ボーンと部位の対応。</param>
        /// <param name="boundaryMap">最近接スロット境界マップ。</param>
        /// <param name="config">キャラ共通の設定。</param>
        /// <param name="managedDbs">SPCR 自身が休止させている DynamicBone。元から有効だったものとして扱う。</param>
        /// <param name="minRadial">自動採用に必要なチェーン数。</param>
        /// <param name="usedKeys">使用済みのスロットキー。重複する場合は番号を付ける。</param>
        /// <returns>作成したスロット。チェーンの根がない場合は null。</returns>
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
            SkirtSlotBoundaryMap<Transform> boundaryMap,
            SPCRSkirtConfig config,
            HashSet<DynamicBone> managedDbs,
            int minRadial,
            HashSet<string> usedKeys)
        {
            if (chainRoots == null || chainRoots.Count == 0) return null;

            SkirtDetectionMergeLogic.SortByOrderKey(chainRoots, BuildTransformOrderKey);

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
                Owner = owner.Owner,
                Kind = owner.Kind,
                OwnerSlotIndex = owner.Index,
                ItemName = owner.Kind == SkirtSlotKind.IndependentCloth
                    ? SkirtSlotScanner.ResolveClothItemName(chaControl, owner.Index)
                    : SkirtSlotScanner.ResolveAccessoryItemName(chaControl, owner.Index)
            };
            slot.ChainCount = chainRoots.Count;
            slot.ChainRoots.AddRange(chainRoots);
            slot.SourceDynamicBones.AddRange(dbs);

            // B1: 系統 B スロットの許可 SMR は最近接スロット境界が owner.Owner と一致するものに限定する。
            if (owner.Root != null)
            {
                var smrs = owner.Root.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                if (smrs != null)
                {
                    for (int i = 0; i < smrs.Length; i++)
                    {
                        var smr = smrs[i];
                        if (smr == null || !smr.enabled) continue;
                        if (boundaryMap != null && owner.Owner.IsValid)
                        {
                            var smrOwner = boundaryMap.ResolveNearestOwner(smr.transform, t => t != null ? t.parent : null);
                            if (smrOwner != owner.Owner) continue;
                        }
                        if (!slot.PermittedRenderers.Contains(smr)) slot.PermittedRenderers.Add(smr);
                    }
                    SkirtDetectionMergeLogic.SortByOrderKey(slot.PermittedRenderers, BuildComponentOrderKey);
                }
            }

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

        /// <summary>ボーンから親方向へたどり、最初に見つかった登録済みボーンの部位を返す。見つからない場合は Unknown。</summary>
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

        /// <summary>アクセサリの取り付けキーが頭の部位かをゲーム側の判定で調べる。未知のキーや例外では false。</summary>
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
        /// 部位が決まる <see cref="ChaReference.RefObjKey"/> だけを、定義順に並べた分類テーブル。
        /// 実行中のゲームの列挙型から型の初期化時に 1 回だけ作るため、KK と KKS の項目や値の差は自動で反映される。
        /// 頭の判定に <see cref="ValidAccessoryParentKeys"/> を使うので、必ずその宣言より後に置く。
        /// </summary>
        private static readonly SkirtAttachKeyEntry<ChaReference.RefObjKey>[] AttachKeyTable = CreateAttachKeyTable();

        /// <summary>
        /// <see cref="AttachKeyTable"/> を作る。MoreAccessoryParents などが列挙値の配列を object の配列へ差し替えるため、
        /// 配列のままキャストせず、要素ごとに変換する。失敗しても型の初期化は止めず、警告を出して空の表を返す。
        /// </summary>
        private static SkirtAttachKeyEntry<ChaReference.RefObjKey>[] CreateAttachKeyTable()
        {
            try
            {
                return SkirtSlotClassifier.BuildAttachKeyTable<ChaReference.RefObjKey>(
                    Enum.GetNames(typeof(ChaReference.RefObjKey)),
                    Enum.GetValues(typeof(ChaReference.RefObjKey)),
                    TryCheckPartsOfHead);
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning("[Detect] Attach key table unavailable; using body bones only: " + ex);
                return new SkirtAttachKeyEntry<ChaReference.RefObjKey>[0];
            }
        }

        /// <summary>体のボーン階層から名前で探し、部位を登録する骨の名前。</summary>
        private static readonly string[] AttachBodyBoneNames =
        {
            "cf_j_head", "cm_j_head",
            "cf_j_neck", "cm_j_neck", "cf_j_spine02", "cm_j_spine02", "cf_j_spine03", "cm_j_spine03",
            "cf_j_waist01", "cm_j_waist01", "cf_j_waist02", "cm_j_waist02", "cf_j_hips", "cm_j_hips"
        };

        /// <summary>
        /// ChaReference.RefObjKey の実 Transform を領域へ分類したキャラ単位マップ。
        /// 文字列プレフィックスではなく実 Transform 集合を使うため ClothesToAccessories 等のリネームにも耐性がある。
        /// </summary>
        public static Dictionary<Transform, SkirtAttachRegion> BuildAttachNodeMap(ChaControl chaControl)
        {
            var map = new Dictionary<Transform, SkirtAttachRegion>();
            if (chaControl == null) return map;

            for (int i = 0; i < AttachKeyTable.Length; i++)
            {
                GameObject go = null;
                try
                {
                    go = chaControl.GetReferenceInfo(AttachKeyTable[i].Key);
                }
                catch (Exception)
                {
                    go = null;
                }
                if (go == null) continue;
                RegisterAttach(map, go.transform, AttachKeyTable[i].Region);
            }

            RegisterAttach(map, chaControl.objHead != null ? chaControl.objHead.transform : null, SkirtAttachRegion.Head);
            RegisterAttach(map, chaControl.objHeadBone != null ? chaControl.objHeadBone.transform : null, SkirtAttachRegion.Head);
            if (chaControl.objBodyBone != null)
            {
                for (int i = 0; i < AttachBodyBoneNames.Length; i++)
                {
                    string boneName = AttachBodyBoneNames[i];
                    var t = FindChildRecursive(chaControl.objBodyBone.transform, boneName);
                    if (t != null) RegisterAttach(map, t, SkirtSlotClassifier.ClassifyAttachKey(boneName));
                }
            }
            return map;
        }

        /// <summary>ボーンの部位を登録する。登録済みの場合は、既存の部位と統合する。</summary>
        private static void RegisterAttach(Dictionary<Transform, SkirtAttachRegion> map, Transform t, SkirtAttachRegion region)
        {
            if (t == null || region == SkirtAttachRegion.Unknown) return;
            SkirtAttachRegion existing;
            if (map.TryGetValue(t, out existing)) map[t] = SkirtSlotClassifier.Merge(existing, region);
            else map[t] = region;
        }

        /// <summary>
        /// 境界判定で決まった所有者から、ルート GameObject と表示名を解決する。
        /// アクセサリが標準配列にない場合は、親方向で最も近い ChaAccessoryComponent から補う。解決できない場合は null。
        /// </summary>
        private static OwnerInfo ResolveOwnerInfoFromBoundary(ChaControl chaControl, DynamicBone db, SkirtSlotOwner owner)
        {
            if (chaControl == null || db == null || !owner.IsValid) return null;

            if (owner.Kind == SkirtSlotOwnerKind.Cloth)
            {
                if (chaControl.objClothes == null || owner.Index < 0 || owner.Index >= chaControl.objClothes.Length)
                    return null;
                var c = chaControl.objClothes[owner.Index];
                if (c == null) return null;
                string kindName = Enum.IsDefined(typeof(ChaFileDefine.ClothesKind), owner.Index)
                    ? ((ChaFileDefine.ClothesKind)owner.Index).ToString()
                    : ("Cloth" + owner.Index);
                return new OwnerInfo
                {
                    Root = c,
                    Kind = SkirtSlotKind.IndependentCloth,
                    Owner = owner,
                    Index = owner.Index,
                    Label = kindName
                };
            }

            if (owner.Kind == SkirtSlotOwnerKind.Accessory)
            {
                GameObject accRoot = null;
                if (chaControl.objAccessory != null && owner.Index >= 0 && owner.Index < chaControl.objAccessory.Length)
                {
                    accRoot = chaControl.objAccessory[owner.Index];
                }
                if (accRoot == null)
                {
                    var comps = db.GetComponentsInParent<ChaAccessoryComponent>(true);
                    if (comps != null && comps.Length > 0 && comps[0] != null)
                        accRoot = comps[0].gameObject;
                }
                if (accRoot == null) return null;
                return new OwnerInfo
                {
                    Root = accRoot,
                    Kind = SkirtSlotKind.IndependentAccessory,
                    Owner = owner,
                    Index = owner.Index,
                    Label = "Acc #" + owner.Index.ToString("00")
                };
            }

            return null;
        }

        /// <summary>GameObject 名 "ca_slotNN" からアクセサリのスロット番号を読み取る。形式が違う場合は -1。</summary>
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
            Transform fallbackRootBone,
            HashSet<Transform> protectedBones,
            HashSet<DynamicBone> protectedDbs)
        {
            if (slot == null || slot.ExcludedByInclude) return null;

            // B2: 独立スロットの根が保護原骨と衝突する場合は安全に分離できないためスキップ。
            if (protectedBones != null && protectedBones.Count > 0)
            {
                for (int i = 0; i < slot.ChainRoots.Count; i++)
                {
                    var r = slot.ChainRoots[i];
                    if (r != null && protectedBones.Contains(r))
                    {
                        SpcrSkirtPlugin.Log?.LogInfo($"[Detect] Skipped independent slot '{slot.SlotKey}' because root '{r.name}' is protected.");
                        return null;
                    }
                }
            }

            var group = new DetectedSkirtGroup
            {
                GroupId = "ModSkirt_" + slot.SlotKey,
                SlotKey = slot.SlotKey,
                ClothObject = slot.SlotRoot,
                IsStandardSkirt = false,
                Kind = slot.Kind,
                AttachRegion = slot.AttachRegion,
                ExplicitMaxDepth = config.GetSlotMaxDepth(slot.SlotKey),
                PhysicsGroupId = config.ResolveSlotGroupId(slot.SlotKey, slot.DefaultGroupId),
                HasExplicitOwnedDynamicBones = true,
                HasPermittedRenderers = true
            };
            group.SlotKeys.Add(slot.SlotKey);
            if (slot.SlotRoot != null) group.ClothObjects.Add(slot.SlotRoot);
            group.PermittedRenderers.AddRange(slot.PermittedRenderers);

            var seenDbs = new HashSet<DynamicBone>();
            var seenCols = new HashSet<DynamicBoneCollider>();
            for (int i = 0; i < slot.SourceDynamicBones.Count; i++)
            {
                var db = slot.SourceDynamicBones[i];
                if (db == null || !seenDbs.Add(db)) continue;
                group.SourceDynamicBones.Add(db);
                if (protectedDbs == null || !protectedDbs.Contains(db))
                {
                    group.OwnedDynamicBones.Add(db);
                }
                if (db.m_Colliders != null)
                {
                    for (int c = 0; c < db.m_Colliders.Count; c++)
                    {
                        var col = db.m_Colliders[c];
                        if (col != null && seenCols.Add(col)) group.Colliders.Add(col);
                    }
                }
            }
            SkirtDetectionMergeLogic.SortByOrderKey(group.SourceDynamicBones, BuildComponentOrderKey);
            SkirtDetectionMergeLogic.SortByOrderKey(group.OwnedDynamicBones, BuildComponentOrderKey);
            SkirtDetectionMergeLogic.SortByOrderKey(group.Colliders, BuildComponentOrderKey);

            group.RootChainTransforms.AddRange(slot.ChainRoots);
            SkirtDetectionMergeLogic.SortByOrderKey(group.RootChainTransforms, BuildTransformOrderKey);

            if (group.RootChainTransforms.Count < 2)
            {
                // 1 本鎖は手動登録解禁のため RootBone を必ず解決する（N4）。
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
    }
}
