using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using UnityEngine;

// Minimal hierarchy for the linked SkirtBuildSignatureScanner: components are listed explicitly, ownership follows transform.parent.
public sealed class DynamicBone : UnityEngine.Object
{
    public bool enabled = true;
    public Transform m_Root = new Transform();
    public readonly GameObject gameObject = new GameObject();
    public Transform transform => gameObject.transform;
}

public sealed class ChaAccessoryComponent : UnityEngine.Object
{
    public GameObject gameObject = new GameObject();
}

internal sealed partial class ChaControl
{
    internal GameObject objBody = new GameObject(), objHead = new GameObject();
    internal GameObject[] objHair = { new GameObject() };
    internal GameObject[] objClothes = { new GameObject(), new GameObject(), null };
    internal GameObject[] objAccessory = { new GameObject(), null };
    internal readonly List<UnityEngine.Object> Components = new List<UnityEngine.Object>();

    internal void GetComponentsInChildren<T>(bool includeInactive, List<T> result) where T : UnityEngine.Object
    {
        result.Clear();
        for (int i = 0; i < Components.Count; i++)
        {
            var component = Components[i] as T;
            if (!ReferenceEquals(component, null)) result.Add(component);
        }
    }
}

internal static partial class Program
{
    private static int _agChecks;

    private static void Ag(string name, bool ok, string detail = "ok")
    {
        _agChecks++;
        Check(name, ok, detail);
    }

    /// <summary>ag: Backlog-5 to 8 of v0.2.x. Pure logic and the signature scanner are the linked product sources.</summary>
    private static void TestBacklogV02xAg()
    {
        _agChecks = 0;
        BacklogV02x.ShowAccessory();
        BacklogV02x.Reservation();
        BacklogV02x.Blockers();
        BacklogV02x.ConfigSignature();
        BacklogV02x.HierarchySignature();
        BacklogV02x.RebuildContracts();
        BacklogV02x.AttachTable();
        BacklogV02x.GroupPresets();
        Console.WriteLine("ag checks=" + _agChecks);
    }

    private static class BacklogV02x
    {
        private const SkirtRebuildReason Hook = SkirtRebuildReason.StateHook, General = SkirtRebuildReason.General;

        private static string Source(string file) => CleanupSource("src/SPCRSkirt.Shared/" + file).Replace("\r\n", "\n");

        // ---- Backlog-5 --------------------------------------------------------------------------

        internal static void ShowAccessory()
        {
            bool[] states = { true, false };
            Ag("ag5-real-change", SkirtRebuildSkipLogic.IsAccessoryVisibilityChange(states, 0, false) &&
                SkirtRebuildSkipLogic.IsAccessoryVisibilityChange(states, 1, true));
            Ag("ag5-same-value", !SkirtRebuildSkipLogic.IsAccessoryVisibilityChange(states, 0, true) &&
                !SkirtRebuildSkipLogic.IsAccessoryVisibilityChange(states, 1, false));
            Ag("ag5-out-of-range-and-null", !SkirtRebuildSkipLogic.IsAccessoryVisibilityChange(states, -1, true) &&
                !SkirtRebuildSkipLogic.IsAccessoryVisibilityChange(states, 2, true) &&
                !SkirtRebuildSkipLogic.IsAccessoryVisibilityChange(new bool[0], 0, true) &&
                !SkirtRebuildSkipLogic.IsAccessoryVisibilityChange(null, 0, true));

            string hooks = Source("Hooks/LifecycleHooks.cs");
            string studio = Af6.Body("Hooks/LifecycleHooks.cs", "private static void ApplyStudioHooks(");
            Ag("ag5-patch-source-contract", Af6.InOrder(studio, "nameof(OCIChar.ShowAccessory),", "new[] { typeof(int), typeof(bool) },",
                "prefix: new HarmonyMethod(typeof(StudioHooks), nameof(StudioHooks.ShowAccessoryPrefix)),",
                "postfix: new HarmonyMethod(typeof(StudioHooks), nameof(StudioHooks.ShowAccessoryPostfix)));"));
            Ag("ag5-prefix-postfix-source-contract", Af6.InOrder(hooks,
                "void ShowAccessoryPrefix(OCIChar __instance, int _id, bool _flag, out bool __state)",
                "__instance != null ? __instance.charInfo : null", "cha != null ? cha.fileStatus : null",
                "SkirtRebuildSkipLogic.IsAccessoryVisibilityChange(status.showAccessory, _id, _flag)",
                "void ShowAccessoryPostfix(OCIChar __instance, bool __state)",
                "if (__state) ScheduleCharaRebuild(__instance.charInfo, SkirtRebuildReason.StateHook);"));

            string patches = Af6.Body("Hooks/LifecycleHooks.cs", "private static void ApplyChaControlHooks(");
            Func<string, string> postfixOf = method =>
            {
                int at = patches.IndexOf(method, StringComparison.Ordinal);
                at = at < 0 ? -1 : patches.IndexOf("postfix: ", at, StringComparison.Ordinal);
                return at < 0 ? "" : patches.Substring(at + 9, patches.IndexOfAny(new[] { ')', ',' }, at) - at - 9);
            };
            Ag("ag6-state-hooks-are-the-only-omittable-hooks", postfixOf("nameof(ChaControl.SetClothesState)") == "statePostfix" &&
                postfixOf("nameof(ChaControl.SetAccessoryState)") == "statePostfix" &&
                postfixOf("nameof(ChaControl.SetAccessoryStateAll)") == "statePostfix" &&
                postfixOf("nameof(ChaControl.SetAccessoryStateCategory)") == "statePostfix" &&
                postfixOf("\"ChangeShakeAccessory\"") == "accessoryPostfix" &&
                postfixOf("nameof(ChaControl.ChangeAccessoryParent)") == "accessoryPostfix" &&
                Af6.Occurrences(patches, "postfix: statePostfix") == 4 && Af6.Occurrences(hooks, "SkirtRebuildReason.StateHook") == 2 &&
                hooks.Contains("ScheduleCharaRebuild(ChaControl cha, SkirtRebuildReason reason = SkirtRebuildReason.General)"));
        }

