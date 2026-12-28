using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.IsolatedStorage;
using ExtensibleSaveFormat;
using KKAPI.Studio.SaveLoad;
using SPCRSkirt.Core;
using Studio;
using Objects = KKAPI.Utilities.ReadOnlyDictionary<int, Studio.ObjectCtrlInfo>;
using SPCRSkirt.Config;
using static SPCRSkirt.Config.SkirtPersistenceGuard;
using Fields = System.Collections.Generic.Dictionary<string, object>;
using SaveMap = System.Collections.Generic.Dictionary<string, ExtensibleSaveFormat.PluginData>;

internal static partial class Program
{
    private static void TestPersistence()
    {
        Persistence.Xml();
        Persistence.Clothes();
        Persistence.Scenes();
        Persistence.Events();
        Persistence.Presets();
        Persistence.PresetsOnMono20();
    }

    private static partial class Persistence
    {
        private const string Id = "spcr.skirt";
        private const string Alpha = "<SPCRSkirtConfig><SchemaVersion>13</SchemaVersion></SPCRSkirtConfig>";
        private static readonly string Beta = Alpha.Replace("13", "15");
        private static readonly string Current = Alpha.Replace("13", "14");
        private static readonly string Edited = Current.Replace("</SPCR", "<Enabled>true</Enabled></SPCR");

        private static void Assert(string label, bool ok)
        {
            Check("ad1-" + label, ok, "persistence");
        }

        internal static void Xml()
        {
            void Parse(string text, XmlReadStatus expected, int version = 0)
            {
                bool parsed = SPCRSkirtConfig.TryParseXml(text, out var cfg, out var status, out var detected, out _);
                Assert("xml-" + expected + "-" + (text?.Length ?? 0),
                    status == expected && detected == version && parsed == (expected == XmlReadStatus.Ok) && parsed == (cfg != null));
            }

            Parse(null, XmlReadStatus.Empty);
            Parse(" ", XmlReadStatus.Empty);
            Parse("<broken", XmlReadStatus.Malformed);
            Parse("<other/>", XmlReadStatus.Malformed);
            Parse(Current.Replace("<SPCRSkirtConfig>", "<SPCRSkirtConfig xmlns='other'>"), XmlReadStatus.Malformed);
            Parse("<SPCRSkirtConfig/>", XmlReadStatus.DuplicateOrInvalidVersion);
            Parse(Current.Replace("14", "bad"), XmlReadStatus.DuplicateOrInvalidVersion);
            Parse(Current.Replace("14", "14</SchemaVersion><SchemaVersion>14"), XmlReadStatus.DuplicateOrInvalidVersion);
            Parse(Alpha, XmlReadStatus.UnsupportedLegacy, 13);
            Parse(Beta, XmlReadStatus.UnsupportedFuture, 15);
            Parse(Current, XmlReadStatus.Ok, 14);
            Parse(Current.Replace("</SPCR", "<Enabled>bad</Enabled></SPCR"), XmlReadStatus.Malformed, 14);
            string Child(string body) => "<Groups><Group><CustomPhysics>" + body + "</CustomPhysics></Group></Groups>";
            string Nested(string body) => Current.Replace("</SPCR", Child(Child(body)) + "</SPCR");
            const string v = "<SchemaVersion>14</SchemaVersion>";
            Parse(Nested(""), XmlReadStatus.Ok, 14);
            Parse(Nested(v), XmlReadStatus.Ok, 14);
            Parse(Nested(v + v), XmlReadStatus.DuplicateOrInvalidVersion);
            Parse(Nested(v.Replace("14", "13")), XmlReadStatus.UnsupportedLegacy, 13);
            Parse(Nested(v.Replace("14", "15")), XmlReadStatus.UnsupportedFuture, 15);
            Parse(Nested(v.Replace("14", "nan")), XmlReadStatus.DuplicateOrInvalidVersion);
            var root = new SPCRSkirtConfig { SchemaVersion = 13 };
            root.GetOrCreateGroup("A").CustomPhysics = new SPCRSkirtConfig { SchemaVersion = 15 };
            var clone = root.Clone();
            Assert("clone-future-child", clone.SchemaVersion == 14 && clone.FindGroup("A").CustomPhysics.SchemaVersion == 15);
        }

