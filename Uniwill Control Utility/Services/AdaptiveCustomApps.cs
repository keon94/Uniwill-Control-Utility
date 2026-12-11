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
    /// Games and apps the owner added to Adaptive Mode with Browse, which no launcher scan
    /// finds: an .exe, or a folder whose every .exe (subfolders included) counts as the app.
    /// Kept in %APPDATA%\UCU\adaptive_custom_apps.json and merged into every library scan,
    /// so the picker and detection treat them like discovered games.
    /// </summary>
    internal static class AdaptiveCustomApps
    {
        /// <summary>The app type of an added .exe; <see cref="Scripts.Game_Manager.LaunchApp"/> starts it by path.</summary>
        internal const string AppType = "Exe";

        /// <summary>The app type of an added folder.</summary>
        internal const string FolderType = "Folder";

        private sealed record Entry(string Name, string Path, bool IsFolder = false);

        private static readonly object Gate = new();

        private static string FilePath => System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UCU", "adaptive_custom_apps.json");

        /// <summary>Every added app, as library items.</summary>
        public static IReadOnlyList<GameLauncherItem> All()
        {
            lock (Gate)
                return Read().Select(ToItem).ToList();
        }

        public static bool IsCustom(GameLauncherItem? item) => item?.appType is AppType or FolderType;

        /// <summary>
        /// What the one Add dialog picked: an existing .exe, or a folder. The dialog is a file
        /// picker that also takes a folder: opening a folder and choosing Open returns the
        /// folder plus the placeholder file name, which names nothing. Null for anything else.
        /// </summary>
        public static (string Path, bool IsFolder)? Picked(string chosen)
        {
            if (File.Exists(chosen))
                return string.Equals(System.IO.Path.GetExtension(chosen), ".exe", StringComparison.OrdinalIgnoreCase)
                    ? (chosen, false)
                    : null;

            if (Directory.Exists(chosen))
                return (chosen, true);

            string? folder = System.IO.Path.GetDirectoryName(chosen);
            return folder is not null && Directory.Exists(folder) ? (folder, true) : null;
        }

        /// <summary>
        /// Adds an .exe, or a folder when <paramref name="isFolder"/>, under a name none of
        /// <paramref name="takenNames"/> uses, and returns it. The same one added twice
        /// returns the existing entry.
        /// </summary>
        public static GameLauncherItem Add(string path, bool isFolder, IEnumerable<string> takenNames)
        {
            string fullPath = System.IO.Path.GetFullPath(path).TrimEnd(System.IO.Path.DirectorySeparatorChar);
            lock (Gate)
            {
                List<Entry> entries = Read();
                if (entries.FirstOrDefault(e => e.IsFolder == isFolder && SamePath(e.Path, fullPath)) is { } existing)
                    return ToItem(existing);

                string? description = isFolder ? null : DescriptionOf(fullPath);
                var entry = new Entry(NameFor(fullPath, description, takenNames), fullPath, isFolder);
                entries.Add(entry);
                Write(entries);
                DiagnosticLogger.LogInfo($"[Adaptive] added '{entry.Name}' ({fullPath})");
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
        /// True when a process belongs to the added <paramref name="app"/>: an .exe is that exact
        /// file, a folder holds the process's image anywhere below it. When Windows hides the
        /// image path (<paramref name="imagePath"/> null), an .exe falls back to its file name
        /// and a folder cannot match.
        /// </summary>
        internal static bool Matches(GameLauncherItem app, string? imagePath, string processName)
        {
            if (string.IsNullOrEmpty(imagePath))
                return app.appType == AppType && string.Equals(processName, app.exe, StringComparison.OrdinalIgnoreCase);

            return app.appType == FolderType
                ? imagePath.StartsWith(app.path + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                : string.Equals(imagePath, app.path, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The picker name: an .exe's file description, else the file or folder name. One that
        /// is taken gets that file or folder name added, then a number, so every app keeps its
        /// own preset.
        /// </summary>
        internal static string NameFor(string path, string? description, IEnumerable<string> takenNames)
        {
            var taken = new HashSet<string>(takenNames, StringComparer.OrdinalIgnoreCase);
            string fileName = System.IO.Path.GetFileNameWithoutExtension(path.TrimEnd(System.IO.Path.DirectorySeparatorChar));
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
            appType = entry.IsFolder ? FolderType : AppType,
            path = entry.Path,
            exe = entry.IsFolder ? string.Empty : System.IO.Path.GetFileNameWithoutExtension(entry.Path),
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

        private static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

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
