using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using TheOneTranslator.Models;

namespace TheOneTranslator.Services
{
    public class ImageLensService
    {
        private readonly AiService _aiService;
        private readonly OcrService _ocrService;
        private readonly ConfigService _configService;
        private readonly HttpClient _httpClient;

        public ImageLensService(AiService aiService, OcrService ocrService, ConfigService configService)
        {
            _aiService = aiService;
            _ocrService = ocrService;
            _configService = configService;
            _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        }

        public async Task<List<MangaTextBubble>> TranslateImageAsync(
            Bitmap image,
            string targetLang,
            bool isMangaMode,
            string providerName,
            string model,
            string apiKey,
            CancellationToken ct = default)
        {
            if (image == null) return new List<MangaTextBubble>();

            string pName = providerName;
            string pModel = model;
            string pKey = apiKey;

            // If user did not specify a provider, find the best vision-capable fallback
            if (string.IsNullOrWhiteSpace(pName))
            {
                var resolved = _aiService.FindBestVisionProvider(providerName, model, apiKey);
                if (resolved == null)
                {
                    throw new InvalidOperationException("No vision-capable AI provider configured. Please check your API key in the provider settings.");
                }
                (pName, pModel, pKey) = resolved.Value;
            }
            else
            {
                // Ensure API key and model are populated from config if empty
                if (string.IsNullOrWhiteSpace(pKey))
                {
                    if (_configService.Config.CustomProviders.TryGetValue(pName, out var cp))
                    {
                        pKey = cp.ApiKey;
                        if (string.IsNullOrWhiteSpace(pModel)) pModel = cp.SelectedModel;
                    }
                    else if (_configService.Config.Providers.TryGetValue(pName, out var ps))
                    {
                        pKey = ps.ApiKey;
                        if (string.IsNullOrWhiteSpace(pModel)) pModel = ps.SelectedModel;
                    }
                }
            }

            var (type, baseUrl) = _aiService.GetProviderInfo(pName);
            var (base64Image, mimeType) = AiService.PrepareOptimizedImage(image);

            string promptText;
            if (isMangaMode)
            {
                promptText =
                    $"You are an expert manga, manhwa, and comic translator.\n" +
                    $"1. Identify all speech bubbles, narration boxes, thought clouds, and dialogue text in this comic page.\n" +
                    $"2. Read panels in traditional manga order: Top-to-Bottom, Right-to-Left (tategaki vertical text).\n" +
                    $"3. Translate each speech bubble or text region into {targetLang}. Preserve emotional tone, character personality, and comic voice.\n" +
                    $"4. In \"original\", preserve original line breaks with \\n exactly as printed on the page.\n" +
                    $"5. In \"translated\", format line breaks with \\n so the dialogue forms a natural diamond/oval shape that fits comfortably inside a speech bubble (like professional manga scanlations).\n" +
                    $"6. Set \"type\" to: \"speech\" (dialogue balloons), \"narration\" (square caption boxes), \"thought\" (cloud bubbles), or \"sfx\" (sound effects).\n" +
                    $"7. Return ONLY a valid JSON array of objects. Do NOT include markdown code fences, notes, or explanations:\n" +
                    $"[\n" +
                    $"  {{\n" +
                    $"    \"original\": \"raw text\",\n" +
                    $"    \"translated\": \"line1\\nline2\",\n" +
                    $"    \"box\": [ymin, xmin, ymax, xmax],\n" +
                    $"    \"type\": \"speech\"\n" +
                    $"  }}\n" +
                    $"]\n" +
                    $"Note: [ymin, xmin, ymax, xmax] are normalized coordinates from 0.0 to 1.0 bounding the speech bubble.";
            }
            else
            {
                promptText =
                    $"You are an advanced visual text translator (similar to Google Lens).\n" +
                    $"1. Locate all text regions, signs, labels, captions, and dialogue in this image.\n" +
                    $"2. Translate each region accurately into {targetLang}.\n" +
                    $"3. In \"original\", preserve original line breaks with \\n exactly as the text is printed on the page so typography and font sizing can be accurately aligned.\n" +
                    $"4. Return ONLY a valid JSON array of objects. Do NOT include markdown code fences or conversational text:\n" +
                    $"[\n" +
                    $"  {{\n" +
                    $"    \"original\": \"raw text\",\n" +
                    $"    \"translated\": \"translated text\",\n" +
                    $"    \"box\": [ymin, xmin, ymax, xmax],\n" +
                    $"    \"type\": \"text\"\n" +
                    $"  }}\n" +
                    $"]\n" +
                    $"Note: [ymin, xmin, ymax, xmax] are normalized coordinates from 0.0 to 1.0.";
            }

            string rawResponse = "";
            if (type == "gemini")
            {
                rawResponse = await CallGeminiLensAsync(baseUrl, pModel, pKey, promptText, base64Image, ct);
            }
            else if (type == "claude")
            {
                rawResponse = await CallClaudeLensAsync(baseUrl, pModel, pKey, promptText, base64Image, ct);
            }
            else // openai_compat (OpenAI, Groq, Mistral Pixtral, Ollama)
            {
                rawResponse = await CallOpenAiLensAsync(baseUrl, pModel, pKey, promptText, base64Image, ct);
            }

            var bubbles = ParseLensJsonResponse(rawResponse, image.Width, image.Height);

            // Fallback: If AI model returned text without bounding boxes or empty, use local Windows OCR for exact boxes!
            if (bubbles.Count == 0)
            {
                var ocrSegments = await _ocrService.RecognizeSegmentsAsync(image);
                if (ocrSegments.Count > 0)
                {
                    var translated = await _aiService.TranslateSegmentsAsync(
                        ocrSegments,
                        targetLang,
                        providerName,
                        model,
                        apiKey,
                        cancellationToken: ct);

                    double imgW = image.Width;
                    double imgH = image.Height;

                    foreach (var seg in translated)
                    {
                        var normRect = new Rect(
                            seg.X / imgW,
                            seg.Y / imgH,
                            Math.Max(0.05, seg.Width / imgW),
                            Math.Max(0.02, seg.Height / imgH)
                        );

                        bubbles.Add(new MangaTextBubble
                        {
                            OriginalText = seg.OriginalText,
                            TranslatedText = !string.IsNullOrWhiteSpace(seg.TranslatedText) ? seg.TranslatedText : seg.OriginalText,
                            NormalizedBounds = normRect,
                            BubbleType = isMangaMode ? "speech" : "text"
                        });
                    }
                }
            }

            // Detect and sample background/text colors for each bubble
            foreach (var bubble in bubbles)
            {
                SampleBubbleColors(image, bubble, isMangaMode);
            }

            return bubbles;
        }

