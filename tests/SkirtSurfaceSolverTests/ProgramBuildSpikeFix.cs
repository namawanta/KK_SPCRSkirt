using System.Collections.Generic;
using SPCRSkirt.Config;
using SPCRSkirt.Core;

internal static partial class Program
{
    // ---------------------------------------------------------------------------------------------
    // (z) Backlog-1 build-spike fix: SpcrSlotRefreshState の純 C# 状態遷移。
    //     OFF キャラ UI 同期ガード（P1-2 非表示 / P2-2 デバウンス）、MoreAccessories 待機・スロットリング・
    //     タイムアウト最小リトライ（論点 3）、再着替えリセット、ON/null 無視、初期値（P1-1/P2-1）を検証する。
    //     Unity 依存の Controller / Plugin / Runner はオフライン対象外で、状態機械の境界だけを直接テストする。
    // ---------------------------------------------------------------------------------------------

    private static void TestBuildSpikeFix()
    {
        TestBuildSpikeFix_Case1_InitialState();
        TestBuildSpikeFix_Case2_OffReadySync();
        TestBuildSpikeFix_Case3_HiddenProtection();
        TestBuildSpikeFix_Case4_DebounceProtection();
        TestBuildSpikeFix_Case5_WaitAndThrottle();
        TestBuildSpikeFix_Case6_TimeoutMinRetries();
        TestBuildSpikeFix_Case7_ResetOnReOutfit();
        TestBuildSpikeFix_Case8_EnabledAndNoChara();
        TestBuildSpikeFix_Case9_GrabActivityDefaultAndRoundTrip();
        TestBuildSpikeFix_Case10_ExplicitNoneStaysInactive();
        TestBuildSpikeFix_Case11_EachGrabActivityTrigger();
    }

    // (z)-1: CreateInitial の確定初期値（P1-1 / P2-1）。
    private static void TestBuildSpikeFix_Case1_InitialState()
    {
        var s = SpcrSlotRefreshState.CreateInitial();

        Check("z1-initial-dirty-flags",
            s.SlotsDirty && s.GrabBonesDirty && s.StudioFkDirty,
            "Slots/GrabBones/StudioFk all dirty=true");

        Check("z1-initial-wait-reset",
            !s.UiWaitActive && s.UiRetryCount == 0 && s.UiNextCheckFrame == 0 && s.UiWaitStartTime == 0f,
            "wait inactive, retry/nextFrame/startTime reset");
    }

    // (z)-2: OFF キャラ UI 同期（準備完了）→ RefreshNow、Clean 後は再スキャンしない。
    private static void TestBuildSpikeFix_Case2_OffReadySync()
    {
        var s = SpcrSlotRefreshState.CreateInitial();

        bool should = s.ShouldCheckUiSlotRefresh(false, true, true, false, 0);
        Check("z2-off-should-check", should, "OFF/chara/visible/idle/dirty -> ShouldCheck=true");

        var d = s.EvaluateUiSlotRefresh(false, true, true, false, false, 0, 0f, 2.0f, 4);
        Check("z2-off-ready-refresh-now", d == UiSlotRefreshDecision.RefreshNow,
            "unready=false -> RefreshNow");

        // Controller 側で ApplyDetectedCatalog -> MarkSlotsClean が呼ばれた後は dirty が落ちる。
        s.MarkSlotsClean();

        bool shouldAfter = s.ShouldCheckUiSlotRefresh(false, true, true, false, 1);
        var dAfter = s.EvaluateUiSlotRefresh(false, true, true, false, false, 1, 0f, 2.0f, 4);
        Check("z2-clean-no-rescan", !shouldAfter && dAfter == UiSlotRefreshDecision.Skip,
            "after MarkSlotsClean ShouldCheck=false and Evaluate=Skip (no infinite rescan on 0-slot body)");
    }

