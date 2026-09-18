using System;
using System.Threading.Tasks;

namespace TheOneTranslator.Services
{
    public static class SpeechService
    {
        public static void SpeakTextAsync(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;

            Task.Run(() =>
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
            });
        }
    }
}
