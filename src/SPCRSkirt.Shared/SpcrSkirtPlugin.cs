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
using SPCRSkirt.Localization;
using SPCRSkirt.Timeline;
using SPCRSkirt.UI;
using UnityEngine;

namespace SPCRSkirt
{
    /// <summary>
    /// SPCRSkirt の BepInEx プラグイン本体。
    /// 設定項目の登録、各機能の初期化と終了処理、設定画面の開閉、デバッグ描画の制御を行う。
    /// </summary>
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
        /// <summary>プラグインの GUID。ExtData の ID や Harmony の ID にも使う中立的な識別子。</summary>
        public const string GUID = "spcr.skirt";
#if KK
        /// <summary>プラグインの表示名（KK 版）。</summary>
        public const string PluginName = "KK SPCR Skirt";
#elif KKS
        /// <summary>プラグインの表示名（KKS 版）。</summary>
        public const string PluginName = "KKS SPCR Skirt";
#else
        /// <summary>プラグインの表示名（KK / KKS のどちらも定義されていない場合）。</summary>
        public const string PluginName = "SPCR Skirt";
#endif
        /// <summary>プラグインのバージョン。</summary>
        public const string Version = "0.2.1";

        /// <summary>プラグイン共通のログ出力先。起動前は null。</summary>
        internal static ManualLogSource Log { get; private set; }
        /// <summary>UI の表示言語。<c>auto</c> なら OS の言語に従う。</summary>
        public static ConfigEntry<string> UiLanguage { get; private set; }
        /// <summary>XUnity.AutoTranslator による UI ウィンドウの翻訳を防ぐか。</summary>
        public static ConfigEntry<bool> BlockAutoTranslator { get; private set; }
        /// <summary>設定ウィンドウを開閉するショートカットキー。</summary>
        public static ConfigEntry<KeyboardShortcut> ToggleWindowKey { get; private set; }
        /// <summary>UI に明るいテーマを使うか。</summary>
        public static ConfigEntry<bool> UseLightTheme { get; private set; }
        /// <summary>XML の書き出しと取り込みに使う既定フォルダ。</summary>
        public static ConfigEntry<string> ExportDirectory { get; private set; }
        /// <summary>選択中のキャラの拘束とコライダーを線で描画するか。</summary>
        public static ConfigEntry<bool> ShowDebugLines { get; private set; }
        /// <summary>P-2a: 回復処理後の <c>RefreshBroadphase</c> と重複する、最初のブロードフェーズを省略するか。</summary>
        public static ConfigEntry<bool> SkipInitialBroadphaseConfig { get; private set; }
        /// <summary>P-2b: 有効なコライダーだけを事前に列挙して走査するか。</summary>
        public static ConfigEntry<bool> CompactActiveCollidersConfig { get; private set; }
        /// <summary>P-3a: L2 の消費者がいないグループで、Surface 用コライダーの構築と複写を省略するか。</summary>
        public static ConfigEntry<bool> SkipUnusedSurfaceBuildConfig { get; private set; }
        /// <summary>P-3b: 実効コライダー設定が同じグループ間で、Surface 用コライダーの構築結果を共有するか。</summary>
        public static ConfigEntry<bool> ShareSurfaceColliderCacheConfig { get; private set; }

        /// <summary>XML の書き出し先の初期値（<c>BepInEx/config/SPCRSkirt/Exports</c>）。</summary>
        public static string DefaultExportDirectory =>
            Path.Combine(Path.Combine(Paths.ConfigPath, "SPCRSkirt"), "Exports");

        private SpcrSkirtGui _gui;
        private DebugDrawer _debugDrawer;
        private bool _shutdownDone;

