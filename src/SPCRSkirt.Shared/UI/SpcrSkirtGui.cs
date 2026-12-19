using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using KKAPI.Maker;
using KKAPI.Studio;
using KKAPI.Utilities;
using SPCR;
using SPCRSkirt.Compat;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Localization;
using SPCRSkirt.Timeline;
using Studio;
using UnityEngine;

namespace SPCRSkirt.UI
{
    public partial class SpcrSkirtGui : ImguiWindow<SpcrSkirtGui>
    {
        private enum MainTab
        {
            Basic,
            Advanced,
            Settings
        }

        private enum LeftTab
        {
            Edit,
            Assign
        }

        private sealed class ScrollPaneGuard
        {
            public Vector2 ScrollPos;
            public Rect ViewRect;
            public float LastScrollTime = -10f;
            public bool MouseInView = true;
        }

        private const float LeftPaneWidth = 340f;
        private const float PaneScrollCooldownSec = 0.45f;
        private const float SliderHoverDwellSec = 0.20f;
        private const float HeaderDragHeight = 34f;

        private int CollidersWindowId => WindowId + 1;
        private int GrabWindowId => WindowId + 2;
        private int DebugWindowId => WindowId + 3;
        private int DropdownOverlayWindowId => WindowId + 10;

        // Window visibility & rects
        private bool _showCollidersWindow;
        private bool _showGrabWindow;
        private bool _showDebugWindow;
        private bool _subWindowRectsInitialized;
        private Rect _collidersWindowRect;
        private Rect _grabWindowRect;
        private Rect _debugWindowRect;
        private int _bringToFrontWindowId = -1;

        // Interactive window edge/corner resize state (0=none, 1=main, 2=colliders, 3=grab, 4=debug)
        private int _resizingWindowKind;
        private int _resizeEdges; // 1=right, 2=bottom, 3=corner
        private Vector2 _resizeStartMouse;
        private Rect _resizeStartRect;
        private float _resizeMinW;
        private float _resizeMinH;

        // Main navigation & selection state
        private MainTab _currentTab = MainTab.Basic;
        private LeftTab _leftTab = LeftTab.Edit;
        private string _selectedGroupId = PhysicsGroupIds.Default;
        private string _selectedSlotKey = string.Empty;
        private bool _debugSelectedSlotOnly;

        // Left pane search & foldouts
        private string _editSlotFilter = string.Empty;
        private string _assignSlotFilter = string.Empty;
        private bool _showUnassignedOther = true;
        private bool _showUnassignedSingleChain = false;
        private Vector2 _leftEditScrollPos;
        private Vector2 _leftAssignScrollPos;
        private Rect _leftEditScrollViewRect;
        private Rect _leftAssignScrollViewRect;
        private bool _mouseInLeftScrollView = true;

        // Scroll guards for slider-bearing windows
        private readonly ScrollPaneGuard _mainRightScrollGuard = new ScrollPaneGuard();
        private readonly ScrollPaneGuard _collidersScrollGuard = new ScrollPaneGuard();
        private readonly ScrollPaneGuard _grabScrollGuard = new ScrollPaneGuard();
        private ScrollPaneGuard _activeScrollGuard;
        private string _activeWindowTag = "main";
        private Vector2 _debugScrollPos;

        // Slider hover / Win32 H-Wheel tracking
        private string _hoveredSliderKey = string.Empty;
        private float _hoveredSliderSince = -10f;
        private bool _anySliderHoveredThisRepaint;
        private int _lastHoverRepaintFrame = -1;
        private int _pendingWin32HWheelSteps;
        private int _hWheelQueuedFrame = -1;

        // Target & preset state
        private int _selectedCharaFallbackIndex;
        private int _selectedPresetIndex;
        private string _newPresetName = "CustomSkirt";
        private string _deletePresetCandidate = string.Empty;
        private bool _confirmingPresetDelete;
        private string _statusMessage = string.Empty;
        private string _excludedBonesInput = string.Empty;
        private string _newGroupName = string.Empty;

        private const float WeightCleanupDebounceSec = 0.15f;
        private bool _weightCleanupApplyPending;
        private float _weightCleanupPendingTime;
        private SpcrSkirtCharaController _weightCleanupPendingTarget;

        private SpcrSkirtCharaController _lastTarget;
        private OCIChar _timelineOci;
        private SpcrSkirtCharaController _timelineOciOwner;
        private readonly Dictionary<string, string> _numericBuffers = new Dictionary<string, string>();
        private readonly Dictionary<string, SPCRSkirtConfig> _presetBaselineCache = new Dictionary<string, SPCRSkirtConfig>(StringComparer.Ordinal);
        private readonly SPCRSkirtConfig _defaultConfigBaseline = new SPCRSkirtConfig();

        private SPCRSkirtConfig _sectionClipboard;
        private string _sectionClipboardId;
        private ColliderPartTuning _partTuningClipboard;

        // Throwaway snapshot for groups whose CustomPhysics is still null
        private SPCRSkirtConfig _scratchPhysics;
        private string _scratchPhysicsKey = string.Empty;

        // Sub-window UI state
        private bool _colGlobalExpanded = true;
        private readonly Dictionary<string, bool> _colPartExpanded = new Dictionary<string, bool>(StringComparer.Ordinal);
        private readonly bool[] _grabSlotExpanded = { true, false, false, false };

        // ---- Skirt Grab Phase 2: 外部ターゲット [Pick Object] 待機・4 ウィンドウ共通ロック・Pick 直後スティッキー ----
        private static SpcrSkirtGui _activeInstance;
        private static int _lastEscapeConsumedFrame = -1;
        // [Pick Object] 待機中に編集対象キャラ A を固定するロック。
        private SpcrSkirtCharaController _lockedTargetController;
        // Pick 成立直後、捕捉先 B のノードが選択されている間 A へ編集対象を留めるスティッキー（E3/G4）。
        private SpcrSkirtCharaController _postPickStickyTarget;
        private TreeNodeObject _postPickIgnoredNode;
        // [Pick Object] 待機状態（OnGUI 限定・1 スロットのみ）。
        private bool _grabPickWaiting;
        private int _grabPickSlot = -1;
        private GuideObject _grabPickInitGuide;
        private TreeNodeObject _grabPickInitNode;
        private string _grabPickStatus = string.Empty;

        // Shared UI helpers
        private SpcrSkirtTheme _theme;
        private readonly GuiDropdown _dropdown = new GuiDropdown();
        private readonly ColliderPreviewTexture _colliderPreview = new ColliderPreviewTexture();

        public string SelectedGroupId => _selectedGroupId;
        public string SelectedSlotKey => _selectedSlotKey;
        public bool DebugSelectedSlotOnly => _debugSelectedSlotOnly;

        private void Awake()
        {
            SpcrLocalization.Changed += OnLanguageChanged;
        }

        private void OnLanguageChanged()
        {
            _numericBuffers.Clear();
            _dropdown.Close();
            _statusMessage = string.Empty;
            SpcrSkirtTimeline.NotifyLanguageChanged();
        }

        protected override void OnEnable()
        {
            _activeInstance = this;
            Title = SpcrSkirtPlugin.PluginName + " v" + SpcrSkirtPlugin.Version;
            MinimumSize = new Vector2(820f, 480f);
            _pendingWin32HWheelSteps = 0;
            _hWheelQueuedFrame = -1;
            _lastHoverRepaintFrame = -1;
            _anySliderHoveredThisRepaint = false;
            _hoveredSliderKey = string.Empty;
            _dropdown.Close();
            Win32HWheelHook.Install();
            base.OnEnable();
        }

        private void OnDisable()
        {
            _pendingWin32HWheelSteps = 0;
            _hWheelQueuedFrame = -1;
            _lastHoverRepaintFrame = -1;
            _anySliderHoveredThisRepaint = false;
            _hoveredSliderKey = string.Empty;
            _dropdown.Close();
            CancelGrabTargetPick();
            FlushPendingWeightCleanupApply();
            Win32HWheelHook.Uninstall();
        }

        private void FlushPendingWeightCleanupApply()
        {
            if (!_weightCleanupApplyPending) return;
            var pending = _weightCleanupPendingTarget;
            _weightCleanupApplyPending = false;
            _weightCleanupPendingTarget = null;
            if (pending != null)
            {
                pending.ApplyParametersInPlace();
            }
        }

        private void OnDestroy()
        {
            SpcrLocalization.Changed -= OnLanguageChanged;
            if (_activeInstance == this) _activeInstance = null;
            Win32HWheelHook.Uninstall();
            _dropdown.Close();
            _colliderPreview.Dispose();
            if (_theme != null)
            {
                _theme.Dispose();
                _theme = null;
            }
        }

