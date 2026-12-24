using System;
using System.Collections.Generic;
using SPCRSkirt.Config;
using SPCRSkirt.Core;

internal static partial class Program
{
    // ---------------------------------------------------------------------------------------------
    // (v) Skirt Grab Phase 2: external targets / sanitize / remap / duplicate / delete / transform
    // ---------------------------------------------------------------------------------------------

    private static void TestGrabPhase2()
    {
        TestGrabPhase2_XmlRoundtrip();
        TestGrabPhase2_CloneAndCopyGlobal();
        TestGrabPhase2_NormalizeDefense();
        TestGrabPhase2_SanitizeOrphans();
        TestGrabPhase2_RemapLoadImport();
        TestGrabPhase2_CopyDuplicate();
        TestGrabPhase2_DeleteClear();
        TestGrabPhase2_ItemTransform();
        TestGrabPhase2_SignatureAndGct();
    }

    private static SPCRSkirtConfig NewGrabPhase2Config()
    {
        var cfg = new SPCRSkirtConfig();
        cfg.EnsureNonNullFields();
        cfg.EnsureGrabSlotsNormalized();
        return cfg;
    }

    private static void SetGrabPhase2Slot(
        SPCRSkirtConfig cfg, int i, SkirtGrabTargetType type, int key, string sub, string group)
    {
        var s = cfg.GrabSlots[i];
        s.TargetType = type;
        s.TargetObjectKey = key;
        s.TargetSubPath = sub ?? string.Empty;
        s.TargetGroupId = group ?? string.Empty;
        s.Enabled = true;
    }

    // (v)-1: Schema v14 XML round-trip of external target fields + Anchors, GrabSlots.Count == 4.
    private static void TestGrabPhase2_XmlRoundtrip()
    {
        var cfg = NewGrabPhase2Config();
        SetGrabPhase2Slot(cfg, 0, SkirtGrabTargetType.OtherCharaLeftHand, 42, "", "skirt");
        cfg.GrabSlots[0].Weight = 0.8f;
        cfg.GrabSlots[0].ChainIndex = 5;
        cfg.GrabSlots[0].DepthRatio = 0.7f;
        cfg.GrabSlots[0].PinchSharpness = 0.6f;
        cfg.GrabSlots[0].LocalOffset = new Vector3Dto(0.1f, 0.2f, 0.3f);
        cfg.GrabSlots[0].Anchors.Add(new GrabInstanceAnchor { SlotKey = "skirt", ChainIndex = 2, DepthRatio = 0.9f });

        SetGrabPhase2Slot(cfg, 1, SkirtGrabTargetType.StudioItem, 7, "root/fk_bone", "");
        cfg.GrabSlots[1].Weight = 0.5f;

        string xml = cfg.ToXml();
        var loaded = SPCRSkirtConfig.FromXml(xml);

        bool ok = loaded != null && loaded.GrabSlots != null &&
                  loaded.GrabSlots.Count == SPCRSkirtConfig.MaxGrabSlots;
        string detail = "slots=" + (loaded != null && loaded.GrabSlots != null ? loaded.GrabSlots.Count.ToString() : "null");

        if (loaded != null && loaded.GrabSlots != null && loaded.GrabSlots.Count >= 2)
        {
            var s0 = loaded.GrabSlots[0];
            var s1 = loaded.GrabSlots[1];

            bool s0ok = s0.TargetType == SkirtGrabTargetType.OtherCharaLeftHand
                && s0.TargetObjectKey == 42
                && s0.TargetSubPath == ""
                && s0.TargetGroupId == "skirt"
                && Close(s0.Weight, 0.8f, 1e-5f)
                && s0.ChainIndex == 5
                && Close(s0.DepthRatio, 0.7f, 1e-5f)
                && Close(s0.PinchSharpness, 0.6f, 1e-5f)
                && s0.LocalOffset != null
                && Close(s0.LocalOffset.X, 0.1f, 1e-5f)
                && Close(s0.LocalOffset.Y, 0.2f, 1e-5f)
                && Close(s0.LocalOffset.Z, 0.3f, 1e-5f)
                && s0.Anchors != null && s0.Anchors.Count == 1
                && s0.Anchors[0].SlotKey == "skirt"
                && s0.Anchors[0].ChainIndex == 2
                && Close(s0.Anchors[0].DepthRatio, 0.9f, 1e-5f);

            bool s1ok = s1.TargetType == SkirtGrabTargetType.StudioItem
                && s1.TargetObjectKey == 7
                && s1.TargetSubPath == "root/fk_bone"
                && Close(s1.Weight, 0.5f, 1e-5f);

            ok = ok && s0ok && s1ok;
            detail += " s0=" + s0ok + " s1=" + s1ok + " anchors=" + (s0.Anchors != null ? s0.Anchors.Count : -1);
        }

        Check("v1-xml-roundtrip-external", ok, detail);
    }

