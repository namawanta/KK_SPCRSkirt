using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using SPCRSkirt.Compat;

namespace SPCRSkirt.Config
{
    public static class PresetManager
    {
        public static string PresetsDirectory { get; private set; }
        private static readonly List<string> _presetNames = new List<string>();

        private static readonly string[] BuiltInPresetNames =
        {
            "MMDD_PleatedSkirt",
            "MMDD_FlareSkirt",
            "TightSkirt",
            "SoftCloth"
        };

        public static void Initialize()
        {
            PresetsDirectory = Path.Combine(Path.Combine(Paths.ConfigPath, "SPCRSkirt"), "Presets");
            foreach (string name in BuiltInPresetNames)
                Write(name, BuiltInSkirtPresets.Create(name), WriteMode.Startup);
            RefreshPresets();
        }

        public static IList<string> GetPresetNames()
        {
            return _presetNames;
        }

        public static bool IsBuiltInPreset(string presetName)
        {
            if (CompatString.IsNullOrWhiteSpace(presetName)) return false;
            string trimmed = presetName.Trim();
            for (int i = 0; i < BuiltInPresetNames.Length; i++)
            {
                if (string.Equals(BuiltInPresetNames[i], trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// プリセット名が PresetsDirectory 内の単一 .xml ファイル名として安全か検証する。
        /// null/空白・".."・ディレクトリ区切り・OS 不正文字を拒否し、パストラバーサルを防ぐ。
        /// </summary>
        private static bool IsSafePresetName(string presetName, out string trimmed)
        {
            trimmed = null;
            if (CompatString.IsNullOrWhiteSpace(presetName)) return false;
            trimmed = presetName.Trim();
            if (trimmed.Length == 0) return false;

            if (trimmed.Contains("..") || trimmed.IndexOf('/') >= 0 || trimmed.IndexOf('\\') >= 0)
            {
                return false;
            }

            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < trimmed.Length; i++)
            {
                if (Array.IndexOf(invalid, trimmed[i]) >= 0) return false;
            }

            return true;
        }

        public static bool DeletePreset(string presetName)
        {
            if (!IsSafePresetName(presetName, out string trimmed)) return false;
            if (IsBuiltInPreset(trimmed)) return false;
            if (string.IsNullOrEmpty(PresetsDirectory)) return false;
            string path = Path.Combine(PresetsDirectory, trimmed + ".xml");
            if (!File.Exists(path)) return false;

            try
            {
                File.Delete(path);
                RefreshPresets();
                return true;
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogError($"Failed to delete preset '{trimmed}': {ex.Message}");
                return false;
            }
        }

        private sealed class Entry
        {
            internal SPCRSkirtConfig Config;
            internal string Reason;
            internal string ShortTag;
        }

        private static readonly Dictionary<string, Entry> Cache = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        internal static int Revision { get; private set; }
        internal static string LastResult { get; private set; }
        internal static bool Replaced { get; private set; }

        public static void RefreshPresets()
        {
            _presetNames.Clear();
            Cache.Clear();
            Revision++;
            try
            {
                foreach (var file in Directory.GetFiles(PresetsDirectory, "*.xml").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    _presetNames.Add(name);
                    Read(name);
                }
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning("[Preset list] " + ex.Message);
            }
        }

        private static Entry Read(string name, bool reload = false)
        {
            if (!reload && name != null && Cache.TryGetValue(name, out var hit)) return hit;
            if (!IsSafePresetName(name, out var key) || string.IsNullOrEmpty(PresetsDirectory))
                return new Entry { Reason = "Invalid name", ShortTag = "Invalid" };
            if (Cache.TryGetValue(key, out var cached) && !reload) return cached;
            var result = new Entry();
            try
            {
                var xml = File.ReadAllText(Path.Combine(PresetsDirectory, key + ".xml"));
                if (SPCRSkirtConfig.TryParseXml(xml, out var cfg, out var status, out int version, out var detail))
                {
                    cfg.PresetName = key;
                    result.Config = cfg;
                }
                else
                {
                    result.Reason = status + (version != 0 ? " v" + version : "") + " " + detail;
                    result.ShortTag = (status == XmlReadStatus.UnsupportedLegacy || status == XmlReadStatus.UnsupportedFuture) && version != 0
                        ? "v" + version
                        : status.ToString();
                }
            }
            catch (Exception ex)
            {
                result.Reason = ex.Message;
                result.ShortTag = "Error";
            }
            if (result.Reason != null && cached?.Reason != result.Reason)
                SpcrSkirtPlugin.Log?.LogWarning($"[Preset] {key}: {result.Reason}. Using character physics unless overridden.");
            Cache[key] = result;
            Revision++;
            return result;
        }

        internal static string Reason(string name) => Read(name).Reason;

        internal static string Label(string name)
        {
            var issue = Reason(name);
            return issue == null ? name : name + " [" + issue + "]";
        }

        internal static string ShortLabel(string name)
        {
            var entry = Read(name);
            if (entry.Reason == null) return name;
            string tag = string.IsNullOrEmpty(entry.ShortTag) ? entry.Reason : entry.ShortTag;
            return name + " [" + tag + "]";
        }

        // Cached instances are read-only. Only explicit Load reopens the file.
        public static SPCRSkirtConfig LoadPreset(string name) => Read(name).Config;
        internal static SPCRSkirtConfig Reload(string name) => Read(name, true).Config;

        internal static SPCRSkirtConfig Resolve(PhysicsGroupConfig group, SPCRSkirtConfig fallback)
        {
            if (group?.CustomPhysics != null) return group.CustomPhysics;
            if (string.IsNullOrEmpty(group?.PresetName)) return fallback;
            return LoadPreset(group.PresetName) ?? fallback;
        }

        private enum WriteMode { Startup, Save, Restore }

        private static string Decode(byte[] bytes)
        {
            using (var reader = new StreamReader(new MemoryStream(bytes), new System.Text.UTF8Encoding(false, true), true))
                return reader.ReadToEnd();
        }

        // Create with Move (no overwrite). Replace only the exact input checked by the caller.
        internal static void CommitFile(string path, byte[] observed, string xml)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, xml);
                if (observed == null) File.Move(temporary, path);
                else
                {
                    if (!SkirtPersistenceGuard.SameBytes(observed, File.ReadAllBytes(path)))
                        throw new IOException("Preset changed during update");
                    File.Replace(temporary, path, null);
                }
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        private static bool Write(string name, SPCRSkirtConfig config, WriteMode mode)
        {
            LastResult = name;
            try
            {
                Directory.CreateDirectory(PresetsDirectory);
                string path = Path.Combine(PresetsDirectory, name + ".xml");
                byte[] observed = null;
                try { observed = File.ReadAllBytes(path); }
                catch (FileNotFoundException) { } // Only genuine absence permits creation.

                if (observed != null)
                {
                    string xml = Decode(observed);
                    bool original = mode == WriteMode.Startup && SkirtPersistenceGuard.OriginalV13(name, xml);
                    if (!original)
                    {
                        if (!SPCRSkirtConfig.TryParseXml(xml, out _, out var status, out var version, out _))
                        {
                            LastResult = name + " [" + status + " v" + version + "]";
                            return false;
                        }
                        if (mode == WriteMode.Startup) return true;
                    }
                }

                var copy = config.Clone();
                copy.PresetName = name;
                CommitFile(path, observed, copy.ToXml());
                Replaced = observed != null;
                return true;
            }
            catch (Exception ex)
            {
                LastResult = name + " [" + ex.Message + "]";
                SpcrSkirtPlugin.Log?.LogWarning("[Preset " + mode + "] " + LastResult);
                return false;
            }
        }

        public static bool SavePreset(string presetName, SPCRSkirtConfig config)
        {
            Replaced = false;
            LastResult = presetName;
            if (!IsSafePresetName(presetName, out string name) || config == null) return false;
            bool saved = Write(name, config, WriteMode.Save);
            RefreshPresets();
            return saved;
        }

        public static bool ResetDefaultPresets()
        {
            var skipped = new List<string>();
            foreach (string name in BuiltInPresetNames)
                if (!Write(name, BuiltInSkirtPresets.Create(name), WriteMode.Restore))
                    skipped.Add(LastResult);
            LastResult = string.Join(", ", skipped.ToArray());
            RefreshPresets();
            return skipped.Count == 0;
        }
    }
}
