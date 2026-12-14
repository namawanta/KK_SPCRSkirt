using System;
using System.Collections.Generic;
using SPCRSkirt.Core;

/// <summary>
/// オフライン回帰テスト セクション (u2)。
/// NOTROLLS_TAIL_DEPTH_FIX_PLAN.md v2 Section 4.2 の全 9 ケースに対応する。
/// </summary>
internal static partial class Program
{
    private sealed class MockBoneNode
    {
        public string Name;
        public readonly List<MockBoneNode> Children = new List<MockBoneNode>();

        public MockBoneNode(string name)
        {
            Name = name;
        }
    }

    private struct MockBoneHierarchy : ISkirtBoneHierarchy<MockBoneNode>
    {
        public HashSet<MockBoneNode> Exclusions;
        public HashSet<MockBoneNode> NotRolls;
        public HashSet<MockBoneNode> ReadableWeighted;
        public bool HasReadableWeightInfo;

        public bool IsNull(MockBoneNode node) { return node == null; }
        public int GetChildCount(MockBoneNode node) { return node != null ? node.Children.Count : 0; }
        public MockBoneNode GetChild(MockBoneNode node, int index) { return node.Children[index]; }
        public bool IsExcluded(MockBoneNode node) { return Exclusions != null && Exclusions.Contains(node); }
        public bool IsNotRoll(MockBoneNode node) { return NotRolls != null && NotRolls.Contains(node); }
        public bool HasReadableBoneWeight(MockBoneNode node)
        {
            return HasReadableWeightInfo && ReadableWeighted != null && ReadableWeighted.Contains(node);
        }
    }

    private static MockBoneNode[] CreateLinearChain(int length)
    {
        var nodes = new MockBoneNode[length];
        for (int i = 0; i < length; i++)
        {
            nodes[i] = new MockBoneNode("cf_j_sk_00_0" + i);
            if (i > 0) nodes[i - 1].Children.Add(nodes[i]);
        }
        return nodes;
    }

    private static void TestNotRollsTailDepthFix()
    {
        TestU2_1_TailConsecutiveNotRollsWithD4Weight();
        TestU2_2_TailConsecutiveNotRollsWithUniformDepth_NoSkip04();
        TestU2_3_IntermediateNotRollReparentAndWeightedOverride();
        TestU2_4_ShortSkirtAutoTrimRegression();
        TestU2_5_ExplicitMaxDepthOverridesNotRolls();
        TestU2_6_SystemBAndUnreadableMeshGuard();
        TestU2_7_AutoTrimDisabledExpandsTailNotRolls();
        TestU2_8_UniformRingDepthVsOpenSheetPerChainDepth();
        TestU2_9_ResolveMinCloneDepth();
    }

    // ---- (u2)-1: 末端連続 m_notRolls（桜 凛月 d4 有りチェーン） ----------------------------
    private static void TestU2_1_TailConsecutiveNotRollsWithD4Weight()
    {
        var chain = CreateLinearChain(6); // _00 .. _05
        var notRolls = new HashSet<MockBoneNode> { chain[4], chain[5] };
        var weighted = new HashSet<MockBoneNode> { chain[0], chain[1], chain[2], chain[3], chain[4] };
        var h = new MockBoneHierarchy
        {
            Exclusions = new HashSet<MockBoneNode>(),
            NotRolls = notRolls,
            ReadableWeighted = weighted,
            HasReadableWeightInfo = true
        };

        int maxAllowed = SkirtChainBuildLogic.ResolveChainMaxAllowedDepth(0, true, true, 4, 4);
        bool chainReadable = SkirtChainBuildLogic.ResolveChainHasReadableWeightInfo(true, true, 4, 4);

        var steps = new List<SkirtBuiltPointStep<MockBoneNode>>();
        var passThrough = new HashSet<MockBoneNode>();
        int trimmed = 0;
        int notRollsSkipped = 0;
        int builtDepth;
        SkirtChainBuildLogic.TraverseChainTree(
            chain[0], maxAllowed, 0, true, chainReadable, ref h,
            new HashSet<MockBoneNode>(), steps, passThrough, ref trimmed, ref notRollsSkipped, out builtDepth);

        bool exactOrder = steps.Count == 6;
        for (int i = 0; exactOrder && i < 6; i++)
        {
            if (steps[i].Node != chain[i] || steps[i].ParentStepIndex != i - 1) exactOrder = false;
        }
        Check("u2-1-tail-notrolls-d4-weighted-depth6",
            maxAllowed == 5 && chainReadable && exactOrder && builtDepth == 6 &&
            trimmed == 0 && notRollsSkipped == 0 && passThrough.Count == 0,
            "pts=" + steps.Count + " depth=" + builtDepth + " trimmed=" + trimmed + " skipped=" + notRollsSkipped);
    }

