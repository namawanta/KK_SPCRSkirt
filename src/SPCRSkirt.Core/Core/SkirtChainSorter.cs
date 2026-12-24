using System;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// チェーン根の 2D 投影（基準フレームローカル）からトポロジ判別・ソート・自動ループ判定を行う純 2D ロジック。
    /// Unity 非依存・.NET 3.5 互換。
    /// </summary>
    public static class SkirtChainSorter
    {
        /// <summary>チェーン根に広がりがあるとみなす、重心からの平均距離の下限（この値を超えると広がりあり）。</summary>
        public const float MinSpread = 0.01f;
        /// <summary>扁平率（短軸／長軸の標準偏差比）がこの値未満なら OpenSheet と判定する閾値。</summary>
        public const float OpenSheetFlatnessRatio = 0.25f;
        /// <summary>自動ループを許可する隣接チェーン間の最大角度差の上限（度、この値未満で許可）。</summary>
        public const float MaxLoopGapDegrees = 110f;
        /// <summary>自動ループを許可する最大角度差の、等間隔配置（360°／本数）に対する倍率の上限。</summary>
        public const float RelativeGapFactor = 1.6f;
        /// <summary>C1: 0° / 360° 継ぎ目近傍の浮動小数揺らぎ（±10^-8 m 等）でチェーン順が回転しないための許容角度（度）。</summary>
        public const float ZeroDegreeSeamEpsilonDegrees = 1e-3f;

        /// <summary>トポロジ判別とソートの結果。</summary>
        public sealed class Result
        {
            /// <summary>チェーン根の配置に <see cref="MinSpread"/> を超える広がりがあるか。</summary>
            public bool HasSpread;
            /// <summary>判別したトポロジ。入力が 0 本の場合は Unknown。</summary>
            public SkirtChainTopology Topology;
            /// <summary>リング状に閉じたチェーン列として自動ループを適用すべきか。</summary>
            public bool AutoLoop;
            /// <summary>隣接チェーン間の最大角度差（度）。</summary>
            public float MaxGapDegrees;   // Ring のみ有意
            /// <summary>扁平率（短軸／長軸の標準偏差比、0 に近いほど直線的）。</summary>
            public float FlatnessRatio;
            /// <summary>主軸の U 成分。</summary>
            public float AxisU;           // 主軸（決定論符号正規化済み）
            /// <summary>主軸の V 成分。</summary>
            public float AxisV;
            /// <summary>ソート後の並びを示す元インデックス列。</summary>
            public int[] Order;           // 昇順の元インデックス
            /// <summary>ソート後の並びに対応するキー列。</summary>
            public float[] Keys;          // Order に対応するソートキー（OpenSheet: 主軸投影 / Ring: 偏角 deg 0..360）
        }

        /// <summary>
        /// チェーン根の 2D 座標からトポロジを判別し、並び順と自動ループの可否を求める。
        /// 4 本未満または扁平な配置は OpenSheet として主軸投影順に、それ以外は Ring として重心まわりの偏角順に並べる。
        /// </summary>
        /// <param name="u">各チェーン根の U 座標。</param>
        /// <param name="v">各チェーン根の V 座標（<paramref name="u"/> と長さが異なる場合は短い方に合わせる）。</param>
        public static Result Sort(float[] u, float[] v)
        {
            var res = new Result();
            int n = (u == null || v == null) ? 0 : Math.Min(u.Length, v.Length);
            res.Order = new int[n];
            res.Keys = new float[n];
            for (int i = 0; i < n; i++) res.Order[i] = i;
            res.Topology = SkirtChainTopology.Unknown;
            if (n == 0) return res;

            double cu = 0.0, cv = 0.0;
            for (int i = 0; i < n; i++)
            {
                cu += u[i];
                cv += v[i];
            }
            cu /= n;
            cv /= n;

            double suu = 0.0, svv = 0.0, suv = 0.0, distSum = 0.0;
            for (int i = 0; i < n; i++)
            {
                double du = u[i] - cu;
                double dv = v[i] - cv;
                suu += du * du;
                svv += dv * dv;
                suv += du * dv;
                distSum += Math.Sqrt(du * du + dv * dv);
            }
            suu /= n;
            svv /= n;
            suv /= n;

            res.HasSpread = (distSum / n) > MinSpread;

            // 2x2 共分散行列の固有値
            double tr = suu + svv;
            double det = suu * svv - suv * suv;
            double disc = Math.Sqrt(Math.Max(0.0, tr * tr * 0.25 - det));
            double lMax = tr * 0.5 + disc;
            double lMin = tr * 0.5 - disc;
            double ratio = Math.Sqrt(Math.Max(0.0, lMin) / Math.Max(lMax, 1e-12));
            res.FlatnessRatio = (float)ratio;

            // 主軸固有ベクトル（縮退分岐）
            double eu, ev;
            if (Math.Abs(suv) < 1e-8 * Math.Max(lMax, 1e-8))
            {
                if (suu >= svv)
                {
                    eu = 1.0;
                    ev = 0.0;
                }
                else
                {
                    eu = 0.0;
                    ev = 1.0;
                }
            }
            else
            {
                eu = suv;
                ev = lMax - suu;
                double len = Math.Sqrt(eu * eu + ev * ev);
                if (len < 1e-20)
                {
                    eu = 1.0;
                    ev = 0.0;
                }
                else
                {
                    eu /= len;
                    ev /= len;
                }
            }
            if (eu < 0.0 || (Math.Abs(eu) < 1e-6 && ev < 0.0))
            {
                eu = -eu;
                ev = -ev;
            }
            res.AxisU = (float)eu;
            res.AxisV = (float)ev;

            var keys = new double[n];
            bool openSheet = n < 4 || ratio < OpenSheetFlatnessRatio;

            if (openSheet)
            {
                res.Topology = SkirtChainTopology.OpenSheet;
                res.AutoLoop = false;
                for (int i = 0; i < n; i++)
                {
                    keys[i] = (u[i] - cu) * eu + (v[i] - cv) * ev;
                }
            }
            else
            {
                res.Topology = SkirtChainTopology.Ring;
                for (int i = 0; i < n; i++)
                {
                    double a = Math.Atan2(v[i] - cv, u[i] - cu) * (180.0 / Math.PI);
                    if (a < 0.0) a += 360.0;
                    if (a <= ZeroDegreeSeamEpsilonDegrees || a >= 360.0 - ZeroDegreeSeamEpsilonDegrees)
                    {
                        a = 0.0;
                    }
                    keys[i] = a;
                }
            }

            // 安定挿入ソート（Array.Sort は不安定）
            for (int i = 1; i < n; i++)
            {
                int idx = res.Order[i];
                double k = keys[idx];
                int j = i - 1;
                while (j >= 0 && keys[res.Order[j]] > k)
                {
                    res.Order[j + 1] = res.Order[j];
                    j--;
                }
                res.Order[j + 1] = idx;
            }
            for (int i = 0; i < n; i++) res.Keys[i] = (float)keys[res.Order[i]];

            if (res.Topology == SkirtChainTopology.Ring)
            {
                double maxGap = 0.0;
                for (int i = 0; i < n; i++)
                {
                    double cur = keys[res.Order[i]];
                    double next = (i == n - 1) ? keys[res.Order[0]] + 360.0 : keys[res.Order[i + 1]];
                    double gap = next - cur;
                    if (gap > maxGap) maxGap = gap;
                }
                res.MaxGapDegrees = (float)maxGap;
                res.AutoLoop = maxGap <= RelativeGapFactor * (360.0 / n) && maxGap < MaxLoopGapDegrees;
            }

            return res;
        }
    }
}
