using System;
using System.Collections.Generic;
using System.Linq;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.Services;
using AdaptedProcess = Uniwill_Control_Utility.Services.AdaptiveGameDetector.AdaptedProcess;

namespace Uniwill_Control_Utility.Views.Pages
{
    /// <summary>
    /// The Overlay override: the running game's own overlay. It covers the processes in "Running
    /// adapted apps" only, so another app in front keeps the Overlay page's.
    /// </summary>
    public partial class Adaptive
    {
        private HashSet<int> _overlayProcesses = new();

        /// <summary>The running game's overlay, its own or its parent's; null when neither has one.</summary>
        private GameOverlay? RunningOverlay()
        {
            if (AdaptiveGame.Current is not { } game || !Settings.Default.EnableOverlayNavigation)
                return null;

            if (Live)
                return ShownAsRun().OverlayEnabled ? ReadOverlay() : null;

            return SavedAsRun(game) is { OverlayEnabled: true } saved ? saved.Overlay : null;
        }

        private void ApplyOverlay(List<AdaptedProcess> adapted)
        {
            _overlayProcesses = adapted.Select(process => process.Id).ToHashSet();
            ApplyOverlay();
        }

        private void ApplyOverlay() => App.GetService<OverlayManagerService>()?.SetGameOverlay(RunningOverlay(), _overlayProcesses);

        /// <summary>An edit of the shown, running game applies at once.</summary>
        private void Overlay_Changed(object? sender, EventArgs e)
        {
            if (Live && !_loadingGame)
                ApplyOverlay();
        }

        private GameOverlay ReadOverlay() => overlayMetrics.WriteTo(new GameOverlay { Show = cbxOverlayShow.IsChecked == true });

        private void LoadOverlayToUI(AdaptivePreset game)
        {
            cbxOverlayShow.IsChecked = game.Overlay.Show;
            overlayMetrics.Load(game.Overlay);
        }

        /// <summary>The Overlay page's settings, in the shape of a game's.</summary>
        private static GameOverlay PageOverlay()
        {
            OverlayOptions page = App.GetService<OverlayManagerService>()?.CurrentOptions ?? new OverlayOptions();
            return new GameOverlay(page) { Show = page.Enabled };
        }
    }
}
