using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace TheOneTranslator.Views.Dialogs
{
    public partial class ColorPickerDialog : Window
    {
        public string SelectedHex { get; private set; } = "#6C63FF";
        private bool _isUpdating = false;

        private static readonly string[] QuickColors = new[]
        {
            "#0F0F1A", "#1A1A2E", "#16213E", "#252545", "#0A0A14", "#1E1E38",
            "#6C63FF", "#5A52E0", "#8B5CF6", "#3B82F6", "#00E5A0", "#10B981",
            "#FF5F6D", "#EF4444", "#FFD166", "#F59E0B", "#5BC0EB", "#06B6D4",
            "#FF00FF", "#E879F9", "#FFFFFF", "#E8E8F0", "#8888AA", "#4B5563"
        };

        public ColorPickerDialog(string initialHex)
        {
            InitializeComponent();

            SelectedHex = string.IsNullOrWhiteSpace(initialHex) ? "#6C63FF" : initialHex;
            BuildQuickPalette();
            SetColor(SelectedHex, isInitial: true);
        }

        private void BuildQuickPalette()
        {
            foreach (var hex in QuickColors)
            {
                var btn = new Button
                {
                    Width = 26,
                    Height = 26,
                    Margin = new Thickness(3),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = hex,
                    Tag = hex
                };

                try
                {
                    var col = (Color)ColorConverter.ConvertFromString(hex);
                    btn.Background = new SolidColorBrush(col);
                    btn.BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255));
                    btn.BorderThickness = new Thickness(1);
                }
                catch { }

                btn.Click += (s, e) =>
                {
                    if (s is Button b && b.Tag is string clickedHex)
                    {
                        SetColor(clickedHex);
                    }
                };

                PaletteWrapPanel.Children.Add(btn);
            }
        }

        private void SetColor(string hex, bool isInitial = false)
        {
            try
            {
                var col = (Color)ColorConverter.ConvertFromString(hex);
                SelectedHex = hex;

                _isUpdating = true;

                if (isInitial)
                {
                    CurrentColorBorder.Background = new SolidColorBrush(col);
                }

                NewColorBorder.Background = new SolidColorBrush(col);
                HexTextBox.Text = hex.ToUpperInvariant();

                RedSlider.Value = col.R;
                GreenSlider.Value = col.G;
                BlueSlider.Value = col.B;

                RedValLabel.Text = $"{col.R}";
                GreenValLabel.Text = $"{col.G}";
                BlueValLabel.Text = $"{col.B}";

                _isUpdating = false;
            }
            catch { }
        }

        private void OnRgbSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdating) return;

            byte r = (byte)RedSlider.Value;
            byte g = (byte)GreenSlider.Value;
            byte b = (byte)BlueSlider.Value;

            RedValLabel.Text = $"{r}";
            GreenValLabel.Text = $"{g}";
            BlueValLabel.Text = $"{b}";

            var col = Color.FromRgb(r, g, b);
            string hex = $"#{r:X2}{g:X2}{b:X2}";
            SelectedHex = hex;

            _isUpdating = true;
            NewColorBorder.Background = new SolidColorBrush(col);
            HexTextBox.Text = hex;
            _isUpdating = false;
        }

        private void OnHexTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isUpdating) return;

            string txt = HexTextBox.Text.Trim();
            if (!txt.StartsWith("#")) txt = "#" + txt;

            if (txt.Length == 7 || txt.Length == 9)
            {
                try
                {
                    var col = (Color)ColorConverter.ConvertFromString(txt);
                    SelectedHex = txt;

                    _isUpdating = true;
                    NewColorBorder.Background = new SolidColorBrush(col);
                    RedSlider.Value = col.R;
                    GreenSlider.Value = col.G;
                    BlueSlider.Value = col.B;
                    RedValLabel.Text = $"{col.R}";
                    GreenValLabel.Text = $"{col.G}";
                    BlueValLabel.Text = $"{col.B}";
                    _isUpdating = false;
                }
                catch { }
            }
        }

        private void OnSelectClicked(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void OnCancelClicked(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
