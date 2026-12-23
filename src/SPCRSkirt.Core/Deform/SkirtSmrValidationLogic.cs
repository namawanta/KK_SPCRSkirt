using SPCRSkirt.Core;

namespace SPCRSkirt.Deform
{
    public static class SkirtSmrValidationLogic
    {
        public static bool Finite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }

        public static bool ValidatePose(int bones, int poses, bool finite)
        {
            return bones > 0 && bones == poses && finite;
        }

        public static bool ValidateForLayer2(int vertices, int positions, int normals, int weights, int[] triangles)
        {
            if (vertices < 3 || vertices > 65535 || positions != vertices || normals != vertices ||
                weights != vertices || triangles == null || triangles.Length == 0 || triangles.Length % 3 != 0)
                return false;
            for (int i = 0; i < triangles.Length; i++)
                if ((uint)triangles[i] >= (uint)vertices) return false;
            return true;
        }

        private static string Slot(int index, float value, bool[] live)
        {
            if (!Finite(value)) return "non-finite-weight";
            if (value < 0f) return "negative-weight";
            if (value == 0f) return null;
            if ((uint)index >= (uint)live.Length) return "invalid-positive-bone-index";
            return live[index] ? null : "null-positive-bone";
        }

        public static string ValidateWeight(CleanupBoneWeight w, bool[] live, bool strict)
        {
            string error = Slot(w.BoneIndex0, w.Weight0, live) ?? Slot(w.BoneIndex1, w.Weight1, live)
                ?? Slot(w.BoneIndex2, w.Weight2, live) ?? Slot(w.BoneIndex3, w.Weight3, live);
            if (error != null || !strict) return error;
            double sum = Sum(w);
            return sum <= 1e-6 || double.IsNaN(sum) || double.IsInfinity(sum) ? "zero-or-tiny-weight-sum" : null;
        }

        public static string ValidateCleanupOutput(CleanupBoneWeight[] weights, int count, bool[] live)
        {
            if (weights == null || weights.Length != count) return "boneWeights-length-mismatch";
            for (int i = 0; i < count; i++)
            {
                string error = ValidateWeight(weights[i], live, true);
                if (error != null) return error;
            }
            return null;
        }

        private static double Sum(CleanupBoneWeight w)
        {
            return (double)w.Weight0 + w.Weight1 + w.Weight2 + w.Weight3;
        }

        // Compact positive slots after division, including values which underflow to float zero.
        public static CleanupBoneWeight NormalizeValidated(CleanupBoneWeight w)
        {
            double sum = Sum(w);
            var result = new CleanupBoneWeight();
            int count = 0;
            Add(ref result, ref count, w.BoneIndex0, (float)(w.Weight0 / sum));
            Add(ref result, ref count, w.BoneIndex1, (float)(w.Weight1 / sum));
            Add(ref result, ref count, w.BoneIndex2, (float)(w.Weight2 / sum));
            Add(ref result, ref count, w.BoneIndex3, (float)(w.Weight3 / sum));
            return result;
        }

        private static void Add(ref CleanupBoneWeight w, ref int count, int index, float weight)
        {
            if (weight <= 0f) return;
            switch (count++)
            {
                case 0:
                    w.BoneIndex0 = w.BoneIndex1 = w.BoneIndex2 = w.BoneIndex3 = index;
                    w.Weight0 = weight;
                    break;
                case 1: w.BoneIndex1 = index; w.Weight1 = weight; break;
                case 2: w.BoneIndex2 = index; w.Weight2 = weight; break;
                case 3: w.BoneIndex3 = index; w.Weight3 = weight; break;
            }
        }
    }
}
