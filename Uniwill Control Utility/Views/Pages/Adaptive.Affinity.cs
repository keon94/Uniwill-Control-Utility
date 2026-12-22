using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using CpuAffinityUtility;
using Uniwill_Control_Utility.Scripts.Misc;
using Uniwill_Control_Utility.Services;
using Uniwill_Control_Utility.Views.Controls;
using AdaptedProcess = Uniwill_Control_Utility.Services.AdaptiveGameDetector.AdaptedProcess;

namespace Uniwill_Control_Utility.Views.Pages
{
    /// <summary>
    /// The CPU Affinity override: the logical processors the running game's processes may use. It reaches
    /// every process in "Running adapted apps" each time that list is read (a game window
    /// opening or closing, a listed process exiting), so a process the game starts later gets
    /// it too. A process that stops being the game's, or the override going off, gets the
    /// cores it would otherwise have: the base preset's CCD choice, else every core.
    /// </summary>
    public partial class Adaptive
    {
        // The processes given the game's cores, and the mask each was given.
        private readonly Dictionary<int, ulong> _affinityGiven = new();

        private static CpuTopology Topology => CoreAffinityPicker.Topology;

        /// <summary>The running game's cores as a mask, or null when its override is off.</summary>
        private ulong? GameAffinity()
        {
            if (AdaptiveGame.Current is not { } game || !corePicker.IsAvailable)
                return null;

            List<int>? threads = Live
                ? (cbxAffinityEnabled.IsChecked == true ? corePicker.Threads : null)
                : adaptivePresetManager.GetPreset(game) is { AffinityEnabled: true } saved ? saved.AffinityThreads : null;

            return threads is null ? null : Topology.MaskOf(threads) is var mask && mask != 0 ? mask : null;
        }

        /// <summary>Gives the listed processes the game's cores, and the ones it gave before back their own.</summary>
        private void ApplyAffinity(List<AdaptedProcess> adapted)
        {
            ulong? mask = GameAffinity();
            var listed = adapted.Select(p => p.Id).ToHashSet();

            foreach (int id in _affinityGiven.Keys.Where(id => mask is null || !listed.Contains(id)).ToList())
            {
                SetAffinity(id, CpuAffinityManager.CurrentMask ?? Topology.AllMask);
                _affinityGiven.Remove(id);
            }

            if (mask is not { } cores)
                return;

            foreach (AdaptedProcess process in adapted.Where(p => !_affinityGiven.TryGetValue(p.Id, out ulong given) || given != cores))
            {
                if (SetAffinity(process.Id, cores))
                {
                    _affinityGiven[process.Id] = cores;
                    DiagnosticLogger.LogInfo($"[Adaptive] CPU affinity: {process} on logical processors {CpuTopology.Describe(cores)}");
                }
            }
        }

        /// <summary>False when the process is gone or won't let UCU change it (anti-cheat, protected).</summary>
        private static bool SetAffinity(int id, ulong mask)
        {
            try
            {
                using Process process = Process.GetProcessById(id);
                process.ProcessorAffinity = (IntPtr)(long)mask;
                return true;
            }
            catch (ArgumentException)
            {
                return false; // exited
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogWarning($"[Adaptive] CPU affinity: process {id} refused it: {ex.Message}");
                return false;
            }
        }

        /// <summary>The override or its cores changed on the shown, running game: apply now.</summary>
        private void Affinity_Changed(object? sender, EventArgs e)
        {
            if (Live)
                _ = RefreshRunningAppsAsync();
        }

        private void WriteAffinityTo(AdaptivePreset game)
        {
            if (corePicker.IsAvailable)
                game.AffinityThreads = corePicker.Threads;
        }

        private void Affinity_Toggled(object sender, RoutedEventArgs e) => Affinity_Changed(sender, e);
    }
}
