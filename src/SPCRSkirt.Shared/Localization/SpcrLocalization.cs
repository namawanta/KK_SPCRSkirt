using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace SPCRSkirt.Localization
{
    public static class SpcrLocalization
    {
        private const string ResourcePrefix = "SPCRSkirt.lang.";
        private const string ResourceSuffix = ".json";

        private static bool _initialized;
        private static string _configuredLanguage = SpcrLocalizationCore.AutoCode;
        private static string _activeLanguage = SpcrLocalizationCore.DefaultLanguageCode;
        private static string _dllLangDir;
        private static string _configLangDir;
        private static Dictionary<string, string> _catalog = new Dictionary<string, string>(StringComparer.Ordinal);

        public static event Action Changed;

        public static string ConfiguredLanguage
        {
            get { return _configuredLanguage; }
        }

        public static string ActiveLanguage
        {
            get { return _activeLanguage; }
        }

        public static void Initialize(string configuredLanguage, string configLangDir)
        {
            _dllLangDir = ResolveDllLangDir();
            _configLangDir = configLangDir;
            _configuredLanguage = SpcrLocalizationCore.NormalizeConfiguredLanguage(configuredLanguage);
            _initialized = true;
            RebuildCatalog();
        }

        public static void SetLanguage(string configuredLanguage)
        {
            string normalized = SpcrLocalizationCore.NormalizeConfiguredLanguage(configuredLanguage);
            if (_initialized && string.Equals(_configuredLanguage, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _configuredLanguage = normalized;
            _initialized = true;
            RebuildCatalog();
            FireChanged();
        }

        public static void Reload()
        {
            _initialized = true;
            RebuildCatalog();
            FireChanged();
        }

        public static string GetString(string key, string fallback)
        {
            if (string.IsNullOrEmpty(key)) return fallback ?? string.Empty;

            string value;
            if (_catalog != null && _catalog.TryGetValue(key, out value) && !string.IsNullOrEmpty(value))
            {
                return value;
            }

            return fallback ?? key;
        }

        public static List<string> GetAvailableLanguages()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var extras = new List<string>();

            try
            {
                Assembly asm = typeof(SpcrLocalization).Assembly;
                string[] resNames = asm.GetManifestResourceNames();
                if (resNames != null)
                {
                    for (int i = 0; i < resNames.Length; i++)
                    {
                        string name = resNames[i];
                        if (name == null) continue;
                        if (name.StartsWith(ResourcePrefix, StringComparison.Ordinal) &&
                            name.EndsWith(ResourceSuffix, StringComparison.Ordinal) &&
                            name.Length > ResourcePrefix.Length + ResourceSuffix.Length)
                        {
                            string raw = name.Substring(
                                ResourcePrefix.Length,
                                name.Length - ResourcePrefix.Length - ResourceSuffix.Length);
                            AddAvailableCode(raw, seen, extras);
                        }
                    }
                }
            }
            catch
            {
                // Ignore resource enumeration failures.
            }

            CollectExternalCodes(_dllLangDir, seen, extras);
            CollectExternalCodes(_configLangDir, seen, extras);

            extras.Sort(StringComparer.Ordinal);

            var ordered = new List<string>(seen.Count + 2);
            if (seen.Contains("en")) ordered.Add("en");
            if (seen.Contains("ja")) ordered.Add("ja");
            for (int i = 0; i < extras.Count; i++)
            {
                ordered.Add(extras[i]);
            }

            if (ordered.Count == 0)
            {
                ordered.Add(SpcrLocalizationCore.DefaultLanguageCode);
            }

            return ordered;
        }

        public static string[] GetConfigChoices()
        {
            List<string> langs = GetAvailableLanguages();
            var choices = new string[langs.Count + 1];
            choices[0] = SpcrLocalizationCore.AutoCode;
            for (int i = 0; i < langs.Count; i++)
            {
                choices[i + 1] = langs[i];
            }
            return choices;
        }

        public static string ResolveAutoLanguage()
        {
            return ResolveAutoLanguage(GetAvailableLanguages());
        }

        public static string ResolveAutoLanguage(ICollection<string> available)
        {
            // Priority 1: Unity Application.systemLanguage.
            // IllusionFixes' CultureFix overwrites .NET CurrentCulture/CurrentUICulture to ja-JP,
            // so .NET culture must ONLY be used when Application.systemLanguage is Unknown.
            string mapped = SpcrLocalizationCore.MapLanguageName(Application.systemLanguage.ToString());
            if (string.IsNullOrEmpty(mapped))
            {
                try
                {
                    CultureInfo uiCulture = CultureInfo.CurrentUICulture;
                    if (uiCulture != null && !string.IsNullOrEmpty(uiCulture.Name))
                    {
                        mapped = SpcrLocalizationCore.NormalizeCode(uiCulture.Name);
                    }
                }
                catch
                {
                    mapped = string.Empty;
                }
            }

            return SpcrLocalizationCore.SelectBestAvailableLanguage(
                mapped,
                available,
                SpcrLocalizationCore.DefaultLanguageCode);
        }

        public static string GetLanguageOptionLabel(string code)
        {
            string norm = SpcrLocalizationCore.NormalizeConfiguredLanguage(code);
            if (string.Equals(norm, SpcrLocalizationCore.AutoCode, StringComparison.Ordinal))
            {
                string detected = ResolveAutoLanguage();
                return Loc.F("settings.interface.langAuto", "Auto ({0})", GetLanguageShortDisplay(detected));
            }

            return GetLanguageShortDisplay(norm);
        }

        public static string GetLanguageShortDisplay(string code)
        {
            string norm = SpcrLocalizationCore.NormalizeCode(code);
            switch (norm)
            {
                case "en": return "English (en)";
                case "ja": return "日本語 (ja)";
                default: return string.IsNullOrEmpty(norm) ? "en" : norm;
            }
        }

        private static void RebuildCatalog()
        {
            var merged = new Dictionary<string, string>(StringComparer.Ordinal);

            // 1. Baseline English (embedded -> DLL-adjacent -> config)
            LoadEmbeddedInto(merged, SpcrLocalizationCore.DefaultLanguageCode);
            LoadExternalInto(merged, _dllLangDir, SpcrLocalizationCore.DefaultLanguageCode);
            LoadExternalInto(merged, _configLangDir, SpcrLocalizationCore.DefaultLanguageCode);

            // 2. Resolve active target language
            List<string> available = GetAvailableLanguages();
            string resolved = string.Equals(_configuredLanguage, SpcrLocalizationCore.AutoCode, StringComparison.Ordinal)
                ? ResolveAutoLanguage(available)
                : SpcrLocalizationCore.SelectBestAvailableLanguage(
                    _configuredLanguage,
                    available,
                    SpcrLocalizationCore.DefaultLanguageCode);

            _activeLanguage = resolved;

            // 3. Target language overlay (general -> specific, skipping 'en')
            if (!string.Equals(resolved, SpcrLocalizationCore.DefaultLanguageCode, StringComparison.Ordinal))
            {
                string sourceForCandidates = string.Equals(_configuredLanguage, SpcrLocalizationCore.AutoCode, StringComparison.Ordinal)
                    ? resolved
                    : _configuredLanguage;
                List<string> candidates = SpcrLocalizationCore.ResolveCandidateCodes(sourceForCandidates);
                if (!candidates.Contains(resolved))
                {
                    candidates.Insert(0, resolved);
                }

                for (int i = candidates.Count - 1; i >= 0; i--)
                {
                    string cand = candidates[i];
                    if (string.Equals(cand, SpcrLocalizationCore.DefaultLanguageCode, StringComparison.Ordinal))
                    {
                        continue;
                    }
                    LoadEmbeddedInto(merged, cand);
                    LoadExternalInto(merged, _dllLangDir, cand);
                    LoadExternalInto(merged, _configLangDir, cand);
                }
            }

            _catalog = merged;
        }

        private static void LoadEmbeddedInto(IDictionary<string, string> target, string code)
        {
            if (string.IsNullOrEmpty(code)) return;
            string resName = ResourcePrefix + code + ResourceSuffix;
            try
            {
                Assembly asm = typeof(SpcrLocalization).Assembly;
                using (Stream stream = asm.GetManifestResourceStream(resName))
                {
                    if (stream == null) return;
                    string json;
                    using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                    {
                        json = reader.ReadToEnd();
                    }

                    Dictionary<string, string> parsed;
                    string err;
                    if (SpcrLocalizationCore.TryParseFlatJson(json, out parsed, out err))
                    {
                        SpcrLocalizationCore.MergeInto(target, parsed);
                    }
                    else
                    {
                        SpcrSkirtPlugin.Log?.LogWarning("[Localization] Failed to parse embedded '" + resName + "': " + err);
                    }
                }
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning("[Localization] Error loading embedded '" + resName + "': " + ex.Message);
            }
        }

        private static void LoadExternalInto(IDictionary<string, string> target, string dir, string code)
        {
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(code)) return;
            try
            {
                string filePath = Path.Combine(dir, code + ".json");
                if (!File.Exists(filePath)) return;

                string json = File.ReadAllText(filePath, Encoding.UTF8);
                Dictionary<string, string> parsed;
                string err;
                if (SpcrLocalizationCore.TryParseFlatJson(json, out parsed, out err))
                {
                    SpcrLocalizationCore.MergeInto(target, parsed);
                }
                else
                {
                    SpcrSkirtPlugin.Log?.LogWarning("[Localization] Failed to parse external '" + filePath + "': " + err);
                }
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning("[Localization] Error reading external language '" + code + "': " + ex.Message);
            }
        }

        private static void CollectExternalCodes(string dir, HashSet<string> seen, List<string> extras)
        {
            if (string.IsNullOrEmpty(dir)) return;
            try
            {
                if (!Directory.Exists(dir)) return;
                string[] files = Directory.GetFiles(dir, "*.json");
                if (files == null) return;
                for (int i = 0; i < files.Length; i++)
                {
                    string fileName = Path.GetFileNameWithoutExtension(files[i]);
                    AddAvailableCode(fileName, seen, extras);
                }
            }
            catch
            {
                // Ignore directory scan failures.
            }
        }

        private static void AddAvailableCode(string rawCode, HashSet<string> seen, List<string> extras)
        {
            string norm = SpcrLocalizationCore.NormalizeCode(rawCode);
            if (string.IsNullOrEmpty(norm) || string.Equals(norm, SpcrLocalizationCore.AutoCode, StringComparison.Ordinal))
            {
                return;
            }
            if (!seen.Add(norm)) return;
            if (!string.Equals(norm, "en", StringComparison.Ordinal) &&
                !string.Equals(norm, "ja", StringComparison.Ordinal))
            {
                extras.Add(norm);
            }
        }

        private static string ResolveDllLangDir()
        {
            try
            {
                string loc = typeof(SpcrLocalization).Assembly.Location;
                if (string.IsNullOrEmpty(loc)) return null;
                string dir = Path.GetDirectoryName(loc);
                if (string.IsNullOrEmpty(dir)) return null;
                return Path.Combine(dir, "lang");
            }
            catch
            {
                return null;
            }
        }

        private static void FireChanged()
        {
            Action handler = Changed;
            if (handler != null)
            {
                try
                {
                    handler();
                }
                catch (Exception ex)
                {
                    SpcrSkirtPlugin.Log?.LogWarning("[Localization] Changed listener error: " + ex.Message);
                }
            }
        }
    }

    public static class Loc
    {
        public static string T(string key, string fallback)
        {
            return SpcrLocalization.GetString(key, fallback);
        }

        public static string F(string key, string fallback, params object[] args)
        {
            return SpcrLocalizationCore.Format(SpcrLocalization.GetString(key, fallback), args);
        }
    }
}
