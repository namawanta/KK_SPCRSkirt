// Timeline/KKAPI/runtime boundary for the product's SpcrSkirtTimeline and controller Timeline partial.
// SkirtSpcrInstance itself needs the whole runtime; its call order is pinned by source contracts instead.
using System;
using System.Collections.Generic;
using System.Xml;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Timeline;
using Studio;
using UnityEngine;

namespace UnityEngine
{
    internal static class Time
    {
        internal static int frameCount = 1;
        internal static float time;
    }

    internal static class Input
    {
        internal static bool Held;
        internal static int Reads;
        internal static bool GetMouseButton(int button) { Reads++; return button == 0 && Held; }
    }

    public partial struct Vector3
    {
        public static Vector3 LerpUnclamped(Vector3 a, Vector3 b, float t)
            => new Vector3(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);
    }
}

/// <summary>
/// Stands in for Timeline.Timeline. The product binds its getters through SkirtTimelineClock and patches its methods.
/// The bodies follow the control flow of Timeline.dll 1.6.0.0 (KK and KKS are identical there).
/// </summary>
internal sealed class FakeStudioTimeline
{
    private static readonly FakeStudioTimeline Self = new FakeStudioTimeline();
    internal static bool Playing;
    internal static float Now, Length = 10f, Rate = 60f;
    internal static Action Interpolating;
    private static float _start;

    public static float playbackTime => Now;
    public static bool isPlaying => Playing;
    public static float duration => Length;

    public static void Play()
    {
        if (Playing) { Hooked("Pause"); return; }
        Playing = true;
        _start = Time.time - Now;
    }
    public static void Pause() { Playing = false; }
    public static void Stop()
    {
        Now = 0f;
        Interpolating?.Invoke();
        Playing = false;
    }
    public static void NextFrame() { Hooked("SeekPlaybackTime", Math.Min(Grid() + 1f / Rate, Length)); }
    public static void PreviousFrame() { Hooked("SeekPlaybackTime", Math.Max(Grid() - 1f / Rate, 0f)); }
    private static float Grid()
    {
        float s = 1f / Rate, t = Now % Length, r = t % s;
        return r / s < .5f ? t - r : t + (s - r);
    }

    private void SeekPlaybackTime(float t)
    {
        if (t == Now) return;
        ApplyPlaybackTime(t);
    }
    private void ApplyPlaybackTime(float t)
    {
        Now = t;
        _start = Time.time - t;
        bool outer = Playing;
        Playing = true;
        Interpolating?.Invoke(); // the real method has no try/finally: an exception leaves the flag set
        Playing = outer;
    }
    private void OnGridTopMouse(object eventData)
    {
        if (eventData is float t) Hooked("SeekPlaybackTime", t);
    }

    /// <summary>Calls one method the way the patched game would. Without patches only the body runs.</summary>
    internal static void Hooked(string name, params object[] args) { HarmonyLib.Harmony.Run(typeof(FakeStudioTimeline), Self, name, args); }

    /// <summary>One Timeline.Update: game time advances, then the playing clock follows it.</summary>
    internal static void Advance(float seconds)
    {
        Time.time += seconds;
        if (!Playing) return;
        Now = (Time.time - _start) % Length;
        Interpolating?.Invoke();
    }
}

namespace SPCRSkirt.Localization
{
    internal static class Loc
    {
        internal static string T(string key, string fallback) => fallback;
        internal static string F(string key, string fallback, params object[] args) => string.Format(fallback, args);
    }
}

namespace KKAPI.Utilities
{
    internal sealed class InterpolableModel<TValue, TParameter>
    {
        internal Action<ObjectCtrlInfo, TParameter, TValue, TValue, float> Before;
        internal Func<ObjectCtrlInfo, bool> IsCompatible;
        internal Func<ObjectCtrlInfo, TParameter, TValue> GetValue;
        internal Func<ObjectCtrlInfo, TParameter> GetParameter;
        internal Func<ObjectCtrlInfo, XmlNode, TParameter> Read;
        internal Action<ObjectCtrlInfo, XmlTextWriter, TParameter> Write;
    }

