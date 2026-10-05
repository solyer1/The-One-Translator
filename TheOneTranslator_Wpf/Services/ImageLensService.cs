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
            _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(300) };
        }

        public Task<List<MangaTextBubble>> TranslateImageAsync(
            Bitmap image,
            string targetLang,
            bool isMangaMode,
            string providerName,
            string model,
            string apiKey,
            CancellationToken ct = default)
            => TranslateImageAsync(image, targetLang, isMangaMode, providerName, model, apiKey, null, ct);

        public async Task<List<MangaTextBubble>> TranslateImageAsync(
            Bitmap image,
            string targetLang,
            bool isMangaMode,
            string providerName,
            string model,
            string apiKey,
            string? promptName,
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

            string customRules = _aiService.GetCustomPromptGuidelines(promptName, targetLang);
            string glossarySection = _aiService.BuildGlossaryPromptSection();

            string promptText;
            if (isMangaMode)
            {
                var sbManga = new StringBuilder();
                sbManga.AppendLine("You are an expert manga, manhwa, and comic translator.");
                sbManga.AppendLine("1. Identify all dialogue text, speech bubbles, thought clouds, and captions in this comic page.");
                sbManga.AppendLine("2. Read panels in traditional manga order: Top-to-Bottom, Right-to-Left (tategaki vertical text).");
                sbManga.AppendLine($"3. Translate each text region into {targetLang}. Preserve emotional tone, character personality, and comic voice.");
                if (!string.IsNullOrWhiteSpace(customRules))
                {
                    sbManga.AppendLine();
                    sbManga.AppendLine("[CUSTOM TRANSLATION INSTRUCTIONS & STYLE GUIDELINES]");
                    sbManga.AppendLine(customRules);
                    sbManga.AppendLine("[END CUSTOM INSTRUCTIONS]");
                    sbManga.AppendLine();
                }
                if (!string.IsNullOrEmpty(glossarySection))
                {
                    sbManga.AppendLine(glossarySection);
                    sbManga.AppendLine();
                }
                sbManga.AppendLine("4. In \"original\", transcribe the exact original text.");
                sbManga.AppendLine("5. In \"translated\", format line breaks with \\n so the dialogue fits naturally in the exact same text region.");
                sbManga.AppendLine("6. Set \"type\" to: \"speech\" (dialogue), \"narration\" (square caption boxes), \"thought\" (cloud bubbles), or \"sfx\" (sound effects).");
                sbManga.AppendLine("7. \"box\": [ymin, xmin, ymax, xmax] MUST PRECISELY ENCLOSE THE ORIGINAL TEXT LINES (from the top of the first word to the bottom of the last word, from the leftmost character to the rightmost character) so the original text can be painted over with the background color and replaced with the translation on the exact coordinates.");
                sbManga.AppendLine("8. Return ONLY a valid JSON array of objects. Do NOT include markdown code fences, notes, or explanations:");
                sbManga.AppendLine("[");
                sbManga.AppendLine("  {");
                sbManga.AppendLine("    \"original\": \"raw text\",");
                sbManga.AppendLine("    \"translated\": \"line1\\nline2\",");
                sbManga.AppendLine("    \"box\": [ymin, xmin, ymax, xmax],");
                sbManga.AppendLine("    \"type\": \"speech\"");
                sbManga.AppendLine("  }");
                sbManga.AppendLine("]");
                sbManga.AppendLine("Note: [ymin, xmin, ymax, xmax] are normalized coordinates from 0.0 to 1.0 bounding the text.");
                promptText = sbManga.ToString();
            }
            else
            {
                var sbLens = new StringBuilder();
                sbLens.AppendLine("You are an advanced visual text translator (similar to Google Lens).");
                sbLens.AppendLine("1. Locate all text regions, signs, labels, captions, and dialogue in this image.");
                sbLens.AppendLine($"2. Translate each region accurately into {targetLang}.");
                if (!string.IsNullOrWhiteSpace(customRules))
                {
                    sbLens.AppendLine();
                    sbLens.AppendLine("[CUSTOM TRANSLATION INSTRUCTIONS & STYLE GUIDELINES]");
                    sbLens.AppendLine(customRules);
                    sbLens.AppendLine("[END CUSTOM INSTRUCTIONS]");
                    sbLens.AppendLine();
                }
                if (!string.IsNullOrEmpty(glossarySection))
                {
                    sbLens.AppendLine(glossarySection);
                    sbLens.AppendLine();
                }
                sbLens.AppendLine("3. In \"original\", preserve original line breaks with \\n exactly as the text is printed on the page so typography and font sizing can be accurately aligned.");
                sbLens.AppendLine("4. Return ONLY a valid JSON array of objects. Do NOT include markdown code fences or conversational text:");
                sbLens.AppendLine("[");
                sbLens.AppendLine("  {");
                sbLens.AppendLine("    \"original\": \"raw text\",");
                sbLens.AppendLine("    \"translated\": \"translated text\",");
                sbLens.AppendLine("    \"box\": [ymin, xmin, ymax, xmax],");
                sbLens.AppendLine("    \"type\": \"text\"");
                sbLens.AppendLine("  }");
                sbLens.AppendLine("]");
                sbLens.AppendLine("Note: [ymin, xmin, ymax, xmax] are normalized coordinates from 0.0 to 1.0.");
                promptText = sbLens.ToString();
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
            foreach (var bubble in bubbles)
            {
                if (!string.IsNullOrWhiteSpace(bubble.TranslatedText))
                {
                    bubble.TranslatedText = _aiService.ApplyGlossaryPostCorrection(bubble.TranslatedText, targetLang);
                }
            }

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
                        promptName: promptName,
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
                            OriginalNormalizedBounds = normRect,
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
                            OriginalNormalizedBounds = new Rect(x, y, w, h),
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
            if (bubble.HasCustomColors) return;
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

                // Sample interior pixels with inset to avoid touching dark speech balloon borders or exterior artwork
                int insetX = Math.Max(2, Math.Min(8, w / 6));
                int insetY = Math.Max(2, Math.Min(8, h / 6));
                int sx1 = x1 + insetX;
                int sy1 = y1 + insetY;
                int sw = Math.Max(2, w - (insetX * 2));
                int sh = Math.Max(2, h - (insetY * 2));

                var samples = new List<System.Drawing.Color>();
                int gridX = Math.Max(3, Math.Min(12, sw / 6));
                int gridY = Math.Max(3, Math.Min(10, sh / 6));

                for (int gx = 0; gx <= gridX; gx++)
                {
                    for (int gy = 0; gy <= gridY; gy++)
                    {
                        int px = Math.Clamp(sx1 + (int)(gx * (sw - 1) / (float)gridX), 0, image.Width - 1);
                        int py = Math.Clamp(sy1 + (int)(gy * (sh - 1) / (float)gridY), 0, image.Height - 1);
                        samples.Add(image.GetPixel(px, py));
                    }
                }

                if (samples.Count > 0)
                {
                    // Sort samples by luminance
                    var sorted = samples.OrderBy(c => (c.R * 299 + c.G * 587 + c.B * 114) / 1000.0).ToList();

                    int p50Idx = sorted.Count / 2;
                    int p75Idx = (int)(sorted.Count * 0.75);
                    double p50Lum = (sorted[p50Idx].R * 299 + sorted[p50Idx].G * 587 + sorted[p50Idx].B * 114) / 1000.0;
                    double p75Lum = (sorted[p75Idx].R * 299 + sorted[p75Idx].G * 587 + sorted[p75Idx].B * 114) / 1000.0;

                    // In manga speech bubbles, the background takes up 75%+ of the area.
                    // If p50Lum > 120 or p75Lum > 160, it's overwhelmingly a light/white speech bubble.
                    bool isLightBg = p50Lum > 120 || (isMangaMode && p75Lum > 150);

                    if (isLightBg)
                    {
                        // Background cluster: average the brighter 40th to 90th percentile to avoid dark text pixels
                        int startIdx = (int)(sorted.Count * 0.40);
                        int endIdx = Math.Min(sorted.Count - 1, (int)(sorted.Count * 0.90));
                        long rSum = 0, gSum = 0, bSum = 0, count = 0;
                        for (int i = startIdx; i <= endIdx; i++)
                        {
                            rSum += sorted[i].R;
                            gSum += sorted[i].G;
                            bSum += sorted[i].B;
                            count++;
                        }

                        byte avgR = count > 0 ? (byte)(rSum / count) : (byte)255;
                        byte avgG = count > 0 ? (byte)(gSum / count) : (byte)255;
                        byte avgB = count > 0 ? (byte)(bSum / count) : (byte)255;

                        // Check for near-white manga paper
                        if (avgR >= 200 && avgG >= 200 && avgB >= 200 &&
                            Math.Abs(avgR - avgG) < 20 && Math.Abs(avgG - avgB) < 20)
                        {
                            bubble.BackgroundColor = System.Windows.Media.Color.FromRgb(255, 255, 255);
                            bubble.TextColor = System.Windows.Media.Color.FromRgb(15, 15, 20);
                        }
                        else
                        {
                            bubble.BackgroundColor = System.Windows.Media.Color.FromRgb(avgR, avgG, avgB);
                            bubble.TextColor = System.Windows.Media.Color.FromRgb(15, 15, 20);
                        }
                    }
                    else
                    {
                        // True dark background (e.g. black demon bubble or dark subtitle bar)
                        // Average the lower 10th to 50th percentile to avoid white text characters
                        int startIdx = Math.Max(0, (int)(sorted.Count * 0.10));
                        int endIdx = sorted.Count / 2;
                        long rSum = 0, gSum = 0, bSum = 0, count = 0;
                        for (int i = startIdx; i <= endIdx; i++)
                        {
                            rSum += sorted[i].R;
                            gSum += sorted[i].G;
                            bSum += sorted[i].B;
                            count++;
                        }

                        byte avgR = count > 0 ? (byte)(rSum / count) : (byte)15;
                        byte avgG = count > 0 ? (byte)(gSum / count) : (byte)15;
                        byte avgB = count > 0 ? (byte)(bSum / count) : (byte)20;

                        bubble.BackgroundColor = System.Windows.Media.Color.FromRgb(avgR, avgG, avgB);
                        bubble.TextColor = System.Windows.Media.Color.FromRgb(255, 255, 255);
                    }
                    return;
                }

                // Fallback
                bubble.BackgroundColor = System.Windows.Media.Color.FromRgb(255, 255, 255);
                bubble.TextColor = System.Windows.Media.Color.FromRgb(15, 15, 20);
            }
            catch
            {
                bubble.BackgroundColor = System.Windows.Media.Color.FromRgb(255, 255, 255);
                bubble.TextColor = System.Windows.Media.Color.FromRgb(15, 15, 20);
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
                    w = Math.Min(original.Width - x, Math.Max(15, w));
                    h = Math.Min(original.Height - y, Math.Max(12, h));

                    // 1. Paint the background to erase original text and seamlessly blend into the image
                    // If BackgroundColor is Transparent (A == 0), skip background fill to leave raw artwork underneath!
                    bool isTransparentBg = bubble.BackgroundColor.A == 0;
                    var gdiFg = System.Drawing.Color.FromArgb(255, bubble.TextColor.R, bubble.TextColor.G, bubble.TextColor.B);

                    if (!isTransparentBg)
                    {
                        var gdiBg = System.Drawing.Color.FromArgb(255, bubble.BackgroundColor.R, bubble.BackgroundColor.G, bubble.BackgroundColor.B);
                        int pad = 3;
                        int px = Math.Max(0, x - pad);
                        int py = Math.Max(0, y - pad);
                        int pw = Math.Min(original.Width - px, w + (pad * 2));
                        int ph = Math.Min(original.Height - py, h + (pad * 2));

                        int radius = Math.Min(8, Math.Min(pw, ph) / 4);
                        using (var path = CreateRoundedRectanglePath(new Rectangle(px, py, pw, ph), radius))
                        using (var bgBrush = new SolidBrush(gdiBg))
                        {
                            g.FillPath(bgBrush, path);
                        }
                    }

                    // 2. Replace the translated text ON THE EXACT COORDINATES where the dialogue is
                    using (var shadowBrush = new SolidBrush(System.Drawing.Color.FromArgb(180, 0, 0, 0)))
                    using (var textBrush = new SolidBrush(gdiFg))
                    {
                        var textRect = new RectangleF(x, y, w, h);

                        if (textRect.Width > 8 && textRect.Height > 8)
                        {
                            float bubbleOffset = fontSizeOffset + bubble.CustomFontSizeOffset;
                            using var font = FindBestFittingFont(g, bubble.TranslatedText, bubble.OriginalText, textRect, isMangaMode, bubbleOffset);
                            using var stringFormat = new StringFormat(StringFormat.GenericTypographic)
                            {
                                Alignment = StringAlignment.Center,
                                LineAlignment = StringAlignment.Center,
                                Trimming = StringTrimming.Word
                            };

                            if (isTransparentBg)
                            {
                                // Floating dialogue without background box: draw high-contrast outline for legibility over artwork
                                var outlineColor = (gdiFg.R + gdiFg.G + gdiFg.B) / 3 > 128
                                    ? System.Drawing.Color.FromArgb(240, 10, 10, 20)
                                    : System.Drawing.Color.FromArgb(240, 255, 255, 255);

                                using var outlineBrush = new SolidBrush(outlineColor);
                                float strokeW = Math.Max(1.5f, font.Size * 0.10f);
                                for (float dx = -strokeW; dx <= strokeW; dx += strokeW)
                                {
                                    for (float dy = -strokeW; dy <= strokeW; dy += strokeW)
                                    {
                                        if (dx != 0 || dy != 0)
                                        {
                                            var oRect = new RectangleF(textRect.X + dx, textRect.Y + dy, textRect.Width, textRect.Height);
                                            g.DrawString(bubble.TranslatedText, font, outlineBrush, oRect, stringFormat);
                                        }
                                    }
                                }
                                g.DrawString(bubble.TranslatedText, font, textBrush, textRect, stringFormat);
                            }
                            else
                            {
                                // If text is white/light on dark background, add subtle drop shadow for crisp readability
                                if (gdiFg.R > 200 && gdiFg.G > 200 && gdiFg.B > 200)
                                {
                                    var shadowRect = new RectangleF(textRect.X + 1.2f, textRect.Y + 1.2f, textRect.Width, textRect.Height);
                                    g.DrawString(bubble.TranslatedText, font, shadowBrush, shadowRect, stringFormat);
                                }
                                g.DrawString(bubble.TranslatedText, font, textBrush, textRect, stringFormat);
                            }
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
            // Tier 1: Try GDI+ with decoupled bitmap copy
            try
            {
                byte[] fileBytes = File.ReadAllBytes(filePath);
                using var ms = new MemoryStream(fileBytes);
                using var temp = new Bitmap(ms);
                var copy = new Bitmap(temp.Width, temp.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(copy))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(temp, 0, 0, temp.Width, temp.Height);
                }
                return copy;
            }
            catch
            {
                // Continue to Tier 2
            }

            // Tier 2: Try WPF WIC (Windows Imaging Component - natively supports WebP, HEIC, TIFF, JPEG, PNG)
            try
            {
                byte[] fileBytes = File.ReadAllBytes(filePath);
                using var fs = new MemoryStream(fileBytes);
                var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                if (decoder.Frames.Count > 0)
                {
                    var frame = decoder.Frames[0];
                    using var ms = new MemoryStream();
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(frame));
                    encoder.Save(ms);
                    ms.Position = 0;
                    using var temp = new Bitmap(ms);
                    var copy = new Bitmap(temp.Width, temp.Height, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(copy))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(temp, 0, 0, temp.Width, temp.Height);
                    }
                    return copy;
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
            string targetModel = !string.IsNullOrWhiteSpace(model) && !model.Contains("embedding") && model != "gemini-2.0-flash" ? model : "gemini-2.5-flash";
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
                        if (part.TryGetProperty("thought", out var thElem) && thElem.ValueKind == JsonValueKind.True)
                        {
                            continue;
                        }

                        if (part.TryGetProperty("text", out var textElem))
                        {
                            string? piece = textElem.GetString();
                            if (!string.IsNullOrEmpty(piece))
                            {
                                sb.Append(piece);
                            }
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
                    if (block.TryGetProperty("type", out var typeElem) && typeElem.GetString() == "text" &&
                        block.TryGetProperty("text", out var textElem))
                    {
                        string? piece = textElem.GetString();
                        if (!string.IsNullOrEmpty(piece))
                        {
                            sb.Append(piece);
                        }
                    }
                }
                return sb.ToString();
            }

            return "";
        }
    }
}
