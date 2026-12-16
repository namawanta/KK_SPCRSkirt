using BepInEx.Configuration;

namespace SPCRSkirt.Localization
{
    /// <summary>
    /// Reflection-recognized tag object for BepInEx ConfigurationManager (F1 menu).
    /// Must use public instance fields matching ConfigurationManager.SettingEntryBase property names.
    /// </summary>
    internal sealed class ConfigurationManagerAttributes
    {
        public string Category;
        public string DispName;
        public int? Order;
    }

    /// <summary>
    /// Dynamic AcceptableValueBase for [UI] Language.
    /// Exposes live available language choices to ConfigurationManager's ComboBox while never clamping
    /// away newly hot-reloaded external language codes.
    /// </summary>
    internal sealed class DynamicLanguageAcceptableValues : AcceptableValueBase
    {
        public DynamicLanguageAcceptableValues()
            : base(typeof(string))
        {
        }

        public string[] AcceptableValues
        {
            get { return SpcrLocalization.GetConfigChoices(); }
        }

        public override object Clamp(object value)
        {
            return SpcrLocalizationCore.NormalizeConfiguredLanguage(value as string);
        }

        public override bool IsValid(object value)
        {
            return value is string;
        }

        public override string ToDescriptionString()
        {
            return "# Acceptable values: " + string.Join(", ", AcceptableValues);
        }
    }
}