        /// <summary>
        /// CharaStudio の <c>ShortcutKeyCtrl.Update</c> が Esc で終了確認ダイアログを開く直前に呼ばれ、
        /// SPCRSkirt が <c>[Pick Object]</c> 待機中（または同フレームで Esc キャンセル直後）であれば
        /// Studio 側への Esc 伝播を抑止する。
        /// </summary>
        internal static bool ConsumeStudioEscapeIfPicking()
        {
            int frame = Time.frameCount;
            if (_lastEscapeConsumedFrame == frame) return true;

            var inst = _activeInstance;
            if (inst != null && inst.enabled && inst._grabPickWaiting && !inst._dropdown.IsOpen)
            {
                _lastEscapeConsumedFrame = frame;
                inst.CancelGrabTargetPick();
                return true;
            }
            return false;
        }

        private void Update()
        {
            if (_grabPickWaiting && !_dropdown.IsOpen && Input.GetKeyDown(KeyCode.Escape))
            {
                _lastEscapeConsumedFrame = Time.frameCount;
                CancelGrabTargetPick();
            }

            if (!Win32HWheelHook.IsInstalled)
            {
                Win32HWheelHook.Install();
            }

            if (_pendingWin32HWheelSteps != 0 && Time.frameCount != _hWheelQueuedFrame)
            {
                _pendingWin32HWheelSteps = 0;
            }

            if (_weightCleanupApplyPending
                && Time.realtimeSinceStartup - _weightCleanupPendingTime >= WeightCleanupDebounceSec)
            {
                FlushPendingWeightCleanupApply();
            }

            int steps = Win32HWheelHook.ConsumeSteps();
            if (steps != 0)
            {
                Vector2 guiMouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
                bool insideAny = WindowRect.Contains(guiMouse)
                    || (_showCollidersWindow && _collidersWindowRect.Contains(guiMouse))
                    || (_showGrabWindow && _grabWindowRect.Contains(guiMouse))
                    || (_showDebugWindow && _debugWindowRect.Contains(guiMouse));

                if (insideAny)
                {
                    _pendingWin32HWheelSteps += steps;
                    _hWheelQueuedFrame = Time.frameCount;
                }
            }
        }

        protected override Rect GetDefaultWindowRect(Rect screenRect)
        {
            float w = Mathf.Min(960f, screenRect.width - 20f);
            float h = Mathf.Clamp(760f, 440f, screenRect.height - 60f);
            float x = Mathf.Clamp(80f, 10f, Mathf.Max(10f, screenRect.width - w - 10f));
            float y = Mathf.Clamp(36f, 10f, Mathf.Max(10f, screenRect.height - h - 10f));
            return new Rect(x, y, w, h);
        }

        private void EnsureSubWindowRects()
        {
            if (_subWindowRectsInitialized) return;
            _subWindowRectsInitialized = true;

            float sw = Screen.width;
            float sh = Screen.height;

            float colW = Mathf.Min(560f, sw - 20f);
            float colH = Mathf.Clamp(720f, 420f, sh - 60f);
            float colX = Mathf.Clamp(WindowRect.xMax + 10f, 10f, Mathf.Max(10f, sw - colW - 10f));
            _collidersWindowRect = new Rect(colX, Mathf.Clamp(WindowRect.y, 10f, Mathf.Max(10f, sh - colH - 10f)), colW, colH);

            float grabW = Mathf.Min(520f, sw - 20f);
            float grabH = Mathf.Clamp(680f, 420f, sh - 60f);
            float grabX = Mathf.Clamp(WindowRect.xMax + 34f, 10f, Mathf.Max(10f, sw - grabW - 10f));
            _grabWindowRect = new Rect(grabX, Mathf.Clamp(WindowRect.y + 24f, 10f, Mathf.Max(10f, sh - grabH - 10f)), grabW, grabH);

            float dbgW = Mathf.Min(390f, sw - 20f);
            float dbgH = Mathf.Clamp(680f, 400f, sh - 60f);
            float dbgX = Mathf.Clamp(sw - dbgW - 16f, 10f, Mathf.Max(10f, sw - dbgW - 10f));
            _debugWindowRect = new Rect(dbgX, Mathf.Clamp(WindowRect.y + 40f, 10f, Mathf.Max(10f, sh - dbgH - 10f)), dbgW, dbgH);
        }

        private static Rect ClampWindowRect(Rect rect, float minW, float minH)
        {
            float sw = Mathf.Max(320f, Screen.width);
            float sh = Mathf.Max(240f, Screen.height);
            rect.width = Mathf.Clamp(rect.width, Mathf.Min(minW, sw - 16f), sw - 16f);
            rect.height = Mathf.Clamp(rect.height, Mathf.Min(minH, sh - 16f), sh - 16f);
            rect.x = Mathf.Clamp(rect.x, 8f, Mathf.Max(8f, sw - rect.width - 8f));
            rect.y = Mathf.Clamp(rect.y, 8f, Mathf.Max(8f, sh - rect.height - 8f));
            return rect;
        }

        private void UpdateWindowResize(Event ev)
        {
            if (ev == null || _dropdown.IsOpen)
            {
                if (_resizingWindowKind != 0 && ev != null && ev.type == EventType.MouseUp)
                {
                    _resizingWindowKind = 0;
                    _resizeEdges = 0;
                }
                return;
            }

            if (_resizingWindowKind != 0)
            {
                if (ev.type == EventType.MouseDrag || ev.type == EventType.MouseMove)
                {
                    Vector2 delta = ev.mousePosition - _resizeStartMouse;
                    Rect next = _resizeStartRect;
                    if ((_resizeEdges & 1) != 0) next.width = _resizeStartRect.width + delta.x;
                    if ((_resizeEdges & 2) != 0) next.height = _resizeStartRect.height + delta.y;
                    next = ClampWindowRect(next, _resizeMinW, _resizeMinH);

                    switch (_resizingWindowKind)
                    {
                        case 1: WindowRect = next; break;
                        case 2: _collidersWindowRect = next; break;
                        case 3: _grabWindowRect = next; break;
                        case 4: _debugWindowRect = next; break;
                    }
                    ev.Use();
                }
                else if (ev.type == EventType.MouseUp)
                {
                    _resizingWindowKind = 0;
                    _resizeEdges = 0;
                    ev.Use();
                }
                return;
            }

            if (ev.type != EventType.MouseDown || ev.button != 0) return;

            int kind = HitTestTopmostResizableWindow(ev.mousePosition, out Rect hitRect, out float minW, out float minH);
            if (kind == 0) return;

            int edges = DetectResizeEdges(hitRect, ev.mousePosition);
            if (edges == 0) return;

            _resizingWindowKind = kind;
            _resizeEdges = edges;
            _resizeStartMouse = ev.mousePosition;
            _resizeStartRect = hitRect;
            _resizeMinW = minW;
            _resizeMinH = minH;

            if (kind == 2) _bringToFrontWindowId = CollidersWindowId;
            else if (kind == 3) _bringToFrontWindowId = GrabWindowId;
            else if (kind == 4) _bringToFrontWindowId = DebugWindowId;

            ev.Use();
        }

        private int HitTestTopmostResizableWindow(Vector2 pos, out Rect rect, out float minW, out float minH)
        {
            if (_showDebugWindow && _debugWindowRect.Contains(pos))
            {
                rect = _debugWindowRect; minW = 340f; minH = 360f; return 4;
            }
            if (_showGrabWindow && _grabWindowRect.Contains(pos))
            {
                rect = _grabWindowRect; minW = 440f; minH = 380f; return 3;
            }
            if (_showCollidersWindow && _collidersWindowRect.Contains(pos))
            {
                rect = _collidersWindowRect; minW = 500f; minH = 400f; return 2;
            }
            if (WindowRect.Contains(pos))
            {
                rect = WindowRect; minW = MinimumSize.x; minH = MinimumSize.y; return 1;
            }
            rect = default(Rect); minW = 0f; minH = 0f; return 0;
        }

