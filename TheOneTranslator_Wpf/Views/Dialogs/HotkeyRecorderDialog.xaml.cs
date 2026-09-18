using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;

namespace TheOneTranslator.Views.Dialogs
{
    public partial class HotkeyRecorderDialog : Window
    {
        public string RecordedHotkey { get; private set; } = "Ctrl+Shift+S";

        public HotkeyRecorderDialog(string currentHotkey)
        {
            InitializeComponent();
            RecordedHotkey = currentHotkey;
            KeyDisplayLabel.Text = currentHotkey.ToUpperInvariant();
            SaveButton.IsEnabled = true;

            Loaded += (s, e) => Focus();
        }

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            e.Handled = true;

            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.LeftCtrl || key == Key.RightCtrl ||
                key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LeftShift || key == Key.RightShift ||
                key == Key.LWin || key == Key.RWin)
            {
                // Just modifier pressed
                return;
            }

            var parts = new List<string>();
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
            if ((Keyboard.Modifiers & ModifierKeys.Windows) != 0) parts.Add("Win");

            parts.Add(key.ToString());

            RecordedHotkey = string.Join("+", parts);
            KeyDisplayLabel.Text = RecordedHotkey.ToUpperInvariant();
            SaveButton.IsEnabled = true;
        }

        private void OnResetDefaultClicked(object sender, RoutedEventArgs e)
        {
            RecordedHotkey = "Ctrl+Shift+S";
            KeyDisplayLabel.Text = "CTRL+SHIFT+S";
            SaveButton.IsEnabled = true;
        }

        private void OnSaveClicked(object sender, RoutedEventArgs e)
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
