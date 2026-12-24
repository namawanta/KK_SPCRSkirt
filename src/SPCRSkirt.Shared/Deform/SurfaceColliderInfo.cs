using UnityEngine;

namespace SPCRSkirt.Deform
{
    /// <summary>第 2 層（L2）の表面変形で使う、両端の半径が異なるカプセル型コライダー 1 件分のワールド空間形状。</summary>
    public struct SurfaceColliderInfo
    {
        /// <summary>軸の始点（Head 側の球の中心）。</summary>
        public Vector3 Head;
        /// <summary>軸の終点（Tail 側の球の中心）。</summary>
        public Vector3 Tail;
        /// <summary><see cref="Head"/> から <see cref="Tail"/> へのベクトル。正規化していない。</summary>
        public Vector3 AxisDir;
        /// <summary><see cref="AxisDir"/> の長さの 2 乗。</summary>
        public float LengthSq;
        /// <summary>Head 側の半径。</summary>
        public float RadiusHead;
        /// <summary>Tail 側の半径。</summary>
        public float RadiusTail;
        /// <summary>両端の球を囲む AABB の最小座標。</summary>
        public Vector3 AabbMin;
        /// <summary>両端の球を囲む AABB の最大座標。</summary>
        public Vector3 AabbMax;
        /// <summary>布を外側から押し込む OuterPusher（前腕・手）として扱うか。</summary>
        public bool IsOuterPusher;
    }
}
