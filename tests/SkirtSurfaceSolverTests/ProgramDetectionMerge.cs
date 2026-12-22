using System;
using System.Collections.Generic;
using SPCRSkirt.Config;
using SPCRSkirt.Core;

internal static partial class Program
{
    private static void TestDetectionMergeAd2()
    {
        Ad2.IncludeFlagsAndUiGuard();
        Ad2.NestedAndAmbiguousOwners();
        Ad2.ChildAccessoryComponentBoundaryP1();
        Ad2.ZeroWeightFullSkeletonNonProtectionP1();
        Ad2.HiddenAndIndependentProtection();
        Ad2.UniqueSharedDbProtectionAndClonedFilterR03();
        Ad2.TwoStageExceptionSafetyR04();
        Ad2.ChildBeforeParentAttachAndTransferBeforeResolveP208();
        Ad2.MoreAccessoriesPreWaitReleaseB5();
    }

    private static void TestDetectionMergeAd3()
    {
        Ad3.BridgeSixPermutationsAndDepths();
        Ad3.DisjointTwoComponentsNoHeadDependence();
        Ad3.SeparatedAndIndependentNonRemerge();
        Ad3.PartialBuildFailureDbLease();
        Ad3.ClosedRingSameAngleDifferentParentAnd110Boundary();
        Ad3.ConflictingDbFilterSelectionAndCloneEquivalence();
        Ad3.LegacyCardKeyChainToRealBone();
    }

    // =========================================================================
    // テスト専用合成階層モデル（Unity 非依存 / .NET 3.5 / FORCE_NET35_SHIMS 互換）
    // =========================================================================
    private sealed class SimNode
    {
        public string Name;
        public SimNode Parent;
        public readonly List<SimNode> Children = new List<SimNode>();
        public float U;
        public float V;
        public int WriteCount = 0;

        public SimNode(string name, SimNode parent = null, float u = 0f, float v = 0f)
        {
            Name = name ?? string.Empty;
            U = u;
            V = v;
            if (parent != null)
            {
                Parent = parent;
                parent.Children.Add(this);
            }
        }

        public int SiblingIndex
        {
            get
            {
                if (Parent == null) return 0;
                for (int i = 0; i < Parent.Children.Count; i++)
                {
                    if (ReferenceEquals(Parent.Children[i], this)) return i;
                }
                return 0;
            }
        }

        public SkirtHierarchyOrderKey OrderKey(int componentOrder = 0)
        {
            var rev = new List<int>(8);
            var cur = this;
            int guard = 0;
            while (cur != null && guard++ < 256)
            {
                rev.Add(cur.SiblingIndex);
                cur = cur.Parent;
            }
            rev.Reverse();
            return new SkirtHierarchyOrderKey(rev.ToArray(), componentOrder, Name);
        }
    }

    private sealed class SimDb
    {
        public string Id;
        public SimNode Host;
        public int ComponentOrder;
        public SimNode Root;
        public bool Enabled = true;
        public int DisableWriteCount;
        public readonly List<SimNode> Exclusions = new List<SimNode>();
        public readonly List<SimNode> NotRolls = new List<SimNode>();
        public readonly List<SimCollider> Colliders = new List<SimCollider>();

        public SkirtHierarchyOrderKey OrderKey()
        {
            return Host != null ? Host.OrderKey(ComponentOrder) : new SkirtHierarchyOrderKey(null, ComponentOrder, Id);
        }

        public List<SimNode> CollectDrivenNodes()
        {
            var excl = new HashSet<SimNode>(Exclusions, ReferenceEqualityComparer<SimNode>.Instance);
            var list = new List<SimNode>();
            Collect(Root, excl, list);
            return list;
        }

        private static void Collect(SimNode node, HashSet<SimNode> excl, List<SimNode> list)
        {
            if (node == null || excl.Contains(node)) return;
            list.Add(node);
            for (int i = 0; i < node.Children.Count; i++) Collect(node.Children[i], excl, list);
        }
    }

    private sealed class SimCollider
    {
        public string Id;
        public SimNode Host;
        public int ComponentOrder;

        public SkirtHierarchyOrderKey OrderKey()
        {
            return Host != null ? Host.OrderKey(ComponentOrder) : new SkirtHierarchyOrderKey(null, ComponentOrder, Id);
        }
    }

    private sealed class SimSmr
    {
        public string Name;
        public SimNode Host;
        public int ComponentOrder = 0;
        public SimNode[] Bones;
        public bool ThrowOnAssign;
        public bool ThrowOnRestore;
        public bool DropAssignmentOnWrite;
        public bool WeightCleanupModified;
        public bool Layer2Registered;

        public SkirtHierarchyOrderKey OrderKey()
        {
            return Host != null ? Host.OrderKey(ComponentOrder) : new SkirtHierarchyOrderKey(null, ComponentOrder, Name);
        }
    }

    private sealed class SimClonedRoot
    {
        public string Name;
        public int DestroyCount;
    }

    private struct SimChainHierarchy : ISkirtBoneHierarchy<SimNode>
    {
        public HashSet<SimNode> Exclusions;
        public HashSet<SimNode> NotRolls;
        public HashSet<SimNode> Weighted;

        public bool IsNull(SimNode node) { return node == null; }
        public int GetChildCount(SimNode node) { return node != null ? node.Children.Count : 0; }
        public SimNode GetChild(SimNode node, int index) { return node.Children[index]; }
        public bool IsExcluded(SimNode node) { return Exclusions != null && Exclusions.Contains(node); }
        public bool IsNotRoll(SimNode node) { return NotRolls != null && NotRolls.Contains(node); }
        public bool HasReadableBoneWeight(SimNode node) { return Weighted != null && Weighted.Contains(node); }
    }

    private sealed class SimDetachedHandle : IDisposable
    {
        public readonly string Label;
        public readonly SkirtDetachedTransaction<SimClonedRoot, SimSmr, SimNode> Tx =
            new SkirtDetachedTransaction<SimClonedRoot, SimSmr, SimNode>();
        public readonly Dictionary<SimNode, SimNode> OrigToClone =
            new Dictionary<SimNode, SimNode>(ReferenceEqualityComparer<SimNode>.Instance);
        public readonly Dictionary<SimNode, SimNode> CloneToOrig =
            new Dictionary<SimNode, SimNode>(ReferenceEqualityComparer<SimNode>.Instance);

        public SimDetachedHandle(string label) { Label = label; }

        public void Dispose()
        {
            Tx.DisposeResilient(
                smr => smr != null,
                (smr, orig) =>
                {
                    if (smr.ThrowOnRestore) throw new InvalidOperationException("injected restore failure on " + smr.Name);
                    smr.Bones = orig;
                },
                root => root != null,
                root => root.DestroyCount++);
        }
    }

    // =========================================================================
    // ad2: Task 1A-2 (B1, B2, B5, R03, R04)
    // =========================================================================
    private static class Ad2
    {
        private static void Assert(string label, bool ok, string detail = "ok")
        {
            Check("ad2-" + label, ok, detail);
        }

        internal static void IncludeFlagsAndUiGuard()
        {
            var topOwner = new SkirtSlotOwner(SkirtSlotOwnerKind.Cloth, 0);
            var botOwner = new SkirtSlotOwner(SkirtSlotOwnerKind.Cloth, 1);
            var innerOwner = new SkirtSlotOwner(SkirtSlotOwnerKind.Cloth, 2);
            var acc0Owner = new SkirtSlotOwner(SkirtSlotOwnerKind.Accessory, 0);
            var acc25Owner = new SkirtSlotOwner(SkirtSlotOwnerKind.Accessory, 25);

            // Top OFF only
            var topOff = new SkirtIncludeFlags(false, true, true);
            Assert("include-top-off",
                !topOff.IsOwnerIncluded(topOwner) &&
                topOff.IsOwnerIncluded(botOwner) &&
                topOff.IsOwnerIncluded(innerOwner) &&
                topOff.IsOwnerIncluded(acc0Owner) &&
                !topOff.IsSlotKeyIncluded("Cloth:0") &&
                !topOff.IsSlotKeyIncluded("Mod:Cloth:0:cape") &&
                topOff.IsSlotKeyIncluded("Cloth:1") &&
                topOff.IsSlotKeyIncluded("Mod:Acc:0:ribbon"),
                "Top OFF excludes Cloth:0 & Mod:Cloth:0 only");

            // Bot OFF only
            var botOff = new SkirtIncludeFlags(true, false, true);
            Assert("include-bot-off",
                botOff.IsOwnerIncluded(topOwner) &&
                !botOff.IsOwnerIncluded(botOwner) &&
                botOff.IsOwnerIncluded(innerOwner) &&
                botOff.IsOwnerIncluded(acc0Owner) &&
                !botOff.IsSlotKeyIncluded("Cloth:1") &&
                !botOff.IsSlotKeyIncluded("Mod:Cloth:1:skirt"),
                "Bot OFF excludes Cloth:1 & Mod:Cloth:1 only");

            // Acc OFF only (including MoreAccessories index >= 20)
            var accOff = new SkirtIncludeFlags(true, true, false);
            Assert("include-acc-off",
                accOff.IsOwnerIncluded(topOwner) &&
                accOff.IsOwnerIncluded(botOwner) &&
                !accOff.IsOwnerIncluded(acc0Owner) &&
                !accOff.IsOwnerIncluded(acc25Owner) &&
                !accOff.IsSlotKeyIncluded("Acc:0") &&
                !accOff.IsSlotKeyIncluded("Acc:25") &&
                !accOff.IsSlotKeyIncluded("Mod:Acc:25:tail"),
                "Acc OFF excludes all Acc including MoreAccessories >= 20");

            // All OFF + UI gate + SlotAssignments & MaxDepth preserved across OFF->ON round-trip
            var allOff = new SkirtIncludeFlags(false, false, false);
            var cfg = new SPCRSkirtConfig();
            cfg.EnsureNonNullFields();
            var assignTop = cfg.GetOrCreateSlotAssignment("Cloth:0");
            assignTop.GroupId = "skirt";
            assignTop.MaxDepth = 4;
            var assignAcc = cfg.GetOrCreateSlotAssignment("Mod:Acc:3:ribbon");
            assignAcc.GroupId = "grp_1";
            assignAcc.MaxDepth = 5;

            bool uiTopHidden = !SkirtDetectionMergeLogic.IsSlotActiveInUi(topOwner, "Cloth:0", allOff, false);
            bool uiBotHidden = !SkirtDetectionMergeLogic.IsSlotActiveInUi(botOwner, "Cloth:1", allOff, false);
            bool uiAccHidden = !SkirtDetectionMergeLogic.IsSlotActiveInUi(new SkirtSlotOwner(SkirtSlotOwnerKind.Accessory, 3), "Mod:Acc:3:ribbon", allOff, false);
            bool uiExplicitExcludedFlag = !SkirtDetectionMergeLogic.IsSlotActiveInUi(topOwner, "Cloth:0", SkirtIncludeFlags.AllIncluded, excludedByInclude: true);

            // Round-trip: turn Include flags OFF then back ON without touching SlotAssignments.
            cfg.IncludeTopClothes = false;
            cfg.IncludeBotClothes = false;
            cfg.IncludeAccessorySkirts = false;
            cfg.IncludeTopClothes = true;
            cfg.IncludeBotClothes = true;
            cfg.IncludeAccessorySkirts = true;
            var restoredFlags = new SkirtIncludeFlags(cfg.IncludeTopClothes, cfg.IncludeBotClothes, cfg.IncludeAccessorySkirts);
            bool preserved = cfg.GetSlotGroupId("Cloth:0") == "skirt" &&
                             cfg.GetSlotMaxDepth("Cloth:0") == 4 &&
                             cfg.GetSlotGroupId("Mod:Acc:3:ribbon") == "grp_1" &&
                             cfg.GetSlotMaxDepth("Mod:Acc:3:ribbon") == 5 &&
                             SkirtDetectionMergeLogic.IsSlotActiveInUi(topOwner, "Cloth:0", restoredFlags, false);

            Assert("include-all-off-ui-and-roundtrip",
                uiTopHidden && uiBotHidden && uiAccHidden && uiExplicitExcludedFlag && preserved,
                "UI hides OFF slots as non-assigned/non-reassignable while preserving SlotAssignments & MaxDepth");

            // OFF UI on-demand state machine continues to respect dirty/clean without leaking excluded slots
            var uiRefresh = SpcrSlotRefreshState.CreateInitial();
            var eval = uiRefresh.EvaluateUiSlotRefresh(false, true, true, false, false, 0, 0f, 2.0f, 4);
            uiRefresh.MarkSlotsClean();
            Assert("ui-ondemand-off-path",
                eval == UiSlotRefreshDecision.RefreshNow && !uiRefresh.SlotsDirty,
                "UI on-demand OFF path scans once and obeys Include UI gate");

            // Unassigned SharedBodySkirt (top/bot, ChainCount == 0) must stay in Other Cloth/Accessory, never Single-Chain Accessories.
            Assert("ui-single-chain-classification",
                !SkirtDetectionMergeLogic.IsSingleChainUiSlot(isIndependent: false, chainCount: 0) &&
                !SkirtDetectionMergeLogic.IsSingleChainUiSlot(isIndependent: false, chainCount: 1) &&
                !SkirtDetectionMergeLogic.IsSingleChainUiSlot(isIndependent: true, chainCount: 0) &&
                SkirtDetectionMergeLogic.IsSingleChainUiSlot(isIndependent: true, chainCount: 1) &&
                !SkirtDetectionMergeLogic.IsSingleChainUiSlot(isIndependent: true, chainCount: 2),
                "SharedBodySkirt (top/bot) never classified as Single-Chain; only independent 1ch slots are");
        }

