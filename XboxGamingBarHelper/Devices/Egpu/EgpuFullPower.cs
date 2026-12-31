using System;
using System.Globalization;

namespace XboxGamingBarHelper.Devices.Egpu
{
    /// <summary>The settings that change while an external graphics card is connected.</summary>
    internal sealed class PowerSettings
    {
        public const int CustomTdpMode = 255;
        public const int BestPerformance = 2;

        public bool AutoTdp;
        public int? TdpMode;   // null leaves it as it is
        public int Tdp;        // in watts, only used in Custom mode
        public bool CpuBoost;
        public int CpuEpp;
        public int? PowerMode; // Windows power mode, 0 to 2, or 3 for Auto, null leaves it as it is
    }

    /// <summary>What <see cref="EgpuFullPower"/> needs from the rest of the helper.</summary>
    internal interface IPowerSettingsTarget
    {
        /// <summary>The user's limit for the TDP slider, or null while the widget hasn't told us.</summary>
        int? MaximumTdp { get; }

        /// <summary>The Windows power mode in use now.</summary>
        int PowerMode { get; }

        /// <summary>The TDP mode in use now, or null if the device has none.</summary>
        int? TdpMode { get; }

        /// <summary>Text that survives a restart. Empty while full power is off.</summary>
        string StoredModes { get; set; }

        /// <summary>A default game profile is on and sets the TDP.</summary>
        bool DefaultGameProfileActive { get; }

        /// <summary>What applies without the card. A mode is null if no profile holds it.</summary>
        PowerSettings GetNormalSettings();

        /// <summary>Saves another TDP to the profile without applying it. Null keeps a value.</summary>
        void SaveNormalSettings(int? tdpMode, int? tdp);

        /// <summary>Applies the settings without saving them to a profile.</summary>
        void Apply(PowerSettings settings, string reason);

        void OnActiveChanged(bool active);
    }

    /// <summary>
    /// Runs the device at full power while an external graphics card is connected: it is docked
    /// then and doesn't need to save power. The user's own settings come back afterwards.
    /// What the user changes in between lasts until the card is gone and isn't saved.
    /// </summary>
    internal sealed class EgpuFullPower
    {
        // The card can be missing for a moment, for example after sleep.
        private const int ChecksUntilGone = 2;

        private readonly IPowerSettingsTarget target;
        private readonly object syncRoot = new object();
        private PowerSettings current;
        private int maximumTdp;
        private bool defaultGameProfileWasActive;
        private int checksWithoutCard;

        public EgpuFullPower(IPowerSettingsTarget target)
        {
            this.target = target;
        }

        public bool Active { get; private set; }

        /// <summary>Call regularly.</summary>
        public void Update(bool cardRunning, bool enabled)
        {
            lock (syncRoot)
            {
                checksWithoutCard = cardRunning ? 0 : Math.Min(checksWithoutCard + 1, ChecksUntilGone);
                bool gone = checksWithoutCard >= ChecksUntilGone;

                if (Active)
                {
                    if (!enabled || gone) Stop(enabled ? "the external graphics card is gone" : "switched off");
                    else CatchUp();
                }
                else if (enabled && cardRunning)
                {
                    // Without the limit the widget hasn't stored the normal settings yet either
                    // (clean install). It would take full power for normal.
                    if (target.MaximumTdp.HasValue) Start();
                }
                else if ((!enabled || gone) && target.StoredModes.Length > 0)
                {
                    // The card was removed while the helper wasn't running.
                    Stop("the external graphics card was removed earlier");
                }
            }
        }

        /// <summary>Call after a profile was applied.</summary>
        public void Reapply(string reason)
        {
            lock (syncRoot)
            {
                if (Active) target.Apply(current, reason);
            }
        }

        /// <summary>
        /// Keeps a change to one of the settings until the card is gone.
        /// Returns false if full power is off, the change belongs in the profile then.
        /// </summary>
        public bool Keep(Action<PowerSettings> change)
        {
            lock (syncRoot)
            {
                if (!Active) return false;
                if (target.DefaultGameProfileActive) return true; // its change, not the user's

                change(current);
                return true;
            }
        }

        /// <summary>
        /// Changes the user's normal settings, which come back when the card is gone. Null keeps
        /// a value. Returns false if full power is off, the values have to be applied then.
        /// </summary>
        public bool ChangeNormalSettings(int? tdpMode, int? tdp, int? powerMode)
        {
            lock (syncRoot)
            {
                if (!Active) return false;

                target.SaveNormalSettings(tdpMode, tdp);
                // A profile doesn't always hold the modes, see Stop.
                var stored = target.StoredModes.Split(',');
                target.StoredModes = string.Format(CultureInfo.InvariantCulture, "{0},{1}",
                    powerMode?.ToString(CultureInfo.InvariantCulture) ?? stored[0],
                    tdpMode?.ToString(CultureInfo.InvariantCulture) ?? (stored.Length > 1 ? stored[1] : ""));
                return true;
            }
        }

        private void Start()
        {
            // Not after a restart with the card connected: our own modes are still in use then.
            if (target.StoredModes.Length == 0)
            {
                target.StoredModes = string.Format(CultureInfo.InvariantCulture, "{0},{1}", target.PowerMode, target.TdpMode);
            }

            current = new PowerSettings
            {
                AutoTdp = false,
                TdpMode = PowerSettings.CustomTdpMode,
                Tdp = target.MaximumTdp.Value,
                CpuBoost = true,
                CpuEpp = 0,
                PowerMode = PowerSettings.BestPerformance,
            };
            maximumTdp = current.Tdp;
            defaultGameProfileWasActive = target.DefaultGameProfileActive;

            // First, so that nothing takes the new values for the user's own.
            Active = true;
            target.OnActiveChanged(true);
            target.Apply(current, "external graphics card connected");
        }

        private void Stop(string reason)
        {
            var normal = target.GetNormalSettings();
            var stored = target.StoredModes.Split(',');
            normal.PowerMode = normal.PowerMode ?? ParseMode(stored[0]);
            if (stored.Length > 1) normal.TdpMode = normal.TdpMode ?? ParseMode(stored[1]);
            target.Apply(normal, reason);
            target.StoredModes = "";

            // Last, for the same reason as above.
            Active = false;
            target.OnActiveChanged(false);
        }

        private static int? ParseMode(string text)
        {
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int mode) ? mode : (int?)null;
        }

        private void CatchUp()
        {
            // A default game profile puts the values back that it found.
            bool defaultGameProfile = target.DefaultGameProfileActive;
            bool profileEnded = defaultGameProfileWasActive && !defaultGameProfile;
            defaultGameProfileWasActive = defaultGameProfile;

            // Follow a new limit, unless the user chose another TDP.
            int maximum = target.MaximumTdp ?? maximumTdp;
            bool newMaximum = maximum != maximumTdp && current.Tdp == maximumTdp;
            if (newMaximum) current.Tdp = maximum;
            maximumTdp = maximum;

            if (profileEnded) target.Apply(current, "default game profile ended");
            else if (newMaximum && !defaultGameProfile) target.Apply(current, "TDP limit changed");
        }
    }
}
