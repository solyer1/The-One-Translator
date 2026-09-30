using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using TheOneTranslator.Models;

namespace TheOneTranslator.Services
{
    public class ConfigService
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public string ConfigPath { get; private set; } = "";
        public string SessionsPath { get; private set; } = "";

        public AppConfig Config { get; private set; } = new();
        public SessionsData SessionsData { get; private set; } = new();

        public ConfigService()
        {
            // Look for config.json in current directory or traversing upwards to root project dir
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string? searchDir = exeDir;
            while (searchDir != null)
            {
                string candidate = Path.Combine(searchDir, "config.json");
                if (File.Exists(candidate))
                {
                    ConfigPath = candidate;
                    SessionsPath = Path.Combine(searchDir, "sessions.json");
                    break;
                }
                searchDir = Directory.GetParent(searchDir)?.FullName;
            }

            if (string.IsNullOrEmpty(ConfigPath))
            {
                ConfigPath = Path.Combine(exeDir, "config.json");
                SessionsPath = Path.Combine(exeDir, "sessions.json");
            }

            LoadConfig();
            LoadSessions();
        }

        public void LoadConfig()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    string json = File.ReadAllText(ConfigPath);
                    var loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                    if (loaded != null)
                    {
                        Config = loaded;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading config: {ex.Message}");
            }

