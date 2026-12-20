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
            Directory.CreateDirectory(PresetsDirectory);

            foreach (string name in BuiltInPresetNames)
            {
                string path = Path.Combine(PresetsDirectory, name + ".xml");
                if (!File.Exists(path))
                {
                    WriteBuiltInPreset(name);
                    continue;
                }

                var existing = LoadPreset(name);
                if (existing == null || existing.SchemaVersion < SPCRSkirtConfig.CurrentSchemaVersion)
                {
                    WriteBuiltInPreset(name);
                }
            }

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

        public static void RefreshPresets()
        {
            _presetNames.Clear();
            if (!Directory.Exists(PresetsDirectory)) return;

            foreach (var file in Directory.GetFiles(PresetsDirectory, "*.xml").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                _presetNames.Add(Path.GetFileNameWithoutExtension(file));
            }
        }

        public static SPCRSkirtConfig LoadPreset(string presetName)
        {
            if (!IsSafePresetName(presetName, out string trimmed)) return null;
            if (string.IsNullOrEmpty(PresetsDirectory)) return null;
            string path = Path.Combine(PresetsDirectory, trimmed + ".xml");
            if (!File.Exists(path)) return null;

            try
            {
                string xml = File.ReadAllText(path);
                var cfg = SPCRSkirtConfig.FromXml(xml);
                if (cfg != null)
                {
                    cfg.PresetName = presetName;
                }
                return cfg;
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogError($"Failed to load preset '{presetName}': {ex.Message}");
                return null;
            }
        }

        public static bool SavePreset(string presetName, SPCRSkirtConfig config)
        {
            if (CompatString.IsNullOrWhiteSpace(presetName) || config == null) return false;
            string safeName = string.Join("_", presetName.Trim().Split(Path.GetInvalidFileNameChars()));
            if (string.IsNullOrEmpty(safeName)) return false;

            try
            {
                Directory.CreateDirectory(PresetsDirectory);
                var copy = config.Clone();
                copy.SchemaVersion = SPCRSkirtConfig.CurrentSchemaVersion;
                copy.PresetName = safeName;
                string path = Path.Combine(PresetsDirectory, safeName + ".xml");
                File.WriteAllText(path, copy.ToXml());
                RefreshPresets();
                return true;
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogError($"Failed to save preset '{presetName}': {ex.Message}");
                return false;
            }
        }

        public static void ResetDefaultPresets()
        {
            WriteDefaultPresets();
            RefreshPresets();
        }

        private static void WriteDefaultPresets()
        {
            foreach (string name in BuiltInPresetNames)
            {
                WriteBuiltInPreset(name);
            }
        }

        private static void WriteBuiltInPreset(string name)
        {
            SPCRSkirtConfig cfg = BuiltInSkirtPresets.Create(name);
            if (cfg != null)
            {
                SavePreset(name, cfg);
            }
        }
    }
}
