using System;
using System.Windows;
using System.Windows.Threading;
using TheOneTranslator.Services;

namespace TheOneTranslator.Views
{
    public partial class TranslationHudWindow : Window
    {
        private readonly DispatcherTimer _timer;
        private int _remainingSeconds;
        private bool _isPinned = false;

        public TranslationHudWindow(string translatedText, string originalText, int x, int y, int lifetimeSeconds = 8, bool showCopyClose = true)
        {
            InitializeComponent();

            TranslatedTextBox.Text = translatedText;
            if (!string.IsNullOrWhiteSpace(originalText))
            {
                OriginalText.Text = originalText;
                OriginalBorder.Visibility = Visibility.Visible;
            }

            if (!showCopyClose)
            {
                CopyAndCloseButton.Visibility = Visibility.Collapsed;
                KeepOpenButton.Visibility = Visibility.Collapsed;
            }

            // Position popup next to the selected rectangle
            Left = Math.Max(20, Math.Min(x, SystemParameters.VirtualScreenWidth - 560));
            Top = Math.Max(20, Math.Min(y, SystemParameters.VirtualScreenHeight - 360));

            _remainingSeconds = lifetimeSeconds;
            CountdownText.Text = $"⏱ {_remainingSeconds}s";

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (s, e) =>
            {
                if (_isPinned) return;
                _remainingSeconds--;
                if (_remainingSeconds <= 0)
                {
                    _timer.Stop();
                    Close();
                }
                else
                {
                    CountdownText.Text = $"⏱ {_remainingSeconds}s";
                }
            };

            if (_remainingSeconds > 0)
            {
                _timer.Start();
            }
            else
            {
                CountdownText.Visibility = Visibility.Collapsed;
            }
        }

        private void OnCopyAndCloseClicked(object sender, RoutedEventArgs e)
        {
            try { Clipboard.SetText(TranslatedTextBox.Text); } catch { }
            _timer.Stop();
            Close();
        }

        private void OnCopyOnlyClicked(object sender, RoutedEventArgs e)
        {
            try { Clipboard.SetText(TranslatedTextBox.Text); } catch { }
        }

        private void OnSpeakClicked(object sender, RoutedEventArgs e)
        {
            SpeechService.SpeakTextAsync(TranslatedTextBox.Text);
        }

        private void OnKeepOpenClicked(object sender, RoutedEventArgs e)
        {
            _isPinned = true;
            _timer.Stop();
            CountdownText.Visibility = Visibility.Collapsed;
            KeepOpenButton.Content = "📌 Pinned";
            KeepOpenButton.IsEnabled = false;
        }

        private void OnCloseClicked(object sender, RoutedEventArgs e)
        {
            _timer.Stop();
            Close();
        }
    }
}
