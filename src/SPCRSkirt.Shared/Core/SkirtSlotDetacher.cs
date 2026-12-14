using System;
using System.Collections.Generic;
using SPCRSkirt.Config;
using UnityEngine;

namespace SPCRSkirt.Core
{
    public sealed class SkirtSlotInfo
    {
        public string SlotKey;
        public string DisplayName;
        public string ItemName = string.Empty;
        public GameObject SlotRoot;

        // ---- 2 系統分離モデル（系統 B のみ有意） ----
        public SkirtSlotKind Kind = SkirtSlotKind.SharedBodySkirt;
        public SkirtAttachRegion AttachRegion = SkirtAttachRegion.Unknown;
        public SkirtChainTopology Topology = SkirtChainTopology.Unknown;
        public int OwnerSlotIndex = -1;
        public int ChainCount;
        public bool HasSpread = true;
        public bool DbEnabled = true;
        public bool DefaultExclude;
        public string DiagnosticReason = string.Empty;
        public readonly List<DynamicBone> SourceDynamicBones = new List<DynamicBone>();
        public readonly List<Transform> ChainRoots = new List<Transform>();

        public bool IsIndependent { get { return Kind != SkirtSlotKind.SharedBodySkirt; } }

        /// <summary>
        /// ユーザー設定未指定時の所属先グループ ID（系統 A は常に "skirt"、系統 B は自動振り分け結果に従う）。
        /// </summary>
        public string DefaultGroupId
        {
            get { return DefaultExclude ? string.Empty : PhysicsGroupIds.Default; }
        }

        public readonly List<SkinnedMeshRenderer> SkirtRenderers = new List<SkinnedMeshRenderer>();
        public readonly HashSet<Transform> ReferencedSkirtBones = new HashSet<Transform>();
        public string WeightProfileSummary = string.Empty;
    }

    public sealed class DetachedSlotHandle : IDisposable
    {
        private sealed class RendererBindingSnapshot
        {
            public SkinnedMeshRenderer Renderer;
            public Transform[] OriginalBones;
            public Transform[] DetachedBones;
        }

        public string SlotKey { get; private set; }
        public List<Transform> ChainRoots { get; } = new List<Transform>();
        public List<SkinnedMeshRenderer> Renderers { get; } = new List<SkinnedMeshRenderer>();

        private readonly List<GameObject> _createdRoots = new List<GameObject>();
        private readonly List<RendererBindingSnapshot> _snapshots = new List<RendererBindingSnapshot>();
        private bool _disposed;
        private bool _temporarilyRestored;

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

        public static DetachedSlotHandle Create(
            SkirtSlotInfo slot,
            Transform originalSkirtTop,
            int minCloneDepth = 0)
        {
            if (slot == null) return null;
            if (slot.SkirtRenderers.Count == 0 || slot.ReferencedSkirtBones.Count == 0) return null;

            // Collect bindposes from the slot's renderers so cloning while posed/moving recovers the rest pose.
            var bindPoses = new Dictionary<Transform, Matrix4x4>();
            for (int r = 0; r < slot.SkirtRenderers.Count; r++)
            {
                var smr = slot.SkirtRenderers[r];
                if (smr == null || smr.sharedMesh == null) continue;
                var bones = smr.bones;
                var poses = smr.sharedMesh.bindposes;
                if (bones == null || poses == null) continue;
                int count = Mathf.Min(bones.Length, poses.Length);
                for (int b = 0; b < count; b++)
                {
                    var bone = bones[b];
                    if (bone != null && !bindPoses.ContainsKey(bone))
                    {
                        bindPoses[bone] = poses[b];
                    }
                }
            }

            // Collect all needed cf_j_sk_* / cm_j_sk_* bones (referenced + their skirt-bone ancestors).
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

            // Add +1 immediate child tip bone for each leaf in needed so SPCR end-effectors can rotate.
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

            // Sort chain roots deterministically by parent/sibling hierarchy order.
            chainRoots.Sort((a, b) =>
            {
                if (a.parent == b.parent) return a.GetSiblingIndex().CompareTo(b.GetSiblingIndex());
                int pa = a.parent != null ? a.parent.GetSiblingIndex() : -1;
                int pb = b.parent != null ? b.parent.GetSiblingIndex() : -1;
                int cmp = pa.CompareTo(pb);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.name, b.name);
            });

            string sanitizedKey = (slot.SlotKey ?? "slot").Replace(':', '_');
            var origToClone = new Dictionary<Transform, Transform>();
            var handle = new DetachedSlotHandle { SlotKey = slot.SlotKey };

            for (int i = 0; i < chainRoots.Count; i++)
            {
                var origRoot = chainRoots[i];
                if (origRoot == null) continue;

                string cloneRootName = $"spcr_sk_{sanitizedKey}_{origRoot.name}";
                var rootGo = new GameObject(cloneRootName);
                var cloneRootTr = rootGo.transform;
                cloneRootTr.SetParent(origRoot.parent, false);
                CopyChainRootLocalTransform(origRoot, cloneRootTr, bindPoses);

                handle._createdRoots.Add(rootGo);
                handle.ChainRoots.Add(cloneRootTr);
                origToClone[origRoot] = cloneRootTr;

                CloneHierarchyRecursive(origRoot, cloneRootTr, sanitizedKey, needed, bindPoses, origToClone);
            }

