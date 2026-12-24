using System;
using System.Collections.Generic;
using System.Reflection;
using ExtensibleSaveFormat;
using HarmonyLib;
using static SPCRSkirt.Config.SkirtPersistenceGuard;
using SaveMap = System.Collections.Generic.Dictionary<string, ExtensibleSaveFormat.PluginData>;

namespace SPCRSkirt.Config
{
    /// <summary>
    /// 衣装の ExtData へ設定を原子的に保存するクラス。
    /// インスタンスは 1 回の UI 操作の間だけ使う短命なスナップショットで、衣装をキーとするキャッシュには保持しない。
    /// </summary>
    internal sealed class ClothesPersistence
    {
        private static MethodInfo _serialize, _deserialize;
        private readonly ChaFileClothes _a, _b;
        private readonly Permit _permitA, _permitB;
        private bool _used;

        /// <summary>
        /// 編集時点の保存先 2 件の状態を記録し、それぞれの上書き許可証を発行する。
        /// 2 件が同じ衣装なら 1 件として扱う。
        /// </summary>
        internal ClothesPersistence(ChaFileClothes a, ChaFileClothes b, int generation, ManualAction action, string id)
        {
            _a = a;
            _b = ReferenceEquals(a, b) ? null : b;
            _permitA = Observe(_a, generation, action, id);
            _permitB = Observe(_b, generation, action, id);
        }

        /// <summary>ExtendedSave が衣装に付加した生バイト列を取得する。プロパティが見つからなければ例外を投げる。</summary>
        private static byte[] Raw(ChaFileClothes target)
        {
            var property = Traverse.Create(target).Property(ExtendedSave.ExtendedSaveDataPropertyName);
            if (!property.PropertyExists()) throw new InvalidOperationException("ExtendedSaveData inaccessible");
            return (byte[])property.GetValue();
        }

        /// <summary>
        /// 保存先の現在の状態を読み取り、上書き許可証を発行する。
        /// 明示操作でない場合、対象の拡張データがない場合、読み取りに失敗した場合は null を返す。
        /// </summary>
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

        /// <summary>
        /// 設定 XML を衣装へ保存する。保存先が 2 件あり、別々の衣装なら両方へ書き込む。
        /// 上書き許可は 1 回限りで、使用済みの場合や単独保存の場合は無効として扱う。
        /// </summary>
        /// <param name="a">1 件目の保存先。</param>
        /// <param name="b">2 件目の保存先。単独保存では使わない。</param>
        /// <param name="single">1 件目だけに保存するか。</param>
        /// <param name="id">拡張データの ID。</param>
        /// <param name="xml">保存する設定 XML。null なら既存データの検査だけを行い、書き込まない。</param>
        /// <param name="generation">現在の衣装の世代番号。許可証の照合に使う。</param>
        /// <param name="edit">編集時に発行した上書き許可。不要なら null。</param>
        /// <param name="report">保存先のラベルと問題の内容を受け取る通知先。成功時の内容は null。</param>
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

        /// <summary>拡張データ全体を ExtendedSave の非公開メソッドで MessagePack へ変換する。空の結果は例外とする。</summary>
        private static byte[] Encode(SaveMap values)
        {
            if (_serialize == null)
                _serialize = AccessTools.Method(typeof(ExtendedSave), "MessagePackSerialize", null, new[] { typeof(SaveMap) });
            if (_serialize == null) throw new MissingMethodException("ExtendedSave.MessagePackSerialize");
            var bytes = (byte[])_serialize.Invoke(null, new object[] { values });
            if (bytes == null || bytes.Length == 0) throw new InvalidOperationException("Empty MessagePack");
            return bytes;
        }

        /// <summary>
        /// 読み戻した拡張データが、保存しようとした内容と完全に一致するか検証する。
        /// 自分の設定だけでなく、他プラグインのデータが変わっていないことも確認する。不一致なら例外を投げる。
        /// </summary>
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

        /// <summary>
        /// 保存先 1 件へ設定を書き込む。非対応・破損した既存データは、有効な上書き許可がない限り維持する。
        /// 書き込み前に変換結果を検証し、保存先が途中で変わっていないことも確認する。書き込み後は読み戻して再検証する。
        /// </summary>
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

                // Extensions.SetExtendedData に再読込させず、書き込む予定のバイト列を直接検証する。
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
