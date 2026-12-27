using System;
using System.Runtime.InteropServices;
using XboxGamingBarHelper.ControllerEmulation.Viiper;

namespace XboxGamingBarHelper.Labs.Haptics
{
    /// <summary>
    /// Tells real controllers from the ones that the controller emulation makes. Those repeat the
    /// Legion's buttons and pass their rumble on to it, so it would click twice.
    /// </summary>
    internal static class OwnVirtualPads
    {
        private const uint ByEnumerator = 0x1;
        private const uint PresentOnly = 0x100;

        /// <summary>
        /// XInput doesn't say which device is behind a slot, only its type. True if all connected
        /// controllers of that type are virtual.
        /// </summary>
        public static bool AreAll(ushort vendorId, ushort productId)
        {
            string type = $"VID_{vendorId:X4}&PID_{productId:X4}";
            bool found = false;
            foreach (string id in ConnectedHidDevices())
            {
                if (id.IndexOf(type, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (!ViiperPnpCleanup.IsSoftwareBusRooted(id)) return false;
                found = true;
            }
            return found;
        }

        /// <param name="path">Like \\?\hid#vid_054c&amp;pid_0ce6#8&amp;1234&amp;0&amp;0000#{guid}</param>
        public static bool Is(string path)
        {
            int end = path.LastIndexOf('#');
            if (!path.StartsWith(@"\\?\") || end <= 4) return false;
            return ViiperPnpCleanup.IsSoftwareBusRooted(path.Substring(4, end - 4).Replace('#', '\\'));
        }

        private static string[] ConnectedHidDevices()
        {
            const uint Flags = ByEnumerator | PresentOnly;
            if (CM_Get_Device_ID_List_SizeW(out uint length, "HID", Flags) != 0) return new string[0];
            var ids = new char[length];
            if (CM_Get_Device_ID_ListW("HID", ids, length, Flags) != 0) return new string[0];
            return new string(ids).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint length, uint flags);
    }
}
