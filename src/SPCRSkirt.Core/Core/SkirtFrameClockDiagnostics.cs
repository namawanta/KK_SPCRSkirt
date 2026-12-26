using System;
using System.Globalization;
using System.Text;
using SPCRSkirt.Timeline;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// 再生時刻の不連続の種別（1 フレームにつき 1 つだけ成立する）。
    /// <c>StopTransition</c> = 再生から停止への遷移、<c>JumpBackward</c> = 逆行（通常のループの折り返しを含む）、
    /// <c>JumpForward</c> = 期待される進行を許容差より大きく超えた前進。
    /// </summary>
    internal enum PlaybackDiscontinuity { None, StopTransition, JumpBackward, JumpForward }

    /// <summary>Timeline の再生時刻をフレームごとに観測し、不連続を種別ごとに数える。既定値がそのまま初期状態になる。</summary>
    internal struct SkirtPlaybackMonitor
    {
        /// <summary>期待進行との差として許す最小の幅（秒）。</summary>
        public const double MinTolerance = 0.005;
        /// <summary>ゲーム時刻に対する許容差の比率。長時間起動後の <c>float</c> の丸め（約 4 ULP）を不連続と誤認しないために使う。</summary>
        private const double RelativeTolerance = 1.0 / (1 << 21);

        private bool _hasPrevious, _wasPlaying;
        private float _previousPlayback, _previousGame;

        /// <summary>状態を取得できたフレーム数。</summary>
        public long Frames { get; private set; }
        /// <summary>再生状態が不明だったフレーム数。</summary>
        public long UnknownFrames { get; private set; }
        /// <summary>再生から停止へ遷移した回数。</summary>
        public long StopTransitions { get; private set; }
        /// <summary>再生時刻が逆行した回数。通常のループの折り返しを含む。</summary>
        public long JumpsBackward { get; private set; }
        /// <summary>再生時刻が期待進行を超えて前進した回数。</summary>
        public long JumpsForward { get; private set; }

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
        /// 1 フレーム分の再生状態と時刻を観測し、前回との不連続を分類する。
        /// 期待進行は、停止中は 0、再生継続中はゲーム時刻の差とする。初回・再開時・状態不明の直後は、基準を更新するだけで分類しない。
        /// </summary>
        /// <param name="state">再生状態。</param>
        /// <param name="playbackTime">再生時刻（秒）。</param>
        /// <param name="gameTime"><c>Time.time</c>（秒）。</param>
        public PlaybackDiscontinuity Observe(TimelinePlaybackState state, float playbackTime, float gameTime)
        {
            if (state == TimelinePlaybackState.Unknown || float.IsNaN(playbackTime) || float.IsInfinity(playbackTime))
            {
                ++UnknownFrames;
                _hasPrevious = false;
                return PlaybackDiscontinuity.None;
            }

            ++Frames;
            bool playing = state == TimelinePlaybackState.Playing;
            var result = PlaybackDiscontinuity.None;
            if (_hasPrevious && (_wasPlaying || !playing))
            {
                double expected = playing ? (double)gameTime - _previousGame : 0.0;
                double residual = (double)playbackTime - _previousPlayback - expected;
                if (_wasPlaying && !playing)
                {
                    result = PlaybackDiscontinuity.StopTransition;
                    ++StopTransitions;
                }
                else if (playbackTime < _previousPlayback)
                {
                    result = PlaybackDiscontinuity.JumpBackward;
                    ++JumpsBackward;
                }
                else if (residual > Tolerance(gameTime))
                {
                    result = PlaybackDiscontinuity.JumpForward;
                    ++JumpsForward;
                }
            }

            _hasPrevious = true;
            _wasPlaying = playing;
            _previousPlayback = playbackTime;
            _previousGame = gameTime;
            return result;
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
        /// <summary>再生時刻の監視。</summary>
        public SkirtPlaybackMonitor Playback;
        /// <summary>入力換算 FPS の分布。</summary>
        public SkirtInputRateHistogram InputRate;

        /// <summary>ダンプ時専用。集計結果を文字列へ追記する。</summary>
        /// <param name="sb">追記先。</param>
        /// <param name="clockStatus">Timeline の時計の取得状況。</param>
        /// <param name="seekCalls">参考値として併記する、<c>Seek</c> フックの累計回数。</param>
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
                "  Timeline playback clock={0} frames={1} unknown={2} discontinuity stop={3} backward={4} (incl. normal loop wrap) forward={5} | Seek hook lifetime calls={6} (reference)",
                clockStatus, p.Frames, p.UnknownFrames, p.StopTransitions, p.JumpsBackward, p.JumpsForward, seekCalls));
        }
    }
}
