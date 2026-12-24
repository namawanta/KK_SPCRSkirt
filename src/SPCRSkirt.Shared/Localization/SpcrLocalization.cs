using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace SPCRSkirt.Localization
{
    /// <summary>
    /// UI の翻訳カタログを管理するクラス。
    /// 埋め込みリソース、DLL と同じ場所の <c>lang</c>、設定フォルダの <c>lang</c> の順に重ね、後のものを優先する。
    /// </summary>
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

        /// <summary>言語の切り替えや再読込によって、カタログを作り直した後に発生する。</summary>
        public static event Action Changed;

        /// <summary>設定で指定された言語コード（自動選択なら <c>auto</c>）。</summary>
        public static string ConfiguredLanguage
        {
            get { return _configuredLanguage; }
        }

        /// <summary>実際に使用している言語コード。</summary>
        public static string ActiveLanguage
        {
            get { return _activeLanguage; }
        }

        /// <summary>外部言語ファイルのフォルダと言語を設定し、カタログを作る。<see cref="Changed"/> は発生しない。</summary>
        /// <param name="configuredLanguage">設定で指定された言語コード。</param>
        /// <param name="configLangDir">ユーザーが言語ファイルを置くフォルダ。</param>
        public static void Initialize(string configuredLanguage, string configLangDir)
        {
            _dllLangDir = ResolveDllLangDir();
            _configLangDir = configLangDir;
            _configuredLanguage = SpcrLocalizationCore.NormalizeConfiguredLanguage(configuredLanguage);
            _initialized = true;
            RebuildCatalog();
        }

        /// <summary>言語を切り替えてカタログを作り直す。初期化済みで言語が変わらない場合は何もしない。</summary>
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

        /// <summary>外部言語ファイルを読み直してカタログを作り直す。</summary>
        public static void Reload()
        {
            _initialized = true;
            RebuildCatalog();
            FireChanged();
        }

        /// <summary>キーに対応する翻訳を返す。翻訳がなければ <paramref name="fallback"/>、それも null ならキー自体を返す。</summary>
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

        /// <summary>利用できる言語コードの一覧を返す。<c>en</c>、<c>ja</c>、その他（コード順）の順に並べる。</summary>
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
                // リソースの列挙に失敗しても無視する。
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

        /// <summary>設定画面の選択肢を返す。先頭は自動選択、以降は利用できる言語。</summary>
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

        /// <summary>OS の言語から、使用する言語を自動で決める。</summary>
        public static string ResolveAutoLanguage()
        {
            return ResolveAutoLanguage(GetAvailableLanguages());
        }

        /// <summary>OS の言語から、<paramref name="available"/> の中で使用する言語を決める。該当がなければ既定の言語を返す。</summary>
        public static string ResolveAutoLanguage(ICollection<string> available)
        {
            // 優先順位 1: Unity の Application.systemLanguage。
            // IllusionFixes の CultureFix は .NET の CurrentCulture / CurrentUICulture を ja-JP に書き換えるため、
            // .NET のカルチャは Application.systemLanguage が Unknown の場合にだけ使うこと。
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

        /// <summary>言語選択に表示する名前を返す。自動選択の場合は、検出した言語も併記する。</summary>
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

        /// <summary>言語コードの短い表示名を返す。表示名のない言語はコードをそのまま返す。</summary>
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

        /// <summary>
        /// 英語を土台とし、使用する言語の翻訳を重ねてカタログを作り直す。
        /// 翻訳が欠けているキーは、英語のまま残る。
        /// </summary>
        private static void RebuildCatalog()
        {
            var merged = new Dictionary<string, string>(StringComparer.Ordinal);

            // 1. 土台となる英語（埋め込み → DLL と同じ場所 → 設定フォルダ）
            LoadEmbeddedInto(merged, SpcrLocalizationCore.DefaultLanguageCode);
            LoadExternalInto(merged, _dllLangDir, SpcrLocalizationCore.DefaultLanguageCode);
            LoadExternalInto(merged, _configLangDir, SpcrLocalizationCore.DefaultLanguageCode);

            // 2. 実際に使用する言語を決める
            List<string> available = GetAvailableLanguages();
            string resolved = string.Equals(_configuredLanguage, SpcrLocalizationCore.AutoCode, StringComparison.Ordinal)
                ? ResolveAutoLanguage(available)
                : SpcrLocalizationCore.SelectBestAvailableLanguage(
                    _configuredLanguage,
                    available,
                    SpcrLocalizationCore.DefaultLanguageCode);

            _activeLanguage = resolved;

            // 3. 使用する言語を重ねる（汎用 → 詳細の順。'en' は除く）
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

        /// <summary>埋め込みリソースの翻訳を <paramref name="target"/> に重ねる。リソースがなければ何もせず、解析に失敗した場合は警告を出す。</summary>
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

        /// <summary>外部 JSON の翻訳を <paramref name="target"/> に重ねる。ファイルがなければ何もせず、解析に失敗した場合は警告を出す。</summary>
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

        /// <summary>フォルダ内の JSON ファイル名から言語コードを集める。</summary>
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
                // フォルダの走査に失敗しても無視する。
            }
        }

        /// <summary>言語コードを正規化し、重複を除いて追加する。<c>en</c> と <c>ja</c> は別に並べるため、<paramref name="extras"/> には入れない。</summary>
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

        /// <summary>DLL と同じ場所にある <c>lang</c> フォルダのパスを返す。取得できなければ null。</summary>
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

        /// <summary><see cref="Changed"/> を発生させる。購読側の例外は警告に留める。</summary>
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

    /// <summary>UI コードから翻訳を短く呼び出すためのヘルパー。</summary>
    public static class Loc
    {
        /// <summary>キーに対応する翻訳を返す。翻訳がなければ <paramref name="fallback"/> を使う。</summary>
        public static string T(string key, string fallback)
        {
            return SpcrLocalization.GetString(key, fallback);
        }

        /// <summary>キーに対応する翻訳を書式として、引数を埋め込んだ文字列を返す。</summary>
        public static string F(string key, string fallback, params object[] args)
        {
            return SpcrLocalizationCore.Format(SpcrLocalization.GetString(key, fallback), args);
        }
    }
}
