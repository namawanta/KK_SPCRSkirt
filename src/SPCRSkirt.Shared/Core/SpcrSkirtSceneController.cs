using System;
using System.Collections;
using System.Collections.Generic;
using ExtensibleSaveFormat;
using SPCRSkirt.Config;
using SPCRSkirt.Timeline;
using KKAPI.Studio.SaveLoad;
using KKAPI.Utilities;
using Studio;

namespace SPCRSkirt.Core
{
    public class SpcrSkirtSceneController : SceneCustomFunctionController
    {
        private const string SceneDataKey = "SceneCharConfigs";

        protected override void OnSceneSave()
        {
            var dict = new Dictionary<int, string>();
            foreach (var kv in Studio.Studio.Instance.dicObjectCtrl)
            {
                if (kv.Value is OCIChar ociChar && ociChar.charInfo != null)
                {
                    var ctrl = ociChar.charInfo.GetComponent<SpcrSkirtCharaController>();
                    if (ctrl != null && (ctrl.Config.Enabled || ctrl.HasModifiedData))
                    {
                        dict[kv.Key] = ctrl.Config.ToXml();
                        SpcrSkirtPlugin.Log?.LogInfo($"[SceneSave] obj={kv.Key} {ctrl.GetGrabConfigSummary()}");
                    }
                }
            }

            if (dict.Count == 0)
            {
                SetExtendedData(null);
                return;
            }

            var data = new PluginData { version = 1 };
            data.data[SceneDataKey] = dict;
            SetExtendedData(data);
            SpcrSkirtPlugin.Log?.LogInfo($"[SceneSave] Saved SPCRSkirt configs for {dict.Count} character(s).");
        }

        protected override void OnSceneLoad(SceneOperationKind operation, ReadOnlyDictionary<int, ObjectCtrlInfo> loadedItems)
        {
            SpcrSkirtTimeline.OnSceneChanged();

            if (operation == SceneOperationKind.Clear) return;

            var data = GetExtendedData();
            if (data == null || !data.data.TryGetValue(SceneDataKey, out object raw) || raw == null) return;

            // ExtensibleSaveFormat (MessagePack) deserializes generic dictionaries as Dictionary<object, object>.
            var dict = raw as IDictionary;
            if (dict == null)
            {
                SpcrSkirtPlugin.Log?.LogWarning($"[SceneLoad] Unexpected SceneCharConfigs type: {raw.GetType().FullName}");
                return;
            }

            int restored = 0;
            foreach (DictionaryEntry entry in dict)
            {
                if (entry.Key == null || !(entry.Value is string xml) || string.IsNullOrEmpty(xml)) continue;

                int objId;
                try
                {
                    objId = Convert.ToInt32(entry.Key);
                }
                catch
                {
                    continue;
                }

                if (!loadedItems.TryGetValue(objId, out ObjectCtrlInfo oci)) continue;
                if (oci is OCIChar ociChar && ociChar.charInfo != null)
                {
                    var ctrl = ociChar.charInfo.GetComponent<SpcrSkirtCharaController>();
                    if (ctrl != null)
                    {
                        try
                        {
                            var cfg = SPCRSkirtConfig.FromXml(xml);
                            if (cfg != null)
                            {
                                // D5/Task2.2: ApplySceneConfig 前に外部 Grab ターゲットの dicKey を
                                // Load/Import 後の新 SceneId へリマップする。型不一致・自己参照・欠損は -1/"" クリア。
                                cfg.RemapExternalGrabTargetKeys((grabType, oldKey) =>
                                {
                                    if (!loadedItems.TryGetValue(oldKey, out ObjectCtrlInfo remapOci) || remapOci == null)
                                        return -1;
                                    // 削除/複製途中などで objectInfo が未構築の OCI を掴むと NRE になるためガードする。
                                    if (remapOci.objectInfo == null)
                                        return -1;
                                    if (!IsValidExternalGrabTarget(grabType, remapOci, ociChar.charInfo))
                                        return -1;
                                    return remapOci.objectInfo.dicKey;
                                });

                                ctrl.ApplySceneConfig(cfg);
                                SpcrSkirtPlugin.Log?.LogInfo($"[SceneLoad] obj={objId} {ctrl.GetGrabConfigSummary()}");
                                restored++;
                            }
                        }
                        catch (Exception ex)
                        {
                            SpcrSkirtPlugin.Log?.LogWarning($"Failed to restore scene SPCRSkirtConfig: {ex.Message}");
                        }
                    }
                }
            }

            if (restored > 0)
            {
                SpcrSkirtPlugin.Log?.LogInfo($"[SceneLoad] Restored SPCRSkirt configs for {restored} character(s).");
            }
        }

