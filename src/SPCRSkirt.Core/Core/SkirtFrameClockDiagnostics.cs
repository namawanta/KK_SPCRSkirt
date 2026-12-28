using System;
using System.Globalization;
using System.Text;
using SPCRSkirt.Timeline;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// 再生時刻の変化の種別（1 フレームにつき 1 つだけ成立する）。
    /// <c>StopTransition</c> = 再生から停止への遷移、<c>JumpBackward</c> / <c>JumpForward</c> = 期待より手前・先への不連続な移動、
    /// <c>LoopWrap</c> = 期待どおりに進んだ結果の自然な周回。
    /// </summary>
    internal enum PlaybackDiscontinuity { None, StopTransition, JumpBackward, JumpForward, LoopWrap }

    /// <summary>1 フレーム分の再生時刻の観測結果。既定値は「再生状態が不明」を表す。</summary>
    internal struct SkirtPlaybackObservation
    {
        /// <summary>再生状態と時刻を取得できたか。</summary>
        public bool Known;
        /// <summary>変化の種別。</summary>
        public PlaybackDiscontinuity Kind;
        /// <summary>自然な周回をまたいだか。再生から停止への遷移と同時に成立することもある。</summary>
        public bool Wrapped;
        /// <summary>期待した進行との符号付きの差（秒）。許容差の内側、または比較できない場合は 0。</summary>
        public double Residual;
    }

    /// <summary>
    /// Timeline の再生時刻をフレームごとに観測し、期待した進行との違いを調べる。
    /// 診断の有無に関係なく動かし、集計は行わない。既定値がそのまま初期状態になる。
    /// </summary>
    internal struct SkirtPlaybackMonitor
    {
        /// <summary>期待進行との差として許す最小の幅（秒）。</summary>
        public const double MinTolerance = 0.005;
        /// <summary>ゲーム時刻に対する許容差の比率。長時間起動後の <c>float</c> の丸め（約 4 ULP）を不連続と誤認しないために使う。</summary>
        private const double RelativeTolerance = 1.0 / (1 << 21);

        private bool _hasPrevious, _wasPlaying;
        private float _previousGame, _previousDuration;

        /// <summary>前回観測した再生時刻（秒）。</summary>
        public float PreviousPlayback { get; private set; }

        /// <summary>指定したゲーム時刻での許容差（秒）を返す。</summary>
        public static double Tolerance(float gameTime)
        {
            return Math.Max(MinTolerance, Math.Abs((double)gameTime) * RelativeTolerance);
        }

        /// <summary>前回の時刻を破棄する。シーン変更など、前後のフレームを比較できない場合に呼ぶ。</summary>
        public void DiscardPrevious()
        {
            _hasPrevious = false;
        }

        /// <summary>
        /// 1 フレーム分の再生状態と時刻を観測し、前回からの変化を分類する。
        /// 停止中は動かないこと、再生中はゲーム時刻と同じだけ周期上を進むこと、再生と停止が切り替わったフレームは
        /// その範囲内で進むことを期待する。長さが無効または変更された場合や、周期に対して許容差が粗すぎる場合は、基準の更新だけを行う。
        /// </summary>
        /// <param name="state">再生状態。</param>
        /// <param name="playbackTime">再生時刻（秒）。</param>
        /// <param name="duration">Timeline の長さ（秒）。取得できなければ 0。</param>
        /// <param name="gameTime"><c>Time.time</c>（秒）。</param>
        /// <param name="stateToggled">前回の観測から今回までに、再生または一時停止の操作があったか。</param>
        public SkirtPlaybackObservation Observe(TimelinePlaybackState state, float playbackTime, float duration, float gameTime, bool stateToggled)
        {
            var seen = new SkirtPlaybackObservation();
            if (state == TimelinePlaybackState.Unknown || !SkirtStepClock.IsFinite(playbackTime) || !SkirtStepClock.IsFinite(gameTime))
            {
                _hasPrevious = false;
                return seen;
            }

            seen.Known = true;
            bool playing = state == TimelinePlaybackState.Playing;
            double elapsed = (double)gameTime - _previousGame;
            if (_hasPrevious && elapsed >= 0.0)
            {
                double tolerance = Tolerance(gameTime);
                if (stateToggled || playing != _wasPlaying) CompareToggled(ref seen, playbackTime, duration, elapsed, tolerance);
                else if (playing) CompareAdvancing(ref seen, playbackTime, duration, elapsed, tolerance);
                else CompareStopped(ref seen, playbackTime, tolerance);
            }
            if (_hasPrevious && _wasPlaying && !playing) seen.Kind = PlaybackDiscontinuity.StopTransition;

            _hasPrevious = true;
            _wasPlaying = playing;
            PreviousPlayback = playbackTime;
            _previousGame = gameTime;
            _previousDuration = duration;
            return seen;
        }

        /// <summary>停止が続いている間の移動を調べる。長さは使わない。</summary>
        private void CompareStopped(ref SkirtPlaybackObservation seen, float current, double tolerance)
        {
            double moved = (double)current - PreviousPlayback;
            if (Math.Abs(moved) > tolerance) MarkJump(ref seen, moved, moved < 0.0);
        }

        /// <summary>再生が続いている間の進行を、周期上の最短差で調べる。1 フレームで何周していてもよい。</summary>
        private void CompareAdvancing(ref SkirtPlaybackObservation seen, float current, float duration, double elapsed, double tolerance)
        {
            if (!CanCompare(duration, tolerance)) return;
            double period = duration;
            double target = PreviousPlayback + elapsed;
            double laps = Math.Floor(target / period);
            double predicted = target - laps * period;
            double difference = current - predicted;
            difference -= period * Math.Round(difference / period);
            if (Math.Abs(difference) > tolerance)
            {
                MarkJump(ref seen, difference, current < predicted);
                return;
            }
            if (laps < 1.0 && (double)current - PreviousPlayback >= -tolerance) return;
            seen.Wrapped = true;
            seen.Kind = PlaybackDiscontinuity.LoopWrap;
        }

        /// <summary>再生と停止が切り替わったフレームの進行を調べる。切り替わった時点は分からないため、0 から経過時間までの進行を許す。</summary>
        private void CompareToggled(ref SkirtPlaybackObservation seen, float current, float duration, double elapsed, double tolerance)
        {
            if (!CanCompare(duration, tolerance) || elapsed >= duration) return;
            double period = duration;
            double moved = (double)current - PreviousPlayback;
            double advance = moved - period * Math.Floor(moved / period);
            double beyond = advance - elapsed, before = period - advance;
            if (beyond > tolerance && before > tolerance)
            {
                double residual = beyond <= before ? beyond : -before;
                MarkJump(ref seen, residual, moved < 0.0);
                return;
            }
            if (moved >= -tolerance) return;
            seen.Wrapped = true;
            seen.Kind = PlaybackDiscontinuity.LoopWrap;
        }

        /// <summary>周期を使った比較ができるか。</summary>
        private bool CanCompare(float duration, double tolerance)
        {
            return duration > 0f && SkirtStepClock.IsFinite(duration) && duration == _previousDuration && tolerance < duration * 0.5;
        }

        /// <summary>不連続な移動を結果へ記録する。</summary>
        private static void MarkJump(ref SkirtPlaybackObservation seen, double residual, bool backward)
        {
            seen.Residual = residual;
            seen.Kind = backward ? PlaybackDiscontinuity.JumpBackward : PlaybackDiscontinuity.JumpForward;
        }
    }

    /// <summary>再生時刻の観測結果の、診断セッション内での集計。既定値がそのまま初期状態になる。</summary>
    internal struct SkirtPlaybackCounts
    {
        /// <summary>状態を取得できたフレーム数。</summary>
        public long Frames { get; private set; }
        /// <summary>再生状態が不明だったフレーム数。</summary>
        public long UnknownFrames { get; private set; }
        /// <summary>再生から停止へ遷移した回数。</summary>
        public long StopTransitions { get; private set; }
        /// <summary>期待より手前へ不連続に移動した回数。</summary>
        public long JumpsBackward { get; private set; }
        /// <summary>期待より先へ不連続に移動した回数。</summary>
        public long JumpsForward { get; private set; }
        /// <summary>自然に周回した回数。</summary>
        public long LoopWraps { get; private set; }

        /// <summary>1 フレーム分の観測結果を数える。</summary>
        public void Add(SkirtPlaybackObservation seen)
        {
            if (!seen.Known)
            {
                ++UnknownFrames;
                return;
            }
            ++Frames;
            switch (seen.Kind)
            {
                case PlaybackDiscontinuity.StopTransition: ++StopTransitions; break;
                case PlaybackDiscontinuity.JumpBackward: ++JumpsBackward; break;
                case PlaybackDiscontinuity.JumpForward: ++JumpsForward; break;
                case PlaybackDiscontinuity.LoopWrap: ++LoopWraps; break;
            }
        }
    }

    /// <summary>
    /// <c>Time.deltaTime</c> の逆数（入力換算 FPS。実際の描画 FPS ではない）の帯別フレーム数と、固定フレームレート録画の利用状況。
    /// 既定値がそのまま初期状態になる。
    /// </summary>
    internal struct SkirtInputRateHistogram
    {
        /// <summary>帯の数。0 番は <c>deltaTime</c> が 0 以下のフレーム専用で、1..7 番が低い FPS から順に並ぶ。</summary>
        public const int BandCount = 8;

        private long _nonPositive, _under20, _from20, _from35, _from50, _from75, _from115, _from170;

        /// <summary>固定フレームレート録画中だったフレーム数。</summary>
        public long CaptureFrames { get; private set; }
        /// <summary>最後に観測した正の <c>Time.captureFramerate</c>。</summary>
        public int LastCaptureFramerate { get; private set; }
        /// <summary>観測した <c>Time.captureFramerate</c> の最大値。</summary>
        public int MaxCaptureFramerate { get; private set; }

        /// <summary>経過時間（秒）が属する帯の番号を返す。各帯は下限の FPS を含み、上限を含まない。</summary>
        public static int BandOf(float deltaTime)
        {
            if (!(deltaTime > 0f)) return 0;
            if (deltaTime > 1f / 20f) return 1;
            if (deltaTime > 1f / 35f) return 2;
            if (deltaTime > 1f / 50f) return 3;
            if (deltaTime > 1f / 75f) return 4;
            if (deltaTime > 1f / 115f) return 5;
            return deltaTime > 1f / 170f ? 6 : 7;
        }

        /// <summary>1 フレーム分の経過時間と録画設定を数える。</summary>
        public void Observe(float deltaTime, int captureFramerate)
        {
            switch (BandOf(deltaTime))
            {
                case 0: ++_nonPositive; break;
                case 1: ++_under20; break;
                case 2: ++_from20; break;
                case 3: ++_from35; break;
                case 4: ++_from50; break;
                case 5: ++_from75; break;
                case 6: ++_from115; break;
                default: ++_from170; break;
            }
            if (captureFramerate <= 0) return;
            ++CaptureFrames;
            LastCaptureFramerate = captureFramerate;
            MaxCaptureFramerate = Math.Max(MaxCaptureFramerate, captureFramerate);
        }

        /// <summary>指定した帯（0..7）のフレーム数を返す。範囲外は 0。</summary>
        public long Count(int band)
        {
            switch (band)
            {
                case 0: return _nonPositive;
                case 1: return _under20;
                case 2: return _from20;
                case 3: return _from35;
                case 4: return _from50;
                case 5: return _from75;
                case 6: return _from115;
                case 7: return _from170;
                default: return 0;
            }
        }
    }

    /// <summary>パイプライン全体で 1 つだけ持つ、フレーム時計の診断（再生時刻の不連続と入力換算 FPS）。既定値の代入で一括リセットできる。</summary>
    internal struct SkirtFrameClockDiagnostics
    {
        /// <summary>再生時刻の観測結果の集計。</summary>
        public SkirtPlaybackCounts Playback;
        /// <summary>入力換算 FPS の分布。</summary>
        public SkirtInputRateHistogram InputRate;

        /// <summary>ダンプ時専用。集計結果を文字列へ追記する。</summary>
        /// <param name="sb">追記先。</param>
        /// <param name="clockStatus">Timeline の時計と操作フックの取得状況。</param>
        /// <param name="seekCalls">参考値として併記する、公開 <c>Seek</c> の呼び出し回数。物理の制御には使わない。</param>
        public void Append(StringBuilder sb, string clockStatus, int seekCalls)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            var h = InputRate;
            sb.AppendLine(string.Format(ic,
                "  Input FPS bands (入力換算 = 1/Time.deltaTime, not render FPS): dt<=0:{0} <20:{1} 20-35:{2} 35-50:{3} 50-75:{4} 75-115:{5} 115-170:{6} >=170:{7} | captureFramerate>0 frames={8} last={9} max={10}",
                h.Count(0), h.Count(1), h.Count(2), h.Count(3), h.Count(4), h.Count(5), h.Count(6), h.Count(7),
                h.CaptureFrames, h.LastCaptureFramerate, h.MaxCaptureFramerate));
            var p = Playback;
            sb.AppendLine(string.Format(ic,
                "  Timeline playback clock={0} frames={1} unknown={2} discontinuity stop={3} backward={4} forward={5} loopWrap={6} | public Seek lifetime calls={7} (reference)",
                clockStatus, p.Frames, p.UnknownFrames, p.StopTransitions, p.JumpsBackward, p.JumpsForward, p.LoopWraps, seekCalls));
        }
    }
}
