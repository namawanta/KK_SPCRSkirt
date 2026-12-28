using System;
using SPCRSkirt.Deform;

namespace SPCRSkirt.Core
{
    /// <summary>L1 呼び出しの種別。<c>Normal</c> = 通常のフレーム更新、<c>Settle</c> = 整定処理。</summary>
    internal enum L1Kind { Normal, Settle }

    /// <summary>
    /// L1 呼び出しの時間処理や整定に影響した要因（複数同時に成立する）。
    /// <c>Recording</c> = 固定フレームレート録画中、<c>ExactCapture</c> = 録画時の厳密ステップ使用、<c>Paused</c> = 一時停止中、
    /// <c>Early</c> = 先行 Update 待ちでスキップ、<c>Delay</c> = リセット遅延中でスキップ、<c>Seek</c> = Timeline の操作を処理、
    /// <c>Warp</c> = ワープ要求、<c>Cooldown</c> = 直前の整定から間がなく姿勢急変の検出を見送り、
    /// <c>RootMove</c> / <c>RootRotation</c> = ルートの移動・回転の急変、<c>ColliderRotation</c> / <c>ColliderMove</c> = 監視カプセルの軸・中心の急変、
    /// <c>Initial</c> = 初期整定、<c>Explicit</c> = 明示的な整定要求、<c>InputCap</c> = 入力時間の上限で切り捨て、
    /// <c>StepCap</c> = サブステップ数の上限を超え、実際に時間を失った、<c>StoppedClock</c> = スケール後の経過時間が 0 以下、
    /// <c>AdaptiveStep</c> = 固定幅より広いサブステップを使用、<c>ModeSwitchDiscard</c> = 厳密ステップへの切替で残り時間を破棄、
    /// <c>ResetDiscard</c> = リセットの完了や Timeline 操作の開始に伴い、残り時間を破棄、<c>PostActionRecheck</c> = Timeline 操作の直後に遅れて届いた姿勢を補正、
    /// <c>InvalidClock</c> = 非有限値や負値の時間を安全な値へ置換。
    /// </summary>
    [Flags]
    internal enum L1Reason
    {
        None = 0, Recording = 1, ExactCapture = 2, Paused = 4, Early = 8, Delay = 16,
        Seek = 32, Warp = 64, Cooldown = 128, RootMove = 256, RootRotation = 512,
        ColliderRotation = 1024, Initial = 2048, Explicit = 4096, InputCap = 8192, StepCap = 16384,
        StoppedClock = 32768, AdaptiveStep = 65536, ModeSwitchDiscard = 131072, ResetDiscard = 262144,
        InvalidClock = 524288, ColliderMove = 1048576, PostActionRecheck = 2097152
    }

    /// <summary>
    /// Timeline 操作による整定の直後に、もう一度行った整定の分類。
    /// <c>PostActionRecheck</c> = 遅れて届いた姿勢変化への正当な補正、<c>Duplicate</c> = 姿勢変化も新しい操作もない繰り返し。
    /// </summary>
    internal enum L1SettleFollowUp { None, PostActionRecheck, Duplicate }

    /// <summary>
    /// 通常実行で積分サブステップが 0 回だった理由（排他）。
    /// <c>Paused</c> = 明示的な一時停止、またはスケール後の経過時間が 0 以下（停止時計）、
    /// <c>ZeroStep</c> = 通常モードで正の入力があるが、累積がサブステップ 1 回分に満たない、
    /// <c>Other</c> = 厳密ステップ録画での微小な経過時間など、上記以外。
    /// </summary>
    internal enum L1ZeroIntegration { None, Paused, ZeroStep, Other }

    /// <summary>L1 呼び出し 1 回分の時間収支。</summary>
    internal struct L1Time
    {
        /// <summary>この呼び出しに影響した要因。</summary>
        public L1Reason Reasons;
        /// <summary>
        /// 時間量（秒）。
        /// <c>Input</c> = 入力フレーム時間、<c>Scaled</c> = 時間倍率適用後、<c>Accepted</c> = 上限適用後、<c>Initial</c> = 起動時の加算分、
        /// <c>Before</c> / <c>After</c> = 処理前後の残り時間、<c>InputLoss</c> / <c>StepLoss</c> = 入力上限・ステップ上限で失われた時間、
        /// <c>ModeSwitchLoss</c> / <c>ResetLoss</c> = 厳密ステップへの切替・リセットの完了や Timeline 操作の開始で破棄した時間。
        /// </summary>
        public float Input, Scaled, Accepted, Initial, Before, After, InputLoss, StepLoss, ModeSwitchLoss, ResetLoss;
        /// <summary>要求されたサブステップ数と、実際に積分したサブステップ数。</summary>
        public int Requested, Steps;
        /// <summary>実際に積分した時間（秒）。</summary>
        public float Seconds;

        /// <summary>入口で受理した時間を記録する。上限で切り捨てた時間があれば計上し、停止による 0 秒とは区別する。</summary>
        public void Accept(SkirtClockInput input)
        {
            Scaled = input.Scaled;
            Accepted = input.Accepted;
            InputLoss = input.InputLoss;
            if (InputLoss > 0) Reasons |= L1Reason.InputCap;
            if (input.ClockStopped) Reasons |= L1Reason.StoppedClock;
            if (input.Invalid) Reasons |= L1Reason.InvalidClock;
        }