    /// <summary>Captures the delegates that the product registers, so tests drive the real callbacks.</summary>
    internal static class TimelineCompatibility
    {
        internal static readonly Dictionary<string, object> Models = new Dictionary<string, object>();
        internal static bool IsTimelineAvailable() => true;
        internal static void RefreshInterpolablesList() { }

        internal static void AddInterpolableModelDynamic<TValue, TParameter>(
            string owner, string id, string name,
            Action<ObjectCtrlInfo, TParameter, TValue, TValue, float> interpolateBefore,
            Action<ObjectCtrlInfo, TParameter, TValue, TValue, float> interpolateAfter,
            Func<ObjectCtrlInfo, bool> isCompatibleWithTarget,
            Func<ObjectCtrlInfo, TParameter, TValue> getValue,
            Func<ObjectCtrlInfo, TParameter> getParameter,
            Func<ObjectCtrlInfo, XmlNode, TParameter> readParameterFromXml,
            Action<ObjectCtrlInfo, XmlTextWriter, TParameter> writeParameterToXml,
            Func<ObjectCtrlInfo, TParameter, TValue, TValue, bool> checkIntegrity,
            bool useOciInHash,
            Func<string, ObjectCtrlInfo, TParameter, string> getFinalName)
        {
            Models[id] = new InterpolableModel<TValue, TParameter>
            {
                Before = interpolateBefore, IsCompatible = isCompatibleWithTarget, GetValue = getValue,
                GetParameter = getParameter, Read = readParameterFromXml, Write = writeParameterToXml
            };
        }

        internal static InterpolableModel<TValue, SkirtTimelineParam> Model<TValue>(string id)
            => (InterpolableModel<TValue, SkirtTimelineParam>)Models[id];
    }
}

namespace SPCRSkirt.Timeline
{
    static partial class SpcrSkirtTimeline
    {
        // Shadows UnityEngine.Mathf inside this class only: the shared stub stays limited to its 5 methods.
        private static class Mathf
        {
            internal static float LerpUnclamped(float a, float b, float t) => a + (b - a) * t;
        }
    }
}

namespace SPCRSkirt.Deform
{
    internal static class SkirtSurfaceDeformManager
    {
        internal static int SupplierSyncs;
        internal static void SyncCharacterSupplier(SpcrSkirtCharaController owner)
        {
            SupplierSyncs++;
            owner.CallLog.Add("supplier");
        }
    }
}

namespace SPCRSkirt.Core
{
    internal static class SkirtPipelineDiagnostics
    {
        internal static bool Enabled;
        internal static int Started, Ended;
        internal static void StartDeformSwitch() { Started++; }
        internal static void EndDeformSwitch() { Ended++; }
    }

    internal static class OfflineConfigExtensions
    {
        // The product member is compiled out offline (needs AnimationCurve users); same lookup without presets.
        internal static SPCRSkirtConfig GetEditablePhysicsReadOnly(this SPCRSkirtConfig config, string groupId)
            => config.FindGroup(groupId)?.CustomPhysics ?? config;

        internal static Vector3 ToVector3(this Vector3Dto dto) => new Vector3(dto.X, dto.Y, dto.Z);
    }

    partial class SkirtSpcrInstance
    {
        internal SpcrSkirtCharaController Owner;
        internal string GateLabel = "gate:inst";
        internal string PhysicsGroupId = "skirt";
        internal bool UsesCustomSlotPhysics, IsPausedForFk, FkConfigRequested, ThrowOnSwitch;
        /// <summary>Same failure as a torn-down instance or one without a Controller.</summary>
        internal bool RuntimeUnavailable;
        internal int DeformerPriority = 3;
        /// <summary>L2 gate applied to this instance; deliberately separate from Config.EnableSurfaceDeform.</summary>
        internal bool Gate;
        internal int FieldWrites;
        internal readonly float[] Runtime = new float[SkirtTimelineOverrideState.FieldCount * SkirtTimelineOverrideState.AxisCount];

        internal float this[SkirtTimelineField field, int axis = 0]
            => Runtime[(int)field * SkirtTimelineOverrideState.AxisCount + axis];

