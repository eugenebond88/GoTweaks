using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;
using XboxGamingBar.Data;

namespace XboxGamingBar
{
    /// <summary>
    /// Quick tab tile "FSR Upgrade" for the AMD driver's FSR override, which gives games the driver's own FSR 4.
    /// </summary>
    public sealed partial class GamingWidget
    {
        // The tile's place and controller shortcut are saved under this id, so it keeps the tile's first name.
        private const string FsrTileId = "FsrOverride";

        private readonly WidgetProperty<bool> amdFsrOverrideSupported;
        private readonly WidgetProperty<bool> amdFsrOverrideEnabled;

        // A game only notices the change when it starts, so say so for a moment.
        private static readonly TimeSpan FsrHintTime = TimeSpan.FromSeconds(4);
        private DispatcherTimer fsrHintTimer;

        private void ToggleFsrOverride()
        {
            if (amdFsrOverrideSupported?.Value != true) return;

            bool newValue = !amdFsrOverrideEnabled.Value;
            Logger.Info($"FSR override toggled to {newValue}");
            if (runningGame?.Value.IsValid() == true)
            {
                if (fsrHintTimer == null)
                {
                    fsrHintTimer = new DispatcherTimer { Interval = FsrHintTime };
                    fsrHintTimer.Tick += (s, e) =>
                    {
                        fsrHintTimer.Stop();
                        UpdateQuickSettingsTileStates();
                    };
                }
                fsrHintTimer.Stop();
                fsrHintTimer.Start();
            }
            amdFsrOverrideEnabled.SetValue(newValue);
        }

        private void UpdateFsrTile(SolidColorBrush accentForeground, SolidColorBrush offForeground)
        {
            if (!qsTileMap.TryGetValue(FsrTileId, out var tile) || tile.TileButton == null) return;

            bool enabled = amdFsrOverrideEnabled?.Value ?? false;
            bool hint = fsrHintTimer?.IsEnabled == true;
            // The bar below it shows on or off meanwhile.
            tile.StateText.Text = hint ? "Restart game" : (enabled ? "On" : "Off");
            tile.StateText.Foreground = hint ? tileSeverityYellowBrush : (enabled ? accentForeground : offForeground);
            SetTileAccentBar(tile, enabled);
            tile.TileButton.Background = enabled ? tileOnBrush : tileOffBrush;
        }
    }
}
