using System;
using System.Collections.Generic;
using System.Text;
using SPCRSkirt.Compat;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Localization;
using SPCRSkirt.Timeline;
using UnityEngine;

namespace SPCRSkirt.UI
{
    /// <summary>
    /// <c>SpcrSkirtGui</c> のメインウィンドウ右側（Basic / Advanced / Settings タブ）を描画する部分。
    /// グループ単位の物理設定に加え、表示言語・プリセット・グループ・キャラ共通の設定を扱う。
    /// </summary>
    public partial class SpcrSkirtGui
    {
        /// <summary>右ペイン全体を描画する。上部に操作ボタンとタブ切り替え、その下に選択中のタブを表示する。</summary>
        private void DrawRightPane(SpcrSkirtCharaController target, SPCRSkirtConfig cfg)
        {
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

            // 上部の 1 行バー: ホイール操作のヒント + Settle / Warp / Reset / Rebuild
            GUILayout.BeginHorizontal(_theme.HintBarStyle);
            GUILayout.Label(Loc.T("common.wheelHint", "Wheel on slider: Change (Shift:fine / Ctrl:coarse)"), _theme.SmallMutedClippedStyle, GUILayout.ExpandWidth(true));
            if (GUILayout.Button(Loc.T("action.settle", "Settle"), _theme.ButtonStyle, GUILayout.Width(54f), GUILayout.Height(21f))) target.SettleAll();
            if (GUILayout.Button(Loc.T("action.warp", "Warp"), _theme.ButtonStyle, GUILayout.Width(56f), GUILayout.Height(21f))) target.WarpAll();
            if (GUILayout.Button(Loc.T("action.reset", "Reset"), _theme.ButtonStyle, GUILayout.Width(62f), GUILayout.Height(21f))) target.ResetAllPhysics();
            if (GUILayout.Button(Loc.T("action.rebuild", "Rebuild"), _theme.PrimaryButtonStyle, GUILayout.Width(66f), GUILayout.Height(21f))) target.RebuildNow();
            GUILayout.EndHorizontal();

            // 3 タブのセグメントバー: Basic | Advanced | Settings
            MainTab prevTab = _currentTab;
            GUILayout.BeginHorizontal(_theme.TabContainerStyle);
            if (GUILayout.Button(Loc.T("tabs.basic", "Basic"), _currentTab == MainTab.Basic ? _theme.TabActiveStyle : _theme.TabInactiveStyle)) _currentTab = MainTab.Basic;
            if (GUILayout.Button(Loc.T("tabs.advanced", "Advanced"), _currentTab == MainTab.Advanced ? _theme.TabActiveStyle : _theme.TabInactiveStyle)) _currentTab = MainTab.Advanced;
            if (GUILayout.Button(Loc.T("tabs.settings", "Settings"), _currentTab == MainTab.Settings ? _theme.TabActiveStyle : _theme.TabInactiveStyle)) _currentTab = MainTab.Settings;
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

        /// <summary>Basic タブを描画する。選択中グループの基本的な物理設定と風を編集し、変更があれば確定する。</summary>
        private void DrawBasicTab(SpcrSkirtCharaController target, SPCRSkirtConfig cfg)
        {
            string groupId = _selectedGroupId;
            string groupTag = $"[{groupId}]";
            var physics = GetDisplayPhysicsForGroup(cfg, groupId, out bool isScratch);
            if (physics == null) return;

            var baseline = GetPhysicsBaseline(physics);
            bool changed = false;
            bool unusedRebuild = false;

            DrawSectionCard("CorePhysics", Loc.F("basic.core.title", "Core Physics {0}", groupTag), physics, baseline, CopySection_CorePhysics, () =>
            {
                bool c = false;
                c |= DrawIntSlider(Loc.T("basic.core.substeps", "SubSteps"), ref physics.SubSteps, 1, 8, baseline.SubSteps, "substeps");
                c |= DrawIntSlider(Loc.T("basic.core.relaxation", "Relaxation"), ref physics.Relaxation, 1, 8, baseline.Relaxation, "relaxation");
                c |= DrawCurveEndpoints(Loc.T("basic.core.hardness", "Hardness (Root->Tip)"), physics.HardnessCurve, baseline.HardnessCurve, 0f, 30f, "hardness");
                c |= DrawCurveEndpoints(Loc.T("basic.core.resistance", "Resistance (Root->Tip)"), physics.ResistanceCurve, baseline.ResistanceCurve, 0f, 20f, "resistance");

                float dispGravY = ResolveRuntimeVector(target, groupId, SpcrSkirtTimeline.ParamPhysGravity, physics.Gravity.ToVector3()).y;
                if (DrawFloatSlider(Loc.T("basic.core.gravityY", "Gravity Y"), ref dispGravY, -25f, 25f, baseline.Gravity.Y, "gravity_y") &&
                    target.BeginTimelinePhysicsEdit(physics, groupId, SkirtTimelineField.Gravity))
                {
                    physics.Gravity.Y = dispGravY;
                    c = true;
                }

                float dispTension = ResolveRuntimeFloat(target, groupId, SpcrSkirtTimeline.ParamPhysHorizontalTension, physics.HorizontalTension);
                if (DrawFloatSlider(Loc.T("basic.core.horizontalTension", "Horizontal Tension"), ref dispTension, 0f, 1f, baseline.HorizontalTension, "horizontal_tension",
                    SpcrSkirtTimeline.ParamPhysHorizontalTension, -1, groupId) &&
                    target.BeginTimelinePhysicsEdit(physics, groupId, SkirtTimelineField.HorizontalTension))
                {
                    physics.HorizontalTension = dispTension;
                    c = true;
                }

                float dispCompression = ResolveRuntimeFloat(target, groupId, SpcrSkirtTimeline.ParamPhysHorizontalCompression, physics.HorizontalCompression);
                if (DrawFloatSlider(Loc.T("basic.core.horizontalCompression", "Horizontal Compression"), ref dispCompression, 0f, 1f, baseline.HorizontalCompression, "horizontal_compression",
                    SpcrSkirtTimeline.ParamPhysHorizontalCompression, -1, groupId) &&
                    target.BeginTimelinePhysicsEdit(physics, groupId, SkirtTimelineField.HorizontalCompression))
                {
                    physics.HorizontalCompression = dispCompression;
                    c = true;
                }

                c |= DrawFloatSlider(Loc.T("basic.core.shearStiffness", "Shear Stiffness"), ref physics.ShearStiffness, 0f, 1f, baseline.ShearStiffness, "shear_stiffness");
                c |= DrawFloatSlider(Loc.T("basic.core.pointRadius", "Point Radius"), ref physics.PointRadius, 0f, 0.05f, baseline.PointRadius, "point_radius");
                c |= DrawToggle(Loc.T("basic.core.surfaceCollision", "Surface Collision (Pushout)"), ref physics.IsEnableSurfaceCollision, baseline.IsEnableSurfaceCollision);

                GUILayout.BeginHorizontal();
                GUILayout.Label(Loc.T("basic.core.loopMode", "Loop Mode"), _theme.LabelStyle, GUILayout.Width(156f));
                if (GUILayout.Button(Loc.T("basic.core.loopAuto", "Auto"), physics.LoopMode == SkirtLoopMode.Auto ? _theme.SegActiveStyle : _theme.SegInactiveStyle)) { physics.LoopMode = SkirtLoopMode.Auto; c = true; }
                if (GUILayout.Button(Loc.T("basic.core.loopForce", "Loop"), physics.LoopMode == SkirtLoopMode.ForceLoop ? _theme.SegActiveStyle : _theme.SegInactiveStyle)) { physics.LoopMode = SkirtLoopMode.ForceLoop; c = true; }
                if (GUILayout.Button(Loc.T("basic.core.loopOpen", "Open"), physics.LoopMode == SkirtLoopMode.ForceOpen ? _theme.SegActiveStyle : _theme.SegInactiveStyle)) { physics.LoopMode = SkirtLoopMode.ForceOpen; c = true; }
                if (GUILayout.Button("R", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f))) { physics.LoopMode = baseline.LoopMode; c = true; }
                GUILayout.EndHorizontal();

                c |= DrawToggle(Loc.T("basic.core.angleLimit", "Angle Limit (Prevent Flip)"), ref physics.UseLimitAngles, baseline.UseLimitAngles);
                if (physics.UseLimitAngles)
                {
                    c |= DrawIntSlider(Loc.T("basic.core.limitAngle", "  Limit Angle (deg)"), ref physics.LimitAngle, 45, 160, baseline.LimitAngle, "basic_limit_angle");
                }

                c |= DrawToggle(Loc.T("basic.core.autoSettleInit", "Auto Settle on Init"), ref physics.AutoSettleOnInit, baseline.AutoSettleOnInit);
                c |= DrawToggle(Loc.T("basic.core.autoSettleSnap", "Auto Settle on Pose Snap"), ref physics.AutoSettleOnPoseSnap, baseline.AutoSettleOnPoseSnap);
                return c;
            }, ref changed, ref unusedRebuild, timelineGroupId: groupId);

            DrawSectionCard("Wind", Loc.F("basic.wind.title", "Wind {0}", groupTag), physics, baseline, CopySection_Wind, () =>
            {
                bool c = false;
                Vector3 dispWind = ResolveRuntimeVector(target, groupId, SpcrSkirtTimeline.ParamPhysWind, physics.WindForce.ToVector3());
                if (DrawFloatSlider(Loc.T("basic.wind.x", "Wind X"), ref dispWind.x, -20f, 20f, baseline.WindForce.X, "wind_x") &&
                    target.BeginTimelinePhysicsEdit(physics, groupId, SkirtTimelineField.Wind))
                {
                    physics.WindForce.X = dispWind.x;
                    c = true;
                }
                if (DrawFloatSlider(Loc.T("basic.wind.y", "Wind Y"), ref dispWind.y, -20f, 20f, baseline.WindForce.Y, "wind_y") &&
                    target.BeginTimelinePhysicsEdit(physics, groupId, SkirtTimelineField.Wind))
                {
                    physics.WindForce.Y = dispWind.y;
                    c = true;
                }
                if (DrawFloatSlider(Loc.T("basic.wind.z", "Wind Z"), ref dispWind.z, -20f, 20f, baseline.WindForce.Z, "wind_z") &&
                    target.BeginTimelinePhysicsEdit(physics, groupId, SkirtTimelineField.Wind))
                {
                    physics.WindForce.Z = dispWind.z;
                    c = true;
                }
                DrawTimelineVectorRow(SpcrSkirtTimeline.ParamPhysWind, Loc.T("basic.wind.force", "Wind Force"), -1, groupId);
                return c;
            }, ref changed, ref unusedRebuild, timelineGroupId: groupId);

            if (changed)
            {
                if (isScratch) CommitScratchPhysicsForGroup(cfg, groupId);
                target.CommitManualEdit();
            }
        }