        private static ChaFileClothes Make(object value, int version = 7)
        {
            var plugin = new PluginData { version = version };
            if (value != null) plugin.data.Add(ConfigKey, value);
            plugin.data.Add("unknown", new byte[] { 4, 2 });
            var other = new PluginData { version = 9 };
            other.data["payload"] = 42;
            var map = new SaveMap { [Id] = plugin, ["other"] = other };
            return new ChaFileClothes { Raw = ExtendedSave.MessagePackSerialize(map) };
        }

        private static bool Preserved(ChaFileClothes dest, string xml)
        {
            var map = ExtendedSave.MessagePackDeserialize<SaveMap>(dest.Raw);
            return map.Count == 2 && map[Id].version == 7 && Equals(map[Id].data[ConfigKey], xml) &&
                SameBytes((byte[])map[Id].data["unknown"], new byte[] { 4, 2 }) &&
                map["other"].version == 9 && Equals(map["other"].data["payload"], 42);
        }

        internal static void Clothes()
        {
            var outfit = new Outfit();
            var reports = new Dictionary<string, string>();
            void Save(ChaFileClothes a, ChaFileClothes b = null, ClothesPersistence edit = null, bool single = false)
            {
                reports.Clear();
                ClothesPersistence.Save(a, b, single, Id, Edited, outfit.Generation, edit,
                    (name, result) => reports.Add(name, result));
            }
            ClothesPersistence Authorize(ChaFileClothes a, ChaFileClothes b = null)
                => new ClothesPersistence(a, b, outfit.Generation, ManualAction.Edit, Id);

            var A = Make(Current);
            var B = Make(Beta);
            var C = Make(Alpha);
            var D = Make(Current);
            var slots = new[] { D, B };
            Save(A, Slot(slots, 1));
            Assert("A-current", reports["A"] == null && A.Writes == 1 && Preserved(A, Edited));
            Assert("B-future", reports["B"] != null && B.Writes == 0 && Preserved(B, Beta));
            Assert("D-other-slot", D.Writes == 0 && Preserved(D, Current));
            Save(A, A);
            Assert("AB-once", A.Writes == 2 && reports.Count == 1);
            Save(C, A, null, true);
            Assert("C-only", C.Writes == 0 && reports["C"] != null && A.Writes == 2);
            Save(A, B, null, true);
            Assert("C-equals-A", A.Writes == 3 && B.Writes == 0 && reports.Count == 1 && reports["C"] == null);
            Save(B, A, null, true);
            Assert("C-equals-B", B.Writes == 0 && reports["C"] != null && A.Writes == 3);
            Save(null, Slot(slots, 9));
            Assert("invalid-index-null", reports.Count == 0 && Slot(slots, -1) == null && Slot<object>(null, 0) == null);

            foreach (var value in new object[] { null, "", 42, new byte[] { 7 }, "broken", Alpha, Beta })
            {
                var dest = Make(value);
                var before = dest.Raw;
                Save(dest);
                Assert("protected-" + (value ?? "missing"), dest.Writes == 0 && SameBytes(before, dest.Raw) && reports["A"] != null);
            }
            var other = new PluginData { version = 4 };
            var absent = new ChaFileClothes { Raw = ExtendedSave.MessagePackSerialize(new SaveMap { ["other"] = other }) };
            Save(absent);
            Assert("ID-absent", absent.Writes == 1 && absent.GetAllExtendedData()["other"].version == 4);
            var unknown = new ChaFileClothes { Raw = ExtendedSave.MessagePackSerialize(new SaveMap { [Id] = null }) };
            Save(unknown);
            Assert("unknown-plugin", unknown.Writes == 0 && reports["A"] != null);
            var empty = new ChaFileClothes();
            Save(empty);
            Assert("raw-absent", empty.Writes == 1 && reports["A"] == null);
            var inaccessible = new ChaFileClothes { MissingProperty = true };
            Save(inaccessible);
            Assert("raw-inaccessible", inaccessible.Writes == 0 && reports["A"] != null);
            var unreadable = Make(Current);
            unreadable.FailDecode = 1;
            Save(unreadable);
            Assert("first-decode-failed", unreadable.Writes == 0 && reports["A"] != null && Preserved(unreadable, Current));
            var second = Make(Current);
            second.FailDecode = 2;
            Save(second);
            Assert("second-decode-failed", second.Writes == 1 && reports["A"] != null && Preserved(second, Edited));
            var silent = Make(Current);
            silent.IgnoreAssignment = true;
            Save(silent);
            Assert("readback", reports["A"] != null && Preserved(silent, Current));
            ExtendedSave.FailEncode = true;
            Save(silent);
            ExtendedSave.FailEncode = false;
            Assert("serialization", silent.Writes == 0 && reports["A"] != null);

            var lossy = Make(Current);
            ExtendedSave.BeforeEncode = () => ExtendedSave.LoseOtherId = true;
            Save(lossy);
            ExtendedSave.LoseOtherId = false;
            ExtendedSave.BeforeEncode = null;
            Assert("serializer-loss-blocked", lossy.Writes == 0 && reports["A"] != null && Preserved(lossy, Current));
            var reinitialized = Make(Alpha);
            var oldEdit = Authorize(reinitialized);
            reinitialized.Raw = null;
            Save(reinitialized, null, oldEdit);
            Assert("same-reference-reset", reinitialized.Writes == 0 && reports["A"] != null);
            var consent = Authorize(C);
            C.Raw = Make(Alpha, 8).Raw;
            Save(C, null, consent);
            Assert("version-changed", C.Writes == 0);
            C.Raw = Make(Alpha).Raw;
            var permit = Authorize(C);
            var beta = Make(Beta).Raw;
            C.Raw = beta;
            Save(C, null, permit);
            Assert("alpha-to-beta", reports["A"] != null && C.Writes == 0 && Preserved(C, Beta));
            Save(B, null, Authorize(C));
            Assert("owner-mismatch", B.Writes == 0);
            var changed = Make(Current);
            ExtendedSave.BeforeEncode = () => changed.Raw = beta;
            Save(changed);
            ExtendedSave.BeforeEncode = null;
            Assert("precommit-conflict", changed.Writes == 0 && reports["A"] != null && Preserved(changed, Beta));
            foreach (bool maintain in new[] { false, true })
            foreach (bool settling in new[] { false, true })
            {
                var stale = Authorize(C);
                int old = outfit.Generation;
                outfit.Change();
                Save(C, null, stale);
                Assert("member-init-" + maintain + "-" + settling, C.Writes == 0 &&
                    Outfit.ReloadDisplay(maintain, settling) == (!maintain && !settling) && !outfit.CanFlush(old, C, C));
            }
            Save(D, C);
            Save(C, D);
            Assert("switch-back", C.Writes == 0 && Preserved(C, Beta));
            Save(Make(Beta), null, Authorize(C));
            Assert("destroy-recreate", reports["A"] != null && !outfit.CanFlush(outfit.Generation, A, D));
            A = Make(Alpha);
            B.FailAssignment = true;
            var both = Authorize(A, B);
            Save(A, B, both);
            Assert("partial-A", reports["A"] == null && Preserved(A, Edited));
            Assert("partial-B", reports["B"] != null && B.Writes == 0 && Preserved(B, Beta));
            B.FailAssignment = false;
            Save(A, B, both);
            Assert("no-revival-no-transfer", Preserved(A, Edited) && B.Writes == 0 && Preserved(B, Beta));
        }

