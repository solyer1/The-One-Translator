using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace TheOneTranslator.Views.Dialogs
{
    public partial class AddCustomStyleDialog : Window
    {
        public string StyleName { get; private set; } = "";
        public Dictionary<string, object> CreatedStyle { get; private set; } = new();

        private readonly Dictionary<string, (Border swatch, TextBox box)> _dynamicColorFields = new();

        private static readonly string[] StyleTypes = new[]
        {
            "rainy_forest", "stormy_night", "cyberpunk_tokyo", "particles", "waves", "grid", "gradient_mesh", "vaporwave", "aurora_borealis", "solid", "solid_gradient"
        };

        public AddCustomStyleDialog()
        {
            InitializeComponent();

            TypeComboBox.ItemsSource = StyleTypes;
            TypeComboBox.SelectedIndex = 0;
        }

        private void OnTypeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (DynamicColorsContainer == null) return;
            DynamicColorsContainer.Children.Clear();
            _dynamicColorFields.Clear();

            string t = TypeComboBox.SelectedItem as string ?? "particles";

            switch (t)
            {
                case "rainy_forest":
                    AddDynamicColorRow("sky_color", "Forest Canopy / Sky Tint", "#051C12");
                    AddDynamicColorRow("tree_color", "Ancient Tree & Pine Foliage", "#0B3322");
                    AddDynamicColorRow("trunk_color", "Tree Trunks & Branches", "#182C22");
                    AddDynamicColorRow("firefly_color", "Bioluminescent Firefly Glow", "#34D399");
                    AddDynamicColorRow("rain_color", "Rain Streaks & Droplets", "#70C0A0");
                    break;

                case "stormy_night":
                    AddDynamicColorRow("wood_color", "Cozy Window Frame & Sill Wood", "#2B1810");
                    AddDynamicColorRow("candle_color", "Candle Flame & Room Warmth Glow", "#FFA500");
                    AddDynamicColorRow("storm_sky", "Outside Storm Sky & Clouds", "#080A18");
                    AddDynamicColorRow("lightning_color", "Lightning Bolt & Flash Tint", "#D0E8FF");
                    AddDynamicColorRow("curtain_color", "Cozy Window Curtains / Drapes", "#1E1428");
                    AddDynamicColorRow("rain_color", "Outside Rain & Window Drops", "#80A0C0");
                    break;

                case "cyberpunk_tokyo":
                    AddDynamicColorRow("skyline_color", "Skyscrapers & Skyline", "#080A18");
                    AddDynamicColorRow("neon_pink", "Primary Neon Signs (Hot Pink)", "#FF007F");
                    AddDynamicColorRow("neon_cyan", "Secondary Neon Signs (Cyan)", "#00F0FF");
                    AddDynamicColorRow("rain_color", "Neon Rain Streaks", "#F43F5E");
                    AddDynamicColorRow("street_color", "Wet Street Puddle Reflection", "#8B5CF6");
                    break;

                case "vaporwave":
                    AddDynamicColorRow("grid_color", "Grid Color 1 (Magenta)", "#FF00FF");
                    AddDynamicColorRow("grid_color2", "Grid Color 2 (Cyan)", "#00FFFF");
                    AddDynamicColorRow("sun_color1", "Sun Top Color", "#FF6EC7");
                    AddDynamicColorRow("sun_color2", "Sun Bottom Color", "#FF9D00");
                    AddDynamicColorRow("particle_color", "Particle Color 1", "#FF00FF");
                    AddDynamicColorRow("particle_color2", "Particle Color 2", "#00FFFF");
                    break;

                case "waves":
                    AddDynamicColorRow("wave_color", "Wave Color 1", "#1A9FC0");
                    AddDynamicColorRow("wave_color2", "Wave Color 2", "#0D5F7A");
                    AddDynamicColorRow("foam_color", "Foam / Crest Color", "#E0F4FF");
                    break;

                case "grid":
                    AddDynamicColorRow("grid_color", "Grid Line Color", "#1A1A4E");
                    AddDynamicColorRow("accent_color", "Accent / Glitch Point", "#FF00FF");
                    AddDynamicColorRow("particle_color", "Particle Color 1", "#FF00FF");
                    AddDynamicColorRow("particle_color2", "Particle Color 2", "#00FFFF");
                    break;

                case "gradient_mesh":
                    AddDynamicColorRow("mesh_color1", "Mesh Node 1", "#6C63FF");
                    AddDynamicColorRow("mesh_color2", "Mesh Node 2", "#00E5A0");
                    AddDynamicColorRow("mesh_color3", "Mesh Node 3", "#FF5F6D");
                    AddDynamicColorRow("mesh_color4", "Mesh Node 4", "#FFD166");
                    break;

                case "particles":
                    AddDynamicColorRow("particle_color", "Particle Color 1", "#6C63FF");
                    AddDynamicColorRow("particle_color2", "Particle Color 2", "#00E5A0");
                    break;

                default:
                    var lbl = new TextBlock
                    {
                        Text = "(No additional parameters required for this type)",
                        Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8888AA")),
                        FontSize = 11,
                        Margin = new Thickness(0, 4, 0, 8)
                    };
                    DynamicColorsContainer.Children.Add(lbl);
                    break;
            }
        }

        private void AddDynamicColorRow(string key, string label, string defaultHex)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            sp.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 11,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8888AA")),
                Margin = new Thickness(0, 0, 0, 2)
            });

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var swatch = new Border
            {
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(defaultHex)),
                CornerRadius = new CornerRadius(4),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#404060")),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 6, 0),
                Cursor = Cursors.Hand
            };

            var box = new TextBox
            {
                Text = defaultHex
            };

            swatch.MouseDown += (s, e) =>
            {
                var dlg = new ColorPickerDialog(box.Text.Trim()) { Owner = this };
                if (dlg.ShowDialog() == true)
                {
                    box.Text = dlg.SelectedHex;
                    try { swatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dlg.SelectedHex)); } catch { }
                }
            };

            box.TextChanged += (s, e) =>
            {
                try
                {
                    string h = box.Text.Trim();
                    if (!h.StartsWith("#")) h = "#" + h;
                    if (h.Length == 7 || h.Length == 9)
                    {
                        swatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(h));
                    }
                }
                catch { }
            };

            Grid.SetColumn(swatch, 0);
            Grid.SetColumn(box, 1);
            grid.Children.Add(swatch);
            grid.Children.Add(box);
            sp.Children.Add(grid);

            DynamicColorsContainer.Children.Add(sp);
            _dynamicColorFields[key] = (swatch, box);
        }

        private void OnPickStartColor(object sender, MouseButtonEventArgs e)
        {
            var dlg = new ColorPickerDialog(StartColorBox.Text.Trim()) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                StartColorBox.Text = dlg.SelectedHex;
                try { StartColorSwatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dlg.SelectedHex)); } catch { }
            }
        }

        private void OnPickEndColor(object sender, MouseButtonEventArgs e)
        {
            var dlg = new ColorPickerDialog(EndColorBox.Text.Trim()) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                EndColorBox.Text = dlg.SelectedHex;
                try { EndColorSwatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dlg.SelectedHex)); } catch { }
            }
        }

        private void OnStartHexChanged(object sender, TextChangedEventArgs e)
        {
            try
            {
                string h = StartColorBox.Text.Trim();
                if (!h.StartsWith("#")) h = "#" + h;
                if (h.Length == 7 || h.Length == 9)
                    StartColorSwatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(h));
            }
            catch { }
        }

        private void OnEndHexChanged(object sender, TextChangedEventArgs e)
        {
            try
            {
                string h = EndColorBox.Text.Trim();
                if (!h.StartsWith("#")) h = "#" + h;
                if (h.Length == 7 || h.Length == 9)
                    EndColorSwatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(h));
            }
            catch { }
        }

        private void OnAddClicked(object sender, RoutedEventArgs e)
        {
            string name = StyleNameBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show("Please enter a style name.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string t = TypeComboBox.SelectedItem as string ?? "particles";
            CreatedStyle = new Dictionary<string, object>
            {
                ["type"] = t,
                ["bg_start"] = StartColorBox.Text.Trim(),
                ["bg_end"] = EndColorBox.Text.Trim(),
                ["particle_count"] = 40,
                ["particle_opacity"] = 0.85,
                ["anim_speed"] = 1.0
            };

            var colorsList = new List<string>();
            foreach (var kv in _dynamicColorFields)
            {
                string val = kv.Value.box.Text.Trim();
                if (kv.Key.StartsWith("mesh_color"))
                {
                    colorsList.Add(val);
                }
                else
                {
                    CreatedStyle[kv.Key] = val;
                }
            }

            if (colorsList.Count > 0)
            {
                CreatedStyle["colors"] = colorsList;
            }

            if (t == "vaporwave")
            {
                CreatedStyle["scanline_opacity"] = 0.18;
                CreatedStyle["glow_enabled"] = true;
            }

            StyleName = name;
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
