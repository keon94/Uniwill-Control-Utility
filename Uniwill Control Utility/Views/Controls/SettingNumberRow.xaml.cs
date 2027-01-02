using System;
using System.Windows;
using System.Windows.Controls;
using Uniwill_Control_Utility.Properties;

namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>A row under others in a Settings card, for one whole number of <see cref="Settings"/>.</summary>
    public partial class SettingNumberRow : UserControl
    {
        // Named as LocalizationService translates them.
        public static readonly DependencyProperty HeaderProperty =
            DependencyProperty.Register(nameof(Header), typeof(string), typeof(SettingNumberRow), new PropertyMetadata(""));

        public static readonly DependencyProperty MessageProperty =
            DependencyProperty.Register(nameof(Message), typeof(string), typeof(SettingNumberRow), new PropertyMetadata(""));

        private bool _showing;

        public SettingNumberRow()
        {
            InitializeComponent();
            Loaded += (_, _) => ShowSetting();
        }

        public string Header
        {
            get => (string)GetValue(HeaderProperty);
            set => SetValue(HeaderProperty, value);
        }

        public string Message
        {
            get => (string)GetValue(MessageProperty);
            set => SetValue(MessageProperty, value);
        }

        /// <summary>The name of the <see cref="Settings"/> property, an int.</summary>
        public string Setting { get; set; } = "";

        public int Minimum { get; set; }
        public int Maximum { get; set; }
        public int Step { get; set; } = 1;

        private void ShowSetting()
        {
            _showing = true;
            (box.Minimum, box.Maximum, box.SmallChange) = (Minimum, Maximum, Step);
            box.Value = (int)Settings.Default[Setting];
            _showing = false;
        }

        private void box_ValueChanged(object sender, RoutedEventArgs e)
        {
            if (_showing || box.Value is not { } value)
                return;

            int number = (int)Math.Clamp(value, Minimum, Maximum);
            if (number == (int)Settings.Default[Setting])
                return;

            Settings.Default[Setting] = number;
            Settings.Default.Save();
        }
    }
}
