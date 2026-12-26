using XboxGamingBarHelper.RTSS.Styles;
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
            // A card can be 95% busy at a third of its power, so show the share of its rated power too.
            string wattUnit = gpu.PowerShare >= 0 ? $"W ({gpu.PowerShare:F0}%)" : "W";
            osdItems.Add(new OSDItemValue(gpu.Wattage, wattUnit, gpu.IsExternal ? OSDValueType.WattageExternalGpu : OSDValueType.Wattage));
            osdItems.Add(new OSDItemValue(gpu.Temperature, "C", OSDValueType.Temperature));

            // Show clock speed if enabled separately
            if (showClock)
            {
                osdItems.Add(new OSDItemValue(gpu.Clock, "MHz", OSDValueType.Speed));
            }

            return osdItems;
        }

        public override OverlayReading GetReading()
        {
            var gpu = performanceManager.ActiveGpu;
            string power = OverlayReading.Number(gpu.Wattage, " W");
            if (gpu.PowerShare >= 0) power += " (" + OverlayReading.Number(gpu.PowerShare, "%") + ")";
            string widest = (gpu.IsExternal ? "000 W" : "00 W") + (gpu.PowerShare >= 0 ? " (00%)" : "");

            var reading = new OverlayReading(gpu.IsExternal ? "eGPU" : "GPU", OverlayColors.Gpu)
                .AsMeter(gpu.Usage)
                .Add(power, widest: widest)
                .AddTemperature(gpu.Temperature);
            return showClock ? reading.WithClock(gpu.Clock) : reading;
        }
    }
}
