using BepInEx.Configuration;

namespace SPCRSkirt.Localization
{
    /// <summary>
    /// BepInEx の ConfigurationManager（F1 メニュー）がリフレクションで認識するタグオブジェクト。
    /// <c>ConfigurationManager.SettingEntryBase</c> のプロパティ名と一致する public インスタンスフィールドでなければならない。
    /// </summary>
    internal sealed class ConfigurationManagerAttributes
    {
        /// <summary>設定項目を表示するカテゴリ名。</summary>
        public string Category;
        /// <summary>設定項目の表示名。</summary>
        public string DispName;
        /// <summary>カテゴリ内の表示順。null なら指定なし。</summary>
        public int? Order;
    }

    /// <summary>
    /// <c>[UI] Language</c> 用の動的な <see cref="AcceptableValueBase"/>。
    /// その時点で利用できる言語の選択肢を ConfigurationManager のコンボボックスへ公開する。
    /// ホットリロードで新しく追加された外部言語コードを、範囲外として丸めることはない。
    /// </summary>
    internal sealed class DynamicLanguageAcceptableValues : AcceptableValueBase
    {
        /// <summary>文字列型の設定値として初期化する。</summary>
        public DynamicLanguageAcceptableValues()
            : base(typeof(string))
        {
        }

        /// <summary>現在選択できる言語コードの一覧。ConfigurationManager がコンボボックスの選択肢として読む。</summary>
        public string[] AcceptableValues
        {
            get { return SpcrLocalization.GetConfigChoices(); }
        }

        /// <summary>言語コードを正規化して返す。一覧にないコードもそのまま残し、空または無効な値だけ自動選択へ戻す。</summary>
        public override object Clamp(object value)
        {
            return SpcrLocalizationCore.NormalizeConfiguredLanguage(value as string);
        }

        /// <summary>文字列であれば有効とみなす。一覧にない言語コードも拒否しない。</summary>
        public override bool IsValid(object value)
        {
            return value is string;
        }

        /// <summary>設定ファイルに書き出す選択肢の説明文を返す。</summary>
        public override string ToDescriptionString()
        {
            return "# Acceptable values: " + string.Join(", ", AcceptableValues);
        }
    }
}