    // (z)-3: 非表示キャラ保護（P1-2）。hidden では Skip & SlotsDirty 維持、再表示フレームで RefreshNow。
    private static void TestBuildSpikeFix_Case3_HiddenProtection()
    {
        var s = SpcrSlotRefreshState.CreateInitial();

        bool shouldHidden = s.ShouldCheckUiSlotRefresh(false, true, false, false, 0);
        var dHidden = s.EvaluateUiSlotRefresh(false, true, false, false, false, 0, 0f, 2.0f, 4);

        Check("z3-hidden-skip", !shouldHidden && dHidden == UiSlotRefreshDecision.Skip,
            "isCharaVisible=false -> ShouldCheck=false / Evaluate=Skip");
        Check("z3-hidden-keeps-dirty", s.SlotsDirty,
            "SlotsDirty stays true while hidden (no 0-slot false latch)");
        Check("z3-hidden-no-wait-started", !s.UiWaitActive && s.UiRetryCount == 0,
            "hidden Skip does not start the accessory wait state machine");

        // 目アイコン ON と同じフレーム（UpdateVisible 後の LateUpdate）で可視へ戻る。
        bool shouldShown = s.ShouldCheckUiSlotRefresh(false, true, true, false, 1);
        var dShown = s.EvaluateUiSlotRefresh(false, true, true, false, false, 1, 0.1f, 2.0f, 4);

        Check("z3-shown-refresh-now", shouldShown && dShown == UiSlotRefreshDecision.RefreshNow,
            "visible restored -> ShouldCheck=true / RefreshNow");
    }

    // (z)-4: デバウンス待機保護（P2-2）。isRebuildPending の間は Skip、解除後に 1 回だけ RefreshNow。
    private static void TestBuildSpikeFix_Case4_DebounceProtection()
    {
        var s = SpcrSlotRefreshState.CreateInitial();

        bool shouldPending = s.ShouldCheckUiSlotRefresh(false, true, true, true, 0);
        var dPending = s.EvaluateUiSlotRefresh(false, true, true, true, false, 0, 0f, 2.0f, 4);

        Check("z4-pending-skip", !shouldPending && dPending == UiSlotRefreshDecision.Skip,
            "isRebuildPending=true -> ShouldCheck=false / Evaluate=Skip (no flying BuildCatalog)");
        Check("z4-pending-keeps-dirty", s.SlotsDirty,
            "SlotsDirty stays true during rebuild debounce");

        bool shouldIdle = s.ShouldCheckUiSlotRefresh(false, true, true, false, 4);
        var dIdle = s.EvaluateUiSlotRefresh(false, true, true, false, false, 4, 0.1f, 2.0f, 4);

        Check("z4-idle-refresh-once", shouldIdle && dIdle == UiSlotRefreshDecision.RefreshNow,
            "pending released -> single RefreshNow");
    }

    // (z)-5: MoreAccessories 未準備待機とスロットリング。待機中は ShouldCheck=false、準備完了で RefreshNow。
    private static void TestBuildSpikeFix_Case5_WaitAndThrottle()
    {
        var s = SpcrSlotRefreshState.CreateInitial();

        var d0 = s.EvaluateUiSlotRefresh(false, true, true, false, true, 0, 0f, 2.0f, 4);
        Check("z5-wait-start",
            d0 == UiSlotRefreshDecision.WaitForAccessories && s.UiWaitActive &&
            s.UiRetryCount == 1 && s.UiNextCheckFrame == 4,
            "first unready -> WaitForAccessories, retry=1, nextCheckFrame=4");
        Check("z5-dirty-during-wait", s.SlotsDirty, "SlotsDirty remains true while waiting");

        // 待機間隔中（同一フレームの LateUpdate -> OnGUI 多重発火を含む）は ShouldCheck=false。
        var dThrottled = s.EvaluateUiSlotRefresh(false, true, true, false, true, 1, 0.05f, 2.0f, 4);
        bool t1 = s.ShouldCheckUiSlotRefresh(false, true, true, false, 1);
        bool t2 = s.ShouldCheckUiSlotRefresh(false, true, true, false, 2);
        bool t3 = s.ShouldCheckUiSlotRefresh(false, true, true, false, 3);

        Check("z5-throttle",
            dThrottled == UiSlotRefreshDecision.Skip && !t1 && !t2 && !t3 && s.UiRetryCount == 1,
            "frames 1-3 throttled: Evaluate=Skip, ShouldCheck=false, retry not incremented");

        // 準備完了フレーム（nextCheckFrame 到達）。
        bool should4 = s.ShouldCheckUiSlotRefresh(false, true, true, false, 4);
        var dReady = s.EvaluateUiSlotRefresh(false, true, true, false, false, 4, 0.2f, 2.0f, 4);

        Check("z5-ready-refresh-now",
            should4 && dReady == UiSlotRefreshDecision.RefreshNow && !s.UiWaitActive && s.UiRetryCount == 0,
            "accessories ready at frame 4 -> RefreshNow and wait state reset");
    }

