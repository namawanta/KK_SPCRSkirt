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
            SPCRSkirtConfig cfg = CreateBuiltInPreset(name);
            if (cfg != null)
            {
                SavePreset(name, cfg);
            }
        }

        private static SPCRSkirtConfig CreateBuiltInPreset(string name)
        {
            switch (name)
            {
                case "MMDD_PleatedSkirt":
                    // 1. MMDD_PleatedSkirt: balanced SubSteps=2, lower-body colliders only, auto-settle for seated starts
                    return new SPCRSkirtConfig
                    {
                        SchemaVersion = SPCRSkirtConfig.CurrentSchemaVersion,
                        PresetName = "MMDD_PleatedSkirt",
                        Enabled = true,
                        SubSteps = 2,
                        Relaxation = 3,
                        MaxLoopCount = 2,
                        HardnessCurve = CurveDto.Linear(3.0f, 0.15f),
                        ResistanceCurve = CurveDto.Linear(1.5f, 4.5f),
                        AllShrink = 0.35f,
                        AllStretch = 0.70f,
                        IsComputeShear = false,
                        RingAntiTwist = 0.35f,
                        IsEnableSurfaceCollision = true,
                        PointRadius = 0.008f,
                        UseLimitAngles = true,
                        LimitAngle = 115,
                        LimitFromRoot = true,
                        Colliders = new CharacterColliderConfig { ColliderFriction = 0.12f },
                        AutoSettleOnInit = true,
                        AutoSettleOnPoseSnap = true
                    };
                case "MMDD_FlareSkirt":
                    // 2. MMDD_FlareSkirt: lighter resistance & softer hem for wide flowing skirts
                    return new SPCRSkirtConfig
                    {
                        SchemaVersion = SPCRSkirtConfig.CurrentSchemaVersion,
                        PresetName = "MMDD_FlareSkirt",
                        Enabled = true,
                        SubSteps = 2,
                        Relaxation = 3,
                        MaxLoopCount = 2,
                        HardnessCurve = CurveDto.Linear(2.0f, 0.15f),
                        ResistanceCurve = CurveDto.Linear(0.8f, 2.5f),
                        AllShrink = 0.20f,
                        AllStretch = 0.65f,
                        IsComputeShear = false,
                        RingAntiTwist = 0.35f,
                        IsEnableSurfaceCollision = true,
                        PointRadius = 0.008f,
                        UseLimitAngles = true,
                        LimitAngle = 120,
                        LimitFromRoot = true,
                        Colliders = new CharacterColliderConfig { ColliderFriction = 0.10f },
                        AutoSettleOnInit = true,
                        AutoSettleOnPoseSnap = true
                    };
                case "TightSkirt":
                    // 3. TightSkirt: firmer horizontal & bending constraints
                    return new SPCRSkirtConfig
                    {
                        SchemaVersion = SPCRSkirtConfig.CurrentSchemaVersion,
                        PresetName = "TightSkirt",
                        Enabled = true,
                        SubSteps = 2,
                        Relaxation = 3,
                        MaxLoopCount = 2,
                        HardnessCurve = CurveDto.Linear(6.0f, 0.35f),
                        ResistanceCurve = CurveDto.Linear(3.0f, 6.0f),
                        AllShrink = 0.85f,
                        AllStretch = 0.90f,
                        AllShrinkScaleCurve = CurveDto.Linear(0.95f, 0.9f),
                        AllStretchScaleCurve = CurveDto.Linear(0.95f, 0.9f),
                        IsComputeShear = false,
                        RingAntiTwist = 0.45f,
                        IsEnableSurfaceCollision = true,
                        PointRadius = 0.008f,
                        UseLimitAngles = true,
                        LimitAngle = 95,
                        LimitFromRoot = true,
                        Colliders = new CharacterColliderConfig { ColliderFriction = 0.12f },
                        AutoSettleOnInit = true,
                        AutoSettleOnPoseSnap = true
                    };
                case "SoftCloth":
                    // 4. SoftCloth: silky, low hardness & smooth damping
                    return new SPCRSkirtConfig
                    {
                        SchemaVersion = SPCRSkirtConfig.CurrentSchemaVersion,
                        PresetName = "SoftCloth",
                        Enabled = true,
                        SubSteps = 2,
                        Relaxation = 2,
                        MaxLoopCount = 2,
                        HardnessCurve = CurveDto.Linear(1.5f, 0.15f),
                        ResistanceCurve = CurveDto.Linear(1.0f, 3.0f),
                        AllShrink = 0.15f,
                        AllStretch = 0.50f,
                        IsComputeShear = false,
                        RingAntiTwist = 0.35f,
                        IsEnableSurfaceCollision = true,
                        PointRadius = 0.008f,
                        UseLimitAngles = true,
                        LimitAngle = 115,
                        LimitFromRoot = true,
                        Colliders = new CharacterColliderConfig { ColliderFriction = 0.10f },
                        AutoSettleOnInit = true,
                        AutoSettleOnPoseSnap = true
                    };
                default:
                    return null;
            }
        }
    }
}
