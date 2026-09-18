using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace TheOneTranslator.Models
{
    public class ChatMessage
    {
        [JsonPropertyName("role")]
        public string Role { get; set; } = "user"; // "user", "assistant", "system"

        [JsonPropertyName("content")]
        public string Content { get; set; } = "";

        [JsonIgnore]
        public DateTime Timestamp { get; set; } = DateTime.Now;

        [JsonIgnore]
        public bool IsUser => Role == "user";

        [JsonIgnore]
        public bool IsAssistant => Role == "assistant";

        [JsonIgnore]
        public bool IsSystem => Role == "system";
    }

    public class SessionsData
    {
        [JsonPropertyName("sessions")]
        public Dictionary<string, List<ChatMessage>> Sessions { get; set; } = new()
        {
            { "Default", new List<ChatMessage>() }
        };

        [JsonPropertyName("current_session")]
        public string CurrentSession { get; set; } = "Default";
    }
}
