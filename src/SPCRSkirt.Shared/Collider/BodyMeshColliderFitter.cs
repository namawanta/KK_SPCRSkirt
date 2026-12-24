using System;
using System.Collections.Generic;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using UnityEngine;

namespace SPCRSkirt.Collider
{
    /// <summary>
    /// 体メッシュの頂点とボーンウェイトから、全身の部位別コライダー形状を求める。
    /// 部位ごとの頂点分布にカプセルや球を当てはめ、ホストボーン基準の形状仕様として返す。
    /// </summary>
    public static class BodyMeshColliderFitter
    {
        /// <summary>フィット済みの部位 1 件分の形状仕様。長さはフィット時のスケールで測った値。</summary>
        public class FittedColliderSpec
        {
            /// <summary>診断用の名前。</summary>
            public string Name;

            /// <summary>部位ビット（<see cref="BodyColliderPartMask"/>）。</summary>
            public BodyColliderPartMask Part;

            /// <summary>形状の基準になるボーン。</summary>
            public Transform HostBone;
            /// <summary>ホストボーンの位置と回転だけを基準にした中心（スケールは含まない）。</summary>
            public Vector3 LocalCenter;
            /// <summary>ホストボーンに対する回転。ローカル Y がカプセルの軸になる。</summary>
            public Quaternion LocalRotation;
            /// <summary>Head 側の半径。</summary>
            public float BaseRadius;
            /// <summary>Tail 側の半径。</summary>
            public float BaseTailRadius;
            /// <summary>両端の球の中心間の距離。球の場合は 0。</summary>
            public float BaseHeight;
            /// <summary>フィット時のホストボーンの平均スケール。以後のスケール変化を補正する基準に使う。</summary>
            public float FitHostScale;
            /// <summary>姿勢の急変（スナップ）を監視する対象に含めるか。</summary>
            public bool MonitorPoseSnap;
            /// <summary>フィットに使った頂点数。頂点を使わない形状では 0。</summary>
            public int SampledVertexCount;
        }

        /// <summary>
        /// 旧リージョン区分の派生カテゴリ。部位判定の唯一のソースは
        /// <see cref="BodyColliderPartMask"/> であり、ここは微調整パラメータ選択用のみ。
        /// </summary>
        public enum ColliderCategory
        {
            /// <summary>部位別の微調整カテゴリに該当しない部位。</summary>
            Other = 0,
            /// <summary>太ももとふくらはぎ。</summary>
            Thigh = 1,
            /// <summary>尻。</summary>
            Butt = 2,
            /// <summary>腰まわり（UpperWaist / Waist / Pelvis）。</summary>
            Waist = 3,
            /// <summary>床。</summary>
            Floor = 4
        }

        /// <summary>部位ビットから微調整カテゴリを決める（名前文字列判定は禁止）。</summary>
        public static ColliderCategory GetCategory(BodyColliderPartMask part)
        {
            switch (part)
            {
                case BodyColliderPartMask.Floor: return ColliderCategory.Floor;
                case BodyColliderPartMask.ThighL:
                case BodyColliderPartMask.ThighR:
                case BodyColliderPartMask.CalfL:
                case BodyColliderPartMask.CalfR: return ColliderCategory.Thigh;
                case BodyColliderPartMask.ButtL:
                case BodyColliderPartMask.ButtR: return ColliderCategory.Butt;
                case BodyColliderPartMask.UpperWaist:
                case BodyColliderPartMask.Waist:
                case BodyColliderPartMask.Pelvis: return ColliderCategory.Waist;
                default: return ColliderCategory.Other;
            }
        }

        /// <summary>
        /// ボーンが影響する体の領域。頂点を部位別に振り分けるための内部分類で、各値は同名の部位に対応する。
        /// <c>Head</c> はボーン名からは割り当てず、頭部は顔メッシュを使う専用の処理でフィットする。
        /// </summary>
        [Flags]
        private enum RegionMask
        {
            None = 0,
            ThighL = 1 << 0,
            ThighR = 1 << 1,
            CalfL = 1 << 2,
            CalfR = 1 << 3,
            ButtL = 1 << 4,
            ButtR = 1 << 5,
            Pelvis = 1 << 6,
            Waist = 1 << 7,
            UpperWaist = 1 << 8,
            ForearmL = 1 << 9,
            ForearmR = 1 << 10,
            HandL = 1 << 11,
            HandR = 1 << 12,
            ShoulderL = 1 << 13,
            ShoulderR = 1 << 14,
            UpperArmL = 1 << 15,
            UpperArmR = 1 << 16,
            BustL = 1 << 17,
            BustR = 1 << 18,
            Chest = 1 << 19,
            Neck = 1 << 20,
            Head = 1 << 21
        }

        /// <summary>内部の領域分類を、同名の部位ビットへ変換する。</summary>
        private static BodyColliderPartMask ToPartMask(RegionMask mask)
        {
            BodyColliderPartMask result = BodyColliderPartMask.None;
            if ((mask & RegionMask.ThighL) != 0) result |= BodyColliderPartMask.ThighL;
            if ((mask & RegionMask.ThighR) != 0) result |= BodyColliderPartMask.ThighR;
            if ((mask & RegionMask.CalfL) != 0) result |= BodyColliderPartMask.CalfL;
            if ((mask & RegionMask.CalfR) != 0) result |= BodyColliderPartMask.CalfR;
            if ((mask & RegionMask.ButtL) != 0) result |= BodyColliderPartMask.ButtL;
            if ((mask & RegionMask.ButtR) != 0) result |= BodyColliderPartMask.ButtR;
            if ((mask & RegionMask.Pelvis) != 0) result |= BodyColliderPartMask.Pelvis;
            if ((mask & RegionMask.Waist) != 0) result |= BodyColliderPartMask.Waist;
            if ((mask & RegionMask.UpperWaist) != 0) result |= BodyColliderPartMask.UpperWaist;
            if ((mask & RegionMask.ForearmL) != 0) result |= BodyColliderPartMask.ForearmL;
            if ((mask & RegionMask.ForearmR) != 0) result |= BodyColliderPartMask.ForearmR;
            if ((mask & RegionMask.HandL) != 0) result |= BodyColliderPartMask.HandL;
            if ((mask & RegionMask.HandR) != 0) result |= BodyColliderPartMask.HandR;
            if ((mask & RegionMask.ShoulderL) != 0) result |= BodyColliderPartMask.ShoulderL;
            if ((mask & RegionMask.ShoulderR) != 0) result |= BodyColliderPartMask.ShoulderR;
            if ((mask & RegionMask.UpperArmL) != 0) result |= BodyColliderPartMask.UpperArmL;
            if ((mask & RegionMask.UpperArmR) != 0) result |= BodyColliderPartMask.UpperArmR;
            if ((mask & RegionMask.BustL) != 0) result |= BodyColliderPartMask.BustL;
            if ((mask & RegionMask.BustR) != 0) result |= BodyColliderPartMask.BustR;
            if ((mask & RegionMask.Chest) != 0) result |= BodyColliderPartMask.Chest;
            if ((mask & RegionMask.Neck) != 0) result |= BodyColliderPartMask.Neck;
            if ((mask & RegionMask.Head) != 0) result |= BodyColliderPartMask.Head;
            return result;
        }

        /// <summary>3 軸のスケールの絶対値の平均を返す。下限は 0.001。</summary>
        public static float MeanAbsScale(Vector3 s)
        {
            return Mathf.Max(0.001f, (Mathf.Abs(s.x) + Mathf.Abs(s.y) + Mathf.Abs(s.z)) / 3f);
        }

        /// <summary>
        /// 部位別微調整パラメータを <see cref="BodyColliderPartMask"/> から引く（14 部位個別）。
        /// </summary>
        public static void GetPartScaleOffset(
            BodyColliderPartMask part,
            CharacterColliderConfig c,
            out float radiusScale,
            out float radiusOffset,
            out float lengthScale)
        {
            radiusScale = 1f;
            radiusOffset = 0f;
            lengthScale = 1f;
            if (c == null) return;

            var tuning = c.GetPartTuning(part, out _);
            if (tuning == null) return;
            radiusScale = tuning.RadiusScale;
            radiusOffset = tuning.RadiusOffset;
            lengthScale = tuning.LengthScale;
        }

        /// <summary>
        /// 部位別のローカル位置オフセットを返す（左右対称部位では左側の X を反転し、+X を常に外側へ統一）。
        /// </summary>
        public static Vector3 GetPartPositionOffset(BodyColliderPartMask part, CharacterColliderConfig c)
        {
            if (c == null) return Vector3.zero;
            var tuning = c.GetPartTuning(part, out bool mirrorLeftX);
            var dto = tuning != null ? tuning.PositionOffset : null;
            if (dto == null) return Vector3.zero;
            return new Vector3(mirrorLeftX ? -dto.X : dto.X, dto.Y, dto.Z);
        }

        /// <summary>
        /// フィット済み仕様からワールド空間のコライダー形状を算出する。
        /// 床（Floor）は半径 100m の球として固定。
        /// </summary>
        /// <param name="spec">フィット済みの形状仕様。</param>
        /// <param name="config">半径・長さ・位置の補正に使う設定。null なら補正しない。</param>
        /// <param name="center">ワールド空間の中心。</param>
        /// <param name="rotation">ワールド空間の回転。ローカル Y がカプセルの軸になる。</param>
        /// <param name="worldRadius">Head 側のワールド半径。</param>
        /// <param name="tailScale">Head 側の半径に対する Tail 側の半径の比率。</param>
        /// <param name="worldHeight">両端の球の中心間の距離。</param>
        public static void ComputeFittedGeometry(
            FittedColliderSpec spec,
            CharacterColliderConfig config,
            out Vector3 center,
            out Quaternion rotation,
            out float worldRadius,
            out float tailScale,
            out float worldHeight)
        {
            Transform host = spec.HostBone;
            if (spec.Part == BodyColliderPartMask.Floor)
            {
                center = host.position + host.rotation * spec.LocalCenter;
                rotation = host.rotation * spec.LocalRotation;
                worldRadius = 100f;
                tailScale = 1f;
                worldHeight = 0f;
                return;
            }

            float scaleRatio = MeanAbsScale(host.lossyScale) / Mathf.Max(0.001f, spec.FitHostScale);
            Vector3 posOffset = GetPartPositionOffset(spec.Part, config);
            center = host.position + host.rotation * (spec.LocalCenter * scaleRatio + posOffset);
            rotation = host.rotation * spec.LocalRotation;

            GetPartScaleOffset(spec.Part, config, out float partScale, out float partOffset, out float partLengthScale);

            float globalLenScale = config != null ? config.GlobalLengthScale : 1f;
            worldHeight = spec.BaseHeight * scaleRatio * Mathf.Max(0f, globalLenScale * partLengthScale);

            float globalScale = config != null ? config.GlobalRadiusScale : 1f;
            float globalOffset = config != null ? config.GlobalRadiusOffset : 0f;

            float effHeadR = Mathf.Max(0.0001f, spec.BaseRadius * scaleRatio * globalScale * partScale + globalOffset + partOffset);
            float effTailR = Mathf.Max(0.0001f, spec.BaseTailRadius * scaleRatio * globalScale * partScale + globalOffset + partOffset);

            worldRadius = effHeadR;
            tailScale = (worldHeight > 1e-5f) ? Mathf.Clamp(effTailR / effHeadR, 0.2f, 3.0f) : 1.0f;
        }

