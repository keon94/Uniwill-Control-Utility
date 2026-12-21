using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using static Uniwill_Control_Utility.Scripts.Game_Manager;

namespace Uniwill_Control_Utility.Services
{
    /// <summary>
    /// Which configured game is running, by Adaptive Mode's rules. A process match wins: the
    /// first game in list order with a running process. Only when none matches do window
    /// titles count, and then the longest matching game name wins. Apps added with Browse
    /// match by their .exe or folder only (<see cref="AdaptiveCustomApps.Matches"/>).
    /// </summary>
    internal static class AdaptiveGameDetector
    {
        /// <summary>A process a game is tuned for, shown as "foo.exe (1234)".</summary>
        internal readonly record struct AdaptedProcess(string Exe, int Id)
        {
            public override string ToString() => $"{Exe} ({Id})";
        }

        internal readonly record struct RunningProcess(string? ImagePath, string Name, int Id = 0);

        // Window classes that are NOT games (browsers, notifications, taskbar, etc.)
        private static readonly HashSet<string> ExcludedWindowClasses = new(StringComparer.OrdinalIgnoreCase)
        {
            // Browsers
            "Chrome_WidgetWin_1",      // Chrome/Edge/Electron windows
            "MozillaWindowClass",       // Firefox
            "IEFrame",                   // Internet Explorer
            // Editors
            "Notepad",                   // Notepad
            "Notepad++",                 // Notepad++
            "OpusApp",                   // Notepad++ (older)
            // Shell / Explorer
            "Shell_TrayWnd",             // Taskbar
            "Shell_SecondaryTrayWnd",    // Secondary taskbar
            "Shell_HostWindow",          // System tray host
            "Shell_Dialog",              // Shell dialogs
            "Shell_RenderedToolsWindow", // Shell tools
            "Shell_ScopeHost",           // Scope host
            "Shell_SideStrip",           // Explorer sidebar
            "Explorer_ImmersiveModeWindow", // File Explorer
            "CabinetWClass",             // File Explorer (older)
            "Progman",                   // Desktop
            "WorkerW",                   // Desktop worker windows
            // Notifications
            "NotifyIconOverflowWindow",  // System tray overflow
            "ToastContainerWindow",      // Notification toasts
            "WindowsToastContainerWindow", // Windows 11 toasts
            "AmoHost",                   // Action Center host
            // UWP / Modern UI
            "Windows.UI.Core.CoreWindow", // UWP popup windows
            "XamlExplorerHostIslandWindow", // UWP windows
            "ApplicationFrameWindow",    // UWP host window
            // Search / Start
            "SearchUI",                  // Windows Search
            "Start",                     // Start menu
            "ServiceHubStartMenuRoot",   // Start menu root
            // Input
            "MSCTF_UIElementCandidateWindowClassName", // Input method
            "IME",                       // Input method editor
            // Misc system
            "TaskListThumbnailWnd",      // Task view thumbnails
            "DVDDetectionDialog",        // DVD detection dialog
            "DVDDetectionDialogParent",  // DVD detection dialog parent
            "MessageWindow",             // Hidden message windows
            "MS_CursorWindow",           // Cursor windows
            "ForegroundStaging"          // Foreground staging
        };

        /// <summary>The running game's name, or null. <paramref name="eligible"/> drops games excluded from switching.</summary>
        public static string? Detect(IReadOnlyList<GameLauncherItem> games, Func<GameLauncherItem, bool> eligible) =>
            ByProcess(games, eligible, RunningProcesses()) ?? ByTitle(games, eligible, GameWindowTitles());

        /// <summary>
        /// The processes Adaptive Mode is tuning <paramref name="game"/> for, by the rule that
        /// found it: the processes that match it, else the ones showing a window with its name.
        /// </summary>
        public static List<AdaptedProcess> ProcessesOf(IReadOnlyList<GameLauncherItem> games, string game) =>
            games.FirstOrDefault(g => g.gameName == game) is { } item
                ? ProcessesOf(item, RunningProcesses(), TopLevelWindows.Visible())
                : new();

