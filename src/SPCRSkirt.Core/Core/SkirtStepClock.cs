using System;

namespace SPCRSkirt.Core
{
    /// <summary>1 フレームの時間を、どの規則でサブステップへ分割したか。</summary>
    internal enum SkirtStepMode
    {
        /// <summary>ユーザーが物理そのものを一時停止している。</summary>
        UserPaused,
        /// <summary>時間倍率 0 などで、物理の時計だけが止まっている。</summary>
        ClockStopped,
        /// <summary>固定フレームレート録画中に、フレーム時間を余らせず積分する。</summary>
        ExactCapture,
        /// <summary>固定幅のサブステップで処理する。</summary>
        Fixed,
        /// <summary>上限回数を保ったまま、サブステップ幅を広げて処理する。</summary>
        Adaptive
    }

    /// <summary>入口で受理した 1 フレーム分の時間入力。フェード・待ち時間・積分が同じ値を共有する。</summary>
    internal struct SkirtClockInput
    {
        /// <summary>時間倍率を適用した経過時間（秒）。不正な入力は 0 とする。</summary>
        public float Scaled;
        /// <summary>上限を適用して受理した時間（秒）。停止中は 0。</summary>
        public float Accepted;
        /// <summary>入力上限で切り捨てた時間（秒）。</summary>
        public float InputLoss;
        /// <summary>ユーザーによる一時停止中か。</summary>
        public bool UserPaused;
        /// <summary>ユーザー停止ではなく、物理の時計だけが止まっているか。</summary>
        public bool ClockStopped;
        /// <summary>録画用の厳密ステップを使うか。</summary>
        public bool ExactCapture;
        /// <summary>非有限値や負値を安全な値へ置き換えたか。</summary>
        public bool Invalid;
    }

    /// <summary>1 フレーム分の時間収支と、サブステップの実行計画。</summary>
    internal struct SkirtStepPlan
    {
        /// <summary>適用した分割規則。</summary>
        public SkirtStepMode Mode;
        /// <summary>固定幅に換算した要求サブステップ数。停止中は 0。</summary>
        public int Requested;
        /// <summary>実際に積分するサブステップ数。積分しない場合は 0。</summary>
        public int Steps;
        /// <summary>固定サブステップ幅（秒）。</summary>
        public float FixedStep;
        /// <summary>実際に積分する時間（秒）。</summary>
        public float ProcTime;
        /// <summary>次回へ持ち越す時間（秒）。</summary>
        public float NextRest;
        /// <summary>処理能力の上限を超えたため失われた時間（秒）。固定幅の整数倍になる。</summary>
        public float StepLoss;
        /// <summary>通常モードから厳密ステップへ切り替わったときに破棄した、前回の残り時間（秒）。</summary>
        public float ModeSwitchLoss;
        /// <summary>固定幅より広いサブステップを使ったか。</summary>
        public bool AdaptiveStep;
        /// <summary>残り時間に非有限値や負値があり、安全な値へ置き換えたか。</summary>
        public bool Invalid;

        /// <summary>ユーザーによる一時停止中か。</summary>
        public bool UserPaused => Mode == SkirtStepMode.UserPaused;
        /// <summary>物理の時計だけが止まっているか。</summary>
        public bool ClockStopped => Mode == SkirtStepMode.ClockStopped;
        /// <summary>時間を積分するか。</summary>
        public bool HasIntegration => ProcTime > 0f;
        /// <summary>時計は進んでいるが、累積がサブステップ 1 回分に満たないか。厳密ステップでは false。</summary>
        public bool IsZeroStep => Mode == SkirtStepMode.Fixed && ProcTime <= 0f;
        /// <summary>厳密ステップで、経過時間が微小なため積分を省いたか。</summary>
        public bool IsExactTinySkip => Mode == SkirtStepMode.ExactCapture && ProcTime <= 0f;
        /// <summary>Job へ渡すサブステップ数。積分しない場合も、根元の追従用に仮の 1 回とする。</summary>
        public int ScheduledSteps => Steps > 0 ? Steps : 1;
    }

    /// <summary>
    /// L1 の経過時間をサブステップへ分割する純ロジック。Unity に依存せず、メモリも確保しない。
    /// 通常のフレームでは「前回の残り + 受理時間 = 積分時間 + 次回の残り + 失われた時間」が丸め誤差の範囲で成り立つ。
    /// </summary>
    internal static class SkirtStepClock
    {
        /// <summary>適応サブステップ幅の絶対上限（秒）。ソルバーの速度換算が飽和する幅に合わせる。</summary>
        public const float MaxAdaptiveStep = 0.025f;
        /// <summary>固定幅に対する、適応サブステップ幅の最大倍率。</summary>
        public const float MaxAdaptiveRatio = 1.5f;
        /// <summary>厳密ステップで積分を省く経過時間のしきい値（秒）。</summary>
        public const float ExactTinySeconds = 1e-6f;
        private const float MinInputCap = 0.01f;
        private const float DefaultInputCap = 0.05f;
        private const int MinExactSteps = 8;

        /// <summary>有限値か。</summary>
        public static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        /// <summary>有限かつ 0 以上か。</summary>
        public static bool IsValidSeconds(float value)
        {
            return IsFinite(value) && value >= 0f;
        }

