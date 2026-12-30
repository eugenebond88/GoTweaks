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
        // ---- Desktop Mode (controller overlay) ----
        // Desktop Mode is a separate, user-editable controller REMAP profile stored under the
        // name "Desktop". While it's on, EVERY button-remap edit (gamepad face/dpad/stick AND the
        // Y/M/Desktop/Page paddles) plus joystick-as-mouse routes to the Desktop profile, not the
        // underlying Global/Per-Game profile. Toggling off re-applies the underlying profile, so
        // the underlying bindings are never touched. The helper remembers the switch and turns it
        // off while a game runs, also without the widget; the widget follows.

        private const string DesktopProfileName = "Desktop";
        private bool isDesktopModeActive;
        private ControllerProfile desktopControllerProfile = new ControllerProfile();

        private const string DesktopModeSeededKey = "DesktopMode_Seeded";

        // Up to 0.3.2851 the widget remembered the switch itself.
        private const string OldDesktopModeActiveKey = "DesktopMode_Active";

        private void LegionDesktopControls_Toggled(object sender, RoutedEventArgs e)
        {
            if (isLoadingControllerProfile || isSwitchingControllerProfile)
                return;

            // No time-based guard here. The old "skip if a profile was just applied"
            // 2-second window silently dropped REAL toggles while leaving the ToggleSwitch
            // visually flipped, desyncing isDesktopModeActive from the UI — after which
            // every toggle applied the OPPOSITE state (Desktop Mode / Joystick-as-Mouse
            // "synced but alternating", field report on 0.3.2637). Duplicate queued events
            // are already harmless: ApplyDesktopModeState no-ops when the requested state
            // matches isDesktopModeActive.
            bool enabled = LegionDesktopControlsToggle?.IsOn ?? false;
            ApplyDesktopModeState(enabled);
        }

        /// <summary>
        /// Enable or disable the Desktop Mode overlay. Enable loads (or seeds) the Desktop profile
        /// and applies it; disable saves the current edits to Desktop and re-applies the underlying
        /// profile so all its bindings are restored.
        /// </summary>
        private void ApplyDesktopModeState(bool enabled)
        {
            try
            {
                var settings = Windows.Storage.ApplicationData.Current.LocalSettings;

                // Heal the legacy-storage state before deciding whether to seed.
                MigrateDesktopModeStorageIfNeeded();

                if (enabled && !isDesktopModeActive)
                {
                    // Load the user's Desktop profile, or seed it (current remaps + desktop preset).
                    if (DesktopModeSeeded())
                    {
                        desktopControllerProfile = new ControllerProfile();
                        LoadControllerProfileFromStorage(DesktopProfileName, desktopControllerProfile);
                    }
                    else
                    {
                        desktopControllerProfile = GetCurrentControllerProfileFromUI(); // underlying snapshot
                        desktopControllerProfile.GamepadButtonMappings = BuildDesktopPresetMappings();
                        desktopControllerProfile.JoystickAsMouseMode = 2; // Right Stick as mouse
                        SaveControllerProfileToStorage(DesktopProfileName, desktopControllerProfile);
                        settings.Values[DesktopModeSeededKey] = true;
                    }
                    desktopControllerProfile.DesktopControlsEnabled = true;

                    isDesktopModeActive = true;
                    InjectGamepadResetsForRemovedButtons(desktopControllerProfile);
                    ApplyControllerProfile(desktopControllerProfile);

                    UpdateButtonRemappingOverlayHint();
                    Logger.Info("Desktop Mode enabled (overlay applied)");
                }
                else if (!enabled && isDesktopModeActive)
                {
                    // Capture the final Desktop edits, then re-apply the underlying profile.
                    SaveCurrentToDesktopProfile();
                    isDesktopModeActive = false;

                    // The game may have changed since it was switched on
                    bool ofGame = LegionControllerProfileToggle?.IsOn == true && HasValidGame(currentGameName);
                    string underlyingName = ofGame ? $"Game_{currentGameName}" : "Global";
                    var underlying = new ControllerProfile();
                    LoadControllerProfileFromStorage(underlyingName, underlying);
                    if (ofGame) gameControllerProfile = underlying;
                    else globalControllerProfile = underlying;
                    InjectGamepadResetsForRemovedButtons(underlying);
                    ApplyControllerProfile(underlying);

                    UpdateButtonRemappingOverlayHint();
                    Logger.Info($"Desktop Mode disabled (restored {underlyingName})");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"ApplyDesktopModeState error: {ex.Message}");
            }
        }

        /// <summary>Hands a switch left on in an earlier version over to the helper, once.</summary>
        private void MoveDesktopModeToHelper()
        {
            var settings = Windows.Storage.ApplicationData.Current.LocalSettings;
            if (!settings.Values.TryGetValue(OldDesktopModeActiveKey, out var wasActive)) return;

            settings.Values.Remove(OldDesktopModeActiveKey);
            if (wasActive is true) LegionDesktopControlsToggle.IsOn = true;
        }

        /// <summary>
        /// Applies the profile of the game, or the global one. While Desktop Mode is on, its layout
        /// stays, and the profile is applied once it is switched off.
        /// </summary>
        private void ApplyUnderlyingControllerProfile(ControllerProfile profile)
        {
            if (isDesktopModeActive) UpdateButtonRemappingOverlayHint();
            else ApplyControllerProfile(profile);
        }

        /// <summary>
        /// Persist the current UI remaps to the Desktop profile. Called from the controller-save
        /// choke points (SaveAndSendGamepadMappings / PerformControllerSettingSave) while Desktop
        /// Mode is active, so edits never touch the underlying profile.
        /// </summary>
        private void SaveCurrentToDesktopProfile()
        {
            desktopControllerProfile = GetCurrentControllerProfileFromUI();
            desktopControllerProfile.DesktopControlsEnabled = true;
            SaveControllerProfileToStorage(DesktopProfileName, desktopControllerProfile);
            var settings = Windows.Storage.ApplicationData.Current.LocalSettings;
            settings.Values[DesktopModeSeededKey] = true;
        }

        private bool DesktopModeSeeded()
        {
            // The Desktop profile is "seeded" iff its storage container actually exists. Do NOT
            // rely on the old DesktopMode_Seeded flag — builds 0.3.2607-2609 set that flag without
            // ever creating the ControllerProfile_Desktop container, which left Desktop Mode blank.
            var settings = Windows.Storage.ApplicationData.Current.LocalSettings;
            return settings.Containers.ContainsKey($"ControllerProfile_{DesktopProfileName}");
        }

        /// <summary>
        /// One-time migration off the legacy Desktop Mode storage (builds 0.3.2607-2609 stored
        /// bindings under DesktopMode_* LocalSettings keys and set DesktopMode_Seeded WITHOUT ever
        /// writing the ControllerProfile_Desktop container). Clears those artifacts and any blank
        /// container so Desktop Mode re-seeds from the built-in preset. Self-clearing (won't re-run).
        /// </summary>
        private void MigrateDesktopModeStorageIfNeeded()
        {
            try
            {
                var settings = Windows.Storage.ApplicationData.Current.LocalSettings;
                bool legacy = settings.Values.ContainsKey("DesktopMode_GamepadMappings")
                           || settings.Values.ContainsKey("DesktopMode_JoystickMouseIndex");
                if (!legacy) return;

                if (settings.Containers.ContainsKey($"ControllerProfile_{DesktopProfileName}"))
                    settings.DeleteContainer($"ControllerProfile_{DesktopProfileName}");
                settings.Values.Remove("DesktopMode_GamepadMappings");
                settings.Values.Remove("DesktopMode_JoystickMouseIndex");
                settings.Values.Remove(DesktopModeSeededKey);
                Logger.Info("Migrated Desktop Mode off legacy storage - Desktop profile will re-seed from preset");
            }
            catch (Exception ex)
            {
                Logger.Warn($"MigrateDesktopModeStorageIfNeeded failed: {ex.Message}");
            }
        }

        /// <summary>
        /// The helper only resets a gamepad button that's explicitly present with Type=0; buttons
        /// absent from the new set stay mapped. So when switching to <paramref name="target"/>,
        /// inject Type=0 resets for any button that's currently mapped (live) but not in the target,
        /// so removed Desktop/underlying remaps actually clear on the controller.
        /// </summary>
        private void InjectGamepadResetsForRemovedButtons(ControllerProfile target)
        {
            if (target == null) return;
            if (target.GamepadButtonMappings == null)
                target.GamepadButtonMappings = new Dictionary<string, ButtonMapping>();
            if (gamepadButtonMappings == null) return;
            foreach (var key in gamepadButtonMappings.Keys)
            {
                if (!target.GamepadButtonMappings.ContainsKey(key))
                    target.GamepadButtonMappings[key] = new ButtonMapping { Type = 0, GamepadAction = 0 };
            }
        }

        /// <summary>
        /// Update the Button Remapping header hint to show which overlay is being edited:
        /// "Desktop Controls" when Desktop Mode is on, otherwise the active per-game profile
        /// name or "Global".
        /// </summary>
        private void UpdateButtonRemappingOverlayHint()
        {
            try
            {
                if (ButtonRemappingOverlayHint == null) return;
                string label;
                if (isDesktopModeActive)
                    label = "Desktop Controls";
                else if (LegionControllerProfileToggle?.IsOn == true && HasValidGame(currentGameName))
                    label = currentGameName;
                else
                    label = "Global";
                ButtonRemappingOverlayHint.Text = label;
            }
            catch (Exception ex)
            {
                Logger.Debug($"UpdateButtonRemappingOverlayHint error: {ex.Message}");
            }
        }

        /// <summary>The built-in Desktop Mode default: DPAD/LS→arrows, LSClick→Win, A→Enter, B→Esc, LB→LClick, LT→RClick.</summary>
        private Dictionary<string, ButtonMapping> BuildDesktopPresetMappings()
        {
            // HID key codes: Up=0x52, Down=0x51, Left=0x50, Right=0x4F, Enter=0x28, Escape=0x29, LeftGUI(Win)=0xE3.
            // LB/LT used for clicks to avoid the firmware drag-drop bug with triggers.
            // MouseButton: 0=Left, 1=Right, 2=Middle, 3=ScrollUp, 4=ScrollDown.
            return new Dictionary<string, ButtonMapping>
            {
                ["DPadUp"] = new ButtonMapping { Type = 1, KeyboardKeys = new List<int> { 0x52 } },
                ["DPadDown"] = new ButtonMapping { Type = 1, KeyboardKeys = new List<int> { 0x51 } },
                ["DPadLeft"] = new ButtonMapping { Type = 1, KeyboardKeys = new List<int> { 0x50 } },
                ["DPadRight"] = new ButtonMapping { Type = 1, KeyboardKeys = new List<int> { 0x4F } },
                ["LSUp"] = new ButtonMapping { Type = 1, KeyboardKeys = new List<int> { 0x52 } },
                ["LSDown"] = new ButtonMapping { Type = 1, KeyboardKeys = new List<int> { 0x51 } },
                ["LSClick"] = new ButtonMapping { Type = 1, KeyboardKeys = new List<int> { 0xE3 } },
                ["A"] = new ButtonMapping { Type = 1, KeyboardKeys = new List<int> { 0x28 } },
                ["B"] = new ButtonMapping { Type = 1, KeyboardKeys = new List<int> { 0x29 } },
                ["LB"] = new ButtonMapping { Type = 2, MouseButton = 0 },
                ["LT"] = new ButtonMapping { Type = 2, MouseButton = 1 },
            };
        }
    }
}
