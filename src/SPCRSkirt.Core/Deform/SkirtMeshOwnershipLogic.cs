using System;

namespace SPCRSkirt.Deform
{
    /// <summary>
    /// メッシュの由来。
    /// <c>Original</c> = 元のメッシュ、<c>WeightClone</c> = Weight Cleanup の複製、
    /// <c>DeformClone</c> = 第 2 層（L2）表面変形の複製、<c>ExternalDeformer</c> = 外部デフォーマが生成したメッシュ。
    /// </summary>
    public enum MeshOrigin { Original, WeightClone, DeformClone, ExternalDeformer }

    /// <summary>メッシュの由来判定と、所有権を確認しながら行う共有メッシュの差し替え。</summary>
    public static class SkirtMeshOwnershipLogic
    {
        /// <summary>メッシュ名に含まれる目印から由来を判定する。目印がない場合や空の名前は <c>Original</c> とする。</summary>
        public static MeshOrigin ClassifyMeshName(string name)
        {
            if (string.IsNullOrEmpty(name)) return MeshOrigin.Original;
            const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
            if (SkirtSurfaceSolver.IsExternalDeformerMeshName(name))
                return MeshOrigin.ExternalDeformer;
            if (name.IndexOf("[SPCRSurfaceDeform]", cmp) >= 0) return MeshOrigin.DeformClone;
            if (name.IndexOf("[SPCRWeightClean]", cmp) >= 0) return MeshOrigin.WeightClone;
            return MeshOrigin.Original;
        }

        /// <summary>表示メッシュと BlendShape の重みを読み書きするアダプタ。</summary>
        public interface IExchange<T> where T : class
        {
            /// <summary>現在表示しているメッシュ。</summary>
            T Display { get; set; }
            /// <summary>指定したメッシュが、この公開状態に属するか。</summary>
            bool Owns(T mesh);
            /// <summary>メッシュの BlendShape 数。</summary>
            int Count(T mesh);
            /// <summary>表示中の BlendShape の重みを読む。</summary>
            float Read(int index);
            /// <summary>表示中の BlendShape へ重みを書く。</summary>
            void Write(int index, float value);
        }

        /// <summary>
        /// BlendShape の重みを保持したまま、表示メッシュを <paramref name="target"/> へ差し替える。
        /// 差し替え元と差し替え先の両方が、この有効な公開状態に属していなければならない。由来が不明なメッシュへ番号だけで重みを移すことはしない。
        /// </summary>
        /// <param name="adapter">表示メッシュと重みを読み書きするアダプタ。</param>
        /// <param name="expected">現在表示しているはずのメッシュ。異なる場合は失敗とする。</param>
        /// <param name="target">差し替え先のメッシュ。</param>
        /// <param name="buffer">重みの退避用バッファ。BlendShape 数より短い場合は失敗とする。</param>
        /// <returns>最終的に <paramref name="target"/> が表示されている場合は true。</returns>
        public static bool TrySwapSharedMeshPreservingBlendShapes<T>(IExchange<T> adapter,
            T expected, T target, float[] buffer) where T : class
        {
            T current = adapter.Display;
            if (!ReferenceEquals(current, expected) || !adapter.Owns(current) || !adapter.Owns(target))
                return false;
            if (ReferenceEquals(current, target)) return true;
            int count = adapter.Count(current);
            if (count > buffer.Length) return false;
            for (int i = 0; i < count; i++) buffer[i] = adapter.Read(i);
            if (!ReferenceEquals(adapter.Display, expected)) return false;
            adapter.Display = target;
            if (!ReferenceEquals(adapter.Display, target)) return false;
            count = Math.Min(count, adapter.Count(target));
            for (int i = 0; i < count; i++) adapter.Write(i, buffer[i]);
            return ReferenceEquals(adapter.Display, target);
        }
    }

    /// <summary>
    /// 1 つの SMR に対するメッシュ公開状態（元メッシュ・複製・表示の期待値）の記録。
    /// 予約そのものが退役後の記録になるため、表示を奪われた時点で追加の確保や追い出しは発生しない。
    /// </summary>
    internal abstract class MeshPublication<TRenderer, TMesh>
        where TRenderer : class where TMesh : class
    {
        /// <summary>対象の SMR。</summary>
        public TRenderer Renderer { get; protected set; }
        /// <summary>元のメッシュ。</summary>
        public TMesh OriginalMesh { get; protected set; }
        /// <summary>Weight Cleanup の複製メッシュ。</summary>
        public TMesh WeightClone { get; protected set; }
        /// <summary>第 2 層（L2）表面変形の複製メッシュ。</summary>
        public TMesh DeformClone { get; protected set; }
        /// <summary>現在表示しているはずのメッシュ。</summary>
        public TMesh Expected { get; protected set; }
        /// <summary>退役時に表示されていた、元メッシュ以外のメッシュ。</summary>
        public TMesh External { get; internal set; }
        /// <summary>予約時の衣装世代。</summary>
        public long Generation { get; protected set; }
        /// <summary>プール内で予約順に付ける通し番号。</summary>
        public long Serial { get; internal set; }
        /// <summary>退役済みか。退役後も枠を保持し、残った複製の再取り込みを防ぐ。</summary>
        public bool Retired { get; internal set; }
        /// <summary>プール内の枠番号。枠を持たない場合は -1。</summary>
        internal int Slot = -1;
    }

