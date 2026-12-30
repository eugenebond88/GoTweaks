using Shared.Data;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using XboxGamingBarHelper.Devices.Libraries.Legion;
using XboxGamingBarHelper.Settings;

namespace XboxGamingBarHelper
{
    internal partial class Program
    {
        // Desktop Controls: pausing it during games, and its layout while the widget isn't there,
        // see DesktopControls.

        // They draw frames like a game, but Desktop Controls is useful in them.
        private static readonly HashSet<string> gameLaunchers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Battle.net.exe",
            "EADesktop.exe",
            "EpicGamesLauncher.exe",
            "GalaxyClient.exe",
            "NoExcuseLauncher.exe",
            "Playnite.DesktopApp.exe",
            "Playnite.FullscreenApp.exe",
            "RadeonSoftware.exe",
            "steam.exe",
            "steamwebhelper.exe",
            "UbisoftConnect.exe",
            "upc.exe",
        };

        private const string DefaultMapping =
            "{\"Type\":0,\"GamepadAction\":0,\"GamepadMode\":0,\"GamepadActions\":[],\"Turbo\":false,\"KeyboardKeys\":[],\"MouseButton\":0}";

        // D-pad and left stick: arrows, left stick click: Windows key, A: Enter, B: Esc, LB: left click, LT: right click
        private const string BuiltInDesktopMapping = @"{
            ""DPadUp"":{""Type"":1,""GamepadAction"":0,""KeyboardKeys"":[82],""MouseButton"":0},
            ""DPadDown"":{""Type"":1,""GamepadAction"":0,""KeyboardKeys"":[81],""MouseButton"":0},
            ""DPadLeft"":{""Type"":1,""GamepadAction"":0,""KeyboardKeys"":[80],""MouseButton"":0},
            ""DPadRight"":{""Type"":1,""GamepadAction"":0,""KeyboardKeys"":[79],""MouseButton"":0},
            ""LSUp"":{""Type"":1,""GamepadAction"":0,""KeyboardKeys"":[82],""MouseButton"":0},
            ""LSDown"":{""Type"":1,""GamepadAction"":0,""KeyboardKeys"":[81],""MouseButton"":0},
            ""LSClick"":{""Type"":1,""GamepadAction"":0,""KeyboardKeys"":[227],""MouseButton"":0},
            ""A"":{""Type"":1,""GamepadAction"":0,""KeyboardKeys"":[40],""MouseButton"":0},
            ""B"":{""Type"":1,""GamepadAction"":0,""KeyboardKeys"":[41],""MouseButton"":0},
            ""LB"":{""Type"":2,""GamepadAction"":0,""KeyboardKeys"":[],""MouseButton"":0},
            ""LT"":{""Type"":2,""GamepadAction"":0,""KeyboardKeys"":[],""MouseButton"":1}
        }";

        // Null without a Legion Go controller.
        private static DesktopControls desktopControls;
        private static FunctionalProperty[] desktopLayoutSettings;

        // What the widget keeps in a controller profile.
        private static FunctionalProperty[] controllerProfileSettings;
        private static volatile bool isApplyingDesktopLayout;

        private static void PrepareDesktopControls()
        {
            desktopLayoutSettings = new FunctionalProperty[]
            {
                legionManager.LegionGamepadMapping,
                legionManager.LegionJoystickAsMouseMode,
                legionManager.LegionJoystickMouseSens,
                legionManager.LegionButtonY1,
                legionManager.LegionButtonY2,
                legionManager.LegionButtonY3,
                legionManager.LegionButtonM1,
                legionManager.LegionButtonM2,
                legionManager.LegionButtonM3,
                legionManager.LegionButtonDesktop,
                legionManager.LegionButtonPage,
                legionManager.LegionGyroActivationButton,
                legionManager.LegionGyroTarget,
                legionManager.LegionGyroSensitivityX,
                legionManager.LegionGyroSensitivityY,
                legionManager.LegionGyroInvertX,
                legionManager.LegionGyroInvertY,
                legionManager.LegionGyroMappingType,
                legionManager.LegionGyroActivationMode,
                legionManager.LegionGyroDeadzone,
                legionManager.LegionLeftStickDeadzone,
                legionManager.LegionRightStickDeadzone,
                legionManager.LegionLeftTriggerStart,
                legionManager.LegionLeftTriggerEnd,
                legionManager.LegionRightTriggerStart,
                legionManager.LegionRightTriggerEnd,
                legionManager.LegionHairTriggers,
                legionManager.LegionNintendoLayout,
                legionManager.LegionVibration,
                legionManager.LegionVibrationMode,
            };
            controllerProfileSettings = desktopLayoutSettings.Concat(new FunctionalProperty[]
            {
                legionManager.LegionLightMode,
                legionManager.LegionLightColor,
                legionManager.LegionLightBrightness,
                legionManager.LegionLightSpeed,
                legionManager.LegionPowerLight,
            }).ToArray();
            desktopControls = new DesktopControls(new DesktopControlsTarget());
            legionManager.LegionDesktopControls.PropertyChanged += LegionDesktopControls_PropertyChanged;
        }

        private static void LegionDesktopControls_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            desktopControls.OnSwitchChanged();
        }

        private static void UpdateDesktopControls()
        {
            desktopControls?.Update(GetGameForDesktopControls(), DateTime.UtcNow);
        }

        private static int GetGameForDesktopControls()
        {
            var game = systemManager.RunningGame.Value;
            if (!game.IsValid() || systemManager.IsForegroundApp(game)) return 0;
            return gameLaunchers.Contains(Path.GetFileName(game.GameId.Path ?? "")) ? 0 : game.ProcessId;
        }

        /// <summary>True for a controller setting that belongs to the desktop layout, not to the profile.</summary>
        private static bool TakeDesktopLayoutSetting(object setting)
        {
            if (desktopControls == null || !desktopLayoutSettings.Contains(setting)) return false;
            if (isApplyingDesktopLayout) return true;
            if (!desktopControls.OwnsLayout) return false;
            desktopControls.OnLayoutChanged();
            return true;
        }

        /// <summary>The mapping, with the buttons only <paramref name="previous"/> has set back to normal.</summary>
        private static string AddResets(string mapping, string previous)
        {
            var buttons = ReadMapping(mapping);
            foreach (string button in ReadMapping(previous).Keys)
            {
                if (!buttons.ContainsKey(button)) buttons.Add(button, DefaultMapping);
            }
            return "{" + string.Join(",", buttons.Select(button => $"\"{button.Key}\":{button.Value}")) + "}";
        }

        private static Dictionary<string, string> ReadMapping(string mapping)
        {
            var buttons = new Dictionary<string, string>();
            if (string.IsNullOrWhiteSpace(mapping)) return buttons;
            try
            {
                using (var json = JsonDocument.Parse(mapping))
                {
                    foreach (var button in json.RootElement.EnumerateObject()) buttons[button.Name] = button.Value.GetRawText();
                }
            }
            catch (JsonException ex)
            {
                Logger.Warn($"Desktop Controls: can't read a button mapping: {ex.Message}");
            }
            return buttons;
        }

        private sealed class DesktopControlsTarget : IDesktopControlsTarget
        {
            private const string OnSetting = "DesktopControlsOn";
            private const string LayoutSetting = "DesktopControlsLayout";

            public bool Active
            {
                get => legionManager.LegionDesktopControls.Value;
                set
                {
                    Logger.Info($"Desktop Controls: {(value ? "on" : Paused ? "paused" : "off")}");
                    // Forced, as the widget goes by the time of the last change.
                    legionManager.LegionDesktopControls.ForceSetValue(value);
                }
            }

            public bool Paused
            {
                get => legionManager.LegionDesktopControlsPaused.Value;
                set => legionManager.LegionDesktopControlsPaused.ForceSetValue(value);
            }

            public bool WidgetConnected => IsPipeConnected;

            public string CurrentLayout => JsonSerializer.Serialize(
                desktopLayoutSettings.ToDictionary(setting => setting.Function.ToString(), setting => setting.GetValue()));

            public bool Has(string layout)
            {
                var values = Read(layout);
                return values != null
                    && Equals(Get(values, legionManager.LegionGamepadMapping), legionManager.LegionGamepadMapping.Value)
                    && Equals(Get(values, legionManager.LegionJoystickAsMouseMode), legionManager.LegionJoystickAsMouseMode.Value);
            }

            public void ApplyDesktop(string layout)
            {
                Logger.Info($"Desktop Controls: applying the {(layout == null ? "built-in" : "saved")} layout without the widget");
                var values = Read(layout) ?? new Dictionary<string, object>
                {
                    { legionManager.LegionGamepadMapping.Function.ToString(), BuiltInDesktopMapping },
                    { legionManager.LegionJoystickAsMouseMode.Function.ToString(), 2 },
                };

                isApplyingDesktopLayout = true;
                try
                {
                    foreach (var setting in desktopLayoutSettings)
                    {
                        object value = Get(values, setting);
                        if (setting == legionManager.LegionGamepadMapping)
                        {
                            value = AddResets(value as string, legionManager.LegionGamepadMapping.Value);
                        }
                        if (value != null) setting.SetValue(value, 0);
                    }
                }
                finally
                {
                    isApplyingDesktopLayout = false;
                }
            }

            public void ApplyNormal(string layout, bool force)
            {
                Logger.Info("Desktop Controls: applying the normal layout without the widget");
                bool wasApplyingProfile = isApplyingProfile;
                isApplyingProfile = true;
                try
                {
                    ApplyControllerLayoutFromProfile();

                    var profile = profileManager.CurrentProfile;
                    int mouseMode = profile.LegionJoystickAsMouseMode ?? 0;
                    if (force) legionManager.LegionJoystickAsMouseMode.ForceSetValue(mouseMode);
                    else legionManager.LegionJoystickAsMouseMode.SetValue(mouseMode, 0);

                    var values = Read(layout);
                    string desktopMapping = values == null ? null : Get(values, legionManager.LegionGamepadMapping) as string;
                    legionManager.LegionGamepadMapping.SetValue(AddResets(profile.LegionGamepadMapping, desktopMapping), 0);
                }
                finally
                {
                    isApplyingProfile = wasApplyingProfile;
                }
            }

            public void Load(out bool on, out string layout)
            {
                LocalSettingsHelper.TryGetValue(OnSetting, out on);
                LocalSettingsHelper.TryGetValue(LayoutSetting, out layout);
            }

            public void Save(bool on, string layout)
            {
                var values = new Dictionary<string, object> { { OnSetting, on } };
                if (layout != null) values.Add(LayoutSetting, layout);
                LocalSettingsHelper.SetValues(values);
            }

            private static object Get(Dictionary<string, object> values, FunctionalProperty setting)
            {
                return values.TryGetValue(setting.Function.ToString(), out object value) ? value : null;
            }

            private static Dictionary<string, object> Read(string layout)
            {
                if (string.IsNullOrEmpty(layout)) return null;
                try
                {
                    using (var json = JsonDocument.Parse(layout))
                    {
                        return json.RootElement.EnumerateObject().ToDictionary(value => value.Name, value => ToObject(value.Value));
                    }
                }
                catch (JsonException ex)
                {
                    Logger.Warn($"Desktop Controls: can't read the saved layout: {ex.Message}");
                    return null;
                }
            }

            private static object ToObject(JsonElement value)
            {
                switch (value.ValueKind)
                {
                    case JsonValueKind.String: return value.GetString();
                    case JsonValueKind.Number: return value.GetInt32();
                    case JsonValueKind.True: return true;
                    case JsonValueKind.False: return false;
                    default: return null;
                }
            }
        }
    }
}