        /// <summary>
        /// 確定したサブステップの実行計画を記録する。
        /// Settle やリセットに置き換わったフレームへ仮の計画を残さないよう、通常のシミュレーションを行うと決まった後にだけ呼ぶこと。
        /// </summary>
        public void Process(SkirtStepPlan plan)
        {
            Requested = plan.Requested;
            After = plan.NextRest;
            StepLoss = plan.StepLoss;
            ModeSwitchLoss = plan.ModeSwitchLoss;
            if (StepLoss > 0) Reasons |= L1Reason.StepCap;
            if (ModeSwitchLoss > 0) Reasons |= L1Reason.ModeSwitchDiscard;
            if (plan.AdaptiveStep) Reasons |= L1Reason.AdaptiveStep;
            if (plan.Invalid) Reasons |= L1Reason.InvalidClock;
            if (plan.HasIntegration)
            {
                Steps = plan.Steps;
                Seconds = plan.ProcTime;
            }
        }

        /// <summary>リセットの完了に伴い破棄した時間を記録する。</summary>
        /// <param name="discarded">前回の残りと、このフレームで受理した時間の合計（秒）。</param>
        public void DiscardForReset(float discarded)
        {
            ResetLoss = discarded;
            After = 0f;
            Reasons |= L1Reason.ResetDiscard;
        }

        /// <summary>Timeline 操作の開始に伴い破棄した、前回の残り時間を記録する。</summary>
        /// <param name="discarded">破棄した時間（秒）。</param>
        public void DiscardRest(float discarded)
        {
            if (!(discarded > 0f)) return;
            ResetLoss += discarded;
            Reasons |= L1Reason.ResetDiscard;
        }

        /// <summary>この時間収支で積分が行われない理由を分類する。積分する場合は <c>None</c>。</summary>
        public L1ZeroIntegration ClassifyZeroIntegration()
        {
            if (Steps > 0) return L1ZeroIntegration.None;
            if ((Reasons & (L1Reason.Paused | L1Reason.StoppedClock)) != 0) return L1ZeroIntegration.Paused;
            return (Reasons & L1Reason.ExactCapture) == 0 && Accepted > 0
                ? L1ZeroIntegration.ZeroStep
                : L1ZeroIntegration.Other;
        }
    }

    /// <summary>L1 呼び出しを一意に識別するキー。</summary>
    internal struct L1Key
    {
        /// <summary>フレーム番号・Controller の instance ID・ジョブの初期化世代・通し番号（0 は未発行）・実行順設定。</summary>
        public int Frame, Instance, Generation, Sequence, Order;
        /// <summary>呼び出し種別。</summary>
        public L1Kind Kind;

        /// <summary>発行済みのキーで、全項目が一致するか。</summary>
        public bool Matches(L1Key other)
        {
            return Sequence != 0 && Sequence == other.Sequence && Generation == other.Generation &&
                Frame == other.Frame && Instance == other.Instance && Kind == other.Kind && Order == other.Order;
        }
    }

    /// <summary>
    /// ピンの最終位置が入力目標からずれる要因（複数同時に成立する）。
    /// <c>Interpolation</c> = サブステップ補間、<c>Reach</c> = 到達範囲による制限、<c>Contact</c> = コライダー接触、
    /// <c>Incompatible</c> = 接触や他のピンと両立しない、<c>FinalShift</c> = 接触解決後の移動、<c>Blend</c> = アニメーションとのブレンド、
    /// <c>Wave</c> = 疑似的な揺れ、<c>Singular</c> = 親スケールの特異性、<c>BoneShift</c> = 最終目標とボーン反映後の差、<c>Partial</c> = 重み 1 未満の部分固定。
    /// </summary>
    [Flags]
    internal enum PinCause
    {
        None = 0, Interpolation = 1, Reach = 2, Contact = 4, Incompatible = 8,
        FinalShift = 16, Blend = 32, Wave = 64, Singular = 128, BoneShift = 256, Partial = 512
    }

    /// <summary>
    /// ピン 1 本分の測定値。
    /// 数値だけを保持し、独立した 4 スロットとして扱う。Job バッファ内に参照型は置かない。
    /// </summary>
    internal struct L1Pin
    {
        /// <summary>ポイント番号・ターゲット ID・表示位置を測定済みか（0 / 1）・ソルバーで解決済みか（0 / 1）。</summary>
        public int Point, TargetId, Displayed, Resolved;
        /// <summary>観測されたずれの要因。</summary>
        public PinCause Causes;
        /// <summary>
        /// 各段階のワールド座標。
        /// <c>Input</c> = 入力目標、<c>Interpolated</c> = 補間後、<c>Reach</c> = 到達制限後、<c>Contact</c> = 接触解決後、<c>Final</c> = 最終目標、<c>Bone</c> = 反映後のボーン位置。
        /// </summary>
        public Vec3f Input, Interpolated, Reach, Contact, Final, Bone;
        /// <summary>各段階で生じたずれの最大値（<c>PeakInterpolation</c> / <c>PeakReach</c> / <c>PeakContact</c> / <c>PeakFinal</c>）。</summary>
        public float PeakInterpolation, PeakReach, PeakContact, PeakFinal;
        /// <summary>表示されたボーン位置と入力目標の距離。</summary>
        public float DisplayError => (Bone - Input).Magnitude;
        /// <summary>表示されたボーン位置とソルバーの最終目標の距離。</summary>
        public float Error => (Bone - Final).Magnitude;

