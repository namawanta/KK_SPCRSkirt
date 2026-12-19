using System;
using System.Collections.Generic;
using SPCRSkirt.Deform;

namespace SPCRSkirt.Core
{
    public enum BoneCleanupRole
    {
        External = 0,
        FixedRoot = 1,
        Movable = 2
    }

    public struct CleanupBoneWeight
    {
        public int BoneIndex0;
        public int BoneIndex1;
        public int BoneIndex2;
        public int BoneIndex3;
        public float Weight0;
        public float Weight1;
        public float Weight2;
        public float Weight3;

        public int GetBoneIndex(int slot)
        {
            switch (slot) { case 0: return BoneIndex0; case 1: return BoneIndex1; case 2: return BoneIndex2; case 3: return BoneIndex3; default: throw new ArgumentOutOfRangeException("slot"); }
        }

        public float GetWeight(int slot)
        {
            switch (slot) { case 0: return Weight0; case 1: return Weight1; case 2: return Weight2; case 3: return Weight3; default: throw new ArgumentOutOfRangeException("slot"); }
        }
    }

    public struct WeightCleanupStats
    {
        public int ModifiedCount;
        public int WeldGroupCount;
        public float MaxExternalDrop;
    }

    public static class SkirtWeightCleanupLogic
    {
        public const float PositionQuantum = 1e-5f;
        public const float WeldPositionEpsilonSq = 1e-10f;
        private const float ValidSumEpsilon = 1e-6f;
        private const float SlotZeroEpsilon = 1e-7f;
        private const float SoftMaskLow = 0.05f;
        private const float SoftMaskHigh = 0.35f;
        private const float DominantTieEpsilon = 1e-6f;

        private struct GroupDomAcc
        {
            public int Count;
            public int B0, B1, B2, B3, B4, B5, B6, B7;
            public float W0, W1, W2, W3, W4, W5, W6, W7;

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
        /// Depth-dependent power curve (v2.1): protects Depth 0 strictly at all strengths,
        /// keeps waist (Depth 1) gentle at low/mid strength while unlocking full 1.0 removal at strength=1.0.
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

        private static float ExtOf(BoneCleanupRole[] roles, int boneIndex, float weight)
        {
            if (weight <= 0f) return 0f;
            if (boneIndex < 0 || boneIndex >= roles.Length) return 0f;
            return roles[boneIndex] == BoneCleanupRole.External ? weight : 0f;
        }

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

        public static List<List<int>> BuildPositionWeld(Vec3f[] positions, Vec3f[] normals, out int[] representatives)
        {
            return BuildPositionWeldCore(positions, normals, true, out representatives);
        }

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

        private static int Quantize(float value)
        {
            return (int)Math.Max(-1048576.0, Math.Min(1048575.0, Math.Round(value / PositionQuantum)));
        }

        private static long PackKey(int x, int y, int z)
        {
            long ux = (long)(x + 1048576);
            long uy = (long)(y + 1048576);
            long uz = (long)(z + 1048576);
            return (ux << 42) | (uy << 21) | uz;
        }
    }
}
