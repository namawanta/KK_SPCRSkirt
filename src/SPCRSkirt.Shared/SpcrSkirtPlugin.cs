using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using KKAPI;
using KKAPI.Chara;
using KKAPI.Studio.SaveLoad;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using SPCRSkirt.Hooks;
using SPCRSkirt.Timeline;
using SPCRSkirt.UI;
using UnityEngine;

namespace SPCRSkirt
{
    [BepInDependency(KoikatuAPI.GUID, "1.45")]
    [BepInDependency(ExtensibleSaveFormat.ExtendedSave.GUID)]
#if KK
    [BepInProcess("Koikatu")]
    [BepInProcess("KoikatuVR")]
    [BepInProcess("CharaStudio")]
    [BepInProcess("Koikatsu Party")]
#elif KKS
    [BepInProcess("KoikatsuSunshine")]
    [BepInProcess("KoikatsuSunshine_VR")]
    [BepInProcess("CharaStudio")]
#endif
    [BepInPlugin(GUID, PluginName, Version)]
    public class SpcrSkirtPlugin : BaseUnityPlugin
    {
        public const string GUID = "spcr.skirt";
#if KK
        public const string PluginName = "KK SPCR Skirt";
#elif KKS
        public const string PluginName = "KKS SPCR Skirt";
#else
        public const string PluginName = "SPCR Skirt";
#endif
        public const string Version = "0.1.1";

        internal static ManualLogSource Log { get; private set; }
        public static ConfigEntry<KeyboardShortcut> ToggleWindowKey { get; private set; }
        public static ConfigEntry<bool> UseLightTheme { get; private set; }
        public static ConfigEntry<string> ExportDirectory { get; private set; }
        public static ConfigEntry<bool> ShowDebugLines { get; private set; }

        public static string DefaultExportDirectory =>
            Path.Combine(Path.Combine(Paths.ConfigPath, "SPCRSkirt"), "Exports");

        private SpcrSkirtGui _gui;
        private DebugDrawer _debugDrawer;
        private bool _shutdownDone;

        private void Awake()
        {
            Log = Logger;

            ToggleWindowKey = Config.Bind(
                "UI",
                "Toggle Window Key",
                new KeyboardShortcut(KeyCode.S, KeyCode.LeftAlt),
                "Shortcut key to open/close the SPCR Skirt configuration window.");

            UseLightTheme = Config.Bind(
                "UI",
                "Use Light Theme",
                false,
                "Switch UI theme between Dark (default) and Light.");

            ExportDirectory = Config.Bind(
                "XML",
                "Export Directory",
                DefaultExportDirectory,
                "Default directory for XML export/import.");

            ShowDebugLines = Config.Bind(
                "Debug",
                "Draw Debug Lines",
                false,
                "Draw constraint and collider wireframes for the selected character.");

            PresetManager.Initialize();
            var _ = SPCR.SPCRJointDynamicsJobManager.Instance;

            CharacterApi.RegisterExtraBehaviour<SpcrSkirtCharaController>(GUID, priority: 2000);
            StudioSaveLoadApi.RegisterExtraBehaviour<SpcrSkirtSceneController>(GUID);

            var harmony = new Harmony(GUID);
            LifecycleHooks.Apply(harmony);

            var uiHost = new GameObject("SPCRSkirt_UI");
            DontDestroyOnLoad(uiHost);
            _gui = uiHost.AddComponent<SpcrSkirtGui>();
            _debugDrawer = uiHost.AddComponent<DebugDrawer>();
            // 起動初フレームから不要な OnRenderObject（カメラ 7〜9 個/F）を呼ばないよう、描画が必要になるまで無効化する。
            _debugDrawer.enabled = false;

            SkirtSurfaceDeformManager.EnsureCreated();
            SpcrSkirtPipelineRunner.EnsureCreated();

            KoikatuAPI.Quitting += OnGameQuitting;

            Log.LogInfo($"{PluginName} v{Version} loaded.");
        }