    // (z)-6: タイムアウト＋最小リトライ回数（論点 3）。経過時間 >= 2s でも retry < 3 の間は誤タイムアウトしない。
    private static void TestBuildSpikeFix_Case6_TimeoutMinRetries()
    {
        var s = SpcrSlotRefreshState.CreateInitial();

        var e0 = s.EvaluateUiSlotRefresh(false, true, true, false, true, 0, 0f, 2.0f, 4);
        Check("z6-wait-entry", e0 == UiSlotRefreshDecision.WaitForAccessories && s.UiRetryCount == 1,
            "entry wait, retry=1");

        // VideoExport 超重負荷: フレームは 4F 間隔でしか進まないが実時間は既に 3s 経過。retry=1 < 3 なら待機継続。
        var e1 = s.EvaluateUiSlotRefresh(false, true, true, false, true, 4, 3.0f, 2.0f, 4);
        Check("z6-no-timeout-retry1", e1 == UiSlotRefreshDecision.WaitForAccessories,
            "elapsed>=2s but retry=1<3 -> keep waiting (no heavy single-frame false timeout)");
        Check("z6-retry2-next8", s.UiRetryCount == 2 && s.UiNextCheckFrame == 8,
            "continue wait increments retry to 2 and schedules frame 8");

        var e2 = s.EvaluateUiSlotRefresh(false, true, true, false, true, 8, 3.1f, 2.0f, 4);
        Check("z6-no-timeout-retry2", e2 == UiSlotRefreshDecision.WaitForAccessories,
            "elapsed>=2s but retry=2<3 -> keep waiting");
        Check("z6-retry3-next12", s.UiRetryCount == 3 && s.UiNextCheckFrame == 12,
            "continue wait increments retry to 3 and schedules frame 12 (minimum ~12F grace)");

        // retry=3 かつ経過時間も閾値到達で初めて強制フォールバック。
        var e3 = s.EvaluateUiSlotRefresh(false, true, true, false, true, 12, 3.2f, 2.0f, 4);
        Check("z6-timeout-after-min-retries", e3 == UiSlotRefreshDecision.RefreshTimedOut,
            "retry>=3 and elapsed>=2s -> RefreshTimedOut (prevents infinite retry)");
        Check("z6-timeout-resets", !s.UiWaitActive && s.UiRetryCount == 0,
            "timeout resets wait active and retry count");
    }

    // (z)-7: 待機中の再着替え（MarkSlotsDirty 再呼出）で待機状態がリセットされ、同一フレームでも再評価可能。
    private static void TestBuildSpikeFix_Case7_ResetOnReOutfit()
    {
        var s = SpcrSlotRefreshState.CreateInitial();

        var d0 = s.EvaluateUiSlotRefresh(false, true, true, false, true, 10, 0f, 2.0f, 4);
        Check("z7-waiting-at-10",
            d0 == UiSlotRefreshDecision.WaitForAccessories && s.UiWaitActive &&
            s.UiNextCheckFrame == 14 && s.UiRetryCount == 1,
            "wait active at frame 10, nextCheck=14");

        bool throttled = s.ShouldCheckUiSlotRefresh(false, true, true, false, 11);
        Check("z7-throttled-before-reset", !throttled, "frame 11 < nextCheckFrame 14 -> throttled");

        // 新しい着替えで OFF RebuildNow が MarkSlotsDirty を呼ぶ（P2-2 リセット）。
        s.MarkSlotsDirty();
        Check("z7-reset-fields",
            s.SlotsDirty && !s.UiWaitActive && s.UiWaitStartTime == 0f &&
            s.UiNextCheckFrame == 0 && s.UiRetryCount == 0,
            "MarkSlotsDirty keeps SlotsDirty=true and clears wait/start/nextFrame/retry");

        // スロットリングが解除されるため、同じフレーム 11 でも即座に再評価が通る。
        bool shouldNow = s.ShouldCheckUiSlotRefresh(false, true, true, false, 11);
        var dReady = s.EvaluateUiSlotRefresh(false, true, true, false, false, 11, 0.5f, 2.0f, 4);

        Check("z7-immediate-re-eval",
            shouldNow && dReady == UiSlotRefreshDecision.RefreshNow,
            "after reset ShouldCheck=true same frame and ready accessories -> RefreshNow");
    }

