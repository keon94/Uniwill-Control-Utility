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

        public CustomFanCurve() { }

        public CustomFanCurve(string name, IEnumerable<int> duties)
        {
            Name = name;
            Duties = duties.ToArray();
        }
    }
}