    // ---- (u2)-2: 末端連続 m_notRolls × 案 2A 統一深度（B2 回帰防止・最重要） ---------------
    private static void TestU2_2_TailConsecutiveNotRollsWithUniformDepth_NoSkip04()
    {
        var chain = CreateLinearChain(6); // _00 .. _05
        var notRolls = new HashSet<MockBoneNode> { chain[4], chain[5] };
        // このチェーンは d0..d3 のみウェイト（d4 未ウェイト）だが、グループ最大は d4（案 2A 統一深度 = 5）
        var weighted = new HashSet<MockBoneNode> { chain[0], chain[1], chain[2], chain[3] };
        var h = new MockBoneHierarchy
        {
            Exclusions = new HashSet<MockBoneNode>(),
            NotRolls = notRolls,
            ReadableWeighted = weighted,
            HasReadableWeightInfo = true
        };

        int maxAllowed = SkirtChainBuildLogic.ResolveChainMaxAllowedDepth(0, true, true, 3, 4);
        bool chainReadable = SkirtChainBuildLogic.ResolveChainHasReadableWeightInfo(true, true, 3, 4);

        // 静的フィルタ確認: _04 の子孫は NotRolls の _05 のみ -> false でなければならない
        bool hasNormalDesc04 = SkirtChainBuildLogic.HasNonExcludedNonNotRollDescendant(chain[4], 4, maxAllowed, ref h);

        var steps = new List<SkirtBuiltPointStep<MockBoneNode>>();
        var passThrough = new HashSet<MockBoneNode>();
        int trimmed = 0;
        int notRollsSkipped = 0;
        int builtDepth;
        SkirtChainBuildLogic.TraverseChainTree(
            chain[0], maxAllowed, 0, true, chainReadable, ref h,
            new HashSet<MockBoneNode>(), steps, passThrough, ref trimmed, ref notRollsSkipped, out builtDepth);

        bool contiguousChain = steps.Count == 6;
        for (int i = 0; contiguousChain && i < 6; i++)
        {
            if (steps[i].Node != chain[i] || steps[i].ParentStepIndex != i - 1) contiguousChain = false;
        }
        Check("u2-2-b2-guard-unweighted-d4-uniform-depth-no-skip04",
            !hasNormalDesc04 && maxAllowed == 5 && contiguousChain && builtDepth == 6 &&
            trimmed == 0 && notRollsSkipped == 0 && passThrough.Count == 0,
            "hasNormalDesc04=" + hasNormalDesc04 + " pts=" + steps.Count + " depth=" + builtDepth + " skipped=" + notRollsSkipped);
    }

    // ---- (u2)-3: 中間 m_notRolls 再ペアレント維持 ＆ 実ウェイト有り時の保護 ----------------
    private static void TestU2_3_IntermediateNotRollReparentAndWeightedOverride()
    {
        // (a) _01 のみ NotRolls（無ウェイト）、_02.._04 は通常ボーン -> _01 パススルー、_00 -> _02
        var chain = CreateLinearChain(5); // _00 .. _04
        var h = new MockBoneHierarchy
        {
            Exclusions = new HashSet<MockBoneNode>(),
            NotRolls = new HashSet<MockBoneNode> { chain[1] },
            ReadableWeighted = new HashSet<MockBoneNode> { chain[0], chain[2], chain[3] },
            HasReadableWeightInfo = true
        };

        var steps = new List<SkirtBuiltPointStep<MockBoneNode>>();
        var passThrough = new HashSet<MockBoneNode>();
        int trimmed = 0;
        int skipped = 0;
        int builtDepth;
        SkirtChainBuildLogic.TraverseChainTree(
            chain[0], 4, 0, true, true, ref h,
            new HashSet<MockBoneNode>(), steps, passThrough, ref trimmed, ref skipped, out builtDepth);

        bool reparentOk = steps.Count == 4 &&
            steps[0].Node == chain[0] && steps[0].ParentStepIndex == -1 &&
            steps[1].Node == chain[2] && steps[1].ParentStepIndex == 0 &&
            steps[2].Node == chain[3] && steps[2].ParentStepIndex == 1 &&
            steps[3].Node == chain[4] && steps[3].ParentStepIndex == 2 &&
            passThrough.Count == 1 && passThrough.Contains(chain[1]) &&
            skipped == 1 && builtDepth == 4;
        Check("u2-3a-intermediate-notroll-reparent", reparentOk,
            "pts=" + steps.Count + " skipped=" + skipped + " passThrough=" + passThrough.Count + " depth=" + builtDepth);

        // (b) _01 自身に実ウェイトがある場合はパススルーせずポイント化
        h.ReadableWeighted.Add(chain[1]);
        var stepsWeighted = new List<SkirtBuiltPointStep<MockBoneNode>>();
        var passThroughWeighted = new HashSet<MockBoneNode>();
        int trimmedW = 0;
        int skippedW = 0;
        int builtDepthW;
        SkirtChainBuildLogic.TraverseChainTree(
            chain[0], 4, 0, true, true, ref h,
            new HashSet<MockBoneNode>(), stepsWeighted, passThroughWeighted, ref trimmedW, ref skippedW, out builtDepthW);

        Check("u2-3b-intermediate-notroll-weighted-kept",
            stepsWeighted.Count == 5 && skippedW == 0 && passThroughWeighted.Count == 0 && builtDepthW == 5,
            "pts=" + stepsWeighted.Count + " skipped=" + skippedW + " depth=" + builtDepthW);
    }

