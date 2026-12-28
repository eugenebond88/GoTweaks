using System;
using System.Runtime.InteropServices;

namespace XboxGamingBarHelper.Performance
{
    /// <summary>Direct access to NVIDIA's driver interface (NvAPI).</summary>
    internal static class NvidiaDriver
    {
        private const uint NvAPI_Initialize = 0x0150E828;

        /// <summary>
        /// Asks the driver whether an NVIDIA card can be used now. Unlike LibreHardwareMonitor's
        /// own attempt this can be repeated.
        /// </summary>
        public static bool IsReady()
        {
            var initialize = GetFunction<InitializeDelegate>(NvAPI_Initialize);
            return initialize != null && initialize() == 0;
        }

        /// <summary>A driver function by its number in NVIDIA's nvapi_interface.h, null if there is none.</summary>
        public static T GetFunction<T>(uint id) where T : class
        {
            try
            {
                IntPtr function = nvapi_QueryInterface(id);
                return function != IntPtr.Zero ? Marshal.GetDelegateForFunctionPointer(function, typeof(T)) as T : null;
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                return null; // no NVIDIA driver installed
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int InitializeDelegate();

        [DllImport("nvapi64.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr nvapi_QueryInterface(uint id);
    }
}
