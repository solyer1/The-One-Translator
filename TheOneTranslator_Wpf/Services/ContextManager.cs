using System;
using System.Collections.Generic;
using System.Linq;
using TheOneTranslator.Models;

namespace TheOneTranslator.Services
{
    public class ContextManager
    {
        private readonly ConfigService _configService;

        public ContextManager(ConfigService configService)
        {
            _configService = configService;
        }

        public static int EstimateTokens(string text)
        {
            if (string.IsNullOrEmpty(text)) return 1;
            return Math.Max(1, text.Length / 4);
        }

        public int GetModeTokenLimit(string mode)
        {
            var cfg = _configService.Config.ContextConfig;
            if (!cfg.EnableModeLimits)
            {
                int limit = cfg.ModelLimit;
                if (cfg.EnableResponseReservation)
                {
                    limit -= cfg.MaxResponseTokens;
                }
                return Math.Max(limit, 100);
            }

            if (cfg.ModeLimits.TryGetValue(mode, out int modeLimit))
            {
                return modeLimit;
            }

            return mode == "chat" ? 1500 : 600;
        }

        public List<ChatMessage> BuildContextMessages(
            string newInput,
            string? sessionName = null,
            string mode = "chat",
            string? chatSystemPrompt = null)
        {
            var cfg = _configService.Config.ContextConfig;
            sessionName ??= _configService.SessionsData.CurrentSession;

            int maxTokens = GetModeTokenLimit(mode);

            // Get session history
            List<ChatMessage> history = new();
            if (_configService.SessionsData.Sessions.TryGetValue(sessionName, out var list))
            {
                history = new List<ChatMessage>(list);
            }

            // Filter out trivial/too-short messages if enabled
            if (cfg.EnableFiltering)
            {
                history = history.Where(m => (m.Content?.Trim().Length ?? 0) > cfg.MinContentLength).ToList();
            }

            // Reserve budget for newInput
            int inputTokens = EstimateTokens(newInput);
            int remainingTokens = maxTokens - inputTokens;
            if (remainingTokens < 1) remainingTokens = 1;

            // Reverse traversal: newest messages first until budget is exhausted
            var selected = new List<ChatMessage>();
            for (int i = history.Count - 1; i >= 0; i--)
            {
                var msg = history[i];
                int cost = EstimateTokens(msg.Content);
                if (cost > remainingTokens) break;
                selected.Add(msg);
                remainingTokens -= cost;
            }
            selected.Reverse();

            var result = new List<ChatMessage>();

            // Optional: Chat system prompt
            if (!string.IsNullOrEmpty(chatSystemPrompt))
            {
                result.Add(new ChatMessage { Role = "system", Content = chatSystemPrompt });
            }

            // Optional: Session Summary as system message
            if (cfg.EnableSummary && cfg.SessionSummaries.TryGetValue(sessionName, out string? summary) && !string.IsNullOrWhiteSpace(summary))
            {
                var summaryMsg = new ChatMessage { Role = "system", Content = $"[Session Summary] {summary.Trim()}" };
                result.Insert(0, summaryMsg);
            }

            // Append selected history
            result.AddRange(selected);

            // Append new user input at the end
            result.Add(new ChatMessage { Role = "user", Content = newInput });

            return result;
        }

        public void SetSessionSummary(string summary, string? sessionName = null)
        {
            sessionName ??= _configService.SessionsData.CurrentSession;
            _configService.Config.ContextConfig.SessionSummaries[sessionName] = summary.Trim();
            _configService.SaveConfig();
        }

        public string GetSessionSummary(string? sessionName = null)
        {
            sessionName ??= _configService.SessionsData.CurrentSession;
            return _configService.Config.ContextConfig.SessionSummaries.TryGetValue(sessionName, out var s) ? s : string.Empty;
        }
    }
}
