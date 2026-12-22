using System;
using System.Windows;
using System.Windows.Controls;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls;

/// <summary>
/// The CPU frequency window: a <see cref="RangeSlider"/> from the CPU's lowest holdable clock to
/// its boost clock with the window in MHz beside it. Windows holds no floor above the base clock,
/// so the low thumb stops there. Bottom is no floor, top no cap. Collapsed when the CPU's clocks
/// are unknown. Used by the Presets editor and Adaptive Mode.
/// </summary>
public sealed class CpuFrequencyWindow : StackPanel
{
    private readonly RangeSlider _slider = new() { Width = 220, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _label = new() { Width = 120, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private int _quiet;

    public CpuFrequencyWindow()
    {
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Center;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        row.Children.Add(_label);
        row.Children.Add(_slider);
        Children.Add(row);

        if (CpuFrequencyRange.Current is not { } range)
        {
            Visibility = Visibility.Collapsed;
            return;
        }

        BaseMhz = range.BaseMhz;
        _slider.Configure(Math.Ceiling(range.MinMhz / 100.0) * 100, range.MaxMhz, Math.Floor(range.BaseMhz / 100.0) * 100, 100);
        _slider.SetValues(_slider.Minimum, _slider.Maximum);
        _slider.ValueChanged += (_, _) =>
        {
            ShowLabel();
            RaiseEdited();
        };

        ShowLabel();
    }

    /// <summary>Raised when the user moves a thumb (not when code shows a window).</summary>
    public event EventHandler? Edited;

    /// <summary>Whether the CPU's clocks are known, so the window can be set.</summary>
    public bool IsAvailable => Visibility == Visibility.Visible;

    /// <summary>The base clock in MHz; 0 when unknown.</summary>
    public int BaseMhz { get; }

    /// <summary>The floor in MHz; 0 at the bottom of the track, which is no floor.</summary>
    public int Floor => _slider.Lower <= _slider.Minimum ? 0 : (int)_slider.Lower;

    /// <summary>The cap in MHz; 0 at the top of the track, which is no cap.</summary>
    public int Cap => _slider.Upper >= _slider.Maximum ? 0 : (int)_slider.Upper;


    /// <summary>The caption for the row that holds this control.</summary>
    public string Hint => LocalizationService.Format(
        "Lowest and highest CPU clock, set in the Windows power plan. Windows holds no lowest clock above the {0} MHz base clock.",
        BaseMhz.ToString("N0"));

    /// <summary>
    /// Shows a window without raising <see cref="Edited"/>; 0 is none at that end. A floor above
    /// the base clock, which builds with idle states off could keep, shows at the base clock.
    /// </summary>
    public void Show(int floor, int cap)
    {
        _quiet++;
        try { _slider.SetValues(floor > 0 ? floor : _slider.Minimum, cap > 0 ? cap : _slider.Maximum); }
        finally { _quiet--; }
    }

    /// <summary>Shows a cooling half's window.</summary>
    public void Load(CustomPreset half) => Show(half.CpuMinFrequencyMhz, half.CpuMaxFrequencyMhz);

    /// <summary>Writes the window into a half. Unknown clocks, no slider: the half keeps what it has.</summary>
    public void WriteTo(CustomPreset half)
    {
        if (!IsAvailable)
            return;

        half.CpuMinFrequencyMhz = Floor;
        half.CpuMaxFrequencyMhz = Cap;
    }

    private void RaiseEdited()
    {
        if (_quiet == 0)
            Edited?.Invoke(this, EventArgs.Empty);
    }

    private void ShowLabel() => _label.Text = $"{_slider.Lower:N0}–{_slider.Upper:N0} MHz";
}
