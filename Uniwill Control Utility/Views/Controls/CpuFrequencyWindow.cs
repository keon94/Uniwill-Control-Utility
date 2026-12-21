using System;
using System.Windows;
using System.Windows.Controls;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls;

/// <summary>
/// The CPU frequency window as one row: a <see cref="RangeSlider"/> from the CPU's lowest
/// holdable clock to its boost clock, and the window in MHz beside it. The low thumb stops at
/// the base clock, the highest floor Windows holds. Bottom is no floor, top no cap. Collapsed
/// when the CPU's clocks are unknown. Used by the Presets editor and Adaptive Mode.
/// </summary>
public sealed class CpuFrequencyWindow : StackPanel
{
    private readonly RangeSlider _slider = new() { Width = 220, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _label = new() { Width = 120, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private int _quiet;

    public CpuFrequencyWindow()
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Center;
        Children.Add(_label);
        Children.Add(_slider);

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
            if (_quiet == 0)
                Edited?.Invoke(this, EventArgs.Empty);
        };
        ShowLabel();
    }

    /// <summary>Raised when the user moves a thumb (not when code shows a window).</summary>
    public event EventHandler? Edited;

    /// <summary>Whether the CPU's clocks are known, so the window can be set.</summary>
    public bool IsAvailable => Visibility == Visibility.Visible;

    /// <summary>The base clock in MHz, for the caption; 0 when unknown.</summary>
    public int BaseMhz { get; }

    /// <summary>The floor in MHz; 0 at the bottom of the track, which is no floor.</summary>
    public int Floor => _slider.Lower <= _slider.Minimum ? 0 : (int)_slider.Lower;

    /// <summary>The cap in MHz; 0 at the top of the track, which is no cap.</summary>
    public int Cap => _slider.Upper >= _slider.Maximum ? 0 : (int)_slider.Upper;

    /// <summary>Shows a window without raising <see cref="Edited"/>; 0 is none.</summary>
    public void Show(int floor, int cap)
    {
        _quiet++;
        try { _slider.SetValues(floor > 0 ? floor : _slider.Minimum, cap > 0 ? cap : _slider.Maximum); }
        finally { _quiet--; }
    }

    private void ShowLabel() => _label.Text = $"{_slider.Lower:N0}–{_slider.Upper:N0} MHz";
}
