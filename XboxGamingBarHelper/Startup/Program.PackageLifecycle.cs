using Microsoft.Win32;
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
        private const string SetupMutexName = "GoTweaksSetup"; // SetupMutex in GoTweaks.iss

        /// <summary>
        /// Whether Windows still has the app. The helper is in Program Files, so it is still there
        /// after the app was removed in the Windows settings or the Start menu.
        /// </summary>
        private static bool IsPackageInstalled()
        {
            try
            {
                // Not the folder of the app: what is still running could have made it again.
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
        /// Periodic check for package uninstallation. If the app is missing twice in a row, removes
        /// the rest of GoTweaks and exits.
        /// </summary>
        private static void CheckForPackageUninstall()
        {
            if ((DateTime.Now - lastUninstallCheck).TotalMilliseconds < UninstallCheckIntervalMs)
                return;

            lastUninstallCheck = DateTime.Now;

            bool isMissing = !IsPackageInstalled();
            bool isGone = isMissing && wasPackageMissing;
            wasPackageMissing = isMissing;
            if (!isGone || !RemoveLeftoversOfUninstalledPackage()) return;

            _isShuttingDown = true;
            Environment.Exit(0);
        }

        /// <summary>
        /// Removes the rest of GoTweaks when only the app was removed, which is all that Windows
        /// does. Its entry is the only one in the list of installed apps, so this is the normal way
        /// to uninstall. The helper has to exit after this.
        /// </summary>
        /// <returns>False if the setup is running, which may be installing the app again.</returns>
        private static bool RemoveLeftoversOfUninstalledPackage()
        {
            if (IsSetupRunning()) return false;

            Logger.Info("=== Package uninstall detected! Cleaning up... ===");
            try
            {
                DeleteHeartbeatFile();
                string uninstaller = GetUninstaller();
                if (uninstaller != null)
                {
                    // Puts the changed Windows settings back and removes everything else. It closes
                    // this helper and its task, so it can't be a child process.
                    Services.GoTweaksUpdateService.RunInOwnTask(uninstaller, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART");
                }
                else
                {
                    Services.ScheduledTaskService.RemoveTask();
                    Services.ScheduledTaskService.RemoveLegacyTaskIfExists();
                    DeleteFilesAfterExit();
                }
                Logger.Info("Cleanup started. Exiting helper.");
                LogManager.Flush();
            }
            catch (Exception ex)
            {
                // The startup task is still there, so the next sign-in tries it again.
                Logger.Error($"Error during uninstall cleanup: {ex.Message}");
            }
            return true;
        }

        private static bool IsSetupRunning()
        {
            try
            {
                if (!Mutex.TryOpenExisting(SetupMutexName, out var mutex)) return false;
                mutex.Dispose();
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return true; // it exists
            }
        }

        /// <summary>The uninstaller that belongs to the setup, or null without the setup.</summary>
        private static string GetUninstaller()
        {
            using (var key = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{C584773D-5645-497C-B536-10E0C73FFF36}_is1"))
            {
                string path = (key?.GetValue("UninstallString") as string)?.Trim('"');
                return path != null && File.Exists(path) ? path : null;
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
