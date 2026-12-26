using System;
using System.IO;
using SPCRSkirt.Core;
using SPCRSkirt.Config;
using SPCRSkirt.Deform;

internal static partial class Program
{
    private static CleanupBoneWeight CleanupWeight(float movable, float external)
    {
        return new CleanupBoneWeight { BoneIndex0 = 1, Weight0 = movable, BoneIndex1 = 0, Weight1 = external };
    }

    private static CleanupBoneWeight[] RunCleanup(CleanupBoneWeight[] input, float strength, int depth, out WeightCleanupStats stats, Vec3f[] positions = null, BoneCleanupRole[] roles = null)
    {
        if (positions == null)
        {
            positions = new Vec3f[input.Length];
            for (int i = 0; i < input.Length; i++) positions[i] = new Vec3f(i, 0f, 0f);
        }
        if (roles == null) roles = new[] { BoneCleanupRole.External, BoneCleanupRole.Movable, BoneCleanupRole.FixedRoot };
        int[] depths = new int[roles.Length];
        for (int b = 0; b < depths.Length; b++) depths[b] = roles[b] == BoneCleanupRole.Movable ? depth : -1;
        return SkirtWeightCleanupLogic.Apply(positions, new Vec3f[input.Length], input, roles, depths, strength, out stats);
    }

    private static bool CleanupSame(CleanupBoneWeight a, CleanupBoneWeight b)
    {
        for (int s = 0; s < 4; s++)
        {
            if (a.GetBoneIndex(s) != b.GetBoneIndex(s)) return false;
            if (BitConverter.ToInt32(BitConverter.GetBytes(a.GetWeight(s)), 0) != BitConverter.ToInt32(BitConverter.GetBytes(b.GetWeight(s)), 0)) return false;
        }
        return true;
    }

    private static bool CleanupValid(CleanupBoneWeight w, int bones)
    {
        float sum = 0f;
        for (int s = 0; s < 4; s++)
        {
            float v = w.GetWeight(s);
            if (float.IsNaN(v) || float.IsInfinity(v) || v < 0f) return false;
            if (v > 0f && (w.GetBoneIndex(s) < 0 || w.GetBoneIndex(s) >= bones)) return false;
            sum += v;
        }
        return Math.Abs(sum - 1f) < 1e-6f;
    }

