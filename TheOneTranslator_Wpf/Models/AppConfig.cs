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

        [JsonPropertyName("auto_adapt_theme_colors")]
        public bool AutoAdaptThemeColors { get; set; } = true;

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
        public int LogFontSize { get; set; } = 13;
    }

    public static class ThemePaletteHelper
    {
        public static void ApplyPresetPalette(ThemeSettings theme, string preset)
        {
            if (string.IsNullOrWhiteSpace(preset)) preset = "Deep Space";

            if (preset.Equals("Rainy Forest", StringComparison.OrdinalIgnoreCase) ||
                preset.Equals("Rain Forest", StringComparison.OrdinalIgnoreCase) ||
                preset.Equals("rainy_forest", StringComparison.OrdinalIgnoreCase) ||
                preset.IndexOf("Forest", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                theme.Bg = "#05130E";
                theme.Bg2 = "#0C241B";
                theme.Bg3 = "#123628";
                theme.Accent = "#10B981";
                theme.Accent2 = "#059669";
                theme.AccentColor2 = "#34D399";
                theme.InputBg = "#030C09";
                theme.Fg = "#ECFDF5";
                theme.Fg2 = "#6EE7B7";
                theme.Green = "#10B981";
                theme.Yellow = "#FBBF24";
                theme.Blue = "#34D399";
                return;
            }

            if (preset.Equals("Stormy Night", StringComparison.OrdinalIgnoreCase) ||
                preset.Equals("Stormy Night (Comfy Home)", StringComparison.OrdinalIgnoreCase) ||
                preset.Equals("stormy_night", StringComparison.OrdinalIgnoreCase) ||
                preset.IndexOf("Storm", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                theme.Bg = "#0A0B16";
                theme.Bg2 = "#161528";
                theme.Bg3 = "#241E3A";
                theme.Accent = "#F59E0B";
                theme.Accent2 = "#D97706";
                theme.AccentColor2 = "#EF4444";
                theme.InputBg = "#080811";
                theme.Fg = "#FFFBEB";
                theme.Fg2 = "#FCD34D";
                theme.Green = "#10B981";
                theme.Yellow = "#F59E0B";
                theme.Blue = "#60A5FA";
                return;
            }

            if (preset.Equals("Cyberpunk Tokyo Rain", StringComparison.OrdinalIgnoreCase) ||
                preset.Equals("Cyberpunk Rain", StringComparison.OrdinalIgnoreCase) ||
                preset.Equals("cyberpunk_tokyo", StringComparison.OrdinalIgnoreCase) ||
                preset.IndexOf("Cyber", StringComparison.OrdinalIgnoreCase) >= 0 ||
                preset.IndexOf("Tokyo", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                theme.Bg = "#070814";
                theme.Bg2 = "#101229";
                theme.Bg3 = "#1B1D42";
                theme.Accent = "#EC4899";
                theme.Accent2 = "#DB2777";
                theme.AccentColor2 = "#06B6D4";
                theme.InputBg = "#05060E";
                theme.Fg = "#FDF2F8";
                theme.Fg2 = "#38BDF8";
                theme.Green = "#06B6D4";
                theme.Yellow = "#F43F5E";
                theme.Blue = "#8B5CF6";
                return;
            }

            switch (preset)
            {

                case "Vaporwave":
                    theme.Bg = "#0D0221";
                    theme.Bg2 = "#1D0538";
                    theme.Bg3 = "#2E0854";
                    theme.Accent = "#FF2A85";
                    theme.Accent2 = "#C8005A";
                    theme.AccentColor2 = "#00F0FF";
                    theme.InputBg = "#080114";
                    theme.Fg = "#FFE4F3";
                    theme.Fg2 = "#00F0FF";
                    theme.Green = "#00F0FF";
                    theme.Yellow = "#FFB800";
                    theme.Blue = "#9D4EDD";
                    break;

                case "Aurora Borealis":
                    theme.Bg = "#030A14";
                    theme.Bg2 = "#071C2B";
                    theme.Bg3 = "#0D2C3F";
                    theme.Accent = "#00E5A0";
                    theme.Accent2 = "#00B880";
                    theme.AccentColor2 = "#5BC0EB";
                    theme.InputBg = "#02070D";
                    theme.Fg = "#E0F7FA";
                    theme.Fg2 = "#80DEEA";
                    theme.Green = "#00E5A0";
                    theme.Yellow = "#FFE66D";
                    theme.Blue = "#5BC0EB";
                    break;

                case "Sound Wave":
                    theme.Bg = "#0A0A1E";
                    theme.Bg2 = "#141432";
                    theme.Bg3 = "#1E1E46";
                    theme.Accent = "#7928CA";
                    theme.Accent2 = "#6020A0";
                    theme.AccentColor2 = "#0070F3";
                    theme.InputBg = "#060614";
                    theme.Fg = "#F5F5FA";
                    theme.Fg2 = "#9E9EB8";
                    theme.Green = "#00E5A0";
                    theme.Yellow = "#FFD166";
                    theme.Blue = "#0070F3";
                    break;

                case "Deep Space":
                default:
                    theme.Bg = "#0F0F1A";
                    theme.Bg2 = "#1A1A2E";
                    theme.Bg3 = "#16213E";
                    theme.Accent = "#6C63FF";
                    theme.Accent2 = "#5A52E0";
                    theme.AccentColor2 = "#00E5A0";
                    theme.InputBg = "#0A0A14";
                    theme.Fg = "#E8E8F0";
                    theme.Fg2 = "#8888AA";
                    theme.Green = "#00E5A0";
                    theme.Red = "#FF5F6D";
                    theme.Yellow = "#FFD166";
                    theme.Blue = "#5BC0EB";
                    break;
            }
        }
    }

    public class AppConfig
    {
        [JsonPropertyName("translate_hotkey")]
        public string TranslateHotkey { get; set; } = "Ctrl+Shift+S";

        [JsonPropertyName("auto_translate_hotkey")]
        public string AutoTranslateHotkey { get; set; } = "Ctrl+Shift+A";

        [JsonPropertyName("manga_studio_hotkey")]
        public string MangaStudioHotkey { get; set; } = "Ctrl+Shift+M";

        [JsonPropertyName("toggle_overlay_hotkey")]
        public string ToggleOverlayHotkey { get; set; } = "Ctrl+Shift+H";

        [JsonPropertyName("copy_translation_hotkey")]
        public string CopyTranslationHotkey { get; set; } = "Ctrl+Shift+C";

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
        public bool AutoTranslateScreenshotShield { get; set; } = true;

        [JsonPropertyName("context_config")]
        public ContextConfig ContextConfig { get; set; } = new();

        [JsonPropertyName("glossaries")]
        public Dictionary<string, Dictionary<string, string>> Glossaries { get; set; } = new();

        [JsonPropertyName("selected_glossary_name")]
        public string SelectedGlossaryName { get; set; } = "Limbus Company";

        [JsonPropertyName("enable_glossary")]
        public bool EnableGlossary { get; set; } = true;

        [JsonPropertyName("simple_mode")]
        public bool SimpleMode { get; set; } = false;

        [JsonPropertyName("ui_language")]
        public string UiLanguage { get; set; } = "en"; // "en" | "th"

        [JsonPropertyName("show_response_time")]
        public bool ShowResponseTime { get; set; } = true;
    }
}
