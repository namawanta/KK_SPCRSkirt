using System;
using System.Collections.Generic;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Timeline;
using UnityEngine;

namespace SPCRSkirt.UI
{
    public partial class SpcrSkirtGui
    {
        private void DrawGrabWindow(int id)
        {
            _activeWindowTag = "grab";
            try
            {
                var target = ResolveAndSyncTarget();
                DrawGrabWindowHeader(target);

                if (target == null)
                {
                    GUILayout.BeginVertical(_theme.CardStyle, GUILayout.ExpandHeight(true));
                    GUILayout.Label("No character target.", _theme.MutedLabelStyle);
                    GUILayout.EndVertical();
                    DrawSubWindowFooter();
                    GUI.DragWindow(new Rect(0f, 0f, _grabWindowRect.width, HeaderDragHeight));
                    return;
                }

                var cfg = target.Config;
                var baseline = _defaultConfigBaseline;
                bool changed = false;
                bool rebuildNeeded = false;

                GUILayout.Label("Wheel on slider: Change (Shift:fine / Ctrl:coarse)", _theme.HintBarStyle);
                GUILayout.Space(4f);

                float prevScrollY = BeginSliderScrollPane(_grabScrollGuard, alwaysShowVertical: true);

                DrawSectionCard("Grab", "Skirt Grab (Layer 1 Pin + Layer 2 Pinch) [Character Global]", cfg, baseline, CopySection_GrabSettings, () =>
                {
                    bool c = false;
                    cfg.EnsureGrabSlotsNormalized();

                    for (int i = 0; i < SPCRSkirtConfig.MaxGrabSlots; i++)
                    {
                        var slot = cfg.GrabSlots[i];
                        if (slot == null) continue;

                        GUILayout.BeginVertical(_theme.SubCardStyle);

                        // Accordion Header: ▶/▼ Slot i (Target) + [ON] badge + Pick button
                        GUILayout.BeginHorizontal();
                        string arrow = _grabSlotExpanded[i] ? "▼ " : "▶ ";
                        string slotTitle = arrow + "Slot " + i + " (" + GrabTargetLabel(slot.TargetType) + ")";
                        if (GUILayout.Button(slotTitle, _theme.AccordionHeaderStyle, GUILayout.ExpandWidth(true)))
                        {
                            _grabSlotExpanded[i] = !_grabSlotExpanded[i];
                        }

                        if (slot.Enabled)
                        {
                            GUILayout.Label("ON", _theme.OnBadgeStyle, GUILayout.ExpandWidth(false));
                            GUILayout.Space(4f);
                        }

                        if (GUILayout.Button("Pick", _theme.PrimaryButtonStyle, GUILayout.Width(48f), GUILayout.Height(20f)))
                        {
                            if (target.PickGrabSlot(i))
                            {
                                _numericBuffers.Clear();
                                c = true;
                                _statusMessage = "Picked nearest skirt point for Grab Slot " + i + ".";
                            }
                            else
                            {
                                _statusMessage = "Grab Slot " + i + ": no skirt point found.";
                            }
                        }
                        GUILayout.EndHorizontal();

                        if (_grabSlotExpanded[i])
                        {
                            GUILayout.Space(3f);

                            if (target.IsGrabRearmRequired(i))
                            {
                                GUILayout.Label(
                                    "Outfit changed. Press Pick (or set Weight 0 / toggle Enabled) to re-arm Grab.",
                                    _theme.WarningBannerStyle);
                            }

                            c |= DrawToggle("Enabled", ref slot.Enabled, false,
                                SpcrSkirtTimeline.ParamGrabEnabled, i);

                            DrawGrabTargetGroupDropdown(target, cfg, slot, i);

                            c |= DrawFloatSlider("Weight", ref slot.Weight, 0f, 1f, 1f,
                                "grabWeight" + i, SpcrSkirtTimeline.ParamGrabWeight, i, labelWidth: 124f);
                            c |= DrawIntSlider("Chain Index", ref slot.ChainIndex, -1, 31, -1,
                                "grabChain" + i, SpcrSkirtTimeline.ParamGrabChain, i, labelWidth: 124f);
                            c |= DrawFloatSlider("Depth Ratio", ref slot.DepthRatio, 0f, 1f, 0.85f,
                                "grabDepth" + i, SpcrSkirtTimeline.ParamGrabDepth, i, labelWidth: 124f);
                            c |= DrawFloatSlider("Pinch Sharpness", ref slot.PinchSharpness, 0f, 1f, 0.70f,
                                "grabPinch" + i, labelWidth: 124f);
                            c |= DrawFloatSlider("  Offset X", ref slot.LocalOffset.X, -0.30f, 0.30f, 0f,
                                "grabOffsetX" + i, labelWidth: 124f);
                            c |= DrawFloatSlider("  Offset Y", ref slot.LocalOffset.Y, -0.30f, 0.30f, 0f,
                                "grabOffsetY" + i, labelWidth: 124f);
                            c |= DrawFloatSlider("  Offset Z", ref slot.LocalOffset.Z, -0.30f, 0.30f, 0f,
                                "grabOffsetZ" + i, labelWidth: 124f);
                            DrawTimelineVectorRow(SpcrSkirtTimeline.ParamGrabOffset, "Grab " + (i + 1) + " Offset", i);
                        }

                        GUILayout.EndVertical();
                    }

                    GUILayout.Space(4f);
                    _theme.DrawDivider();
                    GUILayout.Space(4f);
                    GUILayout.Label("Global Grab Tuning", _theme.BoldLabelStyle);
                    c |= DrawFloatSlider("Grab Release Hardness Scale", ref cfg.GrabReleaseHardnessScale, 0.01f, 1f, 0.15f, "grabRelHard", labelWidth: 164f);
                    c |= DrawFloatSlider("Grab Exclude Push Radius", ref cfg.GrabExcludePushRadius, 0f, 0.30f, 0.06f, "grabExclPush", labelWidth: 164f);
                    c |= DrawFloatSlider("Grab Max Vertex Offset", ref cfg.GrabMaxVertexOffset, 0.005f, 0.20f, 0.06f, "grabMaxVert", labelWidth: 164f);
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

        private void DrawGrabWindowHeader(SpcrSkirtCharaController target)
        {
            GUILayout.BeginHorizontal(_theme.CompactHeaderStyle);
            GUILayout.Label("Skirt Grab", _theme.AppTitleStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(4f);
            GUILayout.Label("v" + SpcrSkirtPlugin.Version, _theme.VersionStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(6f);

            string badgeText = target != null
                ? $"Target: {GetCharaDisplayName(target)} · Global"
                : "No Target";
            GUILayout.Label(badgeText, _theme.BadgeStyle, GUILayout.MaxWidth(260f));

            GUILayout.FlexibleSpace();
            if (GUILayout.Button("X", _theme.CloseButtonStyle, GUILayout.Width(24f), GUILayout.Height(22f)))
            {
                _showGrabWindow = false;
            }
            GUILayout.EndHorizontal();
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
                ? "Auto"
                : ResolveGroupShortName(cfg, slot.TargetGroupId);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Target Group", _theme.LabelStyle, GUILayout.Width(124f));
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
                        _statusMessage = $"Grab Slot {slotIndex} target group: {(string.IsNullOrEmpty(slot.TargetGroupId) ? "Auto" : slot.TargetGroupId)}.";
                    }
                },
                width: 0f,
                buttonStyle: _theme.DropdownButtonStyle);
            GUILayout.EndHorizontal();

            int bound = target != null ? target.GetBoundGrabInstanceCount(slotIndex) : 0;
            GUILayout.Label(
                bound > 0 ? $"  Bound instances: {bound}" : "  Bound instances: none (auto on first grab)",
                _theme.SmallMutedStyle);
        }

        private static List<DropdownOption> BuildGrabTargetGroupOptions(SPCRSkirtConfig cfg, string currentTargetGroupId)
        {
            cfg.EnsureGroupsNormalized();
            var list = new List<DropdownOption>(cfg.Groups.Count + 1);
            list.Add(new DropdownOption(string.Empty, "Auto (AllowGrab groups)", string.IsNullOrEmpty(currentTargetGroupId)));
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
    }
}
