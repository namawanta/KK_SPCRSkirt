using System;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// 有効コライダーを 1 本の整数バッファへ詰めるための、ゼロ GC の入出力アダプタ。
    /// <c>[0, colliderCount)</c> = 点用の有効コライダー（SelfHand != 0 が先、続いて SelfHand == 0。それぞれ元の順序を保ち、inverse も含む）、
    /// <c>[colliderCount, 2 * colliderCount)</c> = 辺・面用の、inverse を除く有効コライダー（元の順序）。
    /// </summary>
    internal interface IColliderCompactSource
    {
        /// <summary>コライダーが有効か。</summary>
        bool IsEnabled(int index);
        /// <summary>自キャラの手のコライダー（SelfHand != 0）か。</summary>
        bool IsSelfHand(int index);
        /// <summary>内外を反転したコライダー（inverse）か。</summary>
        bool IsInverse(int index);
        /// <summary>バッファの指定位置へコライダー番号を書き込む。</summary>
        void Write(int offset, int colliderIndex);
    }

    /// <summary>P-2b の有効コライダー事前列挙規則（E3 / E4）を実装する純 C# の共通ロジック。</summary>
    internal static class SkirtColliderCompactLogic
    {
        /// <summary>論理長 N とは別に、物理バッファ長 <c>max(1, checked(2 * colliderCount))</c> を求める。</summary>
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
        /// 有効コライダーの番号を、1 本のバッファの前半 <c>[0, N)</c> と後半 <c>[N, 2N)</c> へ詰める。
        /// <paramref name="colliderCount"/> が 0 の場合は、ダミー要素を読み書きしない。
        /// </summary>
        /// <param name="source">コライダー情報の入力と、番号の書き込み先。</param>
        /// <param name="colliderCount">コライダー総数（論理長 N）。</param>
        /// <param name="pointCount">前半へ書き込んだ点用の件数。</param>
        /// <param name="edgeSurfaceCount">後半へ書き込んだ辺・面用の件数。</param>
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

            // パス 1（点）: 有効な自キャラの手コライダーを、元の順序（昇順）で先に並べる。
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

            // パス 2（点 + 辺・面）:
            // - 点: 自キャラの手以外の有効コライダーを、元の順序（昇順）で並べる（inverse も残す）。
            // - 辺・面: inverse を除く有効コライダーを、元の順序（昇順）で並べる（自キャラの手も含む）。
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
