using System;
using System.Collections.Generic;
using SPCRSkirt.Config;
using UnityEngine;

namespace SPCRSkirt.Collider
{
    public static class BodyMeshColliderFitter
    {
        public class FittedColliderSpec
        {
            public string Name;
            public ColliderRegion Region;
            public Transform HostBone;
            public Vector3 LocalCenter;
            public Quaternion LocalRotation;
            public float BaseRadius;
            public float BaseTailRadius;
            public float BaseHeight;
            public float FitHostScale;
            public bool MonitorPoseSnap;
            public int SampledVertexCount;
        }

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
            HandR = 1 << 12
        }

        public static float MeanAbsScale(Vector3 s)
        {
            return Mathf.Max(0.001f, (Mathf.Abs(s.x) + Mathf.Abs(s.y) + Mathf.Abs(s.z)) / 3f);
        }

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
            bool includeHandArm = config != null && config.IncludeHandArmColliders;
            Transform forearmL = includeHandArm ? FindBone(boneMap, "cf_j_forearm01_L", "cm_j_forearm01_L") : null;
            Transform forearmR = includeHandArm ? FindBone(boneMap, "cf_j_forearm01_R", "cm_j_forearm01_R") : null;
            Transform handL = includeHandArm ? FindBone(boneMap, "cf_j_hand_L", "cm_j_hand_L") : null;
            Transform handR = includeHandArm ? FindBone(boneMap, "cf_j_hand_R", "cm_j_hand_R") : null;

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
            var forearmLVerts = includeHandArm ? new List<Vector3>(512) : null;
            var forearmRVerts = includeHandArm ? new List<Vector3>(512) : null;
            var handLVerts = includeHandArm ? new List<Vector3>(512) : null;
            var handRVerts = includeHandArm ? new List<Vector3>(512) : null;

            for (int i = 0; i < vertices.Length; i++)
            {
                BoneWeight bw = boneWeights[i];

                float wThighL = 0f, wThighR = 0f;
                float wCalfL = 0f, wCalfR = 0f;
                float wButtL = 0f, wButtR = 0f;
                float wPelvis = 0f, wWaist = 0f, wUpperWaist = 0f;
                float wForearmL = 0f, wForearmR = 0f, wHandL = 0f, wHandR = 0f;

                AccumulateWeight(bw.boneIndex0, bw.weight0, boneRegions, ref wThighL, ref wThighR, ref wCalfL, ref wCalfR, ref wButtL, ref wButtR, ref wPelvis, ref wWaist, ref wUpperWaist, ref wForearmL, ref wForearmR, ref wHandL, ref wHandR);
                AccumulateWeight(bw.boneIndex1, bw.weight1, boneRegions, ref wThighL, ref wThighR, ref wCalfL, ref wCalfR, ref wButtL, ref wButtR, ref wPelvis, ref wWaist, ref wUpperWaist, ref wForearmL, ref wForearmR, ref wHandL, ref wHandR);
                AccumulateWeight(bw.boneIndex2, bw.weight2, boneRegions, ref wThighL, ref wThighR, ref wCalfL, ref wCalfR, ref wButtL, ref wButtR, ref wPelvis, ref wWaist, ref wUpperWaist, ref wForearmL, ref wForearmR, ref wHandL, ref wHandR);
                AccumulateWeight(bw.boneIndex3, bw.weight3, boneRegions, ref wThighL, ref wThighR, ref wCalfL, ref wCalfR, ref wButtL, ref wButtR, ref wPelvis, ref wWaist, ref wUpperWaist, ref wForearmL, ref wForearmR, ref wHandL, ref wHandR);

                bool mThighL = wThighL >= 0.40f;
                bool mThighR = wThighR >= 0.40f;
                bool mCalfL = wCalfL >= 0.40f;
                bool mCalfR = wCalfR >= 0.40f;
                bool mButtL = wButtL >= 0.25f;
                bool mButtR = wButtR >= 0.25f;
                bool mPelvis = wPelvis >= 0.35f;
                bool mWaist = wWaist >= 0.35f;
                bool mUpperWaist = wUpperWaist >= 0.35f;
                bool mForearmL = includeHandArm && wForearmL >= 0.40f;
                bool mForearmR = includeHandArm && wForearmR >= 0.40f;
                bool mHandL = includeHandArm && wHandL >= 0.35f;
                bool mHandR = includeHandArm && wHandR >= 0.35f;

                if (!mThighL && !mThighR && !mCalfL && !mCalfR && !mButtL && !mButtR && !mPelvis && !mWaist && !mUpperWaist &&
                    !mForearmL && !mForearmR && !mHandL && !mHandR)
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
            }

