using System;
using System.Collections.Generic;
using System.Linq;

namespace Uniwill_Control_Utility.Models
{
    /// <summary>What a stored preset reference points at: a category, and a custom profile or its Default.</summary>
    public sealed record PresetSelection(PresetCategory Category, PowerProfile? Profile)
    {
        public bool IsDefault => Profile is null;

        public string Key => Profile?.Key ?? PowerProfileKey.ForDefault(Category);

        public string DisplayName => PowerProfile.DisplayName(Category, Profile?.Name ?? PowerProfile.DefaultName);
    }

    /// <summary>The custom profiles of every category, and the lookup from a stored key to one of them.</summary>
    public sealed class PowerProfileCatalog
    {
        private readonly IReadOnlyList<PowerProfile> _profiles;

        public PowerProfileCatalog(IReadOnlyList<PowerProfile> profiles) => _profiles = profiles;

        public IReadOnlyList<PowerProfile> Profiles => _profiles;

        /// <summary>The selections a category offers, Default first.</summary>
        public IEnumerable<PresetSelection> In(PresetCategory category) =>
            _profiles.Where(p => p.Category == category)
                .Select(p => new PresetSelection(category, p))
                .Prepend(new PresetSelection(category, null));

        /// <summary>Every selection, category by category.</summary>
        public IEnumerable<PresetSelection> All() => Enum.GetValues<PresetCategory>().SelectMany(In);

        /// <summary>
        /// Resolves a stored key: a category name (its Default) or "profile:&lt;id&gt;". Null
        /// when the key names nothing that exists, e.g. a deleted profile.
        /// </summary>
        public PresetSelection? Resolve(string? key)
        {
            if (PowerProfileKey.TryParseDefault(key, out var category))
                return new PresetSelection(category, null);

            PowerProfile? profile = PowerProfileKey.TryParseProfile(key, out var id)
                ? _profiles.FirstOrDefault(p => p.Id == id)
                : null;

            return profile is null ? null : new PresetSelection(profile.Category, profile);
        }

        /// <summary>
        /// Adds <paramref name="key"/> to <paramref name="lastUsed"/>, the last preset used in each
        /// category as a comma-separated list of keys. It replaces the one of its own category.
        /// </summary>
        public string WithLastUsed(string lastUsed, string key)
        {
            if (Resolve(key) is not { } used)
                return lastUsed;

            IEnumerable<string> others = Selections(lastUsed).Where(s => s.Category != used.Category).Select(s => s.Key);
            return string.Join(',', others.Append(used.Key));
        }

        /// <summary>
        /// The category after the current preset's, wrapping, with the preset last used in it, or
        /// its Default when there is none. A current key that names nothing starts at the first.
        /// </summary>
        public PresetSelection InNextCategory(string? currentKey, string lastUsed)
        {
            PresetCategory[] categories = Enum.GetValues<PresetCategory>();
            int current = Resolve(currentKey) is { } running ? Array.IndexOf(categories, running.Category) : -1;
            PresetCategory next = categories[(current + 1) % categories.Length];

            return Selections(lastUsed).FirstOrDefault(s => s.Category == next) ?? new PresetSelection(next, null);
        }

        /// <summary>The listed presets that still exist.</summary>
        private IEnumerable<PresetSelection> Selections(string keys) =>
            keys.Split(',').Select(Resolve).OfType<PresetSelection>();
    }
}
