using Shared.Enums;
using XboxGamingBarHelper.Core;

namespace XboxGamingBarHelper.Systems
{
    /// <summary>
    /// Volume in percent of the device Windows plays sound on, VolumeControl.NoDevice if there is
    /// none. Not stored: Windows keeps it.
    /// </summary>
    internal class SystemVolumeProperty : HelperProperty<int, SystemManager>
    {
        private readonly VolumeControl control;

        public SystemVolumeProperty(VolumeControl control, SystemManager inManager)
            : base(VolumeControl.NoDevice, null, Function.SystemVolume, inManager)
        {
            this.control = control;
            control.VolumeChanged += volume =>
            {
                // Already set in Windows, only the widget has to know.
                SetValueSilent(volume);
                SyncToRemote();
            };
        }

        protected override void NotifyPropertyChanged(string propertyName = "")
        {
            base.NotifyPropertyChanged(propertyName);
            control.SetVolume(Value);
        }
    }

    /// <summary>Whether that device is muted.</summary>
    internal class SystemVolumeMutedProperty : HelperProperty<bool, SystemManager>
    {
        private readonly VolumeControl control;

        public SystemVolumeMutedProperty(VolumeControl control, SystemManager inManager)
            : base(false, null, Function.SystemVolumeMuted, inManager)
        {
            this.control = control;
            control.MutedChanged += muted =>
            {
                SetValueSilent(muted);
                SyncToRemote();
            };
        }

        protected override void NotifyPropertyChanged(string propertyName = "")
        {
            base.NotifyPropertyChanged(propertyName);
            control.SetMuted(Value);
        }
    }
}
