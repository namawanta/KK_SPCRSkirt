using System;
using System.Collections.Generic;
using SPCRSkirt.Config;
using SPCRSkirt.Deform;
using UnityEngine;

namespace SPCRSkirt.Core
{
    /// <summary>衣装またはアクセサリから検出した、スカート候補スロット 1 件分の情報。UI 表示、分離判定、グループ構築で共有する。</summary>
    public sealed class SkirtSlotInfo
    {
        /// <summary>設定の保存にも使うスロット識別キー（例: "Cloth:1"、"Acc:3"、"Mod:Acc:3:..."）。</summary>
        public string SlotKey;
        /// <summary>UI 用の表示名。</summary>
        public string DisplayName;
        /// <summary>衣装またはアクセサリの品名。取得できない場合は空文字。</summary>
        public string ItemName = string.Empty;
        /// <summary>スロットのルート GameObject。所有者不明の保護用スロットでは null。</summary>
        public GameObject SlotRoot;

        // ---- B1/B2 所有者・Include 保護情報 ----
        /// <summary>最近接境界で決まる所有者。</summary>
        public SkirtSlotOwner Owner = SkirtSlotOwner.Unknown;
        /// <summary>Include 設定により駆動対象から外れているか。</summary>
        public bool ExcludedByInclude;
        /// <summary>ボーンの保護判定だけに使う観測用スロットか。駆動や UI の対象にはしない。</summary>
        public bool IsHiddenProtectionOnly;

        // ---- 2 系統分離モデル（系統 B のみ有意） ----
        /// <summary>スロットの種別（系統 A の共有ボディスカート、または系統 B の独立スロット）。</summary>
        public SkirtSlotKind Kind = SkirtSlotKind.SharedBodySkirt;
        /// <summary>取り付け先の部位分類。</summary>
        public SkirtAttachRegion AttachRegion = SkirtAttachRegion.Unknown;
        /// <summary>チェーンの並び（Ring / OpenSheet など）。</summary>
        public SkirtChainTopology Topology = SkirtChainTopology.Unknown;
        /// <summary>所有する衣装またはアクセサリの番号。不明な場合は -1。</summary>
        public int OwnerSlotIndex = -1;
        /// <summary>チェーンの数。</summary>
        public int ChainCount;
        /// <summary>チェーンの根に、放射方向の広がりがあるか。</summary>
        public bool HasSpread = true;
        /// <summary>元から有効な DynamicBone があるか。SPCR が休止させたものも有効とみなす。</summary>
        public bool DbEnabled = true;
        /// <summary>ユーザーの指定がない場合に、物理の対象から外すか。</summary>
        public bool DefaultExclude;
        /// <summary>既定で除外した理由などを表す診断用の文字列。</summary>
        public string DiagnosticReason = string.Empty;
        /// <summary>スロットを構成する DynamicBone。</summary>
        public readonly List<DynamicBone> SourceDynamicBones = new List<DynamicBone>();
        /// <summary>チェーンの根ボーン。</summary>
        public readonly List<Transform> ChainRoots = new List<Transform>();
        /// <summary>最近接境界の判定により、処理対象として許可した SMR。</summary>
        public readonly List<SkinnedMeshRenderer> PermittedRenderers = new List<SkinnedMeshRenderer>();

        /// <summary>系統 B の独立スロットか。</summary>
        public bool IsIndependent { get { return Kind != SkirtSlotKind.SharedBodySkirt; } }

        /// <summary>
        /// ユーザー設定未指定時の所属先グループ ID（系統 A は常に "skirt"、系統 B は自動振り分け結果に従う）。
        /// </summary>
        public string DefaultGroupId
        {
            get { return DefaultExclude ? string.Empty : PhysicsGroupIds.Default; }
        }

        /// <summary>体側のスカートボーンを参照する SMR（系統 A）。</summary>
        public readonly List<SkinnedMeshRenderer> SkirtRenderers = new List<SkinnedMeshRenderer>();
        /// <summary>SMR が参照する体側のスカートボーン（系統 A）。</summary>
        public readonly HashSet<Transform> ReferencedSkirtBones = new HashSet<Transform>();
        /// <summary>スカートボーンの参照状況を階層深度別にまとめた診断用の文字列。</summary>
        public string WeightProfileSummary = string.Empty;
    }

    /// <summary>
    /// 体側の共用スカートボーンをスロット専用に複製し、SMR の割り当てを複製側へ張り替えるハンドル。
    /// <see cref="Dispose"/> で元の割り当てへ戻し、複製ボーンを破棄する。
    /// </summary>
    public sealed class DetachedSlotHandle : IDisposable
    {
        /// <summary>分離対象のスロットキー。複数スロットをまとめた場合は結合キー。</summary>
        public string SlotKey { get; private set; }
        /// <summary>複製したチェーンの根ボーン。</summary>
        public List<Transform> ChainRoots { get; } = new List<Transform>();
        /// <summary>割り当てを張り替えた SMR。</summary>
        public List<SkinnedMeshRenderer> Renderers { get; } = new List<SkinnedMeshRenderer>();

        private readonly Dictionary<Transform, Transform> _origToClone = new Dictionary<Transform, Transform>();
        private readonly Dictionary<Transform, Transform> _cloneToOrig = new Dictionary<Transform, Transform>();
        private readonly SkirtDetachedTransaction<GameObject, SkinnedMeshRenderer, Transform> _transaction =
            new SkirtDetachedTransaction<GameObject, SkinnedMeshRenderer, Transform>();
        private bool _temporarilyRestored;

        /// <summary>元のボーンから複製ボーンへの対応表。</summary>
        internal Dictionary<Transform, Transform> OrigToClone => _origToClone;

