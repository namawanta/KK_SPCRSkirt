using System;
using SPCR;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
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
            _activeWindowTag = "col";
            try
            {
                var target = ResolveAndSyncTarget();
                DrawCollidersWindowHeader(target);

                if (target == null)
                {
                    GUILayout.BeginVertical(_theme.CardStyle, GUILayout.ExpandHeight(true));
                    GUILayout.Label("No character target.", _theme.MutedLabelStyle);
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
                GUILayout.Label("Wheel on slider: Change (Shift:fine / Ctrl:coarse)", _theme.SmallMutedStyle, GUILayout.ExpandWidth(true));
                if (GUILayout.Button("Refit Colliders", _theme.PrimaryButtonStyle, GUILayout.Width(108f), GUILayout.Height(21f)))
                {
                    target.RefitBodyCollidersNow();
                    _statusMessage = "Refit Body & Head Colliders executed.";
                }
                GUILayout.EndHorizontal();

                GUILayout.Space(4f);

                float prevScrollY = BeginSliderScrollPane(_collidersScrollGuard, alwaysShowVertical: true);

                // Section 1: Group Colliders [groupId] (Left 3-col toggles + Right T-Pose preview)
                DrawGroupCollidersSection(cfg, ref changed);

                // Section 2: Colliders [Character Global] (Global + 14-part accordions + Mute + CPR)
                DrawSectionCard("Colliders", "Colliders [Character Global]", cfg, baseline, CopySection_Colliders, () =>
                {
                    bool c = false;
                    var col = cfg.Colliders ?? (cfg.Colliders = new CharacterColliderConfig());
                    var colBase = baseline.Colliders ?? new CharacterColliderConfig();

                    c |= DrawGlobalColliderAccordion(col, colBase);

                    c |= DrawColliderPartAccordion("Head", ref col.Head, colBase.Head, BodyColliderPartMask.Head, BodyColliderPartMask.None, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                    c |= DrawColliderPartAccordion("Neck", ref col.Neck, colBase.Neck, BodyColliderPartMask.Neck, BodyColliderPartMask.None, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                    c |= DrawColliderPartAccordion("Chest", ref col.Chest, colBase.Chest, BodyColliderPartMask.Chest, BodyColliderPartMask.None, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                    c |= DrawColliderPartAccordion("Bust", ref col.Bust, colBase.Bust, BodyColliderPartMask.BustL, BodyColliderPartMask.BustR, hasLength: false, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                    c |= DrawColliderPartAccordion("Shoulder", ref col.Shoulder, colBase.Shoulder, BodyColliderPartMask.ShoulderL, BodyColliderPartMask.ShoulderR, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                    c |= DrawColliderPartAccordion("UpperArm", ref col.UpperArm, colBase.UpperArm, BodyColliderPartMask.UpperArmL, BodyColliderPartMask.UpperArmR, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                    c |= DrawColliderPartAccordion("Forearm", ref col.Forearm, colBase.Forearm, BodyColliderPartMask.ForearmL, BodyColliderPartMask.ForearmR, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                    c |= DrawColliderPartAccordion("Hand", ref col.Hand, colBase.Hand, BodyColliderPartMask.HandL, BodyColliderPartMask.HandR, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                    c |= DrawColliderPartAccordion("UpperWaist", ref col.UpperWaist, colBase.UpperWaist, BodyColliderPartMask.UpperWaist, BodyColliderPartMask.None, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                    c |= DrawColliderPartAccordion("Waist", ref col.Waist, colBase.Waist, BodyColliderPartMask.Waist, BodyColliderPartMask.None, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                    c |= DrawColliderPartAccordion("Pelvis", ref col.Pelvis, colBase.Pelvis, BodyColliderPartMask.Pelvis, BodyColliderPartMask.None, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                    c |= DrawColliderPartAccordion("Butt", ref col.Butt, colBase.Butt, BodyColliderPartMask.ButtL, BodyColliderPartMask.ButtR, hasLength: false, minRadiusScale: 0.5f, maxRadiusScale: 3.0f, col: col);
                    c |= DrawColliderPartAccordion("Thigh", ref col.Thigh, colBase.Thigh, BodyColliderPartMask.ThighL, BodyColliderPartMask.ThighR, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);
                    c |= DrawColliderPartAccordion("Calf", ref col.Calf, colBase.Calf, BodyColliderPartMask.CalfL, BodyColliderPartMask.CalfR, hasLength: true, minRadiusScale: 0.4f, maxRadiusScale: 2.0f, col: col);

                    return c;
                }, ref changed, ref rebuildNeeded);

                // Section 3: Surface Force [Character Global]
                DrawSectionCard("ColliderBridge", "Surface Force [Character Global]", cfg, baseline, CopySection_ColliderBridge, () =>
                {
                    bool c = false;
                    var col = cfg.Colliders ?? (cfg.Colliders = new CharacterColliderConfig());
                    var colBase = baseline.Colliders ?? new CharacterColliderConfig();

                    GUILayout.BeginHorizontal();
                    GUILayout.Label("Surface Force", _theme.LabelStyle, GUILayout.Width(130f));
                    if (GUILayout.Button("Off", col.SurfaceColliderForce == SPCRJointDynamicsCollider.ColliderForce.Off ? _theme.SegActiveStyle : _theme.SegInactiveStyle)) { col.SurfaceColliderForce = SPCRJointDynamicsCollider.ColliderForce.Off; c = true; }
                    if (GUILayout.Button("Push", col.SurfaceColliderForce == SPCRJointDynamicsCollider.ColliderForce.Push ? _theme.SegActiveStyle : _theme.SegInactiveStyle)) { col.SurfaceColliderForce = SPCRJointDynamicsCollider.ColliderForce.Push; c = true; }
                    if (GUILayout.Button("Pull", col.SurfaceColliderForce == SPCRJointDynamicsCollider.ColliderForce.Pull ? _theme.SegActiveStyle : _theme.SegInactiveStyle)) { col.SurfaceColliderForce = SPCRJointDynamicsCollider.ColliderForce.Pull; c = true; }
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

        private void DrawCollidersWindowHeader(SpcrSkirtCharaController target)
        {
            GUILayout.BeginHorizontal(_theme.CompactHeaderStyle);
            GUILayout.Label("Colliders", _theme.AppTitleStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(4f);
            GUILayout.Label("v" + SpcrSkirtPlugin.Version, _theme.VersionStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(6f);

            string badgeText = target != null
                ? $"Target: {GetCharaDisplayName(target)} · Group: {_selectedGroupId}"
                : "No Target";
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
            GUILayout.Label($"Group Colliders [{_selectedGroupId}]", _theme.SectionTitleStyle);
            GUILayout.Space(3f);
            _theme.DrawDivider();
            GUILayout.Space(4f);

            if (group == null)
            {
                GUILayout.Label("Selected group was not found.", _theme.MutedLabelStyle);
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
                        string btnLabel = isMuted
                            ? (isOn ? part.ToString() + "* (M)" : part.ToString() + " (M)")
                            : part.ToString();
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
            if (GUILayout.Button("Lower Body", _theme.MiniButtonStyle, GUILayout.Width(colWidth), GUILayout.ExpandWidth(false), GUILayout.Height(21f)))
            {
                group.ColliderMask = BodyColliderPartMask.LowerBodyPreset;
                changed = true;
            }
            GUILayout.Space(colGap);
            if (GUILayout.Button("Upper Head", _theme.MiniButtonStyle, GUILayout.Width(colWidth), GUILayout.ExpandWidth(false), GUILayout.Height(21f)))
            {
                group.ColliderMask = BodyColliderPartMask.UpperHeadPreset;
                changed = true;
            }
            GUILayout.Space(colGap);
            if (GUILayout.Button("Arms + Hands", _theme.MiniButtonStyle, GUILayout.Width(colWidth), GUILayout.ExpandWidth(false), GUILayout.Height(21f)))
            {
                group.ColliderMask = BodyColliderPartMask.ArmsHandsPreset;
                changed = true;
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Full Body", _theme.MiniButtonStyle, GUILayout.Width(colWidth), GUILayout.ExpandWidth(false), GUILayout.Height(21f)))
            {
                group.ColliderMask = BodyColliderPartMask.FullBodyPreset;
                changed = true;
            }
            GUILayout.Space(colGap);
            if (GUILayout.Button("Clear", _theme.MiniButtonStyle, GUILayout.Width(colWidth), GUILayout.ExpandWidth(false), GUILayout.Height(21f)))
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
            string outerLabel = "Hand / Forearm Outer Push (L2): " + (group.UseHandArmOuterPusher ? "ON" : "OFF");
            if (GUILayout.Button(outerLabel, outerStyle, GUILayout.Width(leftAvailWidth), GUILayout.ExpandWidth(false), GUILayout.Height(23f)))
            {
                group.UseHandArmOuterPusher = !group.UseHandArmOuterPusher;
                changed = true;
            }

            GUILayout.EndVertical();

            GUILayout.Space(8f);

            // Right column (~192px): Display-only T-Pose color wireframe preview
            GUILayout.BeginVertical(GUILayout.Width(192f));
            int onCount = CountActiveParts(group.ColliderMask);
            GUILayout.BeginHorizontal();
            GUILayout.Label("T-Pose Wire", _theme.BoldLabelStyle, GUILayout.ExpandWidth(true));
            GUILayout.Label($"{onCount} / 23 ON", _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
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
            GUILayout.Label("Solid=ON · Dim=OFF", _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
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
            if (GUILayout.Button((_colGlobalExpanded ? "▼ " : "▶ ") + "Global", _theme.AccordionHeaderStyle, GUILayout.ExpandWidth(true)))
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
                _statusMessage = "Copied Global collider tuning.";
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
                _statusMessage = "Pasted Global collider tuning.";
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
                _statusMessage = "Reset Global collider tuning.";
            }
            GUILayout.EndHorizontal();

            if (_colGlobalExpanded)
            {
                GUILayout.Space(2f);
                c |= DrawFloatSlider("Radius Scale", ref col.GlobalRadiusScale, 0.5f, 2.0f, colBase.GlobalRadiusScale, "colGlobRS", labelWidth: 120f);
                c |= DrawFloatSlider("Radius Offset", ref col.GlobalRadiusOffset, -0.05f, 0.05f, colBase.GlobalRadiusOffset, "colGlobRO", labelWidth: 120f);
                c |= DrawFloatSlider("Length Scale", ref col.GlobalLengthScale, 0.2f, 1.8f, colBase.GlobalLengthScale, "colGlobLS", labelWidth: 120f);
                c |= DrawFloatSlider("Friction", ref col.ColliderFriction, 0f, 1f, colBase.ColliderFriction, "colGlobFric", labelWidth: 120f);

                // Floor master mute row
                GUILayout.BeginHorizontal();
                GUILayout.Label("Floor Collider", _theme.LabelStyle, GUILayout.ExpandWidth(true));
                c |= DrawMasterMuteButton(col, BodyColliderPartMask.Floor, "Mute");
                GUILayout.EndHorizontal();
            }

            GUILayout.EndVertical();
            return c;
        }

        private bool DrawColliderPartAccordion(
            string partName,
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

            if (!_colPartExpanded.TryGetValue(partName, out bool expanded))
            {
                expanded = false;
            }

            bool c = false;
            bool isPair = partB != BodyColliderPartMask.None;

            GUILayout.BeginVertical(_theme.SubCardStyle);

            // Header row: ▶/▼ PartName + [Mute] (or [Mute L] [Mute R]) + [C][P][R]
            GUILayout.BeginHorizontal();
            if (GUILayout.Button((expanded ? "▼ " : "▶ ") + partName, _theme.AccordionHeaderStyle, GUILayout.ExpandWidth(true)))
            {
                expanded = !expanded;
                _colPartExpanded[partName] = expanded;
            }

            if (isPair)
            {
                c |= DrawMasterMuteButton(col, partA, "Mute L");
                c |= DrawMasterMuteButton(col, partB, "Mute R");
            }
            else
            {
                c |= DrawMasterMuteButton(col, partA, "Mute");
            }

            GUILayout.Space(3f);

            if (GUILayout.Button("C", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f)))
            {
                _partTuningClipboard = tuning.Clone();
                _statusMessage = $"Copied {partName} collider tuning.";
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
                _statusMessage = $"Pasted collider tuning to {partName}.";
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
                _statusMessage = $"Reset {partName} collider tuning.";
            }
            GUILayout.EndHorizontal();

            if (expanded)
            {
                GUILayout.Space(2f);
                if (tuning.PositionOffset == null) tuning.PositionOffset = new Vector3Dto(0f, 0f, 0f);

                c |= DrawFloatSlider("Radius Scale", ref tuning.RadiusScale, minRadiusScale, maxRadiusScale, baseline.RadiusScale, $"colRS_{partName}", labelWidth: 120f);
                if (hasLength)
                {
                    c |= DrawFloatSlider("Length Scale", ref tuning.LengthScale, 0.0f, 1.8f, baseline.LengthScale, $"colLS_{partName}", labelWidth: 120f);
                }
                c |= DrawFloatSlider("Radius Offset", ref tuning.RadiusOffset, -0.05f, 0.05f, baseline.RadiusOffset, $"colRO_{partName}", labelWidth: 120f);
                c |= DrawFloatSlider("Offset X", ref tuning.PositionOffset.X, -0.15f, 0.15f, 0f, $"colOffX_{partName}", labelWidth: 120f);
                c |= DrawFloatSlider("Offset Y", ref tuning.PositionOffset.Y, -0.15f, 0.15f, 0f, $"colOffY_{partName}", labelWidth: 120f);
                c |= DrawFloatSlider("Offset Z", ref tuning.PositionOffset.Z, -0.15f, 0.15f, 0f, $"colOffZ_{partName}", labelWidth: 120f);
            }

            GUILayout.EndVertical();
            return c;
        }

        private bool DrawMasterMuteButton(CharacterColliderConfig col, BodyColliderPartMask bit, string label)
        {
            bool muted = (col.DisabledParts & bit) != 0;
            GUIStyle style = muted ? _theme.MuteActiveStyle : _theme.MuteInactiveStyle;
            float w = label.Length > 4 ? 50f : 44f;
            if (GUILayout.Button(label, style, GUILayout.Width(w), GUILayout.Height(19f)))
            {
                col.DisabledParts = muted ? (col.DisabledParts & ~bit) : (col.DisabledParts | bit);
                return true;
            }
            return false;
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