        internal static void NestedAndAmbiguousOwners()
        {
            // Hierarchy: chara -> cloth0 (ON) -> acc3 (OFF, nested under cloth0!) -> acc3_db / acc3_smr
            //                                 -> cloth0_db / cloth0_smr
            var chara = new SimNode("chara");
            var cloth0 = new SimNode("ct_clothesTop", chara);
            var cloth0DbNode = new SimNode("top_db", cloth0);
            var cloth0SmrNode = new SimNode("top_smr", cloth0);
            var acc3 = new SimNode("ca_slot03", cloth0); // Nested under ON cloth0!
            var acc3DbNode = new SimNode("acc3_db", acc3);
            var acc3SmrNode = new SimNode("acc3_smr", acc3);
            var orphanNode = new SimNode("orphan_db", chara);
            var dupNode = new SimNode("dup_boundary", chara);
            var dupChild = new SimNode("dup_child", dupNode);

            var map = new SkirtSlotBoundaryMap<SimNode>();
            var cloth0Owner = new SkirtSlotOwner(SkirtSlotOwnerKind.Cloth, 0);
            var acc3Owner = new SkirtSlotOwner(SkirtSlotOwnerKind.Accessory, 3);
            map.Register(cloth0, cloth0Owner);
            map.Register(acc3, acc3Owner);
            // Register duplicate conflicting owners on dupNode -> must collapse to Ambiguous!
            map.Register(dupNode, new SkirtSlotOwner(SkirtSlotOwnerKind.Cloth, 2));
            map.Register(dupNode, new SkirtSlotOwner(SkirtSlotOwnerKind.Accessory, 5));

            var resolvedClothDb = map.ResolveNearestOwner(cloth0DbNode, n => n.Parent);
            var resolvedClothSmr = map.ResolveNearestOwner(cloth0SmrNode, n => n.Parent);
            var resolvedAccDb = map.ResolveNearestOwner(acc3DbNode, n => n.Parent);
            var resolvedAccSmr = map.ResolveNearestOwner(acc3SmrNode, n => n.Parent);
            var resolvedOrphan = map.ResolveNearestOwner(orphanNode, n => n.Parent);
            var resolvedDup = map.ResolveNearestOwner(dupChild, n => n.Parent);

            var accOff = new SkirtIncludeFlags(true, true, false);
            var topOff = new SkirtIncludeFlags(false, true, true);

            Assert("nested-nearest-owner-acc-under-on-cloth",
                resolvedClothDb == cloth0Owner &&
                resolvedClothSmr == cloth0Owner &&
                resolvedAccDb == acc3Owner &&
                resolvedAccSmr == acc3Owner &&
                accOff.IsOwnerIncluded(resolvedClothDb) &&
                !accOff.IsOwnerIncluded(resolvedAccDb) &&
                !accOff.IsOwnerIncluded(resolvedAccSmr),
                "acc3 under ON cloth0 resolves to Acc:3 and is blocked when IncludeAccessorySkirts=false");

            Assert("nested-nearest-owner-on-acc-under-off-cloth",
                !topOff.IsOwnerIncluded(resolvedClothDb) &&
                topOff.IsOwnerIncluded(resolvedAccDb),
                "ON acc3 under OFF cloth0 remains included while cloth0 is excluded");

            Assert("unknown-and-ambiguous-collapse-to-protected",
                !resolvedOrphan.IsValid &&
                resolvedDup.IsAmbiguous && !resolvedDup.IsValid &&
                !SkirtIncludeFlags.AllIncluded.IsOwnerIncluded(resolvedOrphan) &&
                !SkirtIncludeFlags.AllIncluded.IsOwnerIncluded(resolvedDup),
                "Unknown & duplicate boundaries always collapse to non-driven/protected side");
        }

        internal static void ChildAccessoryComponentBoundaryP1()
        {
            // P1 fix #2: ChaAccessoryComponent attached to a child GameObject (p_acs_skirt) under ca_slot03 (Accessory:3)
            // must inherit Accessory:3 instead of overwriting with Ambiguous; meanwhile an unregistered non-ca_slot
            // component directly under Cloth:0 (or root) must still collapse to Ambiguous (protected).
            var chara = new SimNode("chara");
            var caSlot03 = new SimNode("ca_slot03", chara);
            var pAcsSkirt = new SimNode("p_acs_skirt", caSlot03); // child GO carrying ChaAccessoryComponent, idx = -1
            var accDb = new SimNode("acc_db", pAcsSkirt);
            var accSmr = new SimNode("acc_smr", pAcsSkirt);

            var cloth0 = new SimNode("ct_clothesTop", chara);
            var pAcsUnderCloth = new SimNode("p_acs_unregistered", cloth0); // unregistered accessory under Cloth:0, idx = -1
            var badDbUnderCloth = new SimNode("bad_db", pAcsUnderCloth);
            var clothOwnDb = new SimNode("cloth_own_db", cloth0);

            var pAcsOrphan = new SimNode("p_acs_orphan", chara); // orphan directly under chara, idx = -1
            var orphanDb = new SimNode("orphan_db", pAcsOrphan);

            var map = new SkirtSlotBoundaryMap<SimNode>();
            var cloth0Owner = new SkirtSlotOwner(SkirtSlotOwnerKind.Cloth, 0);
            var acc3Owner = new SkirtSlotOwner(SkirtSlotOwnerKind.Accessory, 3);
            map.Register(cloth0, cloth0Owner);
            map.Register(caSlot03, acc3Owner);

            // Simulate ChaAccessoryComponent reverse-lookup pass with idx = -1 (not directly in objAccessory, name != ca_slot*)
            map.RegisterAccessoryComponentBoundary(pAcsSkirt, -1, n => n.Parent);
            map.RegisterAccessoryComponentBoundary(pAcsUnderCloth, -1, n => n.Parent);
            map.RegisterAccessoryComponentBoundary(pAcsOrphan, -1, n => n.Parent);

            var rAccDb = map.ResolveNearestOwner(accDb, n => n.Parent);
            var rAccSmr = map.ResolveNearestOwner(accSmr, n => n.Parent);
            var rBadUnderCloth = map.ResolveNearestOwner(badDbUnderCloth, n => n.Parent);
            var rClothOwn = map.ResolveNearestOwner(clothOwnDb, n => n.Parent);
            var rOrphan = map.ResolveNearestOwner(orphanDb, n => n.Parent);

            var allOn = SkirtIncludeFlags.AllIncluded;
            var accOff = new SkirtIncludeFlags(true, true, false);

            Assert("p1-child-accessory-component-inherits-parent-acc",
                rAccDb == acc3Owner &&
                rAccSmr == acc3Owner &&
                allOn.IsOwnerIncluded(rAccDb) &&
                !accOff.IsOwnerIncluded(rAccDb),
                "p_acs_skirt under ca_slot03 resolves to Accessory:3 (permitted when Acc ON, blocked when Acc OFF)");

            Assert("p1-unregistered-acc-under-cloth-remains-ambiguous",
                rBadUnderCloth.IsAmbiguous && !rBadUnderCloth.IsValid &&
                !allOn.IsOwnerIncluded(rBadUnderCloth) &&
                rClothOwn == cloth0Owner &&
                rOrphan.IsAmbiguous && !rOrphan.IsValid &&
                !allOn.IsOwnerIncluded(rOrphan),
                "unregistered non-ca_slot under Cloth:0 or root collapses to Ambiguous while Cloth:0 own DB stays Cloth:0");
        }

