using System;
using SPCRSkirt.Core;

namespace SPCRSkirt.Timeline
{
    /// <summary>観測した Timeline 操作の種別。</summary>
    internal enum SkirtTimelineOperation
    {
        /// <summary>操作なし。</summary>
        None,
        /// <summary>停止。同じ時刻（0 → 0）でも有効な操作として扱う。</summary>
        Stop,
        /// <summary>再生の開始。</summary>
        Play,
        /// <summary>同じ位置での一時停止。</summary>
        Pause,
        /// <summary>1 コマ送り、または 1 コマ戻し。</summary>
        Step,
        /// <summary>時刻欄や外部からの単独の Seek。</summary>
        Seek,
        /// <summary>時刻グリッドのクリックまたはドラッグ。</summary>
        Scrub,
        /// <summary>自然な周回。操作ではなく、時刻の観測から判定する。</summary>
        LoopWrap,
        /// <summary>由来が分からない時刻の変化。時刻の観測だけから推定する。</summary>
        Estimated
    }

    /// <summary>観測フックを取り付ける Timeline のメソッド。</summary>
    internal enum SkirtTimelineHook
    {
        /// <summary><c>Stop()</c>。</summary>
        Stop,
        /// <summary><c>Play()</c>。再生中は一時停止として働く。</summary>
        Play,
        /// <summary><c>Pause()</c>。</summary>
        Pause,
        /// <summary><c>NextFrame()</c>。</summary>
        NextFrame,
        /// <summary><c>PreviousFrame()</c>。</summary>
        PreviousFrame,
        /// <summary><c>SeekPlaybackTime(float)</c>。処理中だけ再生状態を一時的に書き換える。</summary>
        Seek,
        /// <summary><c>OnGridTopMouse(PointerEventData)</c>。</summary>
        Grid
    }

    /// <summary>フックの Prefix で退避し、Postfix と Finalizer へ渡す値。既定値は「Prefix が動いていない」ことを表す。</summary>
    internal struct SkirtTimelineHookScope
    {
        /// <summary>Prefix が退避を完了したか。</summary>
        public bool Entered;
        /// <summary>対象のメソッド。</summary>
        public SkirtTimelineHook Hook;
        /// <summary>退避時のシーン世代。</summary>
        public int SceneGeneration;
        /// <summary>復元する入れ子の深さ（全体と Seek）。</summary>
        public int Depth, SeekDepth;
        /// <summary>操作前の再生状態。</summary>
        public TimelinePlaybackState StateBefore;
        /// <summary>操作前の再生時刻と、その時点の長さ（秒）。長さは取得できなければ 0。</summary>
        public float TimeBefore, Duration;
    }

    /// <summary>
    /// 1 観測周期ごとに確定する、操作の集約結果。
    /// 種別ごとの最新通番を独立して持つため、後続の操作で <c>Stop</c> や大きな移動の情報が失われない。
    /// 通番はセッション中に単調増加し、0 は「現在のシーンでは未発生」を表す。
    /// </summary>
    internal struct SkirtTimelineOperationSnapshot
    {
        /// <summary>シーン世代。</summary>
        public int SceneGeneration;
        /// <summary>種別を問わない、最新の操作の通番。</summary>
        public long LatestActionSeq;
        /// <summary>最新の操作の種別。</summary>
        public SkirtTimelineOperation LatestKind;
        /// <summary>最新の操作周期の、開始前の時刻と最終目標の時刻（秒）。</summary>
        public float StartTime, TargetTime;
        /// <summary>最新の <c>Stop</c> の通番。</summary>
        public long LatestStopSeq;
        /// <summary>最新の <c>Stop</c> の目標時刻（秒）。</summary>
        public float LatestStopTargetTime;
        /// <summary>整定を必要とする、大きな時刻移動の最新の通番。</summary>
        public long LatestJumpSeq;
        /// <summary>冷却を迂回した姿勢判定だけを必要とする、小さな移動や周回の最新の通番。</summary>
        public long LatestCheckSeq;
        /// <summary>Seek の開始に伴い、物理の古い残り時間を捨てるべき最新の通番。</summary>
        public long LatestCutSeq;
        /// <summary>連続スクラブの通し番号と、現在も継続中か。</summary>
        public int ScrubSerial;
        /// <summary>連続スクラブが継続中か。</summary>
        public bool ScrubActive;
    }

