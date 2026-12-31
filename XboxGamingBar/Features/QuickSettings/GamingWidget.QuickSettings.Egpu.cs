using Microsoft.Gaming.XboxGameBar;
using System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using XboxGamingBar.Data;

namespace XboxGamingBar
{
    /// <summary>
    /// Quick tab tile that ejects or reconnects an external graphics card. It is only there
    /// while the card is plugged in. The helper reports the state and does the work.
    /// </summary>
    public sealed partial class GamingWidget
    {
        private const string EgpuTileId = "Egpu";

        // "state|card name|notice|maker" from the helper, empty when no card is plugged in.
        private readonly WidgetProperty<string> egpuState;

        // Ejecting can crash a running game, so it takes a second press within this time.
        private static readonly TimeSpan EgpuConfirmTime = TimeSpan.FromSeconds(4);
        private DispatcherTimer egpuConfirmTimer;
        private bool egpuTileShown; // as of the last RebuildQuickSettingsTiles

        private bool IsEgpuPluggedIn => !string.IsNullOrEmpty(egpuState?.Value);

        private string GetEgpuStatePart(int index)
        {
            var parts = (egpuState?.Value ?? "").Split('|');
            return index < parts.Length ? parts[index] : "";
        }

        private async void EgpuState_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                try
                {
                    if (GetEgpuStatePart(0) != "Connected") egpuConfirmTimer?.Stop();
                    UpdateEgpuFullPowerVisibility();
                    UpdateAmdCards();
                    if (!quickSettingsInitialized) return;

                    if (egpuTileShown != IsEgpuPluggedIn)
                    {
                        RebuildQuickSettingsTiles();
                        BuildSortableGrid();
                    }
                    UpdateQuickSettingsTileStates();
                }
                catch (Exception ex)
                {
                    Logger.Error($"Error updating the eGPU tile: {ex.Message}");
                }
            });
        }

        private void HandleEgpuTile()
        {
            switch (GetEgpuStatePart(0))
            {
                case "Ejected":
                    SendEgpuAction("connect");
                    break;

                case "Connected":
                    if (egpuConfirmTimer?.IsEnabled == true)
                    {
                        egpuConfirmTimer.Stop();
                        SendEgpuAction("eject");
                        break;
                    }
                    if (egpuConfirmTimer == null)
                    {
                        egpuConfirmTimer = new DispatcherTimer { Interval = EgpuConfirmTime };
                        egpuConfirmTimer.Tick += (s, e) =>
                        {
                            egpuConfirmTimer.Stop();
                            UpdateQuickSettingsTileStates();
                        };
                    }
                    egpuConfirmTimer.Start();
                    break;
            }
        }

        private async void SendEgpuAction(string action)
        {
            try
            {
                if (!App.IsConnected)
                {
                    Logger.Warn($"Cannot {action} the eGPU - helper not connected");
                    return;
                }
                Logger.Info($"eGPU {action} requested");
                // The helper closes Game Bar first, see EgpuManager.CloseGameBar.
                bool gameBarOpen = !appIsInBackground && widget?.GameBarDisplayMode == XboxGameBarDisplayMode.Foreground;
                await App.SendMessageAsync(new Windows.Foundation.Collections.ValueSet
                {
                    { "EgpuAction", action },
                    { "GameBarOpen", gameBarOpen },
                });
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to {action} the eGPU: {ex.Message}");
            }
        }

        private void UpdateEgpuTile(SolidColorBrush accentForeground, SolidColorBrush offForeground)
        {
            if (!qsTileMap.TryGetValue(EgpuTileId, out var tile) || tile.TileButton == null) return;

            string state = GetEgpuStatePart(0);
            string notice = GetEgpuStatePart(2);
            bool connected = state == "Connected";
            bool confirming = connected && egpuConfirmTimer?.IsEnabled == true;

            string text;
            if (confirming) text = "Eject? Tap again";
            else if (notice.Length > 0) text = notice;
            else if (state == "Ejecting" || state == "Connecting") text = state + "...";
            else text = state;

            tile.StateText.Text = text;
            tile.StateText.Foreground = confirming || notice.Length > 0 ? tileSeverityYellowBrush
                : (connected ? accentForeground : offForeground);
            SetTileAccentBar(tile, connected);
            tile.TileButton.Background = connected ? tileOnBrush : tileOffBrush;
        }
    }
}
