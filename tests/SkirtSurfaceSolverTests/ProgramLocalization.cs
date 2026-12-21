using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using SPCRSkirt.Localization;

internal static partial class Program
{
    // ---------------------------------------------------------------------------------------------
    // (x) Localization core & en/ja catalog integrity (LOCALIZATION_AND_XUA_GUARD_PLAN.md Task 4).
    // ---------------------------------------------------------------------------------------------

    private static void TestLocalization()
    {
        TestLocalization_TryParseFlatJson();
        TestLocalization_CodeNormalizationAndMerge();
        TestLocalization_PeekConfiguredLanguage();
        TestLocalization_MapLanguageNameAndFormat();
        TestLocalization_RealCatalogIntegrity();
    }

    // (x)-1: TryParseFlatJson (BOM, // comments, trailing comma, escapes, _comment exclusion, malformed detection)
    private static void TestLocalization_TryParseFlatJson()
    {
        string validJson = "\uFEFF{\n" +
            "  // line comment before key\n" +
            "  \"_comment\": \"meta ignored\",\n" +
            "  \"_meta\": \"also ignored\",\n" +
            "  \"hello\": \"World\",\n" +
            "  \"url\": \"http://example.com/path\",\n" +
            "  \"escapes\": \"line1\\n\\t\\\"quoted\\\"\\\\/\\u3042\\u65E5\",\n" +
            "  \"trailing\": \"ok\", // trailing comment\n" +
            "}\n";

        Dictionary<string, string> dict;
        string err;
        bool ok = SpcrLocalizationCore.TryParseFlatJson(validJson, out dict, out err);
        bool valuesOk = ok && dict != null &&
            dict.Count == 4 &&
            !dict.ContainsKey("_comment") &&
            !dict.ContainsKey("_meta") &&
            dict["hello"] == "World" &&
            dict["url"] == "http://example.com/path" &&
            dict["escapes"] == "line1\n\t\"quoted\"\\/\u3042\u65E5" &&
            dict["trailing"] == "ok";

        Dictionary<string, string> emptyDict;
        string emptyErr;
        bool emptyOk = SpcrLocalizationCore.TryParseFlatJson("  // empty\n { } ", out emptyDict, out emptyErr) &&
            emptyDict != null && emptyDict.Count == 0;

        string[] malformed =
        {
            null,
            "",
            "   ",
            "[]",
            "{ \"a\": 123 }",
            "{ \"a\": true }",
            "{ \"a\": null }",
            "{ \"a\": { \"b\": \"c\" } }",
            "{ \"a\" \"b\" }",
            "{ \"a\": \"unclosed }",
            "{ \"a\": \"bad\\qescape\" }",
            "{ \"a\": \"bad\\u12\" }",
            "{ \"a\": \"raw\nnewline\" }",
            "{ , \"a\": \"b\" }",
            "{ \"a\": \"b\",, \"c\": \"d\" }",
            "{ \"a\": \"b\" } trailing"
        };

        int badAccepted = 0;
        string acceptedDetail = string.Empty;
        for (int i = 0; i < malformed.Length; i++)
        {
            Dictionary<string, string> dummy;
            string dummyErr;
            if (SpcrLocalizationCore.TryParseFlatJson(malformed[i], out dummy, out dummyErr))
            {
                badAccepted++;
                acceptedDetail += "[" + i + "] ";
            }
        }

        Check("loc-flat-json-parser",
            valuesOk && emptyOk && badAccepted == 0,
            "valid=" + valuesOk + " empty=" + emptyOk + " malformedAccepted=" + badAccepted +
            (err != null ? " err=" + err : string.Empty) +
            (acceptedDetail.Length > 0 ? " accepted=" + acceptedDetail : string.Empty));
    }

