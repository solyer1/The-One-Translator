using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using TheOneTranslator.Models;
using TheOneTranslator.Services;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace TheOneTranslator.Views.Dialogs
{
    public partial class AppearanceDialog : Window
    {
        private readonly ConfigService _configService;
        private readonly Action _onThemeUpdated;
        private bool _isInitialized = false;

        private readonly Dictionary<string, (Border swatch, TextBox box)> _colorControls = new();

        private static readonly string[] BuiltinPresets = new[]
        {
            "Deep Space", "Rainy Forest", "Stormy Night", "Cyberpunk Tokyo Rain", "Vaporwave", "Sound Wave", "Aurora Borealis", "Grid", "Solid Dark", "Solid Gradient"
        };

        private static readonly string[] DefaultMonoFonts = new[]
        {
            "Cascadia Code", "Consolas", "Courier New", "Lucida Console", "Fira Code", "Source Code Pro", "JetBrains Mono"
        };

        private static readonly string[] DefaultUiFonts = new[]
        {
            "Segoe UI", "Calibri", "Georgia", "Trebuchet MS", "Tahoma", "Verdana", "Arial", "Roboto", "Open Sans"
        };

        public AppearanceDialog(ConfigService configService, Action onThemeUpdated)
        {
            _configService = configService;
            _onThemeUpdated = onThemeUpdated;

            InitializeComponent();
            RegisterColorControls();
            LoadSettings();
            _isInitialized = true;
        }

        private void RegisterColorControls()
        {
            _colorControls["bg"] = (SwatchBg, BoxBg);
            _colorControls["bg2"] = (SwatchBg2, BoxBg2);
            _colorControls["bg3"] = (SwatchBg3, BoxBg3);
            _colorControls["accent"] = (SwatchAccent, BoxAccent);
            _colorControls["accent2"] = (SwatchAccent2, BoxAccent2);
            _colorControls["input_bg"] = (SwatchInputBg, BoxInputBg);
            _colorControls["fg"] = (SwatchFg, BoxFg);
            _colorControls["fg2"] = (SwatchFg2, BoxFg2);
            _colorControls["green"] = (SwatchGreen, BoxGreen);
            _colorControls["red"] = (SwatchRed, BoxRed);
            _colorControls["yellow"] = (SwatchYellow, BoxYellow);
            _colorControls["blue"] = (SwatchBlue, BoxBlue);
        }

        private void LoadColorSettingsIntoUi()
        {
            var theme = _configService.Config.Theme;
            SetColorField("bg", theme.Bg ?? "#0F0F1A");
            SetColorField("bg2", theme.Bg2 ?? "#1A1A2E");
            SetColorField("bg3", theme.Bg3 ?? "#16213E");
            SetColorField("accent", theme.Accent ?? "#6C63FF");
            SetColorField("accent2", theme.Accent2 ?? "#5A52E0");
            SetColorField("input_bg", theme.InputBg ?? "#0A0A14");
            SetColorField("fg", theme.Fg ?? "#E8E8F0");
            SetColorField("fg2", theme.Fg2 ?? "#8888AA");
            SetColorField("green", theme.Green ?? "#00E5A0");
            SetColorField("red", theme.Red ?? "#FF5F6D");
            SetColorField("yellow", theme.Yellow ?? "#FFD166");
            SetColorField("blue", theme.Blue ?? "#5BC0EB");

            BoxAccentColor2.Text = theme.AccentColor2 ?? "#00E5A0";
            UpdateSingleSwatch(SwatchAccentColor2, BoxAccentColor2.Text);
            UpdateGradientPreview();
        }

        private void LoadSettings()
        {
            var theme = _configService.Config.Theme;

            // 1. Colors
            LoadColorSettingsIntoUi();

            // 2. Background
            ReloadPresetsList();
            AutoAdaptThemeColorsCheckBox.IsChecked = theme.AutoAdaptThemeColors;
            CustomBgEnabledCheckBox.IsChecked = theme.CustomBgEnabled;
            CustomBgGradientCheckBox.IsChecked = theme.CustomBgGradient;
            BoxCustomBgStart.Text = theme.CustomBgStart ?? "#050510";
            BoxCustomBgEnd.Text = theme.CustomBgEnd ?? "#0A0A25";
            UpdateSingleSwatch(SwatchCustomBgStart, BoxCustomBgStart.Text);
            UpdateSingleSwatch(SwatchCustomBgEnd, BoxCustomBgEnd.Text);
            BgImagePathBox.Text = theme.BgImagePath ?? "";

            // 3. Animation
            SpeedSlider.Value = theme.BgAnimSpeed;
            SpeedLabel.Text = $"{theme.BgAnimSpeed:0.1}x";
            ParticleSlider.Value = theme.BgParticleCount;
            ParticleLabel.Text = $"{theme.BgParticleCount}";
            OpacitySlider.Value = theme.BgParticleOpacity;
            OpacityLabel.Text = $"{(int)(theme.BgParticleOpacity * 100)}%";

            // 4. Typography
            PopulateFonts();
            UiFontSizeBox.Text = $"{(theme.FontSize >= 7 ? theme.FontSize : 10)}";
            LogFontSizeBox.Text = $"{(theme.LogFontSize >= 7 ? theme.LogFontSize : 13)}";
            CornerSlider.Value = theme.CornerRadius;
            CornerLabel.Text = $"{theme.CornerRadius}px";
            UpdateLivePreview();

            // 5. Accent Fade
            AccentFadeCheckBox.IsChecked = theme.AccentFade;
            BoxAccentColor2.Text = theme.AccentColor2 ?? "#00E5A0";
            UpdateSingleSwatch(SwatchAccentColor2, BoxAccentColor2.Text);
            UpdateGradientPreview();

            // 6. Window & HUD
            TitlebarHiddenCheckBox.IsChecked = theme.TitlebarHidden;
            FxOverlayEnabledCheckBox.IsChecked = theme.FxOverlayEnabled;
            CardTransparencyCheckBox.IsChecked = theme.CardTransparency;
            CardOpacitySlider.Value = theme.BgCardOpacity;
            CardOpacityLabel.Text = $"{theme.BgCardOpacity:0.00}";

            LifetimeSlider.Value = theme.OcrOverlayLifetime;
            LifetimeLabel.Text = theme.OcrOverlayLifetime == 0 ? "∞ (Never)" : $"{theme.OcrOverlayLifetime}s";
            OcrShowCopyCloseCheckBox.IsChecked = theme.OcrShowCopyClose;
            ShowResponseTimeCheckBox.IsChecked = _configService.Config.ShowResponseTime;

            if (theme.SidebarPosition == "right")
                SidebarRightRadio.IsChecked = true;
            else
                SidebarLeftRadio.IsChecked = true;

            // 7. Hotkeys
            TranslateHotkeyLabel.Text = _configService.Config.TranslateHotkey.ToUpperInvariant();
            AutoTranslateHotkeyLabel.Text = _configService.Config.AutoTranslateHotkey.ToUpperInvariant();
            MangaStudioHotkeyLabel.Text = _configService.Config.MangaStudioHotkey.ToUpperInvariant();
            ToggleOverlayHotkeyLabel.Text = _configService.Config.ToggleOverlayHotkey.ToUpperInvariant();
            CopyTranslationHotkeyLabel.Text = _configService.Config.CopyTranslationHotkey.ToUpperInvariant();
            MarkKeyLabel.Text = _configService.Config.MarkKey.ToUpperInvariant();
        }

        private void ReloadPresetsList()
        {
            var presets = new List<string>(BuiltinPresets);
            if (_configService.Config.CustomPresets != null)
            {
                foreach (var cp in _configService.Config.CustomPresets.Keys)
                {
                    if (!presets.Contains(cp)) presets.Add(cp);
                }
            }

            PresetComboBox.ItemsSource = presets;
            string sel = _configService.Config.Theme.BackgroundPreset ?? "Deep Space";
            PresetComboBox.SelectedItem = presets.Contains(sel) ? sel : presets.FirstOrDefault();
        }

        private void PopulateFonts()
        {
            var sysFonts = Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(f => f).ToList();
            var allFonts = new List<string>(DefaultUiFonts);
            foreach (var sf in sysFonts)
            {
                if (!allFonts.Contains(sf)) allFonts.Add(sf);
            }
            UiFontFamilyCombo.ItemsSource = allFonts;
            string curFont = _configService.Config.Theme.FontFamily ?? "Segoe UI";
            UiFontFamilyCombo.SelectedItem = allFonts.Contains(curFont) ? curFont : allFonts.FirstOrDefault();

            var monoFonts = new List<string>(DefaultMonoFonts);
            foreach (var sf in sysFonts)
            {
                if (!monoFonts.Contains(sf)) monoFonts.Add(sf);
            }
            LogFontFamilyCombo.ItemsSource = monoFonts;
            string curLog = _configService.Config.Theme.LogFontFamily ?? "Cascadia Code";
            LogFontFamilyCombo.SelectedItem = monoFonts.Contains(curLog) ? curLog : monoFonts.FirstOrDefault();
        }

        private void SetColorField(string key, string hex)
        {
            if (_colorControls.TryGetValue(key, out var pair))
            {
                pair.box.Text = hex;
                UpdateSingleSwatch(pair.swatch, hex);
            }
        }

        private void UpdateSingleSwatch(Border swatch, string hex)
        {
            try
            {
                swatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex.Trim()));
            }
            catch { }
        }

        // ===================== TAB SWITCHING =====================
        private void OnTabColorsClicked(object sender, RoutedEventArgs e) => SwitchTab(PanelColors, TabColorsBtn);
        private void OnTabBackgroundClicked(object sender, RoutedEventArgs e) => SwitchTab(PanelBackground, TabBackgroundBtn);
        private void OnTabAnimationClicked(object sender, RoutedEventArgs e) => SwitchTab(PanelAnimation, TabAnimationBtn);
        private void OnTabFontsClicked(object sender, RoutedEventArgs e) => SwitchTab(PanelFonts, TabFontsBtn);
        private void OnTabAccentFadeClicked(object sender, RoutedEventArgs e) => SwitchTab(PanelAccentFade, TabAccentFadeBtn);
        private void OnTabWindowClicked(object sender, RoutedEventArgs e) => SwitchTab(PanelWindow, TabWindowBtn);
        private void OnTabHotkeysClicked(object sender, RoutedEventArgs e) => SwitchTab(PanelHotkeys, TabHotkeysBtn);

        private void SwitchTab(ScrollViewer activePanel, Button activeBtn)
        {
            PanelColors.Visibility = Visibility.Collapsed;
            PanelBackground.Visibility = Visibility.Collapsed;
            PanelAnimation.Visibility = Visibility.Collapsed;
            PanelFonts.Visibility = Visibility.Collapsed;
            PanelAccentFade.Visibility = Visibility.Collapsed;
            PanelWindow.Visibility = Visibility.Collapsed;
            PanelHotkeys.Visibility = Visibility.Collapsed;

            var idleBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1A1A2E"));
            var idleFg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8888AA"));

            TabColorsBtn.Background = idleBg; TabColorsBtn.Foreground = idleFg;
            TabBackgroundBtn.Background = idleBg; TabBackgroundBtn.Foreground = idleFg;
            TabAnimationBtn.Background = idleBg; TabAnimationBtn.Foreground = idleFg;
            TabFontsBtn.Background = idleBg; TabFontsBtn.Foreground = idleFg;
            TabAccentFadeBtn.Background = idleBg; TabAccentFadeBtn.Foreground = idleFg;
            TabWindowBtn.Background = idleBg; TabWindowBtn.Foreground = idleFg;
            TabHotkeysBtn.Background = idleBg; TabHotkeysBtn.Foreground = idleFg;

            activePanel.Visibility = Visibility.Visible;
            activeBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6C63FF"));
            activeBtn.Foreground = Brushes.White;
        }

        // ===================== TAB 1: COLORS =====================
        private void OnPickColorClicked(object sender, MouseButtonEventArgs e)
        {
            if (sender is Border border && border.Tag is string key && _colorControls.TryGetValue(key, out var pair))
            {
                var dlg = new ColorPickerDialog(pair.box.Text.Trim()) { Owner = this };
                if (dlg.ShowDialog() == true)
                {
                    pair.box.Text = dlg.SelectedHex;
                    UpdateSingleSwatch(pair.swatch, dlg.SelectedHex);
                    UpdateGradientPreview();
                }
            }
        }

        private void OnColorHexChanged(object sender, TextChangedEventArgs e)
        {
            if (!_isInitialized) return;
            if (sender is TextBox tb && tb.Tag is string key && _colorControls.TryGetValue(key, out var pair))
            {
                UpdateSingleSwatch(pair.swatch, tb.Text.Trim());
                if (key == "accent") UpdateGradientPreview();
            }
        }

        private void OnApplyColorsClicked(object sender, RoutedEventArgs e)
        {
            var theme = _configService.Config.Theme;
            theme.Bg = BoxBg.Text.Trim();
            theme.Bg2 = BoxBg2.Text.Trim();
            theme.Bg3 = BoxBg3.Text.Trim();
            theme.Accent = BoxAccent.Text.Trim();
            theme.Accent2 = BoxAccent2.Text.Trim();
            theme.InputBg = BoxInputBg.Text.Trim();
            theme.Fg = BoxFg.Text.Trim();
            theme.Fg2 = BoxFg2.Text.Trim();
            theme.Green = BoxGreen.Text.Trim();
            theme.Red = BoxRed.Text.Trim();
            theme.Yellow = BoxYellow.Text.Trim();
            theme.Blue = BoxBlue.Text.Trim();

            _configService.SaveConfig();
            _onThemeUpdated?.Invoke();
        }

        private void OnResetColorsClicked(object sender, RoutedEventArgs e)
        {
            SetColorField("bg", "#0F0F1A");
            SetColorField("bg2", "#1A1A2E");
            SetColorField("bg3", "#16213E");
            SetColorField("accent", "#6C63FF");
            SetColorField("accent2", "#5A52E0");
            SetColorField("input_bg", "#0A0A14");
            SetColorField("fg", "#E8E8F0");
            SetColorField("fg2", "#8888AA");
            SetColorField("green", "#00E5A0");
            SetColorField("red", "#FF5F6D");
            SetColorField("yellow", "#FFD166");
            SetColorField("blue", "#5BC0EB");

            OnApplyColorsClicked(sender, e);
        }

        // ===================== TAB 2: BACKGROUND =====================
        private void OnPresetChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitialized) return;
            if (PresetComboBox.SelectedItem is string preset)
            {
                _configService.Config.Theme.BackgroundPreset = preset;
                if (AutoAdaptThemeColorsCheckBox.IsChecked == true)
                {
                    string lookupKey = preset;
                    if (_configService.Config.CustomPresets.TryGetValue(preset, out var cDef) && cDef.TryGetValue("type", out var tObj) && tObj != null)
                    {
                        lookupKey = tObj.ToString() ?? preset;
                    }
                    ThemePaletteHelper.ApplyPresetPalette(_configService.Config.Theme, lookupKey);
                    LoadColorSettingsIntoUi();
                }
                _configService.SaveConfig();
                _onThemeUpdated?.Invoke();
            }
        }

        private void OnAddCustomStyleClicked(object sender, RoutedEventArgs e)
        {
            var dlg = new AddCustomStyleDialog { Owner = this };
            if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.StyleName))
            {
                _configService.Config.CustomPresets[dlg.StyleName] = dlg.CreatedStyle;
                _configService.Config.Theme.BackgroundPreset = dlg.StyleName;
                _configService.SaveConfig();
                ReloadPresetsList();
                PresetComboBox.SelectedItem = dlg.StyleName;
                _onThemeUpdated?.Invoke();
            }
        }

        private void OnDeleteStyleClicked(object sender, RoutedEventArgs e)
        {
            if (PresetComboBox.SelectedItem is string preset)
            {
                if (BuiltinPresets.Contains(preset))
                {
                    MessageBox.Show("Built-in background styles cannot be deleted — only custom styles you created can be removed.", "Notice", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                if (_configService.Config.CustomPresets.Remove(preset))
                {
                    _configService.Config.Theme.BackgroundPreset = "Deep Space";
                    _configService.SaveConfig();
                    ReloadPresetsList();
                    _onThemeUpdated?.Invoke();
                }
            }
        }

        private void OnPickCustomBgStart(object sender, MouseButtonEventArgs e)
        {
            var dlg = new ColorPickerDialog(BoxCustomBgStart.Text.Trim()) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                BoxCustomBgStart.Text = dlg.SelectedHex;
                UpdateSingleSwatch(SwatchCustomBgStart, dlg.SelectedHex);
            }
        }

        private void OnPickCustomBgEnd(object sender, MouseButtonEventArgs e)
        {
            var dlg = new ColorPickerDialog(BoxCustomBgEnd.Text.Trim()) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                BoxCustomBgEnd.Text = dlg.SelectedHex;
                UpdateSingleSwatch(SwatchCustomBgEnd, dlg.SelectedHex);
            }
        }

        private void OnCustomBgStartChanged(object sender, TextChangedEventArgs e) => UpdateSingleSwatch(SwatchCustomBgStart, BoxCustomBgStart.Text);
        private void OnCustomBgEndChanged(object sender, TextChangedEventArgs e) => UpdateSingleSwatch(SwatchCustomBgEnd, BoxCustomBgEnd.Text);

        private void OnBrowseImageClicked(object sender, RoutedEventArgs e)
        {
            var ofd = new OpenFileDialog
            {
                Title = "Select Background Image",
                Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|All Files (*.*)|*.*"
            };

            if (ofd.ShowDialog() == true)
            {
                BgImagePathBox.Text = ofd.FileName;
            }
        }

        private void OnClearImageClicked(object sender, RoutedEventArgs e)
        {
            BgImagePathBox.Text = "";
        }

        private void OnApplyBackgroundClicked(object sender, RoutedEventArgs e)
        {
            var theme = _configService.Config.Theme;
            theme.BackgroundPreset = PresetComboBox.SelectedItem as string ?? "Deep Space";
            theme.AutoAdaptThemeColors = AutoAdaptThemeColorsCheckBox.IsChecked == true;
            theme.CustomBgEnabled = CustomBgEnabledCheckBox.IsChecked == true;
            theme.CustomBgGradient = CustomBgGradientCheckBox.IsChecked == true;
            theme.CustomBgStart = BoxCustomBgStart.Text.Trim();
            theme.CustomBgEnd = BoxCustomBgEnd.Text.Trim();
            theme.BgImagePath = BgImagePathBox.Text.Trim();

            _configService.SaveConfig();
            _onThemeUpdated?.Invoke();
        }

        // ===================== TAB 3: ANIMATION =====================
        private void OnSpeedChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized) return;
            if (SpeedLabel != null)
            {
                SpeedLabel.Text = $"{e.NewValue:0.1}x";
                _configService.Config.Theme.BgAnimSpeed = e.NewValue;
            }
        }

        private void OnParticleChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized) return;
            if (ParticleLabel != null)
            {
                ParticleLabel.Text = $"{(int)e.NewValue}";
                _configService.Config.Theme.BgParticleCount = (int)e.NewValue;
            }
        }

        private void OnOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized) return;
            if (OpacityLabel != null)
            {
                OpacityLabel.Text = $"{(int)(e.NewValue * 100)}%";
                _configService.Config.Theme.BgParticleOpacity = e.NewValue;
            }
        }

        private void OnApplyAnimationClicked(object sender, RoutedEventArgs e)
        {
            _configService.Config.Theme.BgAnimSpeed = SpeedSlider.Value;
            _configService.Config.Theme.BgParticleCount = (int)ParticleSlider.Value;
            _configService.Config.Theme.BgParticleOpacity = OpacitySlider.Value;

            _configService.SaveConfig();
            _onThemeUpdated?.Invoke();
        }

        private void OnResetAnimationClicked(object sender, RoutedEventArgs e)
        {
            SpeedSlider.Value = 1.0;
            ParticleSlider.Value = 40;
            OpacitySlider.Value = 0.85;
            OnApplyAnimationClicked(sender, e);
        }

        // ===================== TAB 4: TYPOGRAPHY =====================
        private void OnFontSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitialized) return;
            UpdateLivePreview();
        }

        private void OnFontSizeTextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_isInitialized) return;
            UpdateLivePreview();
        }

        private void OnLogFontSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitialized) return;
            UpdateLivePreview();
        }

        private void OnLogFontSizeTextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_isInitialized) return;
            UpdateLivePreview();
        }

        private void OnCornerChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized) return;
            if (CornerLabel != null)
            {
                CornerLabel.Text = $"{(int)e.NewValue}px";
                _configService.Config.Theme.CornerRadius = (int)e.NewValue;
            }
        }

        private void UpdateLivePreview()
        {
            try
            {
                if (LivePreviewLabel != null && UiFontFamilyCombo != null && UiFontSizeBox != null)
                {
                    string family = UiFontFamilyCombo.SelectedItem as string ?? "Segoe UI";
                    if (int.TryParse(UiFontSizeBox.Text.Trim(), out int sz) && sz >= 7 && sz <= 36)
                    {
                        LivePreviewLabel.FontFamily = new FontFamily(family);
                        LivePreviewLabel.FontSize = sz + 2;
                    }
                }

                if (LogPreviewLabel != null && LogFontFamilyCombo != null && LogFontSizeBox != null)
                {
                    string logFamily = LogFontFamilyCombo.SelectedItem as string ?? "Cascadia Code";
                    if (int.TryParse(LogFontSizeBox.Text.Trim(), out int lsz) && lsz >= 7 && lsz <= 36)
                    {
                        LogPreviewLabel.FontFamily = new FontFamily(logFamily);
                        LogPreviewLabel.FontSize = lsz;
                    }
                }
            }
            catch { }
        }

        private void OnAddCustomFontClicked(object sender, RoutedEventArgs e)
        {
            string custom = CustomFontBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(custom) && custom != "e.g. Fira Code")
            {
                var list = UiFontFamilyCombo.ItemsSource as List<string> ?? new List<string>();
                if (!list.Contains(custom))
                {
                    list.Insert(0, custom);
                    UiFontFamilyCombo.ItemsSource = null;
                    UiFontFamilyCombo.ItemsSource = list;
                    UiFontFamilyCombo.SelectedItem = custom;
                }

                var monoList = LogFontFamilyCombo.ItemsSource as List<string> ?? new List<string>();
                if (!monoList.Contains(custom))
                {
                    monoList.Insert(0, custom);
                    LogFontFamilyCombo.ItemsSource = null;
                    LogFontFamilyCombo.ItemsSource = monoList;
                }
            }
        }

        private void OnApplyFontsClicked(object sender, RoutedEventArgs e)
        {
            var theme = _configService.Config.Theme;
            theme.FontFamily = UiFontFamilyCombo.SelectedItem as string ?? "Segoe UI";
            if (int.TryParse(UiFontSizeBox.Text.Trim(), out int sz) && sz >= 7 && sz <= 36) theme.FontSize = sz;

            theme.LogFontFamily = LogFontFamilyCombo.SelectedItem as string ?? "Cascadia Code";
            if (int.TryParse(LogFontSizeBox.Text.Trim(), out int lsz) && lsz >= 7 && lsz <= 36) theme.LogFontSize = lsz;

            theme.CornerRadius = (int)CornerSlider.Value;

            _configService.SaveConfig();
            _onThemeUpdated?.Invoke();
        }

        private void OnResetFontsClicked(object sender, RoutedEventArgs e)
        {
            UiFontFamilyCombo.SelectedItem = "Segoe UI";
            UiFontSizeBox.Text = "10";
            LogFontFamilyCombo.SelectedItem = "Cascadia Code";
            LogFontSizeBox.Text = "13";
            CornerSlider.Value = 12;
            OnApplyFontsClicked(sender, e);
        }

        // ===================== TAB 5: ACCENT FADE =====================
        private void OnAccentFadeToggled(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized) return;
            UpdateGradientPreview();
        }

        private void OnPickAccent2Color(object sender, MouseButtonEventArgs e)
        {
            var dlg = new ColorPickerDialog(BoxAccentColor2.Text.Trim()) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                BoxAccentColor2.Text = dlg.SelectedHex;
                UpdateSingleSwatch(SwatchAccentColor2, dlg.SelectedHex);
                UpdateGradientPreview();
            }
        }

        private void OnAccent2TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_isInitialized) return;
            UpdateSingleSwatch(SwatchAccentColor2, BoxAccentColor2.Text);
            UpdateGradientPreview();
        }

        private void UpdateGradientPreview()
        {
            if (GradStop1 == null || GradStop2 == null) return;
            try
            {
                var c1 = (Color)ColorConverter.ConvertFromString(BoxAccent.Text.Trim());
                GradStop1.Color = c1;

                if (AccentFadeCheckBox.IsChecked == true)
                {
                    var c2 = (Color)ColorConverter.ConvertFromString(BoxAccentColor2.Text.Trim());
                    GradStop2.Color = c2;
                }
                else
                {
                    GradStop2.Color = c1;
                }
            }
            catch { }
        }

        private void OnApplyFadeClicked(object sender, RoutedEventArgs e)
        {
            var theme = _configService.Config.Theme;
            theme.AccentFade = AccentFadeCheckBox.IsChecked == true;
            theme.AccentColor2 = BoxAccentColor2.Text.Trim();

            _configService.SaveConfig();
            _onThemeUpdated?.Invoke();
        }

        private void OnResetFadeClicked(object sender, RoutedEventArgs e)
        {
            AccentFadeCheckBox.IsChecked = true;
            BoxAccentColor2.Text = "#00E5A0";
            UpdateSingleSwatch(SwatchAccentColor2, "#00E5A0");
            OnApplyFadeClicked(sender, e);
        }

        // ===================== TAB 6: WINDOW & HUD =====================
        private void OnCardOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized) return;
            if (CardOpacityLabel != null)
            {
                CardOpacityLabel.Text = $"{e.NewValue:0.00}";
                _configService.Config.Theme.BgCardOpacity = e.NewValue;
            }
        }

        private void OnLifetimeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized) return;
            int val = (int)e.NewValue;
            if (LifetimeLabel != null)
            {
                LifetimeLabel.Text = val == 0 ? "∞ (Never)" : $"{val}s";
                _configService.Config.Theme.OcrOverlayLifetime = val;
            }
        }

        private void OnCenterWindowClicked(object sender, RoutedEventArgs e)
        {
            if (Owner != null)
            {
                Owner.Left = (SystemParameters.PrimaryScreenWidth - Owner.ActualWidth) / 2;
                Owner.Top = (SystemParameters.PrimaryScreenHeight - Owner.ActualHeight) / 2;
            }
        }

        private void OnResetSizeClicked(object sender, RoutedEventArgs e)
        {
            if (Owner != null)
            {
                Owner.Width = 1080;
                Owner.Height = 720;
            }
        }

        private void OnApplyWindowClicked(object sender, RoutedEventArgs e)
        {
            var theme = _configService.Config.Theme;
            theme.TitlebarHidden = TitlebarHiddenCheckBox.IsChecked == true;
            theme.FxOverlayEnabled = FxOverlayEnabledCheckBox.IsChecked == true;
            theme.CardTransparency = CardTransparencyCheckBox.IsChecked == true;
            theme.BgCardOpacity = CardOpacitySlider.Value;
            theme.OcrOverlayLifetime = (int)LifetimeSlider.Value;
            theme.OcrShowCopyClose = OcrShowCopyCloseCheckBox.IsChecked == true;
            _configService.Config.ShowResponseTime = ShowResponseTimeCheckBox.IsChecked == true;
            theme.SidebarPosition = SidebarRightRadio.IsChecked == true ? "right" : "left";

            _configService.SaveConfig();
            _onThemeUpdated?.Invoke();
        }

        // ===================== TAB 7: HOTKEYS =====================
        private void OnChangeTranslateHotkeyClicked(object sender, RoutedEventArgs e)
        {
            var dlg = new HotkeyRecorderDialog(_configService.Config.TranslateHotkey) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                _configService.Config.TranslateHotkey = dlg.RecordedHotkey;
                TranslateHotkeyLabel.Text = dlg.RecordedHotkey.ToUpperInvariant();
            }
        }

        private void OnChangeAutoTranslateHotkeyClicked(object sender, RoutedEventArgs e)
        {
            var dlg = new HotkeyRecorderDialog(_configService.Config.AutoTranslateHotkey) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                _configService.Config.AutoTranslateHotkey = dlg.RecordedHotkey;
                AutoTranslateHotkeyLabel.Text = dlg.RecordedHotkey.ToUpperInvariant();
            }
        }

        private void OnChangeMangaStudioHotkeyClicked(object sender, RoutedEventArgs e)
        {
            var dlg = new HotkeyRecorderDialog(_configService.Config.MangaStudioHotkey) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                _configService.Config.MangaStudioHotkey = dlg.RecordedHotkey;
                MangaStudioHotkeyLabel.Text = dlg.RecordedHotkey.ToUpperInvariant();
            }
        }

        private void OnChangeToggleOverlayHotkeyClicked(object sender, RoutedEventArgs e)
        {
            var dlg = new HotkeyRecorderDialog(_configService.Config.ToggleOverlayHotkey) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                _configService.Config.ToggleOverlayHotkey = dlg.RecordedHotkey;
                ToggleOverlayHotkeyLabel.Text = dlg.RecordedHotkey.ToUpperInvariant();
            }
        }

        private void OnChangeCopyTranslationHotkeyClicked(object sender, RoutedEventArgs e)
        {
            var dlg = new HotkeyRecorderDialog(_configService.Config.CopyTranslationHotkey) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                _configService.Config.CopyTranslationHotkey = dlg.RecordedHotkey;
                CopyTranslationHotkeyLabel.Text = dlg.RecordedHotkey.ToUpperInvariant();
            }
        }

        private void OnChangeMarkKeyClicked(object sender, RoutedEventArgs e)
        {
            var dlg = new HotkeyRecorderDialog(_configService.Config.MarkKey) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                _configService.Config.MarkKey = dlg.RecordedHotkey;
                MarkKeyLabel.Text = dlg.RecordedHotkey.ToUpperInvariant();
            }
        }

        private void OnResetHotkeysClicked(object sender, RoutedEventArgs e)
        {
            _configService.Config.TranslateHotkey = "Ctrl+Shift+S";
            _configService.Config.AutoTranslateHotkey = "Ctrl+Shift+A";
            _configService.Config.MangaStudioHotkey = "Ctrl+Shift+M";
            _configService.Config.ToggleOverlayHotkey = "Ctrl+Shift+H";
            _configService.Config.CopyTranslationHotkey = "Ctrl+Shift+C";
            _configService.Config.MarkKey = "o";

            TranslateHotkeyLabel.Text = "CTRL+SHIFT+S";
            AutoTranslateHotkeyLabel.Text = "CTRL+SHIFT+A";
            MangaStudioHotkeyLabel.Text = "CTRL+SHIFT+M";
            ToggleOverlayHotkeyLabel.Text = "CTRL+SHIFT+H";
            CopyTranslationHotkeyLabel.Text = "CTRL+SHIFT+C";
            MarkKeyLabel.Text = "O";

            _configService.SaveConfig();
            _onThemeUpdated?.Invoke();
        }

        private void OnApplyHotkeysClicked(object sender, RoutedEventArgs e)
        {
            _configService.SaveConfig();
            _onThemeUpdated?.Invoke();
        }

        // ===================== FOOTER SAVE =====================
        private void OnSaveClicked(object sender, RoutedEventArgs e)
        {
            OnApplyColorsClicked(sender, e);
            OnApplyBackgroundClicked(sender, e);
            OnApplyAnimationClicked(sender, e);
            OnApplyFontsClicked(sender, e);
            OnApplyFadeClicked(sender, e);
            OnApplyWindowClicked(sender, e);
            OnApplyHotkeysClicked(sender, e);

            DialogResult = true;
            Close();
        }
    }
}
