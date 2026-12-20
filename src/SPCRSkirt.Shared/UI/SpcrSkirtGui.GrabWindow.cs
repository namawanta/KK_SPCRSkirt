using System;
using System.Collections.Generic;
using System.Globalization;
using KKAPI.Studio;
using SPCRSkirt.Compat;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Localization;
using SPCRSkirt.Timeline;
using Studio;
using UnityEngine;

namespace SPCRSkirt.UI
{
    public partial class SpcrSkirtGui
    {
        private void DrawGrabWindow(int id)
        {
            bool xuaBlocked = AutoTranslatorGuard.Begin();
            try
            {
                _activeWindowTag = "grab";
                try
                {
                    var target = ResolveAndSyncTarget();
                    DrawGrabWindowHeader(target);

                    if (target == null)
                    {
                        GUILayout.BeginVertical(_theme.CardStyle, GUILayout.ExpandHeight(true));
                        GUILayout.Label(Loc.T("subwin.noTarget", "No character target."), _theme.MutedLabelStyle);
                        GUILayout.EndVertical();
                        DrawSubWindowFooter();
                        _theme?.DrawResizeGrip(_grabWindowRect);
                        GUI.DragWindow(new Rect(0f, 0f, _grabWindowRect.width, HeaderDragHeight));
                        return;
                    }

                    var cfg = target.Config;
                    var baseline = _defaultConfigBaseline;
                    bool changed = false;
                    bool rebuildNeeded = false;

                    GUILayout.Label(Loc.T("common.wheelHint", "Wheel on slider: Change (Shift:fine / Ctrl:coarse)"), _theme.HintBarStyle);
                    GUILayout.Space(4f);

                    float prevScrollY = BeginSliderScrollPane(_grabScrollGuard, alwaysShowVertical: true);

                    DrawSectionCard("Grab", Loc.T("grab.sectionTitle", "Skirt Grab (Layer 1 Pin + Layer 2 Pinch) [Character Global]"), cfg, baseline, (src, dst) => CopyGrabSectionGuarded(target, src, dst), () =>
                    {
                        bool c = false;
                        cfg.EnsureGrabSlotsNormalized();

                        for (int i = 0; i < SPCRSkirtConfig.MaxGrabSlots; i++)
                        {
                            var slot = cfg.GrabSlots[i];
                            if (slot == null) continue;

                            GUILayout.BeginVertical(_theme.SubCardStyle);

                            // Accordion Header: ▶/▼ Slot i (Target: resolved name) + [ON] badge + Pick button
                            GUILayout.BeginHorizontal();
                            string arrow = _grabSlotExpanded[i] ? "▼ " : "▶ ";
                            string headerDetail = GrabSlotResolvedDetail(slot);
                            string slotTitle = arrow + Loc.F("grab.slotHeader", "Slot {0} ({1}{2})", i, GrabTargetLabel(slot.TargetType), headerDetail);
                            if (GUILayout.Button(slotTitle, _theme.AccordionHeaderStyle, GUILayout.ExpandWidth(true)))
                            {
                                _grabSlotExpanded[i] = !_grabSlotExpanded[i];
                            }

                            if (slot.Enabled)
                            {
                                GUILayout.Label("ON", _theme.OnBadgeStyle, GUILayout.ExpandWidth(false));
                                GUILayout.Space(4f);
                            }

                            // 外部ターゲット未設定／解決不能（None・自キャラ手ボーン無し・Missing ID）では [Pick] を無効化し誤操作を防ぐ。
                            bool prevHeaderEnabled = GUI.enabled;
                            GUI.enabled = prevHeaderEnabled && target.CanResolveGrabTargetPosition(i);
                            if (GUILayout.Button(Loc.T("grab.pickBtn", "Pick"), _theme.PrimaryButtonStyle, GUILayout.Width(72f), GUILayout.Height(20f)))
                            {
                                if (target.PickGrabSlot(i))
                                {
                                    _numericBuffers.Clear();
                                    c = true;
                                    _statusMessage = Loc.F("status.grabPicked", "Picked nearest skirt point for Grab Slot {0}.", i);
                                }
                                else
                                {
                                    _statusMessage = Loc.F("status.grabPickNone", "Grab Slot {0}: no skirt point found.", i);
                                }
                            }
                            GUI.enabled = prevHeaderEnabled;
                            GUILayout.EndHorizontal();

                            if (_grabSlotExpanded[i])
                            {
                                GUILayout.Space(3f);

                                if (target.IsGrabRearmRequired(i) && slot.TargetType != SkirtGrabTargetType.None)
                                {
                                    string rearmMessage =
                                        SPCRSkirtConfig.IsExternalGrabTargetType(slot.TargetType) && slot.TargetObjectKey < 0
                                            ? Loc.T("grab.rearmExternal", "External target unassigned. Select a Partner / Object first, then press Pick (or toggle Enabled) to re-arm Grab.")
                                            : Loc.T("grab.rearmOutfit", "Outfit changed. Press Pick (or set Weight 0 / toggle Enabled) to re-arm Grab.");
                                    GUILayout.Label(rearmMessage, _theme.WarningBannerStyle);
                                }

                                c |= DrawToggle(Loc.T("grab.enabled", "Enabled"), ref slot.Enabled, false,
                                    SpcrSkirtTimeline.ParamGrabEnabled, i);

                                // ---- Task 2.3.2: Target Type 行 ＋ 外部ターゲット指定行 ＋ Pick 待機バナー ----
                                DrawGrabTargetTypeRow(target, slot, i);

                                if (SPCRSkirtConfig.IsExternalGrabTargetType(slot.TargetType) && StudioAPI.InsideStudio)
                                {
                                    DrawGrabExternalTargetRow(target, slot, i);
                                }

                                if (IsGrabObjectPickWaiting(i))
                                {
                                    GUILayout.Space(2f);
                                    GUILayout.Label(GrabPickStatus, _theme.WarningBannerStyle);
                                    GUILayout.BeginHorizontal();
                                    GUILayout.FlexibleSpace();
                                    if (GUILayout.Button(Loc.T("grab.cancelPickBtn", "Cancel Pick"), _theme.ButtonStyle, GUILayout.Width(118f), GUILayout.Height(20f)))
                                    {
                                        CancelGrabTargetPick();
                                    }
                                    GUILayout.EndHorizontal();
                                }

                                DrawGrabTargetGroupDropdown(target, cfg, slot, i);

                                c |= DrawFloatSlider(Loc.T("grab.weight", "Weight"), ref slot.Weight, 0f, 1f, 1f,
                                    "grabWeight" + i, SpcrSkirtTimeline.ParamGrabWeight, i, labelWidth: 124f);
                                c |= DrawGrabChainStepper(target, slot, i);
                                c |= DrawFloatSlider(Loc.T("grab.depthRatio", "Depth Ratio"), ref slot.DepthRatio, 0f, 1f, 0.85f,
                                    "grabDepth" + i, SpcrSkirtTimeline.ParamGrabDepth, i, labelWidth: 124f);
                                c |= DrawFloatSlider(Loc.T("grab.pinchSharpness", "Pinch Sharpness"), ref slot.PinchSharpness, 0f, 1f, 0.70f,
                                    "grabPinch" + i, labelWidth: 124f);
                                c |= DrawFloatSlider(Loc.T("grab.offsetX", "  Offset X"), ref slot.LocalOffset.X, -0.30f, 0.30f, 0f,
                                    "grabOffsetX" + i, labelWidth: 124f);
                                c |= DrawFloatSlider(Loc.T("grab.offsetY", "  Offset Y"), ref slot.LocalOffset.Y, -0.30f, 0.30f, 0f,
                                    "grabOffsetY" + i, labelWidth: 124f);
                                c |= DrawFloatSlider(Loc.T("grab.offsetZ", "  Offset Z"), ref slot.LocalOffset.Z, -0.30f, 0.30f, 0f,
                                    "grabOffsetZ" + i, labelWidth: 124f);
                                DrawTimelineVectorRow(SpcrSkirtTimeline.ParamGrabOffset, Loc.F("timeline.grabOffset", "Grab {0} Offset", i + 1), i);
                            }

                            GUILayout.EndVertical();
                        }

                        GUILayout.Space(4f);
                        _theme.DrawDivider();
                        GUILayout.Space(4f);
                        GUILayout.Label(Loc.T("grab.globalTuning", "Global Grab Tuning"), _theme.BoldLabelStyle);
                        c |= DrawFloatSlider(Loc.T("grab.maxReachScale", "Grab Max Reach Scale"), ref cfg.GrabMaxReachScale, 1f, 1.30f, 1.05f, "grabMaxReachScale", labelWidth: 172f);
                        c |= DrawIntSlider(Loc.T("grab.spreadHops", "Grab Spread Hops"), ref cfg.GrabSpreadHops, 0, 3, 2, "grabSpreadHops", labelWidth: 172f);
                        c |= DrawFloatSlider(Loc.T("grab.releaseHardness", "Grab Release Hardness Scale"), ref cfg.GrabReleaseHardnessScale, 0.01f, 1f, 0.15f, "grabRelHard", labelWidth: 172f);
                        c |= DrawFloatSlider(Loc.T("grab.excludePushRadius", "Grab Exclude Push Radius"), ref cfg.GrabExcludePushRadius, 0f, 0.30f, 0.06f, "grabExclPush", labelWidth: 172f);
                        c |= DrawFloatSlider(Loc.T("grab.maxVertexOffset", "Grab Max Vertex Offset"), ref cfg.GrabMaxVertexOffset, 0.005f, 0.20f, 0.06f, "grabMaxVert", labelWidth: 172f);
                        return c;
                    }, ref changed, ref rebuildNeeded);

                    EndSliderScrollPane(_grabScrollGuard, prevScrollY);

                    if (rebuildNeeded)
                    {
                        target.ApplyConfigAndRebuild(cfg);
                    }
                    else if (changed)
                    {
                        target.ApplyParametersInPlace();
                    }

                    DrawSubWindowFooter();
                    _theme?.DrawResizeGrip(_grabWindowRect);
                }
                catch (Exception ex)
                {
                    if (!ex.Message.Contains("GUILayout"))
                    {
                        SpcrSkirtPlugin.Log?.LogError($"[{Title}] Grab GUI error: {ex}");
                    }
                }

                GUI.DragWindow(new Rect(0f, 0f, _grabWindowRect.width, HeaderDragHeight));
            }
            finally
            {
                AutoTranslatorGuard.End(xuaBlocked);
            }
        }

