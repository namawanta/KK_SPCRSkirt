using Studio;

namespace SPCRSkirt.Timeline
{
    /// <summary>Timeline 連携のうち、整数パラメータ（Grab チェーン番号）の定義と記録を担う部分。</summary>
    static partial class SpcrSkirtTimeline
    {
        /// <summary>Grab スロットのチェーン番号を表すパラメータ ID。</summary>
        public const string ParamGrabChain = "grab.chain";

        /// <summary>
        /// 左のキーの整数値をキャラの上書き層へ記録する。チェーン番号以外のパラメータは無視する。
        /// 範囲外の値も丸めずに渡し、採否は反映時の <c>TryApplyGrabChainInput</c> の検査に任せる。
        /// </summary>
        internal static void ApplyInt(OCIChar oci, SkirtTimelineParam parameter, int value)
        {
            if (parameter == null || parameter.ParamId != ParamGrabChain) return;
            var controller = GetController(oci);
            if (controller != null) controller.RecordTimelineInt(parameter, value);
        }
    }
}
