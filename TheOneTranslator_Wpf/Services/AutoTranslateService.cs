using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Threading;
using System.Threading.Tasks;
using TheOneTranslator.Models;

namespace TheOneTranslator.Services
{
    public class AutoTranslateService
    {
        private readonly AiService _aiService;
        private readonly OcrService _ocrService;
        private readonly ConfigService _configService;
        private readonly ImageLensService? _imageLensService;

        private CancellationTokenSource? _cts;
        private Task? _loopTask;

        private byte[]? _lastFrameSamples;
        private string _lastRecognizedText = "";
        private string _lastTranslatedText = "";
        private readonly SemaphoreSlim _processLock = new(1, 1);

        public Rectangle MonitoredRegion { get; private set; }
        public bool IsRunning => _loopTask != null && !_loopTask.IsCompleted;
        public bool IsPaused { get; set; }

        public string CurrentProvider { get; set; } = "Mistral";
        public string CurrentModel { get; set; } = "";
        public string CurrentApiKey { get; set; } = "";
        public string TargetLanguage { get; set; } = "English";
        public double IntervalSeconds { get; set; } = 2.0;

        public event Action<string>? StatusChanged;
        public event Action<string>? TextDetected;
        public event Action<string, string>? TranslationCompleted;
        public event Action<List<OcrTextSegment>>? SegmentsUpdated;
        public event Action<string>? ErrorOccurred;
        public event Action? Stopped;
        public bool IsLensMode { get; set; } = true;
        public double LastCapturedLuminance { get; private set; } = 255.0;

        public AutoTranslateService(AiService aiService, OcrService ocrService, ConfigService configService, ImageLensService? imageLensService = null)
        {
            _aiService = aiService;
            _ocrService = ocrService;
            _configService = configService;
            _imageLensService = imageLensService;
        }

        /// <summary>
        /// Optional delegate to safely capture the region while excluding overlay windows.
        /// </summary>
        public Func<int, int, int, int, Bitmap?>? CustomCaptureRegionHandler { get; set; }

        public Bitmap? CaptureRegion(int x, int y, int width, int height)
        {
            if (width <= 8 || height <= 8) return null;
            if (CustomCaptureRegionHandler != null)
            {
                return CustomCaptureRegionHandler(x, y, width, height);
            }
            return ScreenCaptureService.CaptureRegion(x, y, width, height);
        }

        public Bitmap? CaptureCurrentRegion()
        {
            if (MonitoredRegion.Width <= 8 || MonitoredRegion.Height <= 8) return null;
            try
            {
                return CaptureRegion(
                    MonitoredRegion.X,
                    MonitoredRegion.Y,
                    MonitoredRegion.Width,
                    MonitoredRegion.Height);
            }
            catch
            {
                return null;
            }
        }

        public void Start(Rectangle region, string providerName, string model, string apiKey, string targetLang, double intervalSeconds)
        {
            Stop();

            MonitoredRegion = region;
            CurrentProvider = providerName;
            CurrentModel = model;
            CurrentApiKey = apiKey;
            TargetLanguage = targetLang;
            IntervalSeconds = Math.Max(0.5, intervalSeconds);
            IsPaused = false;
            _lastFrameSamples = null;
            _lastRecognizedText = "";
            _lastTranslatedText = "";

            _cts = new CancellationTokenSource();
            _loopTask = Task.Run(() => MonitoringLoopAsync(_cts.Token));
            StatusChanged?.Invoke("MONITORING");
        }

        public void UpdateRegion(Rectangle newRegion)
        {
            MonitoredRegion = newRegion;
            _lastFrameSamples = null;
            _lastRecognizedText = "";
        }

        public void Stop()
        {
            if (_cts != null && !_cts.IsCancellationRequested)
            {
                _cts.Cancel();
            }

            _cts?.Dispose();
            _cts = null;
            _loopTask = null;
            _lastFrameSamples = null;
            _lastRecognizedText = "";

            Stopped?.Invoke();
            StatusChanged?.Invoke("STOPPED");
        }

        private async Task MonitoringLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    int delayMs = (int)(IntervalSeconds * 1000);
                    await Task.Delay(delayMs, ct);

                    if (IsPaused || MonitoredRegion.Width <= 8 || MonitoredRegion.Height <= 8)
                    {
                        continue;
                    }

                    if (!await _processLock.WaitAsync(0, ct))
                    {
                        continue;
                    }