        private void DrawGrabWindowHeader(SpcrSkirtCharaController target)
        {
            GUILayout.BeginHorizontal(_theme.CompactHeaderStyle);
            GUILayout.Label(Loc.T("subwin.skirtGrab", "Skirt Grab"), _theme.AppTitleStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(4f);
            GUILayout.Label("v" + SpcrSkirtPlugin.Version, _theme.VersionStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(6f);

            string badgeText = target != null
                ? Loc.F("grab.headerBadge", "Target: {0} · Global", GetCharaDisplayName(target))
                : Loc.T("header.noTarget", "No Target");
            GUILayout.Label(badgeText, _theme.BadgeStyle, GUILayout.MaxWidth(260f));

            GUILayout.FlexibleSpace();
            if (GUILayout.Button("X", _theme.CloseButtonStyle, GUILayout.Width(24f), GUILayout.Height(22f)))
            {
                CancelGrabTargetPick();
                _showGrabWindow = false;
            }
            GUILayout.EndHorizontal();
        }

        // Chain Index 行: [Auto] [<] [数値入力] [>] (/ N) [C][P][R][O] ステッパー。
        // 遷移ルールは純 C# の SkirtUiStepperLogic へ委譲し、実チェーン数・ループ・掴み中番号をランタイムから取得する。
        private bool DrawGrabChainStepper(SpcrSkirtCharaController target, SkirtGrabSlotConfig slot, int slotIndex)
        {
            if (slot == null) return false;

            string rowLabel = Loc.T("grab.chainIndex", "Chain Index");
            string ctrlKey = $"{_activeWindowTag}_{_currentTab}_{_selectedGroupId}_int_grabChain{slotIndex}";

            int chainCount = 0;
            bool isLoop = false;
            int activeChainIndex = -1;
            if (target != null)
            {
                target.TryGetGrabSlotChainUiInfo(slotIndex, out chainCount, out isLoop, out activeChainIndex);
            }

            bool isFocused = GUI.GetNameOfFocusedControl() == ctrlKey;
            bool isAuto = slot.ChainIndex < 0;

            string unfocusedDisplay = isAuto
                ? (activeChainIndex >= 0 ? activeChainIndex.ToString(CultureInfo.InvariantCulture) : "-")
                : slot.ChainIndex.ToString(CultureInfo.InvariantCulture);

            if (!isFocused || !_numericBuffers.TryGetValue(ctrlKey, out string buf))
            {
                buf = unfocusedDisplay;
                _numericBuffers[ctrlKey] = buf;
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label(rowLabel, _theme.LabelStyle, GUILayout.Width(124f));

            bool autoClicked = GUILayout.Button(Loc.T("common.auto", "Auto"),
                isAuto ? _theme.SegActiveStyle : _theme.SegInactiveStyle,
                GUILayout.Width(40f), GUILayout.Height(19f));

            bool decClicked = GUILayout.Button("<", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f));

            Color prevContentColor = GUI.contentColor;
            if (isAuto && !isFocused) GUI.contentColor = new Color(1f, 1f, 1f, 0.58f);
            GUI.SetNextControlName(ctrlKey);
            string nextBuf = GUILayout.TextField(buf, _theme.ValueFieldStyle, GUILayout.Width(38f));
            GUI.contentColor = prevContentColor;

            bool incClicked = GUILayout.Button(">", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f));

            if (chainCount > 0)
            {
                GUILayout.Label("/ " + chainCount.ToString(CultureInfo.InvariantCulture), _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
            }

            GUILayout.FlexibleSpace();
            bool copyClicked = GUILayout.Button("C", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f));
            bool pasteClicked = GUILayout.Button("P", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f));
            bool resetClicked = GUILayout.Button("R", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f));
            DrawTimelineButton(SpcrSkirtTimeline.ParamGrabChain, slotIndex, rowLabel, typeof(int));
            GUILayout.EndHorizontal();

