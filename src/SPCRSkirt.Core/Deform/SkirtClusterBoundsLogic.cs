using System;
using System.Collections.Generic;
using SPCRSkirt.Core;

namespace SPCRSkirt.Deform
{
    /// <summary>
    /// クラスタ単位のカリング方式。
    /// <c>AllInfluences</c> = クラスタへ影響する全ボーンの境界箱の和集合で判定、
    /// <c>DirectMixed</c> = 単一ボーンのグループだけを境界箱で判定し、複数ボーンのグループは 1 点ずつ判定、
    /// <c>Exhaustive</c> = 空間判定を行わず可動グループをすべて候補とする。
    /// </summary>
    internal enum ClusterCullMode { AllInfluences, DirectMixed, Exhaustive }

    /// <summary>
    /// クラスタ境界の計算に必要なグループ・ボーン・コライダー情報の供給元。
    /// アダプタは PrepareGroupSkin と同じ検証済みグループウェイト・ブレンドキャッシュ・行列を読む。
    /// </summary>
    internal interface IClusterSource
    {
        /// <summary>グループの正規化済みボーンウェイト。</summary>
        CleanupBoneWeight Weights(int group);
        /// <summary>BlendShape 適用後、スキニング前のグループ代表点（メッシュローカル座標）。</summary>
        Vec3f LocalPoint(int group);
        /// <summary>スキニング後のグループ代表点（ワールド座標）。</summary>
        Vec3f MixedWorldPoint(int group);
        /// <summary>ボーンのスキニング行列を、3 軸と平行移動の列ベクトルで返す。</summary>
        void BoneAxes(int bone, out Vec3f x, out Vec3f y, out Vec3f z, out Vec3f translation);
        /// <summary>指定したワールド座標の AABB が、いずれかのコライダーの AABB と重なるか。</summary>
        bool OverlapsCollider(Vec3f min, Vec3f max);
    }

    /// <summary>
    /// 頂点グループを支配ボーンごとのクラスタにまとめ、コライダーに触れ得ないクラスタを境界箱で除外する。
    /// 境界箱はスキニング前のローカル座標で保持し、判定時にボーン行列でワールド座標へ変換する。
    /// </summary>
    internal sealed partial class SkirtClusterBoundsLogic
    {
        /// <summary>クラスタに属するグループの範囲と、判定に使う境界箱の範囲。</summary>
        private struct Cluster
        {
            /// <summary>グループ一覧と境界箱一覧における範囲（終端は含まない）。</summary>
            public int GroupStart, GroupEnd, BoxStart, BoxEnd;
        }

        /// <summary>1 本のボーンが影響するグループ代表点を囲むローカル境界箱と、その対象グループの範囲。</summary>
        private struct BoneBox
        {
            /// <summary>ボーン番号と、対象グループ一覧における範囲（終端は含まない）。</summary>
            public int Bone, Start, End;
            /// <summary>スキニング前のローカル座標での最小点と最大点。</summary>
            public Vec3f Min, Max;
        }

        private readonly ClusterCullMode _mode;
        private readonly Cluster[] _clusters;
        private readonly BoneBox[] _boxes;
        private readonly int[] _groups, _contributors, _mixedGroups;

        /// <summary>クラスタ数。</summary>
        public int ClusterCount { get { return _clusters.Length; } }
        /// <summary>直近の <see cref="MarkCandidates"/> で除外したクラスタ数（診断用）。</summary>
        public int LastCulledClusterCount { get; private set; }

        /// <summary>ボーン別のグループ一覧へ 1 件追加する。</summary>
        private static void Add(Dictionary<int, List<int>> byBone, int bone, int group)
        {
            List<int> list;
            if (!byBone.TryGetValue(bone, out list))
                byBone.Add(bone, list = new List<int>());
            list.Add(group);
        }