    // (v)-2: Clone() deep copy + CopyCharacterGlobalFrom() independence.
    private static void TestGrabPhase2_CloneAndCopyGlobal()
    {
        var src = NewGrabPhase2Config();
        SetGrabPhase2Slot(src, 0, SkirtGrabTargetType.OtherCharaRightHand, 11, "", "grp");
        SetGrabPhase2Slot(src, 1, SkirtGrabTargetType.StudioItem, 12, "a/b", "");
        src.GrabSlots[0].Anchors.Add(new GrabInstanceAnchor { SlotKey = "k", ChainIndex = 1, DepthRatio = 0.5f });

        var clone = src.Clone();
        bool cloneOk = clone != null && clone.GrabSlots != null && clone.GrabSlots.Count == 4
            && clone.GrabSlots[0].TargetType == SkirtGrabTargetType.OtherCharaRightHand
            && clone.GrabSlots[0].TargetObjectKey == 11
            && clone.GrabSlots[0].TargetGroupId == "grp"
            && clone.GrabSlots[1].TargetObjectKey == 12
            && clone.GrabSlots[1].TargetSubPath == "a/b";

        if (clone != null)
        {
            clone.GrabSlots[0].TargetObjectKey = 999;
            clone.GrabSlots[0].TargetSubPath = "mutated";
            if (clone.GrabSlots[0].Anchors != null && clone.GrabSlots[0].Anchors.Count > 0)
                clone.GrabSlots[0].Anchors[0].ChainIndex = 99;
        }

        bool deepOk = src.GrabSlots[0].TargetObjectKey == 11
            && src.GrabSlots[0].TargetSubPath == ""
            && src.GrabSlots[0].Anchors != null && src.GrabSlots[0].Anchors.Count > 0
            && src.GrabSlots[0].Anchors[0].ChainIndex == 1;

        Check("v2-clone-deepcopy", cloneOk && deepOk, "clone=" + cloneOk + " deep=" + deepOk);

        var dst = NewGrabPhase2Config();
        SetGrabPhase2Slot(dst, 0, SkirtGrabTargetType.SelfLeftHand, -1, "", "");
        dst.CopyCharacterGlobalFrom(src);

        bool copyOk = dst.GrabSlots != null && dst.GrabSlots.Count == 4
            && dst.GrabSlots[0].TargetType == SkirtGrabTargetType.OtherCharaRightHand
            && dst.GrabSlots[0].TargetObjectKey == 11
            && dst.GrabSlots[1].TargetSubPath == "a/b";

        dst.GrabSlots[0].TargetObjectKey = 777;
        bool srcUnaffected = src.GrabSlots[0].TargetObjectKey == 11;

        Check("v2-copy-character-global", copyOk && srcUnaffected,
            "copy=" + copyOk + " srcUnaffected=" + srcUnaffected);
    }

