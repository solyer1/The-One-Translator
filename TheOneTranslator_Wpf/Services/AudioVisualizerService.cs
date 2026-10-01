using System;
using System.Diagnostics;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

#pragma warning disable CS0618

namespace TheOneTranslator.Services
{
    /// <summary>
    /// Captures real-time desktop audio output via WASAPI loopback,
    /// providing peak volume, 36-band frequency spectrum, and waveform data
    /// for the Sound Wave visualizer theme.
    /// </summary>
    public class AudioVisualizerService : IDisposable
    {
        private static AudioVisualizerService? _instance;
        public static AudioVisualizerService Instance => _instance ??= new AudioVisualizerService();

        private WasapiLoopbackCapture? _capture;
        private MMDevice? _device;
        private MMDeviceEnumerator? _enumerator;
        private readonly object _lock = new();

        public const int BandCount = 36;
        public const int WaveformSamples = 128;
        private const int FftSize = 512;

        // Circular PCM buffer
        private readonly float[] _pcmBuffer = new float[FftSize * 2];
        private int _pcmWritePos = 0;

        // FFT buffers
        private readonly float[] _fftReal = new float[FftSize];
        private readonly float[] _fftImag = new float[FftSize];
        private readonly float[] _window = new float[FftSize];

        // Public output buffers
        private readonly float[] _frequencyBands = new float[BandCount];
        private readonly float[] _targetBands = new float[BandCount];
        private readonly float[] _waveform = new float[WaveformSamples];

        private float _currentPeak = 0f;
        private float _smoothPeak = 0f;
        private float _bassIntensity = 0f;
        private float _midIntensity = 0f;
        private float _highIntensity = 0f;
        private float _audioActivity = 0f; // 0.0 = silent/idle, 1.0 = fully active
        private long _lastAudioTimeMs = 0;
        private bool _isCapturing = false;
        private bool _isDisposed = false;

        public float SmoothPeak => _smoothPeak;
        public float BassIntensity => _bassIntensity;
        public float MidIntensity => _midIntensity;
        public float HighIntensity => _highIntensity;
        public float AudioActivity => _audioActivity;
        public bool IsCapturing => _isCapturing;