        private List<MangaTextBubble> ParseLensJsonResponse(string rawResponse, int imgWidth, int imgHeight)
        {
            var bubbles = new List<MangaTextBubble>();
            if (string.IsNullOrWhiteSpace(rawResponse)) return bubbles;

            string cleaned = rawResponse.Trim();
            // Remove ```json and ``` markdown code fences
            cleaned = Regex.Replace(cleaned, @"^```[a-zA-Z]*\s*", "", RegexOptions.Multiline);
            cleaned = Regex.Replace(cleaned, @"\s*```$", "", RegexOptions.Multiline).Trim();

            // Extract the JSON array portion [ ... ]
            int startIdx = cleaned.IndexOf('[');
            int endIdx = cleaned.LastIndexOf(']');
            if (startIdx >= 0 && endIdx > startIdx)
            {
                cleaned = cleaned.Substring(startIdx, (endIdx - startIdx) + 1);
            }

            try
            {
                using var doc = JsonDocument.Parse(cleaned);
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in doc.RootElement.EnumerateArray())
                    {
                        string original = item.TryGetProperty("original", out var origElem) ? origElem.GetString() ?? "" : "";
                        string translated = item.TryGetProperty("translated", out var transElem) ? transElem.GetString() ?? "" : "";
                        string type = item.TryGetProperty("type", out var typeElem) ? typeElem.GetString() ?? "speech" : "speech";

                        if (string.IsNullOrWhiteSpace(translated)) continue;

                        double x = 0, y = 0, w = 0, h = 0;

                        // Check "box": [ymin, xmin, ymax, xmax] or [x, y, w, h]
                        if (item.TryGetProperty("box", out var boxElem) && boxElem.ValueKind == JsonValueKind.Array)
                        {
                            var coords = new List<double>();
                            foreach (var c in boxElem.EnumerateArray())
                            {
                                if (c.TryGetDouble(out double val))
                                {
                                    coords.Add(val);
                                }
                            }

                            if (coords.Count >= 4)
                            {
                                // If coordinates are in 0-1000 scale (e.g. Gemini object detection format), normalize to 0.0-1.0
                                if (coords.Any(c => c > 1.5))
                                {
                                    coords = coords.Select(c => c / 1000.0).ToList();
                                }

                                double ymin = Math.Clamp(coords[0], 0.0, 1.0);
                                double xmin = Math.Clamp(coords[1], 0.0, 1.0);
                                double ymax = Math.Clamp(coords[2], 0.0, 1.0);
                                double xmax = Math.Clamp(coords[3], 0.0, 1.0);

                                x = Math.Min(xmin, xmax);
                                y = Math.Min(ymin, ymax);
                                w = Math.Abs(xmax - xmin);
                                h = Math.Abs(ymax - ymin);
                            }
                        }
                        // Alternate format: "x_pct", "y_pct", "w_pct", "h_pct"
                        else if (item.TryGetProperty("x_pct", out var xElem) && item.TryGetProperty("y_pct", out var yElem))
                        {
                            double cx = xElem.GetDouble();
                            double cy = yElem.GetDouble();
                            double rw = item.TryGetProperty("w_pct", out var wElem) ? wElem.GetDouble() : 0.2;
                            double rh = item.TryGetProperty("h_pct", out var hElem) ? hElem.GetDouble() : 0.08;

                            x = Math.Clamp(cx - (rw / 2), 0.0, 1.0);
                            y = Math.Clamp(cy - (rh / 2), 0.0, 1.0);
                            w = Math.Clamp(rw, 0.02, 1.0);
                            h = Math.Clamp(rh, 0.02, 1.0);
                        }

                        // Ensure minimal valid dimension
                        if (w <= 0.01) w = 0.15;
                        if (h <= 0.01) h = 0.05;

                        bubbles.Add(new MangaTextBubble
                        {
                            OriginalText = original,
                            TranslatedText = translated,
                            NormalizedBounds = new Rect(x, y, w, h),
                            BubbleType = type
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to parse Lens JSON response: {ex.Message}");
            }

            return bubbles;
        }

        private static void SampleBubbleColors(Bitmap image, MangaTextBubble bubble, bool isMangaMode)
        {
            try
            {
                int x1 = (int)(bubble.NormalizedBounds.X * image.Width);
                int y1 = (int)(bubble.NormalizedBounds.Y * image.Height);
                int w = (int)(bubble.NormalizedBounds.Width * image.Width);
                int h = (int)(bubble.NormalizedBounds.Height * image.Height);

                x1 = Math.Clamp(x1, 0, image.Width - 1);
                y1 = Math.Clamp(y1, 0, image.Height - 1);
                w = Math.Clamp(w, 1, image.Width - x1);
                h = Math.Clamp(h, 1, image.Height - y1);

                if (!isMangaMode)
                {
                    // Google Lens mode: default to dark translucent pill with white text
                    bubble.BackgroundColor = System.Windows.Media.Color.FromArgb(220, 14, 14, 24);
                    bubble.TextColor = System.Windows.Media.Color.FromRgb(255, 255, 255);
                    return;
                }

                // In Manga/Comic Mode:
                // We sample pixels inside the inner core ellipse (inner 35% radius).
                // NEVER sample the bounding box corners, as corners of an oval bubble fall on screentones/characters!
                double cx = x1 + (w / 2.0);
                double cy = y1 + (h / 2.0);
                double rx = Math.Max(2.0, w * 0.35);
                double ry = Math.Max(2.0, h * 0.35);

                int lightCount = 0;
                int darkCount = 0;
                long lightR = 0, lightG = 0, lightB = 0;

                // Sample points on an interior ellipse grid
                for (double fy = -0.7; fy <= 0.7; fy += 0.25)
                {
                    for (double fx = -0.7; fx <= 0.7; fx += 0.25)
                    {
                        if ((fx * fx + fy * fy) <= 0.85)
                        {
                            int px = (int)(cx + fx * rx);
                            int py = (int)(cy + fy * ry);
                            if (px >= 0 && px < image.Width && py >= 0 && py < image.Height)
                            {
                                var color = image.GetPixel(px, py);
                                int lum = (int)((color.R * 299 + color.G * 587 + color.B * 114) / 1000);

                                if (lum >= 150)
                                {
                                    lightCount++;
                                    lightR += color.R;
                                    lightG += color.G;
                                    lightB += color.B;
                                }
                                else if (lum <= 100)
                                {
                                    darkCount++;
                                }
                            }
                        }
                    }
                }

                // If at least some light background was sampled (or more light than dark)
                if (lightCount > 0 && (lightCount >= darkCount * 0.3 || lightCount >= 4))
                {
                    byte avgR = (byte)(lightR / lightCount);
                    byte avgG = (byte)(lightG / lightCount);
                    byte avgB = (byte)(lightB / lightCount);

                    // Check if this is a color comic (non-grayscale)
                    bool isColorComic = Math.Abs(avgR - avgG) > 20 || Math.Abs(avgG - avgB) > 20;

                    if (!isColorComic && avgR >= 190)
                    {
                        // Standard manga page: crisp pure white background
                        bubble.BackgroundColor = System.Windows.Media.Color.FromRgb(255, 255, 255);
                    }
                    else
                    {
                        // Tinted/colored comic bubble
                        bubble.BackgroundColor = System.Windows.Media.Color.FromRgb(avgR, avgG, avgB);
                    }
                    bubble.TextColor = System.Windows.Media.Color.FromRgb(15, 15, 20);
                }
                else if (darkCount > lightCount * 2)
                {
                    // Dark / scream / shock bubble
                    bubble.BackgroundColor = System.Windows.Media.Color.FromRgb(10, 10, 15);
                    bubble.TextColor = System.Windows.Media.Color.FromRgb(255, 255, 255);
                }
                else
                {
                    // Default fallback for manga: clean white speech bubble
                    bubble.BackgroundColor = System.Windows.Media.Color.FromRgb(255, 255, 255);
                    bubble.TextColor = System.Windows.Media.Color.FromRgb(15, 15, 20);
                }
            }
            catch
            {
                bubble.BackgroundColor = isMangaMode
                    ? System.Windows.Media.Color.FromRgb(255, 255, 255)
                    : System.Windows.Media.Color.FromArgb(220, 14, 14, 24);
                bubble.TextColor = isMangaMode
                    ? System.Windows.Media.Color.FromRgb(15, 15, 20)
                    : System.Windows.Media.Color.FromRgb(255, 255, 255);
            }
        }

        public static double EstimateOriginalFontSize(string? originalText, double boxWidth, double boxHeight)
        {
            if (boxWidth <= 5 || boxHeight <= 5) return 12.0;

            if (!string.IsNullOrWhiteSpace(originalText))
            {
                string trimmed = originalText.Trim();
                var rawLines = trimmed.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                int lineCount = rawLines.Length;

                // 1. If line breaks are preserved (from OCR or AI newline preservation)
                if (lineCount >= 2)
                {
                    double avgLineHeight = boxHeight / lineCount;
                    double sizeFromLines = avgLineHeight * 0.72;
                    if (sizeFromLines >= 7.0 && sizeFromLines <= 45.0)
                    {
                        return sizeFromLines;
                    }
                }

                // 2. Character area estimation
                int charCount = trimmed.Length;
                if (charCount > 0)
                {
                    bool isCjk = trimmed.Any(c =>
                        (c >= 0x3040 && c <= 0x30FF) ||
                        (c >= 0x4E00 && c <= 0x9FFF) ||
                        (c >= 0xAC00 && c <= 0xD7AF));

                    double areaFactor = isCjk ? 1.4 : 0.702;
                    double area = boxWidth * boxHeight;
                    double estSize = Math.Sqrt(area / (charCount * areaFactor));

                    double maxCap = Math.Max(9.5, boxHeight * 0.85);
                    return Math.Clamp(estSize, 8.5, Math.Min(32.0, maxCap));
                }
            }

            // Fallback based on box height (e.g. single line / short title)
            return Math.Clamp(boxHeight / 2.8, 9.5, 24.0);
        }

        public Bitmap GenerateInpaintedBitmap(Bitmap original, List<MangaTextBubble> bubbles, bool isMangaMode, float fontSizeOffset = 0f)
        {
            var result = new Bitmap(original.Width, original.Height, PixelFormat.Format32bppArgb);

            using (var g = Graphics.FromImage(result))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

                // Draw original base image
                g.DrawImage(original, 0, 0, original.Width, original.Height);

                foreach (var bubble in bubbles)
                {
                    if (string.IsNullOrWhiteSpace(bubble.TranslatedText)) continue;

                    var rect = bubble.GetPixelBounds(original.Width, original.Height);
                    int x = (int)rect.X;
                    int y = (int)rect.Y;
                    int w = (int)rect.Width;
                    int h = (int)rect.Height;

                    // Clamp
                    x = Math.Max(0, x);
                    y = Math.Max(0, y);
                    w = Math.Min(original.Width - x, Math.Max(20, w));
                    h = Math.Min(original.Height - y, Math.Max(15, h));

                    System.Drawing.Color gdiBg;
                    System.Drawing.Color gdiFg;

                    if (!isMangaMode)
                    {
                        // Google Lens Overlay: Sleek translucent dark pill with crisp white text
                        gdiBg = System.Drawing.Color.FromArgb(220, 14, 14, 24);
                        gdiFg = System.Drawing.Color.FromArgb(255, 255, 255, 255);

                        int radius = Math.Min(6, Math.Min(w, h) / 4);
                        using var path = CreateRoundedRectanglePath(new Rectangle(x, y, w, h), Math.Max(3, radius));
                        using var bgBrush = new SolidBrush(gdiBg);
                        using var borderPen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(50, 255, 255, 255), 1f);
                        g.FillPath(bgBrush, path);
                        g.DrawPath(borderPen, path);
                    }
                    else
                    {
                        // Manga speech bubble
                        // Ensure speech bubbles have authentic manga scanlation colors
                        bool isInverted = (bubble.TextColor.R > 200 && bubble.BackgroundColor.R < 100);
                        if (isInverted)
                        {
                            gdiBg = System.Drawing.Color.FromArgb(255, 10, 10, 15);
                            gdiFg = System.Drawing.Color.FromArgb(255, 255, 255, 255);
                        }
                        else
                        {
                            // Check for color comic tint
                            bool isColor = Math.Abs(bubble.BackgroundColor.R - bubble.BackgroundColor.G) > 20 ||
                                           Math.Abs(bubble.BackgroundColor.G - bubble.BackgroundColor.B) > 20;

                            if (isColor && bubble.BackgroundColor.R > 100)
                            {
                                gdiBg = System.Drawing.Color.FromArgb(255, bubble.BackgroundColor.R, bubble.BackgroundColor.G, bubble.BackgroundColor.B);
                            }
                            else
                            {
                                // Pristine white manga bubble interior
                                gdiBg = System.Drawing.Color.FromArgb(255, 255, 255, 255);
                            }
                            gdiFg = System.Drawing.Color.FromArgb(255, 15, 15, 20);
                        }

                        using var bgBrush = new SolidBrush(gdiBg);

                        // Inpaint cleanly:
                        // 1. Narration / Box / Caption: Inpaint inside the rectangular border with 3.5% inset
                        if (string.Equals(bubble.BubbleType, "narration", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(bubble.BubbleType, "box", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(bubble.BubbleType, "caption", StringComparison.OrdinalIgnoreCase))
                        {
                            int insetX = Math.Max(2, (int)(w * 0.035));
                            int insetY = Math.Max(2, (int)(h * 0.035));
                            g.FillRectangle(bgBrush, x + insetX, y + insetY, Math.Max(4, w - (insetX * 2)), Math.Max(4, h - (insetY * 2)));
                        }
                        // 2. Speech Bubble (oval / balloon):
                        // Inpaint cleanly with an inset ellipse! This erases old dialogue while preserving
                        // the artist's original bubble contour, tail, and surrounding character art 100% intact!
                        else
                        {
                            int insetX = Math.Max(3, (int)(w * 0.055));
                            int insetY = Math.Max(3, (int)(h * 0.055));
                            g.FillEllipse(bgBrush, x + insetX, y + insetY, Math.Max(6, w - (insetX * 2)), Math.Max(6, h - (insetY * 2)));
                        }
                        // CRITICAL: NEVER draw artificial borderPen in manga mode!
                        // The artist's original ink outline is already on the page!
                    }

                    // 2. Render Scaled & Centered Translated Text
                    using (var shadowBrush = new SolidBrush(System.Drawing.Color.FromArgb(170, 0, 0, 0)))
                    using (var textBrush = new SolidBrush(gdiFg))
                    {
                        // In an oval speech bubble, top and bottom are narrower than the middle
                        int padX = isMangaMode ? Math.Max(6, (int)(w * 0.12)) : Math.Max(5, (int)(w * 0.04));
                        int padY = isMangaMode ? Math.Max(5, (int)(h * 0.10)) : Math.Max(3, (int)(h * 0.04));

                        var textRect = new RectangleF(x + padX, y + padY, Math.Max(6, w - (padX * 2)), Math.Max(6, h - (padY * 2)));

                        if (textRect.Width > 8 && textRect.Height > 8)
                        {
                            using var font = FindBestFittingFont(g, bubble.TranslatedText, bubble.OriginalText, textRect, isMangaMode, fontSizeOffset);
                            using var stringFormat = new StringFormat(StringFormat.GenericTypographic)
                            {
                                Alignment = StringAlignment.Center,
                                LineAlignment = StringAlignment.Center,
                                Trimming = StringTrimming.Word
                            };

                            if (!isMangaMode && gdiFg.R > 200)
                            {
                                var shadowRect = new RectangleF(textRect.X + 1.2f, textRect.Y + 1.2f, textRect.Width, textRect.Height);
                                g.DrawString(bubble.TranslatedText, font, shadowBrush, shadowRect, stringFormat);
                            }
                            g.DrawString(bubble.TranslatedText, font, textBrush, textRect, stringFormat);
                        }
                    }
                }
            }

            return result;
        }

        private static Font FindBestFittingFont(
            Graphics g,
            string translatedText,
            string? originalText,
            RectangleF bounds,
            bool isComic,
            float fontSizeOffset = 0f)
        {
            bool isThai = translatedText.Any(c => c >= 0x0E00 && c <= 0x0E7F);
            string fontName = "Segoe UI";
            if (isThai)
            {
                fontName = "Leelawadee UI";
            }
            else if (isComic)
            {
                fontName = "Comic Sans MS";
            }

            FontFamily family;
            try
            {
                family = new FontFamily(fontName);
            }
            catch
            {
                try
                {
                    family = new FontFamily("Segoe UI");
                }
                catch
                {
                    family = FontFamily.GenericSansSerif;
                }
            }

            // Calculate target font size aligned with original text
            double estimatedOrig = EstimateOriginalFontSize(originalText, bounds.Width, bounds.Height);
            float targetSize = (float)Math.Clamp(estimatedOrig + fontSizeOffset, 8.0, 48.0);

            // In comic/manga mode, target filling the bubble legibly (like scanlations)
            float startSize = isComic
                ? Math.Max(targetSize, (float)Math.Min(bounds.Height * 0.30f, 32.0f))
                : (float)Math.Min(targetSize * 1.05f, targetSize + 1.0f);

            startSize = (float)Math.Clamp(startSize + fontSizeOffset, 9.0, 48.0);
            float minSize = 8.5f;

            using var testFormat = new StringFormat(StringFormat.GenericTypographic)
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.Word
            };

            for (float size = startSize; size >= minSize; size -= 0.5f)
            {
                var testFont = new Font(family, size, System.Drawing.FontStyle.Bold);
                var measured = g.MeasureString(translatedText, testFont, (int)bounds.Width, testFormat);
                if (measured.Height <= bounds.Height && measured.Width <= bounds.Width + 4)
                {
                    return testFont;
                }
                testFont.Dispose();
            }

            return new Font(family, minSize, System.Drawing.FontStyle.Bold);
        }

        private static GraphicsPath CreateRoundedRectanglePath(Rectangle rect, int radius)
        {
            var path = new GraphicsPath();
            int diameter = radius * 2;
            var arc = new Rectangle(rect.X, rect.Y, diameter, diameter);

            // Top-left
            path.AddArc(arc, 180, 90);
            // Top-right
            arc.X = rect.Right - diameter;
            path.AddArc(arc, 270, 90);
            // Bottom-right
            arc.Y = rect.Bottom - diameter;
            path.AddArc(arc, 0, 90);
            // Bottom-left
            arc.X = rect.Left;
            path.AddArc(arc, 90, 90);

            path.CloseFigure();
            return path;
        }

        public static BitmapSource BitmapToBitmapSource(Bitmap bitmap)
        {
            using var ms = new MemoryStream();
            bitmap.Save(ms, ImageFormat.Png);
            ms.Position = 0;

            var bitmapImage = new BitmapImage();
            bitmapImage.BeginInit();
            bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
            bitmapImage.StreamSource = ms;
            bitmapImage.EndInit();
            bitmapImage.Freeze();

            return bitmapImage;
        }

        public static BitmapSource CreateThumbnail(Bitmap original, int maxDimension = 140)
        {
            int w = original.Width;
            int h = original.Height;
            float ratio = Math.Min((float)maxDimension / w, (float)maxDimension / h);
            int tw = Math.Max(1, (int)(w * ratio));
            int th = Math.Max(1, (int)(h * ratio));

            using var thumb = new Bitmap(tw, th, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(thumb))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(original, 0, 0, tw, th);
            }

            return BitmapToBitmapSource(thumb);
        }

