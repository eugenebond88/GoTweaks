using Microsoft.Win32;
using System;
using System.Text.RegularExpressions;

namespace XboxGamingBarHelper.AMD
{
    /// <summary>
    /// Which devices get the FSR Upgrade. The driver alone is no proof, as it can offer its switch
    /// on other chips too: only those that AMD names for FSR 4.1, with a driver that is known to
    /// bring it to them.
    /// </summary>
    internal static class FsrUpgradeSupport
    {
        // Windows shows names like "AMD Ryzen AI Z2 Extreme" and "AMD RYZEN AI MAX+ 395 w/ Radeon 8060S".
        private static readonly Regex Processors = new Regex(@"\b(Z2 Extreme|Ryzen Z2 A|Ryzen AI 9|Ryzen AI Max)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Adrenalin 26.12.1. AMD's own package and Lenovo's have the same number.
        private static readonly Version OldestDriver = new Version(32, 0, 32031, 5009);

        internal static bool IsOffered(string processor, string driver)
        {
            return processor != null && Processors.IsMatch(processor)
                && Version.TryParse(driver, out var version) && version >= OldestDriver;
        }

        internal static string GetProcessor()
        {
            return (ReadMachineValue(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString") ?? "").Trim();
        }

        /// <param name="driverPath">The graphics chip's driver key as AMD's interface names it, "{class}\0000".</param>
        internal static string GetDriver(string driverPath)
        {
            if (string.IsNullOrEmpty(driverPath)) return null;
            return ReadMachineValue(@"SYSTEM\CurrentControlSet\Control\Class\" + driverPath, "DriverVersion");
        }

        private static string ReadMachineValue(string path, string name)
        {
            using (var key = Registry.LocalMachine.OpenSubKey(path))
            {
                return key?.GetValue(name) as string;
            }
        }
    }
}
