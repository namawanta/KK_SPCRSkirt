using Studio;

namespace SPCRSkirt.Timeline
{
    /// <summary>Timeline 連携のうち、整数パラメータ（Grab チェーン番号）の定義と適用を担う部分。</summary>
    static partial class SpcrSkirtTimeline
    {
        /// <summary>Grab スロットのチェーン番号を表すパラメータ ID。</summary>
        public const string ParamGrabChain = "grab.chain";

        /// <summary>
        /// 補間後の整数値をキャラへ適用する。チェーン番号以外のパラメータは無視する。
        /// 範囲外の値も丸めずに渡し、採否は <c>TryApplyGrabChainInput</c> の検査に任せる。再生による変更なので、変更済みの印は付けない。
        /// </summary>
        internal static void ApplyInt(OCIChar oci, SkirtTimelineParam parameter, int value)
        {
            if (parameter == null || parameter.ParamId != ParamGrabChain) return;
            var controller = GetController(oci);
            if (controller != null)
                controller.TryApplyGrabChainInput(parameter.SlotIndex, value, markModified: false, out _);
        }
    }
}
