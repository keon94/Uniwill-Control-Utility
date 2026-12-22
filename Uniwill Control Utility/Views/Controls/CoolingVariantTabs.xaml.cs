using System;
using System.Windows;
using System.Windows.Controls;
using Uniwill_Control_Utility.Models;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls;

/// <summary>
/// The Air | Water tabs of the Presets page and Adaptive Mode, and a button that copies the
/// other half's values over the shown one's.
/// </summary>
public partial class CoolingVariantTabs : UserControl
{
    private CoolingVariant _shown;

    public CoolingVariantTabs()
    {
        InitializeComponent();
        ShowSelection();
    }

    /// <summary>The user picked the other half.</summary>
    public event EventHandler<CoolingVariant>? ShownChanged;

    /// <summary>The user asked for the values of this half, the one not shown, in the shown one.</summary>
    public event EventHandler<CoolingVariant>? CopyRequested;

    private CoolingVariant Other => _shown == CoolingVariant.Air ? CoolingVariant.Water : CoolingVariant.Air;

    /// <summary>The half shown. Setting it raises nothing.</summary>
    public CoolingVariant Shown
    {
        get => _shown;
        set
        {
            _shown = value;
            ShowSelection();
        }
    }

    private void btnAir_Click(object sender, RoutedEventArgs e) => Pick(CoolingVariant.Air);

    private void btnWater_Click(object sender, RoutedEventArgs e) => Pick(CoolingVariant.Water);

    private void btnCopy_Click(object sender, RoutedEventArgs e) => CopyRequested?.Invoke(this, Other);

    private void Pick(CoolingVariant variant)
    {
        if (variant == _shown)
            return;

        Shown = variant;
        ShownChanged?.Invoke(this, variant);
    }

    private void ShowSelection()
    {
        Style? normal = TryFindResource("ProfileButtonStyle") as Style;
        Style? active = TryFindResource("ProfileButtonActiveStyle") as Style;
        btnAir.Style = _shown == CoolingVariant.Air ? active : normal;
        btnWater.Style = _shown == CoolingVariant.Water ? active : normal;
        tbCopy.Text = LocalizationService.Format("Copy from {0}", LocalizationService.Get(Other.ToString()));
    }
}
