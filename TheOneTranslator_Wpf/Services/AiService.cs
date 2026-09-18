using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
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
            _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        }

        public string BuildPrompt(string text, string targetLang)
        {
            string template = "Detect the language of the following text and translate it to {target_lang}. Return only the translated text, no explanations or preamble:\n{text}";

            if (_configService.Config.UseCustomPrompt &&
                _configService.Config.CustomPrompts.TryGetValue(_configService.Config.SelectedPromptName, out string? customTpl))
            {
                template = customTpl;
            }

            return template.Replace("{target_lang}", targetLang).Replace("{text}", text);
        }

        public (string type, string baseUrl) GetProviderInfo(string providerName)
        {
            if (_configService.Config.CustomProviders.TryGetValue(providerName, out var cp))
            {
                return (cp.Type, cp.BaseUrl);
            }

            return providerName switch
            {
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
                                if (item.TryGetProperty("name", out var nameElem))
                                {
                                    string? rawName = nameElem.GetString();
                                    if (!string.IsNullOrEmpty(rawName))
                                    {
                                        string cleanName = rawName.StartsWith("models/") ? rawName.Substring(7) : rawName;
                                        if (!models.Contains(cleanName) && !cleanName.Contains("embedding") && !cleanName.Contains("aqa"))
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
                        models.Sort();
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
                string reply = await TranslateTextAsync("Hello", "French", providerName, model, apiKey);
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
        public async Task<string> TranslateTextAsync(string text, string targetLang, string providerName, string model, string apiKey, Action<string>? onChunk = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(apiKey) && !providerName.Contains("Ollama") && !providerName.Contains("Local"))
            {
                throw new InvalidOperationException($"No API key provided for {providerName}. Please enter your key in the provider settings.");
            }

            string prompt = BuildPrompt(text, targetLang);
            var (type, baseUrl) = GetProviderInfo(providerName);

            // Small context window (4 recent messages) for tone consistency
            var recent = _contextManager.BuildContextMessages(prompt, mode: "translate");
            string fullPrompt = prompt;

            if (recent.Count > 1)
            {
                var contextParts = recent.Take(recent.Count - 1).Select(m => $"[{m.Role}]: {(m.Content.Length > 120 ? m.Content.Substring(0, 120) : m.Content)}");
                fullPrompt = "Context from previous messages (for tone/name consistency):\n" +
                             string.Join("\n", contextParts) + "\n\n---\nNow: " + prompt;
            }

            var messages = new List<ChatMessage> { new() { Role = "user", Content = fullPrompt } };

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

            return CleanReasoningOutput(translation);
        }

        public async Task<List<OcrTextSegment>> TranslateSegmentsAsync(List<OcrTextSegment> segments, string targetLang, string providerName, string model, string apiKey, CancellationToken cancellationToken = default)
        {
            if (segments == null || segments.Count == 0) return new List<OcrTextSegment>();

            // If only 1 segment, translate directly
            if (segments.Count == 1)
            {
                string tr = await TranslateTextAsync(segments[0].OriginalText, targetLang, providerName, model, apiKey, cancellationToken: cancellationToken);
                segments[0].TranslatedText = tr.Trim();
                return segments;
            }

            // Batch translation prompt to preserve narrative dialogue context across lines
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"You are an expert game and visual novel translator. Translate each numbered line into {targetLang}.");
            sb.AppendLine("Preserve character tone and pacing. Keep each translation on its matching numbered line (e.g. 1. ... 2. ...). Do NOT output original text, explanations, or notes.");
            sb.AppendLine();
            for (int i = 0; i < segments.Count; i++)
            {
                sb.AppendLine($"{i + 1}. {segments[i].OriginalText}");
            }

            try
            {
                string reply = await TranslateTextAsync(sb.ToString(), targetLang, providerName, model, apiKey, cancellationToken: cancellationToken);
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
                    if (translatedMap.TryGetValue(i, out var tr) && !string.IsNullOrWhiteSpace(tr))
                    {
                        segments[i].TranslatedText = tr;
                    }
                    else if (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]))
                    {
                        segments[i].TranslatedText = lines[i].Trim();
                    }
                    else
                    {
                        segments[i].TranslatedText = segments[i].OriginalText;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"TranslateSegmentsAsync error: {ex.Message}");
                // Fallback: translate first segment or whole text
                string joined = string.Join(" ", segments.Select(s => s.OriginalText));
                string fallbackTr = await TranslateTextAsync(joined, targetLang, providerName, model, apiKey, cancellationToken: cancellationToken);
                if (segments.Count > 0)
                {
                    segments[0].TranslatedText = fallbackTr;
                }
            }

            return segments;
        }

        public static string CleanReasoningOutput(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;

            // Remove <think>...</think> reasoning blocks from DeepSeek-R1 / reasoning models
            int startIdx = text.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
            while (startIdx >= 0)
            {
                int endIdx = text.IndexOf("</think>", startIdx, StringComparison.OrdinalIgnoreCase);
                if (endIdx >= 0)
                {
                    text = text.Remove(startIdx, (endIdx + 8) - startIdx);
                }
                else
                {
                    text = text.Substring(0, startIdx);
                    break;
                }
                startIdx = text.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
            }

            return text.Trim();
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
                var sb = new StringBuilder();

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
                            var choices = doc.RootElement.GetProperty("choices");
                            if (choices.GetArrayLength() > 0)
                            {
                                var delta = choices[0].GetProperty("delta");
                                if (delta.TryGetProperty("content", out var contentElem))
                                {
                                    string? piece = contentElem.GetString();
                                    if (!string.IsNullOrEmpty(piece))
                                    {
                                        sb.Append(piece);
                                        onChunk?.Invoke(piece);
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                }

                return sb.ToString();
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
                var content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
                return content?.Trim() ?? string.Empty;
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
            var content = doc.RootElement.GetProperty("content")[0].GetProperty("text").GetString();
            return content?.Trim() ?? string.Empty;
        }

        private async Task<string> CallGeminiAsync(string baseUrl, string model, string apiKey, List<ChatMessage> messages, int maxTokens, CancellationToken cancellationToken = default)
        {
            var requestUri = $"{baseUrl.TrimEnd('/')}/models/{model}:generateContent?key={apiKey.Trim()}";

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
            var candidates = doc.RootElement.GetProperty("candidates");
            if (candidates.GetArrayLength() > 0)
            {
                var text = candidates[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString();
                return text?.Trim() ?? string.Empty;
            }

            return string.Empty;
        }

        // ===================== AI VISION OCR (Multimodal) =====================
        public static string BitmapToBase64(Bitmap image)
        {
            using var ms = new MemoryStream();
            image.Save(ms, ImageFormat.Png);
            return Convert.ToBase64String(ms.ToArray());
        }

        public static bool IsVisionCapableModel(string providerName, string model)
        {
            if (providerName.Contains("Gemini", StringComparison.OrdinalIgnoreCase)) return true;
            if (providerName.Contains("Claude", StringComparison.OrdinalIgnoreCase)) return true;
            if (model.Contains("4o", StringComparison.OrdinalIgnoreCase)) return true;
            if (model.Contains("vision", StringComparison.OrdinalIgnoreCase)) return true;
            if (model.Contains("llava", StringComparison.OrdinalIgnoreCase)) return true;
            if (model.Contains("gemini", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public (string providerName, string model, string apiKey)? FindBestVisionProvider(string currentProvider, string currentModel, string currentApiKey)
        {
            // 1. If active provider & model support vision and has key, use it
            if (IsVisionCapableModel(currentProvider, currentModel) && !string.IsNullOrWhiteSpace(currentApiKey))
            {
                return (currentProvider, currentModel, currentApiKey);
            }

            // 2. Check Gemini in saved config (blazing fast, world-class Thai/multilingual vision)
            if (_configService.Config.Providers.TryGetValue("Gemini", out var geminiSettings) &&
                !string.IsNullOrWhiteSpace(geminiSettings.ApiKey))
            {
                string geminiModel = !string.IsNullOrEmpty(geminiSettings.SelectedModel) ? geminiSettings.SelectedModel : "gemini-2.5-flash";
                return ("Gemini", geminiModel, geminiSettings.ApiKey);
            }

            // 3. Check OpenAI in saved config (gpt-4o / gpt-4o-mini)
            if (_configService.Config.Providers.TryGetValue("OpenAI", out var openAiSettings) &&
                !string.IsNullOrWhiteSpace(openAiSettings.ApiKey))
            {
                string openAiModel = (!string.IsNullOrEmpty(openAiSettings.SelectedModel) && openAiSettings.SelectedModel.Contains("4o"))
                    ? openAiSettings.SelectedModel : "gpt-4o-mini";
                return ("OpenAI", openAiModel, openAiSettings.ApiKey);
            }

            // 4. Check Claude in saved config
            if (_configService.Config.Providers.TryGetValue("Claude", out var claudeSettings) &&
                !string.IsNullOrWhiteSpace(claudeSettings.ApiKey))
            {
                string claudeModel = !string.IsNullOrEmpty(claudeSettings.SelectedModel) ? claudeSettings.SelectedModel : "claude-3-5-haiku-20241022";
                return ("Claude", claudeModel, claudeSettings.ApiKey);
            }

            // 5. Check Ollama local vision
            if (currentProvider.Contains("Ollama", StringComparison.OrdinalIgnoreCase) ||
                _configService.Config.Providers.ContainsKey("Ollama (Local)"))
            {
                return ("Ollama (Local)", "llama3.2-vision:latest", "");
            }

            // 6. If current provider has a key, try it as fallback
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
                throw new InvalidOperationException("No vision-capable AI provider (Gemini, OpenAI GPT-4o, Claude) is configured. Please enter a Gemini or OpenAI API key in the sidebar.");
            }

            var (pName, pModel, pKey) = resolved.Value;
            var (type, baseUrl) = GetProviderInfo(pName);
            string base64Image = BitmapToBase64(image);

            string ocrPrompt = "Transcribe all visible text from this image accurately in its original language (including Thai, Japanese, Chinese, etc.). Output ONLY the raw transcribed text. Do not add any explanations, introductory text, comments, or markdown code blocks.";

            string rawResult = "";
            if (type == "gemini")
            {
                rawResult = await CallGeminiVisionAsync(baseUrl, pModel, pKey, ocrPrompt, base64Image, cancellationToken);
            }
            else if (type == "claude")
            {
                rawResult = await CallClaudeVisionAsync(baseUrl, pModel, pKey, ocrPrompt, base64Image, cancellationToken);
            }
            else // openai_compat (OpenAI, OpenRouter, Groq, Ollama)
            {
                rawResult = await CallOpenAiCompatVisionAsync(baseUrl, pModel, pKey, ocrPrompt, base64Image, cancellationToken);
            }

            return CleanOcrResult(rawResult);
        }

        public async Task<string> TranslateImageDirectAsync(Bitmap image, string targetLang, string providerName, string model, string apiKey, CancellationToken cancellationToken = default)
        {
            var resolved = FindBestVisionProvider(providerName, model, apiKey);
            if (resolved == null)
            {
                throw new InvalidOperationException("No vision-capable AI provider (Gemini, OpenAI GPT-4o, Claude) is configured. Please enter a Gemini or OpenAI API key in the sidebar.");
            }

            var (pName, pModel, pKey) = resolved.Value;
            var (type, baseUrl) = GetProviderInfo(pName);
            string base64Image = BitmapToBase64(image);

            string translatePrompt = $"You are an expert game and visual novel translator. " +
                                     $"Translate all visible dialogue text in this image directly into {targetLang}. " +
                                     $"Preserve the natural character tone and dialogue pacing. " +
                                     $"Output ONLY the translated text in {targetLang}. Do NOT output original text, commentary, quotes, or markdown code blocks.";

            string rawResult = "";
            if (type == "gemini")
            {
                rawResult = await CallGeminiVisionAsync(baseUrl, pModel, pKey, translatePrompt, base64Image, cancellationToken);
            }
            else if (type == "claude")
            {
                rawResult = await CallClaudeVisionAsync(baseUrl, pModel, pKey, translatePrompt, base64Image, cancellationToken);
            }
            else // openai_compat (OpenAI, OpenRouter, Groq, Ollama)
            {
                rawResult = await CallOpenAiCompatVisionAsync(baseUrl, pModel, pKey, translatePrompt, base64Image, cancellationToken);
            }

            return CleanReasoningOutput(CleanOcrResult(rawResult));
        }

        private async Task<string> CallGeminiVisionAsync(string baseUrl, string model, string apiKey, string prompt, string base64Image, CancellationToken cancellationToken = default)
        {
            string targetModel = model;
            if (string.IsNullOrWhiteSpace(targetModel) || targetModel.Contains("embedding"))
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
                                    mime_type = "image/png",
                                    data = base64Image
                                }
                            }
                        }
                    }
                },
                generationConfig = new
                {
                    maxOutputTokens = 800,
                    temperature = 0.1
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
                    var sb = new StringBuilder();
                    foreach (var part in parts.EnumerateArray())
                    {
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
                                    url = $"data:image/png;base64,{base64Image}"
                                }
                            }
                        }
                    }
                },
                max_tokens = 800,
                temperature = 0.1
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
                max_tokens = 800,
                temperature = 0.1,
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
                                    media_type = "image/png",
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
