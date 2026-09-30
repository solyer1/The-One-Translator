using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using TheOneTranslator.Models;
using TheOneTranslator.Services;

namespace TheOneTranslator.Views.Dialogs
{
    public partial class SessionDialog : Window
    {
        private readonly ConfigService _configService;
        private readonly AiService? _aiService;

        public SessionDialog(ConfigService configService, AiService? aiService = null)
        {
            InitializeComponent();
            _configService = configService;
            _aiService = aiService;

            LoadSessionsList();
        }

        private async void OnAutoSummarizeClicked(object sender, RoutedEventArgs e)
        {
            if (SessionsListBox.SelectedItem is not string sname ||
                !_configService.SessionsData.Sessions.TryGetValue(sname, out var msgs) ||
                msgs.Count == 0)
            {
                MessageBox.Show("This session has no messages to summarize yet. Send some messages first!", "Notice", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (_aiService == null)
            {
                MessageBox.Show("AI Service is not available.", "Notice", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 1. Resolve selected active provider first (supports custom providers like Omniroute)
            string pname = _configService.Config.SelectedProvider;
            string model = "";
            string key = "";

            if (!string.IsNullOrWhiteSpace(pname))
            {
                if (_configService.Config.CustomProviders.TryGetValue(pname, out var cp))
                {
                    model = cp.SelectedModel;
                    key = cp.ApiKey;
                }
                else if (_configService.Config.Providers.TryGetValue(pname, out var ps))
                {
                    model = ps.SelectedModel;
                    key = ps.ApiKey;
                }
            }

            // 2. If no key, look through custom providers that have an API key configured
            if (string.IsNullOrWhiteSpace(key))
            {
                foreach (var (k, v) in _configService.Config.CustomProviders)
                {
                    if (!string.IsNullOrWhiteSpace(v.ApiKey))
                    {
                        pname = k;
                        model = v.SelectedModel;
                        key = v.ApiKey;
                        break;
                    }
                }
            }

            // 3. If still no key, look through standard providers that have an API key configured
            if (string.IsNullOrWhiteSpace(key))
            {
                foreach (var (k, v) in _configService.Config.Providers)
                {
                    if (!string.IsNullOrWhiteSpace(v.ApiKey))
                    {
                        pname = k;
                        model = v.SelectedModel;
                        key = v.ApiKey;
                        break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(pname)) pname = "Mistral";

            if (string.IsNullOrEmpty(key) && !pname.Contains("Ollama") && !pname.Contains("Local"))
            {
                MessageBox.Show($"Please configure an API key for {pname} to summarize conversations.", "Key Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                var summary = await _aiService.SummarizeSessionAsync(msgs, pname, model, key);
                if (!string.IsNullOrWhiteSpace(summary))
                {
                    _configService.Config.ContextConfig.SessionSummaries[sname] = summary;
                    _configService.SaveConfig();
                    MessageBox.Show($"Session Summary Generated and Saved:\n\n{summary}", "Summary Saved", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (System.Exception ex)
            {
                MessageBox.Show($"Failed to generate summary:\n{ex.Message}", "Summarize Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void LoadSessionsList()
        {
            var keys = _configService.SessionsData.Sessions.Keys.ToList();
            SessionsListBox.ItemsSource = keys;
            SessionsListBox.SelectedItem = _configService.SessionsData.CurrentSession;
        }

        private void OnSessionSelected(object sender, SelectionChangedEventArgs e)
        {
            if (SessionsListBox.SelectedItem is not string sname) return;

            HistoryHeader.Text = $"Session History: {sname}";
            if (_configService.SessionsData.Sessions.TryGetValue(sname, out var list))
            {
                MessagesItemsControl.ItemsSource = list;
            }
            else
            {
                MessagesItemsControl.ItemsSource = null;
            }
        }

        private void OnNewSessionClicked(object sender, RoutedEventArgs e)
        {
            string name = NewSessionBox.Text.Trim();
            if (string.IsNullOrEmpty(name)) return;

            if (!_configService.SessionsData.Sessions.ContainsKey(name))
            {
                _configService.SessionsData.Sessions[name] = new List<ChatMessage>();
                _configService.SessionsData.CurrentSession = name;
                _configService.SaveSessions();
                LoadSessionsList();
                NewSessionBox.Text = "";
            }
        }

        private void OnSwitchClicked(object sender, RoutedEventArgs e)
        {
            if (SessionsListBox.SelectedItem is string sname)
            {
                _configService.SessionsData.CurrentSession = sname;
                _configService.SaveSessions();
                DialogResult = true;
                Close();
            }
        }

        private void OnRenameClicked(object sender, RoutedEventArgs e)
        {
            if (SessionsListBox.SelectedItem is string oldName && oldName != "Default")
            {
                string newName = NewSessionBox.Text.Trim();
                if (string.IsNullOrEmpty(newName))
                {
                    MessageBox.Show("Type the new session name in the top input box and click Rename.", "Rename", MessageBoxButton.OK, MessageBoxImage.Information);
                    NewSessionBox.Text = oldName;
                    NewSessionBox.Focus();
                    NewSessionBox.SelectAll();
                    return;
                }

                if (newName != oldName && !_configService.SessionsData.Sessions.ContainsKey(newName))
                {
                    var msgs = _configService.SessionsData.Sessions[oldName];
                    _configService.SessionsData.Sessions.Remove(oldName);
                    _configService.SessionsData.Sessions[newName] = msgs;

                    if (_configService.SessionsData.CurrentSession == oldName)
                    {
                        _configService.SessionsData.CurrentSession = newName;
                    }
                    _configService.SaveSessions();
                    NewSessionBox.Text = "";
                    LoadSessionsList();
                    SessionsListBox.SelectedItem = newName;
                }
            }
        }

        private void OnDeleteClicked(object sender, RoutedEventArgs e)
        {
            if (SessionsListBox.SelectedItem is string sname && sname != "Default")
            {
                if (MessageBox.Show($"Are you sure you want to delete session '{sname}'?", "Confirm Delete",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    _configService.SessionsData.Sessions.Remove(sname);
                    if (_configService.SessionsData.CurrentSession == sname)
                    {
                        _configService.SessionsData.CurrentSession = "Default";
                    }
                    _configService.SaveSessions();
                    LoadSessionsList();
                }
            }
        }

        private void OnClearHistoryClicked(object sender, RoutedEventArgs e)
        {
            if (SessionsListBox.SelectedItem is string sname)
            {
                if (_configService.SessionsData.Sessions.ContainsKey(sname))
                {
                    _configService.SessionsData.Sessions[sname].Clear();
                    _configService.SaveSessions();
                    MessagesItemsControl.ItemsSource = null;
                }
            }
        }

        private void OnExportClicked(object sender, RoutedEventArgs e)
        {
            if (SessionsListBox.SelectedItem is string sname && _configService.SessionsData.Sessions.TryGetValue(sname, out var list))
            {
                var sfd = new Microsoft.Win32.SaveFileDialog
                {
                    FileName = $"{sname}_chat_export.txt",
                    Filter = "Text Files (*.txt)|*.txt|All Files (*.*)|*.*"
                };

                if (sfd.ShowDialog() == true)
                {
                    using var writer = new StreamWriter(sfd.FileName);
                    foreach (var m in list)
                    {
                        writer.WriteLine($"[{m.Role.ToUpperInvariant()}]: {m.Content}");
                        writer.WriteLine(new string('-', 40));
                    }
                    MessageBox.Show("Session exported successfully!", "Export", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
        }

        private void OnCloseClicked(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
