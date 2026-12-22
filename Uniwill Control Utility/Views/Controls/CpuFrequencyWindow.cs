using System;
using System.Windows;
using System.Windows.Controls;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls;

/// <summary>
/// The CPU frequency window: a <see cref="RangeSlider"/> from the CPU's lowest holdable clock to
/// its boost clock with the window in MHz beside it, and a "Keep cores awake" switch under them.
/// Windows holds no floor above the base clock, so the low thumb stops there, unless the cores
/// are kept awake (no idle states), which lets it go all the way up. Bottom is no floor, top no
/// cap. Collapsed when the CPU's clocks are unknown. Used by the Presets editor and Adaptive Mode.
/// </summary>
public sealed class CpuFrequencyWindow : StackPanel
{
    private readonly RangeSlider _slider = new() { Width = 220, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _label = new() { Width = 120, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Wpf.Ui.Controls.ToggleSwitch _awake = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
    private readonly double _baseStop;
    private int _quiet;

    public CpuFrequencyWindow()
    {
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Center;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        row.Children.Add(_label);
        row.Children.Add(_slider);
        Children.Add(row);
        Children.Add(_awake);

        if (CpuFrequencyRange.Current is not { } range)
        {
            Visibility = Visibility.Collapsed;
            return;
        }

        BaseMhz = range.BaseMhz;
        _baseStop = Math.Floor(range.BaseMhz / 100.0) * 100;
        _slider.Configure(Math.Ceiling(range.MinMhz / 100.0) * 100, range.MaxMhz, _baseStop, 100);
        _slider.SetValues(_slider.Minimum, _slider.Maximum);
        _slider.ValueChanged += (_, _) =>
        {
            ShowLabel();
            RaiseEdited();
        };

        _awake.Content = LocalizationService.Get("Keep cores awake");
        _awake.ToolTip = LocalizationService.Get(
            "Turns off CPU idle states. Every core stays awake, and a lowest clock above the base clock holds the cores near the highest clock the window and power limits allow. Costs power and heat, even at idle.");
        _awake.Checked += (_, _) => OnAwakeChanged();
        _awake.Unchecked += (_, _) => OnAwakeChanged();
        ShowLabel();
    }

    /// <summary>Raised when the user moves a thumb or flips the switch (not when code shows a window).</summary>
    public event EventHandler? Edited;

    /// <summary>Whether the CPU's clocks are known, so the window can be set.</summary>
    public bool IsAvailable => Visibility == Visibility.Visible;

    /// <summary>The base clock in MHz; 0 when unknown.</summary>
    public int BaseMhz { get; }

    /// <summary>The floor in MHz; 0 at the bottom of the track, which is no floor.</summary>
    public int Floor => _slider.Lower <= _slider.Minimum ? 0 : (int)_slider.Lower;

    /// <summary>The cap in MHz; 0 at the top of the track, which is no cap.</summary>
    public int Cap => _slider.Upper >= _slider.Maximum ? 0 : (int)_slider.Upper;

    /// <summary>Whether CPU idle states are off, so the floor may pass the base clock.</summary>
    public bool KeepAwake => _awake.IsChecked == true;

    /// <summary>The caption for the row that holds this control.</summary>
    public string Hint => LocalizationService.Format(
        "Lowest and highest CPU clock, set in the Windows power plan. Windows holds no lowest clock above the {0} MHz base clock unless the cores are kept awake.",
        BaseMhz.ToString("N0"));

    /// <summary>Shows a window without raising <see cref="Edited"/>; 0 is none at that end.</summary>
    public void Show(int floor, int cap, bool keepAwake)
    {
        _quiet++;
        try
        {
            _awake.IsChecked = keepAwake;
            _slider.SetValues(floor > 0 ? floor : _slider.Minimum, cap > 0 ? cap : _slider.Maximum);
        }
        finally { _quiet--; }
    }

    /// <summary>Shows a cooling half's window.</summary>
    public void Load(CustomPreset half) => Show(half.CpuMinFrequencyMhz, half.CpuMaxFrequencyMhz, half.CpuKeepCoresAwake);

    /// <summary>Writes the window into a half. Unknown clocks, no slider: the half keeps what it has.</summary>
    public void WriteTo(CustomPreset half)
    {
        if (!IsAvailable)
            return;

        half.CpuMinFrequencyMhz = Floor;
        half.CpuMaxFrequencyMhz = Cap;
        half.CpuKeepCoresAwake = KeepAwake;
    }

    /// <summary>Awake, the low thumb may go to the top; asleep, back to the base clock (a floor above it comes down).</summary>
    private void OnAwakeChanged()
    {
        _quiet++;
        try { _slider.Configure(_slider.Minimum, _slider.Maximum, KeepAwake ? _slider.Maximum : _baseStop, 100); }
        finally { _quiet--; }
        ShowLabel();
        RaiseEdited();
    }

    private void RaiseEdited()
    {
        if (_quiet == 0)
            Edited?.Invoke(this, EventArgs.Empty);
    }

    private void ShowLabel() => _label.Text = $"{_slider.Lower:N0}–{_slider.Upper:N0} MHz";
}