            bool changed = false;

            if (autoClicked)
            {
                if (isFocused) GUI.FocusControl(null);
                if (!isAuto)
                {
                    slot.ChainIndex = SkirtUiStepperLogic.AutoChainIndex;
                    changed = true;
                }
                _numericBuffers[ctrlKey] = activeChainIndex >= 0 ? activeChainIndex.ToString(CultureInfo.InvariantCulture) : "-";
            }

            if (decClicked)
            {
                if (isFocused) GUI.FocusControl(null);
                int next = SkirtUiStepperLogic.StepChainIndex(slot.ChainIndex, activeChainIndex, chainCount, isLoop, SkirtUiStepperLogic.StepperStep.Decrement);
                if (next != slot.ChainIndex)
                {
                    slot.ChainIndex = next;
                    _numericBuffers[ctrlKey] = next.ToString(CultureInfo.InvariantCulture);
                    changed = true;
                }
            }

            if (incClicked)
            {
                if (isFocused) GUI.FocusControl(null);
                int next = SkirtUiStepperLogic.StepChainIndex(slot.ChainIndex, activeChainIndex, chainCount, isLoop, SkirtUiStepperLogic.StepperStep.Increment);
                if (next != slot.ChainIndex)
                {
                    slot.ChainIndex = next;
                    _numericBuffers[ctrlKey] = next.ToString(CultureInfo.InvariantCulture);
                    changed = true;
                }
            }

