using System.Configuration;
using System.Reflection;
using Uniwill_Control_Utility.Properties;
using Uniwill_Control_Utility.ViewModels;

namespace Uniwill_Control_Utility.Tests.ViewModels;

public sealed class FeatureNavigationPolicyTests
{
    [Fact]
    public void Default_preferences_show_every_optional_navigation_feature()
    {
        var preferences = FeatureNavigationPreferences.Default;

        Assert.True(FeatureNavigationPolicy.IsVisible(OptionalNavigationFeature.Adaptive, preferences));
        Assert.True(FeatureNavigationPolicy.IsVisible(OptionalNavigationFeature.HydroUi, preferences));
        Assert.True(FeatureNavigationPolicy.IsVisible(OptionalNavigationFeature.LightBar, preferences));
        Assert.True(FeatureNavigationPolicy.IsVisible(OptionalNavigationFeature.Overlay, preferences));
        Assert.True(FeatureNavigationPolicy.IsVisible(OptionalNavigationFeature.Auto, preferences));
    }

    [Fact]
    public void Disabled_preferences_hide_only_the_selected_features()
    {
        var preferences = new FeatureNavigationPreferences(
            Adaptive: false,
            HydroUi: true,
            LightBar: false,
            Overlay: true,
            Auto: false);

        Assert.False(FeatureNavigationPolicy.IsVisible(OptionalNavigationFeature.Adaptive, preferences));
        Assert.True(FeatureNavigationPolicy.IsVisible(OptionalNavigationFeature.HydroUi, preferences));
        Assert.False(FeatureNavigationPolicy.IsVisible(OptionalNavigationFeature.LightBar, preferences));
        Assert.True(FeatureNavigationPolicy.IsVisible(OptionalNavigationFeature.Overlay, preferences));
        Assert.False(FeatureNavigationPolicy.IsVisible(OptionalNavigationFeature.Auto, preferences));
    }

    [Theory]
    [InlineData(nameof(Settings.EnableAdaptiveNavigation))]
    [InlineData(nameof(Settings.EnableHydroUiNavigation))]
    [InlineData(nameof(Settings.EnableLightBarNavigation))]
    [InlineData(nameof(Settings.EnableOverlayNavigation))]
    [InlineData(nameof(Settings.EnableAutoNavigation))]
    public void Persisted_navigation_settings_default_to_enabled(string propertyName)
    {
        PropertyInfo property = typeof(Settings).GetProperty(propertyName)
            ?? throw new InvalidOperationException($"Missing setting {propertyName}");
        var defaultValue = property.GetCustomAttribute<DefaultSettingValueAttribute>();

        Assert.NotNull(defaultValue);
        Assert.Equal("True", defaultValue!.Value);
    }
}
