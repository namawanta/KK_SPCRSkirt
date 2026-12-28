using System;
using System.Globalization;
using System.Text;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// L1 と L2 が同じ期間に進めた時間の、セッション通算の累計。
    /// 履歴リングの一周に影響されないよう、確定したフレームごとに <c>double</c> で積算する。
    /// </summary>
    internal struct SkirtLayerClockTotals
    {
        /// <summary>通常実行の L1（積分 0 秒を含む）と、実行した L2 の両方がそろった共通期間のフレーム数。</summary>
        public long CommonFrames;
        /// <summary>L1 が Settle またはリセットを行ったため、比較から外したフレーム数。</summary>
        public long SettleFrames;
        /// <summary>L1 が Early / Delay で計算を省略したため、比較から外したフレーム数。</summary>
        public long SkippedFrames;
        /// <summary>L1 だけが実行されたフレーム数（L2 は非表示・対象なしなど）。</summary>
        public long L1OnlyFrames;
        /// <summary>L2 だけが実行されたフレーム数。</summary>
        public long L2OnlyFrames;
        /// <summary>L1 と L2 で Job の初期化世代が食い違い、比較から外したフレーム数。</summary>
        public long MismatchedFrames;
        /// <summary>共通ウォームアップ中のため除外したフレーム数。</summary>
        public long WarmupFrames;
        /// <summary>共通期間に L1 が積分した時間の合計（秒）。</summary>
        public double L1Seconds;
        /// <summary>共通期間に L2 が適用した時間の合計（秒）。</summary>
        public double L2Seconds;
        /// <summary>L1 だけが実行されたフレームで、L1 が積分した時間の合計（秒）。</summary>
        public double L1OnlySeconds;
        /// <summary>L2 だけが実行されたフレームで、L2 が適用した時間の合計（秒）。</summary>
        public double L2OnlySeconds;
        /// <summary>Settle または Early / Delay のフレームで、L2 が適用した時間の合計（秒）。</summary>
        public double ExcludedL2Seconds;

        /// <summary>共通期間が 1 フレーム以上あり、時間差を評価できるか。</summary>
        public bool HasCommonPeriod => CommonFrames > 0;
        /// <summary>共通期間の時間差（L2 − L1、秒）。<see cref="HasCommonPeriod"/> が false の間は意味を持たない。</summary>
        public double DriftSeconds => L2Seconds - L1Seconds;
    }

    /// <summary>
    /// 1 つの Controller に属する、L1 と L2 の経過時間の突き合わせ領域。
    /// 記録セッションごとに履歴と同時に確保し、以後の記録ではメモリを確保しない。メインスレッド専用。
    /// 同じ Controller に複数の SMR があっても、（セッション, Job 初期化世代, フレーム）が同じ L2 の記録は最初の 1 回だけ採用する。
    /// </summary>
    internal sealed class SkirtLayerClock
    {
        /// <summary>1 フレーム内の L1 の実行種別。大きい値ほど優先して、そのフレームの種別とする。</summary>
        private enum L1Side { None, Skipped, Normal, Settle }

        /// <summary>この領域が属するセッション番号。</summary>
        public readonly int Session;

        private int _l1Frame = -1, _l1Generation;
        private L1Side _l1Side;
        private double _l1Seconds;
        private int _l2Frame = -1, _l2Generation;
        private bool _l2Noted;
        private double _l2Seconds;
        private SkirtLayerClockTotals _totals;

        /// <summary>セッション番号を指定して領域を作成する。</summary>
        public SkirtLayerClock(int session)
        {
            Session = session;
        }

        /// <summary>確定済みフレームの累計。</summary>
        public SkirtLayerClockTotals Totals => _totals;

        /// <summary>L1 が通常実行で積分した時間を仮記録する。積分しなかった場合も 0 秒として渡す。</summary>
        public void NoteL1Normal(int frame, int generation, double seconds)
        {
            OpenL1(frame, generation, L1Side.Normal);
            _l1Seconds += seconds;
        }

        /// <summary>L1 が Settle を行ったことを仮記録する。</summary>
        public void NoteL1Settle(int frame, int generation)
        {
            OpenL1(frame, generation, L1Side.Settle);
        }

        /// <summary>L1 がリセットを完了したことを仮記録する。L2 へ渡す時間が 0 秒になるため、Settle と同じく比較から外す。</summary>
        public void NoteL1Reset(int frame, int generation)
        {
            OpenL1(frame, generation, L1Side.Settle);
        }

        /// <summary>L1 が Early / Delay で計算を省略したことを仮記録する。</summary>
        public void NoteL1Skipped(int frame, int generation)
        {
            OpenL1(frame, generation, L1Side.Skipped);
        }

        /// <summary>L2 の処理に先立ち、記録先のフレームと Job 初期化世代を指定する。同じ組み合わせなら記録済みの状態を保つ。</summary>
        public void BeginL2(int generation, int frame)
        {
            if (_l2Frame == frame && _l2Generation == generation) return;
            _l2Frame = frame;
            _l2Generation = generation;
            _l2Noted = false;
            _l2Seconds = 0.0;
        }

        /// <summary>L2 が実際に適用した時間を仮記録する。</summary>
        /// <returns>採用した場合は true。同じフレームと世代で記録済み、または <see cref="BeginL2"/> 前なら false。</returns>
        public bool NoteL2(double seconds)
        {
            if (_l2Noted || _l2Frame < 0) return false;
            _l2Noted = true;
            _l2Seconds = seconds;
            return true;
        }

        /// <summary>
        /// 指定フレームの仮記録を突き合わせて累計へ確定し、仮記録を破棄する。
        /// 別セッションの確定要求、別フレームの仮記録、どちらも実行されなかったフレームは、累計に影響しない。
        /// </summary>
        /// <param name="session">確定を要求したセッション番号。</param>
        /// <param name="frame">確定するフレーム番号。</param>
        /// <param name="warmingUp">L1 / L2 共通のウォームアップ中か。</param>
        public void Commit(int session, int frame, bool warmingUp)
        {
            if (session == Session)
            {
                L1Side side = _l1Frame == frame ? _l1Side : L1Side.None;
                bool hasL2 = _l2Noted && _l2Frame == frame;
                if (side != L1Side.None || hasL2) Accumulate(side, hasL2, warmingUp);
            }
            _l1Side = L1Side.None;
            _l1Seconds = 0.0;
            _l1Frame = _l2Frame = -1;
            _l2Noted = false;
            _l2Seconds = 0.0;
        }

        /// <summary>1 フレーム分の仮記録を、該当する区分の累計へ加える。</summary>
        private void Accumulate(L1Side side, bool hasL2, bool warmingUp)
        {
            if (warmingUp)
            {
                ++_totals.WarmupFrames;
            }
            else if (side == L1Side.Settle || side == L1Side.Skipped)
            {
                if (side == L1Side.Settle) ++_totals.SettleFrames;
                else ++_totals.SkippedFrames;
                if (hasL2) _totals.ExcludedL2Seconds += _l2Seconds;
            }
            else if (!hasL2)
            {
                ++_totals.L1OnlyFrames;
                _totals.L1OnlySeconds += _l1Seconds;
            }
            else if (side == L1Side.None)
            {
                ++_totals.L2OnlyFrames;
                _totals.L2OnlySeconds += _l2Seconds;
            }
            else if (_l1Generation != _l2Generation)
            {
                ++_totals.MismatchedFrames;
            }
            else
            {
                ++_totals.CommonFrames;
                _totals.L1Seconds += _l1Seconds;
                _totals.L2Seconds += _l2Seconds;
            }
        }

        /// <summary>L1 の仮記録の対象を切り替え、フレーム内で最も優先度の高い種別を残す。</summary>
        private void OpenL1(int frame, int generation, L1Side side)
        {
            if (_l1Frame != frame || _l1Generation != generation)
            {
                _l1Frame = frame;
                _l1Generation = generation;
                _l1Side = L1Side.None;
                _l1Seconds = 0.0;
            }
            if (side > _l1Side) _l1Side = side;
        }

        /// <summary>ダンプ時専用。累計を文字列へ追記する。共通期間がない場合は、差が 0 と誤読されないよう「no common period」と表示する。</summary>
        public void AppendSummary(StringBuilder sb)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            SkirtLayerClockTotals t = _totals;
            sb.AppendLine(t.HasCommonPeriod
                ? string.Format(ic,
                    "      L1/L2 clock common frames={0} L1={1:F6}s L2={2:F6}s drift(L2-L1)={3:F6}s (normal L1 incl. 0s frames, after shared warmup)",
                    t.CommonFrames, t.L1Seconds, t.L2Seconds, t.DriftSeconds)
                : "      L1/L2 clock no common period (drift not measured)");
            sb.AppendLine(string.Format(ic,
                "        excluded frames warmup={0} settle={1} earlyDelay={2} generationMismatch={3} excludedL2={4:F6}s missing L1only={5}/{6:F6}s L2only={7}/{8:F6}s",
                t.WarmupFrames, t.SettleFrames, t.SkippedFrames, t.MismatchedFrames, t.ExcludedL2Seconds,
                t.L1OnlyFrames, t.L1OnlySeconds, t.L2OnlyFrames, t.L2OnlySeconds));
        }
    }
}
