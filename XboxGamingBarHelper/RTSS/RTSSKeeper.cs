using NLog;
using Shared.Utilities;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using XboxGamingBarHelper.RTSS.Styles;
using XboxGamingBarHelper.Services;
using XboxGamingBarHelper.Settings;
using XboxGamingBarHelper.Windows;

namespace XboxGamingBarHelper.RTSS
{
    /// <summary>
    /// Starts RTSS when something in GoTweaks needs it and closes it when nothing does any more.
    /// Only closes the one it started itself: another one belongs to the user or another program.
    /// </summary>
    internal class RTSSKeeper
    {
        // Process id and start time. Saved, because the helper can restart while RTSS keeps running.
        private const string StartedSetting = "StartedRTSS";

        // Its main window, which is hidden while only the tray icon shows. Closing it ends RTSS.
        private const string MainWindowTitle = "RivaTunerStatisticsServer";

        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        // The overlay tile passes through Off, and changing games can take the FPS limit away for a moment.
        internal TimeSpan CloseDelay = TimeSpan.FromSeconds(30);
        // With "Send to tray on close" on in RTSS, asking it to close does nothing.
        internal TimeSpan ForceDelay = TimeSpan.FromSeconds(5);
        internal TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

        private readonly string overlayName;
        private readonly Stopwatch sinceStart = new Stopwatch();
        private readonly Stopwatch sinceUnneeded = new Stopwatch();
        private readonly Stopwatch sinceClose = new Stopwatch();
        private string started;

        public RTSSKeeper(string overlayName)
        {
            this.overlayName = overlayName;
            LocalSettingsHelper.TryGetValue(StartedSetting, out started);
        }

        /// <param name="isRunning">RTSS runs and had the time to start.</param>
        /// <param name="isInGame">Only asked when RTSS would be closed.</param>
        public void Update(bool isNeeded, bool isRunning, Func<bool> isInGame)
        {
            if (isNeeded)
            {
                sinceUnneeded.Reset();
                sinceClose.Reset();
                if (isRunning) sinceStart.Reset();
                else Start();
                return;
            }

            sinceStart.Reset();
            try
            {
                CloseWhenUnneeded(isInGame);
            }
            catch (Exception ex)
            {
                Logger.Debug($"Could not check whether RTSS can close: {ex.Message}");
            }
        }

        private void CloseWhenUnneeded(Func<bool> isInGame)
        {
            using (var rtss = FindStarted())
            {
                if (rtss == null)
                {
                    if (sinceClose.IsRunning) Logger.Info("RTSS closed");
                    sinceUnneeded.Reset();
                    sinceClose.Reset();
                }
                else if (sinceClose.IsRunning)
                {
                    if (sinceClose.Elapsed >= ForceDelay) Kill(rtss);
                }
                else if (isInGame() || IsUsedByOthers(rtss))
                {
                    sinceUnneeded.Reset();
                }
                else if (!sinceUnneeded.IsRunning)
                {
                    sinceUnneeded.Restart();
                }
                else if (sinceUnneeded.Elapsed >= CloseDelay)
                {
                    Logger.Info("Nothing needs RTSS any more, closing it");
                    User32.CloseWindow(MainWindowTitle, rtss.Id);
                    sinceClose.Restart();
                }
            }
        }

        private void Start()
        {
            string path = RTSSHelper.ExecutablePath();
            // It may be starting, or closing because nothing needed it a moment ago.
            if (IsAnyRunning(Path.GetFileNameWithoutExtension(path))) return;
            if (sinceStart.IsRunning && sinceStart.Elapsed < RetryDelay) return;

            sinceStart.Restart();
            try
            {
                Logger.Info("Starting RTSS");
                using (var process = ProgramLauncher.StartElevated(path))
                {
                    Remember(Describe(process));
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Failed to start RTSS.");
            }
        }

        private void Remember(string process)
        {
            started = process;
            if (process == null) LocalSettingsHelper.Remove(StartedSetting);
            else LocalSettingsHelper.SetValue(StartedSetting, process);
        }

        private static string Describe(Process process) => $"{process.Id} {process.StartTime.ToFileTimeUtc()}";

        /// <returns>The RTSS started here, null if it doesn't run any more.</returns>
        private Process FindStarted()
        {
            if (started == null) return null;

            Process process = null;
            try
            {
                process = Process.GetProcessById(int.Parse(started.Split(' ')[0]));
                // Windows gives the id to another program later.
                if (Describe(process) == started) return process;
            }
            catch (Exception ex)
            {
                Logger.Debug($"The RTSS started here is gone: {ex.Message}");
            }
            process?.Dispose();
            Remember(null);
            return null;
        }

        private bool IsUsedByOthers(Process rtss)
        {
            // The user has its window open.
            if (rtss.MainWindowHandle != IntPtr.Zero) return true;
            if (IsAnyRunning("MSIAfterburner")) return true;
            return OverlaySlot.IsUsedByOthers(overlayName);
        }

        private static void Kill(Process rtss)
        {
            Logger.Info("RTSS didn't close, ending it");
            string folder = Path.GetDirectoryName(RTSSHelper.ExecutablePath());
            try { rtss.Kill(); }
            catch (Exception ex) { Logger.Warn($"Could not end RTSS: {ex.Message}"); }

            // It normally ends these itself.
            foreach (string name in new[] { "RTSSHooksLoader64", "EncoderServer", "EncoderServer64" })
            {
                foreach (var process in Process.GetProcessesByName(name))
                {
                    using (process)
                    {
                        try
                        {
                            if (string.Equals(Path.GetDirectoryName(process.MainModule.FileName), folder, StringComparison.OrdinalIgnoreCase)) process.Kill();
                        }
                        catch (Exception ex)
                        {
                            Logger.Debug($"Could not end {name}: {ex.Message}");
                        }
                    }
                }
            }
        }

        private static bool IsAnyRunning(string name)
        {
            var processes = Process.GetProcessesByName(name);
            foreach (var process in processes) process.Dispose();
            return processes.Any();
        }
    }
}
