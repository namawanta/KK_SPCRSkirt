using System;
using System.Collections.Generic;
using System.Text;
using SPCRSkirt.Compat;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Timeline;
using UnityEngine;

namespace SPCRSkirt.UI
{
    public partial class SpcrSkirtGui
    {
        private void DrawRightPane(SpcrSkirtCharaController target, SPCRSkirtConfig cfg)
        {
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

            // Top 1-row bar: Wheel hint + Settle / Warp / Reset / Rebuild
            GUILayout.BeginHorizontal(_theme.HintBarStyle);
            GUILayout.Label("Wheel on slider: Change (Shift:fine / Ctrl:coarse)", _theme.SmallMutedStyle, GUILayout.ExpandWidth(true));
            if (GUILayout.Button("Settle", _theme.ButtonStyle, GUILayout.Width(54f), GUILayout.Height(21f))) target.SettleAll();
            if (GUILayout.Button("Warp", _theme.ButtonStyle, GUILayout.Width(48f), GUILayout.Height(21f))) target.WarpAll();
            if (GUILayout.Button("Reset", _theme.ButtonStyle, GUILayout.Width(50f), GUILayout.Height(21f))) target.ResetAllPhysics();
            if (GUILayout.Button("Rebuild", _theme.PrimaryButtonStyle, GUILayout.Width(64f), GUILayout.Height(21f))) target.RebuildNow();
            GUILayout.EndHorizontal();

            // 3-tab segment bar: Basic | Advanced | Settings
            MainTab prevTab = _currentTab;
            GUILayout.BeginHorizontal(_theme.TabContainerStyle);
            if (GUILayout.Button("Basic", _currentTab == MainTab.Basic ? _theme.TabActiveStyle : _theme.TabInactiveStyle)) _currentTab = MainTab.Basic;
            if (GUILayout.Button("Advanced", _currentTab == MainTab.Advanced ? _theme.TabActiveStyle : _theme.TabInactiveStyle)) _currentTab = MainTab.Advanced;
            if (GUILayout.Button("Settings", _currentTab == MainTab.Settings ? _theme.TabActiveStyle : _theme.TabInactiveStyle)) _currentTab = MainTab.Settings;
            GUILayout.EndHorizontal();
            if (_currentTab != prevTab)
            {
                _numericBuffers.Clear();
                _confirmingPresetDelete = false;
                _dropdown.Close();
            }

            GUILayout.Space(4f);

            float prevScrollY = BeginSliderScrollPane(_mainRightScrollGuard, alwaysShowVertical: true);
            switch (_currentTab)
            {
                case MainTab.Basic:
                    DrawBasicTab(target, cfg);
                    break;
                case MainTab.Advanced:
                    DrawAdvancedTab(target, cfg);
                    break;
                case MainTab.Settings:
                    DrawSettingsTab(target, cfg);
                    break;
            }
            EndSliderScrollPane(_mainRightScrollGuard, prevScrollY);

            GUILayout.EndVertical();
        }

        private void DrawBasicTab(SpcrSkirtCharaController target, SPCRSkirtConfig cfg)
        {
            string groupId = _selectedGroupId;
            string groupTag = $"[{groupId}]";
            var physics = GetDisplayPhysicsForGroup(cfg, groupId, out bool isScratch);
            if (physics == null) return;

            var baseline = GetPhysicsBaseline(physics);
            bool changed = false;
            bool unusedRebuild = false;

            DrawSectionCard("CorePhysics", $"Core Physics {groupTag}", physics, baseline, CopySection_CorePhysics, () =>
            {
                bool c = false;
                c |= DrawIntSlider("SubSteps", ref physics.SubSteps, 1, 8, baseline.SubSteps);
                c |= DrawIntSlider("Relaxation", ref physics.Relaxation, 1, 8, baseline.Relaxation);
                c |= DrawCurveEndpoints("Hardness (Root->Tip)", physics.HardnessCurve, baseline.HardnessCurve, 0f, 30f);
                c |= DrawCurveEndpoints("Resistance (Root->Tip)", physics.ResistanceCurve, baseline.ResistanceCurve, 0f, 20f);
                c |= DrawFloatSlider("Gravity Y", ref physics.Gravity.Y, -25f, 25f, baseline.Gravity.Y);
                c |= DrawFloatSlider("All Shrink (Flare Lim)", ref physics.AllShrink, 0f, 1.5f, baseline.AllShrink, null,
                    SpcrSkirtTimeline.ParamPhysAllShrink, -1, groupId);
                c |= DrawFloatSlider("All Stretch (Volume)", ref physics.AllStretch, 0f, 1.5f, baseline.AllStretch, null,
                    SpcrSkirtTimeline.ParamPhysAllStretch, -1, groupId);
                c |= DrawFloatSlider("Point Radius", ref physics.PointRadius, 0f, 0.05f, baseline.PointRadius);
                c |= DrawToggle("Surface Collision (Pushout)", ref physics.IsEnableSurfaceCollision, baseline.IsEnableSurfaceCollision);

                GUILayout.BeginHorizontal();
                GUILayout.Label("Loop Mode", _theme.LabelStyle, GUILayout.Width(148f));
                if (GUILayout.Button("Auto", physics.LoopMode == SkirtLoopMode.Auto ? _theme.SegActiveStyle : _theme.SegInactiveStyle)) { physics.LoopMode = SkirtLoopMode.Auto; c = true; }
                if (GUILayout.Button("Loop", physics.LoopMode == SkirtLoopMode.ForceLoop ? _theme.SegActiveStyle : _theme.SegInactiveStyle)) { physics.LoopMode = SkirtLoopMode.ForceLoop; c = true; }
                if (GUILayout.Button("Open", physics.LoopMode == SkirtLoopMode.ForceOpen ? _theme.SegActiveStyle : _theme.SegInactiveStyle)) { physics.LoopMode = SkirtLoopMode.ForceOpen; c = true; }
                if (GUILayout.Button("R", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f))) { physics.LoopMode = baseline.LoopMode; c = true; }
                GUILayout.EndHorizontal();

                c |= DrawToggle("Angle Limit (Prevent Flip)", ref physics.UseLimitAngles, baseline.UseLimitAngles);
                if (physics.UseLimitAngles)
                {
                    c |= DrawIntSlider("  Limit Angle (deg)", ref physics.LimitAngle, 45, 160, baseline.LimitAngle);
                }

                c |= DrawToggle("Auto Settle on Init", ref physics.AutoSettleOnInit, baseline.AutoSettleOnInit);
                c |= DrawToggle("Auto Settle on Pose Snap", ref physics.AutoSettleOnPoseSnap, baseline.AutoSettleOnPoseSnap);
                return c;
            }, ref changed, ref unusedRebuild);

