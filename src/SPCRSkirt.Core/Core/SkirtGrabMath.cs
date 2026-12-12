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
    }
}
