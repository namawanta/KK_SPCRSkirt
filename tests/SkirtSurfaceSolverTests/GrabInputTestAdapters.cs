// Unity/Studio boundary for the product's ApplyInt, GCT properties, UI input and Pick commit.
using System.Collections.Generic;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using Studio;

namespace SPCRSkirt.Timeline
{
    static partial class SpcrSkirtTimeline
    {
        private static SpcrSkirtCharaController GetController(OCIChar oci) => oci.charInfo.Controller;
    }
}

namespace SPCRSkirt.Core
{
    internal sealed class SkirtSpcrInstance
    {
        internal int GrabChainCount, PickedChain;
        internal bool Movable = true;
        internal bool Pinned;
        internal bool HasMovableGrabPointOnChain(int chain) => Movable;
        internal bool IsValidGrabPoint(int point) => Movable;
        internal void ResetGrabSlotLock(int slot) { Pinned = false; }
        internal bool TryGetGrabChainAndDepthForPoint(int point, out int chain, out float depth)
        {
            chain = PickedChain;
            depth = 0.5f;
            return true;
        }
    }

    partial class SpcrSkirtCharaController
    {
        private const int MaxGrabSlots = SPCRSkirtConfig.MaxGrabSlots;
        private readonly int[] _grabInstanceIndex = new int[MaxGrabSlots], _grabPointIndex = new int[MaxGrabSlots];
        private readonly bool[] _grabLocked = new bool[MaxGrabSlots], _grabActive = new bool[MaxGrabSlots],
            _grabRearmRequired = new bool[MaxGrabSlots], _lastPickWasOutOfRange = new bool[MaxGrabSlots],
            _liveGrabNeedsPick = new bool[MaxGrabSlots];
        private readonly string[] _grabResolvedGroupId = new string[MaxGrabSlots];
        private readonly SkirtGrabUnresolvedReason[] _grabUnresolvedReasons = new SkirtGrabUnresolvedReason[MaxGrabSlots];
        private readonly SkirtGrabInstanceView[] _grabInstanceViewsScratch = new SkirtGrabInstanceView[2];
        private SkirtLiveGrabSlotSnapshot<object>[] _pendingLiveGrabSnapshots = new SkirtLiveGrabSlotSnapshot<object>[MaxGrabSlots];
        private readonly List<SkirtSpcrInstance> _instances = new List<SkirtSpcrInstance>();
        internal int _sceneConfigSettleFrames;
        internal bool _hasModifiedData;

        private SkirtLiveGrabSlotSnapshot<object>[] CaptureLiveGrabSnapshotsFromCurrentInstances()
        {
            return _pendingLiveGrabSnapshots;
        }

        internal SkirtSpcrInstance AddGrabInstance(string key, int count)
        {
            _grabInstanceViewsScratch[_instances.Count] = new SkirtGrabInstanceView
            {
                SlotKey = key, OriginSlotKey = key, PhysicsGroupId = "skirt", BuiltChainCount = count,
                AllowGrab = true, NearestPointIndex = 0, NearestDistanceSq = _instances.Count
            };
            var inst = new SkirtSpcrInstance { GrabChainCount = count };
            _instances.Add(inst);
            return inst;
        }

        internal bool CommitPick() => TryCommitGrabPick(0, GetGrabSlot(0), _instances.Count);

        private bool TrySelectSlotRepresentativeInstance(int slot, out SkirtSpcrInstance rep,
            out SkirtGrabUnresolvedReason reason, int raw)
        {
            int i = SkirtGrabMath.SelectRepresentativeInstance("skirt", raw, -1, 0, 0, "", null, 0,
                _grabInstanceViewsScratch, _instances.Count, -1, true, out reason);
            rep = i >= 0 ? _instances[i] : null;
            return rep != null;
        }
    }
}