            // 1. Thigh & Calf tapered capsules
            TryAddLimbSpec(specs, "Fitted_Thigh_L", ColliderRegion.Thigh, thighL, kneeL, thighLVerts, true);
            TryAddLimbSpec(specs, "Fitted_Thigh_R", ColliderRegion.Thigh, thighR, kneeR, thighRVerts, true);

            if (config == null || config.IncludeCalfColliders)
            {
                TryAddLimbSpec(specs, "Fitted_Calf_L", ColliderRegion.Thigh, kneeL, ankleL, calfLVerts, false);
                TryAddLimbSpec(specs, "Fitted_Calf_R", ColliderRegion.Thigh, kneeR, ankleR, calfRVerts, false);
            }

            // 2. Pelvis orthonormal basis for Pelvis, Waist, UpperWaist, and Buttocks
            bool hasPelvisFront = false;
            float wPelvisFront = 0f;

            if (waist02 != null)
            {
                ComputePelvisBasis(waist02, thighL, thighR, waist01, spine01, buttLVerts, buttRVerts, out Vector3 axisR, out Vector3 axisU, out Vector3 axisF);
                var pelvisSpec = FitHorizontalTorsoCapsule("Fitted_Pelvis", waist02, pelvisVerts, axisR, axisU, axisF, 0.88f, out float pFront);
                if (pelvisSpec != null)
                {
                    specs.Add(pelvisSpec);
                    hasPelvisFront = true;
                    wPelvisFront = pFront;
                }

                // Buttocks hosted on waist02 using the same orthonormal basis
                var buttLSpec = FitButtSphere("Fitted_Butt_L", -1f, waist02, buttLVerts, axisR, axisU, axisF, hasPelvisFront, wPelvisFront);
                if (buttLSpec != null) specs.Add(buttLSpec);

                var buttRSpec = FitButtSphere("Fitted_Butt_R", 1f, waist02, buttRVerts, axisR, axisU, axisF, hasPelvisFront, wPelvisFront);
                if (buttRSpec != null) specs.Add(buttRSpec);
            }

            if (waist01 != null)
            {
                ComputePelvisBasis(waist01, thighL, thighR, waist01, spine01, buttLVerts, buttRVerts, out Vector3 axisR, out Vector3 axisU, out Vector3 axisF);
                var waistSpec = FitHorizontalTorsoCapsule("Fitted_Waist", waist01, waistVerts, axisR, axisU, axisF, 0.82f, out _);
                if (waistSpec != null) specs.Add(waistSpec);
            }

            if (config != null && config.IncludeWaistUpperColliders && spine01 != null)
            {
                ComputePelvisBasis(spine01, thighL, thighR, waist01, spine01, buttLVerts, buttRVerts, out Vector3 axisR, out Vector3 axisU, out Vector3 axisF);
                var upperSpec = FitHorizontalTorsoCapsule("Fitted_UpperWaist", spine01, upperWaistVerts, axisR, axisU, axisF, 0.85f, out _);
                if (upperSpec != null) specs.Add(upperSpec);
            }

            // 2.5 Forearms & Hands (optional)
            if (includeHandArm)
            {
                TryAddLimbSpec(specs, "Fitted_Forearm_L", ColliderRegion.Other, forearmL, handL, forearmLVerts, false);
                TryAddLimbSpec(specs, "Fitted_Forearm_R", ColliderRegion.Other, forearmR, handR, forearmRVerts, false);
                TryAddHandSpec(specs, "Fitted_Hand_L", handL, handLVerts);
                TryAddHandSpec(specs, "Fitted_Hand_R", handR, handRVerts);
            }

            // 3. Floor sphere
            if ((config == null || config.IncludeFloorCollider) && root != null)
            {
                specs.Add(new FittedColliderSpec
                {
                    Name = "Fitted_Floor",
                    Region = ColliderRegion.Floor,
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

            return mask;
        }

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
            ref float wHandR)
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
        }

        private static Vector3 ToRigidFrame(Transform host, Vector3 worldPos)
        {
            return Quaternion.Inverse(host.rotation) * (worldPos - host.position);
        }

        private static void TryAddLimbSpec(
            List<FittedColliderSpec> specs,
            string name,
            ColliderRegion region,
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
                Region = region,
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

            // Mandatory polarity check: buttocks must lie in -axisF so +axisF is strictly Forward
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

        private static FittedColliderSpec FitHorizontalTorsoCapsule(
            string name,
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
                Region = ColliderRegion.Waist,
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

        private static FittedColliderSpec FitButtSphere(
            string name,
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
                Region = ColliderRegion.Butt,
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

        private static void TryAddHandSpec(
            List<FittedColliderSpec> specs,
            string name,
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
                Region = ColliderRegion.Other,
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