    /// <summary>
    /// Timeline の操作通知と毎フレームの時刻観測を、1 周期 1 件の結果へ集約する。
    /// 通知の時点では記録だけを行い、通番は <see cref="Observe"/> で確定する。そのため、観測後に届いた操作は次の周期で必ず回収される。
    /// Unity に依存せず、メモリも確保しない。
    /// </summary>
    internal sealed class SkirtTimelineOperationMonitor
    {
        /// <summary>大きな移動とみなす時刻差（秒）。</summary>
        public const double JumpSeconds = 0.10;
        /// <summary>長さを取得できない場合に、1 コマ戻しで動きうる最大の時刻差（秒）。1 Hz の丸めを含む。</summary>
        private const double MaxStepSeconds = 1.5;

        /// <summary>次の確定を待つ操作。</summary>
        private struct Pending
        {
            public SkirtTimelineOperation Kind;
            public float Start, Target, StopTarget;
            public bool Stop, TimeChanged, StateChanged, Jump, Check, SeekLike, WideStep, GridTouched;
        }

        private SkirtPlaybackMonitor _playback;
        private SkirtTimelineOperationSnapshot _snapshot;
        private Pending _pending;
        private long _sequence;
        private int _depth, _seekDepth;
        private TimelinePlaybackState _outerState;
        private float _scrubOrigin;
        private bool _pointerScrub, _idleScrub, _seekLastCycle;

        /// <summary>最後に確定した集約結果。</summary>
        public SkirtTimelineOperationSnapshot Snapshot => _snapshot;

        /// <summary>スクラブの終了判定のために、ポインターの押下状態が必要か。</summary>
        public bool NeedsPointer => _pointerScrub || _pending.GridTouched;

        /// <summary>
        /// 外部へ返す再生状態を決める。
        /// <c>SeekPlaybackTime</c> の処理中は、一時的な「再生中」ではなく、操作前の状態を返す。
        /// </summary>
        /// <param name="actual">Timeline から読み取った状態。</param>
        public TimelinePlaybackState ResolveState(TimelinePlaybackState actual)
        {
            return _seekDepth > 0 ? _outerState : actual;
        }

        /// <summary>フックの Prefix。操作前の値を退避し、入れ子を 1 段深くする。</summary>
        public SkirtTimelineHookScope Enter(SkirtTimelineHook hook, TimelinePlaybackState state, float time, float duration)
        {
            var scope = new SkirtTimelineHookScope
            {
                Entered = true, Hook = hook, SceneGeneration = _snapshot.SceneGeneration,
                Depth = _depth, SeekDepth = _seekDepth,
                StateBefore = ResolveState(state), TimeBefore = time, Duration = duration
            };
            _depth++;
            if (hook == SkirtTimelineHook.Seek)
            {
                _outerState = scope.StateBefore;
                _seekDepth++;
            }
            return scope;
        }

        /// <summary>フックの Postfix。例外なく完了した、最も外側の操作だけを記録する。<c>Stop</c> は入れ子でも記録する。</summary>
        /// <param name="scope">Prefix で退避した値。</param>
        /// <param name="time">操作後の再生時刻（秒）。</param>
        public void Complete(SkirtTimelineHookScope scope, float time)
        {
            if (!scope.Entered || scope.SceneGeneration != _snapshot.SceneGeneration) return;
            if (scope.Hook == SkirtTimelineHook.Stop)
            {
                RecordStop(scope.TimeBefore, time);
                return;
            }
            if (scope.Depth != 0) return;

            switch (scope.Hook)
            {
                case SkirtTimelineHook.Play:
                    RecordState(scope.StateBefore == TimelinePlaybackState.Playing
                        ? SkirtTimelineOperation.Pause : SkirtTimelineOperation.Play, time);
                    break;
                case SkirtTimelineHook.Pause:
                    if (scope.StateBefore != TimelinePlaybackState.Stopped) RecordState(SkirtTimelineOperation.Pause, time);
                    break;
                case SkirtTimelineHook.NextFrame:
                case SkirtTimelineHook.PreviousFrame:
                    if (!Moved(scope.TimeBefore, time)) return;
                    bool wide = IsWideStep(scope, time);
                    RecordMove(SkirtTimelineOperation.Step, scope.TimeBefore, time, wide);
                    _pending.WideStep |= wide;
                    break;
                case SkirtTimelineHook.Seek:
                    if (!Moved(scope.TimeBefore, time)) return;
                    RecordMove(SkirtTimelineOperation.Seek, scope.TimeBefore, time, IsJump(scope.TimeBefore, time));
                    _pending.SeekLike = true;
                    break;
                case SkirtTimelineHook.Grid:
                    // ドラッグ全体の移動量で判定し、ゆっくり動かした場合も先頭の整定を 1 回だけ通す。
                    if (!_pointerScrub && !_pending.GridTouched) _scrubOrigin = scope.TimeBefore;
                    _pending.GridTouched = true;
                    if (!Moved(scope.TimeBefore, time)) return;
                    RecordMove(SkirtTimelineOperation.Scrub, scope.TimeBefore, time,
                        IsJump(scope.TimeBefore, time) || IsJump(_scrubOrigin, time));
                    _pending.SeekLike = true;
                    break;
            }
        }

