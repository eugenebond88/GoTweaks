using System;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Foundation.Collections;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;

namespace XboxGamingBar
{
    public sealed partial class GamingWidget
    {
        // Historical key name retained — meaning flipped from "Install on
        // start" (auto-install the downloaded msixbundle) to "Check on
        // start" (allow the helper's startup probe to run at all) so the
        // stored preference carries over without a migration.
        private const string GoTweaksCheckOnStartKey = "GoTweaksUpdate_UpdateOnStart";
        private const string GoTweaksHideBannerKey   = "GoTweaksUpdate_HideBanner";

        // Set while SyncUpdatePreferenceCheckboxesFromLocalSettings programmatically
        // assigns IsChecked on the five update-preference checkboxes (GoTweaks +
        // Lenovo driver updates). Their Checked/Unchecked handlers early-return
        // when this is true so the init-time restore doesn't write back to
        // LocalSettings or pipe a redundant Set*OnStart message to the helper.
        // Starts as true: the page's own defaults must not overwrite the saved values either.
        private bool _isLoadingUpdatePreferenceCheckboxes = true;

        /// <summary>
        /// Restores the five update-preference checkboxes (two GoTweaks self-update
        /// + three Lenovo driver-update) from LocalSettings during widget init.
        /// The push-driven sync paths (UpdateDriverUpdatesTile, RenderDriverUpdateResult) only run when the helper actually delivers a
        /// result, so without this call the XAML defaults win on every cold start
        /// where no update is available — making toggles look unsaved even though
        /// LocalSettings holds the correct value.
        /// </summary>
        private void SyncUpdatePreferenceCheckboxesFromLocalSettings()
        {
            _isLoadingUpdatePreferenceCheckboxes = true;
            try
            {
                if (GoTweaksUpdateOnStartCheckbox != null)
                    GoTweaksUpdateOnStartCheckbox.IsOn = GoTweaksCheckOnStart;
                if (GoTweaksHideBannerCheckbox != null)
                    GoTweaksHideBannerCheckbox.IsOn = GoTweaksHideBanner;
                if (DriverUpdatesUpdateOnStartCheckbox != null)
                    DriverUpdatesUpdateOnStartCheckbox.IsChecked = DriverUpdatesCheckOnStart;
                if (DriverUpdatesHideBannerCheckbox != null)
                    DriverUpdatesHideBannerCheckbox.IsChecked = DriverUpdatesHideBanner;
                if (DriverUpdatesShowUtilitiesCheckbox != null)
                    DriverUpdatesShowUtilitiesCheckbox.IsChecked = DriverUpdatesShowUtilities;
            }
            finally
            {
                _isLoadingUpdatePreferenceCheckboxes = false;
            }
        }

        private bool GoTweaksCheckOnStart
        {
            // Default true: users who haven't opted out expect the banner
            // to appear on launch when an update exists.
            get => GetBoolSetting(GoTweaksCheckOnStartKey, true);
            set => SetBoolSetting(GoTweaksCheckOnStartKey, value);
        }
        private bool GoTweaksHideBanner
        {
            get => GetBoolSetting(GoTweaksHideBannerKey, false);
            set => SetBoolSetting(GoTweaksHideBannerKey, value);
        }