        internal static void Scenes()
        {
            var state = new Scene();
            var owner = new object();
            var live = new Dictionary<int, object> { [7] = owner };
            var candidates = new Dictionary<int, string> { [7] = Current };
            var mapping = new Dictionary<int, int> { [7] = 7 };
            int applied = 0;
            bool Apply(object _, SPCRSkirtConfig cfg) { applied++; return true; }
            Fields Save() => state.Save(live, candidates, (v, fields) => { });
            object Original(int key) => ((IDictionary)Save()[SceneKey])[key];
            var occupied = new byte[] { 1, 2 };
            var source = new Fields
            {
                ["X"] = "a", [ArchiveKey] = occupied, [SceneKey] = new Dictionary<int, string> { [7] = Alpha }
            };
            state.Read(false, 7, source, mapping, _ => owner, Apply);
            source.Clear();
            occupied[0] = 99;
            Assert("protected-beats-dirty", Equals(Original(7), Alpha) && applied == 0);
            candidates[7] = Edited;
            var imported = new object();
            live[81] = imported;
            var input = new Fields
            {
                ["X"] = "b", [SceneKey] = new Dictionary<int, string> { [7] = Beta }
            };
            state.Read(true, 8, input, new Dictionary<int, int> { [7] = 81 }, _ => imported, Apply);
            Assert("import-protected", Equals(Original(81), Beta) && Equals(Original(7), Alpha));

            var malformed = new Scene();
            malformed.Read(false, 1, new Fields { [ArchiveKey] = new List<object> { new Fields { ["format"] = 1 } },
                [ArchiveKey + "_1"] = "occupied", [SceneKey] = 42 }, mapping, _ => owner, Apply);
            var fallback = malformed.Save(live, candidates, (v, fields) => { });
            Assert("reserved-unknown", Equals(fallback[ArchiveKey + "_1"], "occupied") &&
                fallback.ContainsKey(ArchiveKey + "_2") && ((IList)fallback[ArchiveKey]).Count == 1);

            var broken = new Scene();
            broken.Read(false, 9, new Fields { [SceneKey] = new byte[] { 6 } }, mapping, _ => owner, Apply);
            var archived = broken.Save(live, candidates, (v, fields) => { });
            var invalid = (IDictionary)((IList)archived[ArchiveKey])[0];
            Assert("non-map", ((byte[])((IDictionary)invalid["unknown"])[SceneKey])[0] == 6 &&
                Equals(((IDictionary)archived[SceneKey])[7], Edited));

            archived[SceneKey] = new Dictionary<object, object> { [7] = Current, ["7"] = Alpha, [99] = 333 };
            for (int i = 0; i < 2; i++)
                state.Read(true, 9, archived, new Dictionary<int, int> { [7] = 91 + i }, _ => new object(), Apply);
            var saved = Save();
            Assert("outer-version-unknown", state.Version == 7 && Equals(saved["X"], "a") &&
                SameBytes((byte[])saved[ArchiveKey], new byte[] { 1, 2 }));
            var records = (IList)saved[ArchiveKey + "_1"];
            var first = (IDictionary)records[0];
            Assert("import-metadata", records.Count == 3 && Equals(first["version"], 8) &&
                Equals(((IList)((IList)first["items"])[0])[2], Beta) &&
                Equals(((IDictionary)first["unknown"])["X"], "b") &&
                Equals(((IList)((IList)first["mapping"])[0])[1], 81));
            for (int i = 1; i < 3; i++)
            {
                var record = (IDictionary)records[i];
                var items = (IList)record["items"];
                Assert("keys-" + i, items.Count == 3 && Equals(((IList)items[0])[1], 7) &&
                    Equals(((IList)items[1])[1], "7") && Equals(((IList)items[1])[2], Alpha) &&
                    Equals(((IList)items[2])[2], 333) && ((IDictionary)record["unknown"])[ArchiveKey] is IList &&
                    Equals(((IList)((IList)record["mapping"])[0])[1], 90 + i));
            }
            state = new Scene();
            mapping[81] = 81;
            state.Read(false, 7, saved, mapping, key => live[key], Apply);
            Assert("restart-no-reapply", ((IList)Save()[ArchiveKey + "_1"]).Count == 3 && applied == 0 &&
                Equals(Original(81), Beta) && Equals(Original(7), Alpha));
            var single = new object();
            var set = new object();
            live[10] = single;
            live[11] = set;
            Assert("single-set-copy", state.Copy(owner, single) && state.Copy(owner, set) &&
                Equals(Original(10), Alpha) && Equals(Original(11), Alpha));
            state.Authorize(single, ManualAction.LoadPreset);
            candidates[10] = Edited;
            Assert("independent-release", Equals(Original(10), Edited) && Equals(Original(7), Alpha) &&
                Equals(Original(11), Alpha) && !state.Copy(single, new object()));
            state.Delete(new object());
            Assert("unrelated-delete", Equals(Original(7), Alpha));
            state.Delete(owner);
            live[7] = new object();
            live[11] = new object();
            Assert("delete-reuse", Equals(Original(7), Edited) && Original(11) == null);
            state.Clear();
            candidates.Clear();
            Assert("clear", Save().Count == 0 && !state.HasInput);
            state.Read(false, 3, new Fields { ["only"] = 42 }, mapping, _ => null, Apply);
            Assert("unknown-only", Equals(Save()["only"], 42));
            state.Clear();
            Assert("empty-load", Save().Count == 0 && state.Version == 1);
            state.Read(false, 1, new Fields { [SceneKey] = new Dictionary<int, string> { [7] = Current } },
                mapping, _ => live[7], Apply);
            Assert("normal-load", applied == 1 && !state.Copy(live[7], single));
        }

