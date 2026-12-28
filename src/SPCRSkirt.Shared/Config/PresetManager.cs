using System;
using System.Collections.Generic;
using System.IO;
using System.IO.IsolatedStorage;
using System.Linq;
using BepInEx;
using SPCRSkirt.Compat;

namespace SPCRSkirt.Config
{
    /// <summary>
    /// プリセット XML の一覧・読込・保存・削除を管理するクラス。
    /// 非対応バージョンや破損したファイルは上書きせずに保護する。
    /// </summary>
    public static class PresetManager
    {
        /// <summary>プリセット XML を置くフォルダ（<c>BepInEx/config/SPCRSkirt/Presets</c>）。</summary>
        public static string PresetsDirectory { get; private set; }
        private static readonly List<string> _presetNames = new List<string>();

        private static readonly string[] BuiltInPresetNames =
        {
            "MMDD_PleatedSkirt",
            "MMDD_FlareSkirt",
            "TightSkirt",
            "SoftCloth"
        };

        /// <summary>
        /// 保存フォルダを決め、内蔵プリセットを用意してから一覧を読み込む。
        /// 既存ファイルのうち更新するのは、未変更の v13 初期出力だけである。
        /// </summary>
        public static void Initialize()
        {
            PresetsDirectory = Path.Combine(Path.Combine(Paths.ConfigPath, "SPCRSkirt"), "Presets");
            foreach (string name in BuiltInPresetNames)
                Write(name, BuiltInSkirtPresets.Create(name), WriteMode.Startup);
            RefreshPresets();
        }

        /// <summary>プリセット名の一覧を返す。読み込めないプリセットの名前も含む。</summary>
        public static IList<string> GetPresetNames()
        {
            return _presetNames;
        }

        /// <summary>内蔵プリセットの名前か（前後の空白と大文字・小文字は区別しない）。</summary>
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

        /// <summary>プリセットを削除して一覧を更新する。内蔵プリセットや安全でない名前は拒否する。</summary>
        /// <returns>削除できたら true。</returns>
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

        /// <summary>プリセット 1 件分の読込結果。</summary>
        private sealed class Entry
        {
            /// <summary>読み込んだ設定。失敗時は null。</summary>
            internal SPCRSkirtConfig Config;
            /// <summary>読み込めなかった理由。成功時は null。</summary>
            internal string Reason;
            /// <summary>UI 表示用の短い失敗理由（バージョン番号や状態名）。</summary>
            internal string ShortTag;
        }

        private static readonly Dictionary<string, Entry> Cache = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        /// <summary>一覧の更新やファイルの読込のたびに増える番号。UI が変更を検知するために使う。</summary>
        internal static int Revision { get; private set; }
        /// <summary>直近の書き込み対象の名前。失敗時は理由も含む。既定プリセットの復元後は、スキップした項目の一覧になる。</summary>
        internal static string LastResult { get; private set; }
        /// <summary>直近の書き込みが既存ファイルの置き換えだったか。</summary>
        internal static bool Replaced { get; private set; }

        /// <summary>キャッシュを破棄し、フォルダ内のプリセットをすべて読み直す。</summary>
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

        /// <summary>
        /// プリセットを読み込み、成否にかかわらず結果をキャッシュする。名前が不正な場合はキャッシュしない。
        /// 警告は、失敗理由が前回から変わったときだけ出力する。
        /// </summary>
        /// <param name="name">プリセット名。</param>
        /// <param name="reload">キャッシュを使わず、ファイルを読み直すか。</param>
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

        /// <summary>プリセットを読み込めない理由を返す。問題がなければ null。</summary>
        internal static string Reason(string name) => Read(name).Reason;

        /// <summary>表示名を返す。読み込めない場合は理由を付ける。</summary>
        internal static string Label(string name)
        {
            var issue = Reason(name);
            return issue == null ? name : name + " [" + issue + "]";
        }

        /// <summary>短い表示名を返す。読み込めない場合は、バージョン番号などの短い理由を付ける。</summary>
        internal static string ShortLabel(string name)
        {
            var entry = Read(name);
            if (entry.Reason == null) return name;
            string tag = string.IsNullOrEmpty(entry.ShortTag) ? entry.Reason : entry.ShortTag;
            return name + " [" + tag + "]";
        }

        /// <summary>
        /// キャッシュ済みのプリセットを返す。読み込めない場合は null。
        /// 返すインスタンスは読み取り専用として扱う。ファイルを開き直すのは明示的な読込だけである。
        /// </summary>
        public static SPCRSkirtConfig LoadPreset(string name) => Read(name).Config;
        /// <summary>ファイルを開き直してプリセットを返す。明示的な読込操作で使う。</summary>
        internal static SPCRSkirtConfig Reload(string name) => Read(name, true).Config;

