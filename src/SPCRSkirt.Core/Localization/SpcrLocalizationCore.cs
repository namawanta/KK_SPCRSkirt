using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SPCRSkirt.Compat;

namespace SPCRSkirt.Localization
{
    /// <summary>
    /// Unity-independent, .NET 3.5-compatible localization core:
    /// flat JSON parser, language code normalization/candidate resolution,
    /// 2-layer catalog merging, spcr.skirt.cfg [UI] Language pre-reader,
    /// SystemLanguage name mapping, and safe string formatting.
    /// </summary>
    public static class SpcrLocalizationCore
    {
        public const string AutoCode = "auto";
        public const string DefaultLanguageCode = "en";

        public static bool TryParseFlatJson(string json, out Dictionary<string, string> dict, out string error)
        {
            dict = null;
            error = null;

            if (CompatString.IsNullOrWhiteSpace(json))
            {
                error = "JSON input is null or empty.";
                return false;
            }

            int pos = 0;
            int len = json.Length;
            if (len > 0 && json[0] == '\uFEFF')
            {
                pos = 1;
            }

            if (!SkipWhitespaceAndComments(json, ref pos, out error))
            {
                return false;
            }

            if (pos >= len || json[pos] != '{')
            {
                error = "Expected '{' at start of JSON object (index " + pos + ").";
                return false;
            }
            pos++;

            var result = new Dictionary<string, string>(StringComparer.Ordinal);

            if (!SkipWhitespaceAndComments(json, ref pos, out error))
            {
                return false;
            }

            if (pos < len && json[pos] == '}')
            {
                pos++;
                if (!SkipWhitespaceAndComments(json, ref pos, out error))
                {
                    return false;
                }
                if (pos != len)
                {
                    error = "Unexpected trailing characters after '}' (index " + pos + ").";
                    return false;
                }
                dict = result;
                return true;
            }

            while (pos < len)
            {
                if (!SkipWhitespaceAndComments(json, ref pos, out error))
                {
                    return false;
                }

                if (pos >= len)
                {
                    error = "Unexpected end of JSON object.";
                    return false;
                }

                if (json[pos] != '"')
                {
                    error = "Expected string key starting with '\"' (index " + pos + ").";
                    return false;
                }

                string key;
                if (!TryParseJsonString(json, ref pos, out key, out error))
                {
                    return false;
                }

                if (!SkipWhitespaceAndComments(json, ref pos, out error))
                {
                    return false;
                }

                if (pos >= len || json[pos] != ':')
                {
                    error = "Expected ':' after key '" + key + "' (index " + pos + ").";
                    return false;
                }
                pos++;

                if (!SkipWhitespaceAndComments(json, ref pos, out error))
                {
                    return false;
                }

                if (pos >= len || json[pos] != '"')
                {
                    error = "Expected string value for key '" + key + "' (index " + pos + ").";
                    return false;
                }

                string value;
                if (!TryParseJsonString(json, ref pos, out value, out error))
                {
                    return false;
                }

                if (key.Length == 0 || key[0] != '_')
                {
                    result[key] = value;
                }

                if (!SkipWhitespaceAndComments(json, ref pos, out error))
                {
                    return false;
                }

                if (pos >= len)
                {
                    error = "Unexpected end of JSON object; expected ',' or '}'.";
                    return false;
                }

                if (json[pos] == ',')
                {
                    pos++;
                    if (!SkipWhitespaceAndComments(json, ref pos, out error))
                    {
                        return false;
                    }
                    if (pos < len && json[pos] == '}')
                    {
                        // Trailing comma allowed.
                        pos++;
                        break;
                    }
                    continue;
                }

                if (json[pos] == '}')
                {
                    pos++;
                    break;
                }

                error = "Expected ',' or '}' after value for key '" + key + "' (index " + pos + ").";
                return false;
            }

            if (!SkipWhitespaceAndComments(json, ref pos, out error))
            {
                return false;
            }

            if (pos != len)
            {
                error = "Unexpected trailing characters after '}' (index " + pos + ").";
                return false;
            }

            dict = result;
            return true;
        }

