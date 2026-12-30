using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using NLog;
using XboxGamingBarHelper.Services;

namespace XboxGamingBarHelper
{
    /// <summary>
    /// Handles self-elevation via scheduled task to avoid repeated UAC prompts.
    ///
    /// Architecture:
    /// - The setup puts the helper into Program Files, where only administrators can change it
    /// - The scheduled task starts that copy with admin rights, without a UAC prompt
    /// - The widget can only start the copy inside the app package. That one runs the task and
    ///   exits. It never copies files: with admin rights it could be used to swap the helper,
    ///   and without them it can't.
    /// </summary>
    public static class ElevationBootstrapper
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
        private const int ProcessStartTimeoutMs = 5000;

        // Same mutex name Program.cs's --setup path uses (SetupInProgressMutexName) to tell
        // the freshly-spawned deployed helper's AnotherHelperIsAlive() peer-check "the other
        // XboxGamingBarHelper.exe you're seeing is a relaunch bootstrapper, not a duplicate -
        // don't wait for it to exit". Without this, a still-alive bootstrap process here raced
        // against RunTaskNow()'s own 5s mutex-wait below: the new helper would see this process
        // as a peer and wait up to 5s for IT to exit, while this process was simultaneously
        // waiting up to 5s for the new helper's mutex - both timers expire around the same
        // moment and BOTH processes give up and exit, leaving no helper running at all. Only
        // hit when the helper genuinely wasn't running already (so this path actually has to
        // call RunTaskNow), which in practice only happens right after killing the helper - a
        // cold boot's ONLOGON task trigger (or the --setup flow's own copy of this mutex)
        // starts the helper before the widget ever gets here.
        private const string RelaunchInProgressMutexName = "Global\\GoTweaks_SetupInProgress";
        private static Mutex relaunchInProgressMutex;

        // Zombie-setup guard (2026-07-29 field wedge): an elevated --setup launched from
        // the WindowsApps path spun at 100% CPU before ever reaching Main — it never
        // acquired the setup mutex and never logged, so nothing deduped it, and the
        // widget's 15s force-launch escalation piled up ~25 such zombies. The marker
        // file records when we last fired a UAC setup; within the cooldown we refuse
        // to fire another. Lives in the app's folder so uninstall sweeps it.
        private const int SetupLaunchCooldownSeconds = 120;
        private static readonly string SetupLaunchMarkerPath =
            Path.Combine(AppFolders.LocalCache, ".setup_launch");

        /// <summary>
        /// Ensures the helper is running with admin privileges.
        /// Returns true if execution should continue, false if we're relaunching elevated.
        /// </summary>
        public static bool EnsureElevated(string[] args)
        {
            // Debug: Write immediately to see if we even get here
            try
            {
                var debugPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "elevation_debug.txt");
                File.AppendAllText(debugPath, $"{DateTime.Now}: EnsureElevated called, IsAdmin={IsRunningAsAdmin()}\n");
            }
            catch { }

            try
            {
                string exePath = Process.GetCurrentProcess().MainModule?.FileName;
                if (string.IsNullOrEmpty(exePath))
                {
                    Logger.Error("Could not determine executable path");
                    return true; // Continue anyway, may fail later
                }

                // Already running as admin
                if (IsRunningAsAdmin())
                {
                    Logger.Info("Already running as administrator");
                    return true; // Continue with normal execution immediately
                }

                // Not admin - check if setup is needed BEFORE mutex check
                // This ensures we can update even if an old instance is running
                Logger.Info($"Not running as administrator. ExePath={exePath}");
                Logger.Info($"DeployedExePath: {HelperDeploymentService.DeployedExePath}");
                LogManager.Flush(); // Ensure logs are written before checks

                // Debug: Write to a simple file to diagnose non-admin path
                try
                {
                    var debugPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "elevation_debug.txt");
                    var debugInfo = $"{DateTime.Now}: ExePath={exePath}\n" +
                                   $"DeployedExePath={HelperDeploymentService.DeployedExePath}\n" +
                                   $"DeployedExeExists={File.Exists(HelperDeploymentService.DeployedExePath)}\n";
                    File.AppendAllText(debugPath, debugInfo);
                }
                catch { }

                bool deployed = HelperDeploymentService.IsDeployed();
                bool taskConfigured = ScheduledTaskService.IsTaskConfiguredCorrectly();

