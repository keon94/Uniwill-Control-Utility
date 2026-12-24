using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static Uniwill_Control_Utility.Scripts.Game_Manager;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Parent Mode: a listed game or app whose files lie in another entry's folder can run over
    /// that entry's settings instead of a preset. A parent may have a parent of its own; the
    /// chain only ever leads to an outer folder, so it ends.
    /// </summary>
    internal static class AdaptiveParents
    {
        /// <summary>The names of the entries whose folder holds <paramref name="game"/>, the nearest first.</summary>
        public static IReadOnlyList<string> Of(string game, IReadOnlyList<GameLauncherItem> games) =>
            Find(game, games) is { } item
                ? ParentsOf(item, games).Select(parent => parent.gameName).Distinct().ToList()
                : Array.Empty<string>();

        /// <summary>
        /// A saved game's settings as they run: its own where Override is on, its parent's over the
        /// rest, up to the outermost one, whose preset runs. A parent that is no longer listed, or
        /// no longer holds the game, is passed over: the game runs over the current preset.
        /// </summary>
        /// <param name="saved">A game's stored settings, null for one never saved.</param>
        public static AdaptivePreset SettingsOf(string game, IReadOnlyList<GameLauncherItem> games, Func<string, AdaptivePreset?> saved) =>
            Find(game, games) is { } item ? SettingsOf(item, games, saved) : saved(game) ?? new AdaptivePreset();

        private static AdaptivePreset SettingsOf(GameLauncherItem item, IReadOnlyList<GameLauncherItem> games, Func<string, AdaptivePreset?> saved)
        {
            AdaptivePreset own = saved(item.gameName) ?? new AdaptivePreset();
            GameLauncherItem? parent = own.ParentMode is null
                ? null
                : ParentsOf(item, games).FirstOrDefault(other => other.gameName == own.ParentMode);
            return parent is null ? own : own.Over(SettingsOf(parent, games, saved));
        }

        private static GameLauncherItem? Find(string game, IReadOnlyList<GameLauncherItem> games) =>
            games.FirstOrDefault(item => item.gameName == game);

        private static IEnumerable<GameLauncherItem> ParentsOf(GameLauncherItem item, IReadOnlyList<GameLauncherItem> games) =>
            games.Where(other => Holds(PathOf(other), PathOf(item))).OrderByDescending(other => PathOf(other).Length);

        private static bool Holds(string folder, string path) =>
            folder.Length > 0 && path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        /// <summary>The entry's folder or .exe; launchers write theirs with either slash, some with one at the end.</summary>
        private static string PathOf(GameLauncherItem item) =>
            item.path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar).TrimEnd(Path.DirectorySeparatorChar);
    }
}