using System;

namespace SPCRSkirt.Core
{
    /// <summary>再構築を予約した理由。1 つの予約に複数の理由が重なることがある。</summary>
    [Flags]
    public enum SkirtRebuildReason
    {
        /// <summary>予約なし。</summary>
        None = 0,
        /// <summary>
        /// 着衣状態・アクセサリ表示の状態フック由来。
        /// 対象メソッドは値が変わらなくても呼ばれるため、構成が前回の構築時と同じなら省略できる。
        /// </summary>
        StateHook = 1,
        /// <summary>着替え、リロード、アクセサリの親や揺れの変更、復帰失敗など。必ず再構築する。</summary>
        General = 2
    }

    /// <summary>予約された再構築を省略できない事情。</summary>
    [Flags]
    public enum SkirtRebuildBlocker
    {
        /// <summary>省略を妨げる事情はない。</summary>
        None = 0,
        /// <summary>SPCR が無効。解放とスロット一覧の更新が必要。</summary>
        Disabled = 1,
        /// <summary>キャラが非表示などで階層を走査できない。</summary>
        HierarchyNotReady = 2,
        /// <summary>再構築を表示時まで延期している。</summary>
        DeferredUntilVisible = 4,
        /// <summary>スカート FK が有効、または FK 解除時の反映や構築を保留している。</summary>
        FkPending = 8,
        /// <summary>アクセサリの準備を待っている。</summary>
        AccessoryWait = 16,
        /// <summary>次の再構築で Grab を抑制する要求がある。</summary>
        GrabSuppression = 32,
        /// <summary>次の再構築で処理する Grab の引き継ぎ、または引き継ぎの抑制要求がある。</summary>
        GrabRemap = 64
    }

    /// <summary>
    /// 再構築の予約。待ちフレーム数と理由をまとめて管理する値型。
    /// 予約済みのときに新しい要求が来ても残りの待ちは延ばさず、要求が毎フレーム続いても必ず実行される。
    /// 待ちの途中で来た要求が落ち着く前に実行された場合は、残りのフレーム数を待って構成をもう一度確認する。
    /// </summary>
    public struct SkirtRebuildReservation
    {
        /// <summary>予約があるか。</summary>
        public bool Pending { get; private set; }
        /// <summary>実行までの残りフレーム数。</summary>
        public int DelayFrames { get; private set; }
        /// <summary>予約の理由。</summary>
        public SkirtRebuildReason Reasons { get; private set; }
        /// <summary>最後の要求が落ち着くまでの残りフレーム数。</summary>
        public int SettleFrames { get; private set; }

        private bool _restartDelay;

        /// <summary>再構築を予約する。予約済みの場合、残りの待ちは短縮だけを行い、理由は加算する。</summary>
        /// <param name="delayFrames">再構築までの待ちフレーム数。</param>
        /// <param name="reason">予約の理由。</param>
        public void Reserve(int delayFrames, SkirtRebuildReason reason)
        {
            int delay = Math.Max(0, delayFrames);
            if (!Pending) DelayFrames = delay;
            else if (_restartDelay) DelayFrames = Math.Max(DelayFrames, delay);
            else DelayFrames = Math.Min(DelayFrames, delay);

            _restartDelay = false;
            Pending = true;
            Reasons |= reason;
            SettleFrames = Math.Max(SettleFrames, delay);
        }

        /// <summary>
        /// 着替えの開始を記録する。旧衣装のための予約が残っていても、次の要求では待ちを数え直す。
        /// 読み込みが複数フレームに分かれる着替えで、途中の衣装を構築しないために使う。
        /// </summary>
        public void RestartDelayOnNextReserve()
        {
            _restartDelay = Pending;
        }

        /// <summary>アクセサリの準備待ちのため、同じ再構築を後でやり直す。省略できない予約になる。</summary>
        /// <param name="delayFrames">次の試行までの待ちフレーム数。</param>
        public void Retry(int delayFrames)
        {
            Pending = true;
            DelayFrames = Math.Max(0, delayFrames);
            Reasons |= SkirtRebuildReason.General;
        }

        /// <summary>1 フレーム進める。</summary>
        /// <returns>このフレームで予約を実行する場合は true。予約の消去は呼び出し側が行う。</returns>
        public bool Tick()
        {
            if (!Pending && SettleFrames > 0)
            {
                Pending = true;
                DelayFrames = SettleFrames;
                Reasons = SkirtRebuildReason.StateHook;
            }
            if (SettleFrames > 0) SettleFrames--;
            if (!Pending) return false;
            if (DelayFrames <= 0) return true;
            DelayFrames--;
            return false;
        }

        /// <summary>予約だけを消去し、最後の要求が落ち着くまでの残りフレーム数は保つ。</summary>
        public void Complete()
        {
            int settle = SettleFrames;
            Clear();
            SettleFrames = settle;
        }

