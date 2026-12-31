using Shared.Enums;
using System;
using System.ComponentModel;
using Windows.Foundation.Collections;
using XboxGamingBarHelper.Devices.Egpu;
using XboxGamingBarHelper.Settings;

namespace XboxGamingBarHelper
{
    internal partial class Program
    {
        // Full power while an external graphics card is connected, see EgpuFullPower.

        private static readonly EgpuFullPower egpuFullPower = new EgpuFullPower(new EgpuPowerTarget());
        private static bool egpuFullPowerStarted;

        // The widget sends the values of its profile whenever its page loads. Until it has
        // confirmed that full power is on, those would undo it.
        private static volatile bool widgetKnowsFullPower;

        internal static bool IsEgpuFullPowerActive => egpuFullPower.Active;

        /// <summary>Called once a second with the state of the card.</summary>
        internal static void UpdateEgpuFullPower(bool cardRunning)
        {
            // The profile has to be applied first, see StartEgpuFullPower.
            if (egpuFullPowerStarted) egpuFullPower.Update(cardRunning, egpuManager.FullPower.Value);
        }

        /// <summary>Call after the profile was applied at startup.</summary>
        private static void StartEgpuFullPower()
        {
            if (egpuManager == null) return;
            powerManager.OSPowerMode.PropertyChanged += OSPowerMode_PropertyChanged;
            egpuFullPowerStarted = true;
            UpdateEgpuFullPower(egpuManager.CardRunning);
        }

        private static void OSPowerMode_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (isApplyingProfile) return;
            egpuFullPower.Keep(settings => settings.PowerMode = powerManager.OSPowerMode.Value);
        }

