using Shared.Enums;
using XboxGamingBarHelper.Core;
using XboxGamingBarHelper.Services;

namespace XboxGamingBarHelper.Settings
{
    /// <summary>
    /// True = GoTweaks is the first widget in Game Bar (see GameBarFirstPlace). Off by default,
    /// because the place is meant for the widget of the device's maker.
    /// </summary>
    internal class GameBarFirstPlaceProperty : HelperProperty<bool, SettingsManager>
    {
        private const string SettingsKey = "GameBarFirstPlace";

        public GameBarFirstPlaceProperty(SettingsManager inManager)
            : base(LocalSettingsHelper.TryGetValue<bool>(SettingsKey, out var on) && on, null, Function.GameBarFirstPlace, inManager)
        {
        }

        public void Apply()
        {
            if (GameBarFirstPlace.Apply(Value)) GameBarRestart.WhenClosed();
        }

        protected override void NotifyPropertyChanged(string propertyName = "")
        {
            LocalSettingsHelper.SetValue(SettingsKey, Value);
            Logger.Info($"First place in Game Bar switched {(Value ? "on" : "off")}");
            Apply();
            base.NotifyPropertyChanged(propertyName);
        }
    }
}
