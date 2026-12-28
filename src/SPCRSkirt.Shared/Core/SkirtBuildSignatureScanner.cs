using System.Collections.Generic;
using SPCRSkirt.Config;
using UnityEngine;

namespace SPCRSkirt.Core
{
    /// <summary>キャラの階層を走査し、スカートの検出結果を左右する構成の署名を採取する。</summary>
    internal static class SkirtBuildSignatureScanner
    {
        // 署名の採取に使う共有の作業領域。採取のたびに空へ戻し、Unity オブジェクトの参照を残さない。
        private static readonly Dictionary<Transform, int> OwnerRoots = new Dictionary<Transform, int>();
        private static readonly List<ChaAccessoryComponent> Accessories = new List<ChaAccessoryComponent>();
        private static readonly List<SkinnedMeshRenderer> Renderers = new List<SkinnedMeshRenderer>();
        private static readonly List<DynamicBone> DynamicBones = new List<DynamicBone>();

        private const int UnknownOwner = 0;
        private const int NonSlotOwner = -1;

        /// <summary>
        /// 検出の結果を左右する現在の構成を採取する。構築の直後と、予約の実行時に同じ方法で採取して比べる。
        /// 複製ボーンへの張替えや L2 のメッシュ差し替えは SPCR 自身も行うため、SMR のボーン配列とメッシュは含めない。
        /// SPCR が止めた DynamicBone は両方の時点で無効のままなので、有効状態はそのまま使う。
        /// </summary>
        /// <param name="cha">対象キャラ。null の場合は無効な署名を返す。</param>
        /// <param name="config">キャラの設定。</param>
        internal static SkirtBuildSignature Capture(ChaControl cha, SPCRSkirtConfig config)
        {
            var signature = default(SkirtBuildSignature);
            if (cha == null) return signature;
            SkirtBuildSignatureConfig.Add(ref signature, config);

            try
            {
                AddNonSlotRoot(cha.objBody);
                AddNonSlotRoot(cha.objHead);
                if (cha.objHair != null)
                    for (int i = 0; i < cha.objHair.Length; i++) AddNonSlotRoot(cha.objHair[i]);

                AddSlotRoots(ref signature, cha.objClothes);
                AddSlotRoots(ref signature, cha.objAccessory);
                // MoreAccessories の追加スロットなど、標準の配列にないアクセサリも所有者として扱う。
                cha.GetComponentsInChildren(true, Accessories);
                for (int i = 0; i < Accessories.Count; i++)
                    AddSlotRoot(ref signature, Accessories[i].gameObject);

                cha.GetComponentsInChildren(true, Renderers);
                for (int i = 0; i < Renderers.Count; i++)
                {
                    var smr = Renderers[i];
                    int owner = ResolveOwner(smr.transform);
                    if (owner == NonSlotOwner) continue;
                    signature.Add(smr.GetInstanceID());
                    signature.Add(owner);
                    // 所有者が不明な SMR は表示状態に関係なく保護の対象になるため、存在だけを見る。
                    if (owner == UnknownOwner) continue;
                    signature.Add(smr.enabled);
                    signature.Add(smr.gameObject.activeInHierarchy);
                }

                cha.GetComponentsInChildren(true, DynamicBones);
                for (int i = 0; i < DynamicBones.Count; i++)
                {
                    var db = DynamicBones[i];
                    int owner = ResolveOwner(db.transform);
                    if (owner == NonSlotOwner) continue;
                    signature.Add(db.GetInstanceID());
                    signature.Add(owner);
                    signature.Add(db.enabled);
                    signature.Add(db.gameObject.activeInHierarchy);
                    signature.Add(db.m_Root != null ? db.m_Root.GetInstanceID() : 0);
                }
            }
            finally
            {
                OwnerRoots.Clear();
                Accessories.Clear();
                Renderers.Clear();
                DynamicBones.Clear();
            }
            return signature;
        }

        /// <summary>素体・頭・髪のルートを、衣装でもアクセサリでもない階層として登録する。</summary>
        private static void AddNonSlotRoot(GameObject root)
        {
            if (root != null) OwnerRoots[root.transform] = NonSlotOwner;
        }

        /// <summary>スロット配列の全要素を、空の要素も含めて署名へ加える。</summary>
        private static void AddSlotRoots(ref SkirtBuildSignature signature, GameObject[] roots)
        {
            signature.Add(roots != null ? roots.Length : -1);
            for (int i = 0; roots != null && i < roots.Length; i++) AddSlotRoot(ref signature, roots[i]);
        }

        /// <summary>スロットのルートを所有者として登録し、実体・親・表示状態を署名へ加える。</summary>
        private static void AddSlotRoot(ref SkirtBuildSignature signature, GameObject root)
        {
            if (root == null)
            {
                signature.Add(0);
                return;
            }
            int id = root.GetInstanceID();
            var parent = root.transform.parent;
            OwnerRoots[root.transform] = id;
            signature.Add(id);
            signature.Add(parent != null ? parent.GetInstanceID() : 0);
            signature.Add(root.activeInHierarchy);
        }

        /// <summary>親方向へたどり、最も近い登録済みルートの所有者を返す。見つからない場合は不明とする。</summary>
        private static int ResolveOwner(Transform target)
        {
            for (var current = target; current != null; current = current.parent)
            {
                int owner;
                if (OwnerRoots.TryGetValue(current, out owner)) return owner;
            }
            return UnknownOwner;
        }
    }
}
