using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Uniwill_Control_Utility.Scripts.Misc;
using static Uniwill_Control_Utility.Scripts.Game_Manager;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Games and apps the owner added to Adaptive Mode with Browse: an .exe no launcher scan
    /// finds. Kept in %APPDATA%\UCU\adaptive_custom_apps.json and merged into every library
    /// scan, so the picker and detection treat them like discovered games. Each is matched
    /// by its exact path.
    /// </summary>
    internal static class AdaptiveCustomApps
    {
        /// <summary>The app type <see cref="Scripts.Game_Manager.LaunchApp"/> starts by path.</summary>
        internal const string AppType = "Exe";

        private sealed record Entry(string Name, string Path);

        private static readonly object Gate = new();

        private static string FilePath => System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UCU", "adaptive_custom_apps.json");

        /// <summary>Every added app, as library items.</summary>
        public static IReadOnlyList<GameLauncherItem> All()
        {
            lock (Gate)
                return Read().Select(ToItem).ToList();
        }

        public static bool IsCustom(GameLauncherItem? item) => item?.appType == AppType;

        /// <summary>
        /// Adds <paramref name="exePath"/> under a name none of <paramref name="takenNames"/>
        /// uses, and returns it. The same .exe added twice returns the existing entry.
        /// </summary>
        public static GameLauncherItem Add(string exePath, IEnumerable<string> takenNames)
        {
            lock (Gate)
            {
                List<Entry> entries = Read();
                if (entries.FirstOrDefault(e => SamePath(e.Path, exePath)) is { } existing)
                    return ToItem(existing);

                var entry = new Entry(NameFor(exePath, DescriptionOf(exePath), takenNames), exePath);
                entries.Add(entry);
                Write(entries);
                DiagnosticLogger.LogInfo($"[Adaptive] added '{entry.Name}' ({exePath})");
                return ToItem(entry);
            }
        }

        public static void Remove(string name)
        {
            lock (Gate)
            {
                List<Entry> entries = Read();
                if (entries.RemoveAll(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) > 0)
                    Write(entries);
            }
        }

        /// <summary>
        /// The picker name for an .exe: its file description, else the file name. One that is
        /// taken gets the file name added, then a number, so every game keeps its own preset.
        /// </summary>
        internal static string NameFor(string exePath, string? description, IEnumerable<string> takenNames)
        {
            var taken = new HashSet<string>(takenNames, StringComparer.OrdinalIgnoreCase);
            string fileName = System.IO.Path.GetFileNameWithoutExtension(exePath);
            string name = string.IsNullOrWhiteSpace(description) ? fileName : description.Trim();

            if (!taken.Contains(name))
                return name;

            string qualified = $"{name} ({fileName})";
            string candidate = qualified;
            for (int n = 2; taken.Contains(candidate); n++)
                candidate = $"{qualified} {n}";
            return candidate;
        }

        private static GameLauncherItem ToItem(Entry entry) => new()
        {
            gameName = entry.Name,
            appType = AppType,
            path = entry.Path,
            exe = System.IO.Path.GetFileNameWithoutExtension(entry.Path),
        };

        private static string? DescriptionOf(string exePath)
        {
            try
            {
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(exePath);
                return string.IsNullOrWhiteSpace(info.FileDescription) ? info.ProductName : info.FileDescription;
            }
            catch (FileNotFoundException)
            {
                return null;
            }
        }

        private static bool SamePath(string a, string b) =>
            string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

        private static List<Entry> Read()
        {
            try
            {
                return File.Exists(FilePath)
                    ? JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(FilePath)) ?? new List<Entry>()
                    : new List<Entry>();
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                DiagnosticLogger.LogWarning($"[Adaptive] added apps could not be read: {ex.Message}");
                return new List<Entry>();
            }
        }

        private static void Write(List<Entry> entries)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