        /// <summary>元のボーンに対応する複製ボーンを取得する。複製が破棄済みの場合は false。</summary>
        public bool TryGetClonedBone(Transform original, out Transform cloned)
        {
            cloned = null;
            return original != null && _origToClone.TryGetValue(original, out cloned) && cloned != null;
        }

        /// <summary>複製ボーンに対応する元のボーンを取得する。元のボーンが破棄済みの場合は false。</summary>
        public bool TryGetOriginalBone(Transform cloned, out Transform original)
        {
            original = null;
            return cloned != null && _cloneToOrig.TryGetValue(cloned, out original) && original != null;
        }

        /// <summary>複数スロットの SMR と参照ボーンを 1 つにまとめ、共通の複製ボーンへ分離する。</summary>
        /// <param name="combinedKey">結合後のスロットキー。</param>
        /// <param name="slots">まとめるスロット。</param>
        /// <param name="originalSkirtTop"><see cref="Create"/> へそのまま渡す、元のスカート最上位ボーン。</param>
        /// <param name="minCloneDepth">根を 0 として、最低限複製する深度。0 以下なら追加しない。</param>
        /// <returns>分離したハンドル。安全に分離できない場合は null。</returns>
        public static DetachedSlotHandle CreateCombined(
            string combinedKey,
            List<SkirtSlotInfo> slots,
            Transform originalSkirtTop,
            int minCloneDepth = 0)
        {
            if (slots == null || slots.Count == 0) return null;
            var synthetic = new SkirtSlotInfo { SlotKey = combinedKey };
            for (int i = 0; i < slots.Count; i++)
            {
                var s = slots[i];
                if (s == null) continue;
                for (int r = 0; r < s.SkirtRenderers.Count; r++)
                {
                    if (s.SkirtRenderers[r] != null && !synthetic.SkirtRenderers.Contains(s.SkirtRenderers[r]))
                        synthetic.SkirtRenderers.Add(s.SkirtRenderers[r]);
                }
                foreach (var b in s.ReferencedSkirtBones)
                {
                    if (b != null) synthetic.ReferencedSkirtBones.Add(b);
                }
            }
            return Create(synthetic, originalSkirtTop, minCloneDepth);
        }

        /// <summary>
        /// スロットが参照するスカートボーンを複製し、対象 SMR をすべて複製側へ張り替える。
        /// 1 枚でも張り替えられない場合は、すべて元に戻して null を返す。
        /// </summary>
        /// <param name="slot">分離するスロット。</param>
        /// <param name="originalSkirtTop">元のスカート最上位ボーン（現在の処理では未使用）。</param>
        /// <param name="minCloneDepth">根を 0 として、最低限複製する深度。0 以下なら追加しない。</param>
        /// <returns>分離したハンドル。対象がない場合や、安全に分離できない場合は null。</returns>
        public static DetachedSlotHandle Create(
            SkirtSlotInfo slot,
            Transform originalSkirtTop,
            int minCloneDepth = 0)
        {
            if (slot == null) return null;
            if (slot.SkirtRenderers.Count == 0 || slot.ReferencedSkirtBones.Count == 0) return null;

            // 要求された SMR を重複なく集め、決定論的な階層順に並べる。
            var requestedRenderers = new List<SkinnedMeshRenderer>(slot.SkirtRenderers.Count);
            var seenSmrs = new HashSet<SkinnedMeshRenderer>();
            for (int r = 0; r < slot.SkirtRenderers.Count; r++)
            {
                var smr = slot.SkirtRenderers[r];
                if (smr != null && seenSmrs.Add(smr)) requestedRenderers.Add(smr);
            }
            if (requestedRenderers.Count == 0) return null;
            SkirtDetectionMergeLogic.SortByOrderKey(requestedRenderers, SkirtDetector.BuildComponentOrderKey);

            // ポーズ中や動作中に複製しても Rest 姿勢を復元できるよう、スロットの SMR からバインド姿勢を集める。
            var bindPoses = new Dictionary<Transform, Matrix4x4>();
            for (int r = 0; r < requestedRenderers.Count; r++)
            {
                SkirtSmrSnapshot.CollectPose(requestedRenderers[r], bindPoses);
            }

            // 必要な cf_j_sk_* / cm_j_sk_* ボーン（参照されたボーンと、その祖先のスカートボーン）をすべて集める。
            var needed = new HashSet<Transform>();
            var chainRootSet = new HashSet<Transform>();
            var chainRoots = new List<Transform>();

            foreach (var bone in slot.ReferencedSkirtBones)
            {
                var cur = bone;
                while (cur != null && SkirtSlotScanner.IsBodySkirtBoneName(cur.name))
                {
                    needed.Add(cur);
                    if (cur.parent == null || !SkirtSlotScanner.IsBodySkirtBoneName(cur.parent.name))
                    {
                        if (chainRootSet.Add(cur))
                        {
                            chainRoots.Add(cur);
                        }
                        break;
                    }
                    cur = cur.parent;
                }
            }

            if (chainRoots.Count == 0) return null;

            // SPCR の末端ボーンが回転できるよう、needed の各末端に直下の子（先端ボーン）を 1 段だけ加える。
            var extraTips = new List<Transform>();
            foreach (var b in needed)
            {
                bool hasNeededChild = false;
                for (int c = 0; c < b.childCount; c++)
                {
                    if (needed.Contains(b.GetChild(c)))
                    {
                        hasNeededChild = true;
                        break;
                    }
                }
                if (!hasNeededChild)
                {
                    for (int c = 0; c < b.childCount; c++)
                    {
                        var ch = b.GetChild(c);
                        if (ch != null && SkirtSlotScanner.IsBodySkirtBoneName(ch.name))
                        {
                            extraTips.Add(ch);
                        }
                    }
                }
            }
            for (int i = 0; i < extraTips.Count; i++)
            {
                needed.Add(extraTips[i]);
            }

            if (minCloneDepth > 0)
            {
                for (int i = 0; i < chainRoots.Count; i++)
                {
                    AddNeededSkirtDescendantsUpToDepth(chainRoots[i], 0, minCloneDepth, needed);
                }
            }

            // チェーンの根を、階層全体の sibling index パスで決定論的に並べる。
            SkirtDetectionMergeLogic.SortByOrderKey(chainRoots, SkirtDetector.BuildTransformOrderKey);

            string sanitizedKey = (slot.SlotKey ?? "slot").Replace(':', '_');
            var handle = new DetachedSlotHandle { SlotKey = slot.SlotKey };
            bool committed = false;

            try
            {
                for (int i = 0; i < chainRoots.Count; i++)
                {
                    var origRoot = chainRoots[i];
                    if (origRoot == null) continue;

                    string cloneRootName = $"spcr_sk_{sanitizedKey}_{origRoot.name}";
                    var rootGo = new GameObject(cloneRootName);
                    // R04: 初期化・SetParent より前に解放一覧へ登録する。
                    handle._transaction.RegisterRootBeforeInit(rootGo);

                    var cloneRootTr = rootGo.transform;
                    cloneRootTr.SetParent(origRoot.parent, false);
                    CopyChainRootLocalTransform(origRoot, cloneRootTr, bindPoses);

                    handle.ChainRoots.Add(cloneRootTr);
                    handle._origToClone[origRoot] = cloneRootTr;
                    handle._cloneToOrig[cloneRootTr] = origRoot;

                    CloneHierarchyRecursive(origRoot, cloneRootTr, sanitizedKey, needed, bindPoses, handle._origToClone, handle._cloneToOrig);
                }

                for (int r = 0; r < requestedRenderers.Count; r++)
                {
                    var smr = requestedRenderers[r];
                    if (smr == null) return null;
                    var origBones = smr.bones;
                    if (origBones == null || origBones.Length == 0) return null;

                    var originalCopy = (Transform[])origBones.Clone();
                    var detachedBones = (Transform[])origBones.Clone();
                    bool reboundAny = false;
                    for (int i = 0; i < detachedBones.Length; i++)
                    {
                        var b = detachedBones[i];
                        if (b != null && handle._origToClone.TryGetValue(b, out var cloned))
                        {
                            detachedBones[i] = cloned;
                            reboundAny = true;
                        }
                    }

                    // B2 / R04: 要求 SMR の 1 枚でも張替え不能なら安全に分離できないため全体ロールバック。
                    if (!reboundAny) return null;

                    // R04: smr.bones 代入より前に復元記録を確保し、代入後の読戻し一致も検証する。
                    bool boundOk = handle._transaction.BindSmrWithPreSnapshot(
                        smr,
                        originalCopy,
                        detachedBones,
                        (targetSmr, bonesArr) => targetSmr.bones = bonesArr,
                        targetSmr => targetSmr.bones);
                    if (!boundOk) return null;

                    handle.Renderers.Add(smr);
                }

                if (handle.Renderers.Count != requestedRenderers.Count || handle.Renderers.Count == 0)
                {
                    return null;
                }

                committed = true;
                return handle;
            }
            finally
            {
                if (!committed)
                {
                    handle.Dispose();
                }
            }
        }