        /// <summary>フックの Finalizer。例外の有無にかかわらず、入れ子の深さを Prefix の前へ戻す。重ねて呼んでも結果は変わらない。</summary>
        public void Exit(SkirtTimelineHookScope scope)
        {
            if (!scope.Entered) return;
            _depth = scope.Depth;
            _seekDepth = scope.SeekDepth;
        }

        /// <summary>
        /// 1 周期分の再生時計を観測し、溜まっている操作へ通番を付けて確定する。1 フレームに 1 回だけ呼ぶこと。
        /// 時刻を動かす操作の記録があればそれを優先し、なければ時刻の不連続から推定する。
        /// 推定では、停止を <c>Stop</c> と断定しない。
        /// </summary>
        /// <param name="state">再生状態。</param>
        /// <param name="time">再生時刻（秒）。</param>
        /// <param name="duration">Timeline の長さ（秒）。取得できなければ 0。</param>
        /// <param name="gameTime"><c>Time.time</c>（秒）。</param>
        /// <param name="pointerHeld">ポインターが押されているか。<see cref="NeedsPointer"/> が false の場合は使わない。</param>
        /// <returns>時刻の観測結果。診断の集計にも使う。</returns>
        public SkirtPlaybackObservation Observe(TimelinePlaybackState state, float time, float duration, float gameTime, bool pointerHeld)
        {
            float previous = _playback.PreviousPlayback;
            SkirtPlaybackObservation seen = _playback.Observe(state, time, duration, gameTime, _pending.StateChanged);
            if (!_pending.TimeChanged && !_pending.Stop)
            {
                if (seen.Residual != 0.0)
                {
                    RecordMove(SkirtTimelineOperation.Estimated, previous, time, Math.Abs(seen.Residual) >= JumpSeconds);
                    _pending.SeekLike = true;
                }
                else if (seen.Wrapped) RecordMove(SkirtTimelineOperation.LoopWrap, previous, time, false);
            }

            bool scrubbed = _pointerScrub || _idleScrub;
            UpdateScrub(pointerHeld);
            Commit(scrubbed);
            _seekLastCycle = _pending.SeekLike;
            _pending = default(Pending);
            return seen;
        }

        /// <summary>
        /// シーンの切り替わりに合わせて、時刻の比較基準を破棄する。
        /// インポートでは既存キャラの未処理の操作を維持し、それ以外では世代を進めて操作をすべて破棄する。
        /// </summary>
        /// <param name="keepOperations">操作と世代を維持するか。</param>
        public void BeginScene(bool keepOperations)
        {
            _playback.DiscardPrevious();
            if (keepOperations) return;
            _snapshot = new SkirtTimelineOperationSnapshot { SceneGeneration = _snapshot.SceneGeneration + 1 };
            _pending = default(Pending);
            _pointerScrub = _idleScrub = _seekLastCycle = false;
        }

        /// <summary><c>Stop</c> を記録する。それより前の移動とスクラブは、停止後の姿勢に含まれるため破棄する。</summary>
        private void RecordStop(float before, float target)
        {
            if (_pending.Kind == SkirtTimelineOperation.None) _pending.Start = before;
            _pending.Kind = SkirtTimelineOperation.Stop;
            _pending.Target = _pending.StopTarget = target;
            _pending.Stop = true;
            _pending.Jump = _pending.Check = _pending.SeekLike = _pending.WideStep = _pending.GridTouched = false;
        }

        /// <summary>時刻を動かさない、再生状態だけの変更を記録する。</summary>
        private void RecordState(SkirtTimelineOperation kind, float time)
        {
            if (_pending.Kind == SkirtTimelineOperation.None) _pending.Start = time;
            _pending.Kind = kind;
            _pending.Target = time;
            _pending.StateChanged = true;
        }