    // (v)-3: Normalize() defense: out-of-range enum, non-external key/sub clear, null subpath.
    private static void TestGrabPhase2_NormalizeDefense()
    {
        var s0 = new SkirtGrabSlotConfig();
        s0.TargetType = (SkirtGrabTargetType)999;
        s0.TargetObjectKey = 123;
        s0.TargetSubPath = "x";
        s0.Normalize();
        bool outOfRange = s0.TargetType == SkirtGrabTargetType.None
            && s0.TargetObjectKey == -1 && s0.TargetSubPath == "";

        var s1 = new SkirtGrabSlotConfig();
        s1.TargetType = SkirtGrabTargetType.SelfLeftHand;
        s1.TargetObjectKey = 456;
        s1.TargetSubPath = "stale";
        s1.Normalize();
        bool selfCleared = s1.TargetType == SkirtGrabTargetType.SelfLeftHand
            && s1.TargetObjectKey == -1 && s1.TargetSubPath == "";

        var s2 = new SkirtGrabSlotConfig();
        s2.TargetType = SkirtGrabTargetType.StudioItem;
        s2.TargetObjectKey = 789;
        s2.TargetSubPath = null;
        s2.Normalize();
        bool nullSub = s2.TargetSubPath == "" && s2.TargetObjectKey == 789
            && s2.TargetType == SkirtGrabTargetType.StudioItem;

        var s3 = new SkirtGrabSlotConfig();
        s3.TargetType = SkirtGrabTargetType.OtherCharaLeftHand;
        s3.TargetObjectKey = 321;
        s3.TargetSubPath = "hand/path";
        s3.Normalize();
        bool externalKept = s3.TargetObjectKey == 321 && s3.TargetSubPath == "hand/path";

        Check("v3-normalize-defense", outOfRange && selfCleared && nullSub && externalKept,
            "outOfRange=" + outOfRange + " selfCleared=" + selfCleared + " nullSub=" + nullSub + " externalKept=" + externalKept);
    }

    // (v)-4: SanitizeOrphanExternalGrabTargets clears only external key/sub, keeps type/weight/offset/group.
    private static void TestGrabPhase2_SanitizeOrphans()
    {
        var cfg = NewGrabPhase2Config();
        SetGrabPhase2Slot(cfg, 0, SkirtGrabTargetType.OtherCharaLeftHand, 10, "", "g1");
        SetGrabPhase2Slot(cfg, 1, SkirtGrabTargetType.StudioItem, 11, "fk/path", "");
        SetGrabPhase2Slot(cfg, 2, SkirtGrabTargetType.OtherCharaRightHand, -1, "", "");
        SetGrabPhase2Slot(cfg, 3, SkirtGrabTargetType.SelfRightHand, -1, "", "");

        cfg.GrabSlots[0].Weight = 0.77f;
        cfg.GrabSlots[0].PinchSharpness = 0.33f;
        cfg.GrabSlots[0].LocalOffset = new Vector3Dto(0.12f, -0.06f, 0.03f);
        cfg.GrabSlots[3].Weight = 0.42f;

        int cleared = cfg.SanitizeOrphanExternalGrabTargets();

        bool c0 = cfg.GrabSlots[0].TargetObjectKey == -1 && cfg.GrabSlots[0].TargetSubPath == "";
        bool c1 = cfg.GrabSlots[1].TargetObjectKey == -1 && cfg.GrabSlots[1].TargetSubPath == "";

        bool retained = cfg.GrabSlots[0].TargetType == SkirtGrabTargetType.OtherCharaLeftHand
            && Close(cfg.GrabSlots[0].Weight, 0.77f, 1e-6f)
            && Close(cfg.GrabSlots[0].PinchSharpness, 0.33f, 1e-6f)
            && cfg.GrabSlots[0].TargetGroupId == "g1"
            && Close(cfg.GrabSlots[0].LocalOffset.X, 0.12f, 1e-6f)
            && Close(cfg.GrabSlots[0].LocalOffset.Y, -0.06f, 1e-6f)
            && Close(cfg.GrabSlots[0].LocalOffset.Z, 0.03f, 1e-6f)
            && cfg.GrabSlots[1].TargetType == SkirtGrabTargetType.StudioItem;

        bool selfUntouched = cfg.GrabSlots[3].TargetType == SkirtGrabTargetType.SelfRightHand
            && Close(cfg.GrabSlots[3].Weight, 0.42f, 1e-6f);

        bool countOk = cleared == 2; // slots 0,1 had key>=0; slot2 already unassigned; slot3 non-external.

        Check("v4-sanitize-orphans", c0 && c1 && retained && selfUntouched && countOk,
            "cleared=" + cleared + " c0=" + c0 + " c1=" + c1 + " retained=" + retained + " self=" + selfUntouched);
    }

