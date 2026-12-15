using System;

namespace SPCRSkirt.Core
{
    public static class SkirtGrabMath
    {
        public const float PinVelocityRetain = 0.8f;

        public const int MaskStructuralVertical = 1 << 0;
        public const int MaskStructuralHorizontal = 1 << 1;
        public const int MaskShear = 1 << 2;
        public const int MaskBendingVertical = 1 << 3;
        public const int MaskBendingHorizontal = 1 << 4;

        public static void ApplyPin(
            ref float currentX, ref float currentY, ref float currentZ,
            ref float previousX, ref float previousY, ref float previousZ,
            float targetX, float targetY, float targetZ,
            float weight)
        {
            if (weight <= 0f) return;
            if (weight > 1f) weight = 1f;

            currentX += (targetX - currentX) * weight;
            currentY += (targetY - currentY) * weight;
            currentZ += (targetZ - currentZ) * weight;

            float velocityRetain = weight * PinVelocityRetain;
            previousX += (currentX - previousX) * velocityRetain;
            previousY += (currentY - previousY) * velocityRetain;
            previousZ += (currentZ - previousZ) * velocityRetain;
        }

        public static float ComputeSubstepPinWeight(float weight, int totalApplications)
        {
            if (weight <= 0f) return 0f;
            if (weight >= 1f) return 1f;
            if (totalApplications <= 1) return weight;
            return 1f - (float)Math.Pow(1.0 - weight, 1.0 / totalApplications);
        }

        public static void ClampToReach(
            float rootX, float rootY, float rootZ,
            float maxReach,
            ref float targetX, ref float targetY, ref float targetZ)
        {
            if (maxReach <= 0f) return;

            float dx = targetX - rootX;
            float dy = targetY - rootY;
            float dz = targetZ - rootZ;
            float sqrDistance = dx * dx + dy * dy + dz * dz;
            if (sqrDistance <= maxReach * maxReach) return;

            float distance = (float)Math.Sqrt(sqrDistance);
            if (distance <= 1e-8f) return;

            float scale = maxReach / distance;
            targetX = rootX + dx * scale;
            targetY = rootY + dy * scale;
            targetZ = rootZ + dz * scale;
        }

        public static int ResolveChainDepthIndex(int chainLength, float depthRatio)
        {
            if (chainLength <= 0) return -1;

            int last = chainLength - 1;
            int first = last > 0 ? 1 : 0;
            if (last <= first) return last;

            float ratio = depthRatio;
            if (ratio < 0f) ratio = 0f;
            else if (ratio > 1f) ratio = 1f;

            int pos = (int)Math.Round(first + (last - first) * ratio);
            if (pos < first) pos = first;
            else if (pos > last) pos = last;
            return pos;
        }

        public static float ComputeChainDepthRatio(int chainLength, int depthIndex)
        {
            if (chainLength <= 0) return 1f;

            int last = chainLength - 1;
            int first = last > 0 ? 1 : 0;
            if (last <= first) return 1f;

            float ratio = (float)(depthIndex - first) / (last - first);
            if (ratio < 0f) ratio = 0f;
            else if (ratio > 1f) ratio = 1f;
            return ratio;
        }

        public static bool EvaluateGrabRearm(
            bool rearmRequired,
            bool enabled,
            float weight,
            float weightEpsilon,
            out bool nextRearmRequired)
        {
            if (!rearmRequired)
            {
                nextRearmRequired = false;
                return false;
            }

            if (!enabled || weight <= weightEpsilon)
            {
                nextRearmRequired = false;
            }
            else
            {
                nextRearmRequired = true;
            }

            return true;
        }

        public static bool IsWithinRadius(
            float pointX, float pointY, float pointZ,
            float targetX, float targetY, float targetZ,
            float radius)
        {
            if (radius <= 0f) return false;

            float dx = pointX - targetX;
            float dy = pointY - targetY;
            float dz = pointZ - targetZ;
            return dx * dx + dy * dy + dz * dz <= radius * radius;
        }

        public static void ApplyAllConstraint(
            float allValue, float curveScale, int mask,
            ref float structuralVertical, ref float structuralHorizontal, ref float shear,
            ref float bendingVertical, ref float bendingHorizontal)
        {
            float value = allValue * curveScale * 0.5f;
            if ((mask & MaskStructuralVertical) != 0) structuralVertical = value;
            if ((mask & MaskStructuralHorizontal) != 0) structuralHorizontal = value;
            if ((mask & MaskShear) != 0) shear = value;
            if ((mask & MaskBendingVertical) != 0) bendingVertical = value;
            if ((mask & MaskBendingHorizontal) != 0) bendingHorizontal = value;
        }

        // ---- トポロジ別チェーン追従（グループ内インスタンス間） --------------------------------