                // Debug: Write check results
                try
                {
                    var debugPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "elevation_debug.txt");
                    var debugInfo = $"Deployed={deployed}, TaskConfigured={taskConfigured}\n\n";
                    File.AppendAllText(debugPath, debugInfo);
                }
                catch { }

                Logger.Info($"Deployed: {deployed}, Task configured: {taskConfigured}");
                LogManager.Flush(); // Ensure logs are written before decision

                if (!deployed)
                {
                    // The widget shows this too (IsHelperSetupNeeded) and says to run the setup.
                    Logger.Error("The helper in Program Files is missing or doesn't belong to this version. Only the GoTweaks setup can put it there.");
                    LogManager.Flush();
                    return false;
                }

                if (!taskConfigured)
                {
                    // Dedupe before firing UAC. A healthy in-flight setup holds the
                    // Global setup mutex (probe below treats NoReadUp access-denied as
                    // "exists"); a pre-Main zombie holds nothing, so the launch-marker
                    // cooldown is the backstop that stops the every-15s widget
                    // escalation from multiplying stuck setups.
                    if (IsSetupMutexHeld())
                    {
                        Logger.Info("A setup/relaunch process is already in flight (mutex held) — not launching another; exiting");
                        LogManager.Flush();
                        return false;
                    }
                    if (SetupLaunchedRecently())
                    {
                        Logger.Warn($"A setup was launched <{SetupLaunchCooldownSeconds}s ago and hasn't completed — skipping relaunch; exiting");
                        LogManager.Flush();
                        return false;
                    }

                    // The installed helper, not this one: elevating an exe from WindowsApps
                    // spun pre-Main at 100% CPU (2026-07-29 field wedge).
                    Logger.Info("Startup task needed - launching the installed helper with --setup (will trigger UAC)...");
                    StampSetupLaunchMarker();
                    if (LaunchElevatedForSetup(args))
                    {
                        Logger.Info("Launched setup process via UAC, exiting current instance");
                        LogManager.Flush();
                        return false; // Exit this non-elevated instance
                    }

                    Logger.Error("Failed to launch setup - continuing without admin rights (some features may not work)");
                    LogManager.Flush();
                    return true; // Continue anyway, but warn user
                }

                // Helper and task are in place - check for existing instance
                const string mutexName = "Global\\XboxGamingBarHelper_SingleInstance";
                try
                {
                    using (var testMutex = Mutex.OpenExisting(mutexName))
                    {
                        // Mutex exists = another instance is running
                        Logger.Info("Another helper instance is running (mutex exists). Exiting gracefully without elevation.");
                        return false; // Don't continue, don't relaunch
                    }
                }
                catch (WaitHandleCannotBeOpenedException)
                {
                    // Mutex doesn't exist = no other instance running, fall through to
                    // process-enumeration as belt-and-suspenders before firing schtasks.
                    Logger.Debug("No existing helper instance detected (mutex not found)");
                }
                catch (Exception ex)
                {
                    // OpenExisting on a Global\ mutex created by an elevated (High-IL)
                    // helper fails with UnauthorizedAccessException from a Medium-IL
                    // launcher (mandatory integrity policy: NoReadUp). Don't treat that
                    // as "no helper exists" — fall through to process enumeration below.
                    Logger.Debug($"Mutex check inconclusive ({ex.GetType().Name}: {ex.Message}); falling back to process enumeration");
                }

                // Process-enumeration fallback. Same-session XboxGamingBarHelper.exe
                // peers indicate either an alive elevated helper (the common case for
                // a Medium-IL launcher unable to OpenExisting the High-IL mutex) or a
                // zombie helper that released its mutex but didn't fully exit. Either
                // way, do NOT fire schtasks /Run — that would spawn a duplicate.
                try
                {
                    var self = Process.GetCurrentProcess();
                    int selfPid = self.Id;
                    int selfSession = self.SessionId;
                    var peers = Process.GetProcessesByName("XboxGamingBarHelper");
                    var foundPids = new System.Collections.Generic.List<int>();
                    foreach (var p in peers)
                    {
                        try
                        {
                            if (p.Id != selfPid && !p.HasExited && p.SessionId == selfSession)
                            {
                                foundPids.Add(p.Id);
                            }
                        }
                        catch { /* race with process exit */ }
                        finally { try { p.Dispose(); } catch { } }
                    }
                    if (foundPids.Count > 0)
                    {
                        Logger.Info($"Another helper instance is running (PIDs={string.Join(",", foundPids)}). Exiting gracefully without elevation.");
                        return false;
                    }
                }
                catch (Exception ex)
                {
                    Logger.Debug($"Process-enumeration fallback failed: {ex.Message}");
                    // Continue — Main()'s own AnotherHelperIsAlive gate is the final guard.
                }

                // Try to launch via scheduled task (no UAC)
                Logger.Info("Deployment and task are ready, launching via scheduled task (no UAC)...");
                try
                {
                    relaunchInProgressMutex = new Mutex(true, RelaunchInProgressMutexName, out _);
                }
                catch (Exception ex)
                {
                    Logger.Warn($"Could not acquire relaunch-in-progress mutex: {ex.Message} — continuing anyway");
                }
                if (ScheduledTaskService.RunTaskNow())
                {
                    Logger.Info("Launched via scheduled task, exiting current instance");
                    LogManager.Flush();
                    return false; // Exit this non-elevated instance
                }

                Logger.Warn("Failed to launch via task, falling back to UAC elevation");
                if (LaunchElevatedForSetup(args))
                {
                    Logger.Info("Launched setup process via UAC, exiting current instance");
                    LogManager.Flush();
                    return false;
                }

                Logger.Error("Failed to elevate - continuing without admin rights (some features may not work)");
                LogManager.Flush();
                return true; // Continue anyway, but warn user
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error in elevation bootstrapper");
                return true; // Continue anyway on error
            }
        }

        /// <summary>
        /// Creates the scheduled task. Called from Program.cs when --setup flag is present,
        /// after the setup has put the files in place. Returns true if it succeeded.
        /// </summary>
        public static bool PerformSetup()
        {
            // Debug file for tracing setup issues (independent of NLog)
            var debugPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "setup_debug.txt");
            void DebugLog(string msg) { try { File.AppendAllText(debugPath, $"{DateTime.Now}: {msg}\n"); } catch { } }

            try
            {
                DebugLog($"PerformSetup started, IsAdmin={IsRunningAsAdmin()}");

                if (!IsRunningAsAdmin())
                {
                    Logger.Error("PerformSetup called without admin privileges");
                    DebugLog("ERROR: Not admin");
                    return false;
                }

                Logger.Info("=== Starting Setup ===");
                DebugLog($"Version: {HelperDeploymentService.GetCurrentPackageVersion()}");
                Logger.Info($"Package version: {HelperDeploymentService.GetCurrentPackageVersion()}");

                // The task gives admin rights to the file it points to, so only to that one.
                if (!HelperDeploymentService.IsRunningFromDeployedLocation())
                {
                    Logger.Error($"Only {HelperDeploymentService.DeployedExePath} can be set up");
                    DebugLog("ERROR: Not running from the installed location");
                    return false;
                }

                Logger.Info("Creating scheduled task...");
                DebugLog("Creating task...");
                if (!ScheduledTaskService.CreateOrUpdateTask())
                {
                    Logger.Error("Failed to create scheduled task");
                    DebugLog("ERROR: CreateOrUpdateTask returned false");
                    return false;
                }
                Logger.Info("Scheduled task created successfully");
                DebugLog("Task created OK");

                // Note: After setup, we EXIT and let the widget relaunch the helper.
                // The relaunched helper will detect setup is complete and run via scheduled task.
                // This is cleaner than having the UAC-launched helper continue running.
                Logger.Info("Setup complete - will exit and let widget relaunch");
                Logger.Info("=== Setup Complete ===");
                DebugLog("=== Setup Complete ===");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error during setup");
                DebugLog($"EXCEPTION: {ex.Message}\n{ex.StackTrace}");
                return false;
            }
        }

        /// <summary>
        /// True when the Global setup/relaunch mutex exists — a setup or relaunch is in
        /// flight. From this Medium-IL bootstrap, OpenExisting on a mutex created by a
        /// High-IL setup process throws UnauthorizedAccessException (mandatory integrity
        /// policy: NoReadUp) — that still proves the mutex EXISTS, so it counts as held.
        /// </summary>
        private static bool IsSetupMutexHeld()
        {
            try
            {
                using (Mutex.OpenExisting(RelaunchInProgressMutexName))
                {
                    return true;
                }
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
            catch (Exception ex)
            {
                Logger.Debug($"Setup mutex probe failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// True when a UAC setup launch was stamped within the cooldown window. Catches
        /// the pre-Main zombie setups that never acquire the mutex: without this, every
        /// widget force-launch (~15s) fires another UAC setup on top of the stuck one.
        /// </summary>
        private static bool SetupLaunchedRecently()
        {
            try
            {
                if (!File.Exists(SetupLaunchMarkerPath))
                {
                    return false;
                }
                var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(SetupLaunchMarkerPath);
                return age >= TimeSpan.Zero && age < TimeSpan.FromSeconds(SetupLaunchCooldownSeconds);
            }
            catch (Exception ex)
            {
                Logger.Debug($"Setup launch marker probe failed: {ex.Message}");
                return false;
            }
        }

        private static void StampSetupLaunchMarker()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SetupLaunchMarkerPath));
                File.WriteAllText(SetupLaunchMarkerPath, DateTime.UtcNow.ToString("o"));
            }
            catch (Exception ex)
            {
                Logger.Debug($"Could not stamp setup launch marker: {ex.Message}");
            }
        }

        /// <summary>
        /// Checks if the current process is running with administrator privileges.
        /// </summary>
        public static bool IsRunningAsAdmin()
        {
            try
            {
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    var principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error checking admin status");
                return false;
            }
        }

        /// <summary>
        /// Launches the installed helper with --setup flag and UAC elevation.
        /// </summary>
        private static bool LaunchElevatedForSetup(string[] args)
        {
            string exePath = HelperDeploymentService.DeployedExePath;
            try
            {
                // Build arguments: original args + --setup flag
                var argsList = args.Where(a => a != "--setup").ToList();
                argsList.Add("--setup");
                string arguments = string.Join(" ", argsList);

                var startInfo = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = arguments,
                    UseShellExecute = true,
                    Verb = "runas" // This triggers UAC
                };

                Logger.Info($"Launching with UAC: {exePath} {arguments}");
                var process = Process.Start(startInfo);
                return process != null;
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                // User cancelled UAC prompt
                Logger.Warn("User cancelled UAC elevation prompt");
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error launching elevated setup process");
                return false;
            }
        }

    }
}
