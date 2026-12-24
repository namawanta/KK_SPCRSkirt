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
    /// <summary>
    /// 設定 XML の読み取り可否を分類した結果。
    /// <c>Ok</c> = 読み取り可能、<c>Empty</c> = 空、<c>UnsupportedLegacy</c> = 現行より古い版、<c>UnsupportedFuture</c> = 現行より新しい版、
    /// <c>DuplicateOrInvalidVersion</c> = SchemaVersion の欠落・重複・不正値、<c>Malformed</c> = XML または根要素が不正。
    /// </summary>
    public enum XmlReadStatus
    {
        Ok, Empty, UnsupportedLegacy, UnsupportedFuture, DuplicateOrInvalidVersion, Malformed
    }

    /// <summary>
    /// 設定の変更を起こしたユーザー操作の種別。保護中データの上書きを許可する根拠として使う。
    /// <c>None</c> = 明示操作なし、<c>Enable</c> = 有効化、<c>Edit</c> = 編集、<c>ImportXml</c> = XML 取り込み、<c>LoadPreset</c> = プリセット読込。
    /// </summary>
    internal enum ManualAction { None, Enable, Edit, ImportXml, LoadPreset }

    /// <summary>非対応・破損した保存データを無断で消去・上書きしないための保護ロジック。</summary>
    internal static class SkirtPersistenceGuard
    {
        /// <summary>設定 XML を格納する拡張データのキー。</summary>
        internal const string ConfigKey = "ConfigXml";
        /// <summary>キャラごとのシーン設定を格納する拡張データのキー。</summary>
        internal const string SceneKey = "SceneCharConfigs";
        /// <summary>適用できなかったシーン入力を原形のまま退避するアーカイブのキー。</summary>
        internal const string ArchiveKey = "QuarantinedScenePayloads";

        /// <summary>外部リソースを解決しない設定で XML を読み込む（先頭の BOM は除去する）。</summary>
        private static XmlDocument ReadDocument(string xml)
        {
            var doc = new XmlDocument { XmlResolver = null };
            // DTD は既定で禁止されている。
            var settings = new XmlReaderSettings { XmlResolver = null }; // DTD prohibited by default.
            using (var reader = XmlReader.Create(new StringReader(xml.TrimStart('\uFEFF')), settings))
                doc.Load(reader);
            return doc;
        }

        /// <summary>
        /// 設定 XML を解析し、根要素と SchemaVersion から読み取り可否を分類する。
        /// <c>CustomPhysics</c> 要素は SchemaVersion を持つ場合だけ、根と同じ基準で検査する（子の版省略は許容）。
        /// </summary>
        /// <param name="document">解析できた XML 文書。XML として読めなければ null。</param>
        /// <param name="version">最後に検査した SchemaVersion（未検出・解析不能は 0）。</param>
        /// <param name="detail">失敗箇所または例外メッセージ。成功時と空入力時は空文字。</param>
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

        /// <summary>
        /// 内蔵プリセットの v13 初期出力から変更されていない XML かを判定する。
        /// 期待値は 4b81fad の CreateBuiltInPreset -&gt; SavePreset が出力した <c>DocumentElement.OuterXml</c> の SHA-256。
        /// 未知・重複フィールドや読み捨てられるグループの変更も検出できるよう、デシリアライズ前の内容をハッシュ化する。
        /// </summary>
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

        /// <summary>2 つのバイト列の内容が一致するか（null 同士は一致とみなす）。</summary>
        internal static bool SameBytes(byte[] a, byte[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>
        /// デシリアライズ後の値を、辞書・リストの入れ子まで再帰的に比較する。
        /// シリアライザが ID を黙って落としたり入れ子の値を変えたりしても、再エンコード結果のバイト比較だけでは検出できない場合があるため併用する。
        /// </summary>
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

        /// <summary>ユーザーの明示操作による変更か。</summary>
        internal static bool Explicit(ManualAction action)
        {
            return action == ManualAction.Enable || action == ManualAction.Edit ||
                   action == ManualAction.ImportXml || action == ManualAction.LoadPreset;
        }

        /// <summary>
        /// 保護中データの上書きを許可する、保存先ごとの短命な許可証。
        /// 生バイト列も照合に含め、文字列以外の値や未知フィールドの変化も検出する。
        /// </summary>
        internal sealed class Permit
        {
            private readonly object _owner;
            private readonly int _generation, _version;
            private readonly object _value;
            private readonly byte[] _raw;
            private readonly ManualAction _action;

            /// <summary>許可を発行した時点の保存先・世代・操作・版・値・生バイト列を記録する。</summary>
            internal Permit(object owner, int generation, ManualAction action, int version, object value, byte[] raw)
            {
                _owner = owner;
                _generation = generation;
                _action = action;
                _version = version;
                _value = value;
                _raw = (byte[])raw?.Clone();
            }

            /// <summary>
            /// 発行時から保存先の状態が変わっておらず、明示操作による許可として有効か。
            /// 値は文字列なら内容、それ以外なら型の一致で照合する。
            /// </summary>
            internal bool Allows(object owner, int generation, int version, object value, byte[] raw)
            {
                return Explicit(_action) && ReferenceEquals(owner, _owner) && generation == _generation &&
                    version == _version && SameBytes(_raw, raw) &&
                    (_value is string ? Equals(_value, value) : _value?.GetType() == value?.GetType());
            }
        }

        /// <summary>拡張データの ConfigXml を検査する。</summary>
        /// <returns>現行版として読み取れれば null、それ以外は保護すべき理由。</returns>
        internal static string Inspect(Dictionary<string, object> data, out object value)
        {
            value = null;
            if (data == null) return "Unknown PluginData";
            if (!data.TryGetValue(ConfigKey, out value)) return "Missing ConfigXml";
            if (!(value is string xml)) return "Non-string ConfigXml";
            return SPCRSkirtConfig.TryParseXml(xml, out _, out var status, out _, out _) ? null : status.ToString();
        }

        /// <summary>配列の指定要素を返す。配列が null、または範囲外なら null を返す。</summary>
        internal static T Slot<T>(T[] slots, int index) where T : class
        {
            return slots != null && index >= 0 && index < slots.Length ? slots[index] : null;
        }

        /// <summary>衣装状態の世代を管理し、衣装の切り替えをまたいだ古い変更の反映を防ぐ。</summary>
        internal sealed class Outfit
        {
            /// <summary>現在の衣装世代。</summary>
            internal int Generation { get; private set; }

            /// <summary>衣装の変化を記録し、世代を進める。</summary>
            internal void Change() { Generation++; }
            /// <summary>衣装の保存データから設定を読み直すべきか。状態維持の指定時とシーン復元中は読み直さない。</summary>
            internal static bool ReloadDisplay(bool maintainState, bool restoringScene)
                => !maintainState && !restoringScene;

            /// <summary>保留した変更を反映してよいか。世代が変わらず、設定オブジェクトも採取時と同じ参照の場合だけ true。</summary>
            internal bool CanFlush(int generation, object captured, object current)
                => Generation == generation && current != null && ReferenceEquals(captured, current);
        }

        /// <summary>参照同一性による比較子。</summary>
        private sealed class Identity : IEqualityComparer<object>
        {
            /// <summary>同じ参照か。</summary>
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            /// <summary>参照に基づくハッシュ値を返す。</summary>
            public int GetHashCode(object value) => RuntimeHelpers.GetHashCode(value);
        }

        /// <summary>
        /// 値を再帰的に複製し、元データの変更から切り離す。
        /// MessagePack は入れ子の辞書・リストを object キーの辞書と object[] として返すため、汎用の辞書・リストとして扱う。
        /// </summary>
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

        /// <summary>拡張データの辞書を、値の複製を含めてコピーする（null は空の辞書になる）。</summary>
        private static Dictionary<string, object> CopyData(Dictionary<string, object> source)
        {
            var result = new Dictionary<string, object>();
            if (source != null)
                foreach (var pair in source) result.Add(pair.Key, Snapshot(pair.Value));
            return result;
        }

        /// <summary>整数型のキーを 0 以上の int へ変換する。文字列は数字だけでも対象外とする。</summary>
        private static bool Integer(object key, out int id)
        {
            id = -1;
            if (!(key is int || key is byte || key is short || key is sbyte || key is ushort ||
                  key is uint || key is long || key is ulong)) return false;
            try { id = Convert.ToInt32(key); return id >= 0; }
            catch (OverflowException) { return false; }
        }

        private const string Format = "spcr.skirt.scene.archive";
        /// <summary>アーカイブ行のキーが記録された型名と整合するか。</summary>
        private static bool ValidKey(string type, object value)
        {
            if (value?.GetType().FullName == type) return true;
            // 小さい整数は、次回の MessagePack 読込時に Byte としてボックス化されることがある。
            return type == typeof(int).FullName && Integer(value, out _);
        }

        /// <summary>
        /// 既存の値が、このプラグインのアーカイブ形式（format 1）として正しい構造か。
        /// 不正な場合、呼び出し側はその値を変更せず別のキーへ退避する。
        /// </summary>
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

        /// <summary>
        /// シーン保存データの読込・保護・退避・保存を管理する。
        /// 適用できなかった設定は、キャラに対応付くものは原値のまま保護し、対応付かないものはアーカイブへ退避する。
        /// </summary>
        internal sealed class Scene
        {
            /// <summary>適用できず保護中の元データ。</summary>
            private sealed class Original
            {
                /// <summary>読み込んだ原値。</summary>
                internal object Value;
                /// <summary>読込元データの版。</summary>
                internal int Version;
                /// <summary>上書きの許可証（未許可は null）。</summary>
                internal Permit Release;
            }

            private readonly Dictionary<object, Original> _protected = new Dictionary<object, Original>(new Identity());
            private Dictionary<string, object> _outer = new Dictionary<string, object>();
            private int _generation;
            /// <summary>保護中のキャラ設定数。</summary>
            internal int ProtectedCount => _protected.Count;
            /// <summary>アーカイブへ退避した入力の累計数（<see cref="Clear"/> で 0 に戻る）。</summary>
            internal int ArchivedInputs { get; private set; }
            /// <summary>シーン拡張データの版。</summary>
            internal int Version { get; private set; } = 1;
            /// <summary>シーン読込で拡張データを受け取ったか（インポートは含まない）。</summary>
            internal bool HasInput { get; private set; }

            /// <summary>全状態を初期化して世代を進め、発行済みの許可証を無効にする。</summary>
            internal void Clear()
            {
                _generation++;
                ArchivedInputs = 0;
                _protected.Clear();
                _outer.Clear();
                Version = 1;
                HasInput = false;
            }

            /// <summary>
            /// 退避レコードをアーカイブへ追記する。
            /// 既存キーの値が正しいアーカイブ形式でなければ変更せず、番号付きの次のキーを使う。
            /// </summary>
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

            /// <summary>
            /// シーンの拡張データを読み込み、適用できない入力を保護または退避する。
            /// 通常の読込は <see cref="Clear"/> の後に始まる。インポートは、旧 ID が一致していても別の入力として扱う。
            /// </summary>
            /// <param name="mapping">保存時の ID から読込後の ID への対応表。</param>
            /// <param name="resolve">保存時の ID から対象キャラを取得する処理。</param>
            /// <param name="apply">設定をキャラへ適用する処理。適用できなければ false を返す。</param>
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
                    // OCI を検索する前に、すべての別名の変換先を確認する。変換先が衝突した場合は、
                    // 一方の XML が現行版でも、どちらが正しいかを安全に選べない。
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
                        // 文字列キーは、10 進数の文字列であっても数値の OCI ID の別名とはみなさない。
                        object owner = Integer(entry.Key, out int old) && mapping.TryGetValue(old, out int dest) &&
                            !collisions.Contains(dest) ? resolve(old) : null;
                        bool unmatched = owner == null || _protected.ContainsKey(owner);
                        // インポートの記録は、ID 変換前の未変更 XML も含む自己完結した入力とする。
                        // 退避した行を apply へ渡すことはない。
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

            /// <summary>明示操作があった場合に、保護中データの上書きを許可する。</summary>
            internal void Authorize(object owner, ManualAction action)
            {
                if (Explicit(action) && _protected.TryGetValue(owner, out var original))
                    original.Release = new Permit(owner, _generation, action, original.Version, original.Value, null);
            }

            /// <summary>対象の保護データを破棄する。</summary>
            internal void Delete(object owner) => _protected.Remove(owner);

            /// <summary>保護中データを複製先へ引き継ぐ（許可証は引き継がない）。</summary>
            /// <returns>複製元に保護中データがあれば true。</returns>
            internal bool Copy(object source, object destination)
            {
                if (!_protected.TryGetValue(source, out var original)) return false;
                _protected[destination] = new Original { Version = original.Version, Value = Snapshot(original.Value) };
                return true;
            }

            /// <summary>
            /// 保存用の拡張データを組み立てて書き込み、保護状態を更新する。
            /// 保護中のキャラは、変更があり有効な許可証を持つ場合だけ新しい XML に置き換え、それ以外は原値を維持する。
            /// </summary>
            /// <param name="live">保存対象の ID とキャラの対応。</param>
            /// <param name="candidates">保存する設定 XML がある ID とその内容。</param>
            /// <param name="write">版と拡張データを受け取る書き込み処理。例外時は保護状態を更新しない。</param>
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
