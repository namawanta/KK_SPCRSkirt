using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SPCRSkirt.Core;
using SPCRSkirt.UI;
using KKAPI.Studio;
using Studio;
using UnityEngine;

namespace SPCRSkirt.Hooks
{
    /// <summary>
    /// 着替え、アクセサリの変更、Studio の FK 切り替えなどを検知する Harmony フックを管理するクラス。
    /// KK と KKS では対象メソッドの名前と引数が異なるため、登録処理を分けている。
    /// </summary>
    internal static class LifecycleHooks
    {
        private const BindingFlags TargetMethodFlags =
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>キャラ用のフックを登録する。Studio 用のフックは CharaStudio の場合だけ登録する。</summary>
        public static void Apply(Harmony harmony)
        {
            ApplyChaControlHooks(harmony);
            if (StudioAPI.InsideStudio)
            {
                ApplyStudioHooks(harmony);
            }
        }

        /// <summary>
        /// 着替え、アクセサリ、リロードのメソッドへフックを登録する。
        /// 同期処理は KKS では <c>NoAsync</c> 付き、KK では <c>NoAsync</c> なしのメソッドを対象とし、非同期処理は両方で共通とする。
        /// </summary>
        private static void ApplyChaControlHooks(Harmony harmony)
        {
            var chaType = typeof(ChaControl);
            var syncPrefix = new HarmonyMethod(typeof(ChaControlHooks), nameof(ChaControlHooks.SyncChangePrefix));
            var syncPostfix = new HarmonyMethod(typeof(ChaControlHooks), nameof(ChaControlHooks.SyncChangePostfix));
            var accessoryPostfix = new HarmonyMethod(typeof(ChaControlHooks), nameof(ChaControlHooks.AccessoryStructureChangePostfix));
            var statePostfix = new HarmonyMethod(typeof(ChaControlHooks), nameof(ChaControlHooks.StateChangePostfix));
            var asyncPrefix = new HarmonyMethod(typeof(ChaControlHooks), nameof(ChaControlHooks.AsyncChangePrefix));
            var asyncPostfix = new HarmonyMethod(typeof(ChaControlHooks), nameof(ChaControlHooks.AsyncChangePostfix));

#if KKS
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothesTopNoAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothesTopPartsNoAsync),
                new[] { typeof(int), typeof(int), typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothesBotNoAsync),
                new[] { typeof(int), typeof(bool), typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeAccessoryNoAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(string), typeof(bool), typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ReloadNoAsync),
                new[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothesNoAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothesGlovesNoAsync),
                new[] { typeof(int), typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
#elif KK
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothesTop),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothesTopParts),
                new[] { typeof(int), typeof(int), typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothesBot),
                new[] { typeof(int), typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothes),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothes),
                new[] { typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothesGloves),
                new[] { typeof(int), typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeAccessory),
                new[] { typeof(int), typeof(int), typeof(int), typeof(string), typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeAccessory),
                new[] { typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.Reload),
                new[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
#endif
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeCoordinateType),
                new[] { typeof(ChaFileDefine.CoordinateType), typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeCoordinateType),
                new[] { typeof(bool) },
                prefix: syncPrefix, postfix: syncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.SetClothesState),
                new[] { typeof(int), typeof(byte), typeof(bool) },
                postfix: statePostfix);

            // ChangeShakeAccessory は KK Darkness で追加されたメソッドで、Darkness のない KK には存在しない。
            TryPatch(harmony, chaType, "ChangeShakeAccessory",
                new[] { typeof(int) },
                postfix: accessoryPostfix,
                optional: true);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeAccessoryParent),
                new[] { typeof(int), typeof(string) },
                postfix: accessoryPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.SetAccessoryState),
                new[] { typeof(int), typeof(bool) },
                postfix: statePostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.SetAccessoryStateAll),
                new[] { typeof(bool) },
                postfix: statePostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.SetAccessoryStateCategory),
                new[] { typeof(int), typeof(bool) },
                postfix: statePostfix);

            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothesAsync),
                new[] { typeof(bool) },
                prefix: asyncPrefix, postfix: asyncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothesAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool) },
                prefix: asyncPrefix, postfix: asyncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothesTopAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool) },
                prefix: asyncPrefix, postfix: asyncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothesTopPartsAsync),
                new[] { typeof(int), typeof(int), typeof(bool), typeof(bool) },
                prefix: asyncPrefix, postfix: asyncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothesBotAsync),
                new[] { typeof(int), typeof(bool), typeof(bool) },
                prefix: asyncPrefix, postfix: asyncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeClothesGlovesAsync),
                new[] { typeof(int), typeof(bool), typeof(bool) },
                prefix: asyncPrefix, postfix: asyncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeAccessoryAsync),
                new[] { typeof(bool) },
                prefix: asyncPrefix, postfix: asyncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeAccessoryAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(string), typeof(bool), typeof(bool) },
                prefix: asyncPrefix, postfix: asyncPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.ReloadAsync),
                new[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool) },
                prefix: asyncPrefix, postfix: asyncPostfix);
        }

        /// <summary>Studio の FK 切り替え、アクセサリの表示切り替え、Esc キーによる終了確認へフックを登録する。</summary>
        private static void ApplyStudioHooks(Harmony harmony)
        {
            TryPatch(harmony, typeof(OCIChar), nameof(OCIChar.ActiveFK),
                new[] { typeof(OIBoneInfo.BoneGroup), typeof(bool), typeof(bool) },
                postfix: new HarmonyMethod(typeof(StudioHooks), nameof(StudioHooks.ActiveFKPostfix)));
            TryPatch(harmony, typeof(OCIChar), nameof(OCIChar.ActiveKinematicMode),
                new[] { typeof(OICharInfo.KinematicMode), typeof(bool), typeof(bool) },
                postfix: new HarmonyMethod(typeof(StudioHooks), nameof(StudioHooks.ActiveKinematicModePostfix)));
            // Studio の標準パネルなどは ChaControl.SetAccessoryState を通らず、このメソッドで表示状態を直接書き換える。
            TryPatch(harmony, typeof(OCIChar), nameof(OCIChar.ShowAccessory),
                new[] { typeof(int), typeof(bool) },
                prefix: new HarmonyMethod(typeof(StudioHooks), nameof(StudioHooks.ShowAccessoryPrefix)),
                postfix: new HarmonyMethod(typeof(StudioHooks), nameof(StudioHooks.ShowAccessoryPostfix)));
            TryPatch(harmony, typeof(ShortcutKeyCtrl), "Update",
                Type.EmptyTypes,
                prefix: new HarmonyMethod(typeof(StudioHooks), nameof(StudioHooks.ShortcutKeyCtrlUpdatePrefix)));
        }

        /// <summary>
        /// 対象メソッドを探してフックを登録する。見つからない場合や登録に失敗した場合も例外を投げず、ログを残して続行する。
        /// </summary>
        /// <param name="harmony">登録に使う Harmony インスタンス。</param>
        /// <param name="targetType">対象メソッドを持つ型。</param>
        /// <param name="methodName">対象メソッドの名前。</param>
        /// <param name="parameters">対象メソッドの引数の型。null なら名前だけで探す。</param>
        /// <param name="prefix">元の処理の前に実行するフック。</param>
        /// <param name="postfix">元の処理の後に実行するフック。</param>
        /// <param name="optional">存在しない環境があるメソッドか。true なら、見つからなくても警告にしない。</param>
        private static void TryPatch(
            Harmony harmony,
            Type targetType,
            string methodName,
            Type[] parameters,
            HarmonyMethod prefix = null,
            HarmonyMethod postfix = null,
            bool optional = false)
        {
            MethodInfo target;
            try
            {
                target = parameters != null
                    ? targetType.GetMethod(methodName, TargetMethodFlags, null, parameters, null)
                    : targetType.GetMethod(methodName, TargetMethodFlags);
            }
            catch (AmbiguousMatchException ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning(
                    $"[Hooks] Ambiguous match for {targetType.Name}.{methodName}: {ex.Message}");
                return;
            }

            if (target == null)
            {
                if (optional)
                {
                    SpcrSkirtPlugin.Log?.LogInfo(
                        $"[Hooks] Optional method {targetType.Name}.{methodName} not found; skipping.");
                }
                else
                {
                    SpcrSkirtPlugin.Log?.LogWarning(
                        $"[Hooks] Target method {targetType.Name}.{methodName} not found; skipping.");
                }
                return;
            }

            try
            {
                harmony.Patch(target, prefix: prefix, postfix: postfix);
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning(
                    $"[Hooks] Failed to patch {targetType.Name}.{methodName}: {ex.Message}");
            }
        }

        /// <summary>衣装が変わる直前に、旧衣装のインスタンスを破棄して DynamicBone を元に戻す。</summary>
        private static void ReleaseChara(ChaControl cha)
        {
            if (cha == null) return;
            var ctrl = cha.GetComponent<SpcrSkirtCharaController>();
            ctrl?.OnOutfitWillChange(true);
        }

        /// <summary>衣装の変更が落ち着くのを待つため、4 フレーム後の再構築を予約する。</summary>
        /// <param name="cha">対象キャラ。</param>
        /// <param name="reason">予約の理由。状態フックの場合だけ、構成が同じなら再構築が省略される。</param>
        private static void ScheduleCharaRebuild(ChaControl cha, SkirtRebuildReason reason = SkirtRebuildReason.General)
        {
            if (cha == null) return;
            var ctrl = cha.GetComponent<SpcrSkirtCharaController>();
            ctrl?.ScheduleRebuild(4, reason);
        }

        /// <summary>非同期の着替え処理を包み、処理の完了時または例外の発生時に再構築を予約する。</summary>
        private static IEnumerator WrapAsyncRebuild(IEnumerator original, ChaControl cha)
        {
            try
            {
                while (original != null && original.MoveNext())
                {
                    yield return original.Current;
                }
            }
            finally
            {
                ScheduleCharaRebuild(cha);
            }
        }

        /// <summary>Studio で、指定したキャラのスカート FK が有効か。Studio 外や対象が見つからない場合は false。</summary>
        public static bool QueryStudioSkirtFkActive(ChaControl cha)
        {
            if (cha == null || !Studio.Studio.IsInstance()) return false;
            foreach (var obj in Studio.Studio.Instance.dicObjectCtrl.Values)
            {
                if (obj is OCIChar oci && oci.charInfo == cha)
                {
                    return IsSkirtFkEnabled(oci);
                }
            }
            return false;
        }

        /// <summary>
        /// P1-01: FK 中の再停止を「今回実際に復元した管理対象 DB」だけに限定する。
        /// 保護 DB・未所有 DB・既に false の DB へはプラグインから一切書き込まない。
        /// </summary>
        public static void ReapplyStudioSkirtDynamicDisableIfFkActive(
            ChaControl cha, ICollection<DynamicBone> restoredManagedDbs)
        {
            if (cha == null || !Studio.Studio.IsInstance() || restoredManagedDbs == null) return;
            foreach (var obj in Studio.Studio.Instance.dicObjectCtrl.Values)
            {
                if (obj is OCIChar oci && oci.charInfo == cha)
                {
                    if (IsSkirtFkEnabled(oci) && oci.skirtDynamic != null)
                    {
                        for (int i = 0; i < oci.skirtDynamic.Length; i++)
                        {
                            var db = oci.skirtDynamic[i];
                            if (db == null || !restoredManagedDbs.Contains(db) || !db.enabled) continue;
                            db.enabled = false;
                        }
                    }
                    return;
                }
            }
        }

        /// <summary>キャラの FK 全体とスカート部位の FK がともに有効か。</summary>
        private static bool IsSkirtFkEnabled(OCIChar oci)
        {
            if (oci == null || oci.oiCharInfo == null) return false;
            int skirtIdx = Array.IndexOf(FKCtrl.parts, OIBoneInfo.BoneGroup.Skirt);
            return SkirtStudioFkHookLogic.ComputeIsSkirtFkEnabled(
                oci.charInfo != null,
                oci.oiCharInfo.enableFK,
                skirtIdx,
                oci.oiCharInfo.activeFK);
        }

        /// <summary><see cref="ChaControl"/> の着替えとアクセサリ変更に対するフック本体。</summary>
        internal static class ChaControlHooks
        {
            /// <summary>同期的な着替えの直前に、旧衣装のインスタンスを破棄する。</summary>
            internal static void SyncChangePrefix(ChaControl __instance)
            {
                ReleaseChara(__instance);
            }

            /// <summary>同期的な着替えの後に、再構築を予約する。</summary>
            internal static void SyncChangePostfix(ChaControl __instance)
            {
                ScheduleCharaRebuild(__instance);
            }

            /// <summary>アクセサリの親や揺れの変更後に、再構築を予約する。</summary>
            internal static void AccessoryStructureChangePostfix(ChaControl __instance)
            {
                ScheduleCharaRebuild(__instance);
            }

            /// <summary>
            /// 着衣状態やアクセサリの表示状態を設定するメソッドの後に、再構築を予約する。
            /// 値が変わらない呼び出しも多いため、構成が同じなら省略できる予約にする。
            /// </summary>
            internal static void StateChangePostfix(ChaControl __instance)
            {
                ScheduleCharaRebuild(__instance, SkirtRebuildReason.StateHook);
            }

            /// <summary>非同期の着替えの直前に、旧衣装のインスタンスを破棄する。</summary>
            internal static void AsyncChangePrefix(ChaControl __instance)
            {
                ReleaseChara(__instance);
            }

            /// <summary>非同期処理のイテレータを差し替え、処理の終了時に再構築を予約する。</summary>
            internal static void AsyncChangePostfix(ChaControl __instance, ref IEnumerator __result)
            {
                __result = WrapAsyncRebuild(__result, __instance);
            }
        }

        /// <summary>Studio の FK 切り替え、アクセサリの表示切り替え、ショートカットキーに対するフック本体。</summary>
        internal static class StudioHooks
        {
            /// <summary>スカート FK の変化をキャラのコントローラへ伝える通知先。ボックス化を避けるため構造体とする。</summary>
            private struct CharaFkHookSink : ISkirtStudioFkNotificationSink
            {
                private readonly SpcrSkirtCharaController _ctrl;

                /// <summary>通知先のコントローラを指定して初期化する。</summary>
                public CharaFkHookSink(SpcrSkirtCharaController ctrl)
                {
                    _ctrl = ctrl;
                }

                /// <summary>スカート FK の実効状態をコントローラへ伝える。</summary>
                public void OnStudioSkirtFkChanged(bool active)
                {
                    _ctrl?.OnStudioSkirtFkChanged(active);
                }
            }

            /// <summary><c>OCIChar.ActiveFK</c> の実行後、対象にスカートが含まれていれば FK の実効状態を通知する。</summary>
            internal static void ActiveFKPostfix(OCIChar __instance, OIBoneInfo.BoneGroup _group)
            {
                if (__instance == null) return;
                bool hasCharInfo = __instance.charInfo != null;
                if (!SkirtStudioFkHookLogic.ShouldNotifyOnActiveFk(
                        (int)_group,
                        (int)OIBoneInfo.BoneGroup.Skirt,
                        hasCharInfo))
                {
                    return;
                }

                var ctrl = __instance.charInfo.GetComponent<SpcrSkirtCharaController>();
                if (ctrl == null) return;

                var oi = __instance.oiCharInfo;
                int skirtIdx = oi != null ? Array.IndexOf(FKCtrl.parts, OIBoneInfo.BoneGroup.Skirt) : -1;
                var sink = new CharaFkHookSink(ctrl);
                SkirtStudioFkHookLogic.TryDispatchActiveFkHook(
                    (int)_group,
                    (int)OIBoneInfo.BoneGroup.Skirt,
                    true,
                    oi != null && oi.enableFK,
                    skirtIdx,
                    oi != null ? oi.activeFK : null,
                    ref sink);
            }

            /// <summary><c>OCIChar.ActiveKinematicMode</c> の実行後、対象が FK モードならスカート FK の実効状態を通知する。</summary>
            internal static void ActiveKinematicModePostfix(OCIChar __instance, OICharInfo.KinematicMode _mode)
            {
                if (__instance == null) return;
                bool hasCharInfo = __instance.charInfo != null;
                if (!SkirtStudioFkHookLogic.ShouldNotifyOnActiveKinematicMode(
                        (int)_mode,
                        (int)OICharInfo.KinematicMode.FK,
                        hasCharInfo))
                {
                    return;
                }

                var ctrl = __instance.charInfo.GetComponent<SpcrSkirtCharaController>();
                if (ctrl == null) return;

                var oi = __instance.oiCharInfo;
                int skirtIdx = oi != null ? Array.IndexOf(FKCtrl.parts, OIBoneInfo.BoneGroup.Skirt) : -1;
                var sink = new CharaFkHookSink(ctrl);
                SkirtStudioFkHookLogic.TryDispatchActiveKinematicModeHook(
                    (int)_mode,
                    (int)OICharInfo.KinematicMode.FK,
                    true,
                    oi != null && oi.enableFK,
                    skirtIdx,
                    oi != null ? oi.activeFK : null,
                    ref sink);
            }

            /// <summary><c>OCIChar.ShowAccessory</c> の実行前に、表示状態の実値が変わるかを記録する。</summary>
            internal static void ShowAccessoryPrefix(OCIChar __instance, int _id, bool _flag, out bool __state)
            {
                var cha = __instance != null ? __instance.charInfo : null;
                var status = cha != null ? cha.fileStatus : null;
                __state = status != null &&
                    SkirtRebuildSkipLogic.IsAccessoryVisibilityChange(status.showAccessory, _id, _flag);
            }

            /// <summary><c>OCIChar.ShowAccessory</c> の実行後、表示状態の実値が変わった場合だけ再構築を予約する。</summary>
            internal static void ShowAccessoryPostfix(OCIChar __instance, bool __state)
            {
                if (__state) ScheduleCharaRebuild(__instance.charInfo, SkirtRebuildReason.StateHook);
            }

            /// <summary>オブジェクト選択の待機中に Esc が押された場合、選択の取り消しだけを行い、Studio の終了確認を開かせない。</summary>
            /// <returns>元の <c>Update</c> を実行する場合は true。</returns>
            internal static bool ShortcutKeyCtrlUpdatePrefix()
            {
                if (Input.GetKeyDown(KeyCode.Escape) && SpcrSkirtGui.ConsumeStudioEscapeIfPicking())
                {
                    return false;
                }
                return true;
            }
        }
    }
}