    // (x)-2: NormalizeCode / ResolveCandidateCodes / SelectBestAvailableLanguage / 2-layer merge
    private static void TestLocalization_CodeNormalizationAndMerge()
    {
        bool normOk =
            SpcrLocalizationCore.NormalizeCode("  JA_JP ") == "ja-jp" &&
            SpcrLocalizationCore.NormalizeCode("EN") == "en" &&
            SpcrLocalizationCore.NormalizeCode("zh_Hans_CN") == "zh-hans-cn" &&
            SpcrLocalizationCore.NormalizeCode("   ") == string.Empty &&
            SpcrLocalizationCore.NormalizeCode("../evil") == string.Empty &&
            SpcrLocalizationCore.NormalizeCode("ja/jp") == string.Empty &&
            SpcrLocalizationCore.NormalizeConfiguredLanguage(null) == "auto" &&
            SpcrLocalizationCore.NormalizeConfiguredLanguage("../evil") == "auto";

        List<string> cands = SpcrLocalizationCore.ResolveCandidateCodes("zh_Hans_CN");
        bool candsOk = cands.Count == 3 && cands[0] == "zh-hans-cn" && cands[1] == "zh-hans" && cands[2] == "zh";

        List<string> autoCands = SpcrLocalizationCore.ResolveCandidateCodes("auto");
        bool autoCandsOk = autoCands.Count == 0;

        string[] avail = { "en", "ja", "zh" };
        bool selectOk =
            SpcrLocalizationCore.SelectBestAvailableLanguage("ja-JP", avail) == "ja" &&
            SpcrLocalizationCore.SelectBestAvailableLanguage("zh_Hans_CN", avail) == "zh" &&
            SpcrLocalizationCore.SelectBestAvailableLanguage("fr-FR", avail) == "en";

        var enBase = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "k1", "English 1" },
            { "k2", "English 2" },
            { "k3", "English 3" }
        };
        var jaOverlay = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "k1", "Japanese 1" },
            { "k2", "" }, // empty value must fall back to English baseline
            { "_comment", "ignored" }
        };
        var extOverride = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "k1", "Custom Japanese 1" }
        };

        var merged = SpcrLocalizationCore.BuildMergedCatalog(enBase, jaOverlay, extOverride);
        bool mergeOk =
            merged.Count == 3 &&
            merged["k1"] == "Custom Japanese 1" &&
            merged["k2"] == "English 2" &&
            merged["k3"] == "English 3" &&
            !merged.ContainsKey("_comment");

        Check("loc-code-and-merge",
            normOk && candsOk && autoCandsOk && selectOk && mergeOk,
            "norm=" + normOk + " cands=" + candsOk + " autoEmpty=" + autoCandsOk +
            " select=" + selectOk + " merge=" + mergeOk);
    }

    // (x)-3: PeekConfiguredLanguage ([UI] section, comments, other section ignore, missing file)
    private static void TestLocalization_PeekConfiguredLanguage()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "spcr_loc_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string missingPath = Path.Combine(tempDir, "does_not_exist.cfg");
            bool missingOk = SpcrLocalizationCore.PeekConfiguredLanguage(missingPath) == "auto";

            string cfgJa = Path.Combine(tempDir, "ja.cfg");
            File.WriteAllText(cfgJa,
                "[General]\n" +
                "Language = en\n" +
                "\n" +
                "[UI]\n" +
                "# Language = fr\n" +
                "; Language = de\n" +
                "Language = JA_JP\n",
                new UTF8Encoding(true));
            bool jaOk = SpcrLocalizationCore.PeekConfiguredLanguage(cfgJa) == "ja-jp";

            string cfgOtherOnly = Path.Combine(tempDir, "other.cfg");
            File.WriteAllText(cfgOtherOnly,
                "[XML]\n" +
                "Language = ja\n" +
                "[UI]\n" +
                "# Language = ja\n" +
                "Use Light Theme = true\n",
                Encoding.UTF8);
            bool otherOk = SpcrLocalizationCore.PeekConfiguredLanguage(cfgOtherOnly) == "auto";

            string cfgQuoted = Path.Combine(tempDir, "quoted.cfg");
            File.WriteAllText(cfgQuoted,
                "[UI]\n" +
                "Language = \"ja\"\n",
                Encoding.UTF8);
            bool quotedOk = SpcrLocalizationCore.PeekConfiguredLanguage(cfgQuoted) == "ja";

            Check("loc-peek-configured-language",
                missingOk && jaOk && otherOk && quotedOk,
                "missing=" + missingOk + " uiJa=" + jaOk + " otherIgnored=" + otherOk + " quoted=" + quotedOk);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    // (x)-4: MapLanguageName & Format (safe fallback on malformed format strings)
    private static void TestLocalization_MapLanguageNameAndFormat()
    {
        bool mapOk =
            SpcrLocalizationCore.MapLanguageName("Japanese") == "ja" &&
            SpcrLocalizationCore.MapLanguageName("English") == "en" &&
            SpcrLocalizationCore.MapLanguageName("ChineseSimplified") == "zh-cn" &&
            SpcrLocalizationCore.MapLanguageName("ChineseTraditional") == "zh-tw" &&
            SpcrLocalizationCore.MapLanguageName("Korean") == "ko" &&
            SpcrLocalizationCore.MapLanguageName("Unknown") == string.Empty &&
            SpcrLocalizationCore.MapLanguageName(null) == string.Empty &&
            // Non-Unknown unmapped OS language must return non-empty so CultureFix ja-JP fallback is bypassed
            SpcrLocalizationCore.MapLanguageName("Polish") == "polish";

        string[] builtInAvail = { "en", "ja" };
        bool polishResolvesEn =
            SpcrLocalizationCore.SelectBestAvailableLanguage(
                SpcrLocalizationCore.MapLanguageName("Polish"), builtInAvail) == "en";

        bool fmtOk =
            SpcrLocalizationCore.Format("Target: {0} ({1})", "Alice", 2) == "Target: Alice (2)" &&
            SpcrLocalizationCore.Format("No args") == "No args" &&
            SpcrLocalizationCore.Format("Bad index {2}", "only0") == "Bad index {2}" &&
            SpcrLocalizationCore.Format("Unclosed {0", "arg") == "Unclosed {0" &&
            SpcrLocalizationCore.Format(null, "arg") == string.Empty;

        Check("loc-map-language-and-format",
            mapOk && polishResolvesEn && fmtOk,
            "map=" + mapOk + " polish->en=" + polishResolvesEn + " format=" + fmtOk);
    }

    // (x)-5: Real en.json / ja.json integrity, placeholder parity, zero Japanese chars in en.json, and source key coverage
    private static void TestLocalization_RealCatalogIntegrity()
    {
        string repoRoot = LocateRepoRootForLocalization();
        if (string.IsNullOrEmpty(repoRoot))
        {
            Check("loc-real-catalogs-found", false, "Could not locate src/SPCRSkirt.Shared/Localization/lang/en.json");
            return;
        }

        string langDir = Path.Combine(
            Path.Combine(Path.Combine(Path.Combine(repoRoot, "src"), "SPCRSkirt.Shared"), "Localization"),
            "lang");
        string enPath = Path.Combine(langDir, "en.json");
        string jaPath = Path.Combine(langDir, "ja.json");

        string enRaw = File.ReadAllText(enPath, Encoding.UTF8);
        string jaRaw = File.ReadAllText(jaPath, Encoding.UTF8);

        Dictionary<string, string> enDict;
        Dictionary<string, string> jaDict;
        string enErr;
        string jaErr;
        bool enParsed = SpcrLocalizationCore.TryParseFlatJson(enRaw, out enDict, out enErr);
        bool jaParsed = SpcrLocalizationCore.TryParseFlatJson(jaRaw, out jaDict, out jaErr);

        Check("loc-real-catalogs-parse",
            enParsed && jaParsed && enDict != null && jaDict != null && enDict.Count > 0,
            "en=" + enParsed + "(" + (enDict != null ? enDict.Count : 0) + (enErr != null ? " " + enErr : "") + ")" +
            " ja=" + jaParsed + "(" + (jaDict != null ? jaDict.Count : 0) + (jaErr != null ? " " + jaErr : "") + ")");

        if (!enParsed || !jaParsed || enDict == null || jaDict == null) return;

        // 1. Key set 100% parity
        var missingInJa = new List<string>();
        var extraInJa = new List<string>();
        foreach (string k in enDict.Keys)
        {
            if (!jaDict.ContainsKey(k)) missingInJa.Add(k);
        }
        foreach (string k in jaDict.Keys)
        {
            if (!enDict.ContainsKey(k)) extraInJa.Add(k);
        }
        Check("loc-en-ja-key-parity",
            missingInJa.Count == 0 && extraInJa.Count == 0,
            "keys=" + enDict.Count +
            " missingInJa=" + missingInJa.Count + (missingInJa.Count > 0 ? " [" + string.Join(", ", missingInJa.ToArray()) + "]" : "") +
            " extraInJa=" + extraInJa.Count + (extraInJa.Count > 0 ? " [" + string.Join(", ", extraInJa.ToArray()) + "]" : ""));

        // Explicit Clean Cut catalog checks, including keys unused by source callsites.
        string[] retiredKeys =
        {
            "basic.core.allShrink",
            "basic.core.allStretch",
            "adv.solver.shrinkLimit",
            "adv.curves.sliderJointLen",
            "adv.curves.allShrinkScale",
            "adv.curves.allStretchScale",
            "timeline.physAllShrink",
            "timeline.physAllStretch",
            "adv.constraints.allStructShrinkV",
            "adv.constraints.structShrinkV",
            "adv.constraints.allStructStretchV",
            "adv.constraints.structStretchV",
            "adv.constraints.allStructShrinkH",
            "adv.constraints.structShrinkH",
            "adv.constraints.allStructStretchH",
            "adv.constraints.structStretchH",
            "adv.constraints.allShearShrink",
            "adv.constraints.shearShrink",
            "adv.constraints.allShearStretch",
            "adv.constraints.shearStretch",
            "adv.constraints.allBendShrinkV",
            "adv.constraints.bendShrinkV",
            "adv.constraints.allBendStretchV",
            "adv.constraints.bendStretchV",
            "adv.constraints.allBendShrinkH",
            "adv.constraints.bendShrinkH",
            "adv.constraints.allBendStretchH",
            "adv.constraints.bendStretchH",
        };
        string[] xpbdKeys =
        {
            "basic.core.horizontalTension",
            "basic.core.horizontalCompression",
            "basic.core.shearStiffness",
            "adv.constraints.bendingVertical",
            "adv.constraints.bendingHorizontal",
            "adv.constraints.verticalStiffness",
            "adv.curves.horizontalSlack",
            "grab.maxReachScale",
            "grab.spreadHops",
            "timeline.physHorizontalTension",
            "timeline.physHorizontalCompression",
        };
        bool retiredAbsent = true;
        foreach (string key in retiredKeys)
            retiredAbsent &= !enDict.ContainsKey(key) && !jaDict.ContainsKey(key);
        Check("loc-xpbd-retired-keys", retiredKeys.Length == 28 && retiredAbsent, "28 retired keys absent in both catalogs");

        bool xpbdPresent = true;
        foreach (string key in xpbdKeys)
            xpbdPresent &= enDict.TryGetValue(key, out string enValue) && !string.IsNullOrEmpty(enValue.Trim()) &&
                jaDict.TryGetValue(key, out string jaValue) && !string.IsNullOrEmpty(jaValue.Trim());
        Check("loc-xpbd-new-keys", xpbdKeys.Length == 11 && xpbdPresent, "11 XPBD keys present in both catalogs");
        Check("loc-xpbd-updated-labels",
            enDict["adv.constraints.title"] == "Constraints {0}" && jaDict["adv.constraints.title"] == "拘束 {0}" &&
            enDict["adv.constraints.shear"] == "Compute Shear" && jaDict["adv.constraints.shear"] == "斜め拘束計算" &&
            enDict["status.importInvalidSchema"].Contains("v13") && jaDict["status.importInvalidSchema"].Contains("v13") &&
            enDict["status.importInvalidSchema"].Contains("v15") && jaDict["status.importInvalidSchema"].Contains("v15"),
            "Updated constraint and schema labels");

        // 2. Non-empty values & placeholder parity
        var emptyValues = new List<string>();
        var placeholderMismatches = new List<string>();
        var enJapaneseViolations = new List<string>();

        foreach (var kv in enDict)
        {
            string key = kv.Key;
            string enVal = kv.Value;
            if (string.IsNullOrEmpty(enVal) || enVal.Trim().Length == 0)
            {
                emptyValues.Add("en:" + key);
            }
            if (ContainsJapaneseCharacter(enVal))
            {
                enJapaneseViolations.Add(key + "=" + enVal);
            }

            string jaVal;
            if (jaDict.TryGetValue(key, out jaVal))
            {
                if (string.IsNullOrEmpty(jaVal) || jaVal.Trim().Length == 0)
                {
                    emptyValues.Add("ja:" + key);
                }

                string enPh = ExtractPlaceholderSignature(enVal);
                string jaPh = ExtractPlaceholderSignature(jaVal);
                if (!string.Equals(enPh, jaPh, StringComparison.Ordinal))
                {
                    placeholderMismatches.Add(key + "(en:" + enPh + " vs ja:" + jaPh + ")");
                }
            }
        }

        Check("loc-no-empty-values",
            emptyValues.Count == 0,
            emptyValues.Count == 0 ? "0 empty values" : "empty: " + string.Join(", ", emptyValues.ToArray()));

        Check("loc-placeholder-parity",
            placeholderMismatches.Count == 0,
            placeholderMismatches.Count == 0 ? "all placeholders match" : "mismatches: " + string.Join("; ", placeholderMismatches.ToArray()));

        Check("loc-en-zero-japanese-chars",
            enJapaneseViolations.Count == 0,
            enJapaneseViolations.Count == 0 ? "0 Japanese characters in en.json" : "found: " + string.Join("; ", enJapaneseViolations.ToArray()));

        // 3. Specific terminology verification (UpperWaist = 腰上, CalfL/R = すねL/R, curve.root/tip)
        bool termsOk =
            jaDict.ContainsKey("col.part.upperWaist") && jaDict["col.part.upperWaist"] == "腰上" &&
            jaDict.ContainsKey("col.part.calfL") && jaDict["col.part.calfL"] == "すねL" &&
            jaDict.ContainsKey("col.part.calfR") && jaDict["col.part.calfR"] == "すねR" &&
            enDict.ContainsKey("curve.root") && !ContainsJapaneseCharacter(enDict["curve.root"]) &&
            enDict.ContainsKey("curve.tip") && !ContainsJapaneseCharacter(enDict["curve.tip"]);
        Check("loc-required-terminology", termsOk, "UpperWaist=腰上 CalfL/R=すねL/R curve.root/tip OK=" + termsOk);

        // 4. Every Loc.T("key", ...) / Loc.F("key", ...) literal in src/SPCRSkirt.Shared exists in en.json
        string sharedDir = Path.Combine(Path.Combine(repoRoot, "src"), "SPCRSkirt.Shared");
        var missingSourceKeys = new List<string>();
        var locRegex = new Regex(@"\bLoc\.[TF]\s*\(\s*""([^""]+)""", RegexOptions.Compiled);
        var wireRegex = new Regex(@"new\s+LegendEntry\s*\(\s*""([^""]+)""", RegexOptions.Compiled);
        int scannedRefs = 0;

        string[] csFiles = Directory.GetFiles(sharedDir, "*.cs", SearchOption.AllDirectories);
        for (int i = 0; i < csFiles.Length; i++)
        {
            string src = File.ReadAllText(csFiles[i], Encoding.UTF8);
            MatchCollection matches = locRegex.Matches(src);
            for (int m = 0; m < matches.Count; m++)
            {
                scannedRefs++;
                string key = matches[m].Groups[1].Value;
                if (!enDict.ContainsKey(key) && !missingSourceKeys.Contains(key))
                {
                    missingSourceKeys.Add(key);
                }
            }

            MatchCollection wireMatches = wireRegex.Matches(src);
            for (int m = 0; m < wireMatches.Count; m++)
            {
                scannedRefs++;
                string key = wireMatches[m].Groups[1].Value;
                if (!enDict.ContainsKey(key) && !missingSourceKeys.Contains(key))
                {
                    missingSourceKeys.Add(key);
                }
            }
        }

        Check("loc-source-key-coverage",
            scannedRefs > 0 && missingSourceKeys.Count == 0,
            "scannedRefs=" + scannedRefs +
            " missingKeys=" + missingSourceKeys.Count +
            (missingSourceKeys.Count > 0 ? " [" + string.Join(", ", missingSourceKeys.ToArray()) + "]" : ""));
    }

    private static string LocateRepoRootForLocalization()
    {
        string[] starts = { AppDomain.CurrentDomain.BaseDirectory, Directory.GetCurrentDirectory() };
        for (int i = 0; i < starts.Length; i++)
        {
            string dir = starts[i];
            int depth = 0;
            while (!string.IsNullOrEmpty(dir) && depth < 10)
            {
                string candidate = Path.Combine(
                    Path.Combine(Path.Combine(Path.Combine(Path.Combine(dir, "src"), "SPCRSkirt.Shared"), "Localization"), "lang"),
                    "en.json");
                if (File.Exists(candidate))
                {
                    return dir;
                }
                DirectoryInfo parent = Directory.GetParent(dir);
                dir = parent != null ? parent.FullName : null;
                depth++;
            }
        }
        return null;
    }

    private static bool ContainsJapaneseCharacter(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if ((c >= '\u3000' && c <= '\u30FF') || // CJK punctuation, Hiragana, Katakana
                (c >= '\u31F0' && c <= '\u31FF') || // Katakana Phonetic Extensions
                (c >= '\u3400' && c <= '\u4DBF') || // CJK Unified Ideographs Extension A
                (c >= '\u4E00' && c <= '\u9FFF') || // CJK Unified Ideographs
                (c >= '\uFF01' && c <= '\uFF9F'))   // Fullwidth ASCII & Halfwidth Katakana
            {
                return true;
            }
        }
        return false;
    }

    private static string ExtractPlaceholderSignature(string template)
    {
        if (string.IsNullOrEmpty(template)) return string.Empty;
        var set = new HashSet<string>(StringComparer.Ordinal);
        MatchCollection matches = Regex.Matches(template, @"\{(\d+(?:,[^:}]+)?(?::[^}]+)?)\}");
        for (int i = 0; i < matches.Count; i++)
        {
            set.Add(matches[i].Value);
        }
        var sorted = new List<string>(set);
        sorted.Sort(StringComparer.Ordinal);
        return string.Join("|", sorted.ToArray());
    }
}
