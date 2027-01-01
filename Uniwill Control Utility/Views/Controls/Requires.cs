using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using UCU.Contracts;
using Uniwill_Control_Utility.Services;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>
    /// Grays an element out on a laptop whose vendor does not support the feature it needs, and
    /// says so in its tooltip: <c>controls:Requires.Feature="FanCurves"</c>. It follows
    /// <see cref="ThisLaptop.Features"/> and owns the element's IsEnabled, Opacity and ToolTip,
    /// so code that sets one of those needs an element of its own inside or around it.
    /// </summary>
    public static class Requires
    {
        private const double GrayedOpacity = 0.4; // as OverridePart's

        private static readonly PropertyPath Features = new("(0)", typeof(ThisLaptop).GetProperty(nameof(ThisLaptop.Features)));

        public static readonly DependencyProperty FeatureProperty = DependencyProperty.RegisterAttached(
            "Feature", typeof(LaptopFeatures), typeof(Requires), new PropertyMetadata(LaptopFeatures.None, OnFeatureChanged));

        public static LaptopFeatures GetFeature(DependencyObject element) => (LaptopFeatures)element.GetValue(FeatureProperty);

        public static void SetFeature(DependencyObject element, LaptopFeatures feature) => element.SetValue(FeatureProperty, feature);

        /// <summary>A combo box entry, grayed out without <paramref name="feature"/>.</summary>
        public static ComboBoxItem Item(string text, LaptopFeatures feature = LaptopFeatures.None)
        {
            var item = new ComboBoxItem { Content = text };
            SetFeature(item, feature);
            return item;
        }

        private static void OnFeatureChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var element = (FrameworkElement)d;
            var feature = (LaptopFeatures)e.NewValue;
            Bind(element, UIElement.IsEnabledProperty, feature, () => true, () => false);
            Bind(element, UIElement.OpacityProperty, feature, () => 1.0, () => GrayedOpacity);
            Bind(element, FrameworkElement.ToolTipProperty, feature, () => null,
                () => LocalizationService.Get("Not supported on this laptop"));
            ToolTipService.SetShowOnDisabled(element, true);
        }

        private static void Bind(FrameworkElement element, DependencyProperty target, LaptopFeatures feature,
            Func<object?> supported, Func<object?> missing) =>
            element.SetBinding(target, new Binding
            {
                Path = Features,
                Mode = BindingMode.OneWay,
                Converter = new SupportConverter(feature, supported, missing),
            });

        private sealed class SupportConverter : IValueConverter
        {
            private readonly LaptopFeatures _feature;
            private readonly Func<object?> _supported;
            private readonly Func<object?> _missing;

            public SupportConverter(LaptopFeatures feature, Func<object?> supported, Func<object?> missing) =>
                (_feature, _supported, _missing) = (feature, supported, missing);

            public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
                ((LaptopFeatures)value).HasFlag(_feature) ? _supported() : _missing();

            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
                throw new NotSupportedException();
        }
    }
}
