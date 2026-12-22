using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>
    /// The keyboard backlight as a preset or a game sets it, in three modes: firmware effects,
    /// per-key colours, or the BetterRGB streamer with its per-effect controls. It edits a
    /// copy: <see cref="Load"/> shows one, <see cref="Read"/> gives it back, and every change
    /// raises <see cref="Edited"/>; the host applies it.
    /// </summary>
    public partial class KeyboardLightingEditor : UserControl
    {
        private static readonly string[] s_kbBrEffects =
        {
            "Breathing", "Wave", "Sparkle", "Reactive", "Wheel", "Lightning", "Flame", "Raindrop",
            "Matrix", "Static", "Ripple", "Rainbow", "Quicksand", "Current",
        };

        private bool _loading;
        private string _kbDirection = "LeftRight";
        private string _kbPerKeyColors = "";
        // BetterRGB values chosen with buttons; the sliders and toggles are read directly.
        private int _kbBrFps = 30;
        private int _kbBrAngle = 180;    // Wave direction, 0-315 deg (45-degree steps; default = left-to-right)
        private int _kbBrDuration = 20;  // Reactive fade: 10 (Short) / 20 (Medium) / 45 (Long)
        private int _kbBrMtStyle = 0;    // Matrix: 0 Diagonal / 1 Columns / 2 Lasers / 3 Rings
        private int _kbBrStLayout = 0;   // Static: 0 Horizontal / 1 Vertical

        public KeyboardLightingEditor()
        {
            InitializeComponent();
            // The mode's rows are laid out only once the card is open.
            IsVisibleChanged += (_, e) => { if (e.NewValue is true) UpdateKbModeUI(); };
        }

        /// <summary>A control changed: not raised while <see cref="Load"/> shows a value.</summary>
        public event EventHandler? Edited;

        public void Load(KeyboardLighting kb)
        {
            _loading = true;
            try
            {
                Show(kb);
            }
            finally
            {
                _loading = false;
            }
        }

        public KeyboardLighting Read() => new()
        {
            PerKeyMode = cbxKbMode.SelectedIndex == 1,
            Brightness = (int)sdKbBrightness.Value,
            EffectMode = GetKbEffectFromIndex(cbxKbEffect.SelectedIndex),
            EffectSpeed = (byte)Math.Clamp((int)sdKbSpeed.Value, 1, 10),
            Direction = _kbDirection,
            ColorR = KbColorPicker.SelectedColor.R,
            ColorG = KbColorPicker.SelectedColor.G,
            ColorB = KbColorPicker.SelectedColor.B,
            MultiColors = SerializeColors(KbMultiColorPicker.GetColors()),
            PerKeyColors = _kbPerKeyColors,
            BetterRgb = BuildBetterRgbSettingsFromUi(),
        };

        private void RaiseEdited()
        {
            if (!_loading)
                Edited?.Invoke(this, EventArgs.Empty);
        }

        private void TsKbBrLbSync_Toggled(object sender, RoutedEventArgs e) => RaiseEdited();

        /// <summary>Every mode's values, whichever mode shows, so <see cref="Read"/> gives all of them back.</summary>
        private void Show(KeyboardLighting kb)
        {
            cbxKbMode.SelectedIndex = kb.BetterRgb.Enabled ? 2 : (kb.PerKeyMode ? 1 : 0);
            UpdateKbModeUI();
            ShowBetterRgb(kb.BetterRgb);
            ShowEffects(kb);
        }

        private void ShowBetterRgb(AdaptiveBetterRgbSettings brCfg)
        {
            cbxKbBrEffect.SelectedIndex = GetKbBrEffectIndex(brCfg.Mode);
            UpdateKbBetterRgbUi();
            _kbBrFps = Math.Clamp((int)Math.Round(Math.Clamp(brCfg.Fps, 15, 60) / 15.0) * 15, 15, 60);
            UpdateKbBrFpsButtons();
            var brBright = Math.Clamp(brCfg.BrightnessPercent, 3, 100);
            sdKbBrBrightness.Value = brBright;
            tbKbBrBrightnessValue.Text = brBright.ToString();
            TsKbBrLbSync.IsChecked = brCfg.LightBarSync;

            // Button-selected values restore their highlight state.
            _kbBrAngle = Math.Clamp(brCfg.WaveAngle, 0, 315);
            UpdateKbBrAngleButtons();
            _kbBrDuration = Math.Clamp(brCfg.ReactiveDuration, 10, 45);
            UpdateKbBrDurationButtons();
            _kbBrMtStyle = Math.Clamp(brCfg.MatrixStyle, 0, 3);
            UpdateKbBrStyleButtons();
            _kbBrStLayout = Math.Clamp(brCfg.StaticLayout, 0, 1);
            UpdateKbBrLayoutButtons();

            tsKbBrBcRandom.IsChecked = brCfg.BreathRandom;
            tsKbBrRcRandom.IsChecked = brCfg.ReactiveRandom;
            tsKbBrWhReverse.IsChecked = brCfg.WheelReverse;
            tsKbBrRpRandom.IsChecked = brCfg.RippleRandom;

            // Slider values (the ValueChanged handlers refresh the label texts).
            SetKbBrSlider(sdKbBrBcSpeed, brCfg.BreathSpeed, 1, 5);
            SetKbBrSlider(sdKbBrBcSmooth, brCfg.BreathSmooth, 2, 150);
            SetKbBrSlider(sdKbBrWvSpeed, brCfg.WaveSpeed, 1, 5);
            SetKbBrSlider(sdKbBrSpSpeed, brCfg.SparkleSpeed, 1, 5);
            SetKbBrSlider(sdKbBrSpDensity, brCfg.SparkleDensity, 3, 20);
            SetKbBrSlider(sdKbBrWhSpeed, brCfg.WheelSpeed, 1, 5);
            SetKbBrSlider(sdKbBrLtSpeed, brCfg.LightningSpeed, 1, 5);
            SetKbBrSlider(sdKbBrLtSmooth, brCfg.LightningSmooth, 1, 20);
            SetKbBrSlider(sdKbBrLtWidth, brCfg.LightningWidth, 1, 4);
            SetKbBrSlider(sdKbBrLtConcurrent, brCfg.LightningConcurrent, 1, 4);
            SetKbBrSlider(sdKbBrFlSpeed, brCfg.FlameSpeed, 1, 5);
            SetKbBrSlider(sdKbBrFlSmooth, brCfg.FlameSmooth, 1, 10);
            SetKbBrSlider(sdKbBrRnSpeed, brCfg.RainSpeed, 1, 5);
            SetKbBrSlider(sdKbBrRnDensity, brCfg.RainDensity, 1, 5);
            SetKbBrSlider(sdKbBrMtSpeed, brCfg.MatrixSpeed, 1, 5);
            SetKbBrSlider(sdKbBrMtDensity, brCfg.MatrixDensity, 1, 5);
            SetKbBrSlider(sdKbBrStZones, brCfg.StaticZones, 1, 7);
            SetKbBrSlider(sdKbBrRpSpeed, brCfg.RippleSpeed, 1, 5);
            SetKbBrSlider(sdKbBrRpWidth, brCfg.RippleWidth, 1, 4);
            SetKbBrSlider(sdKbBrRbSpeed, brCfg.RainbowSpeed, 1, 5);
            SetKbBrSlider(sdKbBrQsSpeed, brCfg.QuicksandSpeed, 1, 5);
            SetKbBrSlider(sdKbBrQsScale, brCfg.QuicksandScale, 1, 10);
            SetKbBrSlider(sdKbBrCuSpeed, brCfg.CurrentSpeed, 1, 5);
            SetKbBrSlider(sdKbBrCuWidth, brCfg.CurrentWidth, 2, 8);

            // Shared pickers: load the selected effect's own color fields.
            string eff = brCfg.Mode;
            string singleColor = eff == "Reactive" ? brCfg.ReactiveColor
                : eff == "Ripple" ? brCfg.RippleColor : brCfg.BreathColor;
            KbBrColorPicker.SelectedColor = HexToColor(singleColor);
            string multiCsv = eff switch
            {
                "Raindrop" => brCfg.RainColors,
                "Matrix" => brCfg.MatrixColors,
                "Static" => brCfg.StaticZoneColors,
                "Quicksand" => brCfg.QuicksandColors,
                "Current" => brCfg.CurrentColors,
                _ => "",
            };
            if (!string.IsNullOrEmpty(multiCsv))
            {
                var brColors = ParseColorString(multiCsv);
                if (brColors.Count > 0)
                    KbBrMultiColorPicker.SetColors(brColors);
            }
        }

        private void ShowEffects(KeyboardLighting kb)
        {
            int brightness = Math.Clamp(kb.Brightness, 1, 7);
            sdKbBrightness.Value = brightness;
            tbKbBrightnessValue.Text = brightness.ToString();
            cbxKbEffect.SelectedIndex = GetKbEffectIndex(kb.EffectMode);
            // Explicitly update effect UI after setting the index — the SelectionChanged
            // event may not fire if the index already matches, leaving controls hidden.
            UpdateKbEffectUi();
            KbColorPicker.SelectedColor = Color.FromRgb(kb.ColorR, kb.ColorG, kb.ColorB);
            int speed = Math.Clamp((int)kb.EffectSpeed, 1, 10);
            sdKbSpeed.Value = speed;
            tbKbSpeedValue.Text = speed.ToString();
            _kbDirection = kb.Direction;
            _kbPerKeyColors = kb.PerKeyColors ?? "";
            UpdateKbDirectionButtons();

            // Restore multi-colors if saved
            if (!string.IsNullOrEmpty(kb.MultiColors))
            {
                var colors = ParseColorString(kb.MultiColors);
                if (colors.Count > 0)
                {
                    int count = kb.EffectMode == "GamingMode" ? 4 : 7;
                    KbMultiColorPicker.SetColors(colors, count);
                }
            }
        }

        private void cbxKbMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateKbModeUI();
            RaiseEdited();
        }

        private void cbxKbEffect_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateKbEffectUi();
            RaiseEdited();
        }

        private void KbDirectionButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Wpf.Ui.Controls.Button btn && btn.Tag is string tag)
                _kbDirection = tag;
            UpdateKbDirectionButtons();
            RaiseEdited();
        }

        private void UpdateKbDirectionButtons()
        {
            void SetActive(Wpf.Ui.Controls.Button btn, string tag)
            {
                btn.Appearance = _kbDirection == tag ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Transparent;
            }
            SetActive(btnKbDirLeftRight, "LeftRight");
            SetActive(btnKbDirRightLeft, "RightLeft");
            SetActive(btnKbDirDownUp, "DownUp");
            SetActive(btnKbDirUpDown, "UpDown");
            SetActive(btnKbDiagBRTL, "DiagonalBottomRightToTopLeft");
            SetActive(btnKbDiagBLTR, "DiagonalBottomLeftToTopRight");
        }

        private void UpdateKbModeUI()
        {
            if (spKbEffectControls == null || spKbPerKeyNote == null || spKbBetterRgb == null)
                return;

            int mode = cbxKbMode.SelectedIndex;
            bool perKey = mode == 1;
            bool betterRgb = mode == 2;
            bool showEffects = mode == 0;
            spKbEffectControls.Visibility = showEffects ? Visibility.Visible : Visibility.Collapsed;
            spKbPerKeyNote.Visibility = perKey ? Visibility.Visible : Visibility.Collapsed;
            sepKbPerKey.Visibility = perKey ? Visibility.Visible : Visibility.Collapsed;
            spKbBetterRgb.Visibility = betterRgb ? Visibility.Visible : Visibility.Collapsed;
            sepKbBetterRgb.Visibility = betterRgb ? Visibility.Visible : Visibility.Collapsed;
            // The firmware brightness row (1-7) does not apply in BetterRGB mode —
            // the BetterRGB group carries its own 2-100 software brightness.
            grKbBrightness.Visibility = betterRgb ? Visibility.Collapsed : Visibility.Visible;
            sepKbBrightness.Visibility = betterRgb ? Visibility.Collapsed : Visibility.Visible;

            if (betterRgb)
                UpdateKbBetterRgbUi();
            else if (!perKey)
                UpdateKbEffectUi();
        }

        private void cbxKbBrEffect_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateKbBetterRgbUi();
            RaiseEdited();
        }

        /// <summary>
        /// Shows/hides the BetterRGB group's rows for the selected effect — mirrors
        /// the Keyboard page's UpdateBetterRgbEffectUi: every effect's full control
        /// block is visible only while selected. The shared single-color picker
        /// serves Breathing/Reactive/Ripple; the shared multi-color picker serves
        /// Raindrop (5), Static zones (7), Matrix/Quicksand/Current (3).
        /// </summary>
        private void UpdateKbBetterRgbUi()
        {
            if (grKbBrColor == null || grKbBrMulti == null || grKbBrFps == null || grKbBrBright == null)
                return;
            if (BrBcSpeedRow == null || BrCuWidthRow == null)
                return;

            string effect = GetKbBrEffectFromIndex(cbxKbBrEffect.SelectedIndex);
            // Random color replaces the fixed color: with the selected effect's
            // random toggle ON, the shared color row (and its divider) is hidden.
            bool bcRandomOn = tsKbBrBcRandom.IsChecked == true;
            bool rcRandomOn = tsKbBrRcRandom.IsChecked == true;
            bool rpRandomOn = tsKbBrRpRandom.IsChecked == true;
            bool single = (effect == "Breathing" && !bcRandomOn)
                || (effect == "Reactive" && !rcRandomOn)
                || (effect == "Ripple" && !rpRandomOn);
            bool multi = effect == "Raindrop" || effect == "Matrix" || effect == "Static"
                || effect == "Quicksand" || effect == "Current";

            grKbBrColor.Visibility = single ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrColor.Visibility = single ? Visibility.Visible : Visibility.Collapsed;
            grKbBrMulti.Visibility = multi ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrMulti.Visibility = multi ? Visibility.Visible : Visibility.Collapsed;

            if (multi)
            {
                bool rain = effect == "Raindrop";
                bool stat = effect == "Static";
                KbBrMultiColorPicker.MaxColors = rain ? 5 : stat ? 7 : 3;
                tbKbBrMultiSubtitle.Text = rain
                    ? "Up to 5 colors for this effect. Click a swatch to edit."
                    : stat
                        ? "Up to 7 zone colors for this effect. Click a swatch to edit."
                        : "Up to 3 colors for this effect. Click a swatch to edit.";
            }

            bool br = effect == "Breathing";
            BrBcSpeedRow.Visibility = br ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrBcSpeed.Visibility = br ? Visibility.Visible : Visibility.Collapsed;
            BrBcSmoothRow.Visibility = br ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrBcSmooth.Visibility = br ? Visibility.Visible : Visibility.Collapsed;
            BrBcRandomRow.Visibility = br ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrBcRandom.Visibility = br ? Visibility.Visible : Visibility.Collapsed;

            bool wv = effect == "Wave";
            BrWvAngleRow.Visibility = wv ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrWvAngle.Visibility = wv ? Visibility.Visible : Visibility.Collapsed;
            BrWvSpeedRow.Visibility = wv ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrWvSpeed.Visibility = wv ? Visibility.Visible : Visibility.Collapsed;

            bool sp = effect == "Sparkle";
            BrSpSpeedRow.Visibility = sp ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrSpSpeed.Visibility = sp ? Visibility.Visible : Visibility.Collapsed;
            BrSpDensityRow.Visibility = sp ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrSpDensity.Visibility = sp ? Visibility.Visible : Visibility.Collapsed;

            bool rc = effect == "Reactive";
            BrRcRandomRow.Visibility = rc ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrRcRandom.Visibility = rc ? Visibility.Visible : Visibility.Collapsed;
            BrRcDurationRow.Visibility = rc ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrRcDuration.Visibility = rc ? Visibility.Visible : Visibility.Collapsed;

            bool wh = effect == "Wheel";
            BrWhReverseRow.Visibility = wh ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrWhReverse.Visibility = wh ? Visibility.Visible : Visibility.Collapsed;
            BrWhSpeedRow.Visibility = wh ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrWhSpeed.Visibility = wh ? Visibility.Visible : Visibility.Collapsed;

            bool lt = effect == "Lightning";
            BrLtSpeedRow.Visibility = lt ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrLtSpeed.Visibility = lt ? Visibility.Visible : Visibility.Collapsed;
            BrLtSmoothRow.Visibility = lt ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrLtSmooth.Visibility = lt ? Visibility.Visible : Visibility.Collapsed;
            BrLtWidthRow.Visibility = lt ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrLtWidth.Visibility = lt ? Visibility.Visible : Visibility.Collapsed;
            BrLtConcurrentRow.Visibility = lt ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrLtConcurrent.Visibility = lt ? Visibility.Visible : Visibility.Collapsed;

            bool fl = effect == "Flame";
            BrFlSpeedRow.Visibility = fl ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrFlSpeed.Visibility = fl ? Visibility.Visible : Visibility.Collapsed;
            BrFlSmoothRow.Visibility = fl ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrFlSmooth.Visibility = fl ? Visibility.Visible : Visibility.Collapsed;

            bool rn = effect == "Raindrop";
            BrRnSpeedRow.Visibility = rn ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrRnSpeed.Visibility = rn ? Visibility.Visible : Visibility.Collapsed;
            BrRnDensityRow.Visibility = rn ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrRnDensity.Visibility = rn ? Visibility.Visible : Visibility.Collapsed;

            bool mt = effect == "Matrix";
            BrMtStyleRow.Visibility = mt ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrMtStyle.Visibility = mt ? Visibility.Visible : Visibility.Collapsed;
            BrMtSpeedRow.Visibility = mt ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrMtSpeed.Visibility = mt ? Visibility.Visible : Visibility.Collapsed;
            BrMtDensityRow.Visibility = mt ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrMtDensity.Visibility = mt ? Visibility.Visible : Visibility.Collapsed;

            bool st = effect == "Static";
            BrStLayoutRow.Visibility = st ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrStLayout.Visibility = st ? Visibility.Visible : Visibility.Collapsed;
            BrStZonesRow.Visibility = st ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrStZones.Visibility = st ? Visibility.Visible : Visibility.Collapsed;

            bool rp = effect == "Ripple";
            BrRpRandomRow.Visibility = rp ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrRpRandom.Visibility = rp ? Visibility.Visible : Visibility.Collapsed;
            BrRpSpeedRow.Visibility = rp ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrRpSpeed.Visibility = rp ? Visibility.Visible : Visibility.Collapsed;
            BrRpWidthRow.Visibility = rp ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrRpWidth.Visibility = rp ? Visibility.Visible : Visibility.Collapsed;

            bool rb = effect == "Rainbow";
            BrRbSpeedRow.Visibility = rb ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrRbSpeed.Visibility = rb ? Visibility.Visible : Visibility.Collapsed;

            bool qs = effect == "Quicksand";
            BrQsSpeedRow.Visibility = qs ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrQsSpeed.Visibility = qs ? Visibility.Visible : Visibility.Collapsed;
            BrQsScaleRow.Visibility = qs ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrQsScale.Visibility = qs ? Visibility.Visible : Visibility.Collapsed;

            bool cu = effect == "Current";
            BrCuSpeedRow.Visibility = cu ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrCuSpeed.Visibility = cu ? Visibility.Visible : Visibility.Collapsed;
            BrCuWidthRow.Visibility = cu ? Visibility.Visible : Visibility.Collapsed;
            sepKbBrCuWidth.Visibility = cu ? Visibility.Visible : Visibility.Collapsed;

            // Static and Rainbow render a constant frame (the engine caps them at the
            // 10 FPS keepalive), so the FPS target is inert — hide it while selected.
            bool staticSource = st || rb;
            grKbBrFps.Visibility = staticSource ? Visibility.Collapsed : Visibility.Visible;
            sepKbBrFps.Visibility = grKbBrFps.Visibility;
            grKbBrBright.Visibility = Visibility.Visible;
            sepKbBrBright.Visibility = Visibility.Visible;
        }

        private void KbBrFpsButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Wpf.Ui.Controls.Button btn && btn.Tag is string tag)
                _kbBrFps = int.Parse(tag);
            UpdateKbBrFpsButtons();
            RaiseEdited();
        }

        private void UpdateKbBrFpsButtons()
        {
            if (btnKbBrFps15 == null)
                return;
            void SetActive(Wpf.Ui.Controls.Button btn, int fps)
            {
                btn.Appearance = _kbBrFps == fps ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Transparent;
            }
            SetActive(btnKbBrFps15, 15);
            SetActive(btnKbBrFps30, 30);
            SetActive(btnKbBrFps45, 45);
            SetActive(btnKbBrFps60, 60);
        }

        private void sdKbBrBrightness_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            tbKbBrBrightnessValue.Text = ((int)sdKbBrBrightness.Value).ToString();
            RaiseEdited();
        }

        private void KbBrColorPicker_ColorChangedDelayed(object sender, EventArgs e) => RaiseEdited();

        private void KbBrMultiColorPicker_ColorsChanged(object sender, EventArgs e) => RaiseEdited();

        // Wave direction arrow buttons (45-degree steps)
        private void KbBrWvAngleButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Wpf.Ui.Controls.Button btn && btn.Tag is string tag)
                _kbBrAngle = int.Parse(tag);
            UpdateKbBrAngleButtons();
            RaiseEdited();
        }

        private void UpdateKbBrAngleButtons()
        {
            if (btnKbBrWvA0 == null)
                return;
            void SetActive(Wpf.Ui.Controls.Button btn, int angle)
            {
                btn.Appearance = _kbBrAngle == angle ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Transparent;
            }
            SetActive(btnKbBrWvA0, 0);
            SetActive(btnKbBrWvA45, 45);
            SetActive(btnKbBrWvA90, 90);
            SetActive(btnKbBrWvA135, 135);
            SetActive(btnKbBrWvA180, 180);
            SetActive(btnKbBrWvA225, 225);
            SetActive(btnKbBrWvA270, 270);
            SetActive(btnKbBrWvA315, 315);
        }

        // Reactive fade duration buttons (Short/Medium/Long)
        private void KbBrRcDurationButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Wpf.Ui.Controls.Button btn && btn.Tag is string tag)
                _kbBrDuration = tag == "Short" ? 10 : tag == "Long" ? 45 : 20;
            UpdateKbBrDurationButtons();
            RaiseEdited();
        }

        private void UpdateKbBrDurationButtons()
        {
            if (btnKbBrRcShort == null)
                return;
            void SetActive(Wpf.Ui.Controls.Button btn, int duration)
            {
                btn.Appearance = _kbBrDuration == duration ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Transparent;
            }
            SetActive(btnKbBrRcShort, 10);
            SetActive(btnKbBrRcMedium, 20);
            SetActive(btnKbBrRcLong, 45);
        }

        // Matrix style buttons (Diagonal/Columns/Lasers/Rings)
        private void KbBrMtStyleButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Wpf.Ui.Controls.Button btn && btn.Tag is string tag)
                _kbBrMtStyle = tag == "Columns" ? 1 : tag == "Lasers" ? 2 : tag == "Rings" ? 3 : 0;
            UpdateKbBrStyleButtons();
            RaiseEdited();
        }

        private void UpdateKbBrStyleButtons()
        {
            if (btnKbBrMtDiagonal == null)
                return;
            void SetActive(Wpf.Ui.Controls.Button btn, int style)
            {
                btn.Appearance = _kbBrMtStyle == style ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Transparent;
            }
            SetActive(btnKbBrMtDiagonal, 0);
            SetActive(btnKbBrMtColumns, 1);
            SetActive(btnKbBrMtLasers, 2);
            SetActive(btnKbBrMtRings, 3);
        }

        // Static layout buttons (Horizontal/Vertical)
        private void KbBrStLayoutButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Wpf.Ui.Controls.Button btn && btn.Tag is string tag)
                _kbBrStLayout = tag == "Vertical" ? 1 : 0;
            UpdateKbBrLayoutButtons();
            RaiseEdited();
        }

        private void UpdateKbBrLayoutButtons()
        {
            if (btnKbBrStHorizontal == null)
                return;
            void SetActive(Wpf.Ui.Controls.Button btn, int layout)
            {
                btn.Appearance = _kbBrStLayout == layout ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Transparent;
            }
            SetActive(btnKbBrStHorizontal, 0);
            SetActive(btnKbBrStVertical, 1);
        }

        // Per-effect slider handlers: refresh the value label and force a re-apply.
        private void sdKbBrBcSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrBcSpeedValue.Text = ((int)sdKbBrBcSpeed.Value).ToString(); RaiseEdited(); }
        private void sdKbBrBcSmooth_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrBcSmoothValue.Text = ((int)sdKbBrBcSmooth.Value).ToString(); RaiseEdited(); }
        private void sdKbBrWvSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrWvSpeedValue.Text = ((int)sdKbBrWvSpeed.Value).ToString(); RaiseEdited(); }
        private void sdKbBrSpSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrSpSpeedValue.Text = ((int)sdKbBrSpSpeed.Value).ToString(); RaiseEdited(); }
        private void sdKbBrSpDensity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrSpDensityValue.Text = ((int)sdKbBrSpDensity.Value).ToString(); RaiseEdited(); }
        private void sdKbBrWhSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrWhSpeedValue.Text = ((int)sdKbBrWhSpeed.Value).ToString(); RaiseEdited(); }
        private void sdKbBrLtSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrLtSpeedValue.Text = ((int)sdKbBrLtSpeed.Value).ToString(); RaiseEdited(); }
        private void sdKbBrLtSmooth_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrLtSmoothValue.Text = ((int)sdKbBrLtSmooth.Value).ToString(); RaiseEdited(); }
        private void sdKbBrLtWidth_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrLtWidthValue.Text = ((int)sdKbBrLtWidth.Value).ToString(); RaiseEdited(); }
        private void sdKbBrLtConcurrent_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrLtConcurrentValue.Text = ((int)sdKbBrLtConcurrent.Value).ToString(); RaiseEdited(); }
        private void sdKbBrFlSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrFlSpeedValue.Text = ((int)sdKbBrFlSpeed.Value).ToString(); RaiseEdited(); }
        private void sdKbBrFlSmooth_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrFlSmoothValue.Text = ((int)sdKbBrFlSmooth.Value).ToString(); RaiseEdited(); }
        private void sdKbBrRnSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrRnSpeedValue.Text = ((int)sdKbBrRnSpeed.Value).ToString(); RaiseEdited(); }
        private void sdKbBrRnDensity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrRnDensityValue.Text = ((int)sdKbBrRnDensity.Value).ToString(); RaiseEdited(); }
        private void sdKbBrMtSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrMtSpeedValue.Text = ((int)sdKbBrMtSpeed.Value).ToString(); RaiseEdited(); }
        private void sdKbBrMtDensity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrMtDensityValue.Text = ((int)sdKbBrMtDensity.Value).ToString(); RaiseEdited(); }
        private void sdKbBrStZones_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrStZonesValue.Text = ((int)sdKbBrStZones.Value).ToString(); RaiseEdited(); }
        private void sdKbBrRpSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrRpSpeedValue.Text = ((int)sdKbBrRpSpeed.Value).ToString(); RaiseEdited(); }
        private void sdKbBrRpWidth_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrRpWidthValue.Text = ((int)sdKbBrRpWidth.Value).ToString(); RaiseEdited(); }
        private void sdKbBrRbSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrRbSpeedValue.Text = ((int)sdKbBrRbSpeed.Value).ToString(); RaiseEdited(); }
        private void sdKbBrQsSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrQsSpeedValue.Text = ((int)sdKbBrQsSpeed.Value).ToString(); RaiseEdited(); }
        private void sdKbBrQsScale_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrQsScaleValue.Text = ((int)sdKbBrQsScale.Value).ToString(); RaiseEdited(); }
        private void sdKbBrCuSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrCuSpeedValue.Text = ((int)sdKbBrCuSpeed.Value).ToString(); RaiseEdited(); }
        private void sdKbBrCuWidth_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { tbKbBrCuWidthValue.Text = ((int)sdKbBrCuWidth.Value).ToString(); RaiseEdited(); }

        // Per-effect toggle handlers (value read from IsChecked at apply time).
        // The random toggles also re-evaluate the color row's visibility.
        private void TsKbBrBcRandom_Toggled(object sender, RoutedEventArgs e)
        { UpdateKbBetterRgbUi(); RaiseEdited(); }
        private void TsKbBrRcRandom_Toggled(object sender, RoutedEventArgs e)
        { UpdateKbBetterRgbUi(); RaiseEdited(); }
        private void TsKbBrWhReverse_Toggled(object sender, RoutedEventArgs e) => RaiseEdited();
        private void TsKbBrRpRandom_Toggled(object sender, RoutedEventArgs e)
        { UpdateKbBetterRgbUi(); RaiseEdited(); }

        /// <summary>
        /// Captures every BetterRGB control (effect, FPS, brightness, per-effect
        /// sliders/toggles/buttons and the shared pickers) into the nested preset
        /// settings object.
        /// </summary>
        private AdaptiveBetterRgbSettings BuildBetterRgbSettingsFromUi()
        {
            string multi = SerializeColors(KbBrMultiColorPicker.GetColors());
            string single = ColorToHex(KbBrColorPicker.SelectedColor);
            return new AdaptiveBetterRgbSettings
            {
                Enabled = cbxKbMode.SelectedIndex == 2,
                Mode = GetKbBrEffectFromIndex(cbxKbBrEffect.SelectedIndex),
                Fps = _kbBrFps,
                BrightnessPercent = (int)sdKbBrBrightness.Value,
                LightBarSync = TsKbBrLbSync.IsChecked == true,
                BreathSpeed = (int)sdKbBrBcSpeed.Value,
                BreathSmooth = (int)sdKbBrBcSmooth.Value,
                BreathRandom = tsKbBrBcRandom.IsChecked == true,
                BreathColor = single,
                WaveAngle = _kbBrAngle,
                WaveSpeed = (int)sdKbBrWvSpeed.Value,
                SparkleSpeed = (int)sdKbBrSpSpeed.Value,
                SparkleDensity = (int)sdKbBrSpDensity.Value,
                ReactiveRandom = tsKbBrRcRandom.IsChecked == true,
                ReactiveDuration = _kbBrDuration,
                ReactiveColor = single,
                WheelReverse = tsKbBrWhReverse.IsChecked == true,
                WheelSpeed = (int)sdKbBrWhSpeed.Value,
                LightningSpeed = (int)sdKbBrLtSpeed.Value,
                LightningSmooth = (int)sdKbBrLtSmooth.Value,
                LightningWidth = (int)sdKbBrLtWidth.Value,
                LightningConcurrent = (int)sdKbBrLtConcurrent.Value,
                FlameSpeed = (int)sdKbBrFlSpeed.Value,
                FlameSmooth = (int)sdKbBrFlSmooth.Value,
                RainSpeed = (int)sdKbBrRnSpeed.Value,
                RainDensity = (int)sdKbBrRnDensity.Value,
                RainColors = multi,
                MatrixStyle = _kbBrMtStyle,
                MatrixSpeed = (int)sdKbBrMtSpeed.Value,
                MatrixDensity = (int)sdKbBrMtDensity.Value,
                MatrixColors = multi,
                StaticLayout = _kbBrStLayout,
                StaticZones = (int)sdKbBrStZones.Value,
                StaticZoneColors = multi,
                RippleRandom = tsKbBrRpRandom.IsChecked == true,
                RippleSpeed = (int)sdKbBrRpSpeed.Value,
                RippleWidth = (int)sdKbBrRpWidth.Value,
                RippleColor = single,
                RainbowSpeed = (int)sdKbBrRbSpeed.Value,
                QuicksandSpeed = (int)sdKbBrQsSpeed.Value,
                QuicksandScale = (int)sdKbBrQsScale.Value,
                QuicksandColors = multi,
                CurrentSpeed = (int)sdKbBrCuSpeed.Value,
                CurrentWidth = (int)sdKbBrCuWidth.Value,
                CurrentColors = multi,
            };
        }

        /// <summary>Sets a BetterRGB slider to a clamped value; its ValueChanged handler refreshes the label.</summary>
        private void SetKbBrSlider(Slider slider, int value, int min, int max)
        {
            slider.Value = Math.Clamp(value, min, max);
        }

        private static string GetKbBrEffectFromIndex(int index) =>
            index >= 0 && index < s_kbBrEffects.Length ? s_kbBrEffects[index] : "Breathing";

        private static int GetKbBrEffectIndex(string name)
        {
            var i = System.Array.IndexOf(s_kbBrEffects, name);
            return i < 0 ? 0 : i;
        }

        private static string ColorToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        private static Color HexToColor(string hex)
        {
            var colors = ParseColorString(hex);
            return colors.Count > 0 ? colors[0] : Color.FromRgb(0xFF, 0xFF, 0xFF);
        }

        /// <summary>
        /// Shows/hides Color, Multi-Color, Rest color, and Speed controls based on the
        /// selected effect — mirroring the Keyboard page's UpdateEffectUi().
        /// </summary>
        private void UpdateKbEffectUi()
        {
            // Guard against calls before XAML fields are loaded (e.g. constructor, Page_Loaded).
            if (spKbColor == null || spKbMultiColor == null || spKbSpeed == null)
                return;

            if (cbxKbEffect.SelectedItem is not ComboBoxItem)
            {
                sepKbColor.Visibility = Visibility.Collapsed;
                spKbColor.Visibility = Visibility.Collapsed;
                spKbMultiColor.Visibility = Visibility.Collapsed;
                sepKbSpeed.Visibility = Visibility.Collapsed;
                spKbSpeed.Visibility = Visibility.Collapsed;
                sepKbDirection.Visibility = Visibility.Collapsed;
                grKbDirection.Visibility = Visibility.Collapsed;
                return;
            }

            string effect = GetKbEffectFromIndex(cbxKbEffect.SelectedIndex);

            // Rainbow has fixed colors — no color controls, no speed.
            if (ParseKbEffect(effect) == KeyboardEffect.Rainbow)
            {
                sepKbColor.Visibility = Visibility.Collapsed;
                spKbColor.Visibility = Visibility.Collapsed;
                spKbMultiColor.Visibility = Visibility.Collapsed;
                sepKbSpeed.Visibility = Visibility.Collapsed;
                spKbSpeed.Visibility = Visibility.Collapsed;
                sepKbDirection.Visibility = Visibility.Collapsed;
                grKbDirection.Visibility = Visibility.Collapsed;
                return;
            }

            if (Views.Pages.Keyboard.IsMultiColor7Effect(ParseKbEffect(effect)))
            {
                spKbColor.Visibility = Visibility.Collapsed;
                spKbMultiColor.Visibility = Visibility.Visible;
                tbKbMultiColorTitle.Text = LocalizationService.Get("Effect Colors");
                tbKbMultiColorSubtitle.Text = "7 colors required for this effect. Click a swatch to edit.";
                KbMultiColorPicker.SetColors(KbMultiColorPicker.GetColors(), 7);
            }
            else if (Views.Pages.Keyboard.IsMultiColor4Effect(ParseKbEffect(effect)))
            {
                spKbColor.Visibility = Visibility.Collapsed;
                spKbMultiColor.Visibility = Visibility.Visible;
                tbKbMultiColorTitle.Text = LocalizationService.Get("WASD & Arrow Keys");
                tbKbMultiColorSubtitle.Text = "4 colors for gaming keys. Click a swatch to edit.";
                KbMultiColorPicker.SetColors(KbMultiColorPicker.GetColors(), 4);
            }
            else
            {
                // Single-color effects (Static, Rainbow, etc.)
                spKbColor.Visibility = Visibility.Visible;
                spKbMultiColor.Visibility = Visibility.Collapsed;
            }

            // Speed: animated effects only (not Static, Rainbow, GamingMode)
            bool showSpeed = ParseKbEffect(effect) is KeyboardEffect effectEnum
                && effectEnum != KeyboardEffect.Static
                && effectEnum != KeyboardEffect.Rainbow
                && effectEnum != KeyboardEffect.GamingMode;
            sepKbSpeed.Visibility = showSpeed ? Visibility.Visible : Visibility.Collapsed;
            spKbSpeed.Visibility = showSpeed ? Visibility.Visible : Visibility.Collapsed;
            // Direction: Wave effect only (other effects use different byte flags to be probed later)
            bool showDirection = effectEnum == KeyboardEffect.Wave;
            sepKbDirection.Visibility = showDirection ? Visibility.Visible : Visibility.Collapsed;
            grKbDirection.Visibility = showDirection ? Visibility.Visible : Visibility.Collapsed;

            // sepKbColor: show if any color control (Color, MultiColor) is visible.
            bool anyColorVisible = spKbColor.Visibility == Visibility.Visible
                || spKbMultiColor.Visibility == Visibility.Visible;
            sepKbColor.Visibility = anyColorVisible ? Visibility.Visible : Visibility.Collapsed;

            UpdateKbDirectionButtons();
        }

        private void KbMultiColorPicker_ColorsChanged(object sender, EventArgs e) => RaiseEdited();

        private void KbColorPicker_ColorChangedDelayed(object sender, EventArgs e) => RaiseEdited();

        /// <summary>
        /// Parses an effect name string to KeyboardEffect enum, matching the Adaptive page's index mapping.
        /// </summary>
        private static KeyboardEffect ParseKbEffect(string name) => name switch
        {
            "Static" => KeyboardEffect.Static,
            "Breathing" => KeyboardEffect.Breathing,
            "Wave" => KeyboardEffect.Wave,
            "Reactive" => KeyboardEffect.Random,
            "Random" => KeyboardEffect.Random,
            "Rainbow" => KeyboardEffect.Rainbow,
            "Ripple" => KeyboardEffect.Ripple,
            "TouchRipple" => KeyboardEffect.TouchRipple,
            "Marquee" => KeyboardEffect.Marquee,
            "Raindrop" => KeyboardEffect.Raindrop,
            "Aurora" => KeyboardEffect.Aurora,
            "TouchAurora" => KeyboardEffect.TouchAurora,
            "TouchSpark" => KeyboardEffect.TouchSpark,
            "Spark" => KeyboardEffect.Spark,
            "GamingMode" => KeyboardEffect.GamingMode,
            "Music" => KeyboardEffect.Static,
            _ => KeyboardEffect.Static,
        };

        private void sdKbBrightness_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            tbKbBrightnessValue.Text = ((int)sdKbBrightness.Value).ToString();
            RaiseEdited();
        }

        private void sdKbSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            tbKbSpeedValue.Text = ((int)sdKbSpeed.Value).ToString();
            RaiseEdited();
        }

        private static int GetKbEffectIndex(string effectMode) => effectMode switch
        {
            "Static" => 0,
            "Breathing" => 1,
            "Wave" => 2,
            "Reactive" => 3,
            "Random" => 3,
            "Rainbow" => 4,
            "Ripple" => 5,
            "TouchRipple" => 6,
            "Marquee" => 7,
            "Raindrop" => 8,
            "Aurora" => 9,
            "TouchAurora" => 10,
            "TouchSpark" => 11,
            "Spark" => 12,
            "GamingMode" => 13,
            _ => 0
        };

        private static string GetKbEffectFromIndex(int index)
        {
            return index switch
            {
                0 => "Static",
                1 => "Breathing",
                2 => "Wave",
                3 => "Reactive",
                4 => "Rainbow",
                5 => "Ripple",
                6 => "TouchRipple",
                7 => "Marquee",
                8 => "Raindrop",
                9 => "Aurora",
                10 => "TouchAurora",
                11 => "TouchSpark",
                12 => "Spark",
                13 => "GamingMode",
                _ => "Static"
            };
        }

        private void btnKbEditPerKey_Click(object sender, RoutedEventArgs e)
        {
            // Load per-key colors: from field (which holds preset state or
            // a previous dialog edit), falling back to global keyboard settings.
            Dictionary<int, (byte R, byte G, byte B)> initialColors = new();
            if (!string.IsNullOrEmpty(_kbPerKeyColors))
            {
                initialColors = ParsePerKeyColors(_kbPerKeyColors);
            }
            else
            {
                var kbSettings = KeyboardSettingsService.Load();
                initialColors = kbSettings.GetPerKeyColors();
            }

            var dialog = new Views.Windows.KeyboardPerKeyDialog(initialColors);
            dialog.ShowDialog();

            // Kept even without OK, so the dialog opens on them again.
            if (dialog.ResultColors != null)
            {
                var sb = new System.Text.StringBuilder();
                var colors = dialog.ResultColors;
                for (int i = 0; i < 126; i++)
                {
                    if (i > 0) sb.Append('|');
                    (byte R, byte G, byte B) c = colors.TryGetValue(i, out var val) ? val : ((byte)0, (byte)0, (byte)0);
                    sb.Append($"{c.R},{c.G},{c.B}");
                }
                _kbPerKeyColors = sb.ToString();
                RaiseEdited();
            }
        }

        private static Dictionary<int, (byte R, byte G, byte B)> ParsePerKeyColors(string data)
        {
            var result = new Dictionary<int, (byte R, byte G, byte B)>();
            var entries = data.Split('|', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < Math.Min(entries.Length, 126); i++)
            {
                var parts = entries[i].Split(',');
                if (parts.Length >= 3 &&
                    byte.TryParse(parts[0], out var r) &&
                    byte.TryParse(parts[1], out var g) &&
                    byte.TryParse(parts[2], out var b))
                {
                    result[i] = (r, g, b);
                }
            }
            return result;
        }

        #region Color serialization helpers

        private static string SerializeColors(System.Collections.Generic.List<Color> colors)
        {
            return string.Join(",", colors.Select(c => $"#{c.R:X2}{c.G:X2}{c.B:X2}"));
        }

        private static System.Collections.Generic.List<Color> ParseColorString(string data)
        {
            var result = new System.Collections.Generic.List<Color>();
            foreach (var part in data.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var hex = part.Trim();
                    if (hex.StartsWith('#'))
                        hex = hex.Substring(1);
                    if (hex.Length == 6)
                    {
                        var r = byte.Parse(hex.Substring(0, 2), System.Globalization.NumberStyles.HexNumber);
                        var g = byte.Parse(hex.Substring(2, 2), System.Globalization.NumberStyles.HexNumber);
                        var b = byte.Parse(hex.Substring(4, 2), System.Globalization.NumberStyles.HexNumber);
                        result.Add(Color.FromRgb(r, g, b));
                    }
                }
                catch (FormatException) { /* Invalid hex color entry skipped */ }
            }
            return result;
        }

        #endregion
    }
}
