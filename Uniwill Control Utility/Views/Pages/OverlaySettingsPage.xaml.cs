using System;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Pages
{
    public partial class OverlaySettingsPage : Page
    {
        private readonly OverlayManagerService _overlay;
        private readonly DispatcherTimer _rtssTimer;
        private bool _saveInProgress;

        public OverlaySettingsPage(OverlayManagerService overlay)
        {
            _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));

            InitializeComponent();

            // Suppress auto-save while populating controls from stored settings.
            _saveInProgress = true;
            try
            {
                LoadOptions(_overlay.CurrentOptions);
            }
            finally
            {
                _saveInProgress = false;
            }

            // Wire up UI update handlers and auto-save after initial load is complete.
            EnabledCheckBox.Checked += (_, __) => SaveOptions();
            EnabledCheckBox.Unchecked += (_, __) => SaveOptions();
            StartupCheckBox.Checked += (_, __) => SaveOptions();
            StartupCheckBox.Unchecked += (_, __) => SaveOptions();

            RefreshIntervalNumberBox.ValueChanged += (_, __) => SaveOptions();

            // Poll RTSS status every 2 seconds.
            _rtssTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _rtssTimer.Tick += (_, __) => UpdateRtssStatus();
            _rtssTimer.Start();
            UpdateRtssStatus();

            Loaded += (_, __) => _rtssTimer.Start();
            Unloaded += (_, __) => _rtssTimer.Stop();
        }

        private void UpdateRtssStatus()
        {
            // Session-scoped PROCESS witness, not the shared-memory segment:
            // the segment name is global, RTSS's overlay DLL keeps the mapping
            // open in every process it injected (so it outlives RTSS), and an
            // MSI upgrade that force-kills RTSS leaves a VALID header behind
            // (the DEAD marker is only written on graceful exit). Field report
            // 2026-11-01: the page said "RTSS running" with zero RTSS
            // processes and no OSD - and hid the Start button, removing the
            // self-heal (launching RTSS rewrites the header). The service's
            // process snapshot answers false with zero processes (and falls
            // back to the segment only when a security product refuses the
            // snapshot), so the label, the Start button (CanStart) and the
            // startup gate now read from one witness.
            if (RtssDetectionService.IsRunning())
            {
                RtssStatusIcon.Glyph = "\uE930"; // Positive
                RtssStatusIcon.Foreground = Application.Current.FindResource("SystemFillColorSuccessBrush") as System.Windows.Media.Brush;
                RtssStatusText.Text = LocalizationService.Get("RTSS running");
                RtssStatusText.Foreground = Application.Current.FindResource("TextFillColorSecondaryBrush") as System.Windows.Media.Brush;
                RtssStartButton.Visibility = Visibility.Collapsed;
                RtssStartButton.IsEnabled = true;
            }
            else
            {
                RtssStatusIcon.Glyph = "\uE7BA"; // Warning
                RtssStatusIcon.Foreground = Application.Current.FindResource("SystemFillColorCautionBrush") as System.Windows.Media.Brush;
                RtssStatusText.Text = LocalizationService.Get("RTSS not running");
                RtssStatusText.Foreground = Application.Current.FindResource("SystemFillColorCautionBrush") as System.Windows.Media.Brush;

                // The Start affordance: installed, image located, idle (the
                // prerequisite row's CanStart rule). It stays visible while a
                // start is in flight, disabled - the 2 s poll sees the result.
                RtssStartButton.Visibility = _rtssStartInProgress || RtssLauncher.CanStart()
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                RtssStartButton.IsEnabled = !_rtssStartInProgress;
            }
        }

        private bool _rtssStartInProgress;

        private async void RtssStartButton_Click(object sender, RoutedEventArgs e)
        {
            // The exact prerequisite-row route: ask the engine to place RTSS
            // in this session (no UAC, works with the "run as administrator"
            // flag); without an engine this is the double-click fallback.
            _rtssStartInProgress = true;
            RtssStartButton.IsEnabled = false;

            bool started = await RtssLauncher.StartAsync();

            _rtssStartInProgress = false;
            RtssStartButton.IsEnabled = true;

            if (!started)
            {
                // Nothing came up (consent refused on the fallback, engine
                // down): refresh the row so the state is honest immediately.
                UpdateRtssStatus();
            }
        }

        #region Options Load / Save

        private void LoadOptions(OverlayOptions options)
        {
            EnabledCheckBox.IsChecked = options.Enabled;
            StartupCheckBox.IsChecked = options.ShowOnStartup;
            ToggleOverlayHotkeyTextBox.Text = options.ToggleOverlayHotkey ?? string.Empty;
            ToggleContentsHotkeyTextBox.Text = options.ToggleContentsHotkey ?? string.Empty;
            RefreshIntervalNumberBox.Value = options.RefreshIntervalMs > 0
                ? options.RefreshIntervalMs
                : 500;

            metricsEditor.Load(options);
        }

        private void metricsEditor_Edited(object? sender, EventArgs e) => SaveOptions();

        private OverlayOptions ReadOptions()
        {
            OverlayOptions current = _overlay.CurrentOptions;

            int refreshInterval = (int)Math.Round(
                RefreshIntervalNumberBox.Value ?? 250);

            if (refreshInterval <= 0)
                refreshInterval = 250;

            return metricsEditor.WriteTo(current with
            {
                Enabled = EnabledCheckBox.IsChecked == true,
                ShowOnStartup = StartupCheckBox.IsChecked == true,
                ToggleOverlayHotkey = ToggleOverlayHotkeyTextBox.Text.Trim(),
                ToggleContentsHotkey = ToggleContentsHotkeyTextBox.Text.Trim(),
                RefreshIntervalMs = refreshInterval
            });
        }

        private bool SaveOptions()
        {
            if (_saveInProgress)
                return false;

            _saveInProgress = true;

            try
            {
                OverlayOptions options = ReadOptions();

                _overlay.ApplyOptions(options);
                return true;
            }
            catch (Exception exception)
            {
                MessageBox.Show(
                    LocalizationService.Format("The overlay settings could not be saved.\n\n{0}", exception.Message),
                    LocalizationService.Get("Overlay settings error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);

                return false;
            }
            finally
            {
                _saveInProgress = false;
            }
        }

        private bool SaveOptionsWithValidation()
        {
            if (_saveInProgress)
                return false;

            _saveInProgress = true;

            try
            {
                OverlayOptions options = ReadOptions();

                if (!ValidateOptions(options))
                    return false;

                _overlay.ApplyOptions(options);
                return true;
            }
            catch (Exception exception)
            {
                MessageBox.Show(
                    LocalizationService.Format("The overlay settings could not be saved.\n\n{0}", exception.Message),
                    LocalizationService.Get("Overlay settings error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);

                return false;
            }
            finally
            {
                _saveInProgress = false;
            }
        }

        private static bool ValidateOptions(OverlayOptions options)
        {
            bool overlayHotkeyValid = OverlayManagerService.IsValidHotkey(
                options.ToggleOverlayHotkey);

            bool contentsHotkeyValid = OverlayManagerService.IsValidHotkey(
                options.ToggleContentsHotkey);

            bool hotkeysAreDifferent = !string.Equals(
                options.ToggleOverlayHotkey,
                options.ToggleContentsHotkey,
                StringComparison.OrdinalIgnoreCase);

            if (overlayHotkeyValid &&
                contentsHotkeyValid &&
                hotkeysAreDifferent)
            {
                return true;
            }

            MessageBox.Show(
                LocalizationService.Get("Choose two different shortcuts that each include a non-modifier key."),
                LocalizationService.Get("Invalid overlay shortcut"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            return false;
        }

        #endregion

        #region Hotkey

        private void HotkeyTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            e.Handled = true;

            if (sender is not TextBox textBox)
                return;

            Key key = e.Key == Key.System
                ? e.SystemKey
                : e.Key;

            if (key is
                Key.LeftCtrl or
                Key.RightCtrl or
                Key.LeftAlt or
                Key.RightAlt or
                Key.LeftShift or
                Key.RightShift or
                Key.LWin or
                Key.RWin)
            {
                return;
            }

            ModifierKeys modifiers = System.Windows.Input.Keyboard.Modifiers;
            var value = new StringBuilder();

            if (modifiers.HasFlag(ModifierKeys.Control))
                value.Append("Ctrl+");

            if (modifiers.HasFlag(ModifierKeys.Alt))
                value.Append("Alt+");

            if (modifiers.HasFlag(ModifierKeys.Shift))
                value.Append("Shift+");

            value.Append(key);

            textBox.Text = value.ToString();
            textBox.CaretIndex = textBox.Text.Length;

            SaveOptions();
        }

        #endregion

        #region Button Handlers

        private void PreviewButton_Click(object sender, RoutedEventArgs e)
        {
            if (SaveOptionsWithValidation())
                _overlay.ShowOverlay();
        }

        private void HideButton_Click(object sender, RoutedEventArgs e)
        {
            _overlay.HideOverlay();
        }

        #endregion
    }
}