        /// <summary>SMR のボーン割り当てを、元のボーンと複製ボーンの間で一時的に切り替える（FK 休止/復帰用）。</summary>
        /// <param name="restored">true で元のボーン、false で複製ボーンを割り当てる。</param>
        public void SetTemporarilyRestored(bool restored)
        {
            if (_transaction.IsDisposed || _temporarilyRestored == restored) return;
            _temporarilyRestored = restored;
            var snaps = _transaction.Snapshots;
            for (int i = 0; i < snaps.Count; i++)
            {
                var snap = snaps[i];
                if (snap == null || snap.Renderer == null) continue;
                snap.Renderer.bones = restored ? snap.OriginalBones : snap.DetachedBones;
            }
        }

        /// <summary>SMR の割り当てを元のボーンへ戻し、複製ボーンを破棄する。途中の失敗は警告ログに残して続行する。繰り返し呼んでも安全。</summary>
        public void Dispose()
        {
            if (_transaction.IsDisposed) return;

            _transaction.DisposeResilient(
                smr => smr != null,
                (smr, origBones) => smr.bones = origBones,
                rootGo => rootGo != null,
                rootGo => UnityEngine.Object.Destroy(rootGo));

            var failures = _transaction.DisposeFailures;
            for (int i = 0; i < failures.Count; i++)
            {
                var f = failures[i];
                SpcrSkirtPlugin.Log?.LogWarning(
                    $"[DetachedSlotHandle] Dispose failure on '{SlotKey}' {f.TargetKind}[{f.Index}]: {f.Error?.Message}");
            }

            Renderers.Clear();
            ChainRoots.Clear();
            _origToClone.Clear();
            _cloneToOrig.Clear();
        }

        /// <summary>指定した深度までのスカートボーンを、参照の有無にかかわらず複製対象へ加える。</summary>
        private static void AddNeededSkirtDescendantsUpToDepth(
            Transform bone,
            int depth,
            int maxDepth,
            HashSet<Transform> needed)
        {
            if (bone == null || !SkirtSlotScanner.IsBodySkirtBoneName(bone.name)) return;
            needed.Add(bone);
            if (depth >= maxDepth) return;
            for (int i = 0; i < bone.childCount; i++)
            {
                AddNeededSkirtDescendantsUpToDepth(bone.GetChild(i), depth + 1, maxDepth, needed);
            }
        }