        public static Bitmap LoadAnyImageAsBitmap(string filePath)
        {
            // Tier 1: Try GDI+
            try
            {
                using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                return new Bitmap(stream);
            }
            catch
            {
                // Continue to Tier 2
            }

            // Tier 2: Try WPF WIC (Windows Imaging Component - natively supports WebP, HEIC, TIFF)
            try
            {
                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                if (decoder.Frames.Count > 0)
                {
                    var frame = decoder.Frames[0];
                    using var ms = new MemoryStream();
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(frame));
                    encoder.Save(ms);
                    ms.Position = 0;
                    return new Bitmap(ms);
                }
            }
            catch
            {
                // Continue to Tier 3
            }

            // Tier 3: Try WinRT Windows.Graphics.Imaging.BitmapDecoder
            try
            {
                byte[] fileBytes = File.ReadAllBytes(filePath);
                var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                using (var writer = new Windows.Storage.Streams.DataWriter(ras.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(fileBytes);
                    writer.StoreAsync().AsTask().GetAwaiter().GetResult();
                }

                var decoder = Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(ras).AsTask().GetAwaiter().GetResult();
                var pixelData = decoder.GetPixelDataAsync(
                    Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                    Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                    new Windows.Graphics.Imaging.BitmapTransform(),
                    Windows.Graphics.Imaging.ExifOrientationMode.RespectExifOrientation,
                    Windows.Graphics.Imaging.ColorManagementMode.ColorManageToSRgb
                ).AsTask().GetAwaiter().GetResult();

                byte[] pixels = pixelData.DetachPixelData();
                int width = (int)decoder.PixelWidth;
                int height = (int)decoder.PixelHeight;

                var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                var bmpData = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bmpData.Scan0, pixels.Length);
                bmp.UnlockBits(bmpData);
                return bmp;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Could not decode image format for {Path.GetFileName(filePath)}: {ex.Message}", ex);
            }
        }