        private static bool SkipWhitespaceAndComments(string s, ref int pos, out string error)
        {
            error = null;
            int len = s.Length;
            while (pos < len)
            {
                char c = s[pos];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                {
                    pos++;
                    continue;
                }

                if (c == '/' && pos + 1 < len)
                {
                    char next = s[pos + 1];
                    if (next == '/')
                    {
                        pos += 2;
                        while (pos < len && s[pos] != '\n' && s[pos] != '\r')
                        {
                            pos++;
                        }
                        continue;
                    }
                    if (next == '*')
                    {
                        pos += 2;
                        bool closed = false;
                        while (pos + 1 < len)
                        {
                            if (s[pos] == '*' && s[pos + 1] == '/')
                            {
                                pos += 2;
                                closed = true;
                                break;
                            }
                            pos++;
                        }
                        if (!closed)
                        {
                            error = "Unterminated block comment.";
                            return false;
                        }
                        continue;
                    }
                }

                break;
            }

            return true;
        }

        private static bool TryParseJsonString(string s, ref int pos, out string value, out string error)
        {
            value = null;
            error = null;
            int len = s.Length;

            if (pos >= len || s[pos] != '"')
            {
                error = "Expected '\"' at index " + pos + ".";
                return false;
            }

            pos++;
            var sb = new StringBuilder();

            while (pos < len)
            {
                char c = s[pos++];
                if (c == '"')
                {
                    value = sb.ToString();
                    return true;
                }

                if (c < 0x20)
                {
                    error = "Unescaped control character in string at index " + (pos - 1) + ".";
                    return false;
                }

                if (c == '\\')
                {
                    if (pos >= len)
                    {
                        error = "Unterminated escape sequence at end of input.";
                        return false;
                    }

                    char esc = s[pos++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (pos + 4 > len)
                            {
                                error = "Truncated \\uXXXX escape at index " + pos + ".";
                                return false;
                            }
                            int code = 0;
                            for (int i = 0; i < 4; i++)
                            {
                                int digit = HexValue(s[pos + i]);
                                if (digit < 0)
                                {
                                    error = "Invalid hex digit in \\uXXXX escape at index " + (pos + i) + ".";
                                    return false;
                                }
                                code = (code << 4) | digit;
                            }
                            pos += 4;
                            sb.Append((char)code);
                            break;
                        default:
                            error = "Invalid escape sequence '\\" + esc + "' at index " + (pos - 1) + ".";
                            return false;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }

            error = "Unterminated string literal.";
            return false;
        }

        private static int HexValue(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        public static string NormalizeCode(string code)
        {
            if (CompatString.IsNullOrWhiteSpace(code)) return string.Empty;

            string trimmed = code.Trim();
            var sb = new StringBuilder(trimmed.Length);
            bool prevDash = false;
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (c == '_') c = '-';
                if (c >= 'A' && c <= 'Z') c = (char)(c - 'A' + 'a');

                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                {
                    sb.Append(c);
                    prevDash = false;
                }
                else if (c == '-')
                {
                    if (sb.Length == 0 || prevDash)
                    {
                        return string.Empty;
                    }
                    sb.Append('-');
                    prevDash = true;
                }
                else
                {
                    return string.Empty;
                }
            }

            if (sb.Length == 0 || prevDash)
            {
                return string.Empty;
            }

            return sb.ToString();
        }

        public static string NormalizeConfiguredLanguage(string code)
        {
            string norm = NormalizeCode(code);
            return string.IsNullOrEmpty(norm) ? AutoCode : norm;
        }

        public static List<string> ResolveCandidateCodes(string requestedCode)
        {
            var list = new List<string>();
            string norm = NormalizeCode(requestedCode);
            if (string.IsNullOrEmpty(norm) || string.Equals(norm, AutoCode, StringComparison.Ordinal))
            {
                return list;
            }

            string current = norm;
            while (!string.IsNullOrEmpty(current))
            {
                list.Add(current);
                int dash = current.LastIndexOf('-');
                if (dash <= 0) break;
                current = current.Substring(0, dash);
            }

            return list;
        }

        public static string SelectBestAvailableLanguage(
            string requestedCode,
            ICollection<string> availableCodes,
            string fallbackCode = DefaultLanguageCode)
        {
            string fallback = NormalizeCode(fallbackCode);
            if (string.IsNullOrEmpty(fallback)) fallback = DefaultLanguageCode;

            if (availableCodes == null || availableCodes.Count == 0)
            {
                return fallback;
            }

            var availableSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (string raw in availableCodes)
            {
                string n = NormalizeCode(raw);
                if (!string.IsNullOrEmpty(n))
                {
                    availableSet.Add(n);
                }
            }

            List<string> candidates = ResolveCandidateCodes(requestedCode);
            for (int i = 0; i < candidates.Count; i++)
            {
                if (availableSet.Contains(candidates[i]))
                {
                    return candidates[i];
                }
            }

            return fallback;
        }

        public static void MergeInto(IDictionary<string, string> target, IDictionary<string, string> overlay)
        {
            if (target == null || overlay == null) return;
            foreach (var kv in overlay)
            {
                if (string.IsNullOrEmpty(kv.Key) || kv.Key[0] == '_') continue;
                if (string.IsNullOrEmpty(kv.Value)) continue;
                target[kv.Key] = kv.Value;
            }
        }

        public static Dictionary<string, string> BuildMergedCatalog(
            IDictionary<string, string> baselineEn,
            params IDictionary<string, string>[] overlays)
        {
            var merged = new Dictionary<string, string>(StringComparer.Ordinal);
            MergeInto(merged, baselineEn);
            if (overlays != null)
            {
                for (int i = 0; i < overlays.Length; i++)
                {
                    MergeInto(merged, overlays[i]);
                }
            }
            return merged;
        }

        public static string PeekConfiguredLanguage(string cfgFilePath)
        {
            if (CompatString.IsNullOrWhiteSpace(cfgFilePath)) return AutoCode;
            try
            {
                if (!File.Exists(cfgFilePath)) return AutoCode;

                string currentSection = string.Empty;
                using (var reader = new StreamReader(cfgFilePath, Encoding.UTF8, true))
                {
                    string rawLine;
                    while ((rawLine = reader.ReadLine()) != null)
                    {
                        if (rawLine.Length > 0 && rawLine[0] == '\uFEFF')
                        {
                            rawLine = rawLine.Substring(1);
                        }

                        string line = rawLine.Trim();
                        if (line.Length == 0 || line[0] == '#' || line[0] == ';')
                        {
                            continue;
                        }

                        if (line[0] == '[' && line[line.Length - 1] == ']')
                        {
                            currentSection = line.Substring(1, line.Length - 2).Trim();
                            continue;
                        }

                        if (!string.Equals(currentSection, "UI", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;

                        string key = line.Substring(0, eq).Trim();
                        if (!string.Equals(key, "Language", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        string val = line.Substring(eq + 1).Trim();
                        if (val.Length >= 2 && val[0] == '"' && val[val.Length - 1] == '"')
                        {
                            val = val.Substring(1, val.Length - 2).Trim();
                        }

                        return NormalizeConfiguredLanguage(val);
                    }
                }
            }
            catch
            {
                return AutoCode;
            }

            return AutoCode;
        }

        /// <summary>
        /// Maps UnityEngine.SystemLanguage.ToString() to a normalized language code.
        /// Returns empty string ONLY for Unknown/null/empty so the caller may fall back
        /// to .NET culture exclusively when SystemLanguage is Unknown.
        /// </summary>
        public static string MapLanguageName(string systemLanguageName)
        {
            if (CompatString.IsNullOrWhiteSpace(systemLanguageName)) return string.Empty;

            string trimmed = systemLanguageName.Trim();
            if (string.Equals(trimmed, "Unknown", StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }

            switch (trimmed)
            {
                case "Japanese": return "ja";
                case "English": return "en";
                case "ChineseSimplified": return "zh-cn";
                case "ChineseTraditional": return "zh-tw";
                case "Chinese": return "zh";
                case "Korean": return "ko";
                case "Russian": return "ru";
                case "German": return "de";
                case "French": return "fr";
                case "Spanish": return "es";
                case "Portuguese": return "pt";
                case "Italian": return "it";
                default:
                    string norm = NormalizeCode(trimmed);
                    return string.IsNullOrEmpty(norm) ? DefaultLanguageCode : norm;
            }
        }

        public static string Format(string template, params object[] args)
        {
            if (template == null) return string.Empty;
            if (args == null || args.Length == 0) return template;

            try
            {
                return string.Format(CultureInfo.InvariantCulture, template, args);
            }
            catch (FormatException)
            {
                return template;
            }
        }
    }
}