        /// <summary>複製対象の子ボーンを再帰的に複製し、元と複製の対応表へ登録する。</summary>
        private static void CloneHierarchyRecursive(
            Transform origParent,
            Transform cloneParent,
            string sanitizedKey,
            HashSet<Transform> needed,
            Dictionary<Transform, Matrix4x4> bindPoses,
            Dictionary<Transform, Transform> origToClone,
            Dictionary<Transform, Transform> cloneToOrig)
        {
            for (int i = 0; i < origParent.childCount; i++)
            {
                var origChild = origParent.GetChild(i);
                if (!needed.Contains(origChild)) continue;

                string cloneName = $"spcr_sk_{sanitizedKey}_{origChild.name}";
                // P2-08: 生成直後から親付け成立まで局所所有し、途中例外で未登録かつ親なしの孤児を即時破棄する。
                var go = SkirtDetectionMergeLogic.CreateChildWithLocalOwnership(
                    () => new GameObject(cloneName),
                    node => node.transform.SetParent(cloneParent, false),
                    node => UnityEngine.Object.Destroy(node));
                var cloneTr = go.transform;
                CopyChildLocalTransform(origChild, cloneTr, bindPoses);

                origToClone[origChild] = cloneTr;
                cloneToOrig[cloneTr] = origChild;
                CloneHierarchyRecursive(origChild, cloneTr, sanitizedKey, needed, bindPoses, origToClone, cloneToOrig);
            }
        }

        /// <summary>
        /// チェーンの根の初期ローカル姿勢を複製へ設定する。
        /// バインド姿勢、中間の親をまたいだ祖先のバインド姿勢、標準階層での既定姿勢の順に試し、どれも使えなければ現在の姿勢を写す。
        /// </summary>
        private static void CopyChainRootLocalTransform(
            Transform origRoot,
            Transform dst,
            Dictionary<Transform, Matrix4x4> bindPoses)
        {
            if (TryGetBindPoseLocal(origRoot, bindPoses, out var pos, out var rot, out var scale))
            {
                dst.localPosition = pos;
                dst.localRotation = rot;
                dst.localScale = scale;
                return;
            }

            // 中間のダミー親（例: cf_d_sk_XX_00 -> cf_d_sk_top -> cf_j_waist02）をさかのぼり、バインド姿勢を持つ祖先を探す。
            if (bindPoses.TryGetValue(origRoot, out var childBind) && IsInvertible(childBind))
            {
                Matrix4x4 intermediateMat = Matrix4x4.identity;
                Transform anc = origRoot.parent;
                for (int hops = 0; hops < 4 && anc != null; hops++)
                {
                    if (bindPoses.TryGetValue(anc, out var ancBind) && IsInvertible(ancBind) && IsInvertible(intermediateMat))
                    {
                        Matrix4x4 localMat = intermediateMat.inverse * (ancBind * childBind.inverse);
                        if (TryDecomposeTRS(localMat, out pos, out rot, out scale))
                        {
                            dst.localPosition = pos;
                            dst.localRotation = rot;
                            dst.localScale = scale;
                            return;
                        }
                    }

                    intermediateMat = Matrix4x4.TRS(anc.localPosition, anc.localRotation, anc.localScale) * intermediateMat;
                    anc = anc.parent;
                }
            }

            // KKS の標準 Rest 姿勢では、cf_d_sk_XX_00 の下にある cf_j_sk_XX_00 は単位姿勢になる。
            if (origRoot.parent != null &&
                (origRoot.parent.name.StartsWith("cf_d_sk_", StringComparison.Ordinal) ||
                 origRoot.parent.name.StartsWith("cm_d_sk_", StringComparison.Ordinal)))
            {
                dst.localPosition = Vector3.zero;
                dst.localRotation = Quaternion.identity;
                dst.localScale = Vector3.one;
                return;
            }

            dst.localPosition = origRoot.localPosition;
            dst.localRotation = origRoot.localRotation;
            dst.localScale = origRoot.localScale;
        }

        /// <summary>子ボーンの初期ローカル姿勢を複製へ設定する。バインド姿勢を使えない場合は、現在の姿勢を写す。</summary>
        private static void CopyChildLocalTransform(
            Transform orig,
            Transform dst,
            Dictionary<Transform, Matrix4x4> bindPoses)
        {
            if (TryGetBindPoseLocal(orig, bindPoses, out var pos, out var rot, out var scale))
            {
                dst.localPosition = pos;
                dst.localRotation = rot;
                dst.localScale = scale;
            }
            else
            {
                dst.localPosition = orig.localPosition;
                dst.localRotation = orig.localRotation;
                dst.localScale = orig.localScale;
            }
        }

        /// <summary>ボーンと親のバインド行列から、親に対する初期ローカル姿勢を求める。どちらかがない、または逆行列を求められない場合は false。</summary>
        internal static bool TryGetBindPoseLocal(
            Transform orig,
            Dictionary<Transform, Matrix4x4> bindPoses,
            out Vector3 pos,
            out Quaternion rot,
            out Vector3 scale)
        {
            pos = Vector3.zero;
            rot = Quaternion.identity;
            scale = Vector3.one;

            if (orig == null || orig.parent == null) return false;
            if (!bindPoses.TryGetValue(orig, out var childBind)) return false;
            if (!bindPoses.TryGetValue(orig.parent, out var parentBind)) return false;
            if (!IsInvertible(childBind) || !IsInvertible(parentBind)) return false;

            Matrix4x4 localMat = parentBind * childBind.inverse;
            return TryDecomposeTRS(localMat, out pos, out rot, out scale);
        }