        /// <summary>1 サブステップ分の解決結果を記録し、段階ごとのずれと要因を更新する。</summary>
        public void Solve(Vec3f interpolated, Vec3f reach, Vec3f contact, Vec3f final, PinCause causes)
        {
            Interpolated = interpolated;
            Reach = reach;
            Contact = contact;
            Final = final;
            Resolved = 1;
            Causes |= causes;
            Observe((Input - interpolated).Magnitude, ref PeakInterpolation, PinCause.Interpolation);
            Observe((interpolated - reach).Magnitude, ref PeakReach, PinCause.Reach);
            Observe((reach - contact).Magnitude, ref PeakContact, PinCause.Contact);
            Observe((contact - final).Magnitude, ref PeakFinal, PinCause.FinalShift);
        }

        /// <summary>段階間のずれが閾値を超えた場合に要因を追加し、最大値を更新する。</summary>
        private void Observe(float difference, ref float peak, PinCause cause)
        {
            if (difference > 1e-6f) Causes |= cause;
            peak = Math.Max(peak, difference);
        }
    }

    /// <summary>縦辺・横辺の伸びの最大値。</summary>
    internal struct L1Stretch
    {
        /// <summary>縦辺の許容長に対する超過距離・横辺の自然長に対する倍率・横辺のたるみ込みの超過距離（いずれも最大値）。</summary>
        public float Vertical, Ratio, Excess;
        /// <summary>自然長が 0 以下の横辺を測定した回数。</summary>
        public int ZeroLength;

        /// <summary>縦辺を 1 本測定する。自然長と割当長の大きい方を許容長とする。</summary>
        public void AddVertical(float distance, float length, float allocation)
        {
            Vertical = Math.Max(Vertical, distance - Math.Max(length, allocation));
        }

        /// <summary>横辺を 1 本測定する。自然長が 0 以下の辺は倍率の計算から除く。</summary>
        public void AddHorizontal(float distance, float length, float slack)
        {
            if (length > 0f) Ratio = Math.Max(Ratio, distance / length);
            else ++ZeroLength;
            Excess = Math.Max(Excess, distance - length - slack);
        }

        /// <summary>他の測定結果と統合する（最大値は大きい方、回数は合計）。</summary>
        public void Merge(L1Stretch other)
        {
            Vertical = Math.Max(Vertical, other.Vertical);
            Ratio = Math.Max(Ratio, other.Ratio);
            Excess = Math.Max(Excess, other.Excess);
            ZeroLength += other.ZeroLength;
        }
    }

    /// <summary>
    /// NaN リセット回数を、バッファの再確保をまたいで累計する。
    /// ネイティブ側のカウンタは 1 つの Owned 確保内での累積値であり、フレームごとの差分ではない。
    /// </summary>
    internal struct L1NanResets
    {
        private long _retired;
        /// <summary>破棄済みバッファの分を含む累計回数。</summary>
        public long Total { get; private set; }

        /// <summary>現在のバッファのカウンタ値から累計を更新して返す。</summary>
        public long Observe(int current)
        {
            return Total = _retired + current;
        }

        /// <summary>破棄するバッファの最終カウンタ値を累計へ確定する。</summary>
        public void Retire(int final)
        {
            _retired = Observe(final);
        }
    }

    /// <summary>1 回の L1 呼び出しでジョブ側が記録した実行結果。整定では複数回の反復を合算する。</summary>
    internal struct L1Execution
    {
        /// <summary>対応する呼び出しのキー。</summary>
        public L1Key Key;
        /// <summary>実行時間の合計と、1 反復あたりの最大値（<c>Stopwatch</c> の tick）。</summary>
        public long Ticks, PeakTicks;
        /// <summary>ジョブの反復回数・積分したサブステップ数・ピンを解決した延べ回数。</summary>
        public int Executions, Steps, Resolutions;
        /// <summary>積分した時間（秒）。</summary>
        public float Seconds;
        /// <summary>接触処理後と移動範囲制限後に測定した伸び。</summary>
        public L1Stretch Contact, Limit;

        // P2-10: 有効コライダー数・広域通過数・実接触数（点 / 辺 / 面）。実行内の累積。
        /// <summary>有効コライダー数と広域判定の通過数。</summary>
        public int ActiveColliders, BroadphasePassed;
        /// <summary>点・辺・面の実接触数。</summary>
        public int PointContacts, EdgeContacts, FaceContacts;

        /// <summary>1 反復分の実行時間・サブステップ数・積分時間を加算する。</summary>
        public void FinishIteration(long ticks, int steps, float seconds)
        {
            ++Executions;
            Ticks += ticks;
            PeakTicks = Math.Max(PeakTicks, ticks);
            Steps += steps;
            Seconds += seconds;
        }

