using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SPCRSkirt.Compat;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using SPCRSkirt.Timeline;
using KKAPI.Maker;
using KKAPI.Studio;
using KKAPI.Utilities;
using SPCR;
using Studio;
using UnityEngine;

namespace SPCRSkirt.UI
{
    public class SpcrSkirtGui : ImguiWindow<SpcrSkirtGui>
    {
        private enum Tab
        {
            Basic,
            Advanced,
            Colliders,
            Grab,
            Settings
        }

        private const float LeftPaneWidth = 248f;
        private const float RightDebugWidth = 296f;
        private const float PaneScrollCooldownSec = 0.45f;
        private const float SliderHoverDwellSec = 0.20f;

        private Tab _currentTab = Tab.Basic;
        private bool _showDebugPane = false;
        private bool _debugSelectedSlotOnly = false;
        private string _selectedSlotKey = string.Empty;

        private Vector2 _leftScrollPos;
        private Vector2 _centerScrollPos;
        private Vector2 _debugScrollPos;

        private float _lastCenterScrollTime = -10f;
        private string _hoveredSliderKey = string.Empty;
        private float _hoveredSliderSince = -10f;
        private bool _anySliderHoveredThisRepaint;
        private int _pendingWin32HWheelSteps;
        private Rect _centerScrollViewRect;
        private bool _mouseInCenterScrollView = true;

        private int _selectedCharaFallbackIndex;
        private int _selectedPresetIndex;
        private string _newPresetName = "CustomSkirt";
        private string _xmlDirInput = "";
        private string _xmlFileName = "skirt_config.xml";
        private string _statusMessage = "";
        private string _excludedBonesInput = "";
        private string _newGroupName = "";
        private SpcrSkirtCharaController _lastTarget;
        private SpcrSkirtCharaController _lastSlotRefreshTarget;
        private OCIChar _timelineOci;
        private SpcrSkirtCharaController _timelineOciOwner;
        private readonly Dictionary<string, string> _numericBuffers = new Dictionary<string, string>();
        private readonly Dictionary<string, SPCRSkirtConfig> _presetBaselineCache = new Dictionary<string, SPCRSkirtConfig>(StringComparer.Ordinal);
        private readonly SPCRSkirtConfig _defaultConfigBaseline = new SPCRSkirtConfig();

        private SPCRSkirtConfig _sectionClipboard;
        private string _sectionClipboardId;

        // Custom (internal Detach) slots edit a throwaway snapshot so the global config is never mutated,
        // and CustomPhysics is only materialized once the user actually changes a value.
        private SPCRSkirtConfig _scratchPhysics;
        private string _scratchPhysicsKey = string.Empty;
        private bool _showOtherGroups = false;
        private bool _showSingleChain = false;

        private SpcrSkirtTheme _theme;

        public string SelectedSlotKey => _selectedSlotKey;
        public bool DebugSelectedSlotOnly => _debugSelectedSlotOnly;

        protected override void OnEnable()
        {
            Title = SpcrSkirtPlugin.PluginName + " v" + SpcrSkirtPlugin.Version;
            MinimumSize = new Vector2(680f, 400f);
            if (string.IsNullOrEmpty(_xmlDirInput) && SpcrSkirtPlugin.ExportDirectory != null)
            {
                _xmlDirInput = SpcrSkirtPlugin.ExportDirectory.Value;
            }
            _pendingWin32HWheelSteps = 0;
            Win32HWheelHook.Install();
            base.OnEnable();
        }

        private void OnDisable()
        {
            _pendingWin32HWheelSteps = 0;
            Win32HWheelHook.Uninstall();
        }

        private void OnDestroy()
        {
            Win32HWheelHook.Uninstall();
            if (_theme != null)
            {
                _theme.Dispose();
                _theme = null;
            }
        }

        private void Update()
        {
            if (!Win32HWheelHook.IsInstalled)
            {
                Win32HWheelHook.Install();
            }

            int steps = Win32HWheelHook.ConsumeSteps();
            if (steps != 0)
            {
                Vector2 guiMouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
                if (WindowRect.Contains(guiMouse))
                {
                    _pendingWin32HWheelSteps += steps;
                }
            }
        }

        protected override Rect GetDefaultWindowRect(Rect screenRect)
        {
            float w = 840f;
            float h = Mathf.Clamp(700f, 400f, screenRect.height - 80f);
            float x = Mathf.Clamp(200f, 10f, Mathf.Max(10f, screenRect.width - w - 10f));
            return new Rect(x, 48f, w, h);
        }

        private void EnsureTheme()
        {
            bool wantLight = SpcrSkirtPlugin.UseLightTheme != null && SpcrSkirtPlugin.UseLightTheme.Value;
            if (_theme == null || _theme.IsLight != wantLight)
            {
                _theme?.Dispose();
                _theme = new SpcrSkirtTheme(wantLight, IMGUIUtils.SolidBackgroundGuiSkin);
            }
        }

        protected override void OnGUI()
        {
            EnsureTheme();
            var prevSkin = GUI.skin;
            GUI.skin = _theme.Skin;

            WindowRect = GUILayout.Window(WindowId, WindowRect, DrawThemedWindow, string.Empty, _theme.WindowStyle);
            if (WindowRect.width < MinimumSize.x)
            {
                var rect = WindowRect;
                rect.width = MinimumSize.x;
                WindowRect = rect;
            }
            if (WindowRect.height < MinimumSize.y)
            {
                var rect = WindowRect;
                rect.height = MinimumSize.y;
                WindowRect = rect;
            }

            GUI.skin = prevSkin;
        }

        private void DrawThemedWindow(int id)
        {
            try
            {
                DrawContents();
                IMGUIUtils.DrawTooltip(WindowRect);
            }
            catch (Exception ex)
            {
                if (!ex.Message.Contains("GUILayout"))
                {
                    SpcrSkirtPlugin.Log?.LogError($"[{Title}] GUI error: {ex}");
                }
            }

            WindowRect = IMGUIUtils.DragResizeEatWindow(id, WindowRect);
        }

        private void ResizeWindowWidth(float delta)
        {
            float maxW = Mathf.Max(MinimumSize.x, Screen.width - 20f);
            float nextW = Mathf.Clamp(WindowRect.width + delta, MinimumSize.x, maxW);
            float nextX = Mathf.Clamp(WindowRect.x, 10f, Mathf.Max(10f, Screen.width - nextW - 10f));
            WindowRect = new Rect(nextX, WindowRect.y, nextW, WindowRect.height);
        }

        private void ToggleDebugPane()
        {
            _showDebugPane = !_showDebugPane;
            ResizeWindowWidth(_showDebugPane ? RightDebugWidth : -RightDebugWidth);
        }

        public SpcrSkirtCharaController ResolveTargetController()
        {
            if (StudioAPI.InsideStudio)
            {
                return StudioAPI.GetSelectedControllers<SpcrSkirtCharaController>().FirstOrDefault();
            }

            if (MakerAPI.InsideAndLoaded)
            {
                var cha = MakerAPI.GetCharacterControl();
                if (cha != null)
                {
                    var ctrl = cha.GetComponent<SpcrSkirtCharaController>();
                    if (ctrl != null) return ctrl;
                }
            }

            var all = SpcrSkirtCharaController.AllControllers;
            if (all.Count == 0) return null;
            if (_selectedCharaFallbackIndex >= all.Count) _selectedCharaFallbackIndex = 0;
            return all[_selectedCharaFallbackIndex];
        }

        private SPCRSkirtConfig GetPhysicsBaseline(SPCRSkirtConfig physics)
        {
            string name = physics != null ? physics.PresetName : null;
            if (string.IsNullOrEmpty(name)) return _defaultConfigBaseline;

            if (!_presetBaselineCache.TryGetValue(name, out var cached))
            {
                cached = PresetManager.LoadPreset(name);
                _presetBaselineCache[name] = cached;
            }
            return cached ?? _defaultConfigBaseline;
        }

        protected override void DrawContents()
        {
            var target = ResolveTargetController();
            if (target != _lastTarget)
            {
                _lastTarget = target;
                _selectedSlotKey = string.Empty;
                InvalidateScratchPhysics();
                SyncTextBuffers(target);
            }

            if (string.IsNullOrEmpty(_xmlDirInput) && SpcrSkirtPlugin.ExportDirectory != null)
            {
                _xmlDirInput = SpcrSkirtPlugin.ExportDirectory.Value;
            }

            if (target == null)
            {
                DrawTopHeader(null);
                GUILayout.BeginVertical(_theme.CardStyle, GUILayout.ExpandHeight(true));
                GUILayout.Label(
                    StudioAPI.InsideStudio ? "No character selected in Workspace." : "No character found in scene.",
                    _theme.MutedLabelStyle);
                GUILayout.EndVertical();
                return;
            }

            var cfg = target.Config;
            if (!cfg.Enabled && target.DetectedSkirtSlots.Count == 0 && target.ChaControl != null && target != _lastSlotRefreshTarget)
            {
                _lastSlotRefreshTarget = target;
                target.RefreshDetectedSlots();
            }

            EnsureSelectedSlotValid(target, cfg);
            string selectedSlotLabel = ResolveSelectedSlotLabel(target, out string scopeTag);

            DrawTopHeader(target);

            // Main horizontal split: Left + Center | Optional Right Debug Pane
            GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));

            GUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            DrawLeftPane(target, cfg, selectedSlotLabel);
            GUILayout.Space(6f);
            DrawCenterPane(target, cfg, selectedSlotLabel, scopeTag);
            GUILayout.EndHorizontal();

            DrawFooter(selectedSlotLabel);
            GUILayout.EndVertical();

            if (_showDebugPane)
            {
                GUILayout.Space(6f);
                DrawDebugPane(target);
            }