        internal static List<AdaptedProcess> ProcessesOf(
            GameLauncherItem game, IReadOnlyList<RunningProcess> processes, IReadOnlyList<WindowFacts> windows)
        {
            IEnumerable<AdaptedProcess> matched = processes
                .Where(process => MatchesProcess(game, process))
                .Select(process => new AdaptedProcess(ExeName(process.ImagePath, process.Name), process.Id));

            if (!matched.Any())
            {
                matched = windows
                    .Where(window => !ExcludedWindowClasses.Contains(window.ClassName) && MatchesTitle(game, window.Title))
                    .Select(window => new AdaptedProcess(ExeName(window.ImagePath, window.ProcessName), window.ProcessId));
            }

            return matched.Distinct().OrderBy(p => p.Exe, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Id).ToList();
        }

        private static string ExeName(string? imagePath, string name) =>
            imagePath is not null ? System.IO.Path.GetFileName(imagePath) : name + ".exe";

        /// <summary>
        /// True when a window can change what <see cref="Detect"/> answers: its process or its
        /// title matches a configured game.
        /// </summary>
        public static bool IsGameWindow(IReadOnlyList<GameLauncherItem> games, WindowFacts window)
        {
            var process = new RunningProcess(window.ImagePath, window.ProcessName);
            bool titleCounts = !ExcludedWindowClasses.Contains(window.ClassName);
            return games.Any(game => MatchesProcess(game, process) || (titleCounts && MatchesTitle(game, window.Title)));
        }

        internal static string? ByProcess(
            IEnumerable<GameLauncherItem> games, Func<GameLauncherItem, bool> eligible, IReadOnlyList<RunningProcess> processes) =>
            games.FirstOrDefault(game => processes.Any(process => MatchesProcess(game, process)) && eligible(game))?.gameName;

        internal static string? ByTitle(
            IEnumerable<GameLauncherItem> games, Func<GameLauncherItem, bool> eligible, IReadOnlyList<string> titles) =>
            games.Where(game => titles.Any(title => MatchesTitle(game, title)) && eligible(game))
                .Select(game => game.gameName)
                .OrderByDescending(name => name.Length)
                .FirstOrDefault();

        /// <summary>
        /// A scanned game runs when a process image sits under its install path, or a process
        /// name contains its executable's name.
        /// </summary>
        internal static bool MatchesProcess(GameLauncherItem game, RunningProcess process)
        {
            if (string.IsNullOrEmpty(game.path))
                return false;
            if (AdaptiveCustomApps.IsCustom(game))
                return AdaptiveCustomApps.Matches(game, process.ImagePath, process.Name);

            return process.ImagePath?.Contains(game.path, StringComparison.OrdinalIgnoreCase) == true
                || (!string.IsNullOrEmpty(game.exe) && process.Name.Contains(game.exe, StringComparison.OrdinalIgnoreCase));
        }

        internal static bool MatchesTitle(GameLauncherItem game, string title) =>
            !AdaptiveCustomApps.IsCustom(game)
            && !string.IsNullOrEmpty(game.gameName)
            && title.Contains(game.gameName, StringComparison.OrdinalIgnoreCase);

        private static List<RunningProcess> RunningProcesses()
        {
            var running = new List<RunningProcess>();
            foreach (Process process in Process.GetProcesses())
            {
                using (process)
                    running.Add(new RunningProcess(ProcessImage.PathOf(process.Id), process.ProcessName, process.Id));
            }
            return running;
        }

        private static List<string> GameWindowTitles() =>
            TopLevelWindows.Visible()
                .Where(window => !ExcludedWindowClasses.Contains(window.ClassName))
                .Select(window => window.Title)
                .ToList();
    }
}