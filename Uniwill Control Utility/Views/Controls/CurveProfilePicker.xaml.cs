using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>
    /// Picks a curve profile: the read-only defaults (gray) followed by the user's own. The +
    /// button names a new one, and a right-click on one of the user's offers to delete it. The
    /// picker owns no data: the page answers its events and calls <see cref="Show"/> again.
    /// With <see cref="IsSelectOnly"/> it only picks.
    /// </summary>
    public partial class CurveProfilePicker : UserControl
    {
        private readonly ContextMenu _entryMenu = new();
        private Entry? _menuEntry;
        private bool _filling;

        /// <summary>Hides the + button and the delete menu, for a page that only refers to profiles.</summary>
        public bool IsSelectOnly
        {
            get => AddButton.Visibility != Visibility.Visible;
            set => AddButton.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>The selected profile's name; null while the box is empty.</summary>
        public string? Selected => (Profiles.SelectedItem as Entry)?.Name;

        /// <summary>The user selected a profile. Not raised by <see cref="Show"/>.</summary>
        public event EventHandler<string>? ProfileSelected;

        /// <summary>The user asked for a new profile of this (free) name.</summary>
        public event EventHandler<string>? ProfileAdded;

        /// <summary>The user asked to delete one of their profiles.</summary>
        public event EventHandler<string>? ProfileDeleted;

        public CurveProfilePicker()
        {
            InitializeComponent();
            Profiles.ItemContainerStyle = EntryStyle();

            var delete = new MenuItem { Header = "Delete" };
            delete.Click += (_, _) => { if (_menuEntry is { } entry) ProfileDeleted?.Invoke(this, entry.Name); };
            _entryMenu.Items.Add(delete);
        }

        /// <summary>Lists the profiles and selects one; null leaves the box empty.</summary>
        public void Show(IEnumerable<string> defaults, IEnumerable<string> customs, string? selected)
        {
            Entry[] entries = defaults.Select(name => new Entry(name, LocalizationService.Get(name), IsDefault: true))
                .Concat(customs.Select(name => new Entry(name, name, IsDefault: false)))
                .ToArray();

            _filling = true;
            Profiles.ItemsSource = entries;
            Profiles.SelectedItem = entries.FirstOrDefault(e => e.Name == selected);
            _filling = false;
        }

        private IReadOnlyCollection<string> TakenNames() =>
            Profiles.Items.OfType<Entry>().SelectMany(e => new[] { e.Name, e.Label }).ToArray();

        private Style EntryStyle()
        {
            var style = new Style(typeof(ComboBoxItem), TryFindResource(typeof(ComboBoxItem)) as Style);
            style.Setters.Add(new EventSetter(PreviewMouseRightButtonUpEvent, new MouseButtonEventHandler(Entry_RightClick)));

            var isDefault = new DataTrigger { Binding = new System.Windows.Data.Binding(nameof(Entry.IsDefault)), Value = true };
            isDefault.Setters.Add(new Setter(ForegroundProperty, new DynamicResourceExtension("TextFillColorTertiaryBrush")));
            style.Triggers.Add(isDefault);
            return style;
        }

        private void Profiles_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_filling && Profiles.SelectedItem is Entry entry)
                ProfileSelected?.Invoke(this, entry.Name);
        }

        private void Entry_RightClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (IsSelectOnly || sender is not ComboBoxItem { DataContext: Entry { IsDefault: false } entry } item)
                return;

            _menuEntry = entry;
            _entryMenu.PlacementTarget = item;
            _entryMenu.Placement = PlacementMode.MousePoint;
            _entryMenu.IsOpen = true;
        }

        private void AddButton_Click(object sender, RoutedEventArgs e)
        {
            NameBox.Text = CurveProfileNames.Unused(LocalizationService.Get(CurveProfileNames.Custom), TakenNames());
            NamePopup.IsOpen = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                NameBox.Focus();
                NameBox.SelectAll();
            });
        }

        private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string name = NameBox.Text.Trim();
            ConfirmButton.IsEnabled = name.Length > 0 && !CurveProfileNames.IsTaken(name, TakenNames());
        }

        private void NameBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                AddNamedProfile();
            else if (e.Key == Key.Escape)
                NamePopup.IsOpen = false;
            else
                return;
            e.Handled = true;
        }

        private void ConfirmButton_Click(object sender, RoutedEventArgs e) => AddNamedProfile();

        private void AddNamedProfile()
        {
            if (!ConfirmButton.IsEnabled)
                return;

            NamePopup.IsOpen = false;
            ProfileAdded?.Invoke(this, NameBox.Text.Trim());
        }

        /// <summary>One profile in the list. ToString is what a screen reader announces.</summary>
        private sealed record Entry(string Name, string Label, bool IsDefault)
        {
            public override string ToString() => Label;
        }
    }
}