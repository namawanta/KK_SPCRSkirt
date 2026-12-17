namespace SPCRSkirt.Core
{
    public enum UiSlotRefreshDecision
    {
        Skip = 0,           // 条件未達／非表示／デバウンス中／待機間隔中
        WaitForAccessories, // MoreAccessories 未準備のため待機開始・継続（SlotsDirty 維持）
        RefreshNow,         // 準備完了につき即スキャン実行
        RefreshTimedOut     // タイムアウト＆最小リトライ回数到達につき強制フォールバック実行
    }

    /// <summary>
    /// OFF キャラ UI のオンデマンド・スロット再スキャン状態を値型で保持する。
    /// Unity 非依存の純 C# ロジックのみ（Time.frameCount / realtimeSinceStartup は呼び出し側が実引数で渡す）。
    /// 毎フレームの LateUpdate / OnGUI で構造体コピーのみ、ヒープ確保ゼロ。
    /// </summary>
    public struct SpcrSlotRefreshState
    {
        public const int DefaultMinTimeoutRetries = 3;

        public bool SlotsDirty;
        public bool GrabBonesDirty;
        public bool StudioFkDirty;
        public bool UiWaitActive;
        public float UiWaitStartTime;
        public int UiNextCheckFrame;
        public int UiRetryCount;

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

        public void MarkSlotsDirty()
        {
            SlotsDirty = true;
            UiWaitActive = false;
            UiWaitStartTime = 0f;
            UiNextCheckFrame = 0;
            UiRetryCount = 0;
        }

        public void MarkSlotsClean()
        {
            SlotsDirty = false;
            UiWaitActive = false;
            UiWaitStartTime = 0f;
            UiNextCheckFrame = 0;
            UiRetryCount = 0;
        }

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
