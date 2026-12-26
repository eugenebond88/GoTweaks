using System.Collections.Generic;
using System.Drawing;
using XboxGamingBarHelper.Performance;

namespace XboxGamingBarHelper.RTSS.OSDItems
{
    internal class OSDItemCPU : OSDItem
    {
        private readonly PerformanceManager performanceManager;

        private bool showClock = false;

        public OSDItemCPU(PerformanceManager performanceManager) : base("CPU", "CPU", Color.Turquoise)
        {
            this.performanceManager = performanceManager;
        }

        public void SetShowClock(bool show)
        {
            showClock = show;
        }

        protected override List<OSDItemValue> GetValues(int osdLevel)
        {
            var osdItems = base.GetValues(osdLevel);

            // Show CPU usage, wattage and temperature when enabled
            osdItems.Add(new OSDItemValue(performanceManager.CPUUsage.Value, "%", OSDValueType.Percentage));
            osdItems.Add(new OSDItemValue(performanceManager.ActiveCpuWattage, "W", OSDValueType.Wattage));
            osdItems.Add(new OSDItemValue(performanceManager.CPUTemperature.Value, "C", OSDValueType.Temperature));

            // Show clock speed if enabled separately
            if (showClock)
            {
                osdItems.Add(new OSDItemValue(performanceManager.CPUClock.Value, "MHz", OSDValueType.Speed));
            }

            return osdItems;
        }
    }
}
