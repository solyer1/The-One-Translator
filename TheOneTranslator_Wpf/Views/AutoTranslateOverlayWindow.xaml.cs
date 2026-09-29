using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TheOneTranslator.Core;
using TheOneTranslator.Models;
using TheOneTranslator.Services;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace TheOneTranslator.Views
{
    public partial class AutoTranslateOverlayWindow : Window
    {
        private readonly AutoTranslateService _autoTranslateService;
        private readonly Action _onRequestRetarget;
        private readonly ConfigService? _configService;
        private readonly DispatcherTimer _topmostKeepAliveTimer;

        private bool _isGhostMode = false;
        private bool _isLensMode = true; // Default to Google Lens in-place mode
        private bool _isTranslationHidden = false; // Peek original text toggle
        private bool _isCenterAligned = false;
        private string _buttonSize = "Normal"; // "Normal", "Large", "Extra Large"
        private double _lensFontSizeOffset = 0;
        private List<OcrTextSegment>? _lastSegments;
        private string _lastDirectTranslation = "";
        private int _maskMode = 0; // 0 = 💬 Comic Bubble, 1 = 🕶️ Dark Subtitle, 2 = 🌤️ Dark Scrim, 3 = 🏷️ Vintage Paper, 4 = 🚫 Transparent, 5 = 🎨 Auto Smart Inpaint
        private double _toolbarHeight = 27;
        private Rect _lastDipRect;
        private bool _isShieldedFromCapture = true; // Shielded by default so screen capture NEVER captures overlay elements!

        // Interactive Speech Bubble Dragging & Undo State
        private Border? _draggingPill = null;
        private OcrTextSegment? _draggingSegment = null;
        private Point _pillDragStartMouse;
        private Point _pillDragStartPos;
        private List<OcrTextSegment>? _prePillDragSnapshot = null;
        private readonly Stack<List<OcrTextSegment>> _undoSegmentsStack = new();

        public bool IsGhostMode => _isGhostMode;
        public bool IsLensMode => _isLensMode;
        public bool IsTranslationHidden => _isTranslationHidden;
        public string ButtonSize => _buttonSize;
        public event Action<bool>? GhostModeChanged;

        public AutoTranslateOverlayWindow(AutoTranslateService autoTranslateService, Rect dipRect, Action onRequestRetarget, ConfigService? configService = null)
        {
            InitializeComponent();
            _autoTranslateService = autoTranslateService;
            _onRequestRetarget = onRequestRetarget;
            _configService = configService;

            if (_configService != null)
            {
                if (!string.IsNullOrWhiteSpace(_configService.Config.OverlayButtonSize))
                {
                    _buttonSize = _configService.Config.OverlayButtonSize;
                }
                _maskMode = Math.Clamp(_configService.Config.OverlayMaskMode, 0, 5);
                _isShieldedFromCapture = _configService.Config.AutoTranslateScreenshotShield;
            }

            // Route screen capture through safe handler that guarantees the overlay is excluded from capture
            _autoTranslateService.CustomCaptureRegionHandler = SafeCaptureRegion;
            Closed += (s, e) =>
            {
                if (_autoTranslateService.CustomCaptureRegionHandler == SafeCaptureRegion)
                {
                    _autoTranslateService.CustomCaptureRegionHandler = null;
                }
            };

            PositionOverRegion(dipRect);
            SetButtonSize(_buttonSize);
            UpdateModeVisuals();
            UpdateMaskBtnVisuals();
            UpdateScreenshotBtnVisuals();

            // Hook service events
            _autoTranslateService.StatusChanged += OnStatusChanged;
            _autoTranslateService.TranslationCompleted += OnTranslationCompleted;
            _autoTranslateService.SegmentsUpdated += OnSegmentsUpdated;
            _autoTranslateService.ErrorOccurred += OnErrorOccurred;

            // Setup continuous topmost keep-alive timer for games like Genshin Impact
            _topmostKeepAliveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _topmostKeepAliveTimer.Tick += (s, e) =>
            {
                var helper = new WindowInteropHelper(this);
                if (helper.Handle != IntPtr.Zero)
                {
                    NativeMethods.ForceTopmost(helper.Handle);
                }
            };

            SourceInitialized += (s, e) =>
            {
                var helper = new WindowInteropHelper(this);
                NativeMethods.SetupOverlayStyles(helper.Handle);
                if (_isShieldedFromCapture)
                {
                    NativeMethods.ExcludeFromCapture(helper.Handle);
                }
                else
                {
                    NativeMethods.AllowCapture(helper.Handle);
                }
                _topmostKeepAliveTimer.Start();
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(SyncMonitoredRegion));
            };

            Closed += (s, e) =>
            {
                _topmostKeepAliveTimer.Stop();
                _autoTranslateService.StatusChanged -= OnStatusChanged;
                _autoTranslateService.TranslationCompleted -= OnTranslationCompleted;
                _autoTranslateService.SegmentsUpdated -= OnSegmentsUpdated;
                _autoTranslateService.ErrorOccurred -= OnErrorOccurred;
                _autoTranslateService.Stop();
            };
        }

        public void PositionOverRegion(Rect dipRect)
        {
            _lastDipRect = dipRect;
            bool placeToolbarAbove = dipRect.Top >= _toolbarHeight + 4;

            if (placeToolbarAbove)
            {
                // Toolbar floats right above the text area
                Left = dipRect.Left;
                Top = dipRect.Top - _toolbarHeight;
                Width = Math.Max(220, dipRect.Width);
                Height = dipRect.Height + _toolbarHeight;

                Grid.SetRow(ToolbarBorder, 0);
                Grid.SetRow(TextAreaContainer, 1);
                ToolbarRow.Height = new GridLength(_toolbarHeight);
                TextAreaRow.Height = new GridLength(dipRect.Height);
            }
            else
            {
                // Near top edge of monitor: place toolbar below the text area
                Left = dipRect.Left;
                Top = dipRect.Top;
                Width = Math.Max(220, dipRect.Width);
                Height = dipRect.Height + _toolbarHeight;

                Grid.SetRow(TextAreaContainer, 0);
                Grid.SetRow(ToolbarBorder, 1);
                ToolbarRow.Height = new GridLength(dipRect.Height);
                TextAreaRow.Height = new GridLength(_toolbarHeight);
            }
        }

        private void OnStatusChanged(string status)
        {
            Dispatcher.Invoke(() =>
            {
                StatusLabel.Text = status;
                string hexColor = status switch
                {
                    "MONITORING" => "#00E5A0",
                    "TRANSLATING..." => "#FFD166",
                    "PAUSED" => "#FF9900",
                    "STOPPED" => "#FF5F6D",
                    _ => "#00F0FF"
                };
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hexColor));
                StatusLabel.Foreground = brush;
                StatusDot.Foreground = brush;
            });
        }

        private void OnTranslationCompleted(string original, string translated)
        {
            Dispatcher.Invoke(() =>
            {
                _lastDirectTranslation = translated;
                TranslatedTextBlock.Text = translated;
                if (!_isTranslationHidden && _isLensMode && (_lastSegments == null || _lastSegments.Count == 0))
                {
                    RenderLensSegments();
                }
            });
        }

        private void OnErrorOccurred(string error)
        {
            Dispatcher.Invoke(() =>
            {
                StatusLabel.Text = "ERROR";
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF5F6D"));
                StatusLabel.Foreground = brush;
                StatusDot.Foreground = brush;
            });
        }

        private void OnToolbarMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed && !_isGhostMode)
            {
                NativeMethods.DragWindow(this);
                SyncMonitoredRegion();
            }
        }

        private void OnTextMaskMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed && !_isGhostMode)
            {
                NativeMethods.DragWindow(this);
                SyncMonitoredRegion();
            }
        }

        private void OnSegmentsUpdated(List<OcrTextSegment> segments)
        {
            Dispatcher.Invoke(() =>
            {
                if (segments == null || segments.Count == 0)
                {
                    _lastSegments = new List<OcrTextSegment>();
                    _lastDirectTranslation = "";
                    RenderLensSegments();
                    return;
                }

                if (_lastSegments != null && _lastSegments.Count > 0)
                {
                    // Preserve manual repositioning offsets if matching segments exist
                    foreach (var seg in segments)
                    {
                        var match = _lastSegments.FirstOrDefault(old =>
                            Math.Abs(old.X - seg.X) < 40 && Math.Abs(old.Y - seg.Y) < 40 &&
                            (old.OriginalText == seg.OriginalText || old.TranslatedText == seg.TranslatedText));
                        if (match != null)
                        {
                            seg.OffsetX = match.OffsetX;
                            seg.OffsetY = match.OffsetY;
                        }
                    }
                }
                _lastSegments = segments;
                if (!_isTranslationHidden && _isLensMode)
                {
                    RenderLensSegments();
                }
            });
        }

        private void RenderLensSegments()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(RenderLensSegments);
                return;
            }

            if (!_isLensMode || _isTranslationHidden)
            {
                LensCanvas.Children.Clear();
                return;
            }

            LensCanvas.Children.Clear();

            if (_lastSegments != null && _lastSegments.Count > 0)
            {
                int physW = _autoTranslateService.MonitoredRegion.Width;
                int physH = _autoTranslateService.MonitoredRegion.Height;

                if (physW <= 0 || physH <= 0 || TextAreaContainer.ActualWidth <= 0 || TextAreaContainer.ActualHeight <= 0)
                {
                    var dpi = VisualTreeHelper.GetDpi(this);
                    physW = (int)Math.Max(1, TextAreaContainer.ActualWidth * dpi.DpiScaleX);
                    physH = (int)Math.Max(1, TextAreaContainer.ActualHeight * dpi.DpiScaleY);
                }

                double scaleX = physW > 0 ? (TextAreaContainer.ActualWidth / physW) : 1.0;
                double scaleY = physH > 0 ? (TextAreaContainer.ActualHeight / physH) : 1.0;
                var placedPills = new List<Rect>();

                foreach (var seg in _lastSegments)
                {
                    if (string.IsNullOrWhiteSpace(seg.TranslatedText)) continue;

                    // Per-segment smart bubble detection: adapts to local paper color under each dialogue bubble
                    bool isBubble = (_maskMode == 0 || _maskMode == 3 || (_maskMode == 5 && seg.IsLightBackground));

                    Brush pillBg;
                    Brush borderBrush;
                    Thickness borderThick;
                    Brush textFg;
                    System.Windows.Media.Effects.DropShadowEffect? textEffect;

                    switch (_maskMode)
                    {
                        case 0: // 💬 Seamless Comic Bubble (Pure white / paper match, zero artificial border)
                            pillBg = !string.IsNullOrEmpty(seg.SampledBgHex)
                                ? (Brush)new BrushConverter().ConvertFromString(seg.SampledBgHex)!
                                : Brushes.White;
                            borderBrush = Brushes.Transparent;
                            borderThick = new Thickness(0);
                            textFg = new SolidColorBrush(Color.FromRgb(15, 15, 20));
                            textEffect = null;
                            break;

                        case 1: // 🕶️ Dark Subtitle (Solid dark mask with crisp white text)
                            pillBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F5080814"));
                            borderBrush = Brushes.Transparent;
                            borderThick = new Thickness(0);
                            textFg = Brushes.White;
                            textEffect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Color = Colors.Black, Opacity = 0.95 };
                            break;

                        case 2: // 🌤️ Dark Scrim (70% Translucent with white text)
                            pillBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#B8080814"));
                            borderBrush = Brushes.Transparent;
                            borderThick = new Thickness(0);
                            textFg = Brushes.White;
                            textEffect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Color = Colors.Black, Opacity = 0.95 };
                            break;

                        case 3: // 🏷️ Vintage Paper (Tankōbon cream paper with dark text)
                            pillBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFF5EFE0"));
                            borderBrush = Brushes.Transparent;
                            borderThick = new Thickness(0);
                            textFg = new SolidColorBrush(Color.FromRgb(15, 15, 20));
                            textEffect = null;
                            break;

                        case 4: // 🚫 Transparent (Floating dialogue with high-contrast text outline)
                            pillBg = Brushes.Transparent;
                            borderBrush = Brushes.Transparent;
                            borderThick = new Thickness(0);
                            textFg = Brushes.White;
                            textEffect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Color = Colors.Black, Opacity = 1.0 };
                            break;

                        default: // 🎨 Auto Smart Inpaint (Per-Bubble Adaptive Background!)
                            if (seg.IsLightBackground)
                            {
                                pillBg = !string.IsNullOrEmpty(seg.SampledBgHex)
                                    ? (Brush)new BrushConverter().ConvertFromString(seg.SampledBgHex)!
                                    : Brushes.White;
                                borderBrush = Brushes.Transparent;
                                borderThick = new Thickness(0);
                                textFg = new SolidColorBrush(Color.FromRgb(15, 15, 20));
                                textEffect = null;
                            }
                            else
                            {
                                pillBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E6080814"));
                                borderBrush = Brushes.Transparent;
                                borderThick = new Thickness(0);
                                textFg = Brushes.White;
                                textEffect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Color = Colors.Black, Opacity = 0.95 };
                            }
                            break;
                    }

                    double left = (seg.X * scaleX) + seg.OffsetX;
                    double top = (seg.Y * scaleY) + seg.OffsetY;
                    double width = seg.Width * scaleX;
                    double height = seg.Height * scaleY;

                    // Speech bubble padding: generous coverage to erase underlying ink completely (no stray letters)
                    double avgLineHeight = height / Math.Max(1, seg.LineCount);
                    double padX = isBubble ? Math.Max(10.0, avgLineHeight * 0.45) : 5.0;
                    double padY = isBubble ? Math.Max(8.0, avgLineHeight * 0.35) : 3.0;

                    double pillLeft = Math.Max(0, left - padX);
                    double pillTop = Math.Max(0, top - padY);
                    double pillWidth = Math.Min(TextAreaContainer.ActualWidth - pillLeft, width + (padX * 2));
                    double pillHeight = Math.Max(18, height + (padY * 2));

                    Rect currentPillRect = new Rect(pillLeft, pillTop, pillWidth, pillHeight);
                    foreach (var placed in placedPills)
                    {
                        if (currentPillRect.IntersectsWith(placed))
                        {
                            double xOverlap = Math.Min(currentPillRect.Right, placed.Right) - Math.Max(currentPillRect.Left, placed.Left);
                            if (xOverlap > 15)
                            {
                                if (currentPillRect.Top >= placed.Top && currentPillRect.Top < placed.Bottom)
                                {
                                    double shift = (placed.Bottom - currentPillRect.Top) + 4;
                                    if (pillTop + shift + pillHeight <= TextAreaContainer.ActualHeight)
                                    {
                                        pillTop += shift;
                                        currentPillRect = new Rect(pillLeft, pillTop, pillWidth, pillHeight);
                                    }
                                }
                            }
                        }
                    }
                    placedPills.Add(currentPillRect);

                    // Multi-line bubble font sizing: scale by effective line height, not entire bubble height
                    double calculatedFontSize = Math.Clamp(avgLineHeight * 0.65, 10.5, 23.0) + _lensFontSizeOffset;
                    calculatedFontSize = Math.Max(9, calculatedFontSize);

                    // Dynamic bubble corner radius: smooth rounded speech bubble appearance
                    CornerRadius dynamicRadius = isBubble
                        ? new CornerRadius(Math.Clamp(Math.Min(pillWidth, pillHeight) * 0.35, 6.0, 26.0))
                        : new CornerRadius(4.0);

                    // Restrict max width to prevent Thai or long dialogue from overflowing into adjacent panels
                    double maxPillW = Math.Max(pillWidth * 1.15, Math.Min(340.0, TextAreaContainer.ActualWidth * 0.55));
                    double textBlockMaxWidth = Math.Max(pillWidth - 8.0, 32.0);

                    // Font family: Leelawadee UI for beautiful Thai rendering, Segoe UI for Western/CJK
                    bool isThai = seg.TranslatedText.Any(c => c >= 0x0E00 && c <= 0x0E7F);
                    string fontFamilyName = isThai ? "Leelawadee UI, Segoe UI, sans-serif" : "Segoe UI, 'Comic Sans MS', sans-serif";

                    var pill = new Border
                    {
                        Background = pillBg,
                        BorderBrush = borderBrush,
                        BorderThickness = borderThick,
                        CornerRadius = dynamicRadius,
                        Padding = new Thickness(6, 4, 6, 4),
                        MinWidth = Math.Min(pillWidth, maxPillW),
                        MaxWidth = maxPillW,
                        MinHeight = pillHeight,
                        Cursor = _isGhostMode ? Cursors.Arrow : Cursors.SizeAll,
                        ToolTip = _isGhostMode ? null : "Drag to move speech bubble (Ctrl+Z to undo)"
                    };

                    var tb = new TextBlock
                    {
                        Text = seg.TranslatedText,
                        Foreground = textFg,
                        FontWeight = FontWeights.SemiBold,
                        FontFamily = new System.Windows.Media.FontFamily(fontFamilyName),
                        FontSize = calculatedFontSize,
                        TextWrapping = TextWrapping.Wrap,
                        MaxWidth = textBlockMaxWidth,
                        TextAlignment = (_isCenterAligned || isBubble) ? TextAlignment.Center : TextAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Effect = textEffect,
                        IsHitTestVisible = false
                    };

                    pill.Child = tb;
                    Canvas.SetLeft(pill, pillLeft);
                    Canvas.SetTop(pill, pillTop);

                    // Interactive drag to move speech bubbles freely inside the auto translation area
                    if (!_isGhostMode)
                    {
                        pill.MouseLeftButtonDown += (s, e) =>
                        {
                            if (_isGhostMode) return;
                            _prePillDragSnapshot = _lastSegments.Select(x => x.Clone()).ToList();
                            _draggingPill = pill;
                            _draggingSegment = seg;
                            _pillDragStartMouse = e.GetPosition(LensCanvas);
                            _pillDragStartPos = new Point(Canvas.GetLeft(pill), Canvas.GetTop(pill));
                            pill.CaptureMouse();
                            e.Handled = true;
                        };

                        pill.MouseMove += (s, e) =>
                        {
                            if (_draggingPill == pill)
                            {
                                var curMouse = e.GetPosition(LensCanvas);
                                double dx = curMouse.X - _pillDragStartMouse.X;
                                double dy = curMouse.Y - _pillDragStartMouse.Y;

                                double newL = Math.Max(0, Math.Min(TextAreaContainer.ActualWidth - pill.ActualWidth, _pillDragStartPos.X + dx));
                                double newT = Math.Max(0, Math.Min(TextAreaContainer.ActualHeight - pill.ActualHeight, _pillDragStartPos.Y + dy));
                                Canvas.SetLeft(pill, newL);
                                Canvas.SetTop(pill, newT);
                                e.Handled = true;
                            }
                        };

                        pill.MouseLeftButtonUp += (s, e) =>
                        {
                            if (_draggingPill == pill)
                            {
                                pill.ReleaseMouseCapture();
                                _draggingPill = null;
                                if (_draggingSegment != null)
                                {
                                    double curL = Canvas.GetLeft(pill);
                                    double curT = Canvas.GetTop(pill);
                                    double origL = (seg.X * scaleX) - padX;
                                    double origT = (seg.Y * scaleY) - padY;
                                    _draggingSegment.OffsetX = curL - origL;
                                    _draggingSegment.OffsetY = curT - origT;

                                    if (_prePillDragSnapshot != null)
                                    {
                                        _undoSegmentsStack.Push(_prePillDragSnapshot);
                                        _prePillDragSnapshot = null;
                                    }
                                }
                                e.Handled = true;
                            }
                        };
                    }

                    LensCanvas.Children.Add(pill);
                }
            }
            else if (!string.IsNullOrWhiteSpace(_lastDirectTranslation))
            {
                bool isLightMode = _maskMode == 0 || _maskMode == 3 ||
                    (_maskMode == 5 && _autoTranslateService.LastCapturedLuminance > 135);

                Brush pillBg = _maskMode switch
                {
                    0 => new SolidColorBrush(Color.FromRgb(255, 255, 255)),
                    1 => new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F5080814")),
                    2 => new SolidColorBrush((Color)ColorConverter.ConvertFromString("#B8080814")),
                    3 => new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFF5EFE0")),
                    4 => Brushes.Transparent,
                    _ => isLightMode ? new SolidColorBrush(Color.FromRgb(255, 255, 255)) : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F5080814"))
                };

                Brush textFg = (_maskMode == 0 || _maskMode == 3 || (_maskMode == 5 && isLightMode))
                    ? new SolidColorBrush(Color.FromRgb(15, 15, 20))
                    : Brushes.White;

                var textEffect = (_maskMode == 0 || _maskMode == 3 || (_maskMode == 5 && isLightMode))
                    ? null
                    : new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Color = Colors.Black, Opacity = 0.95 };

                double fontSize = Math.Max(10, 15 + _lensFontSizeOffset);

                var pill = new Border
                {
                    Background = pillBg,
                    BorderBrush = (_maskMode == 0 || _maskMode == 3) ? new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)) : Brushes.Transparent,
                    BorderThickness = (_maskMode == 0 || _maskMode == 3) ? new Thickness(1) : new Thickness(0),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(8, 4, 8, 4),
                    MaxWidth = Math.Max(120, TextAreaContainer.ActualWidth - 20),
                    Cursor = _isGhostMode ? Cursors.Arrow : Cursors.SizeAll,
                    ToolTip = _isGhostMode ? null : "Drag to move speech bubble"
                };

                var tb = new TextBlock
                {
                    Text = _lastDirectTranslation,
                    Foreground = textFg,
                    FontWeight = FontWeights.SemiBold,
                    FontFamily = new System.Windows.Media.FontFamily("Segoe UI, 'Comic Sans MS', sans-serif"),
                    FontSize = fontSize,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = _isCenterAligned ? TextAlignment.Center : TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Effect = textEffect,
                    IsHitTestVisible = false
                };

                pill.Child = tb;
                Canvas.SetLeft(pill, 10);
                Canvas.SetTop(pill, Math.Max(0, (TextAreaContainer.ActualHeight - 50) / 2));

                if (!_isGhostMode)
                {
                    pill.MouseLeftButtonDown += (s, e) =>
                    {
                        _draggingPill = pill;
                        _pillDragStartMouse = e.GetPosition(LensCanvas);
                        _pillDragStartPos = new Point(Canvas.GetLeft(pill), Canvas.GetTop(pill));
                        pill.CaptureMouse();
                        e.Handled = true;
                    };
                    pill.MouseMove += (s, e) =>
                    {
                        if (_draggingPill == pill)
                        {
                            var curMouse = e.GetPosition(LensCanvas);
                            double dx = curMouse.X - _pillDragStartMouse.X;
                            double dy = curMouse.Y - _pillDragStartMouse.Y;
                            Canvas.SetLeft(pill, Math.Max(0, Math.Min(TextAreaContainer.ActualWidth - pill.ActualWidth, _pillDragStartPos.X + dx)));
                            Canvas.SetTop(pill, Math.Max(0, Math.Min(TextAreaContainer.ActualHeight - pill.ActualHeight, _pillDragStartPos.Y + dy)));
                            e.Handled = true;
                        }
                    };
                    pill.MouseLeftButtonUp += (s, e) =>
                    {
                        if (_draggingPill == pill)
                        {
                            pill.ReleaseMouseCapture();
                            _draggingPill = null;
                            e.Handled = true;
                        }
                    };
                }

                LensCanvas.Children.Add(pill);
            }
        }

        private void OnToggleModeClicked(object sender, RoutedEventArgs e)
        {
            _isLensMode = !_isLensMode;
            _autoTranslateService.IsLensMode = _isLensMode;
            UpdateModeVisuals();
        }

        private void UpdateModeVisuals()
        {
            if (_isTranslationHidden)
            {
                UpdateTranslationVisibility();
                return;
            }

            if (_isLensMode)
            {
                ModeBtn.Content = "🔍 Lens";
                ModeBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF"));
                ModeBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252540"));
                ModeBtn.ToolTip = "Mode: Google Lens (in-place line overlays). Click for Classic Box.";

                BoxScrollViewer.Visibility = Visibility.Collapsed;
                LensCanvas.Visibility = Visibility.Visible;

                TextMaskBorder.Background = Brushes.Transparent;
                TextMaskBorder.BorderThickness = _isAdjustMode ? new Thickness(2) : new Thickness(1);
                TextMaskBorder.BorderBrush = _isAdjustMode
                    ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF"))
                    : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4D00F0FF"));

                RenderLensSegments();
            }
            else
            {
                ModeBtn.Content = "📦 Box";
                ModeBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E8E8F0"));
                ModeBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252540"));
                ModeBtn.ToolTip = "Mode: Classic Dialogue Box. Click for Google Lens mode.";

                LensCanvas.Children.Clear();
                LensCanvas.Visibility = Visibility.Collapsed;
                BoxScrollViewer.Visibility = Visibility.Visible;

                ApplyBoxMask();
            }
        }

        private void OnTogglePeekOriginalClicked(object sender, RoutedEventArgs e)
        {
            _isTranslationHidden = !_isTranslationHidden;
            UpdateTranslationVisibility();
        }

        private void UpdateTranslationVisibility()
        {
            if (_isTranslationHidden)
            {
                PeekOriginalBtn.Content = "🙈";
                PeekOriginalBtn.ToolTip = "Original text showing. Click to restore translated text (Shortcut: O)";
                PeekOriginalBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF9900"));
                PeekOriginalBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0A0A14"));

                LensCanvas.Children.Clear();
                LensCanvas.Visibility = Visibility.Collapsed;
                BoxScrollViewer.Visibility = Visibility.Collapsed;
                TextMaskBorder.Background = Brushes.Transparent;

                if (!_isAdjustMode)
                {
                    TextMaskBorder.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2000F0FF"));
                    TextMaskBorder.BorderThickness = new Thickness(1);
                }
            }
            else
            {
                PeekOriginalBtn.Content = "👁️";
                PeekOriginalBtn.ToolTip = "Hide translation to look at original text (Shortcut: O)";
                PeekOriginalBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252540"));
                PeekOriginalBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E8E8F0"));

                UpdateModeVisuals();
            }
        }

        public void SetButtonSize(string sizeStr)
        {
            _buttonSize = sizeStr switch
            {
                "Large" => "Large",
                "Extra Large" => "Extra Large",
                _ => "Normal"
            };

            double fontSize;
            Thickness padding;
            double buttonMinHeight;
            double dotSize;
            double labelSize;

            switch (_buttonSize)
            {
                case "Large":
                    fontSize = 12.5;
                    padding = new Thickness(7, 3, 7, 3);
                    buttonMinHeight = 28;
                    _toolbarHeight = 35;
                    dotSize = 11;
                    labelSize = 11;
                    SizeBtn.Content = "🔲 M";
                    SizeBtn.ToolTip = "Button Size: Large (Click for Extra Large)";
                    break;

                case "Extra Large":
                    fontSize = 15;
                    padding = new Thickness(10, 5, 10, 5);
                    buttonMinHeight = 35;
                    _toolbarHeight = 44;
                    dotSize = 13;
                    labelSize = 13;
                    SizeBtn.Content = "🔲 L";
                    SizeBtn.ToolTip = "Button Size: Extra Large (Click for Normal)";
                    break;

                default: // Normal
                    fontSize = 10;
                    padding = new Thickness(5, 1.5, 5, 1.5);
                    buttonMinHeight = 21;
                    _toolbarHeight = 27;
                    dotSize = 10;
                    labelSize = 9;
                    SizeBtn.Content = "🔲 S";
                    SizeBtn.ToolTip = "Button Size: Normal (Click for Large)";
                    break;
            }

            if (ToolbarStackPanel != null)
            {
                foreach (var child in ToolbarStackPanel.Children)
                {
                    if (child is Button btn)
                    {
                        btn.FontSize = fontSize;
                        btn.Padding = padding;
                        btn.MinHeight = buttonMinHeight;
                    }
                }
            }

            if (StatusDot != null) StatusDot.FontSize = dotSize;
            if (StatusLabel != null) StatusLabel.FontSize = labelSize;

            if (_lastDipRect.Width > 0 && _lastDipRect.Height > 0)
            {
                PositionOverRegion(_lastDipRect);
            }
            else if (ToolbarRow != null)
            {
                ToolbarRow.Height = new GridLength(_toolbarHeight);
            }
        }

        private void OnCycleButtonSizeClicked(object sender, RoutedEventArgs e)
        {
            string nextSize = _buttonSize switch
            {
                "Normal" => "Large",
                "Large" => "Extra Large",
                _ => "Normal"
            };
            SetButtonSize(nextSize);
            if (_configService != null)
            {
                _configService.Config.OverlayButtonSize = nextSize;
                _configService.SaveConfig();
            }
        }

        private void UpdateMaskBtnVisuals()
        {
            (string icon, string tooltip) = _maskMode switch
            {
                0 => ("💬", "Current: Comic Bubble (Clean white speech bubble with dark ink text)"),
                1 => ("🕶️", "Current: Dark Subtitle (Solid dark mask with crisp white text)"),
                2 => ("🌤️", "Current: Dark Scrim (Translucent 80% dark background)"),
                3 => ("🏷️", "Current: Vintage Paper (Warm parchment bubble with dark ink text)"),
                4 => ("🚫", "Current: Transparent (Floating dialogue with high-contrast text outline)"),
                5 => ("🎨", "Current: Auto Smart Inpaint (Detects background luminance automatically)"),
                _ => ("💬", "Current: Comic Bubble")
            };
            MaskBtn.Content = icon;
            MaskBtn.ToolTip = tooltip;
        }

        private void ApplyBoxMask()
        {
            UpdateMaskBtnVisuals();

            bool isLightMode = _maskMode == 0 || _maskMode == 3 ||
                (_maskMode == 5 && _autoTranslateService.LastCapturedLuminance > 135);

            switch (_maskMode)
            {
                case 0: // Comic Bubble (Clean white speech bubble with dark ink text)
                    TextMaskBorder.Background = new SolidColorBrush(Color.FromRgb(255, 255, 255));
                    TextMaskBorder.BorderThickness = _isAdjustMode ? new Thickness(2) : new Thickness(0);
                    TextMaskBorder.BorderBrush = _isAdjustMode ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF")) : Brushes.Transparent;
                    TranslatedTextBlock.Foreground = new SolidColorBrush(Color.FromRgb(15, 15, 20));
                    TranslatedTextBlock.Effect = null;
                    break;

                case 1: // Dark Subtitle (Solid dark mask with crisp white text)
                    TextMaskBorder.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF0A0A16"));
                    TextMaskBorder.BorderThickness = _isAdjustMode ? new Thickness(2) : new Thickness(1.5);
                    TextMaskBorder.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF"));
                    TranslatedTextBlock.Foreground = Brushes.White;
                    TranslatedTextBlock.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Color = Colors.Black, Opacity = 0.95 };
                    break;

                case 2: // Dark Scrim (80% Dark Scrim)
                    TextMaskBorder.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CC0A0A16"));
                    TextMaskBorder.BorderThickness = _isAdjustMode ? new Thickness(2) : new Thickness(1);
                    TextMaskBorder.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF"));
                    TranslatedTextBlock.Foreground = Brushes.White;
                    TranslatedTextBlock.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Color = Colors.Black, Opacity = 0.95 };
                    break;

                case 3: // Vintage Paper (Warm parchment bubble with dark ink text)
                    TextMaskBorder.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFF5EFE0"));
                    TextMaskBorder.BorderThickness = _isAdjustMode ? new Thickness(2) : new Thickness(0);
                    TextMaskBorder.BorderBrush = _isAdjustMode ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF")) : Brushes.Transparent;
                    TranslatedTextBlock.Foreground = new SolidColorBrush(Color.FromRgb(15, 15, 20));
                    TranslatedTextBlock.Effect = null;
                    break;

                case 4: // Transparent (Floating dialogue)
                    TextMaskBorder.Background = Brushes.Transparent;
                    TextMaskBorder.BorderThickness = _isAdjustMode ? new Thickness(2) : new Thickness(0);
                    TextMaskBorder.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF"));
                    TranslatedTextBlock.Foreground = Brushes.White;
                    TranslatedTextBlock.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Color = Colors.Black, Opacity = 1.0 };
                    break;

                case 5: // Auto Smart Inpaint
                default:
                    if (isLightMode)
                    {
                        TextMaskBorder.Background = new SolidColorBrush(Color.FromRgb(255, 255, 255));
                        TextMaskBorder.BorderThickness = _isAdjustMode ? new Thickness(2) : new Thickness(0);
                        TextMaskBorder.BorderBrush = _isAdjustMode ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF")) : Brushes.Transparent;
                        TranslatedTextBlock.Foreground = new SolidColorBrush(Color.FromRgb(15, 15, 20));
                        TranslatedTextBlock.Effect = null;
                    }
                    else
                    {
                        TextMaskBorder.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF0A0A16"));
                        TextMaskBorder.BorderThickness = _isAdjustMode ? new Thickness(2) : new Thickness(1.5);
                        TextMaskBorder.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF"));
                        TranslatedTextBlock.Foreground = Brushes.White;
                        TranslatedTextBlock.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Color = Colors.Black, Opacity = 0.95 };
                    }
                    break;
            }
        }

        private void OnToggleAlignClicked(object sender, RoutedEventArgs e)
        {
            _isCenterAligned = !_isCenterAligned;
            TranslatedTextBlock.TextAlignment = _isCenterAligned ? TextAlignment.Center : TextAlignment.Left;
            AlignBtn.ToolTip = _isCenterAligned ? "Alignment: Center (subtitles mode)" : "Alignment: Left (visual novel mode)";
            AlignBtn.Background = _isCenterAligned
                ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3D5AFE"))
                : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252540"));
            if (_isLensMode) RenderLensSegments();
        }

        private int _paddingMode = 1; // 0 = Compact, 1 = Normal, 2 = Spacious
        private void OnTogglePaddingClicked(object sender, RoutedEventArgs e)
        {
            _paddingMode = (_paddingMode + 1) % 3;
            switch (_paddingMode)
            {
                case 0: // Compact
                    TextMaskBorder.Padding = new Thickness(6, 4, 6, 4);
                    PadBtn.ToolTip = "Spacing: Compact";
                    break;
                case 1: // Normal
                    TextMaskBorder.Padding = new Thickness(12, 8, 12, 8);
                    PadBtn.ToolTip = "Spacing: Normal";
                    break;
                case 2: // Spacious
                    TextMaskBorder.Padding = new Thickness(18, 12, 18, 12);
                    PadBtn.ToolTip = "Spacing: Spacious";
                    break;
            }
            UpdateLineHeight();
        }

        private bool _isAdjustMode = false;
        private void OnToggleFitClicked(object sender, RoutedEventArgs e)
        {
            _isAdjustMode = !_isAdjustMode;
            if (_isAdjustMode)
            {
                FitBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF"));
                FitBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0A0A14"));
                TextMaskBorder.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF"));
                TextMaskBorder.BorderThickness = new Thickness(2);
                AdjustDimensionBadge.Visibility = Visibility.Visible;
                ResizeHandleBottomRight.Opacity = 1.0;
                UpdateDimensionText();
            }
            else
            {
                FitBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252540"));
                FitBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E8E8F0"));
                AdjustDimensionBadge.Visibility = Visibility.Collapsed;
                ResizeHandleBottomRight.Opacity = 0.5;

                if (_isLensMode)
                {
                    TextMaskBorder.BorderThickness = new Thickness(1);
                    TextMaskBorder.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4D00F0FF"));
                }
                else
                {
                    ApplyBoxMask();
                }
            }
        }

        private void OnFontSizeDownClicked(object sender, RoutedEventArgs e)
        {
            TranslatedTextBlock.FontSize = Math.Max(10, TranslatedTextBlock.FontSize - 2);
            _lensFontSizeOffset = Math.Max(-6, _lensFontSizeOffset - 1.5);
            UpdateLineHeight();
            if (_isLensMode) RenderLensSegments();
        }

        private void OnFontSizeUpClicked(object sender, RoutedEventArgs e)
        {
            TranslatedTextBlock.FontSize = Math.Min(36, TranslatedTextBlock.FontSize + 2);
            _lensFontSizeOffset = Math.Min(12, _lensFontSizeOffset + 1.5);
            UpdateLineHeight();
            if (_isLensMode) RenderLensSegments();
        }

        private void UpdateLineHeight()
        {
            double factor = _paddingMode switch { 0 => 1.3, 2 => 1.6, _ => 1.45 };
            TranslatedTextBlock.LineHeight = TranslatedTextBlock.FontSize * factor;
        }

        private void OnToggleMaskClicked(object sender, RoutedEventArgs e)
        {
            _maskMode = (_maskMode + 1) % 6;
            if (_configService != null)
            {
                _configService.Config.OverlayMaskMode = _maskMode;
                _configService.SaveConfig();
            }
            UpdateMaskBtnVisuals();
            if (_isLensMode)
            {
                RenderLensSegments();
            }
            else
            {
                ApplyBoxMask();
            }
        }

        private void OnPauseClicked(object sender, RoutedEventArgs e)
        {
            _autoTranslateService.IsPaused = !_autoTranslateService.IsPaused;
            PauseBtn.Content = _autoTranslateService.IsPaused ? "▶" : "⏸";
            PauseBtn.ToolTip = _autoTranslateService.IsPaused ? "Resume auto-translate" : "Pause auto-translate (use ⚡ for manual check)";
            OnStatusChanged(_autoTranslateService.IsPaused ? "PAUSED" : "MONITORING");

            // When paused, ensure window is completely visible to external screenshot tools like Win+Shift+S!
            var helper = new WindowInteropHelper(this);
            if (helper.Handle != IntPtr.Zero)
            {
                if (_autoTranslateService.IsPaused)
                {
                    NativeMethods.AllowCapture(helper.Handle);
                }
                else if (_isShieldedFromCapture)
                {
                    NativeMethods.ExcludeFromCapture(helper.Handle);
                }
            }
        }

        /// <summary>
        /// Safely captures the screen region while ensuring this overlay window is completely excluded from GDI capture,
        /// preventing the OCR / Vision AI from ever capturing and detecting its own previous translations.
        /// </summary>
        private System.Drawing.Bitmap? SafeCaptureRegion(int x, int y, int w, int h)
        {
            if (Dispatcher.HasShutdownStarted || !IsLoaded)
            {
                return ScreenCaptureService.CaptureRegion(x, y, w, h);
            }

            if (!Dispatcher.CheckAccess())
            {
                try
                {
                    return Dispatcher.Invoke(() => SafeCaptureRegion(x, y, w, h));
                }
                catch
                {
                    return ScreenCaptureService.CaptureRegion(x, y, w, h);
                }
            }

            var helper = new WindowInteropHelper(this);
            IntPtr hwnd = helper.Handle;

            // Temporarily hide the overlay window and flush DWM so Graphics.CopyFromScreen captures ONLY the underlying comic/game
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
                NativeMethods.DwmFlush();
            }

            try
            {
                return ScreenCaptureService.CaptureRegion(x, y, w, h);
            }
            finally
            {
                // Instantly restore overlay window without stealing focus or activating
                if (hwnd != IntPtr.Zero)
                {
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNA);
                    NativeMethods.ForceTopmost(hwnd);
                }
            }
        }

        private async void OnScreenshotClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                Point screenPt = TextAreaContainer.PointToScreen(new Point(0, 0));
                int physX = (int)Math.Round(screenPt.X);
                int physY = (int)Math.Round(screenPt.Y);
                int physW = (int)Math.Round(TextAreaContainer.ActualWidth * dpi.DpiScaleX);
                int physH = (int)Math.Round(TextAreaContainer.ActualHeight * dpi.DpiScaleY);

                if (physW <= 0 || physH <= 0) return;

                // 1. Capture clean underlying background (excluding overlay elements)
                using var bgBmp = SafeCaptureRegion(physX, physY, physW, physH);
                if (bgBmp == null) return;

                // 2. Render overlay container (translated dialogue pills / speech bubbles / mask)
                int renderW = Math.Max(1, (int)Math.Round(TextAreaContainer.ActualWidth * dpi.DpiScaleX));
                int renderH = Math.Max(1, (int)Math.Round(TextAreaContainer.ActualHeight * dpi.DpiScaleY));

                var rtb = new RenderTargetBitmap(renderW, renderH, 96.0 * dpi.DpiScaleX, 96.0 * dpi.DpiScaleY, PixelFormats.Pbgra32);
                rtb.Render(TextAreaContainer);

                // 3. Composite into a single high-quality image
                using var ms = new MemoryStream();
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(rtb));
                encoder.Save(ms);
                ms.Position = 0;
                using var overlayBmp = new System.Drawing.Bitmap(ms);

                using var compositeBmp = new System.Drawing.Bitmap(physW, physH);
                using (var g = System.Drawing.Graphics.FromImage(compositeBmp))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(bgBmp, 0, 0, physW, physH);
                    g.DrawImage(overlayBmp, 0, 0, physW, physH);
                }

                // 4. Copy directly to Windows Clipboard
                IntPtr hBitmap = compositeBmp.GetHbitmap();
                try
                {
                    var wpfBmp = Imaging.CreateBitmapSourceFromHBitmap(
                        hBitmap,
                        IntPtr.Zero,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    Clipboard.SetImage(wpfBmp);
                }
                finally
                {
                    NativeMethods.DeleteObject(hBitmap);
                }

                // 5. Save local screenshot file
                try
                {
                    string screenDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Screenshots");
                    Directory.CreateDirectory(screenDir);
                    string path = Path.Combine(screenDir, $"AutoTranslate_{DateTime.Now:yyyyMMdd_HHmmss}.png");
                    compositeBmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                }
                catch { }

                // 6. Visual feedback on button and status
                string prevStatus = StatusLabel.Text;
                var prevBg = ScreenshotBtn.Background;
                ScreenshotBtn.Content = "✓";
                ScreenshotBtn.Background = new SolidColorBrush(Color.FromRgb(0, 229, 160));
                ScreenshotBtn.Foreground = new SolidColorBrush(Color.FromRgb(10, 10, 20));
                StatusLabel.Text = "COPIED!";

                await Task.Delay(1300);

                ScreenshotBtn.Content = "📸";
                ScreenshotBtn.Background = prevBg;
                UpdateScreenshotBtnVisuals();
                StatusLabel.Text = prevStatus;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Screenshot error: {ex.Message}");
            }
        }

        private void OnOpenInStudioClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                var bmp = _autoTranslateService.CaptureCurrentRegion();
                if (bmp != null)
                {
                    var mainWin = Application.Current.MainWindow as MainWindow;
                    if (mainWin != null)
                    {
                        mainWin.OpenImageLensStudioWithBitmap(bmp, "Manga Screen Capture");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to open Manga Studio: {ex.Message}");
            }
        }

        private void OnToggleScreenshotCaptureMode(object sender, MouseButtonEventArgs e)
        {
            _isShieldedFromCapture = !_isShieldedFromCapture;
            if (_configService != null)
            {
                _configService.Config.AutoTranslateScreenshotShield = _isShieldedFromCapture;
                _configService.SaveConfig();
            }

            var helper = new WindowInteropHelper(this);
            if (helper.Handle != IntPtr.Zero)
            {
                if (_isShieldedFromCapture)
                {
                    NativeMethods.ExcludeFromCapture(helper.Handle);
                }
                else
                {
                    NativeMethods.AllowCapture(helper.Handle);
                }
            }

            UpdateScreenshotBtnVisuals();
            e.Handled = true;
        }

        private void UpdateScreenshotBtnVisuals()
        {
            if (ScreenshotBtn == null) return;
            if (_isShieldedFromCapture)
            {
                ScreenshotBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF9900"));
                ScreenshotBtn.ToolTip = "Screenshot Mode: Shielded (Hidden from Snipping Tool). Left-click to screenshot & copy. Right-click to make visible to Win+Shift+S.";
            }
            else
            {
                ScreenshotBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF"));
                ScreenshotBtn.ToolTip = "Screenshot Mode: Visible to Snipping Tool (Win+Shift+S allowed). Left-click to screenshot & copy directly. Right-click to shield.";
            }
        }

        private async void OnManualCheckClicked(object sender, RoutedEventArgs e)
        {
            ManualCheckBtn.IsEnabled = false;
            try
            {
                await _autoTranslateService.TriggerManualCheckAsync();
            }
            finally
            {
                ManualCheckBtn.IsEnabled = true;
            }
        }

        private void OnGhostClicked(object sender, RoutedEventArgs e)
        {
            SetGhostMode(!_isGhostMode);
        }

        public void SetGhostMode(bool enabled)
        {
            _isGhostMode = enabled;
            var helper = new WindowInteropHelper(this);
            NativeMethods.SetClickThrough(helper.Handle, _isGhostMode);

            if (_isGhostMode)
            {
                GhostBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00F0FF"));
                GhostBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0A0A14"));
                ToolbarBorder.Opacity = 0.45;
                TextMaskBorder.BorderThickness = new Thickness(0);
            }
            else
            {
                GhostBtn.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#252540"));
                GhostBtn.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E8E8F0"));
                ToolbarBorder.Opacity = 1.0;
                if (_maskMode != 2) TextMaskBorder.BorderThickness = new Thickness(1.5);
            }

            GhostModeChanged?.Invoke(_isGhostMode);
        }

        private void OnRetargetClicked(object sender, RoutedEventArgs e)
        {
            _onRequestRetarget?.Invoke();
        }

        private void OnCloseClicked(object sender, RoutedEventArgs e)
        {
            _autoTranslateService.Stop();
            Close();
        }

        public void SyncMonitoredRegion()
        {
            try
            {
                var helper = new WindowInteropHelper(this);
                if (helper.Handle == IntPtr.Zero || !IsLoaded) return;
                if (TextMaskBorder.ActualWidth <= 8 || TextMaskBorder.ActualHeight <= 8) return;

                var dpi = VisualTreeHelper.GetDpi(this);
                Point screenPt = TextMaskBorder.PointToScreen(new Point(0, 0));
                int physX = (int)Math.Round(screenPt.X);
                int physY = (int)Math.Round(screenPt.Y);
                int physW = (int)Math.Round(TextMaskBorder.ActualWidth * dpi.DpiScaleX);
                int physH = (int)Math.Round(TextMaskBorder.ActualHeight * dpi.DpiScaleY);

                if (physW > 8 && physH > 8)
                {
                    _autoTranslateService.UpdateRegion(new System.Drawing.Rectangle(physX, physY, physW, physH));
                    if (_isLensMode) RenderLensSegments();
                }
            }
            catch { }
        }

        private void UpdateDimensionText()
        {
            try
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                int physW = (int)Math.Round(TextMaskBorder.ActualWidth * dpi.DpiScaleX);
                int physH = (int)Math.Round(TextMaskBorder.ActualHeight * dpi.DpiScaleY);
                AdjustDimensionText.Text = $"📐 {physW} × {physH} px";
            }
            catch { }
        }

        private Point _resizeStartMouse;
        private Rect _resizeStartWindow;
        private string? _activeResizeHandle = null;

        private void OnResizeMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _isGhostMode) return;
            if (sender is FrameworkElement handle)
            {
                _activeResizeHandle = handle.Name;
                _resizeStartMouse = PointToScreen(e.GetPosition(this));
                _resizeStartWindow = new Rect(Left, Top, ActualWidth, ActualHeight);
                CaptureMouse();
                e.Handled = true;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_activeResizeHandle == null || e.LeftButton != MouseButtonState.Pressed) return;

            var currentMouse = PointToScreen(e.GetPosition(this));
            var dpi = VisualTreeHelper.GetDpi(this);
            double deltaX = (currentMouse.X - _resizeStartMouse.X) / dpi.DpiScaleX;
            double deltaY = (currentMouse.Y - _resizeStartMouse.Y) / dpi.DpiScaleY;

            double minW = 160;
            double minH = _toolbarHeight + 30;

            double newLeft = _resizeStartWindow.Left;
            double newTop = _resizeStartWindow.Top;
            double newWidth = _resizeStartWindow.Width;
            double newHeight = _resizeStartWindow.Height;

            switch (_activeResizeHandle)
            {
                case "ResizeHandleRight":
                    newWidth = Math.Max(minW, _resizeStartWindow.Width + deltaX);
                    break;
                case "ResizeHandleBottom":
                case "ResizeHandleBottomRight":
                    newWidth = Math.Max(minW, _resizeStartWindow.Width + deltaX);
                    newHeight = Math.Max(minH, _resizeStartWindow.Height + deltaY);
                    break;
                case "ResizeHandleLeft":
                    double wL = Math.Max(minW, _resizeStartWindow.Width - deltaX);
                    newLeft = _resizeStartWindow.Right - wL;
                    newWidth = wL;
                    break;
                case "ResizeHandleTop":
                    double hT = Math.Max(minH, _resizeStartWindow.Height - deltaY);
                    newTop = _resizeStartWindow.Bottom - hT;
                    newHeight = hT;
                    break;
                case "ResizeHandleTopLeft":
                    double wTL = Math.Max(minW, _resizeStartWindow.Width - deltaX);
                    double hTL = Math.Max(minH, _resizeStartWindow.Height - deltaY);
                    newLeft = _resizeStartWindow.Right - wTL;
                    newTop = _resizeStartWindow.Bottom - hTL;
                    newWidth = wTL;
                    newHeight = hTL;
                    break;
                case "ResizeHandleTopRight":
                    newWidth = Math.Max(minW, _resizeStartWindow.Width + deltaX);
                    double hTR = Math.Max(minH, _resizeStartWindow.Height - deltaY);
                    newTop = _resizeStartWindow.Bottom - hTR;
                    newHeight = hTR;
                    break;
                case "ResizeHandleBottomLeft":
                    double wBL = Math.Max(minW, _resizeStartWindow.Width - deltaX);
                    newLeft = _resizeStartWindow.Right - wBL;
                    newWidth = wBL;
                    newHeight = Math.Max(minH, _resizeStartWindow.Height + deltaY);
                    break;
            }

            Left = newLeft;
            Top = newTop;
            Width = newWidth;
            Height = newHeight;

            UpdateDimensionText();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_activeResizeHandle != null)
            {
                _activeResizeHandle = null;
                ReleaseMouseCapture();
                SyncMonitoredRegion();
            }
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (_isGhostMode) return;

            bool isCtrl = Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl);

            // Undo bubble position changes with Ctrl+Z
            if (isCtrl && e.Key == Key.Z)
            {
                if (_undoSegmentsStack.Count > 0)
                {
                    _lastSegments = _undoSegmentsStack.Pop();
                    RenderLensSegments();
                    e.Handled = true;
                    return;
                }
            }

            // Take screenshot with Ctrl+S
            if (isCtrl && e.Key == Key.S)
            {
                OnScreenshotClicked(this, new RoutedEventArgs());
                e.Handled = true;
                return;
            }

            if (e.Key == Key.O || e.Key == Key.H)
            {
                OnTogglePeekOriginalClicked(this, new RoutedEventArgs());
                e.Handled = true;
                return;
            }

            bool isShift = Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift);
            double step = isShift ? 5 : 1;

            if (isCtrl)
            {
                if (e.Key == Key.Right) { Width = Math.Max(160, Width + step); e.Handled = true; }
                else if (e.Key == Key.Left) { Width = Math.Max(160, Width - step); e.Handled = true; }
                else if (e.Key == Key.Down) { Height = Math.Max(_toolbarHeight + 25, Height + step); e.Handled = true; }
                else if (e.Key == Key.Up) { Height = Math.Max(_toolbarHeight + 25, Height - step); e.Handled = true; }
            }
            else
            {
                if (e.Key == Key.Left) { Left -= step; e.Handled = true; }
                else if (e.Key == Key.Right) { Left += step; e.Handled = true; }
                else if (e.Key == Key.Up) { Top -= step; e.Handled = true; }
                else if (e.Key == Key.Down) { Top += step; e.Handled = true; }
            }

            if (e.Handled)
            {
                UpdateDimensionText();
                SyncMonitoredRegion();
            }
        }
    }
}
