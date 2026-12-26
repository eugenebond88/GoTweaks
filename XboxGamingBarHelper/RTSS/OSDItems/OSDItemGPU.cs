using System.Collections.Generic;
using System.Drawing;
using XboxGamingBarHelper.Performance;

namespace XboxGamingBarHelper.RTSS.OSDItems
{
    internal class OSDItemGPU : OSDItem
    {
        private readonly PerformanceManager performanceManager;

        private bool showClock = false;

        public OSDItemGPU(PerformanceManager performanceManager) : base("GPU", "GPU", Color.LawnGreen)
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
            var gpu = performanceManager.ActiveGpu;
            name = gpu.IsExternal ? "eGPU" : "GPU";

            // Show GPU usage, wattage and temperature when enabled
            osdItems.Add(new OSDItemValue(gpu.Usage, "%", OSDValueType.Percentage));
            osdItems.Add(new OSDItemValue(gpu.Wattage, "W", gpu.IsExternal ? OSDValueType.WattageExternalGpu : OSDValueType.Wattage));
            osdItems.Add(new OSDItemValue(gpu.Temperature, "C", OSDValueType.Temperature));

            // Show clock speed if enabled separately
            if (showClock)
            {
                osdItems.Add(new OSDItemValue(gpu.Clock, "MHz", OSDValueType.Speed));
            }

            return osdItems;
        }
    }
}
