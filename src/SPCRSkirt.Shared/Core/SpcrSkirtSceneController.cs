using System;
using System.Collections.Generic;
using ExtensibleSaveFormat;
using SPCRSkirt.Config;
using SPCRSkirt.Timeline;
using KKAPI.Studio.SaveLoad;
using KKAPI.Utilities;
using Studio;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// Studio シーンの保存・読込・オブジェクトの複製と削除に合わせて、キャラごとの設定を ExtData へ読み書きする。
    /// 適用できなかった元データは <see cref="SkirtPersistenceGuard.Scene"/> で保護し、無断で上書きしない。
    /// </summary>
    public class SpcrSkirtSceneController : SceneCustomFunctionController
    {
        /// <summary>シーン単位の保護状態。</summary>
        private static readonly SkirtPersistenceGuard.Scene State = new SkirtPersistenceGuard.Scene();

        /// <summary>手動操作を受けて、対象キャラの保護中データを次回保存時に上書きする許可を与える。Studio 以外、またはシーンに該当キャラがいない場合は何もしない。</summary>
        internal static void Authorize(SpcrSkirtCharaController controller, ManualAction action)
        {
            if (!Studio.Studio.IsInstance()) return;
            foreach (var pair in Studio.Studio.Instance.dicObjectCtrl)
            {
                if (pair.Value is OCIChar owner && owner.charInfo != null &&
                    owner.charInfo.GetComponent<SpcrSkirtCharaController>() == controller)
                {
                    State.Authorize(owner, action);
                    return;
                }
            }
        }

        /// <summary>
        /// 有効または変更済みのキャラ設定をシーンの ExtData へ保存する。
        /// 保護中のキャラは、上書きの許可がない限り元データを維持する。元の入力も保存内容もなければ ExtData を消去する。
        /// </summary>
        protected override void OnSceneSave()
        {
            var live = new Dictionary<int, object>();
            var candidates = new Dictionary<int, string>();
            foreach (var pair in Studio.Studio.Instance.dicObjectCtrl)
            {
                if (!(pair.Value is OCIChar owner)) continue;
                live.Add(pair.Key, owner);
                if (owner.charInfo == null) continue;
                var ctrl = owner.charInfo.GetComponent<SpcrSkirtCharaController>();
                if (ctrl != null && (ctrl.Config.Enabled || ctrl.HasModifiedData))
                    candidates.Add(pair.Key, ctrl.Config.ToXml());
            }

            State.Save(live, candidates, (version, fields) =>
            {
                if (!State.HasInput && fields.Count == 0)
                {
                    SetExtendedData(null);
                    return;
                }
                var data = new PluginData { version = version };
                foreach (var pair in fields) data.data.Add(pair.Key, pair.Value);
                SetExtendedData(data);
            });
        }

        /// <summary>
        /// シーンの ExtData を読み込み、外部 Grab ターゲットの dicKey を読込後の番号へ変換して各キャラへ適用する。
        /// 適用できなかった設定は元データのまま保護する。インポート時は、既存キャラの保護状態・Timeline の上書き・未処理の Timeline 操作を消去しない。
        /// </summary>
        protected override void OnSceneLoad(SceneOperationKind operation, ReadOnlyDictionary<int, ObjectCtrlInfo> loadedItems)
        {
            bool import = operation == SceneOperationKind.Import;
            if (!import)
            {
                State.Clear();
                SpcrSkirtCharaController.ClearAllTimelineOverrides();
            }
            SpcrSkirtTimeline.OnSceneChanged(keepOperations: import);
            if (operation == SceneOperationKind.Clear) return;

            var data = GetExtendedData();
            if (data == null) return;
            var mapping = new Dictionary<int, int>();
            if (loadedItems != null)
                foreach (var pair in loadedItems)
                    if (pair.Value?.objectInfo != null && pair.Value.objectInfo.dicKey >= 0)
                        mapping[pair.Key] = pair.Value.objectInfo.dicKey;

            int protectedBefore = State.ProtectedCount;
            int archivedBefore = State.ArchivedInputs;
            State.Read(import, data.version, data.data, mapping, old => loadedItems[old] as OCIChar,
                (owner, cfg) =>
                {
                    var character = (OCIChar)owner;
                    if (character.charInfo == null) return false;
                    var ctrl = character.charInfo.GetComponent<SpcrSkirtCharaController>();
                    if (ctrl == null) return false;
                    try
                    {
                        cfg.RemapExternalGrabTargetKeys((type, oldKey) =>
                        {
                            if (!loadedItems.TryGetValue(oldKey, out var target) || target?.objectInfo == null ||
                                !IsValidExternalGrabTarget(type, target, character.charInfo)) return -1;
                            return target.objectInfo.dicKey;
                        });
                        ctrl.ApplySceneConfig(cfg);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        SpcrSkirtPlugin.Log?.LogWarning($"[SceneLoad] Preserving original: {ex.Message}");
                        return false;
                    }
                });
            if (State.ProtectedCount != protectedBefore || State.ArchivedInputs != archivedBefore)
                SpcrSkirtPlugin.Log?.LogWarning($"[Scene {operation}] Preserved {State.ProtectedCount - protectedBefore} " +
                    $"protected config(s), archived {State.ArchivedInputs - archivedBefore} input(s).");
        }

        /// <summary>
        /// 複製元キャラの設定を複製先へ引き継ぐ。
        /// 複製元に保護中データがあればそれだけを引き継ぎ、なければ設定を複製して外部 Grab ターゲットの dicKey を変換する。
        /// </summary>
        protected override void OnObjectsCopied(ReadOnlyDictionary<int, ObjectCtrlInfo> copiedItems)
        {
            if (copiedItems == null || !Studio.Studio.IsInstance()) return;

            var dic = Studio.Studio.Instance.dicObjectCtrl;
            foreach (var kv in copiedItems)
            {
                if (!(kv.Value is OCIChar dstOci)) continue;
                if (!dic.TryGetValue(kv.Key, out ObjectCtrlInfo srcOciObj)) continue;
                if (!(srcOciObj is OCIChar srcOci)) continue;
                if (State.Copy(srcOci, dstOci)) continue;
                if (srcOci.charInfo == null || dstOci.charInfo == null) continue;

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
            if (objectCtrlInfo != null) State.Delete(objectCtrlInfo);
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