    // (v)-5: Scene Load/Import remap via RemapExternalGrabTargetKeys: normal / missing / invalid(self/type).
    private static void TestGrabPhase2_RemapLoadImport()
    {
        var cfg = NewGrabPhase2Config();
        SetGrabPhase2Slot(cfg, 0, SkirtGrabTargetType.OtherCharaLeftHand, 100, "", "g");
        SetGrabPhase2Slot(cfg, 1, SkirtGrabTargetType.StudioItem, 101, "fk/bone", "");
        SetGrabPhase2Slot(cfg, 2, SkirtGrabTargetType.OtherCharaRightHand, 102, "", "");
        SetGrabPhase2Slot(cfg, 3, SkirtGrabTargetType.StudioItem, 103, "keep/path", "");

        // Simulates SpcrSkirtSceneController.OnSceneLoad resolve delegate:
        //  loadedItems: 100->200 (valid char), 103->203 (valid item). 101 missing. 102 present but invalid (self/type).
        var loadedItems = new Dictionary<int, int> { { 100, 200 }, { 103, 203 } };
        var invalidKeys = new HashSet<int> { 102 };

        Func<SkirtGrabTargetType, int, int> resolve = (type, oldKey) =>
        {
            if (invalidKeys.Contains(oldKey)) return -1;
            if (loadedItems.TryGetValue(oldKey, out int newKey)) return newKey;
            return -1;
        };

        int processed = cfg.RemapExternalGrabTargetKeys(resolve);

        bool r0 = cfg.GrabSlots[0].TargetObjectKey == 200 && cfg.GrabSlots[0].TargetSubPath == "";
        bool r1 = cfg.GrabSlots[1].TargetObjectKey == -1 && cfg.GrabSlots[1].TargetSubPath == "";
        bool r2 = cfg.GrabSlots[2].TargetObjectKey == -1 && cfg.GrabSlots[2].TargetSubPath == "";
        bool r3 = cfg.GrabSlots[3].TargetObjectKey == 203 && cfg.GrabSlots[3].TargetSubPath == "keep/path";
        bool countOk = processed == 4;

        Check("v5-remap-load-import", r0 && r1 && r2 && r3 && countOk,
            "processed=" + processed + " r0=" + r0 + " r1=" + r1 + " r2=" + r2 + " r3=" + r3);
    }

    // (v)-6: OnObjectsCopied duplicate remap (D1): set-copy remap, single-copy maintain/clear, source non-pollution.
    private static void TestGrabPhase2_CopyDuplicate()
    {
        var src = NewGrabPhase2Config();
        SetGrabPhase2Slot(src, 0, SkirtGrabTargetType.OtherCharaLeftHand, 50, "", "");
        SetGrabPhase2Slot(src, 1, SkirtGrabTargetType.StudioItem, 51, "item/sub", "");

        // Set (group) duplicate: copiedItems maps source dicKey -> new copied OCI dicKey.
        var setCopied = new Dictionary<int, int> { { 50, 60 }, { 51, 61 } };
        var cloneSet = src.Clone();
        RemapGrabPhase2Duplicate(cloneSet, setCopied, null, null);

        bool setRemap = cloneSet.GrabSlots[0].TargetObjectKey == 60
            && cloneSet.GrabSlots[1].TargetObjectKey == 61
            && cloneSet.GrabSlots[1].TargetSubPath == "item/sub";
        bool srcNotPollutedSet = src.GrabSlots[0].TargetObjectKey == 50 && src.GrabSlots[1].TargetObjectKey == 51;

        // Single character duplicate: no set-copy map; original targets still in scene -> maintain oldKey (D1).
        var emptyCopied = new Dictionary<int, int>();
        var existingAll = new HashSet<int> { 50, 51 };
        var cloneKeep = src.Clone();
        RemapGrabPhase2Duplicate(cloneKeep, emptyCopied, existingAll, null);

        bool singleKeep = cloneKeep.GrabSlots[0].TargetObjectKey == 50 && cloneKeep.GrabSlots[1].TargetObjectKey == 51;
        bool srcNotPollutedKeep = src.GrabSlots[0].TargetObjectKey == 50 && src.GrabSlots[1].TargetObjectKey == 51;

        // Single duplicate where one original target is gone -> that slot clears, the present one keeps.
        var existingPartial = new HashSet<int> { 50 }; // 51 missing
        var cloneMissing = src.Clone();
        RemapGrabPhase2Duplicate(cloneMissing, emptyCopied, existingPartial, null);

        bool singleMissing = cloneMissing.GrabSlots[0].TargetObjectKey == 50
            && cloneMissing.GrabSlots[1].TargetObjectKey == -1
            && cloneMissing.GrabSlots[1].TargetSubPath == "";

        Check("v6-copy-duplicate-remap",
            setRemap && srcNotPollutedSet && singleKeep && srcNotPollutedKeep && singleMissing,
            "set=" + setRemap + " srcClean=" + srcNotPollutedSet + " keep=" + singleKeep +
            " keepSrcClean=" + srcNotPollutedKeep + " missing=" + singleMissing);
    }