            GUILayout.EndHorizontal();
        }

        private void EnsureSelectedSlotValid(SpcrSkirtCharaController target, SPCRSkirtConfig cfg)
        {
            var slots = target.DetectedSkirtSlots;
            if (slots.Count == 0)
            {
                _selectedSlotKey = string.Empty;
                return;
            }

            for (int i = 0; i < slots.Count; i++)
            {
                if (string.Equals(slots[i].SlotKey, _selectedSlotKey, StringComparison.Ordinal))
                    return;
            }

            // Prefer system A slots, then any slot that is not currently excluded.
            for (int i = 0; i < slots.Count; i++)
            {
                if (!slots[i].IsIndependent)
                {
                    _selectedSlotKey = slots[i].SlotKey;
                    return;
                }
            }

            for (int i = 0; i < slots.Count; i++)
            {
                if (!string.IsNullOrEmpty(cfg.ResolveSlotGroupId(slots[i].SlotKey, slots[i].DefaultGroupId)))
                {
                    _selectedSlotKey = slots[i].SlotKey;
                    return;
                }
            }

            _selectedSlotKey = slots[0].SlotKey;
        }

        private string ResolveSelectedSlotLabel(SpcrSkirtCharaController target, out string scopeTag)
        {
            var slots = target.DetectedSkirtSlots;
            if (slots.Count == 0 || string.IsNullOrEmpty(_selectedSlotKey))
            {
                scopeTag = "[Character]";
                return "Character";
            }

            SkirtSlotInfo found = null;
            for (int i = 0; i < slots.Count; i++)
            {
                if (string.Equals(slots[i].SlotKey, _selectedSlotKey, StringComparison.Ordinal))
                {
                    found = slots[i];
                    break;
                }
            }

            string label = found != null ? found.DisplayName : _selectedSlotKey;
            var groupId = target.Config.ResolveSlotGroupId(_selectedSlotKey,
                found != null ? found.DefaultGroupId : PhysicsGroupIds.Default);
            if (string.IsNullOrEmpty(groupId))
            {
                scopeTag = $"[Exclude / OFF: {label}]";
            }
            else if (target.Config.GetSlotGroupId(_selectedSlotKey) == groupId && slots.Count >= 2)
            {
                scopeTag = $"[Group: {groupId}]";
            }
            else
            {
                scopeTag = $"[Slot: {label}]";
            }
            return label;
        }

        private void SyncTextBuffers(SpcrSkirtCharaController target)
        {
            _numericBuffers.Clear();
            InvalidateScratchPhysics();
            if (target == null) return;
            _excludedBonesInput = string.Join(", ", target.Config.ExcludedBoneKeywords.ToArray());
        }

        private void DrawTopHeader(SpcrSkirtCharaController target)
        {
            GUILayout.BeginVertical(_theme.HeaderBarStyle);

            // Row 1: App Title, Target, Theme Switch, Close
            GUILayout.BeginHorizontal();
            GUILayout.Label(SpcrSkirtPlugin.PluginName, _theme.AppTitleStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(4f);
            GUILayout.Label("v" + SpcrSkirtPlugin.Version, _theme.VersionStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(10f);

            if (target != null)
            {
                string charaName = target.ChaFileControl != null ? target.ChaFileControl.parameter.fullname : target.name;
                GUILayout.Label($"Target: {charaName}", _theme.BadgeStyle, GUILayout.ExpandWidth(false));

                if (!StudioAPI.InsideStudio && !MakerAPI.InsideMaker)
                {
                    var all = SpcrSkirtCharaController.AllControllers;
                    if (all.Count > 1 && GUILayout.Button($"Next ({_selectedCharaFallbackIndex + 1}/{all.Count})", _theme.ButtonStyle, GUILayout.Width(84f)))
                    {
                        _selectedCharaFallbackIndex = (_selectedCharaFallbackIndex + 1) % all.Count;
                    }
                }
            }

            GUILayout.FlexibleSpace();

            bool isLight = SpcrSkirtPlugin.UseLightTheme != null && SpcrSkirtPlugin.UseLightTheme.Value;
            if (GUILayout.Button(isLight ? "Light" : "Dark", _theme.ButtonStyle, GUILayout.Width(52f)))
            {
                if (SpcrSkirtPlugin.UseLightTheme != null)
                {
                    SpcrSkirtPlugin.UseLightTheme.Value = !isLight;
                }
            }

            if (GUILayout.Button("X", _theme.CloseButtonStyle, GUILayout.Width(24f), GUILayout.Height(22f)))
            {
                enabled = false;
            }
            GUILayout.EndHorizontal();

            // Row 2: Enable Toggle, FK Banner, Action Buttons
            if (target != null)
            {
                GUILayout.Space(4f);
                GUILayout.BeginHorizontal();

                bool nextEnabled = _theme.DrawToggleSwitch("Enable SPCR Skirt", target.Config.Enabled, compact: true);
                if (nextEnabled != target.Config.Enabled)
                {
                    target.Config.Enabled = nextEnabled;
                    target.ApplyParametersInPlace();
                }

                if (target.IsStudioSkirtFkActive)
                {
                    GUILayout.Space(8f);
                    GUILayout.Label("Studio Skirt FK Active - SPCR Paused", _theme.WarningBannerStyle, GUILayout.ExpandWidth(false));
                }

                GUILayout.FlexibleSpace();

                if (GUILayout.Button("Settle", _theme.ButtonStyle, GUILayout.Width(58f))) target.SettleAll();
                if (GUILayout.Button("Warp", _theme.ButtonStyle, GUILayout.Width(52f))) target.WarpAll();
                if (GUILayout.Button("Reset", _theme.ButtonStyle, GUILayout.Width(54f))) target.ResetAllPhysics();
                if (GUILayout.Button("Rebuild", _theme.PrimaryButtonStyle, GUILayout.Width(68f))) target.RebuildNow();
                GUILayout.EndHorizontal();
            }

            GUILayout.EndVertical();
        }

        private void DrawLeftPane(SpcrSkirtCharaController target, SPCRSkirtConfig cfg, string selectedSlotLabel)
        {
            const float innerWidth = LeftPaneWidth - 16f;
            const float cardInnerWidth = innerWidth - 20f;
            const float fieldWidth = cardInnerWidth - 4f;

            GUILayout.BeginVertical(GUILayout.Width(LeftPaneWidth), GUILayout.ExpandHeight(true));
            _leftScrollPos = GUILayout.BeginScrollView(
                _leftScrollPos,
                false,
                false,
                GUIStyle.none,
                GUI.skin.verticalScrollbar,
                GUIStyle.none,
                GUILayout.Width(LeftPaneWidth),
                GUILayout.ExpandHeight(true));

            GUILayout.BeginVertical(GUILayout.Width(innerWidth), GUILayout.MaxWidth(innerWidth));

            var presets = PresetManager.GetPresetNames();
            var leftSlot = FindSelectedSlot(target);
            var editablePhysics = GetDisplayPhysics(cfg, leftSlot, out bool leftIsScratch);

            // Card 1: Slot Presets (Physics Only)
            GUILayout.BeginVertical(_theme.CardStyle, GUILayout.Width(innerWidth));
            GUILayout.BeginHorizontal();
            GUILayout.Label("Slot Presets", _theme.SectionTitleStyle, GUILayout.ExpandWidth(true));
            GUILayout.Label($"{presets.Count} saved", _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();
            GUILayout.Label($"Physics Only (Basic/Adv) -> {selectedSlotLabel}", _theme.SmallMutedStyle);
            GUILayout.Space(3f);

            if (presets.Count > 0)
            {
                if (_selectedPresetIndex >= presets.Count) _selectedPresetIndex = 0;
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("<", _theme.ButtonStyle, GUILayout.Width(26f)))
                {
                    _selectedPresetIndex = (_selectedPresetIndex - 1 + presets.Count) % presets.Count;
                }
                GUILayout.Label(presets[_selectedPresetIndex], _theme.PresetReadoutStyle, GUILayout.Width(cardInnerWidth - 60f));
                if (GUILayout.Button(">", _theme.ButtonStyle, GUILayout.Width(26f)))
                {
                    _selectedPresetIndex = (_selectedPresetIndex + 1) % presets.Count;
                }
                GUILayout.EndHorizontal();

                GUILayout.Space(2f);
                GUI.enabled = editablePhysics != null;
                if (GUILayout.Button("Apply Preset to Slot", _theme.PrimaryButtonStyle, GUILayout.Width(fieldWidth)))
                {
                    var loaded = PresetManager.LoadPreset(presets[_selectedPresetIndex]);
                    if (loaded != null && editablePhysics != null)
                    {
                        var leftGroupId = leftSlot != null
                            ? cfg.ResolveSlotGroupId(leftSlot.SlotKey, leftSlot.DefaultGroupId)
                            : string.Empty;
                        if (!string.IsNullOrEmpty(leftGroupId))
                        {
                            // Group-owned physics: the preset is applied to the group.
                            var grp = cfg.GetOrCreateGroup(leftGroupId);
                            grp.PresetName = presets[_selectedPresetIndex];
                            grp.CustomPhysics = null;
                            InvalidateScratchPhysics();
                        }
                        else
                        {
                            editablePhysics.CopyPhysicsFrom(loaded);
                            if (leftIsScratch) CommitScratchPhysics(cfg, leftSlot);
                        }
                        target.ApplyParametersInPlace();
                        SyncTextBuffers(target);
                        _statusMessage = $"Applied preset '{presets[_selectedPresetIndex]}' to {selectedSlotLabel}.";
                    }
                }
                GUI.enabled = true;
            }

            GUILayout.Space(5f);
            _theme.DrawDivider();
            GUILayout.Space(4f);

            GUILayout.Label("New Preset Name", _theme.SmallMutedStyle);
            _newPresetName = GUILayout.TextField(_newPresetName, _theme.TextFieldStyle, GUILayout.Width(fieldWidth));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Save Preset", _theme.ButtonStyle, GUILayout.ExpandWidth(true)))
            {
                var saveSource = editablePhysics ?? cfg;
                if (PresetManager.SavePreset(_newPresetName, saveSource))
                {
                    _presetBaselineCache.Clear();
                    _statusMessage = $"Saved preset '{_newPresetName}' from {selectedSlotLabel}.";
                }
            }
            if (GUILayout.Button("Restore Built-in", _theme.DangerButtonStyle, GUILayout.Width(104f)))
            {
                PresetManager.ResetDefaultPresets();
                _presetBaselineCache.Clear();
                _numericBuffers.Clear();
                _statusMessage = "Restored built-in default preset files.";
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            // Card 2: Full Character Save / Load (XML)
            GUILayout.BeginVertical(_theme.CardStyle, GUILayout.Width(innerWidth));
            GUILayout.Label("Full Character Save (XML)", _theme.SectionTitleStyle);
            GUILayout.Label("Scope: All Slots + Global (Colliders/Deform)", _theme.SmallMutedStyle);
            GUILayout.Space(3f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Copy XML", _theme.ButtonStyle, GUILayout.ExpandWidth(true)))
            {
                GUIUtility.systemCopyBuffer = cfg.ToXml();
                _statusMessage = "Copied full character XML to clipboard.";
            }
            if (GUILayout.Button("Paste XML", _theme.ButtonStyle, GUILayout.ExpandWidth(true)))
            {
                try
                {
                    var pasted = SPCRSkirtConfig.FromXml(GUIUtility.systemCopyBuffer);
                    if (pasted != null)
                    {
                        target.ApplyConfigAndRebuild(pasted);
                        SyncTextBuffers(target);
                        _statusMessage = "Applied full character XML from clipboard.";
                    }
                }
                catch (Exception ex)
                {
                    _statusMessage = "Invalid XML: " + ex.Message;
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.Label("XML Directory", _theme.SmallMutedStyle);
            _xmlDirInput = GUILayout.TextField(_xmlDirInput, _theme.TextFieldStyle, GUILayout.Width(fieldWidth));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Set Dir", _theme.ButtonStyle, GUILayout.ExpandWidth(true)))
            {
                ApplyExportDirectory(_xmlDirInput);
            }
            if (GUILayout.Button("Default", _theme.ButtonStyle, GUILayout.Width(68f)))
            {
                _xmlDirInput = SpcrSkirtPlugin.DefaultExportDirectory;
                ApplyExportDirectory(_xmlDirInput);
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.Label("Config File Name", _theme.SmallMutedStyle);
            _xmlFileName = GUILayout.TextField(_xmlFileName, _theme.TextFieldStyle, GUILayout.Width(fieldWidth));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Export", _theme.PrimaryButtonStyle, GUILayout.ExpandWidth(true)))
            {
                ExportXmlToFile(cfg, _xmlFileName);
            }
            if (GUILayout.Button("Import", _theme.ButtonStyle, GUILayout.ExpandWidth(true)))
            {
                ImportXmlFromFile(target, _xmlFileName);
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(3f);
            GUILayout.Label("Auto-save: Scene (priority) & Coord", _theme.SmallMutedStyle);
            GUILayout.EndVertical();

            // Card 3: Debug Pane Toggle
            GUILayout.BeginVertical(_theme.CardStyle, GUILayout.Width(innerWidth));
            GUILayout.BeginHorizontal();
            GUILayout.Label("Debug & Telemetry", _theme.SectionTitleStyle, GUILayout.ExpandWidth(true));
            GUILayout.Label(_showDebugPane ? "Open" : "Closed", _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();
            GUILayout.Space(2f);
            if (GUILayout.Button(_showDebugPane ? "Hide Debug Pane" : "Show Debug Pane", _theme.ButtonStyle, GUILayout.Width(fieldWidth)))
            {
                ToggleDebugPane();
            }
            GUILayout.EndVertical();

            GUILayout.EndVertical();
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        private void ApplyExportDirectory(string rawDir)
        {
            string trimmed = (rawDir ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                trimmed = SpcrSkirtPlugin.DefaultExportDirectory;
            }
            try
            {
                string full = Path.GetFullPath(trimmed);
                Directory.CreateDirectory(full);
                _xmlDirInput = full;
                if (SpcrSkirtPlugin.ExportDirectory != null)
                {
                    SpcrSkirtPlugin.ExportDirectory.Value = full;
                }
                _statusMessage = $"XML directory set: {full}";
            }
            catch (Exception ex)
            {
                _statusMessage = "Invalid directory: " + ex.Message;
            }
        }

        private string ResolveExportDirectory()
        {
            string candidate = (_xmlDirInput ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(candidate)) return candidate;
            if (SpcrSkirtPlugin.ExportDirectory != null && !string.IsNullOrEmpty(SpcrSkirtPlugin.ExportDirectory.Value))
                return SpcrSkirtPlugin.ExportDirectory.Value;
            return SpcrSkirtPlugin.DefaultExportDirectory;
        }

        private void DrawCenterPane(SpcrSkirtCharaController target, SPCRSkirtConfig cfg, string selectedSlotLabel, string scopeTag)
        {
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

            DrawSkirtSlotsCard(target, cfg, selectedSlotLabel);

            Tab prevTab = _currentTab;
            GUILayout.BeginHorizontal(_theme.TabContainerStyle);
            if (GUILayout.Button("Basic", _currentTab == Tab.Basic ? _theme.TabActiveStyle : _theme.TabInactiveStyle)) _currentTab = Tab.Basic;
            if (GUILayout.Button("Advanced", _currentTab == Tab.Advanced ? _theme.TabActiveStyle : _theme.TabInactiveStyle)) _currentTab = Tab.Advanced;
            if (GUILayout.Button("Colliders", _currentTab == Tab.Colliders ? _theme.TabActiveStyle : _theme.TabInactiveStyle)) _currentTab = Tab.Colliders;
            if (GUILayout.Button("Grab", _currentTab == Tab.Grab ? _theme.TabActiveStyle : _theme.TabInactiveStyle)) _currentTab = Tab.Grab;
            if (GUILayout.Button("Settings", _currentTab == Tab.Settings ? _theme.TabActiveStyle : _theme.TabInactiveStyle)) _currentTab = Tab.Settings;
            GUILayout.EndHorizontal();
            if (_currentTab != prevTab)
            {
                _numericBuffers.Clear();
            }

            GUILayout.Label("Scroll: Pane | H-Wheel or Hover+Wheel on slider: Change (Shift:fine / Ctrl:coarse)", _theme.HintBarStyle);

            Event preEv = Event.current;
            if (preEv.type != EventType.Layout)
            {
                _mouseInCenterScrollView = _centerScrollViewRect.width <= 0f || _centerScrollViewRect.Contains(preEv.mousePosition);
            }
            if (preEv.type == EventType.Repaint)
            {
                _anySliderHoveredThisRepaint = false;
            }

            float prevScrollY = _centerScrollPos.y;
            _centerScrollPos = GUILayout.BeginScrollView(
                _centerScrollPos,
                false,
                false,
                GUIStyle.none,
                GUI.skin.verticalScrollbar,
                GUIStyle.none,
                GUILayout.ExpandHeight(true));
            switch (_currentTab)
            {
                case Tab.Basic:
                    DrawBasicTab(target, cfg, scopeTag);
                    break;
                case Tab.Advanced:
                    DrawAdvancedTab(target, cfg, scopeTag);
                    break;
                case Tab.Colliders:
                    DrawCollidersTab(target, cfg);
                    break;
                case Tab.Grab:
                    DrawGrabTab(target, cfg);
                    break;
                case Tab.Settings:
                    DrawSettingsTab(target, cfg);
                    break;
            }
            GUILayout.EndScrollView();

            Rect scrollViewRect = GUILayoutUtility.GetLastRect();
            Event ev = Event.current;
            if (ev.type == EventType.Repaint)
            {
                _centerScrollViewRect = scrollViewRect;
                if (!_anySliderHoveredThisRepaint)
                {
                    _hoveredSliderKey = string.Empty;
                }
                _pendingWin32HWheelSteps = 0;
            }

            if (Mathf.Abs(_centerScrollPos.y - prevScrollY) > 0.01f)
            {
                _lastCenterScrollTime = Time.realtimeSinceStartup;
            }

            if (ev.type == EventType.ScrollWheel && Mathf.Abs(ev.delta.y) > 1e-4f && scrollViewRect.Contains(ev.mousePosition))
            {
                // Unconsumed vertical scroll inside center pane (including top/bottom scroll limits) keeps pane-scroll lock alive.
                _lastCenterScrollTime = Time.realtimeSinceStartup;
            }

            GUILayout.EndVertical();
        }

        private void DrawSkirtSlotsCard(SpcrSkirtCharaController target, SPCRSkirtConfig cfg, string selectedSlotLabel)
        {
            bool hasNonDefaultAssignment = cfg.SlotAssignments != null &&
                cfg.SlotAssignments.Exists(o => o != null && (!string.IsNullOrEmpty(o.GroupId) || o.MaxDepth >= 2));

            var slots = target.DetectedSkirtSlots;
            if (slots.Count == 0 && !hasNonDefaultAssignment) return;

            GUILayout.BeginVertical(_theme.CardStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Skirt Slots", _theme.SectionTitleStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(6f);
            GUILayout.Label("Select a slot to edit physics", _theme.SmallMutedStyle, GUILayout.ExpandWidth(true));
            GUILayout.Label($"Editing: {selectedSlotLabel}", _theme.BadgeStyle, GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();

            // Primary Slots: all system A slots, plus system B slots that are not sitting in the folded Exclude list.
            int otherCount = 0;
            int singleChainCount = 0;
            for (int s = 0; s < slots.Count; s++)
            {
                if (!IsFoldedGroup(cfg, slots[s])) continue;
                if (IsSingleChainSlot(slots[s])) singleChainCount++;
                else otherCount++;
            }

            for (int s = 0; s < slots.Count; s++)
            {
                var slot = slots[s];
                if (IsFoldedGroup(cfg, slot)) continue;
                DrawSlotRow(target, cfg, slot);
            }

            if (otherCount > 0)
            {
                GUILayout.Space(4f);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button((_showOtherGroups ? "▼ " : "▶ ") + $"Other Accessory / Cloth Groups ({otherCount})",
                        _theme.ButtonStyle, GUILayout.ExpandWidth(true)))
                {
                    _showOtherGroups = !_showOtherGroups;
                }
                GUILayout.EndHorizontal();

                // While folded, draw no rows at all so 87-slot characters cost zero IMGUI layout.
                if (_showOtherGroups)
                {
                    for (int s = 0; s < slots.Count; s++)
                    {
                        var slot = slots[s];
                        if (!IsFoldedGroup(cfg, slot)) continue;
                        if (IsSingleChainSlot(slot)) continue;
                        DrawSlotRow(target, cfg, slot);
                    }
                }
            }

            if (singleChainCount > 0)
            {
                GUILayout.Space(4f);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button((_showSingleChain ? "▼ " : "▶ ") + $"Single-Chain Accessories ({singleChainCount})",
                        _theme.ButtonStyle, GUILayout.ExpandWidth(true)))
                {
                    _showSingleChain = !_showSingleChain;
                }
                GUILayout.EndHorizontal();

                if (_showSingleChain)
                {
                    GUILayout.Label(
                        "Single-chain slots are OFF by default. Assign one to a group to drive it explicitly.",
                        _theme.SmallMutedStyle);
                    for (int s = 0; s < slots.Count; s++)
                    {
                        var slot = slots[s];
                        if (!IsFoldedGroup(cfg, slot)) continue;
                        if (!IsSingleChainSlot(slot)) continue;
                        DrawSlotRow(target, cfg, slot);
                    }
                }
            }

            GUILayout.EndVertical();
        }

        /// <summary>1 本鎖スロットか（多チェーン候補と分けて表示するため）。</summary>
        private static bool IsSingleChainSlot(SkirtSlotInfo slot)
        {
            return slot != null && slot.ChainCount <= 1;
        }

        /// <summary>System B groups that default to Exclude and are still Exclude live in the folded section.</summary>
        private static bool IsFoldedGroup(SPCRSkirtConfig cfg, SkirtSlotInfo slot)
        {
            if (slot == null || !slot.IsIndependent) return false;
            if (!slot.DefaultExclude) return false;
            return string.IsNullOrEmpty(cfg.ResolveSlotGroupId(slot.SlotKey, slot.DefaultGroupId));
        }

        private void DrawSlotRow(SpcrSkirtCharaController target, SPCRSkirtConfig cfg, SkirtSlotInfo slot)
        {
            string currentGroupId = cfg.ResolveSlotGroupId(slot.SlotKey, slot.DefaultGroupId);
            int maxDepth = cfg.GetSlotMaxDepth(slot.SlotKey);
            bool isSelected = string.Equals(slot.SlotKey, _selectedSlotKey, StringComparison.Ordinal);
            bool isIndependent = slot.IsIndependent;

            GUILayout.BeginVertical(isSelected ? _theme.SlotSelectedStyle : _theme.SlotNormalStyle);

            GUILayout.BeginHorizontal();
            string prefix = isSelected ? "● " : "○ ";
            if (GUILayout.Button(prefix + slot.DisplayName, _theme.SlotTitleStyle, GUILayout.ExpandWidth(true)))
            {
                _selectedSlotKey = slot.SlotKey;
                _numericBuffers.Clear();
            }

            DrawGroupButton(target, cfg, slot, currentGroupId, string.Empty, "OFF", 48f);
            DrawGroupButton(target, cfg, slot, currentGroupId, PhysicsGroupIds.Default, "Default", 62f);
            DrawGroupDropdown(target, cfg, slot, currentGroupId);
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(currentGroupId))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Max Depth:", _theme.SmallMutedStyle, GUILayout.Width(68f));
                DrawDepthButton(target, cfg, slot.SlotKey, currentGroupId, maxDepth, 0, "Auto", 42f);
                for (int d = 2; d <= 6; d++)
                {
                    DrawDepthButton(target, cfg, slot.SlotKey, currentGroupId, maxDepth, d, d.ToString(CultureInfo.InvariantCulture), 26f);
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }
            else
            {
                GUILayout.Label("Excluded from solver", _theme.SmallMutedStyle);
            }

            string badges = BuildSlotBadges(slot);
            if (!string.IsNullOrEmpty(badges))
            {
                GUILayout.Label(badges, _theme.SmallMutedStyle);
            }

            GUILayout.EndVertical();
        }

        private static string BuildSlotBadges(SkirtSlotInfo slot)
        {
            if (slot == null || !slot.IsIndependent) return string.Empty;
            var parts = new List<string>(4);
            if (slot.AttachRegion == SkirtAttachRegion.Head) parts.Add("[Head]");
            else if (slot.AttachRegion == SkirtAttachRegion.UpperBody) parts.Add("[Upper]");
            if (slot.Topology == SkirtChainTopology.OpenSheet) parts.Add("[OpenSheet]");
            if (!slot.DbEnabled) parts.Add("[Disabled]");
            return parts.Count == 0 ? string.Empty : string.Join(" ", parts.ToArray());
        }

        private void DrawGroupButton(
            SpcrSkirtCharaController target,
            SPCRSkirtConfig cfg,
            SkirtSlotInfo slot,
            string currentGroupId,
            string buttonGroupId,
            string label,
            float width)
        {
            bool active = string.Equals(currentGroupId, buttonGroupId, StringComparison.Ordinal);
            bool clicked = GUILayout.Button(label, active ? _theme.SegActiveStyle : _theme.SegInactiveStyle, GUILayout.Width(width));

            if (clicked && !active)
            {
                AssignSlotGroup(target, cfg, slot, buttonGroupId);
            }
        }

        /// <summary>グループ一覧からの選択（既定グループ以外のユーザー定義グループも選べる）。</summary>
        private void DrawGroupDropdown(SpcrSkirtCharaController target, SPCRSkirtConfig cfg, SkirtSlotInfo slot, string currentGroupId)
        {
            cfg.EnsureGroupsNormalized();
            var groupIds = new List<string>();
            for (int i = 0; i < cfg.Groups.Count; i++)
            {
                var g = cfg.Groups[i];
                if (g == null || string.IsNullOrEmpty(g.GroupId)) continue;
                if (g.GroupId == PhysicsGroupIds.Default) continue;
                groupIds.Add(g.GroupId);
            }

            if (groupIds.Count == 0) return;

            int selected = groupIds.IndexOf(currentGroupId);
            var options = new string[groupIds.Count + 1];
            options[0] = "--";
            for (int i = 0; i < groupIds.Count; i++) options[i + 1] = groupIds[i];

            // ランタイム DLL では EditorGUILayout を使えないため、GUILayout ベースの巡回ボタンで代替する。
            string buttonLabel = selected >= 0 ? options[selected + 1] : options[0];
            if (GUILayout.Button(buttonLabel, _theme.TextFieldStyle, GUILayout.Width(96f)))
            {
                int next = selected + 1;
                if (next >= groupIds.Count) next = -1;
                if (next >= 0) AssignSlotGroup(target, cfg, slot, groupIds[next]);
            }
        }

        private void AssignSlotGroup(SpcrSkirtCharaController target, SPCRSkirtConfig cfg, SkirtSlotInfo slot, string groupId)
        {
            var assignment = cfg.GetOrCreateSlotAssignment(slot.SlotKey);
            if (assignment == null) return;
            assignment.GroupId = groupId ?? string.Empty;
            _selectedSlotKey = slot.SlotKey;
            _numericBuffers.Clear();
            InvalidateScratchPhysics();
            target.ApplyConfigAndRebuild(cfg);
        }

        private void DrawDepthButton(
            SpcrSkirtCharaController target,
            SPCRSkirtConfig cfg,
            string slotKey,
            string currentGroupId,
            int currentDepth,
            int buttonDepth,
            string label,
            float width)
        {
            bool active = currentDepth == buttonDepth;
            bool clicked = GUILayout.Button(label, active ? _theme.SegActiveStyle : _theme.SegInactiveStyle, GUILayout.Width(width));

            if (clicked && !active)
            {
                // 初回自動振り分け状態（SlotAssignments 未登録）のまま MaxDepth を変更したときに
                // 新規作成されたエントリが GroupId = "" (OFF) にならないよう、現在所属中のグループを引き継ぐ。
                bool wasUnassignedEntry = cfg.FindSlotAssignment(slotKey) == null;
                var assignment = cfg.GetOrCreateSlotAssignment(slotKey);
                if (wasUnassignedEntry)
                {
                    assignment.GroupId = currentGroupId ?? string.Empty;
                }
                assignment.MaxDepth = buttonDepth;
                target.ApplyConfigAndRebuild(cfg);
            }
        }

        private void DrawSectionCard(
            string sectionId,
            string title,
            SPCRSkirtConfig targetCfg,
            SPCRSkirtConfig baselineCfg,
            Action<SPCRSkirtConfig, SPCRSkirtConfig> copySection,
            Func<bool> drawBody,
            ref bool changed,
            ref bool rebuildNeeded,
            bool sectionRequiresRebuild = false)
        {
            GUILayout.BeginVertical(_theme.CardStyle);

            GUILayout.BeginHorizontal();
            GUILayout.Label(title, _theme.SectionTitleStyle, GUILayout.ExpandWidth(true));
            if (GUILayout.Button("C", _theme.MiniButtonStyle, GUILayout.Width(22f), GUILayout.Height(19f)))
            {
                _sectionClipboard = targetCfg.ClonePhysicsSnapshot();
                _sectionClipboardId = sectionId;
                _statusMessage = $"Copied section '{title}'.";
            }

            bool canPaste = _sectionClipboard != null && string.Equals(_sectionClipboardId, sectionId, StringComparison.Ordinal);
            GUI.enabled = canPaste;
            if (GUILayout.Button("P", _theme.MiniButtonStyle, GUILayout.Width(22f), GUILayout.Height(19f)) && canPaste)
            {
                copySection(_sectionClipboard, targetCfg);
                _numericBuffers.Clear();
                if (sectionRequiresRebuild) rebuildNeeded = true;
                else changed = true;
                _statusMessage = $"Pasted section '{title}'.";
            }
            GUI.enabled = true;

            if (GUILayout.Button("R", _theme.MiniButtonStyle, GUILayout.Width(22f), GUILayout.Height(19f)))
            {
                copySection(baselineCfg, targetCfg);
                _numericBuffers.Clear();
                if (sectionRequiresRebuild) rebuildNeeded = true;
                else changed = true;
                _statusMessage = $"Reset section '{title}'.";
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(3f);
            _theme.DrawDivider();
            GUILayout.Space(4f);

            if (drawBody())
            {
                changed = true;
            }

            GUILayout.EndVertical();
        }

        private SkirtSlotInfo FindSelectedSlot(SpcrSkirtCharaController target)
        {
            if (target == null || string.IsNullOrEmpty(_selectedSlotKey)) return null;
            var slots = target.DetectedSkirtSlots;
            for (int i = 0; i < slots.Count; i++)
            {
                if (string.Equals(slots[i].SlotKey, _selectedSlotKey, StringComparison.Ordinal)) return slots[i];
            }
            return null;
        }

        /// <summary>
        /// 選択中スロットの所属グループ ID を返す（Timeline 送信先 / ISSUE-004 対応）。
        /// 未所属（OFF）の場合は既定グループ（"skirt"）へフォールバックする（6.3 節）。
        /// </summary>
        private string ResolveSelectedGroupId(SPCRSkirtConfig cfg, SkirtSlotInfo slot)
        {
            if (cfg == null) return PhysicsGroupIds.Default;
            string groupId = slot != null
                ? cfg.ResolveSlotGroupId(slot.SlotKey, slot.DefaultGroupId)
                : cfg.ResolveSlotGroupId(_selectedSlotKey, PhysicsGroupIds.Default);
            return string.IsNullOrEmpty(groupId) ? PhysicsGroupIds.Default : groupId;
        }

        /// <summary>使い捨て物理スナップショットを破棄する（別キャラ・モード切替・設定貼り替え時のキャッシュ残留防止）。</summary>
        private void InvalidateScratchPhysics()
        {
            _scratchPhysics = null;
            _scratchPhysicsKey = string.Empty;
        }

        /// <summary>
        /// 表示用の物理コンフィグ。グループにまだ個別物理（CustomPhysics）が実体化していない場合は
        /// 使い捨てのスナップショットを返す（グローバル設定を汚さない）。
        /// </summary>
        private SPCRSkirtConfig GetDisplayPhysics(SPCRSkirtConfig cfg, SkirtSlotInfo slot, out bool isScratch)
        {
            isScratch = false;
            string groupId = slot != null
                ? cfg.ResolveSlotGroupId(slot.SlotKey, slot.DefaultGroupId)
                : cfg.ResolveSlotGroupId(_selectedSlotKey, PhysicsGroupIds.Default);
            if (string.IsNullOrEmpty(groupId)) return cfg.GetEditablePhysicsReadOnly(PhysicsGroupIds.Default);

            var grp = cfg.FindGroup(groupId);
            if (grp != null && grp.CustomPhysics != null)
            {
                return cfg.GetEditablePhysicsReadOnly(groupId);
            }

            var preset = (grp != null && !string.IsNullOrEmpty(grp.PresetName)) ? PresetManager.LoadPreset(grp.PresetName) : null;
            if (_scratchPhysics == null || !string.Equals(_scratchPhysicsKey, groupId, StringComparison.Ordinal))
            {
                _scratchPhysicsKey = groupId;
                _scratchPhysics = (preset ?? cfg).ClonePhysicsSnapshot();
            }
            isScratch = true;
            return _scratchPhysics;
        }

        /// <summary>ユーザーが実際に値を変更した瞬間にだけ グループ固有物理を実体化する。</summary>
        private void CommitScratchPhysics(SPCRSkirtConfig cfg, SkirtSlotInfo slot)
        {
            if (slot == null || _scratchPhysics == null) return;
            string groupId = cfg.ResolveSlotGroupId(slot.SlotKey, slot.DefaultGroupId);
            if (string.IsNullOrEmpty(groupId)) return;
            if (!string.Equals(_scratchPhysicsKey, groupId, StringComparison.Ordinal)) return;

            var real = cfg.GetOrCreateEditablePhysics(groupId);
            if (real != null) real.CopyPhysicsFrom(_scratchPhysics);
            _scratchPhysics = null;
            _scratchPhysicsKey = string.Empty;
        }

        private void DrawBasicTab(SpcrSkirtCharaController target, SPCRSkirtConfig cfg, string scopeTag)
        {
            var slot = FindSelectedSlot(target);
            var physics = GetDisplayPhysics(cfg, slot, out bool isScratch);
            if (physics == null)
            {
                GUILayout.BeginVertical(_theme.CardStyle);
                GUILayout.Label($"Selected slot {scopeTag} is Excluded (OFF).", _theme.SectionTitleStyle);
                GUILayout.Label("Switch its mode to Shared or Detach above to edit physics, or open Settings (Global) for colliders.", _theme.MutedLabelStyle);
                GUILayout.EndVertical();
                return;
            }

            var baseline = GetPhysicsBaseline(physics);
            bool changed = false;
            bool unusedRebuild = false;
            // ISSUE-004: Timeline 送信はグループ単位。選択中スロットのグループ ID を渡す。
            string timelineGroupId = ResolveSelectedGroupId(cfg, slot);

            DrawSectionCard("CorePhysics", $"Core Physics {scopeTag}", physics, baseline, CopySection_CorePhysics, () =>
            {
                bool c = false;
                c |= DrawIntSlider("SubSteps", ref physics.SubSteps, 1, 8, baseline.SubSteps);
                c |= DrawIntSlider("Relaxation", ref physics.Relaxation, 1, 8, baseline.Relaxation);
                c |= DrawCurveEndpoints("Hardness (Root->Tip)", physics.HardnessCurve, baseline.HardnessCurve, 0f, 30f);
                c |= DrawCurveEndpoints("Resistance (Root->Tip)", physics.ResistanceCurve, baseline.ResistanceCurve, 0f, 20f);
                c |= DrawFloatSlider("Gravity Y", ref physics.Gravity.Y, -25f, 25f, baseline.Gravity.Y);
                c |= DrawFloatSlider("All Shrink (Flare Lim)", ref physics.AllShrink, 0f, 1.5f, baseline.AllShrink, null,
                    SpcrSkirtTimeline.ParamPhysAllShrink, -1, timelineGroupId);
                c |= DrawFloatSlider("All Stretch (Volume)", ref physics.AllStretch, 0f, 1.5f, baseline.AllStretch, null,
                    SpcrSkirtTimeline.ParamPhysAllStretch, -1, timelineGroupId);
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

            DrawSectionCard("Wind", $"Wind {scopeTag}", physics, baseline, CopySection_Wind, () =>
            {
                bool c = false;
                c |= DrawFloatSlider("Wind X", ref physics.WindForce.X, -20f, 20f, baseline.WindForce.X);
                c |= DrawFloatSlider("Wind Y", ref physics.WindForce.Y, -20f, 20f, baseline.WindForce.Y);
                c |= DrawFloatSlider("Wind Z", ref physics.WindForce.Z, -20f, 20f, baseline.WindForce.Z);
                DrawTimelineVectorRow(SpcrSkirtTimeline.ParamPhysWind, "Wind Force", -1, timelineGroupId);
                return c;
            }, ref changed, ref unusedRebuild);

            if (changed)
            {
                if (isScratch) CommitScratchPhysics(cfg, slot);
                target.ApplyParametersInPlace();
            }
        }

        private void DrawAdvancedTab(SpcrSkirtCharaController target, SPCRSkirtConfig cfg, string scopeTag)
        {
            var slot = FindSelectedSlot(target);
            var physics = GetDisplayPhysics(cfg, slot, out bool isScratch);
            if (physics == null)
            {
                GUILayout.BeginVertical(_theme.CardStyle);
                GUILayout.Label($"Selected slot {scopeTag} is Excluded (OFF).", _theme.SectionTitleStyle);
                GUILayout.Label("Switch its mode to Shared or Detach above to edit physics, or open Settings (Global) for colliders.", _theme.MutedLabelStyle);
                GUILayout.EndVertical();
                return;
            }

            var baseline = GetPhysicsBaseline(physics);
            bool changed = false;
            bool unusedRebuild = false;
            // ISSUE-004: Timeline 送信はグループ単位。選択中スロットのグループ ID を渡す。
            string timelineGroupId = ResolveSelectedGroupId(cfg, slot);

            DrawSectionCard("SolverLimits", $"Solver & Limits {scopeTag}", physics, baseline, CopySection_SolverLimits, () =>
            {
                bool c = false;
                c |= DrawIntSlider("Stabilization FPS", ref physics.StabilizationFrameRate, 30, 144, baseline.StabilizationFrameRate);
                c |= DrawIntSlider("Max Loop Count", ref physics.MaxLoopCount, 1, 6, baseline.MaxLoopCount);
                c |= DrawFloatSlider("Max DeltaTime", ref physics.MaxDeltaTime, 0.016f, 0.1f, baseline.MaxDeltaTime);
                c |= DrawFloatSlider("Animation BlendRatio", ref physics.BlendRatio, 0f, 1f, baseline.BlendRatio, null,
                    SpcrSkirtTimeline.ParamPhysBlendRatio, -1, timelineGroupId);
                c |= DrawFloatSlider("Root Slide Limit", ref physics.RootSlideLimit, -1f, 10f, baseline.RootSlideLimit);
                c |= DrawFloatSlider("Root Rotate Limit", ref physics.RootRotateLimit, -1f, 720f, baseline.RootRotateLimit);
                c |= DrawFloatSlider("Constraint Shrink Limit", ref physics.ConstraintShrinkLimit, -1f, 5f, baseline.ConstraintShrinkLimit);
                c |= DrawFloatSlider("Reset Delay (sec)", ref physics.ResetDelaySeconds, 0f, 2f, baseline.ResetDelaySeconds);
                c |= DrawFloatSlider("Gravity X", ref physics.Gravity.X, -20f, 20f, baseline.Gravity.X);
                c |= DrawFloatSlider("Gravity Z", ref physics.Gravity.Z, -20f, 20f, baseline.Gravity.Z);
                DrawTimelineVectorRow(SpcrSkirtTimeline.ParamPhysGravity, "Gravity", -1, timelineGroupId);
                c |= DrawToggle("Wind -> Anim Blend", ref physics.EnableWindForcePowerToAnimationBlendRatio, baseline.EnableWindForcePowerToAnimationBlendRatio);
                return c;
            }, ref changed, ref unusedRebuild);

            DrawSectionCard("Curves", $"Curves (Start -> End) {scopeTag}", physics, baseline, CopySection_Curves, () =>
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

            DrawSectionCard("Constraints", $"Constraints Compute & Individual {scopeTag}", physics, baseline, CopySection_Constraints, () =>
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

            DrawSectionCard("EdgeAngle", $"Edge Collisions & Angle Lock {scopeTag}", physics, baseline, CopySection_EdgeCollisionAngle, () =>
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

            DrawSectionCard("Settle", $"Settle / Unbury {scopeTag}", physics, baseline, CopySection_Settle, () =>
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

            DrawSectionCard("FakeWave", $"Fake Wave {scopeTag}", physics, baseline, CopySection_FakeWave, () =>
            {
                bool c = false;
                c |= DrawToggle("Is Fake Wave", ref physics.IsFakeWave, baseline.IsFakeWave);
                if (physics.IsFakeWave)
                {
                    c |= DrawFloatSlider("Fake Wave Speed", ref physics.FakeWaveSpeed, 0f, 30f, baseline.FakeWaveSpeed, null,
                        SpcrSkirtTimeline.ParamPhysFakeWaveSpeed, -1, timelineGroupId);
                    c |= DrawFloatSlider("Fake Wave Power", ref physics.FakeWavePower, 0f, 0.5f, baseline.FakeWavePower, null,
                        SpcrSkirtTimeline.ParamPhysFakeWavePower, -1, timelineGroupId);
                }
                return c;
            }, ref changed, ref unusedRebuild);

            if (changed)
            {
                if (isScratch) CommitScratchPhysics(cfg, slot);
                target.ApplyParametersInPlace();
            }
        }

        /// <summary>
        /// Physics Groups 管理カード（Task 5 要件）。
        /// グループの追加・削除・編集（表示名・プリセット・Grab 許可・第 2 層・Collider マスク・外押し）。
        /// </summary>
        private void DrawGroupsSection(
            SpcrSkirtCharaController target, SPCRSkirtConfig cfg,
            ref bool changed, ref bool rebuildNeeded)
        {
            cfg.EnsureGroupsNormalized();

            GUILayout.BeginVertical(_theme.CardStyle);
            GUILayout.Label("Physics Groups", _theme.SectionTitleStyle);

            GUILayout.Label(
                "Groups unify skirt physics. Slots with no group assignment are OFF.",
                _theme.SmallMutedStyle);

            // --- 既存グループの一覧 ---
            for (int i = 0; i < cfg.Groups.Count; i++)
            {
                var grp = cfg.Groups[i];
                if (grp == null) continue;
                bool isDefault = grp.GroupId == PhysicsGroupIds.Default;

                GUILayout.BeginVertical(_theme.SubCardStyle);
                GUILayout.BeginHorizontal();

                string title = string.IsNullOrEmpty(grp.DisplayName) ? grp.GroupId : grp.DisplayName;
                GUILayout.Label(title, _theme.BoldLabelStyle, GUILayout.ExpandWidth(true));
                GUILayout.Label($"[{grp.GroupId}]", _theme.SmallMutedStyle);

                if (!isDefault && GUILayout.Button("Delete", _theme.DangerButtonStyle, GUILayout.Width(60f)))
                {
                    if (DeleteGroup(cfg, grp.GroupId))
                    {
                        _statusMessage = $"Deleted group '{grp.GroupId}'.";
                        changed = true;
                        rebuildNeeded = true;
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.EndVertical();
                    break;
                }

                GUILayout.EndHorizontal();

                // 表示名
                string nextName = GUILayout.TextField(grp.DisplayName ?? string.Empty, _theme.TextFieldStyle);
                if (!string.Equals(nextName, grp.DisplayName, StringComparison.Ordinal))
                {
                    grp.DisplayName = nextName ?? string.Empty;
                    changed = true;
                }

                // プリセット名（空文字 = キャラ共通物理）
                string nextPreset = GUILayout.TextField(grp.PresetName ?? string.Empty, _theme.TextFieldStyle);
                if (!string.Equals(nextPreset, grp.PresetName, StringComparison.Ordinal))
                {
                    grp.PresetName = nextPreset ?? string.Empty;
                    changed = true;
                    rebuildNeeded = true;
                }

                // Grab 許可 / 第 2 層变形の有効・無効
                bool nextAllowGrab = GUILayout.Toggle(grp.AllowGrab, "Allow Grab", _theme.MiniButtonStyle, GUILayout.Width(110f));
                bool nextSurfaceDeform = GUILayout.Toggle(grp.EnableSurfaceDeform, "Surface Deform (L2)", _theme.MiniButtonStyle, GUILayout.Width(140f));
                bool nextOuterPusher = GUILayout.Toggle(grp.UseHandArmOuterPusher, "Hand/Arm Outer Push", _theme.MiniButtonStyle, GUILayout.Width(160f));
                if (nextAllowGrab != grp.AllowGrab)
                {
                    grp.AllowGrab = nextAllowGrab;
                    changed = true;
                    rebuildNeeded = true;
                }
                if (nextSurfaceDeform != grp.EnableSurfaceDeform)
                {
                    grp.EnableSurfaceDeform = nextSurfaceDeform;
                    changed = true;
                    rebuildNeeded = true;
                }
                if (nextOuterPusher != grp.UseHandArmOuterPusher)
                {
                    grp.UseHandArmOuterPusher = nextOuterPusher;
                    changed = true;
                    rebuildNeeded = true;
                }

                // Movable Limit Radius（-1 = OFF / 0.01..0.50 m、リアルタイム反映）
                GUILayout.BeginHorizontal();
                GUILayout.Label("Movable Limit Radius", _theme.LabelStyle, GUILayout.Width(148f));
                bool limitOff = grp.MovableLimitRadius < 0f;
                if (GUILayout.Button(limitOff ? "OFF" : "ON", limitOff ? _theme.SegInactiveStyle : _theme.SegActiveStyle, GUILayout.Width(48f)))
                {
                    grp.MovableLimitRadius = limitOff ? 0.15f : -1f;
                    changed = true;
                }
                float sliderVal = limitOff ? 0.15f : Mathf.Clamp(grp.MovableLimitRadius, 0.01f, 0.50f);
                float nextRadius = GUILayout.HorizontalSlider(sliderVal, 0.01f, 0.50f, GUILayout.Width(150f));
                if (Mathf.Abs(nextRadius - sliderVal) > 1e-4f)
                {
                    grp.MovableLimitRadius = Mathf.Clamp(nextRadius, 0.01f, 0.50f);
                    changed = true;
                }
                GUILayout.Label(
                    grp.MovableLimitRadius < 0f ? "OFF" : grp.MovableLimitRadius.ToString("F2", CultureInfo.InvariantCulture) + " m",
                    _theme.SmallMutedStyle, GUILayout.Width(56f));
                GUILayout.EndHorizontal();

                // Execution Order（Default / AfterDefault）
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

                // Collider マスク（23 部位のトグル）
                GUILayout.Label("Collider Parts", _theme.SmallMutedStyle);
                var mask = grp.ColliderMask;
                var nextMask = mask;
                for (int p = 0; p < SkirtGroupLogic.BodyPartCount; p++)
                {
                    var part = SkirtGroupLogic.GetPartAtIndex(p);
                    bool on = (mask & part) != 0;
                    bool next = GUILayout.Toggle(on, part.ToString(), _theme.MiniButtonStyle, GUILayout.Width(112f));
                    if (next != on) nextMask = next ? (nextMask | part) : (nextMask & ~part);
                }
                if (nextMask != mask)
                {
                    grp.ColliderMask = nextMask;
                    changed = true;
                    rebuildNeeded = true;
                }

                // プリセットの一括適用
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Lower Body Preset", _theme.MiniButtonStyle))
                {
                    grp.ColliderMask = BodyColliderPartMask.LowerBodyPreset;
                    changed = true;
                    rebuildNeeded = true;
                }
                if (GUILayout.Button("Upper Head Preset", _theme.MiniButtonStyle))
                {
                    grp.ColliderMask = BodyColliderPartMask.UpperHeadPreset;
                    changed = true;
                    rebuildNeeded = true;
                }
                if (GUILayout.Button("Arms + Hands", _theme.MiniButtonStyle))
                {
                    grp.ColliderMask = BodyColliderPartMask.ArmsHandsPreset;
                    changed = true;
                    rebuildNeeded = true;
                }
                if (GUILayout.Button("Full Body", _theme.MiniButtonStyle))
                {
                    grp.ColliderMask = BodyColliderPartMask.FullBodyPreset;
                    changed = true;
                    rebuildNeeded = true;
                }
                if (GUILayout.Button("Clear", _theme.MiniButtonStyle))
                {
                    grp.ColliderMask = BodyColliderPartMask.None;
                    changed = true;
                    rebuildNeeded = true;
                }
                GUILayout.EndHorizontal();

                GUILayout.EndVertical();
            }

            // --- 新規グループ追加 ---
            GUILayout.BeginHorizontal();
            _newGroupName = GUILayout.TextField(_newGroupName ?? string.Empty, _theme.TextFieldStyle);
            if (GUILayout.Button("Add Group", _theme.MiniButtonStyle, GUILayout.Width(90f)))
            {
                string id = CreateGroupId(cfg, _newGroupName);
                if (id != null)
                {
                    var grp = new PhysicsGroupConfig
                    {
                        GroupId = id,
                        DisplayName = _newGroupName ?? string.Empty,
                        ColliderMask = BodyColliderPartMask.LowerBodyPreset,
                        AllowGrab = false,
                        EnableSurfaceDeform = false,
                        UseHandArmOuterPusher = true
                    };
                    cfg.Groups.Add(grp);
                    _newGroupName = string.Empty;
                    _statusMessage = $"Added group '{id}'.";
                    changed = true;
                    rebuildNeeded = true;
                }
                else
                {
                    _statusMessage = "Group name is empty or already in use.";
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }

        /// <summary>グループ ID を生成する（重複・不正文字を弾く）。失敗時は null。</summary>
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

        /// <summary>グループ ID 用の識別子へ正規化する（英数字と '_' のみ）。</summary>
        private static string SanitizeGroupId(string displayName)
        {
            if (string.IsNullOrEmpty(displayName)) return string.Empty;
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

        /// <summary>
        /// グループを削除する。所属スロットは OFF へ倒し、既定グループへ戻さない。
        /// 既定グループ（"skirt"）は削除不可。
        /// </summary>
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

            // 所属スロットは OFF（未所属）へ倒す。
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

            // Grab スロットの対象グループもクリアする。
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

        /// <summary>
        /// 23 部位のチェックボックスを 3〜4 列グリッドで描画する。
        /// <paramref name="mask"/> を直接編集するため、変更時は <paramref name="changed"/> が true になる。
        /// </summary>
        private void DrawBodyPartGrid(ref BodyColliderPartMask mask, int columns, ref bool changed)
        {
            if (columns < 1) columns = 3;
            BodyColliderPartMask current = mask;
            BodyColliderPartMask next = current;
            int col = 0;
            GUILayout.BeginHorizontal();
            for (int i = 0; i < SkirtGroupLogic.BodyPartCount; i++)
            {
                var part = SkirtGroupLogic.GetPartAtIndex(i);
                bool on = (current & part) != 0;
                bool toggled = GUILayout.Toggle(on, part.ToString(), _theme.MiniButtonStyle, GUILayout.Width(92f));
                if (toggled != on) next = toggled ? (next | part) : (next & ~part);

                col++;
                if (col >= columns && i < SkirtGroupLogic.BodyPartCount - 1)
                {
                    col = 0;
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                }
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            if (next != current)
            {
                mask = next;
                changed = true;
            }
        }

        private void DrawCollidersTab(SpcrSkirtCharaController target, SPCRSkirtConfig cfg)
        {
            var baseline = _defaultConfigBaseline;
            bool changed = false;
            bool rebuildNeeded = false;

            // ---- 上部: 選択中グループの部位マスク + プリセット + 外押し ----
            var slot = FindSelectedSlot(target);
            string selectedGroupId = ResolveSelectedGroupId(cfg, slot);
            cfg.EnsureGroupsNormalized();
            var group = cfg.FindGroup(selectedGroupId);

            GUILayout.BeginVertical(_theme.CardStyle);
            GUILayout.Label($"Group Colliders [{selectedGroupId}]", _theme.SectionTitleStyle);
            if (group == null)
            {
                GUILayout.Label("Selected group was not found.", _theme.MutedLabelStyle);
            }
            else
            {
                GUILayout.Label("Collider Parts (this group)", _theme.SmallMutedStyle);
                var groupMask = group.ColliderMask;
                bool groupMaskChanged = false;
                DrawBodyPartGrid(ref groupMask, 3, ref groupMaskChanged);
                if (groupMaskChanged)
                {
                    group.ColliderMask = groupMask;
                    changed = true;
                }

                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Lower Body", _theme.MiniButtonStyle))
                {
                    group.ColliderMask = BodyColliderPartMask.LowerBodyPreset;
                    changed = true;
                }
                if (GUILayout.Button("Upper Head", _theme.MiniButtonStyle))
                {
                    group.ColliderMask = BodyColliderPartMask.UpperHeadPreset;
                    changed = true;
                }
                if (GUILayout.Button("Arms + Hands", _theme.MiniButtonStyle))
                {
                    group.ColliderMask = BodyColliderPartMask.ArmsHandsPreset;
                    changed = true;
                }
                if (GUILayout.Button("Full Body", _theme.MiniButtonStyle))
                {
                    group.ColliderMask = BodyColliderPartMask.FullBodyPreset;
                    changed = true;
                }
                if (GUILayout.Button("Clear", _theme.MiniButtonStyle))
                {
                    group.ColliderMask = BodyColliderPartMask.None;
                    changed = true;
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();

                bool nextOuter = GUILayout.Toggle(group.UseHandArmOuterPusher,
                    "Hand / Forearm Outer Push (L2)", _theme.MiniButtonStyle, GUILayout.Width(240f));
                if (nextOuter != group.UseHandArmOuterPusher)
                {
                    group.UseHandArmOuterPusher = nextOuter;
                    changed = true;
                }
            }
            GUILayout.EndVertical();

            // ---- 下部: キャラ共通の形状 + 再フィット + マスターミュート ----
            DrawSectionCard("Colliders", "Colliders [Character Global]", cfg, baseline, CopySection_Colliders, () =>
            {
                bool c = false;
                var col = cfg.Colliders ?? (cfg.Colliders = new CharacterColliderConfig());
                var colBase = baseline.Colliders ?? new CharacterColliderConfig();

                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Refit Body & Head Colliders", _theme.PrimaryButtonStyle, GUILayout.ExpandWidth(false)))
                {
                    target.RefitBodyCollidersNow();
                    _statusMessage = "Refit Body & Head Colliders executed.";
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();

                GUILayout.Label("Global", _theme.SmallMutedStyle);
                c |= DrawFloatSlider("Radius Scale", ref col.GlobalRadiusScale, 0.5f, 2.0f, colBase.GlobalRadiusScale);
                c |= DrawFloatSlider("Radius Offset", ref col.GlobalRadiusOffset, -0.05f, 0.05f, colBase.GlobalRadiusOffset);
                c |= DrawFloatSlider("Length Scale", ref col.GlobalLengthScale, 0.2f, 1.8f, colBase.GlobalLengthScale);
                c |= DrawFloatSlider("Friction", ref col.ColliderFriction, 0f, 1f, colBase.ColliderFriction);

                GUILayout.Label("Head / Neck / Chest / Bust", _theme.SmallMutedStyle);
                c |= DrawColliderPartTuning("Head", ref col.Head, colBase.Head, hasLength: true);
                c |= DrawColliderPartTuning("Neck", ref col.Neck, colBase.Neck, hasLength: true);
                c |= DrawColliderPartTuning("Chest", ref col.Chest, colBase.Chest, hasLength: true);
                c |= DrawColliderPartTuning("Bust", ref col.Bust, colBase.Bust, hasLength: false);

                GUILayout.Label("Shoulder / UpperArm / Forearm / Hand", _theme.SmallMutedStyle);
                c |= DrawColliderPartTuning("Shoulder", ref col.Shoulder, colBase.Shoulder, hasLength: true);
                c |= DrawColliderPartTuning("UpperArm", ref col.UpperArm, colBase.UpperArm, hasLength: true);
                c |= DrawColliderPartTuning("Forearm", ref col.Forearm, colBase.Forearm, hasLength: true);
                c |= DrawColliderPartTuning("Hand", ref col.Hand, colBase.Hand, hasLength: true);

                GUILayout.Label("UpperWaist / Waist / Pelvis / Butt", _theme.SmallMutedStyle);
                c |= DrawColliderPartTuning("UpperWaist", ref col.UpperWaist, colBase.UpperWaist, hasLength: true);
                c |= DrawColliderPartTuning("Waist", ref col.Waist, colBase.Waist, hasLength: true);
                c |= DrawColliderPartTuning("Pelvis", ref col.Pelvis, colBase.Pelvis, hasLength: true);
                c |= DrawColliderPartTuning("Butt", ref col.Butt, colBase.Butt, hasLength: false, maxRadiusScale: 3.0f);

                GUILayout.Label("Thigh / Calf", _theme.SmallMutedStyle);
                c |= DrawColliderPartTuning("Thigh", ref col.Thigh, colBase.Thigh, hasLength: true);
                c |= DrawColliderPartTuning("Calf", ref col.Calf, colBase.Calf, hasLength: true);

                GUILayout.Label("Master Mute (Disabled Parts)", _theme.SmallMutedStyle);
                var masked = col.DisabledParts;
                bool muteChanged = false;
                DrawBodyPartGrid(ref masked, 4, ref muteChanged);
                if (muteChanged)
                {
                    col.DisabledParts = masked;
                    c = true;
                }
                return c;
            }, ref changed, ref rebuildNeeded);

            DrawSectionCard("ColliderBridge", "Surface Force [Character Global]", cfg, baseline, CopySection_ColliderBridge, () =>
            {
                bool c = false;
                var col = cfg.Colliders ?? (cfg.Colliders = new CharacterColliderConfig());
                var colBase = baseline.Colliders ?? new CharacterColliderConfig();

                GUILayout.BeginHorizontal();
                GUILayout.Label("Surface Force", _theme.LabelStyle, GUILayout.Width(148f));
                if (GUILayout.Button("Off", col.SurfaceColliderForce == SPCRJointDynamicsCollider.ColliderForce.Off ? _theme.SegActiveStyle : _theme.SegInactiveStyle)) { col.SurfaceColliderForce = SPCRJointDynamicsCollider.ColliderForce.Off; c = true; }
                if (GUILayout.Button("Push", col.SurfaceColliderForce == SPCRJointDynamicsCollider.ColliderForce.Push ? _theme.SegActiveStyle : _theme.SegInactiveStyle)) { col.SurfaceColliderForce = SPCRJointDynamicsCollider.ColliderForce.Push; c = true; }
                if (GUILayout.Button("Pull", col.SurfaceColliderForce == SPCRJointDynamicsCollider.ColliderForce.Pull ? _theme.SegActiveStyle : _theme.SegInactiveStyle)) { col.SurfaceColliderForce = SPCRJointDynamicsCollider.ColliderForce.Pull; c = true; }
                if (GUILayout.Button("R", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f))) { col.SurfaceColliderForce = colBase.SurfaceColliderForce; c = true; }
                GUILayout.EndHorizontal();
                return c;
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

        private bool DrawColliderPartTuning(
            string partLabel,
            ref ColliderPartTuning tuning,
            ColliderPartTuning baseline,
            bool hasLength,
            float maxRadiusScale = 2.0f)
        {
            if (tuning == null) tuning = new ColliderPartTuning();
            if (baseline == null) baseline = new ColliderPartTuning();
            bool c = false;
            c |= DrawFloatSlider($"{partLabel} Radius Scale", ref tuning.RadiusScale, 0.4f, maxRadiusScale, baseline.RadiusScale, $"colRS_{partLabel}");
            c |= DrawFloatSlider($"{partLabel} Radius Offset", ref tuning.RadiusOffset, -0.05f, 0.05f, baseline.RadiusOffset, $"colRO_{partLabel}");
            if (hasLength)
            {
                c |= DrawFloatSlider($"{partLabel} Length Scale", ref tuning.LengthScale, 0.0f, 1.8f, baseline.LengthScale, $"colLS_{partLabel}");
            }
            c |= DrawColliderOffsetSliders(partLabel, ref tuning.PositionOffset);
            return c;
        }

        private bool DrawColliderOffsetSliders(string partLabel, ref Vector3Dto offset)
        {
            if (offset == null) offset = new Vector3Dto(0f, 0f, 0f);
            bool c = false;
            c |= DrawFloatSlider($"  {partLabel} Offset X", ref offset.X, -0.15f, 0.15f, 0f, $"colOffX_{partLabel}");
            c |= DrawFloatSlider($"  {partLabel} Offset Y", ref offset.Y, -0.15f, 0.15f, 0f, $"colOffY_{partLabel}");
            c |= DrawFloatSlider($"  {partLabel} Offset Z", ref offset.Z, -0.15f, 0.15f, 0f, $"colOffZ_{partLabel}");
            return c;
        }

        private void DrawGrabTab(SpcrSkirtCharaController target, SPCRSkirtConfig cfg)
        {
            var baseline = _defaultConfigBaseline;
            bool changed = false;
            bool rebuildNeeded = false;

            DrawSectionCard("Grab", "Skirt Grab (Layer 1 Pin + Layer 2 Pinch) [Character Global]", cfg, baseline, CopySection_GrabSettings, () =>
            {
                bool c = false;
                cfg.EnsureGrabSlotsNormalized();

                for (int i = 0; i < SPCRSkirtConfig.MaxGrabSlots; i++)
                {
                    var slot = cfg.GrabSlots[i];
                    if (slot == null) continue;

                    GUILayout.Space(4f);
                    GUILayout.BeginHorizontal();
                    GUILayout.Label("Slot " + i + " (" + GrabTargetLabel(slot.TargetType) + ")", _theme.BoldLabelStyle, GUILayout.ExpandWidth(true));
                    if (GUILayout.Button("Pick", _theme.MiniButtonStyle, GUILayout.Width(42f), GUILayout.Height(19f)))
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

                    if (target.IsGrabRearmRequired(i))
                    {
                        GUILayout.Label(
                            "Outfit changed. Press Pick (or set Weight 0 / toggle Enabled) to re-arm Grab.",
                            _theme.WarningBannerStyle);
                    }

                    c |= DrawToggle("Enabled", ref slot.Enabled, false,
                        SpcrSkirtTimeline.ParamGrabEnabled, i);
                    DrawGrabTargetGroupSelector(target, cfg, slot, i, ref c);
                    c |= DrawFloatSlider("Weight", ref slot.Weight, 0f, 1f, 1f,
                        "grabWeight" + i, SpcrSkirtTimeline.ParamGrabWeight, i);
                    c |= DrawIntSlider("Chain Index", ref slot.ChainIndex, -1, 31, -1,
                        "grabChain" + i, SpcrSkirtTimeline.ParamGrabChain, i);
                    c |= DrawFloatSlider("Depth Ratio", ref slot.DepthRatio, 0f, 1f, 0.85f,
                        "grabDepth" + i, SpcrSkirtTimeline.ParamGrabDepth, i);
                    c |= DrawFloatSlider("Pinch Sharpness", ref slot.PinchSharpness, 0f, 1f, 0.70f,
                        "grabPinch" + i);
                    c |= DrawFloatSlider("  Offset X", ref slot.LocalOffset.X, -0.30f, 0.30f, 0f,
                        "grabOffsetX" + i);
                    c |= DrawFloatSlider("  Offset Y", ref slot.LocalOffset.Y, -0.30f, 0.30f, 0f,
                        "grabOffsetY" + i);
                    c |= DrawFloatSlider("  Offset Z", ref slot.LocalOffset.Z, -0.30f, 0.30f, 0f,
                        "grabOffsetZ" + i);
                    DrawTimelineVectorRow(SpcrSkirtTimeline.ParamGrabOffset, "Grab " + (i + 1) + " Offset", i);
                }

                c |= DrawFloatSlider("Grab Release Hardness Scale", ref cfg.GrabReleaseHardnessScale, 0.01f, 1f, 0.15f);
                c |= DrawFloatSlider("Grab Exclude Push Radius", ref cfg.GrabExcludePushRadius, 0f, 0.30f, 0.06f);
                c |= DrawFloatSlider("Grab Max Vertex Offset", ref cfg.GrabMaxVertexOffset, 0.005f, 0.20f, 0.06f);
                return c;
            }, ref changed, ref rebuildNeeded);

            if (SpcrSkirtTimeline.IsAvailable)
            {
                GUILayout.BeginVertical(_theme.CardStyle);
                GUILayout.Label("Timeline Send (Global Vectors) [Character Global]", _theme.SectionTitleStyle);
                GUILayout.Space(2f);
                DrawTimelineVectorRow(SpcrSkirtTimeline.ParamPhysWind, "Wind Force");
                DrawTimelineVectorRow(SpcrSkirtTimeline.ParamPhysGravity, "Gravity");
                GUILayout.EndVertical();
            }

            if (rebuildNeeded)
            {
                target.ApplyConfigAndRebuild(cfg);
            }
            else if (changed)
            {
                target.ApplyParametersInPlace();
            }
        }

        /// <summary>
        /// Grab スロットの Target Group セレクタ（Auto / 各 AllowGrab グループ）と
        /// 現在バインド中のインスタンス数を表示する。
        /// </summary>
        private void DrawGrabTargetGroupSelector(
            SpcrSkirtCharaController target, SPCRSkirtConfig cfg,
            SkirtGrabSlotConfig slot, int slotIndex, ref bool changed)
        {
            if (slot == null) return;
            cfg.EnsureGroupsNormalized();

            var groupIds = new List<string>();
            for (int g = 0; g < cfg.Groups.Count; g++)
            {
                var grp = cfg.Groups[g];
                if (grp == null || string.IsNullOrEmpty(grp.GroupId)) continue;
                if (!grp.AllowGrab) continue;
                groupIds.Add(grp.GroupId);
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label("Target Group", _theme.LabelStyle, GUILayout.Width(148f));

            bool autoActive = string.IsNullOrEmpty(slot.TargetGroupId);
            if (GUILayout.Button("Auto", autoActive ? _theme.SegActiveStyle : _theme.SegInactiveStyle, GUILayout.Width(52f)))
            {
                if (!autoActive)
                {
                    slot.TargetGroupId = string.Empty;
                    changed = true;
                }
            }

            for (int g = 0; g < groupIds.Count; g++)
            {
                string gid = groupIds[g];
                bool active = string.Equals(slot.TargetGroupId, gid, StringComparison.Ordinal);
                if (GUILayout.Button(gid, active ? _theme.SegActiveStyle : _theme.SegInactiveStyle, GUILayout.Width(72f)))
                {
                    if (!active)
                    {
                        slot.TargetGroupId = gid;
                        changed = true;
                    }
                }
            }

            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            // 現在バインド中のインスタンス数（ランタイム volatile・保存されない）。
            int bound = target != null ? target.GetBoundGrabInstanceCount(slotIndex) : 0;
            GUILayout.Label(
                bound > 0 ? $"  Bound instances: {bound}" : "  Bound instances: none (auto on first grab)",
                _theme.SmallMutedStyle);
        }

        private void DrawSettingsTab(SpcrSkirtCharaController target, SPCRSkirtConfig cfg)
        {
            var baseline = _defaultConfigBaseline;
            bool changed = false;
            bool rebuildNeeded = false;

            DrawGroupsSection(target, cfg, ref changed, ref rebuildNeeded);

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

        private void DrawDebugPane(SpcrSkirtCharaController target)
        {
            GUILayout.BeginVertical(GUILayout.Width(RightDebugWidth), GUILayout.ExpandHeight(true));

            GUILayout.BeginVertical(_theme.CardStyle, GUILayout.ExpandHeight(true));
            GUILayout.BeginHorizontal();
            GUILayout.Label("Debug & Info", _theme.SectionTitleStyle, GUILayout.ExpandWidth(true));
            if (GUILayout.Button("X", _theme.CloseButtonStyle, GUILayout.Width(24f), GUILayout.Height(20f)))
            {
                ToggleDebugPane();
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
                GUILayout.EndVertical();
                return;
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(3f);

            const float innerWidth = RightDebugWidth - 36f;
            const float groupTitleWidth = innerWidth - 16f - 66f;

            _debugScrollPos = GUILayout.BeginScrollView(
                _debugScrollPos,
                false,
                false,
                GUIStyle.none,
                GUI.skin.verticalScrollbar,
                GUIStyle.none,
                GUILayout.ExpandHeight(true));

            GUILayout.BeginVertical(GUILayout.Width(innerWidth), GUILayout.MaxWidth(innerWidth));

            // 1. Performance (Layer 1 SPCR)
            var jm = SPCRJointDynamicsJobManager.Instance;
            GUILayout.BeginVertical(_theme.SubCardStyle);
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

            GUILayout.Space(2f);
            bool mainThread = _theme.DrawToggleSwitch("Force Main-Thread (No JobSystem)", SPCRJointDynamicsJob.ForceMainThread);
            if (mainThread != SPCRJointDynamicsJob.ForceMainThread)
            {
                SPCRJointDynamicsJob.ForceMainThread = mainThread;
            }
            GUILayout.EndVertical();

            // 2. Surface Deform (Layer 2)
            GUILayout.BeginVertical(_theme.SubCardStyle);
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

            // 3. Debug Draw & Log
            GUILayout.BeginVertical(_theme.SubCardStyle);
            GUILayout.Label("Debug Draw & Log", _theme.SectionTitleStyle);
            GUILayout.Space(2f);
            if (SpcrSkirtPlugin.ShowDebugLines != null)
            {
                bool draw = _theme.DrawToggleSwitch("Draw Debug Lines", SpcrSkirtPlugin.ShowDebugLines.Value);
                if (draw != SpcrSkirtPlugin.ShowDebugLines.Value)
                {
                    SpcrSkirtPlugin.ShowDebugLines.Value = draw;
                }
                if (draw)
                {
                    _debugSelectedSlotOnly = _theme.DrawToggleSwitch("Selected Slot Only", _debugSelectedSlotOnly);
                }

                GUILayout.BeginHorizontal();
                GUILayout.Label("Wire:", _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
                _theme.DrawColorDot(new Color(0.85f, 0.64f, 0.02f, 1f));
                GUILayout.Label("Thigh", _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
                GUILayout.Space(4f);
                _theme.DrawColorDot(new Color(0.85f, 0.42f, 0.15f, 1f));
                GUILayout.Label("Butt", _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
                GUILayout.Space(4f);
                _theme.DrawColorDot(new Color(0.03f, 0.57f, 0.70f, 1f));
                GUILayout.Label("Waist", _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
                GUILayout.Space(4f);
                _theme.DrawColorDot(new Color(0.55f, 0.58f, 0.60f, 1f));
                GUILayout.Label("Other", _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(4f);
            if (GUILayout.Button("Dump Skirt & Collider Info to Log", _theme.ButtonStyle))
            {
                target.DumpDiagnosticsToLog();
                _statusMessage = "Dumped diagnostics to output_log.txt & diagnostics.txt.";
            }
            GUILayout.EndVertical();

            // 4. Active Groups
            GUILayout.Space(4f);
            GUILayout.Label("Active Groups on Target", _theme.SectionTitleStyle);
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
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
            GUILayout.EndVertical();
        }

        private void DrawStatTile(string label, string value)
        {
            GUILayout.BeginVertical(_theme.StatTileStyle, GUILayout.ExpandWidth(true));
            GUILayout.Label(label, _theme.StatLabelStyle);
            GUILayout.Label(value, _theme.StatValueStyle);
            GUILayout.EndVertical();
        }

        private void DrawFooter(string selectedSlotLabel)
        {
            GUILayout.BeginHorizontal(_theme.FooterStyle);
            string msg = string.IsNullOrEmpty(_statusMessage) ? "Ready." : _statusMessage;
            GUILayout.Label(msg, _theme.MutedLabelStyle, GUILayout.ExpandWidth(true));
            string paneMode = _showDebugPane ? "3-Pane" : "2-Pane";
            string themeLabel = _theme.IsLight ? "Light" : "Dark";
            GUILayout.Label($"Slot: {selectedSlotLabel} | {themeLabel} | {paneMode}", _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();
        }

        #region Section Copy / Paste / Reset Helpers

        private static void CopySection_CorePhysics(SPCRSkirtConfig src, SPCRSkirtConfig dst)
        {
            dst.SubSteps = src.SubSteps;
            dst.Relaxation = src.Relaxation;
            dst.HardnessCurve = src.HardnessCurve?.Clone() ?? CurveDto.Linear(3f, 0.15f);
            dst.ResistanceCurve = src.ResistanceCurve?.Clone() ?? CurveDto.Linear(1f, 5f);
            dst.Gravity.Y = src.Gravity != null ? src.Gravity.Y : -9.8f;
            dst.AllShrink = src.AllShrink;
            dst.AllStretch = src.AllStretch;
            dst.PointRadius = src.PointRadius;
            dst.IsEnableSurfaceCollision = src.IsEnableSurfaceCollision;
            dst.LoopMode = src.LoopMode;
            dst.UseLimitAngles = src.UseLimitAngles;
            dst.LimitAngle = src.LimitAngle;
            dst.AutoSettleOnInit = src.AutoSettleOnInit;
            dst.AutoSettleOnPoseSnap = src.AutoSettleOnPoseSnap;
        }

        private static void CopySection_Wind(SPCRSkirtConfig src, SPCRSkirtConfig dst)
        {
            dst.WindForce = src.WindForce != null ? new Vector3Dto(src.WindForce.X, src.WindForce.Y, src.WindForce.Z) : new Vector3Dto(0f, 0f, 0f);
        }

        private static void CopySection_SolverLimits(SPCRSkirtConfig src, SPCRSkirtConfig dst)
        {
            dst.StabilizationFrameRate = src.StabilizationFrameRate;
            dst.MaxLoopCount = src.MaxLoopCount;
            dst.MaxDeltaTime = src.MaxDeltaTime;
            dst.BlendRatio = src.BlendRatio;
            dst.RootSlideLimit = src.RootSlideLimit;
            dst.RootRotateLimit = src.RootRotateLimit;
            dst.ConstraintShrinkLimit = src.ConstraintShrinkLimit;
            dst.ResetDelaySeconds = src.ResetDelaySeconds;
            if (src.Gravity != null)
            {
                dst.Gravity.X = src.Gravity.X;
                dst.Gravity.Z = src.Gravity.Z;
            }
            dst.EnableWindForcePowerToAnimationBlendRatio = src.EnableWindForcePowerToAnimationBlendRatio;
        }

        private static void CopySection_Curves(SPCRSkirtConfig src, SPCRSkirtConfig dst)
        {
            dst.MassScaleCurve = src.MassScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            dst.GravityScaleCurve = src.GravityScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            dst.WindForceScaleCurve = src.WindForceScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            dst.FrictionCurve = src.FrictionCurve?.Clone() ?? CurveDto.Constant(0.7f);
            dst.SliderJointLengthCurve = src.SliderJointLengthCurve?.Clone() ?? CurveDto.Constant(0f);
            dst.AllShrinkScaleCurve = src.AllShrinkScaleCurve?.Clone() ?? CurveDto.Linear(0.8f, 0.7f);
            dst.AllStretchScaleCurve = src.AllStretchScaleCurve?.Clone() ?? CurveDto.Linear(0.8f, 0.7f);
        }

        private static void CopySection_Constraints(SPCRSkirtConfig src, SPCRSkirtConfig dst)
        {
            dst.IsComputeStructuralVertical = src.IsComputeStructuralVertical;
            dst.IsComputeStructuralHorizontal = src.IsComputeStructuralHorizontal;
            dst.IsComputeShear = src.IsComputeShear;
            dst.RingAntiTwist = src.RingAntiTwist;
            dst.IsComputeBendingVertical = src.IsComputeBendingVertical;
            dst.IsComputeBendingHorizontal = src.IsComputeBendingHorizontal;
            dst.StructuralShrinkVertical = src.StructuralShrinkVertical;
            dst.StructuralStretchVertical = src.StructuralStretchVertical;
            dst.StructuralShrinkHorizontal = src.StructuralShrinkHorizontal;
            dst.StructuralStretchHorizontal = src.StructuralStretchHorizontal;
            dst.ShearShrink = src.ShearShrink;
            dst.ShearStretch = src.ShearStretch;
            dst.BendingShrinkVertical = src.BendingShrinkVertical;
            dst.BendingStretchVertical = src.BendingStretchVertical;
            dst.BendingShrinkHorizontal = src.BendingShrinkHorizontal;
            dst.BendingStretchHorizontal = src.BendingStretchHorizontal;
            dst.IsAllStructuralShrinkVertical = src.IsAllStructuralShrinkVertical;
            dst.IsAllStructuralStretchVertical = src.IsAllStructuralStretchVertical;
            dst.IsAllStructuralShrinkHorizontal = src.IsAllStructuralShrinkHorizontal;
            dst.IsAllStructuralStretchHorizontal = src.IsAllStructuralStretchHorizontal;
            dst.IsAllShearShrink = src.IsAllShearShrink;
            dst.IsAllShearStretch = src.IsAllShearStretch;
            dst.IsAllBendingShrinkVertical = src.IsAllBendingShrinkVertical;
            dst.IsAllBendingStretchVertical = src.IsAllBendingStretchVertical;
            dst.IsAllBendingShrinkHorizontal = src.IsAllBendingShrinkHorizontal;
            dst.IsAllBendingStretchHorizontal = src.IsAllBendingStretchHorizontal;
        }

        private static void CopySection_EdgeCollisionAngle(SPCRSkirtConfig src, SPCRSkirtConfig dst)
        {
            dst.IsCollideStructuralVertical = src.IsCollideStructuralVertical;
            dst.IsCollideStructuralHorizontal = src.IsCollideStructuralHorizontal;
            dst.IsCollideShear = src.IsCollideShear;
            dst.CollisionReturnStart = src.CollisionReturnStart;
            dst.CollisionReturnSpeed = src.CollisionReturnSpeed;
            dst.UseLimitAngles = src.UseLimitAngles;
            dst.LimitAngle = src.LimitAngle;
            dst.LimitFromRoot = src.LimitFromRoot;
            dst.LimitPowerCurve = src.LimitPowerCurve?.Clone() ?? CurveDto.Constant(1f);
        }

        private static void CopySection_Settle(SPCRSkirtConfig src, SPCRSkirtConfig dst)
        {
            dst.AutoSettleOnInit = src.AutoSettleOnInit;
            dst.AutoSettleOnPoseSnap = src.AutoSettleOnPoseSnap;
            dst.SettleSteps = src.SettleSteps;
            dst.SettleFlareAngleDeg = src.SettleFlareAngleDeg;
            dst.SettleDamping = src.SettleDamping;
            dst.PoseSnapRootDistance = src.PoseSnapRootDistance;
            dst.PoseSnapRootAngleDeg = src.PoseSnapRootAngleDeg;
            dst.PoseSnapColliderAngleDeg = src.PoseSnapColliderAngleDeg;
        }

        private static void CopySection_FakeWave(SPCRSkirtConfig src, SPCRSkirtConfig dst)
        {
            dst.IsFakeWave = src.IsFakeWave;
            dst.FakeWaveSpeed = src.FakeWaveSpeed;
            dst.FakeWavePower = src.FakeWavePower;
        }

        private static void CopySection_Colliders(SPCRSkirtConfig src, SPCRSkirtConfig dst)
        {
            if (src == null || dst == null) return;
            dst.Colliders = src.Colliders != null ? src.Colliders.Clone() : new CharacterColliderConfig();
        }

        private static void CopySection_ColliderBridge(SPCRSkirtConfig src, SPCRSkirtConfig dst)
        {
            // 旧 ColliderBridge 専用フィールド（LengthScale / Offset 群 / Floor / Excluded）は
            // CharacterColliderConfig へ統合済みのため、CopySection_Colliders と同じ実体を共有する。
            CopySection_Colliders(src, dst);
        }

        private static void CopySection_Detection(SPCRSkirtConfig src, SPCRSkirtConfig dst)
        {
            dst.IncludeTopClothes = src.IncludeTopClothes;
            dst.IncludeBotClothes = src.IncludeBotClothes;
            dst.IncludeAccessorySkirts = src.IncludeAccessorySkirts;
            dst.EnableModHeuristic = src.EnableModHeuristic;
            dst.AutoTrimUnweightedTail = src.AutoTrimUnweightedTail;
            dst.AutoTrackParentBoneEdits = src.AutoTrackParentBoneEdits;
            dst.ModMinRadialChains = src.ModMinRadialChains;
            dst.ExcludedBoneKeywords = src.ExcludedBoneKeywords != null ? new List<string>(src.ExcludedBoneKeywords) : new List<string>();
        }

        private static void CopySection_Capture(SPCRSkirtConfig src, SPCRSkirtConfig dst)
        {
            dst.UseExactCaptureStep = src.UseExactCaptureStep;
        }

        private static void CopySection_SurfaceDeform(SPCRSkirtConfig src, SPCRSkirtConfig dst)
        {
            dst.EnableSurfaceDeform = src.EnableSurfaceDeform;
            dst.SurfaceDeformMargin = src.SurfaceDeformMargin;
            dst.SurfaceDeformMaxOffset = src.SurfaceDeformMaxOffset;
            dst.SurfaceDeformSmoothPasses = src.SurfaceDeformSmoothPasses;
            dst.SurfaceDeformSmoothStrength = src.SurfaceDeformSmoothStrength;
            dst.SurfaceDeformReturnSpeed = src.SurfaceDeformReturnSpeed;
            dst.SurfaceDeformUpdateTangents = src.SurfaceDeformUpdateTangents;
        }

        private static void CopySection_GrabSettings(SPCRSkirtConfig src, SPCRSkirtConfig dst)
        {
            if (src == null || dst == null) return;

            dst.GrabReleaseHardnessScale = src.GrabReleaseHardnessScale;
            dst.GrabExcludePushRadius = src.GrabExcludePushRadius;
            dst.GrabMaxVertexOffset = src.GrabMaxVertexOffset;

            src.EnsureGrabSlotsNormalized();
            dst.EnsureGrabSlotsNormalized();
            for (int i = 0; i < SPCRSkirtConfig.MaxGrabSlots; i++)
            {
                var s = src.GrabSlots[i];
                if (s == null) continue;

                // BUG-002: 個別フィールドコピーは TargetGroupId / PickChainIndex / PickDepthRatio /
                // Anchors を落とすため、Clone() で丸ごと置き換える。
                dst.GrabSlots[i] = s.Clone();
            }
            dst.EnsureGrabSlotsNormalized();
        }

        private static string GrabTargetLabel(SkirtGrabTargetType targetType)
        {
            switch (targetType)
            {
            case SkirtGrabTargetType.SelfLeftHand: return "Left Hand";
            case SkirtGrabTargetType.SelfRightHand: return "Right Hand";
            case SkirtGrabTargetType.OtherCharaLeftHand: return "Other L Hand";
            case SkirtGrabTargetType.OtherCharaRightHand: return "Other R Hand";
            case SkirtGrabTargetType.StudioItem: return "Studio Item";
            default: return "None";
            }
        }

        #endregion

        private void ExportXmlToFile(SPCRSkirtConfig cfg, string fileName)
        {
            try
            {
                string dir = ResolveExportDirectory();
                Directory.CreateDirectory(dir);
                if (SpcrSkirtPlugin.ExportDirectory != null &&
                    !string.Equals(SpcrSkirtPlugin.ExportDirectory.Value, dir, StringComparison.OrdinalIgnoreCase))
                {
                    SpcrSkirtPlugin.ExportDirectory.Value = dir;
                }
                string path = Path.Combine(dir, fileName);
                File.WriteAllText(path, cfg.ToXml());
                _statusMessage = $"Exported: {path}";
            }
            catch (Exception ex)
            {
                _statusMessage = "Export error: " + ex.Message;
            }
        }

        private void ImportXmlFromFile(SpcrSkirtCharaController target, string fileName)
        {
            try
            {
                string dir = ResolveExportDirectory();
                string path = Path.Combine(dir, fileName);
                if (!File.Exists(path))
                {
                    _statusMessage = "File not found: " + path;
                    return;
                }
                var loaded = SPCRSkirtConfig.FromXml(File.ReadAllText(path));
                if (loaded != null)
                {
                    target.ApplyConfigAndRebuild(loaded);
                    SyncTextBuffers(target);
                    _statusMessage = $"Imported: {fileName}";
                }
            }
            catch (Exception ex)
            {
                _statusMessage = "Import error: " + ex.Message;
            }
        }

        private static List<string> ParseCsv(string input)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(input)) return list;
            foreach (var part in input.Split(','))
            {
                string trimmed = part.Trim();
                if (!string.IsNullOrEmpty(trimmed)) list.Add(trimmed);
            }
            return list;
        }

        private OCIChar ResolveTimelineOci(SpcrSkirtCharaController target)
        {
            if (target == null || !StudioAPI.InsideStudio) return null;
            if (_timelineOciOwner == target && _timelineOci != null && _timelineOci.charInfo != null)
                return _timelineOci;

            _timelineOciOwner = target;
            _timelineOci = null;

            var studio = Studio.Studio.Instance;
            if (studio == null || studio.dicObjectCtrl == null) return null;

            foreach (var kv in studio.dicObjectCtrl)
            {
                var oci = kv.Value as OCIChar;
                if (oci == null || oci.charInfo == null) continue;
                if (oci.charInfo.GetComponent<SpcrSkirtCharaController>() == target)
                {
                    _timelineOci = oci;
                    break;
                }
            }
            return _timelineOci;
        }

        /// <summary>
        /// Timeline 送信ボタン。groupId は物理パラメータのときに選択中グループ ID を渡す
        /// （ISSUE-004 / 6.3 節: SlotKey はグループ ID として運用する）。
        /// </summary>
        private void DrawTimelineButton(string paramId, int slotIndex, string displayName, Type valueType, string groupId = null)
        {
            if (!SpcrSkirtTimeline.IsAvailable || string.IsNullOrEmpty(paramId)) return;

            var oci = ResolveTimelineOci(_lastTarget);
            if (oci == null) return;

            string key = groupId ?? string.Empty;
            bool selected = SpcrSkirtTimeline.IsSelected(oci, key, paramId, slotIndex);
            var style = selected ? _theme.SegActiveStyle : _theme.MiniButtonStyle;
            if (GUILayout.Button("O", style, GUILayout.Width(20f), GUILayout.Height(19f)))
            {
                if (selected)
                {
                    SpcrSkirtTimeline.ClearSelection();
                    _statusMessage = "Cleared Timeline target.";
                }
                else
                {
                    SpcrSkirtTimeline.SelectTarget(oci, key, paramId, slotIndex, displayName, valueType, key);
                    _statusMessage = "Sent to Timeline: " + displayName;
                }
            }
        }

        private void DrawTimelineVectorRow(string paramId, string displayName, int slotIndex = -1, string groupId = null)
        {
            if (!SpcrSkirtTimeline.IsAvailable) return;

            GUILayout.BeginHorizontal();
            GUILayout.Label("Timeline: " + displayName, _theme.SmallMutedStyle, GUILayout.ExpandWidth(true));
            DrawTimelineButton(paramId, slotIndex, displayName, typeof(Vector3), groupId);
            GUILayout.EndHorizontal();
        }

        private bool DrawToggle(string label, ref bool value, bool resetValue, string timelineParamId = null, int timelineSlotIndex = -1)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _theme.LabelStyle, GUILayout.ExpandWidth(true));
            Rect swRect = GUILayoutUtility.GetRect(34f, 18f, GUILayout.Width(34f), GUILayout.Height(18f));
            bool next = _theme.DrawPillSwitchAt(swRect, value);
            bool changed = next != value;
            if (changed) value = next;
            GUILayout.Space(4f);
            if (GUILayout.Button("R", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f)) && value != resetValue)
            {
                value = resetValue;
                changed = true;
            }
            DrawTimelineButton(timelineParamId, timelineSlotIndex, label, typeof(bool));
            GUILayout.EndHorizontal();
            return changed;
        }

        private int ResolveWheelDirection(string ctrlKey, Rect sliderRect, Rect textRect, bool isFocused, Event ev)
        {
            bool pointerInside = _mouseInCenterScrollView &&
                (sliderRect.Contains(ev.mousePosition) || textRect.Contains(ev.mousePosition));
            float now = Time.realtimeSinceStartup;

            if (ev.type == EventType.Repaint && pointerInside)
            {
                _anySliderHoveredThisRepaint = true;
                if (!string.Equals(_hoveredSliderKey, ctrlKey, StringComparison.Ordinal))
                {
                    _hoveredSliderKey = ctrlKey;
                    _hoveredSliderSince = now;
                }

                if (_pendingWin32HWheelSteps != 0)
                {
                    int steps = _pendingWin32HWheelSteps;
                    _pendingWin32HWheelSteps = 0;
                    return steps;
                }
            }

            if (ev.type != EventType.ScrollWheel || !pointerInside)
            {
                return 0;
            }

            // Horizontal tilt wheel / touchpad horizontal swipe always adjusts the slider immediately.
            if (Mathf.Abs(ev.delta.x) > 1e-4f)
            {
                ev.Use();
                return ev.delta.x > 0f ? 1 : -1;
            }

            if (Mathf.Abs(ev.delta.y) <= 1e-4f)
            {
                return 0;
            }

            bool modifierHeld = ev.shift || ev.control;
            bool recentlyScrolledPane = (now - _lastCenterScrollTime) < PaneScrollCooldownSec;
            bool hoverReady = isFocused ||
                (string.Equals(_hoveredSliderKey, ctrlKey, StringComparison.Ordinal) &&
                 (now - _hoveredSliderSince) >= SliderHoverDwellSec);

            if (!modifierHeld && (recentlyScrolledPane || !hoverReady))
            {
                // Yield vertical wheel to the parent ScrollView so scrolling never hijacks slider values.
                _lastCenterScrollTime = now;
                return 0;
            }

            ev.Use();
            return ev.delta.y < 0f ? 1 : -1;
        }

        private bool DrawIntSlider(string label, ref int value, int min, int max, int resetValue, string uniqueKey = null, string timelineParamId = null, int timelineSlotIndex = -1)
        {
            string ctrlKey = $"{_currentTab}_{_selectedSlotKey}_int_{uniqueKey ?? label}";
            bool isFocused = GUI.GetNameOfFocusedControl() == ctrlKey;
            if (!isFocused || !_numericBuffers.TryGetValue(ctrlKey, out string buf))
            {
                buf = value.ToString(CultureInfo.InvariantCulture);
                _numericBuffers[ctrlKey] = buf;
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _theme.LabelStyle, GUILayout.Width(148f));
            int clampedForSlider = Mathf.Clamp(value, min, max);
            float sliderRaw = _theme.DrawLayoutSlider(clampedForSlider, min, max, out Rect sliderRect, out bool sliderInteracted);

            GUI.SetNextControlName(ctrlKey);
            string nextBuf = GUILayout.TextField(buf, _theme.ValueFieldStyle, GUILayout.Width(54f));
            Rect textRect = GUILayoutUtility.GetLastRect();

            bool copyClicked = GUILayout.Button("C", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f));
            bool pasteClicked = GUILayout.Button("P", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f));
            bool resetClicked = GUILayout.Button("R", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f));
            DrawTimelineButton(timelineParamId, timelineSlotIndex, label, typeof(int));
            GUILayout.EndHorizontal();

            bool changed = false;

            int sliderInt = Mathf.RoundToInt(sliderRaw);
            if (sliderInteracted && sliderInt != value)
            {
                value = Mathf.Clamp(sliderInt, min, max);
                _numericBuffers[ctrlKey] = value.ToString(CultureInfo.InvariantCulture);
                changed = true;
            }

            if (nextBuf != buf)
            {
                _numericBuffers[ctrlKey] = nextBuf;
                if (TryParseIntFlexible(nextBuf, out int parsed))
                {
                    int clamped = Mathf.Clamp(parsed, min, max);
                    if (clamped != value)
                    {
                        value = clamped;
                        changed = true;
                    }
                }
            }

            if (copyClicked)
            {
                GUIUtility.systemCopyBuffer = value.ToString(CultureInfo.InvariantCulture);
                _statusMessage = $"Copied {label}: {GUIUtility.systemCopyBuffer}";
            }
            if (pasteClicked)
            {
                string clip = GUIUtility.systemCopyBuffer ?? string.Empty;
                if (TryParseIntFlexible(clip, out int parsedInt))
                {
                    int clamped = Mathf.Clamp(parsedInt, min, max);
                    if (clamped != value)
                    {
                        value = clamped;
                        changed = true;
                    }
                    _numericBuffers[ctrlKey] = value.ToString(CultureInfo.InvariantCulture);
                    _statusMessage = $"Pasted {label}: {value.ToString(CultureInfo.InvariantCulture)}";
                }
                else if (TryParseFloatFlexible(clip, out float parsedFloat))
                {
                    int clamped = Mathf.Clamp(Mathf.RoundToInt(parsedFloat), min, max);
                    if (clamped != value)
                    {
                        value = clamped;
                        changed = true;
                    }
                    _numericBuffers[ctrlKey] = value.ToString(CultureInfo.InvariantCulture);
                    _statusMessage = $"Pasted {label}: {value.ToString(CultureInfo.InvariantCulture)}";
                }
                else
                {
                    _statusMessage = $"Clipboard is not a valid integer for {label}.";
                }
            }
            if (resetClicked && value != resetValue)
            {
                value = resetValue;
                _numericBuffers[ctrlKey] = value.ToString(CultureInfo.InvariantCulture);
                changed = true;
            }

            Event ev = Event.current;
            if (isFocused && ev.type == EventType.KeyDown && (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter))
            {
                GUI.FocusControl(null);
                _numericBuffers[ctrlKey] = value.ToString(CultureInfo.InvariantCulture);
                ev.Use();
            }
            else
            {
                int wheelDir = ResolveWheelDirection(ctrlKey, sliderRect, textRect, isFocused, ev);
                if (wheelDir != 0)
                {
                    int step = ev.control ? 5 : 1;
                    int next = Mathf.Clamp(value + wheelDir * step, min, max);
                    if (next != value)
                    {
                        value = next;
                        _numericBuffers[ctrlKey] = value.ToString(CultureInfo.InvariantCulture);
                        changed = true;
                    }
                }
            }

            return changed;
        }

        private bool DrawFloatSlider(string label, ref float value, float min, float max, float resetValue, string uniqueKey = null, string timelineParamId = null, int timelineSlotIndex = -1, string timelineGroupId = null)
        {
            string ctrlKey = $"{_currentTab}_{_selectedSlotKey}_flt_{uniqueKey ?? label}";
            bool isFocused = GUI.GetNameOfFocusedControl() == ctrlKey;
            if (!isFocused || !_numericBuffers.TryGetValue(ctrlKey, out string buf))
            {
                buf = FormatFloat(value, min, max);
                _numericBuffers[ctrlKey] = buf;
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _theme.LabelStyle, GUILayout.Width(148f));
            float clampedForSlider = Mathf.Clamp(value, min, max);
            float sliderRaw = _theme.DrawLayoutSlider(clampedForSlider, min, max, out Rect sliderRect, out bool sliderInteracted);

            GUI.SetNextControlName(ctrlKey);
            string nextBuf = GUILayout.TextField(buf, _theme.ValueFieldStyle, GUILayout.Width(54f));
            Rect textRect = GUILayoutUtility.GetLastRect();

            bool copyClicked = GUILayout.Button("C", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f));
            bool pasteClicked = GUILayout.Button("P", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f));
            bool resetClicked = GUILayout.Button("R", _theme.MiniButtonStyle, GUILayout.Width(20f), GUILayout.Height(19f));
            DrawTimelineButton(timelineParamId, timelineSlotIndex, label, typeof(float), timelineGroupId);
            GUILayout.EndHorizontal();

            bool changed = false;

            if (sliderInteracted && Mathf.Abs(sliderRaw - value) > 1e-5f)
            {
                value = Mathf.Clamp(sliderRaw, min, max);
                _numericBuffers[ctrlKey] = FormatFloat(value, min, max);
                changed = true;
            }

            if (nextBuf != buf)
            {
                _numericBuffers[ctrlKey] = nextBuf;
                if (TryParseFloatFlexible(nextBuf, out float parsed))
                {
                    float clamped = Mathf.Clamp(parsed, min, max);
                    if (Mathf.Abs(clamped - value) > 1e-6f)
                    {
                        value = clamped;
                        changed = true;
                    }
                }
            }

            if (copyClicked)
            {
                string s = FormatFloat(value, min, max);
                GUIUtility.systemCopyBuffer = s;
                _statusMessage = $"Copied {label}: {s}";
            }
            if (pasteClicked)
            {
                string clip = GUIUtility.systemCopyBuffer ?? string.Empty;
                if (TryParseFloatFlexible(clip, out float parsed))
                {
                    float clamped = Mathf.Clamp(parsed, min, max);
                    if (Mathf.Abs(clamped - value) > 1e-6f)
                    {
                        value = clamped;
                        changed = true;
                    }
                    string formatted = FormatFloat(value, min, max);
                    _numericBuffers[ctrlKey] = formatted;
                    _statusMessage = $"Pasted {label}: {formatted}";
                }
                else
                {
                    _statusMessage = $"Clipboard is not a valid number for {label}.";
                }
            }
            if (resetClicked && Mathf.Abs(value - resetValue) > 1e-6f)
            {
                value = resetValue;
                _numericBuffers[ctrlKey] = FormatFloat(value, min, max);
                changed = true;
            }

            Event ev = Event.current;
            if (isFocused && ev.type == EventType.KeyDown && (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter))
            {
                GUI.FocusControl(null);
                _numericBuffers[ctrlKey] = FormatFloat(value, min, max);
                ev.Use();
            }
            else
            {
                int wheelDir = ResolveWheelDirection(ctrlKey, sliderRect, textRect, isFocused, ev);
                if (wheelDir != 0)
                {
                    float step = ComputeFloatWheelStep(min, max, ev);
                    float next = Mathf.Clamp(Mathf.Round((value + wheelDir * step) * 10000f) / 10000f, min, max);
                    if (Mathf.Abs(next - value) > 1e-6f)
                    {
                        value = next;
                        _numericBuffers[ctrlKey] = FormatFloat(value, min, max);
                        changed = true;
                    }
                }
            }

            return changed;
        }

        private static bool TryParseIntFlexible(string text, out int result)
        {
            result = 0;
            if (CompatString.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim();
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out result) ||
                   int.TryParse(s, NumberStyles.Integer, CultureInfo.CurrentCulture, out result);
        }

        private static bool TryParseFloatFlexible(string text, out float result)
        {
            result = 0f;
            if (CompatString.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim();
            bool ok = float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out result) ||
                      float.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out result);
            return ok && !float.IsNaN(result) && !float.IsInfinity(result);
        }

        private static string FormatFloat(float v, float min, float max)
        {
            float range = max - min;
            if (range <= 2.5f) return v.ToString("F3", CultureInfo.InvariantCulture);
            if (range <= 50f) return v.ToString("F2", CultureInfo.InvariantCulture);
            return v.ToString("F1", CultureInfo.InvariantCulture);
        }

        private static float ComputeFloatWheelStep(float min, float max, Event ev)
        {
            float range = max - min;
            float step;
            if (range <= 0.12f) step = 0.002f;
            else if (range <= 0.5f) step = 0.01f;
            else if (range <= 2.5f) step = 0.05f;
            else if (range <= 12f) step = 0.2f;
            else if (range <= 50f) step = 0.5f;
            else step = 5f;

            if (ev.shift) step *= 0.1f;
            else if (ev.control) step *= 5f;
            return step;
        }

        private bool DrawCurveEndpoints(string label, CurveDto curve, CurveDto resetCurve, float min, float max)
        {
            if (curve == null || curve.Keys.Count == 0) return false;
            var first = curve.Keys[0];
            var last = curve.Keys[curve.Keys.Count - 1];

            float resetRoot = first.Value;
            float resetTip = last.Value;
            if (resetCurve != null && resetCurve.Keys != null && resetCurve.Keys.Count > 0)
            {
                resetRoot = resetCurve.Keys[0].Value;
                resetTip = resetCurve.Keys[resetCurve.Keys.Count - 1].Value;
            }

            GUILayout.BeginVertical(_theme.SubCardStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _theme.BoldLabelStyle, GUILayout.ExpandWidth(true));
            Rect previewRect = GUILayoutUtility.GetRect(58f, 16f, GUILayout.Width(58f), GUILayout.Height(16f));
            _theme.DrawCurvePreview(previewRect, first.Value, last.Value, min, max);
            GUILayout.EndHorizontal();

            float v0 = first.Value;
            float v1 = last.Value;
            bool c0 = DrawFloatSlider("  Root (腰側 / t=0)", ref v0, min, max, resetRoot, label + "_Root");
            bool c1 = DrawFloatSlider("  Tip  (裾側 / t=1)", ref v1, min, max, resetTip, label + "_Tip");

            bool changed = c0 || c1;
            if (c0) first.Value = v0;
            if (c1) last.Value = v1;

            if (changed && curve.Keys.Count == 2)
            {
                float dt = Mathf.Max(1e-4f, last.Time - first.Time);
                float slope = (last.Value - first.Value) / dt;
                first.InTangent = slope;
                first.OutTangent = slope;
                last.InTangent = slope;
                last.OutTangent = slope;
            }
            GUILayout.EndVertical();
            return changed;
        }
    }
}
