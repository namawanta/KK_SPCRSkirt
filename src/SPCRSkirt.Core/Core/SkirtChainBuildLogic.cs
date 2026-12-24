using System;
using System.Collections.Generic;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// ボーン階層走査の抽象アダプタ（Unity 非依存 / .NET 3.5 互換）。
    /// Unity 側では <see cref="IsNull"/> で <c>UnityEngine.Object</c> の破棄済み判定を行うこと。
    /// </summary>
    public interface ISkirtBoneHierarchy<TNode>
    {
        /// <summary>ノードが null または破棄済みか。</summary>
        bool IsNull(TNode node);
        /// <summary>直下の子の数を返す。</summary>
        int GetChildCount(TNode node);
        /// <summary>指定インデックスの子を返す。</summary>
        TNode GetChild(TNode node, int index);
        /// <summary>走査対象から除外するノードか。</summary>
        bool IsExcluded(TNode node);
        /// <summary><c>m_notRolls</c> に含まれるノードか。</summary>
        bool IsNotRoll(TNode node);
        /// <summary>読み取り可能なメッシュ上で、このノード自身が実ウェイトを持つか。</summary>
        bool HasReadableBoneWeight(TNode node);
    }

    /// <summary>
    /// ポイントツリー走査結果の 1 ノード分（親ステップ索引と階層・ポイント深度を保持）。
    /// </summary>
    public struct SkirtBuiltPointStep<TNode>
    {
        /// <summary>このステップに対応するボーンノード。</summary>
        public TNode Node;
        /// <summary>親ポイントの <c>outputSteps</c> 内インデックス。ルート点は -1。</summary>
        public int ParentStepIndex;
        /// <summary>元の階層での直下の子の数（<c>OriginalChildren</c>）と、このポイントを親として実際に生成された子ポイントの数（<c>BuiltChildren</c>）。</summary>
        public int OriginalChildren, BuiltChildren;
        /// <summary>0 始まりの Transform 階層深度。</summary>
        public int HierarchyDepth;
        /// <summary>1 始まりの構築済みポイント深度（ルート = 1, 子 = 2, ...）。</summary>
        public int PointDepth;
    }

    /// <summary>元の階層と構築後のポイントツリーについて、子の数と分岐数を集計する診断用カウンタ。</summary>
    public struct SkirtBranchCounts
    {
        /// <summary>元の子の総数・元の分岐点数・構築後の子の総数・構築後の分岐点数（分岐点 = 子が 2 つ以上のノード）。</summary>
        public int OriginalChildren, OriginalBranches, BuiltChildren, BuiltBranches;

        /// <summary>1 ステップ分の子の数と分岐の有無を加算する。</summary>
        public void Add<TNode>(SkirtBuiltPointStep<TNode> step)
        {
            OriginalChildren += step.OriginalChildren;
            BuiltChildren += step.BuiltChildren;
            if (step.OriginalChildren > 1) ++OriginalBranches;
            if (step.BuiltChildren > 1) ++BuiltBranches;
        }
    }

    /// <summary>
    /// 末端 <c>m_notRolls</c> パススルー可否・グループ統一深度・クローン最小深度の純 C# 判定コア。
    /// Unity 非依存 / C# 7.3 / .NET 3.5 互換。オフラインテスト（セクション (u2)）対象。
    /// </summary>
    public static class SkirtChainBuildLogic
    {
        /// <summary>
        /// グループ統一深度（案 2A）を適用すべきか。
        /// 系統 A（<see cref="SkirtSlotKind.SharedBodySkirt"/>）および Ring（<paramref name="autoIsLoop"/> == true）のみ統一し、
        /// 非ループの OpenSheet はチェーン個別深度を維持する。
        /// </summary>
        public static bool ShouldUseUniformGroupDepth(SkirtSlotKind kind, bool autoIsLoop)
        {
            return kind == SkirtSlotKind.SharedBodySkirt || autoIsLoop;
        }

        /// <summary>
        /// グループ内全チェーンの最深ウェイト深度から最大値を求める。有効値（&gt;= 0）が無ければ -1。
        /// </summary>
        public static int ComputeGroupDeepestWeightedDepth(IList<int> chainDeepestDepths)
        {
            if (chainDeepestDepths == null || chainDeepestDepths.Count == 0) return -1;
            int maxDepth = -1;
            for (int i = 0; i < chainDeepestDepths.Count; i++)
            {
                int d = chainDeepestDepths[i];
                if (d > maxDepth) maxDepth = d;
            }
            return maxDepth;
        }

        /// <summary>
        /// チェーン 1 本の最大許容階層深度（0 始まり）を決定する。
        /// </summary>
        public static int ResolveChainMaxAllowedDepth(
            int effectiveMaxDepth,
            bool autoTrimUnweightedTail,
            bool useUniformGroupDepth,
            int chainDeepestDepth,
            int groupDeepestDepth)
        {
            if (effectiveMaxDepth >= 2)
            {
                return effectiveMaxDepth - 1;
            }
            if (!autoTrimUnweightedTail)
            {
                return int.MaxValue;
            }
            int deepest = useUniformGroupDepth ? groupDeepestDepth : chainDeepestDepth;
            if (deepest >= 0)
            {
                return Math.Max(1, deepest + 1);
            }
            return int.MaxValue;
        }

        /// <summary>
        /// 当該チェーンに「読み取り可能な実ウェイト情報」が存在するかを判定する（H1）。
        /// 非読み取りメッシュ（<c>smr.bones</c> フォールバック）や別 SMR 混在の無ウェイトチェーンでは false となる。
        /// </summary>
        public static bool ResolveChainHasReadableWeightInfo(
            bool hasReadableWeightInfo,
            bool useUniformGroupDepth,
            int chainReadableDeepestDepth,
            int groupReadableDeepestDepth)
        {
            if (!hasReadableWeightInfo) return false;
            int deepest = useUniformGroupDepth ? groupReadableDeepestDepth : chainReadableDeepestDepth;
            return deepest >= 0;
        }

        /// <summary>
        /// クローン分離経路（<c>DetachedSlotHandle.Create</c>）で最低限クローンすべき 0 始まり深度を決定する（D4 / H5）。
        /// </summary>
        public static int ResolveMinCloneDepth(
            int explicitMaxDepth,
            bool autoTrimUnweightedTail,
            int groupDeepestWeightedDepth)
        {
            if (explicitMaxDepth >= 2)
            {
                return explicitMaxDepth - 1;
            }
            if (!autoTrimUnweightedTail)
            {
                return int.MaxValue;
            }
            if (groupDeepestWeightedDepth >= 0)
            {
                return Math.Max(1, groupDeepestWeightedDepth + 1);
            }
            return 0;
        }

        /// <summary>
        /// <c>m_notRolls</c> に含まれるボーンをパススルー（ポイント非生成・子へ透過）すべきか判定する（案 1B 改）。
        /// </summary>
        public static bool ShouldPassThroughNotRoll(
            int effectiveMaxDepth,
            bool autoTrimUnweightedTail,
            bool chainHasReadableWeightInfo,
            bool hasBoneWeight,
            bool hasNonExcludedNonNotRollDescendant)
        {
            // 1. 手動 Max Depth 指定時は m_notRolls スキップよりユーザー指定を優先
            if (effectiveMaxDepth >= 2) return false;

            // 2. 対象ボーン自身が実ウェイトを持つ場合はスキップしない
            if (hasBoneWeight) return false;

            // 3(a) 中間パススルー条件 / 3(b) ウェイト未取得時の末端バニラ互換保護
            return hasNonExcludedNonNotRollDescendant || (!chainHasReadableWeightInfo && autoTrimUnweightedTail);
        }

        /// <summary>
        /// 静的フィルタ（<c>!IsExcluded &amp;&amp; !IsNotRoll</c>）のみを用いて、
        /// <paramref name="currentDepth"/> より深く <paramref name="maxAllowedDepth"/> 以内の範囲に
        /// 非除外かつ非 <c>NotRolls</c> な子孫ボーンが存在するか判定する（H2 / R2 厳守）。
        /// </summary>
        public static bool HasNonExcludedNonNotRollDescendant<TNode, THierarchy>(
            TNode node,
            int currentDepth,
            int maxAllowedDepth,
            ref THierarchy hierarchy)
            where THierarchy : ISkirtBoneHierarchy<TNode>
        {
            if (hierarchy.IsNull(node) || currentDepth >= maxAllowedDepth) return false;

            int childCount = hierarchy.GetChildCount(node);
            for (int i = 0; i < childCount; i++)
            {
                TNode child = hierarchy.GetChild(node, i);
                if (hierarchy.IsNull(child) || hierarchy.IsExcluded(child)) continue;
                if (!hierarchy.IsNotRoll(child)) return true;

                int childDepth = currentDepth + 1;
                if (childDepth < maxAllowedDepth &&
                    HasNonExcludedNonNotRollDescendant(child, childDepth, maxAllowedDepth, ref hierarchy))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 非除外サブツリーのノード数を数える（トリム件数カウント用）。
        /// </summary>
        public static int CountNonExcludedSubtree<TNode, THierarchy>(
            TNode node,
            ref THierarchy hierarchy)
            where THierarchy : ISkirtBoneHierarchy<TNode>
        {
            if (hierarchy.IsNull(node) || hierarchy.IsExcluded(node)) return 0;

            int count = 1;
            int childCount = hierarchy.GetChildCount(node);
            for (int i = 0; i < childCount; i++)
            {
                count += CountNonExcludedSubtree(hierarchy.GetChild(node, i), ref hierarchy);
            }
            return count;
        }

        /// <summary>
        /// チェーン根からポイントツリーを走査し、ポイント生成ステップ・実パススルー集合・トリム数・
        /// notRolls スキップ数・最大構築ポイント深度を算出する。
        /// </summary>
        public static void TraverseChainTree<TNode, THierarchy>(
            TNode root,
            int maxAllowedDepth,
            int effectiveMaxDepth,
            bool autoTrimUnweightedTail,
            bool chainHasReadableWeightInfo,
            ref THierarchy hierarchy,
            HashSet<TNode> visited,
            List<SkirtBuiltPointStep<TNode>> outputSteps,
            HashSet<TNode> actualPassThroughNodes,
            ref int trimmedCount,
            ref int notRollsSkippedCount,
            out int maxBuiltPointDepth)
            where THierarchy : ISkirtBoneHierarchy<TNode>
        {
            maxBuiltPointDepth = 0;
            TraverseRecursive(
                root,
                0,
                -1,
                0,
                maxAllowedDepth,
                effectiveMaxDepth,
                autoTrimUnweightedTail,
                chainHasReadableWeightInfo,
                ref hierarchy,
                visited,
                outputSteps,
                actualPassThroughNodes,
                ref trimmedCount,
                ref notRollsSkippedCount,
                ref maxBuiltPointDepth);
        }

        /// <summary>
        /// <see cref="TraverseChainTree"/> の再帰本体。
        /// 深度超過のサブツリーはトリム数へ計上して打ち切り、パススルー対象のノードはポイントを生成せず、親ポイントを引き継いだまま子へ進む。
        /// </summary>
        private static void TraverseRecursive<TNode, THierarchy>(
            TNode node,
            int depth,
            int parentStepIndex,
            int currentPointDepth,
            int maxAllowedDepth,
            int effectiveMaxDepth,
            bool autoTrimUnweightedTail,
            bool chainHasReadableWeightInfo,
            ref THierarchy hierarchy,
            HashSet<TNode> visited,
            List<SkirtBuiltPointStep<TNode>> outputSteps,
            HashSet<TNode> actualPassThroughNodes,
            ref int trimmedCount,
            ref int notRollsSkippedCount,
            ref int maxBuiltPointDepth)
            where THierarchy : ISkirtBoneHierarchy<TNode>
        {
            if (hierarchy.IsNull(node) || hierarchy.IsExcluded(node) || !visited.Add(node))
            {
                return;
            }

            if (depth > maxAllowedDepth)
            {
                trimmedCount += CountNonExcludedSubtree(node, ref hierarchy);
                return;
            }

            if (hierarchy.IsNotRoll(node))
            {
                bool hasWeight = hierarchy.HasReadableBoneWeight(node);
                bool hasNormalDesc = HasNonExcludedNonNotRollDescendant(node, depth, maxAllowedDepth, ref hierarchy);
                if (ShouldPassThroughNotRoll(
                    effectiveMaxDepth,
                    autoTrimUnweightedTail,
                    chainHasReadableWeightInfo,
                    hasWeight,
                    hasNormalDesc))
                {
                    notRollsSkippedCount++;
                    if (actualPassThroughNodes != null)
                    {
                        actualPassThroughNodes.Add(node);
                    }
                    int skippedChildCount = hierarchy.GetChildCount(node);
                    for (int i = 0; i < skippedChildCount; i++)
                    {
                        TraverseRecursive(
                            hierarchy.GetChild(node, i),
                            depth + 1,
                            parentStepIndex,
                            currentPointDepth,
                            maxAllowedDepth,
                            effectiveMaxDepth,
                            autoTrimUnweightedTail,
                            chainHasReadableWeightInfo,
                            ref hierarchy,
                            visited,
                            outputSteps,
                            actualPassThroughNodes,
                            ref trimmedCount,
                            ref notRollsSkippedCount,
                            ref maxBuiltPointDepth);
                    }
                    return;
                }
            }

            int stepIdx = outputSteps.Count;
            int nextPointDepth = currentPointDepth + 1;
            if (nextPointDepth > maxBuiltPointDepth)
            {
                maxBuiltPointDepth = nextPointDepth;
            }
            int childCount = hierarchy.GetChildCount(node);
            if (parentStepIndex >= 0)
            {
                // パススルーしたノードは親のインデックスを引き継ぐため、実際に生成された子だけを数える。
                var parent = outputSteps[parentStepIndex];
                ++parent.BuiltChildren;
                outputSteps[parentStepIndex] = parent;
            }
            outputSteps.Add(new SkirtBuiltPointStep<TNode>
            {
                Node = node,
                ParentStepIndex = parentStepIndex,
                OriginalChildren = childCount,
                HierarchyDepth = depth,
                PointDepth = nextPointDepth
            });

            for (int i = 0; i < childCount; i++)
            {
                TraverseRecursive(
                    hierarchy.GetChild(node, i),
                    depth + 1,
                    stepIdx,
                    nextPointDepth,
                    maxAllowedDepth,
                    effectiveMaxDepth,
                    autoTrimUnweightedTail,
                    chainHasReadableWeightInfo,
                    ref hierarchy,
                    visited,
                    outputSteps,
                    actualPassThroughNodes,
                    ref trimmedCount,
                    ref notRollsSkippedCount,
                    ref maxBuiltPointDepth);
            }
        }
    }
}
