using System;
using System.Collections.Generic;
using SPCRSkirt.Deform;

namespace SPCRSkirt.Core
{
    /// <summary>Weight Cleanup におけるボーンの役割。</summary>
    public enum BoneCleanupRole
    {
        /// <summary>スカート外の体側ボーン。ウェイトを減衰させる対象。</summary>
        External = 0,
        /// <summary>スカートの固定側として扱い、ウェイトを維持するボーン。</summary>
        FixedRoot = 1,
        /// <summary>物理で動くスカートのボーン。</summary>
        Movable = 2
    }

    /// <summary>1 頂点分のボーンウェイト（最大 4 影響）。Unity の <c>BoneWeight</c> に相当する。</summary>
    public struct CleanupBoneWeight
    {
        /// <summary>スロット 0 のボーン番号。</summary>
        public int BoneIndex0;
        /// <summary>スロット 1 のボーン番号。</summary>
        public int BoneIndex1;
        /// <summary>スロット 2 のボーン番号。</summary>
        public int BoneIndex2;
        /// <summary>スロット 3 のボーン番号。</summary>
        public int BoneIndex3;
        /// <summary>スロット 0 のウェイト。</summary>
        public float Weight0;
        /// <summary>スロット 1 のウェイト。</summary>
        public float Weight1;
        /// <summary>スロット 2 のウェイト。</summary>
        public float Weight2;
        /// <summary>スロット 3 のウェイト。</summary>
        public float Weight3;

        /// <summary>指定スロット（0..3）のボーン番号を返す。範囲外は例外を送出する。</summary>
        public int GetBoneIndex(int slot)
        {
            switch (slot) { case 0: return BoneIndex0; case 1: return BoneIndex1; case 2: return BoneIndex2; case 3: return BoneIndex3; default: throw new ArgumentOutOfRangeException("slot"); }
        }

        /// <summary>指定スロット（0..3）のウェイトを返す。範囲外は例外を送出する。</summary>
        public float GetWeight(int slot)
        {
            switch (slot) { case 0: return Weight0; case 1: return Weight1; case 2: return Weight2; case 3: return Weight3; default: throw new ArgumentOutOfRangeException("slot"); }
        }
    }

    /// <summary>Weight Cleanup の適用結果の統計。</summary>
    public struct WeightCleanupStats
    {
        /// <summary>ウェイトが変化した頂点数。</summary>
        public int ModifiedCount;
        /// <summary>同一位置とみなしてまとめた頂点グループ数。</summary>
        public int WeldGroupCount;
        /// <summary>1 頂点あたりの体側ウェイト減少量の最大値。</summary>
        public float MaxExternalDrop;
    }

    /// <summary>スカート頂点に混ざる体側ボーンのウェイトを減衰させ、再正規化する純 C# ロジック。</summary>
    public static class SkirtWeightCleanupLogic
    {
        /// <summary>同一位置の探索に使う格子の間隔。</summary>
        public const float PositionQuantum = 1e-5f;
        /// <summary>同一位置とみなす距離の 2 乗の上限。</summary>
        public const float WeldPositionEpsilonSq = 1e-10f;
        private const float ValidSumEpsilon = 1e-6f;
        private const float SlotZeroEpsilon = 1e-7f;
        private const float SoftMaskLow = 0.05f;
        private const float SoftMaskHigh = 0.35f;
        private const float DominantTieEpsilon = 1e-6f;

        /// <summary>頂点グループ内の可動ボーン別ウェイト合計。8 本までヒープ確保なしで保持する。</summary>
        private struct GroupDomAcc
        {
            /// <summary>保持中のボーン数。</summary>
            public int Count;
            /// <summary>保持中のボーン番号。</summary>
            public int B0, B1, B2, B3, B4, B5, B6, B7;
            /// <summary>ボーンごとのウェイト合計。</summary>
            public float W0, W1, W2, W3, W4, W5, W6, W7;

