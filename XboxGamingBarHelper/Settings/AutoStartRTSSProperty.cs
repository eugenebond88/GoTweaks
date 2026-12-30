using Shared.Enums;
using XboxGamingBarHelper.Core;

namespace XboxGamingBarHelper.Settings
{
    /// <summary>
    /// Whether GoTweaks starts RTSS when it needs it, and closes it again.
    /// </summary>
    internal class AutoStartRTSSProperty : HelperProperty<bool, SettingsManager>
    {
        private const string SavedValue = "AutoStartRTSS";

        public AutoStartRTSSProperty(SettingsManager inManager) : base(!LocalSettingsHelper.TryGetValue(SavedValue, out bool saved) || saved, null, Function.Settings_AutoStartRTSS, inManager)
        {
        }

        protected override void NotifyPropertyChanged(string propertyName = "")
        {
            base.NotifyPropertyChanged(propertyName);

            LocalSettingsHelper.SetValue(SavedValue, Value);
            Logger.Info($"Auto Start RTSS changed to {Value}");
        }
    }
}
