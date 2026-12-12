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
                if (srcCtrl != null && dstCtrl != null && (srcCtrl.Config.Enabled || srcCtrl.HasModifiedData))
                {
                    dstCtrl.ApplySceneConfig(srcCtrl.Config);
                }
            }
        }
    }
}
