using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace SPCRSkirt.Config
{
    public enum XmlReadStatus
    {
        Ok, Empty, UnsupportedLegacy, UnsupportedFuture, DuplicateOrInvalidVersion, Malformed
    }

    internal enum ManualAction { None, Enable, Edit, ImportXml, LoadPreset }

    internal static class SkirtPersistenceGuard
    {
        internal const string ConfigKey = "ConfigXml";
        internal const string SceneKey = "SceneCharConfigs";
        internal const string ArchiveKey = "QuarantinedScenePayloads";

        private static XmlDocument ReadDocument(string xml)
        {
            var doc = new XmlDocument { XmlResolver = null };
            var settings = new XmlReaderSettings { XmlResolver = null }; // DTD prohibited by default.
            using (var reader = XmlReader.Create(new StringReader(xml.TrimStart('\uFEFF')), settings))
                doc.Load(reader);
            return doc;
        }

        internal static XmlReadStatus Classify(string xml, out XmlDocument document, out int version, out string detail)
        {
            document = null;
            version = 0;
            detail = "";
            if (string.IsNullOrEmpty(xml) || xml.Trim().Length == 0) return XmlReadStatus.Empty;
            try { document = ReadDocument(xml); }
            catch (XmlException ex) { detail = ex.Message; return XmlReadStatus.Malformed; }

            var root = document.DocumentElement;
            if (root == null || root.Name != "SPCRSkirtConfig" || root.NamespaceURI.Length != 0)
            {
                detail = "SPCRSkirtConfig";
                return XmlReadStatus.Malformed;
            }

            foreach (XmlNode node in root.SelectNodes(". | .//*[local-name()='CustomPhysics']"))
            {
                var versions = node.SelectNodes("*[local-name()='SchemaVersion']");
                if (node != root && versions.Count == 0) continue;
                version = 0;
                detail = node.Name + "/SchemaVersion";
                if (node.NamespaceURI.Length != 0 || versions.Count != 1 ||
                    versions[0].NamespaceURI.Length != 0 || versions[0].SelectSingleNode("*") != null ||
                    !int.TryParse(versions[0].InnerText, NumberStyles.Integer, CultureInfo.InvariantCulture, out version))
                    return XmlReadStatus.DuplicateOrInvalidVersion;

                if (version != SPCRSkirtConfig.CurrentSchemaVersion)
                    return version < SPCRSkirtConfig.CurrentSchemaVersion
                        ? XmlReadStatus.UnsupportedLegacy : XmlReadStatus.UnsupportedFuture;
            }
            detail = "";
            return XmlReadStatus.Ok;
        }

        // SHA-256 of DocumentElement.OuterXml from 4b81fad CreateBuiltInPreset -> SavePreset.
        // Hash before deserialization so unknown/duplicate fields and even discarded groups count.
        internal static bool OriginalV13(string name, string xml)
        {
            string expected;
            switch (name)
            {
                case "MMDD_FlareSkirt": expected = "/AwXIcc8BqtaXWxTuOJFzHTwiT+eyaDnWAL9ErA9rqA="; break;
                case "MMDD_PleatedSkirt": expected = "JrEc/2flId/3k6cYduvNjrIPKhAtZ6wKZfZGJDMoZ2Q="; break;
                case "SoftCloth": expected = "yc5KYkSsHCIz05cet0sc1CsMkPMKI98fSqTbE9pe864="; break;
                case "TightSkirt": expected = "JuBiYHepimYywCawd7ZRKIPA6pbwWO+TAtYyDwWPpXg="; break;
                default: return false;
            }
            if (Classify(xml?.TrimStart('\uFEFF', ' ', '\t', '\r', '\n'), out var doc, out int v, out _) != XmlReadStatus.UnsupportedLegacy || v != 13)
                return false;
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(doc.DocumentElement.OuterXml))) == expected;
        }

        internal static bool SameBytes(byte[] a, byte[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        // Compare deserialized payloads too. A serializer that silently omits an ID or
        // changes a nested value can otherwise pass a byte-for-byte re-encode check.
        internal static bool SameValue(object left, object right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            if (left is byte[] || right is byte[]) return SameBytes(left as byte[], right as byte[]);
            if (left is IDictionary a && right is IDictionary b)
            {
                if (a.Count != b.Count) return false;
                foreach (DictionaryEntry pair in a)
                    if (!b.Contains(pair.Key) || !SameValue(pair.Value, b[pair.Key])) return false;
                return true;
            }
            if (left is IList items && right is IList other)
            {
                if (items.Count != other.Count) return false;
                for (int i = 0; i < items.Count; i++)
                    if (!SameValue(items[i], other[i])) return false;
                return true;
            }
            return left.Equals(right);
        }

        internal static bool Explicit(ManualAction action)
        {
            return action == ManualAction.Enable || action == ManualAction.Edit ||
                   action == ManualAction.ImportXml || action == ManualAction.LoadPreset;
        }

        // Short-lived, per destination. The raw bytes also bind non-string values and unknown fields.
        internal sealed class Permit
        {
            private readonly object _owner;
            private readonly int _generation, _version;
            private readonly object _value;
            private readonly byte[] _raw;
            private readonly ManualAction _action;

            internal Permit(object owner, int generation, ManualAction action, int version, object value, byte[] raw)
            {
                _owner = owner;
                _generation = generation;
                _action = action;
                _version = version;
                _value = value;
                _raw = (byte[])raw?.Clone();
            }

            internal bool Allows(object owner, int generation, int version, object value, byte[] raw)
            {
                return Explicit(_action) && ReferenceEquals(owner, _owner) && generation == _generation &&
                    version == _version && SameBytes(_raw, raw) &&
                    (_value is string ? Equals(_value, value) : _value?.GetType() == value?.GetType());
            }
        }

        internal static string Inspect(Dictionary<string, object> data, out object value)
        {
            value = null;
            if (data == null) return "Unknown PluginData";
            if (!data.TryGetValue(ConfigKey, out value)) return "Missing ConfigXml";
            if (!(value is string xml)) return "Non-string ConfigXml";
            return SPCRSkirtConfig.TryParseXml(xml, out _, out var status, out _, out _) ? null : status.ToString();
        }

        internal static T Slot<T>(T[] slots, int index) where T : class
        {
            return slots != null && index >= 0 && index < slots.Length ? slots[index] : null;
        }

        internal sealed class Outfit
        {
            internal int Generation { get; private set; }

            internal void Change() { Generation++; }
            internal static bool ReloadDisplay(bool maintainState, bool restoringScene)
                => !maintainState && !restoringScene;

            internal bool CanFlush(int generation, object captured, object current)
                => Generation == generation && current != null && ReferenceEquals(captured, current);
        }

        private sealed class Identity : IEqualityComparer<object>
        {
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object value) => RuntimeHelpers.GetHashCode(value);
        }

        // MessagePack returns object-keyed maps and object[] for nested dictionaries/lists.
        private static object Snapshot(object value)
        {
            if (value is byte[] bytes) return bytes.Clone();
            if (value is IDictionary map)
            {
                var copy = new Dictionary<object, object>();
                foreach (DictionaryEntry pair in map) copy.Add(Snapshot(pair.Key), Snapshot(pair.Value));
                return copy;
            }
            if (value is IList list)
            {
                var copy = new List<object>();
                foreach (object item in list) copy.Add(Snapshot(item));
                return copy;
            }
            return value;
        }

        private static Dictionary<string, object> CopyData(Dictionary<string, object> source)
        {
            var result = new Dictionary<string, object>();
            if (source != null)
                foreach (var pair in source) result.Add(pair.Key, Snapshot(pair.Value));
            return result;
        }

        private static bool Integer(object key, out int id)
        {
            id = -1;
            if (!(key is int || key is byte || key is short || key is sbyte || key is ushort ||
                  key is uint || key is long || key is ulong)) return false;
            try { id = Convert.ToInt32(key); return id >= 0; }
            catch (OverflowException) { return false; }
        }

        private const string Format = "spcr.skirt.scene.archive";
        private static bool ValidKey(string type, object value)
        {
            if (value?.GetType().FullName == type) return true;
            // Compact integers can be boxed as Byte on the next MessagePack read.
            return type == typeof(int).FullName && Integer(value, out _);
        }

        private static bool ValidArchive(object raw)
        {
            if (!(raw is IList list) || raw is byte[] || list.Count == 0) return false;
            foreach (object entry in list)
            {
                if (!(entry is IDictionary d) || d.Count != 6 || !Equals(d["id"], Format) ||
                    !Integer(d["format"], out int v) || v != 1 || !Integer(d["version"], out _) ||
                    !(d["unknown"] is IDictionary) || !(d["items"] is IList rows) || rows is byte[] ||
                    !(d["mapping"] is IList mapping) || mapping is byte[]) return false;
                foreach (object row in rows)
                    if (!(row is IList cells) || cells.Count != 3 || !(cells[0] is string type) ||
                        !ValidKey(type, cells[1])) return false;
                foreach (object pair in mapping)
                    if (!(pair is IList ids) || ids.Count != 2 || !Integer(ids[0], out _) ||
                        !Integer(ids[1], out _)) return false;
            }
            return true;
        }

        internal sealed class Scene
        {
            private sealed class Original
            {
                internal object Value;
                internal int Version;
                internal Permit Release;
            }

            private readonly Dictionary<object, Original> _protected = new Dictionary<object, Original>(new Identity());
            private Dictionary<string, object> _outer = new Dictionary<string, object>();
            private int _generation;
            internal int ProtectedCount => _protected.Count;
            internal int ArchivedInputs { get; private set; }
            internal int Version { get; private set; } = 1;
            internal bool HasInput { get; private set; }

            internal void Clear()
            {
                _generation++;
                ArchivedInputs = 0;
                _protected.Clear();
                _outer.Clear();
                Version = 1;
                HasInput = false;
            }

            private void Archive(Dictionary<string, object> record)
            {
                ArchivedInputs++;
                for (int i = 0; ; i++)
                {
                    string key = i == 0 ? ArchiveKey : ArchiveKey + "_" + i.ToString(CultureInfo.InvariantCulture);
                    if (!_outer.TryGetValue(key, out object value))
                    {
                        _outer[key] = new List<object> { record };
                        return;
                    }
                    if (!ValidArchive(value)) continue;
                    var records = new List<object>();
                    foreach (object item in (IList)value) records.Add(item);
                    records.Add(record);
                    _outer[key] = records;
                    return;
                }
            }

            // Load starts after Clear. An import is a separate input even if its old IDs match.
            internal void Read(bool import, int version, Dictionary<string, object> data,
                Dictionary<int, int> mapping, Func<int, object> resolve, Func<object, SPCRSkirtConfig, bool> apply)
            {
                var fields = CopyData(data);
                bool hasConfigs = fields.TryGetValue(SceneKey, out object raw);
                var configs = raw as IDictionary;
                if (configs != null) fields.Remove(SceneKey);
                if (!import)
                {
                    Version = version;
                    HasInput = true;
                    _outer = fields;
                }

                bool archiveInput = import && (version != Version || fields.Count != 0);
                var rows = new List<object>();
                if (configs != null)
                {
                    // Reserve all aliases before looking up an OCI. Neither side of a
                    // conversion collision can be chosen safely, even if one XML is current.
                    var seen = new HashSet<int>();
                    var collisions = new HashSet<int>();
                    foreach (DictionaryEntry entry in configs)
                    {
                        if ((Integer(entry.Key, out int key) || (entry.Key is string text &&
                            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out key))) &&
                            mapping.TryGetValue(key, out int destination) && !seen.Add(destination))
                            collisions.Add(destination);
                    }
                    foreach (DictionaryEntry entry in configs)
                    {
                        // String keys, even decimal strings, are never aliases of numeric OCI IDs.
                        object owner = Integer(entry.Key, out int old) && mapping.TryGetValue(old, out int dest) &&
                            !collisions.Contains(dest) ? resolve(old) : null;
                        bool unmatched = owner == null || _protected.ContainsKey(owner);
                        // An import record is a self-contained input, including its unmodified
                        // XML before any remap. Archived rows are never sent through apply.
                        if (archiveInput || unmatched)
                            rows.Add(new List<object> { entry.Key.GetType().FullName, entry.Key, entry.Value });
                        if (unmatched) continue;

                        var cfg = SPCRSkirtConfig.FromXml(entry.Value as string);
                        if (cfg == null || !apply(owner, cfg))
                            _protected.Add(owner, new Original { Value = entry.Value, Version = version });
                    }
                }

                bool broken = hasConfigs && configs == null;
                if (archiveInput || broken || rows.Count > 0)
                {
                    var links = new List<object>();
                    foreach (var pair in mapping) links.Add(new List<object> { pair.Key, pair.Value });
                    var unknown = import ? fields : new Dictionary<string, object>();
                    if (broken && !import)
                    {
                        unknown[SceneKey] = raw;
                        _outer.Remove(SceneKey);
                    }
                    Archive(new Dictionary<string, object> {
                        { "id", Format }, { "format", 1 }, { "version", version },
                        { "unknown", unknown }, { "items", rows }, { "mapping", links }
                    });
                }
            }

            internal void Authorize(object owner, ManualAction action)
            {
                if (Explicit(action) && _protected.TryGetValue(owner, out var original))
                    original.Release = new Permit(owner, _generation, action, original.Version, original.Value, null);
            }

            internal void Delete(object owner) => _protected.Remove(owner);

            internal bool Copy(object source, object destination)
            {
                if (!_protected.TryGetValue(source, out var original)) return false;
                _protected[destination] = new Original { Version = original.Version, Value = Snapshot(original.Value) };
                return true;
            }

            internal Dictionary<string, object> Save(Dictionary<int, object> live, Dictionary<int, string> candidates,
                Action<int, Dictionary<string, object>> write)
            {
                var fields = CopyData(_outer);
                var configs = new Dictionary<int, object>();
                var keep = new Dictionary<object, Original>(new Identity());
                foreach (var pair in live)
                {
                    object owner = pair.Value;
                    bool changed = candidates.TryGetValue(pair.Key, out string xml);
                    if (_protected.TryGetValue(owner, out var original) &&
                        (!changed || original.Release == null ||
                         !original.Release.Allows(owner, _generation, original.Version, original.Value, null)))
                    {
                        keep[owner] = original;
                        configs[pair.Key] = Snapshot(original.Value);
                    }
                    else if (changed) configs[pair.Key] = xml;
                }
                if (configs.Count != 0) fields.Add(SceneKey, configs);
                write(Version, fields);
                _protected.Clear();
                foreach (var pair in keep) _protected.Add(pair.Key, pair.Value);
                return fields;
            }
        }
    }
}