            /// <summary>ボーンのウェイトを加算する。9 本目の新しいボーンは追加できず false を返す。</summary>
            public bool TryAdd(int bone, float weight)
            {
                if (Count > 0 && B0 == bone) { W0 += weight; return true; }
                if (Count > 1 && B1 == bone) { W1 += weight; return true; }
                if (Count > 2 && B2 == bone) { W2 += weight; return true; }
                if (Count > 3 && B3 == bone) { W3 += weight; return true; }
                if (Count > 4 && B4 == bone) { W4 += weight; return true; }
                if (Count > 5 && B5 == bone) { W5 += weight; return true; }
                if (Count > 6 && B6 == bone) { W6 += weight; return true; }
                if (Count > 7 && B7 == bone) { W7 += weight; return true; }

                switch (Count)
                {
                    case 0: B0 = bone; W0 = weight; Count = 1; return true;
                    case 1: B1 = bone; W1 = weight; Count = 2; return true;
                    case 2: B2 = bone; W2 = weight; Count = 3; return true;
                    case 3: B3 = bone; W3 = weight; Count = 4; return true;
                    case 4: B4 = bone; W4 = weight; Count = 5; return true;
                    case 5: B5 = bone; W5 = weight; Count = 6; return true;
                    case 6: B6 = bone; W6 = weight; Count = 7; return true;
                    case 7: B7 = bone; W7 = weight; Count = 8; return true;
                    default: return false;
                }
            }

            /// <summary>保持中の合計を辞書へ書き出す（8 本を超えた場合の移行用）。</summary>
            public void CopyToDictionary(Dictionary<int, float> dict)
            {
                if (Count > 0) dict[B0] = W0;
                if (Count > 1) dict[B1] = W1;
                if (Count > 2) dict[B2] = W2;
                if (Count > 3) dict[B3] = W3;
                if (Count > 4) dict[B4] = W4;
                if (Count > 5) dict[B5] = W5;
                if (Count > 6) dict[B6] = W6;
                if (Count > 7) dict[B7] = W7;
            }

            /// <summary>ウェイト合計が最大のボーンを返す（保持数が 0 なら -1）。</summary>
            public int ResolveDominantBone(int[] boneDepths)
            {
                int domBone = -1;
                float domBest = 0f;
                int domDepth = int.MaxValue;
                if (Count > 0) ConsiderDominant(B0, W0, boneDepths, ref domBone, ref domBest, ref domDepth);
                if (Count > 1) ConsiderDominant(B1, W1, boneDepths, ref domBone, ref domBest, ref domDepth);
                if (Count > 2) ConsiderDominant(B2, W2, boneDepths, ref domBone, ref domBest, ref domDepth);
                if (Count > 3) ConsiderDominant(B3, W3, boneDepths, ref domBone, ref domBest, ref domDepth);
                if (Count > 4) ConsiderDominant(B4, W4, boneDepths, ref domBone, ref domBest, ref domDepth);
                if (Count > 5) ConsiderDominant(B5, W5, boneDepths, ref domBone, ref domBest, ref domDepth);
                if (Count > 6) ConsiderDominant(B6, W6, boneDepths, ref domBone, ref domBest, ref domDepth);
                if (Count > 7) ConsiderDominant(B7, W7, boneDepths, ref domBone, ref domBest, ref domDepth);
                return domBone;
            }
        }

        /// <summary>
        /// 支配ボーンの候補を比較して更新する。
        /// ウェイト合計が大きい方を選び、許容差内なら深度の浅い方、次に番号の小さい方を選ぶ。
        /// </summary>
        private static void ConsiderDominant(
            int bone, float weight, int[] boneDepths,
            ref int domBone, ref float domBest, ref int domDepth)
        {
            int depth = boneDepths != null && bone >= 0 && bone < boneDepths.Length ? boneDepths[bone] : -1;
            if (domBone < 0 || weight > domBest + DominantTieEpsilon)
            {
                domBone = bone;
                domBest = weight;
                domDepth = depth;
            }
            else if (Math.Abs(weight - domBest) <= DominantTieEpsilon)
            {
                if (depth < domDepth || (depth == domDepth && bone < domBone))
                {
                    domBone = bone;
                    domBest = weight;
                    domDepth = depth;
                }
            }
        }

        /// <summary>
        /// 深度に応じたべき乗カーブで実効強度を求める（v2.1）。
        /// Depth 0 はどの強度でも完全に保護する。腰（Depth 1）は低〜中強度では控えめに効かせ、strength=1.0 では 1.0 の完全除去を許可する。
        /// </summary>
        public static float EffectiveStrengthForDepth(float strength, int depth)
        {
            float s = Clamp01(strength);
            if (depth <= 0 || s <= 0f) return 0f;
            if (s >= 1f) return 1f;
            if (depth == 1) return (float)Math.Pow(s, 2.5);
            if (depth == 2) return (float)Math.Pow(s, 1.5);
            return s;
        }

