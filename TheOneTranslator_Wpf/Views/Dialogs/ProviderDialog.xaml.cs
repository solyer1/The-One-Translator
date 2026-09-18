using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TheOneTranslator.Models;
using TheOneTranslator.Services;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace TheOneTranslator.Views.Dialogs
{
    public partial class ProviderDialog : Window
    {
        private readonly ConfigService _configService;
        private readonly AiService _aiService;
        private bool _isPasswordVisible = false;
        private bool _isInitialized = false;

        public ProviderDialog(ConfigService configService, AiService aiService)
        {
            _configService = configService;
            _aiService = aiService;

            InitializeComponent();
            TemperatureSlider.Value = _configService.Config.ContextConfig.Temperature;
            TemperatureLabel.Text = $"{_configService.Config.ContextConfig.Temperature:0.00}";
            LoadProvidersList();
            _isInitialized = true;
        }

        private void OnTemperatureChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_isInitialized || TemperatureLabel == null) return;
            TemperatureLabel.Text = $"{TemperatureSlider.Value:0.00}";
            _configService.Config.ContextConfig.Temperature = Math.Round(TemperatureSlider.Value, 2);
        }

        private void LoadProvidersList()
        {
            var list = new List<string>();

            // Built-in providers
            string[] builtins = { "Mistral", "OpenAI", "DeepSeek", "Claude", "Gemini", "Groq", "OpenRouter", "Ollama (Local)", "LM Studio (Local)", "Together AI", "xAI (Grok)" };
            foreach (var b in builtins)
            {
                if (_configService.Config.Providers.ContainsKey(b) || !list.Contains(b))
                {
                    list.Add(b);
                }
            }

            // Custom providers
            foreach (var cp in _configService.Config.CustomProviders.Keys)
            {
                if (!list.Contains(cp)) list.Add(cp);
            }

            ProvidersListBox.ItemsSource = list;
            if (list.Count > 0)
            {
                ProvidersListBox.SelectedIndex = 0;
            }
        }

        private void OnProviderSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ProvidersListBox.SelectedItem is not string pname) return;

            ConnectionStatusLabel.Text = "";
            SelectedProviderTitle.Text = $"{pname} Settings";

            string key = "";
            string selModel = "";
            string baseUrl = "";
            string type = "openai_compat";
            List<string> models = new();

            if (_configService.Config.CustomProviders.TryGetValue(pname, out var cp))
            {
                type = cp.Type;
                baseUrl = cp.BaseUrl;
                key = cp.ApiKey;
                selModel = cp.SelectedModel;
                models = cp.Models;
                BaseUrlBox.IsReadOnly = false;
            }
            else
            {
                var info = _aiService.GetProviderInfo(pname);
                type = info.type;
                baseUrl = info.baseUrl;
                BaseUrlBox.IsReadOnly = true;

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

            // Set Type combo
            int typeIdx = type switch
            {
                "claude" => 1,
                "gemini" => 2,
                _ => 0
            };
            ApiTypeComboBox.SelectedIndex = typeIdx;

            BaseUrlBox.Text = baseUrl;
            ApiKeyPasswordBox.Password = key;
            ApiKeyTextBox.Text = key;

            ModelsTextBox.Text = string.Join(Environment.NewLine, models);
            ModelComboBox.ItemsSource = models;
            ModelComboBox.SelectedItem = models.Contains(selModel) ? selModel : models.FirstOrDefault();
        }

        private void OnToggleVisibility(object sender, RoutedEventArgs e)
        {
            _isPasswordVisible = !_isPasswordVisible;
            if (_isPasswordVisible)
            {
                ApiKeyTextBox.Text = ApiKeyPasswordBox.Password;
                ApiKeyPasswordBox.Visibility = Visibility.Collapsed;
                ApiKeyTextBox.Visibility = Visibility.Visible;
                ToggleVisibilityBtn.Content = "🔒";
            }
            else
            {
                ApiKeyPasswordBox.Password = ApiKeyTextBox.Text;
                ApiKeyTextBox.Visibility = Visibility.Collapsed;
                ApiKeyPasswordBox.Visibility = Visibility.Visible;
                ToggleVisibilityBtn.Content = "👁";
            }
        }

        private async void OnAutoFetchModelsClicked(object sender, RoutedEventArgs e)
        {
            if (ProvidersListBox.SelectedItem is not string pname) return;

            string key = _isPasswordVisible ? ApiKeyTextBox.Text.Trim() : ApiKeyPasswordBox.Password.Trim();
            string url = BaseUrlBox.Text.Trim();

            ConnectionStatusLabel.Text = "Fetching models...";
            ConnectionStatusLabel.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFD166"));

            try
            {
                var discovered = await _aiService.FetchAvailableModelsAsync(pname, url, key);
                if (discovered.Count > 0)
                {
                    ModelsTextBox.Text = string.Join(Environment.NewLine, discovered);
                    ModelComboBox.ItemsSource = discovered;
                    ModelComboBox.SelectedIndex = 0;

                    ConnectionStatusLabel.Text = $"✔ Discovered {discovered.Count} models";
                    ConnectionStatusLabel.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0"));
                }
                else
                {
                    ConnectionStatusLabel.Text = "⚠️ No models found at /models";
                    ConnectionStatusLabel.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFD166"));
                }
            }
            catch (Exception ex)
            {
                ConnectionStatusLabel.Text = "❌ Auto-fetch failed";
                ConnectionStatusLabel.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF5F6D"));
                MessageBox.Show($"Could not auto-fetch models:\n{ex.Message}", "Auto-Fetch", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void OnTestConnectionClicked(object sender, RoutedEventArgs e)
        {
            if (ProvidersListBox.SelectedItem is not string pname) return;

            string key = _isPasswordVisible ? ApiKeyTextBox.Text.Trim() : ApiKeyPasswordBox.Password.Trim();
            string model = ModelComboBox.SelectedItem as string ?? "";

            ConnectionStatusLabel.Text = "Testing...";
            ConnectionStatusLabel.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFD166"));

            var (success, latencyMs, reply, error) = await _aiService.TestConnectionWithLatencyAsync(pname, model, key);

            if (success)
            {
                string speedDesc = latencyMs < 400 ? "⚡ Ultra Fast" : latencyMs < 1200 ? "🚀 Fast" : "⏳ Normal";
                string colorHex = latencyMs < 400 ? "#00E5A0" : latencyMs < 1200 ? "#FFD166" : "#FFA500";
                ConnectionStatusLabel.Text = $"{speedDesc} ({latencyMs}ms)";
                ConnectionStatusLabel.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colorHex));
                MessageBox.Show($"Connection test succeeded!\n\nSpeed: {speedDesc} ({latencyMs} ms)\nResponse: {reply}", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                ConnectionStatusLabel.Text = "❌ Failed";
                ConnectionStatusLabel.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF5F6D"));
                MessageBox.Show(error, "Test Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OnSaveProviderClicked(object sender, RoutedEventArgs e)
        {
            if (ProvidersListBox.SelectedItem is not string pname) return;

            string key = _isPasswordVisible ? ApiKeyTextBox.Text.Trim() : ApiKeyPasswordBox.Password.Trim();
            string model = ModelComboBox.SelectedItem as string ?? "";
            var models = ModelsTextBox.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                                           .Select(m => m.Trim()).Where(m => !string.IsNullOrEmpty(m)).Distinct().ToList();

            if (_configService.Config.CustomProviders.TryGetValue(pname, out var cp))
            {
                cp.ApiKey = key;
                cp.SelectedModel = model;
                cp.Models = models;
                cp.BaseUrl = BaseUrlBox.Text.Trim();
                cp.Type = ApiTypeComboBox.SelectedIndex switch
                {
                    1 => "claude",
                    2 => "gemini",
                    _ => "openai_compat"
                };
            }
            else
            {
                if (!_configService.Config.Providers.ContainsKey(pname))
                {
                    _configService.Config.Providers[pname] = new ProviderSettings();
                }
                _configService.Config.Providers[pname].ApiKey = key;
                _configService.Config.Providers[pname].SelectedModel = model;
                _configService.Config.ProviderModels[pname] = models;
            }

            _configService.SaveConfig();
            ModelComboBox.ItemsSource = models;
            ModelComboBox.SelectedItem = model;

            ConnectionStatusLabel.Text = "✔ Saved";
            ConnectionStatusLabel.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0"));
        }

        private void OnShowAddCustomClicked(object sender, RoutedEventArgs e)
        {
            string? name = InputDialog.Prompt(this, "New Provider", "Enter name for custom provider (e.g. LocalAI, RouterAI):", "My Provider")?.Trim();
            if (string.IsNullOrEmpty(name)) return;

            if (!_configService.Config.CustomProviders.ContainsKey(name) && !_configService.Config.Providers.ContainsKey(name))
            {
                _configService.Config.CustomProviders[name] = new CustomProviderInfo
                {
                    Type = "openai_compat",
                    BaseUrl = "http://localhost:11434/v1",
                    DefaultModel = "llama3",
                    Models = new List<string> { "llama3" },
                    SelectedModel = "llama3"
                };
                _configService.SaveConfig();
                LoadProvidersList();
                ProvidersListBox.SelectedItem = name;
            }
        }

        private void OnDeleteCustomClicked(object sender, RoutedEventArgs e)
        {
            if (ProvidersListBox.SelectedItem is string pname && _configService.Config.CustomProviders.ContainsKey(pname))
            {
                if (MessageBox.Show($"Delete custom provider '{pname}'?", "Confirm Delete", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    _configService.Config.CustomProviders.Remove(pname);
                    _configService.SaveConfig();
                    LoadProvidersList();
                }
            }
            else
            {
                MessageBox.Show("Cannot delete built-in providers.", "Notice", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void OnDoneClicked(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }
    }
}
