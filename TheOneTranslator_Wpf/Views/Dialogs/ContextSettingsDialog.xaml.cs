using System.Windows;
using TheOneTranslator.Services;

namespace TheOneTranslator.Views.Dialogs
{
    public partial class ContextSettingsDialog : Window
    {
        private readonly ConfigService _configService;

        public ContextSettingsDialog(ConfigService configService)
        {
            _configService = configService;
            InitializeComponent();

            LoadSettings();
        }

        private void LoadSettings()
        {
            var cfg = _configService.Config.ContextConfig;

            if (cfg.ModeLimits.TryGetValue("chat", out int chatLim))
            {
                ChatLimitSlider.Value = chatLim;
            }
            if (cfg.ModeLimits.TryGetValue("translate", out int trLim))
            {
                TranslateLimitSlider.Value = trLim;
            }

            ResponseLimitSlider.Value = cfg.MaxResponseTokens;
            FilterCheckbox.IsChecked = cfg.EnableFiltering;
            SummaryCheckbox.IsChecked = cfg.EnableSummary;
        }

        private void OnChatLimitChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (ChatLimitLabel != null)
            {
                ChatLimitLabel.Text = $"{(int)e.NewValue}";
            }
        }

        private void OnTranslateLimitChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TranslateLimitLabel != null)
            {
                TranslateLimitLabel.Text = $"{(int)e.NewValue}";
            }
        }

        private void OnResponseLimitChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (ResponseLimitLabel != null)
            {
                ResponseLimitLabel.Text = $"{(int)e.NewValue}";
            }
        }

        private void OnSaveClicked(object sender, RoutedEventArgs e)
        {
            var cfg = _configService.Config.ContextConfig;
            cfg.ModeLimits["chat"] = (int)ChatLimitSlider.Value;
            cfg.ModeLimits["translate"] = (int)TranslateLimitSlider.Value;
            cfg.MaxResponseTokens = (int)ResponseLimitSlider.Value;
            cfg.EnableFiltering = FilterCheckbox.IsChecked == true;
            cfg.EnableSummary = SummaryCheckbox.IsChecked == true;

            _configService.SaveConfig();
            DialogResult = true;
            Close();
        }
    }
}