        /// <summary>
        /// 現在の姿勢でスキニングした体メッシュの頂点をウェイトで部位別に振り分け、各部位のコライダー形状を求める。
        /// 頂点やボーンが不足する部位は、結果に含めない。
        /// </summary>
        /// <param name="chaControl">対象のキャラ。</param>
        /// <param name="config">キャラの設定（現在の処理では未使用）。</param>
        /// <param name="diagnosticSummary">フィット結果、または失敗理由の診断用文字列。</param>
        /// <returns>フィットできた部位の形状仕様。体メッシュを読み取れない場合は空のリスト。</returns>
        public static List<FittedColliderSpec> FitFromBodyMesh(
            ChaControl chaControl,
            SPCRSkirtConfig config,
            out string diagnosticSummary)
        {
            var specs = new List<FittedColliderSpec>();
            if (chaControl == null)
            {
                diagnosticSummary = "BodyMesh fit failed: ChaControl is null.";
                return specs;
            }

            SkinnedMeshRenderer smr = FindBodySkinnedMeshRenderer(chaControl);
            if (smr == null)
            {
                diagnosticSummary = "BodyMesh fit failed: No readable body SkinnedMeshRenderer found.";
                return specs;
            }

            Mesh mesh = smr.sharedMesh;
            if (mesh == null || !mesh.isReadable)
            {
                diagnosticSummary = $"BodyMesh fit failed: Mesh '{(mesh != null ? mesh.name : "<null>")}' is null or not readable.";
                return specs;
            }

            Transform[] smrBones = smr.bones;
            if (smrBones == null || smrBones.Length == 0)
            {
                diagnosticSummary = "BodyMesh fit failed: SkinnedMeshRenderer.bones is empty.";
                return specs;
            }

            Vector3[] vertices = mesh.vertices;
            BoneWeight[] boneWeights = mesh.boneWeights;
            Matrix4x4[] bindposes = mesh.bindposes;

            if (vertices == null || vertices.Length == 0 ||
                boneWeights == null || boneWeights.Length != vertices.Length ||
                bindposes == null || bindposes.Length != smrBones.Length)
            {
                diagnosticSummary = $"BodyMesh fit failed: Invalid mesh skinning buffers (verts={vertices?.Length ?? 0}, weights={boneWeights?.Length ?? 0}, bindposes={bindposes?.Length ?? 0}, bones={smrBones.Length}).";
                return specs;
            }

            var boneMap = BuildBoneMap(chaControl.objBodyBone, smrBones);
            Transform thighL = FindBone(boneMap, "cf_j_thigh00_L", "cm_j_thigh00_L");
            Transform thighR = FindBone(boneMap, "cf_j_thigh00_R", "cm_j_thigh00_R");
            Transform kneeL = FindBone(boneMap, "cf_j_leg01_L", "cm_j_leg01_L");
            Transform kneeR = FindBone(boneMap, "cf_j_leg01_R", "cm_j_leg01_R");
            Transform ankleL = FindBone(boneMap, "cf_j_leg03_L", "cm_j_leg03_L", "cf_j_foot_L", "cm_j_foot_L");
            Transform ankleR = FindBone(boneMap, "cf_j_leg03_R", "cm_j_leg03_R", "cf_j_foot_R", "cm_j_foot_R");
            Transform waist02 = FindBone(boneMap, "cf_j_waist02", "cm_j_waist02");
            Transform waist01 = FindBone(boneMap, "cf_j_waist01", "cm_j_waist01");
            Transform spine01 = FindBone(boneMap, "cf_j_spine01", "cm_j_spine01");
            Transform root = FindBone(boneMap, "cf_j_root", "cm_j_root") ?? chaControl.transform;

            // ---- 上半身（全身拡張・Task 3） ----
            Transform neck = FindBone(boneMap, "cf_j_neck", "cm_j_neck");
            Transform head = FindBone(boneMap, "cf_j_head", "cm_j_head");
            Transform spine02 = FindBone(boneMap, "cf_j_spine02", "cm_j_spine02");
            Transform spine03 = FindBone(boneMap, "cf_j_spine03", "cm_j_spine03");
            Transform bustL = FindBone(boneMap, "cf_j_bust01_L", "cm_j_bust01_L");
            Transform bustR = FindBone(boneMap, "cf_j_bust01_R", "cm_j_bust01_R");
            Transform bnipL = FindBone(boneMap, "cf_j_bnip02_L", "cf_j_bnip01_L", "cf_j_bust03_L");
            Transform bnipR = FindBone(boneMap, "cf_j_bnip02_R", "cf_j_bnip01_R", "cf_j_bust03_R");
            Transform shoulderL = FindBone(boneMap, "cf_j_shoulder_L", "cm_j_shoulder_L");
            Transform shoulderR = FindBone(boneMap, "cf_j_shoulder_R", "cm_j_shoulder_R");
            Transform upperArmL = FindBone(boneMap, "cf_j_arm00_L", "cm_j_arm00_L");
            Transform upperArmR = FindBone(boneMap, "cf_j_arm00_R", "cm_j_arm00_R");
            Transform forearmL = FindBone(boneMap, "cf_j_forearm01_L", "cm_j_forearm01_L");
            Transform forearmR = FindBone(boneMap, "cf_j_forearm01_R", "cm_j_forearm01_R");
            Transform handL = FindBone(boneMap, "cf_j_hand_L", "cm_j_hand_L");
            Transform handR = FindBone(boneMap, "cf_j_hand_R", "cm_j_hand_R");

            var boneRegions = new RegionMask[smrBones.Length];
            var boneMatrices = new Matrix4x4[smrBones.Length];
            for (int b = 0; b < smrBones.Length; b++)
            {
                Transform bt = smrBones[b];
                if (bt != null)
                {
                    boneRegions[b] = ClassifyBoneRegion(bt.name);
                    boneMatrices[b] = bt.localToWorldMatrix * bindposes[b];
                }
                else
                {
                    boneRegions[b] = RegionMask.None;
                    boneMatrices[b] = Matrix4x4.identity;
                }
            }

            var thighLVerts = new List<Vector3>(1024);
            var thighRVerts = new List<Vector3>(1024);
            var calfLVerts = new List<Vector3>(1024);
            var calfRVerts = new List<Vector3>(1024);
            var buttLVerts = new List<Vector3>(512);
            var buttRVerts = new List<Vector3>(512);
            var pelvisVerts = new List<Vector3>(1024);
            var waistVerts = new List<Vector3>(1024);
            var upperWaistVerts = new List<Vector3>(1024);
            var forearmLVerts = new List<Vector3>(512);
            var forearmRVerts = new List<Vector3>(512);
            var handLVerts = new List<Vector3>(512);
            var handRVerts = new List<Vector3>(512);
            var shoulderLVerts = new List<Vector3>(512);
            var shoulderRVerts = new List<Vector3>(512);
            var upperArmLVerts = new List<Vector3>(512);
            var upperArmRVerts = new List<Vector3>(512);
            var bustLVerts = new List<Vector3>(512);
            var bustRVerts = new List<Vector3>(512);
            var chestVerts = new List<Vector3>(1024);
            var neckVerts = new List<Vector3>(512);

            for (int i = 0; i < vertices.Length; i++)
            {
                BoneWeight bw = boneWeights[i];

                float wThighL = 0f, wThighR = 0f;
                float wCalfL = 0f, wCalfR = 0f;
                float wButtL = 0f, wButtR = 0f;
                float wPelvis = 0f, wWaist = 0f, wUpperWaist = 0f;
                float wForearmL = 0f, wForearmR = 0f, wHandL = 0f, wHandR = 0f;
                float wShoulderL = 0f, wShoulderR = 0f, wUpperArmL = 0f, wUpperArmR = 0f;
                float wBustL = 0f, wBustR = 0f, wChest = 0f, wNeck = 0f;

                AccumulateWeight(bw.boneIndex0, bw.weight0, boneRegions, ref wThighL, ref wThighR, ref wCalfL, ref wCalfR, ref wButtL, ref wButtR, ref wPelvis, ref wWaist, ref wUpperWaist, ref wForearmL, ref wForearmR, ref wHandL, ref wHandR, ref wShoulderL, ref wShoulderR, ref wUpperArmL, ref wUpperArmR, ref wBustL, ref wBustR, ref wChest, ref wNeck);
                AccumulateWeight(bw.boneIndex1, bw.weight1, boneRegions, ref wThighL, ref wThighR, ref wCalfL, ref wCalfR, ref wButtL, ref wButtR, ref wPelvis, ref wWaist, ref wUpperWaist, ref wForearmL, ref wForearmR, ref wHandL, ref wHandR, ref wShoulderL, ref wShoulderR, ref wUpperArmL, ref wUpperArmR, ref wBustL, ref wBustR, ref wChest, ref wNeck);
                AccumulateWeight(bw.boneIndex2, bw.weight2, boneRegions, ref wThighL, ref wThighR, ref wCalfL, ref wCalfR, ref wButtL, ref wButtR, ref wPelvis, ref wWaist, ref wUpperWaist, ref wForearmL, ref wForearmR, ref wHandL, ref wHandR, ref wShoulderL, ref wShoulderR, ref wUpperArmL, ref wUpperArmR, ref wBustL, ref wBustR, ref wChest, ref wNeck);
                AccumulateWeight(bw.boneIndex3, bw.weight3, boneRegions, ref wThighL, ref wThighR, ref wCalfL, ref wCalfR, ref wButtL, ref wButtR, ref wPelvis, ref wWaist, ref wUpperWaist, ref wForearmL, ref wForearmR, ref wHandL, ref wHandR, ref wShoulderL, ref wShoulderR, ref wUpperArmL, ref wUpperArmR, ref wBustL, ref wBustR, ref wChest, ref wNeck);

                bool mThighL = wThighL >= 0.40f;
                bool mThighR = wThighR >= 0.40f;
                bool mCalfL = wCalfL >= 0.40f;
                bool mCalfR = wCalfR >= 0.40f;
                bool mButtL = wButtL >= 0.25f;
                bool mButtR = wButtR >= 0.25f;
                bool mPelvis = wPelvis >= 0.35f;
                bool mWaist = wWaist >= 0.35f;
                bool mUpperWaist = wUpperWaist >= 0.35f;
                bool mForearmL = wForearmL >= 0.40f;
                bool mForearmR = wForearmR >= 0.40f;
                bool mHandL = wHandL >= 0.35f;
                bool mHandR = wHandR >= 0.35f;
                bool mShoulderL = wShoulderL >= 0.35f;
                bool mShoulderR = wShoulderR >= 0.35f;
                bool mUpperArmL = wUpperArmL >= 0.40f;
                bool mUpperArmR = wUpperArmR >= 0.40f;
                bool mBustL = wBustL >= 0.30f;
                bool mBustR = wBustR >= 0.30f;
                bool mChest = wChest >= 0.35f;
                bool mNeck = wNeck >= 0.35f;

                if (!mThighL && !mThighR && !mCalfL && !mCalfR && !mButtL && !mButtR && !mPelvis && !mWaist && !mUpperWaist &&
                    !mForearmL && !mForearmR && !mHandL && !mHandR &&
                    !mShoulderL && !mShoulderR && !mUpperArmL && !mUpperArmR &&
                    !mBustL && !mBustR && !mChest && !mNeck)
                {
                    continue;
                }

                Vector3 v = vertices[i];
                Vector3 worldPos = Vector3.zero;
                if (bw.weight0 > 0f && bw.boneIndex0 >= 0 && bw.boneIndex0 < boneMatrices.Length)
                    worldPos += boneMatrices[bw.boneIndex0].MultiplyPoint3x4(v) * bw.weight0;
                if (bw.weight1 > 0f && bw.boneIndex1 >= 0 && bw.boneIndex1 < boneMatrices.Length)
                    worldPos += boneMatrices[bw.boneIndex1].MultiplyPoint3x4(v) * bw.weight1;
                if (bw.weight2 > 0f && bw.boneIndex2 >= 0 && bw.boneIndex2 < boneMatrices.Length)
                    worldPos += boneMatrices[bw.boneIndex2].MultiplyPoint3x4(v) * bw.weight2;
                if (bw.weight3 > 0f && bw.boneIndex3 >= 0 && bw.boneIndex3 < boneMatrices.Length)
                    worldPos += boneMatrices[bw.boneIndex3].MultiplyPoint3x4(v) * bw.weight3;

                if (mThighL) thighLVerts.Add(worldPos);
                if (mThighR) thighRVerts.Add(worldPos);
                if (mCalfL) calfLVerts.Add(worldPos);
                if (mCalfR) calfRVerts.Add(worldPos);
                if (mButtL) buttLVerts.Add(worldPos);
                if (mButtR) buttRVerts.Add(worldPos);
                if (mPelvis) pelvisVerts.Add(worldPos);
                if (mWaist) waistVerts.Add(worldPos);
                if (mUpperWaist) upperWaistVerts.Add(worldPos);
                if (mForearmL) forearmLVerts.Add(worldPos);
                if (mForearmR) forearmRVerts.Add(worldPos);
                if (mHandL) handLVerts.Add(worldPos);
                if (mHandR) handRVerts.Add(worldPos);
                if (mShoulderL) shoulderLVerts.Add(worldPos);
                if (mShoulderR) shoulderRVerts.Add(worldPos);
                if (mUpperArmL) upperArmLVerts.Add(worldPos);
                if (mUpperArmR) upperArmRVerts.Add(worldPos);
                if (mBustL) bustLVerts.Add(worldPos);
                if (mBustR) bustRVerts.Add(worldPos);
                if (mChest) chestVerts.Add(worldPos);
                if (mNeck) neckVerts.Add(worldPos);
            }

            // 1. 太ももとふくらはぎ: 両端の半径が異なるカプセル
            TryAddLimbSpec(specs, "Fitted_Thigh_L", BodyColliderPartMask.ThighL, thighL, kneeL, thighLVerts, true);
            TryAddLimbSpec(specs, "Fitted_Thigh_R", BodyColliderPartMask.ThighR, thighR, kneeR, thighRVerts, true);
            TryAddLimbSpec(specs, "Fitted_Calf_L", BodyColliderPartMask.CalfL, kneeL, ankleL, calfLVerts, false);
            TryAddLimbSpec(specs, "Fitted_Calf_R", BodyColliderPartMask.CalfR, kneeR, ankleR, calfRVerts, false);

            // 2. 骨盤の正規直交基底を求め、Pelvis・Waist・UpperWaist・尻のフィットに使う
            bool hasPelvisFront = false;
            float wPelvisFront = 0f;

            if (waist02 != null)
            {
                ComputePelvisBasis(waist02, thighL, thighR, waist01, spine01, buttLVerts, buttRVerts, out Vector3 axisR, out Vector3 axisU, out Vector3 axisF);
                var pelvisSpec = FitHorizontalTorsoCapsule("Fitted_Pelvis", BodyColliderPartMask.Pelvis, waist02, pelvisVerts, axisR, axisU, axisF, 0.88f, out float pFront);
                if (pelvisSpec != null)
                {
                    specs.Add(pelvisSpec);
                    hasPelvisFront = true;
                    wPelvisFront = pFront;
                }

                // 尻は waist02 をホストとし、骨盤と同じ正規直交基底を使う
                var buttLSpec = FitButtSphere("Fitted_Butt_L", BodyColliderPartMask.ButtL, -1f, waist02, buttLVerts, axisR, axisU, axisF, hasPelvisFront, wPelvisFront);
                if (buttLSpec != null) specs.Add(buttLSpec);

                var buttRSpec = FitButtSphere("Fitted_Butt_R", BodyColliderPartMask.ButtR, 1f, waist02, buttRVerts, axisR, axisU, axisF, hasPelvisFront, wPelvisFront);
                if (buttRSpec != null) specs.Add(buttRSpec);
            }

            if (waist01 != null)
            {
                ComputePelvisBasis(waist01, thighL, thighR, waist01, spine01, buttLVerts, buttRVerts, out Vector3 axisR, out Vector3 axisU, out Vector3 axisF);
                var waistSpec = FitHorizontalTorsoCapsule("Fitted_Waist", BodyColliderPartMask.Waist, waist01, waistVerts, axisR, axisU, axisF, 0.82f, out _);
                if (waistSpec != null) specs.Add(waistSpec);
            }

            if (spine01 != null)
            {
                ComputePelvisBasis(spine01, thighL, thighR, waist01, spine01, buttLVerts, buttRVerts, out Vector3 axisR, out Vector3 axisU, out Vector3 axisF);
                var upperSpec = FitHorizontalTorsoCapsule("Fitted_UpperWaist", BodyColliderPartMask.UpperWaist, spine01, upperWaistVerts, axisR, axisU, axisF, 0.85f, out _);
                if (upperSpec != null) specs.Add(upperSpec);
            }

            // 3. 腕: 前腕・手・肩・上腕
            TryAddLimbSpec(specs, "Fitted_Forearm_L", BodyColliderPartMask.ForearmL, forearmL, handL, forearmLVerts, false);
            TryAddLimbSpec(specs, "Fitted_Forearm_R", BodyColliderPartMask.ForearmR, forearmR, handR, forearmRVerts, false);
            TryAddHandSpec(specs, "Fitted_Hand_L", BodyColliderPartMask.HandL, handL, handLVerts);
            TryAddHandSpec(specs, "Fitted_Hand_R", BodyColliderPartMask.HandR, handR, handRVerts);
            TryAddCoaxialCapsuleSpec(specs, "Fitted_Shoulder_L", BodyColliderPartMask.ShoulderL, shoulderL, upperArmL, shoulderLVerts, 0.025f, 0.075f);
            TryAddCoaxialCapsuleSpec(specs, "Fitted_Shoulder_R", BodyColliderPartMask.ShoulderR, shoulderR, upperArmR, shoulderRVerts, 0.025f, 0.075f);
            TryAddLimbSpec(specs, "Fitted_UpperArm_L", BodyColliderPartMask.UpperArmL, upperArmL, forearmL, upperArmLVerts, false);
            TryAddLimbSpec(specs, "Fitted_UpperArm_R", BodyColliderPartMask.UpperArmR, upperArmR, forearmR, upperArmRVerts, false);

            // 4. 胸郭・背中（Chest）— spine03（なければ spine02）をホストとする横向きカプセル
            // 骨盤・太ももではなく上半身ボーン（肩/上腕・首・バスト）から基底を算出してポーズ歪みを防ぐ。
            Transform chestHost = spine03 != null ? spine03 : spine02;
            Vector3 chestWorldForward = chaControl.transform.forward;
            if (chestHost != null)
            {
                ComputeChestBasis(chestHost, shoulderL, shoulderR, upperArmL, upperArmR, neck, spine01, bustLVerts, bustRVerts, out Vector3 axisR, out Vector3 axisU, out Vector3 axisF);
                chestWorldForward = (chestHost.rotation * axisF).normalized;
                var chestSpec = FitHorizontalTorsoCapsule("Fitted_Chest", BodyColliderPartMask.Chest, chestHost, chestVerts, axisR, axisU, axisF, 0.80f, out _);
                if (chestSpec != null) specs.Add(chestSpec);
            }

            // 5. 胸（Bust）— cf_j_bust01_L/R をホストとし（胸揺れに追従）、cf_j_bnip02_* を基準に前面を揃えた左右の球
            var bustLSpec = FitBustSphere("Fitted_Bust_L", BodyColliderPartMask.BustL, bustL, bnipL, chestWorldForward, bustLVerts);
            if (bustLSpec != null) specs.Add(bustLSpec);
            var bustRSpec = FitBustSphere("Fitted_Bust_R", BodyColliderPartMask.BustR, bustR, bnipR, chestWorldForward, bustRVerts);
            if (bustRSpec != null) specs.Add(bustRSpec);

            // 6. 首（Neck）— cf_j_neck → cf_j_head の同軸カプセル（短いボーンでの 2 スライス傾き暴走を防止）
            TryAddCoaxialCapsuleSpec(specs, "Fitted_Neck", BodyColliderPartMask.Neck, neck, head, neckVerts, 0.022f, 0.065f);

            // 7. 頭（Head）— 顔の SMR に合わせた縦長カプセル。読み取れない場合は首との距離から求める
            var headSpec = FitHeadCapsule(chaControl, head, neck);
            if (headSpec != null) specs.Add(headSpec);

            // 8. 床（Floor）— 半径 100m の球
            if (root != null)
            {
                specs.Add(new FittedColliderSpec
                {
                    Name = "Fitted_Floor",
                    Part = BodyColliderPartMask.Floor,
                                        HostBone = root,
                    LocalCenter = new Vector3(0f, -100f, 0f),
                    LocalRotation = Quaternion.identity,
                    BaseRadius = 100f,
                    BaseTailRadius = 100f,
                    BaseHeight = 0f,
                    FitHostScale = 1f,
                    MonitorPoseSnap = false,
                    SampledVertexCount = 0
                });
            }

            diagnosticSummary = $"Mesh='{mesh.name}' ({vertices.Length} verts) -> Fitted {specs.Count} colliders";
            return specs;
        }

