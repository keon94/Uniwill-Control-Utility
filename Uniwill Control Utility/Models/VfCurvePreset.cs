using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>
    /// A single V-F curve preset slot (up to 5).
    /// Stores per-point frequency offsets: pointIndex → MHz offset.
    /// </summary>
    public class VfCurvePreset
    {
        public const int MaxSlots = 5;

        public string Name { get; set; } = string.Empty;

        /// <summary> pointIndex → frequencyOffsetMHz </summary>
        public Dictionary<int, int> Offsets { get; set; } = new();

        public bool HasChanges => Offsets.Any(p => p.Value != 0);

        public void Clear()
        {
            Name = string.Empty;
            Offsets.Clear();
        }
    }

    /// <summary>
    /// Keeps the 5 V-F curve preset slots in the config document "vf-presets".
    /// </summary>
    public static class VfCurvePresetStore
    {
        public static readonly ConfigDocument Document = ConfigDocument.Named("vf-presets");

        public static VfCurvePreset[] Load()
        {
            var presets = Enumerable.Range(0, VfCurvePreset.MaxSlots)
                .Select(_ => new VfCurvePreset())
                .ToArray();

            if (Document.Read() is not { } json)
                return presets;

            try
            {
                var loaded = JsonSerializer.Deserialize<List<VfCurvePreset>>(json);
                if (loaded != null)
                {
                    for (int i = 0; i < VfCurvePreset.MaxSlots && i < loaded.Count; i++)
                    {
                        presets[i] = loaded[i] ?? new VfCurvePreset();
                    }
                }
            }
            catch
            {
                // Unreadable: empty presets
            }

            return presets;
        }

        public static void Save(VfCurvePreset[] presets)
        {
            try
            {
                Document.Write(JsonSerializer.Serialize(presets.ToList()));
            }
            catch
            {
                // Silent fail — presets are in-memory
            }
        }
    }
}
