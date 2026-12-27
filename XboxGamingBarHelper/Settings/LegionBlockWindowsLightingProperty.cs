using Shared.Enums;
using XboxGamingBarHelper.Core;

namespace XboxGamingBarHelper.Settings
{
    /// <summary>
    /// True = keep Windows Dynamic Lighting off the Legion controllers' stick lights.
    /// Off by default because it changes a Windows setting. Enforced by
    /// LegionManager.ReapplyUserLighting (see Services.WindowsDynamicLighting).
    /// </summary>
    internal class LegionBlockWindowsLightingProperty : HelperProperty<bool, SettingsManager>
    {
        private const string SettingsKey = "LegionBlockWindowsLighting";

        public LegionBlockWindowsLightingProperty(SettingsManager inManager)
            : base(LoadFromSettings(), null, Function.LegionBlockWindowsLighting, inManager)
        {
            Logger.Info($"LegionBlockWindowsLighting loaded: {Value}");
        }

        private static bool LoadFromSettings()
        {
            return LocalSettingsHelper.TryGetValue<bool>(SettingsKey, out var value) && value;
        }

        protected override void NotifyPropertyChanged(string propertyName = "")
        {
            // Save before the base class raises PropertyChanged, which acts on the new value.
            LocalSettingsHelper.SetValue(SettingsKey, Value);
            Logger.Info($"LegionBlockWindowsLighting changed: {Value}");
            base.NotifyPropertyChanged(propertyName);
        }
    }
}
