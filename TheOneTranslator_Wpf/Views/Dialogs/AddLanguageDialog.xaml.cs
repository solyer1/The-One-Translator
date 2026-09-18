using System.Windows;
using TheOneTranslator.Services;

namespace TheOneTranslator.Views.Dialogs
{
    public partial class AddLanguageDialog : Window
    {
        private readonly ConfigService _configService;

        public string AddedLanguageName { get; private set; } = "";
        public string AddedLanguageCode { get; private set; } = "";

        public AddLanguageDialog(ConfigService configService)
        {
            InitializeComponent();
            _configService = configService;
            Loaded += (s, e) => LanguageNameBox.Focus();
        }

        private void OnAddClicked(object sender, RoutedEventArgs e)
        {
            string name = LanguageNameBox.Text.Trim();
            string code = LanguageCodeBox.Text.Trim();

            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show("Please enter a language name (e.g. Burmese, Tagalog).", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                LanguageNameBox.Focus();
                return;
            }

            if (string.IsNullOrWhiteSpace(code))
            {
                MessageBox.Show("Please enter a language code or tag (e.g. my, tl, uk).", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                LanguageCodeBox.Focus();
                return;
            }

            _configService.Config.CustomLanguages[name] = code;
            _configService.SaveConfig();

            AddedLanguageName = name;
            AddedLanguageCode = code;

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
