using System.Linq;
using System.Windows;
using System.Windows.Controls;
using TheOneTranslator.Services;

namespace TheOneTranslator.Views.Dialogs
{
    public partial class PromptEditorDialog : Window
    {
        private readonly ConfigService _configService;

        public PromptEditorDialog(ConfigService configService)
        {
            InitializeComponent();
            _configService = configService;

            LoadPrompts();
        }

        private void LoadPrompts()
        {
            var keys = _configService.Config.CustomPrompts.Keys.ToList();
            PromptsListBox.ItemsSource = keys;
            PromptsListBox.SelectedItem = _configService.Config.SelectedPromptName;
        }

        private void OnPromptSelected(object sender, SelectionChangedEventArgs e)
        {
            if (PromptsListBox.SelectedItem is not string pname) return;

            PromptTitleText.Text = $"Template Content: {pname}";
            if (_configService.Config.CustomPrompts.TryGetValue(pname, out var tpl))
            {
                PromptTemplateBox.Text = tpl;
            }
        }

        private void OnNewPromptClicked(object sender, RoutedEventArgs e)
        {
            string name = NewPromptNameBox.Text.Trim();
            if (string.IsNullOrEmpty(name)) return;

            if (!_configService.Config.CustomPrompts.ContainsKey(name))
            {
                _configService.Config.CustomPrompts[name] = "Translate the following text to {target_lang}:\n{text}";
                _configService.SaveConfig();
                LoadPrompts();
                PromptsListBox.SelectedItem = name;
                NewPromptNameBox.Text = "";
            }
        }

        private void OnDeletePromptClicked(object sender, RoutedEventArgs e)
        {
            if (PromptsListBox.SelectedItem is string pname)
            {
                if (pname == "Default Translation")
                {
                    MessageBox.Show("Cannot delete the Default Translation template.", "Protected", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                _configService.Config.CustomPrompts.Remove(pname);
                if (_configService.Config.SelectedPromptName == pname)
                {
                    _configService.Config.SelectedPromptName = "Default Translation";
                }
                _configService.SaveConfig();
                LoadPrompts();
            }
        }

        private void OnSaveClicked(object sender, RoutedEventArgs e)
        {
            if (PromptsListBox.SelectedItem is string pname)
            {
                _configService.Config.CustomPrompts[pname] = PromptTemplateBox.Text;
                _configService.Config.SelectedPromptName = pname;
                _configService.SaveConfig();
                MessageBox.Show("Prompt template saved successfully!", "Saved", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void OnCloseClicked(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }
    }
}
