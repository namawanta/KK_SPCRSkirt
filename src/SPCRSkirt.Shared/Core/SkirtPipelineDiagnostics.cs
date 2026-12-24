using System;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using HarmonyLib;
using SPCR;
using SPCRSkirt.Deform;

namespace SPCRSkirt.Core
{
    // Main-thread wall times, deliberately independent of overlapping IJob execution times.
    internal static class SkirtPipelineDiagnostics
    {
        private const int L2WarmupSeconds = 30;
        internal static L1Capture Capture;
        // Header / future wiring for P-3a and P-3b (Wave 2B-B1/B2). No behavior depends on these yet.
        internal static bool SkipUnusedSurfaceBuild { get; set; }
        internal static bool ShareSurfaceColliderCache { get; set; }
        internal static bool Enabled => Capture.Enabled;
        internal static int Session => Capture.Session;
        internal static int Seek { get; private set; }
        private static bool _seekHook;
        private static Func<long> _allocated;
        private static long _switchBytes, _switchTotal;
        internal static Timing Early, Default, AfterDefault, Chara, Ui, Resolved, Layer2, DeformSwitch;

        internal struct Timing
        {
            private long _start, _sum, _max;
            private int _count;

            internal void Start() { _start = Stopwatch.GetTimestamp(); }
            internal void End()
            {
                long ticks = Stopwatch.GetTimestamp() - _start;
                _sum += ticks;
                _max = Math.Max(_max, ticks);
                ++_count;
            }

            public override string ToString()
            {
                double ms = 1000.0 / Stopwatch.Frequency;
                return $"{_count}/{_sum * ms:F3}/{_max * ms:F3}";
            }
        }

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

        private static void OnSeek()
        {
            if (Enabled) ++Seek;
        }

        internal static void StartDeformSwitch()
        {
            _switchBytes = _allocated == null ? 0 : _allocated();
            DeformSwitch.Start();
        }

        internal static void EndDeformSwitch()
        {
            DeformSwitch.End();
            if (_allocated != null) _switchTotal += _allocated() - _switchBytes;
        }

        internal static void Append(StringBuilder sb)
        {
            string opt = (SPCRJointDynamicsJob.SkipRedundantInitialBroadphase ? "1" : "0")
                + (SPCRJointDynamicsJob.CompactActiveColliders ? "1" : "0");
            sb.AppendLine($"L1 recording={Enabled} session={Session} opt={opt} (P2a={SPCRJointDynamicsJob.SkipRedundantInitialBroadphase} P2b={SPCRJointDynamicsJob.CompactActiveColliders}) Timeline.Seek hook={_seekHook}");
            sb.AppendLine($"L2 recording={Enabled} session={Session} opt_l1={opt} opt_l2={(SkipUnusedSurfaceBuild ? "1" : "0")}{(ShareSurfaceColliderCache ? "1" : "0")} (P3a={SkipUnusedSurfaceBuild} P3b={ShareSurfaceColliderCache})");
            if (Session == 0) return;
            sb.AppendLine($"  Wall(count/totalMs/peakMs): early={Early} chara={Chara} ui={Ui} default={Default} afterDefault={AfterDefault} resolvedGrab={Resolved} L2={Layer2}");
            string bytes = _allocated == null ? "unavailable" : _switchTotal.ToString();
            sb.AppendLine($"  Timeline L2 switches (separate, includes config clone)={DeformSwitch} allocatedBytes={bytes}");
            SkirtLayer2Diagnostics.Recorder.AppendSummary(sb, 1000.0 / Stopwatch.Frequency);
        }
    }
}
