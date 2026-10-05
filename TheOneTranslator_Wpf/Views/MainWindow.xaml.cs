using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using TheOneTranslator.Core;
using TheOneTranslator.Models;
using TheOneTranslator.Services;
using TheOneTranslator.Views.Dialogs;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Brushes = System.Windows.Media.Brushes;

namespace TheOneTranslator.Views
{
    public partial class MainWindow : Window
    {
        private readonly ConfigService _configService;
        private readonly ContextManager _contextManager;
        private readonly AiService _aiService;
        private readonly OcrService _ocrService;
        private readonly AutoTranslateService _autoTranslateService;
        private readonly ImageLensService _imageLensService;
        private ImageLensWindow? _imageLensWindow;
        private AutoTranslateOverlayWindow? _autoTranslateOverlayWindow;
        private HotkeyService? _hotkeyService;

        private string _lastTranslation = "";
        private bool _isKeyVisible = false;
        private bool _isSnipping = false;
        private string _currentMode = "translate"; // "translate" | "chat"

        private CancellationTokenSource? _activeTranslationCts;
        private bool _userRequestedCancel = false;

        public MainWindow()
        {
            InitializeComponent();

            _configService = new ConfigService();
            _ = new LocalizationService(_configService);
            LocalizationService.Instance.LanguageChanged += ApplyLocalization;

            _contextManager = new ContextManager(_configService);
            _aiService = new AiService(_configService, _contextManager);
            _ocrService = new OcrService();
            _imageLensService = new ImageLensService(_aiService, _ocrService, _configService);
            _autoTranslateService = new AutoTranslateService(_aiService, _ocrService, _configService, _imageLensService);
            _autoTranslateService.TranslationCompleted += OnAutoTranslateCompleted;
            _autoTranslateService.StatusChanged += OnAutoTranslateServiceStatusChanged;
            _autoTranslateService.Stopped += OnAutoTranslateServiceStopped;

            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
        }

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            var helper = new WindowInteropHelper(this);
            NativeMethods.EnableDarkMode(helper.Handle);

            // Setup global hotkeys
            _hotkeyService = new HotkeyService(helper.Handle);
            ApplyHotkeys();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            ApplyTheme();
            LoadUiFromConfig();
            ApplyLocalization();
            ApplyMode(_currentMode);

            if (LocalizationService.Instance.IsThai)
            {
                LogSystem("The One Translator v.5 (.NET 10 WPF Edition) พร้อมใช้งาน");
                LogSystem($"กดปุ่ม [{_configService.Config.TranslateHotkey.ToUpperInvariant()}] เพื่อครอบภาพและแปลส่วนใดก็ได้บนหน้าจอ");
            }
            else
            {
                LogSystem("The One Translator v.5 (.NET 10 WPF Edition) Ready.");
                LogSystem($"Press [{_configService.Config.TranslateHotkey.ToUpperInvariant()}] to snip and translate anywhere on screen.");
            }


            if (App.InitialImageFiles.Count > 0)
            {
                var filesToOpen = App.InitialImageFiles.ToList();
                App.InitialImageFiles.Clear();
                Dispatcher.InvokeAsync(() =>
                {
                    OpenImageLensStudio(filesToOpen);
                }, System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        private void ApplyTheme()
        {
            var theme = _configService.Config.Theme;

            // Auto-adapt color scheme to background preset if enabled
            if (theme.AutoAdaptThemeColors && !string.IsNullOrWhiteSpace(theme.BackgroundPreset))
            {
                string lookupKey = theme.BackgroundPreset;
                if (_configService.Config.CustomPresets.TryGetValue(theme.BackgroundPreset, out var cDef) && cDef.TryGetValue("type", out var tObj) && tObj != null)
                {
                    lookupKey = tObj.ToString() ?? theme.BackgroundPreset;
                }
                ThemePaletteHelper.ApplyPresetPalette(theme, lookupKey);
            }

            BgCanvas.UpdateTheme(theme, _configService.Config.CustomPresets);
            UpdateSidebarPosition();

            // 1. Dynamic Font Family & Size
            if (!string.IsNullOrWhiteSpace(theme.FontFamily))
            {
                try { FontFamily = new System.Windows.Media.FontFamily(theme.FontFamily); } catch { }
            }
            if (theme.FontSize >= 7 && theme.FontSize <= 24)
            {
                FontSize = theme.FontSize;
            }
            UpdateLogStreamFonts();

            // 2. Corner Radius
            int cr = Math.Clamp(theme.CornerRadius, 0, 28);
            SidebarBorder.CornerRadius = new CornerRadius(cr);
            ContentBorder.CornerRadius = new CornerRadius(cr);

            // 3. Header Accent Fade / Gradient
            string accentHex = theme.Accent ?? "#6C63FF";
            string accent2Hex = theme.AccentColor2 ?? "#00E5A0";
            try
            {
                var c1 = (Color)ColorConverter.ConvertFromString(accentHex);
                if (theme.AccentFade)
                {
                    var c2 = (Color)ColorConverter.ConvertFromString(accent2Hex);
                    TitlebarBorder.Background = new LinearGradientBrush(c1, c2, new System.Windows.Point(0, 0), new System.Windows.Point(1, 0));
                }
                else
                {
                    TitlebarBorder.Background = new SolidColorBrush(c1);
                }

                // Update Snip button to match the theme accent
                if (HotkeyDisplayBtn != null)
                {
                    HotkeyDisplayBtn.Background = new SolidColorBrush(c1);
                }
            }
            catch { }

            // 4. Card Transparency & Opacity
            string bg2Hex = theme.Bg2 ?? "#1A1A2E";
            try
            {
                var cBg2 = (Color)ColorConverter.ConvertFromString(bg2Hex);
                if (theme.CardTransparency)
                {
                    byte alpha = (byte)(Math.Clamp(theme.BgCardOpacity, 0.05, 1.0) * 255);
                    SidebarBorder.Background = new SolidColorBrush(Color.FromArgb(alpha, cBg2.R, cBg2.G, cBg2.B));
                    ContentBorder.Background = new SolidColorBrush(Color.FromArgb(alpha, cBg2.R, cBg2.G, cBg2.B));
                }
                else
                {
                    SidebarBorder.Background = new SolidColorBrush(cBg2);
                    ContentBorder.Background = new SolidColorBrush(cBg2);
                }
            }
            catch { }
        }

        private void UpdateSidebarPosition()
        {
            bool isRight = _configService.Config.Theme.SidebarPosition == "right";
            if (isRight)
            {
                Grid.SetColumn(SidebarBorder, 2);
                Grid.SetColumn(ContentBorder, 0);
            }
            else
            {
                Grid.SetColumn(SidebarBorder, 0);
                Grid.SetColumn(ContentBorder, 2);
            }
        }

        private void LoadUiFromConfig()
        {
            // Load providers
            var providerNames = new List<string>(_configService.Config.Providers.Keys);
            foreach (var cp in _configService.Config.CustomProviders.Keys)
            {
                if (!providerNames.Contains(cp)) providerNames.Add(cp);
            }
            ProviderComboBox.ItemsSource = providerNames;
            string savedProv = _configService.Config.SelectedProvider;
            if (!string.IsNullOrEmpty(savedProv) && providerNames.Contains(savedProv))
            {
                ProviderComboBox.SelectedItem = savedProv;
            }
            else
            {
                ProviderComboBox.SelectedItem = providerNames.FirstOrDefault();
            }

            // Load languages
            var allLangs = _configService.GetAllLanguages().Keys.ToList();
            LanguageComboBox.ItemsSource = allLangs;
            string lastLang = _configService.Config.Theme.LastLanguage ?? "English";
            LanguageComboBox.SelectedItem = allLangs.Contains(lastLang) ? lastLang : allLangs.FirstOrDefault();

            // Load prompts
            PromptComboBox.ItemsSource = _configService.Config.CustomPrompts.Keys.ToList();
            PromptComboBox.SelectedItem = _configService.Config.SelectedPromptName;

            // Load timeout
            int timeout = Math.Clamp(_configService.Config.TranslationTimeoutSeconds, 3, 200);
            TimeoutSlider.Value = timeout;
            TimeoutValueLabel.Text = $"{timeout}s";

            // Load Auto-Translate Interval
            double interval = Math.Clamp(_configService.Config.AutoTranslateIntervalSeconds, 0.5, 5.0);
            AutoTranslateIntervalSlider.Value = interval;
            AutoTranslateIntervalLabel.Text = $"{interval:0.0}s";

            // Load Overlay Button Size
            string btnSize = _configService.Config.OverlayButtonSize ?? "Normal";
            OverlayButtonSizeLabel.Text = btnSize;
            int selIdx = btnSize switch
            {
                "Large" => 1,
                "Extra Large" => 2,
                _ => 0
            };
            OverlayButtonSizeComboBox.SelectedIndex = selIdx;

            // Load AI Vision toggle state
            UpdateAiVisionButtonUi(_configService.Config.EnableAiVision);

            // Load Show Response Time setting
            if (ShowResponseTimeCheckBox != null)
            {
                ShowResponseTimeCheckBox.IsChecked = _configService.Config.ShowResponseTime;
            }

            // Load Glossaries
            RefreshGlossaryUi();

            // Load Simple vs Pro Mode state
            UpdateSimpleProModeUi(_configService.Config.SimpleMode);
            UpdateQuickAiSetupCardState();
            UpdateSimpleEngineStatusText();

            HotkeyHintText.Text = $"Shortcut: {_configService.Config.TranslateHotkey.ToUpperInvariant()}";
            ActiveSessionLabel.Text = _configService.SessionsData.CurrentSession;
            SessionMemoryBox.Text = _contextManager.GetSessionSummary();
        }

        private void ApplyHotkeys()
        {
            _hotkeyService?.UnregisterAll();

            // 1. Snip Translate Hotkey
            string hkTranslate = _configService.Config.TranslateHotkey;
            int idTranslate = _hotkeyService?.Register(hkTranslate, () => Dispatcher.Invoke(async () => await StartSnipFlowAsync())) ?? 0;

            if (idTranslate > 0)
            {
                HotkeyHintText.Text = $"Shortcut: {hkTranslate.ToUpperInvariant()} (Active)";
            }
            else
            {
                HotkeyHintText.Text = $"Shortcut: {hkTranslate.ToUpperInvariant()} (Registration failed - in use)";
            }

            // 2. Auto-Translate Hotkey
            string hkAuto = _configService.Config.AutoTranslateHotkey;
            if (!string.IsNullOrWhiteSpace(hkAuto))
            {
                _hotkeyService?.Register(hkAuto, () => Dispatcher.Invoke(async () => await ToggleAutoTranslateAsync()));
            }

            // 3. Manga / Comic Studio Hotkey
            string hkStudio = _configService.Config.MangaStudioHotkey;
            if (!string.IsNullOrWhiteSpace(hkStudio))
            {
                _hotkeyService?.Register(hkStudio, () => Dispatcher.Invoke(() => OpenImageLensStudio()));
            }

            // 4. Toggle Overlay Hotkey
            string hkOverlay = _configService.Config.ToggleOverlayHotkey;
            if (!string.IsNullOrWhiteSpace(hkOverlay))
            {
                _hotkeyService?.Register(hkOverlay, () => Dispatcher.Invoke(() => ToggleOverlayVisibility()));
            }

            // 5. Copy Translation Hotkey
            string hkCopy = _configService.Config.CopyTranslationHotkey;
            if (!string.IsNullOrWhiteSpace(hkCopy))
            {
                _hotkeyService?.Register(hkCopy, () => Dispatcher.Invoke(() => CopyLastTranslationToClipboard()));
            }

            // Update ToolTip with all active hotkeys
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("Active Shortcuts:");
            sb.AppendLine($"• Snip Translate: {hkTranslate.ToUpperInvariant()}");
            if (!string.IsNullOrWhiteSpace(hkAuto)) sb.AppendLine($"• Auto-Translate: {hkAuto.ToUpperInvariant()}");
            if (!string.IsNullOrWhiteSpace(hkStudio)) sb.AppendLine($"• Manga Studio: {hkStudio.ToUpperInvariant()}");
            if (!string.IsNullOrWhiteSpace(hkOverlay)) sb.AppendLine($"• Toggle Overlay: {hkOverlay.ToUpperInvariant()}");
            if (!string.IsNullOrWhiteSpace(hkCopy)) sb.AppendLine($"• Copy Translation: {hkCopy.ToUpperInvariant()}");
            HotkeyHintText.ToolTip = sb.ToString().TrimEnd();
        }

        private void OnProviderChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ProviderComboBox.SelectedItem is not string pname) return;

            if (_configService.Config.SelectedProvider != pname)
            {
                _configService.Config.SelectedProvider = pname;
                _configService.SaveConfig();
            }

            string key = "";
            string selModel = "";
            List<string> models = new();

            if (_configService.Config.CustomProviders.TryGetValue(pname, out var cp))
            {
                key = cp.ApiKey;
                selModel = cp.SelectedModel;
                models = cp.Models;
            }
            else
            {
                if (_configService.Config.Providers.TryGetValue(pname, out var ps))
                {
                    key = ps.ApiKey;
                    selModel = ps.SelectedModel;
                }
                if (_configService.Config.ProviderModels.TryGetValue(pname, out var pmodels))
                {
                    models = pmodels;
                }
            }

            ApiKeyPasswordBox.Password = key;
            ApiKeyTextBox.Text = key;

            ModelComboBox.ItemsSource = models;
            ModelComboBox.SelectedItem = models.Contains(selModel) ? selModel : models.FirstOrDefault();

            UpdateSimpleEngineStatusText();
        }

