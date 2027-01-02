using System;
using System.Collections.Generic;
using System.Linq;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>A named fan curve the user made: 11 zone duties (0-100 %).</summary>
    public sealed class CustomFanCurve
    {
        public string Name { get; set; } = string.Empty;

        public int[] Duties { get; set; } = Array.Empty<int>();

        /// <summary>See <see cref="EcFanCurve.MaxDuties"/>.</summary>
        public int[]? MaxDuties { get; set; }

        public CustomFanCurve() { }

        public CustomFanCurve(string name, IEnumerable<int> duties, IEnumerable<int>? maxDuties = null)
        {
            Name = name;
            Duties = duties.ToArray();
            MaxDuties = maxDuties?.ToArray();
        }
    }
}