        /// <summary>1 反復分のコライダー統計を加算する。</summary>
        public void AddColliderStats(int active, int broadphasePassed, int pointContacts, int edgeContacts, int faceContacts)
        {
            ActiveColliders += active;
            BroadphasePassed += broadphasePassed;
            PointContacts += pointContacts;
            EdgeContacts += edgeContacts;
            FaceContacts += faceContacts;
        }
    }

    /// <summary>L1 呼び出し 1 回分の診断記録。</summary>
    internal struct L1Record
    {
        /// <summary>呼び出しのキー。</summary>
        public L1Key Key;
        /// <summary>時間収支。</summary>
        public L1Time Time;
        /// <summary>ジョブ側の実行結果。</summary>
        public L1Execution Job;
        /// <summary>ジョブ待機・ボーン反映・整定全体の所要時間（<c>Stopwatch</c> の tick）と、NaN リセットの累計回数。</summary>
        public long WaitTicks, BoneTicks, SettleTicks, NanResets;
        /// <summary>結果をボーンへ反映した回数。</summary>
        public int Applications;
        /// <summary>ボーン反映後に測定した伸び。</summary>
        public L1Stretch Bone;
        private L1Pin _a, _b, _c, _d;

        /// <summary>指定スロット（0..3）のピン測定値を返す。範囲外は最後のスロットとして扱う。</summary>
        public L1Pin Pin(int slot) => slot == 0 ? _a : slot == 1 ? _b : slot == 2 ? _c : _d;

        /// <summary>指定スロット（0..3）へピン測定値を格納する。範囲外は無視する。</summary>
        public void SetPin(int slot, L1Pin pin)
        {
            switch (slot)
            {
                case 0: _a = pin; break;
                case 1: _b = pin; break;
                case 2: _c = pin; break;
                case 3: _d = pin; break;
            }
        }

        /// <summary>
        /// ピン誤差を評価できる有効なサンプルか。
        /// 通常更新で 1 回だけ実行・反映され、実際に積分し、スキップ・一時停止・シーク・ワープの影響を受けていないものに限る。
        /// </summary>
        public bool Valid(L1Pin pin)
        {
            return Key.Kind == L1Kind.Normal && Applications == 1 && Job.Key.Matches(Key) &&
                Job.Executions == 1 && Job.Steps > 0 && Time.Steps > 0 && pin.Resolved != 0 && pin.Displayed != 0 &&
                (Time.Reasons & (L1Reason.Early | L1Reason.Delay | L1Reason.Paused | L1Reason.Seek | L1Reason.Warp)) == 0;
        }

        // P1-05: 1 mm 品質判定の対象条件（非接触・到達可能・完全固定・制限やブレンド等なし）。
        // 実行上の有効性（Valid）とは別軸で、測定量も |Bone - Input| を使う。
        private const PinCause QualityExcludedCauses =
            PinCause.Contact | PinCause.Reach | PinCause.Incompatible | PinCause.Partial |
            PinCause.Blend | PinCause.Wave | PinCause.Singular | PinCause.FinalShift;

        /// <summary>1 mm 品質判定の対象となるサンプルか（有効かつ除外要因なし）。</summary>
        public bool QualityEligible(L1Pin pin)
        {
            return Valid(pin) && (pin.Causes & QualityExcludedCauses) == 0;
        }
    }

    /// <summary>
    /// Settle の発火理由別の回数（排他）。履歴リングの一周に影響されないセッション通算値。
    /// 呼び出しに渡された実際の理由だけで数え、同時に立っている要因フラグ（ワープ要求など）は参照しない。
    /// </summary>
    internal struct L1SettleCounts
    {
        /// <summary>理由別の回数。<c>Other</c> は、単独の発火理由として定義されていない値を受け取った回数。</summary>
        public long Initial, RootMove, RootRotation, ColliderRotation, ColliderMove, Warp, Seek, Explicit, Other;
        /// <summary>理由別の回数とは別に数える、Timeline 整定の直後に行った整定の内訳。<c>Duplicates</c> は正常なら 0。</summary>
        public long PostActionRechecks, Duplicates;

        /// <summary>全理由の合計回数。</summary>
        public long Total => Initial + RootMove + RootRotation + ColliderRotation + ColliderMove + Warp + Seek + Explicit + Other;

        /// <summary>1 回の Settle を、その発火理由で数える。</summary>
        /// <param name="reason">発火理由。</param>
        /// <param name="followUp">直前の Timeline 整定に対する分類。</param>
        public void Add(L1Reason reason, L1SettleFollowUp followUp = L1SettleFollowUp.None)
        {
            if (followUp == L1SettleFollowUp.PostActionRecheck) ++PostActionRechecks;
            else if (followUp == L1SettleFollowUp.Duplicate) ++Duplicates;
            switch (reason)
            {
                case L1Reason.Initial: ++Initial; break;
                case L1Reason.RootMove: ++RootMove; break;
                case L1Reason.RootRotation: ++RootRotation; break;
                case L1Reason.ColliderRotation: ++ColliderRotation; break;
                case L1Reason.ColliderMove: ++ColliderMove; break;
                case L1Reason.Warp: ++Warp; break;
                case L1Reason.Seek: ++Seek; break;
                case L1Reason.Explicit: ++Explicit; break;
                default: ++Other; break;
            }
        }
    }

