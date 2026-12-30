using Shared.Enums;
using XboxGamingBarHelper.Core;
using XboxGamingBarHelper.Settings;

namespace XboxGamingBarHelper.RTSS
{
    internal class OSDConfigProperty : HelperProperty<string, RTSSManager>
    {
        public OSDConfigProperty(RTSSManager inManager) : base("", null, Function.OSDConfig, inManager)
        {
        }

        public override bool SetValue(object newValue, long updatedTime = 0)
        {
            var result = base.SetValue(newValue, updatedTime);
            if (result && manager != null && newValue is string configString)
            {
                manager.ParseOSDConfig(configString);
                Save(configString);
            }
            return result;
        }

        /// <summary>
        /// The widget sends its settings only once it opens. Until then, after a reboot, the
        /// overlay uses the ones it had last.
        /// </summary>
        public static string LoadSaved()
        {
            return LocalSettingsHelper.TryGetValue(OldUserSettings.OverlayConfig, out string config) ? config ?? "" : "";
        }

        private static void Save(string configString)
        {
            LocalSettingsHelper.SetValue(OldUserSettings.OverlayConfig, configString);
        }
    }
}
