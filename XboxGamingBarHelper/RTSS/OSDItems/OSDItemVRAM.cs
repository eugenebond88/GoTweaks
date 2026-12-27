using XboxGamingBarHelper.RTSS.Styles;
using System.Collections.Generic;
using System.Drawing;
using XboxGamingBarHelper.Performance;

namespace XboxGamingBarHelper.RTSS.OSDItems
{
    internal class OSDItemVRAM : OSDItem
    {
        private readonly PerformanceManager performanceManager;

        public OSDItemVRAM(PerformanceManager performanceManager) : base("VRAM", "VRAM", Color.Cyan)
        {
            this.performanceManager = performanceManager;
        }

        protected override List<OSDItemValue> GetValues(int osdLevel)
        {
            var osdItems = base.GetValues(osdLevel);
            var gpu = performanceManager.ActiveGpu;

            // Show VRAM used, total and clock with 1 decimal place for memory
            osdItems.Add(new OSDItemValue(gpu.MemoryUsed / 1024f, "/", OSDValueType.None, 1)); // Convert MB to GB
            osdItems.Add(new OSDItemValue((gpu.MemoryUsed + gpu.MemoryFree) / 1024f, "GB ", OSDValueType.None, 1));
            osdItems.Add(new OSDItemValue(gpu.MemoryClock, "MHz", OSDValueType.Speed));

            return osdItems;
        }

        public override OverlayReading GetReading()
        {
            var gpu = performanceManager.ActiveGpu;
            float total = gpu.MemoryUsed >= 0 && gpu.MemoryFree >= 0 ? gpu.MemoryUsed + gpu.MemoryFree : -1;
            return new OverlayReading("VRAM", OverlayColors.Memory)
                .AsMeter(total > 0 ? gpu.MemoryUsed * 100 / total : -1)
                .AddMemory(gpu.MemoryUsed / 1024, total / 1024);
        }
    }
}
