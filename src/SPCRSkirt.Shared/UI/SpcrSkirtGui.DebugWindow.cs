using System;
using System.Globalization;
using SPCR;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using SPCRSkirt.Localization;
using UnityEngine;

namespace SPCRSkirt.UI
{
    /// <summary>
    /// <c>SpcrSkirtGui</c> のデバッグウィンドウ（Debug &amp; Info）を描画する部分。
    /// 性能の計測値、最適化の切り替え、診断ログの出力、対象キャラの有効グループ一覧を扱う。
    /// </summary>
    public partial class SpcrSkirtGui
    {
        /// <summary>デバッグウィンドウの本体を 4 枚のカードで描画する。対象キャラがいない場合は案内だけを表示する。</summary>
        private void DrawDebugWindow(int id)
        {
            bool xuaBlocked = AutoTranslatorGuard.Begin();
            try
            {
                _activeWindowTag = "dbg";
                try
                {
                    var target = ResolveAndSyncTarget();
                    DrawDebugWindowHeader(target);

                    if (target == null)
                    {
                        GUILayout.BeginVertical(_theme.CardStyle, GUILayout.ExpandHeight(true));
                        GUILayout.Label(Loc.T("subwin.noTarget", "No character target."), _theme.MutedLabelStyle);
                        GUILayout.EndVertical();
                        DrawSubWindowFooter();
                        _theme?.DrawResizeGrip(_debugWindowRect);
                        GUI.DragWindow(new Rect(0f, 0f, _debugWindowRect.width, HeaderDragHeight));
                        return;
                    }

                    float innerWidth = Mathf.Max(260f, _debugWindowRect.width - 36f);
                    float groupTitleWidth = Mathf.Max(140f, innerWidth - 16f - 68f);

                    _debugScrollPos = GUILayout.BeginScrollView(
                        _debugScrollPos,
                        false,
                        true,
                        GUIStyle.none,
                        GUI.skin.verticalScrollbar,
                        GUIStyle.none,
                        GUILayout.ExpandHeight(true));

                    GUILayout.BeginVertical(GUILayout.Width(innerWidth), GUILayout.MaxWidth(innerWidth));

                    // カード 1: 性能（動作中の全 SPCR）
                    var jm = SPCRJointDynamicsJobManager.Instance;
                    GUILayout.BeginVertical(_theme.CardStyle, GUILayout.Width(innerWidth));
                    GUILayout.Label(Loc.T("debug.perf.title", "Performance (All Active SPCR)"), _theme.SectionTitleStyle);
                    GUILayout.Space(2f);

                    GUILayout.BeginHorizontal();
                    DrawStatTile(Loc.T("debug.perf.lastAvg", "Last / Avg"), $"{jm.LastFrameMs:F2} / {jm.AvgFrameMs:F2} ms");
                    DrawStatTile(Loc.T("debug.perf.updateLate", "Update / Late"), $"{jm.UpdateTickCount} / {jm.LateUpdateTickCount}");
                    GUILayout.EndHorizontal();

                    GUILayout.BeginHorizontal();
                    DrawStatTile(Loc.T("debug.perf.bonesCols", "Bones / Cols"), $"{jm._DynamicsBoneCount} | {jm._DynamicsColliderCount}");
                    DrawStatTile(Loc.T("debug.perf.captureFps", "captureFramerate"), Time.captureFramerate.ToString(CultureInfo.InvariantCulture));
                    GUILayout.EndHorizontal();

                    GUILayout.Space(3f);
                    bool mainThread = _theme.DrawToggleSwitch(Loc.T("debug.perf.forceMainThread", "Force Main-Thread (No JobSystem)"), SPCRJointDynamicsJob.ForceMainThread);
                    if (mainThread != SPCRJointDynamicsJob.ForceMainThread)
                    {
                        SPCRJointDynamicsJob.ForceMainThread = mainThread;
                    }

                    bool skipInitBp = _theme.DrawToggleSwitch(Loc.T("debug.perf.p2a", "Skip Initial Broadphase (P-2a)"), SPCRJointDynamicsJob.SkipRedundantInitialBroadphase);
                    if (skipInitBp != SPCRJointDynamicsJob.SkipRedundantInitialBroadphase)
                    {
                        SPCRJointDynamicsJob.SkipRedundantInitialBroadphase = skipInitBp;
                        if (SpcrSkirtPlugin.SkipInitialBroadphaseConfig != null)
                        {
                            SpcrSkirtPlugin.SkipInitialBroadphaseConfig.Value = skipInitBp;
                        }
                    }

                    bool compactCols = _theme.DrawToggleSwitch(Loc.T("debug.perf.p2b", "Compact Active Colliders (P-2b)"), SPCRJointDynamicsJob.CompactActiveColliders);
                    if (compactCols != SPCRJointDynamicsJob.CompactActiveColliders)
                    {
                        SPCRJointDynamicsJob.CompactActiveColliders = compactCols;
                        if (SpcrSkirtPlugin.CompactActiveCollidersConfig != null)
                        {
                            SpcrSkirtPlugin.CompactActiveCollidersConfig.Value = compactCols;
                        }
                    }
                    GUILayout.EndVertical();

                    // カード 2: Surface Deform（Layer 2）
                    GUILayout.BeginVertical(_theme.CardStyle, GUILayout.Width(innerWidth));
                    GUILayout.Label(Loc.T("debug.deform.title", "Surface Deform (Layer 2)"), _theme.SectionTitleStyle);
                    var deformManager = SkirtSurfaceDeformManager.Instance;
                    if (deformManager == null)
                    {
                        GUILayout.Label(Loc.T("debug.deform.notCreated", "Manager: not created"), _theme.SmallMutedStyle);
                    }
                    else
                    {
                        GUILayout.Space(2f);
                        GUILayout.BeginHorizontal();
                        DrawStatTile(Loc.T("debug.deform.lastAvg", "Layer2 Last / Avg"), $"{deformManager.LastFrameMs:F2} / {deformManager.AvgFrameMs:F2} ms");
                        DrawStatTile(Loc.T("debug.deform.vertsReg", "Verts / Reg"), $"{deformManager.ActiveVertexCount} | {deformManager.RegisteredCount}");
                        GUILayout.EndHorizontal();

                        GUILayout.BeginHorizontal();
                        DrawStatTile(Loc.T("debug.deform.restActive", "Rest / Active"), $"{deformManager.StateRestCount} | {deformManager.StateActiveCount}");
                        DrawStatTile(Loc.T("debug.deform.settledSusp", "Settled / Susp"), $"{deformManager.StateSettledCount} | {deformManager.StateSuspendedCount}");
                        GUILayout.EndHorizontal();
                    }

                    GUILayout.Space(3f);
                    bool skipSurface = _theme.DrawToggleSwitch(Loc.T("debug.deform.p3a", "Skip Unused Surface Build (P-3a)"), SkirtPipelineDiagnostics.SkipUnusedSurfaceBuild);
                    if (skipSurface != SkirtPipelineDiagnostics.SkipUnusedSurfaceBuild)
                    {
                        // 設定項目が紐付いている場合は、SettingChanged を通じてフラグの同期と計測セッションの分割が行われる
                        var p3aConfig = SpcrSkirtPlugin.SkipUnusedSurfaceBuildConfig;
                        if (p3aConfig != null) p3aConfig.Value = skipSurface;
                        if (SkirtPipelineDiagnostics.SkipUnusedSurfaceBuild != skipSurface)
                        {
                            SkirtPipelineDiagnostics.SkipUnusedSurfaceBuild = skipSurface;
                            SkirtPipelineDiagnostics.NotifyOptimizationFlagsChanged();
                        }
                    }
                    bool shareSurface = _theme.DrawToggleSwitch(Loc.T("debug.deform.p3b", "Share Surface Collider Cache (P-3b)"), SkirtPipelineDiagnostics.ShareSurfaceColliderCache);
                    if (shareSurface != SkirtPipelineDiagnostics.ShareSurfaceColliderCache)
                    {
                        var p3bConfig = SpcrSkirtPlugin.ShareSurfaceColliderCacheConfig;
                        if (p3bConfig != null) p3bConfig.Value = shareSurface;
                        if (SkirtPipelineDiagnostics.ShareSurfaceColliderCache != shareSurface)
                        {
                            SkirtPipelineDiagnostics.ShareSurfaceColliderCache = shareSurface;
                            SkirtPipelineDiagnostics.NotifyOptimizationFlagsChanged();
                        }
                    }
                    GUILayout.EndVertical();

                    // カード 3: デバッグ描画とログ（ダンプボタンのみ。デバッグ線と 13 色の凡例はメインウィンドウ下部のバーにある）
                    GUILayout.BeginVertical(_theme.CardStyle, GUILayout.Width(innerWidth));
                    GUILayout.Label(Loc.T("debug.log.title", "Debug Draw & Log"), _theme.SectionTitleStyle);
                    GUILayout.Space(3f);
                    if (GUILayout.Button(Loc.T("debug.log.dumpBtn", "Dump Skirt & Collider Info to Log"), _theme.ButtonStyle, GUILayout.ExpandWidth(true)))
                    {
                        target.DumpDiagnosticsToLog();
                        _statusMessage = Loc.T("status.dumpedDiagnostics", "Dumped diagnostics to output_log.txt & diagnostics.txt.");
                    }
                    GUILayout.EndVertical();

                    // カード 4: 対象キャラの有効グループ
                    GUILayout.BeginVertical(_theme.CardStyle, GUILayout.Width(innerWidth));
                    GUILayout.Label(Loc.T("debug.groups.title", "Active Groups on Target"), _theme.SectionTitleStyle);
                    GUILayout.Space(2f);
                    var instances = target.ActiveInstances;
                    if (instances.Count == 0)
                    {
                        GUILayout.Label(Loc.T("debug.groups.none", "(None active)"), _theme.SmallMutedStyle);
                    }
                    else
                    {
                        for (int i = 0; i < instances.Count; i++)
                        {
                            var inst = instances[i];
                            bool active = inst.Controller != null && inst.Controller.isActiveAndEnabled;
                            bool jobInit = inst.Controller != null && inst.Controller.IsJobInitialized;
                            string depthText = inst.EffectiveMaxDepth >= 2 ? inst.EffectiveMaxDepth.ToString(CultureInfo.InvariantCulture) : Loc.T("common.auto", "Auto");
                            GUILayout.BeginVertical(_theme.SubCardStyle);
                            GUILayout.BeginHorizontal();
                            GUILayout.Label(inst.GroupId, _theme.BoldWrappedLabelStyle, GUILayout.Width(groupTitleWidth));
                            GUILayout.FlexibleSpace();
                            GUILayout.Label(
                                inst.UsesCustomSlotPhysics ? Loc.T("common.custom", "Custom") : Loc.T("debug.groups.shared", "Shared"),
                                _theme.BadgeStyle, GUILayout.ExpandWidth(false));
                            GUILayout.EndHorizontal();
                            GUILayout.Label($"Pts: {inst.PointCount} | Trim: {inst.TrimmedBoneCount} | Cst: {inst.ConstraintCount} | Col: {inst.ColliderCount} | Depth: {depthText}", _theme.SmallMutedStyle);
                            GUILayout.Label($"Active: {active} | JobInit: {jobInit}", _theme.SmallMutedStyle);
                            if (inst.Controller != null)
                            {
                                GUILayout.Label(inst.Controller.GetJobDebugTelemetry(), _theme.SmallMutedStyle);
                            }
                            GUILayout.EndVertical();
                        }
                    }
                    GUILayout.EndVertical();

                    GUILayout.EndVertical();
                    GUILayout.EndScrollView();

                    DrawSubWindowFooter();
                    _theme?.DrawResizeGrip(_debugWindowRect);
                }
                catch (Exception ex)
                {
                    if (!ex.Message.Contains("GUILayout"))
                    {
                        SpcrSkirtPlugin.Log?.LogError($"[{Title}] Debug GUI error: {ex}");
                    }
                }

                GUI.DragWindow(new Rect(0f, 0f, _debugWindowRect.width, HeaderDragHeight));
            }
            finally
            {
                AutoTranslatorGuard.End(xuaBlocked);
            }
        }

        /// <summary>デバッグウィンドウのヘッダー（タイトル・バージョン・対象キャラ名・閉じるボタン）を描画する。</summary>
        private void DrawDebugWindowHeader(SpcrSkirtCharaController target)
        {
            GUILayout.BeginHorizontal(_theme.CompactHeaderStyle);
            GUILayout.Label(Loc.T("subwin.debugInfo", "Debug & Info"), _theme.AppTitleStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(4f);
            GUILayout.Label("v" + SpcrSkirtPlugin.Version, _theme.VersionStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(6f);

            string badgeText = target != null
                ? Loc.F("header.target", "Target: {0}", GetCharaDisplayName(target))
                : Loc.T("header.noTarget", "No Target");
            GUILayout.Label(badgeText, _theme.BadgeStyle, GUILayout.MaxWidth(150f));

            GUILayout.FlexibleSpace();
            if (GUILayout.Button("X", _theme.CloseButtonStyle, GUILayout.Width(24f), GUILayout.Height(22f)))
            {
                _showDebugWindow = false;
            }
            GUILayout.EndHorizontal();
        }
    }
}
