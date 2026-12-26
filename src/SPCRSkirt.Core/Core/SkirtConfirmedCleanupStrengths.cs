using System;
using System.Collections.Generic;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// 確定済みの Weight Cleanup 強度を、衣装の世代とともにグループ単位で保持する。
    /// UI のスライダー操作中は設定へ先に未確定の強度が書かれるため、実体への適用と予約枠の再試行はこの値だけを参照する。
    /// </summary>
    internal sealed class SkirtConfirmedCleanupStrengths
    {
        private readonly Dictionary<string, float> _strengths = new Dictionary<string, float>(StringComparer.Ordinal);
        private int _outfitGeneration;
        private bool _captured;

        /// <summary>指定した衣装世代の強度が確定済みか。</summary>
        internal bool IsCurrent(int outfitGeneration)
        {
            return _captured && _outfitGeneration == outfitGeneration;
        }

        /// <summary>以前の確定値を破棄し、指定した衣装世代の確定を始める。</summary>
        internal void Begin(int outfitGeneration)
        {
            _strengths.Clear();
            _outfitGeneration = outfitGeneration;
            _captured = true;
        }

        /// <summary>グループの強度を確定する。</summary>
        internal void Confirm(string groupId, float strength)
        {
            _strengths[groupId ?? string.Empty] = strength;
        }

        /// <summary>グループの確定済みの強度を返す。未登録のグループでは 0。</summary>
        internal float Get(string groupId)
        {
            return _strengths.TryGetValue(groupId ?? string.Empty, out float strength) ? strength : 0f;
        }
    }
}
