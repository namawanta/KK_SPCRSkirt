// Unity/Studio boundary for the product's GCT chain properties, UI input, Pick commit, cloth hint and Timeline partial.
using System;
using System.Collections.Generic;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using UnityEngine;

namespace SPCRSkirt.Core
{
    internal sealed partial class SkirtSpcrInstance
    {
        internal int GrabChainCount, PickedChain;
        internal bool Movable = true;
        internal bool Pinned;
        internal bool HasMovableGrabPointOnChain(int chain) => Movable;
        internal bool IsValidGrabPoint(int point) => Paths == null ? Movable
            : point >= 0 && point < Positions.Length && !Fixed[point];
        internal void ResetGrabSlotLock(int slot) { Pinned = false; AutoPoints[slot] = -1; }

        // Cloth hint: null Paths keeps the legacy single-value behavior above.
        internal int[][] Paths;
        internal Vector3[] Positions;
        internal bool[] Fixed;
        internal Action<SkirtClothPathGraph, float> FillEdges;
        internal readonly int[] AutoPoints = { -1, -1, -1, -1 };
        internal bool IsGrabChainLoop, RefreshPending;
        internal int RestGeneration, GraphBuilds;
        /// <summary>One parent bone and one body bone: scale xyz, position xyz.</summary>
        internal readonly float[][] WatchedBones = { new float[] { 1, 1, 1, 0, 0, 0 }, new float[] { 1, 1, 1, 0, 0, 0 } };
        private readonly SkirtRestBaseline _baseline = new SkirtRestBaseline();

        /// <summary>Same order as the Controller: generation first, then the baseline of that generation.</summary>
        internal void CaptureRest(bool withBaseline = true)
        {
            RefreshPending = false;
            RestGeneration++;
            if (!withBaseline) return;
            _baseline.Begin(WatchedBones.Length);
            for (int i = 0; i < WatchedBones.Length; i++)
            {
                var b = WatchedBones[i];
                _baseline.SetBone(i, b[0], b[1], b[2], b[3], b[4], b[5]);
            }
            _baseline.Complete(RestGeneration);
        }

        internal SkirtRestFreshness EvaluateRestFreshness()
        {
            var state = _baseline.CheckCaptured(RefreshPending, RestGeneration, WatchedBones.Length);
            for (int i = 0; i < WatchedBones.Length && state == SkirtRestFreshness.Fresh; i++)
            {
                var b = WatchedBones[i];
                if (!_baseline.MatchesBone(i, b[0], b[1], b[2], b[3], b[4], b[5])) state = SkirtRestFreshness.Mismatch;
            }
            return state;
        }

        internal bool TryFillClothPathGraph(SkirtClothPathGraph graph, float reach)
        {
            GraphBuilds++;
            graph.Reset(Positions.Length);
            for (int i = 0; i < Fixed.Length; i++) if (Fixed[i]) graph.SetFixed(i);
            FillEdges(graph, reach);
            return true;
        }

        internal Vector3 GetGrabPointPosition(int point) => Positions[point];
        internal int ResolveGrabPointIndexForSlot(int slot) => IsValidGrabPoint(AutoPoints[slot]) ? AutoPoints[slot] : -1;

        internal int ResolveGrabPointIndexForChain(int chain, float depth)
        {
            if (Paths == null || chain < 0 || chain >= Paths.Length || chain > SkirtGrabMath.MaxManualChainIndex) return -1;
            int at = SkirtGrabMath.ResolveChainDepthIndex(Paths[chain].Length, depth);
            return at >= 0 && at < Paths[chain].Length && IsValidGrabPoint(Paths[chain][at]) ? Paths[chain][at] : -1;
        }

        internal bool TryGetGrabChainAndDepthForPoint(int point, out int chain, out float depth)
        {
            chain = PickedChain;
            depth = 0.5f;
            if (Paths == null) return true;
            for (chain = 0; chain < Paths.Length; chain++)
            {
                int at = Array.IndexOf(Paths[chain], point);
                if (at < 0) continue;
                depth = SkirtGrabMath.ComputeChainDepthRatio(Paths[chain].Length, at);
                return true;
            }
            chain = -1;
            return false;
        }
    }