    /// <summary>
    /// 通常実行で積分が 0 回だった呼び出しの、理由別のセッション通算値。
    /// </summary>
    internal struct L1ZeroIntegrationCounts
    {
        /// <summary>理由別のフレーム数。一時停止・停止時計、通常モードの積算不足、その他。</summary>
        public long PausedFrames, ZeroStepFrames, OtherFrames;
        /// <summary>自動 Settle が有効なまま、積分も剛体追従もせずにワープ要求が失われた回数（一時停止 / 積算不足 / その他）。正常なら 0。</summary>
        public long PausedWarpAuto, ZeroStepWarpAuto, OtherWarpAuto;
        /// <summary>自動 Settle が無効で、積分も剛体追従もせずにワープ要求が失われた回数（一時停止 / 積算不足 / その他）。正常なら 0。</summary>
        public long PausedWarpManual, ZeroStepWarpManual, OtherWarpManual;
        /// <summary>積分なしの剛体追従が完了したため、ワープ要求を正規に消費した回数（一時停止 / 積算不足 / その他）。</summary>
        public long PausedWarpFollowed, ZeroStepWarpFollowed, OtherWarpFollowed;

        /// <summary>積分 0 回が確定した通常実行を 1 件加える。</summary>
        /// <param name="kind">積分しなかった理由。</param>
        /// <param name="warpConsumed">この呼び出しでワープ要求が消費されたか。</param>
        /// <param name="autoSettle">自動 Settle が有効だったか。</param>
        /// <param name="rigidFollowed">剛体追従の完了に伴う消費か。false なら、処理されずに失われたものとして数える。</param>
        public void Add(L1ZeroIntegration kind, bool warpConsumed, bool autoSettle, bool rigidFollowed)
        {
            bool dropped = warpConsumed && !rigidFollowed, followed = warpConsumed && rigidFollowed;
            switch (kind)
            {
                case L1ZeroIntegration.Paused:
                    ++PausedFrames;
                    if (dropped) { if (autoSettle) ++PausedWarpAuto; else ++PausedWarpManual; }
                    if (followed) ++PausedWarpFollowed;
                    break;
                case L1ZeroIntegration.ZeroStep:
                    ++ZeroStepFrames;
                    if (dropped) { if (autoSettle) ++ZeroStepWarpAuto; else ++ZeroStepWarpManual; }
                    if (followed) ++ZeroStepWarpFollowed;
                    break;
                default:
                    ++OtherFrames;
                    if (dropped) { if (autoSettle) ++OtherWarpAuto; else ++OtherWarpManual; }
                    if (followed) ++OtherWarpFollowed;
                    break;
            }
        }
    }

    /// <summary>L1 診断の記録状態とセッション番号。</summary>
    internal struct L1Capture
    {
        /// <summary>記録が有効か。</summary>
        public bool Enabled { get; private set; }
        /// <summary>現在のセッション番号。有効化のたびに 1 増える。</summary>
        public int Session { get; private set; }

        /// <summary>記録の有効状態を切り替える。状態が変わった場合は true。</summary>
        public bool Configure(bool enabled)
        {
            if (Enabled == enabled) return false;
            Enabled = enabled;
            if (enabled) ++Session;
            return true;
        }

        /// <summary>
        /// 記録が有効で、履歴が未作成または別セッションのものなら新しく確保する。
        /// 確保は有効化時または設定変更時だけに限る。同じセッション内の再初期化では、通し番号・履歴・終了済み世代を維持する。
        /// </summary>
        public void Attach(ref L1History history)
        {
            if (Enabled && (history == null || history.Session != Session))
                history = new L1History(L1History.Capacity, Session);
        }
    }

    /// <summary>
    /// 1 つの Controller に属する固定長の履歴リングバッファ。
    /// 呼び出しの開始と確定はメインスレッドだけが行う。
    /// </summary>
    internal sealed class L1History
    {
        /// <summary>既定の保持件数。</summary>
        public const int Capacity = 9216;
        private readonly L1Record[] _records;
        private int _next, _sequence, _last;
        private L1Key _pending;
        private bool _warpConsumed, _warpAutoSettle, _warpRigidFollowed;
        private L1SettleCounts _settles;
        private L1ZeroIntegrationCounts _zeroIntegration;
        /// <summary>現在の保持件数。</summary>
        public int Count { get; private set; }
        /// <summary>書き込み位置が先頭へ戻った回数。</summary>
        public long Wraps { get; private set; }
        /// <summary>上書きされた記録の数。</summary>
        public long Overwritten { get; private set; }
        /// <summary>確定されずに失われた呼び出しの数。</summary>
        public long Missing { get; private set; }
        /// <summary>整合性検査で拒否した記録の数。</summary>
        public long Rejected { get; private set; }