        internal static void Events()
        {
            var scene = new SpcrSkirtSceneController();
            var world = Studio.Studio.Instance.dicObjectCtrl;
            OCIChar Add(int id)
            {
                var item = new OCIChar { dicKey = id };
                world[id] = item;
                return item;
            }
            PluginData Input(int version, string xml)
            {
                var data = new PluginData { version = version };
                data.data[SceneKey] = new Dictionary<int, string> { [7] = xml };
                data.data["X"] = version;
                return data;
            }
            string Saved(int id)
            {
                var data = scene.Save();
                if (data == null || !data.data.TryGetValue(SceneKey, out var items)) return null;
                return (string)((IDictionary)items)[id];
            }
            var original = Add(7);
            var outfit = new Outfit();
            int captured = outfit.Generation;
            var before = original.charInfo.Controller.Config;
            outfit.Change();
            Assert("delayed-other-outfit", !outfit.CanFlush(captured, before, before));
            var owner = original.charInfo.Controller;
            scene.Load(SceneOperationKind.Load, Input(7, Alpha), new Objects { [7] = original });
            Assert("no-legacy-apply", owner.Applied == 0);
            owner.ApplySceneConfig(SPCRSkirtConfig.FromXml(Current));
            Assert("apply-scene", Saved(7) == Alpha);
            owner.Config.Enabled = false;
            owner.Config.EnableSurfaceDeform = !owner.Config.EnableSurfaceDeform;
            Assert("OFF-timeline-L2", Saved(7) == Alpha);
            owner.Config.GrabSlots[0].Enabled = true;
            Assert("GCT", Saved(7) == Alpha);
            var external = new OCIItem { dicKey = 3 };
            world[3] = external;
            var slot = owner.Config.GrabSlots[0];
            slot.TargetType = SkirtGrabTargetType.StudioItem;
            slot.TargetObjectKey = 3;
            scene.Delete(external);
            Assert("external-delete", owner.Deleted == 1 && Saved(7) == Alpha);
            slot.TargetObjectKey = 3;
            Assert("sanitize", owner.Config.SanitizeOrphanExternalGrabTargets() == 1 && Saved(7) == Alpha);
            scene.Load(SceneOperationKind.Import, null, new Objects());
            Assert("failed-import", Saved(7) == Alpha);
            var imported = Add(81);
            scene.Load(SceneOperationKind.Import, Input(8, Beta), new Objects { [7] = imported });
            Assert("load-import", Saved(7) == Alpha && Saved(81) == Beta &&
                scene.Save().version == 7 && Equals(scene.Save().data["X"], 7));

            owner.HasModifiedData = false;
            var single = Add(10);
            scene.Copy(new Objects { [7] = single });
            var set = Add(11);
            scene.Copy(new Objects { [7] = set, [3] = new OCIItem { dicKey = 33 } });
            Assert("copy-before-dirty", Saved(10) == Alpha && Saved(11) == Alpha);
            single.charInfo.Controller.HasModifiedData = true;
            SpcrSkirtSceneController.Authorize(single.charInfo.Controller, ManualAction.Enable);
            Assert("manual-scene-only", SPCRSkirtConfig.FromXml(Saved(10)) != null && Saved(7) == Alpha);
            scene.Delete(original);
            Add(7);
            Assert("delete-ID-reuse", Saved(7) == null && Saved(81) == Beta);
            scene.Load(SceneOperationKind.Clear, null, null);
            Assert("event-clear", Saved(81) == null);
            scene.Load(SceneOperationKind.Load, Input(7, Alpha), new Objects { [7] = world[7] });
            scene.Load(SceneOperationKind.Load, null, null);
            Assert("event-empty-load", Saved(7) == null);

            var cfg = SPCRSkirtConfig.FromXml(Edited);
            cfg.GrabSlots[0].TargetType = SkirtGrabTargetType.StudioItem;
            cfg.GrabSlots[0].TargetObjectKey = 4;
            var known = Add(20);
            scene.Load(SceneOperationKind.Import, Input(1, cfg.ToXml()), new Objects { [7] = known, [4] = external });
            Assert("v14-remap", known.charInfo.Controller.Config.GrabSlots[0].TargetObjectKey == 3);
            var copy = Add(21);
            scene.Copy(new Objects { [20] = copy });
            Assert("v14-single", copy.charInfo.Controller.Config.GrabSlots[0].TargetObjectKey == 3);
            var copySet = Add(22);
            scene.Copy(new Objects { [20] = copySet, [3] = new OCIItem { dicKey = 33 } });
            Assert("v14-set", copySet.charInfo.Controller.Config.GrabSlots[0].TargetObjectKey == 33);
            scene.Load(SceneOperationKind.Clear, null, null);
            world.Clear();
            SpcrSkirtCharaController.AllControllers.Clear();
        }

