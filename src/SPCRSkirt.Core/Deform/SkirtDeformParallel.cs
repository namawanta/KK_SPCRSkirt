using System;
using System.Threading;
using SPCRSkirt.Compat;

namespace SPCRSkirt.Deform
{
    public static class SkirtDeformParallel
    {
        private sealed class Job
        {
            public Action<int, int> Body;
            public int Count;
            public int ChunkSize;
            public int Next;
            public int Pending;
            public int Generation;
            public volatile bool Active;
            public Exception Error;
            public readonly CompatResetEvent Done = new CompatResetEvent(false);
        }

        private sealed class Worker
        {
            public Thread Thread;
            public AutoResetEvent Wake;
            public int ReportedGeneration;
        }

        private static readonly object InitLock = new object();
        private static readonly object DispatchLock = new object();
        private static readonly Job SharedJob = new Job();
        private static Worker[] _workers;
        private static int _workerCount;
        private static volatile bool _isShutdown;

        public static bool Enabled = true;
        public static int MinChunkSize = 32;

        public static int WorkerCount
        {
            get
            {
                EnsureInitialized();
                return _workerCount;
            }
        }

        public static void RunRange(int count, Action<int, int> body)
        {
            RunRange(count, -1, body);
        }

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
