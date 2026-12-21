using System;
using System.Collections.Generic;
using System.Reflection;
using ExtensibleSaveFormat;
using HarmonyLib;
using static SPCRSkirt.Config.SkirtPersistenceGuard;
using SaveMap = System.Collections.Generic.Dictionary<string, ExtensibleSaveFormat.PluginData>;

namespace SPCRSkirt.Config
{
    // A short-lived snapshot for one UI operation. Never retained by a clothes-keyed cache.
    internal sealed class ClothesPersistence
    {
        private static MethodInfo _serialize, _deserialize;
        private readonly ChaFileClothes _a, _b;
        private readonly Permit _permitA, _permitB;
        private bool _used;

        internal ClothesPersistence(ChaFileClothes a, ChaFileClothes b, int generation, ManualAction action, string id)
        {
            _a = a;
            _b = ReferenceEquals(a, b) ? null : b;
            _permitA = Observe(_a, generation, action, id);
            _permitB = Observe(_b, generation, action, id);
        }

        private static byte[] Raw(ChaFileClothes target)
        {
            var property = Traverse.Create(target).Property(ExtendedSave.ExtendedSaveDataPropertyName);
            if (!property.PropertyExists()) throw new InvalidOperationException("ExtendedSaveData inaccessible");
            return (byte[])property.GetValue();
        }

        private static Permit Observe(ChaFileClothes target, int generation, ManualAction action, string id)
        {
            if (target == null || !Explicit(action)) return null;
            try
            {
                var raw = (byte[])Raw(target)?.Clone();
                if (raw == null) return null;
                var map = target.GetAllExtendedData();
                if (map == null || !map.TryGetValue(id, out var plugin) || plugin?.data == null) return null;
                plugin.data.TryGetValue(ConfigKey, out var value);
                return new Permit(target, generation, action, plugin.version, value, raw);
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning("[Observe] " + ex.Message);
                return null;
            }
        }

        internal static void Save(ChaFileClothes a, ChaFileClothes b, bool single, string id, string xml,
            int generation, ClothesPersistence edit, Action<string, string> report)
        {
            if (edit != null)
            {
                if (edit._used || single) edit = null;
                else edit._used = true;
            }
            if (a != null) Write(a, single ? "C" : "A", id, xml, generation, edit, report);
            if (!single && b != null && !ReferenceEquals(a, b))
                Write(b, "B", id, xml, generation, edit, report);
        }

        private static byte[] Encode(SaveMap values)
        {
            if (_serialize == null)
                _serialize = AccessTools.Method(typeof(ExtendedSave), "MessagePackSerialize", null, new[] { typeof(SaveMap) });
            if (_serialize == null) throw new MissingMethodException("ExtendedSave.MessagePackSerialize");
            var bytes = (byte[])_serialize.Invoke(null, new object[] { values });
            if (bytes == null || bytes.Length == 0) throw new InvalidOperationException("Empty MessagePack");
            return bytes;
        }

        private static void Verify(SaveMap map, SaveMap proposed, byte[] expected, string id, string xml, int version)
        {
            if (map == null || map.Count != proposed.Count || !map.TryGetValue(id, out var plugin) || plugin?.data == null ||
                plugin.version != version || !plugin.data.TryGetValue(ConfigKey, out var actual) ||
                !Equals(actual, xml) || !SameBytes(Encode(map), expected))
                throw new InvalidOperationException("Full ExtendedSaveData verification failed");
            foreach (var pair in proposed)
            {
                if (!map.TryGetValue(pair.Key, out var read) || pair.Value?.version != read?.version ||
                    !SameValue(pair.Value?.data, read?.data))
                    throw new InvalidOperationException("Changed ExtendedSaveData for " + pair.Key);
            }
        }

        private static void Write(ChaFileClothes target, string label, string id, string xml, int generation,
            ClothesPersistence edit, Action<string, string> report)
        {
            try
            {
                byte[] raw = (byte[])Raw(target)?.Clone();
                var map = raw == null ? new SaveMap() : target.GetAllExtendedData();
                if (map == null) throw new InvalidOperationException("ExtendedSaveData decode failed");

                bool present = map.TryGetValue(id, out var plugin);
                var permit = ReferenceEquals(edit?._a, target) ? edit._permitA :
                    ReferenceEquals(edit?._b, target) ? edit._permitB : null;
                string reason = Inspect(plugin?.data, out object value);
                if (permit != null && (plugin == null || !permit.Allows(target, generation, plugin.version, value, raw)))
                {
                    report(label, "Destination changed since edit");
                    return;
                }
                if (present && (plugin?.data == null || (reason != null && permit == null)))
                {
                    report(label, "Protected " + reason);
                    return;
                }
                if (xml == null) return;

                var update = new PluginData { version = plugin?.version ?? 1 };
                if (present)
                    foreach (var pair in plugin.data) update.data.Add(pair.Key, pair.Value);
                update.data[ConfigKey] = xml;
                var next = new SaveMap(map) { [id] = update };
                var bytes = Encode(next);

                // Verify the proposed bytes without asking Extensions.SetExtendedData to read again.
                if (_deserialize == null)
                    _deserialize = AccessTools.Method(typeof(ExtendedSave), "MessagePackDeserialize", null, new[] { typeof(SaveMap) });
                if (_deserialize == null) throw new MissingMethodException("ExtendedSave.MessagePackDeserialize");
                Verify((SaveMap)_deserialize.Invoke(null, new object[] { bytes }), next, bytes, id, xml, update.version);
                if (!SameBytes(raw, Raw(target))) throw new InvalidOperationException("Destination changed");
                Traverse.Create(target).Property(ExtendedSave.ExtendedSaveDataPropertyName).SetValue(bytes);
                if (!SameBytes(Raw(target), bytes)) throw new InvalidOperationException("Write did not persist");
                Verify(target.GetAllExtendedData(), next, bytes, id, xml, update.version);
            }
            catch (Exception ex)
            {
                report(label, ex.GetBaseException().Message);
                return;
            }
            report(label, null);
        }
    }
}
