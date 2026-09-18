using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using TheOneTranslator.Services;
using Point = System.Windows.Point;

namespace TheOneTranslator.Views
{
    public partial class SnippingOverlayWindow : Window
    {
        private readonly Bitmap _desktopSnapshot;
        private readonly Rectangle _virtualBounds;
        private Point _startPoint;
        private bool _isSelecting = false;

        public Bitmap? CroppedResult { get; private set; }
        public Rectangle SelectedRect { get; private set; } // Physical pixel coordinates (for ScreenCaptureService)
        public Rect SelectedDipRect { get; private set; }   // WPF DIP coordinates (for overlay positioning)

        public SnippingOverlayWindow(Bitmap desktopSnapshot, Rectangle virtualBounds, string instructionTitle = "🎯 SELECT REGION TO TRANSLATE")
        {
            InitializeComponent();
            _desktopSnapshot = desktopSnapshot;
            _virtualBounds = virtualBounds;

            InstructionTitle.Text = instructionTitle;

            // Cover the entire virtual screen across all monitors in WPF DIPs
            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;

            // Display frozen image
            FrozenImage.Source = BitmapToImageSource(_desktopSnapshot);

            Loaded += (s, e) =>
            {
                FullScreenGeometry.Rect = new Rect(0, 0, Width, Height);
                RootGrid.Focus();
                Keyboard.Focus(RootGrid);
            };
        }

        private static BitmapSource BitmapToImageSource(Bitmap bitmap)
        {
            using var ms = new MemoryStream();
            bitmap.Save(ms, ImageFormat.Bmp);
            ms.Position = 0;

            var bitmapImage = new BitmapImage();
            bitmapImage.BeginInit();
            bitmapImage.StreamSource = ms;
            bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
            bitmapImage.EndInit();
            bitmapImage.Freeze();
            return bitmapImage;
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                _isSelecting = true;
                _startPoint = e.GetPosition(RootGrid);

                Canvas.SetLeft(SelectionBorder, _startPoint.X);
                Canvas.SetTop(SelectionBorder, _startPoint.Y);
                SelectionBorder.Width = 0;
                SelectionBorder.Height = 0;
                SelectionBorder.Visibility = Visibility.Visible;
                DimensionBadge.Visibility = Visibility.Visible;
                SelectionCutoutGeometry.Rect = new Rect(_startPoint.X, _startPoint.Y, 0, 0);
            }
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!_isSelecting) return;

            var currentPoint = e.GetPosition(RootGrid);

            double x = Math.Min(_startPoint.X, currentPoint.X);
            double y = Math.Min(_startPoint.Y, currentPoint.Y);
            double width = Math.Abs(currentPoint.X - _startPoint.X);
            double height = Math.Abs(currentPoint.Y - _startPoint.Y);

            Canvas.SetLeft(SelectionBorder, x);
            Canvas.SetTop(SelectionBorder, y);
            SelectionBorder.Width = width;
            SelectionBorder.Height = height;

            SelectionCutoutGeometry.Rect = new Rect(x, y, width, height);

            // Position dimension badge above selection
            DimensionText.Text = $"{(int)width} × {(int)height} px";
            Canvas.SetLeft(DimensionBadge, Math.Max(10, x + (width - DimensionBadge.ActualWidth) / 2));
            Canvas.SetTop(DimensionBadge, Math.Max(10, y - 28));
        }

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isSelecting) return;
            _isSelecting = false;

            var endPoint = e.GetPosition(RootGrid);

            int x = (int)Math.Min(_startPoint.X, endPoint.X);
            int y = (int)Math.Min(_startPoint.Y, endPoint.Y);
            int width = (int)Math.Abs(endPoint.X - _startPoint.X);
            int height = (int)Math.Abs(endPoint.Y - _startPoint.Y);

            if (width > 8 && height > 8)
            {
                double dipX = x + SystemParameters.VirtualScreenLeft;
                double dipY = y + SystemParameters.VirtualScreenTop;
                SelectedDipRect = new Rect(dipX, dipY, width, height);

                double totalW = RootGrid.ActualWidth > 0 ? RootGrid.ActualWidth : SystemParameters.VirtualScreenWidth;
                double totalH = RootGrid.ActualHeight > 0 ? RootGrid.ActualHeight : SystemParameters.VirtualScreenHeight;

                int physX = _virtualBounds.Left + (int)Math.Round((x / totalW) * _virtualBounds.Width);
                int physY = _virtualBounds.Top + (int)Math.Round((y / totalH) * _virtualBounds.Height);
                int physW = (int)Math.Round((width / totalW) * _virtualBounds.Width);
                int physH = (int)Math.Round((height / totalH) * _virtualBounds.Height);
                SelectedRect = new Rectangle(physX, physY, physW, physH);

                int localCropX = (int)Math.Round((x / totalW) * _desktopSnapshot.Width);
                int localCropY = (int)Math.Round((y / totalH) * _desktopSnapshot.Height);
                int localCropW = (int)Math.Round((width / totalW) * _desktopSnapshot.Width);
                int localCropH = (int)Math.Round((height / totalH) * _desktopSnapshot.Height);
                CroppedResult = ScreenCaptureService.CropBitmap(_desktopSnapshot, new Rectangle(localCropX, localCropY, localCropW, localCropH));
                DialogResult = true;
            }
            else
            {
                DialogResult = false;
            }

            Close();
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
            }
        }
    }
}
