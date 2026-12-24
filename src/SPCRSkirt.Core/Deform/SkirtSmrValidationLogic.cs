using SPCRSkirt.Core;

namespace SPCRSkirt.Deform
{
    /// <summary>SMR のポーズ・メッシュ・ボーンウェイトの検証と正規化。</summary>
    public static class SkirtSmrValidationLogic
    {
        /// <summary>有限値（NaN / Infinity でない）か。</summary>
        public static bool Finite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }

        /// <summary>ボーン数が 1 以上でバインドポーズ数と一致し、行列がすべて有限値か。</summary>
        public static bool ValidatePose(int bones, int poses, bool finite)
        {
            return bones > 0 && bones == poses && finite;
        }

        /// <summary>
        /// 第 2 層（L2）で扱えるメッシュ構成か。
        /// 頂点数は 3..65535 とし、位置・法線・ウェイトの数が頂点数と一致し、三角形の番号がすべて範囲内であることを確認する。
        /// </summary>
        public static bool ValidateForLayer2(int vertices, int positions, int normals, int weights, int[] triangles)
        {
            if (vertices < 3 || vertices > 65535 || positions != vertices || normals != vertices ||
                weights != vertices || triangles == null || triangles.Length == 0 || triangles.Length % 3 != 0)
                return false;
            for (int i = 0; i < triangles.Length; i++)
                if ((uint)triangles[i] >= (uint)vertices) return false;
            return true;
        }

        /// <summary>1 スロット分のウェイトを検証し、問題があれば理由を返す。重み 0 のスロットはボーン番号を検査しない。</summary>
        private static string Slot(int index, float value, bool[] live)
        {
            if (!Finite(value)) return "non-finite-weight";
            if (value < 0f) return "negative-weight";
            if (value == 0f) return null;
            if ((uint)index >= (uint)live.Length) return "invalid-positive-bone-index";
            return live[index] ? null : "null-positive-bone";
        }

        /// <summary>
        /// 1 頂点分のボーンウェイトを検証する。
        /// </summary>
        /// <param name="w">検証するウェイト。</param>
        /// <param name="live">ボーン番号ごとに、ボーンが存在するか。</param>
        /// <param name="strict">true の場合は、合計が正の有限値であることも要求する。</param>
        /// <returns>問題の理由を表す識別文字列。正常なら null。</returns>
        public static string ValidateWeight(CleanupBoneWeight w, bool[] live, bool strict)
        {
            string error = Slot(w.BoneIndex0, w.Weight0, live) ?? Slot(w.BoneIndex1, w.Weight1, live)
                ?? Slot(w.BoneIndex2, w.Weight2, live) ?? Slot(w.BoneIndex3, w.Weight3, live);
            if (error != null || !strict) return error;
            double sum = Sum(w);
            return sum <= 1e-6 || double.IsNaN(sum) || double.IsInfinity(sum) ? "zero-or-tiny-weight-sum" : null;
        }

        /// <summary>Weight Cleanup の出力を適用前に検証する。頂点数の不一致か、最初に見つかった不正ウェイトの理由を返し、正常なら null を返す。</summary>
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

        /// <summary>4 スロットの重みの合計を倍精度で求める。</summary>
        private static double Sum(CleanupBoneWeight w)
        {
            return (double)w.Weight0 + w.Weight1 + w.Weight2 + w.Weight3;
        }

        /// <summary>
        /// 検証済みのウェイトを合計 1 へ正規化する。
        /// 除算後に正の値を持つスロットだけを前へ詰める。<c>float</c> でアンダーフローして 0 になった値も除く。
        /// </summary>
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

        /// <summary>正の重みを次の空きスロットへ追加する。最初の 1 件では、未使用スロットのボーン番号も同じ値で埋める。</summary>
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