        /// <summary>ローカル行列を位置・回転・スケールへ分解する。いずれかの軸の長さがほぼ 0 なら false。</summary>
        private static bool TryDecomposeTRS(
            Matrix4x4 localMat,
            out Vector3 pos,
            out Quaternion rot,
            out Vector3 scale)
        {
            pos = Vector3.zero;
            rot = Quaternion.identity;
            scale = Vector3.one;

            Vector3 c0 = localMat.GetColumn(0);
            Vector3 c1 = localMat.GetColumn(1);
            Vector3 c2 = localMat.GetColumn(2);

            float sx = c0.magnitude;
            float sy = c1.magnitude;
            float sz = c2.magnitude;
            if (sx < 1e-5f || sy < 1e-5f || sz < 1e-5f) return false;

            Vector3 forward = c2 / sz;
            Vector3 up = c1 / sy;
            if (forward.sqrMagnitude < 1e-6f || up.sqrMagnitude < 1e-6f) return false;

            pos = localMat.GetColumn(3);
            scale = new Vector3(sx, sy, sz);
            rot = Quaternion.LookRotation(forward, up);
            return true;
        }

        /// <summary>安全に逆行列を求められる行列か。</summary>
        private static bool IsInvertible(Matrix4x4 m)
        {
            float det = m.determinant;
            if (float.IsNaN(det) || float.IsInfinity(det) || Mathf.Abs(det) < 1e-8f)
                return false;

            return m.GetColumn(0).sqrMagnitude > 1e-10f
                && m.GetColumn(1).sqrMagnitude > 1e-10f
                && m.GetColumn(2).sqrMagnitude > 1e-10f;
        }
    }

    /// <summary>系統 A（体側の共用スカートボーンを参照するスロット）を走査し、駆動対象と保護観測対象に分けて収集する。</summary>
    public static class SkirtSlotScanner
    {
        /// <summary>Include 設定を適用せずに全スロットを走査し、表示中の対象スロットを返す。</summary>
        public static List<SkirtSlotInfo> ScanSkirtSlots(ChaControl chaControl)
        {
            var permitted = new List<SkirtSlotInfo>();
            var observedProtected = new List<SkirtSlotInfo>();
            var boundaryMap = SkirtDetector.BuildSlotBoundaryMap(chaControl);
            ScanSkirtSlots(chaControl, null, boundaryMap, permitted, observedProtected);
            return permitted;
        }

        /// <summary>
        /// 全衣装・アクセサリを走査し、Include 設定に応じて駆動対象と保護観測対象へ振り分ける。
        /// 所有者を特定できない SMR が使うスカートボーンも、保護観測対象に加える。
        /// </summary>
        /// <param name="chaControl">対象キャラ。</param>
        /// <param name="config">キャラ共通の設定。null の場合は全スロットを Include ON とみなす。</param>
        /// <param name="boundaryMap">最近接スロット境界マップ。</param>
        /// <param name="permittedOutput">駆動対象スロットの出力先。</param>
        /// <param name="observedProtectedOutput">保護のためだけに観測するスロットの出力先。</param>
        public static void ScanSkirtSlots(
            ChaControl chaControl,
            SPCRSkirtConfig config,
            SkirtSlotBoundaryMap<Transform> boundaryMap,
            List<SkirtSlotInfo> permittedOutput,
            List<SkirtSlotInfo> observedProtectedOutput)
        {
            if (chaControl == null) return;
            var includeFlags = config != null
                ? new SkirtIncludeFlags(config.IncludeTopClothes, config.IncludeBotClothes, config.IncludeAccessorySkirts)
                : SkirtIncludeFlags.AllIncluded;

            if (chaControl.objClothes != null)
            {
                for (int i = 0; i < chaControl.objClothes.Length; i++)
                {
                    var go = chaControl.objClothes[i];
                    if (go == null) continue;
                    var owner = new SkirtSlotOwner(SkirtSlotOwnerKind.Cloth, i);
                    string slotKey = $"Cloth:{i}";
                    string kindName = Enum.IsDefined(typeof(ChaFileDefine.ClothesKind), i)
                        ? ((ChaFileDefine.ClothesKind)i).ToString()
                        : $"Cloth{i}";
                    ScanSingleSharedSlot(
                        chaControl, config, includeFlags, boundaryMap,
                        go, owner, slotKey, kindName,
                        isCloth: true,
                        permittedOutput: permittedOutput,
                        observedProtectedOutput: observedProtectedOutput);
                }
            }

            if (chaControl.objAccessory != null)
            {
                for (int i = 0; i < chaControl.objAccessory.Length; i++)
                {
                    var go = chaControl.objAccessory[i];
                    if (go == null) continue;
                    var owner = new SkirtSlotOwner(SkirtSlotOwnerKind.Accessory, i);
                    string slotKey = $"Acc:{i}";
                    ScanSingleSharedSlot(
                        chaControl, config, includeFlags, boundaryMap,
                        go, owner, slotKey, $"Acc #{i:00}",
                        isCloth: false,
                        permittedOutput: permittedOutput,
                        observedProtectedOutput: observedProtectedOutput);
                }
            }

            // B1 / B2: 所有者不明・重複境界に属する SMR が体側 sk_* を実際にウェイト参照している場合も保護観測へ加える。
            // 素体（objBody）・顔（objHead）・髪（objHair）配下は非スロット階層として除外する。
            if (observedProtectedOutput != null && boundaryMap != null)
            {
                var nonSlotRoots = SkirtDetector.CollectHairTransforms(chaControl);
                if (chaControl.objBody != null) nonSlotRoots.Add(chaControl.objBody.transform);
                if (chaControl.objHead != null) nonSlotRoots.Add(chaControl.objHead.transform);

                var allSmrs = chaControl.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                if (allSmrs != null && allSmrs.Length > 0)
                {
                    SkirtSlotInfo unknownProtected = null;
                    for (int r = 0; r < allSmrs.Length; r++)
                    {
                        var smr = allSmrs[r];
                        if (smr == null) continue;
                        var resolved = boundaryMap.ResolveNearestOwner(smr.transform, t => t != null ? t.parent : null);
                        if (resolved.IsValid) continue;

                        bool isExcludedNonSlot = SkirtDetector.IsUnderAnyRoot(smr.transform, nonSlotRoots);
                        CollectReferencedSkirtBonesFromSmr(
                            smr,
                            isExcludedNonSlot,
                            requireDepthOneOrMore: false,
                            ref unknownProtected,
                            "Unknown:Protected",
                            "Unknown",
                            null,
                            SkirtSlotOwner.Unknown,
                            excludedByInclude: true,
                            isHiddenProtectionOnly: true);
                    }
                    if (unknownProtected != null && unknownProtected.ReferencedSkirtBones.Count > 0)
                    {
                        observedProtectedOutput.Add(unknownProtected);
                    }
                }
            }
        }