        private static bool IsFullPowerSetting(Function function)
        {
            switch (function)
            {
                case Function.CPUBoost:
                case Function.CPUEPP:
                case Function.OSPowerMode:
                case Function.TDP:
                case Function.LegionPerformanceMode:
                case Function.AutoTDPEnabled:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// True for a value from a widget that doesn't know yet that full power is on. It gets
        /// the right values once it does.
        /// </summary>
        private static bool IsOutdatedPowerSetting(Shared.IPC.PipeMessage request)
        {
            return request.Command == Command.Set && egpuFullPower.Active && !widgetKnowsFullPower
                && IsFullPowerSetting(request.Function);
        }

        /// <summary>Answers such a value with the one in use.</summary>
        private static ValueSet AnswerOutdatedPowerSetting(Shared.IPC.PipeMessage request)
        {
            Logger.Info($"Full power with eGPU: ignoring {request.Function} = {request.Content} from the widget");
            var get = request.ToValueSet();
            get[nameof(Command)] = (int)Command.Get;
            return properties.HandlePipeMessage(get);
        }

        /// <summary>
        /// The setup guide changes the normal settings while full power is on. False if it isn't
        /// on, the widget uses its controls then.
        /// </summary>
        private static bool ChangeNormalPowerSettings(ValueSet values)
        {
            int? Read(string name) => values.TryGetValue(name, out object value) && value != null ? Convert.ToInt32(value) : (int?)null;

            int? tdpMode = Read("TdpMode"), tdp = Read("Tdp"), powerMode = Read("PowerMode");
            bool saved = egpuFullPower.ChangeNormalSettings(tdpMode, tdp, powerMode);
            Logger.Info($"Full power with eGPU: normal settings {(saved ? "saved" : "not saved, it is off")}, "
                + $"TDP mode {tdpMode?.ToString() ?? "unchanged"}, TDP {tdp?.ToString() ?? "unchanged"}, power mode {powerMode?.ToString() ?? "unchanged"}");
            return saved;
        }

        private static void OnWidgetConnectedForFullPower()
        {
            widgetKnowsFullPower = false;
        }

        private static void OnWidgetNoticedFullPower(bool noticed)
        {
            if (!noticed || !egpuFullPower.Active)
            {
                widgetKnowsFullPower = false;
                return;
            }
            Logger.Info("Full power with eGPU: confirmed by the widget");

            // With a new time stamp. The widget filled its controls from the profile meanwhile
            // and wouldn't take older values.
            powerManager.CPUBoost.SetValueSilent(powerManager.CPUBoost.Value);
            powerManager.CPUBoost.SyncToRemote();
            powerManager.CPUEPP.SetValueSilent(powerManager.CPUEPP.Value);
            powerManager.CPUEPP.SyncToRemote();
            powerManager.OSPowerMode.SetValueSilent(powerManager.OSPowerMode.Value);
            powerManager.OSPowerMode.SyncToRemote();
            if (legionManager?.LegionGoDetected?.Value == true)
            {
                legionManager.LegionPerformanceMode.SetValueSilent(legionManager.LegionPerformanceMode.Value);
                legionManager.LegionPerformanceMode.SyncToRemote();
            }
            performanceManager.TDP.SetValueSilent(performanceManager.TDP.Value);
            performanceManager.TDP.SyncToRemote();
            autoTDPManager.Enabled.SetValueSilent(autoTDPManager.Enabled.Value);
            autoTDPManager.Enabled.SyncToRemote();
            widgetKnowsFullPower = true;
        }

        private sealed class EgpuPowerTarget : IPowerSettingsTarget
        {
            private const string StoredModesSetting = "ModesBeforeEgpu";

            public int? MaximumTdp => PowerSourceProfileState.MaximumTdp;

            public int PowerMode
            {
                get
                {
                    if (powerManager.OSPowerMode.Value == Power.PowerManager.AutoPowerModeValue) return powerManager.OSPowerMode.Value;
                    int mode = Power.PowerManager.GetOSPowerMode();
                    return mode >= 0 ? mode : powerManager.OSPowerMode.Value;
                }
            }

            public int? TdpMode => legionManager?.LegionGoDetected?.Value == true
                ? legionManager.LegionPerformanceMode.Value
                : (int?)null;

            public string StoredModes
            {
                get => LocalSettingsHelper.TryGetValue<string>(StoredModesSetting, out var modes) ? modes ?? "" : "";
                set => LocalSettingsHelper.SetValue(StoredModesSetting, value);
            }

            public bool DefaultGameProfileActive => defaultGameProfileManager?.ProfileEnabled?.Value == true;

            private static bool IsGameProfileInUse
            {
                get
                {
                    var profile = profileManager.CurrentProfile;
                    return profile != null && profile.Use && !profile.IsGlobalProfile;
                }
            }

            public void SaveNormalSettings(int? tdpMode, int? tdp)
            {
                var current = profileManager.CurrentProfile;
                if (current != null && (IsGameProfileInUse || current.IsGlobalProfile))
                {
                    if (tdpMode.HasValue) current.LegionPerformanceMode = tdpMode;
                    if (tdp.HasValue) current.TDP = tdp.Value;
                }
                else
                {
                    profileManager.RefreshGlobalProfile();
                    var global = profileManager.GlobalProfile; // a copy, it has to be put back
                    if (tdpMode.HasValue) global.LegionPerformanceMode = tdpMode;
                    if (tdp.HasValue) global.TDP = tdp.Value;
                    profileManager.GlobalProfile = global;
                }
            }

            public PowerSettings GetNormalSettings()
            {
                profileManager.RefreshGlobalProfile();
                PowerSettings normal;
                var game = profileManager.CurrentProfile;
                bool isGame = IsGameProfileInUse;
                if (isGame)
                {
                    normal = new PowerSettings
                    {
                        AutoTdp = game.AutoTDPEnabled,
                        TdpMode = game.LegionPerformanceMode ?? PowerSettings.CustomTdpMode,
                        Tdp = game.TDP,
                        CpuBoost = game.CPUBoost,
                        CpuEpp = game.CPUEPP,
                    };
                }
                else
                {
                    var global = profileManager.GlobalProfile;
                    normal = new PowerSettings
                    {
                        AutoTdp = global.AutoTDPEnabled,
                        TdpMode = global.LegionPerformanceMode,
                        Tdp = global.TDP,
                        CpuBoost = global.CPUBoost,
                        CpuEpp = global.CPUEPP,
                    };
                }

                if (PowerSourceProfileState.Split == (isGame ? "game" : "global"))
                {
                    // Separate settings for the charger and the battery. The profile above holds
                    // those that were used last, and the source can have changed since.
                    bool isOnAC = global::Windows.System.Power.PowerManager.PowerSupplyStatus
                        != global::Windows.System.Power.PowerSupplyStatus.NotPresent;
                    normal.AutoTdp = (isOnAC ? PowerSourceProfileState.AcAutoTdp : PowerSourceProfileState.DcAutoTdp) ?? normal.AutoTdp;
                    normal.Tdp = (isOnAC ? PowerSourceProfileState.AcTdp : PowerSourceProfileState.DcTdp) ?? normal.Tdp;
                    normal.CpuBoost = (isOnAC ? PowerSourceProfileState.AcCpuBoost : PowerSourceProfileState.DcCpuBoost) ?? normal.CpuBoost;
                    normal.CpuEpp = (isOnAC ? PowerSourceProfileState.AcCpuEpp : PowerSourceProfileState.DcCpuEpp) ?? normal.CpuEpp;
                    normal.PowerMode = isOnAC ? PowerSourceProfileState.AcOsPowerMode : PowerSourceProfileState.DcOsPowerMode;
                }
                return normal;
            }

            public void Apply(PowerSettings settings, string reason)
            {
                Logger.Info($"Full power with eGPU: {reason}. TDP={settings.Tdp}W (mode {settings.TdpMode?.ToString() ?? "unchanged"}), "
                    + $"AutoTDP={settings.AutoTdp}, CPUBoost={settings.CpuBoost}, EPP={settings.CpuEpp}, "
                    + $"power mode {settings.PowerMode?.ToString() ?? "unchanged"}");

                bool wasApplyingProfile = isApplyingProfile;
                isApplyingProfile = true; // keeps the values out of the profile
                try
                {
                    // AutoTDP first, the TDP isn't applied while it is active. ForceSetValue,
                    // because SetValue refuses a value that is older than the widget's last one.
                    if (autoTDPManager.Enabled.Value != settings.AutoTdp) autoTDPManager.Enabled.ForceSetValue(settings.AutoTdp);
                    performanceManager.IsAutoTDPActive = false;

                    if (settings.TdpMode.HasValue && legionManager?.LegionGoDetected?.Value == true
                        && legionManager.LegionPerformanceMode.Value != settings.TdpMode.Value)
                    {
                        legionManager.LegionPerformanceMode.ForceSetValue(settings.TdpMode.Value);
                    }
                    performanceManager.TDP.SetProfileValue(settings.Tdp);
                    performanceManager.SetTDP(settings.Tdp); // also if the value was the same
                    powerManager.CPUBoost.Apply(settings.CpuBoost);
                    powerManager.CPUEPP.Apply(settings.CpuEpp);
                    if (settings.PowerMode.HasValue) powerManager.OSPowerMode.ForceSetValue(settings.PowerMode.Value);
                }
                finally
                {
                    profileSwitchTime = DateTime.UtcNow;
                    isApplyingProfile = wasApplyingProfile;
                }
            }

            public void OnActiveChanged(bool active)
            {
                widgetKnowsFullPower = false;
                egpuManager.FullPowerActive.Publish(active);
            }
        }
    }
}
