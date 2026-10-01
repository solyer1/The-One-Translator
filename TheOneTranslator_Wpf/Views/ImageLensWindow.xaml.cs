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

        // Edit Mode & Inpaint Drawing State
        private enum BubbleDragMode { None, Move, Resize }
        private BubbleDragMode _bubbleDragMode = BubbleDragMode.None;
        private string _activeResizeHandle = ""; // "NW", "N", "NE", "E", "SE", "S", "SW", "W"
        private Point _dragStartMousePt;
        private Rect _dragStartBubblePixelRect;
        private Rect _dragStartBubbleNormalizedRect;
        private System.Windows.Shapes.Polyline? _liveBrushPolyline;

        private class UndoStep
        {
            public Bitmap InpaintedBitmap { get; set; } = null!;
            public List<MangaTextBubble> BubblesSnapshot { get; set; } = new();
        }

        private readonly Stack<UndoStep> _undoSteps = new();
        private List<MangaTextBubble>? _preDragBubblesSnapshot = null;
        private Bitmap? _preDragBitmap = null;

        private bool _isEditMode = false;
        private string _editorTool = "Select"; // "Select", "Brush", "Line", "AddBubble", "Eyedropper"
        private MangaTextBubble? _selectedBubble = null;
        private Color _drawColor = Colors.White;
        private float _brushThickness = 8f;
        private bool _isDrawingStroke = false;
        private Point _strokeStartPoint;
        private readonly List<System.Drawing.Point> _currentStrokePoints = new();
        private bool _isEyedropperForBubble = false;
        private bool _isAddingBubbleBox = false;
        private Point _addBubbleStartPt;
        private bool _isUpdatingUi = false;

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
                    targetProv = _configService.Config.SelectedProvider;
                    if (string.IsNullOrEmpty(targetProv) || !providerNames.Contains(targetProv))
                    {
                        targetProv = providerNames.FirstOrDefault() ?? "Mistral";
                    }
                }
                StudioProviderComboBox.SelectedItem = targetProv;
                PopulateModelsForProvider(targetProv, initialModel);
            }
            finally
            {
                _isInitializing = false;
            }

            // Populate Prompts
            RefreshStudioPrompts();

            // Register key bindings for Hold Space to peek
            PreviewKeyDown += OnWindowPreviewKeyDown;
            PreviewKeyUp += OnWindowPreviewKeyUp;

            StatusMessageLabel.Text = "Mode: Comic Bubble • Speech bubbles for manga scans and webtoons.";
            ApplyLocalization();
        }

        private void RefreshStudioPrompts()
        {
            var promptKeys = _configService.Config.CustomPrompts.Keys.ToList();
            if (!promptKeys.Contains("Default Translation"))
            {
                promptKeys.Insert(0, "Default Translation");
            }
            StudioPromptComboBox.ItemsSource = promptKeys;
            string selected = _configService.Config.SelectedPromptName;
            StudioPromptComboBox.SelectedItem = promptKeys.Contains(selected) ? selected : promptKeys.FirstOrDefault();
        }

        private void OnStudioPromptChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing) return;
            if (StudioPromptComboBox.SelectedItem is string promptName && !string.IsNullOrWhiteSpace(promptName))
            {
                _configService.Config.SelectedPromptName = promptName;
                _configService.SaveConfig();
            }
        }

        private void OnEditPromptsClicked(object sender, RoutedEventArgs e)
        {
            var dialog = new Dialogs.PromptEditorDialog(_configService) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                RefreshStudioPrompts();
            }
        }

        private void ApplyLocalization()
        {
            if (LocalizationService.Instance.IsThai)
            {
                StudioPromptTitleLabel.Text = LocalizationService.Instance.T("Manga_Prompt_Label", "คำสั่ง:");
                StudioPromptComboBox.ToolTip = LocalizationService.Instance.T("Manga_Prompt_Tooltip", "เลือกสไตล์คำสั่งการแปล (บุคลิกตัวละคร/น้ำเสียง/พจนานุกรม) สำหรับมังงะสตูดิโอ");
                EditPromptBtn.ToolTip = LocalizationService.Instance.T("Manga_Prompt_Edit_Tooltip", "แก้ไขหรือสร้างชุดคำสั่งแปลภาษาใหม่");
                TargetLangTitleLabel.Text = "ภาษา:";
                TranslateCurrentBtn.Content = "⚡ แปลหน้านี้";
                TranslateAllBtn.Content = "⚡ แปลทั้งหมด (ชุด)";
                PeekOriginalBtn.Content = "👁️ ดูภาพต้นฉบับ";
                SplitSliderToggleBtn.Content = "↔ แถบเปรียบเทียบ";
                SideBySideBtn.Content = "◫ คู่ขนาน";
                EditModeToggleBtn.Content = "🎨 โหมดแก้ไข";
                StatusMessageLabel.Text = "โหมด: มังงะบอลลูน • ใส่คำแปลในบอลลูนคำพูดสำหรับมังงะและเว็บตูน";
            }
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
            _configService.Config.SelectedProvider = pname;
            _configService.SaveConfig();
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

        public void AddCapturedBitmap(Bitmap bmp, string? customName = null, bool autoTranslate = true)
        {
            if (bmp == null) return;
            string name = customName ?? $"Manga_Capture_{DateTime.Now:yyyyMMdd_HHmmss}.png";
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
            StatusMessageLabel.Text = $"Manga capture added: {name}";

            if (autoTranslate)
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(async () =>
                {
                    await TranslateItemAsync(item);
                }));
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
            EditorDrawingCanvas.Width = w;
            EditorDrawingCanvas.Height = h;
            EditorSelectionCanvas.Width = w;
            EditorSelectionCanvas.Height = h;

            if (_isEditMode)
            {
                DeselectBubble();
                while (_undoSteps.Count > 0)
                {
                    try { _undoSteps.Pop().InpaintedBitmap.Dispose(); } catch { }
                }
                UndoStrokeBtn.IsEnabled = false;
                if (_currentItem.InpaintedBitmap != null)
                {
                    SaveUndoSnapshot();
                }
            }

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
                else
                {
                    pillBg = new SolidColorBrush(bubble.BackgroundColor);
                    pillFg = new SolidColorBrush(bubble.TextColor);
                    pillBorder = System.Windows.Media.Brushes.Transparent;
                    cornerRadius = Math.Min(8, Math.Min(bw, bh) / 4);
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
            string? promptName = StudioPromptComboBox.SelectedItem as string;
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
                    promptName: promptName,
                    ct: _activeCts.Token);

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
            // Ctrl+Z: Undo last drawing stroke, move, resize, or bubble edit
            if (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase || Keyboard.FocusedElement is TextBox)
                {
                    // Allow textbox native undo if currently typing text
                    return;
                }

                if (_undoSteps.Count > 0)
                {
                    OnUndoStrokeClicked(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                }
                else
                {
                    StatusMessageLabel.Text = "Nothing to undo.";
                    e.Handled = true;
                    return;
                }
            }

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
                return;
            }

            if (_isEditMode && e.LeftButton == MouseButtonState.Pressed && _currentItem != null && _currentItem.OriginalBitmap != null)
            {
                Point imgPt = e.GetPosition(OriginalDisplayImage);
                int imgW = _currentItem.OriginalBitmap.Width;
                int imgH = _currentItem.OriginalBitmap.Height;

                if (imgPt.X >= 0 && imgPt.X < imgW && imgPt.Y >= 0 && imgPt.Y < imgH)
                {
                    if (_editorTool == "Select")
                    {
                        // 1. If a bubble is already selected, check if user clicked on one of its 8 resize handles
                        if (_selectedBubble != null)
                        {
                            var bRect = _selectedBubble.GetPixelBounds(imgW, imgH);
                            string handle = GetResizeHandleAtPoint(imgPt, bRect, 10.0);
                            if (!string.IsNullOrEmpty(handle))
                            {
                                _preDragBubblesSnapshot = _currentItem.Bubbles.Select(b => b.Clone()).ToList();
                                _preDragBitmap = _currentItem.InpaintedBitmap != null ? (Bitmap)_currentItem.InpaintedBitmap.Clone() : null;
                                _dragStartBubbleNormalizedRect = _selectedBubble.NormalizedBounds;

                                _bubbleDragMode = BubbleDragMode.Resize;
                                _activeResizeHandle = handle;
                                _dragStartMousePt = imgPt;
                                _dragStartBubblePixelRect = bRect;
                                CanvasScrollViewer.Cursor = GetCursorForHandle(handle);
                                CanvasScrollViewer.CaptureMouse();
                                e.Handled = true;
                                return;
                            }

                            // 2. Check if user clicked inside the currently selected bubble to move it
                            if (bRect.Contains(imgPt))
                            {
                                _preDragBubblesSnapshot = _currentItem.Bubbles.Select(b => b.Clone()).ToList();
                                _preDragBitmap = _currentItem.InpaintedBitmap != null ? (Bitmap)_currentItem.InpaintedBitmap.Clone() : null;
                                _dragStartBubbleNormalizedRect = _selectedBubble.NormalizedBounds;

                                _bubbleDragMode = BubbleDragMode.Move;
                                _dragStartMousePt = imgPt;
                                _dragStartBubblePixelRect = bRect;
                                CanvasScrollViewer.Cursor = Cursors.SizeAll;
                                CanvasScrollViewer.CaptureMouse();
                                e.Handled = true;
                                return;
                            }
                        }

                        // 3. Check if user clicked on any other bubble to select and immediately begin moving
                        MangaTextBubble? hitBubble = null;
                        for (int i = _currentItem.Bubbles.Count - 1; i >= 0; i--)
                        {
                            var b = _currentItem.Bubbles[i];
                            var rect = b.GetPixelBounds(imgW, imgH);
                            if (rect.Contains(imgPt))
                            {
                                hitBubble = b;
                                break;
                            }
                        }

                        if (hitBubble != null)
                        {
                            SelectBubble(hitBubble);
                            _preDragBubblesSnapshot = _currentItem.Bubbles.Select(b => b.Clone()).ToList();
                            _preDragBitmap = _currentItem.InpaintedBitmap != null ? (Bitmap)_currentItem.InpaintedBitmap.Clone() : null;
                            _dragStartBubbleNormalizedRect = hitBubble.NormalizedBounds;

                            _bubbleDragMode = BubbleDragMode.Move;
                            _dragStartMousePt = imgPt;
                            _dragStartBubblePixelRect = hitBubble.GetPixelBounds(imgW, imgH);
                            CanvasScrollViewer.Cursor = Cursors.SizeAll;
                            CanvasScrollViewer.CaptureMouse();
                        }
                        else
                        {
                            DeselectBubble();
                        }
                        e.Handled = true;
                        return;
                    }
                    else if (_editorTool == "Eyedropper")
                    {
                        var bmp = _currentItem.InpaintedBitmap ?? _currentItem.OriginalBitmap;
                        int px = Math.Clamp((int)imgPt.X, 0, bmp.Width - 1);
                        int py = Math.Clamp((int)imgPt.Y, 0, bmp.Height - 1);
                        var sampledGdi = bmp.GetPixel(px, py);
                        var sampledWpf = Color.FromRgb(sampledGdi.R, sampledGdi.G, sampledGdi.B);

                        if (_isEyedropperForBubble && _selectedBubble != null)
                        {
                            SetSelectedBubbleBg(sampledWpf);
                            ToolSelectBtn.IsChecked = true;
                            _editorTool = "Select";
                            CanvasScrollViewer.Cursor = Cursors.Arrow;
                            StatusMessageLabel.Text = $"Sampled bubble background color: #{sampledWpf.R:X2}{sampledWpf.G:X2}{sampledWpf.B:X2}";
                        }
                        else
                        {
                            SetDrawColor(sampledWpf);
                            ToolBrushBtn.IsChecked = true;
                            _editorTool = "Brush";
                            CanvasScrollViewer.Cursor = Cursors.Pen;
                            StatusMessageLabel.Text = $"Sampled brush stroke color: #{sampledWpf.R:X2}{sampledWpf.G:X2}{sampledWpf.B:X2}";
                        }
                        e.Handled = true;
                        return;
                    }
                    else if (_editorTool == "Brush")
                    {
                        if (_currentItem.InpaintedBitmap == null)
                        {
                            _currentItem.InpaintedBitmap = new Bitmap(_currentItem.OriginalBitmap.Width, _currentItem.OriginalBitmap.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                            using var gInit = Graphics.FromImage(_currentItem.InpaintedBitmap);
                            gInit.DrawImage(_currentItem.OriginalBitmap, 0, 0, _currentItem.OriginalBitmap.Width, _currentItem.OriginalBitmap.Height);
                        }
                        _isDrawingStroke = true;
                        _currentStrokePoints.Clear();
                        _currentStrokePoints.Add(new System.Drawing.Point((int)imgPt.X, (int)imgPt.Y));

                        // Lag-free Direct3D hardware-accelerated preview stroke on WPF canvas
                        if (_liveBrushPolyline != null)
                        {
                            EditorDrawingCanvas.Children.Remove(_liveBrushPolyline);
                        }
                        _liveBrushPolyline = new System.Windows.Shapes.Polyline
                        {
                            Stroke = new SolidColorBrush(_drawColor),
                            StrokeThickness = _brushThickness,
                            StrokeStartLineCap = PenLineCap.Round,
                            StrokeEndLineCap = PenLineCap.Round,
                            StrokeLineJoin = PenLineJoin.Round
                        };
                        _liveBrushPolyline.Points.Add(imgPt);
                        EditorDrawingCanvas.Children.Add(_liveBrushPolyline);

                        CanvasScrollViewer.CaptureMouse();
                        e.Handled = true;
                        return;
                    }
                    else if (_editorTool == "Line")
                    {
                        if (_currentItem.InpaintedBitmap == null)
                        {
                            _currentItem.InpaintedBitmap = new Bitmap(_currentItem.OriginalBitmap.Width, _currentItem.OriginalBitmap.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                            using var gInit = Graphics.FromImage(_currentItem.InpaintedBitmap);
                            gInit.DrawImage(_currentItem.OriginalBitmap, 0, 0, _currentItem.OriginalBitmap.Width, _currentItem.OriginalBitmap.Height);
                        }
                        _isDrawingStroke = true;
                        _strokeStartPoint = imgPt;
                        EditorDrawingCanvas.Children.Clear();
                        CanvasScrollViewer.CaptureMouse();
                        e.Handled = true;
                        return;
                    }
                    else if (_editorTool == "AddBubble")
                    {
                        _isAddingBubbleBox = true;
                        _addBubbleStartPt = imgPt;
                        EditorDrawingCanvas.Children.Clear();
                        CanvasScrollViewer.CaptureMouse();
                        e.Handled = true;
                        return;
                    }
                }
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
                return;
            }

            if (_isEditMode && _currentItem != null && _currentItem.OriginalBitmap != null)
            {
                Point cur = e.GetPosition(OriginalDisplayImage);
                int imgW = _currentItem.OriginalBitmap.Width;
                int imgH = _currentItem.OriginalBitmap.Height;

                // 1. Mouse hover cursor updates when not dragging
                if (e.LeftButton != MouseButtonState.Pressed && _editorTool == "Select")
                {
                    if (_selectedBubble != null)
                    {
                        var bRect = _selectedBubble.GetPixelBounds(imgW, imgH);
                        string handle = GetResizeHandleAtPoint(cur, bRect, 10.0);
                        if (!string.IsNullOrEmpty(handle))
                        {
                            CanvasScrollViewer.Cursor = GetCursorForHandle(handle);
                            return;
                        }
                        else if (bRect.Contains(cur))
                        {
                            CanvasScrollViewer.Cursor = Cursors.SizeAll;
                            return;
                        }
                    }

                    // Check if hovering over any other bubble
                    bool overAny = false;
                    for (int i = _currentItem.Bubbles.Count - 1; i >= 0; i--)
                    {
                        if (_currentItem.Bubbles[i].GetPixelBounds(imgW, imgH).Contains(cur))
                        {
                            overAny = true;
                            break;
                        }
                    }
                    CanvasScrollViewer.Cursor = overAny ? Cursors.Hand : Cursors.Arrow;
                    return;
                }

                // 2. Moving speech bubble
                if (_bubbleDragMode == BubbleDragMode.Move && _selectedBubble != null)
                {
                    double dx = cur.X - _dragStartMousePt.X;
                    double dy = cur.Y - _dragStartMousePt.Y;

                    double newX = Math.Clamp(_dragStartBubblePixelRect.X + dx, 0, Math.Max(0, imgW - _dragStartBubblePixelRect.Width));
                    double newY = Math.Clamp(_dragStartBubblePixelRect.Y + dy, 0, Math.Max(0, imgH - _dragStartBubblePixelRect.Height));
                    double newW = Math.Min(imgW - newX, _dragStartBubblePixelRect.Width);
                    double newH = Math.Min(imgH - newY, _dragStartBubblePixelRect.Height);

                    _selectedBubble.NormalizedBounds = new Rect(newX / imgW, newY / imgH, newW / imgW, newH / imgH);
                    UpdateBubbleSelectionBox();
                    e.Handled = true;
                    return;
                }

                // 3. Resizing speech bubble
                if (_bubbleDragMode == BubbleDragMode.Resize && _selectedBubble != null)
                {
                    double dx = cur.X - _dragStartMousePt.X;
                    double dy = cur.Y - _dragStartMousePt.Y;

                    double newX = _dragStartBubblePixelRect.X;
                    double newY = _dragStartBubblePixelRect.Y;
                    double newW = _dragStartBubblePixelRect.Width;
                    double newH = _dragStartBubblePixelRect.Height;

                    if (_activeResizeHandle.Contains("W"))
                    {
                        newX = Math.Min(_dragStartBubblePixelRect.Right - 20, _dragStartBubblePixelRect.X + dx);
                        newW = _dragStartBubblePixelRect.Right - newX;
                    }
                    if (_activeResizeHandle.Contains("E"))
                    {
                        newW = Math.Max(20, _dragStartBubblePixelRect.Width + dx);
                    }
                    if (_activeResizeHandle.Contains("N"))
                    {
                        newY = Math.Min(_dragStartBubblePixelRect.Bottom - 16, _dragStartBubblePixelRect.Y + dy);
                        newH = _dragStartBubblePixelRect.Bottom - newY;
                    }
                    if (_activeResizeHandle.Contains("S"))
                    {
                        newH = Math.Max(16, _dragStartBubblePixelRect.Height + dy);
                    }

                    newX = Math.Max(0, newX);
                    newY = Math.Max(0, newY);
                    newW = Math.Min(imgW - newX, newW);
                    newH = Math.Min(imgH - newY, newH);

                    _selectedBubble.NormalizedBounds = new Rect(newX / imgW, newY / imgH, newW / imgW, newH / imgH);
                    UpdateBubbleSelectionBox();
                    e.Handled = true;
                    return;
                }

                // 4. Smooth Inpaint Brush Drawing (Zero Lag Vector Preview)
                if (_isDrawingStroke && _editorTool == "Brush" && _liveBrushPolyline != null)
                {
                    _currentStrokePoints.Add(new System.Drawing.Point((int)cur.X, (int)cur.Y));
                    _liveBrushPolyline.Points.Add(cur);
                    e.Handled = true;
                    return;
                }

                // 5. Line Drawing Preview
                if (_isDrawingStroke && _editorTool == "Line")
                {
                    EditorDrawingCanvas.Children.Clear();
                    var line = new System.Windows.Shapes.Line
                    {
                        X1 = _strokeStartPoint.X,
                        Y1 = _strokeStartPoint.Y,
                        X2 = cur.X,
                        Y2 = cur.Y,
                        Stroke = new SolidColorBrush(_drawColor),
                        StrokeThickness = _brushThickness,
                        StrokeStartLineCap = PenLineCap.Round,
                        StrokeEndLineCap = PenLineCap.Round
                    };
                    EditorDrawingCanvas.Children.Add(line);
                    e.Handled = true;
                    return;
                }

                // 6. Add Bubble Drag Box Preview
                if (_isAddingBubbleBox && _editorTool == "AddBubble")
                {
                    EditorDrawingCanvas.Children.Clear();
                    double rx = Math.Min(_addBubbleStartPt.X, cur.X);
                    double ry = Math.Min(_addBubbleStartPt.Y, cur.Y);
                    double rw = Math.Abs(cur.X - _addBubbleStartPt.X);
                    double rh = Math.Abs(cur.Y - _addBubbleStartPt.Y);

                    var rect = new System.Windows.Shapes.Rectangle
                    {
                        Width = rw,
                        Height = rh,
                        Stroke = new SolidColorBrush(Color.FromRgb(0, 240, 255)),
                        StrokeThickness = 2,
                        StrokeDashArray = new DoubleCollection { 4, 2 },
                        Fill = new SolidColorBrush(Color.FromArgb(40, 0, 240, 255)),
                        RadiusX = 4,
                        RadiusY = 4
                    };
                    Canvas.SetLeft(rect, rx);
                    Canvas.SetTop(rect, ry);
                    EditorDrawingCanvas.Children.Add(rect);
                    e.Handled = true;
                    return;
                }
            }
        }

        private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_isPanning)
            {
                _isPanning = false;
                CanvasScrollViewer.ReleaseMouseCapture();
                CanvasScrollViewer.Cursor = _isEditMode ? GetToolCursor(_editorTool) : Cursors.Arrow;
                e.Handled = true;
                return;
            }

            if (_isEditMode)
            {
                // Finished Moving or Resizing Speech Bubble
                if (_bubbleDragMode != BubbleDragMode.None)
                {
                    _bubbleDragMode = BubbleDragMode.None;
                    CanvasScrollViewer.ReleaseMouseCapture();
                    CanvasScrollViewer.Cursor = Cursors.Arrow;

                    bool didChange = _selectedBubble != null &&
                        (Math.Abs(_selectedBubble.NormalizedBounds.X - _dragStartBubbleNormalizedRect.X) > 0.0001 ||
                         Math.Abs(_selectedBubble.NormalizedBounds.Y - _dragStartBubbleNormalizedRect.Y) > 0.0001 ||
                         Math.Abs(_selectedBubble.NormalizedBounds.Width - _dragStartBubbleNormalizedRect.Width) > 0.0001 ||
                         Math.Abs(_selectedBubble.NormalizedBounds.Height - _dragStartBubbleNormalizedRect.Height) > 0.0001);

                    if (didChange && _preDragBubblesSnapshot != null && _preDragBitmap != null)
                    {
                        PushUndoStep(_preDragBitmap, _preDragBubblesSnapshot);
                        _preDragBitmap = null;
                        _preDragBubblesSnapshot = null;
                        ReInpaintAndRefresh();
                        StatusMessageLabel.Text = "Updated speech bubble position and size. (Press Ctrl+Z to undo)";
                    }
                    else
                    {
                        _preDragBitmap?.Dispose();
                        _preDragBitmap = null;
                        _preDragBubblesSnapshot = null;
                    }

                    e.Handled = true;
                    return;
                }

                // Finished Brush Stroke -> Commit to InpaintedBitmap cleanly with 0 lag
                if (_isDrawingStroke && _editorTool == "Brush")
                {
                    _isDrawingStroke = false;
                    CanvasScrollViewer.ReleaseMouseCapture();

                    if (_liveBrushPolyline != null)
                    {
                        EditorDrawingCanvas.Children.Remove(_liveBrushPolyline);
                        _liveBrushPolyline = null;
                    }

                    if (_currentItem?.InpaintedBitmap != null && _currentStrokePoints.Count > 0)
                    {
                        SaveUndoSnapshot();
                        using var g = Graphics.FromImage(_currentItem.InpaintedBitmap);
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

                        if (_currentStrokePoints.Count >= 2)
                        {
                            using var pen = new System.Drawing.Pen(
                                System.Drawing.Color.FromArgb(_drawColor.A, _drawColor.R, _drawColor.G, _drawColor.B),
                                _brushThickness)
                            {
                                StartCap = System.Drawing.Drawing2D.LineCap.Round,
                                EndCap = System.Drawing.Drawing2D.LineCap.Round,
                                LineJoin = System.Drawing.Drawing2D.LineJoin.Round
                            };
                            g.DrawLines(pen, _currentStrokePoints.ToArray());
                        }
                        else
                        {
                            using var brush = new SolidBrush(System.Drawing.Color.FromArgb(_drawColor.A, _drawColor.R, _drawColor.G, _drawColor.B));
                            var pt = _currentStrokePoints[0];
                            g.FillEllipse(brush, pt.X - (_brushThickness / 2f), pt.Y - (_brushThickness / 2f), _brushThickness, _brushThickness);
                        }

                        _currentStrokePoints.Clear();
                        RefreshInpaintedSource();
                    }
                    e.Handled = true;
                    return;
                }

                // Finished Line
                if (_isDrawingStroke && _editorTool == "Line")
                {
                    _isDrawingStroke = false;
                    CanvasScrollViewer.ReleaseMouseCapture();
                    EditorDrawingCanvas.Children.Clear();

                    if (_currentItem?.InpaintedBitmap != null)
                    {
                        SaveUndoSnapshot();
                        Point cur = e.GetPosition(OriginalDisplayImage);
                        using (var g = Graphics.FromImage(_currentItem.InpaintedBitmap))
                        {
                            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                            using var pen = new System.Drawing.Pen(
                                System.Drawing.Color.FromArgb(_drawColor.A, _drawColor.R, _drawColor.G, _drawColor.B),
                                _brushThickness)
                            {
                                StartCap = System.Drawing.Drawing2D.LineCap.Round,
                                EndCap = System.Drawing.Drawing2D.LineCap.Round
                            };
                            g.DrawLine(pen, (float)_strokeStartPoint.X, (float)_strokeStartPoint.Y, (float)cur.X, (float)cur.Y);
                        }
                        RefreshInpaintedSource();
                    }
                    e.Handled = true;
                    return;
                }

                // Finished Adding Bubble Box
                if (_isAddingBubbleBox && _editorTool == "AddBubble")
                {
                    _isAddingBubbleBox = false;
                    CanvasScrollViewer.ReleaseMouseCapture();
                    EditorDrawingCanvas.Children.Clear();

                    if (_currentItem?.OriginalBitmap != null)
                    {
                        int imgW = _currentItem.OriginalBitmap.Width;
                        int imgH = _currentItem.OriginalBitmap.Height;
                        Point cur = e.GetPosition(OriginalDisplayImage);

                        double rx = Math.Min(_addBubbleStartPt.X, cur.X);
                        double ry = Math.Min(_addBubbleStartPt.Y, cur.Y);
                        double rw = Math.Abs(cur.X - _addBubbleStartPt.X);
                        double rh = Math.Abs(cur.Y - _addBubbleStartPt.Y);

                        if (rw >= 20 && rh >= 16)
                        {
                            var newBubble = new MangaTextBubble
                            {
                                NormalizedBounds = new Rect(rx / imgW, ry / imgH, rw / imgW, rh / imgH),
                                TranslatedText = "New Dialogue",
                                OriginalText = "",
                                BubbleType = "speech",
                                BackgroundColor = Colors.White,
                                TextColor = Color.FromRgb(15, 15, 20),
                                HasCustomColors = true
                            };

                            _currentItem.Bubbles.Add(newBubble);
                            BubbleCountLabel.Text = $"{_currentItem.Bubbles.Count} Bubbles";
                            ToolSelectBtn.IsChecked = true;
                            _editorTool = "Select";
                            CanvasScrollViewer.Cursor = Cursors.Arrow;
                            SelectBubble(newBubble);
                            ReRenderEntirePage();
                            StatusMessageLabel.Text = "Added new bubble! Drag handles to resize, or drag center to move.";
                        }
                    }
                    e.Handled = true;
                    return;
                }
            }
        }

        // ===================== EDIT MODE & INPAINT EDITOR =====================
        private void OnEditModeToggleClicked(object sender, RoutedEventArgs e)
        {
            _isEditMode = EditModeToggleBtn.IsChecked == true;
            EditModeSidebar.Visibility = _isEditMode ? Visibility.Visible : Visibility.Collapsed;

            if (_isEditMode)
            {
                if (_isSplitView)
                {
                    _isSplitView = false;
                    SplitSliderToggleBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252540"));
                    SplitSliderToggleBtn.Foreground = Brushes.White;
                    UpdateSplitClip();
                }
                if (_isSideBySide)
                {
                    _isSideBySide = false;
                    SideBySideBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252540"));
                    SideBySideBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#8888AA"));
                    SideBySideContainer.Visibility = Visibility.Collapsed;
                    CanvasScrollViewer.Visibility = Visibility.Visible;
                }

                LensOverlayCanvas.IsHitTestVisible = false;

                if (_currentItem != null)
                {
                    if (_currentItem.InpaintedBitmap == null && _currentItem.OriginalBitmap != null)
                    {
                        _currentItem.InpaintedBitmap = new Bitmap(_currentItem.OriginalBitmap.Width, _currentItem.OriginalBitmap.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                        using var gInit = Graphics.FromImage(_currentItem.InpaintedBitmap);
                        gInit.DrawImage(_currentItem.OriginalBitmap, 0, 0, _currentItem.OriginalBitmap.Width, _currentItem.OriginalBitmap.Height);
                        RefreshInpaintedSource();
                    }
                    while (_undoSteps.Count > 0)
                    {
                        try { _undoSteps.Pop().InpaintedBitmap.Dispose(); } catch { }
                    }
                    SaveUndoSnapshot();
                }

                OnToolChanged(this, new RoutedEventArgs());
                StatusMessageLabel.Text = "Edit Mode Active: Select speech bubbles to customize text/color, or use Brush/Line to edit artwork.";
            }
            else
            {
                DeselectBubble();
                LensOverlayCanvas.IsHitTestVisible = true;
                CanvasScrollViewer.Cursor = Cursors.Arrow;
                EditorDrawingCanvas.Children.Clear();
                EditorSelectionCanvas.Children.Clear();
                StatusMessageLabel.Text = "Exited Edit Mode.";
            }
        }

        private void OnCloseEditModeClicked(object sender, RoutedEventArgs e)
        {
            EditModeToggleBtn.IsChecked = false;
            OnEditModeToggleClicked(sender, e);
        }

        private void OnToolChanged(object sender, RoutedEventArgs e)
        {
            if (!_isEditMode || CanvasScrollViewer == null) return;

            if (ToolSelectBtn?.IsChecked == true)
            {
                _editorTool = "Select";
                CanvasScrollViewer.Cursor = Cursors.Arrow;
                StatusMessageLabel.Text = "Select Tool: Click any speech bubble on the page to customize it.";
            }
            else if (ToolBrushBtn?.IsChecked == true)
            {
                _editorTool = "Brush";
                CanvasScrollViewer.Cursor = Cursors.Pen;
                StatusMessageLabel.Text = $"Brush Tool ({_brushThickness}px): Paint directly on image to erase unwanted text or redraw contours.";
            }
            else if (ToolLineBtn?.IsChecked == true)
            {
                _editorTool = "Line";
                CanvasScrollViewer.Cursor = Cursors.Cross;
                StatusMessageLabel.Text = $"Line Tool ({_brushThickness}px): Click and drag to draw straight lines (panel borders, divider lines).";
            }
            else if (ToolAddBubbleBtn?.IsChecked == true)
            {
                _editorTool = "AddBubble";
                CanvasScrollViewer.Cursor = Cursors.Cross;
                StatusMessageLabel.Text = "Add Bubble Tool: Click and drag a box across the image to create a new speech bubble.";
            }

            EditorDrawingCanvas?.Children.Clear();
        }

        private Cursor GetToolCursor(string tool)
        {
            return tool switch
            {
                "Brush" => Cursors.Pen,
                "Line" => Cursors.Cross,
                "AddBubble" => Cursors.Cross,
                "Eyedropper" => Cursors.Cross,
                _ => Cursors.Arrow
            };
        }

        private void SelectBubble(MangaTextBubble bubble)
        {
            _selectedBubble = bubble;
            _isUpdatingUi = true;
            try
            {
                NoBubbleSelectedLabel.Visibility = Visibility.Collapsed;
                ActiveBubbleControls.Visibility = Visibility.Visible;

                BubbleTextEditBox.Text = bubble.TranslatedText ?? "";
                BubbleOriginalTextLabel.Text = string.IsNullOrWhiteSpace(bubble.OriginalText) ? "(No original text)" : bubble.OriginalText;

                if (bubble.BackgroundColor.A == 0)
                {
                    BubbleBgSwatch.Background = new SolidColorBrush(Color.FromArgb(50, 0, 240, 255));
                    BubbleBgHexBox.Text = "Transparent";
                }
                else
                {
                    BubbleBgSwatch.Background = new SolidColorBrush(bubble.BackgroundColor);
                    BubbleBgHexBox.Text = $"#{bubble.BackgroundColor.R:X2}{bubble.BackgroundColor.G:X2}{bubble.BackgroundColor.B:X2}";
                }

                BubbleFontSizeLabel.Text = $"{bubble.CustomFontSizeOffset:+0.0;-0.0;0}";
            }
            finally
            {
                _isUpdatingUi = false;
            }

            UpdateBubbleSelectionBox();
            StatusMessageLabel.Text = $"Selected bubble: \"{bubble.TranslatedText}\" (Drag center to move, drag handles to resize)";
        }

        private void DeselectBubble()
        {
            _selectedBubble = null;
            _bubbleDragMode = BubbleDragMode.None;
            NoBubbleSelectedLabel.Visibility = Visibility.Visible;
            ActiveBubbleControls.Visibility = Visibility.Collapsed;
            EditorSelectionCanvas.Children.Clear();
        }

        private string GetResizeHandleAtPoint(Point pt, Rect bRect, double hitMargin = 10.0)
        {
            double bx = bRect.X;
            double by = bRect.Y;
            double bw = bRect.Width;
            double bh = bRect.Height;

            var handles = new (string Name, Point Center)[]
            {
                ("NW", new Point(bx, by)),
                ("N",  new Point(bx + bw / 2.0, by)),
                ("NE", new Point(bx + bw, by)),
                ("E",  new Point(bx + bw, by + bh / 2.0)),
                ("SE", new Point(bx + bw, by + bh)),
                ("S",  new Point(bx + bw / 2.0, by + bh)),
                ("SW", new Point(bx, by + bh)),
                ("W",  new Point(bx, by + bh / 2.0))
            };

            foreach (var h in handles)
            {
                if (Math.Abs(pt.X - h.Center.X) <= hitMargin && Math.Abs(pt.Y - h.Center.Y) <= hitMargin)
                {
                    return h.Name;
                }
            }
            return "";
        }

        private Cursor GetCursorForHandle(string handle)
        {
            return handle switch
            {
                "NW" or "SE" => Cursors.SizeNWSE,
                "NE" or "SW" => Cursors.SizeNESW,
                "N" or "S"   => Cursors.SizeNS,
                "E" or "W"   => Cursors.SizeWE,
                _            => Cursors.Arrow
            };
        }

        private void UpdateBubbleSelectionBox()
        {
            EditorSelectionCanvas.Children.Clear();
            if (_selectedBubble == null || _currentItem == null || _currentItem.OriginalBitmap == null) return;

            int imgW = _currentItem.OriginalBitmap.Width;
            int imgH = _currentItem.OriginalBitmap.Height;
            var rect = _selectedBubble.GetPixelBounds(imgW, imgH);

            double bx = rect.X;
            double by = rect.Y;
            double bw = rect.Width;
            double bh = rect.Height;

            // Outer dashed bounding box
            var selBox = new System.Windows.Shapes.Rectangle
            {
                Width = bw,
                Height = bh,
                Stroke = new SolidColorBrush(Color.FromRgb(0, 240, 255)),
                StrokeThickness = 2,
                StrokeDashArray = new DoubleCollection { 4, 2 },
                Fill = new SolidColorBrush(Color.FromArgb(28, 0, 240, 255)),
                RadiusX = 3,
                RadiusY = 3
            };
            Canvas.SetLeft(selBox, bx);
            Canvas.SetTop(selBox, by);
            EditorSelectionCanvas.Children.Add(selBox);

            // Live text preview inside moving/resizing box
            if (!string.IsNullOrEmpty(_selectedBubble.TranslatedText) && bw > 20 && bh > 14)
            {
                var textPreview = new TextBlock
                {
                    Text = _selectedBubble.TranslatedText,
                    Width = Math.Max(10, bw - 8),
                    Height = Math.Max(10, bh - 8),
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = new SolidColorBrush(_selectedBubble.TextColor.A == 0 ? Colors.White : _selectedBubble.TextColor),
                    FontFamily = new System.Windows.Media.FontFamily("Segoe UI, 'Comic Sans MS', sans-serif"),
                    FontWeight = FontWeights.SemiBold,
                    FontSize = Math.Clamp(bh / 5.0, 9.0, 36.0),
                    IsHitTestVisible = false,
                    Opacity = 0.85
                };
                Canvas.SetLeft(textPreview, bx + 4);
                Canvas.SetTop(textPreview, by + 4);
                EditorSelectionCanvas.Children.Add(textPreview);
            }

            // 8 Resize Handles
            double handleSize = 8.0;
            var handleCenters = new (string Name, Point Center)[]
            {
                ("NW", new Point(bx, by)),
                ("N",  new Point(bx + bw / 2.0, by)),
                ("NE", new Point(bx + bw, by)),
                ("E",  new Point(bx + bw, by + bh / 2.0)),
                ("SE", new Point(bx + bw, by + bh)),
                ("S",  new Point(bx + bw / 2.0, by + bh)),
                ("SW", new Point(bx, by + bh)),
                ("W",  new Point(bx, by + bh / 2.0))
            };

            foreach (var h in handleCenters)
            {
                var grip = new System.Windows.Shapes.Rectangle
                {
                    Width = handleSize,
                    Height = handleSize,
                    Fill = new SolidColorBrush(Color.FromRgb(0, 240, 255)),
                    Stroke = new SolidColorBrush(Color.FromRgb(10, 10, 20)),
                    StrokeThickness = 1.5,
                    RadiusX = 1.5,
                    RadiusY = 1.5
                };
                Canvas.SetLeft(grip, h.Center.X - handleSize / 2.0);
                Canvas.SetTop(grip, h.Center.Y - handleSize / 2.0);
                EditorSelectionCanvas.Children.Add(grip);
            }
        }

        private void OnBubbleTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_selectedBubble == null || _isUpdatingUi) return;
            _selectedBubble.TranslatedText = BubbleTextEditBox.Text;
        }

        private void OnSetBubbleBgWhite(object sender, RoutedEventArgs e) => SetSelectedBubbleBg(Colors.White);
        private void OnSetBubbleBgBlack(object sender, RoutedEventArgs e) => SetSelectedBubbleBg(Color.FromRgb(10, 10, 20));
        private void OnSetBubbleBgSlate(object sender, RoutedEventArgs e) => SetSelectedBubbleBg(Color.FromRgb(34, 51, 72));
        private void OnSetBubbleBgPaper(object sender, RoutedEventArgs e) => SetSelectedBubbleBg(Color.FromRgb(245, 239, 224));
        private void OnSetBubbleBgTransparent(object sender, RoutedEventArgs e) => SetSelectedBubbleBg(Colors.Transparent);

        private void SetSelectedBubbleBg(Color color)
        {
            if (_selectedBubble == null) return;
            SaveUndoSnapshot();
            _selectedBubble.BackgroundColor = color;
            _selectedBubble.HasCustomColors = true;

            if (color.A == 0)
            {
                BubbleBgSwatch.Background = new SolidColorBrush(Color.FromArgb(50, 0, 240, 255));
                BubbleBgHexBox.Text = "Transparent";
            }
            else
            {
                BubbleBgSwatch.Background = new SolidColorBrush(color);
                BubbleBgHexBox.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            }

            ReRenderEntirePage();
        }

        private void OnApplyBubbleBgHex(object sender, RoutedEventArgs e)
        {
            try
            {
                string hex = BubbleBgHexBox.Text.Trim();
                if (hex.Equals("transparent", StringComparison.OrdinalIgnoreCase) || hex.Equals("none", StringComparison.OrdinalIgnoreCase))
                {
                    SetSelectedBubbleBg(Colors.Transparent);
                    return;
                }
                if (!hex.StartsWith("#")) hex = "#" + hex;
                var c = (Color)ColorConverter.ConvertFromString(hex);
                SetSelectedBubbleBg(c);
            }
            catch
            {
                StatusMessageLabel.Text = "Invalid bubble hex color format. E.g. #FFFFFF, #0A0A14, or Transparent";
            }
        }

        private void OnSetBubbleTextBlack(object sender, RoutedEventArgs e) => SetSelectedBubbleText(Color.FromRgb(15, 15, 20));
        private void OnSetBubbleTextWhite(object sender, RoutedEventArgs e) => SetSelectedBubbleText(Colors.White);

        private void SetSelectedBubbleText(Color color)
        {
            if (_selectedBubble == null) return;
            SaveUndoSnapshot();
            _selectedBubble.TextColor = color;
            _selectedBubble.HasCustomColors = true;
            ReRenderEntirePage();
        }

        private void OnBubbleFontDownClicked(object sender, RoutedEventArgs e)
        {
            if (_selectedBubble == null) return;
            SaveUndoSnapshot();
            _selectedBubble.CustomFontSizeOffset = Math.Max(-12f, _selectedBubble.CustomFontSizeOffset - 1f);
            BubbleFontSizeLabel.Text = $"{_selectedBubble.CustomFontSizeOffset:+0.0;-0.0;0}";
            ReRenderEntirePage();
        }

        private void OnBubbleFontUpClicked(object sender, RoutedEventArgs e)
        {
            if (_selectedBubble == null) return;
            SaveUndoSnapshot();
            _selectedBubble.CustomFontSizeOffset = Math.Min(24f, _selectedBubble.CustomFontSizeOffset + 1f);
            BubbleFontSizeLabel.Text = $"{_selectedBubble.CustomFontSizeOffset:+0.0;-0.0;0}";
            ReRenderEntirePage();
        }

        private void OnApplyBubbleChangesClicked(object sender, RoutedEventArgs e)
        {
            SaveUndoSnapshot();
            ReRenderEntirePage();
        }

        private void OnDeleteBubbleClicked(object sender, RoutedEventArgs e)
        {
            if (_selectedBubble == null || _currentItem == null) return;
            SaveUndoSnapshot();
            _currentItem.Bubbles.Remove(_selectedBubble);
            BubbleCountLabel.Text = $"{_currentItem.Bubbles.Count} Bubbles";
            DeselectBubble();
            ReRenderEntirePage();
            StatusMessageLabel.Text = "Deleted speech bubble. (Press Ctrl+Z to undo)";
        }

        private void OnPickEyedropperBg(object sender, RoutedEventArgs e)
        {
            _editorTool = "Eyedropper";
            _isEyedropperForBubble = true;
            CanvasScrollViewer.Cursor = Cursors.Cross;
            StatusMessageLabel.Text = "Eyedropper: Click anywhere on the image to sample bubble background color.";
        }

        private void OnPickEyedropperDraw(object sender, RoutedEventArgs e)
        {
            _editorTool = "Eyedropper";
            _isEyedropperForBubble = false;
            CanvasScrollViewer.Cursor = Cursors.Cross;
            StatusMessageLabel.Text = "Eyedropper: Click anywhere on the image to sample brush color.";
        }

        private void OnSetDrawWhite(object sender, RoutedEventArgs e) => SetDrawColor(Colors.White);
        private void OnSetDrawBlack(object sender, RoutedEventArgs e) => SetDrawColor(Color.FromRgb(10, 10, 20));
        private void OnSetDrawSlate(object sender, RoutedEventArgs e) => SetDrawColor(Color.FromRgb(34, 51, 72));

        private void SetDrawColor(Color c)
        {
            _drawColor = c;
            DrawColorSwatch.Background = new SolidColorBrush(_drawColor);
            DrawColorHexBox.Text = $"#{_drawColor.R:X2}{_drawColor.G:X2}{_drawColor.B:X2}";
        }

        private void OnApplyDrawHex(object sender, RoutedEventArgs e)
        {
            try
            {
                string hex = DrawColorHexBox.Text.Trim();
                if (!hex.StartsWith("#")) hex = "#" + hex;
                var c = (Color)ColorConverter.ConvertFromString(hex);
                SetDrawColor(c);
            }
            catch
            {
                StatusMessageLabel.Text = "Invalid draw hex color format. E.g. #FFFFFF";
            }
        }

        private void OnSetBrushSize(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag != null)
            {
                if (float.TryParse(fe.Tag.ToString(), out float sz))
                {
                    _brushThickness = sz;
                    StatusMessageLabel.Text = $"Brush / Line thickness set to {_brushThickness}px";
                }
            }
        }

        private void PushUndoStep(Bitmap bmp, List<MangaTextBubble> bubbles)
        {
            _undoSteps.Push(new UndoStep
            {
                InpaintedBitmap = bmp,
                BubblesSnapshot = bubbles.Select(b => b.Clone()).ToList()
            });

            if (_undoSteps.Count > 30)
            {
                var list = _undoSteps.ToList();
                var oldest = list.Last();
                oldest.InpaintedBitmap?.Dispose();
                _undoSteps.Clear();
                for (int i = list.Count - 2; i >= 0; i--)
                {
                    _undoSteps.Push(list[i]);
                }
            }
            UndoStrokeBtn.IsEnabled = _undoSteps.Count > 0;
        }

        private void SaveUndoSnapshot()
        {
            if (_currentItem?.InpaintedBitmap == null) return;
            PushUndoStep((Bitmap)_currentItem.InpaintedBitmap.Clone(), _currentItem.Bubbles);
        }

        private void OnUndoStrokeClicked(object sender, RoutedEventArgs e)
        {
            if (_undoSteps.Count == 0 || _currentItem == null) return;

            var step = _undoSteps.Pop();
            _currentItem.InpaintedBitmap?.Dispose();
            _currentItem.InpaintedBitmap = step.InpaintedBitmap;

            int prevSelectedIdx = _selectedBubble != null ? _currentItem.Bubbles.IndexOf(_selectedBubble) : -1;

            _currentItem.Bubbles = step.BubblesSnapshot;

            if (prevSelectedIdx >= 0 && prevSelectedIdx < _currentItem.Bubbles.Count)
            {
                SelectBubble(_currentItem.Bubbles[prevSelectedIdx]);
            }
            else if (_currentItem.Bubbles.Count > 0)
            {
                SelectBubble(_currentItem.Bubbles[0]);
            }
            else
            {
                DeselectBubble();
            }

            RefreshInpaintedSource();
            UndoStrokeBtn.IsEnabled = _undoSteps.Count > 0;
            StatusMessageLabel.Text = "Undid last action. (Press Ctrl+Z again to undo further)";
        }

        private void OnClearStrokesClicked(object sender, RoutedEventArgs e)
        {
            if (_currentItem == null || _currentItem.OriginalBitmap == null) return;
            SaveUndoSnapshot();
            ReInpaintAndRefresh();
            StatusMessageLabel.Text = "Reset drawing strokes to clean dialogue inpaint.";
        }

        private void OnReInpaintPageClicked(object sender, RoutedEventArgs e)
        {
            if (_currentItem == null || _currentItem.OriginalBitmap == null) return;
            SaveUndoSnapshot();
            ReInpaintAndRefresh();
            StatusMessageLabel.Text = "Re-inpainted page from original artwork.";
        }

        private void ReRenderEntirePage()
        {
            if (_currentItem == null || _currentItem.OriginalBitmap == null) return;
            ReInpaintAndRefresh();
            StatusMessageLabel.Text = "Dialogue and speech bubbles cleanly re-rendered.";
        }

        private void RefreshInpaintedSource()
        {
            if (_currentItem == null || _currentItem.InpaintedBitmap == null) return;
            _currentItem.InpaintedSource = ImageLensService.BitmapToBitmapSource(_currentItem.InpaintedBitmap);
            InpaintedDisplayImage.Source = _currentItem.InpaintedSource;
            if (SideTranslatedImage != null)
            {
                SideTranslatedImage.Source = _currentItem.InpaintedSource;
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
            while (_undoSteps.Count > 0)
            {
                try { _undoSteps.Pop().InpaintedBitmap.Dispose(); } catch { }
            }
            foreach (var item in _queue)
            {
                item.Dispose();
            }
        }
    }
}