        /// <summary>
        /// 1 スロットを調べ、表示中かつ Include ON なら駆動対象、Include OFF なら保護観測対象へ加える。
        /// Include OFF または明示的に未所属のスロットは、非表示の SMR や根だけの参照まで含めて保護ボーンを集める。
        /// </summary>
        private static void ScanSingleSharedSlot(
            ChaControl chaControl,
            SPCRSkirtConfig config,
            SkirtIncludeFlags includeFlags,
            SkirtSlotBoundaryMap<Transform> boundaryMap,
            GameObject go,
            SkirtSlotOwner owner,
            string slotKey,
            string label,
            bool isCloth,
            List<SkirtSlotInfo> permittedOutput,
            List<SkirtSlotInfo> observedProtectedOutput)
        {
            bool isIncluded = includeFlags.IsOwnerIncluded(owner);
            bool isExplicitlyUnassigned = false;
            if (config != null)
            {
                var assign = config.FindSlotAssignment(slotKey);
                if (assign != null && string.IsNullOrEmpty(assign.GroupId))
                    isExplicitlyUnassigned = true;
            }
            bool isOffSlot = !isIncluded || isExplicitlyUnassigned;

            SkirtSlotInfo activeInfo = null;
            if (go.activeInHierarchy)
            {
                activeInfo = InspectSlot(slotKey, label, go, owner, boundaryMap, includeInactiveRenderers: false, requireDepthOneOrMore: true);
                if (activeInfo != null)
                {
                    activeInfo.Owner = owner;
                    activeInfo.OwnerSlotIndex = owner.Index;
                    activeInfo.ExcludedByInclude = !isIncluded;
                    activeInfo.ItemName = isCloth
                        ? ResolveClothItemName(chaControl, owner.Index)
                        : ResolveAccessoryItemName(chaControl, owner.Index);
                    activeInfo.PermittedRenderers.AddRange(activeInfo.SkirtRenderers);

                    if (isIncluded)
                    {
                        if (permittedOutput != null) permittedOutput.Add(activeInfo);
                    }
                    else
                    {
                        if (observedProtectedOutput != null) observedProtectedOutput.Add(activeInfo);
                    }
                }
            }

            // B2: OFF スロット（Include OFF または明示未所属）は、非表示や depth=0 参照でも保護観測を行う。
            // 描画・UI 対象（permittedOutput）には混ぜない。
            if (isOffSlot && observedProtectedOutput != null)
            {
                var hiddenInfo = InspectSlot(slotKey, label, go, owner, boundaryMap, includeInactiveRenderers: true, requireDepthOneOrMore: false);
                if (hiddenInfo != null && hiddenInfo.ReferencedSkirtBones.Count > 0)
                {
                    if (activeInfo != null && !isIncluded)
                    {
                        // 既に observedProtectedOutput へ入っている visible Include-OFF 情報へ追加の保護骨を統合。
                        foreach (var b in hiddenInfo.ReferencedSkirtBones)
                            activeInfo.ReferencedSkirtBones.Add(b);
                    }
                    else
                    {
                        hiddenInfo.Owner = owner;
                        hiddenInfo.OwnerSlotIndex = owner.Index;
                        hiddenInfo.ExcludedByInclude = !isIncluded;
                        hiddenInfo.IsHiddenProtectionOnly = true;
                        observedProtectedOutput.Add(hiddenInfo);
                    }
                }
            }
        }

        /// <summary>衣装スロットの品名を返す。取得できない場合は空文字。</summary>
        public static string ResolveClothItemName(ChaControl chaControl, int slotIdx)
        {
            if (chaControl == null || slotIdx < 0) return string.Empty;
            try
            {
                var infos = chaControl.infoClothes;
                if (infos != null && slotIdx < infos.Length && infos[slotIdx] != null)
                {
                    return infos[slotIdx].Name ?? string.Empty;
                }
            }
            catch (Exception)
            {
            }
            return string.Empty;
        }

        /// <summary>アクセサリスロットの品名を返す。ロード済みの情報を優先し、なければコーディネート情報からリストを引く。取得できない場合は空文字。</summary>
        public static string ResolveAccessoryItemName(ChaControl chaControl, int slotIdx)
        {
            if (chaControl == null || slotIdx < 0) return string.Empty;
            try
            {
                var infos = chaControl.infoAccessory;
                if (infos != null && slotIdx < infos.Length && infos[slotIdx] != null)
                {
                    string name = infos[slotIdx].Name;
                    if (!string.IsNullOrEmpty(name)) return name;
                }
            }
            catch (Exception)
            {
            }

            try
            {
                ChaFileAccessory.PartsInfo parts = null;
                var nowParts = chaControl.nowCoordinate != null && chaControl.nowCoordinate.accessory != null
                    ? chaControl.nowCoordinate.accessory.parts
                    : null;
                if (nowParts != null && slotIdx < nowParts.Length)
                {
                    parts = nowParts[slotIdx];
                }
                else if (KKAPI.Maker.MakerAPI.InsideAndLoaded && KKAPI.Maker.MakerAPI.GetCharacterControl() == chaControl)
                {
#pragma warning disable CS0612
                    parts = KKAPI.Maker.AccessoriesApi.GetPartsInfo(slotIdx);
#pragma warning restore CS0612
                }

                if (parts != null && chaControl.lstCtrl != null)
                {
                    var listInfo = chaControl.lstCtrl.GetListInfo((ChaListDefine.CategoryNo)parts.type, parts.id);
                    if (listInfo != null && !string.IsNullOrEmpty(listInfo.Name))
                    {
                        return listInfo.Name;
                    }
                }
            }
            catch (Exception)
            {
            }

            return string.Empty;
        }