    private static string CleanupSource(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) dir = dir.Parent;
        if (dir == null) throw new InvalidOperationException("Repository root not found.");
        return File.ReadAllText(Path.Combine(dir.FullName, relative));
    }

    // SkirtSpcrInstance / SPCRJointDynamicsController are not compiled offline, so their contracts are checked on source text.
    private static void TestFindingsSourceContracts()
    {
        string instance = CleanupSource("src/SPCRSkirt.Shared/Core/SkirtSpcrInstance.cs").Replace("\r\n", "\n");
        int start = instance.IndexOf("public void ClearGrabMapping(int slot)", StringComparison.Ordinal);
        int end = start < 0 ? -1 : instance.IndexOf("\n        }", start, StringComparison.Ordinal);
        string body = end < 0 ? string.Empty : instance.Substring(start, end - start);
        int guard = body.IndexOf("if (slot < 0 || slot >= _grabAutoLocked.Length) return;", StringComparison.Ordinal);
        int write = body.IndexOf("_grabAutoLocked[slot] = false;", StringComparison.Ordinal);
        Check("f3-clear-grab-mapping-source-contract", guard >= 0 && write > guard && !body.Contains("ClearGrabSlot"),
            "Source contract: range guard precedes the write; applied pins are kept (no ClearGrabSlot)");

        string controller = CleanupSource("src/SPCRSkirt.Shared/SPCR/SPCRJointDynamicsController.cs").Replace("\r\n", "\n");
        Check("f1-controller-parent-offset-source-contract",
            controller.Contains("SPCRJointDynamicsJob.ResolveInitialParentOffset(\n                        _restPosScratch[i], _restPosScratch[src._RefParentPoint._Index])\n                    : Vector3.down;"),
            "Source contract: controller passes (self, parent) to the shared helper and keeps Vector3.down for roots");
    }

    private static void TestWeightCleanup()
    {
        WeightCleanupStats stats;
        var mixed = CleanupWeight(0.6f, 0.4f);
        var output = RunCleanup(new[] { mixed }, 0f, 3, out stats);
        Check("ab1-strength-zero-bitwise", CleanupSame(mixed, output[0]) && stats.ModifiedCount == 0, "OFF is bit exact");
        bool depthOk = true;
        for (int d = 0; d <= 4; d++)
        {
            output = RunCleanup(new[] { mixed }, 0.6f, d, out stats);
            depthOk &= d == 0 ? CleanupSame(mixed, output[0]) : CleanupValid(output[0], 3) && output[0].Weight1 < mixed.Weight1;
        }
        Check("ab2-depth-normalization", depthOk, "Depth0 protected; Depth1..4 normalized attenuation");
        var body = CleanupWeight(0f, 1f);
        output = RunCleanup(new[] { body }, 1f, 3, out stats);
        Check("ab3-non-skirt", CleanupSame(body, output[0]), "Body-only vertex unchanged");
        var tail = new CleanupBoneWeight { BoneIndex0 = 3, Weight0 = 0.6f, BoneIndex1 = 0, Weight1 = 0.4f };
        var tailRoles = new[] { BoneCleanupRole.External, BoneCleanupRole.Movable, BoneCleanupRole.FixedRoot, BoneCleanupRole.Movable };
        output = RunCleanup(new[] { tail }, 1f, 4, out stats, null, tailRoles);
        Check("ab4-trimmed-descendant-role", output[0].BoneIndex0 == 3 && output[0].Weight0 == 1f, "Descendant marked Movable is retained");
        bool sanitize = true;
        foreach (float bad in new[] { -0.02f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            var corrupt = mixed;
            corrupt.BoneIndex2 = 2; corrupt.Weight2 = bad;
            output = RunCleanup(new[] { corrupt }, 0.6f, 3, out stats);
            sanitize &= CleanupValid(output[0], 3) && output[0].Weight2 == 0f && output[0].BoneIndex2 == 0;
        }
        Check("ab5-invalid-weights", sanitize, "Negative/NaN/Inf slots sanitized");
        var seam = new[] { mixed, CleanupWeight(0.4f, 0.6f) };
        var coincident = new[] { Vec3f.Zero, Vec3f.Zero };
        output = RunCleanup(seam, 0.6f, 3, out stats, coincident);
        float scaleA = output[0].Weight1 / output[0].Weight0 / (seam[0].Weight1 / seam[0].Weight0);
        float scaleB = output[1].Weight1 / output[1].Weight0 / (seam[1].Weight1 / seam[1].Weight0);
        Check("ab6-seam-common-scale", stats.WeldGroupCount == 1 && Math.Abs(scaleA - scaleB) < 1e-6f, "Same scale, independent normalization");
        bool monotonic = true;
        float previous = 1f;
        for (int i = 0; i <= 10; i++)
        {
            output = RunCleanup(new[] { mixed }, i / 10f, 3, out stats);
            monotonic &= output[0].Weight1 <= previous + 1e-6f;
            previous = output[0].Weight1;
        }
        Check("ab7-strength-monotonic", monotonic, "External weight never increases");
        var cfg = new SPCRSkirtConfig();
        cfg.EnsureGroupsNormalized();
        cfg.Groups[0].WeightCleanupStrength = 0.6f;
        var loaded = SPCRSkirtConfig.FromXml(cfg.ToXml());
        Check("ab8-xml-roundtrip", loaded != null && loaded.Groups[0].WeightCleanupStrength == 0.6f, "Strength serialized");
        bool names = SkirtSurfaceSolver.IsOwnPluginMeshName("mesh [SPCRWeightClean]") &&
            SkirtSurfaceSolver.IsOwnPluginMeshName("mesh [spcrsurfaceDeform]") &&
            SkirtSurfaceSolver.IsOwnPluginMeshName("mesh [SPCRWeightClean] [SPCRSurfaceDeform]") &&
            SkirtSurfaceSolver.IsExternalDeformerMeshName("mesh [soft body") &&
            SkirtSurfaceSolver.IsExternalDeformerMeshName("mesh [C2 external") &&
            !SkirtSurfaceSolver.IsOwnPluginMeshName(null) && !SkirtSurfaceSolver.IsOwnPluginMeshName("") &&
            !SkirtSurfaceSolver.IsExternalDeformerMeshName(null) && !SkirtSurfaceSolver.IsExternalDeformerMeshName("");
        Check("ab9-mesh-name-boundaries", names, "Own names distinct from unchanged OSS names");
        output = RunCleanup(new[] { body, CleanupWeight(0.8f, 0.2f) }, 1f, 3, out stats, coincident);
        Check("ab10-zero-denominator", CleanupSame(body, output[0]) && !float.IsNaN(output[0].Weight1), "Body-only seam member remains unchanged when scaled to zero");
        bool indexes = true;
        foreach (int bad in new[] { -1, 3, int.MaxValue })
        {
            var corrupt = mixed; corrupt.BoneIndex2 = bad; corrupt.Weight2 = 0.2f;
            output = RunCleanup(new[] { corrupt }, 0.6f, 3, out stats);
            indexes &= CleanupValid(output[0], 3) && output[0].BoneIndex2 == 0 && output[0].Weight2 == 0f;
        }
        Check("ab11-invalid-index", indexes, "Positive invalid-index slots become zero/index0");
        bool clamp = true;
        float[] values = { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1f, 2f };
        float[] expected = { 0f, 0f, 0f, 0f, 1f };
        for (int i = 0; i < values.Length; i++)
        {
            var group = new PhysicsGroupConfig { WeightCleanupStrength = values[i] };
            group.Normalize(); clamp &= group.WeightCleanupStrength == expected[i];
        }
        Check("ab12-config-clamp", clamp, "Finite guarded Clamp01");
        bool curveOk =
            SkirtWeightCleanupLogic.EffectiveStrengthForDepth(0.85f, -1) == 0f &&
            SkirtWeightCleanupLogic.EffectiveStrengthForDepth(1.0f, 0) == 0f &&
            SkirtWeightCleanupLogic.EffectiveStrengthForDepth(0.0f, 3) == 0f &&
            SkirtWeightCleanupLogic.EffectiveStrengthForDepth(1.0f, 1) == 1f &&
            SkirtWeightCleanupLogic.EffectiveStrengthForDepth(1.0f, 2) == 1f &&
            SkirtWeightCleanupLogic.EffectiveStrengthForDepth(1.0f, 3) == 1f &&
            SkirtWeightCleanupLogic.EffectiveStrengthForDepth(1.0f, 4) == 1f &&
            Math.Abs(SkirtWeightCleanupLogic.EffectiveStrengthForDepth(0.6f, 1) - (float)Math.Pow(0.6, 2.5)) < 1e-6f &&
            Math.Abs(SkirtWeightCleanupLogic.EffectiveStrengthForDepth(0.6f, 2) - (float)Math.Pow(0.6, 1.5)) < 1e-6f &&
            Math.Abs(SkirtWeightCleanupLogic.EffectiveStrengthForDepth(0.6f, 3) - 0.6f) < 1e-6f &&
            Math.Abs(SkirtWeightCleanupLogic.EffectiveStrengthForDepth(0.85f, 1) - (float)Math.Pow(0.85, 2.5)) < 1e-6f &&
            Math.Abs(SkirtWeightCleanupLogic.EffectiveStrengthForDepth(0.85f, 2) - (float)Math.Pow(0.85, 1.5)) < 1e-6f &&
            Math.Abs(SkirtWeightCleanupLogic.EffectiveStrengthForDepth(0.85f, 3) - 0.85f) < 1e-6f;
        Check("ab13-depth-ramp", curveOk, "Exact depth power-curve values (0/s^2.5/s^1.5/s)");
        output = RunCleanup(new[] { mixed }, 1f, 0, out stats);
        Check("ab14-root-full-strength", CleanupSame(mixed, output[0]), "Depth0 bit exact at strength1");
        output = RunCleanup(new[] { body }, 1f, -1, out stats);
        Check("ab15-body-full-strength", CleanupSame(body, output[0]), "No movable influence remains protected");
        var lowMixed = CleanupWeight(0.2f, 0.8f);
        output = RunCleanup(new[] { body, lowMixed }, 0.6f, 3, out stats, coincident);
        Check("ab16-group-average", output[1].Weight1 < lowMixed.Weight1 && output[0].Weight1 == 1f, "Representative wMov0 does not hide valid group mean");
        int[] representatives;
        var weldPositions = new[] { new Vec3f(4.9e-6f, 0f, 0f), new Vec3f(5.1e-6f, 0f, 0f), new Vec3f(3e-5f, 0f, 0f) };
        var weld = SkirtWeightCleanupLogic.BuildPositionWeld(weldPositions, new Vec3f[3], out representatives);
        Check("ab17-weld-neighbor-contract", weld.Count == 2 && weld[0].Count == 2 &&
            SkirtWeightCleanupLogic.PositionQuantum == 1e-5f && SkirtWeightCleanupLogic.WeldPositionEpsilonSq == 1e-10f,
            "Adjacent quantized cells weld with strict distance threshold");
        var lining = new CleanupBoneWeight { BoneIndex0 = 2, Weight0 = 0.2f, BoneIndex1 = 1, Weight1 = 0.4f, BoneIndex2 = 0, Weight2 = 0.4f };
        bool liningOk = true;
        foreach (float distance in new[] { 0f, 0.0001f, 0.0025f })
        {
            var positions = new[] { new Vec3f(1f, 0f, 0f), new Vec3f(1f - distance, 0f, 0f) };
            var normals = new[] { new Vec3f(1f, 0f, 0f), new Vec3f(-1f, 0f, 0f) };
            output = SkirtWeightCleanupLogic.Apply(positions, normals, new[] { mixed, lining },
                new[] { BoneCleanupRole.External, BoneCleanupRole.Movable, BoneCleanupRole.FixedRoot }, new[] { -1, 3, -1 }, 0.6f, out stats);
            liningOk &= output[1].BoneIndex0 == 2 && output[1].Weight0 > 0f && output[1].BoneIndex1 == 1 && Vec3f.Dot(normals[0], normals[1]) <= -0.95f;
        }
        Check("ab18-lining-composition", liningOk, "Opposite normals and 0..2.5mm separation preserve each composition");
        var protectedWeight = new CleanupBoneWeight { BoneIndex0 = 1, Weight0 = 0.4f, BoneIndex1 = 2, Weight1 = 0.3f, BoneIndex2 = 0, Weight2 = 0.3f };
        output = RunCleanup(new[] { protectedWeight }, 1f, 3, out stats);
        Check("ab19-sibling-protected", output[0].BoneIndex1 == 2 && output[0].Weight1 > protectedWeight.Weight1, "Sibling-protected role is retained");
        string cleaner = CleanupSource("src/SPCRSkirt.Shared/Deform/SkirtMeshWeightCleaner.cs");
        Check("ab20-nonbody-source-contract", cleaner.Contains("skippedNonBody") || cleaner.Contains("SkippedNonBody"), "Source contract: non-body diagnostic exists; FixedRoot numerical retention covered by ab19");
        output = RunCleanup(new[] { mixed }, 1f, 3, out stats, null, new[] { BoneCleanupRole.FixedRoot, BoneCleanupRole.Movable, BoneCleanupRole.FixedRoot });
        Check("ab21-body-root-null", CleanupSame(mixed, output[0]) && cleaner.Contains("objBodyBone-null"), "No External set unchanged; source contract null-root reason");
        string instance = CleanupSource("src/SPCRSkirt.Shared/Core/SkirtSpcrInstance.cs");
        Check("ab22-descendant-source-contract", instance.Contains("BonePointDepth") && (cleaner.Contains("parent") || instance.Contains("childCount")), "Source contract: point depth plus descendant traversal; numerical role retention ab4");
        string lease = CleanupSource("src/SPCRSkirt.Shared/Deform/SkirtMeshCloneLease.cs");
        string controller = CleanupSource("src/SPCRSkirt.Shared/Core/SpcrSkirtCharaController.cs");
        string gui = CleanupSource("src/SPCRSkirt.Shared/UI/SpcrSkirtGui.cs");
        string tabs = CleanupSource("src/SPCRSkirt.Shared/UI/SpcrSkirtGui.MainTabs.cs");
        int restore = lease.IndexOf("private void RestoreAndDestroyWeightClone()", StringComparison.Ordinal);
        int swap = restore < 0 ? -1 : lease.IndexOf("Swap(OriginalMesh)", restore, StringComparison.Ordinal);
        int destroy = swap < 0 ? -1 : lease.IndexOf("TryDestroyClones()", swap, StringComparison.Ordinal);
        bool lifecycle = lease.Contains("Dictionary<SkinnedMeshRenderer, SkirtMeshCloneLease>") &&
            lease.Contains("lower-priority") && lease.Contains("ownership-lost") && lease.Contains("external-deformer") &&
            lease.Contains("CleanerOwner != null || DeformerRefCount != 0") &&
            lease.Contains("Renderer.sharedMesh == Expected") && lease.Contains("TrySwapSharedMeshPreservingBlendShapes") &&
            restore >= 0 && swap > restore && destroy > swap && lease.Contains("UnityEngine.Object.Destroy(WeightClone)") &&
            lease.Contains("HideFlags.DontSave") && !lease.Contains("MarkDynamic") &&
            controller.Contains("deferMeshLayer: true") && controller.Contains("HasPendingWeightCleanupChange(ConfirmedCleanupStrength(_instances[i]))") &&
            controller.Contains("priority--") && controller.Contains("catch (Exception ex)") &&
            instance.Replace("\r\n", "\n").Contains("DisposeDeformers();\n            DisposeWeightCleaners();\n            _chaControl = null;") &&
            instance.Contains("return GctValueGate.FloatChanged") && instance.Contains("finally") &&
            lease.Contains("CanApply") && lease.Contains("PurgeDestroyed") &&
            cleaner.Contains("existingLease.CanApply") &&
            instance.Contains("if (_fixedRootBones.Contains(child)) continue;") &&
            gui.Contains("WeightCleanupDebounceSec = 0.15f") && gui.Contains("FlushPendingWeightCleanupApply();") &&
            tabs.Contains("EventType.MouseUp");
        Check("ab23-mesh-guards-source-contract", lifecycle && cleaner.Contains("isReadable") && cleaner.Contains("bindposes") && cleaner.Contains("boneWeights") && cleaner.Contains("65535") && cleaner.Contains("vertexCount"), "Source contract: mesh guards, lease lifecycle, two-pass rebuild, teardown and debounce");
        bool rampMonotonic = true;
        for (int d = 0; d <= 4; d++)
        {
            previous = 1f;
            for (int i = 0; i <= 20; i++)
            {
                output = RunCleanup(new[] { mixed }, i / 20f, d, out stats);
                rampMonotonic &= output[0].Weight1 <= previous + 1e-6f;
                previous = output[0].Weight1;
            }
            if (d >= 1)
            {
                rampMonotonic &= output[0].Weight1 == 0f && Math.Abs(output[0].Weight0 - 1f) < 1e-6f;
            }
            else
            {
                rampMonotonic &= CleanupSame(mixed, output[0]);
            }
        }
        Check("ab24-ramp-monotonic", rampMonotonic, "All depths monotonic non-increasing; d>=1 reaches full 0 external at s=1.0");
        string xml = cfg.ToXml();
        string missingFieldXml = xml.Replace("<WeightCleanupStrength>0.6</WeightCleanupStrength>", "");
        var loadedWithoutField = SPCRSkirtConfig.FromXml(missingFieldXml);
        var cloned = cfg.Groups[0].Clone();
        Check("ab25-v14-clone", missingFieldXml != xml && loadedWithoutField != null &&
            loadedWithoutField.SchemaVersion == 14 && loadedWithoutField.Groups[0].WeightCleanupStrength == 0f &&
            cloned.WeightCleanupStrength == 0.6f && clamp, "Missing v14 field defaults to 0; Clone and Normalize preserve contract");
        string legacyXml = xml.Replace("<SchemaVersion>14</SchemaVersion>", "<SchemaVersion>13</SchemaVersion>");
        Check("ab25-legacy-schema-rejected", legacyXml != xml && SPCRSkirtConfig.FromXml(legacyXml) == null,
            "Explicit v13 XML is rejected");
        cfg.Groups[0].CustomPhysics = cfg.ClonePhysicsSnapshot();
        Check("ab26-preset-snapshot", cfg.Groups[0].WeightCleanupStrength == 0.6f && cfg.Groups[0].Clone().WeightCleanupStrength == 0.6f,
            "Preset-equivalent physics snapshot does not erase group option");
    }
}
