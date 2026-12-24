namespace SPCRSkirt.Core
{
    /// <summary>
    /// 現在値と次の値を比較し、値が変化したかだけを返す純 C# の変更検出ゲート。
    /// 許容誤差は設けず、すべて厳密比較で判定する。
    /// </summary>
    public static class GctValueGate
    {
        /// <summary>真偽値が変化したか。</summary>
        public static bool BoolChanged(bool current, bool next)
        {
            return current != next;
        }

        /// <summary>整数値が変化したか。</summary>
        public static bool IntChanged(int current, int next)
        {
            return current != next;
        }

        /// <summary>浮動小数値が変化したか（厳密比較。NaN は常に変化扱いになる）。</summary>
        public static bool FloatChanged(float current, float next)
        {
            return current != next;
        }

        /// <summary>3 成分ベクトルのいずれかの成分が変化したか（厳密比較）。</summary>
        public static bool VectorChanged(
            float currentX, float currentY, float currentZ,
            float nextX, float nextY, float nextZ)
        {
            return currentX != nextX || currentY != nextY || currentZ != nextZ;
        }
    }
}
