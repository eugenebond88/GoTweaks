using Microsoft.Gaming.XboxGameBar;
using Microsoft.Gaming.XboxGameBar.Input;
using Microsoft.UI.Xaml.Controls;
using NLog;
using Shared.Data;
using Shared.Utilities;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Data.Json;
using Windows.Foundation;
using Windows.Foundation.Metadata;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;
using Windows.System.Power;
using Windows.Storage;
using Windows.System;
using Windows.UI.Xaml.Input;
using System.Runtime.InteropServices;
using Windows.UI;
using XboxGamingBar.Data;
using XboxGamingBar.Event;
using XboxGamingBar.IPC;
using XboxGamingBar.QuickSettings;
using Shared.Enums;

namespace XboxGamingBar
{
    public sealed partial class GamingWidget
    {

        private void StickyTDPToggle_Toggled(object sender, RoutedEventArgs e)
        {
            // Skip during initialization - don't capture TDP or start timer until profile loads
            if (isLoadingStickyTDPSettings) return;
            // Skip during mode changes - don't save forced-off state
            if (isUpdatingTDPMode) return;

            Logger.Info($"StickyTDPToggle toggled to: {StickyTDPToggle.IsOn}");

            // Save setting to LocalSettings
            var settings = ApplicationData.Current.LocalSettings;
            settings.Values["StickyTDPEnabled"] = StickyTDPToggle.IsOn;

            if (StickyTDPToggle.IsOn) StartStickyTDPTimer();
            else StopStickyTDPTimer();

            // Trigger profile save if SaveStickyTDP is enabled
            SettingChanged(sender, e);
        }

        private void StickyTDPIntervalSlider_ValueChanged(object sender, Windows.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (StickyTDPIntervalSlider == null) return;
            if (isLoadingStickyTDPSettings) return;

            stickyTDPCheckIntervalSeconds = (int)Math.Round(e.NewValue);
            Logger.Info($"Sticky TDP check interval changed to: {stickyTDPCheckIntervalSeconds}s");

            // Save setting to LocalSettings
            var settings = ApplicationData.Current.LocalSettings;
            settings.Values["StickyTDPInterval"] = stickyTDPCheckIntervalSeconds;

            // Update the value display
            if (StickyTDPIntervalValue != null)
            {
                StickyTDPIntervalValue.Text = $"{stickyTDPCheckIntervalSeconds}s";
            }

            // Restart timer with new interval if it's running
            if (StickyTDPToggle?.IsOn == true)
            {
                StopStickyTDPTimer();
                StartStickyTDPTimer();
            }

            // Trigger profile save if SaveStickyTDP is enabled
            SettingChanged(sender, e);
        }

        private void StartStickyTDPTimer()
        {
            if (stickyTDPTimer == null)
            {
                stickyTDPTimer = new DispatcherTimer();
                stickyTDPTimer.Tick += StickyTDPTimer_Tick;
            }

            stickyTDPTimer.Interval = TimeSpan.FromSeconds(stickyTDPCheckIntervalSeconds);
            stickyTDPTimer.Start();
            Logger.Info($"Sticky TDP timer started with {stickyTDPCheckIntervalSeconds}s interval");
        }

        private void StopStickyTDPTimer()
        {
            if (stickyTDPTimer != null)
            {
                stickyTDPTimer.Stop();
                Logger.Info("Sticky TDP timer stopped");
            }
        }

        /// <summary>
        /// Whether Sticky TDP is on. It is unless the user turned it off. The switch on the page
        /// doesn't tell, because it is off while a mode other than Custom is used.
        /// </summary>
        private bool IsStickyTDPWanted()
        {
            if (SaveStickyTDP) return GetProfile(currentProfileName)?.StickyTDPEnabled != false;
            return !(ApplicationData.Current.LocalSettings.Values.TryGetValue("StickyTDPEnabled", out object saved) && saved is false);
        }

        /// <summary>
        /// Sets the limit again at every check. Lenovo's firmware can't be asked whether it still
        /// uses it: it always answers with its own defaults, whatever was set.
        /// </summary>
        private async void StickyTDPTimer_Tick(object sender, object e)
        {
            try
            {
                // Only Custom mode has a limit of its own. The helper ignores the request while AutoTDP sets it.
                if (!App.IsConnected || legionPerformanceMode?.Value != 255 || defaultGameProfileEnabled?.Value == true) return;

                await App.SendMessageAsync(new Windows.Foundation.Collections.ValueSet { { "ReapplyTDP", true } });
            }
            catch (Exception ex)
            {
                Logger.Error($"Error in Sticky TDP timer: {ex.Message}");
            }
        }

    }
}
