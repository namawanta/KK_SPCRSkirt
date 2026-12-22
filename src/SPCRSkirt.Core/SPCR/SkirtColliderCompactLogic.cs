using System;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// Zero-GC source/sink adapter for compacting active colliders into a single integer buffer:
    /// [0, colliderCount) = enabled colliders for points (SelfHand != 0 first, then SelfHand == 0, stable original order; inverse kept),
    /// [colliderCount, 2 * colliderCount) = enabled non-inverse colliders for edges &amp; surfaces (original order).
    /// </summary>
    internal interface IColliderCompactSource
    {
        bool IsEnabled(int index);
        bool IsSelfHand(int index);
        bool IsInverse(int index);
        void Write(int offset, int colliderIndex);
    }

    /// <summary>
    /// Pure C# core for P-2b active collider pre-enumeration rules (E3 / E4).
    /// </summary>
    internal static class SkirtColliderCompactLogic
    {
        /// <summary>
        /// Computes the physical buffer length max(1, checked(2 * colliderCount)) separated from logical length N.
        /// </summary>
        public static int ComputeBufferLength(int colliderCount)
        {
            if (colliderCount < 0)
            {
                throw new ArgumentOutOfRangeException("colliderCount", "Collider count must be non-negative.");
            }
            int logical = checked(2 * colliderCount);
            return logical > 1 ? logical : 1;
        }

        /// <summary>
        /// Compacts active collider indices into the front [0, N) and back [N, 2N) halves of a single buffer.
        /// Never reads or writes the dummy slot when colliderCount == 0.
        /// </summary>
        public static void Compact<TSource>(
            ref TSource source,
            int colliderCount,
            out int pointCount,
            out int edgeSurfaceCount)
            where TSource : struct, IColliderCompactSource
        {
            pointCount = 0;
            edgeSurfaceCount = 0;
            if (colliderCount <= 0)
            {
                return;
            }

            // Pass 1 (points): enabled self-hand colliders first in ascending original order.
            for (int i = 0; i < colliderCount; ++i)
            {
                if (!source.IsEnabled(i))
                {
                    continue;
                }
                if (source.IsSelfHand(i))
                {
                    source.Write(pointCount++, i);
                }
            }

            // Pass 2 (points + edge/surface):
            // - Points: enabled non-self-hand colliders in ascending original order (inverse colliders kept).
            // - Edges & Surfaces: all enabled non-inverse colliders in ascending original order (including self-hand).
            for (int i = 0; i < colliderCount; ++i)
            {
                if (!source.IsEnabled(i))
                {
                    continue;
                }
                if (!source.IsSelfHand(i))
                {
                    source.Write(pointCount++, i);
                }
                if (!source.IsInverse(i))
                {
                    source.Write(colliderCount + edgeSurfaceCount++, i);
                }
            }
        }
    }
}
