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
        /// Resolves a stored key: a category name (its Default), "profile:&lt;id&gt;", or a
        /// pre-category Custom key that a migrated profile still answers to. Null when the
        /// key names nothing that exists, e.g. a deleted profile.
        /// </summary>
        public PresetSelection? Resolve(string? key)
        {
            if (PowerProfileKey.TryParseDefault(key, out var category))
                return new PresetSelection(category, null);

            PowerProfile? profile = PowerProfileKey.TryParseProfile(key, out var id)
                ? _profiles.FirstOrDefault(p => p.Id == id)
                : _profiles.FirstOrDefault(p => p.LegacyKeys.Contains(key ?? "", StringComparer.OrdinalIgnoreCase));

            return profile is null ? null : new PresetSelection(profile.Category, profile);
        }
    }
}
