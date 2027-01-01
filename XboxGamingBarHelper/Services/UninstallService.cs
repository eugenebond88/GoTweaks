using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Microsoft.Win32;
using Nefarius.Drivers.HidHide;
using NLog;

namespace XboxGamingBarHelper.Services
{
    /// <summary>
    /// One-shot "--uninstall" mode: restores everything GoTweaks changed on the
    /// system so an uninstall actually leaves the machine the way we found it
    /// (inspired by Handheld Companion 0.31's OEM/driver-stack restoration).
    ///
    /// Always: stop peer helpers, put the saved system settings back (CPU boost,
    /// EPP, power mode, timeouts), clear our HidHide rules (the #1 "GoTweaks
    /// broke my controller after uninstall" leftover), sweep phantom virtual
    /// pads, remove the scheduled task. The files of the helper are deleted by
    /// the uninstaller afterwards, because this runs from them.
    ///
    /// With "--remove-drivers": additionally uninstall PawnIO, ViGEmBus and
    /// usbip-win2 via their registered uninstallers. Opt-in because those
    /// drivers are shared infrastructure — RTSS/FanControl use PawnIO,
    /// DS4Windows uses ViGEmBus — and ripping them out under another tool is
    /// worse than leaving them. GoTweaks itself no longer installs PawnIO
    /// and ViGEmBus, older versions did.
    /// </summary>
    internal static class UninstallService
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        public static void Run(bool removeDrivers)
        {
            Logger.Info($"=== GoTweaks uninstall restoration (removeDrivers={removeDrivers}) ===");

            Step("stop peer helper processes", StopPeerHelpers);
            Step("restore saved system settings", RestoreSavedSettings);
            Step("restore HidHide state", RestoreHidHide);
            Step("restore Windows Dynamic Lighting", WindowsDynamicLighting.Restore);
            Step("restore Windows Game Mode", WindowsGameMode.Restore);
            Step("sweep phantom virtual pads", () =>
            {
                ControllerEmulation.Viiper.ViiperPnpCleanup.CleanupPresentViiperPhantomsBlocking();
                ControllerEmulation.Viiper.ViiperPnpCleanup.CleanupPresentVigemPhantomsBlocking();
                ControllerEmulation.Viiper.ViiperPnpCleanup.CleanupAllKnownGhosts();
            });
            Step("remove scheduled task", ScheduledTaskService.RemoveTask);
            Step("delete settings of old versions", Settings.OldUserSettings.Delete);

            if (removeDrivers)
            {
                Step("uninstall PawnIO", () => UninstallByDisplayName("PawnIO"));
                Step("uninstall ViGEmBus", () => UninstallByDisplayName("ViGEm Bus Driver"));
                Step("uninstall usbip-win2", () => UninstallByDisplayName("USBip"));
            }

            Logger.Info("=== Uninstall restoration complete ===");
        }

        private static void Step(string name, Action action)
        {
            try
            {
                Logger.Info($"Uninstall step: {name}");
                action();
            }
            catch (Exception ex)
            {
                Logger.Warn($"Uninstall step '{name}' failed (continuing): {ex.Message}");
            }
        }

        // Has to run after the peers are gone: a live helper would apply its profile again.
        private static void RestoreSavedSettings()
        {
            var results = new StringBuilder();
            SystemRestoreService.RestoreSavedValues(results);
            Logger.Info($"Saved system settings:{Environment.NewLine}{results}");
        }

