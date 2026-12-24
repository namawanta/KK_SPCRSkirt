using System;
using System.Threading;
using SPCRSkirt.Compat;

namespace SPCRSkirt.Deform
{
    /// <summary>
    /// メッシュ変形用の軽量な並列実行プール。
    /// 常駐ワーカーと呼び出し元スレッドで範囲を分割処理し、完了まで呼び出し元を待たせる。
    /// </summary>
    public static class SkirtDeformParallel
    {
        /// <summary>全ワーカーが共有する実行中ジョブの状態。1 つのインスタンスを使い回す。</summary>
        private sealed class Job
        {
            /// <summary>範囲 <c>[start, end)</c> を処理するデリゲート。</summary>
            public Action<int, int> Body;
            /// <summary>処理する要素の総数。</summary>
            public int Count;
            /// <summary>1 チャンクの要素数。</summary>
            public int ChunkSize;
            /// <summary>次に取り出すチャンクの開始位置。先頭チャンクは呼び出し元スレッドが処理する。</summary>
            public int Next;
            /// <summary>完了を報告していないワーカー数。</summary>
            public int Pending;
            /// <summary>ジョブを発行するたびに増える番号。</summary>
            public int Generation;
            /// <summary>実行中か。</summary>
            public volatile bool Active;
            /// <summary>ワーカーで発生した例外。</summary>
            public Exception Error;
            /// <summary>全ワーカーの完了を呼び出し元へ通知するイベント。</summary>
            public readonly CompatResetEvent Done = new CompatResetEvent(false);
        }

        /// <summary>常駐ワーカースレッドと起床用イベント。</summary>
        private sealed class Worker
        {
            /// <summary>ワーカースレッド。</summary>
            public Thread Thread;
            /// <summary>起床用イベント。</summary>
            public AutoResetEvent Wake;
            /// <summary>完了を報告済みのジョブ番号。停止時の二重報告を防ぐ。</summary>
            public int ReportedGeneration;
        }

        private static readonly object InitLock = new object();
        private static readonly object DispatchLock = new object();
        private static readonly Job SharedJob = new Job();
        private static Worker[] _workers;
        private static int _workerCount;
        private static volatile bool _isShutdown;

        /// <summary>並列実行を有効にするか。false の場合は呼び出し元スレッドだけで処理する。</summary>
        public static bool Enabled = true;
        /// <summary>自動分割時の最小チャンクサイズ。要素数がこの 2 倍未満なら並列化しない。</summary>
        public static int MinChunkSize = 32;

        /// <summary>ワーカースレッド数（呼び出し元スレッドは含まない）。未初期化の場合はここで初期化する。</summary>
        public static int WorkerCount
        {
            get
            {
                EnsureInitialized();
                return _workerCount;
            }
        }

        /// <summary>チャンクサイズを自動決定して <c>[0, count)</c> を並列処理する。</summary>
        public static void RunRange(int count, Action<int, int> body)
        {
            RunRange(count, -1, body);
        }

        /// <summary>
        /// <c>[0, count)</c> をチャンクに分割して並列処理し、全体の完了を待つ。
        /// 並列化の条件を満たさない場合は、呼び出し元スレッドで一括処理する。並列実行中に発生した例外は、完了を待ってから <see cref="InvalidOperationException"/> として送出する。
        /// </summary>
        /// <param name="count">処理する要素数。</param>
        /// <param name="chunkSize">1 チャンクの要素数。0 以下なら自動決定する。</param>
        /// <param name="body">範囲 <c>[start, end)</c> を処理するデリゲート。</param>
        public static void RunRange(int count, int chunkSize, Action<int, int> body)
        {
            if (body == null) return;
            if (count <= 0) return;

            EnsureInitialized();
            Worker[] pool = _workers;
            int workers = pool != null ? pool.Length : 0;
            if (!Enabled || _isShutdown || workers <= 0 || count < MinChunkSize * 2)
            {
                body(0, count);
                return;
            }

            if (chunkSize <= 0)
            {
                chunkSize = count / (workers * 4);
                if (chunkSize < MinChunkSize) chunkSize = MinChunkSize;
            }
            if (chunkSize <= 0) chunkSize = 1;
            if (chunkSize >= count)
            {
                body(0, count);
                return;
            }

            lock (DispatchLock)
            {
                pool = _workers;
                if (_isShutdown || pool == null || pool.Length == 0)
                {
                    body(0, count);
                    return;
                }
                workers = pool.Length;

                Job job = SharedJob;
                job.Done.Reset();
                job.Body = body;
                job.Count = count;
                job.ChunkSize = chunkSize;
                job.Next = chunkSize;
                job.Pending = workers;
                job.Error = null;
                job.Generation++;
                job.Active = true;

                for (int i = 0; i < workers; i++)
                {
                    var wake = pool[i]?.Wake;
                    if (wake != null)
                    {
                        wake.Set();
                    }
                }

                Exception mainError = null;
                try
                {
                    body(0, chunkSize);
                }
                catch (Exception ex)
                {
                    mainError = ex;
                }

                job.Done.Wait();
                job.Active = false;
                Exception error = mainError ?? job.Error;
                job.Body = null;
                if (error != null) throw new InvalidOperationException("Parallel worker failed.", error);
            }
        }

