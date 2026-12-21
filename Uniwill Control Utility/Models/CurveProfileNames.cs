using System;
using System.Collections.Generic;
using System.Linq;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>The user gave one of their curve profiles a new, free name.</summary>
    public sealed record CurveProfileRename(string From, string To);

    /// <summary>How named curve profiles (fan and water cooler) share their names: unique per list, ignoring case.</summary>
    public static class CurveProfileNames
    {
        /// <summary>The name a curve gets when it is carried over from the single "Custom" slot.</summary>
        public const string Custom = "Custom";

        public static bool IsTaken(string name, IEnumerable<string> taken) =>
            taken.Contains(name, StringComparer.OrdinalIgnoreCase);

        /// <summary><paramref name="stem"/> itself, or the first free one of "stem 2", "stem 3", ...</summary>
        public static string Unused(string stem, IReadOnlyCollection<string> taken)
        {
            string name = stem;
            for (int n = 2; IsTaken(name, taken); n++)
                name = $"{stem} {n}";
            return name;
        }
    }
}