    // (z)-8: ON キャラ（isEnabled=true）と ChaControl 無しは常に false / Skip で状態を変えない。
    private static void TestBuildSpikeFix_Case8_EnabledAndNoChara()
    {
        var sOn = SpcrSlotRefreshState.CreateInitial();
        bool shouldOn = sOn.ShouldCheckUiSlotRefresh(true, true, true, false, 0);
        var dOn = sOn.EvaluateUiSlotRefresh(true, true, true, false, false, 0, 0f, 2.0f, 4);

        Check("z8-enabled-skip", !shouldOn && dOn == UiSlotRefreshDecision.Skip,
            "isEnabled=true -> ShouldCheck=false / Evaluate=Skip");
        Check("z8-enabled-keeps-dirty", sOn.SlotsDirty, "SlotsDirty untouched for enabled character");

        var sNoCha = SpcrSlotRefreshState.CreateInitial();
        bool shouldNoCha = sNoCha.ShouldCheckUiSlotRefresh(false, false, true, false, 0);
        var dNoCha = sNoCha.EvaluateUiSlotRefresh(false, false, true, false, false, 0, 0f, 2.0f, 4);

        Check("z8-nocha-skip", !shouldNoCha && dNoCha == UiSlotRefreshDecision.Skip,
            "hasChaControl=false -> ShouldCheck=false / Evaluate=Skip");
        Check("z8-nocha-keeps-dirty", sNoCha.SlotsDirty, "SlotsDirty untouched when ChaControl is null");
    }

    // (z)-9: Grab 活動判定 — 未正規化(null)・既定 4 スロット・XML ラウンドトリップ後の既定 Config でいずれも false（素通りバグ回帰）。
    private static void TestBuildSpikeFix_Case9_GrabActivityDefaultAndRoundTrip()
    {
        Check("z9-null-slots-inactive",
            !SPCRSkirtConfig.HasAnyGrabSlotActivity(null),
            "slots=null with no runtime flags -> false (unnormalized mob)");

        var cfg = new SPCRSkirtConfig();
        cfg.GrabSlots = SPCRSkirtConfig.CreateDefaultGrabSlots();
        cfg.EnsureGrabSlotsNormalized();

        Check("z9-default-slots-inactive",
            !SPCRSkirtConfig.HasAnyGrabSlotActivity(cfg.GrabSlots),
            "normalized defaults (0=SelfLeftHand,1=SelfRightHand,2/3=None), all disabled -> false");

        string xml = new SPCRSkirtConfig().ToXml();
        var loaded = SPCRSkirtConfig.FromXml(xml);
        bool roundTripActive = loaded != null && SPCRSkirtConfig.HasAnyGrabSlotActivity(loaded.GrabSlots);

        Check("z9-xml-roundtrip-inactive",
            loaded != null && !roundTripActive,
            "default config after ToXml/FromXml round trip -> false");
    }

    // (z)-10: 既定 SelfLeft/SelfRight を明示的に None へ変更しただけでは活動扱いにならない（偽陽性エッジ）。
    private static void TestBuildSpikeFix_Case10_ExplicitNoneStaysInactive()
    {
        var slots = SPCRSkirtConfig.CreateDefaultGrabSlots();
        slots[0].TargetType = SkirtGrabTargetType.None;
        slots[1].TargetType = SkirtGrabTargetType.None;

        Check("z10-explicit-none-inactive",
            !SPCRSkirtConfig.HasAnyGrabSlotActivity(slots),
            "slot0/slot1 explicitly set to None and everything else default -> false");
    }

