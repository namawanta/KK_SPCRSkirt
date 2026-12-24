using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using SPCRSkirt.Core;

namespace SPCRSkirt.Deform
{
    /// <summary>第 2 層（L2）変形の稼働状況。</summary>
    public enum Layer2AvailabilityState
    {
        /// <summary>全体設定またはグループ設定で L2 が無効。</summary>
        Disabled = 0,
        /// <summary>L2 は有効だが、現在の設定での構築が済んでおらず判断できない。</summary>
        Undetermined = 1,
        /// <summary>構築済みで、稼働可能なデフォーマが 0 件と確定した。</summary>
        ConfirmedZero = 2,
        /// <summary>稼働可能なデフォーマが 1 件以上ある。</summary>
        Operational = 3
    }

    /// <summary>手・前腕の押し込み（outer pusher）を L2 と第 1 層（L1）のどちらが担当するかの解決結果。</summary>
    public struct OuterPusherResolution
    {
        /// <summary>L2 の稼働状況。</summary>
        public Layer2AvailabilityState Availability;
        /// <summary>稼働可能なデフォーマ数。L2 が無効または未構築の場合は 0。</summary>
        public int OperationalDeformerCount;
        /// <summary>全体設定とグループ設定の両方で L2 が有効か。</summary>
        public bool EffectiveLayer2Enabled;
        /// <summary>稼働可能なデフォーマが 1 件以上あるか。</summary>
        public bool HasOperationalDeformer;
        /// <summary>L2 が手・前腕の押し込みを担当するか。</summary>
        public bool EffectiveUseHandArmOuterPusher;
        /// <summary>L2 の稼働が 0 件と確定したため、L1 が押し込みを代行するか。</summary>
        public bool FallbackToLayer1;
    }

    /// <summary>他キャラクターへ手足のコライダーを供給する方式。</summary>
    public enum OtherCharacterSupplyMode
    {
        /// <summary>供給しない（破棄済みまたは非表示）。</summary>
        None = 0,
        /// <summary>SPCR の共有コライダープールから供給する。</summary>
        SharedPool = 1,
        /// <summary>ゲーム標準の DynamicBone コライダーから供給する。</summary>
        VanillaDynamicBone = 2
    }

    /// <summary>プールのジオメトリが、どのフレーム・初期化世代・フィット世代で更新されたかを表すキー。</summary>
    public struct PoolGeometryFreshnessKey : IEquatable<PoolGeometryFreshnessKey>
    {
        /// <summary>更新したフレーム番号。</summary>
        public int FrameCount;
        /// <summary>プールの初期化世代。</summary>
        public int InitGeneration;
        /// <summary>コライダーのフィット世代。</summary>
        public int FitGeneration;

        /// <summary>フレーム番号と各世代を指定して生成する。</summary>
        public PoolGeometryFreshnessKey(int frameCount, int initGeneration, int fitGeneration)
        {
            FrameCount = frameCount;
            InitGeneration = initGeneration;
            FitGeneration = fitGeneration;
        }

        /// <summary>どの状態とも一致しない無効なキー。</summary>
        public static PoolGeometryFreshnessKey Invalid
        {
            get { return new PoolGeometryFreshnessKey(-1, 0, 0); }
        }

        /// <summary>現在のフレームと世代で更新済みか。フレーム番号が負、または世代が 0 以下の場合は常に false。</summary>
        public bool IsFreshFor(int currentFrame, int currentInitGeneration, int currentFitGeneration)
        {
            return currentFrame >= 0
                && currentInitGeneration > 0
                && currentFitGeneration > 0
                && FrameCount == currentFrame
                && InitGeneration == currentInitGeneration
                && FitGeneration == currentFitGeneration;
        }

        /// <summary>全項目が一致するか。</summary>
        public bool Equals(PoolGeometryFreshnessKey other)
        {
            return FrameCount == other.FrameCount
                && InitGeneration == other.InitGeneration
                && FitGeneration == other.FitGeneration;
        }

        /// <summary>同じ型で、全項目が一致するか。</summary>
        public override bool Equals(object obj)
        {
            return obj is PoolGeometryFreshnessKey && Equals((PoolGeometryFreshnessKey)obj);
        }