    /// <summary>メッシュ公開状態を保持する固定長プール。使用中と退役済みの記録が同じ枠を共有する。</summary>
    internal sealed class MeshPublicationPool<R, M, T> where R : class where M : class
        where T : MeshPublication<R, M>
    {
        /// <summary>枠の総数（使用中と退役済みの合計上限）。</summary>
        public const int Capacity = 64;
        private readonly T[] _slots = new T[Capacity];
        private long _next;
        /// <summary>使用中の件数。</summary>
        public int Active { get; private set; }
        /// <summary>退役済みの件数。</summary>
        public int Retired { get; private set; }
        /// <summary>使用中と退役済みの合計の最大値。</summary>
        public int HighWater { get; private set; }
        /// <summary>空き枠がなく予約を拒否した累計回数。</summary>
        public long Refused { get; private set; }
        /// <summary>指定した枠の記録。空き枠なら null。</summary>
        public T this[int index] { get { return _slots[index]; } }

        /// <summary>保持している記録のうち最も古い衣装世代。1 件もない場合は -1。</summary>
        public long OldestGeneration
        {
            get
            {
                long oldest = long.MaxValue;
                for (int i = 0; i < Capacity; i++)
                    if (_slots[i] != null) oldest = Math.Min(oldest, _slots[i].Generation);
                return oldest == long.MaxValue ? -1 : oldest;
            }
        }

        /// <summary>
        /// 表示中のメッシュを、新しい公開の対象として扱ってよいかを退役済みの記録と照合する。
        /// 退役済みの複製や、退役時に表示されていた外部メッシュは拒否する。退役記録のある SMR では、記録上の元メッシュか、正当性を証明済みのメッシュだけを許可する。
        /// </summary>
        /// <param name="renderer">対象の SMR。</param>
        /// <param name="displayed">現在表示しているメッシュ。</param>
        /// <param name="provenExpected">呼び出し側が正当性を確認済みの、表示されているはずのメッシュ（複製を含む）。なければ null。</param>
        public bool Allows(R renderer, M displayed, M provenExpected)
        {
            if (Retired == 0) return true;
            bool guarded = false, original = false;
            for (int i = 0; i < Capacity; i++)
            {
                T entry = _slots[i];
                if (entry == null || !entry.Retired) continue;
                if (ReferenceEquals(displayed, entry.DeformClone) || ReferenceEquals(displayed, entry.WeightClone)
                    || ReferenceEquals(displayed, entry.External)) return false;
                if (!ReferenceEquals(renderer, entry.Renderer)) continue;
                guarded = true;
                original |= ReferenceEquals(displayed, entry.OriginalMesh);
            }
            // 世代が変わっただけでは、新しい元メッシュであることの独立した証明にはならない。
            return !guarded || original || ReferenceEquals(displayed, provenExpected);
        }

        /// <summary>空き枠を予約して通し番号を付ける。空きがなければ拒否回数を増やして false を返す。</summary>
        public bool Reserve(T entry)
        {
            for (int i = 0; i < Capacity; i++)
            {
                if (_slots[i] != null) continue;
                _slots[i] = entry;
                entry.Slot = i;
                entry.Serial = ++_next;
                Active++;
                HighWater = Math.Max(HighWater, Active + Retired);
                return true;
            }
            Refused++;
            return false;
        }

        /// <summary>記録を退役済みにする。枠は解放せず、表示中のメッシュが元メッシュでなければ <c>External</c> に残す。</summary>
        public void Retire(T entry, M displayed)
        {
            if (entry.Slot < 0 || entry.Retired) return;
            if (!ReferenceEquals(displayed, entry.OriginalMesh)) entry.External = displayed;
            entry.Retired = true;
            Active--;
            Retired++;
        }

        /// <summary>記録の枠を解放する。枠を持たない記録や、別の記録が入っている枠は変更しない。</summary>
        public void Return(T entry)
        {
            if (entry.Slot < 0 || !ReferenceEquals(_slots[entry.Slot], entry)) return;
            _slots[entry.Slot] = null;
            entry.Slot = -1;
            if (entry.Retired) Retired--;
            else Active--;
        }
    }
}
