using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TheOneTranslator.Services;

namespace TheOneTranslator.Views.Dialogs
{
    public partial class GlossaryDialog : Window
    {
        private readonly ConfigService _configService;
        private string _currentPack = "";
        private readonly Dictionary<string, Dictionary<string, string>> _workingGlossaries = new(StringComparer.OrdinalIgnoreCase);

        public GlossaryDialog(ConfigService configService)
        {
            InitializeComponent();
            _configService = configService;

            // Deep clone glossaries into working copy
            foreach (var pack in _configService.Config.Glossaries)
            {
                _workingGlossaries[pack.Key] = new Dictionary<string, string>(pack.Value, StringComparer.OrdinalIgnoreCase);
            }

            EnableGlossaryCheck.IsChecked = _configService.Config.EnableGlossary;
            _currentPack = _configService.Config.SelectedGlossaryName;

            LoadPacks();
        }

        private void LoadPacks()
        {
            var keys = _workingGlossaries.Keys.ToList();
            PacksListBox.ItemsSource = keys;

            if (keys.Contains(_currentPack))
            {
                PacksListBox.SelectedItem = _currentPack;
            }
            else
            {
                PacksListBox.SelectedItem = keys.FirstOrDefault();
            }
        }

        private void OnPackSelected(object sender, SelectionChangedEventArgs e)
        {
            if (PacksListBox.SelectedItem is not string pname) return;

            _currentPack = pname;
            PackTitleText.Text = $"Glossary: {pname}";
            RefreshTermsList();
        }

        private void RefreshTermsList()
        {
            if (!_workingGlossaries.TryGetValue(_currentPack, out var dict))
            {
                dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _workingGlossaries[_currentPack] = dict;
            }

            string filter = SearchBox?.Text?.Trim() ?? "";
            var items = dict.Where(kvp =>
                string.IsNullOrEmpty(filter) ||
                kvp.Key.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                kvp.Value.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .OrderBy(k => k.Key)
                .ToList();

            TermsListBox.ItemsSource = items;
            TermsCountText.Text = $"{dict.Count} terms";
        }

        private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
        {
            RefreshTermsList();
        }

        private void OnAddTermClicked(object sender, RoutedEventArgs e)
        {
            string src = NewSourceTermBox.Text.Trim();
            string tgt = NewTargetTermBox.Text.Trim();

            if (string.IsNullOrEmpty(src) || string.IsNullOrEmpty(tgt))
            {
                MessageBox.Show("Please enter both the original term and target translation.", "Missing Information", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!_workingGlossaries.TryGetValue(_currentPack, out var dict))
            {
                dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _workingGlossaries[_currentPack] = dict;
            }

            dict[src] = tgt;
            NewSourceTermBox.Text = "";
            NewTargetTermBox.Text = "";
            NewSourceTermBox.Focus();

            RefreshTermsList();
        }

        private void OnDeleteTermClicked(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string key)
            {
                if (_workingGlossaries.TryGetValue(_currentPack, out var dict))
                {
                    dict.Remove(key);
                    RefreshTermsList();
                }
            }
        }

        private void OnNewPackClicked(object sender, RoutedEventArgs e)
        {
            string name = NewPackNameBox.Text.Trim();
            if (string.IsNullOrEmpty(name)) return;

            if (!_workingGlossaries.ContainsKey(name))
            {
                _workingGlossaries[name] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _currentPack = name;
                LoadPacks();
                NewPackNameBox.Text = "";
            }
        }

        private void OnDeletePackClicked(object sender, RoutedEventArgs e)
        {
            if (PacksListBox.SelectedItem is string pname)
            {
                if (_workingGlossaries.Count <= 1)
                {
                    MessageBox.Show("Cannot delete the only remaining glossary pack.", "Protected", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                _workingGlossaries.Remove(pname);
                _currentPack = _workingGlossaries.Keys.FirstOrDefault() ?? "";
                LoadPacks();
            }
        }

        private void OnImportClicked(object sender, RoutedEventArgs e)
        {
            var ofd = new OpenFileDialog
            {
                Title = "Import Glossary Terms (JSON)",
                Filter = "JSON Files (*.json)|*.json|All Files (*.*)|*.*"
            };

            if (ofd.ShowDialog() == true)
            {
                try
                {
                    string json = File.ReadAllText(ofd.FileName);
                    var imported = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                    if (imported != null && imported.Count > 0)
                    {
                        if (!_workingGlossaries.TryGetValue(_currentPack, out var dict))
                        {
                            dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                            _workingGlossaries[_currentPack] = dict;
                        }

                        foreach (var kvp in imported)
                        {
                            dict[kvp.Key] = kvp.Value;
                        }

                        RefreshTermsList();
                        MessageBox.Show($"Successfully imported {imported.Count} terms into {_currentPack}!", "Import Success", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Failed to import glossary: {ex.Message}", "Import Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void OnExportClicked(object sender, RoutedEventArgs e)
        {
            if (!_workingGlossaries.TryGetValue(_currentPack, out var dict) || dict.Count == 0)
            {
                MessageBox.Show("This glossary has no terms to export.", "Empty Glossary", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var sfd = new SaveFileDialog
            {
                Title = "Export Glossary Pack (JSON)",
                Filter = "JSON Files (*.json)|*.json",
                FileName = $"{_currentPack}_Glossary.json"
            };

            if (sfd.ShowDialog() == true)
            {
                try
                {
                    string json = JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = true });
                    File.WriteAllText(sfd.FileName, json);
                    MessageBox.Show($"Glossary exported successfully to:\n{sfd.FileName}", "Export Success", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Failed to export glossary: {ex.Message}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void OnEnableGlossaryClicked(object sender, RoutedEventArgs e)
        {
            _configService.Config.EnableGlossary = EnableGlossaryCheck.IsChecked == true;
        }

        private void OnSaveClicked(object sender, RoutedEventArgs e)
        {
            _configService.Config.Glossaries = _workingGlossaries;
            _configService.Config.SelectedGlossaryName = _currentPack;
            _configService.Config.EnableGlossary = EnableGlossaryCheck.IsChecked == true;
            _configService.SaveConfig();

            DialogResult = true;
            Close();
        }

        private void OnCloseClicked(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
