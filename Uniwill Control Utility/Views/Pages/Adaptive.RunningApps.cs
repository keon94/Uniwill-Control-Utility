using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Uniwill_Control_Utility.Services;
using static Uniwill_Control_Utility.Scripts.Game_Manager;
using AdaptedProcess = Uniwill_Control_Utility.Services.AdaptiveGameDetector.AdaptedProcess;

namespace Uniwill_Control_Utility.Views.Pages
{
    /// <summary>
    /// The "Running adapted apps" list: the processes of the game Adaptive Mode is tuning for,
    /// whatever its cards do. It is read again when a game window opens or closes, when a
    /// listed process exits, and when the list is opened; each read also gives those
    /// processes the game's cores and overlay (<see cref="ApplyAffinity"/>, <see cref="ApplyOverlay()"/>).
    ///
    /// A listed process exiting also looks for the running game again: a game hides its window
    /// before its process ends, and Windows reports no window event when the process does.
    /// </summary>
    public partial class Adaptive
    {
        // Each listed process, watched for its exit.
        private readonly Dictionary<int, ProcessExitWatch> _adaptedProcesses = new();

        // A newer read supersedes one still running.
        private int _runningAppsRead;

        private async Task RefreshRunningAppsAsync()
        {
            int read = ++_runningAppsRead;
            string? game = AdaptiveGame.Current;
            IReadOnlyList<GameLauncherItem> games = AdaptiveGames;

            List<AdaptedProcess> adapted = game is null
                ? new()
                : await Task.Run(() => AdaptiveGameDetector.ProcessesOf(games, game));
            if (read != _runningAppsRead)
                return;

            WatchExits(adapted);
            ApplyAffinity(adapted);
            ApplyOverlay(adapted);
            ShowRunningApps(adapted);

            // The last process can exit between detection seeing it and this read. With no exit or
            // window left to report the game's end, look once more instead of tuning for it forever.
            if (game is not null && _adaptedProcesses.Count == 0 && !_gameWatcher.WillRaise)
                _gameWatcher.CheckAgainIn(GameExitGrace);
        }

        private void ShowRunningApps(List<AdaptedProcess> adapted)
        {
            btnRunningApps.Content = adapted.Count == 0
                ? LocalizationService.Get("Running adapted apps")
                : LocalizationService.Format("Running adapted apps ({0})", adapted.Count);

            menuRunningApps.Items.Clear();
            if (adapted.Count == 0)
            {
                menuRunningApps.Items.Add(new MenuItem { Header = LocalizationService.Get("No adapted app is running"), IsEnabled = false });
                return;
            }

            foreach (AdaptedProcess process in adapted)
                menuRunningApps.Items.Add(new MenuItem { Header = process.ToString(), StaysOpenOnClick = true });
        }

        /// <summary>Watches the listed processes for their exit, and stops watching the others.</summary>
        private void WatchExits(List<AdaptedProcess> adapted)
        {
            var listed = adapted.Select(p => p.Id).ToHashSet();
            foreach (int id in _adaptedProcesses.Keys.Where(id => !listed.Contains(id)).ToList())
            {
                _adaptedProcesses[id].Dispose();
                _adaptedProcesses.Remove(id);
            }

            foreach (int id in listed.Where(id => !_adaptedProcesses.ContainsKey(id)))
            {
                if (ProcessExitWatch.Start(id, OnAdaptedProcessExited) is { } watch)
                    _adaptedProcesses[id] = watch;
            }
        }

        // Detection ends by reading the list again.
        private void OnAdaptedProcessExited() =>
            Dispatcher.BeginInvoke(() => OnGameWindowsChanged(this, EventArgs.Empty));

        private void menuRunningApps_Opened(object sender, RoutedEventArgs e) => _ = RefreshRunningAppsAsync();
    }
}