        /// <summary>
        /// 言語、設定項目、プリセット、キャラとシーンのコントローラ、Harmony フック、UI、常駐ランナーの順に初期化する。
        /// F1 メニューの項目名も翻訳するため、設定項目の登録より前に設定ファイルから言語を先読みする。
        /// </summary>
        private void Awake()
        {
            Log = Logger;

            string peekedLang = SpcrLocalizationCore.PeekConfiguredLanguage(Config.ConfigFilePath);
            string configLangDir = Path.Combine(Path.Combine(Paths.ConfigPath, "SPCRSkirt"), "lang");
            SpcrLocalization.Initialize(peekedLang, configLangDir);

            string catUi = Loc.T("cfg.cat.ui", "UI");
            string catXml = Loc.T("cfg.cat.xml", "XML");
            string catDebug = Loc.T("cfg.cat.debug", "Debug");

            UiLanguage = Config.Bind(
                "UI",
                "Language",
                SpcrLocalizationCore.AutoCode,
                new ConfigDescription(
                    Loc.T("cfg.ui.language.desc", "UI display language (auto follows OS language). Restart required for F1 menu labels."),
                    new DynamicLanguageAcceptableValues(),
                    new ConfigurationManagerAttributes
                    {
                        Category = catUi,
                        DispName = Loc.T("cfg.ui.language.name", "Language"),
                        Order = 100
                    }));
            UiLanguage.SettingChanged += OnUiLanguageSettingChanged;
            SpcrLocalization.SetLanguage(UiLanguage.Value);

            BlockAutoTranslator = Config.Bind(
                "UI",
                "Block AutoTranslator",
                true,
                new ConfigDescription(
                    Loc.T("cfg.ui.blockXua.desc", "Prevent XUnity.AutoTranslator from translating SPCR Skirt UI windows."),
                    null,
                    new ConfigurationManagerAttributes
                    {
                        Category = catUi,
                        DispName = Loc.T("cfg.ui.blockXua.name", "Block AutoTranslator"),
                        Order = 90
                    }));

            ToggleWindowKey = Config.Bind(
                "UI",
                "Toggle Window Key",
                new KeyboardShortcut(KeyCode.S, KeyCode.LeftAlt),
                new ConfigDescription(
                    Loc.T("cfg.ui.toggleKey.desc", "Shortcut key to open/close the SPCR Skirt configuration window."),
                    null,
                    new ConfigurationManagerAttributes
                    {
                        Category = catUi,
                        DispName = Loc.T("cfg.ui.toggleKey.name", "Toggle Window Key"),
                        Order = 80
                    }));

            UseLightTheme = Config.Bind(
                "UI",
                "Use Light Theme",
                false,
                new ConfigDescription(
                    Loc.T("cfg.ui.lightTheme.desc", "Switch UI theme between Dark (default) and Light."),
                    null,
                    new ConfigurationManagerAttributes
                    {
                        Category = catUi,
                        DispName = Loc.T("cfg.ui.lightTheme.name", "Use Light Theme"),
                        Order = 70
                    }));

            ExportDirectory = Config.Bind(
                "XML",
                "Export Directory",
                DefaultExportDirectory,
                new ConfigDescription(
                    Loc.T("cfg.xml.exportDir.desc", "Default directory for XML export/import."),
                    null,
                    new ConfigurationManagerAttributes
                    {
                        Category = catXml,
                        DispName = Loc.T("cfg.xml.exportDir.name", "Export Directory"),
                        Order = 100
                    }));

            ShowDebugLines = Config.Bind(
                "Debug",
                "Draw Debug Lines",
                false,
                new ConfigDescription(
                    Loc.T("cfg.debug.drawLines.desc", "Draw constraint and collider wireframes for the selected character."),
                    null,
                    new ConfigurationManagerAttributes
                    {
                        Category = catDebug,
                        DispName = Loc.T("cfg.debug.drawLines.name", "Draw Debug Lines"),
                        Order = 100
                    }));

            var diagnostics = Config.Bind("Debug", "Record L1 Diagnostics", false,
                new ConfigDescription(Loc.T("cfg.debug.l1.desc", "Record L1 timings and pin quality for the diagnostics dump."),
                    null, new ConfigurationManagerAttributes
                    {
                        Category = catDebug,
                        DispName = Loc.T("cfg.debug.l1.name", "Record L1 Diagnostics"),
                        Order = 90
                    }));
            diagnostics.SettingChanged += (sender, args) => SkirtPipelineDiagnostics.Configure(diagnostics.Value);
            SkirtPipelineDiagnostics.Configure(diagnostics.Value);

            SkipInitialBroadphaseConfig = Config.Bind("Debug", "Skip Initial Broadphase (P-2a)", true,
                new ConfigDescription(Loc.T("cfg.debug.p2a.desc", "Skip redundant initial broadphase AABB calculation before post-recovery RefreshBroadphase (P-2a)."),
                    null, new ConfigurationManagerAttributes
                    {
                        Category = catDebug,
                        DispName = Loc.T("cfg.debug.p2a.name", "Skip Initial Broadphase (P-2a)"),
                        Order = 80
                    }));
            SkipInitialBroadphaseConfig.SettingChanged += (sender, args) =>
            {
                SPCR.SPCRJointDynamicsJob.SkipRedundantInitialBroadphase = SkipInitialBroadphaseConfig.Value;
                SkirtPipelineDiagnostics.NotifyOptimizationFlagsChanged();
            };
            SPCR.SPCRJointDynamicsJob.SkipRedundantInitialBroadphase = SkipInitialBroadphaseConfig.Value;

            CompactActiveCollidersConfig = Config.Bind("Debug", "Compact Active Colliders (P-2b)", true,
                new ConfigDescription(Loc.T("cfg.debug.p2b.desc", "Pre-enumerate active colliders into compact point/edge-surface lists per execution (P-2b)."),
                    null, new ConfigurationManagerAttributes
                    {
                        Category = catDebug,
                        DispName = Loc.T("cfg.debug.p2b.name", "Compact Active Colliders (P-2b)"),
                        Order = 70
                    }));
            CompactActiveCollidersConfig.SettingChanged += (sender, args) =>
            {
                SPCR.SPCRJointDynamicsJob.CompactActiveColliders = CompactActiveCollidersConfig.Value;
                SkirtPipelineDiagnostics.NotifyOptimizationFlagsChanged();
            };
            SPCR.SPCRJointDynamicsJob.CompactActiveColliders = CompactActiveCollidersConfig.Value;

            SkipUnusedSurfaceBuildConfig = Config.Bind("Debug", "Skip Unused Surface Build (P-3a)", true,
                new ConfigDescription(Loc.T("cfg.debug.p3a.desc", "Skip building and copying Layer 2 surface colliders for groups that have no operational Layer 2 consumer (P-3a)."),
                    null, new ConfigurationManagerAttributes
                    {
                        Category = catDebug,
                        DispName = Loc.T("cfg.debug.p3a.name", "Skip Unused Surface Build (P-3a)"),
                        Order = 60
                    }));
            SkipUnusedSurfaceBuildConfig.SettingChanged += (sender, args) =>
            {
                SkirtPipelineDiagnostics.SkipUnusedSurfaceBuild = SkipUnusedSurfaceBuildConfig.Value;
                SkirtPipelineDiagnostics.NotifyOptimizationFlagsChanged();
            };
            SkirtPipelineDiagnostics.SkipUnusedSurfaceBuild = SkipUnusedSurfaceBuildConfig.Value;

            ShareSurfaceColliderCacheConfig = Config.Bind("Debug", "Share Surface Collider Cache (P-3b)", true,
                new ConfigDescription(Loc.T("cfg.debug.p3b.desc", "Share one Layer 2 surface collider build among groups of the same character whose effective collider settings are identical (P-3b)."),
                    null, new ConfigurationManagerAttributes
                    {
                        Category = catDebug,
                        DispName = Loc.T("cfg.debug.p3b.name", "Share Surface Collider Cache (P-3b)"),
                        Order = 50
                    }));
            ShareSurfaceColliderCacheConfig.SettingChanged += (sender, args) =>
            {
                SkirtPipelineDiagnostics.ShareSurfaceColliderCache = ShareSurfaceColliderCacheConfig.Value;
                SkirtPipelineDiagnostics.NotifyOptimizationFlagsChanged();
            };
            SkirtPipelineDiagnostics.ShareSurfaceColliderCache = ShareSurfaceColliderCacheConfig.Value;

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

        /// <summary>言語設定の変更を UI の翻訳へ反映する。</summary>
        private void OnUiLanguageSettingChanged(object sender, EventArgs e)
        {
            if (UiLanguage != null)
            {
                SpcrLocalization.SetLanguage(UiLanguage.Value);
            }
        }

        /// <summary>他プラグインの読み込みを待って、Timeline 連携と診断用の Seek フックを登録する。</summary>
        private void Start()
        {
            SpcrSkirtTimeline.Initialize();
            SkirtPipelineDiagnostics.TryHookSeek();
        }

        /// <summary>KKAPI が通知するゲーム終了に合わせてリソースを解放する。</summary>
        private void OnGameQuitting(object sender, EventArgs e)
        {
            ShutdownResources("KoikatuAPI.Quitting");
        }

        /// <summary>アプリケーション終了時にリソースを解放する。終了が確定していない場合は何もしない。</summary>
        private void OnApplicationQuit()
        {
            // CharaStudio の ExitDialog.GameEnd(isCheck: true) は終了確認ダイアログ表示のために
            // 内部で一度 Application.Quit() を呼び wantsToQuit でキャンセルする。
            // キャンセル時は KoikatuAPI.IsQuitting が false のままなので、ここでは誤爆させない。
            if (!KoikatuAPI.IsQuitting) return;
            ShutdownResources("OnApplicationQuit");
        }

        /// <summary>プラグインの破棄時にリソースを解放する。</summary>
        private void OnDestroy()
        {
            ShutdownResources("OnDestroy");
        }

        /// <summary>常駐オブジェクト、メッシュの複製、ワーカースレッドを解放する。複数の終了通知から呼ばれても 1 回だけ実行する。</summary>
        /// <param name="reason">ログに残す終了の契機。</param>
        private void ShutdownResources(string reason)
        {
            if (_shutdownDone) return;
            _shutdownDone = true;

            Log?.LogInfo($"[Shutdown] Releasing SPCRSkirt resources ({reason}).");
            KoikatuAPI.Quitting -= OnGameQuitting;
            SpcrSkirtPipelineRunner.DestroyInstance();
            SkirtSurfaceDeformManager.DestroyInstance();
            SkirtMeshCloneLease.PurgeRetiredClonesIfSafe(reason);
            SkirtDeformParallel.Shutdown();
        }

        /// <summary>
        /// 不要になったメッシュ複製の破棄、パイプラインランナーの復旧、設定ウィンドウの開閉を行う。
        /// さらに、UI とデバッグ描画の対象キャラを更新し、不要な場合は描画を無効にする。
        /// </summary>
        private void Update()
        {
            SkirtMeshCloneLease.PurgeRetiredClonesIfSafe();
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

                    // P1-2 × P2-3: Update() では直接 SyncUiOnDemandIfNeeded を呼ばず、LateUpdate(Order 20000) の
                    // TickAllLateUpdate 直後（ChaControl.UpdateVisible 後・OnRenderObject/OnGUI 前）で同期させるため、
                    // ターゲット参照だけを渡す。guiOpen=false（デバッグ線のみ）なら UI 同期は不要なので null。
                    SpcrSkirtPipelineRunner.ActiveUiSyncTarget = guiOpen ? target : null;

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
                    SpcrSkirtPipelineRunner.ActiveUiSyncTarget = null;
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
                if (ctrl != null && ctrl.isActiveAndEnabled && ctrl.IsConfigEnabled)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
