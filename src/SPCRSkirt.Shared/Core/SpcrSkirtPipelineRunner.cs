using System;
using System.Text;
using SPCR;
using SPCRSkirt.Deform;
using UnityEngine;

namespace SPCRSkirt.Core
{
    /// <summary>他の多くのスクリプトより先（Order -100）に、L1 物理の Update 段階を実行するランナー。</summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(-100)]
    public sealed class SpcrSkirtEarlyRunner : MonoBehaviour
    {
        /// <summary>早期 Update の実行を記録し、L1 物理の Update 段階を実行する。</summary>
        private void Update()
        {
            SpcrSkirtPipelineRunner.RecordEarlyUpdate();
            SPCRJointDynamicsJobManager.RunEarlyUpdateIfAlive();
        }
    }

    /// <summary>
    /// 他の多くのスクリプトより後（Order 20000）に、キャラ単位の更新・UI 同期・L1 物理・解決済み Grab の同期・L2 変形を
    /// 決まった順序で実行する常駐ランナー。
    /// </summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(20000)]
    public sealed class SpcrSkirtPipelineRunner : MonoBehaviour
    {
        private static SpcrSkirtPipelineRunner _instance;
        private static bool _loggedFirstActiveFrame;

        /// <summary>
        /// P1-2 × P2-3: UI 開口中のみ <c>SpcrSkirtPlugin.Update</c> が設定するオンデマンド同期ターゲット。
        /// <c>LateUpdate</c>（Order 20000）の <c>TickAllLateUpdate</c> 直後に 1 回だけ同期し、UI 閉鎖時・ランナー破棄時は null。
        /// </summary>
        internal static SpcrSkirtCharaController ActiveUiSyncTarget;

        /// <summary>常駐ランナーの唯一のインスタンス。未生成の場合は null。</summary>
        public static SpcrSkirtPipelineRunner Instance
        {
            get { return _instance; }
        }

        /// <summary>常駐ランナーが生成済みか。</summary>
        public static bool IsCreated
        {
            get { return _instance != null; }
        }

        /// <summary>早期 Update を最後に実行したフレーム番号。</summary>
        public static int LastEarlyUpdateFrame { get; private set; }
        /// <summary>LateUpdate を最後に実行したフレーム番号。</summary>
        public static int LastLateUpdateFrame { get; private set; }
        /// <summary>早期 Update の累計実行回数。</summary>
        public static long EarlyUpdateTickCount { get; private set; }
        /// <summary>LateUpdate の累計実行回数。</summary>
        public static long LateUpdateTickCount { get; private set; }
        /// <summary>直近の LateUpdate で <c>TickAllLateUpdate</c> が返した、稼働中のキャラ数。</summary>
        public static int LastCharaControllerTickCount { get; private set; }

        /// <summary>早期 Update のフレーム番号と実行回数を記録する。</summary>
        internal static void RecordEarlyUpdate()
        {
            LastEarlyUpdateFrame = Time.frameCount;
            EarlyUpdateTickCount++;
        }

        /// <summary>未生成であれば、早期ランナーと本ランナーを持つ常駐 GameObject を生成する。</summary>
        public static void EnsureCreated()
        {
            if (_instance != null) return;

            var go = new GameObject("SPCRSkirt_Pipeline");
            DontDestroyOnLoad(go);
            go.AddComponent<SpcrSkirtEarlyRunner>();
            _instance = go.AddComponent<SpcrSkirtPipelineRunner>();
        }

        /// <summary>UI の同期ターゲットを外し、常駐 GameObject を破棄する。</summary>
        public static void DestroyInstance()
        {
            ActiveUiSyncTarget = null;
            if (_instance == null) return;

            var go = _instance.gameObject;
            _instance = null;
            if (go != null) Destroy(go);
        }

        /// <summary>自身を唯一のインスタンスとして登録する。登録済みのものが別にあれば、自身の GameObject を破棄する。</summary>
        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
        }

        /// <summary>
        /// 1 フレーム分の処理を、Timeline の時計と操作の確定 → キャラ単位の更新 → UI のオンデマンド同期 → L1 物理 → 解決済み Grab の同期 → L2 変形の順に実行する。
        /// 時計と操作の確定は診断の有無に関係なく 1 回だけ行い、以後に届いた操作は次のフレームで処理する。
        /// 診断の記録中は、フレーム時計の集計、各段階の実時間の計測、L1 と L2 の経過時間の突き合わせも行う。
        /// </summary>
        private void LateUpdate()
        {
            LastLateUpdateFrame = Time.frameCount;
            LateUpdateTickCount++;
            var playback = Timeline.SpcrSkirtTimeline.ObserveRuntimeClock();

            // L2 のフレーム記録は、最初の Build フレームを取りこぼさないよう、HasTraceWork ではなく Enabled と Session を基準にする。
            bool recordL2 = SkirtPipelineDiagnostics.Enabled;
            int l2Session = SkirtPipelineDiagnostics.Session;
            if (recordL2)
            {
                SkirtPipelineDiagnostics.CountFrameClock(playback);
                SkirtLayer2Diagnostics.Recorder.BeginFrame(l2Session);
            }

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
            if (recordL2)
            {
                // ウォームアップの終了は BeginFrame だけが決めるため、このフレームの L1 と L2 には同じ境界が適用される。
                SpcrSkirtCharaController.CommitAllLayerClocks(
                    l2Session, LastLateUpdateFrame, SkirtLayer2Diagnostics.Recorder.IsWarmingUp);
                SkirtLayer2Diagnostics.Recorder.CommitFrame(l2Session);
            }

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

        /// <summary>ランナーの実行状況、対象キャラの DynamicBone 数、共存する他プラグインのコンポーネント数を診断ダンプへ追記する。</summary>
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

        /// <summary>診断で個数を数える、共存コンポーネントの型名。</summary>
        private static readonly string[] CoexistingTypeNames =
        {
            "FKCtrl",
            "IKExecutionOrder",
            "BoneController",
            "SBPlugin"
        };

        /// <summary>共存コンポーネントの個数を型名の完全一致で数え、1 件以上あるものを追記する。</summary>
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
                // 診断専用の処理なので、失敗しても無視する。
            }
        }
    }
}
