#if KK || ENABLE_KK_COMPAT_NATIVE_ARRAY
using System;

namespace SPCR.KKCompat
{
    /// <summary>Unity の <c>Allocator</c> と同名の互換 enum。KK 版の <see cref="NativeArray{T}"/> はマネージ配列のため、値による動作の違いはない。</summary>
    public enum Allocator
    {
        /// <summary>1 フレーム以内の一時確保。</summary>
        Temp = 0,
        /// <summary>短期間の Job 用の一時確保。</summary>
        TempJob = 1,
        /// <summary>明示的に破棄するまで保持する確保。</summary>
        Persistent = 2
    }

    /// <summary>Unity の <c>NativeArrayOptions</c> と同名の互換 enum。KK 版では配列が常に 0 初期化されるため、値による動作の違いはない。</summary>
    public enum NativeArrayOptions
    {
        /// <summary>確保時に内容を初期化しない指定。</summary>
        UninitializedMemory = 0,
        /// <summary>確保時に内容を 0 で初期化する指定。</summary>
        ClearMemory = 1
    }

    /// <summary>Unity の <c>[ReadOnly]</c> と同名の互換属性。KK 版では目印のみで、書き込みの検査は行わない。</summary>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class ReadOnlyAttribute : Attribute
    {
    }

    /// <summary>
    /// Unity の <c>NativeArray&lt;T&gt;</c> のうち、本プラグインが使う機能だけをマネージ配列で再現した KK 用の互換型。
    /// 構造体をコピーしても内部の配列は共有される。
    /// </summary>
    /// <typeparam name="T">要素の型。</typeparam>
    public struct NativeArray<T> : IDisposable where T : struct
    {
        private T[] _array;

        /// <summary>指定した長さの配列を確保する。<paramref name="allocator"/> と <paramref name="options"/> は互換のために受け取るだけで使用しない。</summary>
        public NativeArray(int length, Allocator allocator, NativeArrayOptions options = NativeArrayOptions.ClearMemory)
        {
            if (length < 0)
            {
                throw new ArgumentOutOfRangeException("length", "NativeArray length must be non-negative.");
            }
            _array = new T[length];
        }

        /// <summary>配列が確保済みか。</summary>
        public bool IsCreated
        {
            get { return _array != null; }
        }

        /// <summary>要素数。未確保の場合は 0。</summary>
        public int Length
        {
            get { return _array != null ? _array.Length : 0; }
        }

        /// <summary>指定した番号の要素を読み書きする。</summary>
        public T this[int index]
        {
            get { return _array[index]; }
            set { _array[index] = value; }
        }

        /// <summary>内部配列への参照を外す。同じ配列を共有する他のコピーには影響しない。</summary>
        public void Dispose()
        {
            _array = null;
        }
    }
}
#endif