        /// <summary>時刻の移動を記録する。同じ周期の複数の移動は、最初の開始時刻と最後の目標時刻へまとめる。</summary>
        private void RecordMove(SkirtTimelineOperation kind, float before, float target, bool jump)
        {
            if (_pending.Kind == SkirtTimelineOperation.None) _pending.Start = before;
            _pending.Kind = kind;
            _pending.Target = target;
            _pending.TimeChanged = true;
            if (jump) _pending.Jump = true;
            else _pending.Check = true;
        }

        /// <summary>
        /// スクラブの開始と終了を判定する。
        /// グリッド操作はポインターが離れるまで継続とみなし、由来が分からない連続 Seek だけは、操作のない周期で終了とする。
        /// </summary>
        private void UpdateScrub(bool pointerHeld)
        {
            if (_pending.Stop) _pointerScrub = _idleScrub = false;
            bool pointerCycle = _pointerScrub || _pending.GridTouched;
            if (_pending.GridTouched && !_pointerScrub) _snapshot.ScrubSerial++;
            _pointerScrub = pointerCycle && pointerHeld;
            if (pointerCycle) _idleScrub = false;
            else if (_idleScrub) _idleScrub = _pending.SeekLike;
            else if (_pending.SeekLike && _pending.Jump)
            {
                _idleScrub = true;
                _snapshot.ScrubSerial++;
            }
            _snapshot.ScrubActive = _pointerScrub || _idleScrub;
        }

        /// <summary>溜まっている操作へ通番を付ける。<c>Stop</c> と後続の操作には別々の通番を与える。</summary>
        /// <param name="scrubbed">この周期より前からスクラブが続いていたか。</param>
        private void Commit(bool scrubbed)
        {
            if (_pending.Kind == SkirtTimelineOperation.None) return;
            _snapshot.LatestKind = _pending.Kind;
            _snapshot.StartTime = _pending.Start;
            _snapshot.TargetTime = _pending.Target;
            if (_pending.Stop)
            {
                _snapshot.LatestStopSeq = _snapshot.LatestActionSeq = ++_sequence;
                _snapshot.LatestStopTargetTime = _pending.StopTarget;
                if (_pending.Kind == SkirtTimelineOperation.Stop) return;
            }
            long seq = _snapshot.LatestActionSeq = ++_sequence;
            if (_pending.Jump) _snapshot.LatestJumpSeq = seq;
            if (_pending.Check) _snapshot.LatestCheckSeq = seq;
            // 連続操作のたびに残り時間を捨てると、高 FPS では積分 1 回分に永遠に届かない。
            if (_pending.WideStep || (_pending.SeekLike && !scrubbed && !_seekLastCycle)) _snapshot.LatestCutSeq = seq;
        }

        /// <summary>
        /// 1 コマ操作が、終端の剰余計算によって全区間を飛び越えたか。
        /// 低いフレームレート設定では通常の 1 コマも大きく動くため、移動量だけでは判定しない。
        /// </summary>
        private static bool IsWideStep(SkirtTimelineHookScope scope, float time)
        {
            if (scope.Duration > 0f) return scope.TimeBefore >= scope.Duration;
            return scope.Hook == SkirtTimelineHook.NextFrame
                ? time < scope.TimeBefore
                : (double)scope.TimeBefore - time > MaxStepSeconds;
        }

        /// <summary>有限の時刻へ実際に移動したか。</summary>
        private static bool Moved(float before, float after)
        {
            return SkirtStepClock.IsFinite(after) && after != before;
        }

        /// <summary>大きな移動か。移動前の時刻が不正な場合も、大きな移動として扱う。</summary>
        private static bool IsJump(float before, float after)
        {
            return !(Math.Abs((double)after - before) < JumpSeconds);
        }
    }

    /// <summary>1 つの Controller が、このフレームで Timeline 操作に対して行う処理。</summary>
    internal enum SkirtTimelineAction
    {
        /// <summary>整定を要求しない。</summary>
        None,
        /// <summary>停止専用の強い再現を伴って整定する。</summary>
        SettleStop,
        /// <summary>現在の姿勢へ整定する。</summary>
        SettleSeek,
        /// <summary>連続スクラブ中のため、姿勢の急変による整定も含めて見送る。</summary>
        Suppress
    }