        // ---- Backlog-6 --------------------------------------------------------------------------

        /// <summary>Ticks until the reservation fires, or -1.</summary>
        private static int TicksToFire(ref SkirtRebuildReservation r, int limit = 50)
        {
            for (int i = 1; i <= limit; i++) if (r.Tick()) return i;
            return -1;
        }

        internal static void Reservation()
        {
            var r = new SkirtRebuildReservation();
            Ag("ag6-idle-never-fires", TicksToFire(ref r) == -1 && !r.Pending);
            r.Reserve(4, General);
            int single = TicksToFire(ref r);
            r.Complete();
            Ag("ag6-single-request-keeps-timing-and-fires-once", single == 5 && TicksToFire(ref r) == -1, "ticks=" + single);

            // One request before every tick: the old code reset the delay to 4 each time and never fired.
            foreach (var reason in new[] { Hook, General })
            {
                r = new SkirtRebuildReservation();
                var fired = new List<int>();
                for (int frame = 1; frame <= 60; frame++)
                {
                    r.Reserve(4, reason);
                    if (!r.Tick()) continue;
                    fired.Add(frame);
                    r.Complete();
                }
                Ag("ag6-continuous-requests-still-fire-" + reason, fired.Count == 12 && fired[0] == 5 && fired[11] == 60,
                    "frames=" + string.Join(",", fired));
            }

            r = new SkirtRebuildReservation();
            r.Reserve(4, Hook);
            r.Tick();
            r.Reserve(4, Hook);
            bool notExtended = r.DelayFrames == 3;
            r.Reserve(1, General);
            bool shortened = r.DelayFrames == 1;
            r.Reserve(9, Hook);
            Ag("ag6-pending-delay-only-shrinks", notExtended && shortened && r.DelayFrames == 1);
            Ag("ag6-reasons-accumulate", r.Reasons == (Hook | General));

            // A request that arrives on the firing frame has not reached the hierarchy yet, so it is checked once more.
            r = new SkirtRebuildReservation();
            r.Reserve(4, General);
            for (int i = 0; i < 4; i++) r.Tick();
            r.Reserve(4, General);
            bool fire = r.Tick();
            int settle = r.SettleFrames;
            r.Clear();
            r.RestoreSettleFrames(settle);
            bool gap = !r.Pending;
            int recheck = TicksToFire(ref r) + 1;
            Ag("ag6-late-request-gets-its-full-delay", fire && gap && recheck == 5 && r.Reasons == Hook, "recheck=" + recheck);
            r.Complete();
            Ag("ag6-recheck-does-not-repeat", TicksToFire(ref r) == -1);

            r = new SkirtRebuildReservation();
            r.Reserve(4, General);
            for (int i = 0; i < 3; i++) r.Tick();
            r.RestartDelayOnNextReserve();
            r.Reserve(4, General);
            bool restarted = r.DelayFrames == 4;
            r.Tick();
            r.Reserve(4, General);
            Ag("ag6-outfit-change-restarts-delay-once", restarted && r.DelayFrames == 3);

            r = new SkirtRebuildReservation();
            r.Reserve(4, Hook);
            r.Clear();
            bool cleared = TicksToFire(ref r) == -1;
            r.Retry(4);
            Ag("ag6-direct-rebuild-clears-and-retry-is-general", cleared && r.Pending && r.DelayFrames == 4 && r.Reasons == General);
        }