        /// <summary>
        /// 体側ボーンのウェイトを減衰させ、各頂点の合計が 1 になるよう再正規化した配列を返す（入力配列は変更しない）。
        /// 継ぎ目が割れないよう、同一位置の頂点グループごとに同じ減衰率を使う。
        /// 減衰率は可動ボーンの平均ウェイトと、支配ボーンの深度から決まる。
        /// </summary>
        /// <param name="normals">頂点法線。null または頂点数と異なる場合は使わない。</param>
        /// <param name="roles">ボーン番号ごとの役割。</param>
        /// <param name="boneDepths">ボーン番号ごとのチェーン深度（可動でないボーンは負値）。</param>
        /// <param name="strength">全体の強度（0..1）。0 では元のウェイトをそのまま複製して返す。</param>
        /// <returns>処理後のウェイト。必須入力の不足や頂点数の不一致がある場合は <paramref name="original"/> 自体。</returns>
        public static CleanupBoneWeight[] Apply(
            Vec3f[] positions,
            Vec3f[] normals,
            CleanupBoneWeight[] original,
            BoneCleanupRole[] roles,
            int[] boneDepths,
            float strength,
            out WeightCleanupStats stats)
        {
            stats = default(WeightCleanupStats);
            if (original == null || roles == null || positions == null)
                return original;
            int vertexCount = original.Length;
            if (vertexCount == 0 || positions.Length != vertexCount)
                return original;
            if (normals != null && normals.Length != vertexCount)
                normals = null;
            int boneCount = roles.Length;

            var result = new CleanupBoneWeight[vertexCount];
            int[] groupOfVertex = new int[vertexCount];
            int[] unusedReps;
            var groups = BuildPositionWeldCore(positions, normals, false, out unusedReps);
            int groupCount = groups.Count;
            for (int g = 0; g < groupCount; g++)
                for (int i = 0; i < groups[g].Count; i++) groupOfVertex[groups[g][i]] = g;
            stats.WeldGroupCount = groupCount;

            float clampedStrength = Clamp01(strength);
            if (clampedStrength <= 0f)
            {
                Array.Copy(original, result, vertexCount);
                return result;
            }

            var groupAtten = new float[groupCount];
            var groupExtScale = new float[groupCount];
            var groupVertexCount = new int[groupCount];
            var groupWmovSum = new float[groupCount];
            var groupDomAcc = new GroupDomAcc[groupCount];
            Dictionary<int, float>[] groupDomOverflow = null;

            for (int g = 0; g < groupCount; g++)
            {
                groupAtten[g] = 0f;
                groupExtScale[g] = 1f;
            }

            for (int v = 0; v < vertexCount; v++)
            {
                result[v] = original[v];
                SanitizeSlots(ref result[v], boneCount);

                float sum = result[v].Weight0 + result[v].Weight1 + result[v].Weight2 + result[v].Weight3;
                if (sum <= ValidSumEpsilon)
                {
                    result[v] = original[v];
                    groupOfVertex[v] = -1;
                    continue;
                }

                int g = groupOfVertex[v];
                float wMov = 0f;
                for (int s = 0; s < 4; s++)
                {
                    int b = result[v].GetBoneIndex(s);
                    float w = result[v].GetWeight(s) / sum;
                    if (w <= 0f || roles[b] != BoneCleanupRole.Movable) continue;
                    wMov += w;
                    if (groupDomOverflow != null && groupDomOverflow[g] != null)
                    {
                        float old;
                        groupDomOverflow[g].TryGetValue(b, out old);
                        groupDomOverflow[g][b] = old + w;
                    }
                    else if (!groupDomAcc[g].TryAdd(b, w))
                    {
                        if (groupDomOverflow == null) groupDomOverflow = new Dictionary<int, float>[groupCount];
                        var dict = new Dictionary<int, float>(16);
                        groupDomAcc[g].CopyToDictionary(dict);
                        float old;
                        dict.TryGetValue(b, out old);
                        dict[b] = old + w;
                        groupDomOverflow[g] = dict;
                    }
                }
                groupWmovSum[g] += wMov;
                groupVertexCount[g]++;
            }

            for (int g = 0; g < groupCount; g++)
            {
                if (groupVertexCount[g] <= 0) continue;

                float wMovG = groupWmovSum[g] / groupVertexCount[g];
                int domBone;
                if (groupDomOverflow != null && groupDomOverflow[g] != null)
                {
                    domBone = -1;
                    float domBest = 0f;
                    int domDepth = int.MaxValue;
                    foreach (var entry in groupDomOverflow[g])
                    {
                        ConsiderDominant(entry.Key, entry.Value, boneDepths, ref domBone, ref domBest, ref domDepth);
                    }
                }
                else
                {
                    domBone = groupDomAcc[g].ResolveDominantBone(boneDepths);
                }

                int dG = domBone >= 0 && boneDepths != null && domBone < boneDepths.Length
                    ? boneDepths[domBone]
                    : -1;
                float effStrength = EffectiveStrengthForDepth(clampedStrength, dG);
                float atten = SmoothStep(SoftMaskLow, SoftMaskHigh, wMovG) * effStrength;
                groupAtten[g] = atten;
                groupExtScale[g] = 1f - atten;
            }

            for (int v = 0; v < vertexCount; v++)
            {
                int g = groupOfVertex[v];
                if (g < 0) continue;
                float atten = groupAtten[g];
                if (atten <= 1e-6f) { result[v] = original[v]; continue; }

                float sum = result[v].Weight0 + result[v].Weight1 + result[v].Weight2 + result[v].Weight3;
                if (sum <= ValidSumEpsilon) continue;

                float wn0 = result[v].Weight0 / sum;
                float wn1 = result[v].Weight1 / sum;
                float wn2 = result[v].Weight2 / sum;
                float wn3 = result[v].Weight3 / sum;
                float wExtBefore =
                    ExtOf(roles, result[v].BoneIndex0, wn0) +
                    ExtOf(roles, result[v].BoneIndex1, wn1) +
                    ExtOf(roles, result[v].BoneIndex2, wn2) +
                    ExtOf(roles, result[v].BoneIndex3, wn3);
                if (wExtBefore <= 1e-6f) { result[v] = original[v]; continue; }

                float extScale = groupExtScale[g];
                float w0 = Slot(roles, result[v].BoneIndex0, wn0, extScale, out int b0);
                float w1 = Slot(roles, result[v].BoneIndex1, wn1, extScale, out int b1);
                float w2 = Slot(roles, result[v].BoneIndex2, wn2, extScale, out int b2);
                float w3 = Slot(roles, result[v].BoneIndex3, wn3, extScale, out int b3);

                float denom = w0 + w1 + w2 + w3;
                if (denom <= ValidSumEpsilon) { result[v] = original[v]; continue; }

                result[v].Weight0 = w0 / denom;
                result[v].Weight1 = w1 / denom;
                result[v].Weight2 = w2 / denom;
                result[v].Weight3 = w3 / denom;
                result[v].BoneIndex0 = b0;
                result[v].BoneIndex1 = b1;
                result[v].BoneIndex2 = b2;
                result[v].BoneIndex3 = b3;

                float wExtAfter =
                    ExtOf(roles, result[v].BoneIndex0, result[v].Weight0) +
                    ExtOf(roles, result[v].BoneIndex1, result[v].Weight1) +
                    ExtOf(roles, result[v].BoneIndex2, result[v].Weight2) +
                    ExtOf(roles, result[v].BoneIndex3, result[v].Weight3);
                float drop = wExtBefore - wExtAfter;
                if (drop > stats.MaxExternalDrop) stats.MaxExternalDrop = drop;
                if (WeightDiffers(original[v], result[v])) stats.ModifiedCount++;
            }

            return result;
        }

