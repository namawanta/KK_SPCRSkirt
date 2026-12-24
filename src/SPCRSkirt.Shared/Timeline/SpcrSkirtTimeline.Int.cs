using Studio;

namespace SPCRSkirt.Timeline
{
    static partial class SpcrSkirtTimeline
    {
        public const string ParamGrabChain = "grab.chain";

        internal static void ApplyInt(OCIChar oci, SkirtTimelineParam parameter, int value)
        {
            if (parameter == null || parameter.ParamId != ParamGrabChain) return;
            var controller = GetController(oci);
            if (controller != null)
                controller.TryApplyGrabChainInput(parameter.SlotIndex, value, markModified: false, out _);
        }
    }
}
