using System;
using SPCRSkirt.Core;
using UnityEngine;

namespace SPCRSkirt.Deform
{
    internal struct Mat3x4
    {
        public float M00, M01, M02, M03;
        public float M10, M11, M12, M13;
        public float M20, M21, M22, M23;

        public Mat3x4(Matrix4x4 m)
        {
            M00 = m.m00; M01 = m.m01; M02 = m.m02; M03 = m.m03;
            M10 = m.m10; M11 = m.m11; M12 = m.m12; M13 = m.m13;
            M20 = m.m20; M21 = m.m21; M22 = m.m22; M23 = m.m23;
        }

        public Vector3 MultiplyPoint(Vector3 p)
        {
            return new Vector3(
                M00 * p.x + M01 * p.y + M02 * p.z + M03,
                M10 * p.x + M11 * p.y + M12 * p.z + M13,
                M20 * p.x + M21 * p.y + M22 * p.z + M23);
        }

        public Vec3f AxisX { get { return new Vec3f(M00, M10, M20); } }
        public Vec3f AxisY { get { return new Vec3f(M01, M11, M21); } }
        public Vec3f AxisZ { get { return new Vec3f(M02, M12, M22); } }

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

        public bool StrictEquals(Mat3x4 o)
        {
            return M00 == o.M00 && M01 == o.M01 && M02 == o.M02 && M03 == o.M03
                && M10 == o.M10 && M11 == o.M11 && M12 == o.M12 && M13 == o.M13
                && M20 == o.M20 && M21 == o.M21 && M22 == o.M22 && M23 == o.M23;
        }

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