        /// <summary>Advanced タブを描画する。選択中グループのソルバー・カーブ・拘束・辺の衝突・Settle・疑似的な波を編集し、変更があれば確定する。</summary>
        private void DrawAdvancedTab(SpcrSkirtCharaController target, SPCRSkirtConfig cfg)
        {
            string groupId = _selectedGroupId;
            string groupTag = $"[{groupId}]";
            var physics = GetDisplayPhysicsForGroup(cfg, groupId, out bool isScratch);
            if (physics == null) return;

            var baseline = GetPhysicsBaseline(physics);
            bool changed = false;
            bool unusedRebuild = false;

            DrawSectionCard("SolverLimits", Loc.F("adv.solver.title", "Solver & Limits {0}", groupTag), physics, baseline, CopySection_SolverLimits, () =>
            {
                bool c = false;
                c |= DrawIntSlider(Loc.T("adv.solver.stabFps", "Stabilization FPS"), ref physics.StabilizationFrameRate, 30, 144, baseline.StabilizationFrameRate, "stab_fps");
                c |= DrawIntSlider(Loc.T("adv.solver.maxLoop", "Max Loop Count"), ref physics.MaxLoopCount, 1, 6, baseline.MaxLoopCount, "max_loop_count");
                c |= DrawFloatSlider(Loc.T("adv.solver.maxDt", "Max DeltaTime"), ref physics.MaxDeltaTime, 0.016f, 0.1f, baseline.MaxDeltaTime, "max_dt");

                float dispBlend = ResolveRuntimeFloat(target, groupId, SpcrSkirtTimeline.ParamPhysBlendRatio, physics.BlendRatio);
                if (DrawFloatSlider(Loc.T("adv.solver.blendRatio", "Animation BlendRatio"), ref dispBlend, 0f, 1f, baseline.BlendRatio, "blend_ratio",
                    SpcrSkirtTimeline.ParamPhysBlendRatio, -1, groupId) &&
                    target.BeginTimelinePhysicsEdit(physics, groupId, SkirtTimelineField.BlendRatio))
                {
                    physics.BlendRatio = dispBlend;
                    c = true;
                }

                c |= DrawFloatSlider(Loc.T("adv.solver.rootSlide", "Root Slide Limit"), ref physics.RootSlideLimit, -1f, 10f, baseline.RootSlideLimit, "root_slide_limit");
                c |= DrawFloatSlider(Loc.T("adv.solver.rootRotate", "Root Rotate Limit"), ref physics.RootRotateLimit, -1f, 720f, baseline.RootRotateLimit, "root_rotate_limit");
                c |= DrawFloatSlider(Loc.T("adv.solver.resetDelay", "Reset Delay (sec)"), ref physics.ResetDelaySeconds, 0f, 2f, baseline.ResetDelaySeconds, "reset_delay");

                Vector3 dispGrav = ResolveRuntimeVector(target, groupId, SpcrSkirtTimeline.ParamPhysGravity, physics.Gravity.ToVector3());
                if (DrawFloatSlider(Loc.T("adv.solver.gravityX", "Gravity X"), ref dispGrav.x, -20f, 20f, baseline.Gravity.X, "gravity_x") &&
                    target.BeginTimelinePhysicsEdit(physics, groupId, SkirtTimelineField.Gravity))
                {
                    physics.Gravity.X = dispGrav.x;
                    c = true;
                }
                if (DrawFloatSlider(Loc.T("adv.solver.gravityZ", "Gravity Z"), ref dispGrav.z, -20f, 20f, baseline.Gravity.Z, "gravity_z") &&
                    target.BeginTimelinePhysicsEdit(physics, groupId, SkirtTimelineField.Gravity))
                {
                    physics.Gravity.Z = dispGrav.z;
                    c = true;
                }

                DrawTimelineVectorRow(SpcrSkirtTimeline.ParamPhysGravity, Loc.T("timeline.physGravity", "Gravity"), -1, groupId);
                c |= DrawToggle(Loc.T("adv.solver.windToAnim", "Wind -> Anim Blend"), ref physics.EnableWindForcePowerToAnimationBlendRatio, baseline.EnableWindForcePowerToAnimationBlendRatio);
                return c;
            }, ref changed, ref unusedRebuild, timelineGroupId: groupId);

            DrawSectionCard("Curves", Loc.F("adv.curves.title", "Curves (Start -> End) {0}", groupTag), physics, baseline, CopySection_Curves, () =>
            {
                bool c = false;
                c |= DrawCurveEndpoints(Loc.T("adv.curves.gravityScale", "Gravity Scale"), physics.GravityScaleCurve, baseline.GravityScaleCurve, 0f, 5f, "gravity_scale");
                c |= DrawCurveEndpoints(Loc.T("adv.curves.windForceScale", "Wind Force Scale"), physics.WindForceScaleCurve, baseline.WindForceScaleCurve, 0f, 5f, "wind_force_scale");
                c |= DrawCurveEndpoints(Loc.T("adv.curves.friction", "Friction Curve"), physics.FrictionCurve, baseline.FrictionCurve, 0f, 1f, "friction_curve");
                c |= DrawCurveEndpoints(Loc.T("adv.curves.horizontalSlack", "Horizontal Slack"), physics.HorizontalSlackCurve, baseline.HorizontalSlackCurve, 0f, 0.2f, "horizontal_slack");
                return c;
            }, ref changed, ref unusedRebuild);

            DrawSectionCard("Constraints", Loc.F("adv.constraints.title", "Constraints {0}", groupTag), physics, baseline, CopySection_Constraints, () =>
            {
                bool c = false;
                c |= DrawToggle(Loc.T("adv.constraints.structV", "Compute Structural Vertical"), ref physics.IsComputeStructuralVertical, baseline.IsComputeStructuralVertical);
                c |= DrawToggle(Loc.T("adv.constraints.structH", "Compute Structural Horizontal"), ref physics.IsComputeStructuralHorizontal, baseline.IsComputeStructuralHorizontal);
                c |= DrawToggle(Loc.T("adv.constraints.shear", "Compute Shear"), ref physics.IsComputeShear, baseline.IsComputeShear);
                c |= DrawToggle(Loc.T("adv.constraints.bendV", "Compute Bending Vertical"), ref physics.IsComputeBendingVertical, baseline.IsComputeBendingVertical);
                c |= DrawToggle(Loc.T("adv.constraints.bendH", "Compute Bending Horizontal"), ref physics.IsComputeBendingHorizontal, baseline.IsComputeBendingHorizontal);

                c |= DrawFloatSlider(Loc.T("adv.constraints.ringAntiTwist", "Ring Anti-Twist (Stop Spin)"), ref physics.RingAntiTwist, 0f, 1f, baseline.RingAntiTwist, "ring_anti_twist");
                c |= DrawFloatSlider(Loc.T("adv.constraints.bendingVertical", "Bending Vertical"), ref physics.BendingVertical, 0f, 1f, baseline.BendingVertical, "bending_vertical");
                c |= DrawFloatSlider(Loc.T("adv.constraints.bendingHorizontal", "Bending Horizontal"), ref physics.BendingHorizontal, 0f, 1f, baseline.BendingHorizontal, "bending_horizontal");
                c |= DrawFloatSlider(Loc.T("adv.constraints.verticalStiffness", "Vertical Stiffness"), ref physics.VerticalStiffness, 0f, 1f, baseline.VerticalStiffness, "vertical_stiffness");
                return c;
            }, ref changed, ref unusedRebuild);

            DrawSectionCard("EdgeAngle", Loc.F("adv.edgeAngle.title", "Edge Collisions & Angle Lock {0}", groupTag), physics, baseline, CopySection_EdgeCollisionAngle, () =>
            {
                bool c = false;
                c |= DrawToggle(Loc.T("adv.edgeAngle.collideStructV", "Collide Struct Vertical"), ref physics.IsCollideStructuralVertical, baseline.IsCollideStructuralVertical);
                c |= DrawToggle(Loc.T("adv.edgeAngle.collideStructH", "Collide Struct Horizontal"), ref physics.IsCollideStructuralHorizontal, baseline.IsCollideStructuralHorizontal);
                c |= DrawToggle(Loc.T("adv.edgeAngle.collideShear", "Collide Shear"), ref physics.IsCollideShear, baseline.IsCollideShear);
                c |= DrawFloatSlider(Loc.T("adv.edgeAngle.returnStart", "Collision Return Start"), ref physics.CollisionReturnStart, 0f, 1f, baseline.CollisionReturnStart, "col_return_start");
                c |= DrawFloatSlider(Loc.T("adv.edgeAngle.returnSpeed", "Collision Return Speed"), ref physics.CollisionReturnSpeed, 0f, 5f, baseline.CollisionReturnSpeed, "col_return_speed");

                c |= DrawToggle(Loc.T("adv.edgeAngle.useLimitAngles", "Use Limit Angles"), ref physics.UseLimitAngles, baseline.UseLimitAngles);
                if (physics.UseLimitAngles)
                {
                    c |= DrawIntSlider(Loc.T("adv.edgeAngle.limitAngle", "Limit Angle (deg)"), ref physics.LimitAngle, 0, 180, baseline.LimitAngle, "adv_limit_angle");
                    c |= DrawToggle(Loc.T("adv.edgeAngle.limitFromRoot", "Limit From Root"), ref physics.LimitFromRoot, baseline.LimitFromRoot);
                    c |= DrawCurveEndpoints(Loc.T("adv.edgeAngle.limitPower", "  Limit Power (Root->Tip)"), physics.LimitPowerCurve, baseline.LimitPowerCurve, 0f, 1f, "limit_power");
                }
                return c;
            }, ref changed, ref unusedRebuild);

            DrawSectionCard("Settle", Loc.F("adv.settle.title", "Settle / Unbury {0}", groupTag), physics, baseline, CopySection_Settle, () =>
            {
                bool c = false;
                c |= DrawToggle(Loc.T("basic.core.autoSettleInit", "Auto Settle on Init"), ref physics.AutoSettleOnInit, baseline.AutoSettleOnInit);
                c |= DrawToggle(Loc.T("basic.core.autoSettleSnap", "Auto Settle on Pose Snap"), ref physics.AutoSettleOnPoseSnap, baseline.AutoSettleOnPoseSnap);
                c |= DrawIntSlider(Loc.T("adv.settle.steps", "Settle Steps"), ref physics.SettleSteps, 4, 60, baseline.SettleSteps, "settle_steps");
                c |= DrawFloatSlider(Loc.T("adv.settle.flareDeg", "Settle Flare Angle (deg)"), ref physics.SettleFlareAngleDeg, 0f, 45f, baseline.SettleFlareAngleDeg, "settle_flare_deg");
                c |= DrawFloatSlider(Loc.T("adv.settle.damping", "Settle Damping"), ref physics.SettleDamping, 0.5f, 0.98f, baseline.SettleDamping, "settle_damping");
                c |= DrawFloatSlider(Loc.T("adv.settle.snapRootDist", "Pose Snap Root Dist"), ref physics.PoseSnapRootDistance, 0.05f, 2.0f, baseline.PoseSnapRootDistance, "snap_root_dist");
                c |= DrawFloatSlider(Loc.T("adv.settle.snapRootAngle", "Pose Snap Root Angle"), ref physics.PoseSnapRootAngleDeg, 15f, 180f, baseline.PoseSnapRootAngleDeg, "snap_root_angle");
                c |= DrawFloatSlider(Loc.T("adv.settle.snapThighAngle", "Pose Snap Thigh Angle"), ref physics.PoseSnapColliderAngleDeg, 15f, 180f, baseline.PoseSnapColliderAngleDeg, "snap_thigh_angle");
                return c;
            }, ref changed, ref unusedRebuild);

            DrawSectionCard("FakeWave", Loc.F("adv.fakeWave.title", "Fake Wave {0}", groupTag), physics, baseline, CopySection_FakeWave, () =>
            {
                bool c = false;
                c |= DrawToggle(Loc.T("adv.fakeWave.enable", "Is Fake Wave"), ref physics.IsFakeWave, baseline.IsFakeWave);
                if (physics.IsFakeWave)
                {
                    float dispSpeed = ResolveRuntimeFloat(target, groupId, SpcrSkirtTimeline.ParamPhysFakeWaveSpeed, physics.FakeWaveSpeed);
                    if (DrawFloatSlider(Loc.T("adv.fakeWave.speed", "Fake Wave Speed"), ref dispSpeed, 0f, 30f, baseline.FakeWaveSpeed, "fake_wave_speed",
                        SpcrSkirtTimeline.ParamPhysFakeWaveSpeed, -1, groupId) &&
                        target.BeginTimelinePhysicsEdit(physics, groupId, SkirtTimelineField.FakeWaveSpeed))
                    {
                        physics.FakeWaveSpeed = dispSpeed;
                        c = true;
                    }

                    float dispPower = ResolveRuntimeFloat(target, groupId, SpcrSkirtTimeline.ParamPhysFakeWavePower, physics.FakeWavePower);
                    if (DrawFloatSlider(Loc.T("adv.fakeWave.power", "Fake Wave Power"), ref dispPower, 0f, 0.5f, baseline.FakeWavePower, "fake_wave_power",
                        SpcrSkirtTimeline.ParamPhysFakeWavePower, -1, groupId) &&
                        target.BeginTimelinePhysicsEdit(physics, groupId, SkirtTimelineField.FakeWavePower))
                    {
                        physics.FakeWavePower = dispPower;
                        c = true;
                    }
                }
                return c;
            }, ref changed, ref unusedRebuild, timelineGroupId: groupId);

            if (changed)
            {
                if (isScratch) CommitScratchPhysicsForGroup(cfg, groupId);
                target.CommitManualEdit();
            }
        }