        /// <summary>
        /// 体の SMR を探す。<c>rendBody</c> が読み取り可能ならそれを使い、
        /// 使えなければ体の配下から、名前に o_body を含むものを優先して頂点数が最大の SMR を選ぶ。
        /// </summary>
        private static SkinnedMeshRenderer FindBodySkinnedMeshRenderer(ChaControl chaControl)
        {
            if (chaControl.rendBody is SkinnedMeshRenderer directSmr &&
                directSmr.sharedMesh != null &&
                directSmr.sharedMesh.isReadable &&
                directSmr.bones != null &&
                directSmr.bones.Length > 0)
            {
                return directSmr;
            }

            if (chaControl.objBody == null) return null;

            var smrs = chaControl.objBody.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            SkinnedMeshRenderer best = null;
            int bestScore = -1;

            for (int i = 0; i < smrs.Length; i++)
            {
                var smr = smrs[i];
                if (smr == null || smr.sharedMesh == null || !smr.sharedMesh.isReadable) continue;
                if (smr.bones == null || smr.bones.Length == 0) continue;

                int vCount = smr.sharedMesh.vertexCount;
                bool isBodyName = smr.gameObject.name.IndexOf("o_body", StringComparison.OrdinalIgnoreCase) >= 0;
                int score = vCount + (isBodyName ? 1000000 : 0);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = smr;
                }
            }