        private static void StopPeerHelpers()
        {
            int self = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcessesByName("XboxGamingBarHelper"))
            {
                using (p)
                {
                    if (p.Id == self) continue;
                    try
                    {
                        Logger.Info($"Stopping helper process PID {p.Id}");
                        p.Kill();
                        p.WaitForExit(5000);
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn($"Could not stop PID {p.Id}: {ex.Message}");
                    }
                }
            }
        }

        /// <summary>
        /// Removes the HidHide entries GoTweaks created: blocked Legion
        /// controller instance IDs (VID 17EF tablets, VID 1A86 Go S) and any
        /// application-path registrations pointing at our install. If the
        /// blocked list ends up empty, deactivate cloaking so a hidden
        /// controller can never survive us. HidHide itself stays installed
        /// (shared with DS4Windows etc.) unless --remove-drivers.
        /// </summary>
        internal static void RestoreHidHide()
        {
            var service = OpenHidHide();
            if (service == null) return;

            var blocked = (service.BlockedInstanceIds ?? Enumerable.Empty<string>()).ToList();
            foreach (var id in blocked)
            {
                string lower = id?.ToLowerInvariant() ?? "";
                if (lower.Contains("vid_17ef") || lower.Contains("vid_1a86"))
                {
                    try
                    {
                        service.RemoveBlockedInstanceId(id);
                        Logger.Info($"HidHide: unblocked {id}");
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn($"HidHide: failed to unblock {id}: {ex.Message}");
                    }
                }
            }

            RemoveHidHideApps(service, path =>
            {
                string lower = path.ToLowerInvariant();
                return lower.Contains("gotweaks") || lower.Contains("xboxgamingbar") || lower.Contains("playandbuildcustom");
            });

            try
            {
                var remaining = (service.BlockedInstanceIds ?? Enumerable.Empty<string>()).ToList();
                if (remaining.Count == 0 && service.IsActive)
                {
                    service.IsActive = false;
                    Logger.Info("HidHide: cloaking deactivated (blocked list empty)");
                }
                else if (remaining.Count > 0)
                {
                    Logger.Info($"HidHide: left active - {remaining.Count} non-GoTweaks blocked entr{(remaining.Count == 1 ? "y" : "ies")} remain");
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"HidHide: final state check failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Takes programs off HidHide's list of programs that still see hidden controllers.
        /// </summary>
        internal static void UnregisterFromHidHide(Func<string, bool> matches)
        {
            var service = OpenHidHide();
            if (service != null) RemoveHidHideApps(service, matches);
        }

        private static HidHideControlService OpenHidHide()
        {
            try
            {
                var service = new HidHideControlService();
                if (service.IsInstalled) return service;
                Logger.Info("HidHide not installed - nothing to restore");
            }
            catch (Exception ex)
            {
                Logger.Info($"HidHide API unavailable ({ex.Message}) - nothing to restore");
            }
            return null;
        }

        private static void RemoveHidHideApps(HidHideControlService service, Func<string, bool> matches)
        {
            foreach (var path in (service.ApplicationPaths ?? Enumerable.Empty<string>()).ToList())
            {
                if (path == null || !matches(path)) continue;
                try
                {
                    service.RemoveApplicationPath(path);
                    Logger.Info($"HidHide: deregistered app {path}");
                }
                catch (Exception ex)
                {
                    // The API refuses every change while any listed file is missing.
                    if (ControllerEmulation.ControllerSuppressionManager.UnregisterApplicationWithCli(path))
                        Logger.Info($"HidHide: deregistered app {path} via CLI");
                    else
                        Logger.Warn($"HidHide: failed to deregister {path}: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Runs the registered uninstaller for an installed product whose
        /// DisplayName starts with <paramref name="displayNamePrefix"/>.
        /// Prefers QuietUninstallString; falls back to UninstallString with a
        /// best-effort silent flag (msiexec → /qn, InnoSetup/other → /VERYSILENT).
        /// </summary>
        private static void UninstallByDisplayName(string displayNamePrefix)
        {
            var uninstallRoots = new[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
            };

            foreach (var root in uninstallRoots)
            {
                using (var key = Registry.LocalMachine.OpenSubKey(root))
                {
                    if (key == null) continue;
                    foreach (var subName in key.GetSubKeyNames())
                    {
                        using (var sub = key.OpenSubKey(subName))
                        {
                            string displayName = sub?.GetValue("DisplayName") as string;
                            if (string.IsNullOrEmpty(displayName) ||
                                !displayName.StartsWith(displayNamePrefix, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            string quiet = sub.GetValue("QuietUninstallString") as string;
                            string loud = sub.GetValue("UninstallString") as string;
                            string command = !string.IsNullOrEmpty(quiet) ? quiet : AppendSilentFlag(loud);
                            if (string.IsNullOrEmpty(command))
                            {
                                Logger.Warn($"'{displayName}' found but has no uninstall string");
                                return;
                            }

                            Logger.Info($"Uninstalling '{displayName}': {command}");
                            RunCommand(command);
                            return;
                        }
                    }
                }
            }

            Logger.Info($"'{displayNamePrefix}' not found in the uninstall registry - skipping");
        }

        private static string AppendSilentFlag(string uninstallString)
        {
            if (string.IsNullOrEmpty(uninstallString)) return null;
            if (uninstallString.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // /I in registered strings means "modify"; force uninstall + quiet.
                return uninstallString.Replace("/I", "/X").Replace("/i", "/X") + " /qn /norestart";
            }
            return uninstallString + " /VERYSILENT /SUPPRESSMSGBOXES /NORESTART";
        }

        private static void RunCommand(string command)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c {command}",
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                };
                using (var p = Process.Start(psi))
                {
                    if (p != null && !p.WaitForExit(180000))
                    {
                        Logger.Warn("Uninstaller timed out after 3 minutes");
                        try { p.Kill(); } catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"Uninstaller run failed: {ex.Message}");
            }
        }
    }
}