        internal static void Blockers()
        {
            Ag("ag6-state-hook-alone-may-skip", SkirtRebuildSkipLogic.CanCompare(Hook, SkirtRebuildBlocker.None));
            Ag("ag6-general-never-skips", !SkirtRebuildSkipLogic.CanCompare(General, SkirtRebuildBlocker.None) &&
                !SkirtRebuildSkipLogic.CanCompare(Hook | General, SkirtRebuildBlocker.None) &&
                !SkirtRebuildSkipLogic.CanCompare(SkirtRebuildReason.None, SkirtRebuildBlocker.None));
            foreach (SkirtRebuildBlocker blocker in Enum.GetValues(typeof(SkirtRebuildBlocker)))
                if (blocker != SkirtRebuildBlocker.None)
                    Ag("ag6-blocked-by-" + blocker, !SkirtRebuildSkipLogic.CanCompare(Hook, blocker));
        }

        private static readonly HashSet<string> StructuralFields = new HashSet<string>
        {
            "IncludeTopClothes", "IncludeBotClothes", "IncludeAccessorySkirts", "EnableModHeuristic", "ModMinRadialChains",
            "AutoTrimUnweightedTail", "ExcludedBoneKeywords", "SlotAssignments", "Groups"
        };

        private static FieldInfo[] ConfigFields() => typeof(SPCRSkirtConfig).GetFields(BindingFlags.Public | BindingFlags.Instance);

        /// <summary>Moves a field away from its current value. False when the field type is unknown to the test.</summary>
        private static bool Mutate(SPCRSkirtConfig config, FieldInfo field)
        {
            object value = field.GetValue(config);
            var type = field.FieldType;
            if (type == typeof(bool)) value = !(bool)value;
            else if (type == typeof(int)) value = (int)value + 1;
            else if (type == typeof(float)) value = (float)value * .9f + .01f;
            else if (type == typeof(string)) value = value + "x";
            else if (type.IsEnum) value = Enum.ToObject(type, Convert.ToInt32(value) + 1);
            else if (type == typeof(CurveDto)) value = CurveDto.Linear(.3f, .7f);
            else if (type == typeof(Vector3Dto)) value = new Vector3Dto(1f, 2f, 3f);
            else if (type == typeof(CharacterColliderConfig)) value = new CharacterColliderConfig { ColliderFriction = .77f };
            else if (type == typeof(List<string>)) value = new List<string> { "keyword" };
            else if (type == typeof(List<SlotGroupAssignment>)) value = new List<SlotGroupAssignment> { new SlotGroupAssignment { SlotKey = "Acc:3", GroupId = "g2" } };
            else if (type == typeof(List<PhysicsGroupConfig>)) value = new List<PhysicsGroupConfig> { new PhysicsGroupConfig { GroupId = "g2" } };
            else if (type == typeof(List<SkirtGrabSlotConfig>)) value = new List<SkirtGrabSlotConfig> { new SkirtGrabSlotConfig { Enabled = true, ChainIndex = 5, Weight = .4f } };
            else return false;
            field.SetValue(config, value);
            return true;
        }

        private static SkirtBuildSignature Sign(SPCRSkirtConfig config)
        {
            var signature = new SkirtBuildSignature();
            SkirtBuildSignatureConfig.Add(ref signature, config);
            return signature;
        }

