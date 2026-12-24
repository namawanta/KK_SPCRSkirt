using System;
using System.Collections.Generic;
using SPCRSkirt.Core;

namespace SPCRSkirt.Deform
{
    internal enum ClusterCullMode { AllInfluences, DirectMixed, Exhaustive }

    // The adapter reads the same validated group weights, blend cache and matrices as PrepareGroupSkin.
    internal interface IClusterSource
    {
        CleanupBoneWeight Weights(int group);
        Vec3f LocalPoint(int group);
        Vec3f MixedWorldPoint(int group);
        void BoneAxes(int bone, out Vec3f x, out Vec3f y, out Vec3f z, out Vec3f translation);
        bool OverlapsCollider(Vec3f min, Vec3f max);
    }

    internal sealed partial class SkirtClusterBoundsLogic
    {
        private struct Cluster
        {
            public int GroupStart, GroupEnd, BoxStart, BoxEnd;
        }

        private struct BoneBox
        {
            public int Bone, Start, End;
            public Vec3f Min, Max;
        }

        private readonly ClusterCullMode _mode;
        private readonly Cluster[] _clusters;
        private readonly BoneBox[] _boxes;
        private readonly int[] _groups, _contributors, _mixedGroups;

        public int ClusterCount { get { return _clusters.Length; } }
        // Clusters rejected by the last MarkCandidates call (diagnostics).
        public int LastCulledClusterCount { get; private set; }

        private static void Add(Dictionary<int, List<int>> byBone, int bone, int group)
        {
            List<int> list;
            if (!byBone.TryGetValue(bone, out list))
                byBone.Add(bone, list = new List<int>());
            list.Add(group);
        }

        private static int Dominant(CleanupBoneWeight w)
        {
            int bone = w.BoneIndex0;
            float best = w.Weight0;
            if (w.Weight1 > best) { best = w.Weight1; bone = w.BoneIndex1; }
            if (w.Weight2 > best) { best = w.Weight2; bone = w.BoneIndex2; }
            return w.Weight3 > best ? w.BoneIndex3 : bone;
        }

        public SkirtClusterBoundsLogic(ClusterCullMode mode, IClusterSource source, bool[] movable)
        {
            _mode = mode;
            var clusters = new Dictionary<int, List<int>>();
            var mixed = new List<int>();
            for (int g = 0; g < movable.Length; g++)
            {
                if (!movable[g] || mode == ClusterCullMode.Exhaustive) continue;
                CleanupBoneWeight w = source.Weights(g);
                if (mode == ClusterCullMode.DirectMixed && (w.Weight1 > 0 || w.Weight2 > 0 || w.Weight3 > 0))
                    mixed.Add(g);
                else
                    Add(clusters, Dominant(w), g);
            }

            var groups = new List<int>();
            var contributors = new List<int>();
            var boxes = new List<BoneBox>();
            _clusters = new Cluster[clusters.Count];
            int c = 0;
            foreach (var cluster in clusters)
            {
                int start = groups.Count, firstBox = boxes.Count;
                groups.AddRange(cluster.Value);
                if (mode == ClusterCullMode.AllInfluences)
                {
                    // A: for each dominant cluster, each bone bounds just its positive contributors.
                    var byBone = new Dictionary<int, List<int>>();
                    foreach (int g in cluster.Value)
                    {
                        CleanupBoneWeight w = source.Weights(g);
                        if (w.Weight0 > 0) Add(byBone, w.BoneIndex0, g);
                        if (w.Weight1 > 0) Add(byBone, w.BoneIndex1, g);
                        if (w.Weight2 > 0) Add(byBone, w.BoneIndex2, g);
                        if (w.Weight3 > 0) Add(byBone, w.BoneIndex3, g);
                    }
                    foreach (var entry in byBone)
                    {
                        int from = contributors.Count;
                        contributors.AddRange(entry.Value);
                        boxes.Add(new BoneBox { Bone = entry.Key, Start = from, End = contributors.Count });
                    }
                }
                else
                {
                    boxes.Add(new BoneBox { Bone = cluster.Key, Start = start, End = groups.Count });
                }
                _clusters[c++] = new Cluster { GroupStart = start, GroupEnd = groups.Count,
                    BoxStart = firstBox, BoxEnd = boxes.Count };
            }
            _groups = groups.ToArray();
            _contributors = mode == ClusterCullMode.AllInfluences ? contributors.ToArray() : _groups;
            _boxes = boxes.ToArray();
            _mixedGroups = mixed.ToArray();
            Refit(source);
        }