        private void Start()
        {
            SpcrSkirtTimeline.Initialize();
        }

        private void OnGameQuitting(object sender, EventArgs e)
        {
            ShutdownResources("KoikatuAPI.Quitting");
        }

        private void OnApplicationQuit()
        {
            // CharaStudio の ExitDialog.GameEnd(isCheck: true) は終了確認ダイアログ表示のために
            // 内部で一度 Application.Quit() を呼び wantsToQuit でキャンセルする。
            // キャンセル時は KoikatuAPI.IsQuitting が false のままなので、ここでは誤爆させない。
            if (!KoikatuAPI.IsQuitting) return;
            ShutdownResources("OnApplicationQuit");
        }

        private void OnDestroy()
        {
            ShutdownResources("OnDestroy");
        }

        private void ShutdownResources(string reason)
        {
            if (_shutdownDone) return;
            _shutdownDone = true;

            Log?.LogInfo($"[Shutdown] Releasing SPCRSkirt resources ({reason}).");
            KoikatuAPI.Quitting -= OnGameQuitting;
            SpcrSkirtPipelineRunner.DestroyInstance();
            SkirtSurfaceDeformManager.DestroyInstance();
            SkirtDeformParallel.Shutdown();
        }

        private void Update()
        {
            if (!_shutdownDone && !SpcrSkirtPipelineRunner.IsCreated)
            {
                Log?.LogWarning("[Pipeline] SpcrSkirtPipelineRunner was missing; re-creating.");
                SpcrSkirtPipelineRunner.EnsureCreated();
            }

            if (_gui != null && ToggleWindowKey != null && ToggleWindowKey.Value.IsDown())
            {
                _gui.enabled = !_gui.enabled;
            }

            if (_debugDrawer != null && _gui != null)
            {
                bool guiOpen = _gui.enabled;
                bool showLines = ShowDebugLines != null && ShowDebugLines.Value;
                // UI 閉鎖かつ全キャラ OFF なら ResolveTargetController（配列確保＋LINQ）自体を呼ばない。
                bool needTarget = guiOpen || (showLines && HasAnyEnabledCharaController());
                if (needTarget)
                {
                    var target = _gui.ResolveTargetController();
                    _debugDrawer.TargetController = target;
                    _debugDrawer.SelectedSlotOnly = _gui.DebugSelectedSlotOnly;
                    _debugDrawer.SelectedGroupId = _gui.SelectedGroupId;
                    _debugDrawer.SelectedSlotKey = _gui.SelectedSlotKey;
                    _debugDrawer.DrawSelectedSlotGizmo = guiOpen;

                    bool drawPhysics = showLines && target != null && target.Config != null && target.Config.Enabled;
                    bool drawGizmo = guiOpen && target != null && !string.IsNullOrEmpty(_gui.SelectedSlotKey);
                    _debugDrawer.enabled = drawPhysics || drawGizmo;
                }
                else
                {
                    _debugDrawer.TargetController = null;
                    _debugDrawer.DrawSelectedSlotGizmo = false;
                    _debugDrawer.enabled = false;
                }
            }
        }

        /// <summary>
        /// 有効かつ Config.Enabled なキャラコントローラが 1 件でもあるかをゼロ GC で走査する。
        /// ShowDebugLines 単独 ON・UI 閉鎖時に、全キャラ OFF ならターゲット解決をスキップするための事前ガード（B-3/B-4）。
        /// </summary>
        private static bool HasAnyEnabledCharaController()
        {
            var controllers = SpcrSkirtCharaController.AllControllers;
            if (controllers == null) return false;
            for (int i = 0; i < controllers.Count; i++)
            {
                var ctrl = controllers[i];
                if (ctrl != null && ctrl.isActiveAndEnabled && ctrl.Config != null && ctrl.Config.Enabled)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
