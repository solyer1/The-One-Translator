using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace TheOneTranslator.Models
{
    public class ProviderSettings
    {
        [JsonPropertyName("api_key")]
        public string ApiKey { get; set; } = "";

        [JsonPropertyName("selected_model")]
        public string SelectedModel { get; set; } = "";
    }

    public class CustomProviderInfo
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = "openai_compat";

        [JsonPropertyName("base_url")]
        public string BaseUrl { get; set; } = "";

        [JsonPropertyName("default_model")]
        public string DefaultModel { get; set; } = "";

        [JsonPropertyName("models")]
        public List<string> Models { get; set; } = new();

        [JsonPropertyName("api_key")]
        public string ApiKey { get; set; } = "";

        [JsonPropertyName("selected_model")]
        public string SelectedModel { get; set; } = "";
    }

    public class ContextConfig
    {
        [JsonPropertyName("model_limit")]
        public int ModelLimit { get; set; } = 4000;

        [JsonPropertyName("max_response_tokens")]
        public int MaxResponseTokens { get; set; } = 800;

        [JsonPropertyName("mode_limits")]
        public Dictionary<string, int> ModeLimits { get; set; } = new()
        {
            { "chat", 1500 },
            { "translate", 600 }
        };

        [JsonPropertyName("enable_filtering")]
        public bool EnableFiltering { get; set; } = true;

        [JsonPropertyName("min_content_length")]
        public int MinContentLength { get; set; } = 3;

        [JsonPropertyName("enable_summary")]
        public bool EnableSummary { get; set; } = true;

        [JsonPropertyName("session_summaries")]
        public Dictionary<string, string> SessionSummaries { get; set; } = new();

        [JsonPropertyName("enable_mode_limits")]
        public bool EnableModeLimits { get; set; } = true;

        [JsonPropertyName("enable_response_reservation")]
        public bool EnableResponseReservation { get; set; } = true;

        [JsonPropertyName("temperature")]
        public double Temperature { get; set; } = 0.3;
    }

    public class ThemeSettings
    {
        [JsonPropertyName("bg")]
        public string Bg { get; set; } = "#0f0f1a";

        [JsonPropertyName("bg2")]
        public string Bg2 { get; set; } = "#1a1a2e";

        [JsonPropertyName("bg3")]
        public string Bg3 { get; set; } = "#16213e";

        [JsonPropertyName("accent")]
        public string Accent { get; set; } = "#6c63ff";

        [JsonPropertyName("accent2")]
        public string Accent2 { get; set; } = "#5a52e0";

        [JsonPropertyName("fg")]
        public string Fg { get; set; } = "#e8e8f0";

        [JsonPropertyName("fg2")]
        public string Fg2 { get; set; } = "#8888aa";

        [JsonPropertyName("green")]
        public string Green { get; set; } = "#00e5a0";

        [JsonPropertyName("red")]
        public string Red { get; set; } = "#ff5f6d";

        [JsonPropertyName("yellow")]
        public string Yellow { get; set; } = "#ffd166";

        [JsonPropertyName("blue")]
        public string Blue { get; set; } = "#5bc0eb";

        [JsonPropertyName("input_bg")]
        public string InputBg { get; set; } = "#0a0a14";

        [JsonPropertyName("accent_fade")]
        public bool AccentFade { get; set; } = true;

        [JsonPropertyName("accent_color2")]
        public string AccentColor2 { get; set; } = "#00e5a0";

        [JsonPropertyName("font_family")]
        public string FontFamily { get; set; } = "Segoe UI";

        [JsonPropertyName("font_size")]
        public int FontSize { get; set; } = 10;

        [JsonPropertyName("corner_radius")]
        public int CornerRadius { get; set; } = 12;

        [JsonPropertyName("background_preset")]
        public string BackgroundPreset { get; set; } = "Deep Space";

        [JsonPropertyName("custom_bg_enabled")]
        public bool CustomBgEnabled { get; set; } = false;

        [JsonPropertyName("custom_bg_start")]
        public string CustomBgStart { get; set; } = "#050510";

        [JsonPropertyName("custom_bg_end")]
        public string CustomBgEnd { get; set; } = "#0a0a25";

        [JsonPropertyName("custom_bg_gradient")]
        public bool CustomBgGradient { get; set; } = true;

        [JsonPropertyName("bg_image_path")]
        public string BgImagePath { get; set; } = "";

        [JsonPropertyName("bg_anim_speed")]
        public double BgAnimSpeed { get; set; } = 1.0;

        [JsonPropertyName("bg_particle_count")]
        public int BgParticleCount { get; set; } = 40;

        [JsonPropertyName("bg_particle_opacity")]
        public double BgParticleOpacity { get; set; } = 0.85;

        [JsonPropertyName("titlebar_hidden")]
        public bool TitlebarHidden { get; set; } = true;

        [JsonPropertyName("fx_overlay_enabled")]
        public bool FxOverlayEnabled { get; set; } = true;

        [JsonPropertyName("card_transparency")]
        public bool CardTransparency { get; set; } = true;

        [JsonPropertyName("bg_card_opacity")]
        public double BgCardOpacity { get; set; } = 0.72;

        [JsonPropertyName("last_language")]
        public string LastLanguage { get; set; } = "English";

        [JsonPropertyName("ocr_overlay_lifetime")]
        public int OcrOverlayLifetime { get; set; } = 8;

        [JsonPropertyName("ocr_show_copy_close")]
        public bool OcrShowCopyClose { get; set; } = true;

        [JsonPropertyName("sidebar_position")]
        public string SidebarPosition { get; set; } = "left";

        [JsonPropertyName("log_font_family")]
        public string LogFontFamily { get; set; } = "Cascadia Code";

        [JsonPropertyName("log_font_size")]
        public int LogFontSize { get; set; } = 10;
    }

    public class AppConfig
    {
        [JsonPropertyName("translate_hotkey")]
        public string TranslateHotkey { get; set; } = "Ctrl+Shift+S";

        [JsonPropertyName("mark_key")]
        public string MarkKey { get; set; } = "o";

        [JsonPropertyName("providers")]
        public Dictionary<string, ProviderSettings> Providers { get; set; } = new();

        [JsonPropertyName("custom_providers")]
        public Dictionary<string, CustomProviderInfo> CustomProviders { get; set; } = new();

        [JsonPropertyName("provider_models")]
        public Dictionary<string, List<string>> ProviderModels { get; set; } = new();

        [JsonPropertyName("custom_languages")]
        public Dictionary<string, string> CustomLanguages { get; set; } = new();

        [JsonPropertyName("theme")]
        public ThemeSettings Theme { get; set; } = new();

        [JsonPropertyName("custom_prompts")]
        public Dictionary<string, string> CustomPrompts { get; set; } = new();

        [JsonPropertyName("custom_presets")]
        public Dictionary<string, Dictionary<string, object>> CustomPresets { get; set; } = new();

        [JsonPropertyName("selected_prompt_name")]
        public string SelectedPromptName { get; set; } = "Default Translation";

        [JsonPropertyName("use_custom_prompt")]
        public bool UseCustomPrompt { get; set; } = false;

        [JsonPropertyName("translation_timeout_seconds")]
        public int TranslationTimeoutSeconds { get; set; } = 15;

        [JsonPropertyName("enable_ai_vision")]
        public bool EnableAiVision { get; set; } = false;

        [JsonPropertyName("auto_translate_interval_seconds")]
        public double AutoTranslateIntervalSeconds { get; set; } = 2.0;

        [JsonPropertyName("auto_translate_overlay_opacity")]
        public double AutoTranslateOverlayOpacity { get; set; } = 0.88;

        [JsonPropertyName("auto_translate_ghost_mode")]
        public bool AutoTranslateGhostMode { get; set; } = false;

        [JsonPropertyName("overlay_button_size")]
        public string OverlayButtonSize { get; set; } = "Normal";

        [JsonPropertyName("overlay_mask_mode")]
        public int OverlayMaskMode { get; set; } = 0;

        [JsonPropertyName("selected_provider")]
        public string SelectedProvider { get; set; } = "Mistral";

        [JsonPropertyName("auto_translate_screenshot_shield")]
        public bool AutoTranslateScreenshotShield { get; set; } = false;

        [JsonPropertyName("context_config")]
        public ContextConfig ContextConfig { get; set; } = new();
    }
}