        internal static void ConfigSignature()
        {
            var baseline = Sign(new SPCRSkirtConfig());
            Ag("ag6-signature-needs-capture", baseline.Matches(Sign(new SPCRSkirtConfig())) &&
                !default(SkirtBuildSignature).Matches(default(SkirtBuildSignature)) && !baseline.Matches(default(SkirtBuildSignature)));

            var leaked = new List<string>();
            var missed = new List<string>();
            int fields = 0;
            foreach (var field in ConfigFields())
            {
                var config = new SPCRSkirtConfig();
                if (!Mutate(config, field)) { leaked.Add("unknown type: " + field.Name); continue; }
                fields++;
                bool same = baseline.Matches(Sign(config));
                if (StructuralFields.Contains(field.Name) ? same : !same)
                    (same ? missed : leaked).Add(field.Name);
            }
            Ag("ag6-timeline-grab-l2-physics-not-in-signature", leaked.Count == 0, "fields=" + fields + " leaked=" + string.Join(",", leaked));
            Ag("ag6-structural-settings-in-signature", missed.Count == 0, "missed=" + string.Join(",", missed));

            var grouped = new SPCRSkirtConfig { Groups = new List<PhysicsGroupConfig> { new PhysicsGroupConfig() } };
            var before = Sign(grouped);
            grouped.Groups[0].EnableSurfaceDeform = !grouped.Groups[0].EnableSurfaceDeform;
            grouped.Groups[0].CustomPhysics = new SPCRSkirtConfig { BlendRatio = .5f };
            Ag("ag6-group-l2-and-physics-not-in-signature", before.Matches(Sign(grouped)));

            var assigned = new SPCRSkirtConfig { SlotAssignments = new List<SlotGroupAssignment> { new SlotGroupAssignment { SlotKey = "Acc:3", GroupId = "g" } } };
            before = Sign(assigned);
            assigned.SlotAssignments[0].GroupId = "";
            bool off = !before.Matches(Sign(assigned));
            assigned.SlotAssignments[0].GroupId = "g";
            assigned.SlotAssignments[0].MaxDepth = 3;
            Ag("ag6-slot-off-and-depth-in-signature", off && !before.Matches(Sign(assigned)));
        }

        internal static void HierarchySignature()
        {
            var config = new SPCRSkirtConfig();
            var cha = new ChaControl();
            Func<GameObject, SkinnedMeshRenderer> addSmr = parent =>
            {
                var smr = new SkinnedMeshRenderer();
                smr.transform.parent = parent != null ? parent.transform : null;
                cha.Components.Add(smr);
                return smr;
            };
            Func<GameObject, DynamicBone> addDb = parent =>
            {
                var bone = new DynamicBone();
                bone.transform.parent = parent.transform;
                cha.Components.Add(bone);
                return bone;
            };
            var bottom = cha.objClothes[1];
            var accessory = cha.objAccessory[0];
            accessory.transform.parent = cha.objHead.transform;
            var fullSmr = addSmr(bottom);
            var halfSmr = addSmr(bottom);
            halfSmr.gameObject.activeInHierarchy = false;
            var accessorySmr = addSmr(accessory);
            var unknownSmr = addSmr(null);
            var faceSmr = addSmr(cha.objHead);
            var db = addDb(accessory);
            var managedDb = addDb(bottom);
            managedDb.enabled = false;
            var hairDb = addDb(cha.objHair[0]);
            var extra = new ChaAccessoryComponent();
            cha.Components.Add(extra);

            Func<SkirtBuildSignature> capture = () => SkirtBuildSignatureScanner.Capture(cha, config);
            var built = capture();
            Ag("ag6-unchanged-hierarchy-matches", built.IsValid && built.Matches(capture()));
            Ag("ag6-null-chara-is-invalid", !SkirtBuildSignatureScanner.Capture(null, config).IsValid);

            // Every change must break the match, and undoing it must restore the match.
            Action<string, Action, Action> changes = (name, apply, undo) =>
            {
                apply();
                bool changed = !built.Matches(capture());
                undo();
                Ag("ag6-change-" + name, changed && built.Matches(capture()));
            };
            changes("clothes-active", () => bottom.activeInHierarchy = false, () => bottom.activeInHierarchy = true);
            changes("accessory-shown-or-hidden", () => accessory.activeInHierarchy = false, () => accessory.activeInHierarchy = true);
            changes("extra-accessory-active", () => extra.gameObject.activeInHierarchy = false, () => extra.gameObject.activeInHierarchy = true);
            changes("half-undressed", () => { fullSmr.gameObject.activeInHierarchy = false; halfSmr.gameObject.activeInHierarchy = true; },
                () => { fullSmr.gameObject.activeInHierarchy = true; halfSmr.gameObject.activeInHierarchy = false; });
            changes("accessory-parent", () => accessory.transform.parent = cha.objBody.transform, () => accessory.transform.parent = cha.objHead.transform);
            changes("db-disabled", () => db.enabled = false, () => db.enabled = true);
            changes("managed-db-enabled-externally", () => managedDb.enabled = true, () => managedDb.enabled = false);
            changes("db-active", () => db.gameObject.activeInHierarchy = false, () => db.gameObject.activeInHierarchy = true);
            var root = db.m_Root;
            changes("db-root", () => db.m_Root = new Transform(), () => db.m_Root = root);
            changes("smr-enabled", () => accessorySmr.enabled = false, () => accessorySmr.enabled = true);
            changes("smr-owner", () => accessorySmr.transform.parent = bottom.transform, () => accessorySmr.transform.parent = accessory.transform);
            changes("smr-removed", () => cha.Components.Remove(unknownSmr), () => cha.Components.Insert(3, unknownSmr));
            changes("clothes-replaced", () => cha.objClothes[1] = new GameObject(), () => cha.objClothes[1] = bottom);
            changes("accessory-loaded", () => cha.objAccessory[1] = new GameObject(), () => cha.objAccessory[1] = null);
            changes("include-accessory", () => config.IncludeAccessorySkirts = false, () => config.IncludeAccessorySkirts = true);

            faceSmr.enabled = false;
            faceSmr.gameObject.activeInHierarchy = false;
            hairDb.enabled = false;
            unknownSmr.enabled = false;
            fullSmr.Binding = new[] { new Transform() };
            fullSmr.sharedMesh = new Mesh();
            config.EnableSurfaceDeform = true;
            config.SurfaceDeformMargin = .02f;
            config.Gravity = new Vector3Dto(0f, 0f, 0f);
            Ag("ag6-face-hair-own-mesh-and-timeline-values-ignored", built.Matches(capture()));

            capture();
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) SkirtBuildSignatureScanner.Capture(cha, config);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Ag("ag6-capture-zero-gc", bytes == 0, bytes + " B");
        }

