using System;
using XboxGamingBarHelper.ControllerEmulation.Viiper;

namespace XboxGamingBarHelper.Labs.Haptics
{
    /// <summary>
    /// Tells real controllers from the ones that the controller emulation makes. Those repeat the
    /// Legion's buttons and pass their rumble on to it, so it would click twice.
    /// </summary>
    internal static class OwnVirtualPads
    {
        /// <param name="path">Like \\?\hid#vid_054c&amp;pid_0ce6#8&amp;1234&amp;0&amp;0000#{guid}</param>
        public static bool Is(string path)
        {
            int end = path.LastIndexOf('#');
            if (!path.StartsWith(@"\\?\") || end <= 4) return false;
            return ViiperPnpCleanup.IsSoftwareBusRooted(path.Substring(4, end - 4).Replace('#', '\\'));
        }
    }
}