        private async void GoTweaksUpdateOnStartCheckbox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isLoadingUpdatePreferenceCheckboxes) return;
            if (GoTweaksUpdateOnStartCheckbox == null) return;
            bool on = GoTweaksUpdateOnStartCheckbox.IsOn;
            GoTweaksCheckOnStart = on;
            // Forward to helper so its next startup honours the toggle. Mirrors
            // the DriverCheckOnStart path; helper persists it via
            // LocalSettingsHelper and reads synchronously before scheduling
            // its GitHub probe.
            try
            {
                if (App.IsConnected)
                {
                    var req = new ValueSet();
                    req.Add("SetGoTweaksCheckOnStart", on);
                    await App.SendMessageAsync(req);
                }
            }
            catch (Exception ex) { Logger.Warn($"SetGoTweaksCheckOnStart forward failed: {ex.Message}"); }
        }

        private void GoTweaksHideBannerCheckbox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isLoadingUpdatePreferenceCheckboxes) return;
            if (GoTweaksHideBannerCheckbox == null) return;
            GoTweaksHideBanner = GoTweaksHideBannerCheckbox.IsOn;
            if (GoTweaksHideBanner) QuickGoTweaksUpdateTile.Visibility = Visibility.Collapsed;
            else _ = CheckGoTweaksUpdateAsync(userAsked: false);
        }

        private async void CheckForUpdateButton_Click(object sender, RoutedEventArgs e)
        {
            CheckForUpdateButton.IsEnabled = false;
            CheckForUpdateButton.Content = "Checking...";
            UpdateStatusText.Visibility = Visibility.Collapsed;
            await Task.Delay(500); // The answer can come so fast that pressing again seems to do nothing.
            await CheckGoTweaksUpdateAsync(userAsked: true);
            (UpdateButton.Visibility == Visibility.Visible ? (FrameworkElement)UpdateButton : UpdateStatusText).StartBringIntoView();
            CheckForUpdateButton.Content = "Check for Update";
            CheckForUpdateButton.IsEnabled = true;
        }

        private async void UpdateButton_Click(object sender, RoutedEventArgs e)
        {
            await InstallGoTweaksUpdateAsync();
        }

        private async void QuickGoTweaksUpdateTile_Click(object sender, RoutedEventArgs e)
        {
            await InstallGoTweaksUpdateAsync();
        }

        /// <summary>
        /// Asks the helper for an update. It answers from its last check if that was recent,
        /// unless the user asked. Only then a result without an update is shown.
        /// </summary>
        private async Task CheckGoTweaksUpdateAsync(bool userAsked)
        {
            string result = null;
            try
            {
                var request = new ValueSet { { "CheckGoTweaksUpdate", true } };
                if (userAsked) request.Add("ForceRefresh", true);
                // The helper itself waits up to 10 seconds for GitHub.
                var response = App.IsConnected ? await App.PipeClient.SendRequestAsync(request, 20000) : null;
                if (response != null && response.TryGetValue("GoTweaksUpdate", out object value)) result = value as string;
            }
            catch (Exception ex)
            {
                Logger.Warn($"CheckGoTweaksUpdateAsync failed: {ex.Message}");
            }

            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (result != null) ShowGoTweaksUpdate(result, userAsked);
                else if (userAsked) ShowUpdateStatus("The helper isn't answering. Try again in a moment.", Colors.Orange);
            });
        }

        /// <summary>
        /// The helper pushes the result of its check at start and the progress of an install.
        /// </summary>
        internal async void HandleGoTweaksUpdatePush(string payload)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => ShowGoTweaksUpdate(payload, userAsked: false));
        }

        /// <summary>
        /// Shows an update in the Quick tab's banner and next to the button on the System tab.
        /// </summary>
        private void ShowGoTweaksUpdate(string payload, bool userAsked)
        {
            if (!JsonObject.TryParse(payload, out var root)) return;

            bool available = root.GetNamedBoolean("isUpdateAvailable", false);
            QuickGoTweaksUpdateTile.Visibility = available && !GoTweaksHideBanner ? Visibility.Visible : Visibility.Collapsed;
            UpdateButton.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
            string current = JsonString(root, "currentVersion");

            if (!available)
            {
                if (!userAsked) return;
                if (root.GetNamedBoolean("checkFailed", false))
                    ShowUpdateStatus("Couldn't check for updates. Is this device online?", Colors.Orange);
                else
                    ShowUpdateStatus($"You're up to date! ({current})", Color.FromArgb(255, 160, 160, 160));
                return;
            }

            string latest = JsonString(root, "latestVersion");
            string state = JsonString(root, "state");
            string error = JsonString(root, "error");
            string progress = state == "downloading" ? "Downloading\u2026"
                : state == "installing" ? "Installing\u2026 GoTweaks closes and opens again."
                : null;

            QuickGoTweaksTitleText.Text = $"GoTweaks {latest} available";
            QuickGoTweaksSubtitleText.Text = progress ?? (error != "" ? $"{error} Tap to try again." : "Tap to install");
            UpdateButton.IsEnabled = progress == null;
            string details = progress ?? error;
            ShowUpdateStatus($"New version available: {latest}\nCurrent: {current}" + (details != "" ? "\n" + details : ""),
                error != "" ? Colors.Orange : Color.FromArgb(255, 0x6C, 0xCB, 0x5F));
        }

        private void ShowUpdateStatus(string text, Color color)
        {
            UpdateStatusText.Text = text;
            UpdateStatusText.Foreground = new SolidColorBrush(color);
            UpdateStatusText.Visibility = Visibility.Visible;
        }

        /// <summary>
        /// Tells the helper to install the update it found. It ignores this while it is already
        /// doing so, and reports its progress to <see cref="HandleGoTweaksUpdatePush"/>.
        /// </summary>
        private async Task InstallGoTweaksUpdateAsync()
        {
            var request = new ValueSet { { "InstallGoTweaksUpdate", true } };
            if (await App.SendMessageAsync(request) == null)
            {
                Logger.Warn("InstallGoTweaksUpdate: no answer from the helper");
                QuickGoTweaksSubtitleText.Text = "The helper isn't answering. Tap to try again.";
                ShowUpdateStatus("The helper isn't answering. Try again in a moment.", Colors.Orange);
            }
        }

        private static string JsonString(JsonObject obj, string key)
        {
            if (obj.TryGetValue(key, out var v) && v.ValueType == JsonValueType.String)
                return v.GetString();
            return "";
        }
    }
}
