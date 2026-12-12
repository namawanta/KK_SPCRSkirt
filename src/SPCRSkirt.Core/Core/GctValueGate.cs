namespace SPCRSkirt.Core
{
    public static class GctValueGate
    {
        public static bool BoolChanged(bool current, bool next)
        {
            return current != next;
        }

        public static bool IntChanged(int current, int next)
        {
            return current != next;
        }

        public static bool FloatChanged(float current, float next)
        {
            return current != next;
        }

        public static bool VectorChanged(
            float currentX, float currentY, float currentZ,
            float nextX, float nextY, float nextZ)
        {
            return currentX != nextX || currentY != nextY || currentZ != nextZ;
        }
    }
}