        /// <summary>Settings タブを描画する。変更内容に応じて、物理の再構築または設定の確定だけを行う。</summary>
        private void DrawSettingsTab(SpcrSkirtCharaController target, SPCRSkirtConfig cfg)
        {
            var baseline = _defaultConfigBaseline;
            bool changed = false;
            bool rebuildNeeded = false;

            // カード 0: インターフェース（言語と AutoTranslator ガード）
            DrawInterfaceCard();

            // カード 1: プリセットの作成・管理
            DrawCreatePresetCard(cfg);

            // カード 2: 物理グループ
            DrawGroupsSection(target, cfg, ref changed, ref rebuildNeeded);

            // カード 3: Surface Deform（Layer 2）
            DrawSectionCard("SurfaceDeform", Loc.T("settings.deform.title", "Surface Deform (Layer 2) [Character Global]"), cfg, baseline, CopySection_SurfaceDeform, () =>
            {
                bool c = false;
                bool dispDeform = cfg.EnableSurfaceDeform;
                if (DrawToggle(Loc.T("settings.deform.enable", "Enable Surface Deform (Layer 2)"), ref dispDeform, baseline.EnableSurfaceDeform,
                    SpcrSkirtTimeline.ParamDeformEnabled) && target.BeginTimelineDeformEnabledEdit())
                {
                    cfg.EnableSurfaceDeform = dispDeform;
                    c = true;
                }

                // キャラ共通の項目なので、選択中のグループではなく、キャラ全体の上書き → ルートの設定の順に表示する。
                float dispMargin = ResolveRuntimeFloat(target, string.Empty, SpcrSkirtTimeline.ParamDeformMargin, cfg.SurfaceDeformMargin);
                if (DrawFloatSlider(Loc.T("settings.deform.margin", "Surface Deform Margin"), ref dispMargin, 0f, 0.015f, baseline.SurfaceDeformMargin,
                    "sd_margin", SpcrSkirtTimeline.ParamDeformMargin) && target.BeginTimelineDeformEdit(SkirtTimelineField.DeformMargin))
                {
                    cfg.SurfaceDeformMargin = dispMargin;
                    c = true;
                }

                float dispMaxOffset = ResolveRuntimeFloat(target, string.Empty, SpcrSkirtTimeline.ParamDeformMaxOffset, cfg.SurfaceDeformMaxOffset);
                if (DrawFloatSlider(Loc.T("settings.deform.maxOffset", "Surface Deform Max Offset"), ref dispMaxOffset, 0.005f, 0.08f, baseline.SurfaceDeformMaxOffset,
                    "sd_max_offset", SpcrSkirtTimeline.ParamDeformMaxOffset) && target.BeginTimelineDeformEdit(SkirtTimelineField.DeformMaxOffset))
                {
                    cfg.SurfaceDeformMaxOffset = dispMaxOffset;
                    c = true;
                }

                c |= DrawIntSlider(Loc.T("settings.deform.smoothPasses", "Surface Deform Smooth Passes"), ref cfg.SurfaceDeformSmoothPasses, 1, 6, baseline.SurfaceDeformSmoothPasses, "sd_smooth_passes");
                c |= DrawFloatSlider(Loc.T("settings.deform.smoothStrength", "Surface Deform Smooth Strength"), ref cfg.SurfaceDeformSmoothStrength, 0f, 1f, baseline.SurfaceDeformSmoothStrength, "sd_smooth_strength");
                c |= DrawFloatSlider(Loc.T("settings.deform.returnSpeed", "Surface Deform Return Speed"), ref cfg.SurfaceDeformReturnSpeed, 2f, 30f, baseline.SurfaceDeformReturnSpeed, "sd_return_speed");
                c |= DrawToggle(Loc.T("settings.deform.updateTangents", "Surface Deform Update Tangents"), ref cfg.SurfaceDeformUpdateTangents, baseline.SurfaceDeformUpdateTangents);
                return c;
            }, ref changed, ref rebuildNeeded);

            // カード 4: 検出と追従
            DrawSectionCard("Detection", Loc.T("settings.detection.title", "Detection & Tracking [Character Global]"), cfg, baseline, CopySection_Detection, () =>
            {
                bool r = false;
                r |= DrawToggle(Loc.T("settings.detection.includeTop", "Include Top Clothes (objClothes[0])"), ref cfg.IncludeTopClothes, baseline.IncludeTopClothes);
                r |= DrawToggle(Loc.T("settings.detection.includeBot", "Include Bot Clothes (objClothes[1])"), ref cfg.IncludeBotClothes, baseline.IncludeBotClothes);
                r |= DrawToggle(Loc.T("settings.detection.includeAcc", "Include Accessory Skirts"), ref cfg.IncludeAccessorySkirts, baseline.IncludeAccessorySkirts);
                r |= DrawToggle(Loc.T("settings.detection.modHeuristic", "Enable MOD Skirt Heuristic"), ref cfg.EnableModHeuristic, baseline.EnableModHeuristic);
                r |= DrawToggle(Loc.T("settings.detection.autoTrimTail", "Auto Trim Unweighted Tail Bones"), ref cfg.AutoTrimUnweightedTail, baseline.AutoTrimUnweightedTail);
                changed |= DrawToggle(Loc.T("settings.detection.autoTrackParent", "Auto Track Parent Bone Edits"), ref cfg.AutoTrackParentBoneEdits, baseline.AutoTrackParentBoneEdits);
                r |= DrawIntSlider(Loc.T("settings.detection.modMinChains", "MOD Min Radial Chains"), ref cfg.ModMinRadialChains, 2, 16, baseline.ModMinRadialChains, "mod_min_chains");

                GUILayout.Label(Loc.T("settings.detection.excludedBones", "Excluded Bone Keywords (comma-separated)"), _theme.SmallMutedStyle);
                GUILayout.BeginHorizontal();
                _excludedBonesInput = GUILayout.TextField(_excludedBonesInput, _theme.TextFieldStyle);
                if (GUILayout.Button(Loc.T("common.apply", "Apply"), _theme.ButtonStyle, GUILayout.Width(64f)))
                {
                    cfg.ExcludedBoneKeywords = ParseCsv(_excludedBonesInput);
                    r = true;
                }
                GUILayout.EndHorizontal();

                if (r) rebuildNeeded = true;
                return false;
            }, ref changed, ref rebuildNeeded, sectionRequiresRebuild: true);

            // カード 5: キャプチャ
            DrawSectionCard("Capture", Loc.T("settings.capture.title", "Capture [Character Global]"), cfg, baseline, CopySection_Capture, () =>
            {
                return DrawToggle(Loc.T("settings.capture.exactStep", "Exact Capture Step (VideoExport)"), ref cfg.UseExactCaptureStep, baseline.UseExactCaptureStep);
            }, ref changed, ref rebuildNeeded);

            if (rebuildNeeded)
            {
                target.RebuildManualEdit(cfg);
            }
            else if (changed)
            {
                target.CommitManualEdit();
            }
        }

