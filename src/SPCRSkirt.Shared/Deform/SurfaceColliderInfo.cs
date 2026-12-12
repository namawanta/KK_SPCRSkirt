using UnityEngine;

namespace SPCRSkirt.Deform
{
    public struct SurfaceColliderInfo
    {
        public Vector3 Head;
        public Vector3 Tail;
        public Vector3 AxisDir;
        public float LengthSq;
        public float RadiusHead;
        public float RadiusTail;
        public Vector3 AabbMin;
        public Vector3 AabbMax;
        public bool IsOuterPusher;
    }
}
