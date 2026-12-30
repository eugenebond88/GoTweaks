using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using NLog;

namespace XboxGamingBarHelper.Services
{
    /// <summary>
    /// Knows the installed copy of the helper, the one that runs with admin rights.
    ///
    /// It is in Program Files, because anyone who can change its files gets admin rights at the
    /// next start. Only the setup puts it there (Copy-HelperFiles in Setup-GoTweaks.ps1). The
    /// copy inside the app package only starts this one, see <see cref="ElevationBootstrapper"/>.
    /// </summary>
    public static class HelperDeploymentService
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private const string HelperExeName = "XboxGamingBarHelper.exe";

        /// <summary>
        /// Path of the installed helper. It stays the same across updates.
        /// </summary>
        public static readonly string DeployedExePath = Path.Combine(AppFolders.Helper, HelperExeName);

        // Written last by the setup, so it is missing when the files are incomplete.
        private static readonly string VersionFilePath = Path.Combine(AppFolders.Helper, ".version");

        // Up to 0.3.2832 the helper was here, where every program of the user could change it.
        private static readonly string OldHelperFolder = Path.Combine(AppFolders.LocalCache, "GoTweaks", "Helper");

        /// <summary>
        /// Gets the current package version from MSIX
        /// </summary>
        public static string GetCurrentPackageVersion()
        {
            try
            {
                var package = global::Windows.ApplicationModel.Package.Current;
                var version = package.Id.Version;
                return $"{version.Major}.{version.Minor}.{version.Build}.{version.Revision}";
            }
            catch (Exception ex)
            {
                Logger.Debug($"Could not get package version (not running in MSIX?): {ex.Message}");
                // Fall back to assembly version
                try
                {
                    var assembly = Assembly.GetExecutingAssembly();
                    var version = assembly.GetName().Version;
                    return version?.ToString() ?? "0.0.0.0";
                }
                catch
                {
                    return "0.0.0.0";
                }
            }
        }

        /// <summary>
        /// Version of the installed helper, null if it is missing or incomplete.
        /// </summary>
        public static string GetDeployedVersion()
        {
            try
            {
                if (File.Exists(DeployedExePath) && File.Exists(VersionFilePath))
                    return File.ReadAllText(VersionFilePath).Trim();
            }
            catch (Exception ex)
            {
                Logger.Warn($"Could not read {VersionFilePath}: {ex.Message}");
            }
            return null;
        }

        /// <summary>
        /// Whether the installed helper is there and belongs to this version of the app.
        /// </summary>
        public static bool IsDeployed()
        {
            string deployed = GetDeployedVersion();
            string current = GetCurrentPackageVersion();
            Logger.Info($"Installed helper: {deployed ?? "missing"}, app: {current}");
            return deployed == current;
        }

        /// <summary>
        /// Checks if this is the installed helper
        /// </summary>
        public static bool IsRunningFromDeployedLocation()
        {
            try
            {
                var exePath = Process.GetCurrentProcess().MainModule?.FileName ?? "";
                return string.Equals(exePath, DeployedExePath, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                Logger.Debug($"Could not determine if running from deployed location: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Deletes the helper of earlier versions. Called by the installed helper, because it being
        /// here means that the old one is no longer needed.
        /// </summary>
        public static void RemoveOldDeployment()
        {
            if (!Directory.Exists(OldHelperFolder)) return;
            try
            {
                // First, because HidHide refuses changes while a file on its list is missing.
                UninstallService.UnregisterFromHidHide(path =>
                    path.IndexOf(@"\LocalCache\GoTweaks\Helper\", StringComparison.OrdinalIgnoreCase) >= 0);
                Directory.Delete(OldHelperFolder, recursive: true);
                Logger.Info($"Helper of an earlier version removed from {OldHelperFolder}");
            }
            catch (Exception ex)
            {
                Logger.Warn($"Could not remove {OldHelperFolder}, trying again at the next start: {ex.Message}");
            }
        }
    }
}