        /// <summary>この履歴が属するセッション番号。</summary>
        public readonly int Session;
        /// <summary>同じ Controller の L2 と経過時間を突き合わせる領域。履歴と同じセッションに属する。</summary>
        public readonly SkirtLayerClock Clock;
        /// <summary>Settle の発火理由別の回数（セッション通算）。</summary>
        public L1SettleCounts Settles => _settles;
        /// <summary>積分 0 回だった通常実行の内訳（セッション通算）。</summary>
        public L1ZeroIntegrationCounts ZeroIntegration => _zeroIntegration;
        /// <summary>保持件数とセッション番号を指定してバッファを確保する。</summary>
        public L1History(int capacity = Capacity, int session = 0)
        {
            Session = session;
            Clock = new SkirtLayerClock(session);
            _records = new L1Record[capacity];
        }

        /// <summary>新しい呼び出しを開始してキーを発行する。未確定の呼び出しが残っていれば欠落として数える。</summary>
        public L1Key Begin(int frame, int instance, int generation, int order, L1Kind kind)
        {
            if (_pending.Sequence != 0) ++Missing;
            ClearNotes();
            _pending = new L1Key { Frame = frame, Instance = instance, Generation = generation,
                Sequence = ++_sequence, Order = order, Kind = kind };
            return _pending;
        }

        /// <summary>未確定の呼び出しを欠落として数え、取り消す。</summary>
        public void Cancel()
        {
            if (_pending.Sequence != 0) ++Missing;
            ClearNotes();
            _pending = default;
        }

        /// <summary>Settle の発火を、その理由で数える。</summary>
        /// <param name="reason">発火理由。</param>
        /// <param name="followUp">直前の Timeline 整定に対する分類。</param>
        public void CountSettle(L1Reason reason, L1SettleFollowUp followUp = L1SettleFollowUp.None)
        {
            _settles.Add(reason, followUp);
        }

        /// <summary>未確定の呼び出しに、ワープ要求の消費を仮記録する。通常実行で積分 0 回と確定した場合だけ数える。</summary>
        /// <param name="autoSettle">自動 Settle が有効だったか。</param>
        /// <param name="rigidFollowed">剛体追従の完了に伴う正規の消費か。</param>
        public void NoteWarpConsumed(bool autoSettle, bool rigidFollowed)
        {
            _warpConsumed = true;
            _warpAutoSettle = autoSettle;
            _warpRigidFollowed = rigidFollowed;
        }

        /// <summary>未確定の呼び出しに付いた仮記録を破棄する。</summary>
        private void ClearNotes()
        {
            _warpConsumed = _warpAutoSettle = _warpRigidFollowed = false;
        }

        /// <summary>受理した記録を、リングに依存しないセッション通算値と L1 / L2 の突き合わせ領域へ反映する。</summary>
        private void Accumulate(ref L1Record record, bool skipped)
        {
            int frame = record.Key.Frame, generation = record.Key.Generation;
            if (skipped) Clock.NoteL1Skipped(frame, generation);
            else if (record.Key.Kind == L1Kind.Settle) Clock.NoteL1Settle(frame, generation);
            else
            {
                Clock.NoteL1Normal(frame, generation, record.Job.Seconds);
                if (record.Job.Steps == 0)
                    _zeroIntegration.Add(record.Time.ClassifyZeroIntegration(), _warpConsumed, _warpAutoSettle, _warpRigidFollowed);
            }
            ClearNotes();
        }

        /// <summary>
        /// 記録を検査して履歴へ追加する。
        /// キーが未確定の呼び出しと一致し、実行回数・反映回数が種別と矛盾しない場合だけ受理する。
        /// </summary>
        /// <returns>受理した場合は true。</returns>
        public bool Commit(ref L1Record record)
        {
            bool skipped = (record.Time.Reasons & (L1Reason.Early | L1Reason.Delay | L1Reason.ResetDiscard)) != 0;
            if (!_pending.Matches(record.Key) || record.Key.Sequence == _last ||
                (skipped ? record.Applications != 0 || record.Job.Executions != 0 :
                    record.Applications != 1 || !record.Job.Key.Matches(record.Key) || record.Job.Executions < 1 ||
                    (record.Key.Kind == L1Kind.Normal && record.Job.Executions != 1)))
            {
                ++Rejected;
                return false;
            }
            _last = _pending.Sequence;
            _pending = default;
            Accumulate(ref record, skipped);
            _records[_next++] = record;
            if (Count < _records.Length) ++Count;
            else ++Overwritten;
            if (_next == _records.Length) { _next = 0; ++Wraps; }
            return true;
        }

        /// <summary>古い順のインデックスで記録を返す（0 が最古）。</summary>
        public L1Record At(int index) => _records[(_next + _records.Length - Count + index) % _records.Length];

        /// <summary>保持中の全記録を古い順に集計する。</summary>
        public L1Summary Summarize()
        {
            var result = new L1Summary();
            for (int i = 0; i < Count; ++i)
            {
                var record = At(i);
                bool lastInFrame = i + 1 == Count || At(i + 1).Key.Frame != record.Key.Frame;
                result.Add(ref record, lastInFrame);
            }
            return result;
        }
    }

