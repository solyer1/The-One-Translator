using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using TheOneTranslator.Models;

namespace TheOneTranslator.Services
{
    public class AiService
    {
        private readonly HttpClient _httpClient;
        private readonly ConfigService _configService;
        private readonly ContextManager _contextManager;

        public AiService(ConfigService configService, ContextManager contextManager)
        {
            _configService = configService;
            _contextManager = contextManager;
            _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(300) };
        }

        public string BuildPrompt(string text, string targetLang, string? promptName = null)
        {
            string template = "Detect the language of the following text and translate it to {target_lang}. Return only the translated text, no explanations or preamble:\n{text}";

            string selected = !string.IsNullOrWhiteSpace(promptName) ? promptName : _configService.Config.SelectedPromptName;
            if (!string.IsNullOrWhiteSpace(selected) &&
                _configService.Config.CustomPrompts.TryGetValue(selected, out string? customTpl) &&
                !string.IsNullOrWhiteSpace(customTpl))
            {
                template = customTpl;
            }

            string prompt = template.Replace("{target_lang}", targetLang).Replace("{text}", text);

            string glossarySection = BuildGlossaryPromptSection(text);
            if (!string.IsNullOrEmpty(glossarySection))
            {
                prompt += glossarySection;
            }

            return prompt;
        }