        private static int DetectResizeEdges(Rect rect, Vector2 pos)
        {
            const float edgeBand = 10f;
            const float cornerBand = 18f;

            bool nearRight = pos.x >= rect.xMax - edgeBand && pos.x <= rect.xMax + 4f;
            bool nearBottom = pos.y >= rect.yMax - edgeBand && pos.y <= rect.yMax + 4f;
            bool inCorner = pos.x >= rect.xMax - cornerBand && pos.x <= rect.xMax + 4f
                         && pos.y >= rect.yMax - cornerBand && pos.y <= rect.yMax + 4f;

            int edges = 0;
            if (nearRight || inCorner) edges |= 1;
            if (nearBottom || inCorner) edges |= 2;
            return edges;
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
            EnsureSubWindowRects();

            var prevSkin = GUI.skin;
            GUI.skin = _theme.Skin;

            Event ev = Event.current;
            if (_grabPickWaiting && !_dropdown.IsOpen && ev.type == EventType.KeyDown && ev.keyCode == KeyCode.Escape)
            {
                // SPCR ウィンドウ内にカーソルがあると EatInputInRect -> Input.ResetInputAxes() により
                // Update() の Input.GetKeyDown(Escape) が消されるため、OnGUI 先頭の KeyDown でも受ける。
                ev.Use();
                _lastEscapeConsumedFrame = Time.frameCount;
                CancelGrabTargetPick();
            }

            if (ev.type == EventType.Layout)
            {
                if (_grabPickWaiting && !_showGrabWindow)
                {
                    CancelGrabTargetPick();
                }
                else
                {
                    // [Pick Object] 待機中の選択捕捉は Layout 先頭で 1 回だけ処理し、
                    // 全 4 ウィンドウ間のフレーム整合と Layout/Repaint コントロール一致を保つ（E8）。
                    UpdateGrabObjectPick();
                }
            }

            UpdateWindowResize(ev);

            if (ev.type == EventType.Repaint && _lastHoverRepaintFrame != Time.frameCount)
            {
                if (!_anySliderHoveredThisRepaint)
                {
                    _hoveredSliderKey = string.Empty;
                }
                _anySliderHoveredThisRepaint = false;
                _lastHoverRepaintFrame = Time.frameCount;
            }

            // 1. Main Window
            WindowRect = ClampWindowRect(WindowRect, MinimumSize.x, MinimumSize.y);
            WindowRect = GUILayout.Window(WindowId, WindowRect, DrawMainWindow, string.Empty, _theme.WindowStyle);
            WindowRect = ClampWindowRect(WindowRect, MinimumSize.x, MinimumSize.y);
            IMGUIUtils.EatInputInRect(WindowRect);

            // 2. Colliders Sub-Window
            if (_showCollidersWindow)
            {
                _collidersWindowRect = ClampWindowRect(_collidersWindowRect, 500f, 400f);
                _collidersWindowRect = GUILayout.Window(CollidersWindowId, _collidersWindowRect, DrawCollidersWindow, string.Empty, _theme.WindowStyle);
                _collidersWindowRect = ClampWindowRect(_collidersWindowRect, 500f, 400f);
                if (_bringToFrontWindowId == CollidersWindowId)
                {
                    GUI.BringWindowToFront(CollidersWindowId);
                    _bringToFrontWindowId = -1;
                }
                IMGUIUtils.EatInputInRect(_collidersWindowRect);
            }

            // 3. Grab Sub-Window
            if (_showGrabWindow)
            {
                _grabWindowRect = ClampWindowRect(_grabWindowRect, 440f, 380f);
                _grabWindowRect = GUILayout.Window(GrabWindowId, _grabWindowRect, DrawGrabWindow, string.Empty, _theme.WindowStyle);
                _grabWindowRect = ClampWindowRect(_grabWindowRect, 440f, 380f);
                if (_bringToFrontWindowId == GrabWindowId)
                {
                    GUI.BringWindowToFront(GrabWindowId);
                    _bringToFrontWindowId = -1;
                }
                IMGUIUtils.EatInputInRect(_grabWindowRect);
            }

            // 4. Debug & Info Sub-Window
            if (_showDebugWindow)
            {
                _debugWindowRect = ClampWindowRect(_debugWindowRect, 340f, 360f);
                _debugWindowRect = GUILayout.Window(DebugWindowId, _debugWindowRect, DrawDebugWindow, string.Empty, _theme.WindowStyle);
                _debugWindowRect = ClampWindowRect(_debugWindowRect, 340f, 360f);
                if (_bringToFrontWindowId == DebugWindowId)
                {
                    GUI.BringWindowToFront(DebugWindowId);
                    _bringToFrontWindowId = -1;
                }
                IMGUIUtils.EatInputInRect(_debugWindowRect);
            }

            // 5. Topmost Dropdown Overlay (renders above all windows and ScrollViews)
            _dropdown.DrawOverlay(DropdownOverlayWindowId, _theme);

            GUI.skin = prevSkin;
        }

        private void DrawMainWindow(int id)
        {
            bool xuaBlocked = AutoTranslatorGuard.Begin();
            try
            {
                _activeWindowTag = "main";
                try
                {
                    DrawContents();
                    IMGUIUtils.DrawTooltip(WindowRect);
                }
                catch (Exception ex)
                {
                    if (!ex.Message.Contains("GUILayout"))
                    {
                        SpcrSkirtPlugin.Log?.LogError($"[{Title}] Main GUI error: {ex}");
                    }
                }

                GUI.DragWindow(new Rect(0f, 0f, WindowRect.width, HeaderDragHeight));
            }
            finally
            {
                AutoTranslatorGuard.End(xuaBlocked);
            }
        }

        private void ToggleCollidersWindow()
        {
            _showCollidersWindow = !_showCollidersWindow;
            if (_showCollidersWindow) _bringToFrontWindowId = CollidersWindowId;
            _dropdown.Close();
        }

        private void ToggleGrabWindow()
        {
            _showGrabWindow = !_showGrabWindow;
            if (_showGrabWindow) _bringToFrontWindowId = GrabWindowId;
            else CancelGrabTargetPick(); // [X] / トグルで Grab ウィンドウを閉じたら Pick 待機・ロック・スティッキーを全解除。
            _dropdown.Close();
        }

        private void ToggleDebugWindow()
        {
            _showDebugWindow = !_showDebugWindow;
            if (_showDebugWindow) _bringToFrontWindowId = DebugWindowId;
            _dropdown.Close();
        }

