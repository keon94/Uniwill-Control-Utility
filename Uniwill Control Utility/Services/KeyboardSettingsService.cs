using System;
using System.IO;
using Newtonsoft.Json;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Loads and saves the Keyboard RGB page's settings (config document "keyboard").
    /// </summary>
    public static class KeyboardSettingsService
    {
        private static readonly ConfigDocument Document = ConfigDocument.Named("keyboard");

        /// <summary>
        /// The user's own keyboard settings while an Adaptive game overrides them (captured when
        /// the override began), so they come back when it ends, even after a restart.
        /// </summary>
        private static readonly ConfigDocument SavedDocument = ConfigDocument.Named("keyboard-before-game");

        /// <summary>
        /// Fired after every Save so open pages (Keyboard) can re-sync their controls
        /// when the state changes externally — e.g. the mini-tray Keyboard RGB toggle
        /// writes PowerOn while the Keyboard page is visible. Mirrors the
        /// FanControlSettingsService.SettingsChanged pattern.
        /// </summary>
        public static event EventHandler? SettingsChanged;

        public static KeyboardSettings Load()
        {
            try
            {
                if (Document.Read() is { } json)
                    return JsonConvert.DeserializeObject<KeyboardSettings>(json) ?? new KeyboardSettings();
            }
            catch
            {
                // If loading fails, return defaults
            }
            return new KeyboardSettings();
        }

        /// <summary>The page's look, under its selected profile.</summary>
        public static LightingProfile<KeyboardLook> PageProfile()
        {
            KeyboardSettings page = Load();
            return new LightingProfile<KeyboardLook>(page.Profile, page.CopyLook());
        }

        /// <summary>Puts a profile on the page; the idle timer and battery policy stay.</summary>
        public static void SaveProfile(LightingProfile<KeyboardLook> profile) => Save(Load().With(profile));

        public static void Save(KeyboardSettings settings)
        {
            try
            {
                Document.Write(JsonConvert.SerializeObject(settings));
                SettingsChanged?.Invoke(null, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[KBD-SETTINGS] Failed to save keyboard settings: {ex.Message}");
            }
        }

        /// <summary>
        /// Saves the user's keyboard settings as the override backup.
        /// Called when Adaptive Mode keyboard override is enabled to preserve
        /// the original settings across app restarts.
        /// </summary>
        public static void SaveForOverride(KeyboardSettings settings)
        {
            try
            {
                SavedDocument.Write(JsonConvert.SerializeObject(settings));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[KBD-SETTINGS] Failed to save override backup: {ex.Message}");
            }
        }

        /// <summary>
        /// Loads the user's keyboard settings from the override backup; null when there is none.
        /// </summary>
        public static KeyboardSettings? LoadForOverride()
        {
            try
            {
                if (SavedDocument.Read() is { } json)
                    return JsonConvert.DeserializeObject<KeyboardSettings>(json);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[KBD-SETTINGS] Failed to load override backup: {ex.Message}");
            }
            return null;
        }

        /// <summary>
        /// Puts the user's keyboard settings back when UCU closed while a game had its own; the
        /// backup is only there then. A game still running is detected again and takes over anew.
        /// </summary>
        public static void RestoreAfterOverride()
        {
            if (LoadForOverride() is not { } saved)
                return;

            Save(saved);
            DeleteSavedSettings();
        }

        /// <summary>
        /// Deletes the override backup. Called when override is lifted
        /// so the backup doesn't persist after it's no longer needed.
        /// </summary>
        public static void DeleteSavedSettings()
        {
            try
            {
                SavedDocument.Delete();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[KBD-SETTINGS] Failed to delete override backup: {ex.Message}");
            }
        }
    }
}
