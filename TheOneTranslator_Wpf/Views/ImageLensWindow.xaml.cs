using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using TheOneTranslator.Models;
using TheOneTranslator.Services;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Point = System.Windows.Point;

namespace TheOneTranslator.Views
{
    public partial class ImageLensWindow : Window
    {
        private readonly ImageLensService _lensService;
        private readonly ConfigService _configService;
        private readonly AiService _aiService;

        private readonly ObservableCollection<ImageLensItem> _queue = new();
        private ImageLensItem? _currentItem;

        private bool _isMangaMode = true;
        private float _fontSizeOffset = 0f;
        private bool _isSplitView = false;
        private bool _isSideBySide = false;
        private bool _isPeeking = false;

        private double _currentZoom = 1.0;
        private Point _lastPanMousePos;
        private bool _isPanning = false;

        private bool _isDraggingSplitHandle = false;
        private double _splitRatio = 0.5;

        private CancellationTokenSource? _activeCts;

        private bool _isInitializing = false;

        public ImageLensWindow(ImageLensService lensService, ConfigService configService, AiService aiService, string? initialProvider = null, string? initialModel = null, string? initialApiKey = null)
        {
            InitializeComponent();

            _lensService = lensService;
            _configService = configService;
            _aiService = aiService;

            QueueListBox.ItemsSource = _queue;

            // Populate languages
            var allLangs = _configService.GetAllLanguages();
            TargetLangComboBox.ItemsSource = allLangs.Keys.ToList();
            string lastLang = _configService.Config.Theme.LastLanguage ?? "English";
            TargetLangComboBox.SelectedItem = allLangs.ContainsKey(lastLang) ? lastLang : allLangs.Keys.FirstOrDefault();
            if (TargetLangComboBox.SelectedItem == null && allLangs.Count > 0)
            {
                TargetLangComboBox.SelectedIndex = 0;
            }

            // Populate Providers (Custom Providers + Built-in)
            _isInitializing = true;
            try
            {
                var providerNames = new List<string>(_configService.Config.Providers.Keys);
                foreach (var cp in _configService.Config.CustomProviders.Keys)
                {
                    if (!providerNames.Contains(cp)) providerNames.Add(cp);
                }
                StudioProviderComboBox.ItemsSource = providerNames;

                string targetProv = initialProvider ?? "";
                if (string.IsNullOrEmpty(targetProv) || !providerNames.Contains(targetProv))
                {
                    targetProv = providerNames.FirstOrDefault() ?? "Gemini";
                }
                StudioProviderComboBox.SelectedItem = targetProv;
                PopulateModelsForProvider(targetProv, initialModel);
            }
            finally
            {
                _isInitializing = false;
            }

            // Register key bindings for Hold Space to peek
            PreviewKeyDown += OnWindowPreviewKeyDown;
            PreviewKeyUp += OnWindowPreviewKeyUp;

            StatusMessageLabel.Text = "Mode: Comic Bubble • Speech bubbles for manga scans and webtoons.";
        }

        private void PopulateModelsForProvider(string pname, string? preferredModel = null)
        {
            var models = new List<string>();
            if (_configService.Config.CustomProviders.TryGetValue(pname, out var cp))
            {
                if (cp.Models != null)
                {
                    foreach (var m in cp.Models)
                    {
                        if (!models.Contains(m)) models.Add(m);
                    }
                }
                if (!string.IsNullOrEmpty(cp.SelectedModel) && !models.Contains(cp.SelectedModel))
                {
                    models.Add(cp.SelectedModel);
                }
            }
            if (_configService.Config.ProviderModels.TryGetValue(pname, out var pml))
            {
                foreach (var m in pml)
                {
                    if (!models.Contains(m)) models.Add(m);
                }
            }
            if (_configService.Config.Providers.TryGetValue(pname, out var ps) && !string.IsNullOrEmpty(ps.SelectedModel))
            {
                if (!models.Contains(ps.SelectedModel)) models.Add(ps.SelectedModel);
            }

            if (!string.IsNullOrEmpty(preferredModel) && !models.Contains(preferredModel))
            {
                models.Add(preferredModel);
            }

            if (!models.Any()) models.Add("default");

            StudioModelComboBox.ItemsSource = models;

            string targetModel = preferredModel ?? "";
            if (!string.IsNullOrEmpty(targetModel) && models.Contains(targetModel))
            {
                StudioModelComboBox.SelectedItem = targetModel;
            }
            else if (_configService.Config.CustomProviders.TryGetValue(pname, out var cp2) && !string.IsNullOrEmpty(cp2.SelectedModel) && models.Contains(cp2.SelectedModel))
            {
                StudioModelComboBox.SelectedItem = cp2.SelectedModel;
            }
            else if (_configService.Config.Providers.TryGetValue(pname, out var ps2) && !string.IsNullOrEmpty(ps2.SelectedModel) && models.Contains(ps2.SelectedModel))
            {
                StudioModelComboBox.SelectedItem = ps2.SelectedModel;
            }
            else
            {
                StudioModelComboBox.SelectedIndex = 0;
            }
        }