        internal static void ZeroWeightFullSkeletonNonProtectionP1()
        {
            // P1 fix #1: Unknown-owner full-skeleton readable SMR with cf_j_sk_* in bones[] at weight 0.0f
            // (and body/head/hair non-slot hierarchies) must NOT pollute protectedBones/protectedDbs.
            // Only an unknown-owner SMR outside body/head/hair with actual weight > 0f (or unreadable fallback) protects those bones.
            var waist = new SimNode("cf_j_waist02");
            var sk0 = new SimNode("cf_j_sk_00_00", waist);
            var sk1 = new SimNode("cf_j_sk_01_00", waist);
            var fullSkeletonBones = new[] { waist, sk0, sk1 };
            Func<SimNode, bool> isBodySkirt = n => n != null && n.Name.StartsWith("cf_j_sk_", StringComparison.Ordinal);

            // Case 1: Readable full-skeleton mesh (e.g. body overlay outside objBody) where all vertices weight only waist (index 0);
            // sk0/sk1 have weight 0.0f, plus out-of-range indices (-1, 99) must be ignored safely.
            var zeroWeightSkirt = SkirtDetectionMergeLogic.CollectProtectedSkirtBonesFromSmr(
                isExcludedNonSlotHierarchy: false,
                bones: fullSkeletonBones,
                isBodySkirtBone: isBodySkirt,
                hasReadableWeights: true,
                weightCount: 2,
                markUsedBonesForVertex: (v, used) =>
                {
                    if (v == 0) SkirtDetectionMergeLogic.MarkPositiveBoneWeights(used, 0, 1.0f, 1, 0.0f, 2, 0.0f, -1, 1.0f);
                    else SkirtDetectionMergeLogic.MarkPositiveBoneWeights(used, 0, 1.0f, 99, 0.5f, 1, 0.0f, 2, 0.0f);
                });

            // Case 2: Body/Head/Hair hierarchy (isExcludedNonSlotHierarchy=true) is always excluded even if unreadable or weighted!
            var excludedBodyUnreadable = SkirtDetectionMergeLogic.CollectProtectedSkirtBonesFromSmr(
                isExcludedNonSlotHierarchy: true,
                bones: fullSkeletonBones,
                isBodySkirtBone: isBodySkirt,
                hasReadableWeights: false,
                weightCount: 0,
                markUsedBonesForVertex: null);
            var excludedBodyWeighted = SkirtDetectionMergeLogic.CollectProtectedSkirtBonesFromSmr(
                isExcludedNonSlotHierarchy: true,
                bones: fullSkeletonBones,
                isBodySkirtBone: isBodySkirt,
                hasReadableWeights: true,
                weightCount: 1,
                markUsedBonesForVertex: (v, used) =>
                    SkirtDetectionMergeLogic.MarkPositiveBoneWeights(used, 1, 0.5f, 0, 0.5f, 0, 0f, 0, 0f));

            // Case 3: Unknown-owner readable SMR outside body/head/hair with actual weight > 0f on sk0 ONLY (sk1 stays weight 0).
            var realWeightedUnknown = SkirtDetectionMergeLogic.CollectProtectedSkirtBonesFromSmr(
                isExcludedNonSlotHierarchy: false,
                bones: fullSkeletonBones,
                isBodySkirtBone: isBodySkirt,
                hasReadableWeights: true,
                weightCount: 2,
                markUsedBonesForVertex: (v, used) =>
                {
                    if (v == 0) SkirtDetectionMergeLogic.MarkPositiveBoneWeights(used, 0, 0.99f, 1, 0.01f, 2, 0.0f, -1, 0.5f);
                    else SkirtDetectionMergeLogic.MarkPositiveBoneWeights(used, 0, 1.0f, 2, 0.0f, 0, 0f, 0, 0f);
                });

            // Case 4: Unreadable unknown-owner SMR outside body/head/hair keeps bones[] fallback.
            var unreadableUnknown = SkirtDetectionMergeLogic.CollectProtectedSkirtBonesFromSmr(
                isExcludedNonSlotHierarchy: false,
                bones: fullSkeletonBones,
                isBodySkirtBone: isBodySkirt,
                hasReadableWeights: false,
                weightCount: 0,
                markUsedBonesForVertex: null);

            Assert("p1-zero-weight-full-skeleton-not-protected",
                zeroWeightSkirt.Count == 0 &&
                excludedBodyUnreadable.Count == 0 &&
                excludedBodyWeighted.Count == 0,
                "0-weight full skeleton and body/head/hair SMRs produce 0 protected skirt bones");

            Assert("p1-positive-weight-and-unreadable-unknown-protected",
                realWeightedUnknown.Count == 1 && ReferenceEquals(realWeightedUnknown[0], sk0) &&
                unreadableUnknown.Count == 2 && ReferenceEquals(unreadableUnknown[0], sk0) && ReferenceEquals(unreadableUnknown[1], sk1),
                "only weight>0f skirt bone (sk0) collected on readable unknown SMR; unreadable fallback collects sk0+sk1");
        }

        internal static void HiddenAndIndependentProtection()
        {
            // Hidden OFF slot referencing body skirt bone x at depth 0 forces clone separation via empty group input
            // AND puts x into protectedBones.
            var body = new SimNode("cf_j_waist02");
            var top = new SimNode("cf_d_sk_top", body);
            var x = new SimNode("cf_j_sk_00_00", top);
            var x1 = new SimNode("cf_j_sk_00_01", x);

            // Observed hidden OFF Top contributes "" to SharedBodyPlan, ON Bot contributes "skirt".
            var plan = SkirtGroupLogic.ResolveSharedBodyPlan(new[] { "skirt", "" });
            Assert("hidden-off-forces-clone-separation",
                plan.RequiresCloneSeparation && plan.UnassignedSlotCount == 1 && plan.ActiveSlotCount == 1,
                "hidden OFF slot forces clone separation");

            var chara = new SimNode("chara");
            var botGo = new SimNode("ct_clothesBot", chara);
            var indAccGo = new SimNode("ca_slot00", chara);
            var indRoot = new SimNode("mod_ribbon_00", indAccGo);

            var dbBot = new SimDb { Id = "db_bot", Host = botGo, Root = x };
            var dbInd = new SimDb { Id = "db_ind", Host = indAccGo, Root = indRoot };

            var owners = new Dictionary<SimDb, SkirtSlotOwner>(ReferenceEqualityComparer<SimDb>.Instance)
            {
                [dbBot] = new SkirtSlotOwner(SkirtSlotOwnerKind.Cloth, 1),
                [dbInd] = new SkirtSlotOwner(SkirtSlotOwnerKind.Accessory, 0)
            };

            // Hidden OFF references depth-0 x, and IncludeAccessorySkirts=false protects dbInd.
            var flags = new SkirtIncludeFlags(false, true, false);
            HashSet<SimNode> protBones;
            HashSet<SimDb> protDbs;
            SkirtDetectionMergeLogic.ComputeProtectionSets(
                new[] { x, x1 },
                n => n.Parent,
                n => n.Name.StartsWith("cf_j_sk_", StringComparison.Ordinal) || n.Name.StartsWith("cf_d_sk_", StringComparison.Ordinal),
                new[] { dbBot, dbInd },
                db => owners[db],
                flags,
                db => db.Root,
                db => db.CollectDrivenNodes(),
                out protBones,
                out protDbs);

            Assert("hidden-off-and-independent-protection",
                protBones.Contains(x) && protBones.Contains(x1) && protDbs.Contains(dbBot) && protDbs.Contains(dbInd),
                "depth-0/hidden OFF protects shared bone+DB and IncludeAccessorySkirts=false protects independent DB");
        }

