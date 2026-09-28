using System;
using System.Windows;
using System.Windows.Media;

namespace TheOneTranslator.Models
{
    public class MangaTextBubble
    {
        public string OriginalText { get; set; } = string.Empty;
        public string TranslatedText { get; set; } = string.Empty;

        /// <summary>
        /// Normalized coordinates (0.0 to 1.0) relative to image width and height.
        /// </summary>
        public Rect NormalizedBounds { get; set; }

        public string BubbleType { get; set; } = "speech"; // "speech", "narration", "sfx", "text"
        public bool IsVertical { get; set; } = false;

        public Color BackgroundColor { get; set; } = Colors.White;
        public Color TextColor { get; set; } = Colors.Black;
        public bool HasCustomColors { get; set; } = false;
        public float CustomFontSizeOffset { get; set; } = 0f;

        public double Confidence { get; set; } = 1.0;

        public Rect GetPixelBounds(double imageWidth, double imageHeight)
        {
            return new Rect(
                NormalizedBounds.X * imageWidth,
                NormalizedBounds.Y * imageHeight,
                NormalizedBounds.Width * imageWidth,
                NormalizedBounds.Height * imageHeight
            );
        }
    }
}
