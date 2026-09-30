using System;
using System.Speech.Synthesis;
using System.Threading.Tasks;

namespace TheOneTranslator.Services
{
    public static class SpeechService
    {
        private static SpeechSynthesizer? _synthesizer;
        private static readonly object _lock = new();

        public static void SpeakTextAsync(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;

            Task.Run(() =>
            {
                bool spoken = false;
                try
                {
                    lock (_lock)
                    {
                        _synthesizer ??= new SpeechSynthesizer();
                        _synthesizer.SpeakAsyncCancelAll();
                        _synthesizer.SpeakAsync(text);
                        spoken = true;
                    }
                }
                catch { }

                if (!spoken)
                {
                    try
                    {
                        var voiceType = Type.GetTypeFromProgID("SAPI.SpVoice");
                        if (voiceType != null)
                        {
                            dynamic? voice = Activator.CreateInstance(voiceType);
                            if (voice != null)
                            {
                                // Flag 1 = SVSFlagsAsync (Speak asynchronously without blocking UI)
                                voice.Speak(text, 1);
                            }
                        }
                    }
                    catch { }
                }
            });
        }

        public static void StopSpeaking()
        {
            try
            {
                lock (_lock)
                {
                    _synthesizer?.SpeakAsyncCancelAll();
                }
            }
            catch { }
        }
    }
}
