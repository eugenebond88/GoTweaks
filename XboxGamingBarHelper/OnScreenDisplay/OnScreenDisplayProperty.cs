using Shared.Data;
using Shared.Enums;
using XboxGamingBarHelper.Core;
using XboxGamingBarHelper.Settings;

namespace XboxGamingBarHelper.OnScreenDisplay
{
    internal class OnScreenDisplayProperty : HelperProperty<int, OnScreenDisplayManager>
    {
        public OnScreenDisplayProperty(int inValue, IProperty inParentProperty, OnScreenDisplayManager inManager) : base(LoadSavedLevel(inValue), inParentProperty, Function.OSD, inManager)
        {
            // Apply the loaded level to the manager
            manager?.SetLevel(Value);
            Logger.Info($"OSD level initialized to {Value} (loaded from settings)");
        }

        private static int LoadSavedLevel(int defaultValue)
        {
            if (LocalSettingsHelper.TryGetValue(OldUserSettings.OverlayLevel, out int savedLevel) && savedLevel >= 0 && savedLevel <= 3)
            {
                Logger.Info($"Loaded OSD level {savedLevel} from settings");
                return savedLevel;
            }
            return defaultValue;
        }

        private void SaveLevel(int level)
        {
            LocalSettingsHelper.SetValue(OldUserSettings.OverlayLevel, level);
            Logger.Debug($"Saved OSD level {level} to settings");
        }

        protected override void NotifyPropertyChanged(string propertyName = "")
        {
            base.NotifyPropertyChanged(propertyName);

            manager?.SetLevel(Value);
            SaveLevel(Value);
        }

        public virtual void ChangeManager(OnScreenDisplayManager inManager)
        {
            if (inManager == null)
            {
                Logger.Warn($"Can't change On-Screen Display's manager to null.");
                return;
            }

            if (inManager == manager)
            {
                Logger.Warn($"On-Screen Display's manager is already the same instance.");
                return;
            }

            // Before changing manager, set the previous manager's level to 0 to clean the old OSD.
            manager.SetLevel(0);
            manager.IsInUsed = false;
            manager = inManager;
            manager.SetLevel(Value);
            manager.IsInUsed = true;
        }
    }
}