        internal static void RebuildContracts()
        {
            const string Chara = "Core/SpcrSkirtCharaController.cs", Skip = "Core/SpcrSkirtCharaController.RebuildSkip.cs";
            const string Invalidate = "_builtSignature = default(SkirtBuildSignature);";
            const string Capture = "_builtSignature = SkirtBuildSignatureScanner.Capture(ChaControl, Config);";
            string chara = Source(Chara);

            Ag("ag6-schedule-source-contract", Af6.InOrder(Af6.Body(Skip, "public void ScheduleRebuild("),
                "SkirtRebuildReason reason = SkirtRebuildReason.General", "if (reason != SkirtRebuildReason.StateHook) " + Invalidate,
                "_rebuildReservation.Reserve(delayFrames, reason);"));
            Ag("ag6-run-source-contract", Af6.InOrder(Af6.Body(Skip, "private void RunReservedRebuild()"),
                "if (CanSkipReservedRebuild())", "_rebuildReservation.Complete();", "return;",
                "int settleFrames = _rebuildReservation.SettleFrames;", "RebuildNow();", "RestoreSettleFrames(settleFrames);"));
            Ag("ag6-skip-condition-source-contract", Af6.InOrder(Af6.Body(Skip, "private bool CanSkipReservedRebuild()"),
                "SkirtRebuildSkipLogic.CanCompare(_rebuildReservation.Reasons, CollectRebuildBlockers())",
                "&& _builtSignature.Matches(SkirtBuildSignatureScanner.Capture(ChaControl, Config))", "&& !HasUnreadyAccessorySlots();"));
            string blockers = Af6.Body(Skip, "private SkirtRebuildBlocker CollectRebuildBlockers()");
            Ag("ag6-blockers-source-contract", new[] { "!IsConfigEnabled", "!IsCharaHierarchyReadyForScan()", "_rebuildDeferredUntilVisible",
                "_accessoryReadyWaitActive", "_suppressGrabsOnNextRebuild", "_suppressLiveGrabRemapOnNextRebuild", "_pendingLiveGrabSnapshots != null",
                "_pendingFkResumeBuild", "_fkLifecycle.PendingFullBuild", "EnsureStudioFkStateCurrent(forceQueryInStudio: true)" }.All(blockers.Contains));

            // Only the reservation path may skip: direct RebuildNow() callers always rebuild.
            Ag("ag6-direct-rebuild-never-skips", Af6.Body(Chara, "public void RebuildNow()").Length > 0 &&
                !Af6.Body(Chara, "public void RebuildNow()").Contains("Skip") && !Af6.Body(Chara, "private void RebuildNowCore()").Contains("Skip(") &&
                Af6.Occurrences(chara, "RunReservedRebuild();") == 1 && !chara.Contains("SkirtRebuildReason.StateHook"));
            Ag("ag6-release-invalidates-source-contract",
                Af6.Body(Chara, "public void ReleaseAllSafe(").Contains(Invalidate) &&
                Af6.InOrder(Af6.Body(Chara, "private void ReleaseExcludedInstancesBeforeAccessoryWait("), "if (!releasedAny) return;", Invalidate) &&
                Af6.InOrder(chara, "_owner._instances.RemoveAt(instanceIndex);", "_owner." + Invalidate));
            string core = Af6.Body(Chara, "private void RebuildNowCore()");
            Ag("ag6-capture-after-build-source-contract", Af6.Occurrences(core, Capture) == 2 && Af6.InOrder(core,
                "_rebuildReservation.Clear();", "_rebuildReservation.Retry(AccessoryRetryDelayFrames);", "ReleaseAllSafe(true);",
                "if (groups.Count == 0)", Capture, "allBuilt = false;", "TryRunInitialSettle(false);", "if (allBuilt) " + Capture));
            Ag("ag6-outfit-change-restarts-source-contract", Af6.InOrder(Af6.Body(Chara, "public void OnOutfitWillChange("),
                "_rebuildReservation.RestartDelayOnNextReserve();", "ReleaseAllSafe(restoreDynamicBones);"));
        }

