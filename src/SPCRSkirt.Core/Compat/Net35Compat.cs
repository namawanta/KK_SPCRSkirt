using System;
using System.Threading;

namespace SPCRSkirt.Compat
{
    public static class CompatArray<T>
    {
        public static readonly T[] Empty = new T[0];
    }

    public static class CompatString
    {
        public static bool IsNullOrWhiteSpace(string value)
        {
#if NET35 || FORCE_NET35_SHIMS
            if (value == null) return true;
            for (int i = 0; i < value.Length; i++)
            {
                if (!char.IsWhiteSpace(value[i])) return false;
            }
            return true;
#else
            return string.IsNullOrWhiteSpace(value);
#endif
        }
    }

    public sealed class CompatResetEvent : IDisposable
    {
#if NET35 || FORCE_NET35_SHIMS
        private const int SpinCount = 256;
        private readonly object _gate = new object();
        private readonly ManualResetEvent _event;
        private int _state;
        private int _waiters;
        private bool _disposed;

        public CompatResetEvent(bool initialState)
        {
            _state = initialState ? 1 : 0;
            _event = new ManualResetEvent(initialState);
        }

        public bool IsSet
        {
            get { return Thread.VolatileRead(ref _state) != 0; }
        }

        public void Set()
        {
            Thread.VolatileWrite(ref _state, 1);
            Thread.MemoryBarrier();
            if (Thread.VolatileRead(ref _waiters) > 0)
            {
                lock (_gate)
                {
                    if (!_disposed && Thread.VolatileRead(ref _state) != 0)
                    {
                        _event.Set();
                    }
                }
            }
        }

        public void Reset()
        {
            lock (_gate)
            {
                Thread.VolatileWrite(ref _state, 0);
                if (!_disposed)
                {
                    _event.Reset();
                }
            }
        }

        public void Wait()
        {
            if (Thread.VolatileRead(ref _state) != 0) return;

            for (int i = 0; i < SpinCount; i++)
            {
                Thread.SpinWait(16);
                if (Thread.VolatileRead(ref _state) != 0) return;
            }

            Interlocked.Increment(ref _waiters);
            try
            {
                while (Thread.VolatileRead(ref _state) == 0)
                {
                    bool shouldWait;
                    lock (_gate)
                    {
                        if (_disposed || Thread.VolatileRead(ref _state) != 0) break;
                        _event.Reset();
                        shouldWait = Thread.VolatileRead(ref _state) == 0;
                        if (!shouldWait) break;
                    }
                    _event.WaitOne();
                }
            }
            finally
            {
                Interlocked.Decrement(ref _waiters);
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                _event.Close();
            }
        }
#else
        private readonly ManualResetEventSlim _inner;
        private bool _disposed;

        public CompatResetEvent(bool initialState)
        {
            _inner = new ManualResetEventSlim(initialState);
        }

        public bool IsSet
        {
            get { return _inner.IsSet; }
        }

        public void Set()
        {
            _inner.Set();
        }

        public void Reset()
        {
            _inner.Reset();
        }

        public void Wait()
        {
            _inner.Wait();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _inner.Dispose();
        }
#endif
    }
}
