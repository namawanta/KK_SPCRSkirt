using System;
using System.Collections.Generic;

namespace SPCRSkirt.Core
{
    /// <summary>物理スロットの所有種別（B1: 最近接スロット境界の一意化に使用）。</summary>
    public enum SkirtSlotOwnerKind
    {
        Unknown = 0,
        Cloth = 1,
        Accessory = 2
    }

    /// <summary>物理スロットの所有者識別子（種別＋スロット番号）。不明・重複は非駆動側へ倒す。</summary>
    public struct SkirtSlotOwner : IEquatable<SkirtSlotOwner>, IComparable<SkirtSlotOwner>
    {
        public static readonly SkirtSlotOwner Unknown = new SkirtSlotOwner(SkirtSlotOwnerKind.Unknown, -1, false);
        public static readonly SkirtSlotOwner Ambiguous = new SkirtSlotOwner(SkirtSlotOwnerKind.Unknown, -1, true);

        public SkirtSlotOwnerKind Kind;
        public int Index;
        public bool IsAmbiguous;

        public SkirtSlotOwner(SkirtSlotOwnerKind kind, int index)
            : this(kind, index, false)
        {
        }

        private SkirtSlotOwner(SkirtSlotOwnerKind kind, int index, bool isAmbiguous)
        {
            Kind = kind;
            Index = index;
            IsAmbiguous = isAmbiguous;
        }

        public bool IsValid
        {
            get { return !IsAmbiguous && Kind != SkirtSlotOwnerKind.Unknown && Index >= 0; }
        }

        public bool Equals(SkirtSlotOwner other)
        {
            return Kind == other.Kind && Index == other.Index && IsAmbiguous == other.IsAmbiguous;
        }

        public override bool Equals(object obj)
        {
            return obj is SkirtSlotOwner && Equals((SkirtSlotOwner)obj);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Kind * 397;
                hash = (hash * 397) ^ Index;
                hash = (hash * 397) ^ (IsAmbiguous ? 1 : 0);
                return hash;
            }
        }

        public static bool operator ==(SkirtSlotOwner a, SkirtSlotOwner b) { return a.Equals(b); }
        public static bool operator !=(SkirtSlotOwner a, SkirtSlotOwner b) { return !a.Equals(b); }

        public int CompareTo(SkirtSlotOwner other)
        {
            int cmp = ((int)Kind).CompareTo((int)other.Kind);
            if (cmp != 0) return cmp;
            cmp = Index.CompareTo(other.Index);
            if (cmp != 0) return cmp;
            return IsAmbiguous.CompareTo(other.IsAmbiguous);
        }