        public SpcrSkirtCharaController ResolveTargetController()
        {
            // Phase 2: [Pick Object] 待機中ロック ＆ Pick 成立直後の UI 乗っ取り防止スティッキー（E3/G4）を最優先。
            var overridden = ResolvePickOverrideTarget();
            if (overridden != null) return overridden;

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

        /// <summary>
        /// Pick 待機中のロック対象、または Pick 直後スティッキー対象（編集対象キャラ A）を返す。
        /// ロック／スティッキーが無い・解除済みなら null を返し、通常の選択解決へフォールスルーさせる。
        /// </summary>
        private SpcrSkirtCharaController ResolvePickOverrideTarget()
        {
            // 待機ロック: [Pick Object] でキャラ A をロック中。A（または ChaControl）が削除されたら待機ごと解除。
            if (_grabPickWaiting)
            {
                if (IsPickControllerGone(_lockedTargetController))
                {
                    CancelGrabTargetPick();
                    return null;
                }
                return _lockedTargetController;
            }

            // Pick 成立直後スティッキー: 捕捉先 B のノードが選択されている間は A を返し続け、
            // 次フレームに Studio の選択が B へ乗っ取るのを防ぐ（E3/G4）。
            if (_postPickStickyTarget != null)
            {
                bool stickyAlive = !IsPickControllerGone(_postPickStickyTarget);
                bool nodeStillIgnored = false;
                if (stickyAlive && StudioAPI.InsideStudio && Studio.Studio.IsInstance())
                {
                    var tree = Studio.Studio.Instance.treeNodeCtrl;
                    var node = tree != null ? tree.selectNode : null;
                    if (_postPickIgnoredNode == null)
                    {
                        // FK 3D ギズモ捕捉などで pick 時 selectNode が null だった場合: ツリー選択が無い状態
                        // （null）が続く間は A へ留め、具体的な別ノードが選ばれたら解除する。
                        nodeStillIgnored = (node == null);
                    }
                    else
                    {
                        nodeStillIgnored = (node == _postPickIgnoredNode);
                    }
                }

                if (!stickyAlive || !nodeStillIgnored)
                {
                    // ユーザーが別ノードを選択／選択解除、または A が削除された → スティッキー解除し通常解決へ。
                    _postPickStickyTarget = null;
                    _postPickIgnoredNode = null;
                    return null;
                }
                return _postPickStickyTarget;
            }

            return null;
        }

        /// <summary>Pick ロック／スティッキーで保持していたコントローラが Unity 的に破棄済みか（キャラ削除）。</summary>
        private static bool IsPickControllerGone(SpcrSkirtCharaController ctrl)
        {
            if (ctrl == null) return true; // Unity オーバーロード == で破棄済みラッパも null 判定。
            return ctrl.ChaControl == null;
        }

        /// <summary>
        /// [Pick Object] 待機・ロック・Pick 直後スティッキーを全解除する。Grab ウィンドウ閉鎖・Esc・[Cancel]・
        /// 対象キャラ削除・OnDisable の全閉鎖経路から呼ぶ（Task 2.3.1）。冪等。
        /// </summary>
        public void CancelGrabTargetPick()
        {
            _grabPickWaiting = false;
            _grabPickSlot = -1;
            _lockedTargetController = null;
            _grabPickInitGuide = null;
            _grabPickInitNode = null;
            _grabPickStatus = string.Empty;
            _postPickStickyTarget = null;
            _postPickIgnoredNode = null;
        }

        /// <summary>[Pick Object] 待機中かつ指定スロットの待機か（GrabWindow のバナー／ボタン表示用）。</summary>
        public bool IsGrabObjectPickWaiting(int slotIndex)
        {
            return _grabPickWaiting && _grabPickSlot == slotIndex;
        }

        /// <summary>現在の Pick 待機ステータスメッセージ（待機バナー用）。</summary>
        public string GrabPickStatus => _grabPickStatus;

        /// <summary>
        /// 外部ターゲット（他キャラ手・Studio アイテム/FK）の [Pick Object] 待機を開始する。
        /// 待機中は編集対象を target（キャラ A）へロックし、開いていたドロップダウンを閉じる。
        /// </summary>
        public void StartGrabObjectPick(SpcrSkirtCharaController target, int slotIndex)
        {
            if (target == null || slotIndex < 0 || slotIndex >= SPCRSkirtConfig.MaxGrabSlots) return;

            _dropdown.Close();
            _postPickStickyTarget = null;
            _postPickIgnoredNode = null;

            _lockedTargetController = target;
            _grabPickWaiting = true;
            _grabPickSlot = slotIndex;
            _grabPickStatus = Loc.T("grab.pick.prompt", "Click a character, item, folder, or item FK bone in Workspace / 3D view (Esc to cancel).");

            GuideObject initGuide = null;
            TreeNodeObject initNode = null;
            try
            {
                if (StudioAPI.InsideStudio && Studio.Studio.IsInstance())
                {
                    if (Singleton<GuideObjectManager>.IsInstance())
                        initGuide = Singleton<GuideObjectManager>.Instance.selectObject;
                    var tree = Studio.Studio.Instance.treeNodeCtrl;
                    if (tree != null) initNode = tree.selectNode;
                }
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning($"[GrabPick] start snapshot failed: {ex.Message}");
            }
            _grabPickInitGuide = initGuide;
            _grabPickInitNode = initNode;
        }

        /// <summary>
        /// [Pick Object] 待機中の選択捕捉ステートマシン（OnGUI 限定・Grab ウィンドウから毎フレーム呼ぶ）。
        /// GuideObjectManager.selectObject / treeNodeCtrl.selectNode の getter は内部で GC を伴うため
        /// LateUpdate では絶対に呼ばず、GUI 表示中／Pick 待機中のここでだけ呼ぶ（E8）。
        /// </summary>
        public void UpdateGrabObjectPick()
        {
            if (!_grabPickWaiting) return;

            var target = _lockedTargetController;
            if (IsPickControllerGone(target))
            {
                CancelGrabTargetPick();
                return;
            }

            if (!StudioAPI.InsideStudio || !Studio.Studio.IsInstance())
            {
                CancelGrabTargetPick();
                return;
            }

            var studio = Studio.Studio.Instance;
            GuideObject guide = null;
            TreeNodeObject node = null;
            try
            {
                if (Singleton<GuideObjectManager>.IsInstance())
                    guide = Singleton<GuideObjectManager>.Instance.selectObject;
                if (studio.treeNodeCtrl != null)
                    node = studio.treeNodeCtrl.selectNode;
            }
            catch (Exception ex)
            {
                _grabPickStatus = Loc.F("grab.pick.readError", "Pick read error: {0}", ex.Message);
                return;
            }

            // E12: 待機中に選択が null になったら初期スナップショットも null へ更新し、元々選択中だった
            // オブジェクトの再クリック（null → 同オブジェクト）も「変化」として捕捉できるようにする。
            if (guide == null) _grabPickInitGuide = null;
            if (node == null) _grabPickInitNode = null;

            var cfg = target.Config;
            SkirtGrabSlotConfig slot = null;
            if (cfg != null && cfg.GrabSlots != null && _grabPickSlot >= 0 && _grabPickSlot < cfg.GrabSlots.Count)
                slot = cfg.GrabSlots[_grabPickSlot];
            if (slot == null)
            {
                CancelGrabTargetPick();
                return;
            }

            // 3D ギズモ経路（FK 多段遡り E2）。初期ガイドから変化した非 null ガイドを新規選択とみなす。
            if (guide != null && guide != _grabPickInitGuide)
            {
                if (TryCaptureFromGuide(target, slot, guide, node))
                {
                    FinishGrabObjectPick(target, node);
                    return;
                }
                // 自キャラ除外・解決不能で待機継続の場合、同じ選択を毎フレーム再処理しないよう初期値を現在へ更新。
                _grabPickInitGuide = guide;
                _grabPickInitNode = node;
                return;
            }

            // Workspace ツリーフォールバック（ギズモを持たない／非表示ノード E8/E12）。
            if (node != null && node != _grabPickInitNode)
            {
                ObjectCtrlInfo oci = null;
                if (studio.dicInfo != null) studio.dicInfo.TryGetValue(node, out oci);
                if (oci != null && TryCaptureFromOci(target, slot, oci, null, string.Empty))
                {
                    FinishGrabObjectPick(target, node);
                    return;
                }
                _grabPickInitNode = node;
                _grabPickInitGuide = guide;
            }
        }

        /// <summary>3D ギズモ選択を parentGuide 多段遡りで親 OCI へ解決し、FK 子ボーンなら相対 SubPath を抽出する（E2）。</summary>
        private bool TryCaptureFromGuide(
            SpcrSkirtCharaController target,
            SkirtGrabSlotConfig slot,
            GuideObject selectGuide,
            TreeNodeObject currentNode)
        {
            var studio = Studio.Studio.Instance;

            // 最上位親 GuideObject へ遡る。FK ボーン GuideObject の dicKey は dicObjectCtrl に存在せず、
            // parentGuide が親 OCIItem の GuideObject を指すため、親の dicKey で OCI を引く（E2）。安全上限付き。
            GuideObject rootGuide = selectGuide;
            int hop = 0;
            while (rootGuide.parentGuide != null && hop < 64)
            {
                rootGuide = rootGuide.parentGuide;
                hop++;
            }

            int rootKey = rootGuide.dicKey;
            if (studio.dicObjectCtrl == null ||
                !studio.dicObjectCtrl.TryGetValue(rootKey, out ObjectCtrlInfo oci) || oci == null)
            {
                _grabPickStatus = Loc.T("grab.pick.notGrabbable", "Selected object is not a grabbable Studio target.");
                return false;
            }

            // 子 FK ボーン（selectGuide が親と別）で、親が OCIItem ならアイテムルートからボーンへの相対パスを抽出。
            string subPath = string.Empty;
            bool isChildBone = selectGuide != rootGuide && selectGuide.transformTarget != null;
            if (isChildBone && oci is OCIItem ociItem && ociItem.objectItem != null)
            {
                Transform rootTr = ociItem.objectItem.transform;
                Transform boneTr = selectGuide.transformTarget;
                if (rootTr == null || boneTr == null)
                {
                    _grabPickStatus = Loc.T("grab.pick.fkBoneFail", "Could not resolve the item FK bone transform.");
                    return false;
                }
                string rel = BuildRelativeTransformPath(rootTr, boneTr);
                if (rel == null)
                {
                    _grabPickStatus = Loc.T("grab.pick.fkPathFail", "Could not build FK bone path from the item root.");
                    return false;
                }
                subPath = rel;
            }

            // 他キャラ手の左右自動判定用ヒント（手 IK ギズモ／ボーン名）。
            string sideHint = selectGuide.transformTarget != null ? selectGuide.transformTarget.name : string.Empty;
            return TryCaptureFromOci(target, slot, oci, subPath, sideHint);
        }

        /// <summary>
        /// 捕捉した ObjectCtrlInfo を slot へ適用する。自キャラ除外（E7）・D7 スマート自動切替・Key/SubPath 設定・ロック解除。
        /// 成功で true。自キャラ・解決不能・Key 取得失敗は false（待機継続）。
        /// </summary>
        private bool TryCaptureFromOci(
            SpcrSkirtCharaController target,
            SkirtGrabSlotConfig slot,
            ObjectCtrlInfo oci,
            string forcedSubPath,
            string sideHint)
        {
            if (target == null || slot == null || oci == null) return false;

            var selfCha = target.ChaControl;

            // 自キャラ除外（E7）: 自分自身の手を外部経路では掴まない。自キャラの手は Self Left/Right Hand を使う。
            if (oci is OCIChar selfOc && selfOc.charInfo != null && selfOc.charInfo == selfCha)
            {
                _grabPickStatus = Loc.T("grab.pick.selfExcluded", "That is this character itself. Pick another character, or use Self Left/Right Hand.");
                return false;
            }

            int newKey = GetOciDicKey(oci);
            if (newKey < 0)
            {
                _grabPickStatus = Loc.T("grab.pick.noSceneId", "Could not read the selected object's scene id.");
                return false;
            }

            SkirtGrabTargetType newType;
            string newSubPath = forcedSubPath ?? string.Empty;

            if (oci is OCIChar otherOc && otherOc.charInfo != null)
            {
                // 他キャラ捕捉（D7）。既に OtherChara L/R ならその左右を維持（同じ相手の左右手をワンクリックで）。
                // StudioItem 等からの異種切替では、捕捉ギズモ／ボーン名に _L / Left があれば Left、無ければ Right へ自動設定。
                var cur = slot.TargetType;
                if (cur == SkirtGrabTargetType.OtherCharaLeftHand || cur == SkirtGrabTargetType.OtherCharaRightHand)
                {
                    newType = cur;
                }
                else
                {
                    string hint = string.IsNullOrEmpty(sideHint) ? newSubPath : sideHint;
                    newType = LooksLikeLeftSide(hint)
                        ? SkirtGrabTargetType.OtherCharaLeftHand
                        : SkirtGrabTargetType.OtherCharaRightHand;
                }
                newSubPath = string.Empty; // キャラ手に FK サブパスは使用しない。
            }
            else
            {
                // アイテム／フォルダ／ガイドを持つその他（ライト・カメラ等）→ StudioItem へスマート自動切替（D7）。
                // 2D テキスト等 transform が一切無い OCI は弾いて待機継続（原点への急ジャンプ防止）。
                if (ResolveOciRootTransform(oci) == null)
                {
                    _grabPickStatus = Loc.T("grab.pick.noTransform", "That object has no movable transform (e.g. 2D text). Pick an item, folder, or FK bone.");
                    return false;
                }
                newType = SkirtGrabTargetType.StudioItem;
                // newSubPath は FK ボーン捕捉時のみ非空。ルート／ツリー選択なら ""。
            }

            slot.TargetType = newType;
            slot.TargetObjectKey = newKey;
            slot.TargetSubPath = newSubPath ?? string.Empty;

            // 署名（Type/Key/SubPath）が変わるためロック／解決グループ／キャッシュを即リセットし再解決させる。
            target.ResetGrabSlotLock(_grabPickSlot);
            target.ApplyParametersInPlace();

            string subSuffix = string.IsNullOrEmpty(newSubPath) ? string.Empty : " [" + newSubPath + "]";
            _grabPickStatus = Loc.F("grab.pick.captured", "Captured {0} #{1}{2}.", GrabTargetLabel(newType), newKey, subSuffix);
            return true;
        }

        /// <summary>捕捉成功後に待機を終了し、Pick 直後スティッキーを設定する（E3/G4）。</summary>
        private void FinishGrabObjectPick(SpcrSkirtCharaController target, TreeNodeObject pickedNode)
        {
            _grabPickWaiting = false;
            _grabPickSlot = -1;
            _lockedTargetController = null;
            _grabPickInitGuide = null;
            _grabPickInitNode = null;

            // Pick 成立直後は Studio の selectNode が捕捉対象 B を指したまま残る。次フレームに
            // ResolveTargetController が B へ乗っ取られないよう、selectNode が変わるまで A へスティッキーする。
            _postPickStickyTarget = target;
            _postPickIgnoredNode = pickedNode;
        }

        /// <summary>ObjectCtrlInfo の現行シーン dicKey（objectInfo.dicKey）。objectInfo 未構築なら -1。</summary>
        private static int GetOciDicKey(ObjectCtrlInfo oci)
        {
            if (oci == null || oci.objectInfo == null) return -1;
            return oci.objectInfo.dicKey;
        }

        /// <summary>StudioItem ターゲットのルート Transform 解決順（ランタイム TryResolveExternalGrabTarget と同一）。</summary>
        private static Transform ResolveOciRootTransform(ObjectCtrlInfo oci)
        {
            if (oci is OCIItem ociItem && ociItem.objectItem != null) return ociItem.objectItem.transform;
            if (oci is OCIFolder ociFolder && ociFolder.objectItem != null) return ociFolder.objectItem.transform;
            if (oci.guideObject != null) return oci.guideObject.transformTarget;
            return null;
        }

        /// <summary>
        /// root から target への Unity Transform 相対パス（"Child/Grand"）を構築する。target が root の子孫でない／
        /// ループする場合は null。Transform.Find(path) で再解決できる形式。
        /// </summary>
        private static string BuildRelativeTransformPath(Transform root, Transform target)
        {
            if (root == null || target == null) return null;
            if (target == root) return string.Empty;

            var names = new List<string>();
            var t = target;
            int safety = 0;
            while (t != null && t != root && safety < 256)
            {
                names.Add(t.name);
                t = t.parent;
                safety++;
            }
            if (t != root) return null; // root が祖先に無い（または安全上限）→ 相対パス不能。

            names.Reverse();
            return string.Join("/", names.ToArray());
        }

        /// <summary>他キャラ手の左右判定ヒント（ボーン／サブパス名）に Left 側を示す token が含まれるか。</summary>
        private static bool LooksLikeLeftSide(string hint)
        {
            if (string.IsNullOrEmpty(hint)) return false;
            return hint.IndexOf("_L", StringComparison.OrdinalIgnoreCase) >= 0
                || hint.IndexOf("Left", StringComparison.OrdinalIgnoreCase) >= 0;
        }


        private SpcrSkirtCharaController ResolveAndSyncTarget()
        {
            var target = ResolveTargetController();
            if (target != _lastTarget)
            {
                FlushPendingWeightCleanupApply();
                _lastTarget = target;
                _selectedGroupId = PhysicsGroupIds.Default;
                _selectedSlotKey = string.Empty;
                _confirmingPresetDelete = false;
                _dropdown.Close();
                InvalidateScratchPhysics();
                SyncTextBuffers(target);
            }

            if (target != null)
            {
                var cfg = target.Config;
                // 旧来の初回ターゲット限定ガード（_lastSlotRefreshTarget）を廃し、オンデマンド同期へ一元化する。
                // 通常フレームは LateUpdate(Order 20000) の TickAllLateUpdate 直後で同期済みのためここは即 no-op。
                // OnGUI からはスロット再スキャンを許可せず（allowSlotScan: false）、スキャンを LateUpdate 20000 に一本化する。
                // これにより他 IMGUI プラグインが OnGUI 内で visibleAll を false->true に戻した同一フレームの 1F フライング 0 件偽ラッチを防ぐ。
                target.SyncUiOnDemandIfNeeded(allowSlotScan: false);
                EnsureSelectedGroupAndSlotValid(target, cfg);
            }

            return target;
        }

        private static string GetCharaDisplayName(SpcrSkirtCharaController target)
        {
            if (target == null) return Loc.T("common.none", "None");
            string name = target.ChaFileControl != null ? target.ChaFileControl.parameter.fullname : target.name;
            return CompatString.IsNullOrWhiteSpace(name) ? target.name : name;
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
            var target = ResolveAndSyncTarget();

            if (target == null)
            {
                DrawMainHeader(null);
                GUILayout.BeginVertical(_theme.CardStyle, GUILayout.ExpandHeight(true));
                GUILayout.Label(
                    StudioAPI.InsideStudio
                        ? Loc.T("main.noCharaStudio", "No character selected in Workspace.")
                        : Loc.T("main.noCharaScene", "No character found in scene."),
                    _theme.MutedLabelStyle);
                GUILayout.EndVertical();
                DrawMainFooter(Loc.T("common.none", "None"));
                _theme?.DrawResizeGrip(WindowRect);
                return;
            }

            var cfg = target.Config;
            string selectedSlotLabel = ResolveSelectedSlotLabel(target);

            DrawMainHeader(target);

            // 2-pane main body (Left 340px + Right flexible)
            GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            DrawLeftPane(target, cfg, selectedSlotLabel);
            GUILayout.Space(6f);
            DrawRightPane(target, cfg);
            GUILayout.EndHorizontal();

            // Bottom Debug Bar + Footer
            DrawBottomDebugBar();
            DrawMainFooter(selectedSlotLabel);
            _theme?.DrawResizeGrip(WindowRect);
        }

        private void EnsureSelectedGroupAndSlotValid(SpcrSkirtCharaController target, SPCRSkirtConfig cfg)
        {
            if (cfg == null) return;
            cfg.EnsureGroupsNormalized();

            if (string.IsNullOrEmpty(_selectedGroupId) || cfg.FindGroup(_selectedGroupId) == null)
            {
                _selectedGroupId = PhysicsGroupIds.Default;
            }

            var slots = target.DetectedSkirtSlots;
            if (slots.Count == 0)
            {
                // P2-3: MoreAccessories 待機・_rebuildPending デバウンス・非表示中の再スキャン待機（IsDetectedSlotsDirty）
                // では _selectedSlotKey を保持し、スキャン完了後に選択が先頭へ飛んだり未割当スロットの選択が消えたりするのを防ぐ。
                // dirty が落ちている（スキャン完了済み）のに 0 件なら実際にスロットが存在しないため従来通りクリアする。
                if (!target.IsDetectedSlotsDirty)
                {
                    _selectedSlotKey = string.Empty;
                }
                return;
            }

            // Keep current _selectedSlotKey as long as it exists in DetectedSkirtSlots
            // (so selecting an unassigned slot in the Assign tab does not snap back).
            if (!string.IsNullOrEmpty(_selectedSlotKey))
            {
                for (int i = 0; i < slots.Count; i++)
                {
                    if (string.Equals(slots[i].SlotKey, _selectedSlotKey, StringComparison.Ordinal))
                    {
                        return;
                    }
                }
            }

            // Pick first slot belonging to _selectedGroupId, or empty if group currently has 0 slots
            for (int i = 0; i < slots.Count; i++)
            {
                string gid = cfg.ResolveSlotGroupId(slots[i].SlotKey, slots[i].DefaultGroupId);
                if (string.Equals(gid, _selectedGroupId, StringComparison.Ordinal))
                {
                    _selectedSlotKey = slots[i].SlotKey;
                    return;
                }
            }

            _selectedSlotKey = string.Empty;
        }

        private string ResolveSelectedSlotLabel(SpcrSkirtCharaController target)
        {
            if (target == null || string.IsNullOrEmpty(_selectedSlotKey))
            {
                return Loc.T("left.emptyGroup", "(Empty Group)");
            }

            var slots = target.DetectedSkirtSlots;
            for (int i = 0; i < slots.Count; i++)
            {
                if (string.Equals(slots[i].SlotKey, _selectedSlotKey, StringComparison.Ordinal))
                {
                    return slots[i].DisplayName;
                }
            }

            return _selectedSlotKey;
        }

        private void SyncTextBuffers(SpcrSkirtCharaController target)
        {
            _numericBuffers.Clear();
            InvalidateScratchPhysics();
            if (target == null) return;
            _excludedBonesInput = string.Join(", ", target.Config.ExcludedBoneKeywords.ToArray());
        }

        private void DrawMainHeader(SpcrSkirtCharaController target)
        {
            GUILayout.BeginVertical(_theme.CompactHeaderStyle);

            // Row 1: Single compact header bar
            GUILayout.BeginHorizontal();

            if (target != null)
            {
                Rect swRect = GUILayoutUtility.GetRect(34f, 18f, GUILayout.Width(34f), GUILayout.Height(18f));
                bool nextEnabled = _theme.DrawPillSwitchAt(swRect, target.Config.Enabled);
                if (nextEnabled != target.Config.Enabled)
                {
                    target.Config.Enabled = nextEnabled;
                    target.ApplyParametersInPlace();
                }
                GUILayout.Space(6f);
            }

            GUILayout.Label(SpcrSkirtPlugin.PluginName, _theme.AppTitleStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(4f);
            GUILayout.Label("v" + SpcrSkirtPlugin.Version, _theme.VersionStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(6f);

            bool isLight = SpcrSkirtPlugin.UseLightTheme != null && SpcrSkirtPlugin.UseLightTheme.Value;
            string themeBtnText = isLight ? Loc.T("header.light", "Light") : Loc.T("header.dark", "Dark");
            if (GUILayout.Button(themeBtnText, _theme.ButtonStyle, GUILayout.Width(56f), GUILayout.Height(22f)))
            {
                if (SpcrSkirtPlugin.UseLightTheme != null)
                {
                    SpcrSkirtPlugin.UseLightTheme.Value = !isLight;
                }
            }

            if (target != null)
            {
                GUILayout.Space(4f);
                string charaName = GetCharaDisplayName(target);
                GUILayout.Label(Loc.F("header.target", "Target: {0}", charaName), _theme.BadgeStyle, GUILayout.MaxWidth(200f));

                if (!StudioAPI.InsideStudio && !MakerAPI.InsideMaker)
                {
                    var all = SpcrSkirtCharaController.AllControllers;
                    if (all.Count > 1 && GUILayout.Button(
                        Loc.F("header.nextChara", "Next ({0}/{1})", _selectedCharaFallbackIndex + 1, all.Count),
                        _theme.ButtonStyle, GUILayout.Width(84f), GUILayout.Height(22f)))
                    {
                        _selectedCharaFallbackIndex = (_selectedCharaFallbackIndex + 1) % all.Count;
                    }
                }
            }

            GUILayout.FlexibleSpace();

            if (target != null)
            {
                if (GUILayout.Button(Loc.T("header.export", "Export"), _theme.PrimaryButtonStyle, GUILayout.Width(82f), GUILayout.Height(22f)))
                {
                    ExportXmlViaNativeDialog(target);
                }
                if (GUILayout.Button(Loc.T("header.import", "Import"), _theme.ButtonStyle, GUILayout.Width(76f), GUILayout.Height(22f)))
                {
                    ImportXmlViaNativeDialog(target);
                }
                GUILayout.Space(4f);
            }

            if (GUILayout.Button("X", _theme.CloseButtonStyle, GUILayout.Width(24f), GUILayout.Height(22f)))
            {
                enabled = false;
            }
            GUILayout.EndHorizontal();

            // Conditional FK warning bar
            if (target != null && target.IsStudioSkirtFkActive)
            {
                GUILayout.Space(3f);
                GUILayout.Label(Loc.T("header.fkWarning", "Studio Skirt FK Active - SPCR Paused"), _theme.WarningBannerStyle, GUILayout.ExpandWidth(true));
            }

            GUILayout.EndVertical();
        }

        private void ExportXmlViaNativeDialog(SpcrSkirtCharaController target)
        {
            if (target == null || target.Config == null) return;
            _dropdown.Close();

            string defaultName = NativeXmlFileDialog.BuildDefaultSaveFileName(GetCharaDisplayName(target));
            if (NativeXmlFileDialog.SaveXml(defaultName, out string selectedPath, out string error))
            {
                try
                {
                    string dir = Path.GetDirectoryName(selectedPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(selectedPath, target.Config.ToXml());
                    _statusMessage = Loc.F("status.exported", "Exported: {0}", Path.GetFileName(selectedPath));
                }
                catch (Exception ex)
                {
                    _statusMessage = Loc.F("status.exportError", "Export error: {0}", ex.Message);
                }
            }
            else if (!string.IsNullOrEmpty(error))
            {
                _statusMessage = Loc.F("status.exportDialogError", "Export dialog error: {0}", error);
            }
        }

        private void ImportXmlViaNativeDialog(SpcrSkirtCharaController target)
        {
            if (target == null) return;
            _dropdown.Close();

            if (NativeXmlFileDialog.OpenXml(out string selectedPath, out string error))
            {
                try
                {
                    if (!File.Exists(selectedPath))
                    {
                        _statusMessage = Loc.F("status.fileNotFound", "File not found: {0}", selectedPath);
                        return;
                    }
                    string xml = File.ReadAllText(selectedPath);
                    var loaded = SPCRSkirtConfig.FromXml(xml);
                    if (loaded == null)
                    {
                        _statusMessage = Loc.T("status.importInvalidSchema", "Failed to import XML (invalid or unsupported schema < v13).");
                        return;
                    }

                    // D5: 手動 XML Import は別シーン／別キャラの外部 dicKey・FK パスを含む孤立参照になるため、
                    // 外部 3 種の Key/SubPath を -1/"" へサニタイズしてから適用する（Type/Weight 等は維持）。
                    int unlinkedExternal = loaded.SanitizeOrphanExternalGrabTargets();

                    target.ApplyConfigAndRebuild(loaded);
                    _selectedGroupId = PhysicsGroupIds.Default;
                    _selectedSlotKey = string.Empty;
                    SyncTextBuffers(target);
                    string fileName = Path.GetFileName(selectedPath);
                    _statusMessage = unlinkedExternal > 0
                        ? Loc.F("status.importedWithUnlinked", "Imported: {0} ({1} external grab target(s) reset to unassigned)", fileName, unlinkedExternal)
                        : Loc.F("status.imported", "Imported: {0}", fileName);
                }
                catch (Exception ex)
                {
                    _statusMessage = Loc.F("status.importError", "Import error: {0}", ex.Message);
                }
            }
            else if (!string.IsNullOrEmpty(error))
            {
                _statusMessage = Loc.F("status.importDialogError", "Import dialog error: {0}", error);
            }
        }

        private void DrawBottomDebugBar()
        {
            GUILayout.BeginVertical(_theme.DebugBarStyle);

            // Row 1: Debug Lines & Selected Only toggles + first half of 13-color wire legend
            GUILayout.BeginHorizontal();
            if (SpcrSkirtPlugin.ShowDebugLines != null)
            {
                GUILayout.Label(Loc.T("debugbar.debugLines", "Debug Lines"), _theme.BoldLabelStyle, GUILayout.ExpandWidth(false));
                GUILayout.Space(4f);
                Rect sw1 = GUILayoutUtility.GetRect(34f, 18f, GUILayout.Width(34f), GUILayout.Height(18f));
                bool draw = _theme.DrawPillSwitchAt(sw1, SpcrSkirtPlugin.ShowDebugLines.Value);
                if (draw != SpcrSkirtPlugin.ShowDebugLines.Value)
                {
                    SpcrSkirtPlugin.ShowDebugLines.Value = draw;
                }

                GUILayout.Space(10f);
                GUILayout.Label(Loc.T("debugbar.selectedOnly", "Selected Only"), _theme.LabelStyle, GUILayout.ExpandWidth(false));
                GUILayout.Space(4f);
                Rect sw2 = GUILayoutUtility.GetRect(34f, 18f, GUILayout.Width(34f), GUILayout.Height(18f));
                _debugSelectedSlotOnly = _theme.DrawPillSwitchAt(sw2, _debugSelectedSlotOnly);
            }

            GUILayout.Space(12f);
            GUILayout.Label(Loc.T("debugbar.wire", "Wire:"), _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(4f);

            var entries = ColliderWireColors.LegendEntries;
            int splitIndex = 7; // 7 items on row 1, 6 items on row 2 so 820px min-width never clips
            for (int i = 0; i < splitIndex && i < entries.Length; i++)
            {
                _theme.DrawColorDot(entries[i].Color, 8f, withBorder: true);
                GUILayout.Label(entries[i].GetLabel(), _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
                GUILayout.Space(5f);
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            // Row 2: Remaining wire legend entries
            if (entries.Length > splitIndex)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Space(4f);
                for (int i = splitIndex; i < entries.Length; i++)
                {
                    _theme.DrawColorDot(entries[i].Color, 8f, withBorder: true);
                    GUILayout.Label(entries[i].GetLabel(), _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
                    GUILayout.Space(6f);
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }

            GUILayout.EndVertical();
        }

        private void DrawMainFooter(string selectedSlotLabel)
        {
            GUILayout.BeginHorizontal(_theme.FooterStyle);
            string msg = string.IsNullOrEmpty(_statusMessage) ? Loc.T("footer.ready", "Ready.") : _statusMessage;
            GUILayout.Label(msg, _theme.MutedLabelStyle, GUILayout.ExpandWidth(true));

            string themeLabel = _theme.IsLight ? Loc.T("header.light", "Light") : Loc.T("header.dark", "Dark");
            GUILayout.Label(
                Loc.F("footer.summary", "Slot: {0} | Group: {1} | {2}", selectedSlotLabel, _selectedGroupId, themeLabel),
                _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
            GUILayout.Space(6f);

            var dbgStyle = _showDebugWindow ? _theme.LauncherActiveStyle : _theme.ButtonStyle;
            if (GUILayout.Button(Loc.T("subwin.debug", "Debug"), dbgStyle, GUILayout.Width(66f), GUILayout.Height(20f)))
            {
                ToggleDebugWindow();
            }
            GUILayout.EndHorizontal();
        }

        private void DrawSubWindowFooter()
        {
            GUILayout.BeginHorizontal(_theme.FooterStyle);
            string msg = string.IsNullOrEmpty(_statusMessage) ? Loc.T("footer.ready", "Ready.") : _statusMessage;
            GUILayout.Label(msg, _theme.SmallMutedStyle, GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();
        }

        #region Scroll Pane Guard Helpers

        private float BeginSliderScrollPane(ScrollPaneGuard guard, bool alwaysShowVertical)
        {
            _activeScrollGuard = guard;
            Event preEv = Event.current;
            if (preEv.type != EventType.Layout)
            {
                guard.MouseInView = guard.ViewRect.width <= 0f || guard.ViewRect.Contains(preEv.mousePosition);
            }

            float prevScrollY = guard.ScrollPos.y;
            guard.ScrollPos = GUILayout.BeginScrollView(
                guard.ScrollPos,
                false,
                alwaysShowVertical,
                GUIStyle.none,
                GUI.skin.verticalScrollbar,
                GUIStyle.none,
                GUILayout.ExpandHeight(true));
            return prevScrollY;
        }

        private void EndSliderScrollPane(ScrollPaneGuard guard, float prevScrollY)
        {
            GUILayout.EndScrollView();

            Rect scrollViewRect = GUILayoutUtility.GetLastRect();
            Event ev = Event.current;
            if (ev.type == EventType.Repaint)
            {
                guard.ViewRect = scrollViewRect;
            }

            if (Mathf.Abs(guard.ScrollPos.y - prevScrollY) > 0.01f)
            {
                guard.LastScrollTime = Time.realtimeSinceStartup;
            }

            if (ev.type == EventType.ScrollWheel && Mathf.Abs(ev.delta.y) > 1e-4f && scrollViewRect.Contains(ev.mousePosition))
            {
                guard.LastScrollTime = Time.realtimeSinceStartup;
            }

            _activeScrollGuard = null;
        }

        #endregion

        #region Group Physics Scratch / Commit

        private void InvalidateScratchPhysics()
        {
            _scratchPhysics = null;
            _scratchPhysicsKey = string.Empty;
        }

        private SPCRSkirtConfig GetDisplayPhysicsForGroup(SPCRSkirtConfig cfg, string groupId, out bool isScratch)
        {
            isScratch = false;
            if (cfg == null) return null;
            string gid = string.IsNullOrEmpty(groupId) ? PhysicsGroupIds.Default : groupId;

            var grp = cfg.FindGroup(gid);
            if (grp != null && grp.CustomPhysics != null)
            {
                return cfg.GetEditablePhysicsReadOnly(gid);
            }

            var preset = (grp != null && !string.IsNullOrEmpty(grp.PresetName)) ? PresetManager.LoadPreset(grp.PresetName) : null;
            if (_scratchPhysics == null || !string.Equals(_scratchPhysicsKey, gid, StringComparison.Ordinal))
            {
                _scratchPhysicsKey = gid;
                _scratchPhysics = (preset ?? cfg).ClonePhysicsSnapshot();
            }
            isScratch = true;
            return _scratchPhysics;
        }

        private void CommitScratchPhysicsForGroup(SPCRSkirtConfig cfg, string groupId)
        {
            if (cfg == null || _scratchPhysics == null) return;
            string gid = string.IsNullOrEmpty(groupId) ? PhysicsGroupIds.Default : groupId;
            if (!string.Equals(_scratchPhysicsKey, gid, StringComparison.Ordinal)) return;

            var real = cfg.GetOrCreateEditablePhysics(gid);
            if (real != null) real.CopyPhysicsFrom(_scratchPhysics);
            _scratchPhysics = null;
            _scratchPhysicsKey = string.Empty;
        }

        #endregion

        #region Common Section Card / Slider / Toggle / Curve / Timeline Widgets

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
                _statusMessage = Loc.F("status.sectionCopied", "Copied section '{0}'.", title);
            }

            bool canPaste = _sectionClipboard != null && string.Equals(_sectionClipboardId, sectionId, StringComparison.Ordinal);
            GUI.enabled = canPaste;
            if (GUILayout.Button("P", _theme.MiniButtonStyle, GUILayout.Width(22f), GUILayout.Height(19f)) && canPaste)
            {
                copySection(_sectionClipboard, targetCfg);
                if (string.Equals(sectionId, "Detection", StringComparison.Ordinal))
                {
                    _excludedBonesInput = targetCfg.ExcludedBoneKeywords != null
                        ? string.Join(", ", targetCfg.ExcludedBoneKeywords.ToArray())
                        : string.Empty;
                }
                _numericBuffers.Clear();
                if (sectionRequiresRebuild) rebuildNeeded = true;
                else changed = true;
                _statusMessage = Loc.F("status.sectionPasted", "Pasted section '{0}'.", title);
            }
            GUI.enabled = true;

            if (GUILayout.Button("R", _theme.MiniButtonStyle, GUILayout.Width(22f), GUILayout.Height(19f)))
            {
                copySection(baselineCfg, targetCfg);
                if (string.Equals(sectionId, "Detection", StringComparison.Ordinal))
                {
                    _excludedBonesInput = targetCfg.ExcludedBoneKeywords != null
                        ? string.Join(", ", targetCfg.ExcludedBoneKeywords.ToArray())
                        : string.Empty;
                }
                _numericBuffers.Clear();
                if (sectionRequiresRebuild) rebuildNeeded = true;
                else changed = true;
                _statusMessage = Loc.F("status.sectionReset", "Reset section '{0}'.", title);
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
                    _statusMessage = Loc.T("status.timelineCleared", "Cleared Timeline target.");
                }
                else
                {
                    SpcrSkirtTimeline.SelectTarget(oci, key, paramId, slotIndex, displayName, valueType, key);
                    _statusMessage = Loc.F("status.timelineSent", "Sent to Timeline: {0}", displayName);
                }
            }
        }

        private void DrawTimelineVectorRow(string paramId, string displayName, int slotIndex = -1, string groupId = null)
        {
            if (!SpcrSkirtTimeline.IsAvailable) return;

            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.F("timeline.rowLabel", "Timeline: {0}", displayName), _theme.SmallMutedStyle, GUILayout.ExpandWidth(true));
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
            if (_dropdown.IsOpen) return 0;

            bool mouseInScroll = _activeScrollGuard == null || _activeScrollGuard.MouseInView;
            bool pointerInside = mouseInScroll &&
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
            float lastScroll = _activeScrollGuard != null ? _activeScrollGuard.LastScrollTime : -10f;
            bool recentlyScrolledPane = (now - lastScroll) < PaneScrollCooldownSec;
            bool hoverReady = isFocused ||
                (string.Equals(_hoveredSliderKey, ctrlKey, StringComparison.Ordinal) &&
                 (now - _hoveredSliderSince) >= SliderHoverDwellSec);

            if (!modifierHeld && (recentlyScrolledPane || !hoverReady))
            {
                if (_activeScrollGuard != null) _activeScrollGuard.LastScrollTime = now;
                return 0;
            }

            ev.Use();
            return ev.delta.y < 0f ? 1 : -1;
        }

        private bool DrawIntSlider(
            string label,
            ref int value,
            int min,
            int max,
            int resetValue,
            string uniqueKey,
            string timelineParamId = null,
            int timelineSlotIndex = -1,
            float labelWidth = 156f)
        {
            string ctrlKey = $"{_activeWindowTag}_{_currentTab}_{_selectedGroupId}_int_{uniqueKey}";
            bool isFocused = GUI.GetNameOfFocusedControl() == ctrlKey;
            if (!isFocused || !_numericBuffers.TryGetValue(ctrlKey, out string buf))
            {
                buf = value.ToString(CultureInfo.InvariantCulture);
                _numericBuffers[ctrlKey] = buf;
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _theme.LabelStyle, GUILayout.Width(labelWidth));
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
                _statusMessage = Loc.F("status.copiedValue", "Copied {0}: {1}", label, GUIUtility.systemCopyBuffer);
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
                    _statusMessage = Loc.F("status.pastedValue", "Pasted {0}: {1}", label, value.ToString(CultureInfo.InvariantCulture));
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
                    _statusMessage = Loc.F("status.pastedValue", "Pasted {0}: {1}", label, value.ToString(CultureInfo.InvariantCulture));
                }
                else
                {
                    _statusMessage = Loc.F("status.invalidIntClipboard", "Clipboard is not a valid integer for {0}.", label);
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

        private bool DrawFloatSlider(
            string label,
            ref float value,
            float min,
            float max,
            float resetValue,
            string uniqueKey,
            string timelineParamId = null,
            int timelineSlotIndex = -1,
            string timelineGroupId = null,
            float labelWidth = 156f)
        {
            string ctrlKey = $"{_activeWindowTag}_{_currentTab}_{_selectedGroupId}_flt_{uniqueKey}";
            bool isFocused = GUI.GetNameOfFocusedControl() == ctrlKey;
            if (!isFocused || !_numericBuffers.TryGetValue(ctrlKey, out string buf))
            {
                buf = FormatFloat(value, min, max);
                _numericBuffers[ctrlKey] = buf;
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _theme.LabelStyle, GUILayout.Width(labelWidth));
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
                _statusMessage = Loc.F("status.copiedValue", "Copied {0}: {1}", label, s);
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
                    _statusMessage = Loc.F("status.pastedValue", "Pasted {0}: {1}", label, formatted);
                }
                else
                {
                    _statusMessage = Loc.F("status.invalidNumberClipboard", "Clipboard is not a valid number for {0}.", label);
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

        private bool DrawCurveEndpoints(string label, CurveDto curve, CurveDto resetCurve, float min, float max, string uniqueKey)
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
            bool c0 = DrawFloatSlider(Loc.T("curve.root", "  Root (Waist / t=0)"), ref v0, min, max, resetRoot, uniqueKey + "_Root");
            bool c1 = DrawFloatSlider(Loc.T("curve.tip", "  Tip  (Hem / t=1)"), ref v1, min, max, resetTip, uniqueKey + "_Tip");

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

        private void DrawStatTile(string label, string value)
        {
            GUILayout.BeginVertical(_theme.StatTileStyle, GUILayout.ExpandWidth(true));
            GUILayout.Label(label, _theme.StatLabelStyle);
            GUILayout.Label(value, _theme.StatValueStyle);
            GUILayout.EndVertical();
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

        private static string GrabTargetLabel(SkirtGrabTargetType targetType)
        {
            switch (targetType)
            {
                case SkirtGrabTargetType.SelfLeftHand: return Loc.T("grab.targetShort.selfLeft", "Left Hand");
                case SkirtGrabTargetType.SelfRightHand: return Loc.T("grab.targetShort.selfRight", "Right Hand");
                case SkirtGrabTargetType.OtherCharaLeftHand: return Loc.T("grab.targetShort.otherLeft", "Other L Hand");
                case SkirtGrabTargetType.OtherCharaRightHand: return Loc.T("grab.targetShort.otherRight", "Other R Hand");
                case SkirtGrabTargetType.StudioItem: return Loc.T("grab.targetShort.studioItem", "Studio Item");
                default: return Loc.T("common.none", "None");
            }
        }

        #endregion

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
            if (src == null || dst == null) return;
            var srcCol = src.Colliders ?? new CharacterColliderConfig();
            var dstCol = dst.Colliders ?? (dst.Colliders = new CharacterColliderConfig());
            dstCol.SurfaceColliderForce = srcCol.SurfaceColliderForce;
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
                dst.GrabSlots[i] = s.Clone();
            }
            dst.EnsureGrabSlotsNormalized();
        }

        /// <summary>
        /// Grab セクションの [P] ペースト／[R] リセット適用後に E7 自己参照サニタイズと全ロック／キャッシュリセットを行う
        /// インスタンスラッパ。DrawSectionCard の copySection として渡す（[P]/[R] 両方がこのデリゲートを通る）。
        /// </summary>
        private void CopyGrabSectionGuarded(SpcrSkirtCharaController target, SPCRSkirtConfig src, SPCRSkirtConfig dst)
        {
            CopySection_GrabSettings(src, dst);
            if (target == null || dst == null) return;

            // E7: 貼り込まれた外部 TargetObjectKey が貼り付け先キャラ自身の dicKey と一致する場合、
            // そのままでは自分自身を「他キャラの手」経路で掴む自己参照になるため -1/"" へクリアする。
            if (TryGetControllerOwnDicKey(target, out int ownKey) && ownKey >= 0 && dst.GrabSlots != null)
            {
                for (int i = 0; i < dst.GrabSlots.Count; i++)
                {
                    var s = dst.GrabSlots[i];
                    if (s == null || !SPCRSkirtConfig.IsExternalGrabTargetType(s.TargetType)) continue;
                    if (s.TargetObjectKey == ownKey)
                    {
                        s.TargetObjectKey = -1;
                        s.TargetSubPath = string.Empty;
                    }
                }
            }

            // ペースト／リセットで外部ターゲット設定が一括変化した全スロットのロック・解決グループ・キャッシュを即時リセット。
            target.ResetAllGrabRuntimeCaches();
        }

        /// <summary>Studio 内で target キャラ自身が持つ現行シーン dicKey（OCIChar.objectInfo.dicKey）を O(n) で引く。
        /// ペースト時のみの稀な全探索で、OnGUI 毎フレームの定常パスでは呼ばない（E8 の selectObject/selectNode は不使用）。</summary>
        private static bool TryGetControllerOwnDicKey(SpcrSkirtCharaController target, out int dicKey)
        {
            dicKey = -1;
            if (target == null || !StudioAPI.InsideStudio || !Studio.Studio.IsInstance()) return false;

            var cha = target.ChaControl;
            if (cha == null) return false;

            var dic = Studio.Studio.Instance.dicObjectCtrl;
            if (dic == null) return false;

            foreach (var kv in dic)
            {
                if (kv.Value is OCIChar oc && oc.charInfo == cha && oc.objectInfo != null)
                {
                    dicKey = oc.objectInfo.dicKey;
                    return true;
                }
            }
            return false;
        }

        #endregion
    }
}
