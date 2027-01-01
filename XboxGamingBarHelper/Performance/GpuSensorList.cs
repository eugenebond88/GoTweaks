using LibreHardwareMonitor.Hardware;
using NLog;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace XboxGamingBarHelper.Performance
{
    /// <summary>
    /// Switches the graphics cards of a Computer on and off. Use this instead of
    /// Computer.IsGpuEnabled: LibreHardwareMonitor asks the NVIDIA driver for access only once per
    /// process and keeps a "no" for good, so a card connected after that would never be listed.
    /// This class lets it ask only when the driver is ready, and lists the other cards until then.
    /// It also looks at the processor to list Intel's built-in graphics, and that opens the PawnIO
    /// driver if it is installed. So that is left out on other processors.
    /// </summary>
    internal sealed class GpuSensorList
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private readonly Computer computer;
        private readonly List<object> groups = new List<object>();
        private bool hasNvidia;

        public GpuSensorList(Computer computer)
        {
            this.computer = computer;
        }

        /// <summary>Lists the cards that can be read now. Call after Computer.Open.</summary>
        public void Enable()
        {
            if (hasNvidia || computer.IsGpuEnabled) return;
            Disable();
            try
            {
                bool nvidiaReady = NvidiaDriver.IsReady();
                AddGroups(nvidiaReady);
                hasNvidia = nvidiaReady;
            }
            catch (Exception ex)
            {
                Logger.Warn($"GPU sensors: an NVIDIA card connected later won't be readable: {(ex.InnerException ?? ex).Message}");
                Disable();
                computer.IsGpuEnabled = true;
            }
        }

        public void Disable()
        {
            computer.IsGpuEnabled = false;
            foreach (object group in groups) Call("Remove", group);
            groups.Clear();
            hasNvidia = false;
        }

        /// <summary>The same as setting Computer.IsGpuEnabled, but only with the groups that are of use.</summary>
        private void AddGroups(bool withNvidia)
        {
            object settings = typeof(Computer).GetField("_settings", Members).GetValue(computer);
            Add("LibreHardwareMonitor.Hardware.Gpu.AmdGpuGroup", settings);
            if (withNvidia) Add("LibreHardwareMonitor.Hardware.Gpu.NvidiaGroup", settings);
            if (HasIntelProcessor()) Add("LibreHardwareMonitor.Hardware.Gpu.IntelGpuGroup", Call("GetIntelCpus"), settings);
        }

        private static bool HasIntelProcessor()
        {
            return Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER")?.Contains("GenuineIntel") == true;
        }

        private void Add(string typeName, params object[] arguments)
        {
            Type type = typeof(Computer).Assembly.GetType(typeName, throwOnError: true);
            object group = Activator.CreateInstance(type, Members, null, arguments, null);
            groups.Add(group);
            Call("Add", group);
        }

        private object Call(string method, params object[] arguments)
        {
            return typeof(Computer).GetMethod(method, Members).Invoke(computer, arguments);
        }
    }
}