            if (nextBuf != buf)
            {
                _numericBuffers[ctrlKey] = nextBuf;
                if (TryParseIntFlexible(nextBuf, out int parsed))
                {
                    int clamped = Mathf.Clamp(parsed, SkirtUiStepperLogic.AutoChainIndex, SkirtUiStepperLogic.MaxChainIndex);
                    if (clamped != slot.ChainIndex)
                    {
                        slot.ChainIndex = clamped;
                        changed = true;
                    }
                }
            }

            if (copyClicked)
            {
                GUIUtility.systemCopyBuffer = slot.ChainIndex.ToString(CultureInfo.InvariantCulture);
                _statusMessage = Loc.F("status.copiedValue", "Copied {0}: {1}", rowLabel, GUIUtility.systemCopyBuffer);
            }

            if (pasteClicked)
            {
                string clip = GUIUtility.systemCopyBuffer ?? string.Empty;
                if (TryParseIntFlexible(clip, out int parsedInt))
                {
                    if (isFocused) GUI.FocusControl(null);
                    int clamped = Mathf.Clamp(parsedInt, SkirtUiStepperLogic.AutoChainIndex, SkirtUiStepperLogic.MaxChainIndex);
                    if (clamped != slot.ChainIndex)
                    {
                        slot.ChainIndex = clamped;
                        changed = true;
                    }
                    _numericBuffers[ctrlKey] = slot.ChainIndex < 0
                        ? (activeChainIndex >= 0 ? activeChainIndex.ToString(CultureInfo.InvariantCulture) : "-")
                        : slot.ChainIndex.ToString(CultureInfo.InvariantCulture);
                    _statusMessage = Loc.F("status.pastedValue", "Pasted {0}: {1}", rowLabel, slot.ChainIndex.ToString(CultureInfo.InvariantCulture));
                }
                else if (TryParseFloatFlexible(clip, out float parsedFloat))
                {
                    if (isFocused) GUI.FocusControl(null);
                    int clamped = Mathf.Clamp(Mathf.RoundToInt(parsedFloat), SkirtUiStepperLogic.AutoChainIndex, SkirtUiStepperLogic.MaxChainIndex);
                    if (clamped != slot.ChainIndex)
                    {
                        slot.ChainIndex = clamped;
                        changed = true;
                    }
                    _numericBuffers[ctrlKey] = slot.ChainIndex < 0
                        ? (activeChainIndex >= 0 ? activeChainIndex.ToString(CultureInfo.InvariantCulture) : "-")
                        : slot.ChainIndex.ToString(CultureInfo.InvariantCulture);
                    _statusMessage = Loc.F("status.pastedValue", "Pasted {0}: {1}", rowLabel, slot.ChainIndex.ToString(CultureInfo.InvariantCulture));
                }
                else
                {
                    _statusMessage = Loc.F("status.invalidIntClipboard", "Clipboard is not a valid integer for {0}.", rowLabel);
                }
            }

            if (resetClicked)
            {
                if (isFocused) GUI.FocusControl(null);
                if (slot.ChainIndex != SkirtUiStepperLogic.AutoChainIndex)
                {
                    slot.ChainIndex = SkirtUiStepperLogic.AutoChainIndex;
                    changed = true;
                }
                _numericBuffers[ctrlKey] = activeChainIndex >= 0 ? activeChainIndex.ToString(CultureInfo.InvariantCulture) : "-";
            }