            for (int r = 0; r < slot.SkirtRenderers.Count; r++)
            {
                var smr = slot.SkirtRenderers[r];
                if (smr == null) continue;
                var origBones = smr.bones;
                if (origBones == null) continue;

                var originalCopy = (Transform[])origBones.Clone();
                var detachedBones = (Transform[])origBones.Clone();
                bool reboundAny = false;
                for (int i = 0; i < detachedBones.Length; i++)
                {
                    var b = detachedBones[i];
                    if (b != null && origToClone.TryGetValue(b, out var cloned))
                    {
                        detachedBones[i] = cloned;
                        reboundAny = true;
                    }
                }

                if (!reboundAny) continue;

                smr.bones = detachedBones;
                handle.Renderers.Add(smr);
                handle._snapshots.Add(new RendererBindingSnapshot
                {
                    Renderer = smr,
                    OriginalBones = originalCopy,
                    DetachedBones = detachedBones
                });
            }

            if (handle._snapshots.Count == 0)
            {
                handle.Dispose();
                return null;
            }

            return handle;
        }

        public void SetTemporarilyRestored(bool restored)
        {
            if (_disposed || _temporarilyRestored == restored) return;
            _temporarilyRestored = restored;
            for (int i = 0; i < _snapshots.Count; i++)
            {
                var snap = _snapshots[i];
                if (snap.Renderer == null) continue;
                snap.Renderer.bones = restored ? snap.OriginalBones : snap.DetachedBones;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            for (int i = 0; i < _snapshots.Count; i++)
            {
                var snap = _snapshots[i];
                if (snap.Renderer != null && snap.OriginalBones != null)
                {
                    snap.Renderer.bones = snap.OriginalBones;
                }
            }
            _snapshots.Clear();
            Renderers.Clear();
            ChainRoots.Clear();

            for (int i = 0; i < _createdRoots.Count; i++)
            {
                if (_createdRoots[i] != null)
                {
                    UnityEngine.Object.Destroy(_createdRoots[i]);
                }
            }
            _createdRoots.Clear();
        }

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

        private static void CloneHierarchyRecursive(
            Transform origParent,
            Transform cloneParent,
            string sanitizedKey,
            HashSet<Transform> needed,
            Dictionary<Transform, Matrix4x4> bindPoses,
            Dictionary<Transform, Transform> origToClone)
        {
            for (int i = 0; i < origParent.childCount; i++)
            {
                var origChild = origParent.GetChild(i);
                if (!needed.Contains(origChild)) continue;

                string cloneName = $"spcr_sk_{sanitizedKey}_{origChild.name}";
                var go = new GameObject(cloneName);
                var cloneTr = go.transform;
                cloneTr.SetParent(cloneParent, false);
                CopyChildLocalTransform(origChild, cloneTr, bindPoses);

                origToClone[origChild] = cloneTr;
                CloneHierarchyRecursive(origChild, cloneTr, sanitizedKey, needed, bindPoses, origToClone);
            }
        }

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

            // Walk up intermediate dummy parents (e.g. cf_d_sk_XX_00 -> cf_d_sk_top -> cf_j_waist02) to find a bindposed ancestor.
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

            // Standard KKS rest pose of cf_j_sk_XX_00 under cf_d_sk_XX_00 is identity.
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

    public static class SkirtSlotScanner
    {
        public static List<SkirtSlotInfo> ScanSkirtSlots(ChaControl chaControl)
        {
            var results = new List<SkirtSlotInfo>();
            if (chaControl == null) return results;

            if (chaControl.objClothes != null)
            {
                for (int i = 0; i < chaControl.objClothes.Length; i++)
                {
                    var go = chaControl.objClothes[i];
                    if (go == null || !go.activeInHierarchy) continue;
                    string kindName = Enum.IsDefined(typeof(ChaFileDefine.ClothesKind), i)
                        ? ((ChaFileDefine.ClothesKind)i).ToString()
                        : $"Cloth{i}";
                    var info = InspectSlot($"Cloth:{i}", kindName, go);
                    if (info != null)
                    {
                        info.ItemName = ResolveClothItemName(chaControl, i);
                        results.Add(info);
                    }
                }
            }

            if (chaControl.objAccessory != null)
            {
                for (int i = 0; i < chaControl.objAccessory.Length; i++)
                {
                    var go = chaControl.objAccessory[i];
                    if (go == null || !go.activeInHierarchy) continue;
                    var info = InspectSlot($"Acc:{i}", $"Acc #{i:00}", go);
                    if (info != null)
                    {
                        info.ItemName = ResolveAccessoryItemName(chaControl, i);
                        results.Add(info);
                    }
                }
            }

            return results;
        }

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

        private static SkirtSlotInfo InspectSlot(string slotKey, string label, GameObject slotRoot)
        {
            var renderers = slotRoot.GetComponentsInChildren<SkinnedMeshRenderer>(false);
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
                if (smr == null || smr.sharedMesh == null) continue;
                var bones = smr.bones;
                if (bones == null || bones.Length == 0) continue;

                Mesh mesh = smr.sharedMesh;
                var candidateBones = new List<Transform>();

                if (mesh.isReadable)
                {
                    var weights = mesh.boneWeights;
                    if (weights != null && weights.Length > 0)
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

        public static bool IsBodySkirtBoneName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.StartsWith("cf_j_sk_", StringComparison.Ordinal)
                || name.StartsWith("cm_j_sk_", StringComparison.Ordinal);
        }
    }
}
