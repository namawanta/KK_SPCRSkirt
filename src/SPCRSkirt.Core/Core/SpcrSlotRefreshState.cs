namespace SPCRSkirt.Core
{
    /// <summary>UI 用スロット再スキャンの判定結果。</summary>
    public enum UiSlotRefreshDecision
    {
        /// <summary>今回は何もしない。</summary>
        Skip = 0,           // 条件未達／非表示／デバウンス中／待機間隔中
        /// <summary>アクセサリの準備完了を待つ。</summary>
        WaitForAccessories, // MoreAccessories 未準備のため待機開始・継続（SlotsDirty 維持）
        /// <summary>直ちに再スキャンする。</summary>
        RefreshNow,         // 準備完了につき即スキャン実行
        /// <summary>待機を打ち切って再スキャンする。</summary>
        RefreshTimedOut     // タイムアウト＆最小リトライ回数到達につき強制フォールバック実行
    }

    /// <summary>
    /// OFF キャラ UI のオンデマンド・スロット再スキャン状態を値型で保持する。
    /// Unity 非依存の純 C# ロジックのみ（Time.frameCount / realtimeSinceStartup は呼び出し側が実引数で渡す）。
    /// 毎フレームの LateUpdate / OnGUI で構造体コピーのみ、ヒープ確保ゼロ。
    /// </summary>
    public struct SpcrSlotRefreshState
    {
        /// <summary>タイムアウト確定までに必要な最小確認回数の既定値。</summary>
        public const int DefaultMinTimeoutRetries = 3;

        /// <summary>スロット一覧の再スキャンが必要か。</summary>
        public bool SlotsDirty;
        /// <summary>Grab 対象ボーン情報の更新が必要か。</summary>
        public bool GrabBonesDirty;
        /// <summary>Studio FK 情報の更新が必要か。</summary>
        public bool StudioFkDirty;
        /// <summary>アクセサリの準備待ち中か。</summary>
        public bool UiWaitActive;
        /// <summary>準備待ちを開始した実時間（秒）。</summary>
        public float UiWaitStartTime;
        /// <summary>待機中に次の確認を許可するフレーム番号。</summary>
        public int UiNextCheckFrame;
        /// <summary>現在の準備待ちで行った確認回数。</summary>
        public int UiRetryCount;

        /// <summary>全 dirty フラグを立て、待機状態を持たない初期状態を生成する。</summary>
        public static SpcrSlotRefreshState CreateInitial()
        {
            return new SpcrSlotRefreshState
            {
                SlotsDirty = true,
                GrabBonesDirty = true,   // P1-1: Awake() 時は objBodyBone == null のため true で開始
                StudioFkDirty = true,
                UiWaitActive = false,
                UiWaitStartTime = 0f,
                UiNextCheckFrame = 0,
                UiRetryCount = 0
            };
        }

        /// <summary>スロット一覧を要更新にし、進行中の待機状態を破棄して最初から判定し直す。</summary>
        public void MarkSlotsDirty()
        {
            SlotsDirty = true;
            UiWaitActive = false;
            UiWaitStartTime = 0f;
            UiNextCheckFrame = 0;
            UiRetryCount = 0;
        }

        /// <summary>スロット一覧を更新済みにし、待機状態を初期化する。</summary>
        public void MarkSlotsClean()
        {
            SlotsDirty = false;
            UiWaitActive = false;
            UiWaitStartTime = 0f;
            UiNextCheckFrame = 0;
            UiRetryCount = 0;
        }

        /// <summary>
        /// 再スキャン判定を行うべき状態かを返す（状態は変更しない）。
        /// 対象は OFF かつ表示中で、リビルド待ちがなく、スロットが dirty のキャラのみ。待機中は次回確認フレームまで false を返す。
        /// </summary>
        public bool ShouldCheckUiSlotRefresh(
            bool isEnabled,
            bool hasChaControl,
            bool isCharaVisible,
            bool isRebuildPending,
            int currentFrame)
        {
            if (isEnabled || !hasChaControl || !isCharaVisible || isRebuildPending || !SlotsDirty)
                return false;
            if (UiWaitActive && currentFrame < UiNextCheckFrame)
                return false;
            return true;
        }

        /// <summary>
        /// 再スキャンの可否を判定し、待機状態を更新する。
        /// アクセサリが準備済みなら即実行、未準備なら待機し、制限時間の経過と最小確認回数の両方を満たした時点で打ち切る。
        /// </summary>
        /// <param name="hasUnreadyAccessories">準備が完了していないアクセサリが残っているか。</param>
        /// <param name="realtimeNow">現在の実時間（秒）。</param>
        /// <param name="retryDelayFrames">再確認までの間隔（フレーム）。1 未満は 1 として扱う。</param>
        /// <param name="minTimeoutRetries">打ち切りに必要な最小確認回数。1 未満は 1 として扱う。</param>
        public UiSlotRefreshDecision EvaluateUiSlotRefresh(
            bool isEnabled,
            bool hasChaControl,
            bool isCharaVisible,
            bool isRebuildPending,
            bool hasUnreadyAccessories,
            int currentFrame,
            float realtimeNow,
            float timeoutSec,
            int retryDelayFrames,
            int minTimeoutRetries = DefaultMinTimeoutRetries)
        {
            if (!ShouldCheckUiSlotRefresh(isEnabled, hasChaControl, isCharaVisible, isRebuildPending, currentFrame))
                return UiSlotRefreshDecision.Skip;

            if (!hasUnreadyAccessories)
            {
                UiWaitActive = false;
                UiRetryCount = 0;
                return UiSlotRefreshDecision.RefreshNow;
            }

            int delay = retryDelayFrames > 0 ? retryDelayFrames : 1;
            int minRetries = minTimeoutRetries > 0 ? minTimeoutRetries : 1;

            if (!UiWaitActive)
            {
                UiWaitActive = true;
                UiWaitStartTime = realtimeNow;
                UiRetryCount = 1;
                UiNextCheckFrame = currentFrame + delay;
                return UiSlotRefreshDecision.WaitForAccessories;
            }

            if ((realtimeNow - UiWaitStartTime) >= timeoutSec && UiRetryCount >= minRetries)
            {
                UiWaitActive = false;
                UiRetryCount = 0;
                return UiSlotRefreshDecision.RefreshTimedOut;
            }

            UiRetryCount++;
            UiNextCheckFrame = currentFrame + delay;
            return UiSlotRefreshDecision.WaitForAccessories;
        }
    }
}