        /// <summary>スロット配下の SMR を調べ、参照するスカートボーンと診断用のウェイト集計をまとめる。該当する SMR がなければ null。</summary>
        /// <param name="slotKey">スロットキー。</param>
        /// <param name="label">表示名に使うスロット名。</param>
        /// <param name="slotRoot">スロットのルート GameObject。</param>
        /// <param name="expectedOwner">このスロットの所有者。最近接境界の所有者が異なる SMR は除外する。</param>
        /// <param name="boundaryMap">最近接スロット境界マップ。</param>
        /// <param name="includeInactiveRenderers">非表示や無効の SMR も調べるか。</param>
        /// <param name="requireDepthOneOrMore">true の場合は、根より下のスカートボーンを参照する SMR だけを採用し、0.05 未満のウェイトは参照とみなさない。</param>
        private static SkirtSlotInfo InspectSlot(
            string slotKey,
            string label,
            GameObject slotRoot,
            SkirtSlotOwner expectedOwner,
            SkirtSlotBoundaryMap<Transform> boundaryMap,
            bool includeInactiveRenderers,
            bool requireDepthOneOrMore)
        {
            var renderers = slotRoot.GetComponentsInChildren<SkinnedMeshRenderer>(includeInactiveRenderers);
            if (renderers == null || renderers.Length == 0) return null;

            SkirtSlotInfo info = null;
            string firstRendererName = null;
            int[] depthCounts = new int[6];
            var weakSkirtBones = new HashSet<Transform>();
            bool anyReadable = false;
            bool anyUnreadable = false;

            for (int r = 0; r < renderers.Length; r++)
            {
                var smr = renderers[r];
                if (smr == null) continue;
                if (!includeInactiveRenderers && !smr.enabled) continue;
                // B1: 入れ子スロット（ON 衣装配下の OFF アクセサリ等）の SMR は最近接境界で除外する。
                if (boundaryMap != null && expectedOwner.IsValid)
                {
                    var smrOwner = boundaryMap.ResolveNearestOwner(smr.transform, t => t != null ? t.parent : null);
                    if (smrOwner != expectedOwner) continue;
                }
                if (!SkirtSmrSnapshot.TryReadDepth(smr, out var bones, out var weights)) continue;
                var candidateBones = new List<Transform>();
                if (weights != null)
                {
                    anyReadable = true;
                    var used = new bool[bones.Length];
                    var weakUsed = new bool[bones.Length];
                    for (int v = 0; v < weights.Length; v++)
                    {
                        BoneWeight bw = weights[v];
                        if ((uint)bw.boneIndex0 < (uint)used.Length)
                        {
                            if (bw.weight0 >= 0.05f) used[bw.boneIndex0] = true;
                            else if (bw.weight0 > 0f) weakUsed[bw.boneIndex0] = true;
                        }
                        if ((uint)bw.boneIndex1 < (uint)used.Length)
                        {
                            if (bw.weight1 >= 0.05f) used[bw.boneIndex1] = true;
                            else if (bw.weight1 > 0f) weakUsed[bw.boneIndex1] = true;
                        }
                        if ((uint)bw.boneIndex2 < (uint)used.Length)
                        {
                            if (bw.weight2 >= 0.05f) used[bw.boneIndex2] = true;
                            else if (bw.weight2 > 0f) weakUsed[bw.boneIndex2] = true;
                        }
                        if ((uint)bw.boneIndex3 < (uint)used.Length)
                        {
                            if (bw.weight3 >= 0.05f) used[bw.boneIndex3] = true;
                            else if (bw.weight3 > 0f) weakUsed[bw.boneIndex3] = true;
                        }
                    }
                    for (int b = 0; b < bones.Length; b++)
                    {
                        if (bones[b] == null || !IsBodySkirtBoneName(bones[b].name)) continue;
                        if (used[b])
                        {
                            candidateBones.Add(bones[b]);
                        }
                        else if (weakUsed[b])
                        {
                            weakSkirtBones.Add(bones[b]);
                            if (!requireDepthOneOrMore) candidateBones.Add(bones[b]);
                        }
                    }
                }
                else
                {
                    anyUnreadable = true;
                    for (int b = 0; b < bones.Length; b++)
                    {
                        if (bones[b] != null && IsBodySkirtBoneName(bones[b].name))
                            candidateBones.Add(bones[b]);
                    }
                }

                if (candidateBones.Count == 0) continue;

                if (requireDepthOneOrMore)
                {
                    bool hasDepthOneOrMore = false;
                    for (int i = 0; i < candidateBones.Count; i++)
                    {
                        int d = GetBodySkirtBoneDepth(candidateBones[i]);
                        if (d >= 1)
                        {
                            hasDepthOneOrMore = true;
                            break;
                        }
                    }
                    if (!hasDepthOneOrMore) continue;
                }

                if (info == null) info = new SkirtSlotInfo { SlotKey = slotKey, SlotRoot = slotRoot };
                for (int i = 0; i < candidateBones.Count; i++)
                {
                    var bone = candidateBones[i];
                    if (info.ReferencedSkirtBones.Add(bone))
                    {
                        int d = GetBodySkirtBoneDepth(bone);
                        if (d >= 0 && d < depthCounts.Length) depthCounts[d]++;
                    }
                }
                info.SkirtRenderers.Add(smr);
                if (firstRendererName == null) firstRendererName = smr.name;
            }

            if (info == null) return null;
            SkirtDetectionMergeLogic.SortByOrderKey(info.SkirtRenderers, SkirtDetector.BuildComponentOrderKey);
            info.DisplayName = string.IsNullOrEmpty(firstRendererName)
                ? label
                : $"{label} ({firstRendererName})";
            if (anyReadable)
            {
                int[] weakDepthCounts = new int[6];
                int weakTotal = 0;
                foreach (var wb in weakSkirtBones)
                {
                    if (info.ReferencedSkirtBones.Contains(wb)) continue;
                    weakTotal++;
                    int wd = GetBodySkirtBoneDepth(wb);
                    if (wd >= 0 && wd < weakDepthCounts.Length) weakDepthCounts[wd]++;
                }
                info.WeightProfileSummary =
                    $"readable=True wBones={info.ReferencedSkirtBones.Count} [d0:{depthCounts[0]} d1:{depthCounts[1]} d2:{depthCounts[2]} d3:{depthCounts[3]} d4:{depthCounts[4]} d5:{depthCounts[5]}]" +
                    $" weakW={weakTotal} [d0:{weakDepthCounts[0]} d1:{weakDepthCounts[1]} d2:{weakDepthCounts[2]} d3:{weakDepthCounts[3]} d4:{weakDepthCounts[4]} d5:{weakDepthCounts[5]}]";
            }
            else
            {
                info.WeightProfileSummary = anyUnreadable ? "readable=False" : string.Empty;
            }
            return info;
        }