    /// <summary>Timeline 操作の調停結果。既定値は「通常どおり」を表す。</summary>
    internal struct SkirtTimelineDecision
    {
        /// <summary>行う処理。</summary>
        public SkirtTimelineAction Action;
        /// <summary>姿勢の急変の判定で、整定直後の冷却時間を無視するか。</summary>
        public bool BypassCooldown;
        /// <summary>物理の古い残り時間を捨てるか。</summary>
        public bool DropRest;
        /// <summary>利用者の操作（自然な周回を除く）をこのフレームで処理したか。</summary>
        public bool Consumed;
    }

    /// <summary>
    /// Controller ごとの Timeline 操作の消費状態。
    /// 全 Controller が同じ集約結果を読み、処理済みの通番を個別に進めるため、待機や停止で遅れた Controller にも操作が届く。
    /// </summary>
    internal struct SkirtTimelineConsumer
    {
        private bool _bound, _leadSettled, _recheckWindow;
        private int _scrubSerial;
        private long _lastCutSeq;

        /// <summary>消費状態が属するシーン世代。</summary>
        public int SceneGeneration { get; private set; }
        /// <summary>処理済みの操作の最新通番。</summary>
        public long LastConsumedActionSeq { get; private set; }
        /// <summary>処理済みの <c>Stop</c> の最新通番。</summary>
        public long LastConsumedStopSeq { get; private set; }
        /// <summary>遅れて届く姿勢のために、次の有効な 1 フレームだけ冷却を無視して再確認するか。</summary>
        public bool PostActionRecheck { get; private set; }
        /// <summary>連続スクラブの抑止中か。</summary>
        public bool ScrubActive { get; private set; }

        /// <summary>
        /// 最初の初期化で一度だけ呼び、生成前に確定した操作を処理済みにする。
        /// 同じ Controller の再初期化では何もしないため、FK などで止まっている間の操作は残る。
        /// </summary>
        public void Bind(SkirtTimelineOperationSnapshot snapshot)
        {
            if (_bound) return;
            _bound = true;
            SceneGeneration = snapshot.SceneGeneration;
            MarkConsumed(snapshot);
        }

        /// <summary>未処理の <c>Stop</c> があるか。</summary>
        public bool HasPendingStop(SkirtTimelineOperationSnapshot snapshot)
        {
            return _bound && snapshot.LatestStopSeq > (snapshot.SceneGeneration == SceneGeneration ? LastConsumedStopSeq : 0);
        }

        /// <summary>
        /// このフレームの処理を決め、対象の操作を処理済みにする。
        /// 物理の一時停止中は何も処理せず、時計だけの停止中は <c>Stop</c> だけを処理する。
        /// Stage B と Grab 目標の更新が済み、整定を実行できる状態でだけ呼ぶこと。
        /// </summary>
        /// <param name="snapshot">この周期の集約結果。</param>
        /// <param name="userPaused">利用者が物理を一時停止しているか。</param>
        /// <param name="clockStopped">時間倍率 0 などで、物理の時計だけが止まっているか。</param>
        /// <param name="autoSettle">自動 Settle が有効か。無効なら整定を要求せず、残り時間の整理だけを行う。</param>
        public SkirtTimelineDecision Resolve(SkirtTimelineOperationSnapshot snapshot, bool userPaused, bool clockStopped, bool autoSettle)
        {
            var decision = new SkirtTimelineDecision();
            Synchronize(snapshot);
            _recheckWindow = false;
            if (userPaused) return decision;

            bool stop = HasPendingStop(snapshot);
            if (clockStopped && !stop) return decision;
            bool jump = snapshot.LatestJumpSeq > LastConsumedActionSeq;
            bool check = snapshot.LatestCheckSeq > LastConsumedActionSeq;
            bool cut = snapshot.LatestCutSeq > _lastCutSeq;
            decision.Consumed = stop || jump || cut || (check && snapshot.LatestKind != SkirtTimelineOperation.LoopWrap);

            if (!autoSettle)
            {
                decision.DropRest = stop || cut;
                MarkConsumed(snapshot);
                PostActionRecheck = ScrubActive = false;
                return decision;
            }

            if (snapshot.ScrubActive && (!ScrubActive || _scrubSerial != snapshot.ScrubSerial)) _leadSettled = false;
            _scrubSerial = snapshot.ScrubSerial;
            ScrubActive = snapshot.ScrubActive;

            if (stop || (jump && !(ScrubActive && _leadSettled)))
            {
                decision.Action = stop ? SkirtTimelineAction.SettleStop : SkirtTimelineAction.SettleSeek;
                _leadSettled = true;
                MarkConsumed(snapshot);
                PostActionRecheck = true;
                return decision;
            }

            bool recheck = PostActionRecheck;
            PostActionRecheck = false;
            decision.DropRest = cut;
            _lastCutSeq = snapshot.LatestCutSeq;
            if (ScrubActive && (jump || check || !recheck))
            {
                // 未処理の移動は消費せずに残し、スクラブの終了時に最終姿勢で 1 回だけ処理する。
                decision.Action = SkirtTimelineAction.Suppress;
                return decision;
            }

            _recheckWindow = recheck;
            decision.BypassCooldown = check || recheck;
            MarkConsumed(snapshot);
            return decision;
        }