        /// <summary>表示言語の選択・言語ファイルの再読み込み・AutoTranslator の抑止を設定するカードを描画する。</summary>
        private void DrawInterfaceCard()
        {
            GUILayout.BeginVertical(_theme.CardStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("settings.interface.title", "Interface"), _theme.SectionTitleStyle, GUILayout.ExpandWidth(true));
            GUILayout.Label(
                Loc.F("settings.interface.activeLang", "Active: {0}", SpcrLocalization.ActiveLanguage.ToUpperInvariant()),
                _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();

            GUILayout.Space(3f);
            _theme.DrawDivider();
            GUILayout.Space(4f);

            // 1 行目: 言語のドロップダウン + 言語ファイルの再読み込み
            string configuredLang = SpcrSkirtPlugin.UiLanguage != null
                ? SpcrLocalizationCore.NormalizeConfiguredLanguage(SpcrSkirtPlugin.UiLanguage.Value)
                : SpcrLocalization.ConfiguredLanguage;

            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("settings.interface.language", "Language"), _theme.LabelStyle, GUILayout.Width(120f));
            _dropdown.DrawButton(
                "settings_ui_language",
                SpcrLocalization.GetLanguageOptionLabel(configuredLang),
                () => BuildLanguageSelectorOptions(configuredLang),
                selectedCode =>
                {
                    if (SpcrSkirtPlugin.UiLanguage != null)
                    {
                        SpcrSkirtPlugin.UiLanguage.Value = selectedCode;
                    }
                    SpcrLocalization.SetLanguage(selectedCode);
                    _statusMessage = Loc.F("status.langChanged", "Language set to '{0}'.", SpcrLocalization.ActiveLanguage);
                },
                width: 0f,
                buttonStyle: _theme.DropdownButtonStyle);

            GUILayout.Space(4f);
            if (GUILayout.Button(Loc.T("settings.interface.reloadLang", "Reload Lang"), _theme.ButtonStyle, GUILayout.Width(104f), GUILayout.Height(22f)))
            {
                SpcrLocalization.Reload();
                _statusMessage = Loc.F("status.langReloaded", "Reloaded language files ({0}).", SpcrLocalization.ActiveLanguage);
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            // 2 行目: AutoTranslator を抑止するトグル
            if (SpcrSkirtPlugin.BlockAutoTranslator != null)
            {
                bool nextBlock = _theme.DrawToggleSwitch(
                    Loc.T("settings.interface.blockXua", "Block AutoTranslator"),
                    SpcrSkirtPlugin.BlockAutoTranslator.Value);
                if (nextBlock != SpcrSkirtPlugin.BlockAutoTranslator.Value)
                {
                    SpcrSkirtPlugin.BlockAutoTranslator.Value = nextBlock;
                }
            }

            GUILayout.Label(
                Loc.T("settings.interface.langHint", "Custom JSON files can be placed in BepInEx/config/SPCRSkirt/lang/."),
                _theme.SmallMutedStyle);

            GUILayout.EndVertical();
        }

        /// <summary>言語の選択肢として、先頭の自動と、利用可能な言語を列挙する。</summary>
        private static List<DropdownOption> BuildLanguageSelectorOptions(string currentConfigured)
        {
            List<string> available = SpcrLocalization.GetAvailableLanguages();
            var list = new List<DropdownOption>(available.Count + 1);
            list.Add(new DropdownOption(
                SpcrLocalizationCore.AutoCode,
                SpcrLocalization.GetLanguageOptionLabel(SpcrLocalizationCore.AutoCode),
                string.Equals(currentConfigured, SpcrLocalizationCore.AutoCode, StringComparison.Ordinal)));

            for (int i = 0; i < available.Count; i++)
            {
                string code = available[i];
                list.Add(new DropdownOption(
                    code,
                    SpcrLocalization.GetLanguageOptionLabel(code),
                    string.Equals(currentConfigured, code, StringComparison.Ordinal)));
            }

            return list;
        }

        /// <summary>選択中グループの物理設定からのプリセット保存、既存プリセットの削除、組み込みプリセットの復元を行うカードを描画する。</summary>
        private void DrawCreatePresetCard(SPCRSkirtConfig cfg)
        {
            var presets = PresetManager.GetPresetNames();
            EnsureDeletePresetCandidateValid(presets);

            GUILayout.BeginVertical(_theme.CardStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.F("settings.preset.title", "Create Preset (from [{0}])", _selectedGroupId), _theme.SectionTitleStyle, GUILayout.ExpandWidth(true));
            GUILayout.Label(Loc.F("settings.preset.savedCount", "{0} saved", presets.Count), _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();

            GUILayout.Space(3f);
            _theme.DrawDivider();
            GUILayout.Space(4f);

            // 1 行目: 新しいプリセット名 + 保存
            GUILayout.BeginHorizontal();
            _newPresetName = GUILayout.TextField(_newPresetName ?? string.Empty, _theme.TextFieldStyle, GUILayout.ExpandWidth(true));
            if (GUILayout.Button(Loc.T("settings.preset.saveBtn", "Save Preset"), _theme.PrimaryButtonStyle, GUILayout.Width(108f)))
            {
                string prevSelected = GetSelectedPresetName(presets);
                var saveSource = GetDisplayPhysicsForGroup(cfg, _selectedGroupId, out _) ?? cfg;
                if (PresetManager.SavePreset(_newPresetName, saveSource))
                {
                    _presetBaselineCache.Clear();
                    RestoreSelectedPresetByName(prevSelected);
                    _statusMessage = PresetManager.Replaced
                        ? Loc.F("status.presetReplaced", "Updated preset '{0}' from group [{1}].", PresetManager.LastResult, _selectedGroupId)
                        : Loc.F("status.presetSaved", "Saved preset '{0}' from group [{1}].", PresetManager.LastResult, _selectedGroupId);
                }
                else
                {
                    _statusMessage = Loc.T("status.presetSaveFailed", "Preset not saved.") + " " + PresetManager.LastResult;
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            // 2 行目: 既存プリセットのドロップダウン + 保護付きの削除（その場で YES/NO を確認）
            bool isBuiltIn = PresetManager.IsBuiltInPreset(_deletePresetCandidate);
            string candidateLabel = string.IsNullOrEmpty(_deletePresetCandidate)
                ? Loc.T("common.parenNone", "(None)")
                : (isBuiltIn ? Loc.F("settings.preset.protectedSuffix", "{0} (protected)", _deletePresetCandidate) : _deletePresetCandidate);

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
                GUILayout.Label(Loc.T("settings.preset.deleteConfirm", "Delete?"), _theme.BoldLabelStyle, GUILayout.ExpandWidth(false));
                if (GUILayout.Button(Loc.T("common.yes", "YES"), _theme.DangerButtonStyle, GUILayout.Width(44f)))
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
                        _statusMessage = Loc.F("status.presetDeleted", "Deleted preset '{0}'.", toDelete);
                    }
                    else
                    {
                        _statusMessage = Loc.F("status.presetDeleteFailed", "Cannot delete preset '{0}'.", toDelete);
                    }
                }
                if (GUILayout.Button(Loc.T("common.no", "NO"), _theme.ButtonStyle, GUILayout.Width(48f)))
                {
                    _confirmingPresetDelete = false;
                }
            }
            else
            {
                bool canDelete = !string.IsNullOrEmpty(_deletePresetCandidate) && !isBuiltIn;
                GUI.enabled = canDelete;
                if (GUILayout.Button(Loc.T("common.delete", "Delete"), _theme.DangerButtonStyle, GUILayout.Width(72f)) && canDelete)
                {
                    _confirmingPresetDelete = true;
                }
                GUI.enabled = true;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            // 3 行目: 組み込みプリセットの復元
            GUILayout.BeginHorizontal();
            GUILayout.Label(
                Loc.T("settings.preset.builtInNote", "Built-in presets (MMDD_PleatedSkirt, MMDD_FlareSkirt, TightSkirt, SoftCloth) are protected."),
                _theme.SmallMutedStyle, GUILayout.ExpandWidth(true));
            if (GUILayout.Button(Loc.T("settings.preset.restoreBtn", "Restore Built-in"), _theme.DangerButtonStyle, GUILayout.Width(128f)))
            {
                string prevSelected = GetSelectedPresetName(presets);
                bool restored = PresetManager.ResetDefaultPresets();
                _presetBaselineCache.Clear();
                _numericBuffers.Clear();
                _confirmingPresetDelete = false;
                RestoreSelectedPresetByName(prevSelected);
                _statusMessage = restored ? Loc.T("status.presetsRestored", "Restored built-in default preset files.")
                    : Loc.F("status.presetsSkipped", "Skipped during restore: {0}", PresetManager.LastResult);
            }
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }

        /// <summary>左ペインで選択中のプリセット名を返す。選択がなければ空文字列。</summary>
        private string GetSelectedPresetName(IList<string> presets)
        {
            if (presets == null || presets.Count == 0) return string.Empty;
            if (_selectedPresetIndex >= 0 && _selectedPresetIndex < presets.Count)
            {
                return presets[_selectedPresetIndex];
            }
            return string.Empty;
        }

        /// <summary>
        /// プリセット一覧の更新後に、同じ名前のプリセットを選び直す。
        /// 見つからない場合は、選択番号を一覧の範囲内に収める。
        /// </summary>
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

        /// <summary>削除候補のプリセットが一覧にない場合は、先頭のプリセットへ切り替え、削除の確認を取り消す。</summary>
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

        /// <summary>削除候補の選択肢を作る。組み込みプリセットには保護されている旨を付ける。</summary>
        private List<DropdownOption> BuildPresetDeleteOptions(IList<string> presets)
        {
            var list = new List<DropdownOption>(presets.Count);
            for (int i = 0; i < presets.Count; i++)
            {
                string name = presets[i];
                bool builtIn = PresetManager.IsBuiltInPreset(name);
                string label = builtIn ? Loc.F("settings.preset.protectedSuffix", "{0} (protected)", PresetManager.Label(name)) : PresetManager.Label(name);
                bool sel = string.Equals(name, _deletePresetCandidate, StringComparison.Ordinal);
                list.Add(new DropdownOption(name, label, sel));
            }
            return list;
        }

        /// <summary>
        /// 物理グループの一覧と、グループの追加・削除・個別設定を描画する。
        /// Weight Cleanup の強さは <c>changed</c> を使わず、この中で直接設定を確定する。
        /// </summary>
        /// <param name="changed">設定の確定が必要な変更があった場合に true になる。</param>
        /// <param name="rebuildNeeded">物理の再構築が必要な変更があった場合に true になる。</param>
        private void DrawGroupsSection(SpcrSkirtCharaController target, SPCRSkirtConfig cfg, ref bool changed, ref bool rebuildNeeded)
        {
            cfg.EnsureGroupsNormalized();

            GUILayout.BeginVertical(_theme.CardStyle);
            GUILayout.Label(Loc.T("settings.groups.title", "Physics Groups"), _theme.SectionTitleStyle);
            GUILayout.Label(
                Loc.T("settings.groups.desc", "Groups unify skirt physics. Collider parts & outer push are managed in the Colliders window."),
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

                // 見出し: 表示名 [GroupId] + Default（保護）または削除ボタン
                GUILayout.BeginHorizontal();
                string title = string.IsNullOrEmpty(grp.DisplayName) ? grp.GroupId : grp.DisplayName;
                GUILayout.Label($"{title} [{grp.GroupId}]", _theme.BoldLabelStyle, GUILayout.ExpandWidth(true));

                if (isDefault)
                {
                    GUILayout.Label(Loc.T("settings.groups.defaultProtected", "Default (protected)"), _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
                }
                else if (GUILayout.Button(Loc.T("common.delete", "Delete"), _theme.DangerButtonStyle, GUILayout.Width(64f)))
                {
                    string removedId = grp.GroupId;
                    if (DeleteGroup(cfg, removedId))
                    {
                        if (string.Equals(_selectedGroupId, removedId, StringComparison.Ordinal))
                        {
                            _selectedGroupId = PhysicsGroupIds.Default;
                            _selectedSlotKey = string.Empty;
                        }
                        target.RemoveTimelineGroup(removedId);
                        InvalidateScratchPhysics();
                        _statusMessage = Loc.F("status.groupDeleted", "Deleted group '{0}'.", removedId);
                        changed = true;
                        rebuildNeeded = true;
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.EndVertical();
                    break;
                }
                GUILayout.EndHorizontal();

                // 表示名 + 読み取り専用のプリセット表示
                GUILayout.BeginHorizontal();
                GUILayout.Label(Loc.T("settings.groups.displayName", "Display Name"), _theme.SmallMutedStyle, GUILayout.Width(86f));
                string nextName = GUILayout.TextField(grp.DisplayName ?? string.Empty, _theme.TextFieldStyle, GUILayout.ExpandWidth(true));
                if (!string.Equals(nextName, grp.DisplayName, StringComparison.Ordinal))
                {
                    grp.DisplayName = nextName ?? string.Empty;
                    changed = true;
                }
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                GUILayout.Label(Loc.T("left.preset", "Preset"), _theme.SmallMutedStyle, GUILayout.Width(86f));
                string presetReadout;
                if (string.IsNullOrEmpty(grp.PresetName))
                {
                    presetReadout = grp.CustomPhysics != null
                        ? Loc.T("common.custom", "Custom")
                        : Loc.T("settings.groups.defaultPreset", "(Default)");
                }
                else
                {
                    presetReadout = grp.CustomPhysics != null
                        ? Loc.F("settings.groups.presetModified", "{0} (Modified)", grp.PresetName)
                        : grp.PresetName;
                }
                GUILayout.Label(presetReadout, _theme.MutedLabelStyle, GUILayout.ExpandWidth(true));
                GUILayout.EndHorizontal();

                // グループのフラグは 2 つだけ（Hand/Arm Outer Push はコライダーウィンドウへ移動済み）
                GUILayout.BeginHorizontal();
                bool nextAllowGrab = _theme.DrawToggleSwitch(Loc.T("settings.groups.allowGrab", "Allow Grab"), grp.AllowGrab, compact: true);
                if (nextAllowGrab != grp.AllowGrab)
                {
                    grp.AllowGrab = nextAllowGrab;
                    changed = true;
                    rebuildNeeded = true;
                }
                GUILayout.Space(14f);
                bool nextSurfaceDeform = _theme.DrawToggleSwitch(Loc.T("settings.groups.surfaceDeformL2", "Surface Deform (L2)"), grp.EnableSurfaceDeform, compact: true);
                if (nextSurfaceDeform != grp.EnableSurfaceDeform)
                {
                    grp.EnableSurfaceDeform = nextSurfaceDeform;
                    changed = true;
                    rebuildNeeded = true;
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();

                // Movable Limit Radius: OFF / ON のセグメント + ON のときだけスライダーを表示（即時反映・再構築なし）
                GUILayout.BeginHorizontal();
                GUILayout.Label(Loc.T("settings.groups.movableLimit", "Movable Limit Radius"), _theme.LabelStyle, GUILayout.Width(156f));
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
                    if (DrawFloatSlider(Loc.T("settings.groups.limitRadius", "  Limit Radius (m)"), ref r, 0.01f, 0.50f, 0.15f, "grpLimitRad_" + grp.GroupId))
                    {
                        grp.MovableLimitRadius = r;
                        changed = true;
                    }
                }

                GUILayout.BeginHorizontal();
                GUILayout.Label(Loc.T("settings.groups.weightCleanup", "Weight Cleanup"), _theme.LabelStyle, GUILayout.Width(156f));
                bool cleanupOff = grp.WeightCleanupStrength <= 0f;
                if (GUILayout.Button("OFF", cleanupOff ? _theme.SegActiveStyle : _theme.SegInactiveStyle, GUILayout.Width(44f)))
                {
                    if (!cleanupOff)
                    {
                        grp.WeightCleanupStrength = 0f;
                        _weightCleanupApplyPending = false;
                        _weightCleanupPendingTarget = null;
                        _weightCleanupConfig = null;
                        target.ConfirmWeightCleanupStrengths();
                        target.CommitManualEdit();
                    }
                }
                if (GUILayout.Button("ON", !cleanupOff ? _theme.SegActiveStyle : _theme.SegInactiveStyle, GUILayout.Width(44f)))
                {
                    if (cleanupOff)
                    {
                        grp.WeightCleanupStrength = 0.85f;
                        _weightCleanupApplyPending = false;
                        _weightCleanupPendingTarget = null;
                        _weightCleanupConfig = null;
                        target.ConfirmWeightCleanupStrengths();
                        target.CommitManualEdit();
                    }
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();

                if (grp.WeightCleanupStrength > 0f)
                {
                    float s = Mathf.Clamp(grp.WeightCleanupStrength, 0.05f, 1.00f);
                    if (DrawFloatSlider(Loc.T("settings.groups.weightCleanupStrength", "  Cleanup Strength"), ref s, 0.05f, 1.00f, 0.85f, "grpWeightClean_" + grp.GroupId))
                    {
                        grp.WeightCleanupStrength = s;
                        target.CommitManualEdit(deferPhysics: true);
                        _weightCleanupGeneration = target.Outfit.Generation;
                        _weightCleanupConfig = target.Config;
                        _weightCleanupApplyPending = true;
                        _weightCleanupPendingTime = Time.realtimeSinceStartup;
                        _weightCleanupPendingTarget = target;
                    }

                    Event wcEv = Event.current;
                    if (_weightCleanupApplyPending
                        && _weightCleanupPendingTarget == target
                        && wcEv != null
                        && (wcEv.type == EventType.MouseUp || wcEv.rawType == EventType.MouseUp))
                    {
                        FlushPendingWeightCleanupApply();
                    }

                    GUILayout.Label(Loc.T("settings.groups.weightCleanupHint", "  Applies on release (0.15s debounce)."), _theme.SmallMutedStyle);
                }

                // 実行順: Default / AfterDefault
                GUILayout.BeginHorizontal();
                GUILayout.Label(Loc.T("settings.groups.execOrder", "Execution Order"), _theme.LabelStyle, GUILayout.Width(156f));
                if (GUILayout.Button(Loc.T("settings.groups.orderDefault", "Default"), grp.ExecutionOrder == 0 ? _theme.SegActiveStyle : _theme.SegInactiveStyle, GUILayout.Width(76f)))
                {
                    if (grp.ExecutionOrder != 0)
                    {
                        grp.ExecutionOrder = 0;
                        changed = true;
                        rebuildNeeded = true;
                    }
                }
                if (GUILayout.Button(Loc.T("settings.groups.orderAfterDefault", "AfterDefault"), grp.ExecutionOrder == 1 ? _theme.SegActiveStyle : _theme.SegInactiveStyle, GUILayout.Width(108f)))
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

            // グループの追加行
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            _newGroupName = GUILayout.TextField(_newGroupName ?? string.Empty, _theme.TextFieldStyle, GUILayout.ExpandWidth(true));
            if (GUILayout.Button(Loc.T("settings.groups.addBtn", "Add Group"), _theme.PrimaryButtonStyle, GUILayout.Width(108f)))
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
                    _statusMessage = Loc.F("status.groupAdded", "Added group '{0}'.", id);
                    changed = true;
                    rebuildNeeded = true;
                }
                else
                {
                    _statusMessage = Loc.T("status.groupInvalidName", "Group name is empty or invalid (use ASCII letters/digits/_).");
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }

        /// <summary>表示名から、既存のグループと重複しないグループ ID を作る。重複する場合は末尾に番号を付ける。</summary>
        /// <returns>作成した ID。使える文字がない場合や、空き番号がない場合は null。</returns>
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

        /// <summary>表示名から、グループ ID に使える文字（ASCII の英数字と「_」）だけを取り出す。</summary>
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

        /// <summary>グループを削除し、参照していたスロットを OFF に、Grab の対象グループを自動に戻す。</summary>
        /// <returns>削除できたか。Default グループは保護されているため常に false。</returns>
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

        /// <summary>Timeline で動く値を表示へ反映するため、グループの現在の実値を返す。取得できなければ設定値を返す。</summary>
        /// <param name="fallback">実値を取得できない場合に使う設定値。</param>
        private static float ResolveRuntimeFloat(SpcrSkirtCharaController target, string groupId, string paramId, float fallback)
        {
            if (target != null && target.TryGetTimelineGroupFloat(groupId, paramId, out float runtimeVal))
            {
                return runtimeVal;
            }
            return fallback;
        }

        /// <summary>Timeline で動く値を表示へ反映するため、グループの現在のベクトル値を返す。取得できなければ設定値を返す。</summary>
        /// <param name="fallback">実値を取得できない場合に使う設定値。</param>
        private static Vector3 ResolveRuntimeVector(SpcrSkirtCharaController target, string groupId, string paramId, Vector3 fallback)
        {
            if (target != null && target.TryGetTimelineGroupVector(groupId, paramId, out Vector3 runtimeVal))
            {
                return runtimeVal;
            }
            return fallback;
        }
    }
}
