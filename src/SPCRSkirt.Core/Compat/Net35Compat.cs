using System;
using System.Threading;

namespace SPCRSkirt.Compat
{
    /// <summary><c>Array.Empty&lt;T&gt;()</c> 相当の空配列を提供する互換ヘルパー（.NET 3.5 には存在しないため）。</summary>
    public static class CompatArray<T>
    {
        /// <summary>型ごとに 1 個だけ確保して使い回す長さ 0 の共有配列。</summary>
        public static readonly T[] Empty = new T[0];
    }

    /// <summary>.NET 3.5 に存在しない <c>string</c> 系 API の互換ヘルパー。</summary>
    public static class CompatString
    {
        /// <summary><c>string.IsNullOrWhiteSpace</c> 相当。null・空文字・空白文字のみの場合に true を返す。</summary>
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

    /// <summary>
    /// <c>ManualResetEventSlim</c> 相当の手動リセットイベント。
    /// .NET 3.5（または <c>FORCE_NET35_SHIMS</c>）では短いスピン後にカーネルイベントで待機する自前実装、それ以外では標準実装へ委譲する。
    /// </summary>
    public sealed class CompatResetEvent : IDisposable
    {
#if NET35 || FORCE_NET35_SHIMS
        private const int SpinCount = 256;
        private readonly object _gate = new object();
        private readonly ManualResetEvent _event;
        private int _state;
        private int _waiters;
        private bool _disposed;

        /// <summary>初期シグナル状態を指定して生成する。</summary>
        public CompatResetEvent(bool initialState)
        {
            _state = initialState ? 1 : 0;
            _event = new ManualResetEvent(initialState);
        }

        /// <summary>現在シグナル状態なら true。</summary>
        public bool IsSet
        {
            get { return Thread.VolatileRead(ref _state) != 0; }
        }

        /// <summary>
        /// シグナル状態にし、待機中のスレッドがあれば起床させる。
        /// 待機者がいない場合はロックもカーネルイベント操作も行わない。
        /// </summary>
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

        /// <summary>非シグナル状態へ戻す。</summary>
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

        /// <summary>
        /// シグナル状態になるまで待機する。
        /// まず一定回数スピンし、それでも未シグナルなら待機者数を登録してカーネルイベントで待つ。
        /// 破棄済みの場合は待機に入らずに戻る。
        /// </summary>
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

        /// <summary>内部のカーネルイベントを閉じる。多重呼び出しは無視する。</summary>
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

        /// <summary>初期シグナル状態を指定して生成する。</summary>
        public CompatResetEvent(bool initialState)
        {
            _inner = new ManualResetEventSlim(initialState);
        }

        /// <summary>現在シグナル状態なら true。</summary>
        public bool IsSet
        {
            get { return _inner.IsSet; }
        }

        /// <summary>シグナル状態にし、待機中のスレッドを起床させる。</summary>
        public void Set()
        {
            _inner.Set();
        }

        /// <summary>非シグナル状態へ戻す。</summary>
        public void Reset()
        {
            _inner.Reset();
        }

        /// <summary>シグナル状態になるまで待機する。</summary>
        public void Wait()
        {
            _inner.Wait();
        }

        /// <summary>内部イベントを破棄する。多重呼び出しは無視する。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _inner.Dispose();
        }
#endif
    }
}
