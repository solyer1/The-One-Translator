using System;
using System.Drawing;
using TheOneTranslator.Core;

namespace TheOneTranslator.Services
{
    public class ScreenCaptureService
    {
        public static Rectangle GetVirtualScreenBounds()
        {
            int left = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
            int top = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
            int width = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
            int height = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);

            if (width <= 0 || height <= 0)
            {
                // Fallback to primary screen
                width = (int)System.Windows.SystemParameters.PrimaryScreenWidth;
                height = (int)System.Windows.SystemParameters.PrimaryScreenHeight;
            }

            return new Rectangle(left, top, width, height);
        }

        public static Bitmap CaptureVirtualScreen()
        {
            var bounds = GetVirtualScreenBounds();
            var bmp = new Bitmap(bounds.Width, bounds.Height);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
            }
            return bmp;
        }

        public static Bitmap? CaptureRegion(int x, int y, int width, int height)
        {
            if (width <= 0 || height <= 0) return null;

            var bmp = new Bitmap(width, height);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(x, y, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
            }
            return bmp;
        }

        public static Bitmap? CropBitmap(Bitmap source, Rectangle rect)
        {
            if (source == null || rect.Width <= 0 || rect.Height <= 0) return null;

            var clampedRect = Rectangle.Intersect(new Rectangle(0, 0, source.Width, source.Height), rect);
            if (clampedRect.Width <= 0 || clampedRect.Height <= 0) return null;

            return source.Clone(clampedRect, source.PixelFormat);
        }
    }
}