        private void OnModelSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ProviderComboBox?.SelectedItem is not string pname) return;
            if (ModelComboBox?.SelectedItem is not string model || string.IsNullOrEmpty(model)) return;

            if (_configService.Config.CustomProviders.TryGetValue(pname, out var cp))
            {
                if (cp.SelectedModel != model)
                {
                    cp.SelectedModel = model;
                    _configService.SaveConfig();
                }
            }
            else if (_configService.Config.Providers.TryGetValue(pname, out var ps))
            {
                if (ps.SelectedModel != model)
                {
                    ps.SelectedModel = model;
                    _configService.SaveConfig();
                }
            }

            UpdateSimpleEngineStatusText();
        }

        private void OnToggleKeyVisibility(object sender, RoutedEventArgs e)
        {
            _isKeyVisible = !_isKeyVisible;
            if (_isKeyVisible)
            {
                ApiKeyTextBox.Text = ApiKeyPasswordBox.Password;
                ApiKeyPasswordBox.Visibility = Visibility.Collapsed;
                ApiKeyTextBox.Visibility = Visibility.Visible;
                ToggleKeyBtn.Content = "🔒";
            }
            else
            {
                ApiKeyPasswordBox.Password = ApiKeyTextBox.Text;
                ApiKeyTextBox.Visibility = Visibility.Collapsed;
                ApiKeyPasswordBox.Visibility = Visibility.Visible;
                ToggleKeyBtn.Content = "👁";
            }
        }

        private void OnSaveKeyClicked(object sender, RoutedEventArgs e)
        {
            if (ProviderComboBox.SelectedItem is not string pname) return;

            string key = _isKeyVisible ? ApiKeyTextBox.Text.Trim() : ApiKeyPasswordBox.Password.Trim();
            string model = ModelComboBox.SelectedItem as string ?? "";

            if (_configService.Config.CustomProviders.TryGetValue(pname, out var cp))
            {
                cp.ApiKey = key;
                cp.SelectedModel = model;
            }
            else
            {
                if (!_configService.Config.Providers.ContainsKey(pname))
                {
                    _configService.Config.Providers[pname] = new ProviderSettings();
                }
                _configService.Config.Providers[pname].ApiKey = key;
                _configService.Config.Providers[pname].SelectedModel = model;
            }

            _configService.SaveConfig();
            LogSuccess($"Saved credentials for {pname} ({model})");
            UpdateQuickAiSetupCardState();
            UpdateSimpleEngineStatusText();
        }

        private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LanguageComboBox.SelectedItem is string lang)
            {
                _configService.Config.Theme.LastLanguage = lang;
                _configService.SaveConfig();
                if (_autoTranslateService != null)
                {
                    _autoTranslateService.TargetLanguage = lang;
                }
            }
        }

        private void OnPromptChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PromptComboBox.SelectedItem is string prompt)
            {
                _configService.Config.SelectedPromptName = prompt;
                _configService.Config.UseCustomPrompt = true;
                _configService.SaveConfig();
            }
        }

        private void OnTimeoutSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TimeoutValueLabel == null) return;
            int val = (int)Math.Round(e.NewValue);
            TimeoutValueLabel.Text = $"{val}s";
            if (_configService?.Config != null)
            {
                _configService.Config.TranslationTimeoutSeconds = val;
                _configService.SaveConfig();
            }
        }

        private void OnCancelTranslationClicked(object sender, RoutedEventArgs e)
        {
            if (_activeTranslationCts != null && !_activeTranslationCts.IsCancellationRequested)
            {
                _userRequestedCancel = true;
                _activeTranslationCts.Cancel();
                SetStatus("CANCELLING...", "#FF5F6D");
            }
        }

        // ===================== SIMPLE / PRO MODE & QUICK SETUP =====================
        private void UpdateSimpleProModeUi(bool simpleMode)
        {
            if (ModeBadgeText == null || ToggleSimpleProBtn == null) return;
            bool isTh = LocalizationService.Instance.IsThai;

            if (simpleMode)
            {
                ModeBadgeText.Text = isTh ? "🟢 โหมดง่าย (SIMPLE)" : "🟢 SIMPLE MODE";
                ModeBadgeText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4ECCA3"));
                ToggleSimpleProBtn.Content = isTh ? "⚙ สลับเป็นโหมดโปร" : "⚙ Switch to Pro";
                if (ProProviderSettingsPanel != null) ProProviderSettingsPanel.Visibility = Visibility.Collapsed;
                if (SimpleEngineCard != null) SimpleEngineCard.Visibility = Visibility.Visible;
            }
            else
            {
                ModeBadgeText.Text = isTh ? "⚡ โหมดโปร (PRO)" : "⚡ PRO MODE";
                ModeBadgeText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF"));
                ToggleSimpleProBtn.Content = isTh ? "✨ สลับเป็นโหมดง่าย" : "✨ Switch to Simple";
                if (ProProviderSettingsPanel != null) ProProviderSettingsPanel.Visibility = Visibility.Visible;
                if (SimpleEngineCard != null) SimpleEngineCard.Visibility = Visibility.Collapsed;
            }
        }

        private void UpdateSimpleEngineStatusText()
        {
            if (SimpleEngineStatusText == null) return;
            bool isTh = LocalizationService.Instance.IsThai;

            string pname = ProviderComboBox?.SelectedItem as string ?? _configService.Config.SelectedProvider;
            string model = ModelComboBox?.SelectedItem as string ?? "";
            string key = _isKeyVisible ? ApiKeyTextBox?.Text?.Trim() ?? "" : ApiKeyPasswordBox?.Password?.Trim() ?? "";

            if (pname == "Free (No API Key)")
            {
                SimpleEngineStatusText.Text = isTh ? "⚡ เว็บแปลฟรีทันที (ไม่ต้องมีคีย์)" : "⚡ Instant Free Web (No Key Required)";
                SimpleEngineStatusText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4ECCA3"));
            }
            else if (!string.IsNullOrWhiteSpace(key) || pname.Contains("Ollama") || pname.Contains("Local"))
            {
                SimpleEngineStatusText.Text = $"🤖 {pname} ({model})";
                SimpleEngineStatusText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF"));
            }
            else
            {
                SimpleEngineStatusText.Text = isTh ? $"⚠️ {pname} (ไม่มีคีย์ - ใช้ระบบฟรีแทน)" : $"⚠️ {pname} (No Key - Fallback to Free)";
                SimpleEngineStatusText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFD166"));
            }
        }

        private void UpdateQuickAiSetupCardState()
        {
            if (QuickAiSetupCard == null) return;

            bool hasGeminiKey = _configService.Config.Providers.TryGetValue("Gemini", out var gp) &&
                                !string.IsNullOrWhiteSpace(gp.ApiKey);

            // Hide quick setup card if user already configured a Gemini API key
            QuickAiSetupCard.Visibility = hasGeminiKey ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnToggleSimpleProClicked(object sender, RoutedEventArgs e)
        {
            bool newMode = !_configService.Config.SimpleMode;
            _configService.Config.SimpleMode = newMode;
            _configService.SaveConfig();

            UpdateSimpleProModeUi(newMode);
            UpdateSimpleEngineStatusText();
            LogSystem(newMode ? "Switched to Simple Mode. Technical provider options collapsed." : "Switched to Pro Mode. All provider endpoints & models available.");
        }

        private void OnDismissQuickSetupClicked(object sender, RoutedEventArgs e)
        {
            if (QuickAiSetupCard != null)
            {
                QuickAiSetupCard.Visibility = Visibility.Collapsed;
            }
        }

        private void OnGetFreeGoogleKeyClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "https://aistudio.google.com/app/apikey",
                    UseShellExecute = true
                });
                LogSystem("🌐 Opened Google AI Studio in your browser. Click 'Create API key' and paste it below!");
            }
            catch (Exception ex)
            {
                LogError($"Could not open browser: {ex.Message}");
            }
        }

        private void OnQuickKeyBoxGotFocus(object sender, RoutedEventArgs e)
        {
            if (QuickKeyInputBox.Text == "Paste AI Studio Key...")
            {
                QuickKeyInputBox.Text = "";
                QuickKeyInputBox.Foreground = Brushes.White;
            }
        }

        private async void OnActivateQuickKeyClicked(object sender, RoutedEventArgs e)
        {
            string rawKey = QuickKeyInputBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(rawKey) || rawKey == "Paste AI Studio Key...")
            {
                LogWarning("⚠️ Please paste your Google AI Studio API key first!");
                return;
            }

            ActivateQuickKeyBtn.IsEnabled = false;
            ActivateQuickKeyBtn.Content = "⏳ Testing...";

            try
            {
                // 1. Fetch available models directly from Google Gemini API with this key
                var fetchedModels = await _aiService.FetchAvailableModelsAsync("Gemini", overrideApiKey: rawKey);

                var candidates = new List<string>();
                if (fetchedModels != null && fetchedModels.Count > 0)
                {
                    // Prioritize fast, high-quality Flash models
                    var flash25 = fetchedModels.Where(m => m.Contains("2.5-flash", StringComparison.OrdinalIgnoreCase)).ToList();
                    var flash15 = fetchedModels.Where(m => m.Contains("1.5-flash", StringComparison.OrdinalIgnoreCase)).ToList();
                    var otherFlash = fetchedModels.Where(m => m.Contains("flash", StringComparison.OrdinalIgnoreCase) && !flash25.Contains(m) && !flash15.Contains(m)).ToList();
                    var rest = fetchedModels.Where(m => !flash25.Contains(m) && !flash15.Contains(m) && !otherFlash.Contains(m)).ToList();

                    candidates.AddRange(flash25);
                    candidates.AddRange(flash15);
                    candidates.AddRange(otherFlash);
                    candidates.AddRange(rest);
                }

                if (candidates.Count == 0)
                {
                    candidates.AddRange(new[] { "gemini-2.5-flash", "gemini-1.5-flash", "gemini-2.5-flash-lite", "gemini-1.5-pro" });
                }

                bool verified = false;
                long successfulLatency = 0;
                string activeModel = "";
                string lastError = "";

                // 2. Test candidates in order of speed and capability until one passes
                foreach (var candidate in candidates)
                {
                    var (success, latencyMs, reply, errorMsg) = await _aiService.TestConnectionWithLatencyAsync("Gemini", candidate, rawKey);
                    if (success)
                    {
                        verified = true;
                        successfulLatency = latencyMs;
                        activeModel = candidate;
                        break;
                    }
                    else
                    {
                        lastError = errorMsg;
                    }
                }

                if (verified)
                {
                    if (!_configService.Config.Providers.ContainsKey("Gemini"))
                    {
                        _configService.Config.Providers["Gemini"] = new ProviderSettings();
                    }

                    _configService.Config.Providers["Gemini"].ApiKey = rawKey;
                    _configService.Config.Providers["Gemini"].SelectedModel = activeModel;
                    _configService.Config.SelectedProvider = "Gemini";

                    if (fetchedModels != null && fetchedModels.Count > 0)
                    {
                        _configService.Config.ProviderModels["Gemini"] = fetchedModels;
                    }
                    else if (!_configService.Config.ProviderModels.ContainsKey("Gemini"))
                    {
                        _configService.Config.ProviderModels["Gemini"] = candidates;
                    }

                    _configService.SaveConfig();

                    // Update UI elements
                    ProviderComboBox.SelectedItem = "Gemini";
                    ModelComboBox.ItemsSource = _configService.Config.ProviderModels["Gemini"];
                    ModelComboBox.SelectedItem = activeModel;
                    ApiKeyPasswordBox.Password = rawKey;
                    ApiKeyTextBox.Text = rawKey;

                    QuickKeySuccessLabel.Text = $"✅ Gemini Active! ({activeModel} • {successfulLatency}ms)";
                    QuickKeySuccessLabel.Visibility = Visibility.Visible;
                    UpdateSimpleEngineStatusText();

                    LogSuccess($"🎉 Google Gemini AI activated successfully with model '{activeModel}' ({successfulLatency}ms latency)! Ready for smart dialogue translation.");
                }
                else
                {
                    LogError($"❌ API Key validation failed: {lastError}");
                }
            }
            catch (Exception ex)
            {
                LogError($"Verification error: {ex.Message}");
            }
            finally
            {
                ActivateQuickKeyBtn.IsEnabled = true;
                ActivateQuickKeyBtn.Content = "⚡ Activate";
            }
        }

        private void OnSimpleChangeEngineClicked(object sender, RoutedEventArgs e)
        {
            string currentProv = ProviderComboBox.SelectedItem as string ?? _configService.Config.SelectedProvider;

            if (currentProv == "Free (No API Key)")
            {
                if (_configService.Config.Providers.TryGetValue("Gemini", out var gp) && !string.IsNullOrWhiteSpace(gp.ApiKey))
                {
                    ProviderComboBox.SelectedItem = "Gemini";
                    LogSuccess("Switched engine to Google Gemini AI.");
                }
                else
                {
                    if (QuickAiSetupCard != null) QuickAiSetupCard.Visibility = Visibility.Visible;
                    LogSystem("Get a free Gemini AI key using the card above or switch to Pro Mode for custom models.");
                }
            }
            else
            {
                ProviderComboBox.SelectedItem = "Free (No API Key)";
                LogSystem("Switched engine to Free Web Translation (Zero API key required).");
            }

            UpdateSimpleEngineStatusText();
        }

        // ===================== GLOSSARY METHODS =====================
        private void RefreshGlossaryUi()
        {
            if (GlossaryComboBox == null || EnableGlossaryCheckBox == null) return;

            var glossaries = _configService.Config.Glossaries.Keys.ToList();
            GlossaryComboBox.ItemsSource = glossaries;

            string selected = _configService.Config.SelectedGlossaryName;
            if (!string.IsNullOrEmpty(selected) && glossaries.Contains(selected))
            {
                GlossaryComboBox.SelectedItem = selected;
            }
            else
            {
                GlossaryComboBox.SelectedItem = glossaries.FirstOrDefault();
            }

            EnableGlossaryCheckBox.IsChecked = _configService.Config.EnableGlossary;
        }

        private void OnGlossarySelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (GlossaryComboBox?.SelectedItem is string gName)
            {
                _configService.Config.SelectedGlossaryName = gName;
                _configService.SaveConfig();
            }
        }

        private void OnEnableGlossaryToggled(object sender, RoutedEventArgs e)
        {
            bool isEnabled = EnableGlossaryCheckBox.IsChecked == true;
            _configService.Config.EnableGlossary = isEnabled;
            _configService.SaveConfig();
            LogSystem(isEnabled ? "📖 Lore Glossary active." : "📖 Lore Glossary disabled.");
        }

        private void OnOpenGlossaryClicked(object sender, RoutedEventArgs e)
        {
            var dlg = new GlossaryDialog(_configService);
            dlg.Owner = this;
            dlg.ShowDialog();
            RefreshGlossaryUi();
        }

        private void UpdateAiVisionButtonUi(bool isEnabled)
        {
            if (AiVisionToggleBtn == null || AiVisionDescText == null) return;
            bool isTh = LocalizationService.Instance.IsThai;

            if (isEnabled)
            {
                AiVisionToggleBtn.Content = isTh ? "เปิด" : "ON";
                AiVisionToggleBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF"));
                AiVisionToggleBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0A0A14"));
                AiVisionDescText.Text = isTh ? "เปิด • AI วิชั่น (อ่านภาษาไทย & ทุกฟอนต์)" : "ON • AI Vision (reads Thai & all fonts)";
                AiVisionDescText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF"));
            }
            else
            {
                AiVisionToggleBtn.Content = isTh ? "ปิด" : "OFF";
                AiVisionToggleBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252540"));
                AiVisionToggleBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8888AA"));
                AiVisionDescText.Text = isTh ? "ปิด • ใช้ Windows OCR ท้องถิ่น" : "OFF • Using Regular Local OCR";
                AiVisionDescText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8888AA"));
            }
        }

        private void OnAiVisionToggleClicked(object sender, RoutedEventArgs e)
        {
            bool newState = !_configService.Config.EnableAiVision;
            _configService.Config.EnableAiVision = newState;
            _configService.SaveConfig();
            UpdateAiVisionButtonUi(newState);

            if (newState)
            {
                LogSuccess(LocalizationService.Instance.IsThai
                    ? "👁️ เปิดใช้งาน AI วิชั่น: ถอดรหัสภาษาไทย ภาษาญี่ปุ่น ลายมือ และฟอนต์เกมแฟนตาซีได้แม่นยำ"
                    : "👁️ AI Vision OCR turned ON: Will transcribe Thai, Japanese, handwriting, and stylized fonts.");
            }
            else
            {
                LogSystem(LocalizationService.Instance.IsThai
                    ? "🔤 ปิด AI วิชั่น: สลับไปใช้ Windows OCR ความเร็วสูงแบบออฟไลน์ในเครื่อง"
                    : "🔤 Regular OCR turned ON: Strictly using fast local Windows OCR (AI Vision is off).");
            }
        }

        private void OnShowResponseTimeToggled(object sender, RoutedEventArgs e)
        {
            bool isChecked = ShowResponseTimeCheckBox?.IsChecked == true;
            _configService.Config.ShowResponseTime = isChecked;
            _configService.SaveConfig();
            LogSystem(LocalizationService.Instance.IsThai
                ? (isChecked ? "⏱️ เปิดแสดงเวลาตอบสนองของคำขอแล้ว" : "⏱️ ปิดการแสดงเวลาตอบสนองแล้ว")
                : (isChecked ? "⏱️ Show response time turned ON" : "⏱️ Show response time turned OFF"));
        }

        // ===================== AUTO-TRANSLATE AREA =====================
        private void OnAutoTranslateIntervalSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (AutoTranslateIntervalLabel == null) return;
            double val = Math.Round(e.NewValue * 2) / 2.0;
            AutoTranslateIntervalLabel.Text = $"{val:0.0}s";
            if (_configService?.Config != null)
            {
                _configService.Config.AutoTranslateIntervalSeconds = val;
                _configService.SaveConfig();
            }
            if (_autoTranslateService != null)
            {
                _autoTranslateService.IntervalSeconds = val;
            }
        }

        private void OnOverlayButtonSizeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (OverlayButtonSizeComboBox?.SelectedItem is ComboBoxItem item)
            {
                string text = item.Content?.ToString() ?? "Normal";
                string size = text.StartsWith("Extra") ? "Extra Large" : (text.StartsWith("Large") ? "Large" : "Normal");
                if (OverlayButtonSizeLabel != null) OverlayButtonSizeLabel.Text = size;

                if (_configService?.Config != null)
                {
                    _configService.Config.OverlayButtonSize = size;
                    _configService.SaveConfig();
                }

                _autoTranslateOverlayWindow?.SetButtonSize(size);
            }
        }

        private async void OnAutoTranslateToggleClicked(object sender, RoutedEventArgs e)
        {
            await ToggleAutoTranslateAsync();
        }

        private async Task ToggleAutoTranslateAsync()
        {
            if (_autoTranslateService.IsRunning)
            {
                StopAutoTranslate();
                return;
            }

            await StartAutoTranslateFlowAsync();
        }

        private async Task StartAutoTranslateFlowAsync()
        {
            if (_isSnipping) return;
            _isSnipping = true;

            // Hide main window briefly to get a clean desktop snapshot
            WindowState prevWindowState = WindowState;
            Hide();
            await Task.Delay(200);

            var virtualBounds = ScreenCaptureService.GetVirtualScreenBounds();
            using var desktopSnapshot = ScreenCaptureService.CaptureVirtualScreen();

            var snipWindow = new SnippingOverlayWindow(desktopSnapshot, virtualBounds, "🎯 SELECT AREA TO AUTO-TRANSLATE");
            bool? result = snipWindow.ShowDialog();

            Show();
            WindowState = prevWindowState;
            Activate();
            _isSnipping = false;

            if (result != true || snipWindow.SelectedRect.Width <= 8 || snipWindow.SelectedRect.Height <= 8)
            {
                return;
            }

            var physRect = snipWindow.SelectedRect;
            var dipRect = snipWindow.SelectedDipRect;
            string targetLang = LanguageComboBox.SelectedItem as string ?? "English";
            string pname = ProviderComboBox.SelectedItem as string ?? "Mistral";
            string model = ModelComboBox.SelectedItem as string ?? "";
            string apiKey = _isKeyVisible ? ApiKeyTextBox.Text.Trim() : ApiKeyPasswordBox.Password.Trim();
            double interval = _configService.Config.AutoTranslateIntervalSeconds;

            bool isFreeWeb = pname == "Free (No API Key)";
            if (string.IsNullOrWhiteSpace(apiKey) && !pname.Contains("Ollama") && !pname.Contains("Local") && !isFreeWeb)
            {
                LogSystem($"ℹ️ No API key set for {pname}. Automatically falling back to Free Web Translation.");
                pname = "Free (No API Key)";
                isFreeWeb = true;
            }

            // Close existing overlay if open
            _autoTranslateOverlayWindow?.Close();

            // Create and show overlay window directly over the monitored region (in DIP coordinates)
            _autoTranslateOverlayWindow = new AutoTranslateOverlayWindow(_autoTranslateService, dipRect, onRequestRetarget: () =>
            {
                Dispatcher.Invoke(async () => await StartAutoTranslateFlowAsync());
            }, _configService);
            _autoTranslateOverlayWindow.Show();

            // Start background service with physical screen coordinates for CopyFromScreen
            _autoTranslateService.Start(physRect, pname, model, apiKey, targetLang, interval);

            // Update UI
            UpdateAutoTranslateUi(isRunning: true, physRect);
            LogSuccess($"⚡ Auto-Translate active for area [{physRect.Width}×{physRect.Height} px]. Monitoring for text changes...");

            if (!NativeMethods.IsRunningAsAdministrator())
            {
                LogSystem("💡 Game Tip: If playing Genshin Impact or games with anti-cheat, run TheOneTranslator as Administrator and set game to 'Borderless' display mode so the overlay stays on top.");
            }
        }

        private void StopAutoTranslate()
        {
            _autoTranslateService.Stop();
            _autoTranslateOverlayWindow?.Close();
            _autoTranslateOverlayWindow = null;
            UpdateAutoTranslateUi(isRunning: false, null);
            LogSystem("⏹ Auto-Translate stopped.");
        }

        private void ToggleOverlayVisibility()
        {
            if (_autoTranslateOverlayWindow != null)
            {
                if (_autoTranslateOverlayWindow.Visibility == Visibility.Visible)
                {
                    _autoTranslateOverlayWindow.Visibility = Visibility.Collapsed;
                    LogSystem("👁️ Auto-Translate overlay hidden.");
                }
                else
                {
                    _autoTranslateOverlayWindow.Visibility = Visibility.Visible;
                    LogSystem("👁️ Auto-Translate overlay shown.");
                }
            }
            else
            {
                LogWarning("⚠️ No active Auto-Translate overlay to toggle.");
            }
        }

        private void UpdateAutoTranslateUi(bool isRunning, System.Drawing.Rectangle? rect)
        {
            if (AutoTranslateToggleBtn == null || AutoTranslateStatusBadge == null) return;
            bool isTh = LocalizationService.Instance.IsThai;

            if (AutoTranslateManualCheckBtn != null)
            {
                AutoTranslateManualCheckBtn.Visibility = isRunning ? Visibility.Visible : Visibility.Collapsed;
                AutoTranslateManualCheckBtn.Content = isTh ? "⚡ ตรวจสอบ" : "⚡ Check";
            }

            if (isRunning)
            {
                AutoTranslateToggleBtn.Content = isTh ? "⏹ หยุดแปลอัตโนมัติ" : "⏹ Stop Auto-Translate";
                AutoTranslateToggleBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF5F6D"));
                AutoTranslateToggleBtn.Foreground = Brushes.White;
                AutoTranslateStatusBadge.Text = isTh ? "● กำลังทำงาน" : "● ACTIVE";
                AutoTranslateStatusBadge.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0"));
                if (rect.HasValue)
                {
                    AutoTranslateRegionHint.Text = isTh
                        ? $"กำลังเฝ้าดู: {rect.Value.Width}×{rect.Value.Height} px @ ({rect.Value.X}, {rect.Value.Y})"
                        : $"Monitoring: {rect.Value.Width}×{rect.Value.Height} px @ ({rect.Value.X}, {rect.Value.Y})";
                }
            }
            else
            {
                AutoTranslateToggleBtn.Content = isTh ? "🎯 เลือกพื้นที่ & เริ่มทำงาน" : "🎯 Select Area & Start";
                AutoTranslateToggleBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0D7377"));
                AutoTranslateToggleBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E8E8F0"));
                AutoTranslateStatusBadge.Text = isTh ? "ปิด" : "OFF";
                AutoTranslateStatusBadge.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8888AA"));
                AutoTranslateRegionHint.Text = isTh ? "เฝ้าดูพื้นที่หน้าจอและแสดงคำแปลทับให้อัตโนมัติ" : "Monitors screen region & overlays translated text automatically.";
            }
        }

        private async void OnAutoTranslateManualCheckClicked(object sender, RoutedEventArgs e)
        {
            if (AutoTranslateManualCheckBtn == null) return;
            AutoTranslateManualCheckBtn.IsEnabled = false;
            try
            {
                await _autoTranslateService.TriggerManualCheckAsync();
            }
            finally
            {
                AutoTranslateManualCheckBtn.IsEnabled = true;
            }
        }

        private void OnAutoTranslateCompleted(string original, string translated)
        {
            Dispatcher.Invoke(() =>
            {
                LogOriginal($"{original}  [Auto]");
                LogTranslation(translated);
            });
        }

        private void OnAutoTranslateServiceStatusChanged(string status)
        {
            Dispatcher.Invoke(() =>
            {
                if (status == "STOPPED")
                {
                    UpdateAutoTranslateUi(isRunning: false, null);
                }
            });
        }

        private void OnAutoTranslateServiceStopped()
        {
            Dispatcher.Invoke(() =>
            {
                UpdateAutoTranslateUi(isRunning: false, null);
            });
        }

        // ===================== SNIP & TRANSLATE FLOW =====================
        private async void OnManualSnipClicked(object sender, RoutedEventArgs e)
        {
            await StartSnipFlowAsync();
        }

        public async Task StartSnipFlowAsync()
        {
            if (_isSnipping) return;
            _isSnipping = true;

            SetStatus("SNIPPING...", "#FFD166");

            // Hide main window briefly to ensure clean desktop capture
            WindowState prevWindowState = WindowState;
            Hide();
            await Task.Delay(180); // Brief delay for smooth window fade

            Bitmap? fullSnapshot = null;
            Rectangle virtualBounds;

            try
            {
                virtualBounds = ScreenCaptureService.GetVirtualScreenBounds();
                fullSnapshot = ScreenCaptureService.CaptureVirtualScreen();
            }
            catch (Exception ex)
            {
                Show();
                WindowState = prevWindowState;
                _isSnipping = false;
                SetStatus("READY", "#00E5A0");
                LogError($"Screen capture failed: {ex.Message}");
                return;
            }

            var snipWindow = new SnippingOverlayWindow(fullSnapshot, virtualBounds);
            bool? result = snipWindow.ShowDialog();

            Show();
            WindowState = prevWindowState;
            Activate();

            if (result != true || snipWindow.CroppedResult == null)
            {
                _isSnipping = false;
                SetStatus("READY", "#00E5A0");
                return;
            }

            var croppedImage = snipWindow.CroppedResult;
            var selectedRect = snipWindow.SelectedRect;
            var selectedDipRect = snipWindow.SelectedDipRect;

            string pname = ProviderComboBox.SelectedItem as string ?? "Mistral";
            string model = ModelComboBox.SelectedItem as string ?? "";
            string apiKey = _isKeyVisible ? ApiKeyTextBox.Text.Trim() : ApiKeyPasswordBox.Password.Trim();

            _activeTranslationCts?.Cancel();
            _activeTranslationCts?.Dispose();
            _userRequestedCancel = false;
            int timeoutSec = Math.Max(3, _configService.Config.TranslationTimeoutSeconds);
            _activeTranslationCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSec));
            var ct = _activeTranslationCts.Token;
            CancelTranslationBtn.Visibility = Visibility.Visible;

            try
            {
                string targetLang = LanguageComboBox.SelectedItem as string ?? "English";

                bool isFreeWeb = pname == "Free (No API Key)";
                if (string.IsNullOrWhiteSpace(apiKey) && !pname.Contains("Ollama") && !pname.Contains("Local") && !isFreeWeb)
                {
                    LogSystem($"ℹ️ No API key set for {pname}. Automatically falling back to Free Web Translation.");
                    pname = "Free (No API Key)";
                    isFreeWeb = true;
                }

                var requestStopwatch = System.Diagnostics.Stopwatch.StartNew();

                bool useAiVision = _configService.Config.EnableAiVision && !isFreeWeb;
                SetStatus(useAiVision ? "AI VISION OCR..." : "READING OCR...", useAiVision ? "#00F0FF" : "#FFD166");

                var ocrStopwatch = System.Diagnostics.Stopwatch.StartNew();
                var (recognizedText, usedVision) = await PerformHybridOcrAsync(croppedImage, pname, model, apiKey, ct);
                ocrStopwatch.Stop();
                double ocrMs = ocrStopwatch.Elapsed.TotalMilliseconds;

                if (string.IsNullOrWhiteSpace(recognizedText) || !OcrService.IsTextLegible(recognizedText))
                {
                    if (useAiVision)
                    {
                        LogWarning("⚠️ No readable dialogue text detected with AI Vision OCR.");
                    }
                    else
                    {
                        LogWarning("⚠️ No readable text detected using Regular OCR. (Tip: Turn ON 'AI Vision OCR' in the sidebar for Thai, handwriting, and complex fonts).");
                    }
                    return;
                }

                // Log the real captured original text so user sees it in CAPTURED ORIGINAL
                LogOriginal(recognizedText);

                SetStatus("TRANSLATING...", "#FFD166");
                var streamCard = CreateStreamingTranslationCard();
                var transStopwatch = System.Diagnostics.Stopwatch.StartNew();

                string translation = await _aiService.TranslateTextAsync(recognizedText, targetLang, pname, model, apiKey, onChunk: streamCard.appendChunk, cancellationToken: ct);
                transStopwatch.Stop();
                requestStopwatch.Stop();

                double transMs = transStopwatch.Elapsed.TotalMilliseconds;
                double totalMs = requestStopwatch.Elapsed.TotalMilliseconds;

                _lastTranslation = translation;
                streamCard.finalizeText(translation, totalMs, ocrMs, transMs);

                // Show floating HUD overlay beside selected region (in DIP space) with real recognized original text
                int lifetime = _configService.Config.Theme.OcrOverlayLifetime;
                bool showCopyClose = _configService.Config.Theme.OcrShowCopyClose;
                var hud = new TranslationHudWindow(translation, recognizedText, (int)selectedDipRect.Right + 12, (int)selectedDipRect.Top, lifetime, showCopyClose);
                hud.Show();
            }
            catch (OperationCanceledException)
            {
                if (_userRequestedCancel)
                {
                    SetStatus("CANCELLED", "#FF5F6D");
                    LogWarning("⏹ Translation cancelled by user.");
                }
                else
                {
                    SetStatus("TIMED OUT", "#FFD166");
                    LogWarning($"⏱ Translation timed out after {timeoutSec}s. (You can increase the timeout slider in the sidebar).");
                }
            }
            catch (Exception ex)
            {
                LogError(AiService.FriendlyError(ex, "Translation"));
            }
            finally
            {
                _isSnipping = false;
                CancelTranslationBtn.Visibility = Visibility.Collapsed;
                _activeTranslationCts?.Dispose();
                _activeTranslationCts = null;
                SetStatus("READY", "#00E5A0");
            }
        }

        private async Task<(string text, bool usedVision)> PerformHybridOcrAsync(System.Drawing.Bitmap image, string providerName, string model, string apiKey, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            bool useAiVision = _configService.Config.EnableAiVision && providerName != "Free (No API Key)" && !string.IsNullOrWhiteSpace(apiKey);

            if (useAiVision)
            {
                // Manual AI Vision OCR mode: Explicitly turned ON by user (reads Thai, Japanese, stylized game fonts, etc.)
                SetStatus("AI VISION OCR...", "#00F0FF");

                try
                {
                    string visionText = await _aiService.RecognizeTextFromImageAsync(image, providerName, model, apiKey, cancellationToken);
                    return (visionText ?? "", true);
                }
                catch (OperationCanceledException)
                {
                    throw; // propagate cancellation to caller
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"AI Vision OCR error: {ex.Message}");
                    LogError(AiService.FriendlyError(ex, "AI Vision OCR"));
                    return ("", true);
                }
            }
            else
            {
                // Regular Local Windows OCR mode: AI Vision turned OFF (not automated, zero API calls)
                SetStatus("READING OCR...", "#FFD166");
                string localText = await _ocrService.RecognizeTextAsync(image);
                return (localText ?? "", false);
            }
        }

        // ===================== CHAT FLOW =====================
        private async void OnSendChatClicked(object sender, RoutedEventArgs e)
        {
            await SendChatMessageAsync();
        }

        private async void OnChatInputPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                e.Handled = true;
                await SendChatMessageAsync();
            }
        }

        private async Task SendChatMessageAsync()
        {
            string message = ChatInputTextBox.Text.Trim();
            if (string.IsNullOrEmpty(message)) return;

            ChatInputTextBox.Text = "";

            string pname = ProviderComboBox.SelectedItem as string ?? "Mistral";
            string model = ModelComboBox.SelectedItem as string ?? "";
            string apiKey = _isKeyVisible ? ApiKeyTextBox.Text.Trim() : ApiKeyPasswordBox.Password.Trim();

            if (string.IsNullOrWhiteSpace(apiKey) && !pname.Contains("Ollama") && !pname.Contains("Local"))
            {
                LogError($"❌ No API key set for {pname}. Enter your key in the sidebar and click Save Key.");
                return;
            }

            LogChatBubble("You", message, true);
            SetStatus("AI IS THINKING...", "#FFD166");
            var streamCard = CreateStreamingChatCard(pname);
            var requestStopwatch = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                string reply = await _aiService.ChatWithAiAsync(message, pname, model, apiKey, onChunk: streamCard.appendChunk);
                requestStopwatch.Stop();
                streamCard.finalizeText(reply, requestStopwatch.Elapsed.TotalMilliseconds);
            }
            catch (Exception ex)
            {
                LogError(AiService.FriendlyError(ex, "Chat"));
            }
            finally
            {
                SetStatus("READY", "#00E5A0");
            }
        }

        // ===================== MODE SWITCH =====================
        private void OnModeTranslateClicked(object sender, RoutedEventArgs e)
        {
            ApplyMode("translate");
        }

        private void OnModeChatClicked(object sender, RoutedEventArgs e)
        {
            ApplyMode("chat");
        }

        private void ApplyMode(string mode)
        {
            _currentMode = mode;
            if (mode == "chat")
            {
                ModeChatBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6C63FF"));
                ModeTranslateBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252540"));
                TranslateSettingsPanel.Visibility = Visibility.Collapsed;
                TranslateInputPanel.Visibility = Visibility.Collapsed;
                ChatSettingsPanel.Visibility = Visibility.Visible;
                ChatInputPanel.Visibility = Visibility.Visible;
                LogSystem("Switched to Chat Mode. Type your message below.");
            }
            else
            {
                ModeTranslateBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6C63FF"));
                ModeChatBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252540"));
                ChatSettingsPanel.Visibility = Visibility.Collapsed;
                ChatInputPanel.Visibility = Visibility.Collapsed;
                TranslateSettingsPanel.Visibility = Visibility.Visible;
                TranslateInputPanel.Visibility = Visibility.Visible;
                LogSystem("Switched to Translate Mode. Trigger snip hotkey or type/paste text to translate.");
            }
        }

        // ===================== LOG TYPOGRAPHY & RENDERING =====================
        private System.Windows.Media.FontFamily GetLogFontFamily()
        {
            var theme = _configService.Config.Theme;
            if (!string.IsNullOrWhiteSpace(theme?.LogFontFamily))
            {
                try { return new System.Windows.Media.FontFamily(theme.LogFontFamily); } catch { }
            }
            return FontFamily;
        }

        private double GetLogFontSize()
        {
            var theme = _configService.Config.Theme;
            int sz = theme?.LogFontSize ?? 13;
            if (sz < 7 || sz > 36) sz = 13;
            return sz;
        }

        private void UpdateLogStreamFonts()
        {
            var family = GetLogFontFamily();
            double size = GetLogFontSize();

            if (QuickTranslateTextBox != null)
            {
                QuickTranslateTextBox.FontFamily = family;
                QuickTranslateTextBox.FontSize = size;
            }
            if (ChatInputTextBox != null)
            {
                ChatInputTextBox.FontFamily = family;
                ChatInputTextBox.FontSize = size;
            }

            if (LogStreamPanel == null) return;

            foreach (UIElement child in LogStreamPanel.Children)
            {
                ApplyLogFontToElement(child, family, size);
            }
        }

        private void ApplyLogFontToElement(UIElement element, System.Windows.Media.FontFamily family, double size)
        {
            if (element is TextBlock tb)
            {
                string tag = tb.Tag as string ?? "";
                if (tag == "LogContent")
                {
                    tb.FontFamily = family;
                    tb.FontSize = size;
                }
                else if (tag == "LogHeader")
                {
                    tb.FontSize = Math.Max(9, size - 3);
                }
                else if (tag == "LogSystem")
                {
                    tb.FontFamily = family;
                    tb.FontSize = Math.Max(10, size - 1);
                }
                else
                {
                    tb.FontFamily = family;
                    tb.FontSize = size;
                }
            }
            else if (element is Button btn)
            {
                string tag = btn.Tag as string ?? "";
                if (tag == "LogBtn")
                {
                    btn.FontSize = Math.Max(9, size - 2);
                }
            }
            else if (element is Border border && border.Child != null)
            {
                ApplyLogFontToElement(border.Child, family, size);
            }
            else if (element is Panel panel)
            {
                foreach (UIElement sub in panel.Children)
                {
                    ApplyLogFontToElement(sub, family, size);
                }
            }
        }

        private void LogSystem(string message)
        {
            var text = new TextBlock
            {
                Text = $"• {message}",
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8888AA")),
                FontFamily = GetLogFontFamily(),
                FontSize = Math.Max(10, GetLogFontSize() - 1),
                Tag = "LogSystem",
                Margin = new Thickness(0, 3, 0, 3),
                TextWrapping = TextWrapping.Wrap
            };
            LogStreamPanel.Children.Add(text);
            ScrollToBottom();
        }

        private void LogSuccess(string message)
        {
            var text = new TextBlock
            {
                Text = $"✔ {message}",
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                FontFamily = GetLogFontFamily(),
                FontSize = Math.Max(10, GetLogFontSize() - 1),
                FontWeight = FontWeights.SemiBold,
                Tag = "LogSystem",
                Margin = new Thickness(0, 3, 0, 3),
                TextWrapping = TextWrapping.Wrap
            };
            LogStreamPanel.Children.Add(text);
            ScrollToBottom();
        }

        private void LogWarning(string message)
        {
            var text = new TextBlock
            {
                Text = message,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFD166")),
                FontFamily = GetLogFontFamily(),
                FontSize = Math.Max(10, GetLogFontSize() - 1),
                Tag = "LogSystem",
                Margin = new Thickness(0, 3, 0, 3),
                TextWrapping = TextWrapping.Wrap
            };
            LogStreamPanel.Children.Add(text);
            ScrollToBottom();
        }

        private void LogError(string message)
        {
            var text = new TextBlock
            {
                Text = message,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF5F6D")),
                FontFamily = GetLogFontFamily(),
                FontSize = Math.Max(10, GetLogFontSize() - 1),
                Tag = "LogSystem",
                Margin = new Thickness(0, 3, 0, 3),
                TextWrapping = TextWrapping.Wrap
            };
            LogStreamPanel.Children.Add(text);
            ScrollToBottom();
        }

        private void LogOriginal(string original)
        {
            var border = new Border
            {
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#15152A")),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252545")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 6, 0, 6)
            };

            var sp = new StackPanel();
            sp.Children.Add(new TextBlock
            {
                Text = "CAPTURED ORIGINAL:",
                FontWeight = FontWeights.Bold,
                FontSize = Math.Max(9, GetLogFontSize() - 3),
                Tag = "LogHeader",
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#5BC0EB")),
                Margin = new Thickness(0, 0, 0, 4)
            });
            sp.Children.Add(new TextBlock
            {
                Text = original,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E8E8F0")),
                FontFamily = GetLogFontFamily(),
                FontSize = GetLogFontSize(),
                Tag = "LogContent",
                TextWrapping = TextWrapping.Wrap
            });
            border.Child = sp;

            LogStreamPanel.Children.Add(border);
            ScrollToBottom();
        }

        public delegate void FinalizeTranslationAction(string full, double? totalMs = null, double? ocrMs = null, double? transMs = null);
        public delegate void FinalizeChatAction(string full, double? elapsedMs = null);

        private static string FormatDuration(double ms)
        {
            if (ms < 1000.0)
            {
                return $"{ms:0}ms";
            }
            return $"{ms / 1000.0:0.00}s";
        }

        private static ToolTip CreateDarkToolTip(string content, string header, string accentHex = "#00E5A0")
        {
            var accentColor = (Color)ColorConverter.ConvertFromString(accentHex);
            var tt = new ToolTip
            {
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                VerticalOffset = 6,
                HasDropShadow = true
            };

            var container = new Border
            {
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#18182D")),
                BorderBrush = new SolidColorBrush(accentColor),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 10, 12, 10),
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 12,
                    ShadowDepth = 3,
                    Opacity = 0.65
                }
            };

            var sp = new StackPanel();
            if (!string.IsNullOrEmpty(header))
            {
                sp.Children.Add(new TextBlock
                {
                    Text = header,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(accentColor),
                    FontSize = 11,
                    Margin = new Thickness(0, 0, 0, 6)
                });
            }

            sp.Children.Add(new TextBlock
            {
                Text = content,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E8E8F0")),
                FontSize = 11,
                LineHeight = 16
            });

            container.Child = sp;
            tt.Content = container;
            return tt;
        }

        private (Border border, TextBlock contentBlock, Action<string> appendChunk, FinalizeTranslationAction finalizeText) CreateStreamingTranslationCard()
        {
            var border = new Border
            {
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#152520")),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 2, 0, 10)
            };

            var sp = new StackPanel();
            var headerGrid = new Grid();
            var titleBlock = new TextBlock
            {
                Text = "AI TRANSLATION (STREAMING...):",
                FontWeight = FontWeights.Bold,
                FontSize = Math.Max(9, GetLogFontSize() - 3),
                Tag = "LogHeader",
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                Margin = new Thickness(0, 0, 0, 4)
            };
            headerGrid.Children.Add(titleBlock);

            var contentBlock = new TextBlock
            {
                Text = "",
                Foreground = Brushes.White,
                FontFamily = GetLogFontFamily(),
                FontSize = GetLogFontSize(),
                Tag = "LogContent",
                TextWrapping = TextWrapping.Wrap
            };

            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

            var timeBadge = new Border
            {
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#152822")),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed
            };
            ToolTipService.SetInitialShowDelay(timeBadge, 0);
            ToolTipService.SetShowDuration(timeBadge, 45000);
            ToolTipService.SetBetweenShowDelay(timeBadge, 0);

            timeBadge.MouseEnter += (s, e) =>
            {
                timeBadge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1D3B31"));
                timeBadge.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#33FFBA"));
            };
            timeBadge.MouseLeave += (s, e) =>
            {
                timeBadge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#152822"));
                timeBadge.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0"));
            };

            var timeText = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                FontSize = Math.Max(9, GetLogFontSize() - 3),
                FontWeight = FontWeights.SemiBold,
                IsHitTestVisible = false
            };
            timeBadge.Child = timeText;

            var speakBtn = new Button
            {
                Content = "🔊 Speak",
                Background = Brushes.Transparent,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                FontSize = Math.Max(9, GetLogFontSize() - 2),
                Tag = "LogBtn",
                Margin = new Thickness(0, 0, 8, 0)
            };
            speakBtn.Click += (s, e) => { SpeechService.SpeakTextAsync(contentBlock.Text); };

            var copyBtn = new Button
            {
                Content = "📋 Copy",
                Background = Brushes.Transparent,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                FontSize = Math.Max(9, GetLogFontSize() - 2),
                Tag = "LogBtn"
            };
            copyBtn.Click += (s, e) => { try { Clipboard.SetText(contentBlock.Text); } catch { } };

            btnPanel.Children.Add(timeBadge);
            btnPanel.Children.Add(speakBtn);
            btnPanel.Children.Add(copyBtn);
            headerGrid.Children.Add(btnPanel);

            sp.Children.Add(headerGrid);
            sp.Children.Add(contentBlock);
            border.Child = sp;

            LogStreamPanel.Children.Add(border);
            ScrollToBottom();

            void append(string chunk)
            {
                Dispatcher.Invoke(() =>
                {
                    contentBlock.Text += chunk;
                    ScrollToBottom();
                });
            }

            void finalize(string full, double? totalMs = null, double? ocrMs = null, double? transMs = null)
            {
                Dispatcher.Invoke(() =>
                {
                    contentBlock.Text = full;
                    titleBlock.Text = "AI TRANSLATION:";

                    if (_configService.Config.ShowResponseTime && totalMs.HasValue && totalMs.Value > 0)
                    {
                        timeText.Text = $"⏱️ {FormatDuration(totalMs.Value)}";
                        string ttText = (ocrMs.HasValue && transMs.HasValue && ocrMs.Value > 0)
                            ? $"• Total Duration: {FormatDuration(totalMs.Value)}\n• OCR Capture:    {FormatDuration(ocrMs.Value)}\n• AI Translation: {FormatDuration(transMs.Value)}\n\n💡 Click badge to log breakdown"
                            : $"• Total Duration: {FormatDuration(totalMs.Value)}\n\n💡 Click badge to log breakdown";

                        timeBadge.ToolTip = CreateDarkToolTip(ttText, "⏱️ Response Time Breakdown", "#00E5A0");
                        timeBadge.Visibility = Visibility.Visible;

                        timeBadge.MouseDown += (s, e) =>
                        {
                            string logMsg = (ocrMs.HasValue && transMs.HasValue && ocrMs.Value > 0)
                                ? $"⏱️ Response Time: Total {FormatDuration(totalMs.Value)} (OCR: {FormatDuration(ocrMs.Value)} • AI Translation: {FormatDuration(transMs.Value)})"
                                : $"⏱️ Response Time: Total {FormatDuration(totalMs.Value)}";
                            LogSystem(logMsg);
                        };
                    }
                    else
                    {
                        timeBadge.Visibility = Visibility.Collapsed;
                    }

                    ScrollToBottom();
                });
            }

            return (border, contentBlock, append, finalize);
        }

        private (Border border, TextBlock contentBlock, Action<string> appendChunk, FinalizeChatAction finalizeText) CreateStreamingChatCard(string sender)
        {
            var border = new Border
            {
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#18182D")),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252545")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 4, 50, 4),
                HorizontalAlignment = HorizontalAlignment.Left,
                MaxWidth = 620
            };

            var sp = new StackPanel();
            var headerGrid = new Grid();
            var titleBlock = new TextBlock
            {
                Text = $"{sender.ToUpperInvariant()} (THINKING...):",
                FontWeight = FontWeights.Bold,
                FontSize = Math.Max(9, GetLogFontSize() - 3),
                Tag = "LogHeader",
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                Margin = new Thickness(0, 0, 0, 4)
            };
            headerGrid.Children.Add(titleBlock);

            var contentBlock = new TextBlock
            {
                Text = "",
                Foreground = Brushes.White,
                FontFamily = GetLogFontFamily(),
                FontSize = GetLogFontSize(),
                Tag = "LogContent",
                TextWrapping = TextWrapping.Wrap
            };

            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

            var timeBadge = new Border
            {
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#181835")),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6C63FF")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed
            };
            ToolTipService.SetInitialShowDelay(timeBadge, 0);
            ToolTipService.SetShowDuration(timeBadge, 45000);
            ToolTipService.SetBetweenShowDelay(timeBadge, 0);

            timeBadge.MouseEnter += (s, e) =>
            {
                timeBadge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2C2652"));
                timeBadge.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9D95FF"));
            };
            timeBadge.MouseLeave += (s, e) =>
            {
                timeBadge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#181835"));
                timeBadge.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6C63FF"));
            };

            var timeText = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8C82FF")),
                FontSize = Math.Max(9, GetLogFontSize() - 3),
                FontWeight = FontWeights.SemiBold,
                IsHitTestVisible = false
            };
            timeBadge.Child = timeText;

            var speakBtn = new Button
            {
                Content = "🔊 Speak",
                Background = Brushes.Transparent,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                FontSize = Math.Max(9, GetLogFontSize() - 2),
                Tag = "LogBtn",
                Margin = new Thickness(0, 0, 8, 0)
            };
            speakBtn.Click += (s, e) => { SpeechService.SpeakTextAsync(contentBlock.Text); };

            var copyBtn = new Button
            {
                Content = "📋 Copy",
                Background = Brushes.Transparent,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                FontSize = Math.Max(9, GetLogFontSize() - 2),
                Tag = "LogBtn"
            };
            copyBtn.Click += (s, e) => { try { Clipboard.SetText(contentBlock.Text); } catch { } };

            btnPanel.Children.Add(timeBadge);
            btnPanel.Children.Add(speakBtn);
            btnPanel.Children.Add(copyBtn);
            headerGrid.Children.Add(btnPanel);

            sp.Children.Add(headerGrid);
            sp.Children.Add(contentBlock);
            border.Child = sp;

            LogStreamPanel.Children.Add(border);
            ScrollToBottom();

            void append(string chunk)
            {
                Dispatcher.Invoke(() =>
                {
                    contentBlock.Text += chunk;
                    ScrollToBottom();
                });
            }

            void finalize(string full, double? elapsedMs = null)
            {
                Dispatcher.Invoke(() =>
                {
                    contentBlock.Text = full;
                    titleBlock.Text = sender.ToUpperInvariant() + ":";

                    if (_configService.Config.ShowResponseTime && elapsedMs.HasValue && elapsedMs.Value > 0)
                    {
                        timeText.Text = $"⏱️ {FormatDuration(elapsedMs.Value)}";
                        string ttText = $"• Response Duration: {FormatDuration(elapsedMs.Value)}\n\n💡 Click badge to log breakdown";
                        timeBadge.ToolTip = CreateDarkToolTip(ttText, "⏱️ AI Chat Latency", "#6C63FF");
                        timeBadge.Visibility = Visibility.Visible;

                        timeBadge.MouseDown += (s, e) =>
                        {
                            LogSystem($"⏱️ AI Chat Response Time: {FormatDuration(elapsedMs.Value)}");
                        };
                    }
                    else
                    {
                        timeBadge.Visibility = Visibility.Collapsed;
                    }

                    ScrollToBottom();
                });
            }

            return (border, contentBlock, append, finalize);
        }

        // ===================== DIRECT TEXT & CLIPBOARD TRANSLATE =====================
        private async void OnQuickTranslateClicked(object sender, RoutedEventArgs e)
        {
            await QuickTranslateCurrentTextAsync();
        }

        private async void OnPasteAndTranslateClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                if (Clipboard.ContainsText())
                {
                    QuickTranslateTextBox.Text = Clipboard.GetText();
                    await QuickTranslateCurrentTextAsync();
                }
                else
                {
                    LogWarning("Clipboard does not contain any text.");
                }
            }
            catch (Exception ex)
            {
                LogError($"Clipboard error: {ex.Message}");
            }
        }

        private async void OnQuickTranslatePreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                e.Handled = true;
                await QuickTranslateCurrentTextAsync();
            }
        }

        private async Task QuickTranslateCurrentTextAsync()
        {
            string text = QuickTranslateTextBox.Text.Trim();
            if (string.IsNullOrEmpty(text)) return;

            QuickTranslateTextBox.Text = "";
            LogOriginal(text);

            string targetLang = LanguageComboBox.SelectedItem as string ?? "English";
            string pname = ProviderComboBox.SelectedItem as string ?? "Mistral";
            string model = ModelComboBox.SelectedItem as string ?? "";
            string apiKey = _isKeyVisible ? ApiKeyTextBox.Text.Trim() : ApiKeyPasswordBox.Password.Trim();

            if (string.IsNullOrWhiteSpace(apiKey) && !pname.Contains("Ollama") && !pname.Contains("Local"))
            {
                LogError($"❌ No API key set for {pname}. Enter your key in the sidebar and click Save Key.");
                return;
            }

            _activeTranslationCts?.Cancel();
            _activeTranslationCts?.Dispose();
            _userRequestedCancel = false;
            int timeoutSec = Math.Max(3, _configService.Config.TranslationTimeoutSeconds);
            _activeTranslationCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSec));
            var ct = _activeTranslationCts.Token;
            CancelTranslationBtn.Visibility = Visibility.Visible;

            SetStatus("TRANSLATING...", "#FFD166");
            var streamCard = CreateStreamingTranslationCard();
            var requestStopwatch = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                string translation = await _aiService.TranslateTextAsync(text, targetLang, pname, model, apiKey, onChunk: streamCard.appendChunk, cancellationToken: ct);
                requestStopwatch.Stop();
                _lastTranslation = translation;
                streamCard.finalizeText(translation, requestStopwatch.Elapsed.TotalMilliseconds);
            }
            catch (OperationCanceledException)
            {
                if (_userRequestedCancel)
                {
                    SetStatus("CANCELLED", "#FF5F6D");
                    LogWarning("⏹ Translation cancelled by user.");
                }
                else
                {
                    SetStatus("TIMED OUT", "#FFD166");
                    LogWarning($"⏱ Translation timed out after {timeoutSec}s. (You can increase the timeout slider in the sidebar).");
                }
            }
            catch (Exception ex)
            {
                LogError(AiService.FriendlyError(ex, "Translation"));
            }
            finally
            {
                CancelTranslationBtn.Visibility = Visibility.Collapsed;
                _activeTranslationCts?.Dispose();
                _activeTranslationCts = null;
                SetStatus("READY", "#00E5A0");
            }
        }

        // ===================== DRAG & DROP IMAGE FILE OCR =====================
        public void OnWindowDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        public async void OnWindowDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;

            var files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files == null || files.Length == 0) return;

            if (files.Length > 1)
            {
                LogSystem($"Opening {files.Length} dropped images in Manga & Image Lens Studio...");
                OpenImageLensStudio(files);
                return;
            }

            string filePath = files[0];
            string ext = System.IO.Path.GetExtension(filePath).ToLowerInvariant();
            if (ext is not (".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp"))
            {
                LogWarning($"⚠️ Unsupported file type: {ext}. Please drop an image (.png, .jpg, .bmp, .webp).");
                return;
            }

            LogSystem($"Processing dropped image: {System.IO.Path.GetFileName(filePath)}...");
            SetStatus("READING OCR...", "#FFD166");

            using var bmp = new System.Drawing.Bitmap(filePath);
            string pname = ProviderComboBox.SelectedItem as string ?? "Mistral";
            string model = ModelComboBox.SelectedItem as string ?? "";
            string apiKey = _isKeyVisible ? ApiKeyTextBox.Text.Trim() : ApiKeyPasswordBox.Password.Trim();

            _activeTranslationCts?.Cancel();
            _activeTranslationCts?.Dispose();
            _userRequestedCancel = false;
            int timeoutSec = Math.Max(3, _configService.Config.TranslationTimeoutSeconds);
            _activeTranslationCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSec));
            var ct = _activeTranslationCts.Token;
            CancelTranslationBtn.Visibility = Visibility.Visible;

            try
            {
                string targetLang = LanguageComboBox.SelectedItem as string ?? "English";

                bool isFreeWeb = pname == "Free (No API Key)";
                if (string.IsNullOrWhiteSpace(apiKey) && !pname.Contains("Ollama") && !pname.Contains("Local") && !isFreeWeb)
                {
                    LogSystem($"ℹ️ No API key set for {pname}. Automatically falling back to Free Web Translation.");
                    pname = "Free (No API Key)";
                    isFreeWeb = true;
                }

                var requestStopwatch = System.Diagnostics.Stopwatch.StartNew();

                bool useAiVision = _configService.Config.EnableAiVision && !isFreeWeb;
                SetStatus(useAiVision ? "AI VISION OCR..." : "READING OCR...", useAiVision ? "#00F0FF" : "#FFD166");

                var ocrStopwatch = System.Diagnostics.Stopwatch.StartNew();
                var (recognizedText, usedVision) = await PerformHybridOcrAsync(bmp, pname, model, apiKey, ct);
                ocrStopwatch.Stop();
                double ocrMs = ocrStopwatch.Elapsed.TotalMilliseconds;

                if (string.IsNullOrWhiteSpace(recognizedText) || !OcrService.IsTextLegible(recognizedText))
                {
                    if (useAiVision)
                    {
                        LogWarning("⚠️ No readable dialogue text detected in the dropped image with AI Vision OCR.");
                    }
                    else
                    {
                        LogWarning("⚠️ No readable text detected in the dropped image using Regular OCR. (Tip: Turn ON 'AI Vision OCR' in the sidebar for Thai, handwriting, and complex fonts).");
                    }
                    return;
                }

                // Log the real captured original text so user sees it in CAPTURED ORIGINAL
                LogOriginal(recognizedText);

                SetStatus("TRANSLATING...", "#FFD166");
                var streamCard = CreateStreamingTranslationCard();
                var transStopwatch = System.Diagnostics.Stopwatch.StartNew();

                string translation = await _aiService.TranslateTextAsync(recognizedText, targetLang, pname, model, apiKey, onChunk: streamCard.appendChunk, cancellationToken: ct);
                transStopwatch.Stop();
                requestStopwatch.Stop();

                double transMs = transStopwatch.Elapsed.TotalMilliseconds;
                double totalMs = requestStopwatch.Elapsed.TotalMilliseconds;

                _lastTranslation = translation;
                streamCard.finalizeText(translation, totalMs, ocrMs, transMs);
            }
                catch (OperationCanceledException)
                {
                    if (_userRequestedCancel)
                    {
                        SetStatus("CANCELLED", "#FF5F6D");
                        LogWarning("⏹ Translation cancelled by user.");
                    }
                    else
                    {
                        SetStatus("TIMED OUT", "#FFD166");
                        LogWarning($"⏱ Translation timed out after {timeoutSec}s. (You can increase the timeout slider in the sidebar).");
                    }
                }
                catch (Exception ex)
                {
                    LogError($"Error processing dropped image: {ex.Message}");
                }
                finally
                {
                    CancelTranslationBtn.Visibility = Visibility.Collapsed;
                    _activeTranslationCts?.Dispose();
                    _activeTranslationCts = null;
                    SetStatus("READY", "#00E5A0");
                }
        }

        // ===================== QUICK ACTIONS =====================
        private void OnOpenImageLensStudioClicked(object sender, RoutedEventArgs e)
        {
            OpenImageLensStudio();
        }

        public ImageLensWindow OpenImageLensStudio(IEnumerable<string>? initialFiles = null)
        {
            string currentProv = ProviderComboBox.SelectedItem as string ?? "";
            string currentModel = ModelComboBox.SelectedItem as string ?? "";
            string currentKey = ApiKeyPasswordBox.Password ?? ApiKeyTextBox.Text ?? "";

            if (_imageLensWindow == null || !_imageLensWindow.IsLoaded)
            {
                _imageLensWindow = new ImageLensWindow(_imageLensService, _configService, _aiService, currentProv, currentModel, currentKey)
                {
                    Owner = this
                };
                _imageLensWindow.Closed += (s, e) => { _imageLensWindow = null; };
            }
            else
            {
                _imageLensWindow.SetActiveProviderAndModel(currentProv, currentModel);
            }

            if (initialFiles != null && initialFiles.Any())
            {
                _imageLensWindow.AddImageFiles(initialFiles);
            }

            if (this.WindowState == WindowState.Minimized)
            {
                this.WindowState = WindowState.Normal;
            }

            _imageLensWindow.Show();
            if (_imageLensWindow.WindowState == WindowState.Minimized)
            {
                _imageLensWindow.WindowState = WindowState.Normal;
            }
            _imageLensWindow.Activate();
            _imageLensWindow.Topmost = true;
            _imageLensWindow.Topmost = false;
            _imageLensWindow.Focus();
            return _imageLensWindow;
        }

        public ImageLensWindow OpenImageLensStudioWithBitmap(System.Drawing.Bitmap bmp, string? customName = null)
        {
            var win = OpenImageLensStudio();
            win.AddCapturedBitmap(bmp, customName, autoTranslate: true);
            return win;
        }

        private void OnAddLanguageClicked(object sender, RoutedEventArgs e)
        {
            var dialog = new AddLanguageDialog(_configService) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                var allLangs = _configService.GetAllLanguages().Keys.ToList();
                LanguageComboBox.ItemsSource = allLangs;
                LanguageComboBox.SelectedItem = dialog.AddedLanguageName;
                LogSuccess($"Added custom language: {dialog.AddedLanguageName} ({dialog.AddedLanguageCode})");
            }
        }

        private void OnChangeHotkeyClicked(object sender, RoutedEventArgs e)
        {
            var dialog = new HotkeyRecorderDialog(_configService.Config.TranslateHotkey) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                _configService.Config.TranslateHotkey = dialog.RecordedHotkey;
                _configService.SaveConfig();
                ApplyHotkeys();
                LogSuccess($"Global shortcut updated to: {dialog.RecordedHotkey.ToUpperInvariant()}");
            }
        }

        private async void OnQuickPingClicked(object sender, RoutedEventArgs e)
        {
            string pname = ProviderComboBox.SelectedItem as string ?? "Mistral";
            string model = ModelComboBox.SelectedItem as string ?? "";
            string apiKey = _isKeyVisible ? ApiKeyTextBox.Text.Trim() : ApiKeyPasswordBox.Password.Trim();

            SetStatus("TESTING LATENCY...", "#FFD166");
            var (success, latencyMs, reply, error) = await _aiService.TestConnectionWithLatencyAsync(pname, model, apiKey);

            if (success)
            {
                string speedDesc = latencyMs < 400 ? "⚡ Ultra Fast" : latencyMs < 1200 ? "🚀 Fast" : "⏳ Normal";
                SetStatus($"ONLINE ({latencyMs}ms)", "#00E5A0");
                LogSuccess($"Connection to {pname} verified ({speedDesc} - {latencyMs}ms). AI response: \"{reply}\"");
            }
            else
            {
                SetStatus("OFFLINE", "#FF5F6D");
                LogError($"Connection to {pname} failed: {error}");
            }
        }

        private void LogTranslation(string translated, double? elapsedMs = null)
        {
            _lastTranslation = translated;
            var border = new Border
            {
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#152520")),
                BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 2, 0, 10)
            };

            var sp = new StackPanel();
            var headerGrid = new Grid();
            headerGrid.Children.Add(new TextBlock
            {
                Text = "AI TRANSLATION:",
                FontWeight = FontWeights.Bold,
                FontSize = Math.Max(9, GetLogFontSize() - 3),
                Tag = "LogHeader",
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                Margin = new Thickness(0, 0, 0, 4)
            });

            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

            if (_configService.Config.ShowResponseTime && elapsedMs.HasValue && elapsedMs.Value > 0)
            {
                var timeBadge = new Border
                {
                    Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#152822")),
                    BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 2, 6, 2),
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Cursor = Cursors.Hand
                };
                ToolTipService.SetInitialShowDelay(timeBadge, 0);
                ToolTipService.SetShowDuration(timeBadge, 45000);
                ToolTipService.SetBetweenShowDelay(timeBadge, 0);

                timeBadge.MouseEnter += (s, e) =>
                {
                    timeBadge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1D3B31"));
                    timeBadge.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#33FFBA"));
                };
                timeBadge.MouseLeave += (s, e) =>
                {
                    timeBadge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#152822"));
                    timeBadge.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0"));
                };

                var timeText = new TextBlock
                {
                    Text = $"⏱️ {FormatDuration(elapsedMs.Value)}",
                    Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                    FontSize = Math.Max(9, GetLogFontSize() - 3),
                    FontWeight = FontWeights.SemiBold,
                    IsHitTestVisible = false
                };
                timeBadge.Child = timeText;

                string ttText = $"• Total Duration: {FormatDuration(elapsedMs.Value)}\n\n💡 Click badge to log breakdown";
                timeBadge.ToolTip = CreateDarkToolTip(ttText, "⏱️ Response Time Breakdown", "#00E5A0");

                timeBadge.MouseDown += (s, e) =>
                {
                    LogSystem($"⏱️ Response Time: Total {FormatDuration(elapsedMs.Value)}");
                };

                btnPanel.Children.Add(timeBadge);
            }

            var speakBtn = new Button
            {
                Content = "🔊 Speak",
                Background = Brushes.Transparent,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                FontSize = Math.Max(9, GetLogFontSize() - 2),
                Tag = "LogBtn",
                Margin = new Thickness(0, 0, 8, 0)
            };
            speakBtn.Click += (s, e) => { SpeechService.SpeakTextAsync(translated); };

            var copyBtn = new Button
            {
                Content = "📋 Copy",
                Background = Brushes.Transparent,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                FontSize = Math.Max(9, GetLogFontSize() - 2),
                Tag = "LogBtn"
            };
            copyBtn.Click += (s, e) => { try { Clipboard.SetText(translated); } catch { } };

            btnPanel.Children.Add(speakBtn);
            btnPanel.Children.Add(copyBtn);
            headerGrid.Children.Add(btnPanel);

            sp.Children.Add(headerGrid);
            sp.Children.Add(new TextBlock
            {
                Text = translated,
                Foreground = Brushes.White,
                FontFamily = GetLogFontFamily(),
                FontSize = GetLogFontSize(),
                Tag = "LogContent",
                TextWrapping = TextWrapping.Wrap
            });
            border.Child = sp;

            LogStreamPanel.Children.Add(border);
            ScrollToBottom();
        }

        private void LogChatBubble(string sender, string content, bool isUser)
        {
            var border = new Border
            {
                Background = isUser
                    ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3A3065"))
                    : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#18182D")),
                BorderBrush = isUser
                    ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6C63FF"))
                    : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252545")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(isUser ? 50 : 0, 4, isUser ? 0 : 50, 4),
                HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                MaxWidth = 620
            };

            var sp = new StackPanel();
            var headerGrid = new Grid();
            headerGrid.Children.Add(new TextBlock
            {
                Text = sender.ToUpperInvariant(),
                FontWeight = FontWeights.Bold,
                FontSize = Math.Max(9, GetLogFontSize() - 3),
                Tag = "LogHeader",
                Foreground = isUser ? Brushes.White : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                Margin = new Thickness(0, 0, 0, 4)
            });

            if (!isUser)
            {
                var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

                var speakBtn = new Button
                {
                    Content = "🔊 Speak",
                    Background = Brushes.Transparent,
                    Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                    BorderThickness = new Thickness(0),
                    Cursor = Cursors.Hand,
                    FontSize = Math.Max(9, GetLogFontSize() - 2),
                    Tag = "LogBtn",
                    Margin = new Thickness(0, 0, 8, 0)
                };
                speakBtn.Click += (s, e) => { SpeechService.SpeakTextAsync(content); };

                var copyBtn = new Button
                {
                    Content = "📋 Copy",
                    Background = Brushes.Transparent,
                    Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                    BorderThickness = new Thickness(0),
                    Cursor = Cursors.Hand,
                    FontSize = Math.Max(9, GetLogFontSize() - 2),
                    Tag = "LogBtn"
                };
                copyBtn.Click += (s, e) => { try { Clipboard.SetText(content); } catch { } };

                btnPanel.Children.Add(speakBtn);
                btnPanel.Children.Add(copyBtn);
                headerGrid.Children.Add(btnPanel);
            }

            sp.Children.Add(headerGrid);
            sp.Children.Add(new TextBlock
            {
                Text = content,
                Foreground = Brushes.White,
                FontFamily = GetLogFontFamily(),
                FontSize = GetLogFontSize(),
                Tag = "LogContent",
                TextWrapping = TextWrapping.Wrap
            });
            border.Child = sp;

            LogStreamPanel.Children.Add(border);
            ScrollToBottom();
        }

        private void ScrollToBottom()
        {
            MainScrollViewer.ScrollToEnd();
        }

        private void SetStatus(string text, string hexColor)
        {
            if (LocalizationService.Instance.IsThai)
            {
                text = text switch
                {
                    "READY" => "พร้อมใช้งาน",
                    "CANCELLING..." => "กำลังยกเลิก...",
                    "CANCELLED" => "ยกเลิกแล้ว",
                    "SNIPPING..." => "กำลังจับภาพ...",
                    "AI VISION TRANSLATING..." => "กำลังแปลด้วย AI วิชั่น...",
                    "READING OCR..." => "กำลังอ่าน OCR...",
                    "TRANSLATING..." => "กำลังแปลภาษา...",
                    "TIMED OUT" => "หมดเวลาเชื่อมต่อ",
                    "AI VISION OCR..." => "AI กำลังอ่านตัวอักษร...",
                    "AI IS THINKING..." => "AI กำลังคิด...",
                    "TESTING LATENCY..." => "กำลังทดสอบปิง...",
                    "OFFLINE" => "ออฟไลน์",
                    _ => text.StartsWith("ONLINE") ? text.Replace("ONLINE", "ออนไลน์") : text
                };
            }
            StatusLabel.Text = text;
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hexColor));
            StatusLabel.Foreground = brush;
            StatusDot.Foreground = brush;
        }

        private void OnLanguageToggleClicked(object sender, RoutedEventArgs e)
        {
            LocalizationService.Instance.ToggleLanguage();
            LogSystem(LocalizationService.Instance.IsThai
                ? "🌐 สลับภาษาเมนูเป็น: ภาษาไทย (Thai)"
                : "🌐 Switched UI language to: English");
        }

        public void ApplyLocalization()
        {
            var loc = LocalizationService.Instance;
            bool isTh = loc.IsThai;

            // 1. Title bar quick toggle
            if (LanguageToggleBtn != null)
            {
                LanguageToggleBtn.Content = isTh ? "🌐 EN" : "🌐 ไทย";
                LanguageToggleBtn.ToolTip = isTh ? "Click to switch to English" : "คลิกเพื่อสลับเป็นภาษาไทย (Switch to Thai)";
            }
            if (MangaStudioNavBtn != null)
            {
                MangaStudioNavBtn.Content = loc.T("Manga_Studio", "📖 Manga Studio");
                MangaStudioNavBtn.ToolTip = loc.T("Manga_Studio_Tooltip", "Open Manga & Image Lens Studio (Google Lens overlays, speech bubble inpainting, batch pages)");
            }

            // 2. Mode controls
            if (ModeTranslateBtn != null) ModeTranslateBtn.Content = loc.T("Mode_Translate", "🔤 Translate");
            if (ModeChatBtn != null) ModeChatBtn.Content = loc.T("Mode_Chat", "💬 Chat");

            // 3. Quick AI Setup Card
            if (QuickSetupTitleText != null) QuickSetupTitleText.Text = loc.T("Quick_Setup_Title", "✨ 100% Free AI Setup");
            if (QuickSetupDescText != null) QuickSetupDescText.Text = loc.T("Quick_Setup_Desc", "Get Google Gemini's free API key in 30 seconds for smart game dialogue & lore translation (No credit card required).");
            if (QuickSetupGetKeyBtn != null) QuickSetupGetKeyBtn.Content = loc.T("Quick_Setup_Get_Key", "1. Get Free Key from Google ↗");
            if (QuickKeyInputBox != null && (QuickKeyInputBox.Text == "Paste AI Studio Key..." || QuickKeyInputBox.Text == "วางคีย์ AI Studio ที่นี่..."))
            {
                QuickKeyInputBox.Text = loc.T("Quick_Setup_Placeholder", "Paste AI Studio Key...");
            }
            if (ActivateQuickKeyBtn != null) ActivateQuickKeyBtn.Content = loc.T("Quick_Setup_Activate", "⚡ Activate");
            if (QuickKeySuccessLabel != null) QuickKeySuccessLabel.Text = loc.T("Quick_Setup_Success", "✅ Gemini AI Active!");

            // 4. Simple Engine Card
            if (EngineHeaderLabel != null) EngineHeaderLabel.Text = loc.T("Engine_Header", "TRANSLATION ENGINE");
            if (SimpleChangeEngineBtn != null) SimpleChangeEngineBtn.Content = loc.T("Engine_Change", "Change");

            // 5. Pro Provider Settings
            if (ProProviderLabel != null) ProProviderLabel.Text = loc.T("Pro_Provider_Header", "AI PROVIDER");
            if (ProModelLabel != null) ProModelLabel.Text = loc.T("Pro_Model_Header", "MODEL");
            if (ProKeyLabel != null) ProKeyLabel.Text = loc.T("Pro_Key_Header", "API KEY");
            if (SaveKeyBtn != null) SaveKeyBtn.Content = loc.T("Pro_Save_Key", "💾 Save Key");
            if (PingBtn != null) PingBtn.Content = loc.T("Pro_Ping", "⚡ Ping");
            if (ProvidersBtn != null) ProvidersBtn.Content = loc.T("Pro_Providers_Btn", "⚙ Providers");

            // 6. Translate settings
            if (AiVisionHeaderLabel != null) AiVisionHeaderLabel.Text = loc.T("Vision_Header", "AI VISION OCR");
            if (TargetLangLabel != null) TargetLangLabel.Text = loc.T("Target_Lang_Header", "TARGET LANGUAGE");
            if (AddLanguageBtn != null) AddLanguageBtn.Content = loc.T("Btn_Add_Lang", "+ Add");
            if (GlobalHotkeyLabel != null) GlobalHotkeyLabel.Text = loc.T("Hotkey_Header", "GLOBAL HOTKEY");
            if (ChangeHotkeyBtn != null) ChangeHotkeyBtn.Content = loc.T("Btn_Change_Hotkey", "⌨ Change");
            if (HotkeyDisplayBtn != null) HotkeyDisplayBtn.Content = loc.T("Btn_Snip_Now", "🎯 Trigger Snip Now");
            if (LoreGlossaryLabel != null) LoreGlossaryLabel.Text = loc.T("Glossary_Header", "📖 LORE GLOSSARY");
            if (EnableGlossaryCheckBox != null) EnableGlossaryCheckBox.Content = loc.T("Glossary_Active", "Active");
            if (ManageGlossaryBtn != null) ManageGlossaryBtn.Content = loc.T("Glossary_Manage", "📖 Manage Glossary Terms");
            if (PromptStyleLabel != null) PromptStyleLabel.Text = loc.T("Prompt_Style_Header", "PROMPT STYLE");
            if (EditPromptsBtn != null) EditPromptsBtn.Content = loc.T("Btn_Edit_Prompts", "✏ Edit Prompts");
            if (TimeoutLabel != null) TimeoutLabel.Text = loc.T("Timeout_Header", "TIMEOUT");
            if (ShowResponseTimeCheckBox != null)
            {
                ShowResponseTimeCheckBox.Content = loc.T("Show_Response_Time", "⏱️ Show Response Time");
                ShowResponseTimeCheckBox.ToolTip = loc.T("Show_Response_Time_Tooltip", "Display the time it took to print output counting from sending the request (e.g. ⏱️ 1.24s)");
            }

            // 7. Auto-translate settings
            if (AutoTranslateHeaderLabel != null) AutoTranslateHeaderLabel.Text = loc.T("Auto_Translate_Header", "⚡ AUTO-TRANSLATE AREA");
            if (CheckIntervalLabel != null) CheckIntervalLabel.Text = loc.T("Auto_Interval_Label", "CHECK INTERVAL");
            if (OverlayButtonSizeTitleLabel != null) OverlayButtonSizeTitleLabel.Text = loc.T("Auto_Button_Size", "OVERLAY BUTTON SIZE");

            // 8. Chat mode settings
            if (ActiveSessionTitleLabel != null) ActiveSessionTitleLabel.Text = loc.T("Active_Session_Header", "ACTIVE SESSION");
            if (ManageSessionsBtn != null) ManageSessionsBtn.Content = loc.T("Btn_Manage_Sessions", "🗂 Manage Sessions");
            if (SessionMemoryTitleLabel != null) SessionMemoryTitleLabel.Text = loc.T("Session_Memory_Header", "SESSION MEMORY");
            if (SaveMemoryBtn != null) SaveMemoryBtn.Content = loc.T("Btn_Save_Memory", "💾 Save Memory");

            // 9. Bottom quick actions
            if (VisualsBtn != null) VisualsBtn.Content = loc.T("Quick_Visuals", "🎨 Visuals");
            if (GlossaryBtn != null) GlossaryBtn.Content = loc.T("Quick_Glossary", "📖 Glossary");
            if (ContextBtn != null) ContextBtn.Content = loc.T("Quick_Context", "⚙ Context");
            if (GuideBtn != null) GuideBtn.Content = loc.T("Quick_Guide", "📖 Guide");

            // 10. Direct translate input
            if (QuickTranslateTextBox != null)
            {
                QuickTranslateTextBox.ToolTip = isTh
                    ? "พิมพ์หรือวางข้อความเพื่อแปลภาษาทันที (Enter แปล, Shift+Enter ขึ้นบรรทัดใหม่)..."
                    : "Type or paste text to translate directly (Enter to translate, Shift+Enter for newline)...";
            }
            if (PasteAndTranslateBtn != null) PasteAndTranslateBtn.Content = isTh ? "📋 วาง" : "📋 Paste";
            if (QuickTranslateBtn != null) QuickTranslateBtn.Content = isTh ? "แปลภาษา ▶" : "Translate ▶";

            // 11. Chat input
            if (ChatInputTextBox != null)
            {
                ChatInputTextBox.ToolTip = loc.T("Chat_Input_Placeholder", "Enter to send • Shift+Enter for newline");
            }
            if (SendChatBtn != null) SendChatBtn.Content = loc.T("Btn_Send", "Send ▶");

            // 12. Bottom status strip
            if (CancelTranslationBtn != null) CancelTranslationBtn.Content = loc.T("Btn_Cancel", "⏹ Cancel");
            if (CopyLastBtn != null) CopyLastBtn.Content = loc.T("Log_Copy_Last", "Copy Last");
            if (ClearLogBtn != null) ClearLogBtn.Content = loc.T("Log_Clear", "Clear");
            if (StatusLabel != null && (StatusLabel.Text == "READY" || StatusLabel.Text == "พร้อมใช้งาน"))
            {
                StatusLabel.Text = loc.T("Status_Ready", "READY");
            }

            // 13. Dynamic card states & hints
            UpdateSimpleProModeUi(_configService.Config.SimpleMode);
            UpdateSimpleEngineStatusText();
            UpdateAiVisionButtonUi(_configService.Config.EnableAiVision);
            UpdateAutoTranslateUi(_autoTranslateService.IsRunning, _autoTranslateService.MonitoredRegion);

            if (HotkeyHintText != null)
            {
                string hk = _configService.Config.TranslateHotkey.ToUpperInvariant();
                HotkeyHintText.Text = isTh ? $"ปุ่มลัด: {hk} (เปิดใช้งาน)" : $"Shortcut: {hk} (Active)";
            }
        }

        // ===================== ACTION BUTTONS =====================
        public void CopyLastTranslationToClipboard()
        {
            if (!string.IsNullOrEmpty(_lastTranslation))
            {
                try { Clipboard.SetText(_lastTranslation); } catch { }
                LogSuccess("📋 Copied last translation to clipboard.");
            }
            else
            {
                LogWarning("⚠️ Nothing to copy yet — translate something first.");
            }
        }

        private void OnCopyLastClicked(object sender, RoutedEventArgs e)
        {
            CopyLastTranslationToClipboard();
        }

        private void OnClearLogClicked(object sender, RoutedEventArgs e)
        {
            LogStreamPanel.Children.Clear();
        }

        private void OnSaveMemoryClicked(object sender, RoutedEventArgs e)
        {
            _contextManager.SetSessionSummary(SessionMemoryBox.Text.Trim());
            LogSuccess("Session memory summary updated.");
        }

        private void OnSwapSidebarClicked(object sender, RoutedEventArgs e)
        {
            string current = _configService.Config.Theme.SidebarPosition;
            _configService.Config.Theme.SidebarPosition = (current == "left") ? "right" : "left";
            _configService.SaveConfig();
            UpdateSidebarPosition();
        }

        // Dialog Openers
        private void OnOpenProvidersClicked(object sender, RoutedEventArgs e)
        {
            var dialog = new ProviderDialog(_configService, _aiService) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                LoadUiFromConfig();
            }
        }

        private void OnOpenSessionsClicked(object sender, RoutedEventArgs e)
        {
            var dialog = new SessionDialog(_configService, _aiService) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                ActiveSessionLabel.Text = _configService.SessionsData.CurrentSession;
                SessionMemoryBox.Text = _contextManager.GetSessionSummary();
                LogSuccess($"Switched to session: {_configService.SessionsData.CurrentSession}");
            }
        }

        private void OnOpenPromptsClicked(object sender, RoutedEventArgs e)
        {
            var dialog = new PromptEditorDialog(_configService) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                PromptComboBox.ItemsSource = _configService.Config.CustomPrompts.Keys.ToList();
                PromptComboBox.SelectedItem = _configService.Config.SelectedPromptName;
            }
        }

        private void OnOpenAppearanceClicked(object sender, RoutedEventArgs e)
        {
            var dialog = new AppearanceDialog(_configService, () => ApplyTheme()) { Owner = this };
            dialog.ShowDialog();
            ApplyHotkeys();
        }

        private void OnOpenContextSettingsClicked(object sender, RoutedEventArgs e)
        {
            var dialog = new ContextSettingsDialog(_configService) { Owner = this };
            dialog.ShowDialog();
        }

        private void OnOpenGuideClicked(object sender, RoutedEventArgs e)
        {
            var dialog = new GuideDialog { Owner = this };
            dialog.ShowDialog();
        }

        // Window Controls
        private void OnMinimizeClicked(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void OnMaximizeClicked(object sender, RoutedEventArgs e) =>
            WindowState = (WindowState == WindowState.Maximized) ? WindowState.Normal : WindowState.Maximized;
        private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();

        protected override void OnClosed(EventArgs e)
        {
            _autoTranslateService?.Stop();
            _autoTranslateOverlayWindow?.Close();
            _hotkeyService?.Dispose();
            base.OnClosed(e);
        }
    }
}