        /// <summary>予約と、要求が落ち着いた後の確認をすべて取り消す。</summary>
        public void Clear()
        {
            this = default(SkirtRebuildReservation);
        }

        /// <summary>予約の実行中に消去された、要求が落ち着くまでの残りフレーム数を戻す。</summary>
        /// <param name="settleFrames">実行前の残りフレーム数。</param>
        public void RestoreSettleFrames(int settleFrames)
        {
            SettleFrames = Math.Max(SettleFrames, settleFrames);
        }
    }

    /// <summary>
    /// 構築対象の構成を表す署名。項目を決まった順に加えて作り、前回の構築時と比べる。
    /// Timeline が動かす値（L2・Grab・物理）は構成ではないため、加えてはならない。
    /// </summary>
    public struct SkirtBuildSignature
    {
        private const ulong Seed = 14695981039346656037UL;
        private const ulong Prime = 1099511628211UL;

        private ulong _hash;
        private int _count;

        /// <summary>項目が 1 つ以上加えられているか。false なら未採取または無効。</summary>
        public bool IsValid => _count > 0;

        /// <summary>整数を加える。</summary>
        public void Add(int value)
        {
            unchecked
            {
                ulong h = _count == 0 ? Seed : _hash;
                h = (h ^ (uint)value) * Prime;
                _hash = (h << 27) | (h >> 37);
                _count++;
            }
        }

        /// <summary>真偽値を加える。</summary>
        public void Add(bool value)
        {
            Add(value ? 1 : 0);
        }

        /// <summary>文字列を長さとともに加える。null と空文字は区別する。</summary>
        public void Add(string value)
        {
            if (value == null)
            {
                Add(-1);
                return;
            }
            Add(value.Length);
            for (int i = 0; i < value.Length; i++) Add((int)value[i]);
        }

        /// <summary>両方が有効で、同じ構成を表しているか。</summary>
        public bool Matches(SkirtBuildSignature other)
        {
            return IsValid && _count == other._count && _hash == other._hash;
        }
    }

    /// <summary>予約された再構築を省略できるかを判定する純粋ロジック。</summary>
    public static class SkirtRebuildSkipLogic
    {
        /// <summary>構成の比較へ進んでよいか。状態フックだけが理由で、省略を妨げる事情が 1 つもない場合に限る。</summary>
        public static bool CanCompare(SkirtRebuildReason reasons, SkirtRebuildBlocker blockers)
        {
            return reasons == SkirtRebuildReason.StateHook && blockers == SkirtRebuildBlocker.None;
        }

        /// <summary>
        /// Studio の <c>OCIChar.ShowAccessory</c> が表示状態の実値を変えるか。
        /// 配列がない場合や、番号が範囲外の場合は false。
        /// </summary>
        /// <param name="showAccessory">変更前の表示状態。</param>
        /// <param name="slot">アクセサリのスロット番号。</param>
        /// <param name="show">代入される値。</param>
        public static bool IsAccessoryVisibilityChange(bool[] showAccessory, int slot, bool show)
        {
            return showAccessory != null && slot >= 0 && slot < showAccessory.Length && showAccessory[slot] != show;
        }
    }

    /// <summary>構成の署名に加える設定値をまとめる純粋ロジック。</summary>
    public static class SkirtBuildSignatureConfig
    {
        /// <summary>
        /// スロットの検出とグループ分けを決める設定だけを署名へ加える。
        /// L2・Grab・物理の値は、Timeline が動かすうえ再構築なしで反映されるため、加えない。
        /// </summary>
        /// <param name="signature">加える先の署名。</param>
        /// <param name="config">キャラの設定。null なら何も加えない。</param>
        public static void Add(ref SkirtBuildSignature signature, SPCRSkirt.Config.SPCRSkirtConfig config)
        {
            if (config == null) return;
            signature.Add(config.IncludeTopClothes);
            signature.Add(config.IncludeBotClothes);
            signature.Add(config.IncludeAccessorySkirts);
            signature.Add(config.EnableModHeuristic);
            signature.Add(config.ModMinRadialChains);
            signature.Add(config.AutoTrimUnweightedTail);

            var keywords = config.ExcludedBoneKeywords;
            signature.Add(keywords != null ? keywords.Count : -1);
            for (int i = 0; keywords != null && i < keywords.Count; i++) signature.Add(keywords[i]);

            var assignments = config.SlotAssignments;
            signature.Add(assignments != null ? assignments.Count : -1);
            for (int i = 0; assignments != null && i < assignments.Count; i++)
            {
                var assignment = assignments[i];
                signature.Add(assignment != null);
                if (assignment == null) continue;
                signature.Add(assignment.SlotKey);
                signature.Add(assignment.GroupId);
                signature.Add(assignment.MaxDepth);
            }

            var groups = config.Groups;
            signature.Add(groups != null ? groups.Count : -1);
            for (int i = 0; groups != null && i < groups.Count; i++)
                signature.Add(groups[i] != null ? groups[i].GroupId : null);
        }
    }
}
