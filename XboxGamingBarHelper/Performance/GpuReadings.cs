using LibreHardwareMonitor.Hardware;

namespace XboxGamingBarHelper.Performance
{
    /// <summary>
    /// One set of readings of one graphics card. A value is -1 if the card doesn't report it.
    /// </summary>
    internal sealed class GpuReadings
    {
        /// <summary>True for a card in an external enclosure, false for the built-in graphics.</summary>
        public bool IsExternal;
        public float Usage = -1;       // %
        public float Clock = -1;       // MHz
        public float Wattage = -1;     // W
        public float PowerShare = -1;  // % of the card's rated power
        public float Temperature = -1; // C
        public float MemoryUsed = -1;  // MB
        public float MemoryFree = -1;  // MB
        public float MemoryClock = -1; // MHz

        /// <summary>Reads an external card. The first sensor name that has a value wins.</summary>
        public static GpuReadings ReadExternal(IHardware card)
        {
            card.Update();
            return new GpuReadings
            {
                IsExternal = true,
                Usage = Pick(card, SensorType.Load, "GPU Core", "D3D 3D"),
                Clock = Pick(card, SensorType.Clock, "GPU Core"),
                Wattage = Pick(card, SensorType.Power, "GPU Package", "GPU Power", "GPU Core"),
                PowerShare = Pick(card, SensorType.Load, "GPU Board Power", "GPU Power"),
                Temperature = Pick(card, SensorType.Temperature, "GPU Core"),
                MemoryUsed = Pick(card, SensorType.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used"),
                MemoryFree = Pick(card, SensorType.SmallData, "GPU Memory Free", "D3D Dedicated Memory Free"),
                MemoryClock = Pick(card, SensorType.Clock, "GPU Memory"),
            };
        }

        private static float Pick(IHardware card, SensorType type, params string[] names)
        {
            foreach (string name in names)
            {
                foreach (ISensor sensor in card.Sensors)
                {
                    if (sensor.SensorType == type && sensor.Name == name && sensor.Value.HasValue) return sensor.Value.Value;
                }
            }
            return -1;
        }
    }
}