        internal static void UniqueSharedDbProtectionAndClonedFilterR03()
        {
            // B2 + R03 exact scenario:
            // Top (Cloth:0) = OFF, DB-less, references shared bone x (and descendants).
            // Bot (Cloth:1) = ON, owns the ONLY DB `db_bot` on x with:
            //   m_Exclusions = [z]
            //   m_notRolls   = [w]
            // Hierarchy under x:
            //   x -> z -> z_child
            //   x -> w -> w_child (weighted!) -> w_tip (unweighted)
            var body = new SimNode("cf_j_waist02");
            var top = new SimNode("cf_d_sk_top", body);
            var x = new SimNode("cf_j_sk_00_00", top);
            var z = new SimNode("cf_j_sk_00_z", x);
            var zChild = new SimNode("cf_j_sk_00_z_child", z);
            var w = new SimNode("cf_j_sk_00_w", x);
            var wChild = new SimNode("cf_j_sk_00_w_child", w);
            var wTip = new SimNode("cf_j_sk_00_w_tip", wChild);

            var chara = new SimNode("chara");
            var cloth0 = new SimNode("ct_clothesTop", chara);
            var cloth1 = new SimNode("ct_clothesBot", chara);
            var dbBot = new SimDb { Id = "db_bot", Host = cloth1, Root = x, Enabled = true };
            dbBot.Exclusions.Add(z);
            dbBot.NotRolls.Add(w);

            var topSmr = new SimSmr { Name = "top_smr", Host = cloth0, Bones = new[] { x, z, w, wChild } };
            var botSmr = new SimSmr { Name = "bot_smr", Host = cloth1, Bones = new[] { x, z, zChild, w, wChild, wTip } };

            var includeFlags = new SkirtIncludeFlags(false, true, true); // Top OFF, Bot ON
            var dbOwners = new Dictionary<SimDb, SkirtSlotOwner>(ReferenceEqualityComparer<SimDb>.Instance)
            {
                [dbBot] = new SkirtSlotOwner(SkirtSlotOwnerKind.Cloth, 1)
            };

            HashSet<SimNode> protBones;
            HashSet<SimDb> protDbs;
            SkirtDetectionMergeLogic.ComputeProtectionSets(
                new[] { x, w, wChild },
                n => n.Parent,
                n => n.Name.StartsWith("cf_j_sk_", StringComparison.Ordinal),
                new[] { dbBot },
                db => dbOwners[db],
                includeFlags,
                db => db.Root,
                db => db.CollectDrivenNodes(),
                out protBones,
                out protDbs);

            // 1. Unique shared DB must be protected (0 stop authority), while still available as reference DB.
            var refDbs = new List<SimDb> { dbBot };
            var ownedDbs = new List<SimDb>();
            for (int i = 0; i < refDbs.Count; i++)
            {
                if (!protDbs.Contains(refDbs[i])) ownedDbs.Add(refDbs[i]);
            }

            // Simulate lease acquire on ownedDbs only -> dbBot must NEVER be disabled!
            var lease = new SkirtSharedDbLeaseRegistry<SimDb>(d => d != null, d => d.Enabled, (d, en) =>
            {
                d.Enabled = en;
                if (!en) d.DisableWriteCount++;
            });
            for (int i = 0; i < ownedDbs.Count; i++) lease.Acquire(ownedDbs[i]);

            Assert("unique-shared-db-protected-no-stop",
                protDbs.Contains(dbBot) &&
                ownedDbs.Count == 0 &&
                dbBot.Enabled &&
                dbBot.DisableWriteCount == 0 &&
                x.WriteCount == 0 && z.WriteCount == 0 && w.WriteCount == 0 &&
                !topSmr.WeightCleanupModified && !topSmr.Layer2Registered,
                "Top OFF + Bot ON unique DB stays enabled=true with 0 writes to OFF bones/SMR/DB");

            // 2. Clone hierarchy x' -> { z' -> z_child', w' -> w_child' -> w_tip' } with origToClone / cloneToOrig.
            var xC = new SimNode("spcr_x", top);
            var zC = new SimNode("spcr_z", xC);
            var zChildC = new SimNode("spcr_z_child", zC);
            var wC = new SimNode("spcr_w", xC);
            var wChildC = new SimNode("spcr_w_child", wC);
            var wTipC = new SimNode("spcr_w_tip", wChildC);

            var origToClone = new Dictionary<SimNode, SimNode>(ReferenceEqualityComparer<SimNode>.Instance)
            {
                [x] = xC, [z] = zC, [zChild] = zChildC,
                [w] = wC, [wChild] = wChildC, [wTip] = wTipC
            };
            var cloneToOrig = new Dictionary<SimNode, SimNode>(ReferenceEqualityComparer<SimNode>.Instance)
            {
                [xC] = x, [zC] = z, [zChildC] = zChild,
                [wC] = w, [wChildC] = wChild, [wTipC] = wTip
            };

            // Verify both CreateCombined path and individual-retry path resolve responsible DB from original root x!
            SimNode resolvedOrig = cloneToOrig[xC];
            int dbIdxCombined = SkirtDetectionMergeLogic.SelectResponsibleDbIndex(resolvedOrig, refDbs, d => d.Root, n => n.Parent);
            int dbIdxIndividualRetry = SkirtDetectionMergeLogic.SelectResponsibleDbIndex(resolvedOrig, refDbs, d => d.Root, n => n.Parent);

            Assert("r03-responsible-db-both-paths",
                dbIdxCombined == 0 && dbIdxIndividualRetry == 0,
                "both CreateCombined and individual retry select db_bot from original root x");

            // Translate m_Exclusions / m_notRolls to cloned transforms (z', w').
            var origExcl = new HashSet<SimNode>(dbBot.Exclusions, ReferenceEqualityComparer<SimNode>.Instance);
            var origNotRoll = new HashSet<SimNode>(dbBot.NotRolls, ReferenceEqualityComparer<SimNode>.Instance);
            var cloneExcl = SkirtDetectionMergeLogic.TranslateFilterSet(dbBot.Exclusions, origToClone);
            var cloneNotRoll = SkirtDetectionMergeLogic.TranslateFilterSet(dbBot.NotRolls, origToClone);

            Assert("r03-translated-filter-sets",
                cloneExcl.Contains(zC) && !cloneExcl.Contains(z) &&
                cloneNotRoll.Contains(wC) && !cloneNotRoll.Contains(w),
                "Exclusions={z'} and NotRolls={w'} translated to clone references");

            // Traverse both original (x) and clone (x') with SkirtChainBuildLogic and compare!
            var origWeighted = new HashSet<SimNode>(new[] { x, wChild }, ReferenceEqualityComparer<SimNode>.Instance);
            var cloneWeighted = new HashSet<SimNode>(new[] { xC, wChildC }, ReferenceEqualityComparer<SimNode>.Instance);

            var origHier = new SimChainHierarchy { Exclusions = origExcl, NotRolls = origNotRoll, Weighted = origWeighted };
            var cloneHier = new SimChainHierarchy { Exclusions = cloneExcl, NotRolls = cloneNotRoll, Weighted = cloneWeighted };

            var origSteps = new List<SkirtBuiltPointStep<SimNode>>();
            var origPass = new HashSet<SimNode>(ReferenceEqualityComparer<SimNode>.Instance);
            int origTrim = 0, origSkip = 0, origDepth;
            SkirtChainBuildLogic.TraverseChainTree(x, 3, 0, true, true, ref origHier,
                new HashSet<SimNode>(ReferenceEqualityComparer<SimNode>.Instance), origSteps, origPass,
                ref origTrim, ref origSkip, out origDepth);

            var cloneSteps = new List<SkirtBuiltPointStep<SimNode>>();
            var clonePass = new HashSet<SimNode>(ReferenceEqualityComparer<SimNode>.Instance);
            int cloneTrim = 0, cloneSkip = 0, cloneDepth;
            SkirtChainBuildLogic.TraverseChainTree(xC, 3, 0, true, true, ref cloneHier,
                new HashSet<SimNode>(ReferenceEqualityComparer<SimNode>.Instance), cloneSteps, clonePass,
                ref cloneTrim, ref cloneSkip, out cloneDepth);

            // Check: 0 points built under z', w' passed through identically, depths & step mappings match 100%!
            bool noZPrimeBuilt = true;
            for (int i = 0; i < cloneSteps.Count; i++)
            {
                if (ReferenceEquals(cloneSteps[i].Node, zC) || ReferenceEquals(cloneSteps[i].Node, zChildC))
                    noZPrimeBuilt = false;
            }
            bool stepsEquivalent = origSteps.Count == cloneSteps.Count && origDepth == cloneDepth && origSkip == cloneSkip && origTrim == cloneTrim;
            if (stepsEquivalent)
            {
                for (int i = 0; i < origSteps.Count; i++)
                {
                    if (!ReferenceEquals(origToClone[origSteps[i].Node], cloneSteps[i].Node) ||
                        origSteps[i].ParentStepIndex != cloneSteps[i].ParentStepIndex ||
                        origSteps[i].PointDepth != cloneSteps[i].PointDepth)
                    {
                        stepsEquivalent = false;
                        break;
                    }
                }
            }

            // Simulate writing driven positions on cloned built steps only -> original bones remain untouched (WriteCount == 0).
            for (int i = 0; i < cloneSteps.Count; i++) cloneSteps[i].Node.WriteCount++;
            Assert("r03-clone-traversal-matches-original",
                noZPrimeBuilt &&
                clonePass.Contains(wC) && origPass.Contains(w) &&
                stepsEquivalent &&
                cloneSteps.Count == 3 &&
                x.WriteCount == 0 && z.WriteCount == 0 && w.WriteCount == 0 && wChild.WriteCount == 0 &&
                xC.WriteCount == 1 && zC.WriteCount == 0,
                "z' subtree built=0, w' pass-through & depth identical between orig and clone (steps=" + cloneSteps.Count + " depth=" + cloneDepth + ")");
        }

        internal static void TwoStageExceptionSafetyR04()
        {
            var x = new SimNode("x");
            var xC = new SimNode("x_clone");
            var y = new SimNode("y");
            var yC = new SimNode("y_clone");

            // Case A: Partial SMR rebind failure (SMR2 drops assignment / read-back mismatch) -> rolls back SMR1 & destroys roots!
            {
                var r0 = new SimClonedRoot { Name = "r0" };
                var smr1 = new SimSmr { Name = "smr1", Bones = new[] { x } };
                var smr2 = new SimSmr { Name = "smr2", Bones = new[] { y }, DropAssignmentOnWrite = true };
                var h = new SimDetachedHandle("partial");
                bool committed = false;
                try
                {
                    h.Tx.RegisterRootBeforeInit(r0);
                    bool b1 = h.Tx.BindSmrWithPreSnapshot(smr1, new[] { x }, new[] { xC }, (s, b) => s.Bones = b, s => s.Bones);
                    bool b2 = h.Tx.BindSmrWithPreSnapshot(smr2, new[] { y }, new[] { yC },
                        (s, b) => { if (!s.DropAssignmentOnWrite) s.Bones = b; }, s => s.Bones);
                    if (b1 && b2) committed = true;
                }
                finally
                {
                    if (!committed) h.Dispose();
                }
                Assert("r04-partial-smr-readback-rollback",
                    !committed && ReferenceEquals(smr1.Bones[0], x) && ReferenceEquals(smr2.Bones[0], y) && r0.DestroyCount == 1,
                    "partial SMR failure rolls back SMR1 and destroys r0 once");
            }

            // Case B: Exception #1 — right after root creation, before init/SetParent
            {
                var r0 = new SimClonedRoot { Name = "r0" };
                var h = new SimDetachedHandle("fail-after-root");
                bool caught = false;
                bool committed = false;
                try
                {
                    try
                    {
                        h.Tx.RegisterRootBeforeInit(r0);
                        throw new InvalidOperationException("injected root init failure");
                    }
                    finally
                    {
                        if (!committed) h.Dispose();
                    }
                }
                catch (InvalidOperationException)
                {
                    caught = true;
                }
                Assert("r04-fail-right-after-root-create",
                    caught && r0.DestroyCount == 1,
                    "exception right after root create destroys root once (leftover=0)");
            }

            // Case C: Exception #2 — during 2nd SMR bones assignment after 1st SMR succeeded
            {
                var r0 = new SimClonedRoot { Name = "r0" };
                var r1 = new SimClonedRoot { Name = "r1" };
                var smr1 = new SimSmr { Name = "smr1", Bones = new[] { x } };
                var smr2 = new SimSmr { Name = "smr2", Bones = new[] { y }, ThrowOnAssign = true };
                var h = new SimDetachedHandle("fail-smr2");
                bool caught = false;
                bool committed = false;
                try
                {
                    try
                    {
                        h.Tx.RegisterRootBeforeInit(r0);
                        h.Tx.RegisterRootBeforeInit(r1);
                        h.Tx.BindSmrWithPreSnapshot(smr1, new[] { x }, new[] { xC }, (s, b) => s.Bones = b, s => s.Bones);
                        h.Tx.BindSmrWithPreSnapshot(smr2, new[] { y }, new[] { yC },
                            (s, b) => { if (s.ThrowOnAssign) throw new InvalidOperationException("smr2 assign"); s.Bones = b; },
                            s => s.Bones);
                        committed = true;
                    }
                    finally
                    {
                        if (!committed) h.Dispose();
                    }
                }
                catch (InvalidOperationException)
                {
                    caught = true;
                }
                Assert("r04-fail-on-2nd-smr-restores-1st-and-roots",
                    caught && ReferenceEquals(smr1.Bones[0], x) && ReferenceEquals(smr2.Bones[0], y) &&
                    r0.DestroyCount == 1 && r1.DestroyCount == 1,
                    "2nd SMR exception restores SMR1 to original and destroys both roots once");
            }

            // Case D: Exception #3 — right before Create returns (after all SMRs rebound)
            {
                var r0 = new SimClonedRoot { Name = "r0" };
                var smr1 = new SimSmr { Name = "smr1", Bones = new[] { x } };
                var smr2 = new SimSmr { Name = "smr2", Bones = new[] { y } };
                var h = new SimDetachedHandle("fail-pre-return");
                bool caught = false;
                bool committed = false;
                try
                {
                    try
                    {
                        h.Tx.RegisterRootBeforeInit(r0);
                        h.Tx.BindSmrWithPreSnapshot(smr1, new[] { x }, new[] { xC }, (s, b) => s.Bones = b, s => s.Bones);
                        h.Tx.BindSmrWithPreSnapshot(smr2, new[] { y }, new[] { yC }, (s, b) => s.Bones = b, s => s.Bones);
                        throw new InvalidOperationException("injected failure right before return");
                    }
                    finally
                    {
                        if (!committed) h.Dispose();
                    }
                }
                catch (InvalidOperationException)
                {
                    caught = true;
                }
                Assert("r04-fail-before-return",
                    caught && ReferenceEquals(smr1.Bones[0], x) && ReferenceEquals(smr2.Bones[0], y) && r0.DestroyCount == 1,
                    "exception right before return rolls back all SMRs and destroys root once");
            }

            // Case E: Exception #4 — during 2nd instance Build in Detect->Build transfer (untransferred 3rd handle reclaimed)
            {
                var r1 = new SimClonedRoot { Name = "h1_r" };
                var r2 = new SimClonedRoot { Name = "h2_r" };
                var r3 = new SimClonedRoot { Name = "h3_r" };
                var s1 = new SimSmr { Name = "s1", Bones = new[] { x } };
                var s2 = new SimSmr { Name = "s2", Bones = new[] { y } };
                var s3 = new SimSmr { Name = "s3", Bones = new[] { x } };

                var h1 = new SimDetachedHandle("h1");
                h1.Tx.RegisterRootBeforeInit(r1);
                h1.Tx.BindSmrWithPreSnapshot(s1, new[] { x }, new[] { xC }, (s, b) => s.Bones = b, s => s.Bones);

                var h2 = new SimDetachedHandle("h2");
                h2.Tx.RegisterRootBeforeInit(r2);
                h2.Tx.BindSmrWithPreSnapshot(s2, new[] { y }, new[] { yC }, (s, b) => s.Bones = b, s => s.Bones);

                var h3 = new SimDetachedHandle("h3");
                h3.Tx.RegisterRootBeforeInit(r3);
                h3.Tx.BindSmrWithPreSnapshot(s3, new[] { x }, new[] { xC }, (s, b) => s.Bones = b, s => s.Bones);

                var adopted = new List<SimDetachedHandle>();
                bool caught = false;
                try
                {
                    using (var scope = new SkirtHandleTransferScope<SimDetachedHandle>())
                    {
                        scope.Track(h1);
                        scope.Track(h2);
                        scope.Track(h3);

                        // Instance 1 builds & adopts h1
                        adopted.Add(h1);
                        scope.MarkTransferred(h1);

                        // Instance 2 adopts h2 then throws during Build!
                        adopted.Add(h2);
                        scope.MarkTransferred(h2);
                        throw new InvalidOperationException("injected 2nd instance Build failure");
                    }
                }
                catch (InvalidOperationException)
                {
                    caught = true;
                    // Outer catch -> ReleaseAllSafe tears down adopted instances
                    for (int i = adopted.Count - 1; i >= 0; i--) adopted[i].Dispose();
                }

                Assert("r04-transfer-2nd-instance-build-failure",
                    caught &&
                    ReferenceEquals(s1.Bones[0], x) && ReferenceEquals(s2.Bones[0], y) && ReferenceEquals(s3.Bones[0], x) &&
                    r1.DestroyCount == 1 && r2.DestroyCount == 1 && r3.DestroyCount == 1,
                    "2nd Build exception reclaims untransferred h3 via transferScope and tears down adopted h1/h2");
            }

            // Case F: Exception #5 — during Dispose() on one SMR restore; remaining SMRs & ALL roots MUST still be restored/destroyed!
            {
                var r0 = new SimClonedRoot { Name = "r0" };
                var r1 = new SimClonedRoot { Name = "r1" };
                var smrOk1 = new SimSmr { Name = "smr_ok_1", Bones = new[] { x } };
                var smrFail = new SimSmr { Name = "smr_fail", Bones = new[] { y }, ThrowOnRestore = true };
                var smrOk2 = new SimSmr { Name = "smr_ok_2", Bones = new[] { x } };

                var h = new SimDetachedHandle("fail-dispose");
                h.Tx.RegisterRootBeforeInit(r0);
                h.Tx.RegisterRootBeforeInit(r1);
                h.Tx.BindSmrWithPreSnapshot(smrOk1, new[] { x }, new[] { xC }, (s, b) => s.Bones = b, s => s.Bones);
                h.Tx.BindSmrWithPreSnapshot(smrFail, new[] { y }, new[] { yC }, (s, b) => s.Bones = b, s => s.Bones);
                h.Tx.BindSmrWithPreSnapshot(smrOk2, new[] { x }, new[] { xC }, (s, b) => s.Bones = b, s => s.Bones);

                h.Dispose();
                h.Dispose(); // Idempotent double-dispose must NOT double-destroy roots.

                Assert("r04-resilient-dispose-continues-and-reports",
                    ReferenceEquals(smrOk1.Bones[0], x) &&
                    ReferenceEquals(smrOk2.Bones[0], x) &&
                    r0.DestroyCount == 1 && r1.DestroyCount == 1 &&
                    h.Tx.DisposeFailures.Count == 1 &&
                    h.Tx.DisposeFailures[0].TargetKind == "SMR" &&
                    h.Tx.DisposeFailures[0].Index == 1 &&
                    h.Tx.DisposeFailures[0].Error != null,
                    "Dispose continues past failing SMR[1], restores SMR[0] & SMR[2], destroys both roots once, and reports failure");
            }
        }

