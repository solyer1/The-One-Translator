using System;

namespace TheOneTranslator.Models
{
    /// <summary>
    /// Represents an individual detected line or phrase with exact bounding coordinates for Google Lens-style in-place overlay.
    /// </summary>
    public class OcrTextSegment
    {
        public string OriginalText { get; set; } = "";
        public string TranslatedText { get; set; } = "";

        // Pixel coordinates relative to the monitored region
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }

        // User manual repositioning offsets
        public double OffsetX { get; set; } = 0;
        public double OffsetY { get; set; } = 0;

        // Number of lines merged into this bubble cluster
        public int LineCount { get; set; } = 1;

        // Local background sampling & smart inpainting metadata
        public bool IsLightBackground { get; set; } = true;
        public byte BackgroundLuminance { get; set; } = 255;
        public string? SampledBgHex { get; set; } = null;
        public string? SampledFgHex { get; set; } = null;

        public OcrTextSegment() { }

        public OcrTextSegment(string originalText, double x, double y, double width, double height)
        {
            OriginalText = originalText;
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public OcrTextSegment Clone()
        {
            return new OcrTextSegment
            {
                OriginalText = OriginalText,
                TranslatedText = TranslatedText,
                X = X,
                Y = Y,
                Width = Width,
                Height = Height,
                OffsetX = OffsetX,
                OffsetY = OffsetY,
                LineCount = LineCount,
                IsLightBackground = IsLightBackground,
                BackgroundLuminance = BackgroundLuminance,
                SampledBgHex = SampledBgHex,
                SampledFgHex = SampledFgHex
            };
        }
    }
}
