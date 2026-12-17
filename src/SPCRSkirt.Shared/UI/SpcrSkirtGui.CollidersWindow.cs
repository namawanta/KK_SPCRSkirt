using System;
using SPCR;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Localization;
using UnityEngine;

namespace SPCRSkirt.UI
{
    public partial class SpcrSkirtGui
    {
        private static readonly BodyColliderPartMask[] ColliderGridOrder =
        {
            BodyColliderPartMask.Head, BodyColliderPartMask.Neck, BodyColliderPartMask.Chest,
            BodyColliderPartMask.BustL, BodyColliderPartMask.BustR, BodyColliderPartMask.ShoulderL,
            BodyColliderPartMask.ShoulderR, BodyColliderPartMask.UpperArmL, BodyColliderPartMask.UpperArmR,
            BodyColliderPartMask.ForearmL, BodyColliderPartMask.ForearmR, BodyColliderPartMask.HandL,
            BodyColliderPartMask.HandR, BodyColliderPartMask.UpperWaist, BodyColliderPartMask.Waist,
            BodyColliderPartMask.Pelvis, BodyColliderPartMask.ButtL, BodyColliderPartMask.ButtR,
            BodyColliderPartMask.ThighL, BodyColliderPartMask.ThighR, BodyColliderPartMask.CalfL,
            BodyColliderPartMask.CalfR, BodyColliderPartMask.Floor
        };

        private sealed class GlobalColliderClipboard
        {
            public float GlobalRadiusScale;
            public float GlobalRadiusOffset;
            public float GlobalLengthScale;
            public float ColliderFriction;
        }

        private GlobalColliderClipboard _globalColliderClipboard;