        protected override void OnObjectsCopied(ReadOnlyDictionary<int, ObjectCtrlInfo> copiedItems)
        {
            if (copiedItems == null || !Studio.Studio.IsInstance()) return;

            var dic = Studio.Studio.Instance.dicObjectCtrl;
            foreach (var kv in copiedItems)
            {
                if (!(kv.Value is OCIChar dstOci) || dstOci.charInfo == null) continue;
                if (!dic.TryGetValue(kv.Key, out ObjectCtrlInfo srcOciObj)) continue;
                if (!(srcOciObj is OCIChar srcOci) || srcOci.charInfo == null) continue;

                var srcCtrl = srcOci.charInfo.GetComponent<SpcrSkirtCharaController>();
                var dstCtrl = dstOci.charInfo.GetComponent<SpcrSkirtCharaController>();
                if (srcCtrl == null || dstCtrl == null) continue;
                if (!(srcCtrl.Config.Enabled || srcCtrl.HasModifiedData)) continue;

                // D1: 複製元 Config を汚染しないよう必ず Clone してからリマップし、複製先へ適用する。
                var cloned = srcCtrl.Config.Clone();
                cloned.RemapExternalGrabTargetKeys((grabType, oldKey) =>
                {
                    // セット複製: 複製元 oldKey に対応する複製先 OCI が copiedItems に入っている。
                    if (copiedItems.TryGetValue(oldKey, out ObjectCtrlInfo copiedTarget) && copiedTarget != null)
                    {
                        if (copiedTarget.objectInfo == null) return -1;
                        if (!IsValidExternalGrabTarget(grabType, copiedTarget, dstOci.charInfo)) return -1;
                        return copiedTarget.objectInfo.dicKey;
                    }

                    // キャラ単体複製: 元の外部対象がシーンに実在し、型整合・非自己参照なら旧 ID を維持（D1 選択 A）。
                    if (!Studio.Studio.IsInstance() ||
                        !Studio.Studio.Instance.dicObjectCtrl.TryGetValue(oldKey, out ObjectCtrlInfo existing) || existing == null)
                        return -1;
                    if (!IsValidExternalGrabTarget(grabType, existing, dstOci.charInfo)) return -1;
                    return oldKey;
                });

                dstCtrl.ApplySceneConfig(cloned);
            }
        }

        /// <summary>
        /// 外部 Grab ターゲットの型整合と自己参照遮断（E7）。
        /// OtherChara* は OCIChar かつ自分自身の手でないこと、StudioItem は OCIItem/OCIFolder/guideObject のいずれか。
        /// </summary>
        private static bool IsValidExternalGrabTarget(SkirtGrabTargetType type, ObjectCtrlInfo oci, ChaControl self)
        {
            if (oci == null) return false;

            if (type == SkirtGrabTargetType.OtherCharaLeftHand ||
                type == SkirtGrabTargetType.OtherCharaRightHand)
            {
                if (!(oci is OCIChar c) || c.charInfo == null || c.charInfo.objBodyBone == null) return false;
                if (self != null && c.charInfo == self) return false;
            }
            else if (type == SkirtGrabTargetType.StudioItem)
            {
                bool hasRoot = (oci is OCIItem item && item.objectItem != null)
                            || (oci is OCIFolder folder && folder.objectItem != null)
                            || (oci.guideObject != null && oci.guideObject.transformTarget != null);
                if (!hasRoot) return false;
            }
            return true;
        }

        /// <summary>
        /// D4/E1: Studio は削除済み dicKey を次回追加時に即再利用するため、削除イベント（[HarmonyPrefix] OCI_OnDelete 相当、
        /// dicKey がまだ有効なタイミング）で該当外部 Grab スロットを即クリアする。Enabled 等の設定は維持。
        /// </summary>
        protected override void OnObjectDeleted(ObjectCtrlInfo objectCtrlInfo)
        {
            if (objectCtrlInfo == null || objectCtrlInfo.objectInfo == null) return;

            int deletedKey = objectCtrlInfo.objectInfo.dicKey;
            if (deletedKey < 0) return;

            foreach (var ctrl in SpcrSkirtCharaController.AllControllers)
            {
                if (ctrl == null || ctrl.Config == null) continue;
                ctrl.Config.ClearExternalGrabTargetsByKey(deletedKey, slotIndex =>
                {
                    ctrl.OnExternalGrabTargetDeleted(slotIndex);
                });
            }
        }
    }
}