        internal bool TryGetRuntimeField(SkirtTimelineField field, out float x, out float y, out float z)
        {
            x = y = z = 0f;
            if (RuntimeUnavailable) return false;
            int at = (int)field * SkirtTimelineOverrideState.AxisCount;
            x = Runtime[at];
            y = Runtime[at + 1];
            z = Runtime[at + 2];
            return true;
        }

        internal void SetRuntimeField(SkirtTimelineField field, float x, float y, float z)
        {
            int at = (int)field * SkirtTimelineOverrideState.AxisCount;
            Runtime[at] = x;
            Runtime[at + 1] = y;
            Runtime[at + 2] = z;
            FieldWrites++;
        }

        internal void ApplyTimelineFields(int fields)
        {
            for (int f = 0; f < SkirtTimelineOverrideState.FieldCount; f++)
                if ((fields & (1 << f)) != 0 &&
                    Owner.Overrides.TryGetField(PhysicsGroupId, (SkirtTimelineField)f, out float x, out float y, out float z))
                    SetRuntimeField((SkirtTimelineField)f, x, y, z);
        }

        /// <summary>Stands in for Build / ApplyConfigInPlace: config first, then the override layer on top.</summary>
        internal void ApplyConfig(SPCRSkirtConfig root)
        {
            var c = root.FindGroup(PhysicsGroupId)?.CustomPhysics ?? root;
            UsesCustomSlotPhysics = c != root;
            Gate = root.EnableSurfaceDeform;
            SetRuntimeField(SkirtTimelineField.BlendRatio, c.BlendRatio, 0, 0);
            SetRuntimeField(SkirtTimelineField.HorizontalTension, c.HorizontalTension, 0, 0);
            SetRuntimeField(SkirtTimelineField.HorizontalCompression, c.HorizontalCompression, 0, 0);
            SetRuntimeField(SkirtTimelineField.FakeWavePower, c.FakeWavePower, 0, 0);
            SetRuntimeField(SkirtTimelineField.FakeWaveSpeed, c.FakeWaveSpeed, 0, 0);
            SetRuntimeField(SkirtTimelineField.Wind, c.WindForce.X, c.WindForce.Y, c.WindForce.Z);
            SetRuntimeField(SkirtTimelineField.Gravity, c.Gravity.X, c.Gravity.Y, c.Gravity.Z);
            SetRuntimeField(SkirtTimelineField.DeformMargin, root.SurfaceDeformMargin, 0, 0);
            SetRuntimeField(SkirtTimelineField.DeformMaxOffset, root.SurfaceDeformMaxOffset, 0, 0);
            ApplyTimelineFields(Owner.Overrides.GetActiveFields(PhysicsGroupId));
        }

        internal bool TryGetRuntimeFloat(string paramId, out float value)
        {
            bool ok = SkirtTimelineOverrideState.TryParseField(paramId, out var field);
            value = ok ? this[field] : 0f;
            return ok;
        }

        internal bool TryGetRuntimeVector(string paramId, out Vector3 value)
        {
            bool ok = SkirtTimelineOverrideState.TryParseField(paramId, out var field);
            value = ok ? new Vector3(this[field, 0], this[field, 1], this[field, 2]) : default;
            return ok;
        }

        internal bool NeedsSurfaceDeformGate(bool enabled) => Gate != enabled;

        internal void SetSurfaceDeformGateInPlace(bool enabled)
        {
            if (ThrowOnSwitch) throw new InvalidOperationException("injected switch failure");
            Gate = enabled;
            Owner.CallLog.Add(GateLabel);
        }

        internal void SyncColliders(SPCRSkirtConfig config) { Owner.CallLog.Add("colliders"); }
        internal void RequestFkResumeConfig() { if (IsPausedForFk) FkConfigRequested = true; }
    }

