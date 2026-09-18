import sys
import os

# ===================== PROVIDERS =====================
PROVIDERS = {
    "Mistral": {
        "type": "openai_compat",
        "base_url": "https://api.mistral.ai/v1",
        "models": ["mistral-large-latest", "mistral-small-latest", "open-mistral-7b"],
        "default_model": "mistral-large-latest",
        "api_key": "",
        "selected_model": "mistral-large-latest",
    },
    "OpenAI": {
        "type": "openai_compat",
        "base_url": "https://api.openai.com/v1",
        "models": ["gpt-4o", "gpt-4o-mini", "gpt-3.5-turbo"],
        "default_model": "gpt-4o-mini",
        "api_key": "",
        "selected_model": "gpt-4o-mini",
    },
    "DeepSeek": {
        "type": "openai_compat",
        "base_url": "https://api.deepseek.com/v1",
        "models": ["deepseek-chat", "deepseek-reasoner"],
        "default_model": "deepseek-chat",
        "api_key": "",
        "selected_model": "deepseek-chat",
    },
    "Claude": {
        "type": "claude",
        "base_url": "https://api.anthropic.com",
        "models": [
            "claude-3-5-haiku-20241022",
            "claude-3-5-sonnet-20241022",
            "claude-3-opus-20240229",
        ],
        "default_model": "claude-3-5-haiku-20241022",
        "api_key": "",
        "selected_model": "claude-3-5-haiku-20241022",
    },
    "Gemini": {
        "type": "gemini",
        "base_url": "https://generativelanguage.googleapis.com/v1beta",
        "models": ["gemini-2.0-flash", "gemini-1.5-flash", "gemini-1.5-pro"],
        "default_model": "gemini-2.0-flash",
        "api_key": "",
        "selected_model": "gemini-2.0-flash",
    },
}

# ===================== STATE =====================
is_running = False
translate_hotkey = "ctrl+shift+s"
mark_key = "o"
translate_hotkey_id = None
esc_hotkey_id = None
last_translation = ""

# ===================== SESSION STATE =====================
APP_MODE = "translate"   # "translate" | "chat"
SESSIONS = {}            # {name: [{"role": ..., "content": ...}, ...]}
CURRENT_SESSION = "Default"
CONTEXT_WINDOW = 8       # max recent messages to send as context (legacy fallback)

# ===================== CONTEXT MANAGER CONFIG =====================
CONTEXT_CONFIG = {
    # Token budget
    "model_limit": 4000,          # Hard ceiling of model's total context
    "max_response_tokens": 800,   # Tokens reserved for the AI's reply

    # Per-mode context budgets (tokens allowed for message history)
    "mode_limits": {
        "chat":      1500,   # Chat gets a larger history window
        "translate":  600,   # Translation only needs a small consistency window
    },

    # Message filtering
    "enable_filtering": True,     # Drop trivially short messages
    "min_content_length": 3,      # Messages with content <= this are skipped

    # Session summary
    "enable_summary": True,       # Prepend session summary as system message
    "session_summaries": {},      # {session_name: "summary string"}

    # Feature toggles
    "enable_mode_limits": True,   # Use per-mode limits; False = always use model_limit
    "enable_response_reservation": True,  # Subtract max_response_tokens from budget
}

# ===================== LANGUAGES =====================
DEFAULT_LANGUAGES = {
    "English": "eng", "Thai": "tha", "Japanese": "jpn", "Korean": "kor",
    "Chinese Simplified": "chi_sim", "Chinese Traditional": "chi_tra",
    "French": "fra", "German": "deu", "Spanish": "spa", "Russian": "rus",
    "Hebrew": "heb", "Arabic": "ara", "Vietnamese": "vie", "Indonesian": "ind",
    "Portuguese": "por", "Italian": "ita", "Dutch": "nld", "Polish": "pol",
    "Turkish": "tur", "Hindi": "hin",
}
LANGUAGES = dict(DEFAULT_LANGUAGES)

# ===================== PATHS =====================
if getattr(sys, "frozen", False):
    BASE_DIR = sys._MEIPASS
    CONFIG_PATH = os.path.join(os.path.dirname(sys.executable), "config.json")
    TESS_PATH = os.path.join(sys._MEIPASS, "tesseract", "tesseract.exe")
    SESSIONS_PATH = os.path.join(os.path.dirname(sys.executable), "sessions.json")
else:
    # Since src/state.py is inside src/, the project root directory is one level up
    BASE_DIR = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    CONFIG_PATH = os.path.join(BASE_DIR, "config.json")
    TESS_PATH = r"C:\Users\ASUS\Downloads\Homemad\Exe project\tesseract\tesseract.exe"
    SESSIONS_PATH = os.path.join(BASE_DIR, "sessions.json")