        /// <summary>
        /// ワーカーを停止し、起床用イベントを解放する。以後の実行は呼び出し元スレッドだけで行う。
        /// 各スレッドの終了は最大 500 ms 待ち、終了しなかったワーカーのイベントは解放しない。
        /// </summary>
        public static void Shutdown()
        {
            Worker[] workersToStop;
            lock (InitLock)
            {
                if (_isShutdown) return;
                _isShutdown = true;
                workersToStop = _workers;
                _workers = null;
                _workerCount = 0;
            }

            if (workersToStop != null)
            {
                for (int i = 0; i < workersToStop.Length; i++)
                {
                    var w = workersToStop[i];
                    if (w != null && w.Wake != null)
                    {
                        w.Wake.Set();
                    }
                }

                for (int i = 0; i < workersToStop.Length; i++)
                {
                    var w = workersToStop[i];
                    if (w == null) continue;
                    bool exited = true;
                    if (w.Thread != null && w.Thread.IsAlive)
                    {
                        exited = w.Thread.Join(500);
                    }
                    if (exited && w.Wake != null)
                    {
                        w.Wake.Close();
                        w.Wake = null;
                    }
                }
            }
        }

        /// <summary>初回利用時にワーカーを起動する。ワーカー数は論理プロセッサ数 - 4 を 0..3 に制限した値とする。</summary>
        private static void EnsureInitialized()
        {
            if (_workers != null || _isShutdown) return;

            lock (InitLock)
            {
                if (_workers != null || _isShutdown) return;

                int target = Environment.ProcessorCount - 4;
                if (target > 3) target = 3;
                if (target < 0) target = 0;

                if (target <= 0)
                {
                    _workerCount = 0;
                    _workers = new Worker[0];
                    return;
                }

                _workers = new Worker[target];
                for (int i = 0; i < target; i++)
                {
                    var worker = new Worker { Wake = new AutoResetEvent(false) };
                    worker.Thread = new Thread(WorkerLoop);
                    worker.Thread.IsBackground = true;
                    worker.Thread.Name = "SkirtDeformWorker" + i;
                    worker.Thread.Start(worker);
                    _workers[i] = worker;
                }
                _workerCount = target;
            }
        }

        /// <summary>
        /// ワーカーの本体。起床のたびに共有ジョブからチャンクを取り出して処理し、最後のワーカーが完了を通知する。
        /// 例外が発生した場合は残りのチャンクの取得を打ち切る。停止時は、実行中のジョブに未報告であれば完了だけを報告して終了する。
        /// </summary>
        private static void WorkerLoop(object state)
        {
            var worker = (Worker)state;
            while (true)
            {
                worker.Wake.WaitOne();

                Job job = SharedJob;
                if (_isShutdown)
                {
                    if (job.Active && worker.ReportedGeneration != job.Generation)
                    {
                        worker.ReportedGeneration = job.Generation;
                        if (Interlocked.Decrement(ref job.Pending) == 0)
                        {
                            job.Done.Set();
                        }
                    }
                    return;
                }

                Action<int, int> body = job.Body;
                int count = job.Count;
                int chunk = job.ChunkSize;

                if (body != null && count > 0)
                {
                    while (true)
                    {
                        int start = Interlocked.Add(ref job.Next, chunk) - chunk;
                        if (start >= count) break;
                        int end = start + chunk;
                        if (end > count) end = count;

                        try
                        {
                            body(start, end);
                        }
                        catch (Exception ex)
                        {
                            if (job.Error == null) job.Error = ex;
                            Interlocked.Exchange(ref job.Next, count);
                            break;
                        }
                    }
                }

                worker.ReportedGeneration = job.Generation;
                if (Interlocked.Decrement(ref job.Pending) == 0)
                {
                    job.Done.Set();
                }
            }
        }
    }
}
