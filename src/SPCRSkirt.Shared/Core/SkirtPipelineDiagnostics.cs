using System;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using HarmonyLib;
using SPCR;
using SPCRSkirt.Deform;
using UnityEngine;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// パイプライン各段階の所要時間と L1/L2 診断の記録状態を管理する。
    /// メインスレッドの実時間を計測し、互いに重なり合う <c>IJob</c> の実行時間とは意図的に切り離している。
    /// </summary>
    internal static class SkirtPipelineDiagnostics
    {
        /// <summary>L2 診断で集計から除く予熱時間（秒）。</summary>
        private const int L2WarmupSeconds = 30;
        /// <summary>診断の記録状態とセッション番号。</summary>
        internal static L1Capture Capture;
        /// <summary>
        /// P-3a: L2 の消費者がいないとき、Surface 用コライダーの構築を省略するか。
        /// BepInEx Config／Debug ウィンドウから同期され、<c>ColliderBridge</c> が参照する。
        /// </summary>
        internal static bool SkipUnusedSurfaceBuild { get; set; }
        /// <summary>
        /// P-3b: Surface 用コライダーのキャッシュを共有するか。
        /// BepInEx Config／Debug ウィンドウから同期され、<c>ColliderBridge</c> が参照する。
        /// </summary>
        internal static bool ShareSurfaceColliderCache { get; set; }
        /// <summary>診断の記録が有効か。</summary>
        internal static bool Enabled => Capture.Enabled;
        /// <summary>現在の記録セッション番号。有効化のたびに 1 増える。</summary>
        internal static int Session => Capture.Session;
        /// <summary>記録中に Timeline の Seek が呼ばれた累計回数。</summary>
        internal static int Seek { get; private set; }
        /// <summary>再生時刻の不連続と入力換算 FPS の、現在のセッションでの集計。</summary>
        private static SkirtFrameClockDiagnostics _frameClock;
        private static bool _seekHook;
        private static Func<long> _allocated;
        private static long _switchBytes, _switchTotal;
        /// <summary>
        /// 段階別の実時間。
        /// <c>Early</c> は Update 段階、<c>Default</c> / <c>AfterDefault</c> は L1 の実行順序別の処理、<c>Chara</c> はキャラ単位の更新、
        /// <c>Ui</c> は UI のオンデマンド同期、<c>Resolved</c> は解決済み Grab の同期、<c>Layer2</c> は L2 の更新、
        /// <c>DeformSwitch</c> は Timeline による L2 の切り替えを表す。
        /// </summary>
        internal static Timing Early, Default, AfterDefault, Chara, Ui, Resolved, Layer2, DeformSwitch;

        /// <summary>1 区間の実行回数・合計時間・最大時間の累計。</summary>
        internal struct Timing
        {
            private long _start, _sum, _max;
            private int _count;

            /// <summary>計測を開始する。</summary>
            internal void Start() { _start = Stopwatch.GetTimestamp(); }
            /// <summary>計測を終了し、<see cref="Start"/> からの経過時間を累計へ加える。</summary>
            internal void End()
            {
                long ticks = Stopwatch.GetTimestamp() - _start;
                _sum += ticks;
                _max = Math.Max(_max, ticks);
                ++_count;
            }

            /// <summary>「回数/合計ミリ秒/最大ミリ秒」の形式で返す。</summary>
            public override string ToString()
            {
                double ms = 1000.0 / Stopwatch.Frequency;
                return $"{_count}/{_sum * ms:F3}/{_max * ms:F3}";
            }
        }

        /// <summary>
        /// 診断の記録を開始または停止する。状態が変わらない場合は何もしない。
        /// 開始時は L2 の記録・段階別の累計・フレーム時計の集計を初期化し、L1 の記録と Timeline の Seek フックも有効にする。
        /// L1 の通算値と L1 / L2 の突き合わせ領域は、セッションごとに履歴と一緒に作り直される。
        /// </summary>
        internal static void Configure(bool enabled)
        {
            if (!Capture.Configure(enabled)) return;
            if (!enabled)
            {
                SkirtLayer2Diagnostics.Recorder.Disable();
                return;
            }
            SkirtLayer2Diagnostics.Recorder.ResetForSession(
                Capture.Session, Stopwatch.GetTimestamp(), Stopwatch.Frequency * L2WarmupSeconds, 0);
            Early = Default = AfterDefault = Chara = Ui = Resolved = Layer2 = DeformSwitch = default;
            _switchTotal = 0;
            _frameClock = default;
            var counter = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);
            if (counter != null) _allocated = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), counter);
            SPCRJointDynamicsJobManager.EnableTraces();
            TryHookSeek();
        }

        /// <summary>
        /// P2-10: P-2a / P-2b フラグ変更時に記録セッションを分割し、
        /// 途中切替で旧構成の累計が新構成へ混ざらないようにする。
        /// </summary>
        internal static void NotifyOptimizationFlagsChanged()
        {
            if (!Enabled) return;
            Configure(false);
            Configure(true);
        }

        /// <summary>
        /// 1 フレーム分の入力時間と Timeline の再生時刻を観測する。
        /// <c>SpcrSkirtPipelineRunner</c> が記録中のフレームで 1 回だけ呼ぶ。メモリは確保しない。
        /// </summary>
        internal static void ObserveFrameClock()
        {
            _frameClock.InputRate.Observe(Time.deltaTime, Time.captureFramerate);
            var state = Timeline.SpcrSkirtTimeline.ReadPlaybackClock(out float playbackTime);
            _frameClock.Playback.Observe(state, playbackTime, Time.time);
        }

        /// <summary>シーンの切り替わりに合わせて、再生時刻の比較に使う前回値を破棄する。</summary>
        internal static void NotifySceneChanged()
        {
            if (Enabled) _frameClock.Playback.DiscardPrevious();
        }

        /// <summary>
        /// Timeline の <c>Seek</c> へ計数用のフックを取り付ける。
        /// 記録が無効、取り付け済み、または Timeline が利用できない場合は何もしない。
        /// </summary>
        internal static void TryHookSeek()
        {
            if (!Enabled || _seekHook || !Timeline.SpcrSkirtTimeline.IsAvailable) return;
            try
            {
                var type = AccessTools.TypeByName("Timeline.Timeline");
                if (type == null) return;
                var harmony = new Harmony(SpcrSkirtPlugin.GUID);
                foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Static |
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (method.Name != "Seek" || method.IsAbstract || method.ContainsGenericParameters) continue;
                    harmony.Patch(method, prefix: new HarmonyMethod(typeof(SkirtPipelineDiagnostics), nameof(OnSeek)));
                    _seekHook = true;
                }
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning("[L1] Timeline Seek hook unavailable: " + ex.Message);
            }
        }

        /// <summary><c>Seek</c> の Harmony Prefix。記録中だけ呼び出し回数を数える。</summary>
        private static void OnSeek()
        {
            if (Enabled) ++Seek;
        }

        /// <summary>Timeline による L2 切り替えの計測を開始する。対応環境ではスレッドの割り当てバイト数も控える。</summary>
        internal static void StartDeformSwitch()
        {
            _switchBytes = _allocated == null ? 0 : _allocated();
            DeformSwitch.Start();
        }

        /// <summary>L2 切り替えの計測を終了し、増えた割り当てバイト数を累計へ加える。</summary>
        internal static void EndDeformSwitch()
        {
            DeformSwitch.End();
            if (_allocated != null) _switchTotal += _allocated() - _switchBytes;
        }

        /// <summary>記録状態・段階別の実時間・フレーム時計・L2 の集計を診断ダンプへ追記する。一度も記録していない場合は見出しだけを出力する。</summary>
        internal static void Append(StringBuilder sb)
        {
            string opt = (SPCRJointDynamicsJob.SkipRedundantInitialBroadphase ? "1" : "0")
                + (SPCRJointDynamicsJob.CompactActiveColliders ? "1" : "0");
            sb.AppendLine($"L1 recording={Enabled} session={Session} opt={opt} (P2a={SPCRJointDynamicsJob.SkipRedundantInitialBroadphase} P2b={SPCRJointDynamicsJob.CompactActiveColliders}) Timeline.Seek hook={_seekHook}");
            sb.AppendLine(SkirtLayer2Diagnostics.FormatL2Header(
                Enabled, Session, opt, SkipUnusedSurfaceBuild, ShareSurfaceColliderCache));
            if (Session == 0) return;
            sb.AppendLine($"  Wall(count/totalMs/peakMs): early={Early} chara={Chara} ui={Ui} default={Default} afterDefault={AfterDefault} resolvedGrab={Resolved} L2={Layer2}");
            string bytes = _allocated == null ? "unavailable" : _switchTotal.ToString();
            sb.AppendLine($"  Timeline L2 switches (separate, includes deformer build)={DeformSwitch} allocatedBytes={bytes}");
            _frameClock.Append(sb, Timeline.SpcrSkirtTimeline.PlaybackClockStatus, Seek);
            SkirtLayer2Diagnostics.Recorder.AppendSummary(sb, 1000.0 / Stopwatch.Frequency);
        }
    }
}