        /// <summary>1 つの SMR が参照するスカートボーンを集め、スロット情報へ加える。該当するボーンがあり、<paramref name="info"/> が null なら新しく作る。</summary>
        private static void CollectReferencedSkirtBonesFromSmr(
            SkinnedMeshRenderer smr,
            bool isExcludedNonSlotHierarchy,
            bool requireDepthOneOrMore,
            ref SkirtSlotInfo info,
            string slotKey,
            string label,
            GameObject slotRoot,
            SkirtSlotOwner owner,
            bool excludedByInclude,
            bool isHiddenProtectionOnly)
        {
            if (isExcludedNonSlotHierarchy || !SkirtSmrSnapshot.TryReadDepth(smr, out var bones, out var weights)) return;
            bool hasReadableWeights = weights != null;

            var candidateBones = SkirtDetectionMergeLogic.CollectProtectedSkirtBonesFromSmr(
                isExcludedNonSlotHierarchy,
                bones,
                bone => bone != null && IsBodySkirtBoneName(bone.name),
                hasReadableWeights,
                hasReadableWeights ? weights.Length : 0,
                hasReadableWeights
                    ? (Action<int, bool[]>)((v, used) =>
                    {
                        BoneWeight bw = weights[v];
                        SkirtDetectionMergeLogic.MarkPositiveBoneWeights(
                            used,
                            bw.boneIndex0, bw.weight0,
                            bw.boneIndex1, bw.weight1,
                            bw.boneIndex2, bw.weight2,
                            bw.boneIndex3, bw.weight3);
                    })
                    : null);
            if (candidateBones.Count == 0) return;
            if (requireDepthOneOrMore)
            {
                bool hasDepthOne = false;
                for (int i = 0; i < candidateBones.Count; i++)
                {
                    if (GetBodySkirtBoneDepth(candidateBones[i]) >= 1) { hasDepthOne = true; break; }
                }
                if (!hasDepthOne) return;
            }

            if (info == null)
            {
                info = new SkirtSlotInfo
                {
                    SlotKey = slotKey,
                    DisplayName = label,
                    SlotRoot = slotRoot,
                    Owner = owner,
                    ExcludedByInclude = excludedByInclude,
                    IsHiddenProtectionOnly = isHiddenProtectionOnly
                };
            }
            for (int i = 0; i < candidateBones.Count; i++) info.ReferencedSkirtBones.Add(candidateBones[i]);
            info.SkirtRenderers.Add(smr);
        }

        /// <summary>スロットが参照するスカートボーンの最大深度を返す。参照がない場合は -1。</summary>
        internal static int ComputeDeepestReferencedSkirtDepth(SkirtSlotInfo slot)
        {
            if (slot == null || slot.ReferencedSkirtBones.Count == 0) return -1;
            int deepest = -1;
            foreach (var bone in slot.ReferencedSkirtBones)
            {
                if (bone == null) continue;
                int d = GetBodySkirtBoneDepth(bone);
                if (d > deepest) deepest = d;
            }
            return deepest;
        }

        /// <summary>複数スロットを通した、参照スカートボーンの最大深度を返す。参照がない場合は -1。</summary>
        internal static int ComputeDeepestReferencedSkirtDepth(IList<SkirtSlotInfo> slots)
        {
            if (slots == null || slots.Count == 0) return -1;
            int deepest = -1;
            for (int i = 0; i < slots.Count; i++)
            {
                int d = ComputeDeepestReferencedSkirtDepth(slots[i]);
                if (d > deepest) deepest = d;
            }
            return deepest;
        }

        /// <summary>スカートボーンの階層深度を返す。親がスカートボーンでない根を 0 とする。</summary>
        internal static int GetBodySkirtBoneDepth(Transform bone)
        {
            int depth = 0;
            var cur = bone;
            while (cur != null && cur.parent != null && IsBodySkirtBoneName(cur.parent.name))
            {
                depth++;
                cur = cur.parent;
            }
            return depth;
        }

        /// <summary>体側の共用スカートボーン名（cf_j_sk_ / cm_j_sk_ で始まる名前）か。</summary>
        public static bool IsBodySkirtBoneName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.StartsWith("cf_j_sk_", StringComparison.Ordinal)
                || name.StartsWith("cm_j_sk_", StringComparison.Ordinal);
        }
    }
}
