using NLog;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using XboxGamingBarHelper.ControllerEmulation;
using XboxGamingBarHelper.Windows;

namespace XboxGamingBarHelper.Services
{
    /// <summary>
    /// Game Bar reads some settings only when it starts, and goes on running in the background
    /// after it was closed. This ends it then. Windows starts it again when it is opened.
    /// </summary>
    internal static class GameBarRestart
    {
        private const int CheckIntervalMs = 2000;
        private const int ClosedChecks = 2; // in a row, so that the closing animation is over

        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
        private static readonly object SyncRoot = new object();
        private static DateTime? wantedSince; // null when there is nothing to do

        /// <summary>Ends Game Bar as soon as it is closed. It can take as long as the user wants.</summary>
        public static void WhenClosed()
        {
            lock (SyncRoot)
            {
                bool isWaiting = wantedSince.HasValue;
                wantedSince = DateTime.Now;
                if (isWaiting) return;
            }
            Logger.Info("Game Bar will restart once it is closed");
            _ = Task.Run(WaitAndEndAsync);
        }

        private static async Task WaitAndEndAsync()
        {
            int closed = 0;
            while (true)
            {
                await Task.Delay(CheckIntervalMs);
                try
                {
                    lock (SyncRoot)
                    {
                        closed = IsInUse() ? 0 : closed + 1;
                        if (closed < ClosedChecks) continue;
                        EndOlderThan(wantedSince.Value);
                        wantedSince = null;
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn($"Could not restart Game Bar: {ex.Message}");
                    lock (SyncRoot) wantedSince = null;
                    return;
                }
            }
        }

        /// <summary>
        /// True while it is open or records, or while one of its own widgets or ours is pinned.
        /// </summary>
        private static bool IsInUse()
        {
            if (ControllerEmulationManager.IsForegroundXboxGameBarProcess()) return true;
            var recorders = Process.GetProcessesByName("bcastdvr");
            foreach (var recorder in recorders) recorder.Dispose();
            return recorders.Length > 0 || User32.HasShownWindow("GameBar", "XboxGamingBar");
        }

        private static void EndOlderThan(DateTime time)
        {
            var processes = new List<Process>();
            foreach (string name in new[] { "GameBar", "GameBarFTServer" }) processes.AddRange(Process.GetProcessesByName(name));
            foreach (var process in processes)
            {
                using (process)
                {
                    try
                    {
                        if (process.StartTime >= time) continue; // it has read the new settings
                        process.Kill();
                        process.WaitForExit(5000);
                        Logger.Info($"Ended {process.ProcessName} ({process.Id}), so that it starts with the new settings");
                    }
                    catch (InvalidOperationException)
                    {
                        // It has ended meanwhile
                    }
                }
            }
        }
    }
}