            EnsureDefaults();
        }

        private void EnsureDefaults()
        {
            // Built-in Providers
            EnsureProvider("Mistral", "openai_compat", "https://api.mistral.ai/v1", "mistral-large-latest",
                new[] { "mistral-large-latest", "mistral-small-latest", "open-mistral-7b" });

            EnsureProvider("OpenAI", "openai_compat", "https://api.openai.com/v1", "gpt-4o-mini",
                new[] { "gpt-4o", "gpt-4o-mini", "gpt-3.5-turbo" });

            EnsureProvider("DeepSeek", "openai_compat", "https://api.deepseek.com/v1", "deepseek-chat",
                new[] { "deepseek-chat", "deepseek-reasoner" });

            EnsureProvider("Claude", "claude", "https://api.anthropic.com", "claude-3-5-haiku-20241022",
                new[] { "claude-3-5-haiku-20241022", "claude-3-5-sonnet-20241022", "claude-3-opus-20240229" });

            EnsureProvider("Gemini", "gemini", "https://generativelanguage.googleapis.com/v1beta", "gemini-2.5-flash",
                new[] { "gemini-2.5-flash", "gemini-1.5-flash", "gemini-2.5-flash-lite", "gemini-1.5-pro" });

            EnsureProvider("Groq", "openai_compat", "https://api.groq.com/openai/v1", "llama-3.3-70b-versatile",
                new[] { "llama-3.3-70b-versatile", "llama-3.1-8b-instant", "mixtral-8x7b-32768" });

            EnsureProvider("OpenRouter", "openai_compat", "https://openrouter.ai/api/v1", "deepseek/deepseek-chat",
                new[] { "deepseek/deepseek-chat", "anthropic/claude-3.5-sonnet", "openai/gpt-4o", "google/gemini-2.0-flash-exp:free" });

            EnsureProvider("Ollama (Local)", "openai_compat", "http://localhost:11434/v1", "llama3",
                new[] { "llama3", "mistral", "qwen2.5", "phi3" });

            EnsureProvider("LM Studio (Local)", "openai_compat", "http://localhost:1234/v1", "local-model",
                new[] { "local-model", "qwen2.5-7b-instruct", "llama-3.2-3b-instruct" });

            EnsureProvider("Together AI", "openai_compat", "https://api.together.xyz/v1", "meta-llama/Llama-3.3-70B-Instruct-Turbo",
                new[] { "meta-llama/Llama-3.3-70B-Instruct-Turbo", "deepseek-ai/DeepSeek-V3", "mistralai/Mixtral-8x7B-Instruct-v0.1" });

            EnsureProvider("Free (No API Key)", "free_web", "", "web-default",
                new[] { "instant-web" });

            EnsureProvider("xAI (Grok)", "openai_compat", "https://api.x.ai/v1", "grok-2-latest",
                new[] { "grok-2-latest", "grok-2-vision-latest", "grok-beta" });

            // Default Prompts
            if (Config.CustomPrompts.Count == 0)
            {
                Config.CustomPrompts["Default Translation"] =
                    "Detect the language of the following text and translate it to {target_lang}. Return only the translated text, no explanations or preamble:\n{text}";
                Config.CustomPrompts["Detailed Explanation"] =
                    "Detect the language of this text and translate it to {target_lang}. After the translation, add a brief explanation of cultural context, nuances, or important terms. Format: [Translation]\n---\n[Explanation]\n{text}";
                Config.CustomPrompts["Casual/Natural"] =
                    "Translate the following text to {target_lang} in a natural, casual conversational tone as if spoken between friends. Avoid formal or stiff phrasing:\n{text}";
                Config.CustomPrompts["Formal/Business"] =
                    "Translate the following text to {target_lang} in a formal, professional business tone:\n{text}";
            }

            // Default Glossaries
            if (Config.Glossaries == null)
            {
                Config.Glossaries = new Dictionary<string, Dictionary<string, string>>();
            }
            if (Config.Glossaries.Count == 0)
            {
                Config.Glossaries["Limbus Company"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    { "N Corp.", "N คอร์ป" },
                    { "N Corp", "N คอร์ป" },
                    { "Meursault", "แมร์โซ" },
                    { "Dante", "ดันเต้" },
                    { "Faust", "เฟาสต์" },
                    { "Don Quixote", "ดอน กิโฆเต้" },
                    { "Ryōshū", "เรียวชู" },
                    { "Ryoshu", "เรียวชู" },
                    { "Hong Lu", "หงหลู่" },
                    { "Heathcliff", "ฮีธคลิฟฟ์" },
                    { "Ishmael", "อิชมาเอล" },
                    { "Rodion", "โรดอน" },
                    { "Sinclair", "ซินแคลร์" },
                    { "Outis", "อูทิส" },
                    { "Gregor", "เกรเกอร์" },
                    { "Vergilius", "เวอร์จิลัส" },
                    { "Charon", "คารอน" },
                    { "E.G.O", "อีโก้" },
                    { "EGO", "อีโก้" },
                    { "Distortion", "การบิดเบี้ยว" },
                    { "Abnormality", "ความผิดปกติ" },
                    { "Abnormalities", "ความผิดปกติ" },
                    { "Identity", "อัตลักษณ์" },
                    { "Identities", "อัตลักษณ์" },
                    { "Golden Bough", "กิ่งไม้ทองคำ" },
                    { "Taboo Hunter", "นักล่าข้อห้าม" },
                    { "Mirror Dungeon", "ดันเจี้ยนกระจก" },
                    { "Sin Resonance", "การสั่นพ้องของบาป" },
                    { "Limbus Company", "ลิมบัส คอมพานี" }
                };

                Config.Glossaries["Anime & Visual Novel"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    { "Senpai", "รุ่นพี่" },
                    { "Kouhai", "รุ่นน้อง" },
                    { "Sensei", "อาจารย์" },
                    { "Tsundere", "ซึนเดเระ" },
                    { "Yandere", "ยันเดเระ" },
                    { "Onee-san", "พี่สาว" },
                    { "Onii-san", "พี่ชาย" }
                };
            }

            // Default Languages
            if (Config.CustomLanguages.Count == 0)
            {
                var defaults = new Dictionary<string, string>
                {
                    { "English", "en" }, { "Thai", "th" }, { "Japanese", "ja" }, { "Korean", "ko" },
                    { "Chinese Simplified", "zh-Hans" }, { "Chinese Traditional", "zh-Hant" },
                    { "French", "fr" }, { "German", "de" }, { "Spanish", "es" }, { "Russian", "ru" },
                    { "Hebrew", "he" }, { "Arabic", "ar" }, { "Vietnamese", "vi" }, { "Indonesian", "id" },
                    { "Portuguese", "pt" }, { "Italian", "it" }, { "Dutch", "nl" }, { "Polish", "pl" },
                    { "Turkish", "tr" }, { "Hindi", "hi" }
                };
                foreach (var kvp in defaults)
                {
                    Config.CustomLanguages[kvp.Key] = kvp.Value;
                }
            }
        }

        public Dictionary<string, string> GetAllLanguages()
        {
            var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "English", "en" }, { "Thai", "th" }, { "Japanese", "ja" }, { "Korean", "ko" },
                { "Chinese Simplified", "zh-Hans" }, { "Chinese Traditional", "zh-Hant" },
                { "French", "fr" }, { "German", "de" }, { "Spanish", "es" }, { "Russian", "ru" },
                { "Hebrew", "he" }, { "Arabic", "ar" }, { "Vietnamese", "vi" }, { "Indonesian", "id" },
                { "Portuguese", "pt" }, { "Italian", "it" }, { "Dutch", "nl" }, { "Polish", "pl" },
                { "Turkish", "tr" }, { "Hindi", "hi" }
            };

            foreach (var kvp in Config.CustomLanguages)
            {
                all[kvp.Key] = kvp.Value;
            }

            return all;
        }

        private void EnsureProvider(string name, string type, string baseUrl, string defaultModel, string[] models)
        {
            if (!Config.Providers.ContainsKey(name))
            {
                Config.Providers[name] = new ProviderSettings
                {
                    ApiKey = "",
                    SelectedModel = defaultModel
                };
            }
            if (!Config.ProviderModels.ContainsKey(name) || Config.ProviderModels[name].Count == 0)
            {
                Config.ProviderModels[name] = new List<string>(models);
            }
            if (string.IsNullOrEmpty(Config.Providers[name].SelectedModel))
            {
                Config.Providers[name].SelectedModel = defaultModel;
            }

            // Auto-upgrade deprecated Gemini models in existing user configs
            if (name == "Gemini" && Config.Providers.TryGetValue("Gemini", out var geminiProv))
            {
                if (geminiProv.SelectedModel == "gemini-2.0-flash" || string.IsNullOrWhiteSpace(geminiProv.SelectedModel))
                {
                    geminiProv.SelectedModel = "gemini-2.5-flash";
                }
                if (Config.ProviderModels.TryGetValue("Gemini", out var geminiModels))
                {
                    geminiModels.Remove("gemini-2.0-flash");
                    if (!geminiModels.Contains("gemini-2.5-flash")) geminiModels.Insert(0, "gemini-2.5-flash");
                    if (!geminiModels.Contains("gemini-1.5-flash")) geminiModels.Add("gemini-1.5-flash");
                }
            }
        }

        public void SaveConfig()
        {
            try
            {
                string json = JsonSerializer.Serialize(Config, JsonOptions);
                File.WriteAllText(ConfigPath, json);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error saving config: {ex.Message}");
            }
        }

        public void LoadSessions()
        {
            try
            {
                if (File.Exists(SessionsPath))
                {
                    string json = File.ReadAllText(SessionsPath);
                    var loaded = JsonSerializer.Deserialize<SessionsData>(json, JsonOptions);
                    if (loaded != null)
                    {
                        SessionsData = loaded;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading sessions: {ex.Message}");
            }

            if (!SessionsData.Sessions.ContainsKey("Default"))
            {
                SessionsData.Sessions["Default"] = new List<ChatMessage>();
            }
            if (string.IsNullOrEmpty(SessionsData.CurrentSession) || !SessionsData.Sessions.ContainsKey(SessionsData.CurrentSession))
            {
                SessionsData.CurrentSession = "Default";
            }
        }

        public void SaveSessions()
        {
            try
            {
                string json = JsonSerializer.Serialize(SessionsData, JsonOptions);
                File.WriteAllText(SessionsPath, json);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error saving sessions: {ex.Message}");
            }
        }
    }
}
