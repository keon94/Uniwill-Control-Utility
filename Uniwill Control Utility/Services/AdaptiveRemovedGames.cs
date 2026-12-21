using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Uniwill_Control_Utility.Scripts.Misc;
using static Uniwill_Control_Utility.Scripts.Game_Manager;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Discovered games the owner took off the Adaptive list. A launcher scan finds them again
    /// every time, so their names are kept in %APPDATA%\UCU\adaptive_removed_games.json. Only
    /// Adaptive Mode leaves them out; the FPS overlay still knows them as games.
    /// </summary>
    internal static class AdaptiveRemovedGames
    {
        private static readonly object Gate = new();

        // Replaced, never changed: detection reads it from other threads on every window event.
        private static volatile HashSet<string>? _names;

        private static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UCU", "adaptive_removed_games.json");

        /// <summary>True for a removed game. An app added with Browse never is: removing one deletes it.</summary>
        public static bool Contains(GameLauncherItem game) => IsRemoved(game, Names());

        internal static bool IsRemoved(GameLauncherItem game, IReadOnlySet<string> names) =>
            !AdaptiveCustomApps.IsCustom(game) && names.Contains(game.gameName);

        public static void Add(string name) => Change(names => names.Add(name));

        public static void PutBack(string name) => Change(names => names.Remove(name));

        private static HashSet<string> Names()
        {
            if (_names is { } names)
                return names;
            lock (Gate)
                return _names ??= Read();
        }

        private static void Change(Func<HashSet<string>, bool> change)
        {
            lock (Gate)
            {
                HashSet<string> names = NameSet(Names());
                if (!change(names))
                    return;
                AtomicJsonFile.Write(FilePath, JsonSerializer.Serialize(names, new JsonSerializerOptions { WriteIndented = true }));
                _names = names;
            }
        }

        private static HashSet<string> Read()
        {
            try
            {
                return File.Exists(FilePath)
                    ? NameSet(JsonSerializer.Deserialize<string[]>(File.ReadAllText(FilePath)) ?? Array.Empty<string>())
                    : NameSet(Array.Empty<string>());
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                DiagnosticLogger.LogWarning($"[Adaptive] removed games could not be read: {ex.Message}");
                return NameSet(Array.Empty<string>());
            }
        }

        private static HashSet<string> NameSet(IEnumerable<string> names) => new(names, StringComparer.OrdinalIgnoreCase);
    }
}