        public string GetCustomPromptGuidelines(string? promptName, string targetLang)
        {
            string pName = !string.IsNullOrWhiteSpace(promptName) ? promptName : _configService.Config.SelectedPromptName;
            if (string.IsNullOrWhiteSpace(pName)) return "";

            if (!_configService.Config.CustomPrompts.TryGetValue(pName, out string? tpl) || string.IsNullOrWhiteSpace(tpl))
            {
                return "";
            }

            string defaultGenericTpl = "Detect the language of the following text and translate it to {target_lang}. Return only the translated text, no explanations or preamble:\n{text}";
            if (pName == "Default Translation" && tpl.Trim() == defaultGenericTpl.Trim())
            {
                return "";
            }

            string cleaned = tpl.Replace("{target_lang}", targetLang);
            cleaned = cleaned.Replace("{text}", "");

            var lines = cleaned.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
            var keptLines = new List<string>();

            foreach (var line in lines)
            {
                string tr = line.Trim();
                if (tr.StartsWith("Detect the language", StringComparison.OrdinalIgnoreCase) && tr.EndsWith(":"))
                    continue;
                if (tr.StartsWith("Return ONLY the translated text", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (tr.StartsWith("Return only the translated text", StringComparison.OrdinalIgnoreCase))
                    continue;
                keptLines.Add(line);
            }

            return string.Join("\n", keptLines).Trim();
        }

        public string BuildVisionPrompt(string targetLang, string? promptName = null)
        {
            string customRules = GetCustomPromptGuidelines(promptName, targetLang);
            string prompt = "";

            if (!string.IsNullOrWhiteSpace(customRules))
            {
                prompt = $"You are an expert game dialogue, visual novel, and comic translator.\n" +
                         $"1. Carefully read all visible dialogue and text in this image and translate directly into {targetLang}.\n\n" +
                         $"[CUSTOM TRANSLATION INSTRUCTIONS & STYLE GUIDELINES]\n" +
                         $"{customRules}\n" +
                         $"[END CUSTOM INSTRUCTIONS]\n\n" +
                         $"2. Preserve character tone, pacing, emotion, and speaker tags (e.g. \"Name: ...\").\n" +
                         $"3. Ignore background game UI elements (e.g. '[F] Skip', controller button icons, health bars).\n" +
                         $"4. For Thai and Japanese: accurately distinguish character tone marks, kanji, and punctuation from background graphics.\n" +
                         $"5. Output ONLY the translated text in {targetLang}. Do NOT output original text, markdown formatting blocks, quotes, or explanations.";
            }
            else
            {
                // Standard optimized visual novel / game dialogue vision prompt
                prompt = $"You are an expert game dialogue and visual novel translator.\n" +
                         $"1. Carefully read all visible dialogue text in this image and translate it directly into {targetLang}.\n" +
                         $"2. Preserve character tone, pacing, emotion, and speaker tags (e.g. \"Name: ...\").\n" +
                         $"3. Ignore background game UI elements (e.g. '[F] Skip', controller button icons, health bars).\n" +
                         $"4. For Thai and Japanese: accurately distinguish character tone marks, kanji, and punctuation from background graphics.\n" +
                         $"5. Output ONLY the translated text in {targetLang}. Do NOT output original text, markdown formatting blocks, quotes, or explanations.";
            }

            string glossarySection = BuildGlossaryPromptSection();
            if (!string.IsNullOrEmpty(glossarySection))
            {
                prompt += glossarySection;
            }

            return prompt;
        }

        public string BuildGlossaryPromptSection(string? sourceText = null)
        {
            if (!_configService.Config.EnableGlossary ||
                string.IsNullOrWhiteSpace(_configService.Config.SelectedGlossaryName) ||
                !_configService.Config.Glossaries.TryGetValue(_configService.Config.SelectedGlossaryName, out var glossary) ||
                glossary == null || glossary.Count == 0)
            {
                return "";
            }

            var matchingPairs = new List<KeyValuePair<string, string>>();
            if (!string.IsNullOrWhiteSpace(sourceText))
            {
                foreach (var kvp in glossary)
                {
                    if (sourceText.IndexOf(kvp.Key, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        matchingPairs.Add(kvp);
                    }
                }
            }

            if (matchingPairs.Count == 0)
            {
                matchingPairs = glossary.Take(35).ToList();
            }

            if (matchingPairs.Count == 0) return "";

            var sb = new StringBuilder();
            sb.AppendLine("\n\n[MANDATORY LORE & TERMINOLOGY GLOSSARY]");
            sb.AppendLine("You MUST translate the following specific proper nouns/lore terms using strictly their exact official target equivalents:");
            foreach (var kvp in matchingPairs)
            {
                sb.AppendLine($"- \"{kvp.Key}\" => \"{kvp.Value}\"");
            }
            sb.AppendLine("[END GLOSSARY]");

            return sb.ToString();
        }

        public string ApplyGlossaryPostCorrection(string translatedText, string targetLang)
        {
            if (string.IsNullOrWhiteSpace(translatedText)) return translatedText;

            if (!_configService.Config.EnableGlossary ||
                string.IsNullOrWhiteSpace(_configService.Config.SelectedGlossaryName) ||
                !_configService.Config.Glossaries.TryGetValue(_configService.Config.SelectedGlossaryName, out var glossary) ||
                glossary == null || glossary.Count == 0)
            {
                return translatedText;
            }

            string result = translatedText;

            // Replace lingering untranslated source terms with target equivalents
            foreach (var kvp in glossary.OrderByDescending(k => k.Key.Length))
            {
                if (string.IsNullOrWhiteSpace(kvp.Key) || string.IsNullOrWhiteSpace(kvp.Value)) continue;

                try
                {
                    string pattern = @"(?i)\b" + Regex.Escape(kvp.Key) + @"\b";
                    result = Regex.Replace(result, pattern, kvp.Value);
                }
                catch
                {
                    result = result.Replace(kvp.Key, kvp.Value, StringComparison.OrdinalIgnoreCase);
                }
            }

            return result;
        }

        public async Task<string> TranslateWithFreeWebAsync(string text, string targetLang, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";

            string targetCode = MapLanguageToCode(targetLang);

            // Attempt 1: Google Translate Web API
            try
            {
                string gUrl = $"https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl={targetCode}&dt=t&q={Uri.EscapeDataString(text)}";
                using var request = new HttpRequestMessage(HttpMethod.Get, gUrl);
                request.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");

                var response = await _httpClient.SendAsync(request, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    string json = await response.Content.ReadAsStringAsync(cancellationToken);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                    {
                        var outer = doc.RootElement[0];
                        if (outer.ValueKind == JsonValueKind.Array)
                        {
                            var sb = new StringBuilder();
                            foreach (var piece in outer.EnumerateArray())
                            {
                                if (piece.ValueKind == JsonValueKind.Array && piece.GetArrayLength() > 0)
                                {
                                    sb.Append(piece[0].GetString());
                                }
                            }
                            string translated = sb.ToString().Trim();
                            if (!string.IsNullOrWhiteSpace(translated))
                            {
                                return ApplyGlossaryPostCorrection(translated, targetLang);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Google Free Web translation error: {ex.Message}");
            }

            // Attempt 2: MyMemory Free Translation API
            try
            {
                string mUrl = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair=autodetect|{targetCode}";
                using var request = new HttpRequestMessage(HttpMethod.Get, mUrl);
                request.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");

                var response = await _httpClient.SendAsync(request, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    string json = await response.Content.ReadAsStringAsync(cancellationToken);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("responseData", out var respData) &&
                        respData.TryGetProperty("translatedText", out var trTextElem))
                    {
                        string? trText = trTextElem.GetString();
                        if (!string.IsNullOrWhiteSpace(trText))
                        {
                            return ApplyGlossaryPostCorrection(trText.Trim(), targetLang);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"MyMemory Free translation error: {ex.Message}");
            }

            return text;
        }

        private string MapLanguageToCode(string langName)
        {
            if (_configService.Config.CustomLanguages.TryGetValue(langName, out string? code))
            {
                return code;
            }

            return langName.ToLowerInvariant() switch
            {
                "thai" => "th",
                "japanese" => "ja",
                "korean" => "ko",
                "chinese simplified" or "chinese" => "zh-CN",
                "chinese traditional" => "zh-TW",
                "french" => "fr",
                "german" => "de",
                "spanish" => "es",
                "russian" => "ru",
                "italian" => "it",
                "portuguese" => "pt",
                "vietnamese" => "vi",
                "indonesian" => "id",
                _ => "en"
            };
        }

        public (string type, string baseUrl) GetProviderInfo(string providerName)
        {
            if (_configService.Config.CustomProviders.TryGetValue(providerName, out var cp))
            {
                return (cp.Type, cp.BaseUrl);
            }

            return providerName switch
            {
                "Free (No API Key)" => ("free_web", ""),
                "Mistral" => ("openai_compat", "https://api.mistral.ai/v1"),
                "OpenAI" => ("openai_compat", "https://api.openai.com/v1"),
                "DeepSeek" => ("openai_compat", "https://api.deepseek.com/v1"),
                "Claude" => ("claude", "https://api.anthropic.com"),
                "Gemini" => ("gemini", "https://generativelanguage.googleapis.com/v1beta"),
                "Groq" => ("openai_compat", "https://api.groq.com/openai/v1"),
                "OpenRouter" => ("openai_compat", "https://openrouter.ai/api/v1"),
                "Ollama (Local)" => ("openai_compat", "http://localhost:11434/v1"),
                "LM Studio (Local)" => ("openai_compat", "http://localhost:1234/v1"),
                "Together AI" => ("openai_compat", "https://api.together.xyz/v1"),
                "xAI (Grok)" => ("openai_compat", "https://api.x.ai/v1"),
                _ => ("openai_compat", "https://api.openai.com/v1")
            };
        }

        // ===================== MODEL AUTO-FETCHING =====================
        public async Task<List<string>> FetchAvailableModelsAsync(string providerName, string? overrideBaseUrl = null, string? overrideApiKey = null)
        {
            var (type, defaultBaseUrl) = GetProviderInfo(providerName);
            string baseUrl = !string.IsNullOrEmpty(overrideBaseUrl) ? overrideBaseUrl : defaultBaseUrl;
            string apiKey = overrideApiKey ?? "";

            if (string.IsNullOrEmpty(apiKey) && _configService.Config.Providers.TryGetValue(providerName, out var ps))
            {
                apiKey = ps.ApiKey;
            }

            var models = new List<string>();

            // Special handling for Google Gemini API
            if (type == "gemini" || baseUrl.Contains("generativelanguage.googleapis.com"))
            {
                try
                {
                    string geminiUrl = $"{baseUrl.TrimEnd('/')}/models?key={apiKey.Trim()}";
                    var response = await _httpClient.GetAsync(geminiUrl);
                    if (response.IsSuccessStatusCode)
                    {
                        string json = await response.Content.ReadAsStringAsync();
                        using var doc = JsonDocument.Parse(json);
                        if (doc.RootElement.TryGetProperty("models", out var gModels) && gModels.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in gModels.EnumerateArray())
                            {
                                if (item.TryGetProperty("supportedGenerationMethods", out var methods) && methods.ValueKind == JsonValueKind.Array)
                                {
                                    bool canGenerate = false;
                                    foreach (var m in methods.EnumerateArray())
                                    {
                                        if (m.GetString() == "generateContent") { canGenerate = true; break; }
                                    }
                                    if (!canGenerate) continue;
                                }

                                if (item.TryGetProperty("name", out var nameElem))
                                {
                                    string? rawName = nameElem.GetString();
                                    if (!string.IsNullOrEmpty(rawName))
                                    {
                                        string cleanName = rawName.StartsWith("models/") ? rawName.Substring(7) : rawName;
                                        if (!models.Contains(cleanName) && !cleanName.Contains("embedding") && !cleanName.Contains("aqa") && !cleanName.Contains("imagen"))
                                        {
                                            models.Add(cleanName);
                                        }
                                    }
                                }
                            }
                        }
                    }
                    if (models.Count > 0)
                    {
                        // Sort so flash models appear first
                        models.Sort((a, b) =>
                        {
                            bool aFlash = a.Contains("flash", StringComparison.OrdinalIgnoreCase);
                            bool bFlash = b.Contains("flash", StringComparison.OrdinalIgnoreCase);
                            if (aFlash && !bFlash) return -1;
                            if (!aFlash && bFlash) return 1;
                            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
                        });
                        return models;
                    }
                }
                catch { }
            }

            // Standard OpenAI / Ollama / LM Studio endpoints
            string[] endpoints = { $"{baseUrl.TrimEnd('/')}/models", $"{baseUrl.TrimEnd('/')}/api/tags" };

            foreach (var endpoint in endpoints)
            {
                try
                {
                    var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
                    if (!string.IsNullOrWhiteSpace(apiKey))
                    {
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
                    }

                    var response = await _httpClient.SendAsync(request);
                    if (response.IsSuccessStatusCode)
                    {
                        string json = await response.Content.ReadAsStringAsync();
                        using var doc = JsonDocument.Parse(json);
                        var root = doc.RootElement;

                        // OpenAI/Groq/Mistral/LM Studio format: { "data": [ { "id": "model_id" } ] }
                        if (root.TryGetProperty("data", out var dataArr) && dataArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in dataArr.EnumerateArray())
                            {
                                if (item.TryGetProperty("id", out var idElem))
                                {
                                    string? idStr = idElem.GetString();
                                    if (!string.IsNullOrWhiteSpace(idStr) && !models.Contains(idStr))
                                    {
                                        models.Add(idStr);
                                    }
                                }
                            }
                        }
                        // Ollama format: { "models": [ { "name": "llama3:latest" } ] }
                        else if (root.TryGetProperty("models", out var modArr) && modArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in modArr.EnumerateArray())
                            {
                                if (item.TryGetProperty("name", out var nameElem))
                                {
                                    string? nameStr = nameElem.GetString();
                                    if (!string.IsNullOrWhiteSpace(nameStr) && !models.Contains(nameStr))
                                    {
                                        models.Add(nameStr);
                                    }
                                }
                            }
                        }

                        if (models.Count > 0)
                        {
                            models.Sort();
                            return models;
                        }
                    }
                }
                catch { }
            }

            return models;
        }

        // ===================== CONNECTION TEST WITH LATENCY =====================
        public async Task<(bool success, long latencyMs, string reply, string error)> TestConnectionWithLatencyAsync(string providerName, string model, string apiKey)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                string reply = await TranslateTextAsync("Hello", "French", providerName, model, apiKey, saveToSession: false);
                sw.Stop();
                return (true, sw.ElapsedMilliseconds, reply, "");
            }
            catch (Exception ex)
            {
                sw.Stop();
                return (false, sw.ElapsedMilliseconds, "", FriendlyError(ex, "Connection Test"));
            }
        }

        // ===================== TRANSLATION FLOW =====================
        public async Task<string> TranslateTextAsync(string text, string targetLang, string providerName, string model, string apiKey, Action<string>? onChunk = null, CancellationToken cancellationToken = default, bool saveToSession = true, string? promptName = null)
        {
            var (type, baseUrl) = GetProviderInfo(providerName);

            // Instant Free Web Mode (when user picks Free provider or has no API key entered)
            if (type == "free_web" || providerName.Contains("Free") || (string.IsNullOrWhiteSpace(apiKey) && !providerName.Contains("Ollama") && !providerName.Contains("Local")))
            {
                string freeTranslation = await TranslateWithFreeWebAsync(text, targetLang, cancellationToken);
                string freeCleaned = ApplyGlossaryPostCorrection(CleanReasoningOutput(freeTranslation), targetLang);

                if (saveToSession && !string.IsNullOrWhiteSpace(freeCleaned))
                {
                    try
                    {
                        string currentSession = _configService.SessionsData.CurrentSession;
                        if (!_configService.SessionsData.Sessions.ContainsKey(currentSession))
                        {
                            _configService.SessionsData.Sessions[currentSession] = new List<ChatMessage>();
                        }
                        _configService.SessionsData.Sessions[currentSession].Add(new ChatMessage { Role = "user", Content = $"[Free Translate ➔ {targetLang}]: {text}" });
                        _configService.SessionsData.Sessions[currentSession].Add(new ChatMessage { Role = "assistant", Content = freeCleaned });
                        _configService.SaveSessions();
                    }
                    catch { }
                }

                onChunk?.Invoke(freeCleaned);
                return freeCleaned;
            }

            string prompt = BuildPrompt(text, targetLang, promptName);

            // Small context window (4 recent messages) for tone consistency
            var recent = _contextManager.BuildContextMessages(prompt, mode: "translate");
            string fullPrompt = prompt;

            if (recent.Count > 1)
            {
                var contextParts = recent.Take(recent.Count - 1).Select(m => $"[{m.Role}]: {(m.Content.Length > 120 ? m.Content.Substring(0, 120) : m.Content)}");
                fullPrompt = "Context from previous messages (for tone/name consistency):\n" +
                             string.Join("\n", contextParts) + "\n\n---\nNow: " + prompt;
            }

            var messages = new List<ChatMessage>
            {
                new()
                {
                    Role = "system",
                    Content = $"You are a professional, accurate translator. Output ONLY the translated text in {targetLang}. Never include chain-of-thought, language detection commentary, preambles, notes, or explanations."
                },
                new() { Role = "user", Content = fullPrompt }
            };

            string translation = "";

            if (type == "openai_compat")
            {
                translation = await CallOpenAiCompatAsync(baseUrl, model, apiKey, messages, maxTokens: 1000, onChunk: onChunk, cancellationToken: cancellationToken);
            }
            else if (type == "claude")
            {
                translation = await CallClaudeAsync(baseUrl, model, apiKey, messages, maxTokens: 1000, cancellationToken: cancellationToken);
            }
            else if (type == "gemini")
            {
                translation = await CallGeminiAsync(baseUrl, model, apiKey, messages, maxTokens: 1000, cancellationToken: cancellationToken);
            }
            else
            {
                throw new NotSupportedException($"Unknown provider type: {type}");
            }

            string cleaned = ApplyGlossaryPostCorrection(CleanReasoningOutput(translation), targetLang);

            // Save translation interaction to active session so session history includes translate mode too
            if (saveToSession && !string.IsNullOrWhiteSpace(cleaned))
            {
                try
                {
                    string currentSession = _configService.SessionsData.CurrentSession;
                    if (!_configService.SessionsData.Sessions.ContainsKey(currentSession))
                    {
                        _configService.SessionsData.Sessions[currentSession] = new List<ChatMessage>();
                    }

                    _configService.SessionsData.Sessions[currentSession].Add(new ChatMessage
                    {
                        Role = "user",
                        Content = $"[Translate ➔ {targetLang}]: {text}"
                    });
                    _configService.SessionsData.Sessions[currentSession].Add(new ChatMessage
                    {
                        Role = "assistant",
                        Content = cleaned
                    });
                    _configService.SaveSessions();
                }
                catch { }
            }

            return cleaned;
        }

        public Task<List<OcrTextSegment>> TranslateSegmentsAsync(List<OcrTextSegment> segments, string targetLang, string providerName, string model, string apiKey, CancellationToken cancellationToken = default)
            => TranslateSegmentsAsync(segments, targetLang, providerName, model, apiKey, promptName: null, cancellationToken);

        public async Task<List<OcrTextSegment>> TranslateSegmentsAsync(List<OcrTextSegment> segments, string targetLang, string providerName, string model, string apiKey, string? promptName, CancellationToken cancellationToken = default)
        {
            if (segments == null || segments.Count == 0) return new List<OcrTextSegment>();

            // If only 1 segment, translate directly
            if (segments.Count == 1)
            {
                string tr = await TranslateTextAsync(segments[0].OriginalText, targetLang, providerName, model, apiKey, cancellationToken: cancellationToken, saveToSession: false, promptName: promptName);
                segments[0].TranslatedText = ApplyGlossaryPostCorrection(tr.Trim(), targetLang);
                return segments;
            }

            // Batch translation prompt to preserve narrative dialogue context across lines
            string customRules = GetCustomPromptGuidelines(promptName, targetLang);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"You are an expert game, comic, and visual novel translator. Translate each numbered line into {targetLang}.");
            if (!string.IsNullOrWhiteSpace(customRules))
            {
                sb.AppendLine();
                sb.AppendLine("[CUSTOM TRANSLATION INSTRUCTIONS & STYLE GUIDELINES]");
                sb.AppendLine(customRules);
                sb.AppendLine("[END CUSTOM INSTRUCTIONS]");
                sb.AppendLine();
            }
            sb.AppendLine("Preserve character tone, personality, and pacing. Keep each translation on its matching numbered line (e.g. 1. ... 2. ...). Do NOT output original text, explanations, or notes.");
            sb.AppendLine();
            for (int i = 0; i < segments.Count; i++)
            {
                sb.AppendLine($"{i + 1}. {segments[i].OriginalText}");
            }

            string glossarySection = BuildGlossaryPromptSection(string.Join(" ", segments.Select(s => s.OriginalText)));
            if (!string.IsNullOrEmpty(glossarySection))
            {
                sb.AppendLine(glossarySection);
            }

            try
            {
                string reply = await TranslateTextAsync(sb.ToString(), targetLang, providerName, model, apiKey, cancellationToken: cancellationToken, saveToSession: false, promptName: promptName);
                var lines = reply.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

                var translatedMap = new Dictionary<int, string>();
                foreach (var l in lines)
                {
                    string trimmed = l.Trim();
                    int dotIdx = trimmed.IndexOfAny(new[] { '.', ')' });
                    if (dotIdx > 0 && int.TryParse(trimmed.Substring(0, dotIdx), out int num))
                    {
                        string content = trimmed.Substring(dotIdx + 1).Trim();
                        translatedMap[num - 1] = content;
                    }
                }

                for (int i = 0; i < segments.Count; i++)
                {
                    string trCandidate;
                    if (translatedMap.TryGetValue(i, out var tr) && !string.IsNullOrWhiteSpace(tr))
                    {
                        trCandidate = tr;
                    }
                    else if (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]))
                    {
                        trCandidate = lines[i].Trim();
                    }
                    else
                    {
                        trCandidate = segments[i].OriginalText;
                    }
                    segments[i].TranslatedText = ApplyGlossaryPostCorrection(trCandidate, targetLang);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"TranslateSegmentsAsync error: {ex.Message}");
                // Fallback: translate first segment or whole text
                string joined = string.Join(" ", segments.Select(s => s.OriginalText));
                string fallbackTr = await TranslateTextAsync(joined, targetLang, providerName, model, apiKey, cancellationToken: cancellationToken, saveToSession: false, promptName: promptName);
                if (segments.Count > 0)
                {
                    segments[0].TranslatedText = ApplyGlossaryPostCorrection(fallbackTr, targetLang);
                }
            }

            return segments;
        }