    // ---- (u2)-4: ショートスカート回帰 -------------------------------------------------------
    private static void TestU2_4_ShortSkirtAutoTrimRegression()
    {
        var chain = CreateLinearChain(6); // _00 .. _05
        var h = new MockBoneHierarchy
        {
            Exclusions = new HashSet<MockBoneNode>(),
            NotRolls = new HashSet<MockBoneNode> { chain[2], chain[3], chain[4], chain[5] },
            ReadableWeighted = new HashSet<MockBoneNode> { chain[0], chain[1] },
            HasReadableWeightInfo = true
        };

        int maxAllowed = SkirtChainBuildLogic.ResolveChainMaxAllowedDepth(0, true, true, 1, 1);
        bool chainReadable = SkirtChainBuildLogic.ResolveChainHasReadableWeightInfo(true, true, 1, 1);

        var steps = new List<SkirtBuiltPointStep<MockBoneNode>>();
        var passThrough = new HashSet<MockBoneNode>();
        int trimmed = 0;
        int skipped = 0;
        int builtDepth;
        SkirtChainBuildLogic.TraverseChainTree(
            chain[0], maxAllowed, 0, true, chainReadable, ref h,
            new HashSet<MockBoneNode>(), steps, passThrough, ref trimmed, ref skipped, out builtDepth);

        Check("u2-4-short-skirt-auto-trim-depth3",
            maxAllowed == 2 && steps.Count == 3 && steps[2].Node == chain[2] &&
            builtDepth == 3 && trimmed == 3 && skipped == 0 && passThrough.Count == 0,
            "maxAllowed=" + maxAllowed + " pts=" + steps.Count + " trimmed=" + trimmed + " skipped=" + skipped);
    }

    // ---- (u2)-5: 手動 Max Depth 優先 --------------------------------------------------------
    private static void TestU2_5_ExplicitMaxDepthOverridesNotRolls()
    {
        var chain = CreateLinearChain(6); // _00 .. _05
        var h = new MockBoneHierarchy
        {
            Exclusions = new HashSet<MockBoneNode>(),
            // 中間 _01 と末端 _04, _05 の両方が NotRolls、かつウェイト非読み取り
            NotRolls = new HashSet<MockBoneNode> { chain[1], chain[4], chain[5] },
            ReadableWeighted = new HashSet<MockBoneNode>(),
            HasReadableWeightInfo = false
        };

        int maxAllowed = SkirtChainBuildLogic.ResolveChainMaxAllowedDepth(6, true, true, -1, -1);
        bool chainReadable = SkirtChainBuildLogic.ResolveChainHasReadableWeightInfo(false, true, -1, -1);

        var steps = new List<SkirtBuiltPointStep<MockBoneNode>>();
        var passThrough = new HashSet<MockBoneNode>();
        int trimmed = 0;
        int skipped = 0;
        int builtDepth;
        SkirtChainBuildLogic.TraverseChainTree(
            chain[0], maxAllowed, 6, true, chainReadable, ref h,
            new HashSet<MockBoneNode>(), steps, passThrough, ref trimmed, ref skipped, out builtDepth);

        Check("u2-5-explicit-max-depth-overrides-notrolls",
            maxAllowed == 5 && steps.Count == 6 && builtDepth == 6 &&
            trimmed == 0 && skipped == 0 && passThrough.Count == 0,
            "pts=" + steps.Count + " depth=" + builtDepth + " skipped=" + skipped);
    }