    // Mimics SpcrSkirtSceneController.OnObjectsCopied resolve delegate (set-copy map then single-copy fallback).
    private static void RemapGrabPhase2Duplicate(
        SPCRSkirtConfig cloned,
        Dictionary<int, int> copiedItems,
        HashSet<int> existingKeys,
        HashSet<int> invalidKeys)
    {
        cloned.RemapExternalGrabTargetKeys((type, oldKey) =>
        {
            if (invalidKeys != null && invalidKeys.Contains(oldKey)) return -1;
            if (copiedItems != null && copiedItems.TryGetValue(oldKey, out int copiedNewKey))
                return copiedNewKey;
            if (existingKeys != null && existingKeys.Contains(oldKey))
                return oldKey; // D1: original target still in scene -> maintain reference.
            return -1;
        });
    }

    // (v)-7: OnObjectDeleted clear: only matching external slots clear; other IDs and Self* unaffected; callback fires.
    private static void TestGrabPhase2_DeleteClear()
    {
        var cfg = NewGrabPhase2Config();
        SetGrabPhase2Slot(cfg, 0, SkirtGrabTargetType.OtherCharaLeftHand, 77, "", "g0");
        SetGrabPhase2Slot(cfg, 1, SkirtGrabTargetType.StudioItem, 88, "other/path", "g1");
        SetGrabPhase2Slot(cfg, 2, SkirtGrabTargetType.OtherCharaRightHand, 77, "", "g2");
        SetGrabPhase2Slot(cfg, 3, SkirtGrabTargetType.SelfLeftHand, -1, "", "");

        var clearedSlots = new List<int>();
        int cleared = cfg.ClearExternalGrabTargetsByKey(77, slotIndex => clearedSlots.Add(slotIndex));

        bool d0 = cfg.GrabSlots[0].TargetObjectKey == -1 && cfg.GrabSlots[0].TargetSubPath == "";
        bool d2 = cfg.GrabSlots[2].TargetObjectKey == -1 && cfg.GrabSlots[2].TargetSubPath == "";
        bool d1 = cfg.GrabSlots[1].TargetObjectKey == 88 && cfg.GrabSlots[1].TargetSubPath == "other/path";
        bool d3 = cfg.GrabSlots[3].TargetType == SkirtGrabTargetType.SelfLeftHand;

        bool retained = cfg.GrabSlots[0].TargetType == SkirtGrabTargetType.OtherCharaLeftHand
            && cfg.GrabSlots[0].TargetGroupId == "g0"
            && cfg.GrabSlots[2].TargetType == SkirtGrabTargetType.OtherCharaRightHand
            && cfg.GrabSlots[2].TargetGroupId == "g2";

        bool countOk = cleared == 2 && clearedSlots.Count == 2
            && clearedSlots.Contains(0) && clearedSlots.Contains(2);

        Check("v7-delete-clear", d0 && d1 && d2 && d3 && retained && countOk,
            "cleared=" + cleared + " cbCount=" + clearedSlots.Count +
            " has0=" + clearedSlots.Contains(0) + " has2=" + clearedSlots.Contains(2) +
            " d0=" + d0 + " d1=" + d1 + " d2=" + d2 + " d3=" + d3);
    }

