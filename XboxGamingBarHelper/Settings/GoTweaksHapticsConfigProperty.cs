using Shared.Enums;
using XboxGamingBarHelper.Core;

namespace XboxGamingBarHelper.Settings
{
    /// <summary>
    /// Single delimited string holding the GoTweaks Haptics config. Format:
    ///   "&lt;masterOn0/1&gt;|face:&lt;on&gt;,&lt;intensity0-100&gt;|front:&lt;on&gt;,&lt;i&gt;|back:&lt;on&gt;,&lt;i&gt;|trigger:&lt;on&gt;,&lt;i&gt;"
    /// Parsed by GoTweaksHapticManager wiring in Program startup.
    /// </summary>
    internal class GoTweaksHapticsConfigProperty : HelperProperty<string, SettingsManager>
    {
        // On by default, for every button at full intensity.
        public const string Default = "1|" + DefaultButtons;
        private const string DefaultButtons = "face:1,100|front:1,100|back:1,100|trigger:1,100|rel:0|pulse:10";
        private const string SettingsKey = "GoTweaksHapticsConfig";

        // It was off by default while it clicked in every app, and the widget saved that by itself.
        // Such a value is no choice of the user's, so it is replaced once.
        private const string OldDefault = "0|" + DefaultButtons;
        private const string OldDefaultReplacedKey = "GoTweaksHapticsOldDefaultReplaced";

        public GoTweaksHapticsConfigProperty(SettingsManager inManager)
            : base(LoadFromSettings(), null, Function.GoTweaksHapticsConfig, inManager)
        {
            Logger.Info($"GoTweaksHapticsConfig loaded: {Value}");
        }

        private static string LoadFromSettings()
        {
            bool hasValue = LocalSettingsHelper.TryGetValue<string>(SettingsKey, out var value) && !string.IsNullOrEmpty(value);
            if (!LocalSettingsHelper.TryGetValue<bool>(OldDefaultReplacedKey, out var isReplaced) || !isReplaced)
            {
                if (value == OldDefault)
                {
                    value = Default;
                    LocalSettingsHelper.SetValue(SettingsKey, value);
                }
                LocalSettingsHelper.SetValue(OldDefaultReplacedKey, true);
            }
            return hasValue ? value : Default;
        }

        private void SaveToSettings()
        {
            LocalSettingsHelper.SetValue(SettingsKey, Value ?? Default);
        }

        protected override void NotifyPropertyChanged(string propertyName = "")
        {
            base.NotifyPropertyChanged(propertyName);
            Logger.Info($"GoTweaksHapticsConfig changed: {Value}");
            SaveToSettings();
        }
    }
}