        // ===================== PROVIDER API CALLS FOR LENS =====================
        private async Task<string> CallGeminiLensAsync(string baseUrl, string model, string apiKey, string prompt, string base64Image, CancellationToken ct)
        {
            string targetModel = !string.IsNullOrWhiteSpace(model) && !model.Contains("embedding") ? model : "gemini-2.0-flash";
            var requestUri = $"{baseUrl.TrimEnd('/')}/models/{targetModel}:generateContent?key={apiKey.Trim()}";

            var payload = new
            {
                contents = new object[]
                {
                    new
                    {
                        role = "user",
                        parts = new object[]
                        {
                            new { text = prompt },
                            new
                            {
                                inline_data = new
                                {
                                    mime_type = "image/jpeg",
                                    data = base64Image
                                }
                            }
                        }
                    }
                },
                generationConfig = new
                {
                    maxOutputTokens = 2500,
                    temperature = 0.0
                }
            };

            var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };

            var response = await _httpClient.SendAsync(request, ct);
            string responseBody = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"Gemini Lens API Error {(int)response.StatusCode}: {responseBody}");
            }

            using var doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.TryGetProperty("candidates", out var candidates) && candidates.GetArrayLength() > 0)
            {
                var candidate = candidates[0];
                if (candidate.TryGetProperty("content", out var content) &&
                    content.TryGetProperty("parts", out var parts))
                {
                    var sb = new StringBuilder();
                    foreach (var part in parts.EnumerateArray())
                    {
                        if (part.TryGetProperty("text", out var textElem))
                        {
                            sb.Append(textElem.GetString());
                        }
                    }
                    return sb.ToString();
                }
            }

            return "";
        }

        private async Task<string> CallOpenAiLensAsync(string baseUrl, string model, string apiKey, string prompt, string base64Image, CancellationToken ct)
        {
            var requestUri = $"{baseUrl.TrimEnd('/')}/chat/completions";
            string targetModel = !string.IsNullOrWhiteSpace(model) ? model : "gpt-4o-mini";

            var payload = new
            {
                model = targetModel,
                messages = new object[]
                {
                    new
                    {
                        role = "user",
                        content = new object[]
                        {
                            new { type = "text", text = prompt },
                            new
                            {
                                type = "image_url",
                                image_url = new
                                {
                                    url = $"data:image/jpeg;base64,{base64Image}"
                                }
                            }
                        }
                    }
                },
                max_tokens = 2500,
                temperature = 0.0
            };

            var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey.Trim());
            }

            var response = await _httpClient.SendAsync(request, ct);
            string responseBody = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"OpenAI Lens API Error {(int)response.StatusCode}: {responseBody}");
            }

            using var doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
            {
                var choice = choices[0];
                if (choice.TryGetProperty("message", out var message) &&
                    message.TryGetProperty("content", out var contentElem))
                {
                    return contentElem.GetString() ?? "";
                }
            }

            return "";
        }

        private async Task<string> CallClaudeLensAsync(string baseUrl, string model, string apiKey, string prompt, string base64Image, CancellationToken ct)
        {
            var requestUri = $"{baseUrl.TrimEnd('/')}/v1/messages";
            string targetModel = !string.IsNullOrWhiteSpace(model) ? model : "claude-3-5-haiku-20241022";

            var payload = new
            {
                model = targetModel,
                max_tokens = 2500,
                temperature = 0.0,
                messages = new object[]
                {
                    new
                    {
                        role = "user",
                        content = new object[]
                        {
                            new
                            {
                                type = "image",
                                source = new
                                {
                                    type = "base64",
                                    media_type = "image/jpeg",
                                    data = base64Image
                                }
                            },
                            new { type = "text", text = prompt }
                        }
                    }
                }
            };

            var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            request.Headers.Add("x-api-key", apiKey.Trim());
            request.Headers.Add("anthropic-version", "2023-06-01");

            var response = await _httpClient.SendAsync(request, ct);
            string responseBody = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"Claude Lens API Error {(int)response.StatusCode}: {responseBody}");
            }

            using var doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.TryGetProperty("content", out var contentArr) && contentArr.GetArrayLength() > 0)
            {
                var sb = new StringBuilder();
                foreach (var block in contentArr.EnumerateArray())
                {
                    if (block.TryGetProperty("text", out var textElem))
                    {
                        sb.Append(textElem.GetString());
                    }
                }
                return sb.ToString();
            }

            return "";
        }
    }
}
