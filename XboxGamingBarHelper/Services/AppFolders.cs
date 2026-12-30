using System;
using System.IO;

namespace XboxGamingBarHelper.Services
{
    /// <summary>
    /// The folders GoTweaks uses. The helper itself is not in the app's folder, so these don't
    /// depend on where it runs from.
    /// </summary>
    internal static class AppFolders
    {
        public const string PackageFamilyName = "PlayandBuildCustom.10365195AA1EC_8edemd50ez3gg";

        /// <summary>Data of the app: settings, profiles and logs. Windows deletes it with the app.</summary>
        public static readonly string Package = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", PackageFamilyName);
        public static readonly string LocalState = Path.Combine(Package, "LocalState");
        public static readonly string LocalCache = Path.Combine(Package, "LocalCache");

        /// <summary>
        /// The folder of the setup. Only administrators can change files in it, so anything the
        /// helper starts with admin rights has to be in here and not in a folder of the user.
        /// </summary>
        public static readonly string Install = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GoTweaks");
        public static readonly string Helper = Path.Combine(Install, "Helper");

        private static readonly string Downloads = Path.Combine(Install, "Downloads");

        /// <summary>Path for a downloaded installer. A file left from before is overwritten.</summary>
        public static string GetDownloadPath(string fileName)
        {
            Directory.CreateDirectory(Downloads);
            return Path.Combine(Downloads, fileName);
        }

        /// <summary>
        /// Deletes older downloads. Not all of them, because an installer may still be open and
        /// some files are left for the user to open.
        /// </summary>
        public static void DeleteOldDownloads()
        {
            if (!Directory.Exists(Downloads)) return;
            foreach (string file in Directory.GetFiles(Downloads))
            {
                if (File.GetLastWriteTimeUtc(file) > DateTime.UtcNow.AddDays(-1)) continue;
                try { File.Delete(file); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { } // still open
            }
        }
    }
}
