using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using TheOneTranslator.Models;

namespace TheOneTranslator.Services
{
    public class OcrService
    {
        public static IReadOnlyList<Language> GetAvailableLanguages()
        {
            return OcrEngine.AvailableRecognizerLanguages;
        }

        public static bool IsTextLegible(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            return text.Any(char.IsLetterOrDigit);
        }

        public async Task<string> RecognizeTextAsync(Bitmap image, string? preferredLanguageCode = null)
        {
            if (image == null) return string.Empty;

            try
            {
                // Convert System.Drawing.Bitmap to WinRT SoftwareBitmap
                SoftwareBitmap softwareBitmap = await ConvertToSoftwareBitmapAsync(image);

                // 1. Try matching preferred language if explicitly provided and supported
                if (!string.IsNullOrEmpty(preferredLanguageCode))
                {
                    var matchedLang = OcrEngine.AvailableRecognizerLanguages
                        .FirstOrDefault(l => l.LanguageTag.StartsWith(preferredLanguageCode, StringComparison.OrdinalIgnoreCase));
                    if (matchedLang != null && OcrEngine.IsLanguageSupported(matchedLang))
                    {
                        var engine = OcrEngine.TryCreateFromLanguage(matchedLang);
                        if (engine != null)
                        {
                            var ocrResult = await engine.RecognizeAsync(softwareBitmap);
                            if (IsTextLegible(ocrResult.Text))
                            {
                                return ocrResult.Text.Trim();
                            }
                        }
                    }
                }

                // 2. Try User Profile Languages
                var userEngine = OcrEngine.TryCreateFromUserProfileLanguages();
                if (userEngine != null)
                {
                    var ocrResult = await userEngine.RecognizeAsync(softwareBitmap);
                    if (IsTextLegible(ocrResult.Text))
                    {
                        return ocrResult.Text.Trim();
                    }
                }

                // 3. Try each available installed OCR engine in order (e.g. ja, zh, en)
                foreach (var lang in OcrEngine.AvailableRecognizerLanguages)
                {
                    if (OcrEngine.IsLanguageSupported(lang))
                    {
                        var engine = OcrEngine.TryCreateFromLanguage(lang);
                        if (engine != null)
                        {
                            var ocrResult = await engine.RecognizeAsync(softwareBitmap);
                            if (IsTextLegible(ocrResult.Text))
                            {
                                return ocrResult.Text.Trim();
                            }
                        }
                    }
                }

                return string.Empty;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"OCR Recognition Exception: {ex.Message}");
                return string.Empty;
            }
        }

        public async Task<List<OcrTextSegment>> RecognizeSegmentsAsync(Bitmap image, string? preferredLanguageCode = null)
        {
            var segments = new List<OcrTextSegment>();
            if (image == null) return segments;

            try
            {
                SoftwareBitmap softwareBitmap = await ConvertToSoftwareBitmapAsync(image);
                OcrResult? bestResult = null;

                // 1. Try matching preferred language if explicitly provided and supported
                if (!string.IsNullOrEmpty(preferredLanguageCode))
                {
                    var matchedLang = OcrEngine.AvailableRecognizerLanguages
                        .FirstOrDefault(l => l.LanguageTag.StartsWith(preferredLanguageCode, StringComparison.OrdinalIgnoreCase));
                    if (matchedLang != null && OcrEngine.IsLanguageSupported(matchedLang))
                    {
                        var engine = OcrEngine.TryCreateFromLanguage(matchedLang);
                        if (engine != null)
                        {
                            var ocrResult = await engine.RecognizeAsync(softwareBitmap);
                            if (IsTextLegible(ocrResult.Text))
                            {
                                bestResult = ocrResult;
                            }
                        }
                    }
                }

                // 2. Try User Profile Languages
                if (bestResult == null)
                {
                    var userEngine = OcrEngine.TryCreateFromUserProfileLanguages();
                    if (userEngine != null)
                    {
                        var ocrResult = await userEngine.RecognizeAsync(softwareBitmap);
                        if (IsTextLegible(ocrResult.Text))
                        {
                            bestResult = ocrResult;
                        }
                    }
                }

                // 3. Try each available installed OCR engine in order
                if (bestResult == null)
                {
                    foreach (var lang in OcrEngine.AvailableRecognizerLanguages)
                    {
                        if (OcrEngine.IsLanguageSupported(lang))
                        {
                            var engine = OcrEngine.TryCreateFromLanguage(lang);
                            if (engine != null)
                            {
                                var ocrResult = await engine.RecognizeAsync(softwareBitmap);
                                if (IsTextLegible(ocrResult.Text))
                                {
                                    bestResult = ocrResult;
                                    break;
                                }
                            }
                        }
                    }
                }

                if (bestResult != null && bestResult.Lines != null)
                {
                    foreach (var line in bestResult.Lines)
                    {
                        if (string.IsNullOrWhiteSpace(line.Text)) continue;

                        if (line.Words != null && line.Words.Count > 0)
                        {
                            double minX = line.Words.Min(w => w.BoundingRect.X);
                            double minY = line.Words.Min(w => w.BoundingRect.Y);
                            double maxX = line.Words.Max(w => w.BoundingRect.Right);
                            double maxY = line.Words.Max(w => w.BoundingRect.Bottom);

                            double w = Math.Max(10, maxX - minX);
                            double h = Math.Max(10, maxY - minY);

                            segments.Add(new OcrTextSegment(line.Text.Trim(), minX, minY, w, h));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"RecognizeSegmentsAsync Exception: {ex.Message}");
            }

            return segments;
        }

        private static async Task<SoftwareBitmap> ConvertToSoftwareBitmapAsync(Bitmap bitmap)
        {
            using var ms = new MemoryStream();
            bitmap.Save(ms, ImageFormat.Png);
            byte[] bytes = ms.ToArray();

            var ras = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(ras.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
            }

            var decoder = await BitmapDecoder.CreateAsync(ras);
            return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        }
    }
}