            DrawSectionCard("Wind", $"Wind {groupTag}", physics, baseline, CopySection_Wind, () =>
            {
                bool c = false;
                c |= DrawFloatSlider("Wind X", ref physics.WindForce.X, -20f, 20f, baseline.WindForce.X);
                c |= DrawFloatSlider("Wind Y", ref physics.WindForce.Y, -20f, 20f, baseline.WindForce.Y);
                c |= DrawFloatSlider("Wind Z", ref physics.WindForce.Z, -20f, 20f, baseline.WindForce.Z);
                DrawTimelineVectorRow(SpcrSkirtTimeline.ParamPhysWind, "Wind Force", -1, groupId);
                return c;
            }, ref changed, ref unusedRebuild);

            if (changed)
            {
                if (isScratch) CommitScratchPhysicsForGroup(cfg, groupId);
                target.ApplyParametersInPlace();
            }
        }

        private void DrawAdvancedTab(SpcrSkirtCharaController target, SPCRSkirtConfig cfg)
        {
            string groupId = _selectedGroupId;
            string groupTag = $"[{groupId}]";
            var physics = GetDisplayPhysicsForGroup(cfg, groupId, out bool isScratch);
            if (physics == null) return;

            var baseline = GetPhysicsBaseline(physics);
            bool changed = false;
            bool unusedRebuild = false;

            DrawSectionCard("SolverLimits", $"Solver & Limits {groupTag}", physics, baseline, CopySection_SolverLimits, () =>
            {
                bool c = false;
                c |= DrawIntSlider("Stabilization FPS", ref physics.StabilizationFrameRate, 30, 144, baseline.StabilizationFrameRate);
                c |= DrawIntSlider("Max Loop Count", ref physics.MaxLoopCount, 1, 6, baseline.MaxLoopCount);
                c |= DrawFloatSlider("Max DeltaTime", ref physics.MaxDeltaTime, 0.016f, 0.1f, baseline.MaxDeltaTime);
                c |= DrawFloatSlider("Animation BlendRatio", ref physics.BlendRatio, 0f, 1f, baseline.BlendRatio, null,
                    SpcrSkirtTimeline.ParamPhysBlendRatio, -1, groupId);
                c |= DrawFloatSlider("Root Slide Limit", ref physics.RootSlideLimit, -1f, 10f, baseline.RootSlideLimit);
                c |= DrawFloatSlider("Root Rotate Limit", ref physics.RootRotateLimit, -1f, 720f, baseline.RootRotateLimit);
                c |= DrawFloatSlider("Constraint Shrink Limit", ref physics.ConstraintShrinkLimit, -1f, 5f, baseline.ConstraintShrinkLimit);
                c |= DrawFloatSlider("Reset Delay (sec)", ref physics.ResetDelaySeconds, 0f, 2f, baseline.ResetDelaySeconds);
                c |= DrawFloatSlider("Gravity X", ref physics.Gravity.X, -20f, 20f, baseline.Gravity.X);
                c |= DrawFloatSlider("Gravity Z", ref physics.Gravity.Z, -20f, 20f, baseline.Gravity.Z);
                DrawTimelineVectorRow(SpcrSkirtTimeline.ParamPhysGravity, "Gravity", -1, groupId);
                c |= DrawToggle("Wind -> Anim Blend", ref physics.EnableWindForcePowerToAnimationBlendRatio, baseline.EnableWindForcePowerToAnimationBlendRatio);
                return c;
            }, ref changed, ref unusedRebuild);

            DrawSectionCard("Curves", $"Curves (Start -> End) {groupTag}", physics, baseline, CopySection_Curves, () =>
            {
                bool c = false;
                c |= DrawCurveEndpoints("Mass Scale", physics.MassScaleCurve, baseline.MassScaleCurve, 0.01f, 10f);
                c |= DrawCurveEndpoints("Gravity Scale", physics.GravityScaleCurve, baseline.GravityScaleCurve, 0f, 5f);
                c |= DrawCurveEndpoints("Wind Force Scale", physics.WindForceScaleCurve, baseline.WindForceScaleCurve, 0f, 5f);
                c |= DrawCurveEndpoints("Friction Curve", physics.FrictionCurve, baseline.FrictionCurve, 0f, 1f);
                c |= DrawCurveEndpoints("Slider Joint Length", physics.SliderJointLengthCurve, baseline.SliderJointLengthCurve, 0f, 0.2f);
                c |= DrawCurveEndpoints("All Shrink Scale", physics.AllShrinkScaleCurve, baseline.AllShrinkScaleCurve, 0f, 1.5f);
                c |= DrawCurveEndpoints("All Stretch Scale", physics.AllStretchScaleCurve, baseline.AllStretchScaleCurve, 0f, 1.5f);
                return c;
            }, ref changed, ref unusedRebuild);

            DrawSectionCard("Constraints", $"Constraints Compute & Individual {groupTag}", physics, baseline, CopySection_Constraints, () =>
            {
                bool c = false;
                c |= DrawToggle("Compute Structural Vertical", ref physics.IsComputeStructuralVertical, baseline.IsComputeStructuralVertical);
                c |= DrawToggle("Compute Structural Horizontal", ref physics.IsComputeStructuralHorizontal, baseline.IsComputeStructuralHorizontal);
                c |= DrawToggle("Compute Shear (Rigid Truss; OFF rec.)", ref physics.IsComputeShear, baseline.IsComputeShear);
                c |= DrawFloatSlider("Ring Anti-Twist (Stop Spin)", ref physics.RingAntiTwist, 0f, 1f, baseline.RingAntiTwist);
                c |= DrawToggle("Compute Bending Vertical", ref physics.IsComputeBendingVertical, baseline.IsComputeBendingVertical);
                c |= DrawToggle("Compute Bending Horizontal", ref physics.IsComputeBendingHorizontal, baseline.IsComputeBendingHorizontal);

                c |= DrawToggle("All->Struct Shrink V", ref physics.IsAllStructuralShrinkVertical, baseline.IsAllStructuralShrinkVertical);
                if (!physics.IsAllStructuralShrinkVertical) c |= DrawFloatSlider("  Struct Shrink V", ref physics.StructuralShrinkVertical, 0f, 1.5f, baseline.StructuralShrinkVertical);
                c |= DrawToggle("All->Struct Stretch V", ref physics.IsAllStructuralStretchVertical, baseline.IsAllStructuralStretchVertical);
                if (!physics.IsAllStructuralStretchVertical) c |= DrawFloatSlider("  Struct Stretch V", ref physics.StructuralStretchVertical, 0f, 1.5f, baseline.StructuralStretchVertical);

                c |= DrawToggle("All->Struct Shrink H", ref physics.IsAllStructuralShrinkHorizontal, baseline.IsAllStructuralShrinkHorizontal);
                if (!physics.IsAllStructuralShrinkHorizontal) c |= DrawFloatSlider("  Struct Shrink H", ref physics.StructuralShrinkHorizontal, 0f, 1.5f, baseline.StructuralShrinkHorizontal);
                c |= DrawToggle("All->Struct Stretch H", ref physics.IsAllStructuralStretchHorizontal, baseline.IsAllStructuralStretchHorizontal);
                if (!physics.IsAllStructuralStretchHorizontal) c |= DrawFloatSlider("  Struct Stretch H", ref physics.StructuralStretchHorizontal, 0f, 1.5f, baseline.StructuralStretchHorizontal);

                c |= DrawToggle("All->Shear Shrink", ref physics.IsAllShearShrink, baseline.IsAllShearShrink);
                if (!physics.IsAllShearShrink) c |= DrawFloatSlider("  Shear Shrink", ref physics.ShearShrink, 0f, 1.5f, baseline.ShearShrink);
                c |= DrawToggle("All->Shear Stretch", ref physics.IsAllShearStretch, baseline.IsAllShearStretch);
                if (!physics.IsAllShearStretch) c |= DrawFloatSlider("  Shear Stretch", ref physics.ShearStretch, 0f, 1.5f, baseline.ShearStretch);

                c |= DrawToggle("All->Bend Shrink V", ref physics.IsAllBendingShrinkVertical, baseline.IsAllBendingShrinkVertical);
                if (!physics.IsAllBendingShrinkVertical) c |= DrawFloatSlider("  Bend Shrink V", ref physics.BendingShrinkVertical, 0f, 1.5f, baseline.BendingShrinkVertical);
                c |= DrawToggle("All->Bend Stretch V", ref physics.IsAllBendingStretchVertical, baseline.IsAllBendingStretchVertical);
                if (!physics.IsAllBendingStretchVertical) c |= DrawFloatSlider("  Bend Stretch V", ref physics.BendingStretchVertical, 0f, 1.5f, baseline.BendingStretchVertical);

                c |= DrawToggle("All->Bend Shrink H", ref physics.IsAllBendingShrinkHorizontal, baseline.IsAllBendingShrinkHorizontal);
                if (!physics.IsAllBendingShrinkHorizontal) c |= DrawFloatSlider("  Bend Shrink H", ref physics.BendingShrinkHorizontal, 0f, 1.5f, baseline.BendingShrinkHorizontal);
                c |= DrawToggle("All->Bend Stretch H", ref physics.IsAllBendingStretchHorizontal, baseline.IsAllBendingStretchHorizontal);
                if (!physics.IsAllBendingStretchHorizontal) c |= DrawFloatSlider("  Bend Stretch H", ref physics.BendingStretchHorizontal, 0f, 1.5f, baseline.BendingStretchHorizontal);
                return c;
            }, ref changed, ref unusedRebuild);

            DrawSectionCard("EdgeAngle", $"Edge Collisions & Angle Lock {groupTag}", physics, baseline, CopySection_EdgeCollisionAngle, () =>
            {
                bool c = false;
                c |= DrawToggle("Collide Struct Vertical", ref physics.IsCollideStructuralVertical, baseline.IsCollideStructuralVertical);
                c |= DrawToggle("Collide Struct Horizontal", ref physics.IsCollideStructuralHorizontal, baseline.IsCollideStructuralHorizontal);
                c |= DrawToggle("Collide Shear", ref physics.IsCollideShear, baseline.IsCollideShear);
                c |= DrawFloatSlider("Collision Return Start", ref physics.CollisionReturnStart, 0f, 1f, baseline.CollisionReturnStart);
                c |= DrawFloatSlider("Collision Return Speed", ref physics.CollisionReturnSpeed, 0f, 5f, baseline.CollisionReturnSpeed);

                c |= DrawToggle("Use Limit Angles", ref physics.UseLimitAngles, baseline.UseLimitAngles);
                if (physics.UseLimitAngles)
                {
                    c |= DrawIntSlider("Limit Angle (deg)", ref physics.LimitAngle, 0, 180, baseline.LimitAngle);
                    c |= DrawToggle("Limit From Root", ref physics.LimitFromRoot, baseline.LimitFromRoot);
                    c |= DrawCurveEndpoints("  Limit Power (Root->Tip)", physics.LimitPowerCurve, baseline.LimitPowerCurve, 0f, 1f);
                }
                return c;
            }, ref changed, ref unusedRebuild);

            DrawSectionCard("Settle", $"Settle / Unbury {groupTag}", physics, baseline, CopySection_Settle, () =>
            {
                bool c = false;
                c |= DrawToggle("Auto Settle on Init", ref physics.AutoSettleOnInit, baseline.AutoSettleOnInit);
                c |= DrawToggle("Auto Settle on Pose Snap", ref physics.AutoSettleOnPoseSnap, baseline.AutoSettleOnPoseSnap);
                c |= DrawIntSlider("Settle Steps", ref physics.SettleSteps, 4, 60, baseline.SettleSteps);
                c |= DrawFloatSlider("Settle Flare Angle (deg)", ref physics.SettleFlareAngleDeg, 0f, 45f, baseline.SettleFlareAngleDeg);
                c |= DrawFloatSlider("Settle Damping", ref physics.SettleDamping, 0.5f, 0.98f, baseline.SettleDamping);
                c |= DrawFloatSlider("Pose Snap Root Dist", ref physics.PoseSnapRootDistance, 0.05f, 2.0f, baseline.PoseSnapRootDistance);
                c |= DrawFloatSlider("Pose Snap Root Angle", ref physics.PoseSnapRootAngleDeg, 15f, 180f, baseline.PoseSnapRootAngleDeg);
                c |= DrawFloatSlider("Pose Snap Thigh Angle", ref physics.PoseSnapColliderAngleDeg, 15f, 180f, baseline.PoseSnapColliderAngleDeg);
                return c;
            }, ref changed, ref unusedRebuild);

            DrawSectionCard("FakeWave", $"Fake Wave {groupTag}", physics, baseline, CopySection_FakeWave, () =>
            {
                bool c = false;
                c |= DrawToggle("Is Fake Wave", ref physics.IsFakeWave, baseline.IsFakeWave);
                if (physics.IsFakeWave)
                {
                    c |= DrawFloatSlider("Fake Wave Speed", ref physics.FakeWaveSpeed, 0f, 30f, baseline.FakeWaveSpeed, null,
                        SpcrSkirtTimeline.ParamPhysFakeWaveSpeed, -1, groupId);
                    c |= DrawFloatSlider("Fake Wave Power", ref physics.FakeWavePower, 0f, 0.5f, baseline.FakeWavePower, null,
                        SpcrSkirtTimeline.ParamPhysFakeWavePower, -1, groupId);
                }
                return c;
            }, ref changed, ref unusedRebuild);

            if (changed)
            {
                if (isScratch) CommitScratchPhysicsForGroup(cfg, groupId);
                target.ApplyParametersInPlace();
            }
        }

