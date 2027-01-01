using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Scripts.Misc;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>A named look of a lighting page: all it sets on its device.</summary>
    public sealed record LightingProfile<TLook>(string Name, TLook Look);

    /// <summary>A lighting page: the profile it holds, and running what it holds on its device.</summary>
    public sealed record LightingPage<TLook>(
        Func<LightingProfile<TLook>> Read, Action<LightingProfile<TLook>> Write, Action Run);

    /// <summary>What picking a profile needs to know of a lighting page's.</summary>
    public interface ILightingProfiles
    {
        /// <summary>At least one: the selected profile.</summary>
        IReadOnlyList<string> Names { get; }

        /// <summary>The profile the page shows, edits and runs.</summary>
        string Selected { get; }

        /// <summary>A profile was renamed (old name, new name).</summary>
        event Action<string, string>? Renamed;
    }

    /// <summary>
    /// The profiles of one lighting page. The page always has one selected and edits it in place;
    /// presets and games name one. A preset's runs until the next preset apply, and one that names
    /// none, or one deleted since, gives the page back what it held before presets set it.
    /// </summary>
    public sealed class LightingProfiles<TLook> : ILightingProfiles where TLook : class
    {
        private readonly LightingPage<TLook> _page;
        private readonly Func<ConfigDocument> _document;
        private readonly BeforePreset<LightingProfile<TLook>> _beforePreset;
        private readonly object _writing = new();

        public LightingProfiles(LightingPage<TLook> page, string document) : this(page, ConfigDocument.Named, document) { }

        internal LightingProfiles(LightingPage<TLook> page, Func<string, ConfigDocument> open, string document)
        {
            _page = page;
            _document = () => open(document);
            _beforePreset = new(() => open(document + "-before-preset"));
        }

        public event Action<string, string>? Renamed;

        public IReadOnlyList<string> Names => All().Select(p => p.Name).ToArray();

        public string Selected => _page.Read().Name;

        /// <summary>The user's own profile while a preset's is on the page; else null.</summary>
        public string? BeforePreset => _beforePreset.Read()?.Name;

        /// <summary>Null for no name, or one no profile has (any more).</summary>
        public LightingProfile<TLook>? Find(string? name) => All().Find(p => p.Name == name);

        /// <summary>Puts a profile on its page and runs it, in the background.</summary>
        public void Select(string name)
        {
            if (Find(name) is not { } profile)
                return;

            _page.Write(profile);
            _ = Task.Run(_page.Run);
        }

        /// <summary>The same for the profile a preset names; null gives the page back its own.</summary>
        public void SelectForPreset(string? name)
        {
            if (Find(name) is { } profile)
                _beforePreset.Keep(_page.Read);
            else if (_beforePreset.Take() is { } own)
                profile = own;
            else
                return;

            _page.Write(profile);
            _page.Run();
        }

        /// <summary>The page's look was edited: it is the selected profile's from here on.</summary>
        public void KeepPage()
        {
            LightingProfile<TLook> page = _page.Read();
            Change(profiles => Replace(profiles, page.Name, _ => page));
            if (BeforePreset == page.Name)
                _beforePreset.Replace(page);
        }

        /// <summary>Adds a copy of the page's look under a free name, and selects it.</summary>
        public void Add(string name)
        {
            LightingProfile<TLook> added = _page.Read() with { Name = name };
            Change(profiles => profiles.Add(added));
            _page.Write(added);
        }

        public void Rename(string from, string to)
        {
            Change(profiles => Replace(profiles, from, profile => profile with { Name = to }));
            if (_beforePreset.Read() is { } own && own.Name == from)
                _beforePreset.Replace(own with { Name = to });
            if (_page.Read() is { } page && page.Name == from)
                _page.Write(page with { Name = to });
            Renamed?.Invoke(from, to);
        }

        /// <summary>Deletes a profile, but never the last. The first one left takes its place where it ran.</summary>
        public void Remove(string name)
        {
            if (All().Find(p => p.Name != name) is not { } left)
                return;

            bool selected = Selected == name;
            Change(profiles => profiles.RemoveAll(p => p.Name == name));
            if (BeforePreset == name)
                _beforePreset.Replace(left);
            if (selected)
                Select(left.Name);
        }

        private static void Replace(List<LightingProfile<TLook>> profiles, string name, Func<LightingProfile<TLook>, LightingProfile<TLook>> with)
        {
            int index = profiles.FindIndex(p => p.Name == name);
            if (index >= 0)
                profiles[index] = with(profiles[index]);
        }

        /// <summary>The stored profiles; the page's own first while it was never stored.</summary>
        private List<LightingProfile<TLook>> All()
        {
            List<LightingProfile<TLook>> profiles = Stored();
            LightingProfile<TLook> page = _page.Read();
            if (profiles.All(p => p.Name != page.Name))
                profiles.Insert(0, page);
            return profiles;
        }

        private List<LightingProfile<TLook>> Stored()
        {
            try
            {
                if (_document().Read() is { } json)
                    return JsonConvert.DeserializeObject<List<LightingProfile<TLook>>>(json) ?? new();
            }
            catch (JsonException ex)
            {
                DiagnosticLogger.LogError(ex, $"[Lighting] the profiles in '{_document().Name}' are unreadable");
            }
            return new();
        }

        private void Change(Action<List<LightingProfile<TLook>>> change)
        {
            lock (_writing)
            {
                List<LightingProfile<TLook>> profiles = All();
                change(profiles);
                _document().Write(JsonConvert.SerializeObject(profiles));
            }
        }
    }

    /// <summary>The Keyboard and Light Bar pages' profiles, and the presets and games that name them.</summary>
    public static class LightingProfiles
    {
        /// <summary>The profile a page starts with: the user's own, like any other.</summary>
        public const string FirstName = "Default";

        public static LightingProfiles<KeyboardLook> Keyboard { get; } =
            new(new(KeyboardSettingsService.PageProfile, KeyboardSettingsService.SaveProfile, () => LightingApplier.RunKeyboard()), "keyboard-profiles");

        public static LightingProfiles<LightBarLighting> LightBar { get; } =
            new(new(LightingApplier.PageLightBar, LightingApplier.SavePageLightBar, () => LightingApplier.RunLightBar()), "light-bar-profiles");

        /// <summary>The keyboard profile the user runs without a preset's or a game's.</summary>
        public static string UserKeyboard =>
            Keyboard.BeforePreset ?? KeyboardSettingsService.LoadForOverride()?.Profile ?? Keyboard.Selected;

        /// <summary>The same for the light bar, whose page a game leaves alone.</summary>
        public static string UserLightBar => LightBar.BeforePreset ?? LightBar.Selected;

        public static void RenameKeyboard(string from, string to)
        {
            Keyboard.Rename(from, to);
            RenameInPresets(p => p.KeyboardProfile == from, p => p.KeyboardProfile = to);
        }

        public static void RenameLightBar(string from, string to)
        {
            LightBar.Rename(from, to);
            RenameInPresets(p => p.LightBarProfile == from, p => p.LightBarProfile = to);
        }

        private static void RenameInPresets(Func<PowerProfile, bool> namesIt, Action<PowerProfile> rename)
        {
            PowerProfile[] presets = PresetProfiles.Catalog.Profiles.Where(namesIt).ToArray();
            if (presets.Length == 0)
                return;

            foreach (PowerProfile preset in presets)
                rename(preset);
            PresetProfiles.Save(PresetProfiles.Catalog.Profiles);
        }
    }
}