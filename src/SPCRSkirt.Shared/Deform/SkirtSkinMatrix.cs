using System;
using SPCRSkirt.Core;
using UnityEngine;

namespace SPCRSkirt.Deform
{
    /// <summary>スキニング計算用の 3 行 4 列アフィン行列。<see cref="Matrix4x4"/> の最下行を省いて保持する。</summary>
    internal struct Mat3x4
    {
        /// <summary>1 行目の要素（X 成分の係数と平行移動）。</summary>
        public float M00, M01, M02, M03;
        /// <summary>2 行目の要素（Y 成分の係数と平行移動）。</summary>
        public float M10, M11, M12, M13;
        /// <summary>3 行目の要素（Z 成分の係数と平行移動）。</summary>
        public float M20, M21, M22, M23;

        /// <summary><see cref="Matrix4x4"/> の上 3 行を取り出して生成する。</summary>
        public Mat3x4(Matrix4x4 m)
        {
            M00 = m.m00; M01 = m.m01; M02 = m.m02; M03 = m.m03;
            M10 = m.m10; M11 = m.m11; M12 = m.m12; M13 = m.m13;
            M20 = m.m20; M21 = m.m21; M22 = m.m22; M23 = m.m23;
        }

        /// <summary>点を変換する（平行移動を含む）。</summary>
        public Vector3 MultiplyPoint(Vector3 p)
        {
            return new Vector3(
                M00 * p.x + M01 * p.y + M02 * p.z + M03,
                M10 * p.x + M11 * p.y + M12 * p.z + M13,
                M20 * p.x + M21 * p.y + M22 * p.z + M23);
        }

        /// <summary>1 列目（変換後の X 軸）。正規化していない。</summary>
        public Vec3f AxisX { get { return new Vec3f(M00, M10, M20); } }
        /// <summary>2 列目（変換後の Y 軸）。正規化していない。</summary>
        public Vec3f AxisY { get { return new Vec3f(M01, M11, M21); } }
        /// <summary>3 列目（変換後の Z 軸）。正規化していない。</summary>
        public Vec3f AxisZ { get { return new Vec3f(M02, M12, M22); } }

        /// <summary>3 本の軸のうち最も長い軸の長さ。最大の拡大率として使う。</summary>
        public float MaxColumnLength
        {
            get
            {
                float lx = M00 * M00 + M10 * M10 + M20 * M20;
                float ly = M01 * M01 + M11 * M11 + M21 * M21;
                float lz = M02 * M02 + M12 * M12 + M22 * M22;
                float m = lx > ly ? lx : ly;
                if (lz > m) m = lz;
                return (float)Math.Sqrt(m);
            }
        }

        /// <summary>全要素が許容誤差なしで等しいか。</summary>
        public bool StrictEquals(Mat3x4 o)
        {
            return M00 == o.M00 && M01 == o.M01 && M02 == o.M02 && M03 == o.M03
                && M10 == o.M10 && M11 == o.M11 && M12 == o.M12 && M13 == o.M13
                && M20 == o.M20 && M21 == o.M21 && M22 == o.M22 && M23 == o.M23;
        }

        /// <summary>使用中のボーンについて、現在の姿勢とバインド姿勢からスキニング行列を更新する。</summary>
        /// <param name="bones">SMR のボーン配列。</param>
        /// <param name="poses">ボーンごとのバインド姿勢。</param>
        /// <param name="used">更新対象のボーン番号。</param>
        /// <param name="matrices">更新先。ボーン番号を添字とする。</param>
        /// <returns>配列長の不一致、ボーンの消失、有限値でない行列のいずれかを検出した場合は false。途中まで更新した行列は元に戻さない。</returns>
        public static bool UpdateBoneMatrices(Transform[] bones, Matrix4x4[] poses, int[] used, Mat3x4[] matrices)
        {
            if (bones == null || bones.Length != poses.Length || poses.Length != matrices.Length) return false;
            for (int i = 0; i < used.Length; i++)
            {
                int b = used[i];
                Transform tr = bones[b];
                if (tr == null) return false;
                Matrix4x4 m = tr.localToWorldMatrix * poses[b];
                if (!SkirtSmrSnapshot.Finite(m)) return false;
                matrices[b] = new Mat3x4(m);
            }
            return true;
        }

        /// <summary>最大 4 本のボーン行列をウェイトで合成する。2 本目以降のウェイトがすべて 0 以下なら、1 本目の行列をそのまま返す。</summary>
        public static Mat3x4 GetGroupSkinMatrix(Mat3x4[] matrices, int b0, int b1, int b2, int b3,
            float w0, float w1, float w2, float w3)
        {
            if (w1 <= 0f && w2 <= 0f && w3 <= 0f)
            {
                return matrices[b0];
            }

            Mat3x4 m = default(Mat3x4);
            AddWeighted(ref m, matrices[b0], w0);
            if (w1 > 0f) AddWeighted(ref m, matrices[b1], w1);
            if (w2 > 0f) AddWeighted(ref m, matrices[b2], w2);
            if (w3 > 0f) AddWeighted(ref m, matrices[b3], w3);
            return m;
        }

        /// <summary>ボーン行列にウェイトを掛けて加算する。</summary>
        private static void AddWeighted(ref Mat3x4 m, Mat3x4 bone, float weight)
        {
            m.M00 += bone.M00 * weight;
            m.M01 += bone.M01 * weight;
            m.M02 += bone.M02 * weight;
            m.M03 += bone.M03 * weight;
            m.M10 += bone.M10 * weight;
            m.M11 += bone.M11 * weight;
            m.M12 += bone.M12 * weight;
            m.M13 += bone.M13 * weight;
            m.M20 += bone.M20 * weight;
            m.M21 += bone.M21 * weight;
            m.M22 += bone.M22 * weight;
            m.M23 += bone.M23 * weight;
        }
    }
}