        public static string CleanReasoningOutput(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;

            string original = text;

            // 1. Remove XML/Markdown-style thinking and reasoning tags
            text = StripTag(text, "<think>", "</think>");
            text = StripTag(text, "<thought>", "</thought>");
            text = StripTag(text, "<reasoning>", "</reasoning>");
            text = StripTag(text, "<reflection>", "</reflection>");
            text = StripTag(text, "[THOUGHT]", "[/THOUGHT]");
            text = StripTag(text, "[REASONING]", "[/REASONING]");
            text = StripTag(text, "```thought", "```");
            text = StripTag(text, "```thinking", "```");
            text = StripTag(text, "```reasoning", "```");

            // 2. Check for explicit Translation delimiters (e.g. "**Translation:**\n...", "Translation:\n...")
            string[] translationHeaders = new[]
            {
                "**Final Translation:**",
                "**Translation:**",
                "**Translated Text:**",
                "Final Translation:",
                "Translation:",
                "Translated Text:",
                "### Translation",
                "## Translation",
                "Thai Translation:",
                "Japanese Translation:",
                "English Translation:"
            };

            foreach (var header in translationHeaders)
            {
                int hIdx = text.LastIndexOf(header, StringComparison.OrdinalIgnoreCase);
                if (hIdx >= 0)
                {
                    string candidate = text.Substring(hIdx + header.Length).Trim();
                    if (!string.IsNullOrWhiteSpace(candidate))
                    {
                        text = candidate;
                        break;
                    }
                }
            }

            // 3. Multi-paragraph Analytical CoT detection:
            // Strip un-bracketed chain-of-thought analysis blocks that precede the actual translation
            var paragraphs = text.Split(new[] { "\r\n\r\n", "\n\n" }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (paragraphs.Length >= 2)
            {
                int firstTranslationIdx = -1;
                for (int i = 0; i < paragraphs.Length; i++)
                {
                    if (!IsCoTAnalysisParagraph(paragraphs[i]))
                    {
                        firstTranslationIdx = i;
                        break;
                    }
                }

                if (firstTranslationIdx > 0 && firstTranslationIdx < paragraphs.Length)
                {
                    text = string.Join("\n\n", paragraphs.Skip(firstTranslationIdx));
                }
            }

            string trimmed = text.Trim();
            // If stripping completely erased the output, restore inner text stripped of basic tags
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                trimmed = original.Replace("<think>", "", StringComparison.OrdinalIgnoreCase)
                                  .Replace("</think>", "", StringComparison.OrdinalIgnoreCase)
                                  .Replace("<thought>", "", StringComparison.OrdinalIgnoreCase)
                                  .Replace("</thought>", "", StringComparison.OrdinalIgnoreCase)
                                  .Trim();
            }

            return trimmed;
        }