        /// <summary>
        /// グループに適用する物理設定を決める。
        /// 個別設定、プリセット、<paramref name="fallback"/> の順に優先し、プリセットを読み込めない場合も <paramref name="fallback"/> を使う。
        /// </summary>
        internal static SPCRSkirtConfig Resolve(PhysicsGroupConfig group, SPCRSkirtConfig fallback)
        {
            if (group?.CustomPhysics != null) return group.CustomPhysics;
            if (string.IsNullOrEmpty(group?.PresetName)) return fallback;
            return LoadPreset(group.PresetName) ?? fallback;
        }

        /// <summary>
        /// プリセットを書き込む目的。
        /// <c>Startup</c> = 起動時の用意、<c>Save</c> = ユーザーによる保存、<c>Restore</c> = 内蔵プリセットの復元。
        /// </summary>
        private enum WriteMode { Startup, Save, Restore }

        /// <summary>UTF-8 として厳密に復号する。BOM があればそれに従い、不正なバイト列は例外とする。</summary>
        private static string Decode(byte[] bytes)
        {
            using (var reader = new StreamReader(new MemoryStream(bytes), new System.Text.UTF8Encoding(false, true), true))
                return reader.ReadToEnd();
        }

        /// <summary>既存プリセットの内容を読む処理。オフラインテストで KK 固有の例外を再現するときだけ差し替える。</summary>
        internal static Func<string, byte[]> ReadFileBytes = File.ReadAllBytes;

        /// <summary>
        /// 書き込み前の検査に使う既存ファイルの内容を読む。新規作成を許可するのは、ファイルが本当に存在しない場合だけである。
        /// KK（Mono 2.0）の mscorlib は、ファイル不在でも <see cref="FileNotFoundException"/> ではなく
        /// <see cref="IsolatedStorageException"/> を送出するため、パスに何も存在しないことを確認できたときだけ不在として扱う。
        /// </summary>
        /// <returns>ファイルの内容。ファイルが存在しなければ null。実在するファイルを読めない場合は例外をそのまま送出する。</returns>
        private static byte[] ReadExisting(string path)
        {
            try
            {
                return ReadFileBytes(path);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (IsolatedStorageException)
            {
                // 実在するファイルを不在と誤認すると保護対象を上書きし得るため、必ず再送出する。
                if (File.Exists(path) || Directory.Exists(path)) throw;
                return null;
            }
        }

        /// <summary>
        /// 一時ファイルを経由してプリセットを原子的に書き込む。
        /// 新規作成は上書きしない Move で行い、置き換えは呼び出し元が検査した内容と現在のファイルが完全に一致する場合だけ行う。
        /// </summary>
        /// <param name="path">書き込み先のパス。</param>
        /// <param name="observed">呼び出し元が検査した既存の内容。新規作成なら null。</param>
        /// <param name="xml">書き込む XML。</param>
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

        /// <summary>
        /// 既存ファイルを検査してからプリセットを書き込む。現行版として読めないファイルは上書きせず、理由を <see cref="LastResult"/> に残す。
        /// 起動時は、未変更の v13 初期出力だけを更新し、有効な既存ファイルには触れない。
        /// </summary>
        /// <returns>書き込めた場合、または起動時に有効な既存ファイルを維持した場合は true。</returns>
        private static bool Write(string name, SPCRSkirtConfig config, WriteMode mode)
        {
            LastResult = name;
            try
            {
                Directory.CreateDirectory(PresetsDirectory);
                string path = Path.Combine(PresetsDirectory, name + ".xml");
                byte[] observed = ReadExisting(path);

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

        /// <summary>
        /// 設定の物理項目だけをグループ用プリセットとして保存し、一覧を更新する。キャラ共通の値は既定値で書き出す。
        /// 名前が安全でない場合や、既存ファイルが保護対象の場合は失敗する。
        /// </summary>
        public static bool SavePreset(string presetName, SPCRSkirtConfig config)
        {
            Replaced = false;
            LastResult = presetName;
            if (!IsSafePresetName(presetName, out string name) || config == null) return false;
            bool saved = Write(name, config.CreatePhysicsPreset(), WriteMode.Save);
            RefreshPresets();
            return saved;
        }

        /// <summary>内蔵プリセットを既定値へ戻す。非対応・破損などで復元できないファイルはスキップし、<see cref="LastResult"/> に列挙する。</summary>
        /// <returns>すべて復元できたら true。</returns>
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