    partial class SpcrSkirtCharaController
    {
        private const int MaxGrabSlots = SPCRSkirtConfig.MaxGrabSlots;
        private readonly int[] _grabInstanceIndex = new int[MaxGrabSlots], _grabPointIndex = new int[MaxGrabSlots];
        private readonly bool[] _grabLocked = new bool[MaxGrabSlots], _grabActive = new bool[MaxGrabSlots],
            _grabRearmRequired = new bool[MaxGrabSlots], _liveGrabNeedsPick = new bool[MaxGrabSlots];
        private readonly SkirtGrabPickFailure[] _lastPickFailure = new SkirtGrabPickFailure[MaxGrabSlots];
        private const float GrabWeightEpsilon = 0.001f;
        private readonly SkirtGrabAnchorView[] _grabAnchorViewsScratch = new SkirtGrabAnchorView[8];
        private readonly string[] _grabResolvedGroupId = new string[MaxGrabSlots];
        private readonly SkirtGrabUnresolvedReason[] _grabUnresolvedReasons = new SkirtGrabUnresolvedReason[MaxGrabSlots];
        private readonly SkirtGrabInstanceView[] _grabInstanceViewsScratch = new SkirtGrabInstanceView[4];
        private SkirtLiveGrabSlotSnapshot<object>[] _pendingLiveGrabSnapshots = new SkirtLiveGrabSlotSnapshot<object>[MaxGrabSlots];
        private readonly List<SkirtSpcrInstance> _instances = new List<SkirtSpcrInstance>();
        internal int _sceneConfigSettleFrames;
        internal bool _hasModifiedData;

        private SkirtLiveGrabSlotSnapshot<object>[] CaptureLiveGrabSnapshotsFromCurrentInstances()
        {
            Captures++;
            return CaptureResult;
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

        /// <summary>Hand target before the offset, and the yaw of its basis in degrees.</summary>
        internal readonly Vector3[] HandTargets = new Vector3[MaxGrabSlots];
        internal readonly float[] HandYaw = new float[MaxGrabSlots];
        internal SkirtGrabPickFailure PickFailure(int slot) => _lastPickFailure[slot];
        internal void SetRearm(int slot, bool value) { _grabRearmRequired[slot] = value; }
        internal void SetNeedsRePick(int slot, bool value) { _liveGrabNeedsPick[slot] = value; }
        internal ref SkirtGrabInstanceView View(int i) => ref _grabInstanceViewsScratch[i];
        internal void SetAutoLock(int slot, bool locked, params int[] points)
        {
            _grabActive[slot] = _grabLocked[slot] = locked;
            for (int i = 0; i < points.Length; i++) _instances[i].AutoPoints[slot] = points[i];
        }

        /// <summary>Same order as PickGrabSlot; pinned by af4-pick-order-source-contract.</summary>
        internal bool PickWithHint(int slotIndex, params int[] nearest)
        {
            var slot = GetGrabSlot(slotIndex);
            BeginGrabClothHintPick(slotIndex, slot);
            _lastPickFailure[slotIndex] = SkirtGrabPickFailure.None;
            TryGetOffsetGrabTarget(slotIndex, slot, out Vector3 target, out _);
            for (int i = 0; i < nearest.Length; i++) _grabInstanceViewsScratch[i].NearestPointIndex = nearest[i];
            if (!TryCommitGrabPick(slotIndex, slot, _instances.Count)) return false;
            EvaluateGrabClothHint(slotIndex, slot, target);
            return true;
        }

        private bool TryGetOffsetGrabTarget(int s, SkirtGrabSlotConfig slot, out Vector3 target, out Transform basis)
        {
            basis = null;
            double yaw = HandYaw[s] * Math.PI / 180;
            float cos = (float)Math.Cos(yaw), sin = (float)Math.Sin(yaw);
            var o = slot.LocalOffset;
            target = HandTargets[s];
            target = new Vector3(target.x + cos * o.X + sin * o.Z, target.y + o.Y, target.z - sin * o.X + cos * o.Z);
            return true;
        }

        // The views are set up once per instance by the tests; the product refills them on every use.
        private int PopulateGrabInstanceViewsScratch(bool computeNearest, Vector3 target) => _instances.Count;

        private int PopulateGrabAnchorViewsScratch(List<GrabInstanceAnchor> anchors)
        {
            int n = anchors != null ? anchors.Count : 0;
            for (int i = 0; i < n; i++)
                _grabAnchorViewsScratch[i] = new SkirtGrabAnchorView
                    { SlotKey = anchors[i].SlotKey, ChainIndex = anchors[i].ChainIndex, DepthRatio = anchors[i].DepthRatio };
            return n;
        }

        private bool IsInstanceGrabAllowed(SkirtSpcrInstance inst, string groupId)
        {
            ref var view = ref _grabInstanceViewsScratch[_instances.IndexOf(inst)];
            return view.AllowGrab && (string.IsNullOrEmpty(groupId) || view.PhysicsGroupId == groupId);
        }

        private string GetResolvedGroupId(int s, SkirtGrabSlotConfig slot)
            => !string.IsNullOrEmpty(slot?.TargetGroupId) ? slot.TargetGroupId : _grabResolvedGroupId[s];

        private static bool NeedsNearestGrab(SkirtGrabSlotConfig slot, int chain)
            => chain == SkirtGrabMath.AutoChainIndex || slot.PickChainIndex == SkirtGrabMath.UnsetPickChainIndex;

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