    // (v)-8: Scale-independent StudioItem transform: pos + q*offset, no scale input, rigid length preserved.
    private static void TestGrabPhase2_ItemTransform()
    {
        float ox, oy, oz;

        SkirtGrabMath.ComputeGrabTargetPosition(0f, 0f, 0f, 0f, 0f, 0f, 1f, 0.1f, 0.2f, 0.3f, out ox, out oy, out oz);
        bool identity = Close(ox, 0.1f, 1e-6f) && Close(oy, 0.2f, 1e-6f) && Close(oz, 0.3f, 1e-6f);

        SkirtGrabMath.ComputeGrabTargetPosition(5f, 6f, 7f, 0f, 0f, 0f, 1f, 0.1f, 0.2f, 0.3f, out ox, out oy, out oz);
        bool translation = Close(ox, 5.1f, 1e-6f) && Close(oy, 6.2f, 1e-6f) && Close(oz, 7.3f, 1e-6f);

        // +90 deg around Y: q=(0, sin45, 0, cos45); offset (0,0,1) -> (1,0,0).
        float s = 0.70710678f;
        SkirtGrabMath.ComputeGrabTargetPosition(0f, 0f, 0f, 0f, s, 0f, s, 0f, 0f, 1f, out ox, out oy, out oz);
        bool rotY90 = Close(ox, 1f, 1e-4f) && Close(oy, 0f, 1e-4f) && Close(oz, 0f, 1e-4f);

        // Rigid transform preserves offset length regardless of (non-uniform) parent scale (scale never enters).
        float px, py, pz;
        SkirtGrabMath.ComputeGrabTargetPosition(1f, 2f, 3f, 0f, s, 0f, s, 0.4f, -0.2f, 0.3f, out px, out py, out pz);
        float dx = px - 1f, dy = py - 2f, dz = pz - 3f;
        float outLen = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        float inLen = (float)Math.Sqrt(0.4f * 0.4f + (-0.2f) * (-0.2f) + 0.3f * 0.3f);
        bool magnitude = Close(outLen, inLen, 1e-4f);

        Check("v8-item-transform-scale-independent", identity && translation && rotY90 && magnitude,
            "identity=" + identity + " translation=" + translation +
            " rotY90=(" + ox.ToString("F3") + "," + oy.ToString("F3") + "," + oz.ToString("F3") + ")" +
            " mag=" + magnitude + " outLen=" + outLen.ToString("F4") + " inLen=" + inLen.ToString("F4"));
    }

    // (v)-9: ExternalSignatureChanged single-field detection + GctValueGate same-value skip.
    private static void TestGrabPhase2_SignatureAndGct()
    {
        bool same = !SkirtGrabMath.ExternalSignatureChanged(3, 5, "sub", "grp", 3, 5, "sub", "grp");
        bool nullEmpty = !SkirtGrabMath.ExternalSignatureChanged(3, 5, null, null, 3, 5, "", "");

        bool chType = SkirtGrabMath.ExternalSignatureChanged(3, 5, "s", "g", 4, 5, "s", "g");
        bool chKey = SkirtGrabMath.ExternalSignatureChanged(3, 5, "s", "g", 3, 6, "s", "g");
        bool chSub = SkirtGrabMath.ExternalSignatureChanged(3, 5, "s", "g", 3, 5, "s2", "g");
        bool chGrp = SkirtGrabMath.ExternalSignatureChanged(3, 5, "s", "g", 3, 5, "s", "g2");

        bool sigOk = same && nullEmpty && chType && chKey && chSub && chGrp;

        // Grab2/Grab3 GCT properties use the same GctValueGate as Grab0/Grab1.
        bool gct = !GctValueGate.BoolChanged(true, true) && GctValueGate.BoolChanged(true, false)
            && !GctValueGate.IntChanged(3, 3) && GctValueGate.IntChanged(3, 4)
            && !GctValueGate.FloatChanged(0.5f, 0.5f) && GctValueGate.FloatChanged(0.5f, 0.6f)
            && !GctValueGate.VectorChanged(1f, 2f, 3f, 1f, 2f, 3f)
            && GctValueGate.VectorChanged(1f, 2f, 3f, 1f, 2f, 3.1f);

        Check("v9-signature-gct-gate", sigOk && gct, "sig=" + sigOk + " gct=" + gct);
    }
}