        /// <summary>
        /// プライマリインスタンスのチェーン index を、別トポロジ／別チェーン数の
        /// インスタンスのチェーン index へ決定論的にマップする。
        /// </summary>
        /// <param name="topology">対象インスタンスのトポロジ。</param>
        /// <param name="primaryChainIndex">プライマリインスタンス側のチェーン index。</param>
        /// <param name="primaryChainCount">プライマリインスタンスのチェーン本数。</param>
        /// <param name="targetChainCount">対象インスタンスのチェーン本数。</param>
        /// <param name="targetInitialAnglesRad">対象インスタンスの各チェーンの初期重心偏角（rad）。</param>
        /// <param name="primaryInitialAngleRad">プライマリインスタンスの対象チェーンの初期重心偏角（rad）。</param>
        /// <returns>対象インスタンスのチェーン index。解決不能時は -1。</returns>
        public static int MapChainAcrossTopology(
            SkirtChainTopology topology,
            int primaryChainIndex,
            int primaryChainCount,
            int targetChainCount,
            float[] targetInitialAnglesRad,
            float primaryInitialAngleRad)
        {
            if (targetChainCount <= 0) return -1;
            if (primaryChainIndex < 0) return -1;

            // OpenSheet（および 1 本鎖）は正規化比率で写像する。
            if (topology != SkirtChainTopology.Ring)
            {
                if (primaryChainCount <= 1) return 0;
                float ratio = (float)primaryChainIndex / (primaryChainCount - 1);
                if (ratio < 0f) ratio = 0f;
                else if (ratio > 1f) ratio = 1f;
                int mapped = (int)Math.Round(ratio * (targetChainCount - 1));
                if (mapped < 0) mapped = 0;
                else if (mapped >= targetChainCount) mapped = targetChainCount - 1;
                return mapped;
            }

            // Ring は初期重心偏角が最も近いチェーンへマップする。
            if (targetInitialAnglesRad == null || targetInitialAnglesRad.Length < targetChainCount) return -1;

            int best = -1;
            float bestDelta = float.MaxValue;
            for (int i = 0; i < targetChainCount; i++)
            {
                float delta = Math.Abs(NormalizeAngleDelta(targetInitialAnglesRad[i] - primaryInitialAngleRad));
                if (delta < bestDelta)
                {
                    bestDelta = delta;
                    best = i;
                }
            }
            return best;
        }

        /// <summary>角度差を (-pi, pi] へ正規化する。</summary>
        private static float NormalizeAngleDelta(float delta)
        {
            const float twoPi = (float)(Math.PI * 2.0);
            while (delta > Math.PI) delta -= twoPi;
            while (delta <= -Math.PI) delta += twoPi;
            return delta;
        }

        /// <summary>
        /// Pick 基準値と現在値が一致するか（Timeline シーク耐性の決定論アンカー判定）。
        /// </summary>
        public static bool IsPickAnchorUnchanged(
            int chainIndex, int pickChainIndex,
            float depthRatio, float pickDepthRatio,
            float epsilon)
        {
            if (chainIndex != pickChainIndex) return false;
            return Math.Abs(depthRatio - pickDepthRatio) < epsilon;
        }

        /// <summary>
        /// StudioItem のワールド座標をスケール非依存で算出する:
        /// <c>targetPos + targetRot * localOffset</c>。
        /// <c>Transform.TransformPoint</c> は親の非一様／縮小スケールで LocalOffset を歪めるため使わない（E9）。
        /// Unity 非依存の float/ref 版で、KK net35・オフラインテスト両対応。
        /// </summary>
        public static void ComputeGrabTargetPosition(
            float posX, float posY, float posZ,
            float rotX, float rotY, float rotZ, float rotW,
            float offsetX, float offsetY, float offsetZ,
            out float resultX, out float resultY, out float resultZ)
        {
            // q * v（クォータニオン回転の標準展開）。SkirtQuat.InverseRotate の共役なし版。
            float tx = 2f * (rotY * offsetZ - rotZ * offsetY);
            float ty = 2f * (rotZ * offsetX - rotX * offsetZ);
            float tz = 2f * (rotX * offsetY - rotY * offsetX);
            float rx = offsetX + rotW * tx + (rotY * tz - rotZ * ty);
            float ry = offsetY + rotW * ty + (rotZ * tx - rotX * tz);
            float rz = offsetZ + rotW * tz + (rotX * ty - rotY * tx);
            resultX = posX + rx;
            resultY = posY + ry;
            resultZ = posZ + rz;
        }

        /// <summary>
        /// 外部 Grab ターゲットのキャッシュ署名
        /// (TargetType, TargetObjectKey, TargetSubPath, TargetGroupId) が前回から変化したかを値比較する。
        /// 文字列は Ordinal・null を空文字へ正規化。キャッシュ破棄＋スロットロック解除トリガ用。
        /// </summary>
        public static bool ExternalSignatureChanged(
            int typeA, int keyA, string subPathA, string groupIdA,
            int typeB, int keyB, string subPathB, string groupIdB)
        {
            if (typeA != typeB || keyA != keyB) return true;
            if (!string.Equals(subPathA ?? string.Empty, subPathB ?? string.Empty, StringComparison.Ordinal)) return true;
            if (!string.Equals(groupIdA ?? string.Empty, groupIdB ?? string.Empty, StringComparison.Ordinal)) return true;
            return false;
        }
    }
}
