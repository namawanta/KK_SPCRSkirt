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
    internal static class LifecycleHooks
    {
        private const BindingFlags TargetMethodFlags =
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        public static void Apply(Harmony harmony)
        {
            ApplyChaControlHooks(harmony);
            if (StudioAPI.InsideStudio)
            {
                ApplyStudioHooks(harmony);
            }
        }

        private static void ApplyChaControlHooks(Harmony harmony)
        {
            var chaType = typeof(ChaControl);
            var syncPrefix = new HarmonyMethod(typeof(ChaControlHooks), nameof(ChaControlHooks.SyncChangePrefix));
            var syncPostfix = new HarmonyMethod(typeof(ChaControlHooks), nameof(ChaControlHooks.SyncChangePostfix));
            var accessoryPostfix = new HarmonyMethod(typeof(ChaControlHooks), nameof(ChaControlHooks.AccessoryStateChangePostfix));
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
                postfix: syncPostfix);

            // ChangeShakeAccessory was added in KK Darkness; non-Darkness KK builds do not have it.
            TryPatch(harmony, chaType, "ChangeShakeAccessory",
                new[] { typeof(int) },
                postfix: accessoryPostfix,
                optional: true);
            TryPatch(harmony, chaType, nameof(ChaControl.ChangeAccessoryParent),
                new[] { typeof(int), typeof(string) },
                postfix: accessoryPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.SetAccessoryState),
                new[] { typeof(int), typeof(bool) },
                postfix: accessoryPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.SetAccessoryStateAll),
                new[] { typeof(bool) },
                postfix: accessoryPostfix);
            TryPatch(harmony, chaType, nameof(ChaControl.SetAccessoryStateCategory),
                new[] { typeof(int), typeof(bool) },
                postfix: accessoryPostfix);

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

        private static void ApplyStudioHooks(Harmony harmony)
        {
            TryPatch(harmony, typeof(OCIChar), nameof(OCIChar.ActiveFK),
                new[] { typeof(OIBoneInfo.BoneGroup), typeof(bool), typeof(bool) },
                postfix: new HarmonyMethod(typeof(StudioHooks), nameof(StudioHooks.ActiveFKPostfix)));
            TryPatch(harmony, typeof(OCIChar), nameof(OCIChar.ActiveKinematicMode),
                new[] { typeof(OICharInfo.KinematicMode), typeof(bool), typeof(bool) },
                postfix: new HarmonyMethod(typeof(StudioHooks), nameof(StudioHooks.ActiveKinematicModePostfix)));
            TryPatch(harmony, typeof(ShortcutKeyCtrl), "Update",
                Type.EmptyTypes,
                prefix: new HarmonyMethod(typeof(StudioHooks), nameof(StudioHooks.ShortcutKeyCtrlUpdatePrefix)));
        }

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

        private static void ReleaseChara(ChaControl cha)
        {
            if (cha == null) return;
            var ctrl = cha.GetComponent<SpcrSkirtCharaController>();
            ctrl?.OnOutfitWillChange(true);
        }

        private static void ScheduleCharaRebuild(ChaControl cha)
        {
            if (cha == null) return;
            var ctrl = cha.GetComponent<SpcrSkirtCharaController>();
            ctrl?.ScheduleRebuild(4);
        }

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

        internal static class ChaControlHooks
        {
            internal static void SyncChangePrefix(ChaControl __instance)
            {
                ReleaseChara(__instance);
            }

            internal static void SyncChangePostfix(ChaControl __instance)
            {
                ScheduleCharaRebuild(__instance);
            }

            internal static void AccessoryStateChangePostfix(ChaControl __instance)
            {
                ScheduleCharaRebuild(__instance);
            }

            internal static void AsyncChangePrefix(ChaControl __instance)
            {
                ReleaseChara(__instance);
            }

            internal static void AsyncChangePostfix(ChaControl __instance, ref IEnumerator __result)
            {
                __result = WrapAsyncRebuild(__result, __instance);
            }
        }

        internal static class StudioHooks
        {
            private struct CharaFkHookSink : ISkirtStudioFkNotificationSink
            {
                private readonly SpcrSkirtCharaController _ctrl;

                public CharaFkHookSink(SpcrSkirtCharaController ctrl)
                {
                    _ctrl = ctrl;
                }

                public void OnStudioSkirtFkChanged(bool active)
                {
                    _ctrl?.OnStudioSkirtFkChanged(active);
                }
            }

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
