using System.Collections.Generic;
using Newtonsoft.Json;

namespace OpenChassis.Models
{
    /// <summary>A named Smart Mode curve the user made for the water cooler.</summary>
    public sealed class HydroCurveProfile
    {
        [JsonProperty("name")]
        public string Name { get; set; } = string.Empty;

        [JsonProperty("curve")]
        public List<HydroCurvePoint> Curve { get; set; } = new();
    }
}