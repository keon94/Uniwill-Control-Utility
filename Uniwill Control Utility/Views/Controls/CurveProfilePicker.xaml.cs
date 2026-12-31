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
    /// Picks a curve profile: the read-only defaults (gray) followed by the user's own. The
    /// buttons add one, and rename or delete the selected one if it is the user's; a right-click
    /// in the list does the same for any of the user's. The picker owns no data: the page
    /// answers its events and calls <see cref="Show"/> again.
    /// With <see cref="IsSelectOnly"/> it only picks.
    /// </summary>
    public partial class CurveProfilePicker : UserControl
    {
        private readonly ContextMenu _entryMenu = new();
        private readonly MenuItem _deleteItem;
        private Entry? _menuEntry;
        private Entry? _renaming;
        private bool _filling;

        /// <summary>Hides the buttons and the entry menu, for a page that only refers to profiles.</summary>
        public bool IsSelectOnly
        {
            get => Actions.Visibility != Visibility.Visible;
            set => Actions.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>The last profile left cannot be deleted, for a page that always has one selected.</summary>
        public bool KeepsLast { get; set; }

        /// <summary>A new profile's suggested name: this, or "this 2", "this 3", ... Localized.</summary>
        public string NewNameStem { get; set; } = CurveProfileNames.Custom;

        /// <summary>The selected profile's name; null while the box is empty.</summary>
        public string? Selected => (Profiles.SelectedItem as Entry)?.Name;

        /// <summary>The user selected a profile. Not raised by <see cref="Show"/>.</summary>
        public event EventHandler<string>? ProfileSelected;

        /// <summary>The user asked for a new profile of this (free) name.</summary>
        public event EventHandler<string>? ProfileAdded;

        /// <summary>The user renamed one of their profiles.</summary>
        public event EventHandler<CurveProfileRename>? ProfileRenamed;

        /// <summary>The user asked to delete one of their profiles, and confirmed it.</summary>
        public event EventHandler<string>? ProfileDeleted;

        public CurveProfilePicker()
        {
            InitializeComponent();
            Profiles.ItemContainerStyle = EntryStyle();

            AddMenuItem("Rename", AskName);
            _deleteItem = AddMenuItem("Delete", ConfirmDelete);
        }

        private MenuItem AddMenuItem(string header, Action<Entry?> action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action(_menuEntry);
            _entryMenu.Items.Add(item);
            return item;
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
            EnableActions();
        }

        /// <summary>A default can be neither renamed nor deleted.</summary>
        private void EnableActions()
        {
            RenameButton.IsEnabled = Profiles.SelectedItem is Entry { IsDefault: false };
            _deleteItem.IsEnabled = !(KeepsLast && Profiles.Items.Count == 1);
            DeleteButton.IsEnabled = RenameButton.IsEnabled && _deleteItem.IsEnabled;
        }

        private IReadOnlyCollection<string> TakenNames(Entry? except = null) =>
            Profiles.Items.OfType<Entry>().Where(e => e != except).SelectMany(e => new[] { e.Name, e.Label }).ToArray();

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
            EnableActions();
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

        private void AddButton_Click(object sender, RoutedEventArgs e) => AskName(renaming: null);

        private void RenameButton_Click(object sender, RoutedEventArgs e) => AskName(Profiles.SelectedItem as Entry);

        private void DeleteButton_Click(object sender, RoutedEventArgs e) => ConfirmDelete(Profiles.SelectedItem as Entry);

        /// <summary>Asks for a new profile's name or, with <paramref name="renaming"/>, for that one's new name.</summary>
        private void AskName(Entry? renaming)
        {
            _renaming = renaming;
            NameBox.Text = renaming?.Name ?? CurveProfileNames.Unused(LocalizationService.Get(NewNameStem), TakenNames());
            CheckName();

            // Queued: the entry menu that may have asked for this must close first.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                NamePopup.IsOpen = true;
                NameBox.Focus();
                NameBox.SelectAll();
            });
        }

        private void ConfirmDelete(Entry? entry)
        {
            if (entry is null)
                return;

            string question = LocalizationService.Format("Delete {0}?", entry.Name);
            if (MessageBox.Show(question, LocalizationService.Get("Delete"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                ProfileDeleted?.Invoke(this, entry.Name);
        }

        private void NameBox_TextChanged(object sender, TextChangedEventArgs e) => CheckName();

        private void CheckName()
        {
            string name = NameBox.Text.Trim();
            ConfirmButton.IsEnabled = name.Length > 0 && !CurveProfileNames.IsTaken(name, TakenNames(except: _renaming));
        }
        private void NameBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                TakeName();
            else if (e.Key == Key.Escape)
                NamePopup.IsOpen = false;
            else
                return;
            e.Handled = true;
        }

        private void ConfirmButton_Click(object sender, RoutedEventArgs e) => TakeName();

        private void TakeName()
        {
            if (!ConfirmButton.IsEnabled)
                return;

            NamePopup.IsOpen = false;
            string name = NameBox.Text.Trim();
            if (_renaming is not { } entry)
                ProfileAdded?.Invoke(this, name);
            else if (name != entry.Name)
                ProfileRenamed?.Invoke(this, new CurveProfileRename(entry.Name, name));
        }
        /// <summary>One profile in the list. ToString is what a screen reader announces.</summary>
        private sealed record Entry(string Name, string Label, bool IsDefault)
        {
            public override string ToString() => Label;
        }
    }
}