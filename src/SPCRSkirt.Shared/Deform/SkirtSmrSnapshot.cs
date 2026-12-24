using System.Collections.Generic;
using SPCRSkirt.Core;
using UnityEngine;

namespace SPCRSkirt.Deform
{
    /// <summary>
    /// 検証済みの SMR 入力データ一式。
    /// Unity の配列プロパティは取得のたびにコピーを返すため、1 回の処理につき検証済みのコピーを 1 組だけ保持する。
    /// ボーンの再割り当てをまたいで使い回してはならない。
    /// </summary>
    internal sealed class SkirtSmrSnapshot
    {
        /// <summary>読み取り元のメッシュ。</summary>
        public Mesh Mesh;
        /// <summary>SMR のボーン配列。</summary>
        public Transform[] Bones;
        /// <summary>ボーンごとのバインド姿勢。</summary>
        public Matrix4x4[] Bindposes;
        /// <summary>メッシュ空間の頂点座標と法線。</summary>
        public Vector3[] Vertices, Normals;
        /// <summary>接線。検証の対象外で、メッシュから読んだ値をそのまま保持する。</summary>
        public Vector4[] Tangents;
        /// <summary>正規化済みのボーンウェイト。</summary>
        public BoneWeight[] Weights;
        /// <summary>三角形の頂点番号。</summary>
        public int[] Triangles;
        /// <summary>ボーン番号ごとに、正のウェイトで参照されているか。</summary>
        public bool[] Used;

        /// <summary>行列の全要素が有限値か。</summary>
        public static bool Finite(Matrix4x4 m)
        {
            for (int i = 0; i < 16; i++)
                if (!SkirtSmrValidationLogic.Finite(m[i])) return false;
            return true;
        }

        private static bool Finite(Vector3 v)
        {
            return SkirtSmrValidationLogic.Finite(v.x) && SkirtSmrValidationLogic.Finite(v.y)
                && SkirtSmrValidationLogic.Finite(v.z);
        }

        /// <summary>ボーン数とバインド姿勢数が 1 以上で一致し、バインド姿勢がすべて有限値か。</summary>
        public static bool ValidPose(Transform[] bones, Matrix4x4[] poses)
        {
            if (bones == null || poses == null) return false;
            bool finite = true;
            for (int i = 0; i < poses.Length && finite; i++) finite = Finite(poses[i]);
            return SkirtSmrValidationLogic.ValidatePose(bones.Length, poses.Length, finite);
        }

        /// <summary>SMR のバインド姿勢をボーン別に <paramref name="target"/> へ追加する。登録済みのボーンは上書きせず、検証に通らない SMR は無視する。</summary>
        public static void CollectPose(SkinnedMeshRenderer smr, Dictionary<Transform, Matrix4x4> target)
        {
            try
            {
                if (smr == null || smr.sharedMesh == null) return;
                var bones = smr.bones;
                var poses = smr.sharedMesh.bindposes;
                if (!ValidPose(bones, poses)) return;
                for (int i = 0; i < bones.Length; i++)
                    if (bones[i] != null && !target.ContainsKey(bones[i])) target.Add(bones[i], poses[i]);
            }
            // 読み取りに失敗した SMR からは、姿勢を 1 件も採用しない。
            catch (System.Exception) { /* A failed SMR read supplies no pose. */ }
        }

        /// <summary>ボーン番号ごとに、ボーンが存在するかを返す。</summary>
        public static bool[] LiveBones(Transform[] bones)
        {
            var live = new bool[bones.Length];
            for (int i = 0; i < bones.Length; i++) live[i] = bones[i] != null;
            return live;
        }

        /// <summary>Unity のボーンウェイトを純 C# ロジック用の型へ変換する。</summary>
        public static CleanupBoneWeight ToCore(BoneWeight w)
        {
            return new CleanupBoneWeight {
                BoneIndex0 = w.boneIndex0, BoneIndex1 = w.boneIndex1, BoneIndex2 = w.boneIndex2, BoneIndex3 = w.boneIndex3,
                Weight0 = w.weight0, Weight1 = w.weight1, Weight2 = w.weight2, Weight3 = w.weight3 };
        }

        /// <summary>純 C# ロジック用のボーンウェイトを Unity の型へ変換する。</summary>
        public static BoneWeight ToUnity(CleanupBoneWeight w)
        {
            return new BoneWeight {
                boneIndex0 = w.BoneIndex0, boneIndex1 = w.BoneIndex1, boneIndex2 = w.BoneIndex2, boneIndex3 = w.BoneIndex3,
                weight0 = w.Weight0, weight1 = w.Weight1, weight2 = w.Weight2, weight3 = w.Weight3 };
        }

