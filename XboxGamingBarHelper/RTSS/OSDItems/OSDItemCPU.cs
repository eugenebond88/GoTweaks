using XboxGamingBarHelper.RTSS.Styles;
using System.Collections.Generic;
using System.Drawing;
using XboxGamingBarHelper.Performance;
using XboxGamingBarHelper.Power;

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

        public override string GetOSDString(int osdLevel)
        {
            string text = base.GetOSDString(osdLevel);
            bool? boost = PowerManager.IsCpuBoostOn();
            if (boost == null) return text;

            var tc = GetTextColorWithOpacity();
            string color = boost.Value || !useDynamicColor ? tc : ApplyOpacity("909090");
            return $"{text} <C={color}>{BoostText(boost.Value)}<C={tc}>";
        }

        private static string BoostText(bool isOn) => isOn ? "Boost on" : "Boost off";

        public override OverlayReading GetReading()
        {
            var reading = new OverlayReading("CPU", OverlayColors.Cpu)
                .AsMeter(performanceManager.CPUUsage.Value)
                .Add(OverlayReading.Number(performanceManager.ActiveCpuWattage, " W"), widest: "00 W")
                .AddTemperature(performanceManager.CPUTemperature.Value);
            bool? boost = PowerManager.IsCpuBoostOn();
            if (boost != null)
            {
                reading.Tag = new OverlayCell(BoostText(boost.Value), boost.Value ? OverlayColors.Cpu : OverlayColors.Muted, BoostText(false));
            }
            return showClock ? reading.WithClock(performanceManager.CPUClock.Value) : reading;
        }
    }
}