        /// <summary>
        /// リセットが現在の姿勢を確定するのに合わせて、確定済みの操作をまとめて処理済みにする。
        /// 集約結果より後に届いた操作は、次の機会まで残る。
        /// </summary>
        /// <returns>未処理の <c>Stop</c> を処理したため、停止専用の再現も同時に適用すべき場合は true。</returns>
        public bool ConsumeWithReset(SkirtTimelineOperationSnapshot snapshot, bool autoSettle)
        {
            Synchronize(snapshot);
            bool stop = HasPendingStop(snapshot), jump = snapshot.LatestJumpSeq > LastConsumedActionSeq;
            MarkConsumed(snapshot);
            _recheckWindow = false;
            if (!autoSettle || !(stop || jump)) return false;
            _leadSettled = PostActionRecheck = true;
            return stop;
        }

        /// <summary>
        /// 発生した整定が、直前の Timeline 整定に対して正当な補正か、意味のない繰り返しかを分類する。診断専用。
        /// </summary>
        /// <param name="reason">整定の発火理由。</param>
        public L1SettleFollowUp ClassifySettle(L1Reason reason)
        {
            switch (reason)
            {
                case L1Reason.RootMove:
                case L1Reason.RootRotation:
                case L1Reason.ColliderRotation:
                case L1Reason.ColliderMove:
                    return _recheckWindow ? L1SettleFollowUp.PostActionRecheck : L1SettleFollowUp.None;
                case L1Reason.Warp:
                    return _recheckWindow ? L1SettleFollowUp.Duplicate : L1SettleFollowUp.None;
                default:
                    return L1SettleFollowUp.None;
            }
        }

        /// <summary>シーン世代が変わっていれば、前のシーンの消費状態を破棄する。</summary>
        private void Synchronize(SkirtTimelineOperationSnapshot snapshot)
        {
            Bind(snapshot);
            if (SceneGeneration == snapshot.SceneGeneration) return;
            this = default(SkirtTimelineConsumer);
            _bound = true;
            SceneGeneration = snapshot.SceneGeneration;
        }

        /// <summary>集約結果に含まれる操作をすべて処理済みにする。</summary>
        private void MarkConsumed(SkirtTimelineOperationSnapshot snapshot)
        {
            LastConsumedActionSeq = snapshot.LatestActionSeq;
            LastConsumedStopSeq = snapshot.LatestStopSeq;
            _lastCutSeq = snapshot.LatestCutSeq;
        }
    }

    /// <summary>Timeline 操作・ワープ・時計の停止・通常の姿勢判定が重なったときの優先順位を決める純ロジック。</summary>
    internal static class SkirtTimelineArbitration
    {
        /// <summary>
        /// 時間収支が決まった後の処理を決める。
        /// 停止中はそのまま実行し、ワープは Seek より優先する。どちらも 1 回の整定で両方の要求を満たす。
        /// </summary>
        public static SkirtStepAction ResolveAction(SkirtStepPlan plan, SkirtWarpState warp, bool autoSettle, SkirtTimelineDecision timeline)
        {
            SkirtStepAction action = SkirtStepExecutionLogic.ResolveAction(plan, warp, autoSettle);
            if (action != SkirtStepAction.CheckPoseSnap) return action;
            if (timeline.Action == SkirtTimelineAction.SettleSeek) return SkirtStepAction.SettleSeek;
            return timeline.Action == SkirtTimelineAction.Suppress ? SkirtStepAction.Simulate : action;
        }

        /// <summary>停止専用の再現で使う、コライダー半径の倍率を返す。通常の増減が行き着く値に合わせる。</summary>
        /// <param name="blendRatio">フェードと風を反映したブレンド率。</param>
        /// <param name="returnStart">コライダーを縮め始めるブレンド率。</param>
        public static float StopCollisionScale(float blendRatio, float returnStart)
        {
            return blendRatio < returnStart ? 1f : 0f;
        }
    }
}