        /// <summary>ボーンの深度判定に使うボーン配列とウェイトを読み取る。</summary>
        /// <param name="smr">読み取り対象の SMR。</param>
        /// <param name="bones">SMR のボーン配列。</param>
        /// <param name="weights">
        /// 検証済みのウェイト。戻り値が true で null の場合は、メッシュが読み取り不可であることだけを意味する。
        /// 読み取れる配列が壊れていた場合は、null で成功とはせず false を返す。
        /// </param>
        /// <returns>ボーン配列を利用できる場合は true。</returns>
        public static bool TryReadDepth(SkinnedMeshRenderer smr, out Transform[] bones, out BoneWeight[] weights)
        {
            bones = null;
            weights = null;
            try
            {
                if (smr == null) return false;
                var mesh = smr.sharedMesh;
                bones = smr.bones;
                if (mesh == null || bones == null || bones.Length == 0) return false;
                if (!mesh.isReadable) return true;
                weights = mesh.boneWeights;
                if (weights == null || weights.Length == 0 || weights.Length != mesh.vertexCount) return false;
                var live = LiveBones(bones);
                for (int v = 0; v < weights.Length; v++)
                    if (SkirtSmrValidationLogic.ValidateWeight(ToCore(weights[v]), live, false) != null) return false;
                return true;
            }
            catch (System.Exception) { return false; }
        }

        /// <summary>
        /// 第 2 層（L2）の入力として、元のメッシュを検証したうえで変形元のメッシュを読み取る。
        /// 両者が同じメッシュなら読み取りは 1 回で済ませる。
        /// </summary>
        /// <param name="renderer">対象の SMR。</param>
        /// <param name="original">元のメッシュ。</param>
        /// <param name="source">変形元のメッシュ（元のメッシュ、または Weight Cleanup の複製）。</param>
        /// <param name="reason">失敗理由の識別文字列。成功時は空文字。</param>
        /// <returns><paramref name="source"/> の検証済みデータ。いずれかの検証に失敗した場合は null。</returns>
        public static SkirtSmrSnapshot ReadLayer2(SkinnedMeshRenderer renderer, Mesh original, Mesh source,
            out string reason)
        {
            var bones = renderer.bones;
            var snapshot = Read(original, bones, out reason);
            if (snapshot == null || ReferenceEquals(original, source)) return snapshot;
            return Read(source, bones, out reason);
        }

        /// <summary>
        /// メッシュの全属性を読み取って検証し、ウェイトを正規化したデータを返す。
        /// 頂点数が 3～65535 の範囲外、配列長の不一致、有限値でない値、不正なウェイトのいずれかがあれば null を返す。
        /// </summary>
        private static SkirtSmrSnapshot Read(Mesh mesh, Transform[] bones, out string reason)
        {
            reason = "invalid-mesh";
            if (mesh == null || !mesh.isReadable || mesh.vertexCount < 3 || mesh.vertexCount > 65535) return null;
            var poses = mesh.bindposes;
            if (!ValidPose(bones, poses)) return null;
            var positions = mesh.vertices;
            var normals = mesh.normals;
            var weights = mesh.boneWeights;
            var triangles = mesh.triangles;
            if (positions == null || normals == null || weights == null ||
                !SkirtSmrValidationLogic.ValidateForLayer2(mesh.vertexCount, positions.Length, normals.Length,
                    weights.Length, triangles)) return null;

            var live = LiveBones(bones);
            var used = new bool[bones.Length];
            for (int v = 0; v < positions.Length; v++)
            {
                if (!Finite(positions[v]) || !Finite(normals[v])) { reason = "non-finite-attributes"; return null; }
                var w = ToCore(weights[v]);
                reason = SkirtSmrValidationLogic.ValidateWeight(w, live, true);
                if (reason != null) return null;
                if (w.Weight0 > 0f) used[w.BoneIndex0] = true;
                if (w.Weight1 > 0f) used[w.BoneIndex1] = true;
                if (w.Weight2 > 0f) used[w.BoneIndex2] = true;
                if (w.Weight3 > 0f) used[w.BoneIndex3] = true;
                weights[v] = ToUnity(SkirtSmrValidationLogic.NormalizeValidated(w));
            }
            for (int i = 0; i < bones.Length; i++)
                if (used[i] && !Finite(bones[i].localToWorldMatrix * poses[i]))
                { reason = "non-finite-bone-matrix"; return null; }
            reason = string.Empty;
            return new SkirtSmrSnapshot { Mesh = mesh, Bones = bones, Bindposes = poses, Vertices = positions,
                Normals = normals, Tangents = mesh.tangents, Weights = weights, Triangles = triangles, Used = used };
        }
    }
}
