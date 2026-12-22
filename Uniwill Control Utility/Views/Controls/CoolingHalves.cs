using System;
using Uniwill_Control_Utility.Models;

namespace Uniwill_Control_Utility.Views.Controls;

/// <summary>
/// An editor of some part of a profile's two cooling halves (Air and Water): it shows one half
/// and writes its own fields back into it, never the others'. <see cref="PresetTuningEditor"/>
/// is one; <see cref="HalfEditor"/> makes one of a control that shows a single half.
/// </summary>
public interface ICoolingHalfEditor
{
    /// <summary>Takes both halves, edited in place, and shows <paramref name="shown"/>.</summary>
    /// <param name="defaultsFrom">The category whose Default values a never-saved half shows.</param>
    void Load(CustomPreset air, CustomPreset water, CoolingVariant shown, PresetCategory defaultsFrom);

    /// <summary>Writes the edits into the half shown, then shows the other.</summary>
    void ShowVariant(CoolingVariant variant);

    /// <summary>Writes the edits into the half shown.</summary>
    void WriteShownHalf();

    /// <summary>
    /// Shows <paramref name="values"/> (its own part of them) as an edit of the half shown:
    /// written as any edit is.
    /// </summary>
    void ShowAsEdit(CustomPreset values);
}

/// <summary>
/// The Air and Water halves a page edits, which one is shown, and the part editors over them,
/// all on the same half: the Presets page's one editor, or Adaptive Mode's cards. Water applies
/// while the liquid cooler is connected, Air otherwise.
/// </summary>
public sealed class CoolingHalves
{
    private readonly ICoolingHalfEditor[] _editors;

    public CoolingHalves(params ICoolingHalfEditor[] editors) => _editors = editors;

    public CustomPreset Air { get; private set; } = new();

    public CustomPreset Water { get; private set; } = new();

    public CoolingVariant Shown { get; private set; }

    public CustomPreset For(CoolingVariant cooling) => cooling == CoolingVariant.Water ? Water : Air;

    public void Load(CustomPreset air, CustomPreset water, CoolingVariant shown, PresetCategory defaultsFrom)
    {
        (Air, Water, Shown) = (air, water, shown);
        foreach (ICoolingHalfEditor editor in _editors)
            editor.Load(air, water, shown, defaultsFrom);
    }

    /// <summary>Every editor writes its edits into the half left, then shows <paramref name="variant"/>.</summary>
    public void Show(CoolingVariant variant)
    {
        if (variant == Shown)
            return;

        foreach (ICoolingHalfEditor editor in _editors)
            editor.ShowVariant(variant);
        Shown = variant;
    }

    /// <summary>Every editor writes its edits into the half shown.</summary>
    public void WriteShown()
    {
        foreach (ICoolingHalfEditor editor in _editors)
            editor.WriteShownHalf();
    }

    /// <summary>Every editor shows <paramref name="from"/>'s values as an edit of the half shown.</summary>
    public void CopyFrom(CoolingVariant from)
    {
        if (from == Shown)
            return;

        CustomPreset values = For(from);
        foreach (ICoolingHalfEditor editor in _editors)
            editor.ShowAsEdit(values);
    }
}

/// <summary>A part editor made of a control that shows one half and writes its fields into one.</summary>
public sealed class HalfEditor : ICoolingHalfEditor
{
    private readonly Action<CustomPreset, CoolingVariant> _show;
    private readonly Action<CustomPreset> _write;
    private CustomPreset _air = new();
    private CustomPreset _water = new();
    private CoolingVariant _shown;

    public HalfEditor(Action<CustomPreset, CoolingVariant> show, Action<CustomPreset> write) =>
        (_show, _write) = (show, write);

    private CustomPreset Shown => _shown == CoolingVariant.Water ? _water : _air;

    public void Load(CustomPreset air, CustomPreset water, CoolingVariant shown, PresetCategory defaultsFrom)
    {
        (_air, _water, _shown) = (air, water, shown);
        _show(Shown, shown);
    }

    public void ShowVariant(CoolingVariant variant)
    {
        WriteShownHalf();
        _shown = variant;
        _show(Shown, variant);
    }

    public void WriteShownHalf() => _write(Shown);

    /// <summary>A control without edits of its own to undo: the values are written at once.</summary>
    public void ShowAsEdit(CustomPreset values)
    {
        _show(values, _shown);
        WriteShownHalf();
    }
}
