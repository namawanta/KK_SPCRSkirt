using System;
using System.Reflection;
using HarmonyLib;
using SPCRSkirt.Core;
using UnityEngine;

namespace SPCRSkirt.Timeline
{
    /// <summary>
    /// Timeline の操作と再生時計を観測する部分。
    /// フックは記録だけを行い、物理の操作は各 Controller が <see cref="OperationSnapshot"/> を読んで行う。
    /// </summary>
    public static partial class SpcrSkirtTimeline
    {
        private static readonly SkirtTimelineOperationMonitor _operations = new SkirtTimelineOperationMonitor();
        private static string _operationHookStatus = "not installed";

        /// <summary>この周期で確定した Timeline 操作の集約結果。全 Controller が同じ値を読む。</summary>
        internal static SkirtTimelineOperationSnapshot OperationSnapshot { get { return _operations.Snapshot; } }

        /// <summary>
        /// 再生時計を観測し、前回から届いた操作を確定する。
        /// 診断の有無に関係なく、<c>SpcrSkirtPipelineRunner.LateUpdate</c> の冒頭で 1 フレームに 1 回だけ呼ぶこと。メモリは確保しない。
        /// </summary>
        internal static SkirtPlaybackObservation ObserveRuntimeClock()
        {
            TimelinePlaybackState state = ReadPlaybackClock(out float playbackTime, out float duration);
            return _operations.Observe(state, playbackTime, duration, Time.time,
                _operations.NeedsPointer && Input.GetMouseButton(0));
        }

        /// <summary>
        /// 操作の観測フックを取り付ける。
        /// 対象ごとに独立して試み、失敗したものは時刻の観測だけで補う。補間モデルの登録と再生時計には影響しない。
        /// </summary>
        private static void InstallOperationHooks()
        {
            const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;
            const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
            Type[] none = Type.EmptyTypes, time = { typeof(float) };
            string missing = string.Empty;
            try
            {
                Type type = AccessTools.TypeByName("Timeline.Timeline");
                if (type == null) throw new TypeLoadException("Timeline type not found");
                var harmony = new Harmony(SpcrSkirtPlugin.GUID);
                InstallHook(harmony, type, "Stop", PublicStatic, none, nameof(OperationHooks.BeforeStop), ref missing);
                InstallHook(harmony, type, "Play", PublicStatic, none, nameof(OperationHooks.BeforePlay), ref missing);
                InstallHook(harmony, type, "Pause", PublicStatic, none, nameof(OperationHooks.BeforePause), ref missing);
                InstallHook(harmony, type, "NextFrame", PublicStatic, none, nameof(OperationHooks.BeforeNextFrame), ref missing);
                InstallHook(harmony, type, "PreviousFrame", PublicStatic, none, nameof(OperationHooks.BeforePreviousFrame), ref missing);
                InstallHook(harmony, type, "SeekPlaybackTime", PrivateInstance, time, nameof(OperationHooks.BeforeSeek), ref missing);
                // トリム機能が使う同等の処理。SeekPlaybackTime と同じく、補間中だけ再生状態を書き換える。
                InstallHook(harmony, type, "ApplyPlaybackTime", PrivateInstance, time, nameof(OperationHooks.BeforeSeek), ref missing);
                InstallHook(harmony, type, "OnGridTopMouse", PrivateInstance, null, nameof(OperationHooks.BeforeGrid), ref missing);
                _operationHookStatus = missing.Length == 0 ? "ready" : "partial(missing" + missing + ")";
            }
            catch (Exception ex)
            {
                _operationHookStatus = "unavailable(" + ex.GetType().Name + ": " + ex.Message + ")";
            }
            if (_operationHookStatus != "ready")
                SpcrSkirtPlugin.Log?.LogWarning("[Timeline] Operation hooks " + _operationHookStatus + "; falling back to clock polling.");
        }