# ===================== THEME SYSTEM =====================
BACKGROUND_PRESETS = {
    "Deep Space": {
        "type": "particles",
        "bg_start": "#050520",
        "bg_end": "#1a1a4e",
        "particle_color": "#6c63ff",
        "particle_color2": "#00e5a0",
        "particle_count": 40,
        "anim_speed": 1.0,
        "particle_opacity": 0.85,
    },
    "Vaporwave": {
        "type": "vaporwave",
        "bg_start": "#0d001a",
        "bg_end": "#2d0040",
        "grid_color": "#ff00ff",
        "grid_color2": "#00ffff",
        "sun_color1": "#ff6ec7",
        "sun_color2": "#ff9d00",
        "particle_color": "#ff00ff",
        "particle_color2": "#00ffff",
        "particle_count": 30,
        "anim_speed": 0.8,
        "particle_opacity": 0.9,
        "scanline_opacity": 0.18,
        "glow_enabled": True,
    },
    "Sound Wave": {
        "type": "waves",
        "bg_start": "#050a0f",
        "bg_end": "#050a0f",
        "wave_color":  "#1a9fc0",
        "wave_color2": "#0d5f7a",
        "wave_color3": "#0a1520",
        "wave_layers": 4,
        "anim_speed": 1.0,
        "particle_opacity": 0.85,
        "particle_count": 0,
        "foam_color": "#e0f4ff",
    },
    "Aurora": {
        "type": "gradient_mesh",
        "bg_start": "#050d1a",
        "bg_end": "#0f0520",
        "colors": ["#00e5a0", "#6c63ff", "#ff5f6d", "#ffd166"],
        "anim_speed": 0.5,
        "particle_opacity": 0.6,
        "particle_count": 15,
    },
    "Grid": {
        "type": "grid",
        "bg_start": "#030310",
        "bg_end": "#08081e",
        "grid_color": "#1a1a4e",
        "accent_color": "#ff00ff",
        "particle_color": "#ff00ff",
        "particle_color2": "#00ffff",
        "anim_speed": 1.2,
        "particle_opacity": 0.9,
        "particle_count": 30,
    },
    "Solid Dark": {
        "type": "solid",
        "bg_start": "#0f0f1a",
        "bg_end": "#0f0f1a",
        "particle_count": 0,
        "anim_speed": 0,
        "particle_opacity": 0,
    },
    "Solid Gradient": {
        "type": "solid_gradient",
        "bg_start": "#0a0520",
        "bg_end": "#1a1a4e",
        "particle_count": 0,
        "anim_speed": 0,
        "particle_opacity": 0,
    },
}

BUILTIN_PRESET_NAMES = (
    "Particles", "Deep Space", "Vaporwave", "Midnight Ocean",
    "Aurora", "Neon City", "Animated Grid", "Solid Dark", "Solid Gradient",
)

DEFAULT_THEME = {
    "bg": "#0f0f1a",
    "bg2": "#1a1a2e",
    "bg3": "#16213e",
    "accent": "#6c63ff",
    "accent2": "#5a52e0",
    "fg": "#e8e8f0",
    "fg2": "#8888aa",
    "green": "#00e5a0",
    "red": "#ff5f6d",
    "yellow": "#ffd166",
    "blue": "#5bc0eb",
    "input_bg": "#0a0a14",
    "accent_fade": True,
    "accent_color2": "#00e5a0",
    "font_family": "Segoe UI",
    "font_size": 10,
    "corner_radius": 12,
    "background_preset": "Deep Space",
    "custom_bg_enabled": False,
    "custom_bg_start": "#050510",
    "custom_bg_end": "#0a0a25",
    "custom_bg_gradient": True,
    "bg_image_path": "",
    "bg_anim_speed": 1.0,
    "bg_particle_count": 40,
    "bg_particle_opacity": 0.85,
    "titlebar_hidden": True,
    "fx_overlay_enabled": True,
    "fx_over_log": False,
    "card_transparency": False,
    "bg_card_opacity": 0.72,
    "last_language": "English",
    "ocr_overlay_lifetime": 8,       # seconds before overlay auto-closes (0 = never)
    "ocr_show_copy_close": True,     # show Copy & Close / Keep Open buttons in overlay
    "sidebar_position": "left",      # "left" or "right"
}

THEME = dict(DEFAULT_THEME)

# Custom prompts
DEFAULT_PROMPT = "Detect the language of the following text and translate it to {target_lang}. Return only the translated text, no explanations or preamble:\n{text}"
CUSTOM_PROMPTS = {
    "Default Translation": DEFAULT_PROMPT,
    "Detailed Explanation": "Detect the language of this text and translate it to {target_lang}. After the translation, add a brief explanation of cultural context, nuances, or important terms. Format: [Translation]\n---\n[Explanation]\n{text}",
    "Casual/Natural": "Translate the following text to {target_lang} in a natural, casual conversational tone as if spoken between friends. Avoid formal or stiff phrasing:\n{text}",
    "Formal/Business": "Translate the following text to {target_lang} in a formal, professional business tone:\n{text}",
}
selected_prompt_name = "Default Translation"
use_custom_prompt = False
RAW_CONFIG = {}
