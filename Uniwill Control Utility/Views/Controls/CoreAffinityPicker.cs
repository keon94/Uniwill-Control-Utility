using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>
    /// Picks logical processors: one toggle per thread, numbered as Windows numbers them, a
    /// core's threads side by side, grouped by CCD, each CCD with a box that picks all of it.
    /// At least one thread stays picked.
    /// </summary>
    public sealed class CoreAffinityPicker : StackPanel
    {
        /// <summary>The CPU's layout, read once.</summary>
        public static CpuTopology Topology => MachineTopology.Current;

        private readonly List<ToggleButton> _threads = new();
        private readonly List<(CheckBox All, ToggleButton[] Threads)> _ccds = new();
        private bool _showing;

        /// <summary>Raised when the user changes the picked threads.</summary>
        public event EventHandler? Edited;

        public CoreAffinityPicker()
        {
            foreach (Ccd ccd in Topology.Ccds)
                Children.Add(CcdRow(ccd));
        }

        /// <summary>Whether Windows reported more than one logical processor to pick from.</summary>
        public bool IsAvailable => _threads.Count > 1;

        /// <summary>The picked logical processors.</summary>
        public List<int> Threads => _threads.Where(t => t.IsChecked == true).Select(t => (int)t.Tag).ToList();

        /// <summary>Shows a saved pick; none (or none still present) picks every thread.</summary>
        public void Show(IEnumerable<int>? threads)
        {
            var picked = threads?.ToHashSet() ?? new HashSet<int>();
            if (!_threads.Any(t => picked.Contains((int)t.Tag)))
                picked = _threads.Select(t => (int)t.Tag).ToHashSet();

            _showing = true;
            foreach (ToggleButton thread in _threads)
                thread.IsChecked = picked.Contains((int)thread.Tag);
            SyncCcdBoxes();
            _showing = false;
        }

        private FrameworkElement CcdRow(Ccd ccd)
        {
            var all = new CheckBox
            {
                Content = Topology.Ccds.Count == 1 ? LocalizationService.Get("All cores")
                    : ccd.IsX3D ? LocalizationService.Format("CCD {0} · 3D V-Cache", ccd.Index)
                    : LocalizationService.Format("CCD {0}", ccd.Index),
                Margin = new Thickness(0, 0, 0, 4),
            };

            var row = new WrapPanel();
            var toggles = new List<ToggleButton>();
            foreach (CpuCore core in ccd.Cores)
            {
                var pair = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 4) };
                foreach (int lp in core.LogicalProcessors)
                {
                    ToggleButton toggle = ThreadToggle(lp, core.Index);
                    pair.Children.Add(toggle);
                    toggles.Add(toggle);
                }
                row.Children.Add(pair);
            }
            _threads.AddRange(toggles);
            _ccds.Add((all, toggles.ToArray()));

            all.Click += (_, _) => SetCcd(toggles, all.IsChecked == true);

            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            panel.Children.Add(all);
            panel.Children.Add(row);
            return panel;
        }

        private ToggleButton ThreadToggle(int logicalProcessor, int core)
        {
            var toggle = new ToggleButton
            {
                Content = logicalProcessor.ToString(),
                Tag = logicalProcessor,
                ToolTip = LocalizationService.Format("Core {0}", core),
                MinWidth = 40,
                Margin = new Thickness(0, 0, 2, 0),
            };
            toggle.Click += (_, _) => Changed(toggle);
            return toggle;
        }

        private void SetCcd(List<ToggleButton> toggles, bool on)
        {
            foreach (ToggleButton toggle in toggles)
                toggle.IsChecked = on;
            Changed(toggles[0]);
        }

        private void Changed(ToggleButton last)
        {
            if (_showing)
                return;

            // An empty pick would leave the game nowhere to run: keep the one just switched off.
            if (_threads.All(t => t.IsChecked != true))
                last.IsChecked = true;

            SyncCcdBoxes();
            Edited?.Invoke(this, EventArgs.Empty);
        }

        private void SyncCcdBoxes()
        {
            foreach ((CheckBox all, ToggleButton[] threads) in _ccds)
                all.IsChecked = threads.All(t => t.IsChecked == true);
        }
    }
}