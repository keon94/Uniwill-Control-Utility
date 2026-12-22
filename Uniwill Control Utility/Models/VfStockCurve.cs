using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>
    /// A single V-F point from the stock (factory) curve snapshot.
    /// </summary>
    public class VfStockPoint
    {
        public int Index { get; init; }
        public int VoltageMv { get; init; }
        public int FrequencyMhz { get; init; }
    }

    /// <summary>
    /// Persists a stock V-F curve snapshot to AppData.
    /// On first run (when no snapshot exists), the current curve is captured and saved.
    /// On subsequent runs, the saved snapshot is used as the "Reset" baseline.
    /// </summary>
    public static class VfStockCurveStore
    {
        public static readonly ConfigDocument Document = ConfigDocument.Named("vf-stock");

        /// <summary>
        /// Loads the stock curve snapshot, or returns null if no snapshot exists yet.
        /// </summary>
        public static List<VfStockPoint>? Load()
        {
            if (Document.Read() is not { } json)
                return null;

            try
            {
                var points = JsonSerializer.Deserialize<List<VfStockPoint>>(json);
                return points;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Saves a list of V-F points as the stock baseline. Call this on first run
        /// to capture the current (unmodified) curve.
        /// </summary>
        public static void Save(List<VfStockPoint> points)
        {
            try
            {
                Document.Write(JsonSerializer.Serialize(points));
            }
            catch
            {
                // Silent fail — stock curve is in-memory only
            }
        }

        /// <summary>
        /// Deletes the stock snapshot. Forces a re-capture on next LoadCurve call.
        /// </summary>
        public static void Clear() => Document.Delete();
    }
}