    // (z)-11: 各活動トリガー（Enabled+Weight0 / 非既定 TargetType / Chain / Group / Anchors / 実行時 active・rearm）。
    private static void TestBuildSpikeFix_Case11_EachGrabActivityTrigger()
    {
        var enabledSlots = SPCRSkirtConfig.CreateDefaultGrabSlots();
        enabledSlots[0].Enabled = true;
        enabledSlots[0].Weight = 0f;
        Check("z11-enabled-weight-zero",
            SPCRSkirtConfig.HasAnyGrabSlotActivity(enabledSlots),
            "Enabled=true with Weight=0 (Timeline 0<->1 drive) -> true");

        var slot2Left = SPCRSkirtConfig.CreateDefaultGrabSlots();
        slot2Left[2].TargetType = SkirtGrabTargetType.SelfLeftHand;
        Check("z11-slot2-self-left",
            SPCRSkirtConfig.HasAnyGrabSlotActivity(slot2Left),
            "slot2 (default None) assigned SelfLeftHand -> true");

        var slot0Right = SPCRSkirtConfig.CreateDefaultGrabSlots();
        slot0Right[0].TargetType = SkirtGrabTargetType.SelfRightHand;
        Check("z11-slot0-self-right-swap",
            SPCRSkirtConfig.HasAnyGrabSlotActivity(slot0Right),
            "slot0 changed to SelfRightHand (left/right swap) -> true");

        var slot0OtherLeft = SPCRSkirtConfig.CreateDefaultGrabSlots();
        slot0OtherLeft[0].TargetType = SkirtGrabTargetType.OtherCharaLeftHand;
        slot0OtherLeft[0].TargetObjectKey = -1;
        Check("z11-slot0-other-left-orphan",
            SPCRSkirtConfig.HasAnyGrabSlotActivity(slot0OtherLeft),
            "slot0 OtherCharaLeftHand with orphan TargetObjectKey=-1 -> true");

        var chainSlots = SPCRSkirtConfig.CreateDefaultGrabSlots();
        chainSlots[2].ChainIndex = 0;
        Check("z11-chain-index",
            SPCRSkirtConfig.HasAnyGrabSlotActivity(chainSlots),
            "ChainIndex=0 alone -> true");

        var groupSlots = SPCRSkirtConfig.CreateDefaultGrabSlots();
        groupSlots[2].TargetGroupId = PhysicsGroupIds.Default;
        Check("z11-target-group",
            SPCRSkirtConfig.HasAnyGrabSlotActivity(groupSlots),
            "TargetGroupId='skirt' alone -> true");

        var anchorSlots = SPCRSkirtConfig.CreateDefaultGrabSlots();
        anchorSlots[2].Anchors = new List<GrabInstanceAnchor> { new GrabInstanceAnchor() };
        Check("z11-anchor",
            SPCRSkirtConfig.HasAnyGrabSlotActivity(anchorSlots),
            "one Anchor added alone -> true");

        var defaultSlots = SPCRSkirtConfig.CreateDefaultGrabSlots();

        var activeFlags = new bool[SPCRSkirtConfig.MaxGrabSlots];
        activeFlags[1] = true;
        Check("z11-runtime-grab-active",
            SPCRSkirtConfig.HasAnyGrabSlotActivity(defaultSlots, activeFlags, null),
            "all-default slots but grabActive[1]=true -> true");

        var rearmFlags = new bool[SPCRSkirtConfig.MaxGrabSlots];
        rearmFlags[0] = true;
        Check("z11-runtime-rearm",
            SPCRSkirtConfig.HasAnyGrabSlotActivity(defaultSlots, null, rearmFlags),
            "all-default slots but grabRearmRequired[0]=true -> true");

        Check("z11-null-slots-rearm",
            SPCRSkirtConfig.HasAnyGrabSlotActivity(null, null, rearmFlags),
            "slots=null with grabRearmRequired[0]=true -> true (null-slots robust)");
    }
}
