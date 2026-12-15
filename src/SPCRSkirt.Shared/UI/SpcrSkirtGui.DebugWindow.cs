using System;
using System.Globalization;
using SPCR;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using UnityEngine;

namespace SPCRSkirt.UI
{
    public partial class SpcrSkirtGui
    {
        private void DrawDebugWindow(int id)
        {
            _activeWindowTag = "dbg";
            try
            {
                var target = ResolveAndSyncTarget();
                DrawDebugWindowHeader(target);

                if (target == null)
                {
                    GUILayout.BeginVertical(_theme.CardStyle, GUILayout.ExpandHeight(true));
                    GUILayout.Label("No character target.", _theme.MutedLabelStyle);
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

                // Card 1: Performance (All Active SPCR)
                var jm = SPCRJointDynamicsJobManager.Instance;
                GUILayout.BeginVertical(_theme.CardStyle, GUILayout.Width(innerWidth));
                GUILayout.Label("Performance (All Active SPCR)", _theme.SectionTitleStyle);
                GUILayout.Space(2f);

                GUILayout.BeginHorizontal();
                DrawStatTile("Last / Avg", $"{jm.LastFrameMs:F2} / {jm.AvgFrameMs:F2} ms");
                DrawStatTile("Update / Late", $"{jm.UpdateTickCount} / {jm.LateUpdateTickCount}");
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                DrawStatTile("Bones / Cols", $"{jm._DynamicsBoneCount} | {jm._DynamicsColliderCount}");
                DrawStatTile("captureFramerate", Time.captureFramerate.ToString(CultureInfo.InvariantCulture));
                GUILayout.EndHorizontal();

                GUILayout.Space(3f);
                bool mainThread = _theme.DrawToggleSwitch("Force Main-Thread (No JobSystem)", SPCRJointDynamicsJob.ForceMainThread);
                if (mainThread != SPCRJointDynamicsJob.ForceMainThread)
                {
                    SPCRJointDynamicsJob.ForceMainThread = mainThread;
                }
                GUILayout.EndVertical();

                // Card 2: Surface Deform (Layer 2)
                GUILayout.BeginVertical(_theme.CardStyle, GUILayout.Width(innerWidth));
                GUILayout.Label("Surface Deform (Layer 2)", _theme.SectionTitleStyle);
                var deformManager = SkirtSurfaceDeformManager.Instance;
                if (deformManager == null)
                {
                    GUILayout.Label("Manager: not created", _theme.SmallMutedStyle);
                }
                else
                {
                    GUILayout.Space(2f);
                    GUILayout.BeginHorizontal();
                    DrawStatTile("Layer2 Last / Avg", $"{deformManager.LastFrameMs:F2} / {deformManager.AvgFrameMs:F2} ms");
                    DrawStatTile("Verts / Reg", $"{deformManager.ActiveVertexCount} | {deformManager.RegisteredCount}");
                    GUILayout.EndHorizontal();

                    GUILayout.BeginHorizontal();
                    DrawStatTile("Rest / Active", $"{deformManager.StateRestCount} | {deformManager.StateActiveCount}");
                    DrawStatTile("Settled / Susp", $"{deformManager.StateSettledCount} | {deformManager.StateSuspendedCount}");
                    GUILayout.EndHorizontal();
                }
                GUILayout.EndVertical();

                // Card 3: Debug Draw & Log (Dump button only; Debug Lines & 13-color legend live in Main bottom bar)
                GUILayout.BeginVertical(_theme.CardStyle, GUILayout.Width(innerWidth));
                GUILayout.Label("Debug Draw & Log", _theme.SectionTitleStyle);
                GUILayout.Space(3f);
                if (GUILayout.Button("Dump Skirt & Collider Info to Log", _theme.ButtonStyle, GUILayout.ExpandWidth(true)))
                {
                    target.DumpDiagnosticsToLog();
                    _statusMessage = "Dumped diagnostics to output_log.txt & diagnostics.txt.";
                }
                GUILayout.EndVertical();

                // Card 4: Active Groups on Target
                GUILayout.BeginVertical(_theme.CardStyle, GUILayout.Width(innerWidth));
                GUILayout.Label("Active Groups on Target", _theme.SectionTitleStyle);
                GUILayout.Space(2f);
                var instances = target.ActiveInstances;
                if (instances.Count == 0)
                {
                    GUILayout.Label("(None active)", _theme.SmallMutedStyle);
                }
                else
                {
                    for (int i = 0; i < instances.Count; i++)
                    {
                        var inst = instances[i];
                        bool active = inst.Controller != null && inst.Controller.isActiveAndEnabled;
                        bool jobInit = inst.Controller != null && inst.Controller.IsJobInitialized;
                        string depthText = inst.EffectiveMaxDepth >= 2 ? inst.EffectiveMaxDepth.ToString(CultureInfo.InvariantCulture) : "Auto";
                        GUILayout.BeginVertical(_theme.SubCardStyle);
                        GUILayout.BeginHorizontal();
                        GUILayout.Label(inst.GroupId, _theme.BoldWrappedLabelStyle, GUILayout.Width(groupTitleWidth));
                        GUILayout.FlexibleSpace();
                        GUILayout.Label(inst.UsesCustomSlotPhysics ? "Custom" : "Shared", _theme.BadgeStyle, GUILayout.ExpandWidth(false));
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

        private void DrawDebugWindowHeader(SpcrSkirtCharaController target)
        {
            GUILayout.BeginHorizontal(_theme.CompactHeaderStyle);
            GUILayout.Label("Debug & Info", _theme.AppTitleStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(4f);
            GUILayout.Label("v" + SpcrSkirtPlugin.Version, _theme.VersionStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(6f);

            string badgeText = target != null ? $"Target: {GetCharaDisplayName(target)}" : "No Target";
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