        /// <summary>メソッド 1 件へ Prefix・Postfix・Finalizer を取り付ける。失敗したら名前を <paramref name="missing"/> へ加える。</summary>
        /// <param name="parameters">引数の型。null の場合は名前だけで探す。</param>
        private static void InstallHook(Harmony harmony, Type type, string name, BindingFlags flags, Type[] parameters,
            string prefix, ref string missing)
        {
            try
            {
                MethodInfo method = parameters == null
                    ? type.GetMethod(name, flags)
                    : type.GetMethod(name, flags, null, parameters, null);
                if (method == null || method.ReturnType != typeof(void)) throw new MissingMethodException(type.FullName, name);
                harmony.Patch(method,
                    prefix: new HarmonyMethod(typeof(OperationHooks), prefix),
                    postfix: new HarmonyMethod(typeof(OperationHooks), nameof(OperationHooks.AfterOperation)),
                    finalizer: new HarmonyMethod(typeof(OperationHooks), nameof(OperationHooks.EndOperation)));
            }
            catch (Exception ex)
            {
                missing += " " + name;
                SpcrSkirtPlugin.Log?.LogWarning("[Timeline] Cannot observe " + name + ": " + ex.Message);
            }
        }

        /// <summary>操作前の時刻と状態を読み取り、入れ子を開始する。</summary>
        private static SkirtTimelineHookScope EnterOperation(SkirtTimelineHook hook)
        {
            TimelinePlaybackState state = ReadPlaybackClock(out float time, out float duration);
            return _operations.Enter(hook, state, time, duration);
        }

        /// <summary>
        /// Harmony から呼ばれる観測専用の処理。
        /// Prefix は操作前の値を <c>__state</c> へ退避し、Postfix は成功した操作だけを記録し、Finalizer は例外時も含めて入れ子を戻す。
        /// </summary>
        private static class OperationHooks
        {
            /// <summary><c>Stop</c> の Prefix。</summary>
            internal static void BeforeStop(out SkirtTimelineHookScope __state) { __state = EnterOperation(SkirtTimelineHook.Stop); }
            /// <summary><c>Play</c> の Prefix。</summary>
            internal static void BeforePlay(out SkirtTimelineHookScope __state) { __state = EnterOperation(SkirtTimelineHook.Play); }
            /// <summary><c>Pause</c> の Prefix。</summary>
            internal static void BeforePause(out SkirtTimelineHookScope __state) { __state = EnterOperation(SkirtTimelineHook.Pause); }
            /// <summary><c>NextFrame</c> の Prefix。</summary>
            internal static void BeforeNextFrame(out SkirtTimelineHookScope __state) { __state = EnterOperation(SkirtTimelineHook.NextFrame); }
            /// <summary><c>PreviousFrame</c> の Prefix。</summary>
            internal static void BeforePreviousFrame(out SkirtTimelineHookScope __state) { __state = EnterOperation(SkirtTimelineHook.PreviousFrame); }
            /// <summary><c>SeekPlaybackTime</c> と <c>ApplyPlaybackTime</c> の Prefix。</summary>
            internal static void BeforeSeek(out SkirtTimelineHookScope __state) { __state = EnterOperation(SkirtTimelineHook.Seek); }
            /// <summary><c>OnGridTopMouse</c> の Prefix。</summary>
            internal static void BeforeGrid(out SkirtTimelineHookScope __state) { __state = EnterOperation(SkirtTimelineHook.Grid); }

            /// <summary>全対象に共通の Postfix。</summary>
            internal static void AfterOperation(SkirtTimelineHookScope __state)
            {
                // 時計を読めなければ操作後の時刻が分からないため、Stop 以外は記録せず、次の観測に任せる。
                if (ReadPlaybackClock(out float time, out _) == TimelinePlaybackState.Unknown &&
                    __state.Hook != SkirtTimelineHook.Stop) return;
                _operations.Complete(__state, time);
            }

            /// <summary>全対象に共通の Finalizer。例外は抑止しない。</summary>
            internal static void EndOperation(SkirtTimelineHookScope __state) { _operations.Exit(__state); }
        }
    }
}