        private void DrawCollidersWindow(int id)
        {
            bool xuaBlocked = AutoTranslatorGuard.Begin();
            try
            {
                _activeWindowTag = "col";
                try
                {
                    var target = ResolveAndSyncTarget();
                    DrawCollidersWindowHeader(target);

                    if (target == null)
                    {
                        GUILayout.BeginVertical(_theme.CardStyle, GUILayout.ExpandHeight(true));
                        GUILayout.Label(Loc.T("subwin.noTarget", "No character target."), _theme.MutedLabelStyle);
                        GUILayout.EndVertical();
                        DrawSubWindowFooter();
                        _theme?.DrawResizeGrip(_collidersWindowRect);
                        GUI.DragWindow(new Rect(0f, 0f, _collidersWindowRect.width, HeaderDragHeight));
                        return;
                    }

                    var cfg = target.Config;
                    var baseline = _defaultConfigBaseline;
                    bool changed = false;
                    bool rebuildNeeded = false;

                    // Top toolbar: wheel hint + Refit Colliders
                    GUILayout.BeginHorizontal(_theme.HintBarStyle);
                    GUILayout.Label(Loc.T("common.wheelHint", "Wheel on slider: Change (Shift:fine / Ctrl:coarse)"), _theme.SmallMutedClippedStyle, GUILayout.ExpandWidth(true));
                    if (GUILayout.Button(Loc.T("col.refitBtn", "Refit Colliders"), _theme.PrimaryButtonStyle, GUILayout.Width(136f), GUILayout.Height(21f)))
                    {
                        target.RefitBodyCollidersNow();
                        _statusMessage = Loc.T("status.refitColliders", "Refit Body & Head Colliders executed.");
                    }
                    GUILayout.EndHorizontal();

                    GUILayout.Space(4f);

                    float prevScrollY = BeginSliderScrollPane(_collidersScrollGuard, alwaysShowVertical: true);

                    // Section 1: Group Colliders [groupId] (Left 3-col toggles + Right T-Pose preview)
                    DrawGroupCollidersSection(cfg, ref changed);

                    // Section 2: Colliders [Character Global] (Global + 14-part accordions + Mute + CPR)
                    DrawSectionCard("Colliders", Loc.T("col.globalSection", "Colliders [Character Global]"), cfg, baseline, CopySection_Colliders, () =>
                    {
                        bool c = false;
                        var col = cfg.Colliders ?? (cfg.Colliders = new CharacterColliderConfig());
                        var colBase = baseline.Colliders ?? new CharacterColliderConfig();

                        c |= DrawGlobalColliderAccordion(col, colBase);

                        c |= DrawColliderPartAccordion("Head", Loc.T("col.partGroup.head", "Head"), ref col.Head, colBase.Head, BodyColliderPartMask.Head, BodyColliderPartMask.None, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                        c |= DrawColliderPartAccordion("Neck", Loc.T("col.partGroup.neck", "Neck"), ref col.Neck, colBase.Neck, BodyColliderPartMask.Neck, BodyColliderPartMask.None, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                        c |= DrawColliderPartAccordion("Chest", Loc.T("col.partGroup.chest", "Chest"), ref col.Chest, colBase.Chest, BodyColliderPartMask.Chest, BodyColliderPartMask.None, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                        c |= DrawColliderPartAccordion("Bust", Loc.T("col.partGroup.bust", "Bust"), ref col.Bust, colBase.Bust, BodyColliderPartMask.BustL, BodyColliderPartMask.BustR, hasLength: false, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                        c |= DrawColliderPartAccordion("Shoulder", Loc.T("col.partGroup.shoulder", "Shoulder"), ref col.Shoulder, colBase.Shoulder, BodyColliderPartMask.ShoulderL, BodyColliderPartMask.ShoulderR, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                        c |= DrawColliderPartAccordion("UpperArm", Loc.T("col.partGroup.upperArm", "UpperArm"), ref col.UpperArm, colBase.UpperArm, BodyColliderPartMask.UpperArmL, BodyColliderPartMask.UpperArmR, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                        c |= DrawColliderPartAccordion("Forearm", Loc.T("col.partGroup.forearm", "Forearm"), ref col.Forearm, colBase.Forearm, BodyColliderPartMask.ForearmL, BodyColliderPartMask.ForearmR, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                        c |= DrawColliderPartAccordion("Hand", Loc.T("col.partGroup.hand", "Hand"), ref col.Hand, colBase.Hand, BodyColliderPartMask.HandL, BodyColliderPartMask.HandR, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                        c |= DrawColliderPartAccordion("UpperWaist", Loc.T("col.partGroup.upperWaist", "UpperWaist"), ref col.UpperWaist, colBase.UpperWaist, BodyColliderPartMask.UpperWaist, BodyColliderPartMask.None, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                        c |= DrawColliderPartAccordion("Waist", Loc.T("col.partGroup.waist", "Waist"), ref col.Waist, colBase.Waist, BodyColliderPartMask.Waist, BodyColliderPartMask.None, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                        c |= DrawColliderPartAccordion("Pelvis", Loc.T("col.partGroup.pelvis", "Pelvis"), ref col.Pelvis, colBase.Pelvis, BodyColliderPartMask.Pelvis, BodyColliderPartMask.None, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                        c |= DrawColliderPartAccordion("Butt", Loc.T("col.partGroup.butt", "Butt"), ref col.Butt, colBase.Butt, BodyColliderPartMask.ButtL, BodyColliderPartMask.ButtR, hasLength: false, minRadiusScale: 0.5f, maxRadiusScale: 3.0f, col: col);
                        c |= DrawColliderPartAccordion("Thigh", Loc.T("col.partGroup.thigh", "Thigh"), ref col.Thigh, colBase.Thigh, BodyColliderPartMask.ThighL, BodyColliderPartMask.ThighR, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                        c |= DrawColliderPartAccordion("Calf", Loc.T("col.partGroup.calf", "Calf"), ref col.Calf, colBase.Calf, BodyColliderPartMask.CalfL, BodyColliderPartMask.CalfR, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);

                        return c;
                    }, ref changed, ref rebuildNeeded);

                    // Section 3: Surface Force [Character Global]
                    DrawSectionCard("ColliderBridge", Loc.T("col.surfaceForceSection", "Surface Force [Character Global]"), cfg, baseline, CopySection_ColliderBridge, () =>
                    {
                        bool c = false;
                        var col = cfg.Colliders ?? (cfg.Colliders = new CharacterColliderConfig());
                        var colBase = baseline.Colliders ?? new CharacterColliderConfig();

                        GUILayout.BeginHorizontal();
                        GUILayout.Label(Loc.T("col.surfaceForce", "Surface Force"), _theme.LabelStyle, GUILayout.Width(130f));
                        if (GUILayout.Button(Loc.T("col.surfaceForceOff", "Off"), col.SurfaceColliderForce == SPCRJointDynamicsCollider.ColliderForce.Off ? _theme.SegActiveStyle : _theme.SegInactiveStyle, GUILayout.MinWidth(48f))) { col.SurfaceColliderForce = SPCRJointDynamicsCollider.ColliderForce.Off; c = true; }
                        if (GUILayout.Button(Loc.T("col.surfaceForcePush", "Push"), col.SurfaceColliderForce == SPCRJointDynamicsCollider.ColliderForce.Push ? _theme.SegActiveStyle : _theme.SegInactiveStyle, GUILayout.MinWidth(48f))) { col.SurfaceColliderForce = SPCRJointDynamicsCollider.ColliderForce.Push; c = true; }
                        if (GUILayout.Button(Loc.T("col.surfaceForcePull", "Pull"), col.SurfaceColliderForce == SPCRJointDynamicsCollider.ColliderForce.Pull ? _theme.SegActiveStyle : _theme.SegInactiveStyle, GUILayout.MinWidth(48f))) { col.SurfaceColliderForce = SPCRJointDynamicsCollider.ColliderForce.Pull; c = true; }
                        if (GUILayout.Button("R", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f))) { col.SurfaceColliderForce = colBase.SurfaceColliderForce; c = true; }
                        GUILayout.EndHorizontal();
                        return c;
                    }, ref changed, ref rebuildNeeded);

                    EndSliderScrollPane(_collidersScrollGuard, prevScrollY);

                    if (rebuildNeeded)
                    {
                        target.ApplyConfigAndRebuild(cfg);
                    }
                    else if (changed)
                    {
                        target.ApplyParametersInPlace();
                    }

                    DrawSubWindowFooter();
                    _theme?.DrawResizeGrip(_collidersWindowRect);
                }
                catch (Exception ex)
                {
                    if (!ex.Message.Contains("GUILayout"))
                    {
                        SpcrSkirtPlugin.Log?.LogError($"[{Title}] Colliders GUI error: {ex}");
                    }
                }

                GUI.DragWindow(new Rect(0f, 0f, _collidersWindowRect.width, HeaderDragHeight));
            }
            finally
            {
                AutoTranslatorGuard.End(xuaBlocked);
            }
        }

        private void DrawCollidersWindowHeader(SpcrSkirtCharaController target)
        {
            GUILayout.BeginHorizontal(_theme.CompactHeaderStyle);
            GUILayout.Label(Loc.T("subwin.colliders", "Colliders"), _theme.AppTitleStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(4f);
            GUILayout.Label("v" + SpcrSkirtPlugin.Version, _theme.VersionStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(6f);

            string badgeText = target != null
                ? Loc.F("col.headerBadge", "Target: {0} · Group: {1}", GetCharaDisplayName(target), _selectedGroupId)
                : Loc.T("header.noTarget", "No Target");
            GUILayout.Label(badgeText, _theme.BadgeStyle, GUILayout.MaxWidth(280f));

            GUILayout.FlexibleSpace();
            if (GUILayout.Button("X", _theme.CloseButtonStyle, GUILayout.Width(24f), GUILayout.Height(22f)))
            {
                _showCollidersWindow = false;
            }
            GUILayout.EndHorizontal();
        }

        private void DrawGroupCollidersSection(SPCRSkirtConfig cfg, ref bool changed)
        {
            cfg.EnsureGroupsNormalized();
            var group = cfg.FindGroup(_selectedGroupId);
            var col = cfg.Colliders ?? (cfg.Colliders = new CharacterColliderConfig());

            GUILayout.BeginVertical(_theme.CardStyle);
            GUILayout.Label(Loc.F("col.groupColliders", "Group Colliders [{0}]", _selectedGroupId), _theme.SectionTitleStyle);
            GUILayout.Space(3f);
            _theme.DrawDivider();
            GUILayout.Space(4f);

            if (group == null)
            {
                GUILayout.Label(Loc.T("col.groupNotFound", "Selected group was not found."), _theme.MutedLabelStyle);
                GUILayout.EndVertical();
                return;
            }

            GUILayout.BeginHorizontal();

            // Left column: 3-column 23-part toggle buttons + 5 presets + Outer Push
            // Compute explicit uniform width per column so all 3 columns align cleanly.
            float leftAvailWidth = Mathf.Max(220f, _collidersWindowRect.width - 36f - 16f - 192f - 8f);
            float colGap = GUI.skin.horizontalSlider != null ? 4f : 4f;
            float colWidth = Mathf.Floor((leftAvailWidth - colGap * 2f) / 3f);
            if (colWidth < 60f) colWidth = 60f;

            GUILayout.BeginVertical(GUILayout.Width(leftAvailWidth), GUILayout.ExpandWidth(false));

            BodyColliderPartMask mask = group.ColliderMask;
            BodyColliderPartMask nextMask = mask;
            BodyColliderPartMask mutedParts = col.DisabledParts;

            for (int i = 0; i < ColliderGridOrder.Length; i += 3)
            {
                GUILayout.BeginHorizontal();
                for (int c = 0; c < 3; c++)
                {
                    if (c > 0) GUILayout.Space(colGap);
                    int idx = i + c;
                    if (idx < ColliderGridOrder.Length)
                    {
                        var part = ColliderGridOrder[idx];
                        bool isOn = (mask & part) != 0;
                        bool isMuted = (mutedParts & part) != 0;
                        string partLabel = GetColliderPartDisplayName(part);
                        string btnLabel = isMuted
                            ? (isOn ? partLabel + "* (M)" : partLabel + " (M)")
                            : partLabel;
                        GUIStyle style = isMuted
                            ? _theme.PartToggleMutedStyle
                            : (isOn ? _theme.PartToggleOnStyle : _theme.PartToggleOffStyle);

                        if (GUILayout.Button(btnLabel, style, GUILayout.Width(colWidth), GUILayout.ExpandWidth(false), GUILayout.Height(22f)))
                        {
                            nextMask = isOn ? (nextMask & ~part) : (nextMask | part);
                        }
                    }
                    else
                    {
                        GUILayout.Space(colWidth);
                    }
                }
                GUILayout.EndHorizontal();
            }

            if (nextMask != mask)
            {
                group.ColliderMask = nextMask;
                changed = true;
            }

            GUILayout.Space(5f);

            // 5 Presets (2 rows aligned to the exact same 3 columns)
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Loc.T("col.preset.lowerBody", "Lower Body"), _theme.MiniButtonStyle, GUILayout.Width(colWidth), GUILayout.ExpandWidth(false), GUILayout.Height(21f)))
            {
                group.ColliderMask = BodyColliderPartMask.LowerBodyPreset;
                changed = true;
            }
            GUILayout.Space(colGap);
            if (GUILayout.Button(Loc.T("col.preset.upperHead", "Upper Head"), _theme.MiniButtonStyle, GUILayout.Width(colWidth), GUILayout.ExpandWidth(false), GUILayout.Height(21f)))
            {
                group.ColliderMask = BodyColliderPartMask.UpperHeadPreset;
                changed = true;
            }
            GUILayout.Space(colGap);
            if (GUILayout.Button(Loc.T("col.preset.armsHands", "Arms + Hands"), _theme.MiniButtonStyle, GUILayout.Width(colWidth), GUILayout.ExpandWidth(false), GUILayout.Height(21f)))
            {
                group.ColliderMask = BodyColliderPartMask.ArmsHandsPreset;
                changed = true;
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Loc.T("col.preset.fullBody", "Full Body"), _theme.MiniButtonStyle, GUILayout.Width(colWidth), GUILayout.ExpandWidth(false), GUILayout.Height(21f)))
            {
                group.ColliderMask = BodyColliderPartMask.FullBodyPreset;
                changed = true;
            }
            GUILayout.Space(colGap);
            if (GUILayout.Button(Loc.T("col.preset.clear", "Clear"), _theme.MiniButtonStyle, GUILayout.Width(colWidth), GUILayout.ExpandWidth(false), GUILayout.Height(21f)))
            {
                group.ColliderMask = BodyColliderPartMask.None;
                changed = true;
            }
            GUILayout.Space(colGap);
            GUILayout.Space(colWidth);
            GUILayout.EndHorizontal();

            GUILayout.Space(5f);

            // Hand / Forearm Outer Push (L2)
            GUIStyle outerStyle = group.UseHandArmOuterPusher ? _theme.PartToggleOnStyle : _theme.PartToggleOffStyle;
            string outerLabel = Loc.F("col.outerPush", "Hand / Forearm Outer Push (L2): {0}", group.UseHandArmOuterPusher ? "ON" : "OFF");
            if (GUILayout.Button(outerLabel, outerStyle, GUILayout.Width(leftAvailWidth), GUILayout.ExpandWidth(false), GUILayout.Height(23f)))
            {
                group.UseHandArmOuterPusher = !group.UseHandArmOuterPusher;
                changed = true;
            }

            // ボタン ON かつ実際に無効な場合だけ 1 行ヒントを表示（ボタン自体は事前設定のため常に押下可能）。
            var outerPushReason = SkirtUiStepperLogic.EvaluateOuterPushInactiveReason(
                group.UseHandArmOuterPusher,
                cfg.EnableSurfaceDeform,
                group.EnableSurfaceDeform,
                group.ColliderMask,
                col.DisabledParts);
            if (outerPushReason == SkirtUiStepperLogic.OuterPushInactiveReason.SurfaceDeformOff)
            {
                GUILayout.Label(Loc.T("col.outerPushInactiveL2", "Inactive: Surface Deform (L2) is OFF"), _theme.SmallDangerStyle);
            }
            else if (outerPushReason == SkirtUiStepperLogic.OuterPushInactiveReason.OuterPusherCollidersOff)
            {
                GUILayout.Label(Loc.T("col.outerPushInactiveParts", "Inactive: Forearm/Hand colliders are OFF"), _theme.SmallDangerStyle);
            }

            GUILayout.EndVertical();

            GUILayout.Space(8f);

            // Right column (~192px): Display-only T-Pose color wireframe preview
            GUILayout.BeginVertical(GUILayout.Width(192f));
            int onCount = CountActiveParts(group.ColliderMask);
            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("col.tposeWire", "T-Pose Wire"), _theme.BoldLabelStyle, GUILayout.ExpandWidth(true));
            GUILayout.Label(Loc.F("col.onCount", "{0} / 23 ON", onCount), _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();

            GUILayout.Space(2f);
            Texture2D previewTex = _colliderPreview.GetTexture(group.ColliderMask, col.DisabledParts, _theme.IsLight);
            Rect texRect = GUILayoutUtility.GetRect(
                ColliderPreviewTexture.TexWidth,
                ColliderPreviewTexture.TexHeight,
                GUILayout.Width(ColliderPreviewTexture.TexWidth),
                GUILayout.Height(ColliderPreviewTexture.TexHeight));
            if (previewTex != null)
            {
                GUI.DrawTexture(texRect, previewTex, ScaleMode.ScaleToFit);
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label("R", _theme.SmallMutedStyle, GUILayout.Width(16f));
            GUILayout.FlexibleSpace();
            GUILayout.Label(Loc.T("col.tposeLegend", "Solid=ON · Dim=OFF"), _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
            GUILayout.FlexibleSpace();
            GUILayout.Label("L", _theme.SmallMutedStyle, GUILayout.Width(14f));
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();

            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
        }

        private bool DrawGlobalColliderAccordion(CharacterColliderConfig col, CharacterColliderConfig colBase)
        {
            bool c = false;
            GUILayout.BeginVertical(_theme.SubCardStyle);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button((_colGlobalExpanded ? "▼ " : "▶ ") + Loc.T("col.global", "Global"), _theme.AccordionHeaderStyle, GUILayout.ExpandWidth(true)))
            {
                _colGlobalExpanded = !_colGlobalExpanded;
            }

            if (GUILayout.Button("C", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f)))
            {
                _globalColliderClipboard = new GlobalColliderClipboard
                {
                    GlobalRadiusScale = col.GlobalRadiusScale,
                    GlobalRadiusOffset = col.GlobalRadiusOffset,
                    GlobalLengthScale = col.GlobalLengthScale,
                    ColliderFriction = col.ColliderFriction
                };
                _statusMessage = Loc.T("status.colGlobalCopied", "Copied Global collider tuning.");
            }

            bool canPaste = _globalColliderClipboard != null;
            GUI.enabled = canPaste;
            if (GUILayout.Button("P", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f)) && canPaste)
            {
                col.GlobalRadiusScale = _globalColliderClipboard.GlobalRadiusScale;
                col.GlobalRadiusOffset = _globalColliderClipboard.GlobalRadiusOffset;
                col.GlobalLengthScale = _globalColliderClipboard.GlobalLengthScale;
                col.ColliderFriction = _globalColliderClipboard.ColliderFriction;
                _numericBuffers.Clear();
                c = true;
                _statusMessage = Loc.T("status.colGlobalPasted", "Pasted Global collider tuning.");
            }
            GUI.enabled = true;

            if (GUILayout.Button("R", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f)))
            {
                col.GlobalRadiusScale = colBase.GlobalRadiusScale;
                col.GlobalRadiusOffset = colBase.GlobalRadiusOffset;
                col.GlobalLengthScale = colBase.GlobalLengthScale;
                col.ColliderFriction = colBase.ColliderFriction;
                _numericBuffers.Clear();
                c = true;
                _statusMessage = Loc.T("status.colGlobalReset", "Reset Global collider tuning.");
            }
            GUILayout.EndHorizontal();

            if (_colGlobalExpanded)
            {
                GUILayout.Space(2f);
                c |= DrawFloatSlider(Loc.T("col.radiusScale", "Radius Scale"), ref col.GlobalRadiusScale, 0.5f, 2.0f, colBase.GlobalRadiusScale, "colGlobRS", labelWidth: 120f);
                c |= DrawFloatSlider(Loc.T("col.radiusOffset", "Radius Offset"), ref col.GlobalRadiusOffset, -0.05f, 0.05f, colBase.GlobalRadiusOffset, "colGlobRO", labelWidth: 120f);
                c |= DrawFloatSlider(Loc.T("col.lengthScale", "Length Scale"), ref col.GlobalLengthScale, 0.2f, 1.8f, colBase.GlobalLengthScale, "colGlobLS", labelWidth: 120f);
                c |= DrawFloatSlider(Loc.T("col.friction", "Friction"), ref col.ColliderFriction, 0f, 1f, colBase.ColliderFriction, "colGlobFric", labelWidth: 120f);

                // Floor master mute row
                GUILayout.BeginHorizontal();
                GUILayout.Label(Loc.T("col.floorCollider", "Floor Collider"), _theme.LabelStyle, GUILayout.ExpandWidth(true));
                c |= DrawMasterMuteButton(col, BodyColliderPartMask.Floor, Loc.T("col.mute", "Mute"), 56f);
                GUILayout.EndHorizontal();
            }

            GUILayout.EndVertical();
            return c;
        }

        private bool DrawColliderPartAccordion(
            string partKey,
            string partLabel,
            ref ColliderPartTuning tuning,
            ColliderPartTuning baseline,
            BodyColliderPartMask partA,
            BodyColliderPartMask partB,
            bool hasLength,
            float minRadiusScale,
            float maxRadiusScale,
            CharacterColliderConfig col)
        {
            if (tuning == null) tuning = new ColliderPartTuning();
            if (baseline == null) baseline = new ColliderPartTuning();

            if (!_colPartExpanded.TryGetValue(partKey, out bool expanded))
            {
                expanded = false;
            }

            bool c = false;
            bool isPair = partB != BodyColliderPartMask.None;

            GUILayout.BeginVertical(_theme.SubCardStyle);

            // Header row: ▶/▼ PartLabel + [Mute] (or [Mute L] [Mute R]) + [C][P][R]
            GUILayout.BeginHorizontal();
            if (GUILayout.Button((expanded ? "▼ " : "▶ ") + partLabel, _theme.AccordionHeaderStyle, GUILayout.ExpandWidth(true)))
            {
                expanded = !expanded;
                _colPartExpanded[partKey] = expanded;
            }

            if (isPair)
            {
                c |= DrawMasterMuteButton(col, partA, Loc.T("col.muteL", "Mute L"), 66f);
                c |= DrawMasterMuteButton(col, partB, Loc.T("col.muteR", "Mute R"), 66f);
            }
            else
            {
                c |= DrawMasterMuteButton(col, partA, Loc.T("col.mute", "Mute"), 56f);
            }

            GUILayout.Space(3f);

            if (GUILayout.Button("C", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f)))
            {
                _partTuningClipboard = tuning.Clone();
                _statusMessage = Loc.F("status.colPartCopied", "Copied {0} collider tuning.", partLabel);
            }

            bool canPaste = _partTuningClipboard != null;
            GUI.enabled = canPaste;
            if (GUILayout.Button("P", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f)) && canPaste)
            {
                tuning.RadiusScale = Mathf.Clamp(_partTuningClipboard.RadiusScale, minRadiusScale, maxRadiusScale);
                tuning.RadiusOffset = _partTuningClipboard.RadiusOffset;
                if (hasLength) tuning.LengthScale = _partTuningClipboard.LengthScale;
                tuning.PositionOffset = _partTuningClipboard.PositionOffset != null
                    ? _partTuningClipboard.PositionOffset.Clone()
                    : new Vector3Dto(0f, 0f, 0f);
                _numericBuffers.Clear();
                c = true;
                _statusMessage = Loc.F("status.colPartPasted", "Pasted collider tuning to {0}.", partLabel);
            }
            GUI.enabled = true;

            if (GUILayout.Button("R", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f)))
            {
                tuning.RadiusScale = baseline.RadiusScale;
                tuning.RadiusOffset = baseline.RadiusOffset;
                tuning.LengthScale = baseline.LengthScale;
                tuning.PositionOffset = baseline.PositionOffset != null
                    ? baseline.PositionOffset.Clone()
                    : new Vector3Dto(0f, 0f, 0f);
                _numericBuffers.Clear();
                c = true;
                _statusMessage = Loc.F("status.colPartReset", "Reset {0} collider tuning.", partLabel);
            }
            GUILayout.EndHorizontal();

            if (expanded)
            {
                GUILayout.Space(2f);
                if (tuning.PositionOffset == null) tuning.PositionOffset = new Vector3Dto(0f, 0f, 0f);

                c |= DrawFloatSlider(Loc.T("col.radiusScale", "Radius Scale"), ref tuning.RadiusScale, minRadiusScale, maxRadiusScale, baseline.RadiusScale, $"colRS_{partKey}", labelWidth: 120f);
                if (hasLength)
                {
                    c |= DrawFloatSlider(Loc.T("col.lengthScale", "Length Scale"), ref tuning.LengthScale, 0.0f, 1.8f, baseline.LengthScale, $"colLS_{partKey}", labelWidth: 120f);
                }
                c |= DrawFloatSlider(Loc.T("col.radiusOffset", "Radius Offset"), ref tuning.RadiusOffset, -0.05f, 0.05f, baseline.RadiusOffset, $"colRO_{partKey}", labelWidth: 120f);
                c |= DrawFloatSlider(Loc.T("col.offsetX", "Offset X"), ref tuning.PositionOffset.X, -0.15f, 0.15f, 0f, $"colOffX_{partKey}", labelWidth: 120f);
                c |= DrawFloatSlider(Loc.T("col.offsetY", "Offset Y"), ref tuning.PositionOffset.Y, -0.15f, 0.15f, 0f, $"colOffY_{partKey}", labelWidth: 120f);
                c |= DrawFloatSlider(Loc.T("col.offsetZ", "Offset Z"), ref tuning.PositionOffset.Z, -0.15f, 0.15f, 0f, $"colOffZ_{partKey}", labelWidth: 120f);
            }

            GUILayout.EndVertical();
            return c;
        }

        private bool DrawMasterMuteButton(CharacterColliderConfig col, BodyColliderPartMask bit, string label, float width)
        {
            bool muted = (col.DisabledParts & bit) != 0;
            GUIStyle style = muted ? _theme.MuteActiveStyle : _theme.MuteInactiveStyle;
            if (GUILayout.Button(label, style, GUILayout.Width(width), GUILayout.Height(19f)))
            {
                col.DisabledParts = muted ? (col.DisabledParts & ~bit) : (col.DisabledParts | bit);
                return true;
            }
            return false;
        }

        private static string GetColliderPartDisplayName(BodyColliderPartMask part)
        {
            switch (part)
            {
                case BodyColliderPartMask.Head: return Loc.T("col.part.head", "Head");
                case BodyColliderPartMask.Neck: return Loc.T("col.part.neck", "Neck");
                case BodyColliderPartMask.Chest: return Loc.T("col.part.chest", "Chest");
                case BodyColliderPartMask.BustL: return Loc.T("col.part.bustL", "BustL");
                case BodyColliderPartMask.BustR: return Loc.T("col.part.bustR", "BustR");
                case BodyColliderPartMask.ShoulderL: return Loc.T("col.part.shoulderL", "ShoulderL");
                case BodyColliderPartMask.ShoulderR: return Loc.T("col.part.shoulderR", "ShoulderR");
                case BodyColliderPartMask.UpperArmL: return Loc.T("col.part.upperArmL", "UpperArmL");
                case BodyColliderPartMask.UpperArmR: return Loc.T("col.part.upperArmR", "UpperArmR");
                case BodyColliderPartMask.ForearmL: return Loc.T("col.part.forearmL", "ForearmL");
                case BodyColliderPartMask.ForearmR: return Loc.T("col.part.forearmR", "ForearmR");
                case BodyColliderPartMask.HandL: return Loc.T("col.part.handL", "HandL");
                case BodyColliderPartMask.HandR: return Loc.T("col.part.handR", "HandR");
                case BodyColliderPartMask.UpperWaist: return Loc.T("col.part.upperWaist", "UpperWaist");
                case BodyColliderPartMask.Waist: return Loc.T("col.part.waist", "Waist");
                case BodyColliderPartMask.Pelvis: return Loc.T("col.part.pelvis", "Pelvis");
                case BodyColliderPartMask.ButtL: return Loc.T("col.part.buttL", "ButtL");
                case BodyColliderPartMask.ButtR: return Loc.T("col.part.buttR", "ButtR");
                case BodyColliderPartMask.ThighL: return Loc.T("col.part.thighL", "ThighL");
                case BodyColliderPartMask.ThighR: return Loc.T("col.part.thighR", "ThighR");
                case BodyColliderPartMask.CalfL: return Loc.T("col.part.calfL", "CalfL");
                case BodyColliderPartMask.CalfR: return Loc.T("col.part.calfR", "CalfR");
                case BodyColliderPartMask.Floor: return Loc.T("col.part.floor", "Floor");
                default: return part.ToString();
            }
        }

        private static int CountActiveParts(BodyColliderPartMask mask)
        {
            int count = 0;
            for (int i = 0; i < ColliderGridOrder.Length; i++)
            {
                if ((mask & ColliderGridOrder[i]) != 0) count++;
            }
            return count;
        }
    }
}