        /// <summary>最も重みの大きいボーン番号を返す。同値の場合は先のスロットを優先する。</summary>
        private static int Dominant(CleanupBoneWeight w)
        {
            int bone = w.BoneIndex0;
            float best = w.Weight0;
            if (w.Weight1 > best) { best = w.Weight1; bone = w.BoneIndex1; }
            if (w.Weight2 > best) { best = w.Weight2; bone = w.BoneIndex2; }
            return w.Weight3 > best ? w.BoneIndex3 : bone;
        }

        /// <summary>
        /// 可動グループをクラスタへ分類し、境界箱を構築する。
        /// </summary>
        /// <param name="mode">カリング方式。</param>
        /// <param name="source">グループとボーンの情報の供給元。</param>
        /// <param name="movable">グループごとの可動フラグ。固定グループは対象外とする。</param>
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
                    // A: 支配ボーンごとのクラスタ内で、各ボーンの境界箱は正の重みを持つグループだけを囲む。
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

        /// <summary>点を含むように境界箱を広げる。</summary>
        private static void Include(ref Vec3f min, ref Vec3f max, Vec3f p)
        {
            if (p.X < min.X) min.X = p.X;
            if (p.Y < min.Y) min.Y = p.Y;
            if (p.Z < min.Z) min.Z = p.Z;
            if (p.X > max.X) max.X = p.X;
            if (p.Y > max.Y) max.Y = p.Y;
            if (p.Z > max.Z) max.Z = p.Z;
        }

        /// <summary>ローカル境界箱を現在の代表点に合わせて再計算する。構築時と、以後はブレンドキャッシュの再構築時にだけ呼ばれる。</summary>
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

        /// <summary>
        /// 軸ごとに極値となる 2 つの角を選び、変換後の 1 成分の最小値または最大値を求める。
        /// <c>M*c +/- abs(linear(M))*e</c> を最小・最大の形で表したもので、MultiplyPoint と同じ
        /// 浮動小数点の演算順序を保ち、中心の計算による丸めも生じない。
        /// </summary>
        /// <param name="lo">最小値を求める場合は境界箱の最小点、最大値を求める場合は最大点。</param>
        /// <param name="hi"><paramref name="lo"/> と反対側の点。</param>
        private static float Extreme(float x, float y, float z, float t, Vec3f lo, Vec3f hi)
        {
            return x * (x < 0 ? hi.X : lo.X) + y * (y < 0 ? hi.Y : lo.Y) +
                   z * (z < 0 ? hi.Z : lo.Z) + t;
        }

        /// <summary>ローカル境界箱をボーン行列で変換し、ワールド座標の AABB を求める。</summary>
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

        /// <summary>グループを有効として記録する。フレーム内で最初の記録時にだけ、配列全体をクリアする。</summary>
        public static void Mark(bool[] active, int group, ref bool anyMarked)
        {
            if (!anyMarked)
            {
                Array.Clear(active, 0, active.Length);
                anyMarked = true;
            }
            active[group] = true;
        }

        /// <summary>
        /// コライダーに触れ得る可動グループを有効として記録する。
        /// </summary>
        /// <param name="source">グループ・ボーン・コライダー情報の供給元。</param>
        /// <param name="movable">グループごとの可動フラグ。<c>Exhaustive</c> でだけ参照する。</param>
        /// <param name="active">有効フラグの出力先。1 件も記録しない場合はクリアしない。</param>
        /// <param name="colliderCount">コライダー数。0 なら全クラスタを除外する（<c>Exhaustive</c> を除く）。</param>
        /// <param name="margin">境界箱を各方向へ広げる余白。</param>
        /// <returns>1 件以上のグループを有効にした場合は true。</returns>
        public bool MarkCandidates(IClusterSource source, bool[] movable, bool[] active,
            int colliderCount, float margin)
        {
            bool marked = false;
            LastCulledClusterCount = 0;
            if (_mode == ClusterCullMode.Exhaustive)
            {
                // 省略するのは最初の空間的な除外だけ。Grab・残留変位・以降の全段階は共通の処理を通る。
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
                // 正規化済みで非負の LBS ウェイトなら、ブレンド後の点は必ずこの和集合の AABB 内に収まる。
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