        /// <summary>体側ボーンの場合だけウェイトを返す。</summary>
        private static float ExtOf(BoneCleanupRole[] roles, int boneIndex, float weight)
        {
            if (weight <= 0f) return 0f;
            if (boneIndex < 0 || boneIndex >= roles.Length) return 0f;
            return roles[boneIndex] == BoneCleanupRole.External ? weight : 0f;
        }

        /// <summary>体側ボーンのウェイトに減衰率を適用する。ほぼ 0 になったスロットは、番号とウェイトを 0 にする。</summary>
        private static float Slot(
            BoneCleanupRole[] roles, int boneIndex, float wn, float extScale, out int outIndex)
        {
            float w = wn;
            if (boneIndex >= 0 && boneIndex < roles.Length && roles[boneIndex] == BoneCleanupRole.External)
            {
                w = wn * extScale;
            }
            if (w <= SlotZeroEpsilon)
            {
                w = 0f;
                outIndex = 0;
            }
            else
            {
                outIndex = boneIndex >= 0 ? boneIndex : 0;
            }
            return w;
        }

        private static void SanitizeSlots(ref CleanupBoneWeight w, int boneCount)
        {
            SanitizeSlot(ref w.BoneIndex0, ref w.Weight0, boneCount);
            SanitizeSlot(ref w.BoneIndex1, ref w.Weight1, boneCount);
            SanitizeSlot(ref w.BoneIndex2, ref w.Weight2, boneCount);
            SanitizeSlot(ref w.BoneIndex3, ref w.Weight3, boneCount);
        }