        private void OnStudioProviderChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing) return;
            if (StudioProviderComboBox.SelectedItem is not string pname) return;
            PopulateModelsForProvider(pname);
        }

        private void OnStudioModelChanged(object sender, SelectionChangedEventArgs e)
        {
            // Model selection updated
        }

        public void SetActiveProviderAndModel(string provider, string model)
        {
            if (!string.IsNullOrEmpty(provider) && StudioProviderComboBox.ItemsSource is List<string> list && list.Contains(provider))
            {
                _isInitializing = true;
                try
                {
                    StudioProviderComboBox.SelectedItem = provider;
                    PopulateModelsForProvider(provider, model);
                }
                finally
                {
                    _isInitializing = false;
                }
            }
        }

        // ===================== MODE SWITCHING =====================
        private void OnModeMangaClicked(object sender, RoutedEventArgs e)
        {
            _isMangaMode = true;
            ModeMangaBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF"));
            ModeMangaBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0A0A14"));
            ModeMangaBtn.FontWeight = FontWeights.Bold;
            ModeLensBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252540"));
            ModeLensBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8888AA"));
            ModeLensBtn.FontWeight = FontWeights.Normal;

            StatusMessageLabel.Text = "Mode: Comic Bubble • Speech bubbles for manga scans.";
            if (_currentItem != null && _currentItem.OriginalBitmap != null && _currentItem.Bubbles.Any())
            {
                var newInpainted = _lensService.GenerateInpaintedBitmap(_currentItem.OriginalBitmap, _currentItem.Bubbles, true, _fontSizeOffset);
                _currentItem.InpaintedBitmap = newInpainted;
                _currentItem.InpaintedSource = ImageLensService.BitmapToBitmapSource(newInpainted);
            }
            if (_currentItem != null) RenderCurrentItemView();
        }

        private void OnModeLensClicked(object sender, RoutedEventArgs e)
        {
            _isMangaMode = false;
            ModeLensBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF"));
            ModeLensBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0A0A14"));
            ModeLensBtn.FontWeight = FontWeights.Bold;
            ModeMangaBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252540"));
            ModeMangaBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8888AA"));
            ModeMangaBtn.FontWeight = FontWeights.Normal;

            StatusMessageLabel.Text = "Mode: Google Lens (Pill) • In-place dark translucent pills with crisp white text.";
            if (_currentItem != null && _currentItem.OriginalBitmap != null && _currentItem.Bubbles.Any())
            {
                var newInpainted = _lensService.GenerateInpaintedBitmap(_currentItem.OriginalBitmap, _currentItem.Bubbles, false, _fontSizeOffset);
                _currentItem.InpaintedBitmap = newInpainted;
                _currentItem.InpaintedSource = ImageLensService.BitmapToBitmapSource(newInpainted);
            }
            if (_currentItem != null) RenderCurrentItemView();
        }

        // ===================== FONT SIZE NUDGE =====================
        private void OnFontSizeDownClicked(object sender, RoutedEventArgs e)
        {
            _fontSizeOffset = Math.Max(-6f, _fontSizeOffset - 1f);
            UpdateFontSizeDisplay();
            ReInpaintAndRefresh();
        }

        private void OnFontSizeUpClicked(object sender, RoutedEventArgs e)
        {
            _fontSizeOffset = Math.Min(10f, _fontSizeOffset + 1f);
            UpdateFontSizeDisplay();
            ReInpaintAndRefresh();
        }

        private void UpdateFontSizeDisplay()
        {
            if (FontSizeOffsetLabel == null) return;
            if (Math.Abs(_fontSizeOffset) < 0.01f)
                FontSizeOffsetLabel.Text = "Auto";
            else if (_fontSizeOffset > 0)
                FontSizeOffsetLabel.Text = $"+{_fontSizeOffset:0}";
            else
                FontSizeOffsetLabel.Text = $"{_fontSizeOffset:0}";
        }

        private void ReInpaintAndRefresh()
        {
            if (_currentItem != null && _currentItem.OriginalBitmap != null && _currentItem.Bubbles.Any())
            {
                var newInpainted = _lensService.GenerateInpaintedBitmap(_currentItem.OriginalBitmap, _currentItem.Bubbles, _isMangaMode, _fontSizeOffset);
                _currentItem.InpaintedBitmap = newInpainted;
                _currentItem.InpaintedSource = ImageLensService.BitmapToBitmapSource(newInpainted);
            }
            if (_currentItem != null) RenderCurrentItemView();
        }

        // ===================== QUEUE MANAGEMENT =====================
        private void OnAddImagesClicked(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select Manga Pages or Images to Translate",
                Multiselect = true,
                Filter = "All Supported Images|*.jpg;*.jpeg;*.jpe;*.jfif;*.png;*.webp;*.bmp;*.gif;*.tiff;*.tif;*.avif;*.tga|JPEG Images (*.jpg;*.jpeg;*.jpe;*.jfif)|*.jpg;*.jpeg;*.jpe;*.jfif|PNG Images (*.png)|*.png|WebP Images (*.webp)|*.webp|Bitmap Images (*.bmp)|*.bmp|All Files (*.*)|*.*"
            };

            if (dlg.ShowDialog(this) == true && dlg.FileNames != null)
            {
                AddImageFiles(dlg.FileNames);
            }
        }

        public void AddImageFiles(IEnumerable<string> filePaths)
        {
            ImageLensItem? toSelect = null;
            int addedCount = 0;

            foreach (var path in filePaths)
            {
                if (!File.Exists(path)) continue;

                var existing = _queue.FirstOrDefault(q => q.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    // If user selects an existing file again, select it in the queue!
                    toSelect = existing;
                    continue;
                }

                try
                {
                    using var bmp = ImageLensService.LoadAnyImageAsBitmap(path);
                    var item = new ImageLensItem
                    {
                        FilePath = path,
                        FileName = System.IO.Path.GetFileName(path),
                        OriginalBitmap = new Bitmap(bmp),
                        OriginalSource = ImageLensService.BitmapToBitmapSource(bmp),
                        Thumbnail = ImageLensService.CreateThumbnail(bmp, 140),
                        Status = "Pending"
                    };
                    _queue.Add(item);
                    addedCount++;
                    toSelect = item;
                }
                catch (Exception ex)
                {
                    StatusMessageLabel.Text = $"Error loading {System.IO.Path.GetFileName(path)}: {ex.Message}";
                    System.Diagnostics.Debug.WriteLine($"Failed to load image {path}: {ex.Message}");
                }
            }

            UpdateQueueUi();

            if (toSelect != null)
            {
                QueueListBox.SelectedItem = toSelect;
                QueueListBox.ScrollIntoView(toSelect);
                if (addedCount == 0)
                {
                    StatusMessageLabel.Text = $"Selected {toSelect.FileName} (already in queue).";
                }
                else
                {
                    StatusMessageLabel.Text = $"Added {addedCount} image(s) to queue.";
                }
            }
            else if (_currentItem == null && _queue.Count > 0)
            {
                QueueListBox.SelectedIndex = 0;
            }
        }

        private void OnPasteImageClicked(object sender, RoutedEventArgs e)
        {
            if (Clipboard.ContainsImage())
            {
                var src = Clipboard.GetImage();
                if (src != null)
                {
                    using var ms = new MemoryStream();
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(src));
                    encoder.Save(ms);
                    ms.Position = 0;

                    using var bmp = new Bitmap(ms);
                    string name = $"Pasted_Image_{DateTime.Now:yyyyMMdd_HHmmss}.png";
                    var item = new ImageLensItem
                    {
                        FilePath = "",
                        FileName = name,
                        OriginalBitmap = new Bitmap(bmp),
                        OriginalSource = ImageLensService.BitmapToBitmapSource(bmp),
                        Thumbnail = ImageLensService.CreateThumbnail(bmp, 140),
                        Status = "Pending"
                    };
                    _queue.Add(item);
                    UpdateQueueUi();
                    QueueListBox.SelectedItem = item;
                    StatusMessageLabel.Text = $"Pasted image added to queue: {name}";
                }
            }
            else if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList().Cast<string>().ToArray();
                AddImageFiles(files);
            }
            else
            {
                StatusMessageLabel.Text = "Clipboard does not contain an image or file.";
            }
        }

        private void OnClearAllClicked(object sender, RoutedEventArgs e)
        {
            foreach (var item in _queue)
            {
                item.Dispose();
            }
            _queue.Clear();
            _currentItem = null;
            UpdateQueueUi();
            RenderCurrentItemView();
        }

        // ===================== DRAG & DROP =====================
        private void OnWindowDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effects = DragDropEffects.Copy;
            else
                e.Effects = DragDropEffects.None;
            e.Handled = true;
        }

        private void OnWindowDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0)
                {
                    AddImageFiles(files);
                }
            }
        }

        private void UpdateQueueUi()
        {
            int total = _queue.Count;
            int done = _queue.Count(q => q.Status == "Done");
            QueueCountLabel.Text = total == 0 ? "0 Pages" : $"{total} Pages ({done} Done)";
            EmptyPromptPanel.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
            CanvasScrollViewer.Visibility = total > 0 && !_isSideBySide ? Visibility.Visible : Visibility.Collapsed;
            SideBySideContainer.Visibility = total > 0 && _isSideBySide ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnQueueSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (QueueListBox.SelectedItem is ImageLensItem item)
            {
                _currentItem = item;
                RenderCurrentItemView();
            }
        }

        // ===================== RENDERING & DISPLAY =====================
        private void RenderCurrentItemView()
        {
            if (_currentItem == null || _currentItem.OriginalBitmap == null)
            {
                EmptyPromptPanel.Visibility = Visibility.Visible;
                CanvasScrollViewer.Visibility = Visibility.Collapsed;
                SideBySideContainer.Visibility = Visibility.Collapsed;
                ImageDimensionsLabel.Text = "0 × 0 px";
                BubbleCountLabel.Text = "0 Bubbles";
                return;
            }

            EmptyPromptPanel.Visibility = Visibility.Collapsed;

            int w = _currentItem.OriginalBitmap.Width;
            int h = _currentItem.OriginalBitmap.Height;
            ImageDimensionsLabel.Text = $"{w} × {h} px";
            BubbleCountLabel.Text = $"{_currentItem.Bubbles.Count} Bubbles";

            // Set source images
            OriginalDisplayImage.Source = _currentItem.OriginalSource;
            OriginalDisplayImage.Width = w;
            OriginalDisplayImage.Height = h;

            InpaintedDisplayImage.Width = w;
            InpaintedDisplayImage.Height = h;
            InpaintedDisplayImage.Source = _currentItem.InpaintedSource;

            LensOverlayCanvas.Width = w;
            LensOverlayCanvas.Height = h;

            // Side by Side
            SideOriginalImage.Source = _currentItem.OriginalSource;
            SideTranslatedImage.Source = _currentItem.InpaintedSource ?? _currentItem.OriginalSource;

            if (_isSideBySide)
            {
                CanvasScrollViewer.Visibility = Visibility.Collapsed;
                SideBySideContainer.Visibility = Visibility.Visible;
                return;
            }

            CanvasScrollViewer.Visibility = Visibility.Visible;
            SideBySideContainer.Visibility = Visibility.Collapsed;

            // Render interactive bubbles on Canvas
            RenderLensOverlay();

            // Update Split Slider & Peeking
            UpdateSplitClip();
        }

        private void RenderLensOverlay()
        {
            LensOverlayCanvas.Children.Clear();
            if (_currentItem == null || _currentItem.OriginalBitmap == null || _isPeeking)
            {
                LensOverlayCanvas.Visibility = Visibility.Collapsed;
                return;
            }

            LensOverlayCanvas.Visibility = Visibility.Visible;
            int imgW = _currentItem.OriginalBitmap.Width;
            int imgH = _currentItem.OriginalBitmap.Height;

            bool hasInpaintedImage = _currentItem.InpaintedSource != null;

            foreach (var bubble in _currentItem.Bubbles)
            {
                if (string.IsNullOrWhiteSpace(bubble.TranslatedText)) continue;

                var pixelRect = bubble.GetPixelBounds(imgW, imgH);
                double bx = Math.Max(0, pixelRect.X);
                double by = Math.Max(0, pixelRect.Y);
                double bw = Math.Max(24, Math.Min(imgW - bx, pixelRect.Width));
                double bh = Math.Max(16, Math.Min(imgH - by, pixelRect.Height));

                bool isThai = bubble.TranslatedText.Any(c => c >= 0x0E00 && c <= 0x0E7F);

                System.Windows.Media.Brush pillBg;
                System.Windows.Media.Brush pillFg;
                System.Windows.Media.Brush pillBorder;
                double cornerRadius;
                Thickness borderThick;

                if (hasInpaintedImage)
                {
                    // Inpainted image already has the background and properly-proportioned text rendered!
                    // Keep overlay transparent so it does NOT double-render or block the view,
                    // while retaining full interactivity (hover tooltip, click to copy, right-click context menu)!
                    pillBg = System.Windows.Media.Brushes.Transparent;
                    pillFg = System.Windows.Media.Brushes.Transparent;
                    pillBorder = System.Windows.Media.Brushes.Transparent;
                    cornerRadius = 4;
                    borderThick = new Thickness(0);
                }
                else if (!_isMangaMode)
                {
                    bool isLight = bubble.BackgroundColor.R >= 160 && bubble.BackgroundColor.G >= 160 && bubble.BackgroundColor.B >= 160;
                    if (isLight)
                    {
                        pillBg = new SolidColorBrush(Colors.White);
                        pillFg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F0F14"));
                        pillBorder = System.Windows.Media.Brushes.Transparent;
                        cornerRadius = 4;
                        borderThick = new Thickness(0);
                    }
                    else
                    {
                        // Google Lens Overlay for dark photo regions
                        pillBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#DC0E0E18"));
                        pillFg = System.Windows.Media.Brushes.White;
                        pillBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#35FFFFFF"));
                        cornerRadius = 5;
                        borderThick = new Thickness(1);
                    }
                }
                else
                {
                    pillBg = new SolidColorBrush(bubble.BackgroundColor);
                    pillFg = new SolidColorBrush(bubble.TextColor);
                    pillBorder = System.Windows.Media.Brushes.Transparent;
                    cornerRadius = Math.Min(16, Math.Min(bw, bh) / 3);
                    borderThick = new Thickness(0);
                }

                var border = new Border
                {
                    Width = bw,
                    Height = bh,
                    CornerRadius = new CornerRadius(cornerRadius),
                    Background = pillBg,
                    BorderBrush = pillBorder,
                    BorderThickness = borderThick,
                    Padding = new Thickness(Math.Max(5, bw * 0.04), Math.Max(3, bh * 0.04), Math.Max(5, bw * 0.04), Math.Max(3, bh * 0.04)),
                    Cursor = Cursors.Hand
                };

                if (!hasInpaintedImage)
                {
                    border.Effect = new DropShadowEffect
                    {
                        BlurRadius = 4,
                        ShadowDepth = 1,
                        Opacity = 0.5,
                        Color = Colors.Black
                    };

                    string fontFamily = isThai
                        ? "Leelawadee UI, Segoe UI, Tahoma, sans-serif"
                        : (_isMangaMode ? "Comic Sans MS, Segoe UI" : "Leelawadee UI, Segoe UI, Tahoma, sans-serif");

                    double targetFontSize = ImageLensService.EstimateOriginalFontSize(bubble.OriginalText, bw, bh) + _fontSizeOffset;
                    double calculatedFontSize = CalculateFittingWpfFontSize(
                        bubble.TranslatedText,
                        isThai ? "Leelawadee UI" : (_isMangaMode ? "Comic Sans MS" : "Segoe UI"),
                        FontWeights.SemiBold,
                        targetFontSize,
                        Math.Max(12, bw - (Math.Max(5, bw * 0.04) * 2)),
                        Math.Max(10, bh - (Math.Max(3, bh * 0.04) * 2)));

                    var tb = new TextBlock
                    {
                        Text = bubble.TranslatedText,
                        Foreground = pillFg,
                        FontFamily = new System.Windows.Media.FontFamily(fontFamily),
                        FontWeight = FontWeights.SemiBold,
                        FontSize = calculatedFontSize,
                        TextWrapping = TextWrapping.Wrap,
                        TextAlignment = TextAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Center
                    };

                    tb.Effect = new DropShadowEffect
                    {
                        BlurRadius = 3,
                        ShadowDepth = 1,
                        Color = Colors.Black,
                        Opacity = 0.95
                    };

                    border.Child = tb;
                }

                // Tooltip showing original and translated
                var tooltipSp = new StackPanel { MaxWidth = 320 };
                tooltipSp.Children.Add(new TextBlock
                {
                    Text = $"ORIGINAL ({bubble.BubbleType.ToUpperInvariant()}):",
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF")),
                    Margin = new Thickness(0, 0, 0, 2)
                });
                tooltipSp.Children.Add(new TextBlock
                {
                    Text = !string.IsNullOrWhiteSpace(bubble.OriginalText) ? bubble.OriginalText : "(No raw text)",
                    FontSize = 12,
                    Foreground = Brushes.White,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 6)
                });
                tooltipSp.Children.Add(new TextBlock
                {
                    Text = "TRANSLATION:",
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00E5A0")),
                    Margin = new Thickness(0, 0, 0, 2)
                });
                tooltipSp.Children.Add(new TextBlock
                {
                    Text = bubble.TranslatedText,
                    FontSize = 12,
                    Foreground = Brushes.White,
                    TextWrapping = TextWrapping.Wrap
                });
                border.ToolTip = new ToolTip { Content = tooltipSp, Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#18182D")) };

                // Click to copy or speak
                border.MouseLeftButtonDown += (s, e) =>
                {
                    e.Handled = true;
                    try
                    {
                        Clipboard.SetText(bubble.TranslatedText);
                        StatusMessageLabel.Text = $"Copied: \"{bubble.TranslatedText}\"";
                    }
                    catch { }
                };

                // Context Menu
                var cm = new ContextMenu();
                var copyTrans = new MenuItem { Header = "📋 Copy Translated Text" };
                copyTrans.Click += (s, e) => { try { Clipboard.SetText(bubble.TranslatedText); } catch { } };
                cm.Items.Add(copyTrans);

                if (!string.IsNullOrWhiteSpace(bubble.OriginalText))
                {
                    var copyOrig = new MenuItem { Header = "📋 Copy Original Text" };
                    copyOrig.Click += (s, e) => { try { Clipboard.SetText(bubble.OriginalText); } catch { } };
                    cm.Items.Add(copyOrig);
                }

                var speakItem = new MenuItem { Header = "🔊 Speak Translation" };
                speakItem.Click += (s, e) => { SpeechService.SpeakTextAsync(bubble.TranslatedText); };
                cm.Items.Add(speakItem);

                border.ContextMenu = cm;

                Canvas.SetLeft(border, bx);
                Canvas.SetTop(border, by);
                LensOverlayCanvas.Children.Add(border);
            }
        }

        private void UpdateSplitClip()
        {
            if (_currentItem == null || _currentItem.OriginalBitmap == null) return;

            int w = _currentItem.OriginalBitmap.Width;
            int h = _currentItem.OriginalBitmap.Height;

            if (_isPeeking)
            {
                InpaintedDisplayImage.Visibility = Visibility.Collapsed;
                LensOverlayCanvas.Visibility = Visibility.Collapsed;
                SplitSliderRoot.Visibility = Visibility.Collapsed;
                return;
            }

            if (_isSplitView && _currentItem.InpaintedSource != null)
            {
                InpaintedDisplayImage.Visibility = Visibility.Visible;
                LensOverlayCanvas.Visibility = Visibility.Collapsed;
                SplitSliderRoot.Visibility = Visibility.Visible;

                double splitX = w * _splitRatio;

                // Clip Inpainted image to the right side of the split line
                InpaintedDisplayImage.Clip = new RectangleGeometry(new Rect(splitX, 0, Math.Max(0, w - splitX), h));

                // Position split divider line & handle
                SplitDividerLine.X1 = splitX;
                SplitDividerLine.X2 = splitX;
                SplitDividerLine.Y2 = h;

                Canvas.SetLeft(SplitHandle, splitX - 16);
                Canvas.SetTop(SplitHandle, (h / 2) - 16);
            }
            else
            {
                InpaintedDisplayImage.Clip = null;
                InpaintedDisplayImage.Visibility = Visibility.Visible;
                SplitSliderRoot.Visibility = Visibility.Collapsed;
                LensOverlayCanvas.Visibility = Visibility.Visible;
            }
        }

        // ===================== TRANSLATION ACTIONS =====================
        private async void OnTranslateCurrentClicked(object sender, RoutedEventArgs e)
        {
            if (_currentItem == null) return;
            await TranslateItemAsync(_currentItem);
        }

        private async void OnTranslateAllClicked(object sender, RoutedEventArgs e)
        {
            var pending = _queue.Where(q => q.Status != "Translating").ToList();
            if (pending.Count == 0) return;

            BatchProgressBar.Visibility = Visibility.Visible;
            BatchProgressBar.Maximum = pending.Count;
            BatchProgressBar.Value = 0;

            TranslateAllBtn.IsEnabled = false;
            TranslateCurrentBtn.IsEnabled = false;

            for (int i = 0; i < pending.Count; i++)
            {
                var item = pending[i];
                StatusMessageLabel.Text = $"Translating ({i + 1}/{pending.Count}): {item.FileName}...";
                QueueListBox.SelectedItem = item;

                await TranslateItemAsync(item);
                BatchProgressBar.Value = i + 1;
            }

            TranslateAllBtn.IsEnabled = true;
            TranslateCurrentBtn.IsEnabled = true;
            BatchProgressBar.Visibility = Visibility.Collapsed;
            StatusMessageLabel.Text = $"Batch complete! {pending.Count} pages processed.";
        }

        private (string provider, string model, string apiKey) GetActiveVisionProvider()
        {
            string pname = StudioProviderComboBox.SelectedItem as string ?? "";
            string model = StudioModelComboBox.SelectedItem as string ?? "";
            string apiKey = "";

            if (!string.IsNullOrEmpty(pname))
            {
                if (_configService.Config.CustomProviders.TryGetValue(pname, out var cp))
                {
                    apiKey = cp.ApiKey;
                    if (string.IsNullOrEmpty(model)) model = cp.SelectedModel;
                }
                else if (_configService.Config.Providers.TryGetValue(pname, out var ps))
                {
                    apiKey = ps.ApiKey;
                    if (string.IsNullOrEmpty(model)) model = ps.SelectedModel;
                }
                return (pname, model, apiKey);
            }

            var resolved = _aiService.FindBestVisionProvider("", "", "");
            if (resolved != null)
            {
                return (resolved.Value.providerName, resolved.Value.model, resolved.Value.apiKey);
            }

            pname = _configService.Config.Providers.Keys.FirstOrDefault() ?? "Gemini";
            if (_configService.Config.Providers.TryGetValue(pname, out var ps2))
            {
                model = ps2.SelectedModel;
                apiKey = ps2.ApiKey;
            }
            return (pname, model, apiKey);
        }

        private async Task<bool> TranslateItemAsync(ImageLensItem item)
        {
            if (item.OriginalBitmap == null) return false;

            item.Status = "Translating";
            StatusMessageLabel.Text = $"Translating {item.FileName} with AI Vision...";

            _activeCts?.Cancel();
            _activeCts?.Dispose();
            _activeCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));

            string targetLang = TargetLangComboBox.SelectedItem as string ?? "English";
            var (pname, model, apiKey) = GetActiveVisionProvider();

            try
            {
                var bubbles = await _lensService.TranslateImageAsync(
                    item.OriginalBitmap,
                    targetLang,
                    _isMangaMode,
                    pname,
                    model,
                    apiKey,
                    _activeCts.Token);

                item.Bubbles = bubbles;

                // Inpaint and generate clean composite bitmap
                var inpaintedBmp = _lensService.GenerateInpaintedBitmap(item.OriginalBitmap, bubbles, _isMangaMode, _fontSizeOffset);
                item.InpaintedBitmap = inpaintedBmp;
                item.InpaintedSource = ImageLensService.BitmapToBitmapSource(inpaintedBmp);

                item.Status = "Done";
                StatusMessageLabel.Text = $"Done: {item.FileName} ({bubbles.Count} text regions translated).";

                if (ReferenceEquals(item, _currentItem))
                {
                    RenderCurrentItemView();
                }

                return true;
            }
            catch (OperationCanceledException)
            {
                item.Status = "Error";
                StatusMessageLabel.Text = $"Translation cancelled or timed out.";
                return false;
            }
            catch (Exception ex)
            {
                item.Status = "Error";
                StatusMessageLabel.Text = $"Error: {ex.Message}";
                System.Diagnostics.Debug.WriteLine($"ImageLens Translate error: {ex}");
                return false;
            }
        }

        // ===================== COMPARISON & VIEWS =====================
        private void OnPeekOriginalClicked(object sender, RoutedEventArgs e)
        {
            _isPeeking = !_isPeeking;
            PeekOriginalBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_isPeeking ? "#FFD166" : "#252540"));
            PeekOriginalBtn.Foreground = _isPeeking ? Brushes.Black : Brushes.White;
            RenderCurrentItemView();
        }

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Space && !_isPeeking && !Keyboard.FocusedElement.GetType().Name.Contains("TextBox"))
            {
                _isPeeking = true;
                UpdateSplitClip();
                e.Handled = true;
            }
        }

        private void OnWindowPreviewKeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Space && _isPeeking)
            {
                _isPeeking = false;
                UpdateSplitClip();
                e.Handled = true;
            }
        }

        private void OnSplitSliderToggleClicked(object sender, RoutedEventArgs e)
        {
            _isSplitView = !_isSplitView;
            SplitSliderToggleBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_isSplitView ? "#00F0FF" : "#252540"));
            SplitSliderToggleBtn.Foreground = _isSplitView ? Brushes.Black : Brushes.White;
            UpdateSplitClip();
        }

        private void OnSideBySideToggleClicked(object sender, RoutedEventArgs e)
        {
            _isSideBySide = !_isSideBySide;
            SideBySideBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_isSideBySide ? "#00F0FF" : "#252540"));
            SideBySideBtn.Foreground = _isSideBySide ? Brushes.Black : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8888AA"));
            UpdateQueueUi();
            RenderCurrentItemView();
            if (_isSideBySide)
            {
                OnZoomFitClicked(this, new RoutedEventArgs());
            }
        }

        // ===================== SPLIT DRAGGER =====================
        private void OnSplitHandleMouseDown(object sender, MouseButtonEventArgs e)
        {
            _isDraggingSplitHandle = true;
            SplitHandle.CaptureMouse();
            e.Handled = true;
        }

        private void OnSplitHandleMouseMove(object sender, MouseEventArgs e)
        {
            if (_isDraggingSplitHandle && _currentItem?.OriginalBitmap != null)
            {
                var pt = e.GetPosition(OriginalDisplayImage);
                _splitRatio = Math.Clamp(pt.X / _currentItem.OriginalBitmap.Width, 0.05, 0.95);
                UpdateSplitClip();
            }
        }

        private void OnSplitHandleMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_isDraggingSplitHandle)
            {
                _isDraggingSplitHandle = false;
                SplitHandle.ReleaseMouseCapture();
                e.Handled = true;
            }
        }

        // ===================== ZOOM & PAN =====================
        private void OnZoomInClicked(object sender, RoutedEventArgs e) => ApplyZoom(_currentZoom * 1.25);
        private void OnZoomOutClicked(object sender, RoutedEventArgs e) => ApplyZoom(_currentZoom / 1.25);
        private void OnZoom100Clicked(object sender, RoutedEventArgs e) => ApplyZoom(1.0);

        private void OnZoomFitClicked(object sender, RoutedEventArgs e)
        {
            if (_currentItem?.OriginalBitmap == null) return;
            if (_isSideBySide && SideOriginalScrollViewer != null)
            {
                double availW = SideOriginalScrollViewer.ActualWidth - 40;
                double availH = SideOriginalScrollViewer.ActualHeight - 60;
                if (availW <= 0 || availH <= 0) return;
                double ratioW = availW / _currentItem.OriginalBitmap.Width;
                double ratioH = availH / _currentItem.OriginalBitmap.Height;
                ApplyZoom(Math.Min(ratioW, ratioH));
            }
            else
            {
                double availW = CanvasScrollViewer.ActualWidth - 30;
                double availH = CanvasScrollViewer.ActualHeight - 30;
                if (availW <= 0 || availH <= 0) return;

                double ratioW = availW / _currentItem.OriginalBitmap.Width;
                double ratioH = availH / _currentItem.OriginalBitmap.Height;
                ApplyZoom(Math.Min(ratioW, ratioH));
            }
        }

        private void OnCanvasMouseWheel(object sender, MouseWheelEventArgs e)
        {
            double factor = e.Delta > 0 ? 1.15 : (1.0 / 1.15);
            ApplyZoom(_currentZoom * factor);
            e.Handled = true;
        }

        private void OnSideMouseWheel(object sender, MouseWheelEventArgs e)
        {
            double factor = e.Delta > 0 ? 1.15 : (1.0 / 1.15);
            ApplyZoom(_currentZoom * factor);
            e.Handled = true;
        }

        private void ApplyZoom(double newZoom)
        {
            _currentZoom = Math.Clamp(newZoom, 0.1, 5.0);
            ZoomTransform.ScaleX = _currentZoom;
            ZoomTransform.ScaleY = _currentZoom;
            if (SideOriginalZoom != null)
            {
                SideOriginalZoom.ScaleX = _currentZoom;
                SideOriginalZoom.ScaleY = _currentZoom;
            }
            if (SideTranslatedZoom != null)
            {
                SideTranslatedZoom.ScaleX = _currentZoom;
                SideTranslatedZoom.ScaleY = _currentZoom;
            }
            ZoomPercentLabel.Text = $"{Math.Round(_currentZoom * 100)}%";
        }

        // ===================== SYNCHRONIZED SIDE-BY-SIDE SCROLL =====================
        private bool _isSyncingScroll = false;
        private void OnSideOriginalScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (_isSyncingScroll || SideTranslatedScrollViewer == null) return;
            _isSyncingScroll = true;
            try
            {
                SideTranslatedScrollViewer.ScrollToHorizontalOffset(SideOriginalScrollViewer.HorizontalOffset);
                SideTranslatedScrollViewer.ScrollToVerticalOffset(SideOriginalScrollViewer.VerticalOffset);
            }
            finally { _isSyncingScroll = false; }
        }

        private void OnSideTranslatedScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (_isSyncingScroll || SideOriginalScrollViewer == null) return;
            _isSyncingScroll = true;
            try
            {
                SideOriginalScrollViewer.ScrollToHorizontalOffset(SideTranslatedScrollViewer.HorizontalOffset);
                SideOriginalScrollViewer.ScrollToVerticalOffset(SideTranslatedScrollViewer.VerticalOffset);
            }
            finally { _isSyncingScroll = false; }
        }

        private void OnSideMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.MiddleButton == MouseButtonState.Pressed || (e.LeftButton == MouseButtonState.Pressed && Keyboard.IsKeyDown(Key.Space)))
            {
                _isPanning = true;
                var sv = sender as ScrollViewer ?? SideOriginalScrollViewer;
                _lastPanMousePos = e.GetPosition(sv);
                sv.Cursor = Cursors.SizeAll;
                sv.CaptureMouse();
                e.Handled = true;
            }
        }

        private void OnSideMouseMove(object sender, MouseEventArgs e)
        {
            if (_isPanning)
            {
                var sv = sender as ScrollViewer ?? SideOriginalScrollViewer;
                var cur = e.GetPosition(sv);
                double deltaX = cur.X - _lastPanMousePos.X;
                double deltaY = cur.Y - _lastPanMousePos.Y;
                _lastPanMousePos = cur;

                SideOriginalScrollViewer?.ScrollToHorizontalOffset(SideOriginalScrollViewer.HorizontalOffset - deltaX);
                SideOriginalScrollViewer?.ScrollToVerticalOffset(SideOriginalScrollViewer.VerticalOffset - deltaY);
                SideTranslatedScrollViewer?.ScrollToHorizontalOffset(SideTranslatedScrollViewer.HorizontalOffset - deltaX);
                SideTranslatedScrollViewer?.ScrollToVerticalOffset(SideTranslatedScrollViewer.VerticalOffset - deltaY);
                e.Handled = true;
            }
        }

        private void OnSideMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_isPanning)
            {
                _isPanning = false;
                var sv = sender as ScrollViewer ?? SideOriginalScrollViewer;
                sv.ReleaseMouseCapture();
                sv.Cursor = Cursors.Arrow;
                e.Handled = true;
            }
        }

        private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.MiddleButton == MouseButtonState.Pressed || (e.LeftButton == MouseButtonState.Pressed && Keyboard.IsKeyDown(Key.Space)))
            {
                _isPanning = true;
                _lastPanMousePos = e.GetPosition(CanvasScrollViewer);
                CanvasScrollViewer.Cursor = Cursors.SizeAll;
                CanvasScrollViewer.CaptureMouse();
                e.Handled = true;
            }
        }

        private void OnCanvasMouseMove(object sender, MouseEventArgs e)
        {
            if (_isPanning)
            {
                var cur = e.GetPosition(CanvasScrollViewer);
                double deltaX = cur.X - _lastPanMousePos.X;
                double deltaY = cur.Y - _lastPanMousePos.Y;
                _lastPanMousePos = cur;

                CanvasScrollViewer.ScrollToHorizontalOffset(CanvasScrollViewer.HorizontalOffset - deltaX);
                CanvasScrollViewer.ScrollToVerticalOffset(CanvasScrollViewer.VerticalOffset - deltaY);
                e.Handled = true;
            }
        }

        private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_isPanning)
            {
                _isPanning = false;
                CanvasScrollViewer.ReleaseMouseCapture();
                CanvasScrollViewer.Cursor = Cursors.Arrow;
                e.Handled = true;
            }
        }

        // ===================== SAVE & EXPORT =====================
        private void OnSaveCurrentClicked(object sender, RoutedEventArgs e)
        {
            if (_currentItem == null) return;
            SaveItemToFile(_currentItem);
        }

        private void OnSaveAllClicked(object sender, RoutedEventArgs e)
        {
            var doneItems = _queue.Where(q => q.InpaintedBitmap != null).ToList();
            if (doneItems.Count == 0)
            {
                StatusMessageLabel.Text = "No translated pages to save. Translate pages first!";
                return;
            }

            string outDir = GetOutputDir();
            foreach (var item in doneItems)
            {
                SaveItemToFile(item, outDir);
            }
            StatusMessageLabel.Text = $"Saved {doneItems.Count} translated pages to {outDir}";
        }

        private void SaveItemToFile(ImageLensItem item, string? customDir = null)
        {
            var bmp = item.InpaintedBitmap ?? item.OriginalBitmap;
            if (bmp == null) return;

            string outDir = customDir ?? GetOutputDir();
            string baseName = System.IO.Path.GetFileNameWithoutExtension(item.FileName);
            string outPath = System.IO.Path.Combine(outDir, $"{baseName}_translated.png");

            try
            {
                bmp.Save(outPath, ImageFormat.Png);
                StatusMessageLabel.Text = $"Saved translated image: {System.IO.Path.GetFileName(outPath)}";
            }
            catch (Exception ex)
            {
                StatusMessageLabel.Text = $"Failed to save image: {ex.Message}";
            }
        }

        private string GetOutputDir()
        {
            string appDir = AppDomain.CurrentDomain.BaseDirectory;
            string outDir = System.IO.Path.Combine(appDir, "image_translate_output");
            Directory.CreateDirectory(outDir);
            return outDir;
        }

        private void OnOpenOutputFolderClicked(object sender, RoutedEventArgs e)
        {
            string outDir = GetOutputDir();
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", outDir) { UseShellExecute = true });
            }
            catch { }
        }

        private static double CalculateFittingWpfFontSize(
            string text,
            string primaryFontName,
            FontWeight weight,
            double targetSize,
            double maxWidth,
            double maxHeight)
        {
            if (string.IsNullOrWhiteSpace(text) || maxWidth <= 8 || maxHeight <= 8)
                return Math.Clamp(targetSize, 8.5, 36.0);

            var typeface = new Typeface(
                new System.Windows.Media.FontFamily(primaryFontName),
                FontStyles.Normal,
                weight,
                FontStretches.Normal);

            double startSize = Math.Clamp(Math.Min(targetSize * 1.05, targetSize + 1.0), 8.5, 36.0);

            for (double size = startSize; size >= 8.0; size -= 0.5)
            {
                var formatted = new FormattedText(
                    text,
                    System.Globalization.CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    typeface,
                    size,
                    System.Windows.Media.Brushes.Black,
                    1.0)
                {
                    MaxTextWidth = Math.Max(10, maxWidth),
                    Trimming = TextTrimming.WordEllipsis
                };

                if (formatted.Height <= maxHeight && formatted.Width <= maxWidth + 4)
                {
                    return size;
                }
            }

            return Math.Max(8.0, targetSize * 0.75);
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            _activeCts?.Cancel();
            _activeCts?.Dispose();
            foreach (var item in _queue)
            {
                item.Dispose();
            }
        }
    }
}