        // ---- Backlog-7 --------------------------------------------------------------------------

        /// <summary>Mix of real RefObjKey names; values are deliberately not the ordinals.</summary>
        private enum AttachKey
        {
            HeadParent = 100, HairParent = 7, a_n_hair_pony = 3, a_n_headtop = 50, a_n_megane = 51, a_n_neck = 52, a_n_bust_f = 53,
            a_n_back = 54, a_n_waist = 55, a_n_leg_L = 56, a_n_ind_R = 57, a_n_kokan = 58, k_f_handL_00 = 59, k_f_shoulderR_00 = 60,
            ObjEyeline = 61, ObjBody = 62, S_CTOP_T_DEF = 63, DB_SKIRT_TOP = 64, A_ROOTBONE = 65, k_f_handL_01 = 200
        }

        internal static void AttachTable()
        {
            // The enum "head" answer is used only for names the prefix rules do not know.
            Func<string, bool> head = name => name == "ObjEyeline" || name == "a_n_neck";
            var names = Enum.GetNames(typeof(AttachKey));
            var values = (AttachKey[])Enum.GetValues(typeof(AttachKey));

            var expected = new List<string>();
            for (int i = 0; i < names.Length; i++)
            {
                var region = SkirtSlotClassifier.ClassifyAttachKey(names[i]);
                if (names[i] == "HeadParent" || names[i] == "HairParent") region = SkirtAttachRegion.Head;
                if (region == SkirtAttachRegion.Unknown && head(names[i])) region = SkirtAttachRegion.Head;
                if (region != SkirtAttachRegion.Unknown) expected.Add(values[i] + "=" + region);
            }
            var table = SkirtSlotClassifier.BuildAttachKeyTable<AttachKey>(names, values, head);
            var actual = table.Select(e => e.Key + "=" + e.Region).ToList();
            Ag("ag7-table-equals-previous-loop", expected.SequenceEqual(actual), string.Join(" ", actual));
            Ag("ag7-known-regions", actual.Contains("HeadParent=Head") && actual.Contains("HairParent=Head") && actual.Contains("ObjEyeline=Head") &&
                actual.Contains("a_n_neck=UpperBody") && actual.Contains("a_n_waist=WaistLowerBody") && actual.Contains("k_f_handL_01=UpperBody") &&
                table.All(e => e.Region != SkirtAttachRegion.Unknown) && !actual.Any(a => a.StartsWith("ObjBody") || a.StartsWith("DB_SKIRT_TOP")));
            Ag("ag7-no-head-callback", SkirtSlotClassifier.BuildAttachKeyTable<AttachKey>(names, values, null).Length == table.Length - 1);

            // Other plugins replace the result of Enum.GetValues, so the array type is not guaranteed.
            Func<string[], Array, List<string>> build = (n, v) =>
                SkirtSlotClassifier.BuildAttachKeyTable<AttachKey>(n, v, head).Select(e => e.Key + "=" + e.Region).ToList();
            Ag("ag7-int-array", build(names, values.Select(v => (int)v).ToArray()).SequenceEqual(expected));
            Ag("ag7-object-array-of-enum", build(names, values.Cast<object>().ToArray()).SequenceEqual(expected));
            Ag("ag7-object-array-of-int", build(names, values.Select(v => (object)(int)v).ToArray()).SequenceEqual(expected));

            // Same shape as MoreAccessoryParents: object[] from an ArrayList, with undefined values and their names appended.
            var extended = new System.Collections.ArrayList(values) { Enum.ToObject(typeof(AttachKey), 1000), Enum.ToObject(typeof(AttachKey), 1001) };
            Ag("ag7-extended-object-array", build(names.Concat(new[] { "cf_j_waist01", "cf_j_unknown" }).ToArray(), extended.ToArray())
                .SequenceEqual(expected.Concat(new[] { "1000=WaistLowerBody" })));

            // Bad elements are dropped alone, and the elements after them keep their own names.
            var mixedNames = new[] { "a_n_waist", "a_n_back", "a_n_neck", "a_n_leg_L", "HeadParent", "a_n_kokan", "a_n_bust_f" };
            var mixed = build(mixedNames, new object[] { AttachKey.a_n_waist, null, "text", 56, new object(), 1.5, AttachKey.a_n_bust_f });
            Ag("ag7-bad-elements-skipped", mixed.SequenceEqual(new[] { "a_n_waist=WaistLowerBody", "a_n_leg_L=WaistLowerBody", "a_n_bust_f=UpperBody" }),
                string.Join(" ", mixed));
            Ag("ag7-length-mismatch", build(mixedNames, new[] { 55 }).SequenceEqual(new[] { "a_n_waist=WaistLowerBody" }) &&
                build(new[] { "a_n_waist" }, new[] { 55, 54 }).SequenceEqual(new[] { "a_n_waist=WaistLowerBody" }) &&
                build(names, null).Count == 0 && build(null, values).Count == 0);

            string body = Af6.Body("Core/SkirtDetector.Catalog.cs", "public static Dictionary<Transform, SkirtAttachRegion> BuildAttachNodeMap(");
            Ag("ag7-no-enum-reflection-in-method", body.Contains("chaControl.GetReferenceInfo(AttachKeyTable[i].Key)") && body.Contains("AttachBodyBoneNames[i]") &&
                !body.Contains("Enum.") && !body.Contains("GetValue(") && !body.Contains("string[]"));
            // Static initializers run in textual order, and the head check reads ValidAccessoryParentKeys.
            Ag("ag7-table-initialized-after-its-inputs", Af6.InOrder(Source("Core/SkirtDetector.Catalog.cs"),
                "private static readonly HashSet<string> ValidAccessoryParentKeys", "private static readonly SkirtAttachKeyEntry<ChaReference.RefObjKey>[] AttachKeyTable",
                "SkirtSlotClassifier.BuildAttachKeyTable<ChaReference.RefObjKey>(", "TryCheckPartsOfHead);", "BuildAttachNodeMap("));

            string catalog = string.Concat(Source("Core/SkirtDetector.Catalog.cs").Where(c => !char.IsWhiteSpace(c)));
            Ag("ag7-no-direct-enum-array-cast", catalog.Contains("Enum.GetValues(typeof(ChaReference.RefObjKey))") && !catalog.Contains("[])Enum.GetValues"));
            Ag("ag7-initializer-cannot-throw", catalog.Contains("AttachKeyTable=CreateAttachKeyTable();") && Af6.InOrder(
                Af6.Body("Core/SkirtDetector.Catalog.cs", "private static SkirtAttachKeyEntry<ChaReference.RefObjKey>[] CreateAttachKeyTable("),
                "try", "Enum.GetNames(", "Enum.GetValues(", "catch (Exception ex)", "LogWarning(", "return new SkirtAttachKeyEntry<ChaReference.RefObjKey>[0];"));
        }

