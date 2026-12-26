using System;
using System.Runtime.InteropServices;

namespace XboxGamingBarHelper.Devices.Egpu
{
    /// <summary>
    /// Tells which graphics card a program works on, from the graphics memory that Windows counts
    /// per program and card. Unlike the load, that stays steady in menus and loading screens, and
    /// a game's memory is on the card that draws it even if another card shows the picture.
    /// </summary>
    internal static class EgpuUsage
    {
        /// <summary>
        /// True if the program has most of its graphics memory on the given card, false if it is
        /// on another one, null if it uses no graphics memory or Windows doesn't tell.
        /// </summary>
        public static bool? IsProgramOnCard(int processId, string cardInstanceId)
        {
            if (processId <= 0 || !TryGetLuid(cardInstanceId, out string luid)) return null;

            if (PdhOpenQueryW(null, IntPtr.Zero, out IntPtr query) != 0) return null;
            try
            {
                string path = $"\\GPU Process Memory(pid_{processId}_*)\\Total Committed";
                if (PdhAddEnglishCounterW(query, path, IntPtr.Zero, out IntPtr counter) != 0) return null;
                if (PdhCollectQueryData(query) != 0) return null;

                uint size = 0;
                if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_LARGE, ref size, out uint count, IntPtr.Zero) != PDH_MORE_DATA) return null;
                IntPtr buffer = Marshal.AllocHGlobal((int)size);
                try
                {
                    if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_LARGE, ref size, out count, buffer) != 0) return null;

                    long onCard = 0, onBiggestOther = 0;
                    int itemSize = Marshal.SizeOf(typeof(CounterItem));
                    for (int i = 0; i < count; i++)
                    {
                        var item = (CounterItem)Marshal.PtrToStructure(buffer + i * itemSize, typeof(CounterItem));
                        if (item.Status != 0 && item.Status != PDH_CSTATUS_NEW_DATA) continue;
                        // pid_1234_luid_0x00000000_0x0001272D_phys_0
                        string name = Marshal.PtrToStringUni(item.Name) ?? "";
                        if (name.IndexOf(luid, StringComparison.OrdinalIgnoreCase) >= 0) onCard += item.Value;
                        else onBiggestOther = Math.Max(onBiggestOther, item.Value);
                    }
                    if (onCard == 0 && onBiggestOther == 0) return null;
                    return onCard > onBiggestOther;
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            finally { PdhCloseQuery(query); }
        }

        /// <summary>The number that Windows gives a running card, as it is written in counter names.</summary>
        private static bool TryGetLuid(string cardInstanceId, out string luid)
        {
            luid = null;
            if (string.IsNullOrEmpty(cardInstanceId)) return false;
            var open = new OpenAdapter { DeviceName = GetDevicePath(cardInstanceId) };
            if (D3DKMTOpenAdapterFromDeviceName(ref open) != 0) return false;
            var close = new CloseAdapter { Handle = open.Handle };
            D3DKMTCloseAdapter(ref close);
            luid = $"_luid_0x{open.LuidHigh:X8}_0x{open.LuidLow:X8}_";
            return true;
        }

        /// <summary>
        /// PCI\VEN_10DE&amp;...\1234 -> \\?\PCI#VEN_10DE&amp;...#1234#{display adapter}
        /// </summary>
        private static string GetDevicePath(string cardInstanceId)
        {
            return "\\\\?\\" + cardInstanceId.Replace('\\', '#') + "#{1ca05180-a699-450a-9a0c-de4fbe3ddd89}";
        }

        private const uint PDH_FMT_LARGE = 0x400;
        private const uint PDH_MORE_DATA = 0x800007D2;
        private const uint PDH_CSTATUS_NEW_DATA = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct CounterItem
        {
            public IntPtr Name;
            public uint Status;
            public long Value;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OpenAdapter
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string DeviceName;
            public uint Handle;
            public uint LuidLow;
            public int LuidHigh;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CloseAdapter
        {
            public uint Handle;
        }

        [DllImport("gdi32.dll")]
        private static extern int D3DKMTOpenAdapterFromDeviceName(ref OpenAdapter data);
        [DllImport("gdi32.dll")]
        private static extern int D3DKMTCloseAdapter(ref CloseAdapter data);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhOpenQueryW(string dataSource, IntPtr userData, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);
        [DllImport("pdh.dll")]
        private static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")]
        private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, IntPtr items);
        [DllImport("pdh.dll")]
        private static extern uint PdhCloseQuery(IntPtr query);
    }
}