    // ---- (u2)-6: 系統 B / 非読み取りメッシュ保護（B1 回帰防止） ----------------------------
    private static void TestU2_6_SystemBAndUnreadableMeshGuard()
    {
        // (a) hasReadableWeightInfo=false（非読み取りメッシュ）+ 末端 _04,_05 が NotRolls
        var chainA = CreateLinearChain(6);
        var hA = new MockBoneHierarchy
        {
            Exclusions = new HashSet<MockBoneNode>(),
            NotRolls = new HashSet<MockBoneNode> { chainA[4], chainA[5] },
            ReadableWeighted = new HashSet<MockBoneNode>(),
            HasReadableWeightInfo = false
        };
        bool chainReadableA = SkirtChainBuildLogic.ResolveChainHasReadableWeightInfo(false, false, -1, -1);
        var stepsA = new List<SkirtBuiltPointStep<MockBoneNode>>();
        var passA = new HashSet<MockBoneNode>();
        int trimmedA = 0;
        int skippedA = 0;
        int depthA;
        SkirtChainBuildLogic.TraverseChainTree(
            chainA[0], int.MaxValue, 0, true, chainReadableA, ref hA,
            new HashSet<MockBoneNode>(), stepsA, passA, ref trimmedA, ref skippedA, out depthA);

        Check("u2-6a-unreadable-mesh-respects-tail-notrolls",
            !chainReadableA && stepsA.Count == 4 && depthA == 4 && skippedA == 2,
            "pts=" + stepsA.Count + " depth=" + depthA + " skipped=" + skippedA);

        // (b) hasReadableWeightInfo=true（同コンテナに別 SMR 有り）だが、当該 OpenSheet チェーンは deepest=-1
        var chainB = CreateLinearChain(6);
        var hB = new MockBoneHierarchy
        {
            Exclusions = new HashSet<MockBoneNode>(),
            NotRolls = new HashSet<MockBoneNode> { chainB[4], chainB[5] },
            ReadableWeighted = new HashSet<MockBoneNode>(), // 当該チェーンのボーンは含まれない
            HasReadableWeightInfo = true
        };
        bool useUniformB = SkirtChainBuildLogic.ShouldUseUniformGroupDepth(SkirtSlotKind.IndependentAccessory, false);
        bool chainReadableB = SkirtChainBuildLogic.ResolveChainHasReadableWeightInfo(true, useUniformB, -1, 4);
        var stepsB = new List<SkirtBuiltPointStep<MockBoneNode>>();
        var passB = new HashSet<MockBoneNode>();
        int trimmedB = 0;
        int skippedB = 0;
        int depthB;
        SkirtChainBuildLogic.TraverseChainTree(
            chainB[0], int.MaxValue, 0, true, chainReadableB, ref hB,
            new HashSet<MockBoneNode>(), stepsB, passB, ref trimmedB, ref skippedB, out depthB);

        Check("u2-6b-mixed-smr-unweighted-chain-respects-tail-notrolls",
            !useUniformB && !chainReadableB && stepsB.Count == 4 && depthB == 4 && skippedB == 2,
            "chainReadable=" + chainReadableB + " pts=" + stepsB.Count + " skipped=" + skippedB);
    }

    // ---- (u2)-7: AutoTrimUnweightedTail = false 展開 ---------------------------------------
    private static void TestU2_7_AutoTrimDisabledExpandsTailNotRolls()
    {
        // 末端 _04,_05 は展開され、中間 _01（無ウェイト・子 _02 は通常）はパススルー維持
        var chain = CreateLinearChain(6); // _00 .. _05
        var h = new MockBoneHierarchy
        {
            Exclusions = new HashSet<MockBoneNode>(),
            NotRolls = new HashSet<MockBoneNode> { chain[1], chain[4], chain[5] },
            ReadableWeighted = new HashSet<MockBoneNode> { chain[0], chain[2], chain[3] },
            HasReadableWeightInfo = true
        };

        int maxAllowed = SkirtChainBuildLogic.ResolveChainMaxAllowedDepth(0, false, true, 3, 3);
        var steps = new List<SkirtBuiltPointStep<MockBoneNode>>();
        var passThrough = new HashSet<MockBoneNode>();
        int trimmed = 0;
        int skipped = 0;
        int builtDepth;
        SkirtChainBuildLogic.TraverseChainTree(
            chain[0], maxAllowed, 0, false, false, ref h,
            new HashSet<MockBoneNode>(), steps, passThrough, ref trimmed, ref skipped, out builtDepth);

        bool ok = maxAllowed == int.MaxValue &&
            steps.Count == 5 && // _00, _02, _03, _04, _05
            steps[0].Node == chain[0] &&
            steps[1].Node == chain[2] && steps[1].ParentStepIndex == 0 &&
            steps[3].Node == chain[4] &&
            steps[4].Node == chain[5] &&
            skipped == 1 && passThrough.Count == 1 && passThrough.Contains(chain[1]) &&
            trimmed == 0 && builtDepth == 5;
        Check("u2-7-autotrim-false-expands-tail-keeps-intermediate-passthrough", ok,
            "pts=" + steps.Count + " skipped=" + skipped + " trimmed=" + trimmed + " depth=" + builtDepth);
    }