    /// <summary>保持中の履歴を集計した結果。時間は秒または <c>Stopwatch</c> の tick、距離はワールド単位。</summary>
    internal struct L1Summary
    {
        /// <summary>
        /// 呼び出し数の内訳。
        /// <c>Normal</c> = 通常、<c>Settles</c> = 整定、<c>Executions</c> = ジョブ反復、<c>Applications</c> = ボーン反映、<c>NoIntegration</c> = 積分なし、
        /// <c>Early</c> / <c>Delay</c> / <c>Paused</c> / <c>Seek</c> / <c>Recording</c> = 各要因が成立した呼び出し。
        /// </summary>
        public int Normal, Settles, Executions, Applications, NoIntegration, Early, Delay, Paused, Seek, Recording;
        /// <summary>
        /// 表示フレーム数とピンのサンプル数。
        /// <c>Valid</c> = 有効、<c>Failed</c> = 有効だが最終目標との差が 1 mm 超、<c>Displayed</c> = 表示、<c>Recoveries</c> = 保持状態からの復帰、
        /// <c>Resolutions</c> = ピン解決の延べ回数、<c>Held</c> = 積分なしで姿勢を保持。
        /// </summary>
        public int Frames, Valid, Failed, Displayed, Recoveries, Resolutions, Held;
        // P1-05: 1 mm 品質ゲートの対象サンプルと失敗数（実行上の Valid / Failed とは別）。
        /// <summary>品質判定の対象数と、入力目標との差が 1 mm を超えた数。</summary>
        public int QualityEligible, QualityFailed;
        /// <summary>積分なしで保持中の、入力目標との差の最大値。</summary>
        public float WorstHeld;
        /// <summary>最後の記録時点での NaN リセット累計回数。</summary>
        public long NanResets;
        /// <summary>整定のみのジョブ反復数・ボーン反映数・サブステップ数。</summary>
        public int SettleExecutions, SettleApplications, SettleSteps;
        /// <summary>整定のみのジョブ実行時間とボーン反映時間（tick）。</summary>
        public long SettleExecuteTicks, SettleBoneTicks;
        /// <summary>要求サブステップ数・積分サブステップ数・入力上限の適用数・ステップ上限で時間を失った数・適応サブステップの適用数・録画時の厳密ステップ使用数。</summary>
        public int Requested, Integrated, InputCaps, StepCaps, AdaptiveSteps, ExactCapture;
        /// <summary>積分時間と起動時加算時間の合計（秒）、および段階別のピンのずれの最大値。</summary>
        public float IntegratedSeconds, Initial, PeakInterpolation, PeakReach, PeakContact, PeakFinal;
        /// <summary>最終目標との差・表示誤差・復帰時の誤差・保持時間（秒）の各最大値と、入力上限・ステップ上限で失われた時間の合計（秒）。</summary>
        public float WorstError, WorstDisplay, WorstRecovery, LongestHold, InputLoss, StepLoss;
        /// <summary>厳密ステップへの切替と、リセットの完了で破棄した時間の合計（秒）。</summary>
        public float ModeSwitchLoss, ResetLoss;
        /// <summary>品質判定対象での、入力目標との差の最大値。</summary>
        public float WorstQualityRaw;
        /// <summary>ジョブ実行・待機・ボーン反映・整定の合計時間と、1 反復の最大実行時間（tick）。</summary>
        public long ExecuteTicks, WaitTicks, BoneTicks, SettleTicks, PeakTicks;
        /// <summary>観測されたピンのずれの要因。</summary>
        public PinCause Causes;
        /// <summary>観測された呼び出しの要因。</summary>
        public L1Reason Reasons;
        /// <summary>接触処理後・移動範囲制限後・ボーン反映後の伸び。</summary>
        public L1Stretch Contact, Limit, Bone;
        // P2-10: 有効コライダー数・広域通過数・実接触数（点 / 辺 / 面）。
        /// <summary>有効コライダー数・広域判定の通過数・点 / 辺 / 面の実接触数の合計。</summary>
        public int ActiveColliders, BroadphasePassed, PointContacts, EdgeContacts, FaceContacts;
        private Hold _a, _b, _c, _d;

        /// <summary>積分なしで表示を保持している区間の追跡状態。</summary>
        private struct Hold
        {
            /// <summary>追跡中の初期化世代・ポイント番号・ターゲット ID・最後のフレーム番号。</summary>
            public int Generation, Point, Target, Frame;
            /// <summary>保持の継続時間（秒）。</summary>
            public float Duration;
            /// <summary>保持中で、復帰を待っているか。</summary>
            public bool Pending;
        }

