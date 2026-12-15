using System;
using System.Collections;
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
        public static void Apply(Harmony harmony)
        {
            harmony.PatchAll(typeof(ChaControlHooks));
            if (StudioAPI.InsideStudio)
            {
                harmony.PatchAll(typeof(StudioHooks));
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

        private static bool IsSkirtFkEnabled(OCIChar oci)
        {
            if (oci?.oiCharInfo == null || !oci.oiCharInfo.enableFK) return false;
            int skirtIdx = Array.IndexOf(FKCtrl.parts, OIBoneInfo.BoneGroup.Skirt);
            return skirtIdx >= 0 && oci.oiCharInfo.activeFK != null && skirtIdx < oci.oiCharInfo.activeFK.Length && oci.oiCharInfo.activeFK[skirtIdx];
        }

        internal static class ChaControlHooks
        {
            [HarmonyPrefix]
#if KKS
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesTopNoAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesTopPartsNoAsync),
                new[] { typeof(int), typeof(int), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesBotNoAsync),
                new[] { typeof(int), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeAccessoryNoAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(string), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ReloadNoAsync),
                new[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesNoAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesGlovesNoAsync),
                new[] { typeof(int), typeof(bool) })]
#elif KK
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesTop),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesTopParts),
                new[] { typeof(int), typeof(int), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesBot),
                new[] { typeof(int), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothes),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothes),
                new[] { typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesGloves),
                new[] { typeof(int), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeAccessory),
                new[] { typeof(int), typeof(int), typeof(int), typeof(string), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeAccessory),
                new[] { typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.Reload),
                new[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool) })]
#endif
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeCoordinateType),
                new[] { typeof(ChaFileDefine.CoordinateType), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeCoordinateType),
                new[] { typeof(bool) })]
            private static void SyncChangePrefix(ChaControl __instance)
            {
                ReleaseChara(__instance);
            }

            [HarmonyPostfix]
#if KKS
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesTopNoAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesTopPartsNoAsync),
                new[] { typeof(int), typeof(int), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesBotNoAsync),
                new[] { typeof(int), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeAccessoryNoAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(string), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ReloadNoAsync),
                new[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesNoAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesGlovesNoAsync),
                new[] { typeof(int), typeof(bool) })]
#elif KK
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesTop),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesTopParts),
                new[] { typeof(int), typeof(int), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesBot),
                new[] { typeof(int), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothes),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothes),
                new[] { typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesGloves),
                new[] { typeof(int), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeAccessory),
                new[] { typeof(int), typeof(int), typeof(int), typeof(string), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeAccessory),
                new[] { typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.Reload),
                new[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool) })]
#endif
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeCoordinateType),
                new[] { typeof(ChaFileDefine.CoordinateType), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeCoordinateType),
                new[] { typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.SetClothesState),
                new[] { typeof(int), typeof(byte), typeof(bool) })]
            private static void SyncChangePostfix(ChaControl __instance)
            {
                ScheduleCharaRebuild(__instance);
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeShakeAccessory), new[] { typeof(int) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeAccessoryParent), new[] { typeof(int), typeof(string) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.SetAccessoryState), new[] { typeof(int), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.SetAccessoryStateAll), new[] { typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.SetAccessoryStateCategory), new[] { typeof(int), typeof(bool) })]
            private static void AccessoryStateChangePostfix(ChaControl __instance)
            {
                ScheduleCharaRebuild(__instance);
            }

            [HarmonyPrefix]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesAsync),
                new[] { typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesTopAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesTopPartsAsync),
                new[] { typeof(int), typeof(int), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesBotAsync),
                new[] { typeof(int), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesGlovesAsync),
                new[] { typeof(int), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeAccessoryAsync),
                new[] { typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeAccessoryAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(string), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ReloadAsync),
                new[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool) })]
            private static void AsyncChangePrefix(ChaControl __instance)
            {
                ReleaseChara(__instance);
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesAsync),
                new[] { typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesTopAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesTopPartsAsync),
                new[] { typeof(int), typeof(int), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesBotAsync),
                new[] { typeof(int), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeClothesGlovesAsync),
                new[] { typeof(int), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeAccessoryAsync),
                new[] { typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ChangeAccessoryAsync),
                new[] { typeof(int), typeof(int), typeof(int), typeof(string), typeof(bool), typeof(bool) })]
            [HarmonyPatch(typeof(ChaControl), nameof(ChaControl.ReloadAsync),
                new[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool) })]
            private static void AsyncChangePostfix(ChaControl __instance, ref IEnumerator __result)
            {
                __result = WrapAsyncRebuild(__result, __instance);
            }
        }

        internal static class StudioHooks
        {
            [HarmonyPostfix]
            [HarmonyPatch(typeof(OCIChar), nameof(OCIChar.ActiveFK),
                new[] { typeof(OIBoneInfo.BoneGroup), typeof(bool), typeof(bool) })]
            private static void ActiveFKPostfix(OCIChar __instance, OIBoneInfo.BoneGroup _group)
            {
                if ((_group & OIBoneInfo.BoneGroup.Skirt) == 0 || __instance.charInfo == null) return;
                var ctrl = __instance.charInfo.GetComponent<SpcrSkirtCharaController>();
                ctrl?.OnStudioSkirtFkChanged(IsSkirtFkEnabled(__instance));
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(OCIChar), nameof(OCIChar.ActiveKinematicMode),
                new[] { typeof(OICharInfo.KinematicMode), typeof(bool), typeof(bool) })]
            private static void ActiveKinematicModePostfix(OCIChar __instance, OICharInfo.KinematicMode _mode)
            {
                if (_mode != OICharInfo.KinematicMode.FK || __instance.charInfo == null) return;
                var ctrl = __instance.charInfo.GetComponent<SpcrSkirtCharaController>();
                ctrl?.OnStudioSkirtFkChanged(IsSkirtFkEnabled(__instance));
            }

            [HarmonyPrefix]
            [HarmonyPatch(typeof(ShortcutKeyCtrl), "Update")]
            private static bool ShortcutKeyCtrlUpdatePrefix()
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
