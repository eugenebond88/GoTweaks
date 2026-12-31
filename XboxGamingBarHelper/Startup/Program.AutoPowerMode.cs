using System.Diagnostics;
using XboxGamingBarHelper.Power;
using XboxGamingBarHelper.PresentMon;

namespace XboxGamingBarHelper
{
    internal partial class Program
    {
        // Power mode "Auto", see AutoPowerMode.

        // Windows can refuse a mode, for example while Energy Saver is on. Don't insist every second.
        private const double PowerModeRetrySeconds = 30;

        private static readonly AutoPowerMode autoPowerMode = new AutoPowerMode(text => Logger.Info("Auto power mode: " + text));
        private static readonly FrameLimitJudge autoPowerJudge = new FrameLimitJudge();
        private static readonly Stopwatch autoPowerClock = Stopwatch.StartNew();
        private static bool autoPowerRunning;
        private static int autoPowerUpdate;
        private static double autoPowerNextTry;

        /// <summary>For the overlay, null while the power mode isn't Auto.</summary>
        internal static AutoPowerMode ActiveAutoPowerMode => autoPowerRunning ? autoPowerMode : null;

        /// <summary>Called once a second from the main loop.</summary>
        private static void UpdateAutoPowerMode()
        {
            if (powerManager == null) return;
            if (powerManager.OSPowerMode.Value != PowerManager.AutoPowerModeValue)
            {
                autoPowerRunning = false;
                powerManager.CPUBoost.UseInAuto(false);
                return;
            }

            double now = autoPowerClock.Elapsed.TotalSeconds;
            int modeInUse = PowerManager.GetOSPowerMode();
            if (!autoPowerRunning)
            {
                autoPowerRunning = true;
                autoPowerNextTry = 0;
                autoPowerMode.Start(now, modeInUse >= 0 ? modeInUse : AutoPowerMode.Balanced);
            }

            int mode = autoPowerMode.Mode;
            bool isNew = autoPowerMode.Update(now, ReadGameLoad()) != mode;
            mode = autoPowerMode.Mode;
            if (modeInUse != mode && (isNew || now >= autoPowerNextTry))
            {
                // Also when Windows changed it: it keeps one mode for the charger and one for the battery.
                autoPowerNextTry = now + PowerModeRetrySeconds;
                powerManager.OSPowerMode.UseInAuto(mode);
            }
            powerManager.OSPowerModeInUse.Show(mode);
            powerManager.CPUBoost.UseInAuto(autoPowerMode.Boost);
        }

        private static GameLoad ReadGameLoad()
        {
            var game = systemManager?.RunningGame?.Value;
            var load = new GameLoad
            {
                Game = game?.IsValid() == true ? game.Value.GameId.Path : null,
                IsInFront = game?.IsForeground == true,
                HasExternalGpu = egpuManager?.CardRunning == true,
                IsAutoTdpOn = autoTDPManager?.Enabled?.Value == true,
                CanBoost = !powerManager.CPUBoost.Value,
                RefreshMs = ConfiguredPanelHz > 0 ? 1000.0 / ConfiguredPanelHz : 0,
            };

            var frames = PresentMonMetrics;
            if (load.Game == null || frames == null || !frames.IsLive(3000)) return load;

            int update = frames.UpdateCount;
            if (update == autoPowerUpdate) return load;
            autoPowerUpdate = update;

            frames.GetRates(out double rendered, out double displayed);
            autoPowerJudge.Update(frames.GpuBusyPct, frames.BusiestThreadPct, frames.AllThreadsPct, frames.CpuBusyPct,
                frames.IsFrameGeneration, rendered, displayed, rtssManager?.FPSLimit?.Value ?? 0);
            load.IsNew = true;
            load.Limit = autoPowerJudge.Limit;
            load.Spare = autoPowerJudge.Margin;
            load.BusiestThread = frames.BusiestThreadPct;
            load.FrameTimes = frames.FrameTimes;
            load.CpuWatts = performanceManager?.CPUWattage?.Value ?? 0;
            load.GpuWatts = performanceManager?.GPUWattage?.Value ?? 0;
            return load;
        }

        /// <summary>Without the helper nothing would change the mode and boost again.</summary>
        private static void StopAutoPowerMode()
        {
            if (!autoPowerRunning) return;
            if (autoPowerMode.Boost) Logger.Info("Auto power mode: CPU boost off, the helper is closing");
            powerManager?.CPUBoost.UseInAuto(false);
            if (autoPowerMode.Mode == AutoPowerMode.Balanced) return;
            Logger.Info("Auto power mode: Balanced, the helper is closing");
            powerManager?.OSPowerMode.UseInAuto(AutoPowerMode.Balanced);
        }
    }
}