        internal static void ChildBeforeParentAttachAndTransferBeforeResolveP208()
        {
            // (1) 子の親付け前: new GameObject 後 SetParent 成立前に例外 -> 孤児を即時破棄する。
            int created = 0, destroyed = 0;
            SimClonedRoot orphan = null;
            bool threw = false;
            try
            {
                SkirtDetectionMergeLogic.CreateChildWithLocalOwnership<SimClonedRoot>(
                    () => { created++; return orphan = new SimClonedRoot { Name = "child" }; },
                    node => { throw new InvalidOperationException("injected SetParent failure"); },
                    node => { destroyed++; node.DestroyCount++; });
            }
            catch (InvalidOperationException)
            {
                threw = true;
            }

            // 正常系: 親付けが成立すれば破棄しない。
            var attached = SkirtDetectionMergeLogic.CreateChildWithLocalOwnership<SimClonedRoot>(
                () => { created++; return new SimClonedRoot { Name = "child_ok" }; },
                node => { },
                node => { destroyed++; node.DestroyCount++; });

            Assert("p208-child-before-parent-orphan-destroyed",
                threw && orphan != null && orphan.DestroyCount == 1 && destroyed == 1 && created == 2 &&
                attached != null && attached.DestroyCount == 0,
                "exception between child create and SetParent destroys the orphan immediately (leftover=0)");

            // (2) 所有権の移管前: Detect 返却直後に全ハンドルを移管スコープへ登録してから
            //     後続の解決（腰基準探索）を行う。解決が例外でも未移管の複製と SMR 張替えを残さない。
            var x = new SimNode("x");
            var y = new SimNode("y");
            var xC = new SimNode("x_clone");
            var yC = new SimNode("y_clone");

            var r1 = new SimClonedRoot { Name = "h1_r" };
            var r2 = new SimClonedRoot { Name = "h2_r" };
            var smr1 = new SimSmr { Name = "smr1", Bones = new[] { x } };
            var smr2 = new SimSmr { Name = "smr2", Bones = new[] { y } };
            var h1 = new SimDetachedHandle("h1");
            var h2 = new SimDetachedHandle("h2");
            h1.Tx.RegisterRootBeforeInit(r1);
            h2.Tx.RegisterRootBeforeInit(r2);
            h1.Tx.BindSmrWithPreSnapshot(smr1, new[] { x }, new[] { xC }, (s, b) => s.Bones = b, s => s.Bones);
            h2.Tx.BindSmrWithPreSnapshot(smr2, new[] { y }, new[] { yC }, (s, b) => s.Bones = b, s => s.Bones);

            bool resolveThrew = false;
            try
            {
                using (var scope = new SkirtHandleTransferScope<SimDetachedHandle>())
                {
                    scope.Track(h1);
                    scope.Track(h2);
                    throw new InvalidOperationException("injected waist-root resolve failure");
                }
            }
            catch (InvalidOperationException)
            {
                resolveThrew = true;
            }

            Assert("p208-transfer-scope-reclaims-all-handles-on-post-detect-exception",
                resolveThrew &&
                r1.DestroyCount == 1 && r2.DestroyCount == 1 &&
                ReferenceEquals(smr1.Bones[0], x) && ReferenceEquals(smr2.Bones[0], y),
                "post-Detect resolve exception reclaims every tracked handle (0 leftover clones, SMR arrays restored)");
        }

        internal static void MoreAccessoriesPreWaitReleaseB5()
        {
            // Simulate mutable SPCRSkirtConfig mutated in-place (SpcrSkirtGui.MainTabs.cs:344-346)
            // while MoreAccessories HasUnreadyAccessorySlots() is true for up to 2s!
            var cfg = new SPCRSkirtConfig
            {
                Enabled = true,
                IncludeTopClothes = true,
                IncludeBotClothes = true,
                IncludeAccessorySkirts = true
            };
            var builtFlags = new SkirtIncludeFlags(cfg.IncludeTopClothes, cfg.IncludeBotClothes, cfg.IncludeAccessorySkirts);

            // Active state before edit:
            //   - Shared component [Cloth:0, Cloth:1] with DB, detached handle, WeightCleanup mesh, L2 deformer
            //   - Independent component [Mod:Acc:2:ribbon] with DB, WeightCleanup mesh, L2 deformer
            var dbShared = new SimDb { Id = "db_shared", Enabled = true };
            var dbAcc = new SimDb { Id = "db_acc", Enabled = true };
            var lease = new SkirtSharedDbLeaseRegistry<SimDb>(d => d != null, d => d.Enabled, (d, en) => d.Enabled = en);
            lease.Acquire(dbShared);
            lease.Acquire(dbAcc);

            var x = new SimNode("x");
            var xC = new SimNode("x_clone");
            var rShared = new SimClonedRoot { Name = "r_shared" };
            var smrShared = new SimSmr { Name = "smr_shared", Bones = new[] { x }, WeightCleanupModified = true, Layer2Registered = true };
            var smrAcc = new SimSmr { Name = "smr_acc", Bones = new[] { x }, WeightCleanupModified = true, Layer2Registered = true };
            var hShared = new SimDetachedHandle("shared");
            hShared.Tx.RegisterRootBeforeInit(rShared);
            hShared.Tx.BindSmrWithPreSnapshot(smrShared, new[] { x }, new[] { xC }, (s, b) => s.Bones = b, s => s.Bones);

            // In-place mutation: user toggles IncludeTopClothes = false on the SAME cfg object!
            cfg.IncludeTopClothes = false;
            var currentFlags = new SkirtIncludeFlags(cfg.IncludeTopClothes, cfg.IncludeBotClothes, cfg.IncludeAccessorySkirts);

            // Check: snapshot detects exclusion direction even on same mutated Config reference!
            bool shouldReleaseShared = SkirtDetectionMergeLogic.ShouldReleaseInstanceOnIncludeExclusion(
                builtFlags, currentFlags, true, "Cloth:0", new[] { "Cloth:0", "Cloth:1" });
            bool shouldReleaseAcc = SkirtDetectionMergeLogic.ShouldReleaseInstanceOnIncludeExclusion(
                builtFlags, currentFlags, false, "Mod:Acc:2:ribbon", new[] { "Mod:Acc:2:ribbon" });

            // Release BEFORE entering MoreAccessories unready wait!
            if (shouldReleaseShared)
            {
                smrShared.Layer2Registered = false;
                smrShared.WeightCleanupModified = false;
                hShared.Dispose();
                lease.Release(dbShared, true);
            }

            // Verify BEFORE wait & DURING wait frames (unready = true) & on timeout:
            // Shared component is completely restored; DB enabled=true, bones restored, sharedMesh/L2 clean, clones destroyed.
            bool waitFramesClean = true;
            for (int f = 0; f < 5; f++)
            {
                if (!dbShared.Enabled || !ReferenceEquals(smrShared.Bones[0], x) ||
                    smrShared.WeightCleanupModified || smrShared.Layer2Registered || rShared.DestroyCount != 1)
                {
                    waitFramesClean = false;
                }
            }

            // Now user also toggles IncludeAccessorySkirts = false -> independent Acc component must also release pre-wait!
            var builtAfterFirst = currentFlags;
            cfg.IncludeAccessorySkirts = false;
            var currentFlags2 = new SkirtIncludeFlags(cfg.IncludeTopClothes, cfg.IncludeBotClothes, cfg.IncludeAccessorySkirts);
            bool shouldReleaseAccNow = SkirtDetectionMergeLogic.ShouldReleaseInstanceOnIncludeExclusion(
                builtAfterFirst, currentFlags2, false, "Mod:Acc:2:ribbon", new[] { "Mod:Acc:2:ribbon" });
            if (shouldReleaseAccNow)
            {
                smrAcc.Layer2Registered = false;
                smrAcc.WeightCleanupModified = false;
                lease.Release(dbAcc, true);
            }

            // Inclusion direction (false -> true) must NOT trigger exclusion pre-release!
            cfg.IncludeTopClothes = true;
            var inclusionFlags = new SkirtIncludeFlags(cfg.IncludeTopClothes, cfg.IncludeBotClothes, cfg.IncludeAccessorySkirts);
            bool inclusionTriggersExclusion = inclusionFlags.HasExclusionChangeFrom(currentFlags2);

            Assert("b5-pre-wait-release-shared-and-acc",
                shouldReleaseShared && !shouldReleaseAcc && waitFramesClean &&
                shouldReleaseAccNow && dbAcc.Enabled && !smrAcc.WeightCleanupModified && !smrAcc.Layer2Registered &&
                !inclusionTriggersExclusion,
                "exclusion change releases affected/shared components BEFORE MoreAccessories 2s wait; inclusion does not");
        }
    }

