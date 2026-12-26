using System;
using System.IO.MemoryMappedFiles;
using Microsoft.Win32;

namespace XboxGamingBarHelper.RTSS.Styles
{
    /// <summary>Things the Panel, Bar and Text styles need to know about RTSS and the game.</summary>
    internal static class OverlayScreen
    {
        // Offsets in RTSS_SHARED_MEMORY, see RTSSSharedMemory.h in the RTSS SDK.
        private const int VersionOffset = 4;
        private const int AppEntrySizeOffset = 8;
        private const int AppArrayOffset = 12;
        private const int AppCountOffset = 16;
        private const int LastForegroundProcessOffset = 68;
        private const int ResolutionInAppEntry = 9224;

        /// <summary>
        /// Picture size of the game RTSS last saw in the foreground. False if there is none or RTSS
        /// is too old to tell.
        /// </summary>
        public static bool TryGetGameResolution(out int width, out int height)
        {
            width = height = 0;
            try
            {
                using (var file = MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2", MemoryMappedFileRights.Read))
                using (var view = file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
                {
                    if (view.ReadUInt32(VersionOffset) < 0x00020014) return false;

                    uint process = view.ReadUInt32(LastForegroundProcessOffset);
                    if (process == 0) return false;

                    long entrySize = view.ReadUInt32(AppEntrySizeOffset);
                    long first = view.ReadUInt32(AppArrayOffset);
                    long count = view.ReadUInt32(AppCountOffset);
                    for (long i = 0; i < count; i++)
                    {
                        long entry = first + i * entrySize;
                        if (view.ReadUInt32(entry) != process) continue;
                        width = view.ReadInt32(entry + ResolutionInAppEntry);
                        height = view.ReadInt32(entry + ResolutionInAppEntry + 4);
                        return width > 0 && height > 0;
                    }
                }
            }
            catch (Exception)
            {
                // RTSS is starting or closing.
            }
            return false;
        }

        /// <summary>
        /// True if the installed RTSS has rounded boxes and lets an overlay choose its font (7.3.7).
        /// Its RTSS.exe still says 7.3.5, so ask the list of installed programs.
        /// </summary>
        public static bool IsRtssNewEnough()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\RTSS"))
                {
                    // Not listed (a portable copy, for example): assume a current one.
                    if (!(key?.GetValue("DisplayVersion") is string text)) return true;
                    return !Version.TryParse(text.Split(' ')[0], out var version) || version >= new Version(7, 3, 7);
                }
            }
            catch (Exception)
            {
                return true;
            }
        }
    }
}