        public AudioVisualizerService()
        {
            // Precompute Hann window for FFT
            for (int i = 0; i < FftSize; i++)
            {
                _window[i] = (float)(0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (FftSize - 1))));
            }
        }

        /// <summary>
        /// Starts capturing desktop audio loopback. Safe to call multiple times.
        /// </summary>
        public void Start()
        {
            lock (_lock)
            {
                if (_isCapturing || _isDisposed) return;

                try
                {
                    _enumerator ??= new MMDeviceEnumerator();
                    _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    if (_device == null) return;

                    _capture = new WasapiLoopbackCapture(_device);
                    _capture.DataAvailable += OnAudioDataAvailable;
                    _capture.RecordingStopped += OnRecordingStopped;
                    _capture.StartRecording();
                    _isCapturing = true;
                    _lastAudioTimeMs = Stopwatch.GetTimestamp();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[AudioVisualizerService] Start failed: {ex.Message}");
                    _isCapturing = false;
                }
            }
        }

        /// <summary>
        /// Stops capturing to save 100% CPU when not viewing the Sound Wave theme.
        /// </summary>
        public void Stop()
        {
            lock (_lock)
            {
                if (!_isCapturing) return;

                try
                {
                    if (_capture != null)
                    {
                        _capture.DataAvailable -= OnAudioDataAvailable;
                        _capture.RecordingStopped -= OnRecordingStopped;
                        _capture.StopRecording();
                        _capture.Dispose();
                        _capture = null;
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[AudioVisualizerService] Stop error: {ex.Message}");
                }
                finally
                {
                    _isCapturing = false;
                    _currentPeak = 0f;
                    _smoothPeak = 0f;
                    _audioActivity = 0f;
                }
            }
        }

        private void OnRecordingStopped(object? sender, StoppedEventArgs e)
        {
            lock (_lock)
            {
                _isCapturing = false;
                _capture?.Dispose();
                _capture = null;
            }
        }

        private void OnAudioDataAvailable(object? sender, WaveInEventArgs e)
        {
            if (e.BytesRecorded <= 0 || _capture == null) return;

            try
            {
                var waveFormat = _capture.WaveFormat;
                int channels = waveFormat.Channels;
                int bytesPerSample = waveFormat.BitsPerSample / 8;
                bool isFloat = waveFormat.Encoding == WaveFormatEncoding.IeeeFloat;

                if (channels <= 0 || bytesPerSample <= 0) return;

                int sampleCount = e.BytesRecorded / (bytesPerSample * channels);
                if (sampleCount <= 0) return;

                float maxPeakInBatch = 0f;

                lock (_lock)
                {
                    for (int i = 0; i < sampleCount; i++)
                    {
                        int byteOffset = i * bytesPerSample * channels;
                        float monoSample = 0f;

                        if (isFloat && bytesPerSample == 4)
                        {
                            // Average stereo channels to mono
                            for (int c = 0; c < channels; c++)
                            {
                                int cOffset = byteOffset + (c * 4);
                                if (cOffset + 4 <= e.BytesRecorded)
                                {
                                    monoSample += BitConverter.ToSingle(e.Buffer, cOffset);
                                }
                            }
                            monoSample /= channels;
                        }
                        else if (bytesPerSample == 2) // 16-bit PCM
                        {
                            for (int c = 0; c < channels; c++)
                            {
                                int cOffset = byteOffset + (c * 2);
                                if (cOffset + 2 <= e.BytesRecorded)
                                {
                                    monoSample += BitConverter.ToInt16(e.Buffer, cOffset) / 32768.0f;
                                }
                            }
                            monoSample /= channels;
                        }

                        // Clamp sample to valid range
                        monoSample = Math.Clamp(monoSample, -1.0f, 1.0f);
                        float abs = Math.Abs(monoSample);
                        if (abs > maxPeakInBatch) maxPeakInBatch = abs;

                        // Store in circular PCM buffer
                        _pcmBuffer[_pcmWritePos] = monoSample;
                        _pcmWritePos = (_pcmWritePos + 1) % _pcmBuffer.Length;
                    }

                    _currentPeak = maxPeakInBatch;

                    // If audio is present, record timestamp
                    if (maxPeakInBatch > 0.002f)
                    {
                        _lastAudioTimeMs = Stopwatch.GetTimestamp();
                    }

                    // Perform real-time FFT on the latest FftSize samples
                    ComputeFftAndBands();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AudioVisualizerService] DataAvailable error: {ex.Message}");
            }
        }

        private void ComputeFftAndBands()
        {
            // Copy latest FftSize samples from circular buffer with Hann window
            int startPos = (_pcmWritePos - FftSize + _pcmBuffer.Length) % _pcmBuffer.Length;
            for (int i = 0; i < FftSize; i++)
            {
                int idx = (startPos + i) % _pcmBuffer.Length;
                _fftReal[i] = _pcmBuffer[idx] * _window[i];
                _fftImag[i] = 0f;
            }

            // Radix-2 Cooley-Tukey FFT
            RunFft(_fftReal, _fftImag, FftSize);

            // Compute magnitude spectrum for first FftSize/2 bins (Nyquist)
            int half = FftSize / 2;
            Span<float> magnitudes = stackalloc float[half];
            for (int i = 0; i < half; i++)
            {
                float r = _fftReal[i];
                float im = _fftImag[i];
                magnitudes[i] = (float)Math.Sqrt(r * r + im * im) / (FftSize / 4f);
            }

            // Map into 36 logarithmic equalizer bands
            // Frequency range ~ 20 Hz to 16,000 Hz
            double minFreq = 20.0;
            double maxFreq = 16000.0;
            double sampleRate = _capture != null ? _capture.WaveFormat.SampleRate : 48000;
            double binResolution = sampleRate / FftSize;

            float bassSum = 0f;
            float midSum = 0f;
            float highSum = 0f;

            for (int band = 0; band < BandCount; band++)
            {
                // Logarithmic frequency bounds for this band
                double fLow = minFreq * Math.Pow(maxFreq / minFreq, (double)band / BandCount);
                double fHigh = minFreq * Math.Pow(maxFreq / minFreq, (double)(band + 1) / BandCount);

                int binStart = Math.Clamp((int)(fLow / binResolution), 1, half - 1);
                int binEnd = Math.Clamp((int)Math.Ceiling(fHigh / binResolution), binStart + 1, half);

                float bandMax = 0f;
                float bandSum = 0f;
                int count = 0;

                for (int b = binStart; b < binEnd; b++)
                {
                    float mag = magnitudes[b];
                    if (mag > bandMax) bandMax = mag;
                    bandSum += mag;
                    count++;
                }

                float avg = count > 0 ? bandSum / count : bandMax;
                // Combine peak and average with logarithmic boost for higher frequencies
                float freqBoost = 1.0f + (float)(band * 0.08); // High frequencies naturally have smaller physical amplitude
                float val = (bandMax * 0.7f + avg * 0.3f) * freqBoost * 2.8f;
                _targetBands[band] = Math.Clamp(val, 0.0f, 1.0f);

                if (band < 8) bassSum += _targetBands[band];
                else if (band < 24) midSum += _targetBands[band];
                else highSum += _targetBands[band];
            }

            _bassIntensity = Math.Clamp(bassSum / 8.0f * 1.5f, 0f, 1.5f);
            _midIntensity = Math.Clamp(midSum / 16.0f * 1.6f, 0f, 1.5f);
            _highIntensity = Math.Clamp(highSum / 12.0f * 1.8f, 0f, 1.5f);
        }

        private static void RunFft(float[] real, float[] imag, int n)
        {
            // Bit-reversal permutation
            int j = 0;
            for (int i = 0; i < n - 1; i++)
            {
                if (i < j)
                {
                    float tr = real[i]; real[i] = real[j]; real[j] = tr;
                    float ti = imag[i]; imag[i] = imag[j]; imag[j] = ti;
                }
                int k = n >> 1;
                while (k <= j)
                {
                    j -= k;
                    k >>= 1;
                }
                j += k;
            }

            // Danielson-Lanczos algorithm
            for (int len = 2; len <= n; len <<= 1)
            {
                double angle = -2.0 * Math.PI / len;
                float wstepR = (float)Math.Cos(angle);
                float wstepI = (float)Math.Sin(angle);

                for (int i = 0; i < n; i += len)
                {
                    float wR = 1.0f;
                    float wI = 0.0f;
                    int halfLen = len >> 1;

                    for (int m = 0; m < halfLen; m++)
                    {
                        int u = i + m;
                        int v = u + halfLen;

                        float tr = wR * real[v] - wI * imag[v];
                        float ti = wR * imag[v] + wI * real[v];

                        real[v] = real[u] - tr;
                        imag[v] = imag[u] - ti;
                        real[u] += tr;
                        imag[u] += ti;

                        float nextWR = wR * wstepR - wI * wstepI;
                        wI = wR * wstepI + wI * wstepR;
                        wR = nextWR;
                    }
                }
            }
        }

        /// <summary>
        /// Called on each 60 FPS animation tick to retrieve smoothed bands, waveform, and peak.
        /// Zero allocations during render.
        /// </summary>
        public void UpdateAndGetVisualization(
            Span<float> outBands,
            Span<float> outWaveform,
            out float outSmoothPeak,
            out float outAudioActivity,
            out float outBass,
            out float outMid)
        {
            lock (_lock)
            {
                // Fallback check: check hardware master peak if loopback stream is paused
                float hwPeak = 0f;
                if (_device != null)
                {
                    try
                    {
                        hwPeak = _device.AudioMeterInformation.MasterPeakValue;
                    }
                    catch { }
                }

                float effectivePeak = Math.Max(_currentPeak, hwPeak);

                // Smooth peak: fast attack (0.75), smooth musical decay (0.08)
                if (effectivePeak > _smoothPeak)
                {
                    _smoothPeak = _smoothPeak * 0.25f + effectivePeak * 0.75f;
                }
                else
                {
                    _smoothPeak = _smoothPeak * 0.92f + effectivePeak * 0.08f;
                }

                // Check if audio has been playing recently
                double elapsedSecSinceAudio = (Stopwatch.GetTimestamp() - _lastAudioTimeMs) / (double)Stopwatch.Frequency;
                bool isPlaying = (_smoothPeak > 0.003f || hwPeak > 0.003f) && elapsedSecSinceAudio < 0.6;

                // Audio activity blend factor (0.0 = fully idle, 1.0 = fully active)
                if (isPlaying)
                {
                    _audioActivity = Math.Min(1.0f, _audioActivity + 0.15f);
                }
                else
                {
                    _audioActivity = Math.Max(0.0f, _audioActivity - 0.04f);
                }

                // Smooth frequency bands (attack fast, decay with gravity)
                for (int i = 0; i < BandCount; i++)
                {
                    float target = isPlaying ? _targetBands[i] : 0f;
                    if (target > _frequencyBands[i])
                    {
                        _frequencyBands[i] = _frequencyBands[i] * 0.2f + target * 0.8f;
                    }
                    else
                    {
                        _frequencyBands[i] = _frequencyBands[i] * 0.86f + target * 0.14f;
                    }

                    if (i < outBands.Length)
                    {
                        outBands[i] = _frequencyBands[i];
                    }
                }

                // Extract latest Waveform samples from circular buffer
                int step = FftSize / WaveformSamples;
                int startPos = (_pcmWritePos - FftSize + _pcmBuffer.Length) % _pcmBuffer.Length;
                for (int i = 0; i < WaveformSamples; i++)
                {
                    int idx = (startPos + (i * step)) % _pcmBuffer.Length;
                    float s = isPlaying ? _pcmBuffer[idx] : 0f;
                    _waveform[i] = _waveform[i] * 0.4f + s * 0.6f;

                    if (i < outWaveform.Length)
                    {
                        outWaveform[i] = _waveform[i];
                    }
                }

                outSmoothPeak = _smoothPeak;
                outAudioActivity = _audioActivity;
                outBass = _bassIntensity;
                outMid = _midIntensity;

                // Decay instant peak
                _currentPeak *= 0.85f;
            }
        }

        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;
            Stop();
            _device?.Dispose();
            _enumerator?.Dispose();
        }
    }
}
