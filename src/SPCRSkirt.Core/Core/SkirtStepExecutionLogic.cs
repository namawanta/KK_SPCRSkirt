namespace SPCRSkirt.Core
{
    /// <summary>1 フレームの L1 の実行種別。値が大きいほど、同じフレーム内で優先する（Settle と Reset は同順位）。</summary>
    internal enum SkirtRuntimeClockKind
    {
        /// <summary>未発行。</summary>
        None,
        /// <summary>起動待ち・リセット待ち・無効状態のため、計算を省略した。</summary>
        Skipped,
        /// <summary>通常のシミュレーション（積分 0 秒を含む）。</summary>
        Normal,
        /// <summary>現在の姿勢への整定。</summary>
        Settle,
        /// <summary>物理状態のリセット。</summary>
        Reset
    }

    /// <summary>
    /// L1 が 1 フレームに進めた時間。診断の有無に関係なく発行し、L2 が同じ秒数で減衰を進めるために使う。
    /// </summary>
    internal struct SkirtRuntimeClockSample
    {
        /// <summary>発行したフレーム番号。</summary>
        public int Frame { get; private set; }
        /// <summary>発行時の Job の初期化世代。</summary>
        public int JobInitGeneration { get; private set; }
        /// <summary>このフレームで最も優先度の高い実行種別。</summary>
        public SkirtRuntimeClockKind Kind { get; private set; }
        /// <summary>L1 が積分した時間の合計（秒）。通常実行以外は 0。</summary>
        public float Seconds { get; private set; }
        /// <summary>L2 へ渡してよい値か。未発行や不正な秒数は false とし、正常な 0 秒と区別する。</summary>
        public bool Valid { get; private set; }

        /// <summary>発行済みの値を破棄する。Job の初期化・再構築・解放のときに呼ぶ。</summary>
        public void Invalidate()
        {
            this = default(SkirtRuntimeClockSample);
        }

        /// <summary>
        /// 実行結果を発行する。同じフレーム・同じ世代では優先度の高い種別を残し、通常実行どうしは秒数を合算する。
        /// </summary>
        /// <param name="kind">実行種別。</param>
        /// <param name="frame">フレーム番号。</param>
        /// <param name="generation">Job の初期化世代。</param>
        /// <param name="seconds">積分した時間（秒）。通常実行以外では使わない。</param>
        public void Publish(SkirtRuntimeClockKind kind, int frame, int generation, float seconds)
        {
            if (Kind == SkirtRuntimeClockKind.None || Frame != frame || JobInitGeneration != generation)
            {
                Invalidate();
                Frame = frame;
                JobInitGeneration = generation;
                Valid = true;
            }
            int rank = Rank(kind), current = Rank(Kind);
            if (rank < current) return;
            if (rank > current)
            {
                Seconds = 0f;
                Valid = true;
            }
            Kind = kind;
            if (kind != SkirtRuntimeClockKind.Normal) return;
            float total = (float)(Seconds + seconds);
            // 不正値を一度でも含んだ合計は、同じフレームで後から正常値が届いても有効へ戻さない。
            if (!Valid || !SkirtStepClock.IsValidSeconds(seconds) || !SkirtStepClock.IsFinite(total))
            {
                Seconds = 0f;
                Valid = false;
                return;
            }
            Seconds = total;
        }

        /// <summary>同一フレームで比較する優先度を返す。</summary>
        private static int Rank(SkirtRuntimeClockKind kind)
        {
            return kind == SkirtRuntimeClockKind.Reset ? (int)SkirtRuntimeClockKind.Settle : (int)kind;
        }
    }

    /// <summary>L2 の 1 ステップに渡す時間。</summary>
    internal struct SkirtLayer2Clock
    {
        /// <summary>L1 と同期した秒数を使うか。false の場合は L2 自身が経過時間を求める。</summary>
        public bool HasL1Time;
        /// <summary>同期する秒数。<see cref="HasL1Time"/> が true のときだけ意味を持つ。</summary>
        public float Seconds;
        /// <summary>L1 が所有しているのに、このフレームの有効な時間を受け取れなかったか。</summary>
        public bool Missing;
    }

    /// <summary>リセットを完了したフレームと Job の初期化世代の記録。</summary>
    internal struct SkirtResetCompletion
    {
        private bool _completed;
        private int _frame, _generation;

        /// <summary>リセットの完了を記録する。</summary>
        public void Mark(int frame, int generation)
        {
            _completed = true;
            _frame = frame;
            _generation = generation;
        }

        /// <summary>
        /// 同じフレーム・同じ世代でリセットが完了済みのため、時間の加算・シミュレーション・ボーンへの反映を抑止すべきか。
        /// </summary>
        public bool Suppresses(int frame, int generation)
        {
            return _completed && _frame == frame && _generation == generation;
        }

        /// <summary>記録を破棄する。</summary>
        public void Clear()
        {
            this = default(SkirtResetCompletion);
        }
    }

    /// <summary>通常のシミュレーションで、ワープ要求がどう処理されたか。</summary>
    internal enum SkirtWarpOutcome
    {
        /// <summary>要求がない、または次の機会まで保持した。</summary>
        None,
        /// <summary>根元の移動上限を 0 にした積分で吸収した。</summary>
        AbsorbedByLimit,
        /// <summary>積分なしの剛体追従で吸収済みのため、通常の上限へ戻して消費した。</summary>
        RigidFollowed
    }

    /// <summary>
    /// ワープ要求の寿命。複数の要求は 1 件にまとめ、Settle の成功・吸収・リセット・再初期化で消費または失効させる。
    /// </summary>
    internal struct SkirtWarpState
    {
        /// <summary>未処理の要求があるか。</summary>
        public bool Pending { get; private set; }
        /// <summary>要求後の最新の根元姿勢へ、積分なしの剛体追従が済んでいるか。</summary>
        public bool RigidFollowed { get; private set; }

        /// <summary>ワープを要求する。以前の追従結果は、新しい要求には使わない。</summary>
        public void Request()
        {
            Pending = true;
            RigidFollowed = false;
        }

        /// <summary>要求を消費または失効させる。</summary>
        public void Clear()
        {
            this = default(SkirtWarpState);
        }

        /// <summary>これから行う積分で、根元の移動と回転の上限を 0 にして急変を吸収するか。</summary>
        public bool AbsorbsRootMotion => Pending && !RigidFollowed;

        /// <summary>シミュレーションの実行後に、要求を消費するか保持するかを決める。</summary>
        /// <param name="autoSettle">自動 Settle が有効か。有効な場合、積分しないフレームでは要求を保持する。</param>
        /// <param name="integrated">時間を積分したか。false の場合は、根元へ剛体追従している。</param>
        public SkirtWarpOutcome CompleteSimulation(bool autoSettle, bool integrated)
        {
            if (!Pending) return SkirtWarpOutcome.None;
            if (!integrated)
            {
                RigidFollowed = true;
                if (autoSettle) return SkirtWarpOutcome.None;
            }
            var outcome = RigidFollowed ? SkirtWarpOutcome.RigidFollowed : SkirtWarpOutcome.AbsorbedByLimit;
            Clear();
            return outcome;
        }
    }

    /// <summary>時間収支が決まった後に、フレームで行う処理。</summary>
    internal enum SkirtStepAction
    {
        /// <summary>そのままシミュレーションを行う。</summary>
        Simulate,
        /// <summary>姿勢の急変を判定し、検出時は Settle、それ以外はシミュレーションを行う。</summary>
        CheckPoseSnap,
        /// <summary>ワープ要求に応じて Settle を行う。</summary>
        SettleWarp,
        /// <summary>Timeline の大きな時刻移動に応じて Settle を行う。</summary>
        SettleSeek
    }

    /// <summary>
    /// L1 の実行順と L2 への時間の受け渡しを決める純ロジック。Unity に依存せず、メモリも確保しない。
    /// 製品とオフラインテストが同じ判定を共有する。
    /// </summary>
    internal static class SkirtStepExecutionLogic
    {
        /// <summary>
        /// 自動 Settle の対象かを決める。
        /// 停止中は判定せずに要求を保持し、時計が進んでいれば、積分 0 回のフレームでも判定する。
        /// </summary>
        public static SkirtStepAction ResolveAction(SkirtStepPlan plan, SkirtWarpState warp, bool autoSettle)
        {
            if (!autoSettle || plan.UserPaused || plan.ClockStopped) return SkirtStepAction.Simulate;
            return warp.Pending ? SkirtStepAction.SettleWarp : SkirtStepAction.CheckPoseSnap;
        }

        /// <summary>
        /// L2 が使う時間を決める。L1 が所有する場合は、発行値をそのまま渡す。
        /// 発行がない・世代やフレームが古い・値が不正な場合は、欠測として 0 秒で保留する。
        /// </summary>
        /// <param name="hasController">L2 を所有する L1 Controller があるか。</param>
        /// <param name="sample">L1 が発行した時間。</param>
        /// <param name="frame">現在のフレーム番号。</param>
        /// <param name="generation">L1 の現在の Job 初期化世代。</param>
        public static SkirtLayer2Clock ResolveLayer2Clock(bool hasController, SkirtRuntimeClockSample sample,
            int frame, int generation)
        {
            var clock = new SkirtLayer2Clock();
            if (!hasController) return clock;
            clock.HasL1Time = true;
            if (sample.Valid && sample.Frame == frame && sample.JobInitGeneration == generation &&
                SkirtStepClock.IsValidSeconds(sample.Seconds))
                clock.Seconds = sample.Seconds;
            else
                clock.Missing = true;
            return clock;
        }
    }
}