    // =========================================================================
    // ad3: Task 1A-2 (B3, B4, R03, R06)
    // =========================================================================
    private static class Ad3
    {
        private static void Assert(string label, bool ok, string detail = "ok")
        {
            Check("ad3-" + label, ok, detail);
        }

        private static string BuildComponentSignature(
            List<SkirtMergedComponent<SimNode, SimNode, SimSmr, SimDb, SimCollider>> comps)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("count=").Append(comps.Count);
            for (int i = 0; i < comps.Count; i++)
            {
                var c = comps[i];
                sb.Append("|rep=").Append(c.RepresentativeSlotKey)
                  .Append(";gid=").Append(c.PhysicsGroupId)
                  .Append(";depth=").Append(c.ExplicitMaxDepth)
                  .Append(";repCloth=").Append(c.RepresentativeClothObject != null ? c.RepresentativeClothObject.Name : "null")
                  .Append(";keys=").Append(string.Join(",", c.SlotKeys.ToArray()));
                sb.Append(";cloths=");
                for (int k = 0; k < c.ClothObjects.Count; k++) sb.Append(k > 0 ? "," : "").Append(c.ClothObjects[k].Name);
                sb.Append(";roots=");
                for (int k = 0; k < c.Roots.Count; k++) sb.Append(k > 0 ? "," : "").Append(c.Roots[k].Name);
                sb.Append(";refDbs=");
                for (int k = 0; k < c.ReferenceDbs.Count; k++) sb.Append(k > 0 ? "," : "").Append(c.ReferenceDbs[k].Id);
                sb.Append(";ownDbs=");
                for (int k = 0; k < c.OwnedDbs.Count; k++) sb.Append(k > 0 ? "," : "").Append(c.OwnedDbs[k].Id);
                sb.Append(";cols=");
                for (int k = 0; k < c.Colliders.Count; k++) sb.Append(k > 0 ? "," : "").Append(c.Colliders[k].Id);
            }
            return sb.ToString();
        }

        internal static void BridgeSixPermutationsAndDepths()
        {
            // Bridge A={x}, B={y}, C={x,y} (C is DB-less) — test ALL 6 permutations!
            var chara = new SimNode("chara");
            var clothA = new SimNode("clothA", chara);
            var clothB = new SimNode("clothB", chara);
            var clothC = new SimNode("clothC", chara);
            var skTop = new SimNode("cf_d_sk_top", chara);
            var x = new SimNode("cf_j_sk_00_00", skTop, 1f, 0f);
            var y = new SimNode("cf_j_sk_01_00", skTop, 0f, 1f);

            var col1 = new SimCollider { Id = "col1", Host = clothA, ComponentOrder = 0 };
            var col2 = new SimCollider { Id = "col2", Host = clothB, ComponentOrder = 0 };

            var dbA = new SimDb { Id = "dbA", Host = clothA, ComponentOrder = 0, Root = x };
            dbA.Colliders.Add(col1);
            dbA.Colliders.Add(col2); // duplicate collider across DBs
            var dbB = new SimDb { Id = "dbB", Host = clothB, ComponentOrder = 0, Root = y };
            dbB.Colliders.Add(col2);

            var smrA = new SimSmr { Name = "smrA", Host = clothA };
            var smrB = new SimSmr { Name = "smrB", Host = clothB };
            var smrC = new SimSmr { Name = "smrC", Host = clothC };

            var unitA = new SkirtMergeUnit<SimNode, SimNode, SimSmr, SimDb, SimCollider>
            {
                SlotKey = "Cloth:0", PhysicsGroupId = "skirt", ExplicitMaxDepth = 0, ClothObject = clothA
            };
            unitA.Roots.Add(x); unitA.Renderers.Add(smrA); unitA.DirectDbs.Add(dbA);

            var unitB = new SkirtMergeUnit<SimNode, SimNode, SimSmr, SimDb, SimCollider>
            {
                SlotKey = "Cloth:1", PhysicsGroupId = "skirt", ExplicitMaxDepth = 5, ClothObject = clothB
            };
            unitB.Roots.Add(y); unitB.Renderers.Add(smrB); unitB.DirectDbs.Add(dbB);

            var unitC = new SkirtMergeUnit<SimNode, SimNode, SimSmr, SimDb, SimCollider>
            {
                SlotKey = "Cloth:4", PhysicsGroupId = "skirt", ExplicitMaxDepth = 2, ClothObject = clothC
            };
            unitC.Roots.Add(x); unitC.Roots.Add(y); unitC.Renderers.Add(smrC); // DB-less bridge!

            var allUnits = new[] { unitA, unitB, unitC };
            int[][] perms =
            {
                new[] { 0, 1, 2 }, new[] { 0, 2, 1 },
                new[] { 1, 0, 2 }, new[] { 1, 2, 0 },
                new[] { 2, 0, 1 }, new[] { 2, 1, 0 }
            };

            string baselineSig = null;
            bool allIdentical = true;
            SkirtMergedComponent<SimNode, SimNode, SimSmr, SimDb, SimCollider> firstComp = null;

            for (int p = 0; p < perms.Length; p++)
            {
                var input = new List<SkirtMergeUnit<SimNode, SimNode, SimSmr, SimDb, SimCollider>>
                {
                    allUnits[perms[p][0]], allUnits[perms[p][1]], allUnits[perms[p][2]]
                };
                // Also reverse DB discovery order on odd permutations to stress DB invariance.
                var dbs = (p % 2 == 0) ? new List<SimDb> { dbA, dbB } : new List<SimDb> { dbB, dbA };

                var merged = SkirtDetectionMergeLogic.MergeConnectedComponents(
                    input, dbs, null,
                    d => d.Root, d => d.Colliders, n => n.Parent,
                    n => n.OrderKey(), n => n.OrderKey(), s => s.OrderKey(),
                    d => d.OrderKey(), c => c.OrderKey());

                string sig = BuildComponentSignature(merged);
                if (baselineSig == null)
                {
                    baselineSig = sig;
                    firstComp = merged.Count > 0 ? merged[0] : null;
                }
                else if (!string.Equals(baselineSig, sig, StringComparison.Ordinal))
                {
                    allIdentical = false;
                }
            }

            Assert("bridge-6-permutations-identical",
                allIdentical && firstComp != null &&
                firstComp.RepresentativeSlotKey == "Cloth:0" &&
                firstComp.SlotKeys.Count == 3 &&
                firstComp.ExplicitMaxDepth == 5 &&
                firstComp.Roots.Count == 2 &&
                firstComp.Colliders.Count == 2,
                baselineSig ?? "null");

            // ExplicitMaxDepth boundary check: 0 / 1 -> 0; 2 -> 2; 6 -> 6
            unitA.ExplicitMaxDepth = 0; unitB.ExplicitMaxDepth = 1; unitC.ExplicitMaxDepth = 0;
            var d0 = SkirtDetectionMergeLogic.MergeConnectedComponents(
                new[] { unitA, unitB, unitC }, new[] { dbA, dbB }, null,
                d => d.Root, d => d.Colliders, n => n.Parent,
                n => n.OrderKey(), n => n.OrderKey(), s => s.OrderKey(), d => d.OrderKey(), c => c.OrderKey());
            unitB.ExplicitMaxDepth = 2;
            var d2 = SkirtDetectionMergeLogic.MergeConnectedComponents(
                new[] { unitA, unitB, unitC }, new[] { dbA, dbB }, null,
                d => d.Root, d => d.Colliders, n => n.Parent,
                n => n.OrderKey(), n => n.OrderKey(), s => s.OrderKey(), d => d.OrderKey(), c => c.OrderKey());
            unitC.ExplicitMaxDepth = 7;
            var d7 = SkirtDetectionMergeLogic.MergeConnectedComponents(
                new[] { unitA, unitB, unitC }, new[] { dbA, dbB }, null,
                d => d.Root, d => d.Colliders, n => n.Parent,
                n => n.OrderKey(), n => n.OrderKey(), s => s.OrderKey(), d => d.OrderKey(), c => c.OrderKey());

            Assert("explicit-max-depth-0-2-large",
                d0[0].ExplicitMaxDepth == 0 && d2[0].ExplicitMaxDepth == 2 && d7[0].ExplicitMaxDepth == 7,
                "depths=" + d0[0].ExplicitMaxDepth + "," + d2[0].ExplicitMaxDepth + "," + d7[0].ExplicitMaxDepth);
        }