        public override string ToString()
        {
            if (IsAmbiguous) return "Ambiguous";
            if (!IsValid) return "Unknown";
            return Kind + ":" + Index;
        }
    }

    /// <summary>検出 Include フラグのスナップショット（B1 / B5）。</summary>
    public struct SkirtIncludeFlags : IEquatable<SkirtIncludeFlags>
    {
        public bool IncludeTopClothes;
        public bool IncludeBotClothes;
        public bool IncludeAccessorySkirts;

        public SkirtIncludeFlags(bool includeTopClothes, bool includeBotClothes, bool includeAccessorySkirts)
        {
            IncludeTopClothes = includeTopClothes;
            IncludeBotClothes = includeBotClothes;
            IncludeAccessorySkirts = includeAccessorySkirts;
        }

        public static SkirtIncludeFlags AllIncluded
        {
            get { return new SkirtIncludeFlags(true, true, true); }
        }

        /// <summary>所有者が現在の Include 設定で駆動許可されているか。不明・重複は常に false（保護側）。</summary>
        public bool IsOwnerIncluded(SkirtSlotOwner owner)
        {
            if (!owner.IsValid) return false;
            if (owner.Kind == SkirtSlotOwnerKind.Cloth)
            {
                if (owner.Index == 0) return IncludeTopClothes;
                if (owner.Index == 1) return IncludeBotClothes;
                return true;
            }
            if (owner.Kind == SkirtSlotOwnerKind.Accessory)
            {
                return IncludeAccessorySkirts;
            }
            return false;
        }

        /// <summary>SlotKey から所有者を復元して Include 許可を判定する。不明キーは false（保護側）。</summary>
        public bool IsSlotKeyIncluded(string slotKey)
        {
            SkirtSlotOwner owner;
            if (!SkirtDetectionMergeLogic.TryParseSlotKeyOwner(slotKey, out owner))
                return false;
            return IsOwnerIncluded(owner);
        }

        /// <summary>構築時スナップショットから 1 つ以上が除外方向（true → false）へ変化したか（B5）。</summary>
        public bool HasExclusionChangeFrom(SkirtIncludeFlags builtFlags)
        {
            return (builtFlags.IncludeTopClothes && !IncludeTopClothes)
                || (builtFlags.IncludeBotClothes && !IncludeBotClothes)
                || (builtFlags.IncludeAccessorySkirts && !IncludeAccessorySkirts);
        }

        public bool Equals(SkirtIncludeFlags other)
        {
            return IncludeTopClothes == other.IncludeTopClothes
                && IncludeBotClothes == other.IncludeBotClothes
                && IncludeAccessorySkirts == other.IncludeAccessorySkirts;
        }

        public override bool Equals(object obj)
        {
            return obj is SkirtIncludeFlags && Equals((SkirtIncludeFlags)obj);
        }

        public override int GetHashCode()
        {
            return (IncludeTopClothes ? 1 : 0)
                 | (IncludeBotClothes ? 2 : 0)
                 | (IncludeAccessorySkirts ? 4 : 0);
        }

        public static bool operator ==(SkirtIncludeFlags a, SkirtIncludeFlags b) { return a.Equals(b); }
        public static bool operator !=(SkirtIncludeFlags a, SkirtIncludeFlags b) { return !a.Equals(b); }
    }

    /// <summary>
    /// 階層 sibling index 列＋部品順＋名前による決定論的全順序キー（B4）。
    /// HashSet 反復順や入力列挙順に依存しない厳密な全順序を提供する。
    /// </summary>
    public sealed class SkirtHierarchyOrderKey : IComparable<SkirtHierarchyOrderKey>, IEquatable<SkirtHierarchyOrderKey>
    {
        public readonly int[] SiblingPath;
        public readonly int ComponentOrder;
        public readonly string FallbackName;

        public SkirtHierarchyOrderKey(int[] siblingPath, int componentOrder = 0, string fallbackName = "")
        {
            SiblingPath = siblingPath ?? new int[0];
            ComponentOrder = componentOrder;
            FallbackName = fallbackName ?? string.Empty;
        }

        public int CompareTo(SkirtHierarchyOrderKey other)
        {
            if (ReferenceEquals(this, other)) return 0;
            if (other == null) return 1;

            int minLen = SiblingPath.Length < other.SiblingPath.Length ? SiblingPath.Length : other.SiblingPath.Length;
            for (int i = 0; i < minLen; i++)
            {
                int cmp = SiblingPath[i].CompareTo(other.SiblingPath[i]);
                if (cmp != 0) return cmp;
            }
            int lenCmp = SiblingPath.Length.CompareTo(other.SiblingPath.Length);
            if (lenCmp != 0) return lenCmp;

            int compCmp = ComponentOrder.CompareTo(other.ComponentOrder);
            if (compCmp != 0) return compCmp;

            return string.CompareOrdinal(FallbackName, other.FallbackName);
        }

        public bool Equals(SkirtHierarchyOrderKey other)
        {
            return CompareTo(other) == 0;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as SkirtHierarchyOrderKey);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                for (int i = 0; i < SiblingPath.Length; i++) hash = hash * 31 + SiblingPath[i];
                hash = hash * 31 + ComponentOrder;
                hash = hash * 31 + StringComparer.Ordinal.GetHashCode(FallbackName);
                return hash;
            }
        }
    }

    /// <summary>
    /// 最近接スロット境界マップ（B1）。
    /// 同一ノードに異なる所有者が重複登録された場合は <see cref="SkirtSlotOwner.Ambiguous"/> へ倒し、
    /// 入れ子配置では最も近い祖先境界の所有者を返す。
    /// </summary>
    public sealed class SkirtSlotBoundaryMap<TNode> where TNode : class
    {
        private readonly Dictionary<TNode, SkirtSlotOwner> _boundaries;

        public SkirtSlotBoundaryMap(IEqualityComparer<TNode> comparer = null)
        {
            _boundaries = new Dictionary<TNode, SkirtSlotOwner>(comparer ?? ReferenceEqualityComparer<TNode>.Instance);
        }

        public void Register(TNode boundaryNode, SkirtSlotOwner owner)
        {
            if (boundaryNode == null) return;
            SkirtSlotOwner existing;
            if (_boundaries.TryGetValue(boundaryNode, out existing))
            {
                if (!existing.Equals(owner))
                {
                    _boundaries[boundaryNode] = SkirtSlotOwner.Ambiguous;
                }
            }
            else
            {
                _boundaries[boundaryNode] = owner;
            }
        }

        /// <summary>
        /// ChaAccessoryComponent 等の逆引きアクセサリ境界を登録する（B1）。
        /// resolvedAccessoryIndex &gt;= 0 なら Accessory:idx として登録する。
        /// resolvedAccessoryIndex &lt; 0 の場合、既に有効な Accessory 親境界配下にあれば
        /// （例: ca_slot03 の子 GameObject に付いた ChaAccessoryComponent）Ambiguous で上書きせずスキップし、
        /// 親に有効な Accessory 境界が無い場合のみ Ambiguous（保護側）を登録する。
        /// </summary>
        public void RegisterAccessoryComponentBoundary(
            TNode componentNode,
            int resolvedAccessoryIndex,
            Func<TNode, TNode> getParent,
            int maxHops = 256)
        {
            if (componentNode == null) return;
            if (resolvedAccessoryIndex >= 0)
            {
                Register(componentNode, new SkirtSlotOwner(SkirtSlotOwnerKind.Accessory, resolvedAccessoryIndex));
                return;
            }

            var existing = ResolveNearestOwner(componentNode, getParent, maxHops);
            if (existing.IsValid && existing.Kind == SkirtSlotOwnerKind.Accessory)
            {
                return;
            }

            Register(componentNode, SkirtSlotOwner.Ambiguous);
        }

        public SkirtSlotOwner ResolveNearestOwner(TNode startNode, Func<TNode, TNode> getParent, int maxHops = 256)
        {
            if (startNode == null || getParent == null) return SkirtSlotOwner.Unknown;
            TNode cur = startNode;
            int hops = 0;
            while (cur != null && hops++ < maxHops)
            {
                SkirtSlotOwner owner;
                if (_boundaries.TryGetValue(cur, out owner))
                {
                    return owner;
                }
                cur = getParent(cur);
            }
            return SkirtSlotOwner.Unknown;
        }
    }

    /// <summary>参照同一性比較子（.NET 3.5 互換）。</summary>
    public sealed class ReferenceEqualityComparer<T> : IEqualityComparer<T> where T : class
    {
        public static readonly ReferenceEqualityComparer<T> Instance = new ReferenceEqualityComparer<T>();

        private ReferenceEqualityComparer() { }

        public bool Equals(T x, T y) { return ReferenceEquals(x, y); }
        public int GetHashCode(T obj) { return obj == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj); }
    }

    /// <summary>未分離共有スロットの連結成分マージ入力 1 スロット分（B3 / B4）。</summary>
    public sealed class SkirtMergeUnit<TRoot, TCloth, TRenderer, TDb, TCollider>
        where TRoot : class
        where TCloth : class
        where TRenderer : class
        where TDb : class
        where TCollider : class
    {
        public string SlotKey = string.Empty;
        public string PhysicsGroupId = string.Empty;
        public int ExplicitMaxDepth;
        public TCloth ClothObject;
        public readonly List<TRoot> Roots = new List<TRoot>();
        public readonly List<TRenderer> Renderers = new List<TRenderer>();
        public readonly List<TDb> DirectDbs = new List<TDb>();
        public readonly List<TCollider> DirectColliders = new List<TCollider>();
    }

    /// <summary>連結成分マージ＋決定論的全順序集約の結果 1 成分分（B3 / B4）。</summary>
    public sealed class SkirtMergedComponent<TRoot, TCloth, TRenderer, TDb, TCollider>
        where TRoot : class
        where TCloth : class
        where TRenderer : class
        where TDb : class
        where TCollider : class
    {
        public string RepresentativeSlotKey = string.Empty;
        public string PhysicsGroupId = string.Empty;
        public int ExplicitMaxDepth;
        public TCloth RepresentativeClothObject;
        public readonly List<string> SlotKeys = new List<string>();
        public readonly List<TCloth> ClothObjects = new List<TCloth>();
        public readonly List<TRenderer> Renderers = new List<TRenderer>();
        public readonly List<TRoot> Roots = new List<TRoot>();
        public readonly List<TDb> ReferenceDbs = new List<TDb>();
        public readonly List<TDb> OwnedDbs = new List<TDb>();
        public readonly List<TCollider> Colliders = new List<TCollider>();
    }

    /// <summary>
    /// 複数成分に跨る DynamicBone の単一停止・復元責任者（B2 / B3）。
    /// 保護対象 DB は登録せず、複数成分が共有する DB は最初の取得時にのみ元の enabled を保存し、
    /// 全利用成分が解放されたタイミングで 1 回だけ復元する。
    /// </summary>
    public sealed class SkirtSharedDbLeaseRegistry<TDb> where TDb : class
    {
        private sealed class LeaseEntry
        {
            public bool OriginalEnabled;
            public int RefCount;
        }

        private readonly Dictionary<TDb, LeaseEntry> _leases;
        private readonly Func<TDb, bool> _isAlive;
        private readonly Func<TDb, bool> _getEnabled;
        private readonly Action<TDb, bool> _setEnabled;

        public SkirtSharedDbLeaseRegistry(
            Func<TDb, bool> isAlive,
            Func<TDb, bool> getEnabled,
            Action<TDb, bool> setEnabled,
            IEqualityComparer<TDb> comparer = null)
        {
            if (isAlive == null) throw new ArgumentNullException("isAlive");
            if (getEnabled == null) throw new ArgumentNullException("getEnabled");
            if (setEnabled == null) throw new ArgumentNullException("setEnabled");
            _isAlive = isAlive;
            _getEnabled = getEnabled;
            _setEnabled = setEnabled;
            _leases = new Dictionary<TDb, LeaseEntry>(comparer ?? ReferenceEqualityComparer<TDb>.Instance);
        }

        public int ActiveLeaseCount { get { return _leases.Count; } }

        public bool IsManaged(TDb db)
        {
            if (db == null) return false;
            LeaseEntry entry;
            return _leases.TryGetValue(db, out entry) && entry.RefCount > 0;
        }

        public int GetRefCount(TDb db)
        {
            if (db == null) return 0;
            LeaseEntry entry;
            return _leases.TryGetValue(db, out entry) ? entry.RefCount : 0;
        }

        /// <summary>
        /// 成分が 1 件の DB の停止権を取得する。初回の取得でのみ元の enabled を記録して false にする。
        /// </summary>
        public bool Acquire(TDb db)
        {
            if (db == null || !_isAlive(db)) return false;
            LeaseEntry entry;
            if (!_leases.TryGetValue(db, out entry))
            {
                entry = new LeaseEntry
                {
                    OriginalEnabled = _getEnabled(db),
                    RefCount = 1
                };
                _leases[db] = entry;
                _setEnabled(db, false);
            }
            else
            {
                entry.RefCount++;
                _setEnabled(db, false);
            }
            return true;
        }

        /// <summary>FK 復帰時等に現在リース保持中の DB のみを再停止する。</summary>
        public void ReapplyDisableIfManaged(TDb db)
        {
            if (db == null || !_isAlive(db)) return;
            LeaseEntry entry;
            if (_leases.TryGetValue(db, out entry) && entry.RefCount > 0)
            {
                _setEnabled(db, false);
            }
        }

        /// <summary>
        /// 成分の終了時に DB リースを解放する。参照カウントが 0 になったときのみ復元する。
        /// </summary>
        public void Release(TDb db, bool restoreDynamicBone)
        {
            if (db == null) return;
            LeaseEntry entry;
            if (!_leases.TryGetValue(db, out entry)) return;

            entry.RefCount--;
            if (entry.RefCount > 0) return;

            _leases.Remove(db);
            if (restoreDynamicBone && _isAlive(db))
            {
                _setEnabled(db, entry.OriginalEnabled);
            }
        }

        public void CollectManaged(HashSet<TDb> target)
        {
            if (target == null) return;
            foreach (var kv in _leases)
            {
                if (kv.Key != null && kv.Value.RefCount > 0 && _isAlive(kv.Key))
                {
                    target.Add(kv.Key);
                }
            }
        }

        public void ClearWithoutRestore()
        {
            _leases.Clear();
        }
    }

    /// <summary>
    /// R04: DetachedSlotHandle 生成・張替え・Dispose の二段例外安全トランザクション。
    /// 根は初期化前に登録、SMR は代入前に復元記録を確保し、Dispose は個別例外で後続復元・破棄を止めない。
    /// </summary>
    public sealed class SkirtDetachedTransaction<TRoot, TSmr, TBone>
        where TRoot : class
        where TSmr : class
        where TBone : class
    {
        public sealed class SmrSnapshot
        {
            public TSmr Renderer;
            public TBone[] OriginalBones;
            public TBone[] DetachedBones;
        }

        public sealed class DisposeFailure
        {
            public string TargetKind;
            public int Index;
            public Exception Error;
        }

        private readonly List<TRoot> _createdRoots = new List<TRoot>();
        private readonly List<SmrSnapshot> _snapshots = new List<SmrSnapshot>();
        private readonly List<DisposeFailure> _disposeFailures = new List<DisposeFailure>();
        private bool _disposed;

        public IList<TRoot> CreatedRoots { get { return _createdRoots; } }
        public IList<SmrSnapshot> Snapshots { get { return _snapshots; } }
        public IList<DisposeFailure> DisposeFailures { get { return _disposeFailures; } }
        public bool IsDisposed { get { return _disposed; } }

        /// <summary>根の初期化・SetParent より前に解放一覧へ登録する。</summary>
        public void RegisterRootBeforeInit(TRoot root)
        {
            if (root != null) _createdRoots.Add(root);
        }

        /// <summary>
        /// SMR の bones 代入より前に復元記録を確保し、代入と読戻し検証を行う。
        /// 読戻しで原ボーンが残る・配列長不一致等の不整合があれば false を返す。
        /// </summary>
        public bool BindSmrWithPreSnapshot(
            TSmr smr,
            TBone[] originalCopy,
            TBone[] detachedBones,
            Action<TSmr, TBone[]> assignBones,
            Func<TSmr, TBone[]> readBackBones,
            IEqualityComparer<TBone> boneComparer = null)
        {
            if (smr == null || originalCopy == null || detachedBones == null || assignBones == null)
                return false;

            var snap = new SmrSnapshot
            {
                Renderer = smr,
                OriginalBones = originalCopy,
                DetachedBones = detachedBones
            };
            // R04 絶対条件: bones 代入より前に復元スナップショットを確定登録する。
            _snapshots.Add(snap);

            assignBones(smr, detachedBones);

            if (readBackBones != null)
            {
                var actual = readBackBones(smr);
                if (!AreBoneArraysEqual(actual, detachedBones, boneComparer ?? ReferenceEqualityComparer<TBone>.Instance))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 個別 SMR の復元例外・個別根の破棄例外を捕捉しつつ、残りの全 SMR 復元と全根破棄を完遂する（R04）。
        /// 冪等（2 回目以降は何もしない）。
        /// </summary>
        public void DisposeResilient(
            Func<TSmr, bool> isSmrAlive,
            Action<TSmr, TBone[]> restoreSmrBones,
            Func<TRoot, bool> isRootAlive,
            Action<TRoot> destroyRoot)
        {
            if (_disposed) return;
            _disposed = true;

            for (int i = _snapshots.Count - 1; i >= 0; i--)
            {
                var snap = _snapshots[i];
                if (snap == null || snap.Renderer == null || snap.OriginalBones == null) continue;
                try
                {
                    if (isSmrAlive == null || isSmrAlive(snap.Renderer))
                    {
                        if (restoreSmrBones != null)
                        {
                            restoreSmrBones(snap.Renderer, snap.OriginalBones);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _disposeFailures.Add(new DisposeFailure
                    {
                        TargetKind = "SMR",
                        Index = i,
                        Error = ex
                    });
                }
            }

            for (int i = _createdRoots.Count - 1; i >= 0; i--)
            {
                var root = _createdRoots[i];
                if (root == null) continue;
                try
                {
                    if (isRootAlive == null || isRootAlive(root))
                    {
                        if (destroyRoot != null)
                        {
                            destroyRoot(root);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _disposeFailures.Add(new DisposeFailure
                    {
                        TargetKind = "Root",
                        Index = i,
                        Error = ex
                    });
                }
            }
        }

        public static bool AreBoneArraysEqual(TBone[] a, TBone[] b, IEqualityComparer<TBone> comparer)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            var cmp = comparer ?? ReferenceEqualityComparer<TBone>.Instance;
            for (int i = 0; i < a.Length; i++)
            {
                if (!cmp.Equals(a[i], b[i])) return false;
            }
            return true;
        }
    }

    /// <summary>
    /// R04: Detect → Build 移管時の未移管ハンドル自動回収スコープ。
    /// Transfer されなかったハンドルは Dispose() 時に逆順で確実解放される。
    /// </summary>
    public sealed class SkirtHandleTransferScope<THandle> : IDisposable
        where THandle : class, IDisposable
    {
        private readonly List<THandle> _pending = new List<THandle>();

        public int PendingCount { get { return _pending.Count; } }

        public void Track(THandle handle)
        {
            if (handle == null) return;
            for (int i = 0; i < _pending.Count; i++)
            {
                if (ReferenceEquals(_pending[i], handle)) return;
            }
            _pending.Add(handle);
        }

        /// <summary>移管が完了したハンドルを回収対象から外す。</summary>
        public bool MarkTransferred(THandle handle)
        {
            if (handle == null) return false;
            for (int i = 0; i < _pending.Count; i++)
            {
                if (ReferenceEquals(_pending[i], handle))
                {
                    _pending.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        /// <summary>全ハンドルを移管済みとする（Detect の正常返却時など）。</summary>
        public void MarkAllTransferred()
        {
            _pending.Clear();
        }

        public void Dispose()
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                var h = _pending[i];
                if (h == null) continue;
                try
                {
                    h.Dispose();
                }
                catch (Exception)
                {
                    // 1 件の Dispose 例外で後続の未移管ハンドル回収を止めない。
                }
            }
            _pending.Clear();
        }
    }

    /// <summary>
    /// 検出所有権・OFF 保護集合・複製骨フィルタ変換・連結成分マージ・決定論的全順序・DB フィルタ選定・
    /// Include 除外変更判定をまとめる純 C# コア（Unity 非依存 / C# 7.3 / .NET 3.5 互換）。
    /// Task 1A-2（B1〜B5, R03〜R04, D5）および回帰テスト ad2 / ad3 の単一の真実。
    /// </summary>
    public static class SkirtDetectionMergeLogic
    {
        /// <summary>
        /// P2-08: 複製子 GO の親付け前区間の局所所有。
        /// 生成直後から親付け成立までを一時的に所有し、途中例外で未登録かつ親なしとなった孤児を即時破棄する。
        /// </summary>
        public static TNode CreateChildWithLocalOwnership<TNode>(
            Func<TNode> create,
            Action<TNode> attachToParent,
            Action<TNode> destroyOrphan)
            where TNode : class
        {
            if (create == null || attachToParent == null) throw new ArgumentNullException("create");
            TNode node = create();
            bool attached = false;
            try
            {
                attachToParent(node);
                attached = true;
            }
            finally
            {
                if (!attached && destroyOrphan != null) destroyOrphan(node);
            }
            return node;
        }

        /// <summary>SlotKey 文字列（Cloth:N / Acc:N / Mod:Cloth:N:... / Mod:Acc:N:...）から所有者を復元する。</summary>
        public static bool TryParseSlotKeyOwner(string slotKey, out SkirtSlotOwner owner)
        {
            owner = SkirtSlotOwner.Unknown;
            if (string.IsNullOrEmpty(slotKey)) return false;

            string work = slotKey;
            if (work.StartsWith("Mod:", StringComparison.Ordinal))
            {
                work = work.Substring(4);
            }

            SkirtSlotOwnerKind kind;
            int numStart;
            if (work.StartsWith("Cloth:", StringComparison.Ordinal))
            {
                kind = SkirtSlotOwnerKind.Cloth;
                numStart = 6;
            }
            else if (work.StartsWith("Acc:", StringComparison.Ordinal))
            {
                kind = SkirtSlotOwnerKind.Accessory;
                numStart = 4;
            }
            else
            {
                return false;
            }

            if (numStart >= work.Length) return false;
            int idx = 0;
            int digits = 0;
            int pos = numStart;
            while (pos < work.Length && work[pos] >= '0' && work[pos] <= '9' && digits < 7)
            {
                idx = idx * 10 + (work[pos] - '0');
                pos++;
                digits++;
            }
            if (digits == 0) return false;
            if (pos < work.Length && work[pos] != ':') return false;

            owner = new SkirtSlotOwner(kind, idx);
            return true;
        }

        /// <summary>
        /// 保護観測用 SMR（Unknown:Protected 等）から、実際に影響を受ける体側スカート骨だけを収集する（B1 / B2）。
        /// 素体・顔・髪等の非スロット階層は除外し、読み取り可能メッシュかつ頂点ウェイトが存在する場合は
        /// weight &gt; 0f の頂点影響があるボーンのみを採用する（フルスケルトンのウェイト 0 誤保護を防止）。
        /// 非可読メッシュまたはウェイト未保持の場合のみ bones 全件フォールバックを使用する。
        /// </summary>
        public static List<TBone> CollectProtectedSkirtBonesFromSmr<TBone>(
            bool isExcludedNonSlotHierarchy,
            IList<TBone> bones,
            Func<TBone, bool> isBodySkirtBone,
            bool hasReadableWeights,
            int weightCount,
            Action<int, bool[]> markUsedBonesForVertex)
            where TBone : class
        {
            var result = new List<TBone>();
            if (isExcludedNonSlotHierarchy || bones == null || bones.Count == 0 || isBodySkirtBone == null)
                return result;

            if (hasReadableWeights && weightCount > 0 && markUsedBonesForVertex != null)
            {
                var used = new bool[bones.Count];
                for (int v = 0; v < weightCount; v++)
                {
                    markUsedBonesForVertex(v, used);
                }
                for (int b = 0; b < bones.Count; b++)
                {
                    var bone = bones[b];
                    if (bone != null && used[b] && isBodySkirtBone(bone))
                    {
                        result.Add(bone);
                    }
                }
                return result;
            }

            for (int b = 0; b < bones.Count; b++)
            {
                var bone = bones[b];
                if (bone != null && isBodySkirtBone(bone))
                {
                    result.Add(bone);
                }
            }
            return result;
        }

        /// <summary>1 頂点分の 4 ウェイトから範囲内かつ weight &gt; 0f のボーン添字へ印を付ける（範囲外 index は無視）。</summary>
        public static void MarkPositiveBoneWeights(
            bool[] used,
            int boneIndex0, float weight0,
            int boneIndex1, float weight1,
            int boneIndex2, float weight2,
            int boneIndex3, float weight3)
        {
            if (used == null) return;
            uint len = (uint)used.Length;
            if (weight0 > 0f && (uint)boneIndex0 < len) used[boneIndex0] = true;
            if (weight1 > 0f && (uint)boneIndex1 < len) used[boneIndex1] = true;
            if (weight2 > 0f && (uint)boneIndex2 < len) used[boneIndex2] = true;
            if (weight3 > 0f && (uint)boneIndex3 < len) used[boneIndex3] = true;
        }

        /// <summary>
        /// UI 左ペインで「所属中」または「再割当可能」として表示・操作してよいスロットか（B1）。
        /// Include OFF のスロットは SlotAssignments を保持したまま UI の所属・再割当対象から外す。
        /// </summary>
        public static bool IsSlotActiveInUi(
            SkirtSlotOwner owner,
            string slotKey,
            SkirtIncludeFlags includeFlags,
            bool excludedByInclude)
        {
            if (excludedByInclude) return false;
            if (owner.IsValid) return includeFlags.IsOwnerIncluded(owner);
            return includeFlags.IsSlotKeyIncluded(slotKey);
        }

        /// <summary>
        /// Assign タブで「一本鎖アクセサリ（Single-Chain Accessories）」折りたたみ欄へ分類すべきか。
        /// 共用体側スカート（SharedBodySkirt、ChainCount == 0）は独立ボーンではないため除外し、
        /// 独立ボーン系かつ 1 本鎖（ChainCount == 1）のみを単鎖カテゴリへ分類する。
        /// </summary>
        public static bool IsSingleChainUiSlot(bool isIndependent, int chainCount)
        {
            return isIndependent && chainCount == 1;
        }

        /// <summary>
        /// B5: Include の除外方向変更時に、MoreAccessories 待機前にこの既存実体を解放すべきか判定する。
        /// 除外対象キーを 1 つでも含む実体、または共有体側成分（他スロットと cf_j_sk_* を共有し得るため）を解放対象とする。
        /// </summary>
        public static bool ShouldReleaseInstanceOnIncludeExclusion(
            SkirtIncludeFlags builtFlags,
            SkirtIncludeFlags currentFlags,
            bool isStandardSkirt,
            string primarySlotKey,
            IList<string> slotKeys)
        {
            if (!currentFlags.HasExclusionChangeFrom(builtFlags)) return false;
            if (isStandardSkirt) return true;

            bool checkedAnyKey = false;
            if (slotKeys != null)
            {
                for (int i = 0; i < slotKeys.Count; i++)
                {
                    string key = slotKeys[i];
                    if (string.IsNullOrEmpty(key)) continue;
                    checkedAnyKey = true;
                    if (!currentFlags.IsSlotKeyIncluded(key)) return true;
                }
            }
            if (!string.IsNullOrEmpty(primarySlotKey))
            {
                checkedAnyKey = true;
                if (!currentFlags.IsSlotKeyIncluded(primarySlotKey)) return true;
            }
            // キー不明な実体は安全側（解放）へ倒す。
            return !checkedAnyKey;
        }

        /// <summary>
        /// B2: OFF 側参照ボーン集合から、保護すべき原骨集合と保護すべき DynamicBone 集合を算出する。
        /// </summary>
        public static void ComputeProtectionSets<TNode, TDb>(
            IEnumerable<TNode> offReferencedBones,
            Func<TNode, TNode> getParent,
            Func<TNode, bool> isSkirtHierarchyBone,
            IList<TDb> allCandidateDbs,
            Func<TDb, SkirtSlotOwner> getDbOwner,
            SkirtIncludeFlags includeFlags,
            Func<TDb, TNode> getDbRoot,
            Func<TDb, IEnumerable<TNode>> getDbDrivenNodes,
            out HashSet<TNode> protectedBones,
            out HashSet<TDb> protectedDbs,
            IEqualityComparer<TNode> nodeComparer = null,
            IEqualityComparer<TDb> dbComparer = null)
            where TNode : class
            where TDb : class
        {
            var nCmp = nodeComparer ?? ReferenceEqualityComparer<TNode>.Instance;
            var dCmp = dbComparer ?? ReferenceEqualityComparer<TDb>.Instance;
            protectedBones = new HashSet<TNode>(nCmp);
            protectedDbs = new HashSet<TDb>(dCmp);

            if (offReferencedBones != null)
            {
                foreach (var bone in offReferencedBones)
                {
                    if (bone == null) continue;
                    protectedBones.Add(bone);
                    if (getParent != null && isSkirtHierarchyBone != null)
                    {
                        TNode cur = bone;
                        int guard = 0;
                        while (cur != null && guard++ < 256)
                        {
                            protectedBones.Add(cur);
                            TNode p = getParent(cur);
                            if (p == null || !isSkirtHierarchyBone(p)) break;
                            cur = p;
                        }
                    }
                }
            }

            if (allCandidateDbs == null) return;

            for (int i = 0; i < allCandidateDbs.Count; i++)
            {
                var db = allCandidateDbs[i];
                if (db == null) continue;

                // 1. 所有者が Include OFF / 不明 / 重複の DB は必ず保護対象（停止不可）。
                if (getDbOwner != null)
                {
                    var owner = getDbOwner(db);
                    if (!includeFlags.IsOwnerIncluded(owner))
                    {
                        protectedDbs.Add(db);
                        continue;
                    }
                }

                // 2. DB の実駆動先（到達範囲）が保護原骨と交差する場合も保護対象（例: Top OFF + Bot ON 唯一共有 DB）。
                if (protectedBones.Count == 0) continue;

                bool drivesProtected = false;
                if (getDbDrivenNodes != null)
                {
                    var driven = getDbDrivenNodes(db);
                    if (driven != null)
                    {
                        foreach (var node in driven)
                        {
                            if (node != null && protectedBones.Contains(node))
                            {
                                drivesProtected = true;
                                break;
                            }
                        }
                    }
                }
                else if (getDbRoot != null && getParent != null)
                {
                    TNode dbRoot = getDbRoot(db);
                    if (dbRoot != null)
                    {
                        foreach (var pb in protectedBones)
                        {
                            if (IsSameOrDescendant(pb, dbRoot, getParent, nCmp))
                            {
                                drivesProtected = true;
                                break;
                            }
                        }
                    }
                }

                if (drivesProtected)
                {
                    protectedDbs.Add(db);
                }
            }
        }

        /// <summary>
        /// R03: 元 DB の除外／非回転ボーン集合を origToClone 対応表で複製側参照へ変換する。
        /// </summary>
        public static HashSet<TNode> TranslateFilterSet<TNode>(
            IEnumerable<TNode> originalNodes,
            IDictionary<TNode, TNode> origToClone,
            IEqualityComparer<TNode> comparer = null)
            where TNode : class
        {
            var cmp = comparer ?? ReferenceEqualityComparer<TNode>.Instance;
            var result = new HashSet<TNode>(cmp);
            if (originalNodes == null) return result;

            if (origToClone == null)
            {
                foreach (var n in originalNodes)
                {
                    if (n != null) result.Add(n);
                }
                return result;
            }

            foreach (var n in originalNodes)
            {
                if (n == null) continue;
                TNode cloned;
                if (origToClone.TryGetValue(n, out cloned) && cloned != null)
                {
                    result.Add(cloned);
                }
            }
            return result;
        }

        /// <summary>
        /// B4 / R03: 原根に対する担当 DB を「根完全一致 → 最近祖先 → 決定論的固定順位」で選定する。
        /// <paramref name="orderedDbs"/> は事前に決定論的全順序（<see cref="SkirtHierarchyOrderKey"/>）で整列済みであること。
        /// 該当 DB が無い場合は -1 を返す。
        /// </summary>
        public static int SelectResponsibleDbIndex<TNode, TDb>(
            TNode originalChainRoot,
            IList<TDb> orderedDbs,
            Func<TDb, TNode> getDbRoot,
            Func<TNode, TNode> getParent,
            IEqualityComparer<TNode> nodeComparer = null)
            where TNode : class
            where TDb : class
        {
            if (originalChainRoot == null || orderedDbs == null || orderedDbs.Count == 0 || getDbRoot == null)
                return -1;

            var cmp = nodeComparer ?? ReferenceEqualityComparer<TNode>.Instance;
            int bestIndex = -1;
            int bestDistance = int.MaxValue;

            for (int i = 0; i < orderedDbs.Count; i++)
            {
                var db = orderedDbs[i];
                if (db == null) continue;
                TNode dbRoot = getDbRoot(db);
                if (dbRoot == null) continue;

                int dist = ComputeAncestorDistance(originalChainRoot, dbRoot, getParent, cmp);
                if (dist < 0) continue;

                // 厳密に小さい距離のみ更新（同距離は orderedDbs の先頭＝決定論的固定順位を維持）。
                if (dist < bestDistance)
                {
                    bestDistance = dist;
                    bestIndex = i;
                    if (bestDistance == 0) break; // 根完全一致かつ決定論的最上位
                }
            }

            return bestIndex;
        }

        /// <summary>node == ancestor なら 0、k 代目の祖先なら k、祖先でなければ -1。</summary>
        public static int ComputeAncestorDistance<TNode>(
            TNode node,
            TNode ancestor,
            Func<TNode, TNode> getParent,
            IEqualityComparer<TNode> comparer = null,
            int maxHops = 256)
            where TNode : class
        {
            if (node == null || ancestor == null) return -1;
            var cmp = comparer ?? ReferenceEqualityComparer<TNode>.Instance;
            if (cmp.Equals(node, ancestor)) return 0;
            if (getParent == null) return -1;

            TNode cur = getParent(node);
            int dist = 1;
            while (cur != null && dist <= maxHops)
            {
                if (cmp.Equals(cur, ancestor)) return dist;
                cur = getParent(cur);
                dist++;
            }
            return -1;
        }

        public static bool IsSameOrDescendant<TNode>(
            TNode node,
            TNode ancestor,
            Func<TNode, TNode> getParent,
            IEqualityComparer<TNode> comparer = null,
            int maxHops = 256)
            where TNode : class
        {
            return ComputeAncestorDistance(node, ancestor, getParent, comparer, maxHops) >= 0;
        }

        /// <summary>
        /// B3 / B4: 同一未分離 PhysicsGroupId 内の共有スロット候補群を根の参照一致で連結成分統合し、
        /// 成分完成後に 1 回だけ決定論的全順序で集約する。
        /// 入力順の順列に完全に不変な結果を返す。
        /// </summary>
        public static List<SkirtMergedComponent<TRoot, TCloth, TRenderer, TDb, TCollider>> MergeConnectedComponents<TRoot, TCloth, TRenderer, TDb, TCollider>(
            IList<SkirtMergeUnit<TRoot, TCloth, TRenderer, TDb, TCollider>> units,
            IList<TDb> allStandardDbs,
            HashSet<TDb> protectedDbs,
            Func<TDb, TRoot> getDbRoot,
            Func<TDb, IEnumerable<TCollider>> getDbColliders,
            Func<TRoot, TRoot> getRootParent,
            Func<TRoot, SkirtHierarchyOrderKey> getRootOrderKey,
            Func<TCloth, SkirtHierarchyOrderKey> getClothOrderKey,
            Func<TRenderer, SkirtHierarchyOrderKey> getRendererOrderKey,
            Func<TDb, SkirtHierarchyOrderKey> getDbOrderKey,
            Func<TCollider, SkirtHierarchyOrderKey> getColliderOrderKey,
            IEqualityComparer<TRoot> rootComparer = null,
            IEqualityComparer<TCloth> clothComparer = null,
            IEqualityComparer<TRenderer> rendererComparer = null,
            IEqualityComparer<TDb> dbComparer = null,
            IEqualityComparer<TCollider> colliderComparer = null)
            where TRoot : class
            where TCloth : class
            where TRenderer : class
            where TDb : class
            where TCollider : class
        {
            var result = new List<SkirtMergedComponent<TRoot, TCloth, TRenderer, TDb, TCollider>>();
            if (units == null || units.Count == 0) return result;

            var rCmp = rootComparer ?? ReferenceEqualityComparer<TRoot>.Instance;
            var cCmp = clothComparer ?? ReferenceEqualityComparer<TCloth>.Instance;
            var smrCmp = rendererComparer ?? ReferenceEqualityComparer<TRenderer>.Instance;
            var dbCmp = dbComparer ?? ReferenceEqualityComparer<TDb>.Instance;
            var colCmp = colliderComparer ?? ReferenceEqualityComparer<TCollider>.Instance;

            int n = units.Count;
            var parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;

            // 同一 PhysicsGroupId 内でのみ、共通の根 Transform を持つユニットを Union する。
            var firstUnitByGroupAndRoot = new Dictionary<string, Dictionary<TRoot, int>>(StringComparer.Ordinal);
            for (int i = 0; i < n; i++)
            {
                var u = units[i];
                if (u == null || string.IsNullOrEmpty(u.PhysicsGroupId) || u.Roots.Count == 0) continue;

                Dictionary<TRoot, int> rootToUnit;
                if (!firstUnitByGroupAndRoot.TryGetValue(u.PhysicsGroupId, out rootToUnit))
                {
                    rootToUnit = new Dictionary<TRoot, int>(rCmp);
                    firstUnitByGroupAndRoot[u.PhysicsGroupId] = rootToUnit;
                }

                for (int r = 0; r < u.Roots.Count; r++)
                {
                    var root = u.Roots[r];
                    if (root == null) continue;
                    int existingIdx;
                    if (rootToUnit.TryGetValue(root, out existingIdx))
                    {
                        Union(parent, existingIdx, i);
                    }
                    else
                    {
                        rootToUnit[root] = i;
                    }
                }
            }

            // 連結成分ごとにユニット添字をまとめる。
            var membersByRep = new Dictionary<int, List<int>>();
            for (int i = 0; i < n; i++)
            {
                var u = units[i];
                if (u == null || string.IsNullOrEmpty(u.PhysicsGroupId) || u.Roots.Count == 0) continue;
                int rep = Find(parent, i);
                List<int> list;
                if (!membersByRep.TryGetValue(rep, out list))
                {
                    list = new List<int>();
                    membersByRep[rep] = list;
                }
                list.Add(i);
            }

            // 成分完成後に 1 回だけ集約する（B4）。
            foreach (var kv in membersByRep)
            {
                var memberIndices = kv.Value;
                var comp = new SkirtMergedComponent<TRoot, TCloth, TRenderer, TDb, TCollider>();

                var slotKeySet = new HashSet<string>(StringComparer.Ordinal);
                var clothBySlotKey = new Dictionary<string, TCloth>(StringComparer.Ordinal);
                var clothSet = new HashSet<TCloth>(cCmp);
                var rendererSet = new HashSet<TRenderer>(smrCmp);
                var rootSet = new HashSet<TRoot>(rCmp);
                var dbSet = new HashSet<TDb>(dbCmp);
                var colSet = new HashSet<TCollider>(colCmp);

                int maxExplicitDepth = 0;
                string physicsGroupId = string.Empty;

                for (int m = 0; m < memberIndices.Count; m++)
                {
                    var u = units[memberIndices[m]];
                    if (string.IsNullOrEmpty(physicsGroupId)) physicsGroupId = u.PhysicsGroupId;

                    if (!string.IsNullOrEmpty(u.SlotKey))
                    {
                        if (slotKeySet.Add(u.SlotKey))
                        {
                            comp.SlotKeys.Add(u.SlotKey);
                        }
                        if (u.ClothObject != null && !clothBySlotKey.ContainsKey(u.SlotKey))
                        {
                            clothBySlotKey[u.SlotKey] = u.ClothObject;
                        }
                    }

                    if (u.ExplicitMaxDepth >= 2 && u.ExplicitMaxDepth > maxExplicitDepth)
                    {
                        maxExplicitDepth = u.ExplicitMaxDepth;
                    }

                    if (u.ClothObject != null && clothSet.Add(u.ClothObject))
                    {
                        comp.ClothObjects.Add(u.ClothObject);
                    }

                    for (int i = 0; i < u.Renderers.Count; i++)
                    {
                        var smr = u.Renderers[i];
                        if (smr != null && rendererSet.Add(smr)) comp.Renderers.Add(smr);
                    }

                    for (int i = 0; i < u.Roots.Count; i++)
                    {
                        var r = u.Roots[i];
                        if (r != null && rootSet.Add(r)) comp.Roots.Add(r);
                    }

                    for (int i = 0; i < u.DirectDbs.Count; i++)
                    {
                        var db = u.DirectDbs[i];
                        if (db != null && dbSet.Add(db)) comp.ReferenceDbs.Add(db);
                    }

                    for (int i = 0; i < u.DirectColliders.Count; i++)
                    {
                        var col = u.DirectColliders[i];
                        if (col != null && colSet.Add(col)) comp.Colliders.Add(col);
                    }
                }

                // 成分の根集合と交差する候補標準 DB のみを関連付け（全件集中を廃止・B3）。
                if (allStandardDbs != null && getDbRoot != null)
                {
                    for (int d = 0; d < allStandardDbs.Count; d++)
                    {
                        var db = allStandardDbs[d];
                        if (db == null) continue;
                        TRoot dbRoot = getDbRoot(db);
                        if (dbRoot == null) continue;

                        bool coversAnyRoot = false;
                        for (int r = 0; r < comp.Roots.Count; r++)
                        {
                            if (IsSameOrDescendant(comp.Roots[r], dbRoot, getRootParent, rCmp))
                            {
                                coversAnyRoot = true;
                                break;
                            }
                        }
                        if (coversAnyRoot && dbSet.Add(db))
                        {
                            comp.ReferenceDbs.Add(db);
                        }
                    }
                }

                // 関連 DB からのコライダー収集
                if (getDbColliders != null)
                {
                    for (int d = 0; d < comp.ReferenceDbs.Count; d++)
                    {
                        var cols = getDbColliders(comp.ReferenceDbs[d]);
                        if (cols == null) continue;
                        foreach (var col in cols)
                        {
                            if (col != null && colSet.Add(col)) comp.Colliders.Add(col);
                        }
                    }
                }

                // 全順序正規化（B4）
                comp.SlotKeys.Sort(StringComparer.Ordinal);
                comp.RepresentativeSlotKey = comp.SlotKeys.Count > 0 ? comp.SlotKeys[0] : string.Empty;
                comp.PhysicsGroupId = physicsGroupId;
                comp.ExplicitMaxDepth = maxExplicitDepth;

                SortByOrderKey(comp.ClothObjects, getClothOrderKey);
                TCloth repCloth;
                if (!string.IsNullOrEmpty(comp.RepresentativeSlotKey) &&
                    clothBySlotKey.TryGetValue(comp.RepresentativeSlotKey, out repCloth) &&
                    repCloth != null)
                {
                    comp.RepresentativeClothObject = repCloth;
                }
                else
                {
                    comp.RepresentativeClothObject = comp.ClothObjects.Count > 0 ? comp.ClothObjects[0] : null;
                }

                SortByOrderKey(comp.Renderers, getRendererOrderKey);
                SortByOrderKey(comp.Roots, getRootOrderKey);
                SortByOrderKey(comp.ReferenceDbs, getDbOrderKey);
                SortByOrderKey(comp.Colliders, getColliderOrderKey);

                // 停止権限 DB（OwnedDbs）= 保護集合外かつ成分の駆動根と交差する DB のみ（B2 / B3）。
                for (int d = 0; d < comp.ReferenceDbs.Count; d++)
                {
                    var db = comp.ReferenceDbs[d];
                    if (db == null) continue;
                    if (protectedDbs != null && protectedDbs.Contains(db)) continue;
                    if (getDbRoot != null)
                    {
                        TRoot dbRoot = getDbRoot(db);
                        bool intersects = false;
                        for (int r = 0; r < comp.Roots.Count; r++)
                        {
                            if (IsSameOrDescendant(comp.Roots[r], dbRoot, getRootParent, rCmp))
                            {
                                intersects = true;
                                break;
                            }
                        }
                        if (!intersects) continue;
                    }
                    comp.OwnedDbs.Add(db);
                }

                result.Add(comp);
            }

            // 成分列自体を決定論的にソート（代表キー Ordinal → 先頭根 OrderKey）。
            result.Sort((a, b) =>
            {
                int keyCmp = string.CompareOrdinal(a.RepresentativeSlotKey, b.RepresentativeSlotKey);
                if (keyCmp != 0) return keyCmp;
                int grpCmp = string.CompareOrdinal(a.PhysicsGroupId, b.PhysicsGroupId);
                if (grpCmp != 0) return grpCmp;
                if (getRootOrderKey != null)
                {
                    var ka = a.Roots.Count > 0 ? getRootOrderKey(a.Roots[0]) : null;
                    var kb = b.Roots.Count > 0 ? getRootOrderKey(b.Roots[0]) : null;
                    if (ka != null && kb != null) return ka.CompareTo(kb);
                }
                return a.Roots.Count.CompareTo(b.Roots.Count);
            });

            return result;
        }

        public static void SortByOrderKey<T>(List<T> items, Func<T, SkirtHierarchyOrderKey> getOrderKey)
            where T : class
        {
            if (items == null || items.Count <= 1 || getOrderKey == null) return;
            var keyed = new List<KeyValuePair<SkirtHierarchyOrderKey, T>>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                keyed.Add(new KeyValuePair<SkirtHierarchyOrderKey, T>(getOrderKey(items[i]), items[i]));
            }
            keyed.Sort((a, b) =>
            {
                if (a.Key == null && b.Key == null) return 0;
                if (a.Key == null) return -1;
                if (b.Key == null) return 1;
                return a.Key.CompareTo(b.Key);
            });
            for (int i = 0; i < keyed.Count; i++)
            {
                items[i] = keyed[i].Value;
            }
        }

        private static int Find(int[] parent, int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }

        private static void Union(int[] parent, int a, int b)
        {
            int ra = Find(parent, a);
            int rb = Find(parent, b);
            if (ra == rb) return;
            if (ra < rb) parent[rb] = ra;
            else parent[ra] = rb;
        }
    }
}