            Event ev = Event.current;
            if (isFocused && ev.type == EventType.KeyDown && (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter))
            {
                GUI.FocusControl(null);
                _numericBuffers[ctrlKey] = slot.ChainIndex < 0
                    ? (activeChainIndex >= 0 ? activeChainIndex.ToString(CultureInfo.InvariantCulture) : "-")
                    : slot.ChainIndex.ToString(CultureInfo.InvariantCulture);
                ev.Use();
            }

            return changed;
        }

        private void DrawGrabTargetGroupDropdown(
            SpcrSkirtCharaController target,
            SPCRSkirtConfig cfg,
            SkirtGrabSlotConfig slot,
            int slotIndex)
        {
            if (slot == null) return;
            cfg.EnsureGroupsNormalized();

            string currentLabel = string.IsNullOrEmpty(slot.TargetGroupId)
                ? Loc.T("common.auto", "Auto")
                : ResolveGroupShortName(cfg, slot.TargetGroupId);

            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("grab.targetGroup", "Target Group"), _theme.LabelStyle, GUILayout.Width(124f));
            _dropdown.DrawButton(
                "grab_target_grp_" + slotIndex,
                currentLabel,
                () => BuildGrabTargetGroupOptions(cfg, slot.TargetGroupId),
                selectedId =>
                {
                    if (!string.Equals(slot.TargetGroupId ?? string.Empty, selectedId ?? string.Empty, StringComparison.Ordinal))
                    {
                        slot.TargetGroupId = selectedId ?? string.Empty;
                        target.ResetGrabSlotLock(slotIndex);
                        target.ApplyParametersInPlace();
                        string grpDisplay = string.IsNullOrEmpty(slot.TargetGroupId) ? Loc.T("common.auto", "Auto") : slot.TargetGroupId;
                        _statusMessage = Loc.F("status.grabTargetGroup", "Grab Slot {0} target group: {1}.", slotIndex, grpDisplay);
                    }
                },
                width: 0f,
                buttonStyle: _theme.DropdownButtonStyle);
            GUILayout.EndHorizontal();

