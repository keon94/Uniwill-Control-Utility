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
    /// Picks cores: one toggle per physical core (both of its threads), grouped by CCD, each
    /// CCD with a box that picks all of it. At least one core stays picked.
    /// </summary>
    public sealed class CoreAffinityPicker : StackPanel
    {
        /// <summary>The CPU's layout, read once.</summary>
        public static CpuTopology Topology { get; } = CpuTopologyReader.Read();

        private readonly List<ToggleButton> _cores = new();
        private readonly List<(CheckBox All, ToggleButton[] Cores)> _ccds = new();
        private bool _showing;

        /// <summary>Raised when the user changes the picked cores.</summary>
        public event EventHandler? Edited;

        public CoreAffinityPicker()
        {
            foreach (Ccd ccd in Topology.Ccds)
                Children.Add(CcdRow(ccd));
        }

        /// <summary>Whether Windows reported more than one core to pick from.</summary>
        public bool IsAvailable => _cores.Count > 1;

        /// <summary>The picked cores' indexes.</summary>
        public List<int> Cores => _cores.Where(t => t.IsChecked == true).Select(t => (int)t.Tag).ToList();

        /// <summary>Shows a saved pick; none (or none still present) picks every core.</summary>
        public void Show(IEnumerable<int>? cores)
        {
            var picked = cores?.ToHashSet() ?? new HashSet<int>();
            if (!_cores.Any(t => picked.Contains((int)t.Tag)))
                picked = _cores.Select(t => (int)t.Tag).ToHashSet();

            _showing = true;
            foreach (ToggleButton core in _cores)
                core.IsChecked = picked.Contains((int)core.Tag);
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
            ToggleButton[] toggles = ccd.Cores.Select(core => CoreToggle(core.Index)).ToArray();
            foreach (ToggleButton toggle in toggles)
                row.Children.Add(toggle);
            _cores.AddRange(toggles);
            _ccds.Add((all, toggles));

            all.Click += (_, _) => SetCcd(toggles, all.IsChecked == true);

            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            panel.Children.Add(all);
            panel.Children.Add(row);
            return panel;
        }

        private ToggleButton CoreToggle(int index)
        {
            var toggle = new ToggleButton
            {
                Content = index.ToString(),
                Tag = index,
                MinWidth = 40,
                Margin = new Thickness(0, 0, 4, 4),
            };
            toggle.Click += (_, _) => Changed(toggle);
            return toggle;
        }

        private void SetCcd(ToggleButton[] toggles, bool on)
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
            if (_cores.All(t => t.IsChecked != true))
                last.IsChecked = true;

            SyncCcdBoxes();
            Edited?.Invoke(this, EventArgs.Empty);
        }

        private void SyncCcdBoxes()
        {
            foreach ((CheckBox all, ToggleButton[] cores) in _ccds)
                all.IsChecked = cores.All(t => t.IsChecked == true);
        }
    }
}
