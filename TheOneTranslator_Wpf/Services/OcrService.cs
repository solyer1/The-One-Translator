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

        public async Task<List<OcrTextSegment>> RecognizeSegmentsAsync(Bitmap image, string? preferredLanguageCode = null, bool clusterLines = true)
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

            List<OcrTextSegment> resultSegments = segments;
            if (clusterLines && segments.Count > 1)
            {
                resultSegments = ClusterSegments(segments);
            }

            if (image != null && resultSegments.Count > 0)
            {
                EnrichSegmentsWithBubbleColors(image, resultSegments);
            }

            return resultSegments;
        }

        /// <summary>
        /// Clusters adjacent text lines that belong to the same speech bubble or dialogue block into a single unified segment.
        /// Prevents fragmented lines, ensures complete coverage of bubble areas, and improves AI translation quality.
        /// </summary>
        public static List<OcrTextSegment> ClusterSegments(List<OcrTextSegment> rawLines)
        {
            if (rawLines == null || rawLines.Count <= 1)
            {
                return rawLines ?? new List<OcrTextSegment>();
            }

            int n = rawLines.Count;
            int[] parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;

            int Find(int i)
            {
                if (parent[i] == i) return i;
                return parent[i] = Find(parent[i]);
            }

            void Union(int i, int j)
            {
                int rootI = Find(i);
                int rootJ = Find(j);
                if (rootI != rootJ)
                {
                    parent[rootI] = rootJ;
                }
            }

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (ShouldCluster(rawLines[i], rawLines[j]))
                    {
                        Union(i, j);
                    }
                }
            }

            var groups = new Dictionary<int, List<OcrTextSegment>>();
            for (int i = 0; i < n; i++)
            {
                int root = Find(i);
                if (!groups.TryGetValue(root, out var list))
                {
                    list = new List<OcrTextSegment>();
                    groups[root] = list;
                }
                list.Add(rawLines[i]);
            }

            var clustered = new List<OcrTextSegment>();

            foreach (var group in groups.Values)
            {
                if (group.Count == 1)
                {
                    var single = group[0];
                    single.LineCount = 1;
                    clustered.Add(single);
                    continue;
                }

                // Check text flow direction
                double spanY = group.Max(l => l.Y + l.Height) - group.Min(l => l.Y);
                double spanX = group.Max(l => l.X + l.Width) - group.Min(l => l.X);
                double avgLineH = group.Average(l => l.Height);
                double avgLineW = group.Average(l => l.Width);

                bool isVerticalText = avgLineH > avgLineW * 2.0 && spanX > spanY;

                List<OcrTextSegment> sortedLines;
                if (isVerticalText)
                {
                    // Vertical Japanese/Chinese manga text: right to left
                    sortedLines = group.OrderByDescending(l => l.X).ThenBy(l => l.Y).ToList();
                }
                else
                {
                    // Standard horizontal text: top to bottom, then left to right
                    sortedLines = group.OrderBy(l => l.Y).ThenBy(l => l.X).ToList();
                }

                double minX = sortedLines.Min(l => l.X);
                double minY = sortedLines.Min(l => l.Y);
                double maxX = sortedLines.Max(l => l.X + l.Width);
                double maxY = sortedLines.Max(l => l.Y + l.Height);

                // Outward padding proportional to text size to ensure complete coverage of original dialogue
                double padX = Math.Max(6.0, (maxX - minX) * 0.08);
                double padY = Math.Max(6.0, (maxY - minY) * 0.08);
                double finalX = Math.Max(0, minX - padX);
                double finalY = Math.Max(0, minY - padY);
                double finalW = (maxX - minX) + (padX * 2);
                double finalH = (maxY - minY) + (padY * 2);

                string mergedText = string.Join(" ", sortedLines.Select(l => l.OriginalText.Trim()));
                mergedText = System.Text.RegularExpressions.Regex.Replace(mergedText, @"\s+", " ").Trim();

                clustered.Add(new OcrTextSegment(mergedText, finalX, finalY, finalW, finalH)
                {
                    LineCount = sortedLines.Count
                });
            }

            return clustered;
        }

        private static bool ShouldCluster(OcrTextSegment a, OcrTextSegment b)
        {
            var top = a.Y <= b.Y ? a : b;
            var bottom = a.Y <= b.Y ? b : a;

            double verticalGap = bottom.Y - (top.Y + top.Height);
            double avgHeight = (top.Height + bottom.Height) / 2.0;

            // In manga speech bubbles and visual novels, lines inside the same bubble have generous spacing.
            // Dynamically scale with line height to reliably cluster lines on high-res pages (no artificial 18px cap).
            double maxVerticalGap = Math.Max(avgHeight * 1.6, 38.0);

            if (verticalGap >= -12.0 && verticalGap <= maxVerticalGap)
            {
                double overlapX = Math.Min(top.X + top.Width, bottom.X + bottom.Width) - Math.Max(top.X, bottom.X);
                double minWidth = Math.Min(top.Width, bottom.Width);
                double maxWidth = Math.Max(top.Width, bottom.Width);

                double centerTopX = top.X + (top.Width / 2.0);
                double centerBottomX = bottom.X + (bottom.Width / 2.0);
                double centerDistX = Math.Abs(centerTopX - centerBottomX);

                // Manga speech bubbles have centered lines where top and bottom lines are narrower than middle lines
                bool hasSignificantOverlap = overlapX >= Math.Min(6.0, minWidth * 0.15);
                bool isCenteredBubble = centerDistX <= (maxWidth * 0.65) + 24.0;

                if (hasSignificantOverlap || isCenteredBubble)
                {
                    return true;
                }
            }

            // Same-line fragment merging (split words or phrases on the same horizontal row)
            var left = a.X <= b.X ? a : b;
            var right = a.X <= b.X ? b : a;
            double horizGap = right.X - (left.X + left.Width);
            double overlapY = Math.Min(left.Y + left.Height, right.Y + right.Height) - Math.Max(left.Y, right.Y);
            double minHeight = Math.Min(left.Height, right.Height);

            if (horizGap >= -8.0 && horizGap <= 32.0 && overlapY >= minHeight * 0.35)
            {
                return true;
            }

            // Vertical manga text flow (Tategaki columns)
            double colGap = right.X - (left.X + left.Width);
            double avgWidth = (left.Width + right.Width) / 2.0;
            double maxColGap = Math.Max(avgWidth * 1.6, 38.0);

            if (colGap >= -12.0 && colGap <= maxColGap)
            {
                double centerLeftY = left.Y + (left.Height / 2.0);
                double centerRightY = right.Y + (right.Height / 2.0);
                double centerDistY = Math.Abs(centerLeftY - centerRightY);
                double maxHeight = Math.Max(left.Height, right.Height);

                bool hasOverlapY = overlapY >= Math.Min(6.0, minHeight * 0.15);
                bool isCenteredCol = centerDistY <= (maxHeight * 0.65) + 24.0;

                if (hasOverlapY || isCenteredCol)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Analyzes the underlying pixels for each text segment to detect speech bubble paper color and luminance.
        /// Enables seamless inpainting where white bubbles render with pure paper color and dark scenes adapt automatically.
        /// </summary>
        public static void EnrichSegmentsWithBubbleColors(Bitmap image, List<OcrTextSegment> segments)
        {
            if (image == null || segments == null || segments.Count == 0) return;

            foreach (var seg in segments)
            {
                try
                {
                    int x = (int)Math.Max(0, seg.X);
                    int y = (int)Math.Max(0, seg.Y);
                    int w = (int)Math.Min(image.Width - x, Math.Max(10, seg.Width));
                    int h = (int)Math.Min(image.Height - y, Math.Max(10, seg.Height));

                    if (w <= 0 || h <= 0) continue;

                    // Sample perimeter pixels of the bounding box to evaluate the background paper tone
                    var samples = new List<System.Drawing.Color>();
                    int stepX = Math.Max(1, w / 8);
                    int stepY = Math.Max(1, h / 8);

                    for (int sx = x; sx < x + w; sx += stepX)
                    {
                        samples.Add(image.GetPixel(Math.Clamp(sx, 0, image.Width - 1), y));
                        samples.Add(image.GetPixel(Math.Clamp(sx, 0, image.Width - 1), Math.Clamp(y + h - 1, 0, image.Height - 1)));
                    }
                    for (int sy = y; sy < y + h; sy += stepY)
                    {
                        samples.Add(image.GetPixel(x, Math.Clamp(sy, 0, image.Height - 1)));
                        samples.Add(image.GetPixel(Math.Clamp(x + w - 1, 0, image.Width - 1), Math.Clamp(sy, 0, image.Height - 1)));
                    }

                    if (samples.Count == 0) continue;

                    var sorted = samples.OrderBy(c => (c.R * 299 + c.G * 587 + c.B * 114)).ToList();
                    int p75 = Math.Min(sorted.Count - 1, (int)(sorted.Count * 0.75));
                    var p75Color = sorted[p75];
                    double lum75 = (p75Color.R * 299 + p75Color.G * 587 + p75Color.B * 114) / 1000.0;

                    // Manga speech bubbles have white or light cream paper (lum75 > 165)
                    bool isLight = lum75 > 165;
                    seg.IsLightBackground = isLight;
                    seg.BackgroundLuminance = (byte)Math.Clamp((int)lum75, 0, 255);

                    if (isLight)
                    {
                        int startIdx = (int)(sorted.Count * 0.40);
                        long rSum = 0, gSum = 0, bSum = 0, cnt = 0;
                        for (int i = startIdx; i < sorted.Count; i++)
                        {
                            rSum += sorted[i].R;
                            gSum += sorted[i].G;
                            bSum += sorted[i].B;
                            cnt++;
                        }
                        byte avgR = cnt > 0 ? (byte)(rSum / cnt) : (byte)255;
                        byte avgG = cnt > 0 ? (byte)(gSum / cnt) : (byte)255;
                        byte avgB = cnt > 0 ? (byte)(bSum / cnt) : (byte)255;

                        // Ensure crisp clean white paper (avoid slight gray haze)
                        if (avgR > 215 && avgG > 215 && avgB > 215)
                        {
                            avgR = avgG = avgB = 255;
                        }

                        seg.SampledBgHex = string.Format("#{0:X2}{1:X2}{2:X2}", avgR, avgG, avgB);
                        seg.SampledFgHex = "#0F0F14";
                    }
                    else
                    {
                        seg.SampledBgHex = "#E6080814";
                        seg.SampledFgHex = "#FFFFFF";
                    }
                }
                catch { }
            }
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
