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

        public AutoTranslateService(AiService aiService, OcrService ocrService, ConfigService configService)
        {
            _aiService = aiService;
            _ocrService = ocrService;
            _configService = configService;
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
                        // 1. Capture screen region
                        using var capturedBmp = ScreenCaptureService.CaptureRegion(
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
                        using var settledBmp = ScreenCaptureService.CaptureRegion(
                            MonitoredRegion.X,
                            MonitoredRegion.Y,
                            MonitoredRegion.Width,
                            MonitoredRegion.Height);

                        var activeBmp = settledBmp ?? capturedBmp;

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

                        // 3. Segment recognition with exact bounding boxes for Google Lens in-place translation
                        var segments = await _ocrService.RecognizeSegmentsAsync(activeBmp);

                        if (segments.Count > 0)
                        {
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
                        else if (_configService.Config.EnableAiVision)
                        {
                            // Fallback to 1-Step Direct Vision Translation if local OCR didn't catch text
                            StatusChanged?.Invoke("TRANSLATING...");
                            try
                            {
                                string translation = await _aiService.TranslateImageDirectAsync(
                                    activeBmp,
                                    TargetLanguage,
                                    CurrentProvider,
                                    CurrentModel,
                                    CurrentApiKey,
                                    ct);

                                if (!string.IsNullOrWhiteSpace(translation) && OcrService.IsTextLegible(translation))
                                {
                                    string norm = NormalizeText(translation);
                                    if (norm != NormalizeText(_lastTranslatedText))
                                    {
                                        _lastTranslatedText = translation;
                                        TranslationCompleted?.Invoke("[AI Vision]", translation);
                                    }
                                }
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception ex)
                            {
                                System.Diagnostics.Debug.WriteLine($"Auto-Translate Vision error: {ex.Message}");
                                ErrorOccurred?.Invoke(ex.Message);
                            }
                            finally
                            {
                                StatusChanged?.Invoke("MONITORING");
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

                using var capturedBmp = ScreenCaptureService.CaptureRegion(
                    MonitoredRegion.X,
                    MonitoredRegion.Y,
                    MonitoredRegion.Width,
                    MonitoredRegion.Height);

                if (capturedBmp == null)
                {
                    StatusChanged?.Invoke(IsPaused ? "PAUSED" : (IsRunning ? "MONITORING" : "STOPPED"));
                    return false;
                }

                if (_configService.Config.EnableAiVision)
                {
                    string translation = await _aiService.TranslateImageDirectAsync(
                        capturedBmp,
                        TargetLanguage,
                        CurrentProvider,
                        CurrentModel,
                        CurrentApiKey,
                        externalCt);

                    if (!string.IsNullOrWhiteSpace(translation) && OcrService.IsTextLegible(translation))
                    {
                        _lastTranslatedText = translation;
                        TranslationCompleted?.Invoke("[AI Vision]", translation);
                        return true;
                    }
                }
                else
                {
                    var segments = await _ocrService.RecognizeSegmentsAsync(capturedBmp);
                    if (segments.Count > 0)
                    {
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

        private bool HasVisualChanged(Bitmap bmp)
        {
            const int thumbW = 24;
            const int thumbH = 24;
            byte[] currentSamples = new byte[thumbW * thumbH];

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
                        currentSamples[y * thumbW + x] = (byte)((col.R * 30 + col.G * 59 + col.B * 11) / 100);
                    }
                }
            }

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
                if (delta > 8) diffCount++;
            }

            _lastFrameSamples = currentSamples;

            // If more than 3% of sampled pixels changed or average delta > 2
            double avgDelta = (double)totalDelta / currentSamples.Length;
            return diffCount > (currentSamples.Length * 0.03) || avgDelta > 2.0;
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