        /// <summary>経過時間を検査・換算し、このフレームで受理する時間を決める。</summary>
        /// <param name="deltaTime">フレームの経過時間（秒）。</param>
        /// <param name="timeScale">物理に掛ける時間倍率。</param>
        /// <param name="maxDeltaTime">通常時の入力上限（秒）。0.01 秒未満にはならない。</param>
        /// <param name="userPaused">ユーザーが物理を一時停止しているか。</param>
        /// <param name="useExactCaptureStep">録画時に厳密ステップを使う設定か。</param>
        /// <param name="captureFramerate">録画の固定フレームレート。0 以下は録画なし。</param>
        public static SkirtClockInput Accept(float deltaTime, float timeScale, float maxDeltaTime,
            bool userPaused, bool useExactCaptureStep, int captureFramerate)
        {
            var input = new SkirtClockInput
            {
                UserPaused = userPaused,
                ExactCapture = useExactCaptureStep && captureFramerate > 0
            };
            float scaled = 0f;
            if (IsValidSeconds(deltaTime) && IsValidSeconds(timeScale)) scaled = (float)(deltaTime * timeScale);
            else input.Invalid = true;
            if (!IsFinite(scaled))
            {
                scaled = 0f;
                input.Invalid = true;
            }
            input.Scaled = scaled;
            input.ClockStopped = !userPaused && scaled <= 0f;
            if (userPaused || input.ClockStopped) return input;

            input.Accepted = scaled;
            if (input.ExactCapture) return input;
            float cap = maxDeltaTime;
            if (!IsFinite(cap))
            {
                cap = DefaultInputCap;
                input.Invalid = true;
            }
            input.Accepted = Math.Min(scaled, Math.Max(MinInputCap, cap));
            input.InputLoss = Math.Max(0f, (float)(scaled - input.Accepted));
            return input;
        }

        /// <summary>受理した時間と前回の残りから、サブステップの実行計画を作る。</summary>
        /// <param name="input"><see cref="Accept"/> が返した入力。</param>
        /// <param name="previousRest">前回の残り時間（秒）。</param>
        /// <param name="stabilizationFrameRate">固定サブステップの基準フレームレート。15 未満は 15 とする。</param>
        /// <param name="subSteps">1 基準フレームあたりのサブステップ数。1 未満は 1 とする。</param>
        /// <param name="maxLoopCount">サブステップ数の上限倍率。1 未満は 1 とする。</param>
        public static SkirtStepPlan Plan(SkirtClockInput input, float previousRest,
            int stabilizationFrameRate, int subSteps, int maxLoopCount)
        {
            var plan = new SkirtStepPlan();
            if (!IsValidSeconds(previousRest))
            {
                previousRest = 0f;
                plan.Invalid = true;
            }
            int baseSteps = Math.Max(1, subSteps);
            // 積は 64 ビットで求め、極端な設定でも桁あふれさせない。
            float h = 1.0f / (float)((long)Math.Max(15, stabilizationFrameRate) * baseSteps);
            int maxSteps = (int)Math.Min(int.MaxValue, (long)baseSteps * Math.Max(1, maxLoopCount));
            plan.FixedStep = h;

            if (input.UserPaused || input.ClockStopped)
            {
                plan.Mode = input.UserPaused ? SkirtStepMode.UserPaused : SkirtStepMode.ClockStopped;
                plan.NextRest = previousRest;
                return plan;
            }
            if (input.ExactCapture)
            {
                plan.Mode = SkirtStepMode.ExactCapture;
                plan.ModeSwitchLoss = previousRest;
                if (input.Accepted <= ExactTinySeconds) return plan;
                plan.Requested = ToInt(Math.Round((double)(float)(input.Accepted / h)));
                plan.Steps = Math.Min(Math.Max(plan.Requested, 1), Math.Max(MinExactSteps, maxSteps));
                plan.ProcTime = input.Accepted;
                return plan;
            }

            float available = Math.Min(float.MaxValue, (float)(previousRest + input.Accepted));
            float fixedCapacity = (float)(maxSteps * h);
            plan.Requested = ToInt(Math.Floor((double)(float)(available / h)));
            if (available <= fixedCapacity)
            {
                plan.Mode = SkirtStepMode.Fixed;
                plan.Steps = Math.Min(plan.Requested, maxSteps);
                plan.ProcTime = (float)(plan.Steps * h);
                plan.NextRest = Math.Max(0f, (float)(available - plan.ProcTime));
                return plan;
            }

            plan.Mode = SkirtStepMode.Adaptive;
            float widest = Math.Max(h, Math.Min((float)(MaxAdaptiveRatio * h), MaxAdaptiveStep));
            plan.Steps = maxSteps;
            plan.ProcTime = Math.Min(available, (float)(maxSteps * widest));
            plan.AdaptiveStep = plan.ProcTime > fixedCapacity;
            // 超過分は固定幅の整数倍だけを失い、1 回分に満たない端数は次回へ残す。
            double excess = Math.Max(0.0, (double)available - plan.ProcTime);
            double lost = Math.Floor(excess / h) * h;
            plan.StepLoss = (float)lost;
            plan.NextRest = (float)Math.Max(0.0, excess - lost);
            return plan;
        }

        /// <summary>0 以上の値を、桁あふれさせずに整数へ変換する。</summary>
        private static int ToInt(double value)
        {
            return value >= int.MaxValue ? int.MaxValue : (int)value;
        }
    }
}