        // ---- Backlog-8 --------------------------------------------------------------------------

        /// <summary>Fields that a group preset must leave at their defaults. Every other field is physics and must round-trip.</summary>
        private static readonly HashSet<string> NotPhysicsFields = new HashSet<string>
        {
            "SchemaVersion", "PresetName", "Enabled", "Groups", "SlotAssignments", "Colliders",
            "AutoTrimUnweightedTail", "AutoTrackParentBoneEdits", "UseExactCaptureStep",
            "IncludeTopClothes", "IncludeBotClothes", "IncludeAccessorySkirts", "EnableModHeuristic", "ModMinRadialChains", "ExcludedBoneKeywords",
            "EnableSurfaceDeform", "SurfaceDeformMargin", "SurfaceDeformMaxOffset", "SurfaceDeformSmoothPasses", "SurfaceDeformSmoothStrength",
            "SurfaceDeformReturnSpeed", "SurfaceDeformUpdateTangents",
            "GrabSlots", "GrabReleaseHardnessScale", "GrabMaxReachScale", "GrabSpreadHops", "GrabExcludePushRadius", "GrabMaxVertexOffset"
        };

        internal static void GroupPresets()
        {
            string previousRoot = BepInEx.Paths.ConfigPath;
            string root = Path.Combine(Path.GetTempPath(), "SPCRSkirt-ag8-" + Guid.NewGuid().ToString("N"));
            BepInEx.Paths.ConfigPath = root;
            try
            {
                PresetManager.Initialize();
                Func<string, string> pathFor = name => Path.Combine(Path.Combine(Path.Combine(root, "SPCRSkirt"), "Presets"), name + ".xml");

                var source = new SPCRSkirtConfig();
                bool allMutated = true;
                foreach (var field in ConfigFields())
                    if (field.Name != "SchemaVersion") allMutated &= Mutate(source, field);
                string sourceXml = source.ToXml();

                var expected = new SPCRSkirtConfig { PresetName = "ag8" };
                int physics = 0;
                foreach (var field in ConfigFields())
                {
                    if (NotPhysicsFields.Contains(field.Name)) continue;
                    field.SetValue(expected, field.GetValue(source));
                    physics++;
                }

                Ag("ag8-saved", allMutated && PresetManager.SavePreset("ag8", source));
                var loaded = PresetManager.LoadPreset("ag8");
                Ag("ag8-physics-round-trips-and-globals-are-defaults",
                    loaded != null && loaded.ToXml() == expected.ToXml() && loaded.ToXml() != sourceXml, "physics fields=" + physics);
                var defaults = new SPCRSkirtConfig();
                defaults.EnsureGrabSlotsNormalized();
                string file = File.ReadAllText(pathFor("ag8"));
                Ag("ag8-named-globals-default", loaded.GrabMaxReachScale == defaults.GrabMaxReachScale && loaded.GrabSpreadHops == defaults.GrabSpreadHops &&
                    loaded.GrabSlots.All(s => !s.Enabled) && loaded.EnableSurfaceDeform == defaults.EnableSurfaceDeform &&
                    loaded.SurfaceDeformMargin == defaults.SurfaceDeformMargin && loaded.AutoTrimUnweightedTail == defaults.AutoTrimUnweightedTail &&
                    loaded.ExcludedBoneKeywords.Count == 0 && loaded.SchemaVersion == 14 && file.Contains("<SchemaVersion>14</SchemaVersion>"));
                Ag("ag8-source-unchanged", source.ToXml() == sourceXml);

                // Group save goes through the display snapshot in the UI; the result must be the same.
                Ag("ag8-snapshot-path", PresetManager.SavePreset("ag8", source.ClonePhysicsSnapshot()) && PresetManager.Replaced &&
                    PresetManager.LoadPreset("ag8").ToXml() == expected.ToXml());

                // Applying it still takes the globals from the character.
                var effective = loaded.ClonePhysicsSnapshot();
                effective.CopyCharacterGlobalFrom(source);
                Ag("ag8-apply-keeps-character-globals", effective.GrabMaxReachScale == source.GrabMaxReachScale &&
                    effective.SurfaceDeformMargin == source.SurfaceDeformMargin && effective.BlendRatio == source.BlendRatio);

                // Presets written by older versions keep their extra values: loading and startup never rewrite the file.
                string old = sourceXml;
                File.WriteAllText(pathFor("old"), old);
                PresetManager.Initialize();
                Ag("ag8-existing-user-xml-untouched", PresetManager.LoadPreset("old")?.GrabSpreadHops == source.GrabSpreadHops &&
                    File.ReadAllText(pathFor("old")) == old);

                string v13 = old.Replace("<SchemaVersion>14</SchemaVersion>", "<SchemaVersion>13</SchemaVersion>");
                File.WriteAllText(pathFor("legacy"), v13);
                Ag("ag8-v13-preset-protected", v13 != old && !PresetManager.SavePreset("legacy", source) && File.ReadAllText(pathFor("legacy")) == v13);

                bool builtIns = true;
                foreach (string name in new[] { "MMDD_PleatedSkirt", "MMDD_FlareSkirt", "TightSkirt", "SoftCloth" })
                {
                    var builtIn = BuiltInSkirtPresets.Create(name).Clone();
                    builtIn.PresetName = name;
                    builtIns &= File.ReadAllText(pathFor(name)).Replace("\r\n", "\n") == builtIn.ToXml().Replace("\r\n", "\n");
                }
                Ag("ag8-built-ins-written-unfiltered", builtIns);

                var exported = SPCRSkirtConfig.FromXml(sourceXml);
                Ag("ag8-whole-character-export-keeps-globals", exported != null && exported.ToXml() == sourceXml &&
                    exported.GrabSpreadHops == source.GrabSpreadHops && exported.EnableSurfaceDeform == source.EnableSurfaceDeform &&
                    Source("UI/SpcrSkirtGui.cs").Contains("target.Config.ToXml()"));
                string manager = Source("Config/PresetManager.cs");
                Ag("ag8-only-user-save-is-filtered", Af6.Occurrences(manager, "CreatePhysicsPreset()") == 1 &&
                    Af6.Body("Config/PresetManager.cs", "public static bool SavePreset(").Contains("Write(name, config.CreatePhysicsPreset(), WriteMode.Save)"));
            }
            finally
            {
                BepInEx.Paths.ConfigPath = previousRoot;
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }
    }
}