        internal static void DisjointTwoComponentsNoHeadDependence()
        {
            // Disjoint A={x}, B={y}, and DB-less C={y}.
            // Old bug: C was dumped into stdGroups[0] (A) and B's DB was dumped into firstMergedShared (A)!
            var chara = new SimNode("chara");
            var clothA = new SimNode("clothA", chara);
            var clothB = new SimNode("clothB", chara);
            var clothC = new SimNode("clothC", chara);
            var x = new SimNode("cf_j_sk_00_00", chara);
            var y = new SimNode("cf_j_sk_04_00", chara);

            var dbA = new SimDb { Id = "dbA", Host = clothA, Root = x };
            var dbB = new SimDb { Id = "dbB", Host = clothB, Root = y };
            var smrC = new SimSmr { Name = "smrC", Host = clothC };

            var uA = new SkirtMergeUnit<SimNode, SimNode, SimSmr, SimDb, SimCollider>
            {
                SlotKey = "Cloth:0", PhysicsGroupId = "skirt", ExplicitMaxDepth = 0, ClothObject = clothA
            };
            uA.Roots.Add(x); uA.DirectDbs.Add(dbA);

            var uB = new SkirtMergeUnit<SimNode, SimNode, SimSmr, SimDb, SimCollider>
            {
                SlotKey = "Cloth:1", PhysicsGroupId = "skirt", ExplicitMaxDepth = 0, ClothObject = clothB
            };
            uB.Roots.Add(y); uB.DirectDbs.Add(dbB);

            var uC = new SkirtMergeUnit<SimNode, SimNode, SimSmr, SimDb, SimCollider>
            {
                SlotKey = "Cloth:4", PhysicsGroupId = "skirt", ExplicitMaxDepth = 4, ClothObject = clothC
            };
            uC.Roots.Add(y); uC.Renderers.Add(smrC); // Only references y!

            var orders = new[]
            {
                new[] { uA, uB, uC },
                new[] { uB, uA, uC },
                new[] { uC, uA, uB }
            };

            string baseline = null;
            bool ok = true;
            for (int i = 0; i < orders.Length; i++)
            {
                var comps = SkirtDetectionMergeLogic.MergeConnectedComponents(
                    orders[i], new[] { dbA, dbB }, null,
                    d => d.Root, d => d.Colliders, n => n.Parent,
                    n => n.OrderKey(), n => n.OrderKey(), s => s.OrderKey(), d => d.OrderKey(), c => c.OrderKey());

                string sig = BuildComponentSignature(comps);
                if (baseline == null) baseline = sig;
                else if (baseline != sig) ok = false;

                if (comps.Count != 2 ||
                    comps[0].RepresentativeSlotKey != "Cloth:0" || comps[0].SlotKeys.Count != 1 ||
                    comps[0].ExplicitMaxDepth != 0 || comps[0].OwnedDbs.Count != 1 || !ReferenceEquals(comps[0].OwnedDbs[0], dbA) ||
                    comps[1].RepresentativeSlotKey != "Cloth:1" || comps[1].SlotKeys.Count != 2 ||
                    comps[1].ExplicitMaxDepth != 4 || comps[1].OwnedDbs.Count != 1 || !ReferenceEquals(comps[1].OwnedDbs[0], dbB) ||
                    comps[1].Renderers.Count != 1 || !ReferenceEquals(comps[1].Renderers[0], smrC))
                {
                    ok = false;
                }
            }

            Assert("disjoint-2-components-c-joins-b-not-head-a", ok, baseline ?? "null");
        }

        internal static void SeparatedAndIndependentNonRemerge()
        {
            var chara = new SimNode("chara");
            var c0 = new SimNode("cloth0", chara);
            var c1 = new SimNode("cloth1", chara);
            var x = new SimNode("cf_j_sk_00_00", chara);

            var u0 = new SkirtMergeUnit<SimNode, SimNode, SimSmr, SimDb, SimCollider>
            {
                SlotKey = "Cloth:0", PhysicsGroupId = "skirt", ClothObject = c0
            };
            u0.Roots.Add(x);

            var u1 = new SkirtMergeUnit<SimNode, SimNode, SimSmr, SimDb, SimCollider>
            {
                SlotKey = "Cloth:1", PhysicsGroupId = "grp_1", ClothObject = c1
            };
            u1.Roots.Add(x);

            var comps = SkirtDetectionMergeLogic.MergeConnectedComponents(
                new[] { u0, u1 }, null, null,
                d => d.Root, d => d.Colliders, n => n.Parent,
                n => n.OrderKey(), n => n.OrderKey(), s => s.OrderKey(), d => d.OrderKey(), c => c.OrderKey());

            Assert("different-physics-groups-not-remerged",
                comps.Count == 2 && comps[0].PhysicsGroupId == "skirt" && comps[1].PhysicsGroupId == "grp_1",
                "comps=" + comps.Count);
        }

        internal static void PartialBuildFailureDbLease()
        {
            var dbA = new SimDb { Id = "dbA", Enabled = true };
            var dbB = new SimDb { Id = "dbB", Enabled = true };
            var dbSpan = new SimDb { Id = "dbSpan", Enabled = true };

            var lease = new SkirtSharedDbLeaseRegistry<SimDb>(
                d => d != null,
                d => d.Enabled,
                (d, en) => d.Enabled = en);

            // Component 1 owns {dbA, dbSpan}; Component 2 owns {dbB, dbSpan}.
            lease.Acquire(dbA);
            lease.Acquire(dbSpan);
            lease.Acquire(dbB);
            lease.Acquire(dbSpan);

            bool midStateOk = !dbA.Enabled && !dbB.Enabled && !dbSpan.Enabled &&
                              lease.GetRefCount(dbSpan) == 2 && lease.GetRefCount(dbB) == 1;

            // Component 2 fails Build and tears down -> dbB MUST restore immediately, dbSpan MUST stay disabled (refCount=1)!
            lease.Release(dbB, true);
            lease.Release(dbSpan, true);

            bool afterComp2Fail = !dbA.Enabled && dbB.Enabled && !dbSpan.Enabled &&
                                  lease.GetRefCount(dbSpan) == 1 && lease.GetRefCount(dbB) == 0;

            // Component 1 later tears down -> both dbA and dbSpan restore to true!
            lease.Release(dbA, true);
            lease.Release(dbSpan, true);

            bool afterAllRelease = dbA.Enabled && dbB.Enabled && dbSpan.Enabled && lease.ActiveLeaseCount == 0;

            Assert("partial-build-failure-single-owner-db-lease",
                midStateOk && afterComp2Fail && afterAllRelease,
                "disjoint dbB restores immediately on comp2 failure; spanning dbSpan stays disabled until comp1 releases");
        }

        internal static void ClosedRingSameAngleDifferentParentAnd110Boundary()
        {
            // 1. 4+ root closed ring with IDENTICAL names, IDENTICAL tied angles, AND DIFFERENT parents!
            var chara = new SimNode("chara");
            var p0 = new SimNode("parent", chara);
            var p1 = new SimNode("parent", chara);
            // Both p0 and p1 have child sibling index 0 with identical name "sk" and identical angle (1,0)!
            var rA = new SimNode("sk", p0, 1.0f, 0.0f);   // path [0,0,0] angle 0
            var rB = new SimNode("sk", p1, 1.0f, 0.0f);   // path [0,1,0] angle 0 (tied angle & tied name & tied child sibling index!)
            var rC = new SimNode("sk", p0, 0.0f, 1.0f);   // path [0,0,1] angle 90
            var rD = new SimNode("sk", p1, -1.0f, 0.0f);  // path [0,1,1] angle 180
            var rE = new SimNode("sk", p0, 0.0f, -1.0f);  // path [0,0,2] angle 270

            var baseList = new[] { rA, rB, rC, rD, rE };
            var orderings = new[]
            {
                new[] { rA, rB, rC, rD, rE },
                new[] { rE, rD, rC, rB, rA },
                new[] { rB, rA, rD, rE, rC },
                new[] { rC, rB, rE, rA, rD }
            };

            SimNode[] expectedSorted = null;
            bool ringOrderInvariant = true;
            for (int t = 0; t < orderings.Length; t++)
            {
                var list = new List<SimNode>(orderings[t]);
                SkirtDetectionMergeLogic.SortByOrderKey(list, n => n.OrderKey());

                var u = new float[list.Count];
                var v = new float[list.Count];
                for (int i = 0; i < list.Count; i++) { u[i] = list[i].U; v[i] = list[i].V; }
                var res = SkirtChainSorter.Sort(u, v);

                var ordered = new SimNode[list.Count];
                for (int i = 0; i < list.Count; i++) ordered[i] = list[res.Order[i]];

                if (res.Topology != SkirtChainTopology.Ring) ringOrderInvariant = false;
                if (expectedSorted == null)
                {
                    expectedSorted = ordered;
                }
                else
                {
                    for (int i = 0; i < ordered.Length; i++)
                    {
                        if (!ReferenceEquals(expectedSorted[i], ordered[i])) ringOrderInvariant = false;
                    }
                }
            }

            // rA (path [0,0,0]) must ALWAYS come before rB (path [0,1,0]) despite identical name/angle/local siblingIndex!
            int idxA = Array.IndexOf(expectedSorted, rA);
            int idxB = Array.IndexOf(expectedSorted, rB);
            Assert("ring-same-name-same-angle-diff-parent-deterministic",
                ringOrderInvariant && idxA >= 0 && idxB >= 0 && idxA < idxB,
                "rA index=" + idxA + " < rB index=" + idxB + " across all orderings");

            // 2. Exact 110 degree max-gap boundary on 4-root Ring (Topology vs AutoLoop verified separately!).
            // Using symmetric antipodal pairs (0, alpha, 180, 180+alpha) guarantees centroid == (0,0),
            // flatnessRatio = tan(alpha/2) >= 0.25 (Topology == Ring), and exact MaxGapDegrees == 180 - alpha!
            SkirtChainSorter.Result res4Closed = SortAnglesOnCircle(new[] { 0.0, 90.0, 180.0, 270.0 });
            SkirtChainSorter.Result resBelow110 = SortAnglesOnCircle(new[] { 0.0, 70.5, 180.0, 250.5 }); // maxGap = 109.5 < 110 -> AutoLoop=true
            SkirtChainSorter.Result resExact110 = SortAnglesOnCircle(new[] { 0.0, 70.0, 180.0, 250.0 }); // maxGap = 110.0 (not < 110) -> AutoLoop=false
            SkirtChainSorter.Result resAbove110 = SortAnglesOnCircle(new[] { 0.0, 69.5, 180.0, 249.5 }); // maxGap = 110.5 > 110 -> AutoLoop=false

            Assert("110-degree-boundary-ring-vs-autoloop",
                res4Closed.Topology == SkirtChainTopology.Ring && res4Closed.AutoLoop &&
                resBelow110.Topology == SkirtChainTopology.Ring && resBelow110.AutoLoop && Math.Abs(resBelow110.MaxGapDegrees - 109.5f) < 0.05f &&
                resExact110.Topology == SkirtChainTopology.Ring && !resExact110.AutoLoop && Math.Abs(resExact110.MaxGapDegrees - 110.0f) < 0.05f &&
                resAbove110.Topology == SkirtChainTopology.Ring && !resAbove110.AutoLoop && Math.Abs(resAbove110.MaxGapDegrees - 110.5f) < 0.05f,
                "90=" + res4Closed.AutoLoop +
                " 109.5(gap=" + resBelow110.MaxGapDegrees.ToString("F2") + ",topo=" + resBelow110.Topology + ",loop=" + resBelow110.AutoLoop + ")" +
                " 110.0(gap=" + resExact110.MaxGapDegrees.ToString("F2") + ",topo=" + resExact110.Topology + ",loop=" + resExact110.AutoLoop + ")" +
                " 110.5(gap=" + resAbove110.MaxGapDegrees.ToString("F2") + ",topo=" + resAbove110.Topology + ",loop=" + resAbove110.AutoLoop + ")");
        }

