using LibreHardwareMonitor.Hardware;
using NLog;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;

namespace XboxGamingBarHelper.Performance
{
    /// <summary>
    /// Switches the graphics cards of a Computer on and off. Use this instead of
    /// Computer.IsGpuEnabled: LibreHardwareMonitor asks the NVIDIA driver for access only once per
    /// process and keeps a "no" for good, so a card connected after that would never be listed.
    /// This class lets it ask only when the driver is ready, and lists the other cards until then.
    /// </summary>
    internal sealed class GpuSensorList
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private readonly Computer computer;
        private readonly List<object> groupsWithoutNvidia = new List<object>();

        public GpuSensorList(Computer computer)
        {
            this.computer = computer;
        }

        /// <summary>Lists the cards that can be read now. Call after Computer.Open.</summary>
        public void Enable()
        {
            if (computer.IsGpuEnabled) return;
            Disable();
            if (!IsNvidiaReady())
            {
                try
                {
                    AddGroupsWithoutNvidia();
                    return;
                }
                catch (Exception ex)
                {
                    Logger.Warn($"GPU sensors: an NVIDIA card connected later won't be readable: {(ex.InnerException ?? ex).Message}");
                    Disable();
                }
            }
            computer.IsGpuEnabled = true;
        }

        public void Disable()
        {
            computer.IsGpuEnabled = false;
            foreach (object group in groupsWithoutNvidia) Call("Remove", group);
            groupsWithoutNvidia.Clear();
        }

        /// <summary>The same as setting Computer.IsGpuEnabled, but without its NvidiaGroup.</summary>
        private void AddGroupsWithoutNvidia()
        {
            object settings = typeof(Computer).GetField("_settings", Members).GetValue(computer);
            Add("LibreHardwareMonitor.Hardware.Gpu.AmdGpuGroup", settings);
            Add("LibreHardwareMonitor.Hardware.Gpu.IntelGpuGroup", Call("GetIntelCpus"), settings);
        }

        private void Add(string typeName, params object[] arguments)
        {
            Type type = typeof(Computer).Assembly.GetType(typeName, throwOnError: true);
            object group = Activator.CreateInstance(type, Members, null, arguments, null);
            groupsWithoutNvidia.Add(group);
            Call("Add", group);
        }

        private object Call(string method, params object[] arguments)
        {
            return typeof(Computer).GetMethod(method, Members).Invoke(computer, arguments);
        }

        /// <summary>
        /// Asks the driver whether an NVIDIA card can be read. Unlike LibreHardwareMonitor's own
        /// attempt this can be repeated.
        /// </summary>
        private static bool IsNvidiaReady()
        {
            try
            {
                IntPtr initialize = nvapi_QueryInterface(NvAPI_Initialize);
                return initialize != IntPtr.Zero
                    && Marshal.GetDelegateForFunctionPointer<InitializeDelegate>(initialize)() == 0;
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                return false; // no NVIDIA driver installed
            }
        }

        private const uint NvAPI_Initialize = 0x0150E828;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int InitializeDelegate();

        [DllImport("nvapi64.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr nvapi_QueryInterface(uint id);
    }
}