        /// <summary>
        /// ピン 1 本分のサンプルを集計し、フレーム最後の表示姿勢に対する保持と復帰を追跡する。
        /// 世代・ポイント・ターゲットの変更、フレームの欠落、整定があれば追跡をやり直す。
        /// </summary>
        private void Observe(ref L1Record record, L1Pin pin, ref Hold hold, bool lastInFrame)
        {
            Causes |= pin.Causes;
            PeakInterpolation = Math.Max(PeakInterpolation, pin.PeakInterpolation);
            PeakReach = Math.Max(PeakReach, pin.PeakReach);
            PeakContact = Math.Max(PeakContact, pin.PeakContact);
            PeakFinal = Math.Max(PeakFinal, pin.PeakFinal);
            // 全呼び出しをソルバー統計へ含めるが、実際に表示されるのはフレーム最後の姿勢だけ。
            bool valid = record.Valid(pin);
            if (valid)
            {
                ++Valid;
                float error = pin.Error;
                if (!(error <= 0.001f)) ++Failed;
                WorstError = Math.Max(WorstError, error);
            }
            // P1-05: 品質ゲートは対象条件を満たすサンプルの生目標差（|Bone - Input|）だけで判定する。
            if (record.QualityEligible(pin))
            {
                ++QualityEligible;
                float raw = pin.DisplayError;
                if (!(raw <= 0.001f)) ++QualityFailed;
                WorstQualityRaw = Math.Max(WorstQualityRaw, raw);
            }
            if (!lastInFrame) return;
            if (pin.Displayed == 0) { hold = default; return; }
            ++Displayed;
            WorstDisplay = Math.Max(WorstDisplay, pin.DisplayError);
            if (hold.Generation != record.Key.Generation || hold.Target != pin.TargetId || hold.Point != pin.Point ||
                record.Key.Frame > hold.Frame + 1 || record.Key.Kind == L1Kind.Settle) hold = default;
            if (valid)
            {
                if (hold.Pending)
                {
                    ++Recoveries;
                    WorstRecovery = Math.Max(WorstRecovery, pin.DisplayError);
                }
                hold = default;
            }
            else if (record.Key.Kind == L1Kind.Normal && record.Job.Executions == 1 && record.Job.Steps == 0 &&
                (record.Time.Reasons & (L1Reason.Paused | L1Reason.Seek | L1Reason.Warp | L1Reason.StoppedClock)) == 0)
            {
                ++Held;
                WorstHeld = Math.Max(WorstHeld, pin.DisplayError);
                if (!hold.Pending || record.Key.Frame != hold.Frame) hold.Duration += record.Time.Input;
                hold.Pending = true;
                hold.Generation = record.Key.Generation;
                hold.Point = pin.Point;
                hold.Target = pin.TargetId;
                hold.Frame = record.Key.Frame;
                LongestHold = Math.Max(LongestHold, hold.Duration);
            }
            else hold = default;
        }

        /// <summary>1 件の記録を集計へ加える。</summary>
        /// <param name="lastInFrame">同じフレームで最後の記録か。</param>
        public void Add(ref L1Record r, bool lastInFrame)
        {
            if (lastInFrame) ++Frames;
            var flags = r.Time.Reasons;
            Reasons |= flags;
            NanResets = r.NanResets;
            if (r.Key.Kind == L1Kind.Settle)
            {
                ++Settles;
                SettleExecutions += r.Job.Executions;
                SettleApplications += r.Applications;
                SettleExecuteTicks += r.Job.Ticks;
                SettleBoneTicks += r.BoneTicks;
                SettleSteps += r.Job.Steps;
            }
            else
            {
                ++Normal;
                if (r.Job.Executions > 0 && r.Job.Steps == 0) ++NoIntegration;
            }
            if ((flags & L1Reason.Early) != 0) ++Early;
            if ((flags & L1Reason.Delay) != 0) ++Delay;
            if ((flags & L1Reason.Paused) != 0) ++Paused;
            if ((flags & L1Reason.Seek) != 0) ++Seek;
            if ((flags & L1Reason.Recording) != 0) ++Recording;
            if ((flags & L1Reason.ExactCapture) != 0) ++ExactCapture;
            if ((flags & L1Reason.InputCap) != 0) ++InputCaps;
            if ((flags & L1Reason.StepCap) != 0) ++StepCaps;
            if ((flags & L1Reason.AdaptiveStep) != 0) ++AdaptiveSteps;
            Initial += r.Time.Initial;
            Requested += r.Time.Requested;
            Integrated += r.Job.Steps;
            IntegratedSeconds += r.Job.Seconds;
            InputLoss += r.Time.InputLoss;
            StepLoss += r.Time.StepLoss;
            ModeSwitchLoss += r.Time.ModeSwitchLoss;
            ResetLoss += r.Time.ResetLoss;
            Executions += r.Job.Executions;
            Applications += r.Applications;
            Resolutions += r.Job.Resolutions;
            ExecuteTicks += r.Job.Ticks;
            PeakTicks = Math.Max(PeakTicks, r.Job.PeakTicks);
            WaitTicks += r.WaitTicks;
            BoneTicks += r.BoneTicks;
            SettleTicks += r.SettleTicks;
            Contact.Merge(r.Job.Contact);
            Limit.Merge(r.Job.Limit);
            Bone.Merge(r.Bone);
            ActiveColliders += r.Job.ActiveColliders;
            BroadphasePassed += r.Job.BroadphasePassed;
            PointContacts += r.Job.PointContacts;
            EdgeContacts += r.Job.EdgeContacts;
            FaceContacts += r.Job.FaceContacts;
            Observe(ref r, r.Pin(0), ref _a, lastInFrame);
            Observe(ref r, r.Pin(1), ref _b, lastInFrame);
            Observe(ref r, r.Pin(2), ref _c, lastInFrame);
            Observe(ref r, r.Pin(3), ref _d, lastInFrame);
        }
    }
}
