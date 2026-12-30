using NLog;
using Shared.Constants;
using Shared.Data;
using Shared.IPC;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.System;
using Windows.UI.Input.Preview.Injection;
using XboxGamingBarHelper.AMD;
using XboxGamingBarHelper.Core;
using XboxGamingBarHelper.ControllerEmulation;
using XboxGamingBarHelper.Devices.Libraries.GPD;
using XboxGamingBarHelper.Devices.Libraries.Legion;
using XboxGamingBarHelper.LosslessScaling;
using XboxGamingBarHelper.OnScreenDisplay;
using XboxGamingBarHelper.Performance;
using XboxGamingBarHelper.Power;
using XboxGamingBarHelper.Profile;
using XboxGamingBarHelper.RTSS;
using XboxGamingBarHelper.Settings;
using XboxGamingBarHelper.Systems;
using XboxGamingBarHelper.AutoTDP;
using XboxGamingBarHelper.DefaultGameProfiles;
using XboxGamingBarHelper.Labs;
using Shared.Enums;

namespace XboxGamingBarHelper
{
    internal partial class Program
    {

        /// <summary>
        /// Whether Windows still has the app. The helper is in Program Files, so it is still there
        /// when the app was removed in the Windows settings instead of with the uninstaller.
        /// </summary>
        private static bool IsPackageInstalled()
        {
            try
            {
                // Quick answer for the normal case: Windows removes this folder with the app. It
                // is missing for a moment while the app is reset, so then Windows is asked too.
                if (Directory.Exists(Services.AppFolders.LocalState)) return true;

                int count = 0, length = 0;
                int result = GetPackagesByPackageFamily(Services.AppFolders.PackageFamilyName, ref count, IntPtr.Zero, ref length, IntPtr.Zero);
                return result != 0 || count > 0;
            }
            catch
            {
                return true; // Can't check, assume installed
            }
        }

        // Without room for the names it returns 0 only if there are none (else 122, buffer too small).
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetPackagesByPackageFamily(string familyName, ref int count, IntPtr fullNames, ref int bufferLength, IntPtr buffer);

        /// <summary>
        /// Periodic check for package uninstallation.
        /// If uninstalled, cleans up the scheduled task and exits.
        /// </summary>
        private static void CheckForPackageUninstall()
        {
            if ((DateTime.Now - lastUninstallCheck).TotalMilliseconds < UninstallCheckIntervalMs)
                return;

            lastUninstallCheck = DateTime.Now;

            if (IsPackageInstalled()) return;

            RemoveLeftoversOfUninstalledPackage();
            _isShuttingDown = true;
            Environment.Exit(0);
        }

        /// <summary>
        /// Removes the startup task and the files that are left when only the app was removed.
        /// The helper has to exit after this.
        /// </summary>
        private static void RemoveLeftoversOfUninstalledPackage()
        {
            Logger.Info("=== Package uninstall detected! Cleaning up... ===");
            try
            {
                Services.ScheduledTaskService.RemoveTask();
                Services.ScheduledTaskService.RemoveLegacyTaskIfExists();
                DeleteHeartbeatFile();
                DeleteFilesAfterExit();
                Logger.Info("Cleanup complete. Exiting helper.");
                LogManager.Flush();
            }
            catch (Exception ex)
            {
                Logger.Error($"Error during uninstall cleanup: {ex.Message}");
            }
        }

        /// <summary>
        /// Deletes the helper and what is left of the app's folder (this process has the log open)
        /// as soon as this process is gone. The commands are passed directly: a script file in the
        /// temp folder could be changed by other programs before it runs with admin rights.
        /// </summary>
        private static void DeleteFilesAfterExit()
        {
            // Not Remove-Item, which can follow links out of the folder.
            string command = $"Wait-Process -Id {Process.GetCurrentProcess().Id} -Timeout 30 -ErrorAction SilentlyContinue; Start-Sleep 3; " +
                $"foreach ($folder in '{Services.AppFolders.Package.Replace("'", "''")}', '{Services.AppFolders.Helper.Replace("'", "''")}') " +
                "{ try { [IO.Directory]::Delete($folder, $true) } catch { } }";
            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -Command \"{command}\"",
                WorkingDirectory = Environment.SystemDirectory, // not one of the folders to delete
                UseShellExecute = false,
                CreateNoWindow = true,
            })?.Dispose();
        }
    }
}
