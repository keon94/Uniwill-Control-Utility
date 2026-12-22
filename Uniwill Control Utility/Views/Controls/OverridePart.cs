using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls;

/// <summary>
/// A part of a game's Adaptive settings, laid over the base preset by its Override switch. Off,
/// its controls are greyed and show what the base preset runs, and nothing is written to the
/// game. On, they show and edit the game's own values. A game saved with the switch off has none:
/// switching it on starts from the base preset's.
/// </summary>
public abstract class OverridePart
{
    private readonly Action<bool> _enable;
    private readonly Func<AdaptivePreset, bool> _savedOn;
    private bool _hasOwn;

    protected OverridePart(ToggleButton toggle, Action<bool> enable, Func<AdaptivePreset, bool> savedOn) =>
        (Switch, _enable, _savedOn) = (toggle, enable, savedOn);

    public ToggleButton Switch { get; }

    /// <summary>Whether the controls show the game's own values: the switch, as last followed.</summary>
    protected bool On { get; private set; }

    /// <summary>Starts on another game, its switch already set.</summary>
    public virtual void Begin(AdaptivePreset game) => (On, _hasOwn) = (Switch.IsChecked == true, _savedOn(game));

    /// <summary>The switch may have moved: keeps the game's own values when it went off, shows them when it came on.</summary>
    public void FollowSwitch()
    {
        if (Switch.IsChecked == true == On)
            return;

        Write();
        On = !On;
        Show();
    }

    /// <summary>The base preset, or what it runs, changed.</summary>
    public void BaseChanged()
    {
        if (!On)
            ShowBase();
    }

    /// <summary>Writes the controls into the game, while they show its own values.</summary>
    public void Write()
    {
        if (On)
            WriteOwn();
    }

    protected void Show()
    {
        _enable(On);
        if (!On)
            ShowBase();
        else if (_hasOwn)
            ShowOwn();
        else
            StartFromBase();
        _hasOwn |= On;
    }

    protected abstract void ShowBase();

    protected abstract void ShowOwn();

    /// <summary>Gives the game the base preset's values, and shows them as its own.</summary>
    protected abstract void StartFromBase();

    protected abstract void WriteOwn();
}

/// <summary>A part the game holds once, whichever cooling runs: a device's lighting, the cores.</summary>
public sealed class GameOverridePart : OverridePart
{
    private readonly Action<AdaptivePreset> _show;
    private readonly Action<AdaptivePreset> _write;
    private readonly Func<AdaptivePreset> _base;
    private AdaptivePreset _game = new();

    /// <param name="basePreset">What the base preset runs, in the shape of a game's settings.</param>
    public GameOverridePart(ToggleButton toggle, UIElement controls, Func<AdaptivePreset, bool> savedOn,
        Action<AdaptivePreset> show, Action<AdaptivePreset> write, Func<AdaptivePreset> basePreset)
        : base(toggle, controls.EnableOrGrey, savedOn) =>
        (_show, _write, _base) = (show, write, basePreset);

    public override void Begin(AdaptivePreset game)
    {
        _game = game;
        base.Begin(game);
        Show();
    }

    protected override void ShowBase() => _show(_base());

    protected override void ShowOwn() => _show(_game);

    protected override void StartFromBase()
    {
        ShowBase();
        WriteOwn();
    }

    protected override void WriteOwn() => _write(_game);
}

/// <summary>The base preset's halves as they apply, and its category. Copies: an editor may write into them.</summary>
public sealed record BaseHalves(CustomPreset Air, CustomPreset Water, PresetCategory Category)
{
    public CustomPreset For(CoolingVariant cooling) => cooling == CoolingVariant.Water ? Water : Air;
}

/// <summary>
/// A part of the game's cooling halves, around the editor that shows it. Off, that editor holds
/// the base preset's halves instead of the game's, on the same Air | Water tab. It shows the game's
/// values once <see cref="CoolingHalves.Load"/> gives it the halves, after <see cref="OverridePart.Begin"/>.
/// </summary>
public sealed class HalfOverridePart : OverridePart, ICoolingHalfEditor
{
    private readonly ICoolingHalfEditor _editor;
    private readonly Func<BaseHalves> _base;
    private CustomPreset _air = new();
    private CustomPreset _water = new();
    private CoolingVariant _shown;

    public HalfOverridePart(ToggleButton toggle, Action<bool> enable, Func<AdaptivePreset, bool> savedOn,
        ICoolingHalfEditor editor, Func<BaseHalves> basePreset)
        : base(toggle, enable, savedOn) =>
        (_editor, _base) = (editor, basePreset);

    public void Load(CustomPreset air, CustomPreset water, CoolingVariant shown, PresetCategory defaultsFrom)
    {
        (_air, _water, _shown) = (air, water, shown);
        Show();
    }

    public void ShowVariant(CoolingVariant variant)
    {
        _editor.ShowVariant(variant);
        _shown = variant;
    }

    public void WriteShownHalf() => Write();

    /// <summary>The base preset's values are not the game's to change.</summary>
    public void ShowAsEdit(CustomPreset values)
    {
        if (On)
            _editor.ShowAsEdit(values);
    }

    protected override void ShowBase()
    {
        BaseHalves preset = _base();
        _editor.Load(preset.Air, preset.Water, _shown, preset.Category);
    }

    protected override void ShowOwn() => _editor.Load(_air, _water, _shown, _base().Category);

    /// <summary>Through the editor, which knows its own fields: the half not shown first.</summary>
    protected override void StartFromBase()
    {
        BaseHalves preset = _base();
        CoolingVariant other = _shown == CoolingVariant.Air ? CoolingVariant.Water : CoolingVariant.Air;
        _editor.Load(_air, _water, other, preset.Category);
        _editor.ShowAsEdit(preset.For(other));
        _editor.ShowVariant(_shown);
        _editor.ShowAsEdit(preset.For(_shown));
        _editor.WriteShownHalf();
    }

    protected override void WriteOwn() => _editor.WriteShownHalf();
}

internal static class Greying
{
    /// <summary>Enables controls, or greys them with their values still readable.</summary>
    public static void EnableOrGrey(this UIElement controls, bool enabled)
    {
        controls.IsEnabled = enabled;
        controls.Opacity = enabled ? 1 : 0.4;
    }
}