        internal static void Presets()
        {
            string root = Path.Combine(Path.GetTempPath(), "SPCRSkirt-ad1-" + Guid.NewGuid().ToString("N"));
            BepInEx.Paths.ConfigPath = root;
            string dir = Path.Combine(root, "SPCRSkirt", "Presets");
            string PathFor(string name) => Path.Combine(dir, name + ".xml");
            string[] names = { "MMDD_PleatedSkirt", "MMDD_FlareSkirt", "TightSkirt", "SoftCloth" };
            try
            {
                PresetManager.Initialize();
                foreach (string name in names)
                {
                    var path = PathFor(name);
                    Assert("create-" + name, File.Exists(path) && PresetManager.LoadPreset(name)?.SchemaVersion == 14);
                    string original = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "v13", name + ".xml"));
                    string spaced = "\uFEFF" + original.Replace("\r\n", "\n").Replace("\n  ", "\n    ");
                    Assert("original-" + name, OriginalV13(name, original) && OriginalV13(name, spaced));
                    File.WriteAllText(path, spaced);
                    PresetManager.Initialize();
                    Assert("upgrade-" + name, PresetManager.LoadPreset(name)?.SchemaVersion == 14);
                    var variants = new[] {
                        original.Replace("<Enabled>true", "<Enabled>false"), original.Replace(name, "Different"),
                        original.Replace("<SchemaVersion>13</SchemaVersion>", ""), original.Replace(">13<", ">12<"),
                        original.Replace(">13<", ">15<"), original.Replace("<Enabled>", "<Enabled x='42'>"),
                        original.Replace("<Enabled>", "<Other/><Enabled>"),
                        original.Replace("<Enabled>", "<CustomPhysics><SchemaVersion>15</SchemaVersion></CustomPhysics><Enabled>"),
                        "<broken", ""
                    };
                    for (int i = 0; i < variants.Length; i++)
                    {
                        File.WriteAllText(path, variants[i]);
                        PresetManager.Initialize();
                        Assert("preserve-" + name + "-" + i, original != variants[i] &&
                            File.ReadAllText(path) == variants[i] && PresetManager.LoadPreset(name) == null);
                    }
                    File.WriteAllText(path, original);
                    using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                        PresetManager.Initialize();
                        Assert("locked-" + name, PresetManager.LoadPreset(name) == null);
                    }
                    Assert("unreadable-kept-" + name, File.ReadAllText(path) == original);
                    var observed = File.ReadAllBytes(path);
                    File.WriteAllText(path, Beta);
                    bool failed = false;
                    try { PresetManager.CommitFile(path, observed, Edited); }
                    catch (IOException) { failed = true; }
                    Assert("race-" + name, failed && File.ReadAllText(path) == Beta);
                    failed = false;
                    try { PresetManager.CommitFile(path, null, Edited); }
                    catch (IOException) { failed = true; }
                    Assert("create-failure-" + name, failed && File.ReadAllText(path) == Beta);
                }