            int bound = target != null ? target.GetBoundGrabInstanceCount(slotIndex) : 0;
            GUILayout.Label(
                bound > 0
                    ? Loc.F("grab.boundCount", "  Bound instances: {0}", bound)
                    : Loc.T("grab.boundNone", "  Bound instances: none (auto on first grab)"),
                _theme.SmallMutedStyle);
        }

        private static List<DropdownOption> BuildGrabTargetGroupOptions(SPCRSkirtConfig cfg, string currentTargetGroupId)
        {
            cfg.EnsureGroupsNormalized();
            var list = new List<DropdownOption>(cfg.Groups.Count + 1);
            list.Add(new DropdownOption(string.Empty, Loc.T("grab.targetGroupAuto", "Auto (AllowGrab groups)"), string.IsNullOrEmpty(currentTargetGroupId)));
            for (int i = 0; i < cfg.Groups.Count; i++)
            {
                var grp = cfg.Groups[i];
                if (grp == null || string.IsNullOrEmpty(grp.GroupId) || !grp.AllowGrab) continue;
                string name = string.IsNullOrEmpty(grp.DisplayName) ? grp.GroupId : grp.DisplayName;
                string label = string.Equals(name, grp.GroupId, StringComparison.Ordinal) ? name : $"{name} [{grp.GroupId}]";
                bool sel = string.Equals(grp.GroupId, currentTargetGroupId, StringComparison.Ordinal);
                list.Add(new DropdownOption(grp.GroupId, label, sel));
            }
            return list;
        }

        // ---- Task 2.3.2: Target Type ドロップダウン ＆ 外部ターゲット指定行 ----

        private static bool IsOtherHandGrabType(SkirtGrabTargetType t)
        {
            return t == SkirtGrabTargetType.OtherCharaLeftHand || t == SkirtGrabTargetType.OtherCharaRightHand;
        }

        private void DrawGrabTargetTypeRow(SpcrSkirtCharaController target, SkirtGrabSlotConfig slot, int slotIndex)
        {
            if (slot == null) return;

            // Maker で外部種別がカード等から入っている場合: ミュート 1 行ラベルのみで外部選択 UI は出さない。
            if (!StudioAPI.InsideStudio && SPCRSkirtConfig.IsExternalGrabTargetType(slot.TargetType))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(Loc.T("grab.targetType", "Target Type"), _theme.LabelStyle, GUILayout.Width(124f));
                GUILayout.Label(Loc.T("grab.externalMakerInactive", "External (Studio only - inactive in Maker)"), _theme.SmallMutedStyle);
                GUILayout.EndHorizontal();
                return;
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("grab.targetType", "Target Type"), _theme.LabelStyle, GUILayout.Width(124f));
            _dropdown.DrawButton(
                "grab_target_type_" + slotIndex,
                GrabTargetLabel(slot.TargetType),
                () => BuildGrabTargetTypeOptions(slot),
                selectedId =>
                {
                    if (!int.TryParse(selectedId, out int newTypeInt)) return;
                    var newType = (SkirtGrabTargetType)newTypeInt;
                    if (newType == slot.TargetType) return;

                    var oldType = slot.TargetType;
                    // Other L ↔ Other R 間のみパートナー Key を保持。それ以外の異種切替では Key/SubPath をリセット。
                    bool keepPartnerKey = IsOtherHandGrabType(oldType) && IsOtherHandGrabType(newType);

                    slot.TargetType = newType;
                    if (!keepPartnerKey)
                    {
                        slot.TargetObjectKey = -1;
                        slot.TargetSubPath = string.Empty;
                    }
                    if (IsGrabObjectPickWaiting(slotIndex)) CancelGrabTargetPick();
                    target.ResetGrabSlotLock(slotIndex);
                    target.ApplyParametersInPlace();
                    _statusMessage = Loc.F("status.grabTargetType", "Grab Slot {0} target: {1}.", slotIndex, GrabTargetLabel(newType));
                },
                width: 0f,
                buttonStyle: _theme.DropdownButtonStyle);
            GUILayout.EndHorizontal();
        }

        private List<DropdownOption> BuildGrabTargetTypeOptions(SkirtGrabSlotConfig slot)
        {
            var list = new List<DropdownOption>(6);
            AddGrabTypeOption(list, SkirtGrabTargetType.None, Loc.T("common.none", "None"), slot.TargetType);
            AddGrabTypeOption(list, SkirtGrabTargetType.SelfLeftHand, Loc.T("grab.targetOpt.selfLeft", "Self Left Hand"), slot.TargetType);
            AddGrabTypeOption(list, SkirtGrabTargetType.SelfRightHand, Loc.T("grab.targetOpt.selfRight", "Self Right Hand"), slot.TargetType);
            if (StudioAPI.InsideStudio)
            {
                AddGrabTypeOption(list, SkirtGrabTargetType.OtherCharaLeftHand, Loc.T("grab.targetOpt.otherLeft", "Other Chara Left Hand"), slot.TargetType);
                AddGrabTypeOption(list, SkirtGrabTargetType.OtherCharaRightHand, Loc.T("grab.targetOpt.otherRight", "Other Chara Right Hand"), slot.TargetType);
                AddGrabTypeOption(list, SkirtGrabTargetType.StudioItem, Loc.T("grab.targetOpt.studioItem", "Studio Item / FK"), slot.TargetType);
            }
            return list;
        }

        private static void AddGrabTypeOption(List<DropdownOption> list, SkirtGrabTargetType type, string label, SkirtGrabTargetType current)
        {
            list.Add(new DropdownOption(((int)type).ToString(), label, type == current));
        }

        private void DrawGrabExternalTargetRow(SpcrSkirtCharaController target, SkirtGrabSlotConfig slot, int slotIndex)
        {
            if (slot == null || !SPCRSkirtConfig.IsExternalGrabTargetType(slot.TargetType)) return;
            bool waiting = IsGrabObjectPickWaiting(slotIndex);

            if (IsOtherHandGrabType(slot.TargetType))
            {
                // 他キャラ左右手: インライン キャラドロップダウン ＋ [Pick Object] ＋ [×]
                GUILayout.BeginHorizontal();
                GUILayout.Label(Loc.T("grab.partner", "Partner"), _theme.LabelStyle, GUILayout.Width(124f));

                _dropdown.DrawButton(
                    "grab_partner_" + slotIndex,
                    ResolveGrabPartnerLabel(slot),
                    () => BuildGrabPartnerOptions(target, slot),
                    selectedId =>
                    {
                        if (!int.TryParse(selectedId, out int key)) return;
                        if (key < 0)
                        {
                            slot.TargetObjectKey = -1;
                            slot.TargetSubPath = string.Empty;
                        }
                        else
                        {
                            slot.TargetObjectKey = key;
                            slot.TargetSubPath = string.Empty;
                        }
                        if (IsGrabObjectPickWaiting(slotIndex)) CancelGrabTargetPick();
                        target.ResetGrabSlotLock(slotIndex);
                        target.ApplyParametersInPlace();
                    },
                    width: 0f,
                    buttonStyle: _theme.DropdownButtonStyle);

                DrawGrabPickObjectButton(target, slotIndex, waiting);
                DrawGrabClearObjectButton(target, slot, slotIndex);
                GUILayout.EndHorizontal();
            }
            else
            {
                // StudioItem: 読み取り専用表示ボックス（<Unassigned> / #id: 名称 / <Missing #id>）＋ [Pick Object] ＋ [×]
                GUILayout.BeginHorizontal();
                GUILayout.Label(Loc.T("grab.object", "Object"), _theme.LabelStyle, GUILayout.Width(124f));

                bool missing = slot.TargetObjectKey >= 0 && !IsGrabKeyPresentInScene(slot.TargetObjectKey);
                var prevColor = GUI.color;
                if (missing) GUI.color = new Color(1f, 0.6f, 0.5f);
                GUILayout.Label(ResolveGrabItemDisplay(slot), _theme.DropdownButtonStyle, GUILayout.ExpandWidth(true));
                GUI.color = prevColor;

                DrawGrabPickObjectButton(target, slotIndex, waiting);
                DrawGrabClearObjectButton(target, slot, slotIndex);
                GUILayout.EndHorizontal();

                // FK SubPath 行（StudioItem かつ非空のときのみ）: 相対パス／解決不能表示 ＋ [Root] でルートへ戻す。
                if (!string.IsNullOrEmpty(slot.TargetSubPath))
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(Loc.T("grab.fkSubPath", "FK SubPath"), _theme.LabelStyle, GUILayout.Width(124f));
                    bool pathValid = IsGrabItemSubPathResolvable(slot);
                    var prevPathColor = GUI.color;
                    if (!pathValid) GUI.color = new Color(1f, 0.6f, 0.45f);
                    GUILayout.Label(
                        pathValid ? slot.TargetSubPath : Loc.F("grab.missingBone", "<Missing bone: {0}>", slot.TargetSubPath),
                        _theme.SmallMutedStyle, GUILayout.ExpandWidth(true));
                    GUI.color = prevPathColor;
                    if (GUILayout.Button(Loc.T("grab.rootBtn", "Root"), _theme.MiniButtonStyle, GUILayout.Width(78f), GUILayout.Height(19f)))
                    {
                        slot.TargetSubPath = string.Empty;
                        target.ResetGrabSlotLock(slotIndex);
                        target.ApplyParametersInPlace();
                    }
                    GUILayout.EndHorizontal();
                }
            }
        }

        private void DrawGrabPickObjectButton(SpcrSkirtCharaController target, int slotIndex, bool waiting)
        {
            if (waiting)
            {
                var prevBg = GUI.backgroundColor;
                GUI.backgroundColor = new Color(1f, 0.8f, 0.4f);
                if (GUILayout.Button(Loc.T("grab.pickingEsc", "Picking... (Esc)"), _theme.PrimaryButtonStyle, GUILayout.Width(126f), GUILayout.Height(20f)))
                {
                    CancelGrabTargetPick();
                }
                GUI.backgroundColor = prevBg;
            }
            else if (GUILayout.Button(Loc.T("grab.pickObjectBtn", "Pick Object"), _theme.ButtonStyle, GUILayout.Width(96f), GUILayout.Height(20f)))
            {
                StartGrabObjectPick(target, slotIndex);
            }
        }

        private void DrawGrabClearObjectButton(SpcrSkirtCharaController target, SkirtGrabSlotConfig slot, int slotIndex)
        {
            if (GUILayout.Button("×", _theme.MiniButtonStyle, GUILayout.Width(24f), GUILayout.Height(20f)))
            {
                slot.TargetObjectKey = -1;
                slot.TargetSubPath = string.Empty;
                if (IsGrabObjectPickWaiting(slotIndex)) CancelGrabTargetPick();
                target.ResetGrabSlotLock(slotIndex);
                target.ApplyParametersInPlace();
            }
        }

        private static bool IsGrabKeyPresentInScene(int key)
        {
            return key >= 0
                && StudioAPI.InsideStudio
                && Studio.Studio.IsInstance()
                && Studio.Studio.Instance.dicObjectCtrl != null
                && Studio.Studio.Instance.dicObjectCtrl.ContainsKey(key);
        }

        private static bool IsGrabItemSubPathResolvable(SkirtGrabSlotConfig slot)
        {
            if (slot == null || string.IsNullOrEmpty(slot.TargetSubPath)) return true;
            if (!IsGrabKeyPresentInScene(slot.TargetObjectKey)) return false;
            if (!Studio.Studio.Instance.dicObjectCtrl.TryGetValue(slot.TargetObjectKey, out ObjectCtrlInfo oci) || oci == null)
                return false;
            var rootTr = ResolveOciRootTransform(oci);
            if (rootTr == null) return false;
            return rootTr.Find(slot.TargetSubPath) != null;
        }

        private static string ResolveGrabItemDisplay(SkirtGrabSlotConfig slot)
        {
            if (slot == null || slot.TargetObjectKey < 0) return Loc.T("grab.unassigned", "<Unassigned>");
            int key = slot.TargetObjectKey;

            if (!StudioAPI.InsideStudio || !Studio.Studio.IsInstance() || Studio.Studio.Instance.dicObjectCtrl == null)
                return "#" + key;

            if (!Studio.Studio.Instance.dicObjectCtrl.TryGetValue(key, out ObjectCtrlInfo oci) || oci == null)
                return Loc.F("grab.missingId", "<Missing #{0}>", key);

            string nm;
            if (oci is OCIChar oc && oc.charInfo != null)
            {
                nm = GetOciCharLabel(oc, key);
            }
            else
            {
                var rootTr = ResolveOciRootTransform(oci);
                nm = rootTr != null ? rootTr.name : "object";
            }

            string sub = string.IsNullOrEmpty(slot.TargetSubPath) ? string.Empty : " [" + slot.TargetSubPath + "]";
            return "#" + key + ": " + nm + sub;
        }

        private static string ResolveGrabPartnerLabel(SkirtGrabSlotConfig slot)
        {
            int key = slot != null ? slot.TargetObjectKey : -1;
            if (key < 0) return Loc.T("grab.selectPartner", "Select partner...");

            if (StudioAPI.InsideStudio && Studio.Studio.IsInstance() && Studio.Studio.Instance.dicObjectCtrl != null &&
                Studio.Studio.Instance.dicObjectCtrl.TryGetValue(key, out ObjectCtrlInfo oci) &&
                oci is OCIChar oc && oc.charInfo != null)
            {
                return GetOciCharLabel(oc, key);
            }
            return Loc.F("grab.partnerMissing", "#{0} (missing)", key);
        }

        private List<DropdownOption> BuildGrabPartnerOptions(SpcrSkirtCharaController target, SkirtGrabSlotConfig slot)
        {
            int currentKey = slot != null ? slot.TargetObjectKey : -1;
            var list = new List<DropdownOption>();
            list.Add(new DropdownOption("-1", Loc.T("grab.unassigned", "<Unassigned>"), currentKey < 0));

            if (!StudioAPI.InsideStudio || !Studio.Studio.IsInstance() || Studio.Studio.Instance.dicObjectCtrl == null)
                return list;

            var selfCha = target != null ? target.ChaControl : null;
            foreach (var kv in Studio.Studio.Instance.dicObjectCtrl)
            {
                if (!(kv.Value is OCIChar oc) || oc.charInfo == null) continue;
                if (selfCha != null && oc.charInfo == selfCha) continue; // 自キャラはパートナー候補から除外（E7）。

                int dicKey = kv.Key;
                list.Add(new DropdownOption(dicKey.ToString(), GetOciCharLabel(oc, dicKey), dicKey == currentKey));
            }
            return list;
        }

        /// <summary>OCIChar の表示ラベル "#dicKey: フルネーム (F/M)"。性別・名前は KK/KKS の ChaFileParameter から安全に取得。</summary>
        private static string GetOciCharLabel(OCIChar oc, int dicKey)
        {
            string nm = "?";
            string sexTag = "?";
            try
            {
                var cha = oc != null ? oc.charInfo : null;
                if (cha != null)
                {
                    if (cha.chaFile != null && cha.chaFile.parameter != null)
                    {
                        nm = cha.chaFile.parameter.fullname;
                        int sv = Convert.ToInt32(cha.chaFile.parameter.sex);
                        sexTag = sv == 0 ? "M" : "F";
                    }
                    else
                    {
                        nm = cha.name;
                    }
                }
            }
            catch (Exception)
            {
                // ラベル生成は表示専用。KK/KKS 差異や未初期化で失敗しても ? 表記で安全側に倒す。
            }

            if (CompatString.IsNullOrWhiteSpace(nm)) nm = "?";
            return "#" + dicKey + ": " + nm + " (" + sexTag + ")";
        }

        /// <summary>アコーディオン見出し用の外部ターゲット要約（"": 非外部／未設定）。</summary>
        private static string GrabSlotResolvedDetail(SkirtGrabSlotConfig slot)
        {
            if (slot == null || !SPCRSkirtConfig.IsExternalGrabTargetType(slot.TargetType)) return string.Empty;
            if (!StudioAPI.InsideStudio) return string.Empty; // Maker では外部詳細を出さず Muted 行に任せる。

            int key = slot.TargetObjectKey;
            if (key < 0) return string.Empty;

            string detail;
            if (Studio.Studio.IsInstance() && Studio.Studio.Instance.dicObjectCtrl != null &&
                Studio.Studio.Instance.dicObjectCtrl.TryGetValue(key, out ObjectCtrlInfo oci) && oci != null)
            {
                if (oci is OCIChar oc && oc.charInfo != null)
                    detail = GetOciCharLabel(oc, key);
                else
                {
                    var rootTr = ResolveOciRootTransform(oci);
                    detail = "#" + key + " " + (rootTr != null ? rootTr.name : "object");
                }
            }
            else
            {
                detail = Loc.F("grab.missingId", "<Missing #{0}>", key);
            }

            if (!string.IsNullOrEmpty(slot.TargetSubPath))
            {
                string p = slot.TargetSubPath;
                int slash = p.LastIndexOf('/');
                string bone = slash >= 0 ? p.Substring(slash + 1) : p;
                detail += " [" + bone + "]";
            }
            return ": " + detail;
        }
    }
}
