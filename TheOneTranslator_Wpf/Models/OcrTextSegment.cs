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

        public OcrTextSegment() { }

        public OcrTextSegment(string originalText, double x, double y, double width, double height)
        {
            OriginalText = originalText;
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }
    }
}