                var fallback = new SPCRSkirtConfig();
                var group = new PhysicsGroupConfig { PresetName = "other" };
                int before = SPCRSkirt.SpcrSkirtPlugin.Log.Warnings;
                for (int i = 0; i < 10; i++) PresetManager.Resolve(group, fallback);
                Assert("fallback-once", PresetManager.Resolve(group, fallback) == fallback &&
                    SPCRSkirt.SpcrSkirtPlugin.Log.Warnings == before + 1);
                Assert("save-user", PresetManager.SavePreset("other", fallback) &&
                    PresetManager.Resolve(group, fallback) != fallback);
                Assert("update-user", PresetManager.SavePreset(" other ", fallback) &&
                    PresetManager.Replaced && PresetManager.LastResult == "other");
                group.CustomPhysics = new SPCRSkirtConfig();
                Assert("custom-priority", PresetManager.Resolve(group, fallback) == group.CustomPhysics);
                File.WriteAllText(PathFor("other"), Beta);
                Assert("manual-load-error", PresetManager.Reload("other") == null &&
                    PresetManager.Label("other").Contains("UnsupportedFuture") &&
                    PresetManager.ShortLabel("other") == "other [v15]");
                Assert("manual-save-protected", !PresetManager.SavePreset("other", fallback) &&
                    File.ReadAllText(PathFor("other")) == Beta);
                Assert("restore-failure", !PresetManager.ResetDefaultPresets());
                foreach (string name in names)
                    Assert("restore-skip-" + name, PresetManager.LastResult.Contains(name) && File.ReadAllText(PathFor(name)) == Beta);
                foreach (string name in names) File.WriteAllText(PathFor(name), Current);
                Assert("restore-success", PresetManager.ResetDefaultPresets() && PresetManager.LoadPreset(names[0]) != null);
                File.WriteAllText(Path.Combine(root, "not-a-directory"), "x");
                BepInEx.Paths.ConfigPath = Path.Combine(root, "not-a-directory");
                PresetManager.Initialize();
                Assert("directory-error", PresetManager.GetPresetNames().Count == 0);
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        // KK's Mono 2.0 mscorlib reports a missing file as IsolatedStorageException (not an IOException).
        internal static void PresetsOnMono20()
        {
            string root = Path.Combine(Path.GetTempPath(), "SPCRSkirt-ad1-mono20-" + Guid.NewGuid().ToString("N"));
            string dir = Path.Combine(root, "SPCRSkirt", "Presets");
            string PathFor(string name) => Path.Combine(dir, name + ".xml");
            string[] names = { "MMDD_PleatedSkirt", "MMDD_FlareSkirt", "TightSkirt", "SoftCloth" };
            string previousConfigPath = BepInEx.Paths.ConfigPath;
            var previousReader = PresetManager.ReadFileBytes;
            int thrown = 0;
            byte[] MissingAsIsolated(string path)
            {
                if (File.Exists(path)) return File.ReadAllBytes(path);
                thrown++;
                throw new IsolatedStorageException("Could not find file \"" + path + "\".");
            }
            byte[] AlwaysIsolated(string path)
            {
                thrown++;
                throw new IsolatedStorageException("simulated " + path);
            }
            bool AllCurrent()
            {
                foreach (string name in names)
                    if (!File.Exists(PathFor(name)) || !SPCRSkirtConfig.TryParseXml(File.ReadAllText(PathFor(name)),
                        out var cfg, out _, out int version, out _) || version != 14 || cfg.PresetName != name) return false;
                return true;
            }
            bool NoTemporaryFiles() => Directory.GetFiles(dir, "*.tmp").Length == 0;

            try
            {
                BepInEx.Paths.ConfigPath = root;

                // Absent files: creation is allowed for every write mode.
                PresetManager.ReadFileBytes = MissingAsIsolated;
                PresetManager.Initialize();
                Assert("mono20-startup-creates", thrown == names.Length && AllCurrent() && NoTemporaryFiles());
                foreach (string name in names) File.Delete(PathFor(name));
                thrown = 0;
                Assert("mono20-restore-creates", PresetManager.ResetDefaultPresets() &&
                    PresetManager.LastResult == "" && thrown == names.Length && AllCurrent() && NoTemporaryFiles());
                thrown = 0;
                Assert("mono20-save-creates", PresetManager.SavePreset("mine", new SPCRSkirtConfig()) && !PresetManager.Replaced &&
                    thrown == 1 && PresetManager.LoadPreset("mine")?.SchemaVersion == 14 && NoTemporaryFiles());
                Assert("mono20-save-replaces", PresetManager.SavePreset("mine", new SPCRSkirtConfig()) && PresetManager.Replaced &&
                    thrown == 1 && PresetManager.LoadPreset("mine")?.SchemaVersion == 14 && NoTemporaryFiles());

                // Existing files: the exception must never be mistaken for absence.
                PresetManager.ReadFileBytes = AlwaysIsolated;
                string originalV13 = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "v13", names[0] + ".xml"));
                var contents = new Dictionary<string, string>
                {
                    { "v13", Alpha }, { "original-v13", originalV13 }, { "v15", Beta },
                    { "broken", "<broken" }, { "empty", "" }, { "current", Edited }
                };
                foreach (var pair in contents)
                {
                    byte[] before = System.Text.Encoding.UTF8.GetBytes(pair.Value);
                    bool Kept(string name) => SameBytes(before, File.ReadAllBytes(PathFor(name)));
                    bool AllKept() { foreach (string name in names) if (!Kept(name)) return false; return true; }

                    foreach (string name in names) File.WriteAllBytes(PathFor(name), before);
                    File.WriteAllBytes(PathFor("mine"), before);
                    thrown = 0;
                    int warnings = SPCRSkirt.SpcrSkirtPlugin.Log.Warnings;
                    PresetManager.Initialize();
                    Assert("mono20-startup-keeps-" + pair.Key, thrown == names.Length &&
                        SPCRSkirt.SpcrSkirtPlugin.Log.Warnings >= warnings + names.Length && AllKept() && NoTemporaryFiles());
                    thrown = 0;
                    bool restored = PresetManager.ResetDefaultPresets();
                    bool listed = true;
                    foreach (string name in names) listed &= PresetManager.LastResult.Contains(name + " [simulated");
                    Assert("mono20-restore-keeps-" + pair.Key, !restored && listed && thrown == names.Length && AllKept() && NoTemporaryFiles());
                    thrown = 0;
                    Assert("mono20-save-keeps-" + pair.Key, !PresetManager.SavePreset("mine", new SPCRSkirtConfig()) &&
                        thrown == 1 && Kept("mine") && NoTemporaryFiles());
                }

                // A directory occupying the path is not absence either.
                Directory.CreateDirectory(PathFor("folder"));
                Assert("mono20-directory-kept", !PresetManager.SavePreset("folder", new SPCRSkirtConfig()) &&
                    PresetManager.LastResult.Contains("[simulated") && Directory.Exists(PathFor("folder")) && NoTemporaryFiles());
            }
            finally
            {
                PresetManager.ReadFileBytes = previousReader;
                BepInEx.Paths.ConfigPath = previousConfigPath;
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }
    }
}
