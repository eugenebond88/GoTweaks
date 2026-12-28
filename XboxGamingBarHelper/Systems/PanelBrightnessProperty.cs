using System;
using System.Management;
using Shared.Data;
using Shared.Enums;
using XboxGamingBarHelper.Core;

namespace XboxGamingBarHelper.Systems
{
    // Built-in display (panel) brightness, 0-100 %. Applies live to the OS via the WMI brightness
    // path (BrightnessManager -> WmiSetBrightness). Seeded from the real current brightness at
    // startup so the widget slider reflects reality on BatchGet. Not persisted here — panel
    // brightness is OS-owned state, we just read/write it. Quick-tab slider (#50), can be hidden
    // under the Quick tab's Customize.
    internal class PanelBrightnessProperty : HelperProperty<int, SystemManager>, IHardwareApplyResult
    {
        public bool LastApplySucceeded { get; private set; } = true;
        public string LastApplyFailureReason { get; private set; }

        private ManagementEventWatcher changes;
        private DateTime lastSet;

        public PanelBrightnessProperty(SystemManager inManager)
            : base(SeedBrightness(), null, Function.PanelBrightness, inManager)
        {
            SetValueSilent(Value); // stamps it, so a widget that outlived the last helper takes it
            Logger.Info($"PanelBrightness seeded from hardware: {Value}%");
            FollowChanges();
        }

        /// <summary>Keeps the slider right when the brightness is changed in Windows or by its own sensor.</summary>
        private void FollowChanges()
        {
            try
            {
                changes = new ManagementEventWatcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessEvent");
                changes.EventArrived += (sender, e) =>
                {
                    // Our own changes come back too, late enough to pull the slider back during a drag.
                    if ((DateTime.UtcNow - lastSet).TotalSeconds < 1.5) return;
                    int brightness = Convert.ToInt32(e.NewEvent["Brightness"]);
                    if (brightness == Value) return;
                    SetValueSilent(brightness); // already set in Windows, only the widget has to know
                    SyncToRemote();
                };
                changes.Start();
            }
            catch (Exception ex)
            {
                Logger.Warn($"Can't follow brightness changes: {ex.Message}");
            }
        }

        private static int SeedBrightness()
        {
            int b = BrightnessManager.GetBrightness();
            return b < 0 ? 0 : (b > 100 ? 100 : b);
        }

        protected override void NotifyPropertyChanged(string propertyName = "")
        {
            base.NotifyPropertyChanged(propertyName);
            // Apply to the built-in panel. When the change came from the widget slider,
            // SuppressRemoteSync stops the echo but the hardware apply still runs.
            lastSet = DateTime.UtcNow;
            LastApplySucceeded = BrightnessManager.SetBrightness(Value);
            LastApplyFailureReason = LastApplySucceeded ? null : "Panel brightness could not be applied.";
        }
    }
}
