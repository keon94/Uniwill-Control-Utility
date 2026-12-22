using System;
using System.Collections.Generic;
using System.Linq;
using static Uniwill_Control_Utility.Scripts.Game_Manager;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Discovered games the owner took off the Adaptive list. A launcher scan finds them again
    /// every time, so their names are kept in the config store, section <see cref="Section"/>,
    /// one row each. Only Adaptive Mode leaves them out; the FPS overlay still knows them as games.
    /// </summary>
    internal static class AdaptiveRemovedGames
    {
        public const string Section = "adaptive-removed-games";

        private static readonly object Gate = new();

        // Replaced, never changed: detection reads it from other threads on every window event.
        private static volatile HashSet<string>? _names;


        /// <summary>True for a removed game. An app added with Browse never is: removing one deletes it.</summary>
        public static bool Contains(GameLauncherItem game) => IsRemoved(game, Names());

        internal static bool IsRemoved(GameLauncherItem game, IReadOnlySet<string> names) =>
            !AdaptiveCustomApps.IsCustom(game) && names.Contains(game.gameName);

        public static void Add(string name) => Change(names => names.Add(name) ? new() { [name] = "" } : null);

        /// <summary>Takes the name back, whatever its case was when it was removed.</summary>
        public static void PutBack(string name) => Change(names =>
        {
            List<string> stored = names.Where(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)).ToList();
            names.ExceptWith(stored);
            return stored.Count == 0 ? null : stored.ToDictionary(n => n, n => (string?)null);
        });

        private static HashSet<string> Names()
        {
            if (_names is { } names)
                return names;
            lock (Gate)
                return _names ??= Read();
        }

        /// <summary>Changes a copy of the names; the rows it returns (null value: removed) are written, then the copy replaces the set.</summary>
        private static void Change(Func<HashSet<string>, Dictionary<string, string?>?> change)
        {
            lock (Gate)
            {
                HashSet<string> names = NameSet(Names());
                if (change(names) is not { } rows)
                    return;
                ConfigDatabase.Store.Write(Section, rows);
                _names = names;
            }
        }

        private static HashSet<string> Read() => NameSet(ConfigDatabase.Store.Read(Section).Keys);

        private static HashSet<string> NameSet(IEnumerable<string> names) => new(names, StringComparer.OrdinalIgnoreCase);
    }
}
