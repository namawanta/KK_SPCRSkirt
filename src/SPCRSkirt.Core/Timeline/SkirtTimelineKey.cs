using System;

namespace SPCRSkirt.Timeline
{
    /// <summary>Timeline の補間対象を識別する不変のパラメータキー。ハッシュ値は生成時に計算して保持する。</summary>
    public sealed class SkirtTimelineParam : IEquatable<SkirtTimelineParam>
    {
        /// <summary>対象スロットキー（既存 Timeline XML 仕様・互換のため保持）。</summary>
        public readonly string SlotKey;

        /// <summary>対象グループ ID（スキーマ v13 でグループ単位制御へ拡張）。</summary>
        public readonly string GroupId;

        /// <summary>対象パラメータ ID。</summary>
        public readonly string ParamId;
        /// <summary>対象スロット番号。</summary>
        public readonly int SlotIndex;
        private readonly int _hashCode;

        /// <summary>各キー要素を指定して生成する。null の文字列は空文字として扱う。</summary>
        public SkirtTimelineParam(string slotKey, string paramId, int slotIndex, string groupId = null)
        {
            SlotKey = slotKey ?? string.Empty;
            GroupId = groupId ?? string.Empty;
            ParamId = paramId ?? string.Empty;
            SlotIndex = slotIndex;
            _hashCode = SkirtTimelineKey.ComputeHash(SlotKey, ParamId, SlotIndex, GroupId);
        }

        /// <summary>全キー要素が一致するか。</summary>
        public bool Equals(SkirtTimelineParam other)
        {
            if (ReferenceEquals(other, null)) return false;
            return SkirtTimelineKey.Matches(
                SlotKey, ParamId, SlotIndex, GroupId,
                other.SlotKey, other.ParamId, other.SlotIndex, other.GroupId);
        }

        /// <summary>同じ型で、全キー要素が一致するか。</summary>
        public override bool Equals(object obj)
        {
            return Equals(obj as SkirtTimelineParam);
        }

        /// <summary>生成時に計算したハッシュ値を返す。</summary>
        public override int GetHashCode()
        {
            return _hashCode;
        }
    }

    /// <summary>Timeline キーのハッシュ計算と一致判定。</summary>
    public static class SkirtTimelineKey
    {
        /// <summary>
        /// タイムラインキーのハッシュ。既存仕様（slotKey / paramId / slotIndex）を維持しつつ、
        /// グループ ID が指定されている場合はそれも寄与させる。
        /// </summary>
        public static int ComputeHash(string slotKey, string paramId, int slotIndex, string groupId = null)
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + (slotKey ?? string.Empty).GetHashCode();
                hash = hash * 31 + (paramId ?? string.Empty).GetHashCode();
                hash = hash * 31 + slotIndex;
                if (!string.IsNullOrEmpty(groupId))
                {
                    hash = hash * 31 + groupId.GetHashCode();
                }
                return hash;
            }
        }

        /// <summary>スロットキー・パラメータ ID・スロット番号・グループ ID がすべて一致するか。文字列は序数比較し、null は空文字と同一視する。</summary>
        public static bool Matches(
            string slotKeyA, string paramIdA, int slotIndexA, string groupIdA,
            string slotKeyB, string paramIdB, int slotIndexB, string groupIdB)
        {
            return slotIndexA == slotIndexB &&
                   string.Equals(slotKeyA ?? string.Empty, slotKeyB ?? string.Empty, StringComparison.Ordinal) &&
                   string.Equals(paramIdA ?? string.Empty, paramIdB ?? string.Empty, StringComparison.Ordinal) &&
                   string.Equals(groupIdA ?? string.Empty, groupIdB ?? string.Empty, StringComparison.Ordinal);
        }

        /// <summary>
        /// GroupId 非対応のレガシー互換オーバーロード。
        /// 既存（グループ ID 未使用）タイムライン仕様との互換のため、グループ ID は双方とも未指定（null）として扱う。
        /// 本番のグループ別 Timeline 経路（phys.* / deform.* を GroupId で突き合わせる処理）では
        /// 8 引数版の Matches を使用すること。この 6 引数版はオフラインテストの互換検証用に限り残置する。
        /// </summary>
        public static bool Matches(
            string slotKeyA, string paramIdA, int slotIndexA,
            string slotKeyB, string paramIdB, int slotIndexB)
        {
            return Matches(
                slotKeyA, paramIdA, slotIndexA, null,
                slotKeyB, paramIdB, slotIndexB, null);
        }
    }
}