            return best;
        }

        /// <summary>名前からボーンを引く辞書を作る。同名のボーンは、SMR が参照するものを優先する。</summary>
        private static Dictionary<string, Transform> BuildBoneMap(GameObject objBodyBone, Transform[] smrBones)
        {
            var map = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);

            if (smrBones != null)
            {
                for (int i = 0; i < smrBones.Length; i++)
                {
                    var t = smrBones[i];
                    if (t != null && !map.ContainsKey(t.name))
                    {
                        map[t.name] = t;
                    }
                }
            }

            if (objBodyBone != null)
            {
                var all = objBodyBone.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < all.Length; i++)
                {
                    var t = all[i];
                    if (t != null && !map.ContainsKey(t.name))
                    {
                        map[t.name] = t;
                    }
                }
            }

            return map;
        }

        /// <summary>候補名を順に調べ、最初に見つかったボーンを返す。なければ null。</summary>
        private static Transform FindBone(Dictionary<string, Transform> map, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                if (map.TryGetValue(names[i], out Transform tr) && tr != null)
                {
                    return tr;
                }
            }
            return null;
        }

        /// <summary>ボーン名の部分一致と左右の接尾辞から領域を分類する。1 本のボーンが複数の領域に該当する場合もある。</summary>
        private static RegionMask ClassifyBoneRegion(string boneName)
        {
            if (string.IsNullOrEmpty(boneName)) return RegionMask.None;

            bool isL = boneName.EndsWith("_L", StringComparison.OrdinalIgnoreCase);
            bool isR = boneName.EndsWith("_R", StringComparison.OrdinalIgnoreCase);
            RegionMask mask = RegionMask.None;

            if (boneName.IndexOf("thigh", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (isL) mask |= RegionMask.ThighL;
                else if (isR) mask |= RegionMask.ThighR;
            }
            if (boneName.IndexOf("leg01", StringComparison.OrdinalIgnoreCase) >= 0 ||
                boneName.IndexOf("leg02", StringComparison.OrdinalIgnoreCase) >= 0 ||
                boneName.IndexOf("leg03", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (isL) mask |= RegionMask.CalfL;
                else if (isR) mask |= RegionMask.CalfR;
            }
            if (boneName.IndexOf("siri", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (isL) mask |= RegionMask.ButtL;
                else if (isR) mask |= RegionMask.ButtR;
            }
            if (boneName.IndexOf("waist02", StringComparison.OrdinalIgnoreCase) >= 0 ||
                boneName.IndexOf("kokan", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                mask |= RegionMask.Pelvis;
            }
            if (boneName.IndexOf("waist01", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                mask |= RegionMask.Waist;
            }
            if (boneName.IndexOf("spine01", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                mask |= RegionMask.UpperWaist;
            }
            if (boneName.IndexOf("forearm", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (isL) mask |= RegionMask.ForearmL;
                else if (isR) mask |= RegionMask.ForearmR;
            }
            if (boneName.IndexOf("hand", StringComparison.OrdinalIgnoreCase) >= 0 ||
                boneName.IndexOf("index", StringComparison.OrdinalIgnoreCase) >= 0 ||
                boneName.IndexOf("middle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                boneName.IndexOf("ring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                boneName.IndexOf("little", StringComparison.OrdinalIgnoreCase) >= 0 ||
                boneName.IndexOf("thumb", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (isL) mask |= RegionMask.HandL;
                else if (isR) mask |= RegionMask.HandR;
            }
            if (boneName.IndexOf("shoulder", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (isL) mask |= RegionMask.ShoulderL;
                else if (isR) mask |= RegionMask.ShoulderR;
            }
            if (boneName.IndexOf("arm00", StringComparison.OrdinalIgnoreCase) >= 0 ||
                boneName.IndexOf("arm01", StringComparison.OrdinalIgnoreCase) >= 0 ||
                boneName.IndexOf("arm02", StringComparison.OrdinalIgnoreCase) >= 0 ||
                boneName.IndexOf("arm03", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (isL) mask |= RegionMask.UpperArmL;
                else if (isR) mask |= RegionMask.UpperArmR;
            }
            if (boneName.IndexOf("bust", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (isL) mask |= RegionMask.BustL;
                else if (isR) mask |= RegionMask.BustR;
            }
            if (boneName.IndexOf("spine02", StringComparison.OrdinalIgnoreCase) >= 0 ||
                boneName.IndexOf("spine03", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                mask |= RegionMask.Chest;
            }
            if (boneName.IndexOf("neck", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                mask |= RegionMask.Neck;
            }

            return mask;
        }

        /// <summary>ボーン 1 本分のウェイトを、そのボーンが属するすべての領域へ加算する。</summary>
        private static void AccumulateWeight(
            int boneIndex,
            float weight,
            RegionMask[] boneRegions,
            ref float wThighL,
            ref float wThighR,
            ref float wCalfL,
            ref float wCalfR,
            ref float wButtL,
            ref float wButtR,
            ref float wPelvis,
            ref float wWaist,
            ref float wUpperWaist,
            ref float wForearmL,
            ref float wForearmR,
            ref float wHandL,
            ref float wHandR,
            ref float wShoulderL,
            ref float wShoulderR,
            ref float wUpperArmL,
            ref float wUpperArmR,
            ref float wBustL,
            ref float wBustR,
            ref float wChest,
            ref float wNeck)
        {
            if (weight <= 0f || boneIndex < 0 || boneIndex >= boneRegions.Length) return;
            RegionMask m = boneRegions[boneIndex];
            if (m == RegionMask.None) return;

            if ((m & RegionMask.ThighL) != 0) wThighL += weight;
            if ((m & RegionMask.ThighR) != 0) wThighR += weight;
            if ((m & RegionMask.CalfL) != 0) wCalfL += weight;
            if ((m & RegionMask.CalfR) != 0) wCalfR += weight;
            if ((m & RegionMask.ButtL) != 0) wButtL += weight;
            if ((m & RegionMask.ButtR) != 0) wButtR += weight;
            if ((m & RegionMask.Pelvis) != 0) wPelvis += weight;
            if ((m & RegionMask.Waist) != 0) wWaist += weight;
            if ((m & RegionMask.UpperWaist) != 0) wUpperWaist += weight;
            if ((m & RegionMask.ForearmL) != 0) wForearmL += weight;
            if ((m & RegionMask.ForearmR) != 0) wForearmR += weight;
            if ((m & RegionMask.HandL) != 0) wHandL += weight;
            if ((m & RegionMask.HandR) != 0) wHandR += weight;
            if ((m & RegionMask.ShoulderL) != 0) wShoulderL += weight;
            if ((m & RegionMask.ShoulderR) != 0) wShoulderR += weight;
            if ((m & RegionMask.UpperArmL) != 0) wUpperArmL += weight;
            if ((m & RegionMask.UpperArmR) != 0) wUpperArmR += weight;
            if ((m & RegionMask.BustL) != 0) wBustL += weight;
            if ((m & RegionMask.BustR) != 0) wBustR += weight;
            if ((m & RegionMask.Chest) != 0) wChest += weight;
            if ((m & RegionMask.Neck) != 0) wNeck += weight;
        }

        /// <summary>ワールド座標を、ホストボーンの位置と回転だけを基準とする座標へ変換する（スケールは除去しない）。</summary>
        private static Vector3 ToRigidFrame(Transform host, Vector3 worldPos)
        {
            return Quaternion.Inverse(host.rotation) * (worldPos - host.position);
        }

        /// <summary>
        /// 腕や脚など、長いボーン用のカプセルをフィットする。
        /// ボーンの上側と下側の 2 断面で中心と半径を求め、両端の半径が異なるカプセルにする。
        /// 頂点数が 16 未満、ボーン長が 0.03 未満、または断面を求められない場合は追加しない。
        /// </summary>
        private static void TryAddLimbSpec(
            List<FittedColliderSpec> specs,
            string name,
            BodyColliderPartMask part,
            Transform host,
            Transform child,
            List<Vector3> worldVerts,
            bool monitorPoseSnap)
        {
            if (host == null || child == null || worldVerts.Count < 16) return;

            Vector3 childRigid = ToRigidFrame(host, child.position);
            float L = childRigid.magnitude;
            if (L < 0.03f) return;

            Vector3 axis = childRigid / L;
            Vector3 refVec = Mathf.Abs(Vector3.Dot(axis, Vector3.right)) < 0.9f ? Vector3.right : Vector3.forward;
            Vector3 uAxis = Vector3.Cross(axis, refVec).normalized;
            Vector3 wAxis = Vector3.Cross(axis, uAxis).normalized;

            var allT = new List<float>(worldVerts.Count);
            var allU = new List<float>(worldVerts.Count);
            var allW = new List<float>(worldVerts.Count);

            for (int i = 0; i < worldVerts.Count; i++)
            {
                Vector3 p = ToRigidFrame(host, worldVerts[i]);
                allT.Add(Vector3.Dot(p, axis));
                allU.Add(Vector3.Dot(p, uAxis));
                allW.Add(Vector3.Dot(p, wAxis));
            }

            if (!FitLimbSlice(allT, allU, allW, 0.12f * L, 0.45f * L, out float uUpper, out float wUpper, out float rUpper, out float tUpper))
            {
                if (!FitLimbSlice(allT, allU, allW, 0.05f * L, 0.50f * L, out uUpper, out wUpper, out rUpper, out tUpper))
                {
                    return;
                }
            }

            if (!FitLimbSlice(allT, allU, allW, 0.60f * L, 0.92f * L, out float uLower, out float wLower, out float rLower, out float tLower))
            {
                if (!FitLimbSlice(allT, allU, allW, 0.50f * L, 0.95f * L, out uLower, out wLower, out rLower, out tLower))
                {
                    return;
                }
            }

            float rHead = Mathf.Clamp(rUpper, 0.015f, 0.25f);
            float rTail = Mathf.Clamp(rLower, 0.015f, 0.25f);

            float tHead = Mathf.Clamp(rHead * 0.45f, 0.02f * L, 0.25f * L);
            float tTail = Mathf.Clamp(L - rTail * 0.35f, 0.72f * L, 0.98f * L);
            if (tTail <= tHead + 0.01f)
            {
                tTail = Mathf.Min(L * 0.95f, tHead + 0.02f);
            }

            float dtSlice = tLower - tUpper;
            float uHead, wHead, uTail, wTail;
            if (Mathf.Abs(dtSlice) > 1e-4f)
            {
                float alphaHead = Mathf.Clamp((tHead - tUpper) / dtSlice, -0.5f, 1.5f);
                float alphaTail = Mathf.Clamp((tTail - tUpper) / dtSlice, -0.5f, 1.5f);
                uHead = Mathf.LerpUnclamped(uUpper, uLower, alphaHead);
                wHead = Mathf.LerpUnclamped(wUpper, wLower, alphaHead);
                uTail = Mathf.LerpUnclamped(uUpper, uLower, alphaTail);
                wTail = Mathf.LerpUnclamped(wUpper, wLower, alphaTail);
            }
            else
            {
                uHead = uTail = 0.5f * (uUpper + uLower);
                wHead = wTail = 0.5f * (wUpper + wLower);
            }

            Vector3 pHead = axis * tHead + uAxis * uHead + wAxis * wHead;
            Vector3 pTail = axis * tTail + uAxis * uTail + wAxis * wTail;
            Vector3 capVec = pTail - pHead;
            float baseHeight = capVec.magnitude;
            if (baseHeight < 1e-4f) return;

            specs.Add(new FittedColliderSpec
            {
                Name = name,
                Part = part,
                HostBone = host,
                LocalCenter = 0.5f * (pHead + pTail),
                LocalRotation = Quaternion.FromToRotation(Vector3.up, capVec / baseHeight),
                BaseRadius = rHead,
                BaseTailRadius = Mathf.Clamp(rTail, rHead * 0.35f, rHead * 1.5f),
                BaseHeight = baseHeight,
                FitHostScale = MeanAbsScale(host.lossyScale),
                MonitorPoseSnap = monitorPoseSnap,
                SampledVertexCount = worldVerts.Count
            });
        }

        /// <summary>軸方向の指定範囲にある頂点から、断面の中心と半径を求める。該当する頂点が 6 個未満なら false を返す。</summary>
        /// <param name="allT">頂点ごとの軸方向の座標。</param>
        /// <param name="allU">頂点ごとの断面 U 座標。</param>
        /// <param name="allW">頂点ごとの断面 W 座標。</param>
        /// <param name="tMin">軸方向の範囲の下限。</param>
        /// <param name="tMax">軸方向の範囲の上限。</param>
        /// <param name="centerU">断面中心の U 座標。外れ値を除いた範囲の中点。</param>
        /// <param name="centerW">断面中心の W 座標。外れ値を除いた範囲の中点。</param>
        /// <param name="radius">断面中心からの距離の 88 パーセンタイル（上下限あり）。</param>
        /// <param name="meanT">該当する頂点の軸方向座標の平均。</param>
        private static bool FitLimbSlice(
            List<float> allT,
            List<float> allU,
            List<float> allW,
            float tMin,
            float tMax,
            out float centerU,
            out float centerW,
            out float radius,
            out float meanT)
        {
            var sliceU = new List<float>(256);
            var sliceW = new List<float>(256);
            float tSum = 0f;

            for (int i = 0; i < allT.Count; i++)
            {
                float t = allT[i];
                if (t >= tMin && t <= tMax)
                {
                    sliceU.Add(allU[i]);
                    sliceW.Add(allW[i]);
                    tSum += t;
                }
            }

            if (sliceU.Count < 6)
            {
                centerU = centerW = radius = meanT = 0f;
                return false;
            }

            meanT = tSum / sliceU.Count;
            var sortedU = new List<float>(sliceU);
            var sortedW = new List<float>(sliceW);
            sortedU.Sort();
            sortedW.Sort();

            centerU = 0.5f * (PercentileSorted(sortedU, 0.03f) + PercentileSorted(sortedU, 0.97f));
            centerW = 0.5f * (PercentileSorted(sortedW, 0.03f) + PercentileSorted(sortedW, 0.97f));

            var radii = new List<float>(sliceU.Count);
            for (int i = 0; i < sliceU.Count; i++)
            {
                float du = sliceU[i] - centerU;
                float dw = sliceW[i] - centerW;
                radii.Add(Mathf.Sqrt(du * du + dw * dw));
            }
            radii.Sort();
            radius = Mathf.Clamp(PercentileSorted(radii, 0.88f), 0.015f, 0.25f);
            return true;
        }

        /// <summary>
        /// 短いボーン（首・肩など）用の同軸カプセルフィット。
        /// 2 スライス中心外挿を行わず host -> child 軸に厳密整列するため、角度が暴走しない。
        /// </summary>
        private static void TryAddCoaxialCapsuleSpec(
            List<FittedColliderSpec> specs,
            string name,
            BodyColliderPartMask part,
            Transform host,
            Transform child,
            List<Vector3> worldVerts,
            float minRadius,
            float maxRadius)
        {
            if (host == null || child == null || worldVerts == null || worldVerts.Count < 8) return;

            Vector3 childRigid = ToRigidFrame(host, child.position);
            float L = childRigid.magnitude;
            if (L < 0.015f) return;

            Vector3 axis = childRigid / L;
            Vector3 refVec = Mathf.Abs(Vector3.Dot(axis, Vector3.right)) < 0.9f ? Vector3.right : Vector3.forward;
            Vector3 uAxis = Vector3.Cross(axis, refVec).normalized;
            Vector3 wAxis = Vector3.Cross(axis, uAxis).normalized;

            var sliceU = new List<float>(worldVerts.Count);
            var sliceW = new List<float>(worldVerts.Count);
            for (int i = 0; i < worldVerts.Count; i++)
            {
                Vector3 p = ToRigidFrame(host, worldVerts[i]);
                float t = Vector3.Dot(p, axis);
                if (t < -0.15f * L || t > 1.15f * L) continue;
                sliceU.Add(Vector3.Dot(p, uAxis));
                sliceW.Add(Vector3.Dot(p, wAxis));
            }

            if (sliceU.Count < 6)
            {
                sliceU.Clear();
                sliceW.Clear();
                for (int i = 0; i < worldVerts.Count; i++)
                {
                    Vector3 p = ToRigidFrame(host, worldVerts[i]);
                    sliceU.Add(Vector3.Dot(p, uAxis));
                    sliceW.Add(Vector3.Dot(p, wAxis));
                }
            }

            // 軸向きは host -> child で固定したまま、断面中心（5%〜95% 中点）へ平行移動して
            // ボーンの前後偏り（首が喉側へ寄る等）を補正する。
            var sortedU = new List<float>(sliceU);
            var sortedW = new List<float>(sliceW);
            sortedU.Sort();
            sortedW.Sort();
            float centerU = 0.5f * (PercentileSorted(sortedU, 0.05f) + PercentileSorted(sortedU, 0.95f));
            float centerW = 0.5f * (PercentileSorted(sortedW, 0.05f) + PercentileSorted(sortedW, 0.95f));

            var rList = new List<float>(sliceU.Count);
            for (int i = 0; i < sliceU.Count; i++)
            {
                float du = sliceU[i] - centerU;
                float dw = sliceW[i] - centerW;
                rList.Add(Mathf.Sqrt(du * du + dw * dw));
            }
            rList.Sort();

            float radius = Mathf.Clamp(PercentileSorted(rList, 0.72f), minRadius, maxRadius);
            float tHead = Mathf.Clamp(0.15f * L, 0f, 0.4f * L);
            float tTail = Mathf.Clamp(0.85f * L, 0.6f * L, L);
            float baseHeight = Mathf.Max(0f, tTail - tHead);

            specs.Add(new FittedColliderSpec
            {
                Name = name,
                Part = part,
                HostBone = host,
                LocalCenter = axis * (0.5f * (tHead + tTail)) + uAxis * centerU + wAxis * centerW,
                LocalRotation = Quaternion.FromToRotation(Vector3.up, axis),
                BaseRadius = radius,
                BaseTailRadius = radius,
                BaseHeight = baseHeight,
                FitHostScale = MeanAbsScale(host.lossyScale),
                MonitorPoseSnap = false,
                SampledVertexCount = worldVerts.Count
            });
        }

        /// <summary>
        /// 上半身（Chest: spine03/spine02）専用の正規直交基底。
        /// 骨盤・太もも・尻を参照しないため、腰の屈曲・捻りポーズでも胸コライダーが傾かない。
        /// </summary>
        private static void ComputeChestBasis(
            Transform host,
            Transform shoulderL,
            Transform shoulderR,
            Transform upperArmL,
            Transform upperArmR,
            Transform neck,
            Transform spine01,
            List<Vector3> bustLVerts,
            List<Vector3> bustRVerts,
            out Vector3 axisR,
            out Vector3 axisU,
            out Vector3 axisF)
        {
            axisR = Vector3.right;
            Transform leftRef = shoulderL != null ? shoulderL : upperArmL;
            Transform rightRef = shoulderR != null ? shoulderR : upperArmR;
            if (leftRef != null && rightRef != null)
            {
                Vector3 span = ToRigidFrame(host, rightRef.position) - ToRigidFrame(host, leftRef.position);
                if (span.sqrMagnitude > 1e-6f) axisR = span.normalized;
            }

            Vector3 upCandidate = Vector3.up;
            if (neck != null && host != neck)
            {
                Vector3 delta = ToRigidFrame(host, neck.position);
                if (delta.sqrMagnitude > 1e-6f) upCandidate = delta.normalized;
            }
            else if (spine01 != null && host != spine01)
            {
                Vector3 delta = -ToRigidFrame(host, spine01.position);
                if (delta.sqrMagnitude > 1e-6f) upCandidate = delta.normalized;
            }

            Vector3 orthoU = upCandidate - axisR * Vector3.Dot(upCandidate, axisR);
            if (orthoU.sqrMagnitude < 1e-6f)
            {
                orthoU = Vector3.up - axisR * Vector3.Dot(Vector3.up, axisR);
                if (orthoU.sqrMagnitude < 1e-6f) orthoU = Vector3.forward;
            }
            axisU = orthoU.normalized;

            axisF = Vector3.Cross(axisR, axisU);
            if (axisF.sqrMagnitude < 1e-6f) axisF = Vector3.forward;
            else axisF.Normalize();

            // バスト頂点が +axisF（前方）側になるよう極性を確定する。
            int bustCount = (bustLVerts != null ? bustLVerts.Count : 0) + (bustRVerts != null ? bustRVerts.Count : 0);
            if (bustCount > 0)
            {
                Vector3 bustMean = Vector3.zero;
                if (bustLVerts != null)
                    for (int i = 0; i < bustLVerts.Count; i++) bustMean += ToRigidFrame(host, bustLVerts[i]);
                if (bustRVerts != null)
                    for (int i = 0; i < bustRVerts.Count; i++) bustMean += ToRigidFrame(host, bustRVerts[i]);
                bustMean /= bustCount;

                if (Vector3.Dot(bustMean, axisF) < 0f)
                {
                    axisF = -axisF;
                }
            }
            else if (Vector3.Dot(Vector3.forward, axisF) < 0f)
            {
                axisF = -axisF;
            }
        }

        /// <summary>
        /// 腰まわりと尻のフィットに使う正規直交基底（右・上・前）を、ホストボーン基準で求める。
        /// 右は左右の太もも、上は腰または背骨のボーンの方向から決める。
        /// </summary>
        private static void ComputePelvisBasis(
            Transform host,
            Transform thighL,
            Transform thighR,
            Transform waist01,
            Transform spine01,
            List<Vector3> buttLVerts,
            List<Vector3> buttRVerts,
            out Vector3 axisR,
            out Vector3 axisU,
            out Vector3 axisF)
        {
            axisR = Vector3.right;
            if (thighL != null && thighR != null)
            {
                Vector3 span = ToRigidFrame(host, thighR.position) - ToRigidFrame(host, thighL.position);
                if (span.sqrMagnitude > 1e-6f)
                {
                    axisR = span.normalized;
                }
            }

            Vector3 upCandidate = Vector3.up;
            if (waist01 != null && host != waist01)
            {
                Vector3 delta = ToRigidFrame(host, waist01.position);
                if (delta.sqrMagnitude > 1e-6f) upCandidate = delta.normalized;
            }
            else if (spine01 != null && host != spine01)
            {
                Vector3 delta = ToRigidFrame(host, spine01.position);
                if (delta.sqrMagnitude > 1e-6f) upCandidate = delta.normalized;
            }

            Vector3 orthoU = upCandidate - axisR * Vector3.Dot(upCandidate, axisR);
            if (orthoU.sqrMagnitude < 1e-6f)
            {
                orthoU = Vector3.up - axisR * Vector3.Dot(Vector3.up, axisR);
                if (orthoU.sqrMagnitude < 1e-6f) orthoU = Vector3.forward;
            }
            axisU = orthoU.normalized;

            axisF = Vector3.Cross(axisR, axisU);
            if (axisF.sqrMagnitude < 1e-6f) axisF = Vector3.forward;
            else axisF.Normalize();

            // 前後の向きを必ず確定する: 尻の頂点が -axisF 側に来るようにし、+axisF を常に前方とする。
            int buttCount = buttLVerts.Count + buttRVerts.Count;
            if (buttCount > 0)
            {
                Vector3 buttMean = Vector3.zero;
                for (int i = 0; i < buttLVerts.Count; i++) buttMean += ToRigidFrame(host, buttLVerts[i]);
                for (int i = 0; i < buttRVerts.Count; i++) buttMean += ToRigidFrame(host, buttRVerts[i]);
                buttMean /= buttCount;

                if (Vector3.Dot(buttMean, axisF) > 0f)
                {
                    axisF = -axisF;
                }
            }
        }

        /// <summary>
        /// 胴体用の横向きカプセルをフィットする。半径は前後の奥行き、長さは左右の幅から求める。
        /// 頂点数が 16 未満の場合は null を返す。
        /// </summary>
        /// <param name="name">診断用の名前。</param>
        /// <param name="part">対象の部位。</param>
        /// <param name="host">ホストボーン。</param>
        /// <param name="worldVerts">部位に属する頂点のワールド座標。</param>
        /// <param name="axisR">基底の右方向。</param>
        /// <param name="axisU">基底の上方向。</param>
        /// <param name="axisF">基底の前方向。</param>
        /// <param name="depthTighten">前後の奥行きに掛ける縮小率。</param>
        /// <param name="wFront">前方向の座標の 97 パーセンタイル。体の前面の位置として使う。</param>
        private static FittedColliderSpec FitHorizontalTorsoCapsule(
            string name,
            BodyColliderPartMask part,
            Transform host,
            List<Vector3> worldVerts,
            Vector3 axisR,
            Vector3 axisU,
            Vector3 axisF,
            float depthTighten,
            out float wFront)
        {
            wFront = 0f;
            if (host == null || worldVerts.Count < 16) return null;

            var listU = new List<float>(worldVerts.Count);
            var listV = new List<float>(worldVerts.Count);
            var listW = new List<float>(worldVerts.Count);

            for (int i = 0; i < worldVerts.Count; i++)
            {
                Vector3 p = ToRigidFrame(host, worldVerts[i]);
                listU.Add(Vector3.Dot(p, axisR));
                listV.Add(Vector3.Dot(p, axisU));
                listW.Add(Vector3.Dot(p, axisF));
            }

            listU.Sort();
            listV.Sort();
            listW.Sort();

            float uMin = PercentileSorted(listU, 0.04f);
            float uMax = PercentileSorted(listU, 0.96f);
            float vMin = PercentileSorted(listV, 0.05f);
            float vMax = PercentileSorted(listV, 0.95f);
            float wMin = PercentileSorted(listW, 0.08f);
            float wMax = PercentileSorted(listW, 0.92f);

            wFront = PercentileSorted(listW, 0.97f);
            float width = Mathf.Max(0f, uMax - uMin);
            float depth = Mathf.Max(0f, wMax - wMin) * depthTighten;

            float radius = Mathf.Clamp(depth * 0.5f, 0.02f, 0.25f);
            float height = Mathf.Max(0f, width - 2f * radius);

            Vector3 localCenter =
                axisR * (0.5f * (uMin + uMax)) +
                axisU * (0.5f * (vMin + vMax)) +
                axisF * (0.5f * (wMin + wMax));

            return new FittedColliderSpec
            {
                Name = name,
                Part = part,
                                HostBone = host,
                LocalCenter = localCenter,
                LocalRotation = height > 1e-4f ? Quaternion.FromToRotation(Vector3.up, axisR) : Quaternion.identity,
                BaseRadius = radius,
                BaseTailRadius = radius,
                BaseHeight = height,
                FitHostScale = MeanAbsScale(host.lossyScale),
                MonitorPoseSnap = false,
                SampledVertexCount = worldVerts.Count
            };
        }

        /// <summary>
        /// 尻の球をフィットする。後面と外側の面に球を合わせ、骨盤の前面が分かる場合は、前後の厚みの半分までに半径を抑える。
        /// 頂点数が 12 未満の場合は null を返す。
        /// </summary>
        /// <param name="name">診断用の名前。</param>
        /// <param name="part">対象の部位。</param>
        /// <param name="defaultSideSign">頂点分布から左右を判定できない場合に使う符号（左が -1、右が +1）。</param>
        /// <param name="host">ホストボーン。</param>
        /// <param name="worldVerts">部位に属する頂点のワールド座標。</param>
        /// <param name="axisR">基底の右方向。</param>
        /// <param name="axisU">基底の上方向。</param>
        /// <param name="axisF">基底の前方向。</param>
        /// <param name="hasPelvisFront">骨盤の前面の位置が有効か。</param>
        /// <param name="wPelvisFront">骨盤の前面の位置（前方向の座標）。</param>
        private static FittedColliderSpec FitButtSphere(
            string name,
            BodyColliderPartMask part,
            float defaultSideSign,
            Transform host,
            List<Vector3> worldVerts,
            Vector3 axisR,
            Vector3 axisU,
            Vector3 axisF,
            bool hasPelvisFront,
            float wPelvisFront)
        {
            if (host == null || worldVerts.Count < 12) return null;

            var listU = new List<float>(worldVerts.Count);
            var listV = new List<float>(worldVerts.Count);
            var listW = new List<float>(worldVerts.Count);

            for (int i = 0; i < worldVerts.Count; i++)
            {
                Vector3 p = ToRigidFrame(host, worldVerts[i]);
                listU.Add(Vector3.Dot(p, axisR));
                listV.Add(Vector3.Dot(p, axisU));
                listW.Add(Vector3.Dot(p, axisF));
            }

            listU.Sort();
            listV.Sort();
            listW.Sort();

            float uMed = PercentileSorted(listU, 0.50f);
            float sideSign = Mathf.Abs(uMed) > 1e-4f ? Mathf.Sign(uMed) : defaultSideSign;

            float u05 = PercentileSorted(listU, 0.05f);
            float u95 = PercentileSorted(listU, 0.95f);
            float v05 = PercentileSorted(listV, 0.05f);
            float v95 = PercentileSorted(listV, 0.95f);
            float wBack = PercentileSorted(listW, 0.04f);

            float width = Mathf.Max(0.02f, u95 - u05);
            float height = Mathf.Max(0.02f, v95 - v05);

            float radius = Mathf.Clamp(0.48f * Mathf.Min(width, height), 0.03f, 0.16f);
            if (hasPelvisFront && wPelvisFront > wBack + 0.05f)
            {
                radius = Mathf.Min(radius, (wPelvisFront - wBack) * 0.50f);
                radius = Mathf.Max(0.03f, radius);
            }

            float centerW = wBack + radius;
            float uOuter = sideSign > 0f ? u95 : u05;
            float centerU = uOuter - sideSign * radius;
            if (sideSign * centerU < 0.01f)
            {
                centerU = sideSign * 0.01f;
            }
            float centerV = Mathf.Lerp(v05 + radius * 0.85f, 0.5f * (v05 + v95), 0.5f);

            Vector3 localCenter = axisR * centerU + axisU * centerV + axisF * centerW;

            return new FittedColliderSpec
            {
                Name = name,
                Part = part,
                                HostBone = host,
                LocalCenter = localCenter,
                LocalRotation = Quaternion.identity,
                BaseRadius = radius,
                BaseTailRadius = radius,
                BaseHeight = 0f,
                FitHostScale = MeanAbsScale(host.lossyScale),
                MonitorPoseSnap = false,
                SampledVertexCount = worldVerts.Count
            };
        }

        /// <summary>手のカプセルをフィットする。手首のボーンから頂点の重心へ向かう方向を軸とする。頂点数が 12 未満の場合は追加しない。</summary>
        private static void TryAddHandSpec(
            List<FittedColliderSpec> specs,
            string name,
            BodyColliderPartMask part,
            Transform handBone,
            List<Vector3> worldVerts)
        {
            if (handBone == null || worldVerts == null || worldVerts.Count < 12) return;

            var localPts = new List<Vector3>(worldVerts.Count);
            Vector3 centroid = Vector3.zero;
            for (int i = 0; i < worldVerts.Count; i++)
            {
                Vector3 lp = ToRigidFrame(handBone, worldVerts[i]);
                localPts.Add(lp);
                centroid += lp;
            }
            centroid /= localPts.Count;
            if (centroid.magnitude < 0.01f) return;

            Vector3 axis = centroid.normalized;
            var tList = new List<float>(localPts.Count);
            var rList = new List<float>(localPts.Count);
            for (int i = 0; i < localPts.Count; i++)
            {
                Vector3 p = localPts[i];
                float t = Vector3.Dot(p, axis);
                float r = (p - axis * t).magnitude;
                tList.Add(t);
                rList.Add(r);
            }

            tList.Sort();
            rList.Sort();
            float tStart = PercentileSorted(tList, 0.10f);
            float tEnd = PercentileSorted(tList, 0.90f);
            float radius = Mathf.Clamp(PercentileSorted(rList, 0.75f), 0.014f, 0.06f);
            float height = Mathf.Max(0f, (tEnd - tStart) - radius * 1.4f);

            specs.Add(new FittedColliderSpec
            {
                Name = name,
                Part = part,
                                HostBone = handBone,
                LocalCenter = axis * (0.5f * (tStart + tEnd)),
                LocalRotation = Quaternion.FromToRotation(Vector3.up, axis),
                BaseRadius = radius,
                BaseTailRadius = radius,
                BaseHeight = height,
                FitHostScale = MeanAbsScale(handBone.lossyScale),
                MonitorPoseSnap = false,
                SampledVertexCount = worldVerts.Count
            });
        }

        /// <summary>
        /// 胸（cf_j_bust01_L/R ホスト）の球コライダーをフィットする。
        /// cf_j_bnip02_*（乳首先端）を基準に前面揃え（center = front - radius）で配置するため、
        /// 平坦な体型でも球が胸板より前方へ突き出しすぎず、巨乳でも前面に沿う。
        /// 頂点不足またはホスト欠損（男性等）の場合は null を返す（スキップ）。
        /// </summary>
        private static FittedColliderSpec FitBustSphere(
            string name,
            BodyColliderPartMask part,
            Transform hostBone,
            Transform bnipBone,
            Vector3 chestWorldForward,
            List<Vector3> worldVerts)
        {
            if (hostBone == null || worldVerts == null || worldVerts.Count < 12) return null;

            Vector3 localFwd = Quaternion.Inverse(hostBone.rotation) * chestWorldForward;
            if (localFwd.sqrMagnitude < 1e-6f) localFwd = Vector3.forward;
            else localFwd.Normalize();

            Vector3 refVec = Mathf.Abs(Vector3.Dot(localFwd, Vector3.right)) < 0.9f ? Vector3.right : Vector3.up;
            Vector3 uAxis = Vector3.Cross(localFwd, refVec).normalized;
            Vector3 vAxis = Vector3.Cross(localFwd, uAxis).normalized;

            var listU = new List<float>(worldVerts.Count);
            var listV = new List<float>(worldVerts.Count);
            var listF = new List<float>(worldVerts.Count);

            for (int i = 0; i < worldVerts.Count; i++)
            {
                Vector3 lp = ToRigidFrame(hostBone, worldVerts[i]);
                listU.Add(Vector3.Dot(lp, uAxis));
                listV.Add(Vector3.Dot(lp, vAxis));
                listF.Add(Vector3.Dot(lp, localFwd));
            }

            listU.Sort();
            listV.Sort();
            listF.Sort();

            float u05 = PercentileSorted(listU, 0.05f);
            float u95 = PercentileSorted(listU, 0.95f);
            float v05 = PercentileSorted(listV, 0.05f);
            float v95 = PercentileSorted(listV, 0.95f);
            float fMax = PercentileSorted(listF, 0.96f);

            float width = Mathf.Max(0.02f, u95 - u05);
            float height = Mathf.Max(0.02f, v95 - v05);
            float radius = Mathf.Clamp(0.45f * Mathf.Min(width, height), 0.025f, 0.14f);

            float centerU = 0.5f * (u05 + u95);
            float centerV = 0.5f * (v05 + v95);
            float frontF = fMax + 0.002f;

            if (bnipBone != null)
            {
                Vector3 bnipLocal = ToRigidFrame(hostBone, bnipBone.position);
                centerU = Mathf.Lerp(centerU, Vector3.Dot(bnipLocal, uAxis), 0.5f);
                centerV = Mathf.Lerp(centerV, Vector3.Dot(bnipLocal, vAxis), 0.5f);
                frontF = Vector3.Dot(bnipLocal, localFwd) + 0.004f;
            }

            float centerF = frontF - radius;
            Vector3 localCenter = uAxis * centerU + vAxis * centerV + localFwd * centerF;

            return new FittedColliderSpec
            {
                Name = name,
                Part = part,
                HostBone = hostBone,
                LocalCenter = localCenter,
                LocalRotation = Quaternion.identity,
                BaseRadius = radius,
                BaseTailRadius = radius,
                BaseHeight = 0f,
                FitHostScale = MeanAbsScale(hostBone.lossyScale),
                MonitorPoseSnap = false,
                SampledVertexCount = worldVerts.Count
            };
        }

        /// <summary>
        /// 頭（cf_j_head 剛体座標系）の縦長カプセルをフィットする。
        /// 顔メッシュに加えて a_n_headtop / a_n_headflont / a_n_hair_pony / a_n_hair_twin_L/R 等の
        /// ランドマーク座標を包含することで、アルファマスクヘッドや Bold ヘッドでも頭頂〜後頭部〜額に沿わせる。
        /// </summary>
        private static FittedColliderSpec FitHeadCapsule(ChaControl chaControl, Transform headBone, Transform neckBone)
        {
            if (headBone == null) return null;

            var faceVerts = CollectHeadVertices(chaControl, headBone);

            if (faceVerts != null && faceVerts.Count >= 16)
            {
                var listX = new List<float>(faceVerts.Count);
                var listY = new List<float>(faceVerts.Count);
                var listZ = new List<float>(faceVerts.Count);
                for (int i = 0; i < faceVerts.Count; i++)
                {
                    Vector3 lp = ToRigidFrame(headBone, faceVerts[i]);
                    listX.Add(lp.x);
                    listY.Add(lp.y);
                    listZ.Add(lp.z);
                }
                listX.Sort();
                listY.Sort();
                listZ.Sort();

                float xMin = PercentileSorted(listX, 0.03f);
                float xMax = PercentileSorted(listX, 0.97f);
                float yMin = PercentileSorted(listY, 0.04f);
                float yMax = PercentileSorted(listY, 0.98f);
                float zMin = PercentileSorted(listZ, 0.02f);
                float zMax = PercentileSorted(listZ, 0.96f);

                // 頭頂・額・後頭部・側頭部の a_n_ ランドマークで欠損側（アルファマスク／顔のみ SMR）を補完する。
                ExpandHeadBoundsByRefNode(chaControl, headBone, ChaReference.RefObjKey.a_n_headtop, ref xMin, ref xMax, ref yMin, ref yMax, ref zMin, ref zMax);
                ExpandHeadBoundsByRefNode(chaControl, headBone, ChaReference.RefObjKey.a_n_headflont, ref xMin, ref xMax, ref yMin, ref yMax, ref zMin, ref zMax);
                ExpandHeadBoundsByRefNode(chaControl, headBone, ChaReference.RefObjKey.a_n_hair_pony, ref xMin, ref xMax, ref yMin, ref yMax, ref zMin, ref zMax);
                ExpandHeadBoundsByRefNode(chaControl, headBone, ChaReference.RefObjKey.a_n_hair_twin_L, ref xMin, ref xMax, ref yMin, ref yMax, ref zMin, ref zMax);
                ExpandHeadBoundsByRefNode(chaControl, headBone, ChaReference.RefObjKey.a_n_hair_twin_R, ref xMin, ref xMax, ref yMin, ref yMax, ref zMin, ref zMax);

                // 後頭部が極端に浅い場合（顔前面メッシュのみ）は、頭幅と同等以上の前後奥行を後方側へ補う。
                float widthX = Mathf.Max(0.08f, xMax - xMin);
                float minDepthZ = widthX * 1.02f;
                if (zMax - zMin < minDepthZ)
                {
                    zMin = zMax - minDepthZ;
                }

                // 顎先まで含めると下へ伸びすぎるため、下端をやや上へ寄せて頭蓋〜額〜頬に沿わせる。
                float spanYRaw = Mathf.Max(0.08f, yMax - yMin);
                float yBottom = yMin + spanYRaw * 0.12f;

                float cx = 0.5f * (xMin + xMax);
                float cy = 0.5f * (yBottom + yMax);
                float cz = 0.5f * (zMin + zMax);

                float rx = 0.5f * Mathf.Max(0f, xMax - xMin);
                float rz = 0.5f * Mathf.Max(0f, zMax - zMin);
                float spanY = Mathf.Max(0f, yMax - yBottom);

                float radius = Mathf.Clamp(0.5f * (rx + rz) * 0.98f, 0.055f, 0.14f);
                float height = Mathf.Max(0f, spanY - 2f * radius);

                return new FittedColliderSpec
                {
                    Name = "Fitted_Head",
                    Part = BodyColliderPartMask.Head,
                    HostBone = headBone,
                    LocalCenter = new Vector3(cx, cy, cz),
                    LocalRotation = Quaternion.identity,
                    BaseRadius = radius,
                    BaseTailRadius = radius,
                    BaseHeight = height,
                    FitHostScale = MeanAbsScale(headBone.lossyScale),
                    MonitorPoseSnap = false,
                    SampledVertexCount = faceVerts.Count
                };
            }

            // フォールバック: 首のボーンまでの距離（取得できなければ既定値 0.12）からカプセルを作る。
            float neckDistance = 0.12f;
            if (neckBone != null)
            {
                float d = Vector3.Distance(headBone.position, neckBone.position);
                if (d > 0.01f) neckDistance = d;
            }
            float fallbackRadius = Mathf.Clamp(neckDistance * 0.75f, 0.06f, 0.095f);

            return new FittedColliderSpec
            {
                Name = "Fitted_Head",
                Part = BodyColliderPartMask.Head,
                                HostBone = headBone,
                LocalCenter = Vector3.zero,
                LocalRotation = Quaternion.identity,
                BaseRadius = fallbackRadius,
                BaseTailRadius = fallbackRadius,
                BaseHeight = neckDistance * 1.2f,
                FitHostScale = MeanAbsScale(headBone.lossyScale),
                MonitorPoseSnap = false,
                SampledVertexCount = 0
            };
        }

        /// <summary>
        /// ChaReference.RefObjKey（a_n_headtop 等）の座標を headBone 剛体空間へ変換し、頭部バウンズへ包含する。
        /// </summary>
        private static void ExpandHeadBoundsByRefNode(
            ChaControl chaControl,
            Transform headBone,
            ChaReference.RefObjKey key,
            ref float xMin, ref float xMax,
            ref float yMin, ref float yMax,
            ref float zMin, ref float zMax)
        {
            if (chaControl == null || headBone == null) return;
            GameObject go = null;
            try
            {
                go = chaControl.GetReferenceInfo(key);
            }
            catch
            {
                go = null;
            }
            if (go == null) return;
            Vector3 lp = ToRigidFrame(headBone, go.transform.position);
            // 異常に遠いノードは無視する（安全ガード: 頭中心から 0.30m 以内のみ採用）。
            if (lp.sqrMagnitude > 0.09f) return;
            if (lp.x < xMin) xMin = lp.x;
            if (lp.x > xMax) xMax = lp.x;
            if (lp.y < yMin) yMin = lp.y;
            if (lp.y > yMax) yMax = lp.y;
            if (lp.z < zMin) zMin = lp.z;
            if (lp.z > zMax) zMax = lp.z;
        }

        /// <summary>顔の SMR（objHead 配下で頂点数が最大のもの）から頂点のワールド座標を集める。読み取れない場合や、有効な頂点が 16 個未満の場合は null。</summary>
        private static List<Vector3> CollectHeadVertices(ChaControl chaControl, Transform headBone)
        {
            if (chaControl == null || chaControl.objHead == null) return null;

            var smrs = chaControl.objHead.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (smrs == null || smrs.Length == 0) return null;

            SkinnedMeshRenderer best = null;
            int bestCount = 0;
            for (int i = 0; i < smrs.Length; i++)
            {
                var smr = smrs[i];
                if (smr == null || smr.sharedMesh == null || !smr.sharedMesh.isReadable) continue;
                if (smr.bones == null || smr.bones.Length == 0) continue;
                int vc = smr.sharedMesh.vertexCount;
                if (vc > bestCount)
                {
                    bestCount = vc;
                    best = smr;
                }
            }
            if (best == null || bestCount == 0) return null;

            Mesh mesh = best.sharedMesh;
            Vector3[] vertices = mesh.vertices;
            BoneWeight[] boneWeights = mesh.boneWeights;
            Matrix4x4[] bindposes = mesh.bindposes;
            Transform[] bones = best.bones;
            if (vertices == null || vertices.Length == 0 ||
                boneWeights == null || boneWeights.Length != vertices.Length ||
                bindposes == null || bindposes.Length != bones.Length)
            {
                return null;
            }

            var result = new List<Vector3>(vertices.Length);
            var boneMatrices = new Matrix4x4[bones.Length];
            for (int b = 0; b < bones.Length; b++)
            {
                Transform bt = bones[b];
                boneMatrices[b] = bt != null ? bt.localToWorldMatrix * bindposes[b] : Matrix4x4.identity;
            }

            for (int i = 0; i < vertices.Length; i++)
            {
                BoneWeight bw = boneWeights[i];
                Vector3 worldPos = Vector3.zero;
                float total = 0f;
                if (bw.weight0 > 0f && bw.boneIndex0 >= 0 && bw.boneIndex0 < boneMatrices.Length)
                {
                    worldPos += boneMatrices[bw.boneIndex0].MultiplyPoint3x4(vertices[i]) * bw.weight0;
                    total += bw.weight0;
                }
                if (bw.weight1 > 0f && bw.boneIndex1 >= 0 && bw.boneIndex1 < boneMatrices.Length)
                {
                    worldPos += boneMatrices[bw.boneIndex1].MultiplyPoint3x4(vertices[i]) * bw.weight1;
                    total += bw.weight1;
                }
                if (bw.weight2 > 0f && bw.boneIndex2 >= 0 && bw.boneIndex2 < boneMatrices.Length)
                {
                    worldPos += boneMatrices[bw.boneIndex2].MultiplyPoint3x4(vertices[i]) * bw.weight2;
                    total += bw.weight2;
                }
                if (bw.weight3 > 0f && bw.boneIndex3 >= 0 && bw.boneIndex3 < boneMatrices.Length)
                {
                    worldPos += boneMatrices[bw.boneIndex3].MultiplyPoint3x4(vertices[i]) * bw.weight3;
                    total += bw.weight3;
                }
                if (total <= 0f) continue;
                result.Add(worldPos / total);
            }

            return result.Count >= 16 ? result : null;
        }

        /// <summary>昇順に並べた値から、指定した割合（0..1）の位置の値を線形補間で求める。空なら 0。</summary>
        private static float PercentileSorted(List<float> sorted, float p)
        {
            if (sorted.Count == 0) return 0f;
            if (sorted.Count == 1) return sorted[0];
            float idx = Mathf.Clamp01(p) * (sorted.Count - 1);
            int lo = Mathf.FloorToInt(idx);
            int hi = Mathf.Min(sorted.Count - 1, lo + 1);
            return Mathf.Lerp(sorted[lo], sorted[hi], idx - lo);
        }
    }
}
