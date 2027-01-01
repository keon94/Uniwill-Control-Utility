using System;
using Newtonsoft.Json;
using UCU.Platform.Devices;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>
    /// One point of the Smart Mode curve: the fan duty and pump voltage the water
    /// cooler runs at a given temperature. Points sit on a fixed grid
    /// (see <see cref="Services.Hydro.HydroSmartCurve"/>).
    /// </summary>
    public sealed class HydroCurvePoint
    {
        [JsonProperty("tempC")]
        public int TempC { get; set; }

        /// <summary>Fan duty in percent, 0 (off) to 100.</summary>
        [JsonProperty("fanPercent")]
        public int FanPercent { get; set; }

        /// <summary>Pump voltage as a <see cref="PumpVoltage"/> name ("Off", "V7", "V8", "V11").</summary>
        [JsonProperty("pump")]
        public string Pump { get; set; } = nameof(PumpVoltage.V7);

        public HydroCurvePoint() { }

        public HydroCurvePoint(int tempC, int fanPercent, PumpVoltage pump)
        {
            TempC = tempC;
            FanPercent = fanPercent;
            Pump = pump.ToString();
        }

        public PumpVoltage GetPump() =>
            Enum.TryParse<PumpVoltage>(Pump, true, out var pump) ? pump : PumpVoltage.V7;
    }
}