    partial class SpcrSkirtCharaController
    {
        private SPCRSkirtConfig _config => Config;
        internal readonly SkirtPersistenceGuard.Outfit Outfit = new SkirtPersistenceGuard.Outfit();
        internal bool IsConfigEnabled = true, IsStudioSkirtFkActive;
        internal bool _rebuildPending, _rebuildDeferredUntilVisible = false, _liveGrabSnapshotsCaptured;
        private bool _suppressGrabsOnNextRebuild = false, _suppressLiveGrabRemapOnNextRebuild = false;
        internal int Captures;
        internal SkirtLiveGrabSlotSnapshot<object>[] CaptureResult = new SkirtLiveGrabSlotSnapshot<object>[MaxGrabSlots];
        /// <summary>A shared fixed list keeps the 0-byte measurements free of log growth.</summary>
        internal readonly List<string> CallLog = new List<string>(4096);
        internal bool AccessoryWait;
        internal Action RemapDuringBuild;

        internal SkirtTimelineOverrideState Overrides => _timelineOverrides;
        internal SkirtLiveGrabSlotSnapshot<object>[] PendingSnapshots => _pendingLiveGrabSnapshots;
        internal List<SkirtSpcrInstance> Instances => _instances;
        internal bool ChainPinned(int slot) => _grabUnresolvedReasons[slot] == SkirtGrabUnresolvedReason.None;
        internal bool RearmRequired { get => _grabRearmRequired[0]; set => _grabRearmRequired[0] = value; }
        internal bool NeedsRePick { get => _liveGrabNeedsPick[0]; set => _liveGrabNeedsPick[0] = value; }
        internal float CleanupStrength(SkirtSpcrInstance inst) => ConfirmedCleanupStrength(inst);
        internal bool CleanupEditing(SkirtSpcrInstance inst) => IsCleanupStrengthEditing(inst);
        internal void RegisterGroups() => RegisterTimelineGroups();

        internal SkirtSpcrInstance AddRuntime(string name, string groupId = "skirt", int chains = 8, int priority = 3)
        {
            var inst = AddGrabInstance(name, chains);
            inst.Owner = this;
            inst.GateLabel = "gate:" + name;
            inst.PhysicsGroupId = groupId;
            inst.DeformerPriority = priority;
            _grabInstanceViewsScratch[_instances.Count - 1].PhysicsGroupId = groupId;
            inst.ApplyConfig(Config);
            return inst;
        }

        /// <summary>Same order as TickLateUpdate; pinned by af1-tick-order-source-contract.</summary>
        internal void TimelineTick()
        {
            ConfirmTimelineRequests();
            if (_rebuildPending) RebuildNow(_instances.Count > 0 ? _instances[0].GrabChainCount : 8);
            if (IsConfigEnabled && !IsStudioSkirtFkActive && _instances.Count > 0) ApplyTimelineToInstances();
        }

        /// <summary>Same order as RebuildNowCore; pinned by af1-rebuild-order-source-contract.</summary>
        internal void RebuildNow(int chains)
        {
            ConfirmTimelineRequests();
            _rebuildPending = false;
            EnsureLiveGrabSnapshotsCaptured();
            if (AccessoryWait)
            {
                _rebuildPending = true;
                return;
            }
            DiscardLiveGrabSnapshots();
            _instances.Clear();
            AddRuntime("rebuilt", "skirt", chains);
            CallLog.Add("build");
            RemapDuringBuild?.Invoke();
            CompleteTimelineAfterBuild();
            for (int i = 0; i < _instances.Count; i++) _instances[i].SyncColliders(Config);
            SPCRSkirt.Deform.SkirtSurfaceDeformManager.SyncCharacterSupplier(this);
            CallLog.Add("settle");
        }

        /// <summary>Same order as OnStudioSkirtFkChanged; pinned by af1-fk-resume-source-contract.</summary>
        internal void SetFk(bool active)
        {
            IsStudioSkirtFkActive = active;
            if (!active) PrepareTimelineForFkResume();
            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                inst.IsPausedForFk = active;
                if (active || !inst.FkConfigRequested) continue;
                inst.FkConfigRequested = false;
                inst.ApplyConfig(Config);
            }
        }

        /// <summary>Commit of a manual edit: config is redistributed to every instance.</summary>
        internal void ApplyEdit()
        {
            RegisterTimelineGroups();
            for (int i = 0; i < _instances.Count; i++) _instances[i].ApplyConfig(Config);
        }
    }
}