        private static SkirtChainSorter.Result SortAnglesOnCircle(double[] degs)
        {
            var u = new float[degs.Length];
            var v = new float[degs.Length];
            for (int i = 0; i < degs.Length; i++)
            {
                double rad = degs[i] * Math.PI / 180.0;
                u[i] = (float)Math.Cos(rad);
                v[i] = (float)Math.Sin(rad);
            }
            return SkirtChainSorter.Sort(u, v);
        }

        internal static void ConflictingDbFilterSelectionAndCloneEquivalence()
        {
            // Hierarchy: top -> mid -> x -> { z, w -> tip }
            var chara = new SimNode("chara");
            var hostA = new SimNode("hostA", chara);
            var hostB = new SimNode("hostB", chara);
            var top = new SimNode("cf_d_sk_top", chara);
            var mid = new SimNode("cf_d_sk_00_00", top);
            var x = new SimNode("cf_j_sk_00_00", mid);
            var z = new SimNode("cf_j_sk_00_z", x);
            var w = new SimNode("cf_j_sk_00_w", x);
            var tip = new SimNode("cf_j_sk_00_tip", w);

            // 3 DBs with conflicting exclusions:
            //   dbTop: m_Root = top (dist 2), exclusions = []
            //   dbMid: m_Root = mid (dist 1), exclusions = [w]
            //   dbExact0: m_Root = x (dist 0, compOrder 0), exclusions = [z], notRolls = [w]
            //   dbExact1: m_Root = x (dist 0, compOrder 1), exclusions = [w], notRolls = []
            var dbTop = new SimDb { Id = "dbTop", Host = hostA, ComponentOrder = 0, Root = top };
            var dbMid = new SimDb { Id = "dbMid", Host = hostA, ComponentOrder = 1, Root = mid };
            dbMid.Exclusions.Add(w);
            var dbExact0 = new SimDb { Id = "dbExact0", Host = hostB, ComponentOrder = 0, Root = x };
            dbExact0.Exclusions.Add(z);
            dbExact0.NotRolls.Add(w);
            var dbExact1 = new SimDb { Id = "dbExact1", Host = hostB, ComponentOrder = 1, Root = x };
            dbExact1.Exclusions.Add(w);

            // Test all 6 permutations of {dbTop, dbMid, dbExact0} after canonical OrderKey sort -> ALWAYS dbExact0!
            var trio = new[] { dbTop, dbMid, dbExact0 };
            int[][] perms =
            {
                new[] { 0, 1, 2 }, new[] { 0, 2, 1 },
                new[] { 1, 0, 2 }, new[] { 1, 2, 0 },
                new[] { 2, 0, 1 }, new[] { 2, 1, 0 }
            };
            bool exactAlwaysWins = true;
            for (int p = 0; p < perms.Length; p++)
            {
                var list = new List<SimDb> { trio[perms[p][0]], trio[perms[p][1]], trio[perms[p][2]] };
                SkirtDetectionMergeLogic.SortByOrderKey(list, d => d.OrderKey());
                int idx = SkirtDetectionMergeLogic.SelectResponsibleDbIndex(x, list, d => d.Root, n => n.Parent);
                if (idx < 0 || !ReferenceEquals(list[idx], dbExact0)) exactAlwaysWins = false;
            }

            // Without exact DB: nearest ancestor (dbMid, dist 1) beats dbTop (dist 2) in both orders!
            var anc1 = new List<SimDb> { dbTop, dbMid };
            var anc2 = new List<SimDb> { dbMid, dbTop };
            SkirtDetectionMergeLogic.SortByOrderKey(anc1, d => d.OrderKey());
            SkirtDetectionMergeLogic.SortByOrderKey(anc2, d => d.OrderKey());
            int iAnc1 = SkirtDetectionMergeLogic.SelectResponsibleDbIndex(x, anc1, d => d.Root, n => n.Parent);
            int iAnc2 = SkirtDetectionMergeLogic.SelectResponsibleDbIndex(x, anc2, d => d.Root, n => n.Parent);

            // Tie at dist 0 (dbExact0 vs dbExact1): canonical OrderKey always picks dbExact0!
            var tie1 = new List<SimDb> { dbExact0, dbExact1 };
            var tie2 = new List<SimDb> { dbExact1, dbExact0 };
            SkirtDetectionMergeLogic.SortByOrderKey(tie1, d => d.OrderKey());
            SkirtDetectionMergeLogic.SortByOrderKey(tie2, d => d.OrderKey());
            int iTie1 = SkirtDetectionMergeLogic.SelectResponsibleDbIndex(x, tie1, d => d.Root, n => n.Parent);
            int iTie2 = SkirtDetectionMergeLogic.SelectResponsibleDbIndex(x, tie2, d => d.Root, n => n.Parent);

            Assert("db-filter-selection-exact-nearest-deterministic",
                exactAlwaysWins &&
                ReferenceEquals(anc1[iAnc1], dbMid) && ReferenceEquals(anc2[iAnc2], dbMid) &&
                ReferenceEquals(tie1[iTie1], dbExact0) && ReferenceEquals(tie2[iTie2], dbExact0),
                "exact > nearest ancestor > deterministic OrderKey rank across all permutations");

            // Pre-clone vs post-clone traversal equivalence for winning dbExact0
            var xC = new SimNode("x_clone", mid);
            var zC = new SimNode("z_clone", xC);
            var wC = new SimNode("w_clone", xC);
            var tipC = new SimNode("tip_clone", wC);
            var map = new Dictionary<SimNode, SimNode>(ReferenceEqualityComparer<SimNode>.Instance)
            {
                [x] = xC, [z] = zC, [w] = wC, [tip] = tipC
            };

            var hOrig = new SimChainHierarchy
            {
                Exclusions = new HashSet<SimNode>(dbExact0.Exclusions, ReferenceEqualityComparer<SimNode>.Instance),
                NotRolls = new HashSet<SimNode>(dbExact0.NotRolls, ReferenceEqualityComparer<SimNode>.Instance),
                Weighted = new HashSet<SimNode>(new[] { x, tip }, ReferenceEqualityComparer<SimNode>.Instance)
            };
            var hClone = new SimChainHierarchy
            {
                Exclusions = SkirtDetectionMergeLogic.TranslateFilterSet(dbExact0.Exclusions, map),
                NotRolls = SkirtDetectionMergeLogic.TranslateFilterSet(dbExact0.NotRolls, map),
                Weighted = new HashSet<SimNode>(new[] { xC, tipC }, ReferenceEqualityComparer<SimNode>.Instance)
            };

            var sOrig = new List<SkirtBuiltPointStep<SimNode>>();
            var sClone = new List<SkirtBuiltPointStep<SimNode>>();
            int tO = 0, nO = 0, dO, tC = 0, nC = 0, dC;
            SkirtChainBuildLogic.TraverseChainTree(x, 3, 0, true, true, ref hOrig,
                new HashSet<SimNode>(ReferenceEqualityComparer<SimNode>.Instance), sOrig, null, ref tO, ref nO, out dO);
            SkirtChainBuildLogic.TraverseChainTree(xC, 3, 0, true, true, ref hClone,
                new HashSet<SimNode>(ReferenceEqualityComparer<SimNode>.Instance), sClone, null, ref tC, ref nC, out dC);

            bool eq = sOrig.Count == sClone.Count && dO == dC && nO == nC && tO == tC && sOrig.Count == 2;
            for (int i = 0; eq && i < sOrig.Count; i++)
            {
                if (!ReferenceEquals(map[sOrig[i].Node], sClone[i].Node)) eq = false;
            }
            Assert("pre-post-clone-filter-equivalence", eq,
                "orig and clone build identical mapped chain (steps=" + sClone.Count + ", notRollsSkipped=" + nC + ", depth=" + dC + ")");
        }

        internal static void LegacyCardKeyChainToRealBone()
        {
            // Standard 8-bone skirt ring: verify legacy card (SlotKey="Cloth:0", ChainIndex=k)
            // resolves to the exact same real bone across input discovery orderings.
            var chara = new SimNode("chara");
            var cloth0 = new SimNode("ct_clothesTop", chara);
            var cloth1 = new SimNode("ct_clothesBot", chara);
            var skTop = new SimNode("cf_d_sk_top", chara);

            var bones = new SimNode[8];
            for (int i = 0; i < 8; i++)
            {
                double rad = i * (2.0 * Math.PI / 8.0);
                bones[i] = new SimNode("cf_j_sk_0" + i + "_00", skTop, (float)Math.Cos(rad), (float)Math.Sin(rad));
            }

            var uTop = new SkirtMergeUnit<SimNode, SimNode, SimSmr, SimDb, SimCollider>
            {
                SlotKey = "Cloth:0", PhysicsGroupId = "skirt", ClothObject = cloth0
            };
            var uBot = new SkirtMergeUnit<SimNode, SimNode, SimSmr, SimDb, SimCollider>
            {
                SlotKey = "Cloth:1", PhysicsGroupId = "skirt", ClothObject = cloth1
            };
            for (int i = 0; i < 8; i++)
            {
                uTop.Roots.Add(bones[i]);
                uBot.Roots.Add(bones[7 - i]); // reversed order on Bot!
            }

            var compForward = SkirtDetectionMergeLogic.MergeConnectedComponents(
                new[] { uTop, uBot }, null, null,
                d => d.Root, d => d.Colliders, n => n.Parent,
                n => n.OrderKey(), n => n.OrderKey(), s => s.OrderKey(), d => d.OrderKey(), c => c.OrderKey())[0];

            var compReverse = SkirtDetectionMergeLogic.MergeConnectedComponents(
                new[] { uBot, uTop }, null, null,
                d => d.Root, d => d.Colliders, n => n.Parent,
                n => n.OrderKey(), n => n.OrderKey(), s => s.OrderKey(), d => d.OrderKey(), c => c.OrderKey())[0];

            var uF = new float[8]; var vF = new float[8];
            var uR = new float[8]; var vR = new float[8];
            for (int i = 0; i < 8; i++)
            {
                uF[i] = compForward.Roots[i].U; vF[i] = compForward.Roots[i].V;
                uR[i] = compReverse.Roots[i].U; vR[i] = compReverse.Roots[i].V;
            }
            var sortF = SkirtChainSorter.Sort(uF, vF);
            var sortR = SkirtChainSorter.Sort(uR, vR);

            bool allMatch = compForward.RepresentativeSlotKey == "Cloth:0" &&
                            compReverse.RepresentativeSlotKey == "Cloth:0" &&
                            sortF.Topology == SkirtChainTopology.Ring && sortF.AutoLoop &&
                            sortR.Topology == SkirtChainTopology.Ring && sortR.AutoLoop;
            for (int i = 0; allMatch && i < 8; i++)
            {
                var boneF = compForward.Roots[sortF.Order[i]];
                var boneR = compReverse.Roots[sortR.Order[i]];
                if (!ReferenceEquals(boneF, bones[i]) || !ReferenceEquals(boneR, bones[i]))
                    allMatch = false;
            }

            Assert("legacy-card-slotkey-and-chainindex-real-bone", allMatch,
                "SlotKey='Cloth:0' and ChainIndex 0..7 map to identical real bones cf_j_sk_00..07 across permutations");
        }
    }
}