                    try
                    {
                        // 1. Capture screen region (safely excluding overlay)
                        using var capturedBmp = CaptureRegion(
                            MonitoredRegion.X,
                            MonitoredRegion.Y,
                            MonitoredRegion.Width,
                            MonitoredRegion.Height);

                        if (capturedBmp == null) continue;

                        // 2. Pixel Change Detection (Fast thumbnail comparison to skip unchanged frames)
                        if (!HasVisualChanged(capturedBmp))
                        {
                            // Visually identical to last frame -> skip OCR entirely
                            continue;
                        }

                        // Settle debounce for RPG/VN typewriter animation:
                        // If dialogue is animating letter-by-letter, wait 220ms and recapture to ensure the full sentence is drawn.
                        await Task.Delay(220, ct);
                        using var settledBmp = CaptureRegion(
                            MonitoredRegion.X,
                            MonitoredRegion.Y,
                            MonitoredRegion.Width,
                            MonitoredRegion.Height);

                        var activeBmp = settledBmp ?? capturedBmp;

                        // Lock visual baseline to the clean settled frame currently being translated
                        _lastFrameSamples = ComputeThumbnailSamples(activeBmp);

                        // Measure background luminance for Auto Smart Inpaint (light manga page vs dark game HUD)
                        try
                        {
                            long lumSum = 0;
                            int sampleCount = 0;
                            int stepX = Math.Max(1, activeBmp.Width / 12);
                            int stepY = Math.Max(1, activeBmp.Height / 12);
                            for (int lx = 0; lx < activeBmp.Width; lx += stepX)
                            {
                                for (int ly = 0; ly < activeBmp.Height; ly += stepY)
                                {
                                    var c = activeBmp.GetPixel(lx, ly);
                                    lumSum += (long)(c.R * 299 + c.G * 587 + c.B * 114);
                                    sampleCount++;
                                }
                            }
                            LastCapturedLuminance = sampleCount > 0 ? (lumSum / (sampleCount * 1000.0)) : 255.0;
                        }
                        catch { }

                        if (_configService.Config.EnableAiVision && _imageLensService != null)
                        {
                            // === MANGA STUDIO VISION PIPELINE ===
                            // Uses Multimodal Vision AI (Gemini / Claude / OpenAI Vision) to understand comic panels,
                            // speech bubbles, thought clouds, and typography visually with traditional manga reading order!
                            StatusChanged?.Invoke("TRANSLATING (MANGA VISION)...");
                            try
                            {
                                var bubbles = await _imageLensService.TranslateImageAsync(
                                    activeBmp,
                                    TargetLanguage,
                                    isMangaMode: true,
                                    CurrentProvider,
                                    CurrentModel,
                                    CurrentApiKey,
                                    ct);

                                if (bubbles != null && bubbles.Count > 0)
                                {
                                    double imgW = activeBmp.Width;
                                    double imgH = activeBmp.Height;
                                    var visionSegments = new List<OcrTextSegment>();

                                    foreach (var b in bubbles)
                                    {
                                        if (string.IsNullOrWhiteSpace(b.TranslatedText)) continue;

                                        double bx = b.NormalizedBounds.X * imgW;
                                        double by = b.NormalizedBounds.Y * imgH;
                                        double bw = Math.Max(16, b.NormalizedBounds.Width * imgW);
                                        double bh = Math.Max(16, b.NormalizedBounds.Height * imgH);

                                        bool isLight = (b.BackgroundColor.R * 299 + b.BackgroundColor.G * 587 + b.BackgroundColor.B * 114) / 1000.0 > 150;
                                        string bgHex = string.Format("#{0:X2}{1:X2}{2:X2}", b.BackgroundColor.R, b.BackgroundColor.G, b.BackgroundColor.B);
                                        string fgHex = string.Format("#{0:X2}{1:X2}{2:X2}", b.TextColor.R, b.TextColor.G, b.TextColor.B);

                                        var seg = new OcrTextSegment(b.OriginalText, bx, by, bw, bh)
                                        {
                                            TranslatedText = b.TranslatedText,
                                            IsLightBackground = isLight,
                                            SampledBgHex = bgHex,
                                            SampledFgHex = fgHex,
                                            LineCount = Math.Max(1, b.TranslatedText.Split('\n').Length)
                                        };
                                        visionSegments.Add(seg);
                                    }

                                    string combinedOriginal = string.Join("\n", bubbles.Select(b => b.OriginalText));
                                    string combinedTranslation = string.Join("\n", bubbles.Select(b => b.TranslatedText));

                                    string normalized = NormalizeText(combinedOriginal);
                                    string prevNormalized = NormalizeText(_lastRecognizedText);
                                    if (!string.IsNullOrEmpty(normalized) && normalized == prevNormalized)
                                    {
                                        continue;
                                    }

                                    // Guard: Skip if recognized text is our own previous translation
                                    if (!string.IsNullOrEmpty(_lastTranslatedText))
                                    {
                                        string normTrans = NormalizeText(_lastTranslatedText);
                                        if (!string.IsNullOrEmpty(normTrans) && (normalized.Contains(normTrans) || normTrans.Contains(normalized)))
                                        {
                                            continue;
                                        }
                                    }

                                    _lastRecognizedText = combinedOriginal;
                                    _lastTranslatedText = combinedTranslation;

                                    TranslationCompleted?.Invoke(combinedOriginal, combinedTranslation);
                                    SegmentsUpdated?.Invoke(visionSegments);
                                }
                                else
                                {
                                    // New scene/page has no speech bubbles. Cleanly clear previous bubbles.
                                    _lastRecognizedText = "";
                                    _lastTranslatedText = "";
                                    TranslationCompleted?.Invoke("", "");
                                    SegmentsUpdated?.Invoke(new List<OcrTextSegment>());
                                }
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception ex)
                            {
                                System.Diagnostics.Debug.WriteLine($"Auto-Translate Manga Vision error: {ex.Message}");
                                ErrorOccurred?.Invoke(ex.Message);
                            }
                            finally
                            {
                                StatusChanged?.Invoke("MONITORING");
                            }
                        }
                        else
                        {
                            // 3. Fast Segment recognition with exact bounding boxes for Google Lens in-place translation
                            var segments = await _ocrService.RecognizeSegmentsAsync(activeBmp);

                            if (segments.Count > 0)
                            {
                                // Guard: Filter out any segment whose text matches or is part of our previous translation
                                if (!string.IsNullOrEmpty(_lastTranslatedText))
                                {
                                    string normTrans = NormalizeText(_lastTranslatedText);
                                    segments = segments.Where(s =>
                                    {
                                        string sNorm = NormalizeText(s.OriginalText);
                                        return !string.IsNullOrEmpty(sNorm) && !normTrans.Contains(sNorm) && !sNorm.Contains(normTrans);
                                    }).ToList();

                                    if (segments.Count == 0)
                                    {
                                        continue;
                                    }
                                }

                                string combinedText = string.Join(" ", segments.Select(s => s.OriginalText));
                                string normalized = NormalizeText(combinedText);
                                string prevNormalized = NormalizeText(_lastRecognizedText);

                                if (normalized == prevNormalized)
                                {
                                    continue;
                                }

                                _lastRecognizedText = combinedText;
                                TextDetected?.Invoke(combinedText);
                                StatusChanged?.Invoke("TRANSLATING...");

                                var translatedSegments = await _aiService.TranslateSegmentsAsync(
                                    segments,
                                    TargetLanguage,
                                    CurrentProvider,
                                    CurrentModel,
                                    CurrentApiKey,
                                    cancellationToken: ct);

                                string joinedTranslation = string.Join("\n", translatedSegments.Select(s => s.TranslatedText));
                                _lastTranslatedText = joinedTranslation;

                                TranslationCompleted?.Invoke(combinedText, joinedTranslation);
                                SegmentsUpdated?.Invoke(translatedSegments);
                                StatusChanged?.Invoke("MONITORING");
                            }
                            else
                            {
                                // Cleanly clear old speech bubbles when no text exists on this page
                                _lastRecognizedText = "";
                                _lastTranslatedText = "";
                                TranslationCompleted?.Invoke("", "");
                                SegmentsUpdated?.Invoke(new List<OcrTextSegment>());
                            }
                        }
                    }
                    finally
                    {
                        _processLock.Release();
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    ErrorOccurred?.Invoke(ex.Message);
                    StatusChanged?.Invoke("MONITORING");
                }
            }
        }

        public async Task<bool> TriggerManualCheckAsync(CancellationToken externalCt = default)
        {
            if (MonitoredRegion.Width <= 8 || MonitoredRegion.Height <= 8)
                return false;

            if (!await _processLock.WaitAsync(200, externalCt))
            {
                // Another translation is already active
                return false;
            }

            try
            {
                StatusChanged?.Invoke("TRANSLATING...");

                using var capturedBmp = CaptureRegion(
                    MonitoredRegion.X,
                    MonitoredRegion.Y,
                    MonitoredRegion.Width,
                    MonitoredRegion.Height);

                if (capturedBmp == null)
                {
                    StatusChanged?.Invoke(IsPaused ? "PAUSED" : (IsRunning ? "MONITORING" : "STOPPED"));
                    return false;
                }

                if (_configService.Config.EnableAiVision && _imageLensService != null)
                {
                    StatusChanged?.Invoke("TRANSLATING (MANGA VISION)...");
                    var bubbles = await _imageLensService.TranslateImageAsync(
                        capturedBmp,
                        TargetLanguage,
                        isMangaMode: true,
                        CurrentProvider,
                        CurrentModel,
                        CurrentApiKey,
                        externalCt);

                    if (bubbles != null && bubbles.Count > 0)
                    {
                        double imgW = capturedBmp.Width;
                        double imgH = capturedBmp.Height;
                        var visionSegments = new List<OcrTextSegment>();

                        foreach (var b in bubbles)
                        {
                            if (string.IsNullOrWhiteSpace(b.TranslatedText)) continue;

                            double bx = b.NormalizedBounds.X * imgW;
                            double by = b.NormalizedBounds.Y * imgH;
                            double bw = Math.Max(16, b.NormalizedBounds.Width * imgW);
                            double bh = Math.Max(16, b.NormalizedBounds.Height * imgH);

                            bool isLight = (b.BackgroundColor.R * 299 + b.BackgroundColor.G * 587 + b.BackgroundColor.B * 114) / 1000.0 > 150;
                            string bgHex = string.Format("#{0:X2}{1:X2}{2:X2}", b.BackgroundColor.R, b.BackgroundColor.G, b.BackgroundColor.B);
                            string fgHex = string.Format("#{0:X2}{1:X2}{2:X2}", b.TextColor.R, b.TextColor.G, b.TextColor.B);

                            var seg = new OcrTextSegment(b.OriginalText, bx, by, bw, bh)
                            {
                                TranslatedText = b.TranslatedText,
                                IsLightBackground = isLight,
                                SampledBgHex = bgHex,
                                SampledFgHex = fgHex,
                                LineCount = Math.Max(1, b.TranslatedText.Split('\n').Length)
                            };
                            visionSegments.Add(seg);
                        }

                        string combinedOriginal = string.Join("\n", bubbles.Select(b => b.OriginalText));
                        string combinedTranslation = string.Join("\n", bubbles.Select(b => b.TranslatedText));

                        if (!string.IsNullOrEmpty(_lastTranslatedText))
                        {
                            string normOrig = NormalizeText(combinedOriginal);
                            string normTrans = NormalizeText(_lastTranslatedText);
                            if (!string.IsNullOrEmpty(normTrans) && (normOrig.Contains(normTrans) || normTrans.Contains(normOrig)))
                            {
                                return false;
                            }
                        }

                        _lastRecognizedText = combinedOriginal;
                        _lastTranslatedText = combinedTranslation;

                        TranslationCompleted?.Invoke(combinedOriginal, combinedTranslation);
                        SegmentsUpdated?.Invoke(visionSegments);
                        StatusChanged?.Invoke(IsPaused ? "PAUSED" : (IsRunning ? "MONITORING" : "READY"));
                        return true;
                    }
                }
                else if (_configService.Config.EnableAiVision)
                {
                    string recognizedText = await _aiService.RecognizeTextFromImageAsync(
                        capturedBmp,
                        CurrentProvider,
                        CurrentModel,
                        CurrentApiKey,
                        externalCt);

                    if (!string.IsNullOrWhiteSpace(recognizedText) && OcrService.IsTextLegible(recognizedText))
                    {
                        string translation = await _aiService.TranslateTextAsync(
                            recognizedText,
                            TargetLanguage,
                            CurrentProvider,
                            CurrentModel,
                            CurrentApiKey,
                            onChunk: null,
                            cancellationToken: externalCt);

                        if (!string.IsNullOrWhiteSpace(translation))
                        {
                            _lastRecognizedText = recognizedText;
                            _lastTranslatedText = translation;
                            TranslationCompleted?.Invoke(recognizedText, translation);
                            return true;
                        }
                    }
                }
                else
                {
                    var segments = await _ocrService.RecognizeSegmentsAsync(capturedBmp);
                    if (segments.Count > 0)
                    {
                        // Filter out segments that are part of the previous translation
                        if (!string.IsNullOrEmpty(_lastTranslatedText))
                        {
                            string normTrans = NormalizeText(_lastTranslatedText);
                            segments = segments.Where(s =>
                            {
                                string sNorm = NormalizeText(s.OriginalText);
                                return !string.IsNullOrEmpty(sNorm) && !normTrans.Contains(sNorm) && !sNorm.Contains(normTrans);
                            }).ToList();

                            if (segments.Count == 0) return false;
                        }

                        string combinedText = string.Join("\n", segments.Select(s => s.OriginalText));
                        _lastRecognizedText = combinedText;
                        TextDetected?.Invoke(combinedText);

                        var translatedSegments = await _aiService.TranslateSegmentsAsync(
                            segments,
                            TargetLanguage,
                            CurrentProvider,
                            CurrentModel,
                            CurrentApiKey,
                            cancellationToken: externalCt);

                        string joinedTranslation = string.Join("\n", translatedSegments.Select(s => s.TranslatedText));
                        _lastTranslatedText = joinedTranslation;

                        TranslationCompleted?.Invoke(combinedText, joinedTranslation);
                        SegmentsUpdated?.Invoke(translatedSegments);
                        return true;
                    }
                    else
                    {
                        string recognizedText = await _ocrService.RecognizeTextAsync(capturedBmp);
                        if (!string.IsNullOrWhiteSpace(recognizedText) && OcrService.IsTextLegible(recognizedText))
                        {
                            _lastRecognizedText = recognizedText;
                            TextDetected?.Invoke(recognizedText);

                            string translation = await _aiService.TranslateTextAsync(
                                recognizedText,
                                TargetLanguage,
                                CurrentProvider,
                                CurrentModel,
                                CurrentApiKey,
                                cancellationToken: externalCt);

                            if (!string.IsNullOrWhiteSpace(translation))
                            {
                                _lastTranslatedText = translation;
                                TranslationCompleted?.Invoke(recognizedText, translation);
                                return true;
                            }
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"AutoTranslate Manual Check error: {ex.Message}");
                ErrorOccurred?.Invoke(ex.Message);
            }
            finally
            {
                _processLock.Release();
                StatusChanged?.Invoke(IsPaused ? "PAUSED" : (IsRunning ? "MONITORING" : "STOPPED"));
            }

            return false;
        }

        private byte[] ComputeThumbnailSamples(Bitmap bmp)
        {
            const int thumbW = 24;
            const int thumbH = 24;
            byte[] samples = new byte[thumbW * thumbH];

            using (var thumb = new Bitmap(thumbW, thumbH, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(thumb))
            {
                g.InterpolationMode = InterpolationMode.Low;
                g.DrawImage(bmp, 0, 0, thumbW, thumbH);

                for (int y = 0; y < thumbH; y++)
                {
                    for (int x = 0; x < thumbW; x++)
                    {
                        var col = thumb.GetPixel(x, y);
                        // Convert to grayscale intensity
                        samples[y * thumbW + x] = (byte)((col.R * 30 + col.G * 59 + col.B * 11) / 100);
                    }
                }
            }
            return samples;
        }

        private bool HasVisualChanged(Bitmap bmp)
        {
            byte[] currentSamples = ComputeThumbnailSamples(bmp);

            if (_lastFrameSamples == null || _lastFrameSamples.Length != currentSamples.Length)
            {
                _lastFrameSamples = currentSamples;
                return true;
            }

            int diffCount = 0;
            int totalDelta = 0;
            for (int i = 0; i < currentSamples.Length; i++)
            {
                int delta = Math.Abs(currentSamples[i] - _lastFrameSamples[i]);
                totalDelta += delta;
                if (delta > 10) diffCount++;
            }

            // Require at least 4.5% of pixels to differ significantly or average intensity shift > 3.0
            double avgDelta = (double)totalDelta / currentSamples.Length;
            bool changed = diffCount > (currentSamples.Length * 0.045) || avgDelta > 3.0;
            if (changed)
            {
                _lastFrameSamples = currentSamples;
            }
            return changed;
        }

        private static string NormalizeText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            var chars = text.ToCharArray();
            var sb = new System.Text.StringBuilder();
            bool prevSpace = false;
            foreach (char c in chars)
            {
                if (char.IsWhiteSpace(c))
                {
                    if (!prevSpace)
                    {
                        sb.Append(' ');
                        prevSpace = true;
                    }
                }
                else
                {
                    sb.Append(char.ToLowerInvariant(c));
                    prevSpace = false;
                }
            }
            return sb.ToString().Trim();
        }
    }
}