        private void DrawSettingsTab(SpcrSkirtCharaController target, SPCRSkirtConfig cfg)
        {
            var baseline = _defaultConfigBaseline;
            bool changed = false;
            bool rebuildNeeded = false;

            // Card 1: Create / Manage Presets
            DrawCreatePresetCard(cfg);

            // Card 2: Physics Groups
            DrawGroupsSection(cfg, ref changed, ref rebuildNeeded);

            // Card 3: Surface Deform (Layer 2)
            DrawSectionCard("SurfaceDeform", "Surface Deform (Layer 2) [Character Global]", cfg, baseline, CopySection_SurfaceDeform, () =>
            {
                bool c = false;
                c |= DrawToggle("Enable Surface Deform (Layer 2)", ref cfg.EnableSurfaceDeform, baseline.EnableSurfaceDeform,
                    SpcrSkirtTimeline.ParamDeformEnabled);
                c |= DrawFloatSlider("Surface Deform Margin", ref cfg.SurfaceDeformMargin, 0f, 0.015f, baseline.SurfaceDeformMargin,
                    null, SpcrSkirtTimeline.ParamDeformMargin);
                c |= DrawFloatSlider("Surface Deform Max Offset", ref cfg.SurfaceDeformMaxOffset, 0.005f, 0.08f, baseline.SurfaceDeformMaxOffset,
                    null, SpcrSkirtTimeline.ParamDeformMaxOffset);
                c |= DrawIntSlider("Surface Deform Smooth Passes", ref cfg.SurfaceDeformSmoothPasses, 1, 6, baseline.SurfaceDeformSmoothPasses);
                c |= DrawFloatSlider("Surface Deform Smooth Strength", ref cfg.SurfaceDeformSmoothStrength, 0f, 1f, baseline.SurfaceDeformSmoothStrength);
                c |= DrawFloatSlider("Surface Deform Return Speed", ref cfg.SurfaceDeformReturnSpeed, 2f, 30f, baseline.SurfaceDeformReturnSpeed);
                c |= DrawToggle("Surface Deform Update Tangents", ref cfg.SurfaceDeformUpdateTangents, baseline.SurfaceDeformUpdateTangents);
                return c;
            }, ref changed, ref rebuildNeeded);

            // Card 4: Detection & Tracking
            DrawSectionCard("Detection", "Detection & Tracking [Character Global]", cfg, baseline, CopySection_Detection, () =>
            {
                bool r = false;
                r |= DrawToggle("Include Top Clothes (objClothes[0])", ref cfg.IncludeTopClothes, baseline.IncludeTopClothes);
                r |= DrawToggle("Include Bot Clothes (objClothes[1])", ref cfg.IncludeBotClothes, baseline.IncludeBotClothes);
                r |= DrawToggle("Include Accessory Skirts", ref cfg.IncludeAccessorySkirts, baseline.IncludeAccessorySkirts);
                r |= DrawToggle("Enable MOD Skirt Heuristic", ref cfg.EnableModHeuristic, baseline.EnableModHeuristic);
                r |= DrawToggle("Auto Trim Unweighted Tail Bones", ref cfg.AutoTrimUnweightedTail, baseline.AutoTrimUnweightedTail);
                changed |= DrawToggle("Auto Track Parent Bone Edits", ref cfg.AutoTrackParentBoneEdits, baseline.AutoTrackParentBoneEdits);
                r |= DrawIntSlider("MOD Min Radial Chains", ref cfg.ModMinRadialChains, 2, 16, baseline.ModMinRadialChains);

                GUILayout.Label("Excluded Bone Keywords (comma-separated)", _theme.SmallMutedStyle);
                GUILayout.BeginHorizontal();
                _excludedBonesInput = GUILayout.TextField(_excludedBonesInput, _theme.TextFieldStyle);
                if (GUILayout.Button("Apply", _theme.ButtonStyle, GUILayout.Width(55f)))
                {
                    cfg.ExcludedBoneKeywords = ParseCsv(_excludedBonesInput);
                    r = true;
                }
                GUILayout.EndHorizontal();

                if (r) rebuildNeeded = true;
                return false;
            }, ref changed, ref rebuildNeeded, sectionRequiresRebuild: true);

            // Card 5: Capture
            DrawSectionCard("Capture", "Capture [Character Global]", cfg, baseline, CopySection_Capture, () =>
            {
                return DrawToggle("Exact Capture Step (VideoExport)", ref cfg.UseExactCaptureStep, baseline.UseExactCaptureStep);
            }, ref changed, ref rebuildNeeded);

            if (rebuildNeeded)
            {
                target.ApplyConfigAndRebuild(cfg);
            }
            else if (changed)
            {
                target.ApplyParametersInPlace();
            }
        }

