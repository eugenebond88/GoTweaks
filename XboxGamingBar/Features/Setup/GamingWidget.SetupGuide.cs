using Microsoft.Gaming.XboxGameBar;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace XboxGamingBar
{
    public sealed partial class GamingWidget
    {
        // The setup guide: takes a new user through the key settings, one question per page. It
        // runs in the Setup tab, because a controller's focus only works inside the tabs. Opens
        // by itself on a new install and can be started again on the System tab.
        //
        // SetupGuide decides which pages there are. Here they are filled and applied, by setting
        // the controls that the other tabs have for the same settings.

        private const string SetupGuideSetting = "SetupGuide";         // the guide in progress, see SetupGuide.Save
        private const string SetupGuideLeftSetting = "SetupGuideLeft"; // the user went to another tab meanwhile
        private const string SetupGuideDoneSetting = "SetupGuideDone"; // finished or declined

        // As reported for Legion Space's service
        private const int LegionSpaceStartsManually = 0;
        private const int LegionSpaceStartsWithWindows = 1;
        private const int LegionSpaceNotInstalled = 2;

        // By the number of the action, see SetupGuide
        private static readonly string[] SetupGuideActionNames =
        {
            "Nothing", "Guide (Xbox button)", "Keyboard shortcut", "Run command",
            "Open GoTweaks", "Desktop Controls", "Touch keyboard", "Controller emulation",
        };

        private SetupGuide setupGuide; // null when there is none in progress
        private bool setupGuideOpen;   // the tab shows it, which has to wait for the first sync
        private bool setupGuideDone;
        private int legionSpaceStatus = LegionSpaceNotInstalled;

        /// <summary>Call at startup, once it is known whether this is a new install.</summary>
        private void LoadSetupGuide()
        {
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                setupGuideDone = values[SetupGuideDoneSetting] is bool done && done;
                setupGuide = SetupGuide.Load(values[SetupGuideSetting] as string);
                if (setupGuide == null && isCleanInstall && !setupGuideDone)
                {
                    setupGuide = new SetupGuide(firstRun: true);
                    SaveSetupGuide(); // now, because the next start is no new install any more
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to load the setup guide: {ex.Message}");
            }
        }

        private void SaveSetupGuide()
        {
            ApplicationData.Current.LocalSettings.Values[SetupGuideSetting] = setupGuide.Save();
        }

        /// <summary>
        /// Call when the tab changes. A guide that was left stays in its tab, but doesn't come to
        /// the front again at the next start.
        /// </summary>
        private void RememberSetupGuideTab(string tag)
        {
            if (!setupGuideOpen) return;
            ApplicationData.Current.LocalSettings.Values[SetupGuideLeftSetting] = tag != SetupTabTag;
            // The setting of this page can have been changed on another tab. Next must not undo it.
            if (tag == SetupTabTag) ShowSetupGuidePage();
        }

        /// <summary>Opens the guide if it is due, or where it was left. Call after each sync.</summary>
        private async Task ContinueSetupGuideAsync()
        {
            // The first sync also stores the profiles. It would overwrite what is chosen here.
            if (setupGuide == null || setupGuideOpen || isCleanInstall) return;
            bool left = ApplicationData.Current.LocalSettings.Values[SetupGuideLeftSetting] is bool value && value;
            await OpenSetupGuideAsync(toFront: !left);
        }

        private async void StartSetupGuideButton_Click(object sender, RoutedEventArgs e)
        {
            if (!App.IsConnected) return; // the banner tells that
            if (setupGuide == null) setupGuide = new SetupGuide(firstRun: false);
            await OpenSetupGuideAsync(toFront: true);
        }

        private async Task OpenSetupGuideAsync(bool toFront)
        {
            try
            {
                Logger.Info($"Setup guide: opening ({setupGuide.Save()})");
                legionSpaceStatus = await GetDAServiceStatusAsync() ?? LegionSpaceNotInstalled;
                if (isUnloading || setupGuide == null) return;

                setupGuideOpen = true;
                SetNavTabDeviceAvailability(SetupTabTag, true);
                ShowSetupGuidePage();
                if (!toFront) return;
                if (SetupNavItem.IsChecked != true)
                {
                    // The tab's button keeps the focus until the page is there. Without it, a
                    // controller couldn't move.
                    SetupNavItem.Focus(FocusState.Keyboard);
                    ArmUserNavIntent(SetupTabTag);
                    SetupNavItem.IsChecked = true;
                }
                await Dispatcher.RunAsync(CoreDispatcherPriority.Low, FocusSetupGuideNext);
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to open the setup guide: {ex.Message}");
            }
        }

        /// <summary>
        /// Puts a controller on Next. When the widget has just started, the page has no layout yet
        /// and refuses the focus, so this tries again as long as the focus stays on the tab's button.
        /// </summary>
        private async void FocusSetupGuideNext()
        {
            const int tries = 20;
            try
            {
                for (int i = 1; i <= tries; i++)
                {
                    if (!setupGuideOpen || SetupNavItem.IsChecked != true) return;
                    if (i > 1 && FocusManager.GetFocusedElement() != SetupNavItem) return;
                    if (SetupGuideNextButton.Focus(FocusState.Keyboard))
                    {
                        Logger.Info($"Setup guide: focus on Next at try {i}");
                        return;
                    }
                    await Task.Delay(50);
                }
                Logger.Warn("Setup guide: Next refused the focus");
            }
            catch (Exception ex)
            {
                Logger.Warn($"Setup guide: no focus on Next: {ex.Message}");
            }
        }

        private void CloseSetupGuide(bool done)
        {
            Logger.Info($"Setup guide: {(done ? "done" : "cancelled")}");
            var values = ApplicationData.Current.LocalSettings.Values;
            values.Remove(SetupGuideSetting);
            values.Remove(SetupGuideLeftSetting);
            if (done)
            {
                setupGuideDone = true;
                values[SetupGuideDoneSetting] = true;
            }
            setupGuide = null;
            setupGuideOpen = false;

            if (QuickNavItem.Visibility == Visibility.Visible)
            {
                QuickNavItem.Focus(SetupGuideNextButton.FocusState == FocusState.Pointer ? FocusState.Programmatic : FocusState.Keyboard);
                ArmUserNavIntent(QuickNavItem.Tag as string);
                QuickNavItem.IsChecked = true;
            }
            UpdateSetupTabStatus(); // hides the tab
        }

        private SetupGuideDevice GetSetupGuideDevice()
        {
            return new SetupGuideDevice
            {
                ProgramsMissing = usbipInstalled?.Value != true || rtssInstalled?.Value != true || pawnIOInstalled?.Value != true,
                HasLegionSpace = legionSpaceStatus != LegionSpaceNotInstalled,
                IsLegion = legionGoDetected?.Value == true,
                OffersFsrUpgrade = amdFsrOverrideSupported?.Value == true,
                HasOverlay = rtssInstalled?.Value == true,
            };
        }

        private void SetupGuideNextButton_Click(object sender, RoutedEventArgs e)
        {
            if (setupGuide == null) return;
            try
            {
                if (setupGuide.Page == SetupGuidePage.Finished)
                {
                    CloseSetupGuide(done: true);
                    return;
                }
                if (!App.IsConnected)
                {
                    ShowSetupGuideNote("GoTweaks isn't connected to its helper right now. Please try again in a moment.");
                    return;
                }

                ApplySetupGuidePage();
                Logger.Info($"Setup guide: {setupGuide.Page} applied");
                setupGuide.Next(skip: false);
                ShowSetupGuidePage();
            }
            catch (Exception ex)
            {
                Logger.Error($"Setup guide: {setupGuide?.Page} failed: {ex.Message}");
            }
        }

        private void SetupGuideSkipButton_Click(object sender, RoutedEventArgs e)
        {
            if (setupGuide == null) return;
            if (setupGuide.Page == SetupGuidePage.Welcome)
            {
                CloseSetupGuide(done: setupGuide.FirstRun);
                return;
            }
            setupGuide.Next(skip: true);
            ShowSetupGuidePage();
        }

        private void SetupGuideBackButton_Click(object sender, RoutedEventArgs e)
        {
            if (setupGuide == null) return;
            setupGuide.Back();
            ShowSetupGuidePage();
        }

        /// <summary>Fills the current page and shows it.</summary>
        private void ShowSetupGuidePage()
        {
            try
            {
                ShowSetupGuidePageCore();
            }
            catch (Exception ex)
            {
                // Called from events, where an error would close the widget.
                Logger.Error($"Setup guide: failed to show {setupGuide?.Page}: {ex.Message}");
            }
        }

        private void ShowSetupGuidePageCore()
        {
            setupGuide.Device = GetSetupGuideDevice();
            SaveSetupGuide();
            FillSetupGuidePage();

            var page = setupGuide.Page;
            bool isWelcome = page == SetupGuidePage.Welcome;
            SetupGuideNextButton.Content = isWelcome ? "Start" : page == SetupGuidePage.Finished ? "Done" : "Next";
            SetupGuideSkipButton.Content = !isWelcome ? "Skip" : setupGuide.FirstRun ? "No thanks" : "Cancel";

            // Before a button with the focus disappears. Otherwise nothing would have it.
            var focused = FocusManager.GetFocusedElement() as Button;
            if ((focused == SetupGuideSkipButton && !setupGuide.CanSkip) || (focused == SetupGuideBackButton && !setupGuide.CanGoBack))
            {
                SetupGuideNextButton.Focus(focused.FocusState);
            }
            SetupGuideSkipButton.Visibility = setupGuide.CanSkip ? Visibility.Visible : Visibility.Collapsed;
            SetupGuideBackButton.Visibility = setupGuide.CanGoBack ? Visibility.Visible : Visibility.Collapsed;

            SetupGuideLegionSpacePanel.Visibility = page == SetupGuidePage.LegionSpace ? Visibility.Visible : Visibility.Collapsed;
            SetupGuideButtonsPanel.Visibility = page == SetupGuidePage.LegionButtons ? Visibility.Visible : Visibility.Collapsed;
            SetupGuidePowerLimitPanel.Visibility = page == SetupGuidePage.PowerLimit ? Visibility.Visible : Visibility.Collapsed;
            SetupGuidePowerModePanel.Visibility = page == SetupGuidePage.PowerMode ? Visibility.Visible : Visibility.Collapsed;
            SetupGuideFsrPanel.Visibility = page == SetupGuidePage.FsrUpgrade ? Visibility.Visible : Visibility.Collapsed;
            SetupGuideOverlayPanel.Visibility = page == SetupGuidePage.Overlay ? Visibility.Visible : Visibility.Collapsed;
            SetupGuideChargePanel.Visibility = page == SetupGuidePage.ChargeLimit ? Visibility.Visible : Visibility.Collapsed;
            SetupGuideSummaryPanel.Visibility = page == SetupGuidePage.Finished ? Visibility.Visible : Visibility.Collapsed;
            UpdateSetupGuideStatus();

            SetupScrollViewer.ChangeView(null, 0, null, disableAnimation: true);
        }

        /// <summary>
        /// Shows the guide or the tools in the tab, and what can change while a page is open.
        /// </summary>
        private void UpdateSetupGuideStatus()
        {
            var guideVisibility = setupGuideOpen ? Visibility.Visible : Visibility.Collapsed;
            SetupGuideHeader.Visibility = guideVisibility;
            SetupGuideNavigation.Visibility = guideVisibility;
            SetupToolsHeader.Visibility = setupGuideOpen ? Visibility.Collapsed : Visibility.Visible;
            SetupToolRows.Visibility = !setupGuideOpen || setupGuide.Page == SetupGuidePage.Programs ? Visibility.Visible : Visibility.Collapsed;
            UpdateSetupGuideMoves();
            if (!setupGuideOpen)
            {
                SetupGuideSummaryPanel.Visibility = Visibility.Collapsed;
                SetupGuideHint.Visibility = Visibility.Collapsed;
                SetupGuideNote.Visibility = Visibility.Collapsed;
                return;
            }

            setupGuide.Device = GetSetupGuideDevice();
            SetupGuideCounter.Text = setupGuide.Step > 0 ? $"{setupGuide.Step} of {setupGuide.StepCount}" : "";
            ShowSetupGuideNote(GetSetupGuideNote());
        }

        /// <summary>
        /// Sets where a controller goes with up and down. By itself it goes from a setting to Back
        /// instead of Next, and from Back it skips settings. Call when a page or one of its
        /// controls appears or disappears.
        /// </summary>
        private void UpdateSetupGuideMoves()
        {
            var installButtons = new Control[] { SetupInstallUsbipButton, SetupInstallHidHideButton, SetupInstallRtssButton, SetupInstallPawnIOButton };
            foreach (var button in installButtons)
            {
                // They are also used without the guide
                button.XYFocusUp = null;
                button.XYFocusDown = null;
            }
            if (!setupGuideOpen) return;

            Control[] all;
            switch (setupGuide.Page)
            {
                case SetupGuidePage.Programs: all = installButtons; break;
                case SetupGuidePage.LegionSpace: all = new Control[] { SetupGuideLegionSpaceToggle }; break;
                case SetupGuidePage.LegionButtons: all = new Control[] { SetupGuideLegionLComboBox, SetupGuideLegionRComboBox }; break;
                case SetupGuidePage.PowerLimit:
                    all = SetupGuideTdpPanel.Visibility == Visibility.Visible
                        ? new Control[] { SetupGuideTdpModeComboBox, SetupGuideTdpSlider }
                        : new Control[] { SetupGuideTdpModeComboBox };
                    break;
                case SetupGuidePage.PowerMode: all = new Control[] { SetupGuidePowerModeComboBox }; break;
                case SetupGuidePage.FsrUpgrade: all = new Control[] { SetupGuideFsrToggle }; break;
                case SetupGuidePage.Overlay: all = new Control[] { SetupGuideOverlayComboBox, SetupGuideOverlayStyleComboBox }; break;
                case SetupGuidePage.ChargeLimit: all = new Control[] { SetupGuideChargeToggle }; break;
                default: all = new Control[0]; break;
            }

            var controls = all.Where(control => control.Visibility == Visibility.Visible).ToList();
            for (int i = 0; i < controls.Count; i++)
            {
                controls[i].XYFocusUp = i > 0 ? controls[i - 1] : null; // from the first one to the tabs
                controls[i].XYFocusDown = i < controls.Count - 1 ? controls[i + 1] : SetupGuideNextButton;
            }
            var last = controls.LastOrDefault();
            SetupGuideNextButton.XYFocusUp = last;
            SetupGuideSkipButton.XYFocusUp = last;
            SetupGuideBackButton.XYFocusUp = last;

            // The tab's button remembers where down goes, which can be gone now
            if (SetupNavItem.FocusState != FocusState.Unfocused) SetPillXYFocusDown(SetupNavItem);
        }

        /// <summary>Full power for the eGPU went on or off, which changes where these pages save to.</summary>
        private void RefreshSetupGuidePower()
        {
            if (setupGuideOpen && (setupGuide.Page == SetupGuidePage.PowerLimit || setupGuide.Page == SetupGuidePage.PowerMode)) ShowSetupGuidePage();
        }

        private void ShowSetupGuideNote(string text)
        {
            SetupGuideNote.Text = text;
            SetupGuideNote.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private string GetSetupGuideNote()
        {
            switch (setupGuide.Page)
            {
                case SetupGuidePage.LegionButtons when usbipInstalled?.Value != true:
                    return "Guide needs the controller driver (usbip-win2), which isn't installed yet.";
                case SetupGuidePage.PowerLimit when App.EgpuFullPowerActive:
                case SetupGuidePage.PowerMode when App.EgpuFullPowerActive:
                    return "Everything runs at full power while the external graphics card is connected. Your choice applies once the card is disconnected.";
                case SetupGuidePage.FsrUpgrade when IsAmdFeatureIdle(FsrTileId):
                    return "It only works on AMD graphics, so it has no effect while the external graphics card is connected.";
                case SetupGuidePage.Finished when !IsGameFocusKnown():
                    return "For per-game profiles, also open the Game Bar settings, go to More settings > GoTweaks and turn on \"Know which game or app is in focus\".";
                default:
                    return "";
            }
        }

        private bool IsGameFocusKnown()
        {
            try
            {
                return appTargetTracker == null || appTargetTracker.Setting == XboxGameBarAppTargetSetting.Enabled;
            }
            catch (Exception ex)
            {
                Logger.Warn($"Setup guide: no answer about the focus permission: {ex.Message}");
                return true;
            }
        }

        private void FillSetupGuidePage()
        {
            switch (setupGuide.Page)
            {
                case SetupGuidePage.Welcome:
                    if (setupGuide.FirstRun)
                    {
                        SetSetupGuideText("Welcome to GoTweaks", "A few short questions set up the most important things for your device. You can change every choice later.");
                    }
                    else
                    {
                        SetSetupGuideText("Setup guide", "Goes through the most important settings again. Each page shows what is set now, and nothing changes unless you choose something else.");
                    }
                    break;

                case SetupGuidePage.Programs:
                    SetSetupGuideText("Missing programs", "Some features need a free program that isn't installed yet. Install what you plan to use, or just go on.");
                    break;

                case SetupGuidePage.LegionSpace:
                    SetSetupGuideText("Legion Space",
                        "Lenovo's Legion Space controls the same things as GoTweaks, so the two can get in each other's way. It stays installed, and you can still open it.",
                        "Suggested: on");
                    SetupGuideLegionSpaceToggle.IsOn = setupGuide.UseSuggestion || legionSpaceStatus != LegionSpaceStartsWithWindows;
                    break;

                case SetupGuidePage.LegionButtons:
                    SetSetupGuideText("Legion buttons", "What should the two Legion buttons do?",
                        "Suggested: Guide on the left and Open GoTweaks on the right. Keyboard shortcuts and commands can be set on the Legion tab.");
                    FillSetupGuideAction(SetupGuideLegionLComboBox, LegionLActionComboBox, isLegionL: true);
                    FillSetupGuideAction(SetupGuideLegionRComboBox, LegionRActionComboBox, isLegionL: false);
                    break;

                case SetupGuidePage.PowerLimit:
                    SetSetupGuideText("Power limit",
                        "How much power the processor may use. More power makes games faster, but also the fan louder and the battery empty sooner.",
                        legionGoDetected?.Value == true
                            ? "Quiet, Balanced and Performance are Lenovo's own modes. With Custom you set the watts yourself."
                            : "With Custom you set the watts yourself.");
                    var power = GetNormalPowerSettings();
                    SetupGuideTdpSlider.Maximum = deviceTDPMax; // first, a lower one would move the minimum
                    SetupGuideTdpSlider.Minimum = deviceTDPMin;
                    SetupGuideTdpSlider.Value = power.Tdp;
                    ShowSetupGuideTdp();
                    CopyComboBoxItems(TDPModeComboBox, SetupGuideTdpModeComboBox, power.TdpModeIndex);
                    break;

                case SetupGuidePage.PowerMode:
                    SetSetupGuideText("Power mode",
                        "Auto gives the power to the CPU or the built-in GPU while you play, whichever holds the game back. If CPU Boost is off, it is switched on while a game needs it.",
                        "Suggested: Auto");
                    CopyComboBoxItems(OSPowerModeComboBox, SetupGuidePowerModeComboBox,
                        setupGuide.UseSuggestion ? AutoPowerMode : GetNormalPowerSettings().PowerMode);
                    break;

                case SetupGuidePage.FsrUpgrade:
                    SetSetupGuideText("FSR Upgrade",
                        "Games with FSR 3.1 or newer can use the FSR 4 of your graphics driver, which usually gives a cleaner picture. It counts from a game's next start.",
                        "Suggested: on");
                    SetupGuideFsrToggle.IsOn = setupGuide.UseSuggestion || amdFsrOverrideEnabled?.Value == true;
                    break;

                case SetupGuidePage.Overlay:
                    SetSetupGuideText("Performance overlay", "Shows FPS, power, temperatures and more on top of your game.",
                        "You can also switch it with the Overlay tile on the Quick tab.");
                    CopyComboBoxItems(OSDStyleComboBox, SetupGuideOverlayStyleComboBox, OSDStyleComboBox.SelectedIndex);
                    CopyComboBoxItems(PerformanceOverlayComboBox, SetupGuideOverlayComboBox, PerformanceOverlayComboBox.SelectedIndex);
                    break;

                case SetupGuidePage.ChargeLimit:
                    SetSetupGuideText("Battery charge limit",
                        "A battery lasts more years if it isn't always charged to 100%. This makes sense if your device is plugged in most of the time. If you mostly play on the go, leave it off.");
                    SetupGuideChargeToggle.IsOn = legionChargeLimit?.Value == true;
                    break;

                case SetupGuidePage.Finished:
                    FillSetupGuideSummary();
                    break;
            }
        }

        private void SetSetupGuideText(string title, string text, string hint = "")
        {
            SetupGuideTitle.Text = title;
            SetupGuideText.Text = text;
            SetupGuideHint.Text = hint;
            SetupGuideHint.Visibility = hint.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static void CopyComboBoxItems(ComboBox from, ComboBox to, int selectedIndex)
        {
            to.Items.Clear();
            foreach (var item in from.Items.OfType<ComboBoxItem>()) to.Items.Add(new ComboBoxItem { Content = item.Content as string });
            to.SelectedIndex = selectedIndex < to.Items.Count ? selectedIndex : -1;
        }

        /// <summary>The number of the action is the Tag here, because not every action is offered.</summary>
        private void FillSetupGuideAction(ComboBox comboBox, ComboBox setting, bool isLegionL)
        {
            int current = Math.Max(0, setting.SelectedIndex);
            int action = setupGuide.GetButtonAction(isLegionL, current, usbipInstalled?.Value == true);
            comboBox.Items.Clear();
            foreach (int choice in SetupGuide.GetButtonActions(current))
            {
                var item = new ComboBoxItem { Content = SetupGuideActionNames[choice], Tag = choice };
                comboBox.Items.Add(item);
                if (choice == action) comboBox.SelectedItem = item;
            }
        }

        private void SetupGuideTdpModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            int index = SetupGuideTdpModeComboBox.SelectedIndex;
            SetupGuideTdpPanel.Visibility = index >= 0 && IsCustomTdpModeIndex(index) ? Visibility.Visible : Visibility.Collapsed;
            if (setupGuideOpen) UpdateSetupGuideMoves();
        }

        private void SetupGuideTdpSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e) => ShowSetupGuideTdp();

        private void ShowSetupGuideTdp()
        {
            if (SetupGuideTdpValue != null) SetupGuideTdpValue.Text = $"{SetupGuideTdpSlider.Value:0} W";
        }

        private void SetupGuideOverlayComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var visibility = SetupGuideOverlayComboBox.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
            SetupGuideOverlayStyleLabel.Visibility = visibility;
            SetupGuideOverlayStyleComboBox.Visibility = visibility;
            if (setupGuideOpen) UpdateSetupGuideMoves();
        }

        /// <summary>Applies what the page shows. A setting that already has the value isn't touched.</summary>
        private void ApplySetupGuidePage()
        {
            switch (setupGuide.Page)
            {
                case SetupGuidePage.LegionSpace:
                    bool startsWithWindows = !SetupGuideLegionSpaceToggle.IsOn;
                    if (startsWithWindows != (legionSpaceStatus == LegionSpaceStartsWithWindows)) SetLegionSpaceStart(startsWithWindows);
                    break;

                case SetupGuidePage.LegionButtons:
                    SetSelectedIndex(LegionLActionComboBox, (SetupGuideLegionLComboBox.SelectedItem as ComboBoxItem)?.Tag as int? ?? -1);
                    SetSelectedIndex(LegionRActionComboBox, (SetupGuideLegionRComboBox.SelectedItem as ComboBoxItem)?.Tag as int? ?? -1);
                    break;

                case SetupGuidePage.PowerLimit:
                    SetNormalTdp(SetupGuideTdpModeComboBox.SelectedIndex, (int)Math.Round(SetupGuideTdpSlider.Value));
                    break;

                case SetupGuidePage.PowerMode:
                    int powerMode = SetupGuidePowerModeComboBox.SelectedIndex;
                    if (powerMode < 0 || powerMode == GetNormalPowerSettings().PowerMode) break;
                    if (App.EgpuFullPowerActive) SaveNormalPowerSettings(null, null, powerMode);
                    else OSPowerModeComboBox.SelectedIndex = powerMode;
                    break;

                case SetupGuidePage.FsrUpgrade:
                    if (amdFsrOverrideEnabled.Value != SetupGuideFsrToggle.IsOn) amdFsrOverrideEnabled.SetValue(SetupGuideFsrToggle.IsOn);
                    break;

                case SetupGuidePage.Overlay:
                    if (SetupGuideOverlayComboBox.SelectedIndex > 0) SetSelectedIndex(OSDStyleComboBox, SetupGuideOverlayStyleComboBox.SelectedIndex);
                    SetSelectedIndex(PerformanceOverlayComboBox, SetupGuideOverlayComboBox.SelectedIndex);
                    break;

                case SetupGuidePage.ChargeLimit:
                    if (legionChargeLimit.Value != SetupGuideChargeToggle.IsOn) ToggleLegionChargeLimit();
                    break;
            }
        }

        private static void SetSelectedIndex(ComboBox comboBox, int index)
        {
            if (index >= 0 && index < comboBox.Items.Count && comboBox.SelectedIndex != index) comboBox.SelectedIndex = index;
        }

        private async void SetLegionSpaceStart(bool withWindows)
        {
            int before = legionSpaceStatus;
            legionSpaceStatus = withWindows ? LegionSpaceStartsWithWindows : LegionSpaceStartsManually;
            try
            {
                int? status = await SetDAServiceAutoStartAsync(withWindows);
                legionSpaceStatus = status ?? before;
                if (status.HasValue) OnDAServiceStatusReceived(status.Value);
            }
            catch (Exception ex)
            {
                legionSpaceStatus = before;
                Logger.Error($"Setup guide: Legion Space couldn't be changed: {ex.Message}");
            }
            if (setupGuideOpen && setupGuide.Page == SetupGuidePage.Finished) FillSetupGuideSummary();
        }

        /// <summary>
        /// The TDP mode, the watts of Custom mode and the power mode. With full power for an eGPU
        /// those that come back after it.
        /// </summary>
        private (int TdpModeIndex, int Tdp, int PowerMode) GetNormalPowerSettings()
        {
            if (App.EgpuFullPowerActive)
            {
                var profile = GetProfile(currentProfileName);
                return (GetProfileTDPModeIndex(profile), (int)Math.Round(profile.TDP), profile.OSPowerMode);
            }
            double tdpInCustomMode = IsCustomTdpModeSelected() ? TDPSlider.Value : savedCustomTDP;
            return (TDPModeComboBox.SelectedIndex, (int)Math.Round(tdpInCustomMode), OSPowerModeComboBox.SelectedIndex);
        }

        private void SetNormalTdp(int modeIndex, int watts)
        {
            if (modeIndex < 0) return;
            bool isCustom = IsCustomTdpModeIndex(modeIndex);
            var current = GetNormalPowerSettings();
            if (modeIndex == current.TdpModeIndex && (!isCustom || watts == current.Tdp)) return;

            if (App.EgpuFullPowerActive)
            {
                SaveNormalPowerSettings(modeIndex, isCustom ? watts : (int?)null, null);
            }
            else if (modeIndex != current.TdpModeIndex)
            {
                if (isCustom) savedCustomTDP = watts; // goes to the slider with the change of the mode
                TDPModeComboBox.SelectedIndex = modeIndex;
            }
            else
            {
                TDPSlider.Value = watts;
            }
        }

        /// <summary>
        /// Saves other normal settings while full power for an eGPU is on, without applying them.
        /// They come back when the card is disconnected. Null leaves a setting as it is.
        /// </summary>
        private async void SaveNormalPowerSettings(int? tdpModeIndex, int? customTdp, int? powerMode)
        {
            try
            {
                var message = new Windows.Foundation.Collections.ValueSet
                {
                    { "Command", (int)Shared.Enums.Command.Set },
                    { "Function", (int)Shared.Enums.Function.NormalPowerSettings },
                };

                var profile = GetProfile(currentProfileName);
                if (tdpModeIndex.HasValue)
                {
                    int mode = GetPresetLegionMode(tdpModeIndex.Value);
                    bool isLegion = legionGoDetected?.Value == true;
                    if (SaveTDP)
                    {
                        profile.TDPModeIndex = tdpModeIndex.Value;
                        profile.LegionPerformanceMode = mode;
                        if (customTdp.HasValue) profile.TDP = customTdp.Value;
                    }

                    // The helper has no presets. Unless Lenovo's mode does it, it needs the watts.
                    int? watts = customTdp;
                    if (!watts.HasValue && !(isLegion && mode != 255)) watts = GetPresetTdpValue(tdpModeIndex.Value);
                    if (isLegion) message.Add("TdpMode", mode);
                    if (watts > 0) message.Add("Tdp", watts.Value);
                }
                if (powerMode.HasValue)
                {
                    if (SaveOSPowerMode) profile.OSPowerMode = powerMode.Value;
                    message.Add("PowerMode", powerMode.Value);
                }
                SaveProfileToStorage(currentProfileName, profile);
                SendPowerSourceProfileValuesToHelper();

                var response = await App.SendMessageAsync(message);
                bool saved = response != null && response.TryGetValue("Content", out object content) && Convert.ToBoolean(content);
                if (!saved) Logger.Warn("Setup guide: the helper didn't save the normal power settings, the profile has them");
            }
            catch (Exception ex)
            {
                Logger.Error($"Setup guide: failed to save the normal power settings: {ex.Message}");
            }
        }

        /// <summary>The last page lists what is set now, for the pages that weren't skipped.</summary>
        private void FillSetupGuideSummary()
        {
            var chosen = setupGuide.ChosenSettings.Select(GetSetupGuideResult).ToList();
            SetSetupGuideText("All set",
                chosen.Count > 0 ? "This is set now, and where you can change it later:" : "Nothing was changed.",
                "You can start this guide again on the System tab, under Customization.");

            SetupGuideSummaryPanel.Children.Clear();
            foreach (var (name, value, tab) in chosen)
            {
                var row = new Grid { Margin = new Thickness(0, 8, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var texts = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                texts.Children.Add(new TextBlock { Text = name, FontSize = 12, Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 160, 160, 160)) });
                texts.Children.Add(new TextBlock { Text = value, FontSize = 14, Foreground = new SolidColorBrush(Windows.UI.Colors.White), TextWrapping = TextWrapping.Wrap });
                row.Children.Add(texts);
                var where = new TextBlock
                {
                    Text = $"{tab} tab",
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 160, 160, 160)),
                    VerticalAlignment = VerticalAlignment.Bottom,
                };
                Grid.SetColumn(where, 1);
                row.Children.Add(where);
                SetupGuideSummaryPanel.Children.Add(row);
            }
        }

        private (string Name, string Value, string Tab) GetSetupGuideResult(SetupGuidePage page)
        {
            switch (page)
            {
                case SetupGuidePage.LegionSpace:
                    return ("Legion Space", legionSpaceStatus == LegionSpaceStartsWithWindows ? "Starts with Windows" : "Doesn't start with Windows", "Legion");
                case SetupGuidePage.LegionButtons:
                    return ("Legion buttons", $"Left: {GetSetupGuideActionName(LegionLActionComboBox)}, right: {GetSetupGuideActionName(LegionRActionComboBox)}", "Legion");
                case SetupGuidePage.PowerLimit:
                    var power = GetNormalPowerSettings();
                    string mode = GetItemText(TDPModeComboBox, power.TdpModeIndex);
                    return ("Power limit", IsCustomTdpModeIndex(power.TdpModeIndex) ? $"{mode}, {power.Tdp} W" : mode, "Power");
                case SetupGuidePage.PowerMode:
                    return ("Power mode", GetItemText(OSPowerModeComboBox, GetNormalPowerSettings().PowerMode), "Quick");
                case SetupGuidePage.FsrUpgrade:
                    return ("FSR Upgrade", amdFsrOverrideEnabled?.Value == true ? "On" : "Off", "Quick");
                case SetupGuidePage.Overlay:
                    int level = PerformanceOverlayComboBox.SelectedIndex;
                    string overlay = GetItemText(PerformanceOverlayComboBox, level);
                    return ("Performance overlay", level > 0 ? $"{overlay}, {GetItemText(OSDStyleComboBox, OSDStyleComboBox.SelectedIndex)}" : overlay, "Quick");
                default:
                    return ("Battery charge limit", legionChargeLimit?.Value == true ? "80%" : "Off", "Legion");
            }
        }

        private static string GetSetupGuideActionName(ComboBox setting)
        {
            int action = setting.SelectedIndex;
            return action >= 0 && action < SetupGuideActionNames.Length ? SetupGuideActionNames[action] : "Nothing";
        }

        private static string GetItemText(ComboBox comboBox, int index)
        {
            return index >= 0 && index < comboBox.Items.Count ? (comboBox.Items[index] as ComboBoxItem)?.Content as string ?? "" : "";
        }

        /// <summary>The button of a program that was installed disappears. Its focus goes to Next.</summary>
        private void KeepFocusInSetupGuide(bool installed, Button installButton)
        {
            if (!installed || !setupGuideOpen || installButton.FocusState == FocusState.Unfocused) return;
            SetupGuideNextButton.Focus(installButton.FocusState);
        }
    }
}
