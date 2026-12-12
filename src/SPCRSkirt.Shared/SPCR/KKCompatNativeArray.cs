#if KK || ENABLE_KK_COMPAT_NATIVE_ARRAY
using System;

namespace SPCR.KKCompat
{
    public enum Allocator
    {
        Temp = 0,
        TempJob = 1,
        Persistent = 2
    }

    public enum NativeArrayOptions
    {
        UninitializedMemory = 0,
        ClearMemory = 1
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class ReadOnlyAttribute : Attribute
    {
    }

    public struct NativeArray<T> : IDisposable where T : struct
    {
        private T[] _array;

        public NativeArray(int length, Allocator allocator, NativeArrayOptions options = NativeArrayOptions.ClearMemory)
        {
            if (length < 0)
            {
                throw new ArgumentOutOfRangeException("length", "NativeArray length must be non-negative.");
            }
            _array = new T[length];
        }

        public bool IsCreated
        {
            get { return _array != null; }
        }

        public int Length
        {
            get { return _array != null ? _array.Length : 0; }
        }

        public T this[int index]
        {
            get { return _array[index]; }
            set { _array[index] = value; }
        }

        public void Dispose()
        {
            _array = null;
        }
    }
}
#endif