        private static string StripTag(string input, string openTag, string closeTag)
        {
            int startIdx = input.IndexOf(openTag, StringComparison.OrdinalIgnoreCase);
            while (startIdx >= 0)
            {
                int endIdx = input.IndexOf(closeTag, startIdx + openTag.Length, StringComparison.OrdinalIgnoreCase);
                if (endIdx >= 0)
                {
                    input = input.Remove(startIdx, (endIdx + closeTag.Length) - startIdx);
                }
                else
                {
                    input = input.Substring(0, startIdx);
                    break;
                }
                startIdx = input.IndexOf(openTag, StringComparison.OrdinalIgnoreCase);
            }
            return input;
        }

        private static bool IsCoTAnalysisParagraph(string p)
        {
            if (string.IsNullOrWhiteSpace(p)) return false;
            string s = p.Trim();

            string[] cotPrefixes = new[]
            {
                "The provided text is in",
                "The original text is in",
                "The source text is in",
                "The input text is in",
                "The text is in",
                "The text appears to be",
                "The goal is to translate",
                "Language detected:",
                "Detected language:",
                "Identifying the speaker",
                "The speaker's identity",
                "Initial translation:",
                "Initial hypothesis:",
                "Uncertainty centers on",
                "The line's origin within",
                "The core conflict arises from",
                "Examining terminology:",
                "Examining Japanese and Korean",
                "Considering the tone",
                "Considering Meursault",
                "Considering Thai dialogue",
                "The phrase \"",
                "Translation Rules:",
                "Return ONLY the translated"
            };

            foreach (var prefix in cotPrefixes)
            {
                if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            if (s.Contains("The core conflict arises from the conflicting instructions", StringComparison.OrdinalIgnoreCase) ||
                s.Contains("compliance with automated test criteria", StringComparison.OrdinalIgnoreCase) ||
                s.Contains("Observing the \"ONLY the translated text\" constraint", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        // ===================== SESSION SUMMARIZATION =====================
        public async Task<string> SummarizeSessionAsync(List<ChatMessage> messages, string providerName, string model, string apiKey)
        {
            if (messages == null || messages.Count == 0) return "";

            string historyText = string.Join("\n", messages.TakeLast(20).Select(m => $"[{m.Role.ToUpperInvariant()}]: {m.Content}"));
            string prompt = "Summarize the following conversation history in 3-5 concise bullet points or sentences. Focus on key context, names, topics, and decisions:\n\n" +
                            (historyText.Length > 6000 ? historyText.Substring(historyText.Length - 6000) : historyText);

            var summaryMessages = new List<ChatMessage> { new() { Role = "user", Content = prompt } };
            var (type, baseUrl) = GetProviderInfo(providerName);

            if (type == "openai_compat")
            {
                return await CallOpenAiCompatAsync(baseUrl, model, apiKey, summaryMessages, maxTokens: 400);
            }
            else if (type == "claude")
            {
                return await CallClaudeAsync(baseUrl, model, apiKey, summaryMessages, maxTokens: 400);
            }
            else if (type == "gemini")
            {
                return await CallGeminiAsync(baseUrl, model, apiKey, summaryMessages, maxTokens: 400);
            }
            return "";
        }

        // ===================== CHAT FLOW =====================
        public async Task<string> ChatWithAiAsync(string userMessage, string providerName, string model, string apiKey, string? systemPrompt = null, Action<string>? onChunk = null)
        {
            if (string.IsNullOrWhiteSpace(apiKey) && !providerName.Contains("Ollama") && !providerName.Contains("Local"))
            {
                throw new InvalidOperationException($"No API key provided for {providerName}. Please enter your key in the provider settings.");
            }

            var (type, baseUrl) = GetProviderInfo(providerName);
            int maxResponseTokens = _configService.Config.ContextConfig.MaxResponseTokens;

            var messages = _contextManager.BuildContextMessages(
                newInput: userMessage,
                mode: "chat",
                chatSystemPrompt: systemPrompt
            );

            string reply = "";

            if (type == "openai_compat")
            {
                reply = await CallOpenAiCompatAsync(baseUrl, model, apiKey, messages, maxResponseTokens, onChunk: onChunk);
            }
            else if (type == "claude")
            {
                reply = await CallClaudeAsync(baseUrl, model, apiKey, messages, maxResponseTokens);
            }
            else if (type == "gemini")
            {
                reply = await CallGeminiAsync(baseUrl, model, apiKey, messages, maxResponseTokens);
            }
            else
            {
                throw new NotSupportedException($"Unknown provider type: {type}");
            }

            if (string.IsNullOrWhiteSpace(reply))
            {
                reply = "(No response text was returned by the AI provider. Please verify your selected model and API status.)";
            }

            // On success, append both user message and assistant reply to the session
            string currentSession = _configService.SessionsData.CurrentSession;
            if (!_configService.SessionsData.Sessions.ContainsKey(currentSession))
            {
                _configService.SessionsData.Sessions[currentSession] = new List<ChatMessage>();
            }

            _configService.SessionsData.Sessions[currentSession].Add(new ChatMessage { Role = "user", Content = userMessage });
            _configService.SessionsData.Sessions[currentSession].Add(new ChatMessage { Role = "assistant", Content = reply });
            _configService.SaveSessions();

            return reply;
        }

        // ===================== PROVIDER CALL HANDLERS =====================
        private async Task<string> CallOpenAiCompatAsync(
            string baseUrl,
            string model,
            string apiKey,
            List<ChatMessage> messages,
            int maxTokens,
            Action<string>? onChunk = null,
            CancellationToken cancellationToken = default)
        {
            var requestUri = $"{baseUrl.TrimEnd('/')}/chat/completions";
            bool stream = onChunk != null;

            var payload = new
            {
                model,
                messages = messages.Select(m => new { role = m.Role, content = m.Content }).ToArray(),
                max_tokens = maxTokens,
                temperature = _configService.Config.ContextConfig.Temperature,
                stream
            };

            var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
            }

            if (stream)
            {
                var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    string err = await response.Content.ReadAsStringAsync(cancellationToken);
                    throw new HttpRequestException($"API Error {(int)response.StatusCode}: {err}");
                }

                using var streamReader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken));
                var contentSb = new StringBuilder();
                var reasoningSb = new StringBuilder();

                string? line;
                while ((line = await streamReader.ReadLineAsync(cancellationToken)) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    if (line.StartsWith("data: "))
                    {
                        string data = line.Substring(6).Trim();
                        if (data == "[DONE]") break;

                        try
                        {
                            using var doc = JsonDocument.Parse(data);
                            if (doc.RootElement.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
                            {
                                var delta = choices[0].GetProperty("delta");
                                string? contentPiece = null;
                                string? reasoningPiece = null;

                                if (delta.TryGetProperty("content", out var contentElem) && contentElem.ValueKind == JsonValueKind.String)
                                {
                                    contentPiece = contentElem.GetString();
                                }

                                if (delta.TryGetProperty("reasoning_content", out var rElem) && rElem.ValueKind == JsonValueKind.String)
                                {
                                    reasoningPiece = rElem.GetString();
                                }
                                else if (delta.TryGetProperty("reasoning", out var r2Elem) && r2Elem.ValueKind == JsonValueKind.String)
                                {
                                    reasoningPiece = r2Elem.GetString();
                                }
                                else if (delta.TryGetProperty("thought", out var tElem) && tElem.ValueKind == JsonValueKind.String)
                                {
                                    reasoningPiece = tElem.GetString();
                                }

                                if (!string.IsNullOrEmpty(contentPiece))
                                {
                                    contentSb.Append(contentPiece);
                                    onChunk?.Invoke(contentPiece);
                                }
                                else if (!string.IsNullOrEmpty(reasoningPiece))
                                {
                                    reasoningSb.Append(reasoningPiece);
                                }
                            }
                        }
                        catch { }
                    }
                }

                string finalOutput = contentSb.ToString();
                if (string.IsNullOrWhiteSpace(finalOutput) && reasoningSb.Length > 0)
                {
                    finalOutput = CleanReasoningOutput(reasoningSb.ToString());
                }

                return finalOutput;
            }
            else
            {
                var response = await _httpClient.SendAsync(request, cancellationToken);
                string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

                if (!response.IsSuccessStatusCode)
                {
                    throw new HttpRequestException($"API Error {(int)response.StatusCode}: {responseBody}");
                }

                using var doc = JsonDocument.Parse(responseBody);
                if (doc.RootElement.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
                {
                    var msg = choices[0].GetProperty("message");
                    string? content = null;
                    if (msg.TryGetProperty("content", out var cElem) && cElem.ValueKind == JsonValueKind.String)
                    {
                        content = cElem.GetString();
                    }
                    if (string.IsNullOrWhiteSpace(content))
                    {
                        if (msg.TryGetProperty("reasoning_content", out var rElem) && rElem.ValueKind == JsonValueKind.String)
                            content = rElem.GetString();
                        else if (msg.TryGetProperty("reasoning", out var r2Elem) && r2Elem.ValueKind == JsonValueKind.String)
                            content = r2Elem.GetString();
                        else if (msg.TryGetProperty("thought", out var tElem) && tElem.ValueKind == JsonValueKind.String)
                            content = tElem.GetString();
                    }
                    return CleanReasoningOutput(content?.Trim() ?? string.Empty);
                }
                return string.Empty;
            }
        }

        private async Task<string> CallClaudeAsync(string baseUrl, string model, string apiKey, List<ChatMessage> messages, int maxTokens, CancellationToken cancellationToken = default)
        {
            var requestUri = $"{baseUrl.TrimEnd('/')}/v1/messages";

            var sysMsgs = messages.Where(m => m.Role == "system").Select(m => m.Content);
            string? system = sysMsgs.Any() ? string.Join("\n\n", sysMsgs) : null;
            var userMsgs = messages.Where(m => m.Role != "system").Select(m => new { role = m.Role, content = m.Content });

            var payload = new Dictionary<string, object>
            {
                { "model", model },
                { "max_tokens", maxTokens },
                { "temperature", _configService.Config.ContextConfig.Temperature },
                { "messages", userMsgs }
            };
            if (!string.IsNullOrEmpty(system))
            {
                payload["system"] = system;
            }

            var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            request.Headers.Add("x-api-key", apiKey.Trim());
            request.Headers.Add("anthropic-version", "2023-06-01");

            var response = await _httpClient.SendAsync(request, cancellationToken);
            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"Claude API Error {(int)response.StatusCode}: {responseBody}");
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
                string clText = sb.ToString().Trim();
                if (!string.IsNullOrEmpty(clText))
                {
                    return clText;
                }
            }
            return string.Empty;
        }