        private static void Include(ref Vec3f min, ref Vec3f max, Vec3f p)
        {
            if (p.X < min.X) min.X = p.X;
            if (p.Y < min.Y) min.Y = p.Y;
            if (p.Z < min.Z) min.Z = p.Z;
            if (p.X > max.X) max.X = p.X;
            if (p.Y > max.Y) max.Y = p.Y;
            if (p.Z > max.Z) max.Z = p.Z;
        }

        // Called on construction and only when the blend cache is rebuilt thereafter.
        public void Refit(IClusterSource source)
        {
            for (int i = 0; i < _boxes.Length; i++)
            {
                BoneBox box = _boxes[i];
                box.Min = box.Max = source.LocalPoint(_contributors[box.Start]);
                for (int j = box.Start + 1; j < box.End; j++)
                    Include(ref box.Min, ref box.Max, source.LocalPoint(_contributors[j]));
                _boxes[i] = box;
            }
        }

        // Select the two extreme corners per axis. This is M*c +/- abs(linear(M))*e
        // in min/max form, with MultiplyPoint's float operation order and no center rounding.
        private static float Extreme(float x, float y, float z, float t, Vec3f lo, Vec3f hi)
        {
            return x * (x < 0 ? hi.X : lo.X) + y * (y < 0 ? hi.Y : lo.Y) +
                   z * (z < 0 ? hi.Z : lo.Z) + t;
        }

        private static void WorldBox(IClusterSource source, ref BoneBox box, out Vec3f min, out Vec3f max)
        {
            source.BoneAxes(box.Bone, out Vec3f x, out Vec3f y, out Vec3f z, out Vec3f t);
            min = new Vec3f(Extreme(x.X, y.X, z.X, t.X, box.Min, box.Max),
                            Extreme(x.Y, y.Y, z.Y, t.Y, box.Min, box.Max),
                            Extreme(x.Z, y.Z, z.Z, t.Z, box.Min, box.Max));
            max = new Vec3f(Extreme(x.X, y.X, z.X, t.X, box.Max, box.Min),
                            Extreme(x.Y, y.Y, z.Y, t.Y, box.Max, box.Min),
                            Extreme(x.Z, y.Z, z.Z, t.Z, box.Max, box.Min));
        }

        public static void Mark(bool[] active, int group, ref bool anyMarked)
        {
            if (!anyMarked)
            {
                Array.Clear(active, 0, active.Length);
                anyMarked = true;
            }
            active[group] = true;
        }

        public bool MarkCandidates(IClusterSource source, bool[] movable, bool[] active,
            int colliderCount, float margin)
        {
            bool marked = false;
            LastCulledClusterCount = 0;
            if (_mode == ClusterCullMode.Exhaustive)
            {
                // Bypass only the initial spatial rejection. Grab, residual and all later stages stay shared.
                for (int g = 0; g < movable.Length; g++)
                    if (movable[g]) Mark(active, g, ref marked);
                return marked;
            }
            if (colliderCount == 0)
            {
                LastCulledClusterCount = _clusters.Length;
                return false;
            }
            int culled = 0;
            Vec3f pad = new Vec3f(margin, margin, margin);
            for (int i = 0; i < _clusters.Length; i++)
            {
                Cluster c = _clusters[i];
                WorldBox(source, ref _boxes[c.BoxStart], out Vec3f min, out Vec3f max);
                // Normalized nonnegative LBS weights put every blended point inside this union's AABB.
                for (int b = c.BoxStart + 1; b < c.BoxEnd; b++)
                {
                    WorldBox(source, ref _boxes[b], out Vec3f lo, out Vec3f hi);
                    Include(ref min, ref max, lo);
                    Include(ref min, ref max, hi);
                }
                if (!source.OverlapsCollider(min - pad, max + pad))
                {
                    culled++;
                    continue;
                }
                for (int j = c.GroupStart; j < c.GroupEnd; j++)
                    Mark(active, _groups[j], ref marked);
            }
            for (int i = 0; i < _mixedGroups.Length; i++)
            {
                int g = _mixedGroups[i];
                Vec3f p = source.MixedWorldPoint(g);
                if (source.OverlapsCollider(p - pad, p + pad)) Mark(active, g, ref marked);
            }
            LastCulledClusterCount = culled;
            return marked;
        }
    }
}
