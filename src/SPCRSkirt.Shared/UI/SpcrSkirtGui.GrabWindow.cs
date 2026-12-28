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
    /// <summary>
    /// <c>SpcrSkirtGui</c> の Grab ウィンドウを描画する部分。
    /// 掴みスロットごとのターゲット・チェーン・強さと、キャラ共通の Grab 調整値を扱う。
    /// </summary>
    public partial class SpcrSkirtGui
    {
        /// <summary>Grab ウィンドウの本体を描画し、変更があれば対象キャラへ反映する。</summary>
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

                    float innerWidth = Mathf.Max(320f, _grabWindowRect.width - 36f);
                    float prevScrollY = BeginSliderScrollPane(_grabScrollGuard, alwaysShowVertical: true);
                    GUILayout.BeginVertical(GUILayout.Width(innerWidth), GUILayout.MaxWidth(innerWidth));

                    DrawSectionCard("Grab", Loc.T("grab.sectionTitle", "Skirt Grab (Layer 1 Pin + Layer 2 Pinch) [Character Global]"), cfg, baseline, (src, dst) => CopyGrabSectionGuarded(target, src, dst), () =>
                    {
                        bool c = false;
                        cfg.EnsureGrabSlotsNormalized();

                        for (int i = 0; i < SPCRSkirtConfig.MaxGrabSlots; i++)
                        {
                            var slot = cfg.GrabSlots[i];
                            if (slot == null) continue;

                            GUILayout.BeginVertical(_theme.SubCardStyle);

                            // アコーディオンの見出し: ▶/▼ スロット番号（ターゲット: 解決済みの名前）+ [ON] バッジ + Pick ボタン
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
                                    _statusMessage = FormatGrabPickFailureStatus(target.GetLastGrabPickFailure(i), i);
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
                                    GUILayout.Label(rearmMessage, _theme.WarningBannerStyle, GUILayout.ExpandWidth(true));
                                }
                                else if (slot.TargetType != SkirtGrabTargetType.None)
                                {
                                    var pickFailure = target.GetLastGrabPickFailure(i);
                                    var unresolved = target.GetGrabSlotUnresolvedReason(i);
                                    if (pickFailure != SkirtGrabPickFailure.None)
                                    {
                                        GUILayout.Label(FormatGrabPickFailureBanner(pickFailure), _theme.WarningBannerStyle, GUILayout.ExpandWidth(true));
                                    }
                                    else if (unresolved != SkirtGrabUnresolvedReason.None)
                                    {
                                        GUILayout.Label(FormatGrabUnresolvedBanner(unresolved), _theme.WarningBannerStyle, GUILayout.ExpandWidth(true));
                                    }
                                }

                                string clothHint = GetGrabClothHintText(target, i);
                                if (clothHint != null) GUILayout.Label(clothHint, _theme.WarningBannerStyle, GUILayout.ExpandWidth(true));

                                bool dispEnabled = slot.Enabled;
                                if (DrawToggle(Loc.T("grab.enabled", "Enabled"), ref dispEnabled, false,
                                    SpcrSkirtTimeline.ParamGrabEnabled, i) && target.BeginTimelineGrabEdit(i, SkirtTimelineGrabField.Enabled))
                                {
                                    slot.Enabled = dispEnabled;
                                    c = true;
                                }

                                // ---- Task 2.3.2: Target Type 行 ＋ 外部ターゲット指定行 ＋ Pick 待機バナー ----
                                DrawGrabTargetTypeRow(target, slot, i);

                                if (SPCRSkirtConfig.IsExternalGrabTargetType(slot.TargetType) && StudioAPI.InsideStudio)
                                {
                                    DrawGrabExternalTargetRow(target, slot, i);
                                }

                                if (IsGrabObjectPickWaiting(i))
                                {
                                    GUILayout.Space(2f);
                                    GUILayout.Label(GrabPickStatus, _theme.WarningBannerStyle, GUILayout.ExpandWidth(true));
                                    GUILayout.BeginHorizontal();
                                    GUILayout.FlexibleSpace();
                                    if (GUILayout.Button(Loc.T("grab.cancelPickBtn", "Cancel Pick"), _theme.ButtonStyle, GUILayout.Width(118f), GUILayout.Height(20f)))
                                    {
                                        CancelGrabTargetPick();
                                    }
                                    GUILayout.EndHorizontal();
                                }

                                DrawGrabTargetGroupDropdown(target, cfg, slot, i);

                                float dispWeight = slot.Weight;
                                if (DrawFloatSlider(Loc.T("grab.weight", "Weight"), ref dispWeight, 0f, 1f, 1f,
                                    "grabWeight" + i, SpcrSkirtTimeline.ParamGrabWeight, i, labelWidth: 124f) &&
                                    target.BeginTimelineGrabEdit(i, SkirtTimelineGrabField.Weight))
                                {
                                    slot.Weight = dispWeight;
                                    c = true;
                                }
                                c |= DrawGrabChainStepper(target, slot, i);
                                float dispDepth = slot.DepthRatio;
                                if (DrawFloatSlider(Loc.T("grab.depthRatio", "Depth Ratio"), ref dispDepth, 0f, 1f, 0.85f,
                                    "grabDepth" + i, SpcrSkirtTimeline.ParamGrabDepth, i, labelWidth: 124f) &&
                                    target.BeginTimelineGrabEdit(i, SkirtTimelineGrabField.Depth))
                                {
                                    slot.DepthRatio = dispDepth;
                                    c = true;
                                }
                                c |= DrawFloatSlider(Loc.T("grab.pinchSharpness", "Pinch Sharpness"), ref slot.PinchSharpness, 0f, 1f, 0.70f,
                                    "grabPinch" + i, labelWidth: 124f);
                                float dispOffsetX = slot.LocalOffset.X;
                                if (DrawFloatSlider(Loc.T("grab.offsetX", "  Offset X"), ref dispOffsetX, -0.30f, 0.30f, 0f,
                                    "grabOffsetX" + i, labelWidth: 124f) && target.BeginTimelineGrabEdit(i, SkirtTimelineGrabField.Offset))
                                {
                                    slot.LocalOffset.X = dispOffsetX;
                                    c = true;
                                }
                                float dispOffsetY = slot.LocalOffset.Y;
                                if (DrawFloatSlider(Loc.T("grab.offsetY", "  Offset Y"), ref dispOffsetY, -0.30f, 0.30f, 0f,
                                    "grabOffsetY" + i, labelWidth: 124f) && target.BeginTimelineGrabEdit(i, SkirtTimelineGrabField.Offset))
                                {
                                    slot.LocalOffset.Y = dispOffsetY;
                                    c = true;
                                }
                                float dispOffsetZ = slot.LocalOffset.Z;
                                if (DrawFloatSlider(Loc.T("grab.offsetZ", "  Offset Z"), ref dispOffsetZ, -0.30f, 0.30f, 0f,
                                    "grabOffsetZ" + i, labelWidth: 124f) && target.BeginTimelineGrabEdit(i, SkirtTimelineGrabField.Offset))
                                {
                                    slot.LocalOffset.Z = dispOffsetZ;
                                    c = true;
                                }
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

                    GUILayout.EndVertical();
                    EndSliderScrollPane(_grabScrollGuard, prevScrollY);

                    if (rebuildNeeded)
                    {
                        target.RebuildManualEdit(cfg);
                    }
                    else if (changed)
                    {
                        target.CommitManualEdit();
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

        /// <summary>Grab ウィンドウのヘッダーを描画する。閉じるボタンでは、待機中のオブジェクト選択も取り消す。</summary>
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

        /// <summary>
        /// Chain Index 行を [Auto] [&lt;] [数値入力] [&gt;] (/ N) [C][P][R][O] のステッパーとして描画する。
        /// 遷移ルールは純 C# の <c>SkirtUiStepperLogic</c> へ委譲し、実チェーン数・ループ・掴み中番号をランタイムから取得する。
        /// </summary>
        /// <returns>Chain Index が変更されたか。</returns>
        private bool DrawGrabChainStepper(SpcrSkirtCharaController target, SkirtGrabSlotConfig slot, int slotIndex)
        {
            if (slot == null || target == null) return false;

            string rowLabel = Loc.T("grab.chainIndex", "Chain Index");
            string ctrlKey = $"{_activeWindowTag}_{_currentTab}_{_selectedGroupId}_int_grabChain{slotIndex}";

            target.TryGetGrabSlotChainUiInfo(slotIndex, out int chainCount, out bool isLoop, out int activeChainIndex);

            bool isFocused = GUI.GetNameOfFocusedControl() == ctrlKey;
            bool isAuto = slot.ChainIndex == SkirtUiStepperLogic.AutoChainIndex;
            bool isInvalid = slot.ChainIndex < SkirtUiStepperLogic.AutoChainIndex || slot.ChainIndex > SkirtUiStepperLogic.MaxChainIndex;

            string unfocusedDisplay = isAuto
                ? (activeChainIndex >= 0 ? activeChainIndex.ToString(CultureInfo.InvariantCulture) : "-")
                : (isInvalid ? "-" : slot.ChainIndex.ToString(CultureInfo.InvariantCulture));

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

            int previous = slot.ChainIndex;
            if (copyClicked)
            {
                GUIUtility.systemCopyBuffer = previous.ToString(CultureInfo.InvariantCulture);
                _statusMessage = Loc.F("status.copiedValue", "Copied {0}: {1}", rowLabel, GUIUtility.systemCopyBuffer);
            }

            if (autoClicked || resetClicked || decClicked || incClicked)
            {
                var step = decClicked ? SkirtUiStepperLogic.StepperStep.Decrement :
                    incClicked ? SkirtUiStepperLogic.StepperStep.Increment : SkirtUiStepperLogic.StepperStep.Auto;
                int raw = SkirtUiStepperLogic.StepChainIndex(previous, activeChainIndex, chainCount, isLoop, step);
                target.TryApplyGrabChainInput(slotIndex, raw, true, out _);
            }
            else if (pasteClicked || nextBuf != buf)
            {
                if (!pasteClicked) _numericBuffers[ctrlKey] = nextBuf;
                string input = pasteClicked ? GUIUtility.systemCopyBuffer : nextBuf;
                bool accepted = target.TryApplyGrabChainText(slotIndex, input, pasteClicked, out int? parsed);
                if (!parsed.HasValue)
                {
                    if (pasteClicked) _statusMessage = Loc.F("status.invalidNumberClipboard", "Clipboard is not a valid number for {0}.", rowLabel);
                }
                else if (!accepted)
                {
                    // 再生中の Timeline が所有しているために見送った入力は、範囲外の番号とは扱わない。
                    var reason = target.GetGrabSlotUnresolvedReason(slotIndex);
                    if (reason != SkirtGrabUnresolvedReason.None) _statusMessage = FormatGrabUnresolvedBanner(reason);
                }
                else if (pasteClicked)
                {
                    _statusMessage = Loc.F("status.pastedValue", "Pasted {0}: {1}", rowLabel, parsed.Value);
                }
            }

            var ev = Event.current;
            bool enter = isFocused && ev.type == EventType.KeyDown &&
                (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter);
            if (isFocused && (enter || autoClicked || resetClicked || decClicked || incClicked || pasteClicked))
                GUI.FocusControl(null);
            if (enter) ev.Use();
            return previous != slot.ChainIndex;
        }

        /// <summary>Pick が失敗した理由を、ステータス行の文へ変換する。失敗の記録がなければ、ポイントが見つからなかったものとして扱う。</summary>
        private static string FormatGrabPickFailureStatus(SkirtGrabPickFailure failure, int slotIndex)
        {
            switch (failure)
            {
                case SkirtGrabPickFailure.ChainUnmapped:
                    return Loc.F("status.grabPickUnmapped", "Grab Slot {0}: nearest point is on a side branch without a chain index; existing grab settings kept.", slotIndex);
                case SkirtGrabPickFailure.InvalidPoint:
                    return Loc.F("status.grabPickInvalid", "Grab Slot {0}: nearest point is fixed or outside the built range; existing grab settings kept.", slotIndex);
                case SkirtGrabPickFailure.ChainLimitExceeded:
                    return Loc.F("status.grabPickOutOfRange", "Grab Slot {0}: picked chain index exceeds maximum 63; existing grab settings kept.", slotIndex);
                default:
                    return Loc.F("status.grabPickNone", "Grab Slot {0}: no skirt point found.", slotIndex);
            }
        }

        /// <summary>Pick が失敗した理由を、対処方法を含む警告文へ変換する。</summary>
        private static string FormatGrabPickFailureBanner(SkirtGrabPickFailure failure)
        {
            switch (failure)
            {
                case SkirtGrabPickFailure.ChainUnmapped:
                    return Loc.T("grab.pickFailUnmapped", "The picked point is on a side branch that has no chain index. Move the target closer to a main chain and press Pick again.");
                case SkirtGrabPickFailure.ChainLimitExceeded:
                    return Loc.T("grab.pickFailLimit", "The picked chain index exceeds maximum 63. Pick a chain numbered 0 to 63.");
                default:
                    return Loc.T("grab.pickFailInvalid", "The picked point is fixed or outside the built range. Move the target closer to a movable bone and press Pick again.");
            }
        }

        /// <summary>
        /// Pick 時点の布長ヒントを表示用の文で返す。表示すべきヒントがなければ null を返す。
        /// 文字列は内容が変わったときだけ作り直し、描画のたびには生成しない。
        /// </summary>
        private string GetGrabClothHintText(SpcrSkirtCharaController target, int slotIndex)
        {
            if (!target.TryGetGrabClothHint(slotIndex, out var hint, out int serial)) return null;
            if (_grabClothHintTextSerials[slotIndex] != serial)
            {
                _grabClothHintTexts[slotIndex] = FormatGrabClothHint(hint);
                _grabClothHintTextSerials[slotIndex] = serial;
            }
            return _grabClothHintTexts[slotIndex];
        }

        /// <summary>布長ヒントを、cm 表記と 0 始まりのスロット番号を使った文へ変換する。</summary>
        private static string FormatGrabClothHint(SkirtClothHintResult hint)
        {
            bool alt = hint.CandidateChain >= 0;
            if (hint.Kind == SkirtClothHintKind.SamePointConflict)
            {
                return alt
                    ? Loc.F("grab.hintSamePointAlt", "Estimate (at Pick): same bone point as Grab {0}. Only Grab {1} takes effect (higher Weight wins; lower slot number if equal). Alternative: chain {2}", hint.PartnerSlot, hint.WinnerSlot, hint.CandidateChain)
                    : Loc.F("grab.hintSamePoint", "Estimate (at Pick): same bone point as Grab {0}. Only Grab {1} takes effect (higher Weight wins; lower slot number if equal).", hint.PartnerSlot, hint.WinnerSlot);
            }

            string available = FormatCentimeters(hint.Available);
            string required = FormatCentimeters(hint.Required);
            string shortage = FormatCentimeters(hint.Shortage);
            if (hint.Kind == SkirtClothHintKind.RootShortage)
            {
                return alt
                    ? Loc.F("grab.hintRootShortAlt", "Estimate (at Pick): cloth to the waist root {0} cm / needed {1} cm ({2} cm short). Alternative: chain {3}", available, required, shortage, hint.CandidateChain)
                    : Loc.F("grab.hintRootShort", "Estimate (at Pick): cloth to the waist root {0} cm / needed {1} cm ({2} cm short). Body contact and angle limits are not considered.", available, required, shortage);
            }
            return alt
                ? Loc.F("grab.hintPartnerShortAlt", "Estimate (at Pick): cloth to Grab {0} {1} cm / needed {2} cm ({3} cm short). Alternative: chain {4}", hint.PartnerSlot, available, required, shortage, hint.CandidateChain)
                : Loc.F("grab.hintPartnerShort", "Estimate (at Pick): cloth to Grab {0} {1} cm / needed {2} cm ({3} cm short). Body contact and angle limits are not considered.", hint.PartnerSlot, available, required, shortage);
        }

        /// <summary>長さ（m）を、小数 1 桁の cm 表記へ変換する。</summary>
        private static string FormatCentimeters(float meters)
        {
            return SkirtClothPathLogic.ToCentimeters(meters).ToString("F1", CultureInfo.InvariantCulture);
        }

        /// <summary>掴む点を解決できない理由を、対処方法を含む警告文へ変換する。</summary>
        private static string FormatGrabUnresolvedBanner(SkirtGrabUnresolvedReason reason)
        {
            switch (reason)
            {
                case SkirtGrabUnresolvedReason.AmbiguousOriginRePickRequired:
                    return Loc.T("grab.unresolvedAmbiguousOrigin", "Edited chain origin is unknown in legacy data. Press Pick to re-identify the target bone.");
                case SkirtGrabUnresolvedReason.MergedOrSplitRePickRequired:
                    return Loc.T("grab.unresolvedMergedOrSplit", "Skirt slots were merged or split and chain indices changed. Press Pick to re-identify the target bone.");
                case SkirtGrabUnresolvedReason.DegenerateGeometry:
                    return Loc.T("grab.unresolvedDegenerate", "Cannot map ring chain angle (degenerate bone layout or singular waist scale).");
                case SkirtGrabUnresolvedReason.GroupDisallowedOrMissing:
                    return Loc.T("grab.unresolvedGroupDisallowed", "Target group is missing or Allow Grab is OFF.");
                case SkirtGrabUnresolvedReason.NoMovablePoint:
                case SkirtGrabUnresolvedReason.OutOfRangeChain:
                default:
                    return Loc.T("grab.unresolvedChainRange", "Chain Index is out of range or has no movable bone. Press Pick or select Auto.");
            }
        }

        /// <summary>
        /// 掴む対象のグループを選ぶドロップダウンと、結び付いているインスタンス数を描画する。
        /// 対象を変更した場合は、スロットの掴み状態をリセットして設定を確定する。
        /// </summary>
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
                        target.CommitManualEdit();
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

        /// <summary>掴む対象の選択肢として、先頭の自動と、Allow Grab が有効なグループを列挙する。</summary>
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

        /// <summary>他キャラの手（左右どちらか）を表すターゲット種別か。</summary>
        private static bool IsOtherHandGrabType(SkirtGrabTargetType t)
        {
            return t == SkirtGrabTargetType.OtherCharaLeftHand || t == SkirtGrabTargetType.OtherCharaRightHand;
        }

        /// <summary>ターゲット種別を選ぶ行を描画する。Maker で外部種別が設定されている場合は、無効である旨だけを表示する。</summary>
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
                    target.CommitManualEdit();
                    _statusMessage = Loc.F("status.grabTargetType", "Grab Slot {0} target: {1}.", slotIndex, GrabTargetLabel(newType));
                },
                width: 0f,
                buttonStyle: _theme.DropdownButtonStyle);
            GUILayout.EndHorizontal();
        }

        /// <summary>ターゲット種別の選択肢を作る。他キャラの手と Studio アイテムは Studio でだけ追加する。</summary>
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

        /// <summary>ターゲット種別 1 件分の選択肢を追加する。値には列挙値の整数を文字列にしたものを使う。</summary>
        private static void AddGrabTypeOption(List<DropdownOption> list, SkirtGrabTargetType type, string label, SkirtGrabTargetType current)
        {
            list.Add(new DropdownOption(((int)type).ToString(), label, type == current));
        }

        /// <summary>
        /// 外部ターゲット（他キャラの手・Studio アイテム）を指定する行を描画する。
        /// Studio アイテムで FK の相対パスが設定されている場合は、その行も表示する。
        /// </summary>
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
                        target.CommitManualEdit();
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
                        target.CommitManualEdit();
                    }
                    GUILayout.EndHorizontal();
                }
            }
        }

        /// <summary>オブジェクト選択の開始ボタンを描画する。待機中は取り消しボタンとして働く。</summary>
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

        /// <summary>外部ターゲットの指定を解除するボタンを描画する。</summary>
        private void DrawGrabClearObjectButton(SpcrSkirtCharaController target, SkirtGrabSlotConfig slot, int slotIndex)
        {
            if (GUILayout.Button("×", _theme.MiniButtonStyle, GUILayout.Width(24f), GUILayout.Height(20f)))
            {
                slot.TargetObjectKey = -1;
                slot.TargetSubPath = string.Empty;
                if (IsGrabObjectPickWaiting(slotIndex)) CancelGrabTargetPick();
                target.ResetGrabSlotLock(slotIndex);
                target.CommitManualEdit();
            }
        }

        /// <summary>指定したキーのオブジェクトが、現在の Studio シーンに存在するか。</summary>
        private static bool IsGrabKeyPresentInScene(int key)
        {
            return key >= 0
                && StudioAPI.InsideStudio
                && Studio.Studio.IsInstance()
                && Studio.Studio.Instance.dicObjectCtrl != null
                && Studio.Studio.Instance.dicObjectCtrl.ContainsKey(key);
        }

        /// <summary>FK の相対パスから対象の Transform を見つけられるか。パスが空なら常に true。</summary>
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

        /// <summary>Studio アイテムの表示名を返す。未設定の場合や、シーンに存在しない場合は、その旨を示す文字列を返す。</summary>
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

        /// <summary>パートナーに選択中のキャラの表示名を返す。未選択なら選択を促す文字列、見つからなければその旨を返す。</summary>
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

        /// <summary>パートナーの選択肢として、先頭の未設定と、シーン内の自分以外のキャラを列挙する。</summary>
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