        /// <summary>全項目から求めたハッシュ値を返す。</summary>
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = FrameCount;
                hash = (hash * 397) ^ InitGeneration;
                hash = (hash * 397) ^ FitGeneration;
                return hash;
            }
        }
    }

    /// <summary>L2 診断カウンタの種類。</summary>
    public enum Layer2Counter
    {
        /// <summary>変形結果をアップロードした回数。</summary>
        WorkUploads = 0,
        /// <summary>元の形状を複製メッシュへ書き戻した回数。</summary>
        OriginalUploads,
        /// <summary>変化が小さくアップロードを省略した回数。</summary>
        SettleSkips,
        /// <summary>変形のない状態が続き、表示の復元を省略した回数。</summary>
        RestSkips,
        /// <summary>ステップごとの有効グループ数の合計。</summary>
        ActiveGroupsSum,
        /// <summary>ステップごとの、カリングで除外したクラスタ数の合計。</summary>
        CulledClustersSum,
        /// <summary>ステップごとの、最終変位の計算対象になったグループ数の合計。</summary>
        CandidateGroupsSum,
        /// <summary>構築時に対象から外した SMR の数。</summary>
        SkippedSmrs,
        /// <summary>表面コライダーを構築した回数。</summary>
        SurfaceBuildCount,
        /// <summary>表面コライダーを私有バッファへ複写した回数。</summary>
        SurfaceCopyCount,
        /// <summary>共有キャッシュを再利用した回数。</summary>
        SharedCacheHits,
        /// <summary>共有スロットが埋まっていて、共有キャッシュを使えなかった回数。</summary>
        SharedCacheOverflows
    }

    /// <summary>転送・構築・キャッシュに関するカウンタのセッション累計。各項目の意味は <see cref="Layer2Counter"/> の同名の値を参照。</summary>
    public struct Layer2Counters
    {
        /// <summary>変形結果をアップロードした回数。</summary>
        public long WorkUploads;
        /// <summary>元の形状を複製メッシュへ書き戻した回数。</summary>
        public long OriginalUploads;
        /// <summary>変化が小さくアップロードを省略した回数。</summary>
        public long SettleSkips;
        /// <summary>表示の復元を省略した回数。</summary>
        public long RestSkips;
        /// <summary>有効グループ数の合計。</summary>
        public long ActiveGroupsSum;
        /// <summary>カリングで除外したクラスタ数の合計。</summary>
        public long CulledClustersSum;
        /// <summary>最終変位の計算対象になったグループ数の合計。</summary>
        public long CandidateGroupsSum;
        /// <summary>構築時に対象から外した SMR の数。</summary>
        public long SkippedSmrs;
        /// <summary>表面コライダーを構築した回数。</summary>
        public long SurfaceBuildCount;
        /// <summary>表面コライダーを私有バッファへ複写した回数。</summary>
        public long SurfaceCopyCount;
        /// <summary>共有キャッシュを再利用した回数。</summary>
        public long SharedCacheHits;
        /// <summary>共有スロットが不足した回数。</summary>
        public long SharedCacheOverflows;

        /// <summary>指定したカウンタへ加算する。</summary>
        public void Add(Layer2Counter counter, long amount)
        {
            switch (counter)
            {
                case Layer2Counter.WorkUploads: WorkUploads += amount; break;
                case Layer2Counter.OriginalUploads: OriginalUploads += amount; break;
                case Layer2Counter.SettleSkips: SettleSkips += amount; break;
                case Layer2Counter.RestSkips: RestSkips += amount; break;
                case Layer2Counter.ActiveGroupsSum: ActiveGroupsSum += amount; break;
                case Layer2Counter.CulledClustersSum: CulledClustersSum += amount; break;
                case Layer2Counter.CandidateGroupsSum: CandidateGroupsSum += amount; break;
                case Layer2Counter.SkippedSmrs: SkippedSmrs += amount; break;
                case Layer2Counter.SurfaceBuildCount: SurfaceBuildCount += amount; break;
                case Layer2Counter.SurfaceCopyCount: SurfaceCopyCount += amount; break;
                case Layer2Counter.SharedCacheHits: SharedCacheHits += amount; break;
                case Layer2Counter.SharedCacheOverflows: SharedCacheOverflows += amount; break;
            }
        }

        /// <summary>他の集計結果を全項目に加算する。</summary>
        public void Add(ref Layer2Counters other)
        {
            WorkUploads += other.WorkUploads;
            OriginalUploads += other.OriginalUploads;
            SettleSkips += other.SettleSkips;
            RestSkips += other.RestSkips;
            ActiveGroupsSum += other.ActiveGroupsSum;
            CulledClustersSum += other.CulledClustersSum;
            CandidateGroupsSum += other.CandidateGroupsSum;
            SkippedSmrs += other.SkippedSmrs;
            SurfaceBuildCount += other.SurfaceBuildCount;
            SurfaceCopyCount += other.SurfaceCopyCount;
            SharedCacheHits += other.SharedCacheHits;
            SharedCacheOverflows += other.SharedCacheOverflows;
        }

        /// <summary>全カウンタを 0 に戻す。</summary>
        public void Reset()
        {
            this = default(Layer2Counters);
        }
    }

    /// <summary>コライダー同期の内訳時間（<c>Stopwatch</c> の tick）。プールとブリッジが計測し、インスタンスへ渡す。</summary>
    public struct Layer2ColliderSyncTiming
    {
        /// <summary>L1 へのコライダーパラメータ配布の時間。</summary>
        public long L1Distribute;
        /// <summary>表面コライダーの構築時間（共有キャッシュの検索を含む）。</summary>
        public long SurfaceBuild;
        /// <summary>表面コライダーを私有バッファへ複写する時間。</summary>
        public long SurfaceCopy;
    }

    /// <summary>子区間の時間（<c>Stopwatch</c> の tick）。参考情報であり、親の系列へは加算しない。</summary>
    public struct Layer2Breakdown
    {
        /// <summary>L1 へのコライダーパラメータ配布。</summary>
        public long L1Distribute;
        /// <summary>表面コライダーの構築（共有キャッシュの検索を含む）。</summary>
        public long SurfaceBuild;
        /// <summary>表面コライダーの私有バッファへの複写。</summary>
        public long SurfaceCopy;
        /// <summary>Studio のコライダー供給元の走査。</summary>
        public long StudioScan;
        /// <summary>Studio コライダーのジオメトリ更新。</summary>
        public long StudioGeo;
        /// <summary>他キャラクターの供給方式の判定と、そのジオメトリ更新。</summary>
        public long OtherGeo;
        /// <summary>シーン全体のコライダーキャッシュの構築。</summary>
        public long BuildCache;
        /// <summary>全デフォーマのステップ実行。以下の 5 項目はこの内訳。</summary>
        public long DeformerStep;
        /// <summary>頂点グループのカリング。</summary>
        public long CullGroups;
        /// <summary>有効グループの準備。</summary>
        public long Prepare;
        /// <summary>変位の平滑化と統合。</summary>
        public long Smooth;
        /// <summary>変形結果の確定（メッシュ転送を除く）。</summary>
        public long Finalize;
        /// <summary>メッシュ転送。</summary>
        public long Upload;

        /// <summary>他の内訳を全項目に加算する。</summary>
        public void Add(ref Layer2Breakdown other)
        {
            L1Distribute += other.L1Distribute;
            SurfaceBuild += other.SurfaceBuild;
            SurfaceCopy += other.SurfaceCopy;
            StudioScan += other.StudioScan;
            StudioGeo += other.StudioGeo;
            OtherGeo += other.OtherGeo;
            BuildCache += other.BuildCache;
            DeformerStep += other.DeformerStep;
            CullGroups += other.CullGroups;
            Prepare += other.Prepare;
            Smooth += other.Smooth;
            Finalize += other.Finalize;
            Upload += other.Upload;
        }
    }

    /// <summary>フレームごとに 1 サンプルを記録する時間系列。</summary>
    public enum Layer2Series
    {
        /// <summary>全インスタンスのコライダー同期時間の合計。</summary>
        CharaColliderSync = 0,
        /// <summary>表面変形マネージャ全体の処理時間。</summary>
        Manager = 1,
        /// <summary><see cref="CharaColliderSync"/> と <see cref="Manager"/> の合計。</summary>
        L2Total = 2
    }

    /// <summary>時間系列の集計結果。時間の単位は <c>Stopwatch</c> の tick。</summary>
    public struct Layer2SeriesSummary
    {
        /// <summary>保持中のサンプルの 50 パーセンタイル。</summary>
        public long P50;
        /// <summary>保持中のサンプルの 95 パーセンタイル。</summary>
        public long P95;
        /// <summary>保持中のサンプルの 99 パーセンタイル。</summary>
        public long P99;
        /// <summary>記録した全サンプルの平均。</summary>
        public double MeanTicks;
        /// <summary>記録した全サンプルの最大値。</summary>
        public long MaxTicks;
        /// <summary>保持中のサンプル数。</summary>
        public int Samples;
        /// <summary>容量超過で上書きしたサンプル数。</summary>
        public long OverflowCount;
    }

    /// <summary>
    /// 固定容量の tick サンプル列。
    /// パーセンタイルは保持中の範囲、平均と最大値は記録した全サンプルを対象とする。記録時にメモリを確保しない。
    /// </summary>
    public sealed class Layer2SampleSeries
    {
        private readonly long[] _samples;
        private int _next;
        private long _sum;

        /// <summary>保持中のサンプル数。</summary>
        public int Count { get; private set; }
        /// <summary>容量超過で上書きしたサンプル数。</summary>
        public long OverflowCount { get; private set; }
        /// <summary>記録した全サンプルの最大値。</summary>
        public long MaxTicks { get; private set; }
        /// <summary>保持できるサンプル数。</summary>
        public int Capacity { get { return _samples.Length; } }

        /// <summary>保持するサンプル数を指定して生成する。</summary>
        public Layer2SampleSeries(int capacity)
        {
            _samples = new long[capacity];
        }

        /// <summary>サンプルを 1 件記録する。満杯の場合は最も古いものを上書きする。</summary>
        public void Add(long ticks)
        {
            if (Count < _samples.Length) Count++;
            else OverflowCount++;
            _samples[_next] = ticks;
            if (++_next == _samples.Length) _next = 0;
            _sum += ticks;
            if (ticks > MaxTicks) MaxTicks = ticks;
        }

        /// <summary>サンプルと集計値をすべて消去する。</summary>
        public void Clear()
        {
            _next = 0;
            _sum = 0;
            Count = 0;
            OverflowCount = 0;
            MaxTicks = 0;
        }

        /// <summary>ダンプ時専用。サンプルを <paramref name="work"/> へ複写し、並べ替えて集計する。</summary>
        public Layer2SeriesSummary Summarize(long[] work)
        {
            var summary = new Layer2SeriesSummary();
            summary.Samples = Count;
            summary.OverflowCount = OverflowCount;
            summary.MaxTicks = MaxTicks;
            if (Count == 0) return summary;

            Array.Copy(_samples, work, Count);
            Array.Sort(work, 0, Count);
            summary.P50 = NearestRank(work, Count, 50);
            summary.P95 = NearestRank(work, Count, 95);
            summary.P99 = NearestRank(work, Count, 99);
            summary.MeanTicks = (double)_sum / (Count + OverflowCount);
            return summary;
        }

        /// <summary>最近順位法のパーセンタイル。位置 <c>ceil(p * n) - 1</c> を、誤差のない整数演算で求める。</summary>
        public static long NearestRank(long[] sorted, int count, int percent)
        {
            if (sorted == null || count <= 0) return 0;
            int index = (int)(((long)count * percent + 99) / 100) - 1;
            if (index < 0) index = 0;
            if (index >= count) index = count - 1;
            return sorted[index];
        }
    }

    /// <summary>
    /// メインスレッド専用の L2 フレーム集計器。
    /// 確定した 1 フレームにつき、CharaColliderSync・Manager・L2Total へちょうど 1 サンプルずつ記録する
    /// （L2Total は前の 2 つの合計で、子区間を重ねて加算することはない）。
    /// サンプルは、現在のセッションで開いているフレーム内でだけ受け付ける。カウンタはセッションの累計で、
    /// フレーム間に発生した事象も数える。無効時は何も記録せず、<see cref="ResetForSession"/> 以降の記録ではメモリを確保しない。
    /// </summary>
    public sealed class Layer2DiagnosticsRecorder
    {
        /// <summary>各時間系列が保持するサンプル数。</summary>
        public const int SampleCapacity = 8192;

        private Layer2SampleSeries _chara, _manager, _total;
        private long[] _sortWork;
        private Layer2Breakdown _pending, _totals;
        private Layer2Counters _counters;
        private long _pendingChara, _pendingManager;
        private bool _frameOpen;
        private int _frameSession;
        private long _warmupStart, _warmupTicks;
        private int _warmupFrames;

        /// <summary>記録が有効か。</summary>
        public bool Enabled { get; private set; }
        /// <summary>現在のセッション番号。</summary>
        public int Session { get; private set; }
        /// <summary>ウォームアップ中か。</summary>
        public bool IsWarmingUp { get; private set; }
        /// <summary>ウォームアップとして集計から除外したフレーム数。</summary>
        public int WarmupExcludedCount { get; private set; }
        /// <summary>セッション累計のカウンタ。ウォームアップ終了時に、<c>SkippedSmrs</c> 以外は 0 に戻る。</summary>
        public Layer2Counters Counters { get { return _counters; } }
        /// <summary>確定済みフレームの子区間時間の累計。</summary>
        public Layer2Breakdown Breakdown { get { return _totals; } }
        /// <summary>保持中のサンプル数。</summary>
        public int SampleCount { get { return _total != null ? _total.Count : 0; } }
        /// <summary>容量超過で上書きしたサンプル数。</summary>
        public long OverflowCount { get { return _total != null ? _total.OverflowCount : 0; } }

        /// <summary>集計範囲の状態。<c>WARMUP</c> = ウォームアップ中、<c>OVERFLOW</c> = 古いサンプルを上書き済み、<c>FULL</c> = 全サンプルを保持。</summary>
        public string WindowState
        {
            get { return IsWarmingUp ? "WARMUP" : (OverflowCount > 0 ? "OVERFLOW" : "FULL"); }
        }

        /// <summary>
        /// 新しいセッションの記録を有効にし、未確定のフレームを含む以前の内容をすべて破棄する。
        /// ウォームアップは、いずれかの上限に達した後の最初の BeginFrame で終了する。使わない上限には 0 を渡す
        /// （両方 0 ならウォームアップなし）。
        /// </summary>
        /// <param name="newSession">新しいセッション番号。</param>
        /// <param name="startTimestamp">開始時刻（<c>Stopwatch</c> のタイムスタンプ）。</param>
        /// <param name="warmupTicks">ウォームアップ時間の上限（tick）。</param>
        /// <param name="warmupFrames">ウォームアップのフレーム数の上限。</param>
        public void ResetForSession(int newSession, long startTimestamp, long warmupTicks, int warmupFrames)
        {
            if (_chara == null)
            {
                _chara = new Layer2SampleSeries(SampleCapacity);
                _manager = new Layer2SampleSeries(SampleCapacity);
                _total = new Layer2SampleSeries(SampleCapacity);
            }
            Session = newSession;
            Enabled = true;
            _frameOpen = false;
            _warmupStart = startTimestamp;
            _warmupTicks = warmupTicks;
            _warmupFrames = warmupFrames;
            IsWarmingUp = warmupTicks > 0 || warmupFrames > 0;
            WarmupExcludedCount = 0;
            ClearMeasurements();
        }

        /// <summary>記録を停止する。収集済みのデータは、ダンプ用に引き続き読み取れる。</summary>
        public void Disable()
        {
            Enabled = false;
            _frameOpen = false;
        }

        /// <summary>ウォームアップを終了し、それまでの測定値を破棄する。記録が無効、またはウォームアップ中でなければ何もしない。</summary>
        public void EndWarmup()
        {
            if (!Enabled || !IsWarmingUp) return;
            IsWarmingUp = false;
            _frameOpen = false;
            // P3-2: SkippedSmrs は構築時（通常はウォームアップ終了前）に数えるため、
            // ほかの測定値とカウンタをクリアしても、ウォームアップ終了後まで保持する。
            long skippedSmrs = _counters.SkippedSmrs;
            ClearMeasurements();
            _counters.SkippedSmrs = skippedSmrs;
        }

        /// <summary>現在時刻でフレームの記録を開始する。</summary>
        public void BeginFrame(int session)
        {
            if (!Enabled) return;
            BeginFrame(session, Stopwatch.GetTimestamp());
        }

        /// <summary>
        /// フレームの記録を開始し、未確定の値を破棄する。ウォームアップの上限に達していれば、ここで終了させる。
        /// セッション番号が現在のものと異なる場合は開始しない。
        /// </summary>
        public void BeginFrame(int session, long timestamp)
        {
            _frameOpen = false;
            if (!Enabled || session != Session) return;

            if (IsWarmingUp &&
                ((_warmupTicks > 0 && timestamp - _warmupStart >= _warmupTicks) ||
                 (_warmupFrames > 0 && WarmupExcludedCount >= _warmupFrames)))
            {
                EndWarmup();
            }

            _pending = default(Layer2Breakdown);
            _pendingChara = 0;
            _pendingManager = 0;
            _frameSession = session;
            _frameOpen = true;
        }

        /// <summary>1 回分のコライダー同期時間とその内訳を、現在のフレームへ加算する。</summary>
        public void AddCharaColliderSync(
            int session, long totalTicks, long l1DistributeTicks, long surfaceBuildTicks, long surfaceCopyTicks)
        {
            if (!Accepts(session)) return;
            _pendingChara += totalTicks;
            _pending.L1Distribute += l1DistributeTicks;
            _pending.SurfaceBuild += surfaceBuildTicks;
            _pending.SurfaceCopy += surfaceCopyTicks;
        }

        /// <summary>マネージャ全体の処理時間とその内訳を、現在のフレームへ加算する。</summary>
        public void RecordManagerFrame(
            int session, long managerOuterTicks, long studioScanTicks, long studioGeoTicks,
            long otherGeoTicks, long buildCacheTicks, long deformerStepTicks)
        {
            if (!Accepts(session)) return;
            _pendingManager += managerOuterTicks;
            _pending.StudioScan += studioScanTicks;
            _pending.StudioGeo += studioGeoTicks;
            _pending.OtherGeo += otherGeoTicks;
            _pending.BuildCache += buildCacheTicks;
            _pending.DeformerStep += deformerStepTicks;
        }

        /// <summary>デフォーマ 1 件分のステップ内訳を、現在のフレームへ加算する。</summary>
        public void AddDeformerBreakdown(
            int session, long cullTicks, long prepareTicks, long smoothTicks, long finalizeTicks, long uploadTicks)
        {
            if (!Accepts(session)) return;
            _pending.CullGroups += cullTicks;
            _pending.Prepare += prepareTicks;
            _pending.Smooth += smoothTicks;
            _pending.Finalize += finalizeTicks;
            _pending.Upload += uploadTicks;
        }

        /// <summary>フレームを確定し、各系列へ 1 サンプルずつ記録する。受け付けられないフレームは破棄する。</summary>
        public void CommitFrame(int session)
        {
            bool accept = Accepts(session);
            _frameOpen = false;
            if (!accept) return;

            _chara.Add(_pendingChara);
            _manager.Add(_pendingManager);
            _total.Add(_pendingChara + _pendingManager);
            _totals.Add(ref _pending);
            if (IsWarmingUp) WarmupExcludedCount++;
        }

        /// <summary>カウンタを 1 増やす。記録が無効なら何もしない。</summary>
        public void Count(Layer2Counter counter)
        {
            if (Enabled) _counters.Add(counter, 1);
        }

        /// <summary>カウンタへ指定量を加算する。記録が無効なら何もしない。</summary>
        public void Count(Layer2Counter counter, long amount)
        {
            if (Enabled) _counters.Add(counter, amount);
        }

        /// <summary>ダンプ時専用。指定した系列を集計する（初回だけ並べ替え用バッファを確保する）。</summary>
        public Layer2SeriesSummary Summarize(Layer2Series series)
        {
            if (_total == null) return new Layer2SeriesSummary();
            if (_sortWork == null) _sortWork = new long[SampleCapacity];
            Layer2SampleSeries source = series == Layer2Series.CharaColliderSync
                ? _chara
                : (series == Layer2Series.Manager ? _manager : _total);
            return source.Summarize(_sortWork);
        }

        /// <summary>
        /// ダンプ時専用。全系列・内訳・カウンタの集計結果を文字列へ追記する。
        /// </summary>
        /// <param name="sb">追記先。null なら何もしない。</param>
        /// <param name="msPerTick">1 tick あたりのミリ秒。</param>
        public void AppendSummary(StringBuilder sb, double msPerTick)
        {
            if (sb == null) return;

            CultureInfo ic = CultureInfo.InvariantCulture;
            sb.AppendLine(string.Format(ic,
                "  L2 window={0} capacity={1} samples={2} overflow={3} warmupExcluded={4}",
                WindowState, SampleCapacity, SampleCount, OverflowCount, WarmupExcludedCount));

            AppendSeries(sb, "CharaColliderSync (includes L1Distribute)", Layer2Series.CharaColliderSync, msPerTick);
            AppendSeries(sb, "Manager", Layer2Series.Manager, msPerTick);
            AppendSeries(sb, "L2Total (= CharaColliderSync + Manager)", Layer2Series.L2Total, msPerTick);

            long frames = SampleCount + OverflowCount;
            double perFrame = frames > 0 ? msPerTick / frames : 0.0;
            Layer2Breakdown b = _totals;
            sb.AppendLine(string.Format(ic,
                "    CharaColliderSync breakdown (mean ms/frame): L1DistributeMs={0:F4} SurfaceBuildMs={1:F4} SurfaceCopyMs={2:F4}",
                b.L1Distribute * perFrame, b.SurfaceBuild * perFrame, b.SurfaceCopy * perFrame));
            sb.AppendLine(string.Format(ic,
                "    Manager breakdown (mean ms/frame): StudioScanMs={0:F4} StudioGeoMs={1:F4} OtherGeoMs={2:F4} BuildCacheMs={3:F4} DeformerStepMs={4:F4}",
                b.StudioScan * perFrame, b.StudioGeo * perFrame, b.OtherGeo * perFrame,
                b.BuildCache * perFrame, b.DeformerStep * perFrame));
            sb.AppendLine(string.Format(ic,
                "    Deformer breakdown (mean ms/frame, inside DeformerStep): CullGroupsMs={0:F4} PrepareMs={1:F4} SmoothMs={2:F4} FinalizeMs={3:F4} UploadMs={4:F4}",
                b.CullGroups * perFrame, b.Prepare * perFrame, b.Smooth * perFrame,
                b.Finalize * perFrame, b.Upload * perFrame));

            Layer2Counters c = _counters;
            sb.AppendLine(string.Format(ic,
                "    Counters (session total): WorkUploads={0} OriginalUploads={1} SettleSkips={2} RestSkips={3} ActiveGroupsSum={4} CulledClustersSum={5}",
                c.WorkUploads, c.OriginalUploads, c.SettleSkips, c.RestSkips, c.ActiveGroupsSum, c.CulledClustersSum));
            sb.AppendLine(string.Format(ic,
                "      CandidateGroupsSum={0} SkippedSmrs={1} SurfaceBuildCount={2} SurfaceCopyCount={3} SharedCacheHits={4} SharedCacheOverflows={5}",
                c.CandidateGroupsSum, c.SkippedSmrs, c.SurfaceBuildCount, c.SurfaceCopyCount,
                c.SharedCacheHits, c.SharedCacheOverflows));
        }

        /// <summary>1 系列分のパーセンタイル・平均・最大値をミリ秒で追記する。</summary>
        private void AppendSeries(StringBuilder sb, string label, Layer2Series series, double msPerTick)
        {
            Layer2SeriesSummary s = Summarize(series);
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "    {0}: P50={1:F3} P95={2:F3} P99={3:F3} mean={4:F3} max={5:F3} ms",
                label, s.P50 * msPerTick, s.P95 * msPerTick, s.P99 * msPerTick,
                s.MeanTicks * msPerTick, s.MaxTicks * msPerTick));
        }

        /// <summary>指定したセッションのフレームが開いていて、記録を受け付けられるか。</summary>
        private bool Accepts(int session)
        {
            return Enabled && _frameOpen && session == _frameSession && session == Session;
        }

        /// <summary>全系列・内訳・カウンタを消去する。</summary>
        private void ClearMeasurements()
        {
            if (_total != null)
            {
                _chara.Clear();
                _manager.Clear();
                _total.Clear();
            }
            _totals = default(Layer2Breakdown);
            _counters.Reset();
        }
    }

    /// <summary>
    /// メモリを確保せずに <c>float</c> のビット列を <c>int</c> として読み替える共用体（net35 / net46 用。<c>BitConverter.GetBytes</c> は使わない）。
    /// 全ビットを区別するため、+0 と -0 や、1 ULP だけ異なる値も別の値になる。
    /// </summary>
    [StructLayout(LayoutKind.Explicit)]
    public struct FloatIntUnion
    {
        /// <summary><c>float</c> としての値。</summary>
        [FieldOffset(0)] public float FloatValue;
        /// <summary>同じビット列の <c>int</c> としての値。</summary>
        [FieldOffset(0)] public int IntValue;

        /// <summary><c>float</c> のビット列を <c>int</c> として返す。</summary>
        public static int FloatToInt32Bits(float value)
        {
            var union = default(FloatIntUnion);
            union.FloatValue = value;
            return union.IntValue;
        }
    }

    /// <summary>
    /// P-3b: プールのジオメトリ以外で、表面コライダーの構築結果に影響する全入力。
    /// 共有できるかは全フィールドの比較で決め、ハッシュ値の一致だけで共有することはない。
    /// </summary>
    public struct SurfaceColliderCacheKey : IEquatable<SurfaceColliderCacheKey>
    {
        /// <summary>グループで有効なコライダー部位のマスク。</summary>
        public readonly ulong EffectiveMask;
        /// <summary>無効化された部位のマスク。</summary>
        public readonly ulong DisabledParts;
        /// <summary>全体設定で L2 が有効か。</summary>
        public readonly bool GlobalL2;
        /// <summary>グループ設定で L2 が有効か。</summary>
        public readonly bool GroupL2;
        /// <summary>手・前腕の押し込み（outer pusher）を L2 が使うか。</summary>
        public readonly bool UseOuterPusher;
        /// <summary>衝突スケールの <c>float</c> ビット列。</summary>
        public readonly int CollisionScaleBits;

        /// <summary>全入力を指定して生成する。</summary>
        public SurfaceColliderCacheKey(
            ulong effectiveMask, ulong disabledParts,
            bool globalL2, bool groupL2, bool useOuterPusher, int collisionScaleBits)
        {
            EffectiveMask = effectiveMask;
            DisabledParts = disabledParts;
            GlobalL2 = globalL2;
            GroupL2 = groupL2;
            UseOuterPusher = useOuterPusher;
            CollisionScaleBits = collisionScaleBits;
        }

        /// <summary>全フィールドが一致するか。</summary>
        public bool Equals(SurfaceColliderCacheKey other)
        {
            return EffectiveMask == other.EffectiveMask
                && DisabledParts == other.DisabledParts
                && GlobalL2 == other.GlobalL2
                && GroupL2 == other.GroupL2
                && UseOuterPusher == other.UseOuterPusher
                && CollisionScaleBits == other.CollisionScaleBits;
        }

        /// <summary>同じ型で、全フィールドが一致するか。</summary>
        public override bool Equals(object obj)
        {
            return obj is SurfaceColliderCacheKey && Equals((SurfaceColliderCacheKey)obj);
        }

        /// <summary>全フィールドから求めたハッシュ値を返す。</summary>
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)(EffectiveMask ^ (EffectiveMask >> 32));
                hash = (hash * 397) ^ (int)(DisabledParts ^ (DisabledParts >> 32));
                hash = (hash * 397) ^ ((GlobalL2 ? 1 : 0) | (GroupL2 ? 2 : 0) | (UseOuterPusher ? 4 : 0));
                hash = (hash * 397) ^ CollisionScaleBits;
                return hash;
            }
        }

        /// <summary>全フィールドが一致するか。</summary>
        public static bool operator ==(SurfaceColliderCacheKey a, SurfaceColliderCacheKey b) { return a.Equals(b); }
        /// <summary>いずれかのフィールドが異なるか。</summary>
        public static bool operator !=(SurfaceColliderCacheKey a, SurfaceColliderCacheKey b) { return !a.Equals(b); }
    }

    /// <summary>共有キャッシュの検索結果。</summary>
    public enum SurfaceCacheLookup
    {
        /// <summary>完了済みのジオメトリ世代がなく、何も公開してはならない。</summary>
        GeometryIncomplete = 0,
        /// <summary>同じ入力で構築済みのスロットが見つかった。</summary>
        Hit = 1,
        /// <summary>空きスロットを予約した。<c>Commit</c> を呼ぶまでは公開されない。</summary>
        AllocatedNew = 2,
        /// <summary>全スロットが別のキーで使用中のため、呼び出し側は私有バッファを使わなければならない。</summary>
        Overflow = 3
    }

    /// <summary>共有スロット 1 つ分の管理情報。コライダー配列の本体は所有元のプールが保持する。</summary>
    public struct SurfaceColliderCacheSlot
    {
        /// <summary>構築時の入力キー。</summary>
        public SurfaceColliderCacheKey Key;
        /// <summary>構築時のプール初期化世代。</summary>
        public int InitGeneration;
        /// <summary>構築時の完了済みジオメトリ世代。</summary>
        public long CompletedGeometryGeneration;
        /// <summary>スロットの版。予約や失効のたびに増え、古い参照を無効にする。</summary>
        public long SlotRevision;
        /// <summary>格納したコライダー数。</summary>
        public int Count;
        /// <summary>構築が完了し、公開中か。</summary>
        public bool Occupied;
    }

    /// <summary>公開された参照が現在も有効であることを証明するために、読み取り側が提示するトークン。</summary>
    public struct SurfacePublicationToken
    {
        /// <summary>発行時に公開可能な状態だったか。</summary>
        public bool IsPublished;
        /// <summary>共有スロットを参照しているか。false なら私有バッファ。</summary>
        public bool IsShared;
        /// <summary>発行対象のプール初期化世代。</summary>
        public int InitGeneration;
        /// <summary>発行対象の完了済みジオメトリ世代。</summary>
        public long CompletedGeometryGeneration;
        /// <summary>共有スロット番号。私有バッファの場合は -1。</summary>
        public int SlotIndex;
        /// <summary>発行時の共有スロットの版。</summary>
        public long SlotRevision;
    }

    /// <summary>
    /// P-3b / N09: コライダープール 1 つ分の、完了済みジオメトリ世代と共有スロットを管理する。
    /// ジオメトリを公開できるのは、<see cref="CompleteGeometry"/> から次の <see cref="Invalidate"/> までの間に限る。
    /// 通し番号は増え続けるため、失効したトークンが再び一致することはない。
    /// </summary>
    public sealed class SurfaceColliderCacheState
    {
        /// <summary>共有スロットの数。</summary>
        public const int DefaultSharedSurfaceCacheSlots = 4;

        private readonly SurfaceColliderCacheSlot[] _slots =
            new SurfaceColliderCacheSlot[DefaultSharedSurfaceCacheSlots];
        private long _completedGeometrySequence;

        /// <summary>完了済みで公開可能なジオメトリがあるか。</summary>
        public bool GeometryCompleted { get; private set; }

        /// <summary>完了済みジオメトリの世代。存在しない間は 0。</summary>
        public long CompletedGeometryGeneration { get; private set; }

        /// <summary>共有スロットの総数。</summary>
        public int SlotCount { get { return _slots.Length; } }

        /// <summary>公開中の共有スロット数。</summary>
        public int OccupiedSlotCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _slots.Length; i++) if (_slots[i].Occupied) n++;
                return n;
            }
        }

        /// <summary>指定したスロットの管理情報のコピーを返す。</summary>
        public SurfaceColliderCacheSlot GetSlot(int index) { return _slots[index]; }

        /// <summary>初期化・再フィット・破棄・ジオメトリ更新の開始時に呼び、公開済みの参照をすべて失効させる。</summary>
        public void Invalidate()
        {
            GeometryCompleted = false;
            CompletedGeometryGeneration = 0;
            for (int i = 0; i < _slots.Length; i++)
            {
                _slots[i].Occupied = false;
                _slots[i].Count = 0;
                _slots[i].SlotRevision++;
            }
        }

        /// <summary>ジオメトリ更新で全エントリを処理し終えた後にだけ呼び、新しい世代として公開可能にする。</summary>
        public void CompleteGeometry()
        {
            Invalidate();
            CompletedGeometryGeneration = ++_completedGeometrySequence;
            GeometryCompleted = true;
        }

        /// <summary>
        /// 同じ入力のスロットを検索し、なければ空きスロットを予約する。
        /// </summary>
        /// <param name="key">構築に使う全入力のキー。</param>
        /// <param name="initGeneration">現在のプール初期化世代。</param>
        /// <param name="slotIndex">見つかった、または予約したスロット番号。それ以外は -1。</param>
        public SurfaceCacheLookup Acquire(SurfaceColliderCacheKey key, int initGeneration, out int slotIndex)
        {
            slotIndex = -1;
            if (!GeometryCompleted) return SurfaceCacheLookup.GeometryIncomplete;

            int free = -1;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Occupied)
                {
                    if (free < 0) free = i;
                    continue;
                }
                if (_slots[i].InitGeneration == initGeneration &&
                    _slots[i].CompletedGeometryGeneration == CompletedGeometryGeneration &&
                    _slots[i].Key.Equals(key))
                {
                    slotIndex = i;
                    return SurfaceCacheLookup.Hit;
                }
            }
            if (free < 0) return SurfaceCacheLookup.Overflow;

            _slots[free].Key = key;
            _slots[free].InitGeneration = initGeneration;
            _slots[free].CompletedGeometryGeneration = CompletedGeometryGeneration;
            _slots[free].Count = 0;
            _slots[free].SlotRevision++;
            slotIndex = free;
            return SurfaceCacheLookup.AllocatedNew;
        }

        /// <summary><see cref="SurfaceCacheLookup.AllocatedNew"/> で予約したスロットを、構築がすべて完了した後に公開する。</summary>
        public void Commit(int slotIndex, int count)
        {
            _slots[slotIndex].Count = count;
            _slots[slotIndex].Occupied = true;
        }

        /// <summary>共有スロットを参照するトークンを作る。</summary>
        public SurfacePublicationToken CreateSharedToken(int slotIndex)
        {
            return new SurfacePublicationToken
            {
                IsPublished = _slots[slotIndex].Occupied,
                IsShared = true,
                InitGeneration = _slots[slotIndex].InitGeneration,
                CompletedGeometryGeneration = _slots[slotIndex].CompletedGeometryGeneration,
                SlotIndex = slotIndex,
                SlotRevision = _slots[slotIndex].SlotRevision
            };
        }

        /// <summary>私有バッファを参照するトークンを作る。</summary>
        public SurfacePublicationToken CreatePrivateToken(int initGeneration)
        {
            return new SurfacePublicationToken
            {
                IsPublished = GeometryCompleted,
                IsShared = false,
                InitGeneration = initGeneration,
                CompletedGeometryGeneration = CompletedGeometryGeneration,
                SlotIndex = -1
            };
        }

        /// <summary>トークンが指す公開内容が現在も有効か。共有スロットの場合は、公開状態と版の一致も確認する。</summary>
        public bool IsPublicationValid(SurfacePublicationToken token, bool poolInitialized, int poolInitGeneration)
        {
            if (!token.IsPublished || !poolInitialized || !GeometryCompleted) return false;
            if (token.InitGeneration != poolInitGeneration ||
                token.CompletedGeometryGeneration != CompletedGeometryGeneration)
            {
                return false;
            }
            if (!token.IsShared) return true;
            return token.SlotIndex >= 0 && token.SlotIndex < _slots.Length
                && _slots[token.SlotIndex].Occupied
                && _slots[token.SlotIndex].SlotRevision == token.SlotRevision;
        }
    }

    /// <summary>
    /// L2 の稼働可否、手・前腕の押し込みの L1 代行、初期整定（Settle）の実行条件、
    /// キャラクター間の手足コライダー供給を判定する純 C# の共通ロジック（Task 1B-5）。
    /// Unity に依存せず、定常時にヒープを確保しない。
    /// </summary>
    public static class SkirtLayer2Diagnostics
    {
        /// <summary>他キャラクターへ通常の押し出し用として供給する部位（左右の太もも・ふくらはぎ）。</summary>
        public const BodyColliderPartMask SharedLimbNormalParts =
            BodyColliderPartMask.ThighL |
            BodyColliderPartMask.ThighR |
            BodyColliderPartMask.CalfL |
            BodyColliderPartMask.CalfR;

        /// <summary>他キャラクターへ押し込み用（outer pusher）として供給する部位（左右の前腕・手）。</summary>
        public const BodyColliderPartMask SharedLimbOuterParts =
            BodyColliderPartMask.OuterPusherParts;

        /// <summary>他キャラクターへ供給する全部位。</summary>
        public const BodyColliderPartMask SharedLimbAllParts =
            SharedLimbNormalParts | SharedLimbOuterParts;

        /// <summary>1 キャラクターが供給する手足コライダーの最大数。</summary>
        public const int MaxSharedLimbColliderCount = 8;
        /// <summary>供給する手足コライダーの衝突スケール。グループ設定には依存しない固定値。</summary>
        public const float SharedLimbCollisionScale = 1.0f;

        /// <summary>プロセス全体で共有する記録器。有効状態はパイプライン診断の設定だけで切り替える。</summary>
        public static readonly Layer2DiagnosticsRecorder Recorder = new Layer2DiagnosticsRecorder();

        /// <summary>
        /// デフォーマが稼働可能かを判定する共通条件。
        /// <c>SkirtMeshDeformer.Step</c> の実行条件に加え、マネージャへの登録・公開枠の予約保持・使用ボーンの生存を要求する。
        /// </summary>
        public static bool IsDeformerOperational(
            bool effectiveLayer2Enabled,
            bool isRegistered,
            bool hasActiveReservation,
            bool isValid,
            bool isPaused,
            DeformDisplayPhase phase,
            bool smrAlive,
            bool smrEnabled,
            bool smrActiveInHierarchy,
            bool characterNullOrVisible,
            bool hasAllUsedBonesAlive)
        {
            return effectiveLayer2Enabled
                && isRegistered
                && hasActiveReservation
                && isValid
                && !isPaused
                && phase != DeformDisplayPhase.Suspended
                && phase != DeformDisplayPhase.Invalid
                && smrAlive
                && smrEnabled
                && smrActiveInHierarchy
                && characterNullOrVisible
                && hasAllUsedBonesAlive;
        }

        /// <summary>稼働できない理由を分類する診断専用の処理（定常時のホットパスからは呼ばない）。稼働可能なら空文字を返す。</summary>
        public static string DescribeNonOperationalReason(
            bool effectiveLayer2Enabled,
            bool isRegistered,
            bool hasActiveReservation,
            bool isValid,
            bool isPaused,
            DeformDisplayPhase phase,
            bool smrAlive,
            bool smrEnabled,
            bool smrActiveInHierarchy,
            bool characterNullOrVisible,
            bool hasAllUsedBonesAlive,
            string suspendReason)
        {
            if (!effectiveLayer2Enabled) return "effective-l2-off";
            if (!isRegistered) return "unregistered";
            if (!hasActiveReservation)
            {
                if (!string.IsNullOrEmpty(suspendReason)) return suspendReason;
                return "no-reservation";
            }
            if (!isValid || phase == DeformDisplayPhase.Suspended)
            {
                return !string.IsNullOrEmpty(suspendReason) ? suspendReason : "suspended";
            }
            if (phase == DeformDisplayPhase.Invalid) return "invalid";
            if (isPaused) return "paused";
            if (!smrAlive) return "smr-destroyed";
            if (!smrEnabled) return "smr-disabled";
            if (!smrActiveInHierarchy) return "smr-inactive";
            if (!characterNullOrVisible) return "chara-hidden";
            if (!hasAllUsedBonesAlive) return "missing-used-bone";
            return string.Empty;
        }

        /// <summary>
        /// L2 の稼働状況（Disabled / Undetermined / ConfirmedZero / Operational）と、手・前腕の押し込みの担当を決める。
        /// 稼働中と停止中の L2 が混在する場合は L2 を優先し、稼働可能な L2 が 0 件と確定した場合にだけ L1 が代行する。
        /// </summary>
        /// <param name="globalEnableSurfaceDeform">全体設定で L2 が有効か。</param>
        /// <param name="groupEnableSurfaceDeform">グループ設定で L2 が有効か。</param>
        /// <param name="configuredUseHandArmOuterPusher">手・前腕の押し込みが設定で有効か。</param>
        /// <param name="builtForCurrentConfig">現在の設定で L2 の構築が済んでいるか。</param>
        /// <param name="operationalDeformerCount">稼働可能なデフォーマ数。</param>
        public static OuterPusherResolution ResolveOuterPusher(
            bool globalEnableSurfaceDeform,
            bool groupEnableSurfaceDeform,
            bool configuredUseHandArmOuterPusher,
            bool builtForCurrentConfig,
            int operationalDeformerCount)
        {
            bool effectiveL2 = globalEnableSurfaceDeform && groupEnableSurfaceDeform;
            var result = new OuterPusherResolution();
            result.EffectiveLayer2Enabled = effectiveL2;

            if (!effectiveL2)
            {
                result.Availability = Layer2AvailabilityState.Disabled;
                result.OperationalDeformerCount = 0;
                result.HasOperationalDeformer = false;
                result.EffectiveUseHandArmOuterPusher = false;
                result.FallbackToLayer1 = false;
                return result;
            }

            if (!builtForCurrentConfig)
            {
                result.Availability = Layer2AvailabilityState.Undetermined;
                result.OperationalDeformerCount = 0;
                result.HasOperationalDeformer = false;
                result.EffectiveUseHandArmOuterPusher = false;
                result.FallbackToLayer1 = false;
                return result;
            }

            int count = operationalDeformerCount > 0 ? operationalDeformerCount : 0;
            result.OperationalDeformerCount = count;
            if (count > 0)
            {
                result.Availability = Layer2AvailabilityState.Operational;
                result.HasOperationalDeformer = true;
                result.EffectiveUseHandArmOuterPusher = configuredUseHandArmOuterPusher;
                result.FallbackToLayer1 = false;
                return result;
            }

            result.Availability = Layer2AvailabilityState.ConfirmedZero;
            result.HasOperationalDeformer = false;
            result.EffectiveUseHandArmOuterPusher = false;
            result.FallbackToLayer1 = configuredUseHandArmOuterPusher;
            return result;
        }

        /// <summary>
        /// P-3a: 稼働中の L2 登録が、このインスタンスの表面コライダーを読む場合にだけ true。
        /// Disabled、未構築（Undetermined）、ConfirmedZero（公開枠の満杯・一時停止・非表示・対象外の SMR）は、
        /// すべて「利用者なし」として扱う。
        /// </summary>
        public static bool HasSurfaceColliderConsumer(OuterPusherResolution resolution)
        {
            return resolution.EffectiveLayer2Enabled
                && resolution.Availability == Layer2AvailabilityState.Operational
                && resolution.OperationalDeformerCount > 0;
        }

        /// <summary>P-3a: 表面コライダーを構築するか。省略設定が有効で、かつ利用者がいない場合にだけ省略する。</summary>
        public static bool ShouldBuildSurfaceColliders(bool skipUnusedSurfaceBuild, bool hasSurfaceConsumer)
        {
            return !skipUnusedSurfaceBuild || hasSurfaceConsumer;
        }

        /// <summary>
        /// P2-1 / N11: コライダー同期の計時を開始する。
        /// 計時と利用者判定の共通契約として、<c>SkirtSpcrInstance.SyncColliders</c> とオフラインのプールテストの両方で使う。
        /// </summary>
        /// <param name="recordCharaTiming">この同期を計時対象とするか。</param>
        /// <param name="diagnosticsEnabled">診断が有効か。</param>
        /// <param name="currentSession">現在のセッション番号。</param>
        /// <param name="session">計時を開始したセッション番号。計時しない場合は 0。</param>
        /// <param name="startTimestamp">開始時刻。計時しない場合は 0。</param>
        /// <returns>計時を開始した場合は true。</returns>
        public static bool BeginCharaColliderSyncTiming(
            bool recordCharaTiming,
            bool diagnosticsEnabled,
            int currentSession,
            out int session,
            out long startTimestamp)
        {
            if (recordCharaTiming && diagnosticsEnabled)
            {
                session = currentSession;
                startTimestamp = Stopwatch.GetTimestamp();
                return true;
            }
            session = 0;
            startTimestamp = 0L;
            return false;
        }

        /// <summary><see cref="BeginCharaColliderSyncTiming"/> で開始した計時を終了し、合計時間と内訳を記録する。</summary>
        public static void EndCharaColliderSyncTiming(
            bool active,
            int session,
            long startTimestamp,
            ref Layer2ColliderSyncTiming timing)
        {
            if (!active) return;
            Recorder.AddCharaColliderSync(
                session,
                Stopwatch.GetTimestamp() - startTimestamp,
                timing.L1Distribute,
                timing.SurfaceBuild,
                timing.SurfaceCopy);
        }

        /// <summary>ダンプ時専用。L2 診断ブロックの設定ヘッダーを作る。</summary>
        public static string FormatL2Header(
            bool recording, int session, string optL1,
            bool skipUnusedSurfaceBuild, bool shareSurfaceColliderCache)
        {
            return $"L2 recording={recording} session={session} opt_l1={optL1} opt_l2={(skipUnusedSurfaceBuild ? "1" : "0")}{(shareSurfaceColliderCache ? "1" : "0")} (P3a={skipUnusedSurfaceBuild} P3b={shareSurfaceColliderCache})";
        }

        /// <summary>構築直後の初期整定（Settle）を実行するか。構築失敗・破棄済み・FK 使用中・FK による一時停止中は実行しない。</summary>
        public static bool ShouldRunInitialSettle(
            bool buildSucceeded,
            bool isTornDown,
            bool isFkActive,
            bool isPausedForFk,
            bool effectiveAutoSettleOnInit)
        {
            return buildSucceeded
                && !isTornDown
                && !isFkActive
                && !isPausedForFk
                && effectiveAutoSettleOnInit;
        }

        /// <summary>
        /// 登録後の SettleGeneration の変化（登録後の初期整定を含む）と、明示的な ForceResetResidual を、
        /// ステップごとに 1 つのリセットフラグへまとめ、どちらも消費済みにする。
        /// </summary>
        public static bool ConsumeSettleAndForceReset(
            ref bool forceResetResidual,
            ref int lastObservedSettleGeneration,
            bool hasController,
            int currentSettleGeneration)
        {
            bool reset = forceResetResidual;
            forceResetResidual = false;
            if (hasController && currentSettleGeneration != lastObservedSettleGeneration)
            {
                lastObservedSettleGeneration = currentSettleGeneration;
                reset = true;
            }
            return reset;
        }

        /// <summary>
        /// キャラクター間の手足コライダー供給を、次の 3 つへ厳密に分類する。
        /// 1. 生存・表示中で、SPCR が有効、構築済みのランタイムと初期化済みの有効なプールがある → SharedPool
        /// 2. 生存・表示中だが、SPCR が無効、または構築待ち・インスタンス 0 件（古いプールが残る場合も含む） → VanillaDynamicBone
        /// 3. 破棄済み・null・非表示 → None
        /// </summary>
        public static OtherCharacterSupplyMode ResolveOtherCharacterSupplyMode(
            bool characterAlive,
            bool characterVisible,
            bool isSpcrEnabled,
            bool hasBuiltRuntime,
            bool hasInitializedPool)
        {
            if (!characterAlive || !characterVisible)
            {
                return OtherCharacterSupplyMode.None;
            }

            if (isSpcrEnabled && hasBuiltRuntime && hasInitializedPool)
            {
                return OtherCharacterSupplyMode.SharedPool;
            }

            return OtherCharacterSupplyMode.VanillaDynamicBone;
        }

        /// <summary>
        /// 供給方式またはプールの再初期化による切り替わりで、走査と絞り込みの前に、標準 DynamicBone コライダーの
        /// 即時再走査（<c>_studioScanCountdown = 0</c>）が必要か。
        /// </summary>
        public static bool RequiresDbRescanOnSupplyTransition(
            OtherCharacterSupplyMode previousMode,
            OtherCharacterSupplyMode currentMode,
            int previousPoolInitGeneration,
            int currentPoolInitGeneration)
        {
            if (currentMode == OtherCharacterSupplyMode.VanillaDynamicBone &&
                previousMode != OtherCharacterSupplyMode.VanillaDynamicBone)
            {
                return true;
            }

            if (currentMode == OtherCharacterSupplyMode.SharedPool &&
                (previousMode != OtherCharacterSupplyMode.SharedPool ||
                 previousPoolInitGeneration != currentPoolInitGeneration))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// SharedPool の供給元に対し、必要時の <c>TickGeometry</c> を実行するか（供給元が Studio の Skirt FK で一時停止中の場合など）。
        /// 同じフレーム・同じ <c>(InitGeneration, FitGeneration)</c> での重複実行を抑える。<c>RefitInPlace</c> による
        /// <c>FitGeneration</c> の増加や、プール再初期化による <c>InitGeneration</c> の増加は、別の版として扱う。
        /// </summary>
        public static bool ShouldTickSupplierPoolOnDemand(
            OtherCharacterSupplyMode supplyMode,
            bool hasAliveDistinctExternalConsumer,
            PoolGeometryFreshnessKey lastTickKey,
            int currentFrame,
            int currentInitGeneration,
            int currentFitGeneration)
        {
            if (supplyMode != OtherCharacterSupplyMode.SharedPool || !hasAliveDistinctExternalConsumer)
            {
                return false;
            }

            if (currentFrame < 0 || currentInitGeneration <= 0 || currentFitGeneration <= 0)
            {
                return false;
            }

            return !lastTickKey.IsFreshFor(currentFrame, currentInitGeneration, currentFitGeneration);
        }

        /// <summary>
        /// プールの 1 エントリを <c>SharedLimbColliders</c> 用に分類する。
        /// 左右の太もも・ふくらはぎ → 通常の押し出し（<c>isOuterPusher = false</c>）、
        /// 左右の前腕・手 → 押し込み（<c>isOuterPusher = true</c>）。
        /// グループごとの <c>ColliderMask</c>・<c>EnableSurfaceDeform</c>・<c>_CollisionScale</c> には依存しない。
        /// </summary>
        /// <returns>供給対象の部位で、使用可能かつ無効化されていない場合は true。</returns>
        public static bool TryClassifySharedLimbPart(
            BodyColliderPartMask part,
            BodyColliderPartMask disabledParts,
            bool usable,
            bool hostBoneActive,
            out bool isOuterPusher)
        {
            isOuterPusher = false;
            if (!usable || !hostBoneActive)
            {
                return false;
            }

            if ((part & disabledParts) != 0)
            {
                return false;
            }

            if ((part & SharedLimbOuterParts) != 0)
            {
                isOuterPusher = true;
                return true;
            }

            if ((part & SharedLimbNormalParts) != 0)
            {
                isOuterPusher = false;
                return true;
            }

            return false;
        }
    }
}
