using System;
using System.Text;
using SPCR;
using SPCRSkirt.Deform;
using UnityEngine;

namespace SPCRSkirt.Core
{
    [DisallowMultipleComponent, DefaultExecutionOrder(-100)]
    public sealed class SpcrSkirtEarlyRunner : MonoBehaviour
    {
        private void Update()
        {
            SpcrSkirtPipelineRunner.RecordEarlyUpdate();
            SPCRJointDynamicsJobManager.RunEarlyUpdateIfAlive();
        }
    }

    [DisallowMultipleComponent, DefaultExecutionOrder(20000)]
    public sealed class SpcrSkirtPipelineRunner : MonoBehaviour
    {
        private static SpcrSkirtPipelineRunner _instance;
        private static bool _loggedFirstActiveFrame;

        // P1-2 × P2-3: UI 開口中のみ SpcrSkirtPlugin.Update が設定するオンデマンド同期ターゲット。
        // LateUpdate(Order 20000) の TickAllLateUpdate 直後に 1 回だけ同期し、UI 閉鎖時・ランナー破棄時は null。
        internal static SpcrSkirtCharaController ActiveUiSyncTarget;

        public static SpcrSkirtPipelineRunner Instance
        {
            get { return _instance; }
        }

        public static bool IsCreated
        {
            get { return _instance != null; }
        }

        public static int LastEarlyUpdateFrame { get; private set; }
        public static int LastLateUpdateFrame { get; private set; }
        public static long EarlyUpdateTickCount { get; private set; }
        public static long LateUpdateTickCount { get; private set; }
        public static int LastCharaControllerTickCount { get; private set; }

        internal static void RecordEarlyUpdate()
        {
            LastEarlyUpdateFrame = Time.frameCount;
            EarlyUpdateTickCount++;
        }

        public static void EnsureCreated()
        {
            if (_instance != null) return;

            var go = new GameObject("SPCRSkirt_Pipeline");
            DontDestroyOnLoad(go);
            go.AddComponent<SpcrSkirtEarlyRunner>();
            _instance = go.AddComponent<SpcrSkirtPipelineRunner>();
        }

        public static void DestroyInstance()
        {
            ActiveUiSyncTarget = null;
            if (_instance == null) return;

            var go = _instance.gameObject;
            _instance = null;
            if (go != null) Destroy(go);
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
        }

        private void LateUpdate()
        {
            LastLateUpdateFrame = Time.frameCount;
            LateUpdateTickCount++;

            // Layer 2 frames follow Enabled + Session, not HasTraceWork, so the first Build frame is kept.
            bool recordL2 = SkirtPipelineDiagnostics.Enabled;
            int l2Session = SkirtPipelineDiagnostics.Session;
            if (recordL2) SkirtLayer2Diagnostics.Recorder.BeginFrame(l2Session);

            bool trace = SPCRJointDynamicsJobManager.HasTraceWork;
            if (trace) SkirtPipelineDiagnostics.Chara.Start();
            int activeCharaTicks = SpcrSkirtCharaController.TickAllLateUpdate();
            if (trace) SkirtPipelineDiagnostics.Chara.End();
            LastCharaControllerTickCount = activeCharaTicks;

            // P1-2 × P2-3: ChaControl.UpdateVisible() と OFF RebuildNow のデバウンス完了（TickAllLateUpdate）の確実な後、
            // DebugDrawer.OnRenderObject() と SpcrSkirtGui.OnGUI() の前に UI オンデマンド同期を 1 回だけ実行する。
            // UI 閉鎖時は ActiveUiSyncTarget == null のため null 判定 1 回（約 1 ns / 0 B GC）で no-op。
            var uiTarget = ActiveUiSyncTarget;
            if (uiTarget != null && uiTarget.isActiveAndEnabled)
            {
                if (trace) SkirtPipelineDiagnostics.Ui.Start();
                uiTarget.SyncUiOnDemandIfNeeded(allowSlotScan: true);
                if (trace) SkirtPipelineDiagnostics.Ui.End();
            }

            SPCRJointDynamicsJobManager.TickLateUpdateIfAlive();
            if (trace) SkirtPipelineDiagnostics.Resolved.Start();
            SpcrSkirtCharaController.SyncAllResolvedGrabs();
            if (trace) SkirtPipelineDiagnostics.Resolved.End();
            if (trace) SkirtPipelineDiagnostics.Layer2.Start();
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            if (trace) SkirtPipelineDiagnostics.Layer2.End();
            if (recordL2) SkirtLayer2Diagnostics.Recorder.CommitFrame(l2Session);

            if (!_loggedFirstActiveFrame && activeCharaTicks > 0)
            {
                _loggedFirstActiveFrame = true;
                SpcrSkirtPlugin.Log?.LogInfo(
                    $"[Pipeline] First active frame={LastLateUpdateFrame} earlyFrame={LastEarlyUpdateFrame} charas={activeCharaTicks}");
            }
        }

        private void OnDestroy()
        {
            // 正規インスタンスの破棄時のみターゲットをクリアする（重複 Awake で自己 Destroy された側では消さない）。
            if (_instance == this)
            {
                _instance = null;
                ActiveUiSyncTarget = null;
            }
        }

        public static void AppendDiagnostics(StringBuilder sb, ChaControl targetChara)
        {
            if (sb == null) return;

            sb.AppendLine(
                $"PipelineRunner: created={IsCreated} earlyOrder=-100 lateOrder=20000 " +
                $"earlyFrame={LastEarlyUpdateFrame} lateFrame={LastLateUpdateFrame} " +
                $"earlyTicks={EarlyUpdateTickCount} lateTicks={LateUpdateTickCount} " +
                $"lastCharaTicks={LastCharaControllerTickCount}");

            if (targetChara != null)
            {
                int activeDb = 0;
                var dbs = targetChara.GetComponentsInChildren<DynamicBone>(true);
                for (int i = 0; i < dbs.Length; i++)
                {
                    if (dbs[i] != null && dbs[i].enabled) activeDb++;
                }
                sb.AppendLine($"PipelineTarget: '{targetChara.name}' totalDynamicBones={dbs.Length} enabledDynamicBones={activeDb}");
            }

            AppendCoexistingComponentSummary(sb);
        }

        private static readonly string[] CoexistingTypeNames =
        {
            "FKCtrl",
            "IKExecutionOrder",
            "BoneController",
            "SBPlugin"
        };

        private static void AppendCoexistingComponentSummary(StringBuilder sb)
        {
            try
            {
                var all = Resources.FindObjectsOfTypeAll<MonoBehaviour>();
                var counts = new int[CoexistingTypeNames.Length];
                for (int i = 0; i < all.Length; i++)
                {
                    var mb = all[i];
                    if (mb == null) continue;
                    string name = mb.GetType().Name;
                    for (int t = 0; t < CoexistingTypeNames.Length; t++)
                    {
                        if (string.Equals(name, CoexistingTypeNames[t], StringComparison.Ordinal))
                        {
                            counts[t]++;
                            break;
                        }
                    }
                }
                for (int t = 0; t < CoexistingTypeNames.Length; t++)
                {
                    if (counts[t] > 0)
                    {
                        sb.AppendLine($"  CoexistingComponent '{CoexistingTypeNames[t]}': count={counts[t]}");
                    }
                }
            }
            catch
            {
                // Best-effort diagnostics only.
            }
        }
    }
}