        private static void SanitizeSlot(ref int boneIndex, ref float weight, int boneCount)
        {
            if (boneIndex < 0 || boneIndex >= boneCount || !IsFinite(weight) || weight <= 0f)
            {
                weight = 0f;
                boneIndex = 0;
            }
        }

        private static bool WeightDiffers(CleanupBoneWeight a, CleanupBoneWeight b)
        {
            return a.BoneIndex0 != b.BoneIndex0 || a.BoneIndex1 != b.BoneIndex1 ||
                   a.BoneIndex2 != b.BoneIndex2 || a.BoneIndex3 != b.BoneIndex3 ||
                   a.Weight0 != b.Weight0 || a.Weight1 != b.Weight1 ||
                   a.Weight2 != b.Weight2 || a.Weight3 != b.Weight3;
        }

        private static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }

        private static float Clamp01(float v)
        {
            if (!IsFinite(v)) return 0f;
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        private static float SmoothStep(float low, float high, float x)
        {
            float t = Clamp01((x - low) / (high - low));
            return t * t * (3f - 2f * t);
        }

        /// <summary>同一位置の頂点をまとめ、グループごとの頂点番号一覧を返す。</summary>
        /// <param name="representatives">グループごとの代表頂点。法線があれば、頂点群の重心から見て最も外向きの頂点を選ぶ。</param>
        public static List<List<int>> BuildPositionWeld(Vec3f[] positions, Vec3f[] normals, out int[] representatives)
        {
            return BuildPositionWeldCore(positions, normals, true, out representatives);
        }

        /// <summary>
        /// 格子で近傍を絞り込み、許容距離内の頂点を同じグループにまとめる。
        /// 格子境界をまたぐ頂点も拾えるよう、隣接セルを含む 27 セルを調べる。
        /// </summary>
        private static List<List<int>> BuildPositionWeldCore(
            Vec3f[] positions, Vec3f[] normals, bool computeRepresentatives, out int[] representatives)
        {
            var cells = new Dictionary<long, List<int>>();
            var groups = new List<List<int>>();
            var repPositions = new List<Vec3f>();
            Vec3f centroid = Vec3f.Zero;
            for (int v = 0; v < positions.Length; v++)
            {
                Vec3f p = positions[v];
                if (computeRepresentatives) centroid += p;
                int x = Quantize(p.X), y = Quantize(p.Y), z = Quantize(p.Z);
                int found = -1;
                for (int dz = -1; dz <= 1 && found < 0; dz++)
                    for (int dy = -1; dy <= 1 && found < 0; dy++)
                        for (int dx = -1; dx <= 1 && found < 0; dx++)
                        {
                            List<int> list;
                            if (!cells.TryGetValue(PackKey(x + dx, y + dy, z + dz), out list)) continue;
                            for (int i = 0; i < list.Count; i++)
                                if ((repPositions[list[i]] - p).SqrMagnitude < WeldPositionEpsilonSq)
                                { found = list[i]; break; }
                        }
                if (found < 0)
                {
                    found = groups.Count;
                    groups.Add(new List<int>());
                    repPositions.Add(p);
                    long key = PackKey(x, y, z);
                    List<int> list;
                    if (!cells.TryGetValue(key, out list)) { list = new List<int>(); cells.Add(key, list); }
                    list.Add(found);
                }
                groups[found].Add(v);
            }

            if (!computeRepresentatives)
            {
                representatives = null;
                return groups;
            }

            if (positions.Length > 0) centroid /= positions.Length;
            representatives = new int[groups.Count];
            for (int g = 0; g < groups.Count; g++)
            {
                int rep = groups[g][0];
                if (normals != null && normals.Length == positions.Length)
                {
                    float best = Vec3f.Dot(normals[rep], positions[rep] - centroid);
                    for (int i = 1; i < groups[g].Count; i++)
                    {
                        int v = groups[g][i];
                        float score = Vec3f.Dot(normals[v], positions[v] - centroid);
                        if (score > best) { best = score; rep = v; }
                    }
                }
                representatives[g] = rep;
            }
            return groups;
        }

        /// <summary>座標を格子番号へ変換し、21 ビットに収まる範囲へ制限する。</summary>
        private static int Quantize(float value)
        {
            return (int)Math.Max(-1048576.0, Math.Min(1048575.0, Math.Round(value / PositionQuantum)));
        }

        /// <summary>3 軸の格子番号を 1 つの 64 ビットキーへまとめる。</summary>
        private static long PackKey(int x, int y, int z)
        {
            long ux = (long)(x + 1048576);
            long uy = (long)(y + 1048576);
            long uz = (long)(z + 1048576);
            return (ux << 42) | (uy << 21) | uz;
        }
    }
}