        private async Task<string> CallGeminiAsync(string baseUrl, string model, string apiKey, List<ChatMessage> messages, int maxTokens, CancellationToken cancellationToken = default)
        {
            string targetModel = model;
            if (string.IsNullOrWhiteSpace(targetModel) || targetModel == "gemini-2.0-flash")
            {
                targetModel = "gemini-2.5-flash";
            }

            var requestUri = $"{baseUrl.TrimEnd('/')}/models/{targetModel}:generateContent?key={apiKey.Trim()}";

            var contents = new List<object>();
            var sysParts = messages.Where(m => m.Role == "system").Select(m => m.Content);
            string sysText = sysParts.Any() ? string.Join(" ", sysParts) : "";

            foreach (var m in messages.Where(m => m.Role != "system"))
            {
                string role = m.Role == "user" ? "user" : "model";
                string text = m.Content;
                if (!string.IsNullOrEmpty(sysText) && role == "user" && contents.Count == 0)
                {
                    text = $"[System: {sysText}]\n\n{text}";
                    sysText = "";
                }
                contents.Add(new
                {
                    role,
                    parts = new[] { new { text } }
                });
            }

            var payload = new
            {
                contents,
                generationConfig = new
                {
                    maxOutputTokens = maxTokens,
                    temperature = _configService.Config.ContextConfig.Temperature
                }
            };

            var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };

            var response = await _httpClient.SendAsync(request, cancellationToken);
            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"Gemini API Error {(int)response.StatusCode}: {responseBody}");
            }

            using var doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.TryGetProperty("candidates", out var candidates) && candidates.GetArrayLength() > 0)
            {
                var candidate = candidates[0];
                if (candidate.TryGetProperty("content", out var content) &&
                    content.TryGetProperty("parts", out var parts) &&
                    parts.GetArrayLength() > 0)
                {
                    var contentSb = new StringBuilder();
                    var thoughtSb = new StringBuilder();

                    foreach (var part in parts.EnumerateArray())
                    {
                        bool isThought = false;
                        if (part.TryGetProperty("thought", out var thElem) && thElem.ValueKind == JsonValueKind.True)
                        {
                            isThought = true;
                        }

                        if (part.TryGetProperty("text", out var textElem))
                        {
                            string? piece = textElem.GetString();
                            if (!string.IsNullOrEmpty(piece))
                            {
                                if (isThought)
                                    thoughtSb.Append(piece);
                                else
                                    contentSb.Append(piece);
                            }
                        }
                    }

                    string result = contentSb.ToString().Trim();
                    if (!string.IsNullOrEmpty(result))
                    {
                        return result;
                    }
                    if (thoughtSb.Length > 0)
                    {
                        return CleanReasoningOutput(thoughtSb.ToString());
                    }
                }
            }

            return string.Empty;
        }

        // ===================== AI VISION OCR (Multimodal) =====================
        public static (string base64, string mimeType) PrepareOptimizedImage(Bitmap original)
        {
            if (original == null) return ("", "image/jpeg");

            int origW = original.Width;
            int origH = original.Height;

            // 1. Calculate Target Dimensions
            int targetW = origW;
            int targetH = origH;

            // If region is tiny (subtitles, single dialogue line, height < 120px), upscale 1.5x - 2.0x
            // so furigana, kanji radicals, and Thai tone marks are distinct.
            if (origH > 0 && origH < 120 && origW > 0 && origW < 1200)
            {
                float scale = (origH < 60) ? 2.0f : 1.5f;
                targetW = Math.Max(1, (int)(origW * scale));
                targetH = Math.Max(1, (int)(origH * scale));
            }
            // If region is huge (> 1280px wide or > 800px high), downscale proportionally to prevent multi-megabyte payloads
            else if (origW > 1280 || origH > 800)
            {
                float ratioW = 1280f / origW;
                float ratioH = 800f / origH;
                float minRatio = Math.Min(ratioW, ratioH);
                targetW = Math.Max(1, (int)(origW * minRatio));
                targetH = Math.Max(1, (int)(origH * minRatio));
            }

            using var processedBmp = new Bitmap(targetW, targetH, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(processedBmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;

                // Apply contrast enhancement (1.2x) to make dialogue text pop against translucent/busy game backgrounds
                float contrast = 1.20f;
                float translate = (1.0f - contrast) / 2.0f;
                var colorMatrix = new ColorMatrix(new float[][]
                {
                    new float[] { contrast, 0, 0, 0, 0 },
                    new float[] { 0, contrast, 0, 0, 0 },
                    new float[] { 0, 0, contrast, 0, 0 },
                    new float[] { 0, 0, 0, 1.0f, 0 },
                    new float[] { translate, translate, translate, 0, 1 }
                });

                using var imageAttributes = new ImageAttributes();
                imageAttributes.SetColorMatrix(colorMatrix, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);

                g.DrawImage(
                    original,
                    new Rectangle(0, 0, targetW, targetH),
                    0, 0, origW, origH,
                    GraphicsUnit.Pixel,
                    imageAttributes);
            }

            // 2. Encode to high-quality JPEG (Quality 88) - saves 85% bandwidth compared to raw PNG
            ImageCodecInfo? jpegCodec = GetEncoder(ImageFormat.Jpeg);
            using var ms = new MemoryStream();

            if (jpegCodec != null)
            {
                using var encoderParams = new EncoderParameters(1);
                encoderParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, new long[] { 88 });
                processedBmp.Save(ms, jpegCodec, encoderParams);
            }
            else
            {
                processedBmp.Save(ms, ImageFormat.Jpeg);
            }

            string b64 = Convert.ToBase64String(ms.ToArray());
            return (b64, "image/jpeg");
        }

        private static ImageCodecInfo? GetEncoder(ImageFormat format)
        {
            var codecs = ImageCodecInfo.GetImageDecoders();
            foreach (var codec in codecs)
            {
                if (codec.FormatID == format.Guid)
                    return codec;
            }
            return null;
        }

        public static string BitmapToBase64(Bitmap image)
        {
            var (b64, _) = PrepareOptimizedImage(image);
            return b64;
        }

        public static bool IsVisionCapableModel(string providerName, string model)
        {
            if (providerName.Contains("Gemini", StringComparison.OrdinalIgnoreCase)) return true;
            if (providerName.Contains("Claude", StringComparison.OrdinalIgnoreCase)) return true;
            if (model.Contains("4o", StringComparison.OrdinalIgnoreCase)) return true;
            if (model.Contains("vision", StringComparison.OrdinalIgnoreCase)) return true;
            if (model.Contains("pixtral", StringComparison.OrdinalIgnoreCase)) return true;
            if (model.Contains("llava", StringComparison.OrdinalIgnoreCase)) return true;
            if (model.Contains("gemini", StringComparison.OrdinalIgnoreCase)) return true;
            if (model.Contains("llama-3.2", StringComparison.OrdinalIgnoreCase) && model.Contains("vision", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public (string providerName, string model, string apiKey)? FindBestVisionProvider(string currentProvider, string currentModel, string currentApiKey)
        {
            // 1. If active provider & model support vision and has key, use it
            if (IsVisionCapableModel(currentProvider, currentModel) && !string.IsNullOrWhiteSpace(currentApiKey))
            {
                return (currentProvider, currentModel, currentApiKey);
            }

            // 1b. If active provider is Mistral with API key, use Mistral's native Pixtral vision model
            if (currentProvider.Equals("Mistral", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(currentApiKey))
            {
                return ("Mistral", "pixtral-12b-2409", currentApiKey);
            }

            // 2. Check Gemini in saved config (blazing fast sub-second, world-class Thai/multilingual vision)
            if (_configService.Config.Providers.TryGetValue("Gemini", out var geminiSettings) &&
                !string.IsNullOrWhiteSpace(geminiSettings.ApiKey))
            {
                string geminiModel = !string.IsNullOrEmpty(geminiSettings.SelectedModel) && geminiSettings.SelectedModel != "gemini-2.0-flash" 
                    ? geminiSettings.SelectedModel 
                    : "gemini-2.5-flash";
                return ("Gemini", geminiModel, geminiSettings.ApiKey);
            }

            // 3. Check Groq in saved config (ultra fast ~250ms LPU vision)
            if (_configService.Config.Providers.TryGetValue("Groq", out var groqSettings) &&
                !string.IsNullOrWhiteSpace(groqSettings.ApiKey))
            {
                return ("Groq", "llama-3.2-11b-vision-preview", groqSettings.ApiKey);
            }

            // 4. Check OpenAI in saved config (gpt-4o / gpt-4o-mini)
            if (_configService.Config.Providers.TryGetValue("OpenAI", out var openAiSettings) &&
                !string.IsNullOrWhiteSpace(openAiSettings.ApiKey))
            {
                string openAiModel = (!string.IsNullOrEmpty(openAiSettings.SelectedModel) && openAiSettings.SelectedModel.Contains("4o"))
                    ? openAiSettings.SelectedModel : "gpt-4o-mini";
                return ("OpenAI", openAiModel, openAiSettings.ApiKey);
            }

            // 5. Check Claude in saved config
            if (_configService.Config.Providers.TryGetValue("Claude", out var claudeSettings) &&
                !string.IsNullOrWhiteSpace(claudeSettings.ApiKey))
            {
                string claudeModel = !string.IsNullOrEmpty(claudeSettings.SelectedModel) ? claudeSettings.SelectedModel : "claude-3-5-haiku-20241022";
                return ("Claude", claudeModel, claudeSettings.ApiKey);
            }

            // 6. Check Ollama local vision
            if (currentProvider.Contains("Ollama", StringComparison.OrdinalIgnoreCase) ||
                _configService.Config.Providers.ContainsKey("Ollama (Local)"))
            {
                return ("Ollama (Local)", "llama3.2-vision:latest", "");
            }

            // 7. If current provider has a key, try it as fallback
            if (!string.IsNullOrWhiteSpace(currentApiKey))
            {
                return (currentProvider, currentModel, currentApiKey);
            }

            return null;
        }

        public async Task<string> RecognizeTextFromImageAsync(Bitmap image, string providerName, string model, string apiKey, CancellationToken cancellationToken = default)
        {
            var resolved = FindBestVisionProvider(providerName, model, apiKey);
            if (resolved == null)
            {
                throw new InvalidOperationException("No vision-capable AI provider (Gemini, OpenAI GPT-4o, Claude, Mistral Pixtral) is configured. Please enter a Gemini or OpenAI API key in the sidebar.");
            }

            var (pName, pModel, pKey) = resolved.Value;
            var (type, baseUrl) = GetProviderInfo(pName);
            var (base64Image, mimeType) = PrepareOptimizedImage(image);

            string ocrPrompt = "Transcribe all visible dialogue text from this image accurately in its original language (including Thai diacritics, Japanese kanji/furigana, Chinese, English).\n" +
                               "Ignore background game UI (such as '[F] Skip' or button icons).\n" +
                               "Output ONLY the raw transcribed text. Do not add any explanations, introductory text, comments, or markdown code blocks.";

            string rawResult = "";
            if (type == "gemini")
            {
                rawResult = await CallGeminiVisionAsync(baseUrl, pModel, pKey, ocrPrompt, base64Image, cancellationToken);
            }
            else if (type == "claude")
            {
                rawResult = await CallClaudeVisionAsync(baseUrl, pModel, pKey, ocrPrompt, base64Image, cancellationToken);
            }
            else // openai_compat (OpenAI, OpenRouter, Groq, Ollama, Mistral)
            {
                rawResult = await CallOpenAiCompatVisionAsync(baseUrl, pModel, pKey, ocrPrompt, base64Image, cancellationToken);
            }

            return CleanOcrResult(rawResult);
        }

        public Task<string> TranslateImageDirectAsync(Bitmap image, string targetLang, string providerName, string model, string apiKey, CancellationToken cancellationToken = default)
            => TranslateImageDirectAsync(image, targetLang, providerName, model, apiKey, promptName: null, cancellationToken);

        public async Task<string> TranslateImageDirectAsync(Bitmap image, string targetLang, string providerName, string model, string apiKey, string? promptName, CancellationToken cancellationToken = default)
        {
            var resolved = FindBestVisionProvider(providerName, model, apiKey);
            if (resolved == null)
            {
                throw new InvalidOperationException("No vision-capable AI provider (Gemini, OpenAI GPT-4o, Claude, Mistral Pixtral) is configured. Please enter a Gemini or OpenAI API key in the sidebar.");
            }

            var (pName, pModel, pKey) = resolved.Value;
            var (type, baseUrl) = GetProviderInfo(pName);
            var (base64Image, mimeType) = PrepareOptimizedImage(image);

            string translatePrompt = BuildVisionPrompt(targetLang, promptName);

            string rawResult = "";
            if (type == "gemini")
            {
                rawResult = await CallGeminiVisionAsync(baseUrl, pModel, pKey, translatePrompt, base64Image, cancellationToken);
            }
            else if (type == "claude")
            {
                rawResult = await CallClaudeVisionAsync(baseUrl, pModel, pKey, translatePrompt, base64Image, cancellationToken);
            }
            else // openai_compat (OpenAI, OpenRouter, Groq, Ollama, Mistral)
            {
                rawResult = await CallOpenAiCompatVisionAsync(baseUrl, pModel, pKey, translatePrompt, base64Image, cancellationToken);
            }

            string cleaned = ApplyGlossaryPostCorrection(CleanReasoningOutput(CleanOcrResult(rawResult)), targetLang);

            // Save translation interaction to active session
            if (!string.IsNullOrWhiteSpace(cleaned))
            {
                try
                {
                    string currentSession = _configService.SessionsData.CurrentSession;
                    if (!_configService.SessionsData.Sessions.ContainsKey(currentSession))
                    {
                        _configService.SessionsData.Sessions[currentSession] = new List<ChatMessage>();
                    }

                    _configService.SessionsData.Sessions[currentSession].Add(new ChatMessage
                    {
                        Role = "user",
                        Content = $"[AI Vision ➔ {targetLang}]: (Image region captured)"
                    });
                    _configService.SessionsData.Sessions[currentSession].Add(new ChatMessage
                    {
                        Role = "assistant",
                        Content = cleaned
                    });
                    _configService.SaveSessions();
                }
                catch { }
            }

            return cleaned;
        }

        private async Task<string> CallGeminiVisionAsync(string baseUrl, string model, string apiKey, string prompt, string base64Image, CancellationToken cancellationToken = default)
        {
            string targetModel = model;
            if (string.IsNullOrWhiteSpace(targetModel) || targetModel.Contains("embedding") || targetModel == "gemini-2.0-flash")
            {
                targetModel = "gemini-2.5-flash";
            }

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
                    maxOutputTokens = 1000,
                    temperature = 0.0
                }
            };

            var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };

            var response = await _httpClient.SendAsync(request, cancellationToken);
            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"Gemini Vision API Error {(int)response.StatusCode}: {responseBody}");
            }

            using var doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.TryGetProperty("candidates", out var candidates) && candidates.GetArrayLength() > 0)
            {
                var candidate = candidates[0];
                if (candidate.TryGetProperty("content", out var content) &&
                    content.TryGetProperty("parts", out var parts) &&
                    parts.GetArrayLength() > 0)
                {
                    var contentSb = new StringBuilder();
                    var thoughtSb = new StringBuilder();

                    foreach (var part in parts.EnumerateArray())
                    {
                        bool isThought = false;
                        if (part.TryGetProperty("thought", out var thElem) && thElem.ValueKind == JsonValueKind.True)
                        {
                            isThought = true;
                        }

                        if (part.TryGetProperty("text", out var textElem))
                        {
                            string? piece = textElem.GetString();
                            if (!string.IsNullOrEmpty(piece))
                            {
                                if (isThought)
                                    thoughtSb.Append(piece);
                                else
                                    contentSb.Append(piece);
                            }
                        }
                    }

                    string result = contentSb.ToString().Trim();
                    if (!string.IsNullOrEmpty(result))
                    {
                        return result;
                    }
                    if (thoughtSb.Length > 0)
                    {
                        return CleanReasoningOutput(thoughtSb.ToString());
                    }
                }
            }

            return "";
        }

        private async Task<string> CallOpenAiCompatVisionAsync(string baseUrl, string model, string apiKey, string prompt, string base64Image, CancellationToken cancellationToken = default)
        {
            var requestUri = $"{baseUrl.TrimEnd('/')}/chat/completions";

            string targetModel = model;
            if (string.IsNullOrWhiteSpace(targetModel))
            {
                targetModel = "gpt-4o-mini";
            }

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
                max_tokens = 1000,
                temperature = 0.0
            };

            var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
            }

            var response = await _httpClient.SendAsync(request, cancellationToken);
            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"OpenAI Vision API Error {(int)response.StatusCode}: {responseBody}");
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

        private async Task<string> CallClaudeVisionAsync(string baseUrl, string model, string apiKey, string prompt, string base64Image, CancellationToken cancellationToken = default)
        {
            var requestUri = $"{baseUrl.TrimEnd('/')}/v1/messages";

            string targetModel = model;
            if (string.IsNullOrWhiteSpace(targetModel))
            {
                targetModel = "claude-3-5-haiku-20241022";
            }

            var payload = new
            {
                model = targetModel,
                max_tokens = 1000,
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

            var response = await _httpClient.SendAsync(request, cancellationToken);
            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"Claude Vision API Error {(int)response.StatusCode}: {responseBody}");
            }

            using var doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.TryGetProperty("content", out var contentArr) && contentArr.GetArrayLength() > 0)
            {
                var sb = new StringBuilder();
                foreach (var block in contentArr.EnumerateArray())
                {
                    if (block.TryGetProperty("text", out var textElem))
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

        public static string CleanOcrResult(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            string cleaned = CleanReasoningOutput(text).Trim();

            // Strip markdown code block wrappers if any (e.g. ```text ... ```)
            if (cleaned.StartsWith("```") && cleaned.EndsWith("```"))
            {
                int firstNl = cleaned.IndexOf('\n');
                if (firstNl >= 0 && cleaned.Length > firstNl + 4)
                {
                    cleaned = cleaned.Substring(firstNl + 1, cleaned.Length - firstNl - 4).Trim();
                }
            }

            // Strip surrounding quotes
            if ((cleaned.StartsWith("\"") && cleaned.EndsWith("\"")) ||
                (cleaned.StartsWith("'") && cleaned.EndsWith("'")))
            {
                cleaned = cleaned.Substring(1, cleaned.Length - 2).Trim();
            }

            return cleaned;
        }

        public static string FriendlyError(Exception exc, string context = "")
        {
            string msg = exc.Message;
            string low = msg.ToLowerInvariant();
            string ctxTag = !string.IsNullOrEmpty(context) ? $" [{context}]" : "";

            string Format(string plain, string raw = "")
            {
                string shortRaw = (raw.Length > 160 ? raw.Substring(0, 160) : raw);
                return $"{plain}{ctxTag}\n   ↳ Technical detail: {shortRaw}";
            }

            if (msg.Contains("401")) return Format("❌ Wrong API key — double-check it in the provider settings and click Save.", msg);
            if (msg.Contains("403")) return Format("❌ Access denied — your API key might not have permission for this model.", msg);
            if (msg.Contains("404")) return Format("❌ Model not found — the model name may be wrong or no longer available. Open ⚙ Providers to check.", msg);
            if (msg.Contains("429")) return Format("⚠️ Too many requests — you've hit the rate limit. Wait a few seconds and try again.", msg);
            if (msg.Contains("402")) return Format("❌ Payment required — your API account may have run out of credits. Top up at your provider's website.", msg);
            if (msg.Contains("500")) return Format("❌ The AI server had an internal error. This isn't your fault — try again in a moment.", msg);
            if (msg.Contains("502")) return Format("❌ Bad gateway — the AI server returned a bad response. Try again shortly.", msg);
            if (msg.Contains("503")) return Format("❌ The AI server is temporarily unavailable. Try again in a minute.", msg);
            if (msg.Contains("504")) return Format("❌ The server took too long to respond. Check your internet connection.", msg);

            if (low.Contains("connection") || low.Contains("refused") || low.Contains("unreachable"))
                return Format("❌ Can't connect to the internet or AI provider. Check your network connection.", msg);
            if (low.Contains("timeout") || low.Contains("timed out"))
                return Format("❌ The request took too long and timed out. Try again or choose a faster model.", msg);

            return Format("❌ Unexpected error occurred.", msg);
        }
    }
}