    // ---- (u2)-8: 統一深度（SharedBodySkirt / Ring）vs OpenSheet 個別深度 --------------------
    private static void TestU2_8_UniformRingDepthVsOpenSheetPerChainDepth()
    {
        int[] depths = { 4, 3, 3, -1 };
        int groupDeepest = SkirtChainBuildLogic.ComputeGroupDeepestWeightedDepth(depths);

        bool uniformShared = SkirtChainBuildLogic.ShouldUseUniformGroupDepth(SkirtSlotKind.SharedBodySkirt, false);
        bool uniformRingMod = SkirtChainBuildLogic.ShouldUseUniformGroupDepth(SkirtSlotKind.IndependentCloth, true);
        bool uniformOpenSheet = SkirtChainBuildLogic.ShouldUseUniformGroupDepth(SkirtSlotKind.IndependentAccessory, false);

        int sharedC0 = SkirtChainBuildLogic.ResolveChainMaxAllowedDepth(0, true, uniformShared, depths[0], groupDeepest);
        int sharedC1 = SkirtChainBuildLogic.ResolveChainMaxAllowedDepth(0, true, uniformShared, depths[1], groupDeepest);
        int sharedC3 = SkirtChainBuildLogic.ResolveChainMaxAllowedDepth(0, true, uniformShared, depths[3], groupDeepest);

        int openC0 = SkirtChainBuildLogic.ResolveChainMaxAllowedDepth(0, true, uniformOpenSheet, depths[0], groupDeepest);
        int openC1 = SkirtChainBuildLogic.ResolveChainMaxAllowedDepth(0, true, uniformOpenSheet, depths[1], groupDeepest);
        int openC3 = SkirtChainBuildLogic.ResolveChainMaxAllowedDepth(0, true, uniformOpenSheet, depths[3], groupDeepest);

        Check("u2-8-uniform-ring-vs-opensheet-depth",
            groupDeepest == 4 &&
            uniformShared && uniformRingMod && !uniformOpenSheet &&
            sharedC0 == 5 && sharedC1 == 5 && sharedC3 == 5 &&
            openC0 == 5 && openC1 == 4 && openC3 == int.MaxValue,
            "groupDeepest=" + groupDeepest + " shared=(" + sharedC0 + "," + sharedC1 + "," + sharedC3 + ") open=(" + openC0 + "," + openC1 + "," + openC3 + ")");
    }

    // ---- (u2)-9: クローン最小深度 ResolveMinCloneDepth 4 分岐 ------------------------------
    private static void TestU2_9_ResolveMinCloneDepth()
    {
        int explicitWins = SkirtChainBuildLogic.ResolveMinCloneDepth(6, false, 1);
        int autoTrimOff = SkirtChainBuildLogic.ResolveMinCloneDepth(0, false, 1);
        int uniformGroup = SkirtChainBuildLogic.ResolveMinCloneDepth(0, true, 4);
        int shortMin = SkirtChainBuildLogic.ResolveMinCloneDepth(0, true, 0);
        int noWeights = SkirtChainBuildLogic.ResolveMinCloneDepth(0, true, -1);

        Check("u2-9-resolve-min-clone-depth",
            explicitWins == 5 &&
            autoTrimOff == int.MaxValue &&
            uniformGroup == 5 &&
            shortMin == 1 &&
            noWeights == 0,
            "explicit=" + explicitWins + " trimOff=" + autoTrimOff + " uniform=" + uniformGroup + " short=" + shortMin + " none=" + noWeights);
    }
}
