using System;
using System.ComponentModel;
using System.Threading.Tasks;
using Windows.UI.Core;
using Windows.UI.Xaml;
using XboxGamingBar.Data;

namespace XboxGamingBar
{
    /// <summary>
    /// Full power while an external graphics card is connected. The helper does the work, see
    /// EgpuFullPower there. While it is on, the controls for CPU boost, EPP, TDP, power mode and
    /// AutoTDP show the helper's values, and they are left out when a profile is saved or loaded.
    /// </summary>
    public sealed partial class GamingWidget
    {
        private readonly WidgetToggleProperty egpuFullPower;
        private readonly WidgetProperty<bool> egpuFullPowerActive;

        private async void EgpuFullPowerActive_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            // At once, because the new values follow right behind.
            if (egpuFullPowerActive.Value) App.EgpuFullPowerActive = true;
            if (isInitialSync) return; // comes at the end of the sync
            try
            {
                await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => { _ = UpdateEgpuFullPowerAsync(); });
            }
            catch (Exception ex)
            {
                Logger.Error($"Error updating full power with eGPU: {ex.Message}");
            }
        }

        /// <summary>Call after each sync, and when full power went on or off. UI thread only.</summary>
        private async Task UpdateEgpuFullPowerAsync()
        {
            try
            {
                if (isUnloading) return;
                bool active = egpuFullPowerActive.Value;
                bool wasActive = App.EgpuFullPowerActive;
                App.EgpuFullPowerActive = active;
                if (wasActive && !active) LoadProfileSettings(currentProfileName, keepDisplay: true);
                UpdateActiveProfileIndicator();
                if (wasActive != active) RefreshSetupGuidePower();

                if (active)
                {
                    // The controls can still send old values. The helper ignores them until now
                    // and answers with the ones in use.
                    await Task.Delay(500);
                    if (egpuFullPowerActive.Value) SendEgpuFullPowerNoticed(true);
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"Error updating full power with eGPU: {ex.Message}");
            }
        }

        private async void SendEgpuFullPowerNoticed(bool noticed)
        {
            try
            {
                if (!App.IsConnected) return;
                await App.SendMessageAsync(new Windows.Foundation.Collections.ValueSet
                {
                    { "Command", (int)Shared.Enums.Command.Set },
                    { "Function", (int)Shared.Enums.Function.EgpuFullPowerActive },
                    { "Content", noticed },
                });
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to confirm full power with eGPU: {ex.Message}");
            }
        }

        private void UpdateEgpuFullPowerVisibility()
        {
            EgpuFullPowerPanel.Visibility = IsEgpuPluggedIn ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
