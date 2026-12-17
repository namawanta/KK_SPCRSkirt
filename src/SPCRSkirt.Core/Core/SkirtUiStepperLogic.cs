namespace SPCRSkirt.Core
{
    /// <summary>
    /// UI ステッパー（Auto / &lt; / &gt;）の遷移ルールと OuterPush (L2) の無効理由判定を
    /// 集約した純 C# ロジック。Unity 非依存・.NET 3.5 互換。オフラインテスト (aa) の対象。
    /// </summary>
    public static class SkirtUiStepperLogic
    {
        // ---- MaxDepth（左ペイン スロット）----
        public const int AutoDepth = 0;
        public const int MinManualDepth = 2;
        public const int MaxExplicitDepth = 16;

        // ---- ChainIndex（Grab ウィンドウ）----
        public const int AutoChainIndex = -1;
        public const int MaxChainIndex = 63;

        public enum StepperStep
        {
            Auto = 0,
            Decrement = 1,
            Increment = 2
        }

        /// <summary>OuterPush (L2) ボタン ON 時の無効理由。None は警告不要（OFF または有効）。</summary>
        public enum OuterPushInactiveReason
        {
            None = 0,
            SurfaceDeformOff = 1,
            OuterPusherCollidersOff = 2
        }

        /// <summary>
        /// Max Depth ステッパーの次の値を決定する。
        /// <para>currentDepth: 0=Auto / 2..16=手動。builtDepth: Auto 時の実測適用段数（0=未取得）。</para>
        /// <para>Auto アクションは常に Auto(0) へ戻す。呼び出し側は値が変わった場合のみ Rebuild する。</para>
        /// </summary>
        public static int StepMaxDepth(int currentDepth, int builtDepth, StepperStep step)
        {
            if (step == StepperStep.Auto) return AutoDepth;

            int delta = step == StepperStep.Increment ? 1 : -1;

            // Auto（0）または異常な低値（<2）を起点とした操作。
            if (currentDepth < MinManualDepth)
            {
                // 実測適用段数が有効なら、そこから ±1 して手動へ移行（[2,16] にクランプ）。
                if (builtDepth >= MinManualDepth)
                {
                    return ClampDepth(builtDepth + delta);
                }
                // 実測が無ければ < でも > でも最小手動値 2 へ移行する。
                return MinManualDepth;
            }

            // 手動中: 現在値 ±1 を [2,16] にクランプ。
            return ClampDepth(currentDepth + delta);
        }

        private static int ClampDepth(int value)
        {
            if (value < MinManualDepth) return MinManualDepth;
            if (value > MaxExplicitDepth) return MaxExplicitDepth;
            return value;
        }

        /// <summary>実チェーン本数から手動指定の有効上限を求める。未稼働（chainCount&lt;=0）なら旧来の 63。</summary>
        public static int ResolveChainMaxIndex(int chainCount)
        {
            if (chainCount > 0)
            {
                int last = chainCount - 1;
                return last < MaxChainIndex ? last : MaxChainIndex;
            }
            return MaxChainIndex;
        }

        /// <summary>
        /// Grab Chain Index ステッパーの次の値を決定する。
        /// <para>currentChainIndex: -1=Auto / 0..63=手動。activeChainIndex: 掴み中の実チェーン番号（未掴み -1）。</para>
        /// <para>chainCount: 稼働インスタンスの実チェーン本数（0=未稼働）。isLoop: リング topology なら true。</para>
        /// </summary>
        public static int StepChainIndex(
            int currentChainIndex,
            int activeChainIndex,
            int chainCount,
            bool isLoop,
            StepperStep step)
        {
            if (step == StepperStep.Auto) return AutoChainIndex;

            int maxIdx = ResolveChainMaxIndex(chainCount);
            bool canWrap = isLoop && chainCount > 1;

            // Auto 中（-1）の操作。
            if (currentChainIndex < 0)
            {
                // 現在適用中の実チェーンがあればそれを起点に ±1（ループ時ラップ／非ループ時クランプ）。
                if (activeChainIndex >= 0)
                {
                    return StepAroundBase(activeChainIndex, step, maxIdx, canWrap);
                }

                // 未掴み・未稼働: [>] で先頭 0、[<] でループなら末尾 maxIdx、非ループなら 0 へ移行。
                if (step == StepperStep.Increment) return 0;
                return (isLoop && chainCount > 0) ? maxIdx : 0;
            }

            // 手動中の操作。
            return StepAroundBase(currentChainIndex, step, maxIdx, canWrap);
        }

        private static int StepAroundBase(int baseIndex, StepperStep step, int maxIdx, bool canWrap)
        {
            if (canWrap)
            {
                // リング 1 周: 0 ⇔ maxIdx でラップアラウンドする。
                if (step == StepperStep.Decrement)
                {
                    if (baseIndex <= 0) return maxIdx;
                    return baseIndex - 1;
                }

                if (baseIndex >= maxIdx) return 0;
                return baseIndex + 1;
            }

            // 非ループ: 0..maxIdx の端でクランプ。
            int next = step == StepperStep.Increment ? baseIndex + 1 : baseIndex - 1;
            if (next < 0) next = 0;
            if (next > maxIdx) next = maxIdx;
            return next;
        }

        /// <summary>
        /// Hand/Forearm Outer Push (L2) ボタン ON 時に実際に無効かどうかの理由を純 C# で判定する。
        /// <para><see cref="SkirtGroupLogic.EvaluateColliderPartState"/> の実効条件（EffectiveLayer2 と
        /// OuterPusherParts の有効ビット）と一致させる。ボタン OFF 時・全条件有効時は None（警告不要）。</para>
        /// </summary>
        public static OuterPushInactiveReason EvaluateOuterPushInactiveReason(
            bool useHandArmOuterPusher,
            bool globalEnableSurfaceDeform,
            bool groupEnableSurfaceDeform,
            BodyColliderPartMask groupMask,
            BodyColliderPartMask disabledParts)
        {
            // ボタン OFF（事前設定状態）なら警告しない。ボタン自体は常に押下可能。
            if (!useHandArmOuterPusher) return OuterPushInactiveReason.None;

            // 1. Surface Deform (L2) がグローバルまたはグループで OFF。
            if (!globalEnableSurfaceDeform || !groupEnableSurfaceDeform)
            {
                return OuterPushInactiveReason.SurfaceDeformOff;
            }

            // 2. 前腕・手コライダーがグループマスクとマスターミュートの両方で全滅している。
            BodyColliderPartMask effectiveOuter =
                (groupMask & ~disabledParts) & BodyColliderPartMask.OuterPusherParts;
            if (effectiveOuter == BodyColliderPartMask.None)
            {
                return OuterPushInactiveReason.OuterPusherCollidersOff;
            }

            return OuterPushInactiveReason.None;
        }
    }
}