        private void DrawCreatePresetCard(SPCRSkirtConfig cfg)
        {
            var presets = PresetManager.GetPresetNames();
            EnsureDeletePresetCandidateValid(presets);

            GUILayout.BeginVertical(_theme.CardStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Create Preset (from [{_selectedGroupId}])", _theme.SectionTitleStyle, GUILayout.ExpandWidth(true));
            GUILayout.Label($"{presets.Count} saved", _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();

            GUILayout.Space(3f);
            _theme.DrawDivider();
            GUILayout.Space(4f);

            // Row 1: New preset name + Save Preset
            GUILayout.BeginHorizontal();
            _newPresetName = GUILayout.TextField(_newPresetName ?? string.Empty, _theme.TextFieldStyle, GUILayout.ExpandWidth(true));
            if (GUILayout.Button("Save Preset", _theme.PrimaryButtonStyle, GUILayout.Width(96f)))
            {
                string prevSelected = GetSelectedPresetName(presets);
                var saveSource = GetDisplayPhysicsForGroup(cfg, _selectedGroupId, out _) ?? cfg;
                if (PresetManager.SavePreset(_newPresetName, saveSource))
                {
                    _presetBaselineCache.Clear();
                    RestoreSelectedPresetByName(prevSelected);
                    _statusMessage = $"Saved preset '{_newPresetName}' from group [{_selectedGroupId}].";
                }
                else
                {
                    _statusMessage = "Failed to save preset (check name).";
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            // Row 2: Existing preset dropdown + Protected Delete (with inline YES/NO confirm)
            bool isBuiltIn = PresetManager.IsBuiltInPreset(_deletePresetCandidate);
            string candidateLabel = string.IsNullOrEmpty(_deletePresetCandidate)
                ? "(None)"
                : (isBuiltIn ? _deletePresetCandidate + " (protected)" : _deletePresetCandidate);

            GUILayout.BeginHorizontal();
            _dropdown.DrawButton(
                "settings_preset_delete_sel",
                candidateLabel,
                () => BuildPresetDeleteOptions(presets),
                selectedName =>
                {
                    _deletePresetCandidate = selectedName;
                    _confirmingPresetDelete = false;
                },
                width: 0f,
                buttonStyle: _theme.DropdownButtonStyle);

            if (_confirmingPresetDelete && !isBuiltIn && !string.IsNullOrEmpty(_deletePresetCandidate))
            {
                GUILayout.Label("Delete?", _theme.BoldLabelStyle, GUILayout.ExpandWidth(false));
                if (GUILayout.Button("YES", _theme.DangerButtonStyle, GUILayout.Width(40f)))
                {
                    string prevSelected = GetSelectedPresetName(presets);
                    string toDelete = _deletePresetCandidate;
                    _confirmingPresetDelete = false;
                    if (PresetManager.DeletePreset(toDelete))
                    {
                        _presetBaselineCache.Clear();
                        RestoreSelectedPresetByName(prevSelected);
                        var updated = PresetManager.GetPresetNames();
                        _deletePresetCandidate = updated.Count > 0 ? updated[0] : string.Empty;
                        _statusMessage = $"Deleted preset '{toDelete}'.";
                    }
                    else
                    {
                        _statusMessage = $"Cannot delete preset '{toDelete}'.";
                    }
                }
                if (GUILayout.Button("NO", _theme.ButtonStyle, GUILayout.Width(36f)))
                {
                    _confirmingPresetDelete = false;
                }
            }
            else
            {
                bool canDelete = !string.IsNullOrEmpty(_deletePresetCandidate) && !isBuiltIn;
                GUI.enabled = canDelete;
                if (GUILayout.Button("Delete", _theme.DangerButtonStyle, GUILayout.Width(68f)) && canDelete)
                {
                    _confirmingPresetDelete = true;
                }
                GUI.enabled = true;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            // Row 3: Restore Built-in
            GUILayout.BeginHorizontal();
            GUILayout.Label("Built-in presets (MMDD_PleatedSkirt, MMDD_FlareSkirt, TightSkirt, SoftCloth) are protected.", _theme.SmallMutedStyle, GUILayout.ExpandWidth(true));
            if (GUILayout.Button("Restore Built-in", _theme.DangerButtonStyle, GUILayout.Width(112f)))
            {
                string prevSelected = GetSelectedPresetName(presets);
                PresetManager.ResetDefaultPresets();
                _presetBaselineCache.Clear();
                _numericBuffers.Clear();
                _confirmingPresetDelete = false;
                RestoreSelectedPresetByName(prevSelected);
                _statusMessage = "Restored built-in default preset files.";
            }
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }

        private string GetSelectedPresetName(IList<string> presets)
        {
            if (presets == null || presets.Count == 0) return string.Empty;
            if (_selectedPresetIndex >= 0 && _selectedPresetIndex < presets.Count)
            {
                return presets[_selectedPresetIndex];
            }
            return string.Empty;
        }

        private void RestoreSelectedPresetByName(string prevName)
        {
            var updated = PresetManager.GetPresetNames();
            if (updated == null || updated.Count == 0)
            {
                _selectedPresetIndex = 0;
                return;
            }

            if (!string.IsNullOrEmpty(prevName))
            {
                for (int i = 0; i < updated.Count; i++)
                {
                    if (string.Equals(updated[i], prevName, StringComparison.Ordinal))
                    {
                        _selectedPresetIndex = i;
                        return;
                    }
                }
            }

            if (_selectedPresetIndex < 0 || _selectedPresetIndex >= updated.Count)
            {
                _selectedPresetIndex = Math.Max(0, Math.Min(_selectedPresetIndex, updated.Count - 1));
            }
        }

        private void EnsureDeletePresetCandidateValid(IList<string> presets)
        {
            if (presets == null || presets.Count == 0)
            {
                _deletePresetCandidate = string.Empty;
                _confirmingPresetDelete = false;
                return;
            }

            for (int i = 0; i < presets.Count; i++)
            {
                if (string.Equals(presets[i], _deletePresetCandidate, StringComparison.Ordinal))
                {
                    return;
                }
            }
            _deletePresetCandidate = presets[0];
            _confirmingPresetDelete = false;
        }

        private List<DropdownOption> BuildPresetDeleteOptions(IList<string> presets)
        {
            var list = new List<DropdownOption>(presets.Count);
            for (int i = 0; i < presets.Count; i++)
            {
                string name = presets[i];
                bool builtIn = PresetManager.IsBuiltInPreset(name);
                string label = builtIn ? name + " (protected)" : name;
                bool sel = string.Equals(name, _deletePresetCandidate, StringComparison.Ordinal);
                list.Add(new DropdownOption(name, label, sel));
            }
            return list;
        }

        private void DrawGroupsSection(SPCRSkirtConfig cfg, ref bool changed, ref bool rebuildNeeded)
        {
            cfg.EnsureGroupsNormalized();

            GUILayout.BeginVertical(_theme.CardStyle);
            GUILayout.Label("Physics Groups", _theme.SectionTitleStyle);
            GUILayout.Label(
                "Groups unify skirt physics. Collider parts & outer push are managed in the Colliders window.",
                _theme.SmallMutedStyle);

            GUILayout.Space(3f);
            _theme.DrawDivider();
            GUILayout.Space(4f);

            for (int i = 0; i < cfg.Groups.Count; i++)
            {
                var grp = cfg.Groups[i];
                if (grp == null) continue;
                bool isDefault = grp.GroupId == PhysicsGroupIds.Default;

                GUILayout.BeginVertical(_theme.SubCardStyle);

                // Header: DisplayName [GroupId] + Default (protected) / Delete
                GUILayout.BeginHorizontal();
                string title = string.IsNullOrEmpty(grp.DisplayName) ? grp.GroupId : grp.DisplayName;
                GUILayout.Label($"{title} [{grp.GroupId}]", _theme.BoldLabelStyle, GUILayout.ExpandWidth(true));

                if (isDefault)
                {
                    GUILayout.Label("Default (protected)", _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
                }
                else if (GUILayout.Button("Delete", _theme.DangerButtonStyle, GUILayout.Width(60f)))
                {
                    string removedId = grp.GroupId;
                    if (DeleteGroup(cfg, removedId))
                    {
                        if (string.Equals(_selectedGroupId, removedId, StringComparison.Ordinal))
                        {
                            _selectedGroupId = PhysicsGroupIds.Default;
                            _selectedSlotKey = string.Empty;
                        }
                        InvalidateScratchPhysics();
                        _statusMessage = $"Deleted group '{removedId}'.";
                        changed = true;
                        rebuildNeeded = true;
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.EndVertical();
                    break;
                }
                GUILayout.EndHorizontal();

                // Display Name + Read-only Preset label
                GUILayout.BeginHorizontal();
                GUILayout.Label("Display Name", _theme.SmallMutedStyle, GUILayout.Width(86f));
                string nextName = GUILayout.TextField(grp.DisplayName ?? string.Empty, _theme.TextFieldStyle, GUILayout.ExpandWidth(true));
                if (!string.Equals(nextName, grp.DisplayName, StringComparison.Ordinal))
                {
                    grp.DisplayName = nextName ?? string.Empty;
                    changed = true;
                }
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                GUILayout.Label("Preset", _theme.SmallMutedStyle, GUILayout.Width(86f));
                string presetReadout;
                if (string.IsNullOrEmpty(grp.PresetName))
                {
                    presetReadout = grp.CustomPhysics != null ? "Custom" : "(Default)";
                }
                else
                {
                    presetReadout = grp.CustomPhysics != null ? grp.PresetName + " (Modified)" : grp.PresetName;
                }
                GUILayout.Label(presetReadout, _theme.MutedLabelStyle, GUILayout.ExpandWidth(true));
                GUILayout.EndHorizontal();

                // 2 Group flags only (Hand/Arm Outer Push moved to Colliders window)
                GUILayout.BeginHorizontal();
                bool nextAllowGrab = _theme.DrawToggleSwitch("Allow Grab", grp.AllowGrab, compact: true);
                if (nextAllowGrab != grp.AllowGrab)
                {
                    grp.AllowGrab = nextAllowGrab;
                    changed = true;
                    rebuildNeeded = true;
                }
                GUILayout.Space(14f);
                bool nextSurfaceDeform = _theme.DrawToggleSwitch("Surface Deform (L2)", grp.EnableSurfaceDeform, compact: true);
                if (nextSurfaceDeform != grp.EnableSurfaceDeform)
                {
                    grp.EnableSurfaceDeform = nextSurfaceDeform;
                    changed = true;
                    rebuildNeeded = true;
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();

                // Movable Limit Radius: OFF / ON segment + DrawFloatSlider when ON (real-time, no rebuild)
                GUILayout.BeginHorizontal();
                GUILayout.Label("Movable Limit Radius", _theme.LabelStyle, GUILayout.Width(148f));
                bool limitOff = grp.MovableLimitRadius < 0f;
                if (GUILayout.Button("OFF", limitOff ? _theme.SegActiveStyle : _theme.SegInactiveStyle, GUILayout.Width(44f)))
                {
                    if (!limitOff)
                    {
                        grp.MovableLimitRadius = -1f;
                        changed = true;
                    }
                }
                if (GUILayout.Button("ON", !limitOff ? _theme.SegActiveStyle : _theme.SegInactiveStyle, GUILayout.Width(44f)))
                {
                    if (limitOff)
                    {
                        grp.MovableLimitRadius = 0.15f;
                        changed = true;
                    }
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();

                if (grp.MovableLimitRadius >= 0f)
                {
                    float r = Mathf.Clamp(grp.MovableLimitRadius, 0.01f, 0.50f);
                    if (DrawFloatSlider("  Limit Radius (m)", ref r, 0.01f, 0.50f, 0.15f, "grpLimitRad_" + grp.GroupId))
                    {
                        grp.MovableLimitRadius = r;
                        changed = true;
                    }
                }

                // Execution Order: Default / AfterDefault
                GUILayout.BeginHorizontal();
                GUILayout.Label("Execution Order", _theme.LabelStyle, GUILayout.Width(148f));
                if (GUILayout.Button("Default", grp.ExecutionOrder == 0 ? _theme.SegActiveStyle : _theme.SegInactiveStyle, GUILayout.Width(72f)))
                {
                    if (grp.ExecutionOrder != 0)
                    {
                        grp.ExecutionOrder = 0;
                        changed = true;
                        rebuildNeeded = true;
                    }
                }
                if (GUILayout.Button("AfterDefault", grp.ExecutionOrder == 1 ? _theme.SegActiveStyle : _theme.SegInactiveStyle, GUILayout.Width(104f)))
                {
                    if (grp.ExecutionOrder != 1)
                    {
                        grp.ExecutionOrder = 1;
                        changed = true;
                        rebuildNeeded = true;
                    }
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();

                GUILayout.EndVertical();
            }

            // Add Group row
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            _newGroupName = GUILayout.TextField(_newGroupName ?? string.Empty, _theme.TextFieldStyle, GUILayout.ExpandWidth(true));
            if (GUILayout.Button("Add Group", _theme.PrimaryButtonStyle, GUILayout.Width(96f)))
            {
                string id = CreateGroupId(cfg, _newGroupName);
                if (id != null)
                {
                    var grp = new PhysicsGroupConfig
                    {
                        GroupId = id,
                        DisplayName = _newGroupName.Trim(),
                        ColliderMask = BodyColliderPartMask.LowerBodyPreset,
                        AllowGrab = false,
                        EnableSurfaceDeform = false,
                        UseHandArmOuterPusher = true
                    };
                    cfg.Groups.Add(grp);
                    _newGroupName = string.Empty;
                    _selectedGroupId = id;
                    _selectedSlotKey = string.Empty;
                    InvalidateScratchPhysics();
                    _statusMessage = $"Added group '{id}'.";
                    changed = true;
                    rebuildNeeded = true;
                }
                else
                {
                    _statusMessage = "Group name is empty or invalid (use ASCII letters/digits/_).";
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }

        private static string CreateGroupId(SPCRSkirtConfig cfg, string displayName)
        {
            if (cfg == null) return null;
            string baseId = SanitizeGroupId(displayName);
            if (string.IsNullOrEmpty(baseId)) return null;

            if (cfg.FindGroup(baseId) == null) return baseId;
            for (int i = 1; i < 1000; i++)
            {
                string candidate = baseId + "_" + i;
                if (cfg.FindGroup(candidate) == null) return candidate;
            }
            return null;
        }

        private static string SanitizeGroupId(string displayName)
        {
            if (CompatString.IsNullOrWhiteSpace(displayName)) return string.Empty;
            var sb = new StringBuilder(displayName.Length);
            for (int i = 0; i < displayName.Length; i++)
            {
                char c = displayName[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_')
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static bool DeleteGroup(SPCRSkirtConfig cfg, string groupId)
        {
            if (cfg == null || string.IsNullOrEmpty(groupId)) return false;
            if (groupId == PhysicsGroupIds.Default) return false;

            for (int i = cfg.Groups.Count - 1; i >= 0; i--)
            {
                var g = cfg.Groups[i];
                if (g != null && string.Equals(g.GroupId, groupId, StringComparison.Ordinal))
                {
                    cfg.Groups.RemoveAt(i);
                }
            }

            if (cfg.SlotAssignments != null)
            {
                for (int i = 0; i < cfg.SlotAssignments.Count; i++)
                {
                    var a = cfg.SlotAssignments[i];
                    if (a == null) continue;
                    if (string.Equals(a.GroupId, groupId, StringComparison.Ordinal))
                    {
                        a.GroupId = string.Empty;
                    }
                }
            }

            if (cfg.GrabSlots != null)
            {
                for (int i = 0; i < cfg.GrabSlots.Count; i++)
                {
                    var s = cfg.GrabSlots[i];
                    if (s == null) continue;
                    if (string.Equals(s.TargetGroupId, groupId, StringComparison.Ordinal))
                    {
                        s.TargetGroupId = string.Empty;
                    }
                }
            }

            return true;
        }
    }
}
