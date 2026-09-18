using System.Windows;
using System.Windows.Input;

namespace TheOneTranslator.Views.Dialogs
{
    public partial class InputDialog : Window
    {
        public string ResponseText => InputTextBox.Text.Trim();

        public InputDialog(string title, string prompt, string defaultText = "")
        {
            InitializeComponent();
            Title = title;
            PromptLabel.Text = prompt;
            InputTextBox.Text = defaultText;

            Loaded += (s, e) =>
            {
                InputTextBox.Focus();
                InputTextBox.SelectAll();
            };
        }

        private void OnOkClicked(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void OnCancelClicked(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void OnInputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                DialogResult = true;
                Close();
            }
            else if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
            }
        }

        public static string? Prompt(Window owner, string title, string prompt, string defaultText = "")
        {
            var dlg = new InputDialog(title, prompt, defaultText) { Owner = owner };
            return dlg.ShowDialog() == true ? dlg.ResponseText : null;
        }
    }
}
