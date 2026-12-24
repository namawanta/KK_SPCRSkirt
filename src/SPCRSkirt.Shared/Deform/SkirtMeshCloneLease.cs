using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SPCRSkirt.Deform
{
    /// <summary>
    /// 1 つの SMR に対するメッシュ公開のリース。Weight Cleanup の複製（WeightClone）と L2 の複製（DeformClone）の
    /// 生成・表示・復元・破棄を、固定 64 枠のプールで管理する。
    /// Weight Cleanup の所有者や WeightClone を持たない、DeformClone だけの公開も追跡する。
    /// </summary>
    internal sealed class SkirtMeshCloneLease : MeshPublication<SkinnedMeshRenderer, Mesh>,
        SkirtMeshOwnershipLogic.IExchange<Mesh>
    {
        private static readonly Dictionary<SkinnedMeshRenderer, SkirtMeshCloneLease> Registry =
            new Dictionary<SkinnedMeshRenderer, SkirtMeshCloneLease>();
        private static readonly MeshPublicationPool<SkinnedMeshRenderer, Mesh, SkirtMeshCloneLease> Pool =
            new MeshPublicationPool<SkinnedMeshRenderer, Mesh, SkirtMeshCloneLease>();
        private static string _lastPurge = "none";
        private readonly float[] _blendWeights;
        /// <summary>Weight Cleanup を適用中の所有者。いなければ null。</summary>
        public object CleanerOwner { get; private set; }
        /// <summary>Weight Cleanup を適用中の所有者の優先度。</summary>
        public int CleanerPriority { get; private set; }
        /// <summary>このリースを使用しているデフォーマの数。</summary>
        public int DeformerRefCount { get; private set; }
        /// <summary>L2 の変形元となるメッシュ。WeightClone があればそれを、なければ元のメッシュを返す。</summary>
        public Mesh Source => WeightClone != null ? WeightClone : OriginalMesh;
        /// <summary>枠を確保しており、退役していないか。</summary>
        public bool IsActive => Slot >= 0 && !Retired;
        /// <summary>プールに空き枠があるか。退役済みの記録も枠を占有する。</summary>
        public static bool HasFreeSlot => Pool.Active + Pool.Retired < MeshPublicationPool<SkinnedMeshRenderer, Mesh, SkirtMeshCloneLease>.Capacity;

        private SkirtMeshCloneLease(SkinnedMeshRenderer renderer, Mesh original, int generation)
        {
            Renderer = renderer;
            OriginalMesh = Expected = original;
            Generation = generation;
            _blendWeights = new float[original.blendShapeCount];
        }

        /// <summary>プールの使用状況を診断情報へ追記する。</summary>
        public static void AppendDiagnostics(StringBuilder sb)
        {
            sb.AppendLine($"    Mesh publications: slots={Pool.Active + Pool.Retired}/64 active={Pool.Active}" +
                $" retired={Pool.Retired} highWater={Pool.HighWater} oldestGeneration={Pool.OldestGeneration}" +
                $" refused={Pool.Refused} lastPurge={_lastPurge}");
        }

        /// <summary>退役済みの記録のうち、SMR が破棄済みのものだけ複製を破棄して枠を解放する。</summary>
        /// <param name="trigger">診断に残す呼び出し契機の名前。</param>
        public static void PurgeRetiredClonesIfSafe(string trigger = "Update")
        {
            if (Pool.Retired == 0) return;
            for (int i = 0; i < MeshPublicationPool<SkinnedMeshRenderer, Mesh, SkirtMeshCloneLease>.Capacity; i++)
            {
                var entry = Pool[i];
                if (entry == null || !entry.Retired || !entry.CanDestroyRetired()) continue;
                if (!entry.TryDestroyClones()) continue;
                Pool.Return(entry);
                _lastPurge = trigger;
            }
        }

        /// <summary>
        /// 退役済みの複製を破棄してよいか。SMR が破棄済みの場合だけ許可する。
        /// 外部からの解放通知は、所有者・世代・対象を証明できる連携手段がないため使用しない。
        /// </summary>
        private bool CanDestroyRetired() { return Renderer == null; }

        /// <summary>SMR が破棄された記録を回収する。退役済みの記録を先に処理し、使用中の記録は複製を破棄して閉じる。破棄できなければ退役させる。</summary>
        public static void PurgeDestroyed()
        {
            PurgeRetiredClonesIfSafe("Acquire");
            if (Registry.Count == 0) return;
            for (int i = 0; i < MeshPublicationPool<SkinnedMeshRenderer, Mesh, SkirtMeshCloneLease>.Capacity; i++)
            {
                var entry = Pool[i];
                if (entry == null || entry.Retired || entry.Renderer != null) continue;
                if (entry.TryDestroyClones()) entry.Close();
                else entry.Retire();
            }
        }

        /// <summary>
        /// SMR の元のメッシュを、所有権を確認したうえで取得する。L2 や Weight Cleanup の候補は必ずここを通る。
        /// 表示中の WeightClone / DeformClone が正当だと証明できるのは、有効なリースだけである。
        /// </summary>
        /// <param name="renderer">対象の SMR。</param>
        /// <param name="generation">現在の衣装世代。既存のリースと異なる場合は失敗とする。</param>
        /// <param name="lease">既存のリース。なければ null。</param>
        /// <param name="original">元のメッシュ。</param>
        /// <param name="reason">失敗理由の識別文字列。成功時は空文字。</param>
        /// <returns>元のメッシュを安全に利用できる場合は true。</returns>
        public static bool TrySource(SkinnedMeshRenderer renderer, int generation,
            out SkirtMeshCloneLease lease, out Mesh original, out string reason)
        {
            lease = null;
            original = null;
            reason = "ownership-lost";
            if (renderer == null) return false;
            Mesh display = renderer.sharedMesh;
            bool permitted = Pool.Allows(renderer, display, null);
            if (Registry.TryGetValue(renderer, out lease))
            {
                if (!lease.CheckOwnership() || generation != lease.Generation) return false;
                if (!permitted && !Pool.Allows(renderer, display, lease.Expected)) return false;
                original = lease.OriginalMesh;
                reason = string.Empty;
                return true;
            }
            if (!permitted || display == null) return false;
            var origin = SkirtMeshOwnershipLogic.ClassifyMeshName(display.name);
            if (origin == MeshOrigin.ExternalDeformer) reason = "external-deformer";
            if (origin != MeshOrigin.Original) return false;
            original = display;
            reason = string.Empty;
            return true;
        }

        /// <summary>SMR のリースを取得する。既存の有効なリースがあればそれを返し、なければ枠を予約して新しく作る。</summary>
        /// <param name="renderer">対象の SMR。</param>
        /// <param name="generation">現在の衣装世代。</param>
        /// <param name="original">呼び出し側が検証に使った元のメッシュ。現在の元メッシュと異なる場合は失敗とする。</param>
        /// <param name="reason">失敗理由の識別文字列。成功時は空文字。</param>
        /// <returns>取得したリース。所有権を確認できない場合や、空き枠がない場合は null。</returns>
        public static SkirtMeshCloneLease Acquire(SkinnedMeshRenderer renderer, int generation,
            Mesh original, out string reason)
        {
            PurgeDestroyed();
            if (!TrySource(renderer, generation, out var lease, out var current, out reason)) return null;
            if (!ReferenceEquals(original, current)) { reason = "ownership-lost"; return null; }
            if (lease != null) return lease;
            lease = new SkirtMeshCloneLease(renderer, original, generation);
            if (!Pool.Reserve(lease)) { reason = "retired-queue-full"; return null; }
            try { Registry.Add(renderer, lease); }
            catch { Pool.Return(lease); throw; }
            return lease;
        }

        /// <summary>有効なリースで、SMR が期待どおりのメッシュを表示しているか。</summary>
        public bool MatchesDisplay()
        {
            return IsActive && Renderer != null && Expected != null && Renderer.sharedMesh == Expected;
        }

        /// <summary>指定したメッシュがこのリースのもので、名前から判定した由来とも一致するか。</summary>
        public bool Owns(Mesh mesh)
        {
            if (!IsActive || mesh == null) return false;
            var kind = SkirtMeshOwnershipLogic.ClassifyMeshName(mesh.name);
            return (mesh == OriginalMesh && kind == MeshOrigin.Original) ||
                   (mesh == WeightClone && kind == MeshOrigin.WeightClone) ||
                   (mesh == DeformClone && kind == MeshOrigin.DeformClone);
        }

        /// <summary>表示中のメッシュと保持中のメッシュがすべてこのリースのものかを確認する。確認できない場合は退役させて false を返す。</summary>
        public bool CheckOwnership()
        {
            if (!IsActive) return false;
            try
            {
                if (MatchesDisplay() && Owns(Expected) && Owns(OriginalMesh) &&
                    (ReferenceEquals(WeightClone, null) || Owns(WeightClone)) &&
                    (ReferenceEquals(DeformClone, null) || Owns(DeformClone))) return true;
            }
            // 表示中のメッシュを確認できない場合は、隔離のため退役させる。
            catch (System.Exception) { /* Unknown display must be quarantined. */ }
            Retire();
            return false;
        }

        /// <summary>
        /// リースを退役させ、登録と Weight Cleanup の所有者を外す。
        /// 複製は表示中の可能性があるため破棄せず、SMR が破棄されるまで枠を保持する。
        /// </summary>
        public void Retire()
        {
            if (!IsActive) return;
            Mesh display = null;
            try { if (Renderer != null) display = Renderer.sharedMesh; }
            // 読み取れない場合は、複製が表示から外れたと証明できないものとして扱う。
            catch (System.Exception) { /* No proof of release. */ }
            Registry.Remove(Renderer);
            CleanerOwner = null;
            CleanerPriority = 0;
            Pool.Retire(this, display);
        }

        /// <summary>SMR に現在割り当てられているメッシュ。</summary>
        Mesh SkirtMeshOwnershipLogic.IExchange<Mesh>.Display
        {
            get { return Renderer.sharedMesh; }
            set { Renderer.sharedMesh = value; }
        }
        /// <summary>メッシュの BlendShape 数を返す。</summary>
        public int Count(Mesh mesh) { return mesh.blendShapeCount; }
        /// <summary>SMR の BlendShape の重みを読む。</summary>
        public float Read(int index) { return Renderer.GetBlendShapeWeight(index); }
        /// <summary>SMR の BlendShape へ重みを書く。</summary>
        public void Write(int index, float value) { Renderer.SetBlendShapeWeight(index, value); }

        /// <summary>BlendShape の重みを保持したまま表示メッシュを差し替える。失敗した場合は退役させて false を返す。</summary>
        public bool Swap(Mesh target)
        {
            if (!CheckOwnership()) return false;
            try
            {
                if (SkirtMeshOwnershipLogic.TrySwapSharedMeshPreservingBlendShapes(this, Expected, target, _blendWeights))
                {
                    Expected = target;
                    return true;
                }
            }
            // 差し替えや重みの復元が途中まで成功している可能性があるため、退役させる。
            catch (System.Exception) { /* Assignment or weight restoration may have partially succeeded. */ }
            Retire();
            return false;
        }

        /// <summary>
        /// Weight Cleanup を適用できるか。所有権を確認でき、デフォーマが使用しておらず、
        /// 別の所有者が適用済みの場合は優先度がそれより大きいことを条件とする。
        /// </summary>
        /// <param name="owner">適用を要求する所有者。</param>
        /// <param name="priority">要求する所有者の優先度。</param>
        /// <param name="reason">適用できない理由の識別文字列。適用できる場合は空文字。</param>
        public bool CanApply(object owner, int priority, out string reason)
        {
            reason = "ownership-lost";
            if (!CheckOwnership() || DeformerRefCount != 0) return false;
            if (CleanerOwner != null && !ReferenceEquals(CleanerOwner, owner) && priority <= CleanerPriority)
            { reason = "lower-priority"; return false; }
            reason = string.Empty;
            return true;
        }

        /// <summary>ウェイトを WeightClone へ書き込んで表示し、所有者を記録する。WeightClone がなければ元のメッシュから複製する。</summary>
        public bool Apply(object owner, int priority, BoneWeight[] weights, out string reason)
        {
            if (!CanApply(owner, priority, out reason)) return false;
            if (WeightClone == null)
            {
                var pending = UnityEngine.Object.Instantiate(OriginalMesh);
                try
                {
                    pending.name = OriginalMesh.name + " [SPCRWeightClean]";
                    pending.hideFlags = HideFlags.DontSave;
                    pending.boneWeights = weights;
                    WeightClone = pending;
                }
                catch
                {
                    UnityEngine.Object.Destroy(pending);
                    throw;
                }
            }
            else WeightClone.boneWeights = weights;
            if (!Swap(WeightClone)) { reason = "ownership-lost"; return false; }
            CleanerOwner = owner;
            CleanerPriority = priority;
            return true;
        }

        /// <summary>
        /// 新しいデフォーマをリースへ登録する。
        /// 新しい候補が、元のメッシュまたは WeightClone に対する初期化をすべて終えた後にだけ呼ぶ。
        /// </summary>
        /// <param name="renderer">対象の SMR。</param>
        /// <param name="generation">現在の衣装世代。</param>
        /// <param name="original">候補の初期化に使った元のメッシュ。</param>
        /// <param name="source">候補の初期化に使った変形元のメッシュ。現在の変形元と異なる場合は失敗とする。</param>
        /// <param name="releasePrevious">以前のデフォーマを解放する処理。false を返した場合は登録しない。不要なら null。</param>
        /// <param name="register">参照数を増やした後に呼ぶ登録処理。例外が出た場合は、参照数を戻して再送出する。</param>
        /// <param name="reason">失敗理由の識別文字列。成功時は空文字。</param>
        /// <returns>登録できた場合は true。</returns>
        public static bool TryRegister(SkinnedMeshRenderer renderer, int generation, Mesh original,
            Mesh source, System.Func<bool> releasePrevious, System.Action<SkirtMeshCloneLease> register,
            out string reason)
        {
            reason = "release-uncertain";
            if (releasePrevious != null && !releasePrevious()) return false;
            var lease = Acquire(renderer, generation, original, out reason);
            if (lease == null) return false;
            if (lease.DeformerRefCount != 0 || !ReferenceEquals(lease.Source, source))
            {
                reason = "source-changed";
                lease.ReleaseIfUnused();
                return false;
            }
            lease.DeformerRefCount++;
            try { register(lease); }
            catch
            {
                lease.ReleaseDeformer(null);
                throw;
            }
            return true;
        }

        /// <summary>L2 の複製メッシュを記録し、表示へ差し替える。</summary>
        public bool PublishDeformer(Mesh clone)
        {
            DeformClone = clone;
            return Swap(clone);
        }

        /// <summary>デフォーマの参照を 1 つ減らす。指定した複製が公開中なら変形元のメッシュへ表示を戻して破棄し、未使用になったリースを閉じる。</summary>
        /// <param name="clone">解放する L2 の複製メッシュ。公開前なら null。</param>
        public void ReleaseDeformer(Mesh clone)
        {
            if (DeformerRefCount > 0) DeformerRefCount--;
            if (!IsActive) return;
            if (ReferenceEquals(DeformClone, clone) && clone != null)
            {
                if (!Swap(Source)) return;
                try { UnityEngine.Object.Destroy(clone); }
                catch (System.Exception) { Retire(); return; }
                DeformClone = null;
            }
            ReleaseIfUnused();
        }

        /// <summary>指定した所有者が適用中なら所有者を外し、未使用になったリースを閉じる。</summary>
        public void ReleaseCleaner(object owner)
        {
            if (ReferenceEquals(CleanerOwner, owner))
            {
                CleanerOwner = null;
                CleanerPriority = 0;
            }
            ReleaseIfUnused();
        }

        /// <summary>Weight Cleanup の所有者もデフォーマもいなければ、元のメッシュへ戻してリースを閉じる。</summary>
        public void ReleaseIfUnused()
        {
            if (!IsActive || CleanerOwner != null || DeformerRefCount != 0) return;
            RestoreAndDestroyWeightClone();
        }

        /// <summary>表示を元のメッシュへ戻し、複製を破棄して枠を解放する。複製を破棄できない場合は退役させる。</summary>
        private void RestoreAndDestroyWeightClone()
        {
            if (!CheckOwnership() || (WeightClone != null && !Swap(OriginalMesh))) return;
            if (TryDestroyClones()) Close();
            else Retire();
        }

        /// <summary>保持中の複製をすべて破棄する。例外が発生した場合は false を返す。</summary>
        private bool TryDestroyClones()
        {
            try
            {
                if (DeformClone != null) UnityEngine.Object.Destroy(DeformClone);
                DeformClone = null;
                if (WeightClone != null) UnityEngine.Object.Destroy(WeightClone);
                WeightClone = null;
                return true;
            }
            catch (System.Exception) { return false; }
        }

        /// <summary>登録を外し、枠をプールへ返す。</summary>
        private void Close()
        {
            Registry.Remove(Renderer);
            Pool.Return(this);
        }
    }
}
