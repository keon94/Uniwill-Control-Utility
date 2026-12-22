using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using UCU.Storage;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>
    /// The custom power profiles in the config store, section <see cref="Section"/>: one row
    /// per profile, keyed by its id, holding its place in the list and the profile.
    /// </summary>
    public static class PowerProfileStore
    {
        public const string Section = "power-profiles";

        private sealed record Row(int Order, PowerProfile Profile);

        public static List<PowerProfile> Load() => Load(ConfigDatabase.Store);

        public static void Save(IEnumerable<PowerProfile> profiles) => Save(ConfigDatabase.Store, profiles);

        /// <summary>The profiles in their saved order. A row that no longer reads is skipped and logged.</summary>
        internal static List<PowerProfile> Load(IConfigStore store)
        {
            var rows = new List<Row>();
            foreach ((string id, string json) in store.Read(Section))
            {
                try
                {
                    if (JsonSerializer.Deserialize<Row>(json) is { Profile: not null } row)
                        rows.Add(row);
                }
                catch (JsonException ex)
                {
                    Serilog.Log.Warning(ex, "[Presets] profile {Id} is unreadable; skipped", id);
                }
            }

            List<PowerProfile> profiles = rows.OrderBy(row => row.Order).Select(row => row.Profile).ToList();
            foreach (PowerProfile profile in profiles)
            {
                profile.Air.Normalize();
                profile.Water.Normalize();
            }
            return profiles;
        }

        /// <summary>Stores exactly these profiles, in this order, in one transaction.</summary>
        internal static void Save(IConfigStore store, IEnumerable<PowerProfile> profiles) =>
            store.Replace(Section, profiles
                .Select((profile, order) => (profile.Id.ToString("D"), JsonSerializer.Serialize(new Row(order, profile))))
                .ToDictionary(row => row.Item1, row => row.Item2));
    }
}
