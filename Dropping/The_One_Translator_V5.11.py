import pyautogui
import pytesseract
import keyboard
import pyperclip
import threading
import time
import tkinter as tk
from tkinter import ttk, scrolledtext, colorchooser, font as tkfont
from PIL import Image, ImageEnhance, ImageOps, ImageFilter, ImageDraw, ImageTk
import sys
import os
import json
import requests
import math
import random
import ctypes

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
# All parameters are user-configurable. Modify values here or override via config.json.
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


# ===================== CONTEXT MANAGER =====================
def estimate_tokens(text: str) -> int:
    """Estimate token count. Always returns at least 1."""
    return max(1, int(len(text) / 4))


def get_mode_token_limit(mode: str | None = None) -> int:
    """Return the token budget for message history based on the current mode."""
    cfg = CONTEXT_CONFIG
    if not cfg.get("enable_mode_limits", True):
        limit = cfg.get("model_limit", 4000)
        if cfg.get("enable_response_reservation", True):
            limit -= cfg.get("max_response_tokens", 800)
        return max(limit, 100)

    mode = mode or APP_MODE
    mode_limits = cfg.get("mode_limits", {})
    return mode_limits.get(mode, 1000)


def build_context_messages(
    new_input: str,
    session_name: str | None = None,
    mode: str | None = None,
    chat_system_prompt: str | None = None,
) -> list[dict]:
    """
    Build a final message list for the AI API, respecting the token budget.

    Returns a list like:
        [{"role": "system", "content": summary},   # optional
         ...recent_messages_in_order...,
         {"role": "user", "content": new_input}]   # always last
    """
    cfg = CONTEXT_CONFIG
    session_name = session_name or CURRENT_SESSION
    mode = mode or APP_MODE

    # --- Token budget ---
    max_tokens = get_mode_token_limit(mode)

    # --- Session history ---
    history: list[dict] = list(SESSIONS.get(session_name, []))

    # --- Filter trivial messages ---
    min_len = cfg.get("min_content_length", 3) if cfg.get("enable_filtering", True) else 0
    history = [m for m in history if len(m.get("content", "").strip()) > min_len]

    # --- Reserve budget for new_input itself ---
    input_tokens = estimate_tokens(new_input)
    remaining = max_tokens - input_tokens
    if remaining < 1:
        remaining = 1  # Always let the new message through

    # --- Reverse traversal: newest first, stop when budget exhausted ---
    selected: list[dict] = []
    for msg in reversed(history):
        cost = estimate_tokens(msg.get("content", ""))
        if cost > remaining:
            break
        selected.append(msg)
        remaining -= cost

    # Restore chronological order
    selected.reverse()

    # --- Optional: chat system prompt (for chat mode) ---
    result: list[dict] = []
    if chat_system_prompt:
        result.append({"role": "system", "content": chat_system_prompt})

    # --- Optional: session summary as system message ---
    if cfg.get("enable_summary", True):
        summaries = cfg.get("session_summaries", {})
        summary = summaries.get(session_name, "")
        if summary.strip():
            summary_msg = {"role": "system", "content": f"[Session Summary] {summary}"}
            # Only add if not already added (avoid duplicate system messages)
            if not result:
                result.append(summary_msg)
            else:
                result.insert(0, summary_msg)

    # --- Assemble final list ---
    result.extend(selected)
    result.append({"role": "user", "content": new_input})
    return result


def set_session_summary(summary: str, session_name: str | None = None):
    """Store a persistent summary for the given session."""
    session_name = session_name or CURRENT_SESSION
    CONTEXT_CONFIG["session_summaries"][session_name] = summary.strip()


def get_session_summary(session_name: str | None = None) -> str:
    """Retrieve the summary for the given session."""
    session_name = session_name or CURRENT_SESSION
    return CONTEXT_CONFIG["session_summaries"].get(session_name, "")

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
else:
    BASE_DIR = os.path.dirname(os.path.abspath(__file__))
    CONFIG_PATH = os.path.join(os.path.dirname(__file__), "config.json")
    TESS_PATH = r"C:\Users\ASUS\Downloads\Homemad\Exe project\tesseract\tesseract.exe"

pytesseract.pytesseract.tesseract_cmd = TESS_PATH

# ===================== SESSIONS PATH =====================
if getattr(sys, "frozen", False):
    SESSIONS_PATH = os.path.join(os.path.dirname(sys.executable), "sessions.json")
else:
    SESSIONS_PATH = os.path.join(os.path.dirname(__file__), "sessions.json")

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

# ===================== CONFIG =====================
def load_config():
    global translate_hotkey, mark_key, LANGUAGES, THEME, CUSTOM_PROMPTS, selected_prompt_name, use_custom_prompt, RAW_CONFIG
    if not os.path.exists(CONFIG_PATH):
        return
    try:
        with open(CONFIG_PATH, "r", encoding="utf-8") as f:
            data = json.load(f)
        if isinstance(data, dict):
            RAW_CONFIG = dict(data)
        translate_hotkey = data.get("translate_hotkey", translate_hotkey)
        mark_key = data.get("mark_key", mark_key)
        LANGUAGES.update(data.get("custom_languages", {}))
        saved_theme = data.get("theme", {})
        THEME.update(saved_theme)
        # Ensure new fields have defaults
        THEME.setdefault("bg_anim_speed", 1.0)
        THEME.setdefault("bg_particle_count", 40)
        THEME.setdefault("bg_particle_opacity", 0.85)
        THEME.setdefault("bg_image_path", "")
        THEME.setdefault("custom_bg_gradient", True)
        THEME.setdefault("titlebar_hidden", True)
        THEME.setdefault("fx_overlay_enabled", True)
        THEME.setdefault("fx_over_log", False)
        THEME.setdefault("card_transparency", False)
        THEME.setdefault("bg_card_opacity", 0.72)
        THEME.setdefault("last_language", "English")
        THEME.setdefault("ocr_overlay_lifetime", 8)
        THEME.setdefault("ocr_show_copy_close", True)
        # Load custom providers
        for pname, pdata in data.get("custom_providers", {}).items():
            if pname not in PROVIDERS:
                PROVIDERS[pname] = dict(pdata)
                PROVIDERS[pname].setdefault("api_key", "")
                PROVIDERS[pname].setdefault("selected_model",
                    PROVIDERS[pname].get("default_model", ""))
        # Load per-provider model lists (allows adding new models to built-ins too)
        for pname, models in data.get("provider_models", {}).items():
            if pname in PROVIDERS and isinstance(models, list) and models:
                PROVIDERS[pname]["models"] = models
                if PROVIDERS[pname].get("selected_model") not in models:
                    PROVIDERS[pname]["selected_model"] = models[0]
        # Restore saved api keys for all providers (including custom)
        for pname, pdata in data.get("providers", {}).items():
            if pname in PROVIDERS:
                PROVIDERS[pname]["api_key"] = pdata.get("api_key", "")
                PROVIDERS[pname]["selected_model"] = pdata.get(
                    "selected_model", PROVIDERS[pname].get("default_model",
                    PROVIDERS[pname]["models"][0] if PROVIDERS[pname].get("models") else ""))
        saved_prompts = data.get("custom_prompts", {})
        CUSTOM_PROMPTS.update(saved_prompts)
        for pname, pdata in data.get("custom_presets", {}).items():
            if isinstance(pdata, dict):
                BACKGROUND_PRESETS[pname] = pdata
        selected_prompt_name = data.get("selected_prompt_name", "Default Translation")
        use_custom_prompt = data.get("use_custom_prompt", False)
        # Load context manager config (merge so new keys get defaults)
        saved_ctx = data.get("context_config", {})
        CONTEXT_CONFIG.update({k: v for k, v in saved_ctx.items() if k != "session_summaries"})
        CONTEXT_CONFIG["session_summaries"].update(saved_ctx.get("session_summaries", {}))
    except Exception as e:
        print(f"Config load failed: {e}")


def save_config():
    try:
        provider_data = {
            pname: {
                "api_key": pinfo.get("api_key", ""),
                "selected_model": pinfo.get("selected_model", pinfo["default_model"]),
            }
            for pname, pinfo in PROVIDERS.items()
        }
        custom_langs = {k: v for k, v in LANGUAGES.items() if k not in DEFAULT_LANGUAGES}
        payload = dict(RAW_CONFIG) if isinstance(RAW_CONFIG, dict) else {}
        payload.update({
            "translate_hotkey": translate_hotkey,
            "mark_key": mark_key,
            "providers": provider_data,
            "custom_providers": {
                pname: {k: v for k, v in pinfo.items() if k != "api_key"}
                for pname, pinfo in PROVIDERS.items()
                if pname not in ("Mistral", "OpenAI", "DeepSeek", "Claude", "Gemini")
            },
            "provider_models": {
                pname: pinfo.get("models", [])
                for pname, pinfo in PROVIDERS.items()
            },
            "custom_languages": custom_langs,
            "theme": THEME,
            "custom_prompts": CUSTOM_PROMPTS,
            "custom_presets": {
                k: v for k, v in BACKGROUND_PRESETS.items()
                if k not in BUILTIN_PRESET_NAMES
            },
            "selected_prompt_name": selected_prompt_name,
            "use_custom_prompt": use_custom_prompt,
            "context_config": CONTEXT_CONFIG,
        })
        with open(CONFIG_PATH, "w", encoding="utf-8") as f:
            json.dump(payload, f, indent=4)
    except Exception as e:
        print(f"Config save failed: {e}")


# ===================== SESSIONS =====================
def load_sessions():
    global SESSIONS, CURRENT_SESSION
    if not os.path.exists(SESSIONS_PATH):
        SESSIONS = {"Default": []}
        CURRENT_SESSION = "Default"
        return
    try:
        with open(SESSIONS_PATH, "r", encoding="utf-8") as f:
            data = json.load(f)
        SESSIONS = data.get("sessions", {"Default": []})
        CURRENT_SESSION = data.get("current_session", "Default")
        if CURRENT_SESSION not in SESSIONS:
            CURRENT_SESSION = next(iter(SESSIONS), "Default")
            SESSIONS.setdefault("Default", [])
    except Exception as e:
        print(f"Sessions load failed: {e}")
        SESSIONS = {"Default": []}
        CURRENT_SESSION = "Default"


def save_sessions():
    try:
        with open(SESSIONS_PATH, "w", encoding="utf-8") as f:
            json.dump({"sessions": SESSIONS, "current_session": CURRENT_SESSION}, f, indent=2)
    except Exception as e:
        print(f"Sessions save failed: {e}")


# ===================== FRIENDLY ERROR MESSAGES =====================
def friendly_error(exc, context=""):
    """Show a plain explanation first, then the raw error code in brackets for power users."""
    msg = str(exc)
    low = msg.lower()
    ctx_tag = f" [{context}]" if context else ""

    def _fmt(plain, raw=msg):
        short_raw = raw[:160]
        return f"{plain}{ctx_tag}\n   ↳ Technical detail: {short_raw}"

    # ── HTTP status codes ──
    for code, plain in [
        ("401", "❌ Wrong API key — double-check it in the provider card and click Save."),
        ("403", "❌ Access denied — your API key might not have permission for this model."),
        ("404", "❌ Model not found — the model name may be wrong or no longer available. Open ⚙ Providers to check."),
        ("429", "⚠️ Too many requests — you've hit the rate limit. Wait a few seconds and try again."),
        ("402", "❌ Payment required — your API account may have run out of credits. Top up at your provider's website."),
        ("500", "❌ The AI server had an internal error. This isn't your fault — try again in a moment."),
        ("502", "❌ Bad gateway — the AI server returned a bad response. Try again shortly."),
        ("503", "❌ The AI server is temporarily unavailable — possibly under heavy load. Try again in a minute."),
        ("504", "❌ The server took too long to respond. Check your internet or try a different model."),
    ]:
        if code in msg:
            return _fmt(plain)

    # ── Network problems ──
    if any(k in low for k in ("connection", "connectionerror", "network", "refused", "unreachable")):
        return _fmt("❌ Can't connect to the internet. Check your Wi-Fi or network connection and try again.")
    if any(k in low for k in ("timeout", "timed out", "read timed out")):
        return _fmt("❌ The request took too long and timed out. Try again — if it keeps happening, try a faster model.")
    if "ssl" in low or "certificate" in low:
        return _fmt("❌ Secure connection failed (SSL error). Your system clock may be wrong, or a VPN/firewall is interfering.")

    # ── API key issues ──
    if any(k in low for k in ("api key", "apikey", "invalid key", "unauthorized", "authentication")):
        return _fmt("❌ API key problem — make sure you pasted it correctly with no extra spaces, then click Save.")
    if "quota" in low or "exceeded" in low or "billing" in low:
        return _fmt("❌ You've used up your API credits. Log in to your AI provider's website to add more.")

    # ── Model issues ──
    if any(k in low for k in ("does not exist", "not found", "no such model")):
        return _fmt("❌ That model doesn't exist or isn't available. Open ⚙ Providers and check the model name.")

    # ── OCR / image ──
    if "tesseract" in low:
        return _fmt("❌ OCR (text reader) failed. Make sure Tesseract is installed correctly on your computer.")
    if any(k in low for k in ("screenshot", "capture", "region")):
        return _fmt("❌ Screenshot failed. Make sure the selected region is on a visible screen and try again.")

    # ── JSON / parse errors ──
    if any(k in low for k in ("json", "decode", "parse", "expecting value")):
        return _fmt("❌ The AI returned something unexpected. This sometimes happens with rate limits — try again.")

    # ── File / permission errors ──
    if any(k in low for k in ("permission", "access is denied", "file not found", "no such file")):
        return _fmt("❌ File access error — the app couldn't read or write a file.")

    # ── Generic fallback — still show raw for power users ──
    if context:
        return f"❌ Something went wrong in {context}.\n   ↳ Technical detail: {msg[:200]}"
    return f"❌ Unexpected error.\n   ↳ Technical detail: {msg[:200]}"


def session_messages(mode: str | None = None, new_input: str = "") -> list[dict]:
    """Return context-limited messages for the current session using the context manager."""
    if new_input:
        return build_context_messages(new_input, mode=mode)
    # Legacy path: just return recent history without injecting new_input
    cfg = CONTEXT_CONFIG
    max_tokens = get_mode_token_limit(mode)
    history = list(SESSIONS.get(CURRENT_SESSION, []))
    min_len = cfg.get("min_content_length", 3) if cfg.get("enable_filtering", True) else 0
    history = [m for m in history if len(m.get("content", "").strip()) > min_len]
    selected: list[dict] = []
    remaining = max_tokens
    for msg in reversed(history):
        cost = estimate_tokens(msg.get("content", ""))
        if cost > remaining:
            break
        selected.append(msg)
        remaining -= cost
    selected.reverse()
    return selected


def session_add_message(role, content):
    """Append a message to the current session and save."""
    SESSIONS.setdefault(CURRENT_SESSION, []).append({"role": role, "content": content})
    save_sessions()


# ===================== AI TRANSLATION =====================
def build_prompt(text, target_lang):
    global selected_prompt_name, use_custom_prompt
    if use_custom_prompt and selected_prompt_name in CUSTOM_PROMPTS:
        template = CUSTOM_PROMPTS[selected_prompt_name]
        return template.replace("{target_lang}", target_lang).replace("{text}", text)
    return DEFAULT_PROMPT.replace("{target_lang}", target_lang).replace("{text}", text)


def translate_text(text, target_lang, provider_name, model, api_key):
    prompt = build_prompt(text, target_lang)
    ptype = PROVIDERS[provider_name]["type"]
    base_url = PROVIDERS[provider_name]["base_url"]

    # Build context: use a small translate-mode context window for tone/name consistency
    recent = session_messages(mode="translate")
    if recent:
        context_note = "Context from previous messages (for tone/name consistency):\n"
        context_parts = [f"[{m['role']}]: {m['content'][:120]}" for m in recent[-4:]]
        full_prompt = context_note + "\n".join(context_parts) + "\n\n---\nNow: " + prompt
    else:
        full_prompt = prompt

    if ptype == "openai_compat":
        resp = requests.post(
            f"{base_url}/chat/completions",
            headers={"Authorization": f"Bearer {api_key}", "Content-Type": "application/json"},
            json={"model": model, "messages": [{"role": "user", "content": full_prompt}], "max_tokens": 1000},
            timeout=30,
        )
        resp.raise_for_status()
        return resp.json()["choices"][0]["message"]["content"].strip()

    elif ptype == "claude":
        resp = requests.post(
            f"{base_url}/v1/messages",
            headers={"x-api-key": api_key, "anthropic-version": "2023-06-01", "Content-Type": "application/json"},
            json={"model": model, "max_tokens": 1000, "messages": [{"role": "user", "content": full_prompt}]},
            timeout=30,
        )
        resp.raise_for_status()
        return resp.json()["content"][0]["text"].strip()

    elif ptype == "gemini":
        resp = requests.post(
            f"{base_url}/models/{model}:generateContent?key={api_key}",
            headers={"Content-Type": "application/json"},
            json={"contents": [{"parts": [{"text": full_prompt}]}], "generationConfig": {"maxOutputTokens": 1000}},
            timeout=30,
        )
        resp.raise_for_status()
        return resp.json()["candidates"][0]["content"]["parts"][0]["text"].strip()

    raise ValueError(f"Unknown provider type: {ptype}")


def chat_with_ai(user_message, provider_name, model, api_key, system_prompt=None):
    """Send a chat message using smart context management. Returns assistant reply."""
    session_add_message("user", user_message)
    # Use context manager: chat mode with large history window
    messages = build_context_messages(
        new_input=user_message,
        mode="chat",
        chat_system_prompt=system_prompt,
    )
    # The new user message is already the last item; strip it so we don't double-add
    # (session_add_message already logged it; build_context_messages appends it as final)
    # We need to remove duplicates: the history already has the user msg we just added,
    # AND build_context_messages appends it again at the end.
    # Fix: call build_context_messages BEFORE adding to session, then add after.
    # Re-build cleanly: remove the just-added user msg, rebuild, then re-add after reply.
    SESSIONS.setdefault(CURRENT_SESSION, []).pop()  # remove the user msg we just added
    messages = build_context_messages(
        new_input=user_message,
        mode="chat",
        chat_system_prompt=system_prompt,
    )
    # Now add the user message back to session for persistence
    session_add_message("user", user_message)

    ptype = PROVIDERS[provider_name]["type"]
    base_url = PROVIDERS[provider_name]["base_url"]

    # Strip system messages for providers that don't support them
    def strip_system(msgs):
        return [m for m in msgs if m.get("role") != "system"]

    if ptype == "openai_compat":
        resp = requests.post(
            f"{base_url}/chat/completions",
            headers={"Authorization": f"Bearer {api_key}", "Content-Type": "application/json"},
            json={"model": model, "messages": messages, "max_tokens": CONTEXT_CONFIG.get("max_response_tokens", 800)},
            timeout=30,
        )
        resp.raise_for_status()
        reply = resp.json()["choices"][0]["message"]["content"].strip()

    elif ptype == "claude":
        # Claude API: system message handled separately
        sys_msgs = [m["content"] for m in messages if m.get("role") == "system"]
        user_msgs = [m for m in messages if m.get("role") != "system"]
        payload = {
            "model": model,
            "max_tokens": CONTEXT_CONFIG.get("max_response_tokens", 800),
            "messages": user_msgs,
        }
        if sys_msgs:
            payload["system"] = "\n\n".join(sys_msgs)
        resp = requests.post(
            f"{base_url}/v1/messages",
            headers={"x-api-key": api_key, "anthropic-version": "2023-06-01", "Content-Type": "application/json"},
            json=payload,
            timeout=30,
        )
        resp.raise_for_status()
        reply = resp.json()["content"][0]["text"].strip()

    elif ptype == "gemini":
        # Convert to Gemini format (system messages not supported natively, prepend to first user msg)
        contents = []
        sys_text = " ".join(m["content"] for m in messages if m.get("role") == "system")
        for m in messages:
            if m.get("role") == "system":
                continue
            role = "user" if m["role"] == "user" else "model"
            text = m["content"]
            if sys_text and role == "user" and not contents:
                text = f"[System: {sys_text}]\n\n{text}"
                sys_text = ""  # only prepend once
            contents.append({"role": role, "parts": [{"text": text}]})
        resp = requests.post(
            f"{base_url}/models/{model}:generateContent?key={api_key}",
            headers={"Content-Type": "application/json"},
            json={"contents": contents, "generationConfig": {"maxOutputTokens": CONTEXT_CONFIG.get("max_response_tokens", 800)}},
            timeout=30,
        )
        resp.raise_for_status()
        reply = resp.json()["candidates"][0]["content"]["parts"][0]["text"].strip()
    else:
        raise ValueError(f"Unknown provider type: {ptype}")

    session_add_message("assistant", reply)
    return reply


# ===================== OCR =====================
def preprocess(img, scale=2):
    w, h = img.size
    img = img.resize((w * scale, h * scale), Image.LANCZOS)
    img = img.convert("L")
    img = ImageEnhance.Contrast(img).enhance(2.0)
    img = ImageEnhance.Sharpness(img).enhance(2.0)
    img = img.filter(ImageFilter.SHARPEN)
    return img


def smart_ocr(img):
    seen = set()
    codes = []
    for code in LANGUAGES.values():
        if code not in seen:
            seen.add(code)
            codes.append(code)
    ocr_langs = "+".join(codes)

    for psm in [6, 4, 3, 11]:
        text = pytesseract.image_to_string(img, lang=ocr_langs, config=f"--oem 3 --psm {psm}").strip()
        if text:
            return text
        inverted = ImageOps.invert(img)
        text = pytesseract.image_to_string(inverted, lang=ocr_langs, config=f"--oem 3 --psm {psm}").strip()
        if text:
            return text
        time.sleep(0.1)
    return ""


# ===================== ROUNDED WIDGET HELPERS =====================
def hex_to_rgb(h):
    h = h.lstrip("#")
    return tuple(int(h[i:i+2], 16) for i in (0, 2, 4))


def interpolate_color(c1, c2, t):
    r1, g1, b1 = hex_to_rgb(c1)
    r2, g2, b2 = hex_to_rgb(c2)
    return "#{:02x}{:02x}{:02x}".format(
        int(r1 + (r2 - r1) * t),
        int(g1 + (g2 - g1) * t),
        int(b1 + (b2 - b1) * t),
    )


def make_gradient_color(c1, c2, steps=10):
    return [interpolate_color(c1, c2, i / (steps - 1)) for i in range(steps)]


class RoundedFrame(tk.Canvas):
    """A canvas that draws a rounded rectangle as background."""
    INNER_PAD = 10

    def __init__(self, parent, radius=14, bg_outer=None, bg_inner=None,
                 border_color=None, border_width=1, gradient=False,
                 gradient_color2=None, **kwargs):
        bg_outer = bg_outer or THEME["bg"]
        bg_inner = bg_inner or THEME["bg2"]
        kwargs.pop("height", None)
        super().__init__(parent, bg=bg_outer, highlightthickness=0, **kwargs)
        self.radius = radius
        self.bg_inner = bg_inner
        self.bg_outer = bg_outer
        self.border_color = border_color or THEME["accent"]
        self.border_width = border_width
        self.gradient = gradient
        self.gradient_color2 = gradient_color2 or bg_inner
        self._inner_frame = tk.Frame(self, bg=bg_inner)
        self._inner_frame.bind("<Configure>", self._on_inner_resize)
        self.bind("<Configure>", self._redraw)

    def _on_inner_resize(self, event=None):
        self.after_idle(self._fit_canvas)

    def _fit_canvas(self):
        self._inner_frame.update_idletasks()
        ih = self._inner_frame.winfo_reqheight()
        pad = max(self.radius, self.INNER_PAD)
        needed = ih + pad * 2
        self.configure(height=max(needed, 40))

    def _redraw(self, event=None):
        self.delete("all")
        w, h = self.winfo_width(), self.winfo_height()
        if w < 4 or h < 4:
            return
        r = min(self.radius, w // 2, h // 2)
        bw = self.border_width if self.border_width > 0 else 0

        trans_pil = getattr(self, '_trans_pil', None) if THEME.get("card_transparency", False) else None

        if trans_pil is not None:
            try:
                from PIL import ImageDraw as _ID
                # Resize if canvas changed size
                if trans_pil.size != (w, h):
                    trans_pil = trans_pil.resize((w, h), Image.LANCZOS)

                # Build rounded-rect mask
                mask = Image.new("L", (w, h), 0)
                md = _ID.Draw(mask)
                md.rounded_rectangle([0, 0, w - 1, h - 1], radius=r, fill=255)

                # Composite: blended image inside rounded rect, bg_outer outside
                co_rgb = hex_to_rgb(self.bg_outer)
                base = Image.new("RGB", (w, h), co_rgb)
                base.paste(trans_pil.convert("RGB"), (0, 0), mask)

                photo = ImageTk.PhotoImage(base)
                self._fill_photo = photo   # prevent GC
                self.create_image(0, 0, anchor="nw", image=photo)
            except Exception:
                trans_pil = None  # fall through to solid

        if trans_pil is None:
            # --- Solid fill mode ---
            if self.gradient and w > 1 and h > 1:
                steps = max(h, 1)
                colors = make_gradient_color(self.bg_inner, self.gradient_color2, min(steps, 40))
                step_h = h / len(colors)
                for i, col in enumerate(colors):
                    y0 = int(i * step_h)
                    y1 = int((i + 1) * step_h) + 1
                    self.create_rectangle(r, y0, w - r, y1, fill=col, outline="")
                self.create_rectangle(0, r, r, h - r, fill=colors[0], outline="")
                self.create_rectangle(w - r, r, w, h - r, fill=colors[-1], outline="")

            self.create_arc(0, 0, r*2, r*2, start=90, extent=90, fill=self.bg_inner, outline="")
            self.create_arc(w-r*2, 0, w, r*2, start=0, extent=90, fill=self.bg_inner, outline="")
            self.create_arc(0, h-r*2, r*2, h, start=180, extent=90, fill=self.bg_inner, outline="")
            self.create_arc(w-r*2, h-r*2, w, h, start=270, extent=90, fill=self.bg_inner, outline="")
            self.create_rectangle(r, 0, w-r, h, fill=self.bg_inner, outline="")
            self.create_rectangle(0, r, w, h-r, fill=self.bg_inner, outline="")

        # Border (always on top)
        if self.border_color and self.border_width > 0:
            bw2 = self.border_width
            bc = self.border_color
            self.create_arc(bw2, bw2, r*2, r*2, start=90, extent=90, style="arc", outline=bc, width=bw2)
            self.create_arc(w-r*2, bw2, w-bw2, r*2, start=0, extent=90, style="arc", outline=bc, width=bw2)
            self.create_arc(bw2, h-r*2, r*2, h-bw2, start=180, extent=90, style="arc", outline=bc, width=bw2)
            self.create_arc(w-r*2, h-r*2, w-bw2, h-bw2, start=270, extent=90, style="arc", outline=bc, width=bw2)
            self.create_line(r, bw2, w-r, bw2, fill=bc, width=bw2)
            self.create_line(r, h-bw2, w-r, h-bw2, fill=bc, width=bw2)
            self.create_line(bw2, r, bw2, h-r, fill=bc, width=bw2)
            self.create_line(w-bw2, r, w-bw2, h-r, fill=bc, width=bw2)

        pad = max(r // 2 + bw + 2, self.INNER_PAD)
        self._inner_frame.place(
            x=pad, y=pad,
            width=max(1, w - pad * 2),
            height=max(1, h - pad * 2),
        )

    @property
    def inner(self):
        return self._inner_frame


# ===================== BACKGROUND CANVAS =====================
class AnimatedBackground(tk.Canvas):
    def __init__(self, parent, **kwargs):
        super().__init__(parent, highlightthickness=0, **kwargs)
        self.particles = []
        self.wave_offset = 0
        self.grid_offset = 0
        self.running = True
        self._bg_image = None
        self._photo = None
        self._user_bg_photo = None
        self._user_bg_image = None
        self.bind("<Configure>", self._on_resize)
        self._animate()

    def _on_resize(self, e=None):
        self._render_bg()

    def _load_user_bg(self):
        path = THEME.get("bg_image_path", "")
        if path and os.path.exists(path):
            try:
                w, h = self.winfo_width(), self.winfo_height()
                if w < 2 or h < 2:
                    return None
                img = Image.open(path).convert("RGB")
                img = img.resize((w, h), Image.LANCZOS)
                return img
            except Exception:
                pass
        return None

    def _render_bg(self):
        w = self.winfo_width()
        h = self.winfo_height()

        if w < 5 or h < 5:
         self.after(100, self._render_bg)
         return
        w, h = self.winfo_width(), self.winfo_height()
        if w < 2 or h < 2:
            return

        # User image background
        if THEME.get("bg_image_path"):
            user_img = self._load_user_bg()
            if user_img:
                overlay = Image.new("RGBA", (w, h), (0, 0, 0, 120))
                base = user_img.convert("RGBA")
                base = Image.alpha_composite(base, overlay)
                result = base.convert("RGB")
                self._update_canvas(result)
                return

        preset_name = THEME.get("background_preset", "Deep Space")
        preset = BACKGROUND_PRESETS.get(preset_name, BACKGROUND_PRESETS["Deep Space"])

        if THEME.get("custom_bg_enabled"):
            c1, c2 = THEME.get("custom_bg_start", "#050510"), THEME.get("custom_bg_end", "#0a0a25")
        else:
            c1 = preset.get("bg_start", "#050510")
            c2 = preset.get("bg_end", "#0a0a25")

        img = Image.new("RGB", (w, h))
        draw = ImageDraw.Draw(img)

        ptype = preset.get("type", "particles")

        if ptype == "solid":
            # Pure solid color, no animation
            r2, g2, b2 = hex_to_rgb(c1)
            img = Image.new("RGB", (w, h), (r2, g2, b2))

        elif ptype == "solid_gradient":
            # Static gradient, no animation
            for y in range(h):
                t = y / max(h - 1, 1)
                col = interpolate_color(c1, c2, t)
                r2, g2, b2 = hex_to_rgb(col)
                draw.line([(0, y), (w, y)], fill=(r2, g2, b2))

        elif ptype == "gradient_mesh":
            for y in range(h):
                t = y / max(h - 1, 1)
                col = interpolate_color(c1, c2, t)
                r2, g2, b2 = hex_to_rgb(col)
                draw.line([(0, y), (w, y)], fill=(r2, g2, b2))
            colors = preset.get("colors", ["#6c63ff"])
            for i, col in enumerate(colors):
                cx = int(w * (0.2 + 0.6 * (i / max(len(colors)-1, 1))))
                cy = int(h * (0.3 + 0.4 * math.sin(i * 1.5)))
                radius = int(min(w, h) * 0.35)
                cr2, cg2, cb2 = hex_to_rgb(col)
                for dr in range(radius, 0, -2):
                    alpha = int(18 * (1 - dr / radius))
                    overlay = Image.new("RGBA", (w, h), (0, 0, 0, 0))
                    od = ImageDraw.Draw(overlay)
                    od.ellipse([cx-dr, cy-dr, cx+dr, cy+dr], fill=(cr2, cg2, cb2, alpha))
                    base = img.convert("RGBA")
                    base = Image.alpha_composite(base, overlay)
                    img = base.convert("RGB")

        elif ptype in ("grid", "vaporwave"):
            for y in range(h):
                t = y / max(h - 1, 1)
                col = interpolate_color(c1, c2, t)
                r2, g2, b2 = hex_to_rgb(col)
                draw.line([(0, y), (w, y)], fill=(r2, g2, b2))
            if ptype == "grid":
                gc = hex_to_rgb(preset.get("grid_color", "#1a1a4e"))
                spacing = 40
                for x in range(0, w, spacing):
                    draw.line([(x, 0), (x, h)], fill=gc, width=1)
                for y2 in range(0, h, spacing):
                    draw.line([(0, y2), (w, y2)], fill=gc, width=1)
                ac = hex_to_rgb(preset.get("accent_color", "#ff00ff"))
                for x in range(0, w, spacing):
                    for y2 in range(0, h, spacing):
                        if random.random() > 0.92:
                            draw.ellipse([x-2, y2-2, x+2, y2+2], fill=ac)
            elif ptype == "vaporwave":
                # Bake the iconic sun into the static bg layer (PIL) so it shows through cards
                sun1_hex = preset.get("sun_color1", "#ff6ec7")
                sun2_hex = preset.get("sun_color2", "#ff9d00")
                gc1_hex  = preset.get("grid_color",  "#ff00ff")
                horizon  = int(h * 0.52)
                sun_cx = int(w * 0.90)   # move to right side
                sun_cy   = int(horizon * 0.62)
                sun_r    = int(min(w, h) * 0.18)

                # Outer glow rings (RGBA blend)
                img_rgba = img.convert("RGBA")
                glow_layer = Image.new("RGBA", (w, h), (0, 0, 0, 0))
                gd = ImageDraw.Draw(glow_layer)
                for gi in range(20, 0, -1):
                    gfrac = gi / 20.0
                    gr = int(sun_r * (1.0 + gfrac * 0.9))
                    ga = int(40 * (1.0 - gfrac))
                    sr, sg, sb = hex_to_rgb(sun1_hex)
                    gd.ellipse([sun_cx-gr, sun_cy-gr, sun_cx+gr, sun_cy+gr],
                               fill=(sr, sg, sb, ga))
                img_rgba = Image.alpha_composite(img_rgba, glow_layer)  

                # Main sun body gradient rings (bright, top to bottom color sweep)
                sun_layer = Image.new("RGBA", (w, h), (0, 0, 0, 0))
                sd = ImageDraw.Draw(sun_layer)
                steps = max(sun_r, 1)
                for si in range(steps, 0, -1):
                    t2 = 1.0 - si / steps
                    col = interpolate_color(sun2_hex, sun1_hex, t2)
                    cr2, cg2, cb2 = hex_to_rgb(col)
                    sd.ellipse([sun_cx-si, sun_cy-si, sun_cx+si, sun_cy+si],
                               fill=(cr2, cg2, cb2, 255))
                img_rgba = Image.alpha_composite(img_rgba, sun_layer)

                # Horizontal scanline stripes across the sun (iconic retro look)
                stripe_layer = Image.new("RGBA", (w, h), (0, 0, 0, 0))
                strd = ImageDraw.Draw(stripe_layer) 
                stripe_gap = max(8, sun_r // 9)
                for sy2 in range(sun_cy - sun_r + stripe_gap, sun_cy + sun_r, stripe_gap * 2):
                    # Only paint inside sun circle
                    half_chord = int(math.sqrt(max(0, sun_r**2 - (sy2 - sun_cy)**2)))
                    if half_chord > 0:
                        bg_r2, bg_g2, bg_b2 = hex_to_rgb(c1)
                        strd.rectangle([sun_cx - half_chord, sy2,
                                        sun_cx + half_chord, sy2 + max(1, stripe_gap//2)],
                                       fill=(bg_r2, bg_g2, bg_b2, 220))
                img_rgba = Image.alpha_composite(img_rgba, stripe_layer)

                # Horizon glow line baked in
                hg_layer = Image.new("RGBA", (w, h), (0, 0, 0, 0))
                hgd = ImageDraw.Draw(hg_layer)
                gc1r, gc1g, gc1b = hex_to_rgb(gc1_hex)
                for gw2 in range(8, 0, -2):
                    ga2 = int(160 * (gw2 / 8.0))
                    hgd.line([(0, horizon), (w, horizon)],
                             fill=(gc1r, gc1g, gc1b, ga2), width=gw2)
                img_rgba = Image.alpha_composite(img_rgba, hg_layer)

                img = img_rgba.convert("RGB")

        else:  # particles / waves
            if THEME.get("custom_bg_enabled") and not THEME.get("custom_bg_gradient", True):
                r2, g2, b2 = hex_to_rgb(c1)
                img = Image.new("RGB", (w, h), (r2, g2, b2))
            else:
                if ptype == "waves":
                    # Dark background for oscilloscope style
                    r2, g2, b2 = hex_to_rgb(c1)
                    img = Image.new("RGB", (w, h), (r2, g2, b2))
                    # Draw subtle grid into static bg
                    grid_col_hex = preset.get("wave_color3", "#051520")
                    try:
                        gc_rgb = hex_to_rgb(grid_col_hex)
                        # Slightly brighter than bg for grid
                        gc_bright = tuple(min(255, v + 20) for v in gc_rgb)
                        draw2 = ImageDraw.Draw(img)
                        grid_spacing_x = w // 10
                        grid_spacing_y = h // 8
                        for gx in range(0, w, grid_spacing_x):
                            draw2.line([(gx, 0), (gx, h)], fill=gc_bright, width=1)
                        for gy in range(0, h, grid_spacing_y):
                            draw2.line([(0, gy), (w, gy)], fill=gc_bright, width=1)
                    except Exception:
                        pass
                else:
                    for y in range(h):
                        t = y / max(h - 1, 1)
                        col = interpolate_color(c1, c2, t)
                        r2, g2, b2 = hex_to_rgb(col)
                        draw.line([(0, y), (w, y)], fill=(r2, g2, b2))

        self._update_canvas(img)

    def _update_canvas(self, img):
        self._photo = ImageTk.PhotoImage(img)
        self.create_image(0, 0, anchor="nw", image=self._photo, tags="bg")
        self.tag_lower("bg")
        self._bg_pil = img
        self._sync_transparent_widgets()

    def _px(self, img, x, y):
        """Sample pixel from PIL image, clamped to bounds, return hex colour."""
        iw, ih = img.size
        x = max(0, min(int(x), iw - 1))
        y = max(0, min(int(y), ih - 1))
        r, g, b = img.getpixel((x, y))
        return f"#{r:02x}{g:02x}{b:02x}"

    def _sync_transparent_widgets(self):
        """
        Transparency engine. Crops the composite PIL frame (bg + particles baked in)
        under each card, blends with the card fill color, applies a rounded-rect mask,
        stores as _trans_pil on the card, and calls _redraw() to render it.
        Also paints the content frame with the actual image region (fixes single-color gap bug).
        """
        try:
            composite = getattr(self, '_composite_pil', None)
            static = getattr(self, '_bg_pil', None)
            src = composite if composite is not None else static
            if src is None:
                return

            rx = self.winfo_rootx()
            ry = self.winfo_rooty()
            sw, sh = src.size

            card_transparent = THEME.get("card_transparency", False)
            card_opacity = float(THEME.get("bg_card_opacity", 0.72))

            def get_widget_region(w):
                """Return (wx, wy, ww, wh) of widget relative to bg_canvas."""
                try:
                    wx = w.winfo_rootx() - rx
                    wy = w.winfo_rooty() - ry
                    ww = w.winfo_width()
                    wh = w.winfo_height()
                    return wx, wy, ww, wh
                except Exception:
                    return None

            def sample_color(w):
                """Sample center pixel of bg under widget (fallback for frames)."""
                try:
                    wx, wy, ww, wh = get_widget_region(w)
                    if ww < 2 or wh < 2:
                        return None
                    x = max(0, min(wx + ww // 2, sw - 1))
                    y = max(0, min(wy + wh // 2, sh - 1))
                    r2, g2, b2 = static.getpixel((x, y)) if static else (0, 0, 0)
                    return f"#{r2:02x}{g2:02x}{b2:02x}"
                except Exception:
                    return None

            def crop_src(w):
                """Crop bg image region under widget."""
                try:
                    wx, wy, ww, wh = get_widget_region(w)
                    if ww < 2 or wh < 2:
                        return None
                    x0 = max(0, wx); y0 = max(0, wy)
                    x1 = min(sw, wx + ww); y1 = min(sh, wy + wh)
                    if x1 <= x0 or y1 <= y0:
                        return None
                    crop = src.crop((x0, y0, x1, y1)).convert("RGB")
                    if crop.size != (ww, wh):
                        crop = crop.resize((ww, wh), Image.NEAREST)
                    return crop
                except Exception:
                    return None

            def make_trans_pil(crop, card_hex, opacity, radius):
                """Blend card fill color over the bg crop, mask to rounded rect."""
                try:
                    from PIL import ImageDraw as _ID
                    cr, cg, cb = hex_to_rgb(card_hex)
                    overlay = Image.new("RGB", crop.size, (cr, cg, cb))
                    blended = Image.blend(crop, overlay, opacity)
                    mask = Image.new("L", crop.size, 0)
                    md = _ID.Draw(mask)
                    md.rounded_rectangle(
                        [0, 0, crop.width - 1, crop.height - 1],
                        radius=radius, fill=255)
                    return blended, mask
                except Exception:
                    return None, None

            # --- content frame: paint actual bg image region so gaps show the image ---
            try:
                wx, wy, ww, wh = get_widget_region(content)
                if ww > 2 and wh > 2:
                    content_crop = crop_src(content)
                    if content_crop is not None:
                        # Paint bg image as a photo on the content canvas
                        if not hasattr(content, '_is_canvas_bg'):
                            # Convert content frame to canvas if not already done
                            pass
                        # Use a PhotoImage placed on the bg_canvas to fill the content area
                        # The simplest fix: set content bg to dominant color of its region
                        # For image bg, use an averaged tile color per-row
                        # Actually: paint a PhotoImage directly onto bg_canvas at content coords
                        photo_key = '_content_bg_photo'
                        photo = ImageTk.PhotoImage(content_crop)
                        setattr(self, photo_key, photo)  # prevent GC
                        # Draw it on bg_canvas below everything
                        self.delete("content_gap_fill")
                        self.create_image(wx, wy, anchor="nw", image=photo, tags="content_gap_fill")
                        self.tag_lower("content_gap_fill")
                        self.tag_lower("bg")
                        # Set content frame bg to transparent-matching color
                        # Sample the 4 corners and average for a reasonable solid fallback
                        corners = []
                        for cx2, cy2 in [(wx, wy), (wx+ww-1, wy), (wx, wy+wh-1), (wx+ww-1, wy+wh-1)]:
                            x2c = max(0, min(int(cx2), sw-1))
                            y2c = max(0, min(int(cy2), sh-1))
                            corners.append(static.getpixel((x2c, y2c)) if static else (15,15,26))
                        ar = sum(c[0] for c in corners)//4
                        ag = sum(c[1] for c in corners)//4
                        ab = sum(c[2] for c in corners)//4
                        avg_col = f"#{ar:02x}{ag:02x}{ab:02x}"
                        content.configure(bg=avg_col)
            except NameError:
                return
            except Exception:
                pass

            # --- cards ---
            top_cards_info = [
                (prov_card, THEME["bg2"]),
                (ctrl_card, THEME["bg2"]),
                (prompt_card, THEME["bg2"]),
            ]
            if THEME.get("fx_over_log", False):
                top_cards_info.append((log_card, THEME["input_bg"]))

            for card, base_inner in top_cards_info:
                try:
                    col = sample_color(card)
                    if col and card.bg_outer != col:
                        card.bg_outer = col
                        card.configure(bg=col)

                    if card_transparent:
                        crop = crop_src(card)
                        if crop:
                            radius = card.radius
                            blended, mask = make_trans_pil(
                                crop, base_inner, card_opacity, radius)
                            if blended is not None:
                                # Store full blended image; _redraw applies mask
                                card._trans_pil = blended
                                card._trans_mask = mask
                                card._redraw()
                                # Inner frame bg = center pixel of blended
                                cw2, ch2 = blended.size
                                cpx = blended.getpixel((cw2//2, ch2//2))
                                blended_col = "#{:02x}{:02x}{:02x}".format(*cpx[:3])
                                card.bg_inner = blended_col
                                card._inner_frame.configure(bg=blended_col)
                                for child in card._inner_frame.winfo_children():
                                    try:
                                        cls = child.__class__.__name__
                                        if cls in ("Label","Frame","Checkbutton",
                                                   "Radiobutton","Canvas"):
                                            child.configure(bg=blended_col)
                                    except Exception:
                                        pass
                    else:
                        card._trans_pil = None
                        if hasattr(card, '_trans_mask'):
                            card._trans_mask = None
                        if card.bg_inner != base_inner:
                            card.bg_inner = base_inner
                            card._inner_frame.configure(bg=base_inner)
                            card._redraw()
                except Exception:
                    pass

            # log_card solid when fx_over_log is off
            if not THEME.get("fx_over_log", False):
                try:
                    log_card._trans_pil = None
                    if log_card.bg_outer != THEME["bg"]:
                        log_card.bg_outer = THEME["bg"]
                        log_card.configure(bg=THEME["bg"])
                    if log_card.bg_inner != THEME["input_bg"]:
                        log_card.bg_inner = THEME["input_bg"]
                        log_card._inner_frame.configure(bg=THEME["input_bg"])
                        log_card._redraw()
                except Exception:
                    pass

            # log_box tint
            if card_transparent and THEME.get("fx_over_log", False):
                try:
                    crop = crop_src(log_box)
                    if crop:
                        cr, cg, cb = hex_to_rgb(THEME["input_bg"])
                        overlay = Image.new("RGB", crop.size, (cr, cg, cb))
                        blended = Image.blend(crop, overlay, card_opacity)
                        cw2, ch2 = blended.size
                        cpx = blended.getpixel((cw2//2, ch2//2))
                        log_box.configure(bg="#{:02x}{:02x}{:02x}".format(*cpx[:3]))
                except Exception:
                    pass
            elif not card_transparent:
                try:
                    if log_box.cget("bg") != THEME["input_bg"]:
                        log_box.configure(bg=THEME["input_bg"])
                except Exception:
                    pass

            # --- status_frame ---
            try:
                col = sample_color(status_frame)
                if col:
                    status_frame.configure(bg=col)
                    for child in status_frame.winfo_children():
                        try:
                            cls = child.__class__.__name__
                            if cls in ("Label", "Frame"):
                                child.configure(bg=col)
                        except Exception:
                            pass
            except Exception:
                pass

        except Exception:
            pass

    def _get_anim_interval(self):
        speed = THEME.get("bg_anim_speed", 1.0)
        base = 50
        return max(16, int(base / max(speed, 0.1)))

    def _build_composite_pil(self):
        """
        Render the current animation frame into self._composite_pil.
        This combines the static bg image with the current particle/wave state
        drawn in PIL — giving a live image we can crop under cards without
        needing a screen grab (which can't see behind the cards).
        """
        bg = getattr(self, '_bg_pil', None)
        if bg is None:
            return
        w, h = bg.size
        if w < 2 or h < 2:
            return

        from PIL import ImageDraw as _ID
        frame = bg.copy()
        draw = _ID.Draw(frame)

        preset_name = THEME.get("background_preset", "Deep Space")
        preset = BACKGROUND_PRESETS.get(preset_name, BACKGROUND_PRESETS["Deep Space"])
        ptype = preset.get("type", "particles")

        if ptype in ("particles", "vaporwave", "grid"):
            for p in self.particles:
                s = max(1, int(p["size"]))
                x, y = int(p["x"]), int(p["y"])
                if 0 <= x <= w and 0 <= y <= h:
                    try:
                        r2, g2, b2 = hex_to_rgb(p["color"])
                        a = int(min(1.0, p.get("alpha", 0.8)) * 255)
                        # Draw a filled circle
                        draw.ellipse([x - s, y - s, x + s, y + s],
                                     fill=(r2, g2, b2))
                    except Exception:
                        pass

        elif ptype == "waves":
            # Oscilloscope waves: draw grid lines and the center composite wave into PIL
            wc1 = preset.get("wave_color",  "#1a7fa0")
            wc2_hex = preset.get("wave_color2", "#0d4f6b")
            grid_col_hex = preset.get("wave_color3", "#051520")
            speed = THEME.get("bg_anim_speed", 1.0)
            t = self.wave_offset * speed * 0.04
            cx_y = h // 2
            grid_spacing_x = w // 10
            grid_spacing_y = h // 8
            try:
                gc_rgb = hex_to_rgb(grid_col_hex)
                wc2_rgb = hex_to_rgb(wc2_hex)
                for gx in range(0, w, grid_spacing_x):
                    draw.line([(gx, 0), (gx, h)], fill=gc_rgb, width=1)
                for gy in range(0, h, grid_spacing_y):
                    draw.line([(0, gy), (w, gy)], fill=gc_rgb, width=1)
                # Center crosshair
                draw.line([(w//2, 0), (w//2, h)], fill=wc2_rgb, width=1)
                draw.line([(0, cx_y), (w, cx_y)], fill=wc2_rgb, width=1)
                # Draw main composite wave
                points_sum = []
                for x in range(0, w + 2, 3):
                    y_val = (
                        h * 0.28 * math.sin(x * 0.038 + t) +
                        h * 0.10 * math.sin(x * 0.072 + t * 1.4 + 2.3) +
                        h * 0.06 * math.sin(x * 0.110 + t * 1.9 + 0.4)
                    )
                    points_sum.append((x, int(cx_y + y_val)))
                if len(points_sum) >= 2:
                    draw.line(points_sum, fill=(255, 255, 255), width=2)
            except Exception:
                pass

        self._composite_pil = frame

    def _animate(self):
        if not self.running:
            return
        speed = THEME.get("bg_anim_speed", 1.0)
        self.wave_offset += speed
        self.grid_offset += speed
        self.delete("particle")
        self.delete("wave")
        self.delete("vwave")
        self.delete("grid_anim")

        preset_name = THEME.get("background_preset", "Deep Space")
        preset = BACKGROUND_PRESETS.get(preset_name, BACKGROUND_PRESETS["Deep Space"])
        ptype = preset.get("type", "particles")

        # Solid/gradient types have no animation
        if ptype not in ("solid", "solid_gradient"):
            if ptype == "particles":
                self._animate_particles(preset)
            elif ptype == "waves":
                self._animate_waves(preset)
            elif ptype == "vaporwave":
                self._animate_vaporwave(preset)
            elif ptype == "grid":
                self._animate_grid_glitch(preset)

        # Every frame: rebuild composite PIL and sync card transparency
        if THEME.get("card_transparency", False):
            self._build_composite_pil()
            self._trans_tick = getattr(self, '_trans_tick', 0) + 1
            if self._trans_tick >= 3:
                self._trans_tick = 0
                self._sync_transparent_widgets()

        self.after(self._get_anim_interval(), self._animate)

    def _get_particle_count(self, preset):
        return int(THEME.get("bg_particle_count", preset.get("particle_count", 40)))

    def _get_particle_opacity(self, preset):
        return float(THEME.get("bg_particle_opacity", preset.get("particle_opacity", 0.85)))

    def _animate_particles(self, preset):
        self.delete("particle")
        w, h = self.winfo_width(), self.winfo_height()
        if w < 2 or h < 2:
            return
        max_p = self._get_particle_count(preset)
        base_opacity = self._get_particle_opacity(preset)
        speed = THEME.get("bg_anim_speed", 1.0)

        while len(self.particles) < max_p:
            self.particles.append({
                "x": random.uniform(0, w), "y": random.uniform(0, h),
                "vx": random.uniform(-0.3, 0.3) * speed,
                "vy": random.uniform(-0.5, -0.1) * speed,
                "size": random.uniform(1, 3.5),
                "color": preset.get("particle_color", "#6c63ff") if random.random() > 0.5
                         else preset.get("particle_color2", "#00e5a0"),
                "alpha": random.uniform(0.3, base_opacity),
            })

        alive = []
        for p in self.particles:
            p["x"] += p["vx"]
            p["y"] += p["vy"]
            p["alpha"] -= 0.003 * speed
            if p["alpha"] > 0 and 0 <= p["x"] <= w:
                s = p["size"]
                self.create_oval(p["x"]-s, p["y"]-s, p["x"]+s, p["y"]+s,
                                  fill=p["color"], outline="", tags="particle")
                alive.append(p)
        self.particles = alive

    def _animate_waves(self, preset):
        """  — optimised for low CPU use.

        Key changes vs old version:
          • step=16 instead of 6  → ~2.7× fewer sin() calls and point coords
          • smooth=False          → Tkinter 'smooth' bezier resampling was very
                                    expensive; straight segments at step=16 look fine
          • dot grid drawn once   → cached on self._wave_dot_ids, only redrawn
                                    when canvas size changes (not every frame)
          • zero-crossing ovals   → removed (were iterating all points each frame)
        """
        self.delete("wave")
        w, h = self.winfo_width(), self.winfo_height()
        if w < 2 or h < 2:
            return

        speed    = THEME.get("bg_anim_speed", 1.0)
        t        = self.wave_offset * speed * 0.05
        wc2      = preset.get("wave_color2", "#0d4f6b")
        foam     = preset.get("foam_color",  "#ffffff")
        grid_col = preset.get("wave_color3", "#051520")

        cx_y          = h // 2
        grid_spacing_x = max(60, w // 12)
        grid_spacing_y = max(50, h // 10)

        # ── Static grid lines (cheap — just a handful of lines) ──────────────
        for gx in range(0, w, grid_spacing_x):
            self.create_line(gx, 0, gx, h, fill=grid_col, width=1, tags="wave")
        for gy in range(0, h, grid_spacing_y):
            self.create_line(0, gy, w, gy, fill=grid_col, width=1, tags="wave")

        # Crosshair
        self.create_line(w // 2, 0, w // 2, h,  fill=wc2, width=1, tags="wave")
        self.create_line(0, cx_y,  w, cx_y,      fill=wc2, width=1, tags="wave")

        # ── Wave: large step + no smooth = far fewer canvas operations ────────
        step = 16
        flat = []
        x = 0
        while x <= w + step:
            y = (
                h * 0.25 * math.sin(x * 0.035 + t) +
                h * 0.08 * math.sin(x * 0.080 + t * 1.4) +
                h * 0.03 * math.sin(x * 0.145 + t * 1.9 + 0.7)
            )
            flat.append(x)
            flat.append(int(cx_y + y))
            x += step

        if len(flat) >= 4:
            self.create_line(flat, fill=foam, width=2, smooth=False, tags="wave")

        self.tag_lower("wave")
        self.tag_raise("wave", "bg")
    def _animate_vaporwave(self, preset):
        """Vaporwave: animated perspective grid, stars, scanlines, neon particles.
        The iconic sun is baked into the PIL background (_render_bg) so it's always
        visible behind/through card UIs. We only animate elements on top.
        
        PERF: uses minimal canvas items —
          • Stars: single 1×1 rectangle per star (no ovals)
          • Scanlines: one stipple rectangle over the whole canvas (not per-row lines)
          • Particles: single oval per particle (no multi-pass glow)
          • Horizontal grid: 10 lines max
          • Vertical grid: integer math, no float line coords
        """
        self.delete("vwave")
        w, h = self.winfo_width(), self.winfo_height()
        if w < 2 or h < 2:
            return
        speed  = THEME.get("bg_anim_speed", 1.0)
        opacity = self._get_particle_opacity(preset)
        gc1 = preset.get("grid_color",  "#ff00ff")
        gc2 = preset.get("grid_color2", "#00ffff")
        # Invalidate color cache if grid colors changed
        prev = getattr(self, '_vw_last_colors', None)
        if prev != (gc1, gc2):
            self._vw_color_cache = {}
            self._vw_last_colors = (gc1, gc2)
        pc  = preset.get("particle_color",  "#ff00ff")
        pc2 = preset.get("particle_color2", "#00ffff")
        horizon   = int(h * 0.52)
        t_offset  = self.grid_offset * speed

        # ── Sun geometry (mirrors _render_bg) ────────────────────────────────
        sun_r  = int(min(w, h) * 0.18)
        sun_cx = int(w * 0.90)
        sun_cy = int(horizon * 0.62)

        # ── Star field: 1×1 rect per star — ~40× cheaper than ovals ─────────
        if not hasattr(self, '_vw_stars') or len(self._vw_stars) < 40:
            self._vw_stars = [
                (random.randint(0, w), random.randint(0, int(horizon * 0.92)),
                 random.uniform(0.5, 2.0), random.random())
                for _ in range(60)
            ]
        t_sin_base = t_offset * 0.07
        for sx, sy, sr, phase in self._vw_stars:
            twinkle = 0.4 + 0.6 * math.sin(t_sin_base + phase * 6.28)
            if twinkle > 0.3:
                col = gc2 if phase > 0.5 else "#ffffff"
                r2 = max(1, int(sr * twinkle))
                self.create_rectangle(sx - r2, sy - r2, sx + r2, sy + r2,
                                      fill=col, outline="", tags="vwave")

        # ── Pulsing glow rings around sun (2 ovals) ──────────────────────────
        pulse = 0.85 + 0.15 * math.sin(t_offset * 0.08)
        for gi in range(2, 0, -1):
            gr = int(sun_r * (1.30 + gi * 0.12) * pulse)
            stipple = "gray25" if gi > 1 else ""
            self.create_oval(sun_cx - gr, sun_cy - gr, sun_cx + gr, sun_cy + gr,
                             fill="", outline=gc1, width=1, tags="vwave", stipple=stipple)

        # ── Pre-cache interpolated colors so loops don't call it every frame ──
        # Horizontal: 10 steps between gc1↔gc2
        # Vertical:   21 steps between gc2↔gc1
        # Both caches are keyed (gc1, gc2, steps) and stored on self to survive
        # across frames — rebuilt only when colors change.
        def _get_color_cache(key, c_a, c_b, steps):
            cache = getattr(self, '_vw_color_cache', {})
            if key not in cache:
                cache[key] = [interpolate_color(c_a, c_b, i / max(steps - 1, 1))
                               for i in range(steps)]
                self._vw_color_cache = cache
            return cache[key]

        h_colors = _get_color_cache(('h', gc1, gc2, 10), gc1, gc2, 10)
        v_colors = _get_color_cache(('v', gc2, gc1, 21), gc2, gc1, 21)

        # ── Perspective horizontal lines (scrolling toward viewer) ───────────
        n_h     = 10
        floor_h = h - horizon
        scroll  = (t_offset * 1.5) / max(floor_h, 1)
        for i in range(n_h):
            t  = (i / n_h + scroll) % 1.0
            t2 = t ** 2.2
            y  = int(horizon + floor_h * t2)
            if y < horizon or y > h:
                continue
            col = h_colors[min(i, len(h_colors) - 1)]
            lw  = max(1, int(1 + t2 * 2))
            self.create_line(0, y, w, y, fill=col, width=lw, tags="vwave")

        # ── Vertical grid lines vanishing at horizon center ──────────────────
        vp_x = w // 2
        n_v  = 20
        for i in range(n_v + 1):
            bx  = int((i / n_v) * w)
            col = v_colors[i]
            self.create_line(vp_x, horizon, bx, h + 10,
                             fill=col, width=1, tags="vwave")

        # ── Horizon glow (2 lines) ────────────────────────────────────────────
        glow_pulse = int(4 + 3 * math.sin(t_offset * 0.12))
        self.create_line(0, horizon, w, horizon, fill=gc1, width=glow_pulse,            tags="vwave")
        self.create_line(0, horizon, w, horizon, fill=gc2, width=max(1, glow_pulse // 2), tags="vwave")

        # ── CRT scanlines: ONE stipple rectangle — ~180× fewer canvas items ──
        scanline_alpha = preset.get("scanline_opacity", 0.18)
        if scanline_alpha > 0.05:
            stipple = "gray12" if scanline_alpha < 0.25 else ("gray25" if scanline_alpha < 0.5 else "gray50")
            self.create_rectangle(0, 0, w, h,
                                  fill="#000000", outline="", stipple=stipple, tags="vwave")

        # ── Neon floating particles (single oval each) ────────────────────────
        max_p = self._get_particle_count(preset)
        while len(self.particles) < max_p:
            self.particles.append({
                "x":     random.uniform(0, w),
                "y":     random.uniform(0, horizon * 0.95),
                "vx":    random.uniform(-0.5, 0.5) * speed,
                "vy":    random.uniform(-0.6, -0.1) * speed,
                "size":  random.uniform(1.5, 3.5),
                "color": pc if random.random() > 0.5 else pc2,
                "alpha": random.uniform(0.4, opacity),
            })
        alive = []
        for p in self.particles:
            p["x"] += p["vx"]
            p["y"] += p["vy"]
            p["alpha"] -= 0.004 * speed
            if p["alpha"] > 0 and 0 <= p["x"] <= w:
                s = p["size"]
                self.create_oval(p["x"] - s, p["y"] - s,
                                 p["x"] + s, p["y"] + s,
                                 fill=p["color"], outline="", tags="vwave")
                alive.append(p)
        self.particles = alive

        # Keep vwave above bg image but below UI widgets
        self.tag_lower("vwave")
        self.tag_raise("vwave", "bg")
        

    def _animate_grid_glitch(self, preset):
        """Neon city grid with occasional glitch flicker and moving particles"""
        self.delete("grid_anim")
        w, h = self.winfo_width(), self.winfo_height()
        if w < 2 or h < 2:
            return
        speed = THEME.get("bg_anim_speed", 1.0)
        opacity = self._get_particle_opacity(preset)
        ac = preset.get("accent_color", "#ff00ff")
        pc = preset.get("particle_color", "#ff00ff")
        pc2 = preset.get("particle_color2", "#00ffff")
        # Glitch: random bright dots on grid intersections
        spacing = 40
        for x in range(0, w, spacing):
            for y in range(0, h, spacing):
                if random.random() > 0.97:
                    sz = random.randint(1, 4)
                    self.create_oval(x-sz, y-sz, x+sz, y+sz, fill=ac, outline="", tags="grid_anim")
        # Horizontal scan line sweep
        scan_y = int((self.grid_offset * speed * 2) % h)
        stipple = "" if opacity > 0.7 else "gray50"
        self.create_line(0, scan_y, w, scan_y, fill=ac, width=1, tags="grid_anim", stipple=stipple)
        # Particles
        max_p = self._get_particle_count(preset)
        while len(self.particles) < max_p:
            self.particles.append({
                "x": random.uniform(0, w), "y": random.uniform(0, h),
                "vx": random.uniform(-0.5, 0.5) * speed,
                "vy": random.uniform(-0.5, 0.5) * speed,
                "size": random.uniform(1, 2.5),
                "color": pc if random.random() > 0.5 else pc2,
                "alpha": random.uniform(0.4, opacity),
            })
        alive = []
        for p in self.particles:
            p["x"] += p["vx"]
            p["y"] += p["vy"]
            if not (0 <= p["x"] <= w and 0 <= p["y"] <= h):
                p["x"] = random.uniform(0, w)
                p["y"] = random.uniform(0, h)
            s = p["size"]
            self.create_oval(p["x"]-s, p["y"]-s, p["x"]+s, p["y"]+s,
                             fill=p["color"], outline="", tags="grid_anim")
            alive.append(p)
        self.particles = alive
        self.tag_lower("grid_anim")
        self.tag_lower("bg")


# ===================== ROOT WINDOW =====================
root = tk.Tk()
root.title("The One Translator v.3 - By Solyer")
root.geometry("1080x720")
root.configure(bg=THEME["bg"])
root.resizable(True, True)

def apply_titlebar_mode(hidden):
    hidden = bool(hidden)
    root.overrideredirect(hidden)
    root.update_idletasks()
    try:
        # Get the real HWND of the root window
        hwnd = ctypes.windll.user32.GetParent(root.winfo_id())
        if hwnd == 0:
            hwnd = root.winfo_id()
        GWL_EXSTYLE      = -20
        WS_EX_APPWINDOW  = 0x00040000
        WS_EX_TOOLWINDOW = 0x00000080
        SWP_NOMOVE       = 0x0002
        SWP_NOSIZE       = 0x0001
        SWP_NOZORDER     = 0x0004
        SWP_FRAMECHANGED = 0x0020
        exstyle = ctypes.windll.user32.GetWindowLongW(hwnd, GWL_EXSTYLE)
        if hidden:
            # Remove tool-window flag, add app-window flag → appears in taskbar
            exstyle = (exstyle | WS_EX_APPWINDOW) & ~WS_EX_TOOLWINDOW
        else:
            exstyle = exstyle & ~WS_EX_APPWINDOW & ~WS_EX_TOOLWINDOW
        ctypes.windll.user32.SetWindowLongW(hwnd, GWL_EXSTYLE, exstyle)
        # Flush the style change so Windows picks it up immediately
        ctypes.windll.user32.SetWindowPos(
            hwnd, 0, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_FRAMECHANGED
        )
    except Exception:
        pass
    root.withdraw()
    root.deiconify()

# Window drag support for custom titlebar
_drag_data = {"x": 0, "y": 0, "dragging": False}
def _start_drag(e):
    tags = e.widget.gettags("current") if hasattr(e.widget, "gettags") else ()
    if any(tag in ("btn_close", "btn_min", "btn_max") for tag in tags):
        _drag_data["dragging"] = False
        return
    _drag_data["x"] = e.x_root - root.winfo_x()
    _drag_data["y"] = e.y_root - root.winfo_y()
    _drag_data["dragging"] = True
def _do_drag(e):
    if _drag_data["dragging"]:
        root.geometry(f"+{e.x_root - _drag_data['x']}+{e.y_root - _drag_data['y']}")
def _stop_drag(e=None):
    _drag_data["dragging"] = False

# Load config early so theme is ready
load_config()
load_sessions()

# Re-apply titlebar setting after config load
apply_titlebar_mode(THEME.get("titlebar_hidden", True))

# ===================== TTK STYLE =====================
style = ttk.Style()
style.theme_use("clam")
for widget in ("TCombobox",):
    style.configure(widget,
        fieldbackground=THEME["input_bg"], background=THEME["bg2"],
        foreground=THEME["fg"], selectbackground=THEME["accent"],
        selectforeground=THEME["fg"], borderwidth=0, arrowcolor=THEME["fg2"],
    )
    style.map(widget, fieldbackground=[("readonly", THEME["input_bg"])])


def refresh_ttk_style():
    for widget in ("TCombobox",):
        style.configure(widget,
            fieldbackground=THEME["input_bg"], background=THEME["bg2"],
            foreground=THEME["fg"], selectbackground=THEME["accent"],
            selectforeground=THEME["fg"],
        )
        style.map(widget, fieldbackground=[("readonly", THEME["input_bg"])])


# ===================== FONT HELPERS =====================
AVAILABLE_FONTS_MONO = ["Cascadia Code", "Consolas", "Courier New", "Lucida Console", "Courier",
                        "Fira Code", "Source Code Pro", "Inconsolata", "JetBrains Mono", "Hack"]
AVAILABLE_FONTS_UI = ["Segoe UI", "Calibri", "Georgia", "Trebuchet MS", "Tahoma",
                       "Verdana", "Comic Sans MS", "Palatino", "Century Gothic", "Franklin Gothic Medium",
                       "Arial", "Times New Roman", "Garamond", "Gill Sans MT", "Cambria",
                       "Candara", "Constantia", "Corbel", "Ebrima", "Leelawadee UI",
                       "Yu Gothic UI", "Meiryo UI", "Microsoft JhengHei UI",
                       "Noto Sans", "Open Sans", "Lato", "Roboto", "Montserrat",
                       "Raleway", "Nunito", "Poppins", "Ubuntu", "Exo 2"]

def get_ui_font(size=None, bold=False):
    fam = THEME.get("font_family", "Segoe UI")
    sz = size or THEME.get("font_size", 10)
    return (fam, sz, "bold" if bold else "normal")

def get_log_font():
    fam = THEME.get("log_font_family", "Cascadia Code")
    sz = THEME.get("log_font_size", 10)
    return (fam, sz)


# Fonts known to cover Thai, Japanese, Chinese, Korean, Russian on Windows
_UNICODE_FONTS = [
    "Leelawadee UI",   # Thai + Latin (Windows 10+)
    "Leelawadee",      # Thai + Latin (older Windows)
    "Tahoma",          # Thai + most scripts (always on Windows)
    "Segoe UI",        # Wide Unicode coverage
    "Arial Unicode MS",
    "Noto Sans",
]

def _pick_unicode_font(size=10):
    """Return the first available Unicode-capable font on this system."""
    import tkinter.font as _tkf
    available = set(_tkf.families())
    for f in _UNICODE_FONTS:
        if f in available:
            return (f, size)
    return ("TkDefaultFont", size)  # absolute fallback


# ===================== HELPERS =====================
def lbl(parent, text, size=None, bold=False, color=None, bg=None, **kw):
    return tk.Label(parent, text=text, bg=bg or THEME["bg2"], fg=color or THEME["fg"],
                    font=get_ui_font(size, bold), **kw)


def styled_entry(parent, show=None, width=28, **kw):
    return tk.Entry(parent, bg=THEME["input_bg"], fg=THEME["fg"],
                    insertbackground=THEME["fg"], relief="flat",
                    font=get_ui_font(), show=show, width=width,
                    highlightthickness=1, highlightbackground=THEME["bg3"],
                    highlightcolor=THEME["accent"], **kw)


def styled_btn(parent, text, cmd, color=None, fg_col=None, size=None, radius=None, **kw):
    color = color or THEME["accent"]
    # Use theme corner radius if not explicitly given (cap at reasonable size)
    if radius is None:
        radius = min(THEME.get("corner_radius", 12), 14)
    fg_col = fg_col or THEME["fg"]
    font_tuple = get_ui_font(size, True)

    btn = RoundedButton(parent, text=text, command=cmd,
                        bg_color=color, fg_color=fg_col,
                        hover_color=THEME["accent2"],
                        radius=radius, font=font_tuple, **kw)
    return btn


class RoundedButton(tk.Canvas):
    """A canvas-based button with proper rounded corners."""
    def __init__(self, parent, text="", command=None,
                 bg_color=None, fg_color=None, hover_color=None,
                 radius=10, font=None, padx=10, pady=5, **kwargs):
        # Strip unsupported kwargs
        for k in ("relief", "cursor", "activebackground", "activeforeground"):
            kwargs.pop(k, None)
        super().__init__(parent, highlightthickness=0,
                         bg=self._get_parent_bg(parent), **kwargs)
        self._text = text
        self._command = command
        self._bg = bg_color or THEME["accent"]
        self._fg = fg_color or THEME["fg"]
        self._hover = hover_color or THEME["accent2"]
        self._radius = radius
        self._font = font or get_ui_font(None, True)
        self._padx = padx
        self._pady = pady
        self._hovered = False
        self._pressed = False

        # Measure text to set canvas size
        import tkinter.font as tkfont2
        try:
            f = tkfont2.Font(family=self._font[0], size=self._font[1],
                             weight=self._font[2] if len(self._font) > 2 else "normal")
            tw = f.measure(text)
            th = f.metrics("linespace")
        except Exception:
            tw, th = len(text) * 8, 14
        w = tw + padx * 2 + 2
        h = th + pady * 2 + 2
        self.configure(width=w, height=h)

        self.bind("<Configure>", self._draw)
        self.bind("<Enter>", self._on_enter)
        self.bind("<Leave>", self._on_leave)
        self.bind("<ButtonPress-1>", self._on_press)
        self.bind("<ButtonRelease-1>", self._on_release)
        self._draw()

    @staticmethod
    def _get_parent_bg(parent):
        try:
            return parent.cget("bg")
        except Exception:
            return THEME["bg"]

    def _current_color(self):
        if self._pressed:
            return THEME.get("accent2", self._hover)
        if self._hovered:
            return self._hover
        return self._bg

    def _draw(self, event=None):
        self.delete("all")
        w = self.winfo_width() or int(self.cget("width"))
        h = self.winfo_height() or int(self.cget("height"))
        if w < 2 or h < 2:
            return
        r = min(self._radius, w // 2, h // 2)
        c = self._current_color()
        # Draw rounded rectangle using polygon + arcs
        self.create_arc(0, 0, r*2, r*2, start=90, extent=90, fill=c, outline="")
        self.create_arc(w-r*2, 0, w, r*2, start=0, extent=90, fill=c, outline="")
        self.create_arc(0, h-r*2, r*2, h, start=180, extent=90, fill=c, outline="")
        self.create_arc(w-r*2, h-r*2, w, h, start=270, extent=90, fill=c, outline="")
        self.create_rectangle(r, 0, w-r, h, fill=c, outline="")
        self.create_rectangle(0, r, w, h-r, fill=c, outline="")
        self.create_text(w//2, h//2, text=self._text, fill=self._fg,
                         font=self._font, anchor="center")

    def _on_enter(self, e=None):
        self._hovered = True
        self.configure(cursor="hand2")
        self._draw()

    def _on_leave(self, e=None):
        self._hovered = False
        self._pressed = False
        self._draw()

    def _on_press(self, e=None):
        self._pressed = True
        self._draw()

    def _on_release(self, e=None):
        self._pressed = False
        self._draw()
        if self._command:
            self._command()

    def config(self, **kwargs):
        if "text" in kwargs:
            self._text = kwargs.pop("text")
        if "bg" in kwargs:
            self._bg = kwargs.pop("bg")
            self._draw()
        if "fg" in kwargs:
            self._fg = kwargs.pop("fg")
        if "font" in kwargs:
            self._font = kwargs.pop("font")
        if kwargs:
            try:
                super().config(**kwargs)
            except Exception:
                pass
        self._draw()

    configure = config


def get_accent():
    if THEME.get("accent_fade") and THEME.get("accent_color2"):
        return THEME["accent"]
    return THEME["accent"]


def _refresh_widget_tree(w, parent_bg=None):
    cls = w.__class__.__name__
    if cls.startswith("T") and cls not in ("Text",):
        for child in w.winfo_children():
            _refresh_widget_tree(child, parent_bg)
        return

    bg = parent_bg or THEME["bg"]
    font = get_ui_font()

    try:
        if cls == "Label":
            w.configure(bg=bg, font=font)
        elif cls == "Frame":
            w.configure(bg=bg)
        elif cls in ("Checkbutton", "Radiobutton"):
            w.configure(
                bg=bg, fg=THEME["fg"], selectcolor=THEME["bg3"],
                activebackground=bg, activeforeground=THEME["fg"], font=font
            )
        elif cls == "Button":
            w.configure(font=font)
        elif cls == "Entry":
            w.configure(
                bg=THEME["input_bg"], fg=THEME["fg"],
                insertbackground=THEME["fg"], font=font,
                highlightbackground=THEME["bg3"],
                highlightcolor=THEME["accent"],
            )
        elif cls == "Scale":
            w.configure(bg=bg, fg=THEME["fg"], troughcolor=THEME["bg2"])
        elif cls == "Listbox":
            w.configure(
                bg=THEME["input_bg"], fg=THEME["fg"],
                selectbackground=THEME["accent"], font=font
            )
        elif cls == "Text":
            w.configure(
                bg=THEME["input_bg"], fg=THEME["fg"],
                insertbackground=THEME["fg"], font=font
            )
        elif cls == "Spinbox":
            w.configure(
                bg=THEME["input_bg"], fg=THEME["fg"],
                buttonbackground=THEME["bg2"], font=font
            )
        elif cls == "Canvas":
            if w not in (bg_canvas,) and not isinstance(w, (RoundedButton, RoundedFrame)):
                w.configure(bg=bg)
    except Exception:
        pass

    # RoundedButton: update canvas outer bg to match parent, then redraw (keeps _bg color intact)
    if isinstance(w, RoundedButton):
        try:
            # Only sync the canvas outer bg so it blends with parent — do NOT touch _bg
            new_outer = w._get_parent_bg(w.master)
            if w.cget("bg") != new_outer:
                super(RoundedButton, w).config(bg=new_outer)
            w._draw()
        except Exception:
            pass

    # RoundedFrame: update inner bg and trigger redraw
    if isinstance(w, RoundedFrame):
        try:
            inner_bg = w.bg_inner
            w.bg_outer = THEME["bg"]
            w.border_color = THEME["accent"]
            if not THEME.get("card_transparency", False):
                w._inner_frame.configure(bg=inner_bg)
            w.event_generate("<Configure>")
        except Exception:
            pass

    for child in w.winfo_children():
        _refresh_widget_tree(child, bg if cls == "Frame" else parent_bg)


def refresh_all_widgets():
    """Re-apply theme colors and fonts to major widgets."""
    refresh_ttk_style()
    bg_canvas.configure(bg=THEME["bg"])
    root.configure(bg=THEME["bg"])
    try:
        main_frame.configure(bg=THEME["bg"])
    except Exception:
        pass
    content.configure(bg=THEME["bg"])
    status_frame.configure(bg=THEME["bg"])
    status_dot.configure(fg=THEME["green"])
    status_txt.configure(fg=THEME["green"])

    for card, inner_bg in [
        (prov_card, THEME["bg2"]),
        (ctrl_card, THEME["bg2"]),
        (prompt_card, THEME["bg2"]),
        (log_card, THEME["input_bg"]),
    ]:
        card.bg_inner = inner_bg
        card.bg_outer = THEME["bg"]
        card.border_color = THEME["accent"]
        card.radius = THEME.get("corner_radius", 12)
        # Only restore solid inner bg when transparency is off
        if not THEME.get("card_transparency", False):
            card._inner_frame.configure(bg=inner_bg)
        card.event_generate("<Configure>")
        for child in card.inner.winfo_children():
            _refresh_widget_tree(child, inner_bg)

    uf = _pick_unicode_font(THEME.get("log_font_size", 10))
    log_box.configure(font=uf,
                      bg=THEME["input_bg"], fg=THEME["fg"])
    log_box.tag_configure("info", foreground=THEME["fg2"])
    log_box.tag_configure("success", foreground=THEME["green"])
    log_box.tag_configure("error", foreground=THEME["red"])
    log_box.tag_configure("warn", foreground=THEME["yellow"])
    log_box.tag_configure("original",   foreground=THEME["blue"],  font=uf)
    log_box.tag_configure("translated", foreground=THEME["green"], font=uf)
    log_box.tag_configure("divider", foreground="#333355")

    for child in status_frame.winfo_children():
        _refresh_widget_tree(child, THEME["bg"])

    # Walk entire content tree to catch all RoundedButtons and other widgets
    for child in content.winfo_children():
        _refresh_widget_tree(child, THEME["bg"])

    root.after(50, lambda: header_canvas.event_generate("<Configure>"))
    root.after(100, bg_canvas._render_bg)


# ===================== ANIMATED BG =====================
bg_canvas = AnimatedBackground(root, bg=THEME["bg"])
bg_canvas.place(x=0, y=0, relwidth=1, relheight=1)


# ===================== MAIN SCROLL CONTAINER =====================
main_frame = tk.Frame(root, bg=THEME["bg"])
main_frame.place(relx=0.0, rely=0.0, relwidth=0.0, relheight=0.0)


# ===================== HEADER / CUSTOM TITLEBAR =====================
def make_gradient_header():
    hf = tk.Canvas(root, height=52, highlightthickness=0, bg=THEME["bg"])
    hf.place(relx=0.0, rely=0.0, relwidth=1.0, height=52)

    def draw_header(e=None):
        hf.delete("all")
        w = hf.winfo_width()
        if w < 2:
            return
        c1 = THEME["accent"]
        c2 = THEME.get("accent_color2", THEME["accent"]) if THEME.get("accent_fade") else THEME["accent"]
        steps = max(w, 1)
        step = max(1, w // 80)
        for i in range(0, w, step):
            t = i / max(w - 1, 1)
            col = interpolate_color(c1, c2, t)
            hf.create_rectangle(i, 0, i + step + 1, 52, fill=col, outline="")
        hf.create_rectangle(0, 0, w - 108, 52, fill="", outline="", tags="drag_zone")
        ff = THEME.get("font_family", "Segoe UI")
        hf.create_text(20, 26, text="The One Translator", anchor="w", tags="drag_zone",
                       fill="white", font=(ff, 15, "bold"))
        hf.create_text(188, 30, text="     version 4 By Solyer", anchor="w", tags="drag_zone",
                       fill="#ffffff", font=(ff, 10))

        # Window control buttons (only shown when titlebar is hidden)
        if THEME.get("titlebar_hidden", True):
            # Minimize
            hf.create_rectangle(w-100, 10, w-72, 42, fill="#1f2937", outline="", tags="btn_min")
            hf.create_text(w-86, 26, text="-", fill="white", font=(ff, 11), tags="btn_min")
            # Maximize
            hf.create_rectangle(w-68, 10, w-40, 42, fill="#1f2937", outline="", tags="btn_max")
            hf.create_text(w-54, 26, text="[]", fill="white", font=(ff, 10), tags="btn_max")
            # Close (ESC hint)
            hf.create_rectangle(w-36, 10, w-8, 42, fill="#b91c1c", outline="", tags="btn_close")
            hf.create_text(w-22, 26, text="X", fill="white", font=(ff, 11, "bold"), tags="btn_close")
        else:
            hf.create_text(w - 16, 26, text="ESC to quit", anchor="e",
                           fill="#c4b5fd", font=(ff, 9))
    def on_min(_e):
        _stop_drag()
        try:
            if root.overrideredirect():
                # overrideredirect blocks tkinter's iconify — use Win32 directly
                hwnd = ctypes.windll.user32.GetParent(root.winfo_id())
                if hwnd == 0:
                    hwnd = root.winfo_id()
                SW_MINIMIZE = 6
                ctypes.windll.user32.ShowWindow(hwnd, SW_MINIMIZE)
            else:
                root.iconify()
        except Exception:
            root.iconify()

    def on_max(_e):
        _stop_drag()
        try:
            if root.overrideredirect():
                hwnd = ctypes.windll.user32.GetParent(root.winfo_id())
                if hwnd == 0:
                    hwnd = root.winfo_id()
                SW_MAXIMIZE  = 3
                SW_RESTORE   = 9
                import ctypes.wintypes
                placement = ctypes.create_string_buffer(44)
                ctypes.windll.user32.GetWindowPlacement(hwnd, placement)
                # showCmd is at offset 8, UINT
                show_cmd = int.from_bytes(placement.raw[8:12], "little")
                SW_SHOWMAXIMIZED = 3
                if show_cmd == SW_SHOWMAXIMIZED:
                    ctypes.windll.user32.ShowWindow(hwnd, SW_RESTORE)
                else:
                    ctypes.windll.user32.ShowWindow(hwnd, SW_MAXIMIZE)
            else:
                if root.state() == "zoomed":
                    root.state("normal")
                else:
                    root.state("zoomed")
        except Exception:
            pass

    def on_close(_e):
        _stop_drag()
        root.destroy()

    hf.bind("<Configure>", draw_header)
    hf.tag_bind("drag_zone", "<ButtonPress-1>", _start_drag)
    hf.tag_bind("drag_zone", "<B1-Motion>", _do_drag)
    hf.tag_bind("drag_zone", "<ButtonRelease-1>", _stop_drag)
    hf.tag_bind("btn_min", "<Button-1>", on_min)
    hf.tag_bind("btn_max", "<Button-1>", on_max)
    hf.tag_bind("btn_close", "<Button-1>", on_close)
    root.after(100, draw_header)

    return hf

header_canvas = make_gradient_header()


# ===================== CONTENT AREA =====================
content = tk.Frame(root, bg=THEME["bg"])
# Centered panel so animated/image BG remains visible around it.
content.place(relx=0.5, rely=0.54, anchor="center", relwidth=0.74, relheight=0.88)


#  PROVIDER CARD 
prov_card = RoundedFrame(content, radius=THEME.get("corner_radius",12),
                          bg_outer=THEME["bg"], bg_inner=THEME["bg2"],
                          border_color=THEME["accent"], border_width=1,
                          gradient=THEME.get("accent_fade", False),
                          gradient_color2=THEME.get("bg3", "#16213e"),
                          height=90)
prov_card.pack(fill="x", pady=(0, 6))
pf = prov_card.inner
pf.configure(bg=THEME["bg2"])

tk.Label(pf, text="AI PROVIDER", bg=THEME["bg2"], fg=THEME["fg2"],
         font=get_ui_font(8, True)).grid(row=0, column=0, columnspan=7, sticky="w", pady=(0,4))

for col, text in enumerate(["Provider", "Model", "API Key"]):
    tk.Label(pf, text=text, bg=THEME["bg2"], fg=THEME["fg2"],
             font=get_ui_font(8)).grid(row=1, column=col*2, sticky="w", padx=(0, 4))

provider_var = tk.StringVar(value="Mistral")
provider_combo = ttk.Combobox(pf, textvariable=provider_var,
    values=list(PROVIDERS.keys()), state="readonly", width=13)
provider_combo.grid(row=2, column=0, sticky="w", pady=(2, 0))
tk.Frame(pf, bg=THEME["bg2"], width=12).grid(row=2, column=1)

model_var = tk.StringVar()
model_combo = ttk.Combobox(pf, textvariable=model_var, width=28, state="readonly")
model_combo.grid(row=2, column=2, sticky="w", pady=(2, 0))
tk.Frame(pf, bg=THEME["bg2"], width=12).grid(row=2, column=3)

api_key_entry = styled_entry(pf, show="*", width=34)
api_key_entry.grid(row=2, column=4, sticky="w", pady=(2, 0))

show_key_var = tk.BooleanVar(value=False)
def toggle_key_vis():
    api_key_entry.config(show="" if show_key_var.get() else "*")
tk.Checkbutton(pf, text="Show", variable=show_key_var, command=toggle_key_vis,
    bg=THEME["bg2"], fg=THEME["fg2"], activebackground=THEME["bg2"],
    activeforeground=THEME["fg"], selectcolor=THEME["bg2"], font=get_ui_font(9),
    cursor="hand2").grid(row=2, column=5, padx=(6, 0))

def save_provider_key():
    pname = provider_var.get()
    PROVIDERS[pname]["api_key"] = api_key_entry.get().strip()
    PROVIDERS[pname]["selected_model"] = model_var.get()
    save_config()
    log(f" Saved {pname}  {model_var.get()}", "success")

styled_btn(pf, "Save", save_provider_key, color="#0d7377", size=9).grid(row=2, column=6, padx=(10,0))
styled_btn(pf, "⚙ Providers", lambda: open_provider_manager(), color=THEME["bg3"], size=9).grid(row=2, column=7, padx=(6,0))

def on_provider_change(event=None):
    pname = provider_var.get()
    info = PROVIDERS[pname]
    model_combo["values"] = info["models"]
    model_var.set(info.get("selected_model", info["default_model"]))
    api_key_entry.delete(0, tk.END)
    api_key_entry.insert(0, info.get("api_key", ""))

provider_combo.bind("<<ComboboxSelected>>", on_provider_change)


#  CONTROLS CARD 
ctrl_card = RoundedFrame(content, radius=THEME.get("corner_radius",12),
                          bg_outer=THEME["bg"], bg_inner=THEME["bg2"],
                          border_color=THEME["accent"], border_width=1, height=80)
ctrl_card.pack(fill="x", pady=(0, 6))
cf = ctrl_card.inner
cf.configure(bg=THEME["bg2"])

tk.Label(cf, text="TRANSLATION SETTINGS", bg=THEME["bg2"], fg=THEME["fg2"],
         font=get_ui_font(8, True)).grid(row=0, column=0, columnspan=5, sticky="w", pady=(0,4))

for col, text in enumerate(["Target Language", "Translate Hotkey", "Mark Key", ""]):
    tk.Label(cf, text=text, bg=THEME["bg2"], fg=THEME["fg2"],
             font=get_ui_font(8)).grid(row=1, column=col, sticky="w", padx=(0 if col==0 else 12, 0))

lang_var = tk.StringVar(value=THEME.get("last_language", "English"))
lang_combo = ttk.Combobox(cf, textvariable=lang_var,
    values=list(LANGUAGES.keys()), state="readonly", width=20)
lang_combo.grid(row=2, column=0, sticky="w", pady=(2, 0))

def _on_lang_change(event=None):
    THEME["last_language"] = lang_var.get()
    save_config()
lang_combo.bind("<<ComboboxSelected>>", _on_lang_change)

translate_btn = styled_btn(cf, f"CTRL+SHIFT+S", lambda: change_translate_key(), color=THEME["bg3"], size=9)
translate_btn.grid(row=2, column=1, padx=(12, 0), pady=(2,0), sticky="w")

mark_btn = styled_btn(cf, "O", lambda: change_mark_key(), color=THEME["bg3"], size=9)
mark_btn.grid(row=2, column=2, padx=(12, 0), pady=(2,0), sticky="w")

styled_btn(cf, "+ Add Language", lambda: add_language_dialog(), color="#0369a1", size=9
           ).grid(row=2, column=3, padx=(20, 0), pady=(2,0), sticky="w")


#  PROMPT CARD 
prompt_card = RoundedFrame(content, radius=THEME.get("corner_radius",12),
                            bg_outer=THEME["bg"], bg_inner=THEME["bg2"],
                            border_color=THEME["accent"], border_width=1, height=110)
prompt_card.pack(fill="x", pady=(0, 6))
pmf = prompt_card.inner
pmf.configure(bg=THEME["bg2"])

tk.Label(pmf, text="PROMPT MODE", bg=THEME["bg2"], fg=THEME["fg2"],
         font=get_ui_font(8, True)).grid(row=0, column=0, columnspan=6, sticky="w", pady=(0,4))

use_prompt_var = tk.BooleanVar(value=use_custom_prompt)
prompt_mode_lbl = tk.Label(pmf, text="Mode:", bg=THEME["bg2"], fg=THEME["fg2"], font=get_ui_font(8))
prompt_mode_lbl.grid(row=1, column=0, sticky="w")

def make_radio(parent, text, var, value, bg=None):
    return tk.Radiobutton(parent, text=text, variable=var, value=value,
                          bg=bg or THEME["bg2"], fg=THEME["fg"],
                          activebackground=THEME["bg2"], activeforeground=THEME["fg"],
                          selectcolor=THEME["bg3"], font=get_ui_font(9), cursor="hand2")

rb_default = make_radio(pmf, "Default", use_prompt_var, False)
rb_default.grid(row=1, column=1, padx=(8,0), sticky="w")
rb_custom = make_radio(pmf, "Custom Prompt", use_prompt_var, True)
rb_custom.grid(row=1, column=2, padx=(8,0), sticky="w")

tk.Label(pmf, text="Select Prompt:", bg=THEME["bg2"], fg=THEME["fg2"],
         font=get_ui_font(8)).grid(row=1, column=3, padx=(20,4), sticky="w")

prompt_sel_var = tk.StringVar(value=selected_prompt_name)
prompt_combo = ttk.Combobox(pmf, textvariable=prompt_sel_var,
    values=list(CUSTOM_PROMPTS.keys()), state="readonly", width=24)
prompt_combo.grid(row=1, column=4, sticky="w")

styled_btn(pmf, "Edit Prompts", lambda: open_prompt_editor(), color=THEME["bg3"], size=9
           ).grid(row=1, column=5, padx=(10,0))

# Switch to Chat button in translate mode
def _switch_to_chat():
    mode_var.set("chat")
    _apply_mode("chat")
    _update_session_manager_mode()

switch_to_chat_btn = styled_btn(pmf, "💬 Chat Mode →", _switch_to_chat,
                                 color=THEME["accent"], size=9)
switch_to_chat_btn.grid(row=1, column=6, padx=(16, 0))

def on_prompt_select(event=None):
    global selected_prompt_name, use_custom_prompt
    selected_prompt_name = prompt_sel_var.get()
    use_custom_prompt = use_prompt_var.get()
    save_config()

prompt_combo.bind("<<ComboboxSelected>>", on_prompt_select)
use_prompt_var.trace("w", lambda *a: on_prompt_select())

# Prompt preview
preview_label = tk.Label(pmf, text="", bg=THEME["bg2"], fg=THEME["fg2"],
                          font=get_ui_font(8), wraplength=700, justify="left")
preview_label.grid(row=2, column=0, columnspan=6, sticky="w", pady=(4,0))

def update_prompt_preview(*args):
    name = prompt_sel_var.get()
    if name in CUSTOM_PROMPTS:
        preview = CUSTOM_PROMPTS[name][:100].replace("\n", " ")
        if len(CUSTOM_PROMPTS[name]) > 100:
            preview += "..."
        preview_label.config(text=f" {preview}")
prompt_combo.bind("<<ComboboxSelected>>", lambda e: (on_prompt_select(e), update_prompt_preview()))
root.after(200, update_prompt_preview)


# Mode variable (referenced by _apply_mode and chat panel)
mode_var = tk.StringVar(value=APP_MODE)

#  STATUS BAR 
status_frame = tk.Frame(content, bg=THEME["bg"])
status_frame.pack(fill="x", pady=(0, 4))

status_dot = tk.Label(status_frame, text="●", bg=THEME["bg"], fg=THEME["green"],
                       font=get_ui_font(11))
status_dot.pack(side="left")
status_txt = tk.Label(status_frame, text=" READY", bg=THEME["bg"], fg=THEME["green"],
                       font=get_ui_font(9))
status_txt.pack(side="left")

styled_btn(status_frame, " Copy Last", lambda: copy_last(), color=THEME["bg2"], size=9
           ).pack(side="right")
styled_btn(status_frame, " Clear", lambda: log_box.delete("1.0", tk.END), color=THEME["bg2"], size=9
           ).pack(side="right", padx=(0, 6))
styled_btn(status_frame, " Appearance", lambda: open_appearance(), color=THEME["bg3"], size=9
           ).pack(side="right", padx=(0, 6))
styled_btn(status_frame, "⚙ Context", lambda: open_context_settings(), color=THEME["bg3"], size=9
           ).pack(side="right", padx=(0, 6))
styled_btn(status_frame, "🗂 Sessions", lambda: open_session_manager(), color=THEME["accent"], size=9
           ).pack(side="right", padx=(0, 6))

# ── Help icon ──
help_btn = styled_btn(
    status_frame, " Guide ", lambda: open_help_guide(),
    color=THEME["green"], fg_col=THEME["bg"], size=9,
)
help_btn.pack(side="left", padx=(10, 0))


#  LOG BOX 
log_card = RoundedFrame(content, radius=THEME.get("corner_radius",12),
                         bg_outer=THEME["bg"], bg_inner=THEME["input_bg"],
                         border_color=THEME["accent"], border_width=1)
log_card.pack(fill="both", expand=True, pady=(0, 8))
log_box = scrolledtext.ScrolledText(
    log_card.inner, font=get_log_font(),
    bg=THEME["input_bg"], fg=THEME["fg"], insertbackground=THEME["fg"],
    relief="flat", padx=14, pady=10, wrap=tk.WORD,
)
log_box.pack(fill="both", expand=True)
log_box.tag_configure("info",       foreground=THEME["fg2"])
log_box.tag_configure("success",    foreground=THEME["green"])
log_box.tag_configure("error",      foreground=THEME["red"])
log_box.tag_configure("warn",       foreground=THEME["yellow"])
log_box.tag_configure("original",   foreground=THEME["blue"])
log_box.tag_configure("translated", foreground=THEME["green"])
log_box.tag_configure("divider",    foreground="#333355")

# Apply unicode-capable font to tags that display OCR/translated text.
# Done after window is ready so tkinter.font.families() is populated.
def _apply_unicode_font_to_log():
    uf = _pick_unicode_font(THEME.get("log_font_size", 10))
    log_box.tag_configure("original",   foreground=THEME["blue"],  font=uf)
    log_box.tag_configure("translated", foreground=THEME["green"], font=uf)
    # Also set as the widget default so info/error/etc messages render non-Latin fine
    log_box.configure(font=uf)
root.after(200, _apply_unicode_font_to_log)


def log(msg, tag="info"):
    log_box.insert(tk.END, msg + "\n", tag)
    log_box.see(tk.END)


def set_status(text, color):
    status_dot.config(fg=color)
    status_txt.config(text=" " + text, fg=color)


def copy_last():
    if last_translation:
        pyperclip.copy(last_translation)
        log(" Copied to clipboard.", "success")
    else:
        log("⚠️ Nothing to copy yet — translate something first, then click Copy.", "warn")



#  CHAT INPUT PANEL (visible only in chat mode) 
chat_panel = tk.Frame(content, bg=THEME["bg"])
# Not packed yet — shown/hidden by mode switch

# ── Chat header bar ──
chat_header = tk.Frame(chat_panel, bg=THEME["bg2"])
chat_header.pack(fill="x", pady=(0, 3))

chat_mode_lbl = tk.Label(chat_header, text="💬  CHAT MODE", bg=THEME["bg2"],
                          fg=THEME["accent"], font=get_ui_font(9, True))
chat_mode_lbl.pack(side="left", padx=10, pady=4)

chat_session_lbl = tk.Label(chat_header, text=f"Session: {CURRENT_SESSION}",
                              bg=THEME["bg2"], fg=THEME["fg2"], font=get_ui_font(9))
chat_session_lbl.pack(side="left", padx=(0, 10), pady=4)

# Context token budget badge
chat_ctx_lbl = tk.Label(chat_header, text="", bg=THEME["bg2"], fg=THEME["fg2"],
                          font=get_ui_font(8))
chat_ctx_lbl.pack(side="left", padx=(8, 0), pady=4)

def _update_chat_ctx_badge():
    limit = get_mode_token_limit("chat")
    chat_ctx_lbl.config(text=f"│ ctx: {limit} tokens")
root.after(300, _update_chat_ctx_badge)

# Switch back to translate button
def _switch_to_translate():
    mode_var.set("translate")
    _apply_mode()

styled_btn(chat_header, "← Translate Mode", _switch_to_translate,
           color=THEME["bg3"], size=9).pack(side="right", padx=8, pady=4)

# ── Session Memory row ──
chat_summary_frame = tk.Frame(chat_panel, bg=THEME["bg3"])
chat_summary_frame.pack(fill="x", pady=(0, 3))

tk.Label(chat_summary_frame, text="Session Memory:", bg=THEME["bg3"], fg=THEME["fg2"],
         font=get_ui_font(8, True)).pack(side="left", padx=(10, 4), pady=3)

chat_summary_entry = tk.Entry(chat_summary_frame, bg=THEME["input_bg"], fg=THEME["fg"],
                               insertbackground=THEME["fg"], relief="flat",
                               font=get_ui_font(9),
                               highlightthickness=1, highlightbackground=THEME["bg3"])
chat_summary_entry.pack(side="left", fill="x", expand=True, padx=(0, 6), pady=3)

def _save_chat_summary():
    summary = chat_summary_entry.get().strip()
    set_session_summary(summary)
    save_config()
    log(f" Session memory saved: {summary[:60]}{'...' if len(summary)>60 else ''}", "success")

def _load_chat_summary_display():
    """Refresh the summary entry to match the current session."""
    chat_summary_entry.delete(0, tk.END)
    chat_summary_entry.insert(0, get_session_summary())

styled_btn(chat_summary_frame, "Save", _save_chat_summary,
           color=THEME["accent"], size=8).pack(side="left", padx=(0, 8), pady=3)

# ── Input row ──
chat_input_frame = tk.Frame(chat_panel, bg=THEME["bg"])
chat_input_frame.pack(fill="x", pady=(0, 2))

chat_entry = tk.Text(chat_input_frame, height=3, font=get_ui_font(10),
                     bg=THEME["input_bg"], fg=THEME["fg"], insertbackground=THEME["fg"],
                     relief="flat", padx=10, pady=6, wrap=tk.WORD,
                     highlightthickness=1, highlightbackground=THEME["accent"])
chat_entry.pack(side="left", fill="both", expand=True, padx=(0, 6), pady=0)

def _send_chat():
    msg = chat_entry.get("1.0", tk.END).strip()
    if not msg:
        return
    pname = provider_var.get()
    model = model_var.get()
    api_key = api_key_entry.get().strip()
    if not api_key:
        log(f"❌ No API key entered for {pname} — paste your key in the provider bar above and click Save.", "error")
        return
    chat_entry.delete("1.0", tk.END)
    log(f" You: {msg}", "original")
    root.after(0, set_status, "THINKING...", THEME["yellow"])
    chat_send_btn.config(state="disabled")

    def _do():
        try:
            reply = chat_with_ai(msg, pname, model, api_key)
            log(f" AI: {reply}", "translated")
            log("-" * 50, "divider")
        except requests.exceptions.HTTPError as e:
            log(friendly_error(e, "Chat"), "error")
        except requests.exceptions.ConnectionError:
            log(friendly_error(Exception("connectionerror"), "Chat"), "error")
        except requests.exceptions.Timeout:
            log(friendly_error(Exception("timed out"), "Chat"), "error")
        except Exception as e:
            log(friendly_error(e, "Chat"), "error")
        finally:
            root.after(0, set_status, "READY", THEME["green"])
            root.after(0, lambda: chat_send_btn.config(state="normal"))

    threading.Thread(target=_do, daemon=True).start()

# Send button (tall, accent-colored, right side)
send_btn_frame = tk.Frame(chat_input_frame, bg=THEME["bg"])
send_btn_frame.pack(side="right", fill="y")

chat_send_btn = styled_btn(
    send_btn_frame,
    text="Send ▶",
    cmd=_send_chat,
    color=THEME["accent"],
    fg_col="white",
    size=10,
)
chat_send_btn.pack(fill="both", expand=True)

# Hover effect on send button
chat_send_btn.bind("<Enter>", lambda e: chat_send_btn.config(bg=THEME["accent2"]))
chat_send_btn.bind("<Leave>", lambda e: chat_send_btn.config(bg=THEME["accent"]))

# Enter to send, Shift+Enter for newline
chat_entry.bind("<Return>", lambda e: (_send_chat(), "break") if not (e.state & 0x1) else None)
chat_entry.bind("<Shift-Return>", lambda e: None)  # allow newline

tk.Label(chat_panel, text="Enter to send  •  Shift+Enter for newline",
         bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(8)).pack(anchor="w", padx=2)



# ===================== MODE SWITCH LOGIC =====================
def _update_session_manager_mode():
    """Update the mode badge in the session manager window if it's open."""
    global _session_win
    try:
        if _session_win is not None and _session_win.winfo_exists():
            # Walk all children to find Label widgets with "Mode:" text
            def _walk(w):
                for child in w.winfo_children():
                    if child.__class__.__name__ == "Label":
                        try:
                            if child.cget("text").startswith("Mode:"):
                                child.config(text=f"Mode: {APP_MODE.upper()}")
                        except Exception:
                            pass
                    _walk(child)
            _walk(_session_win)
    except Exception:
        pass


def _apply_mode(new_mode=None):
    global APP_MODE
    if new_mode:
        APP_MODE = new_mode
        mode_var.set(new_mode)
    else:
        APP_MODE = mode_var.get()

    is_chat = (APP_MODE == "chat")

    # Unpack everything that changes order, then repack in correct sequence.
    # This prevents translate cards from appearing below the log box on return.
    ctrl_card.pack_forget()
    prompt_card.pack_forget()
    log_card.pack_forget()
    chat_panel.pack_forget()

    if is_chat:
        # Chat mode: input bar at TOP, log (history) expands below
        chat_panel.pack(fill="x", pady=(2, 4))
        log_card.pack(fill="both", expand=True, pady=(0, 4))
        # Update session label in chat header
        chat_session_lbl.config(text=f"Session: {CURRENT_SESSION}")
        _load_chat_summary_display()
        _update_chat_ctx_badge()
        chat_entry.focus_set()
        log(f"── Chat mode  ·  Session: {CURRENT_SESSION} ──", "divider")
    else:
        # Translate mode: setting cards → log
        ctrl_card.pack(fill="x", pady=(0, 6))
        prompt_card.pack(fill="x", pady=(0, 6))
        log_card.pack(fill="both", expand=True, pady=(0, 8))
        log("── Translate mode active ──", "divider")

    _update_session_manager_mode()


# ===================== SESSION MANAGER WINDOW =====================
_session_win = None

def open_session_manager():
    global _session_win
    if _session_win is not None and _session_win.winfo_exists():
        _session_win.deiconify(); _session_win.lift(); _session_win.focus_force()
        return

    win = tk.Toplevel(root)
    _session_win = win
    win.title("Session Manager")
    win.geometry("1080x580")
    win.configure(bg=THEME["bg"])
    win.resizable(True, True)

    def _on_close():
        global _session_win
        _session_win = None
        win.destroy()
    win.protocol("WM_DELETE_WINDOW", _on_close)

    # ── Title ──
    hdr = tk.Frame(win, bg=THEME["accent"], height=48)
    hdr.pack(fill="x")
    hdr.pack_propagate(False)
    tk.Label(hdr, text="🗂  Session Manager", bg=THEME["accent"], fg="white",
             font=get_ui_font(13, True)).pack(side="left", padx=16, pady=10)

    # Mode badge on header
    mode_badge_var = tk.StringVar(value=f"Mode: {APP_MODE.upper()}")
    mode_badge = tk.Label(hdr, textvariable=mode_badge_var, bg=THEME["bg2"],
                           fg=THEME["green"], font=get_ui_font(9, True), padx=8, pady=4,
                           name="mode_badge_lbl")
    mode_badge.pack(side="right", padx=12, pady=10)

    body = tk.Frame(win, bg=THEME["bg"])
    body.pack(fill="both", expand=True, padx=0, pady=0)

    # ── Left panel: session list + controls ──
    left = tk.Frame(body, bg=THEME["bg2"], width=220)
    left.pack(side="left", fill="y", padx=0, pady=0)
    left.pack_propagate(False)

    tk.Label(left, text="SESSIONS", bg=THEME["bg2"], fg=THEME["fg2"],
             font=get_ui_font(8, True)).pack(anchor="w", padx=12, pady=(14, 4))

    # Session listbox
    sess_list = tk.Listbox(left, bg=THEME["input_bg"], fg=THEME["fg"],
                            selectbackground=THEME["accent"], selectforeground="white",
                            relief="flat", font=get_ui_font(10),
                            activestyle="none", borderwidth=0,
                            highlightthickness=0)
    sess_list.pack(fill="both", expand=True, padx=8, pady=(0, 4))

    def _rebuild_list(select_name=None):
        sess_list.delete(0, tk.END)
        for i, name in enumerate(SESSIONS.keys()):
            marker = "▶ " if name == CURRENT_SESSION else "   "
            sess_list.insert(tk.END, f"{marker}{name}")
            if name == (select_name or CURRENT_SESSION):
                sess_list.selection_clear(0, tk.END)
                sess_list.selection_set(i)
                sess_list.activate(i)

    _rebuild_list()

    def _get_selected_name():
        sel = sess_list.curselection()
        if not sel:
            return None
        raw = sess_list.get(sel[0]).strip()
        return raw.lstrip("▶").strip()

    # ── Session action buttons ──
    btn_row1 = tk.Frame(left, bg=THEME["bg2"])
    btn_row1.pack(fill="x", padx=8, pady=(0, 4))

    def _sm_new():
        global CURRENT_SESSION
        name = f"Session {len(SESSIONS)+1}"
        SESSIONS[name] = []
        CURRENT_SESSION = name
        save_sessions()
        _rebuild_list(name)
        _refresh_right()
        log(f" New session: {name}", "success")

    def _sm_delete():
        global CURRENT_SESSION
        name = _get_selected_name()
        if not name:
            return
        if len(SESSIONS) <= 1:
            log("⚠️ You can't delete the last session — create another one first, then delete this one.", "warn")
            return
        del SESSIONS[name]
        if CURRENT_SESSION == name:
            CURRENT_SESSION = next(iter(SESSIONS))
        save_sessions()
        _rebuild_list()
        _refresh_right()
        log(f" Session deleted: {name}", "success")

    styled_btn(btn_row1, "+ New", _sm_new, color=THEME["accent"], size=9).pack(side="left", padx=(0,4))
    styled_btn(btn_row1, "🗑 Delete", _sm_delete, color=THEME["red"], size=9).pack(side="left")

    # ── Right panel: session detail + history ──
    right = tk.Frame(body, bg=THEME["bg"])
    right.pack(side="left", fill="both", expand=True, padx=0, pady=0)

    # Session name editing row
    name_bar = tk.Frame(right, bg=THEME["bg3"])
    name_bar.pack(fill="x", padx=12, pady=(14, 6))

    tk.Label(name_bar, text="Name:", bg=THEME["bg3"], fg=THEME["fg2"],
             font=get_ui_font(9)).pack(side="left")
    name_entry = styled_entry(name_bar, width=22)
    name_entry.pack(side="left", padx=(6, 8))

    def _sm_rename():
        global CURRENT_SESSION
        old = _get_selected_name()
        new_name = name_entry.get().strip()
        if not old or not new_name or new_name == old:
            return
        if new_name in SESSIONS:
            log(f"⚠️ A session named '{new_name}' already exists — choose a different name.", "warn")
            return
        SESSIONS[new_name] = SESSIONS.pop(old)
        if CURRENT_SESSION == old:
            CURRENT_SESSION = new_name
        save_sessions()
        _rebuild_list(new_name)
        log(f" Renamed to: {new_name}", "success")

    styled_btn(name_bar, "Rename", _sm_rename, color=THEME["bg2"], size=9).pack(side="left")

    # ── Mode selector inside session manager ──
    mode_row = tk.Frame(right, bg=THEME["bg"])
    mode_row.pack(fill="x", padx=12, pady=(0, 8))

    tk.Label(mode_row, text="App Mode:", bg=THEME["bg"], fg=THEME["fg2"],
             font=get_ui_font(9)).pack(side="left")

    sm_mode_var = tk.StringVar(value=APP_MODE)

    def _make_mode_btn(parent, label, mode_val):
        def _set():
            sm_mode_var.set(mode_val)
            mode_var.set(mode_val)
            _apply_mode(mode_val)
            mode_badge_var.set(f"Mode: {mode_val.upper()}")
            _style_mode_btns()
            log(f"── Mode switched to: {mode_val} ──", "divider")
        btn = styled_btn(parent, label, _set,
                         color=THEME["bg3"], fg_col=THEME["fg2"], size=9)
        return btn

    btn_trans = _make_mode_btn(mode_row, "🔤 Translate", "translate")
    btn_chat  = _make_mode_btn(mode_row, "💬 Chat", "chat")
    btn_trans.pack(side="left", padx=(8, 4))
    btn_chat.pack(side="left", padx=(0, 4))

    def _style_mode_btns():
        cur = sm_mode_var.get()
        btn_trans._bg = THEME["accent"] if cur == "translate" else THEME["bg3"]
        btn_trans._fg = "white" if cur == "translate" else THEME["fg2"]
        btn_trans._draw()
        btn_chat._bg = THEME["accent"] if cur == "chat" else THEME["bg3"]
        btn_chat._fg = "white" if cur == "chat" else THEME["fg2"]
        btn_chat._draw()
    _style_mode_btns()

    # ── Divider ──
    tk.Frame(right, bg=THEME["bg3"], height=1).pack(fill="x", padx=12, pady=(0, 6))

    # ── History section ──
    hist_header = tk.Frame(right, bg=THEME["bg"])
    hist_header.pack(fill="x", padx=12, pady=(0, 4))

    hist_title = tk.Label(hist_header, text="📜  Conversation History", bg=THEME["bg"],
                           fg=THEME["fg2"], font=get_ui_font(9, True))
    hist_title.pack(side="left")

    msg_count_lbl = tk.Label(hist_header, text="", bg=THEME["bg"],
                              fg=THEME["fg2"], font=get_ui_font(8))
    msg_count_lbl.pack(side="left", padx=8)

    # Token count indicator
    token_count_lbl = tk.Label(hist_header, text="", bg=THEME["bg"],
                                fg=THEME["yellow"], font=get_ui_font(8, True))
    token_count_lbl.pack(side="left", padx=(0, 8))

    def _sm_clear_history():
        name = _get_selected_name()
        if not name:
            return
        SESSIONS[name] = []
        # Also clear the session summary
        if name in CONTEXT_CONFIG.get("session_summaries", {}):
            CONTEXT_CONFIG["session_summaries"][name] = ""
        save_sessions()
        save_config()
        _refresh_right()
        # Refresh chat memory bar if visible
        try:
            _load_chat_summary_display()
        except Exception:
            pass
        log(f" Cleared history and summary: {name}", "success")

    styled_btn(hist_header, "🗑 Clear History", _sm_clear_history,
               color=THEME["red"], size=8).pack(side="right")

    # ── Summarize button ──
    def _sm_summarize():
        if getattr(_sm_summarize, '_running', False):
            return
        name = _get_selected_name()
        if not name:
            return
        msgs = SESSIONS.get(name, [])
        if not msgs:
            log("⚠️ This session has no messages yet — send some messages first, then summarize.", "warn")
            return
        pname = provider_var.get()
        model  = model_var.get()
        api_key = api_key_entry.get().strip()
        if not api_key:
            log(f"❌ No API key entered for {pname} — paste your key in the provider bar and click Save.", "error")
            return
        log(f" Summarizing session '{name}'...", "info")
        _sm_summarize._running = True

        def _do_summarize():
            try:
                history_text = "\n".join(
                    f"[{m['role'].upper()}]: {m['content']}" for m in msgs
                )
                prompt = (
                    "Summarize the following conversation history in 3-5 concise sentences. "
                    "Focus on key topics, decisions, and important context. "
                    "Write in third person, past tense.\n\n"
                    f"{history_text[:6000]}"
                )
                ptype = PROVIDERS[pname]["type"]
                base_url = PROVIDERS[pname]["base_url"]
                if ptype == "openai_compat":
                    resp = requests.post(
                        f"{base_url}/chat/completions",
                        headers={"Authorization": f"Bearer {api_key}", "Content-Type": "application/json"},
                        json={"model": model, "messages": [{"role": "user", "content": prompt}], "max_tokens": 300},
                        timeout=40,
                    )
                    resp.raise_for_status()
                    summary = resp.json()["choices"][0]["message"]["content"].strip()
                elif ptype == "claude":
                    resp = requests.post(
                        f"{base_url}/v1/messages",
                        headers={"x-api-key": api_key, "anthropic-version": "2023-06-01", "Content-Type": "application/json"},
                        json={"model": model, "max_tokens": 300, "messages": [{"role": "user", "content": prompt}]},
                        timeout=40,
                    )
                    resp.raise_for_status()
                    summary = resp.json()["content"][0]["text"].strip()
                elif ptype == "gemini":
                    resp = requests.post(
                        f"{base_url}/models/{model}:generateContent?key={api_key}",
                        headers={"Content-Type": "application/json"},
                        json={"contents": [{"parts": [{"text": prompt}]}], "generationConfig": {"maxOutputTokens": 300}},
                        timeout=40,
                    )
                    resp.raise_for_status()
                    summary = resp.json()["candidates"][0]["content"]["parts"][0]["text"].strip()
                else:
                    summary = ""

                if summary:
                    set_session_summary(summary, name)
                    save_config()
                    root.after(0, lambda: log(f" Summary saved for '{name}': {summary[:80]}...", "success"))
                    root.after(0, _refresh_right)
                    # Also refresh chat summary entry if visible
                    try:
                        root.after(0, _load_chat_summary_display)
                    except Exception:
                        pass
            except Exception as e:
                root.after(0, lambda err=e: log(friendly_error(err, "Summarize"), "error"))
            finally:
                root.after(0, lambda: setattr(_sm_summarize, '_running', False))

        threading.Thread(target=_do_summarize, daemon=True).start()

    summarize_btn = styled_btn(
        hist_header, "✨ Summarize", _sm_summarize,
        color=THEME["accent"], size=8,
    )
    summarize_btn.pack(side="right", padx=(0, 6))

    # History scrollable text
    hist_frame = tk.Frame(right, bg=THEME["input_bg"],
                           highlightthickness=1, highlightbackground=THEME["bg3"])
    hist_frame.pack(fill="both", expand=True, padx=12, pady=(0, 10))

    hist_box = scrolledtext.ScrolledText(
        hist_frame, font=(THEME.get("log_font_family", "Cascadia Code"), 9),
        bg=THEME["input_bg"], fg=THEME["fg"],
        relief="flat", padx=10, pady=8, wrap=tk.WORD, state="disabled",
        insertbackground=THEME["fg"],
    )
    hist_box.pack(fill="both", expand=True)
    hist_box.tag_configure("you",       foreground=THEME["blue"],   font=get_ui_font(9, True))
    hist_box.tag_configure("ai",        foreground=THEME["green"],  font=get_ui_font(9, True))
    hist_box.tag_configure("body",      foreground=THEME["fg"])
    hist_box.tag_configure("separator", foreground=THEME["bg3"])
    hist_box.tag_configure("empty",     foreground=THEME["fg2"])

    def _refresh_right():
        name = _get_selected_name()
        if not name:
            return
        # Fill name entry
        name_entry.delete(0, tk.END)
        name_entry.insert(0, name)
        # History
        msgs = SESSIONS.get(name, [])
        msg_count_lbl.config(text=f"({len(msgs)} messages)")

        # Token count indicator
        total_tokens = sum(estimate_tokens(m.get("content", "")) for m in msgs)
        chat_limit = get_mode_token_limit("chat")
        pct = min(100, int(total_tokens / max(chat_limit, 1) * 100))
        tok_color = THEME["green"] if pct < 60 else THEME["yellow"] if pct < 90 else THEME["red"]
        token_count_lbl.config(
            text=f"~{total_tokens} tokens ({pct}% of chat budget)",
            fg=tok_color,
        )

        hist_box.config(state="normal")
        hist_box.delete("1.0", tk.END)

        # Show existing summary at the top if present
        existing_summary = get_session_summary(name)
        if existing_summary:
            hist_box.tag_configure("summary_hdr", foreground=THEME["accent"], font=get_ui_font(8, True))
            hist_box.tag_configure("summary_body", foreground=THEME["yellow"], font=get_ui_font(9))
            hist_box.insert(tk.END, "📋 Session Summary\n", "summary_hdr")
            hist_box.insert(tk.END, existing_summary + "\n", "summary_body")
            hist_box.insert(tk.END, "━" * 40 + "\n", "separator")

        if not msgs:
            hist_box.insert(tk.END, "\n  No messages yet in this session.\n", "empty")
        else:
            for m in msgs:
                if m["role"] == "user":
                    hist_box.insert(tk.END, "You\n", "you")
                else:
                    hist_box.insert(tk.END, "AI\n", "ai")
                hist_box.insert(tk.END, m["content"] + "\n", "body")
                hist_box.insert(tk.END, "─" * 40 + "\n", "separator")
        hist_box.config(state="disabled")
        hist_box.see(tk.END)

    # ── Switch active session on listbox click ──
    def _on_sess_select(event=None):
        global CURRENT_SESSION
        name = _get_selected_name()
        if not name:
            return
        CURRENT_SESSION = name
        save_sessions()
        _rebuild_list(name)
        _refresh_right()
        # Update chat header label if it exists
        try:
            chat_session_lbl.config(text=f"Session: {CURRENT_SESSION}")
        except Exception:
            pass
        log(f" Switched to session: {CURRENT_SESSION}", "info")
        try:
            _load_chat_summary_display()
        except Exception:
            pass

    sess_list.bind("<<ListboxSelect>>", _on_sess_select)
    sess_list.bind("<Double-Button-1>", _on_sess_select)

    _refresh_right()



# ===================== PROVIDER MANAGER DIALOG =====================
_provider_win = None

def open_provider_manager():
    global _provider_win
    if _provider_win is not None and _provider_win.winfo_exists():
        _provider_win.deiconify(); _provider_win.lift(); _provider_win.focus_force()
        return

    win = tk.Toplevel(root)
    _provider_win = win
    win.title("AI Provider Manager")
    win.geometry("700x560")
    win.configure(bg=THEME["bg"])
    win.resizable(True, True)

    def _on_close():
        global _provider_win
        _provider_win = None
        win.destroy()
    win.protocol("WM_DELETE_WINDOW", _on_close)

    # Header
    hdr = tk.Frame(win, bg=THEME["accent"], height=46)
    hdr.pack(fill="x"); hdr.pack_propagate(False)
    tk.Label(hdr, text="⚙  AI Provider Manager", bg=THEME["accent"], fg="white",
             font=get_ui_font(12, True)).pack(side="left", padx=16, pady=10)

    body = tk.Frame(win, bg=THEME["bg"])
    body.pack(fill="both", expand=True, padx=0, pady=0)

    # Left panel: provider list
    left = tk.Frame(body, bg=THEME["bg2"], width=190)
    left.pack(side="left", fill="y")
    left.pack_propagate(False)

    tk.Label(left, text="PROVIDERS", bg=THEME["bg2"], fg=THEME["fg2"],
             font=get_ui_font(8, True)).pack(anchor="w", padx=10, pady=(12, 4))

    prov_list = tk.Listbox(left, bg=THEME["input_bg"], fg=THEME["fg"],
                            selectbackground=THEME["accent"], selectforeground="white",
                            relief="flat", font=get_ui_font(10), activestyle="none",
                            borderwidth=0, highlightthickness=0)
    prov_list.pack(fill="both", expand=True, padx=6, pady=(0, 4))

    BUILTIN_PROVIDERS = ("Mistral", "OpenAI", "DeepSeek", "Claude", "Gemini")

    def _rebuild_prov_list(select=None):
        prov_list.delete(0, tk.END)
        for i, name in enumerate(PROVIDERS.keys()):
            tag = " ★" if name in BUILTIN_PROVIDERS else " +"
            prov_list.insert(tk.END, f"{tag} {name}")
            if name == select:
                prov_list.selection_set(i)
                prov_list.see(i)

    _rebuild_prov_list()

    left_btns = tk.Frame(left, bg=THEME["bg2"])
    left_btns.pack(fill="x", padx=6, pady=(0, 8))
    styled_btn(left_btns, "+ Add", lambda: _show_add_panel(), color=THEME["accent"], size=8).pack(side="left", padx=(0,4))
    styled_btn(left_btns, "🗑", lambda: _delete_provider(), color=THEME["red"], size=8).pack(side="left")

    # Right panel: edit selected provider
    right = tk.Frame(body, bg=THEME["bg"])
    right.pack(side="left", fill="both", expand=True, padx=16, pady=12)

    info_lbl = tk.Label(right, text="Select a provider to edit", bg=THEME["bg"],
                         fg=THEME["fg2"], font=get_ui_font(9))
    info_lbl.pack(anchor="w", pady=(0, 8))

    fields_frame = tk.Frame(right, bg=THEME["bg"])
    fields_frame.pack(fill="both", expand=True)

    # Fields
    def _field(parent, label, row_num, default="", width=38):
        tk.Label(parent, text=label, bg=THEME["bg"], fg=THEME["fg2"],
                 font=get_ui_font(9), anchor="w").grid(row=row_num, column=0, sticky="w", pady=(8,2))
        e = styled_entry(parent, width=width)
        e.insert(0, default)
        e.grid(row=row_num+1, column=0, sticky="ew", pady=(0,2))
        return e

    # Name (read-only indicator)
    name_lbl = tk.Label(fields_frame, text="Provider Name", bg=THEME["bg"],
                         fg=THEME["fg2"], font=get_ui_font(9), anchor="w")
    name_lbl.grid(row=0, column=0, sticky="w", pady=(0, 2))
    name_disp = tk.Label(fields_frame, text="", bg=THEME["bg"],
                          fg=THEME["accent"], font=get_ui_font(11, True), anchor="w")
    name_disp.grid(row=1, column=0, sticky="w")

    type_lbl = tk.Label(fields_frame, text="API Type", bg=THEME["bg"],
                         fg=THEME["fg2"], font=get_ui_font(9), anchor="w")
    type_lbl.grid(row=2, column=0, sticky="w", pady=(10, 2))
    type_var = tk.StringVar(value="openai_compat")
    type_combo = ttk.Combobox(fields_frame, textvariable=type_var,
                               values=["openai_compat", "claude", "gemini"],
                               state="readonly", width=20)
    type_combo.grid(row=3, column=0, sticky="w")
    tk.Label(fields_frame, text="  Use openai_compat for OpenRouter, RouterAI, Groq, etc.",
             bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(8)).grid(row=4, column=0, sticky="w")

    url_lbl = tk.Label(fields_frame, text="Base URL", bg=THEME["bg"],
                        fg=THEME["fg2"], font=get_ui_font(9), anchor="w")
    url_lbl.grid(row=5, column=0, sticky="w", pady=(10, 2))
    url_e = styled_entry(fields_frame, width=52)
    url_e.grid(row=6, column=0, sticky="ew")
    tk.Label(fields_frame, text="  e.g. https://openrouter.ai/api/v1  or  https://api.groq.com/openai/v1",
             bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(8)).grid(row=7, column=0, sticky="w")

    models_lbl = tk.Label(fields_frame, text="Models  (one per line — first = default)",
                           bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(9), anchor="w")
    models_lbl.grid(row=8, column=0, sticky="w", pady=(10, 2))
    models_box = tk.Text(fields_frame, height=5, font=get_ui_font(9),
                          bg=THEME["input_bg"], fg=THEME["fg"], relief="flat",
                          insertbackground=THEME["fg"], padx=8, pady=6,
                          highlightthickness=1, highlightbackground=THEME["bg3"])
    models_box.grid(row=9, column=0, sticky="ew")
    tk.Label(fields_frame, text="  Tip: You can add new models to built-in providers too (e.g. deepseek-v4).",
             bg=THEME["bg"], fg=THEME["yellow"], font=get_ui_font(8)).grid(row=10, column=0, sticky="w")

    fields_frame.columnconfigure(0, weight=1)

    _current_prov = [None]

    def _load_provider(name):
        _current_prov[0] = name
        info = PROVIDERS.get(name, {})
        name_disp.config(text=name)
        type_var.set(info.get("type", "openai_compat"))
        url_e.delete(0, tk.END)
        url_e.insert(0, info.get("base_url", ""))
        models_box.delete("1.0", tk.END)
        models_box.insert("1.0", "\n".join(info.get("models", [])))
        # Lock type+url for built-ins but allow model editing
        state = "disabled" if name in BUILTIN_PROVIDERS else "readonly"
        type_combo.config(state=state)
        url_state = "disabled" if name in BUILTIN_PROVIDERS else "normal"
        url_e.config(state=url_state)

    def _on_prov_select(event=None):
        sel = prov_list.curselection()
        if not sel:
            return
        raw = prov_list.get(sel[0])
        name = raw.lstrip(" +★").strip()
        if name in PROVIDERS:
            _load_provider(name)

    prov_list.bind("<<ListboxSelect>>", _on_prov_select)

    def _save_provider():
        name = _current_prov[0]
        if not name:
            return
        # Always allow model updates
        raw_models = models_box.get("1.0", tk.END).strip()
        models = [m.strip() for m in raw_models.splitlines() if m.strip()]
        if not models:
            log("⚠️ You need at least one model name — add it to the models list and try again.", "error")
            return
        PROVIDERS[name]["models"] = models
        if PROVIDERS[name].get("selected_model") not in models:
            PROVIDERS[name]["selected_model"] = models[0]
            PROVIDERS[name]["default_model"] = models[0]
        # Only update type/url for custom providers
        if name not in BUILTIN_PROVIDERS:
            PROVIDERS[name]["type"] = type_var.get()
            PROVIDERS[name]["base_url"] = url_e.get().strip()
        # Refresh provider combo in main UI
        provider_combo["values"] = list(PROVIDERS.keys())
        on_provider_change()
        save_config()
        log(f" Provider '{name}' saved.", "success")

    def _delete_provider():
        name = _current_prov[0]
        if not name:
            return
        if name in BUILTIN_PROVIDERS:
            log("⚠️ Built-in providers can't be deleted — you can only edit their model list.", "warn")
            return
        del PROVIDERS[name]
        _current_prov[0] = None
        _rebuild_prov_list()
        provider_combo["values"] = list(PROVIDERS.keys())
        save_config()
        log(f" Provider '{name}' deleted.", "success")

    # ── Add provider panel ──
    add_panel = tk.Frame(right, bg=THEME["bg2"])

    def _show_add_panel():
        add_panel.pack(fill="x", pady=(8, 0))

    def _hide_add_panel():
        add_panel.pack_forget()

    tk.Label(add_panel, text="New Provider Name:", bg=THEME["bg2"],
             fg=THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", padx=8, pady=(8,2))
    new_name_e = styled_entry(add_panel, width=28)
    new_name_e.pack(anchor="w", padx=8)
    tk.Label(add_panel, text="Base URL:", bg=THEME["bg2"],
             fg=THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", padx=8, pady=(6,2))
    new_url_e = styled_entry(add_panel, width=48)
    new_url_e.pack(anchor="w", padx=8)
    new_url_e.insert(0, "https://openrouter.ai/api/v1")
    tk.Label(add_panel, text="Type:", bg=THEME["bg2"],
             fg=THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", padx=8, pady=(6,2))
    new_type_var = tk.StringVar(value="openai_compat")
    ttk.Combobox(add_panel, textvariable=new_type_var,
                 values=["openai_compat", "claude", "gemini"],
                 state="readonly", width=20).pack(anchor="w", padx=8)
    tk.Label(add_panel, text="Models (comma-separated):", bg=THEME["bg2"],
             fg=THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", padx=8, pady=(6,2))
    new_models_e = styled_entry(add_panel, width=48)
    new_models_e.pack(anchor="w", padx=8)
    new_models_e.insert(0, "deepseek/deepseek-chat-v3-0324")

    def _do_add():
        pname = new_name_e.get().strip()
        base_url = new_url_e.get().strip()
        ptype = new_type_var.get()
        models_raw = new_models_e.get().strip()
        models = [m.strip() for m in models_raw.split(",") if m.strip()]
        if not pname or not base_url or not models:
            log("⚠️ Please fill in the provider name, base URL, and at least one model before adding.", "error")
            return
        if pname in PROVIDERS:
            log(f"⚠️ A provider called '{pname}' already exists — choose a different name.", "warn")
            return
        PROVIDERS[pname] = {
            "type": ptype,
            "base_url": base_url,
            "models": models,
            "default_model": models[0],
            "api_key": "",
            "selected_model": models[0],
        }
        provider_combo["values"] = list(PROVIDERS.keys())
        save_config()
        _rebuild_prov_list(select=pname)
        _load_provider(pname)
        _hide_add_panel()
        log(f" Provider '{pname}' added.", "success")

    add_btns = tk.Frame(add_panel, bg=THEME["bg2"])
    add_btns.pack(anchor="w", padx=8, pady=8)
    styled_btn(add_btns, "✓ Add Provider", _do_add, color=THEME["accent"], size=9).pack(side="left", padx=(0,6))
    styled_btn(add_btns, "Cancel", _hide_add_panel, color=THEME["bg3"], size=9).pack(side="left")

    # Save button at bottom
    save_row = tk.Frame(win, bg=THEME["bg"])
    save_row.pack(fill="x", padx=16, pady=(0, 12))
    styled_btn(save_row, "💾 Save Changes", _save_provider, color=THEME["accent"]).pack(side="left", padx=(0, 8))
    styled_btn(save_row, "Close", _on_close, color=THEME["bg3"]).pack(side="left")


# ===================== PROMPT EDITOR DIALOG =====================
def open_prompt_editor():
    win = tk.Toplevel(root)
    win.title("Prompt Editor")
    win.geometry("700x520")
    win.configure(bg=THEME["bg"])
    win.resizable(True, True)

    tk.Label(win, text="Custom Prompts", bg=THEME["bg"], fg=THEME["fg"],
             font=get_ui_font(13, True)).pack(pady=(16,4))
    tk.Label(win, text="Use {target_lang} for language, {text} for the captured text.",
             bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(9)).pack()

    row_top = tk.Frame(win, bg=THEME["bg"])
    row_top.pack(fill="x", padx=16, pady=(8,0))

    tk.Label(row_top, text="Prompt Name:", bg=THEME["bg"], fg=THEME["fg2"],
             font=get_ui_font(9)).pack(side="left")
    name_var = tk.StringVar()
    name_e = styled_entry(row_top, width=28)
    name_e.pack(side="left", padx=(8,0))

    def load_prompt_to_editor(event=None):
        sel = prompt_list.curselection()
        if not sel:
            return
        name = prompt_list.get(sel[0])
        name_e.delete(0, tk.END)
        name_e.insert(0, name)
        prompt_text.delete("1.0", tk.END)
        prompt_text.insert("1.0", CUSTOM_PROMPTS.get(name, ""))

    prompt_list_frame = tk.Frame(win, bg=THEME["bg2"])
    prompt_list_frame.pack(fill="x", padx=16, pady=(8,0))
    prompt_list = tk.Listbox(prompt_list_frame, bg=THEME["input_bg"], fg=THEME["fg"],
                              selectbackground=THEME["accent"], relief="flat",
                              font=get_ui_font(9), height=4, activestyle="none")
    prompt_list.pack(fill="x")
    for name in CUSTOM_PROMPTS:
        prompt_list.insert(tk.END, name)
    prompt_list.bind("<<ListboxSelect>>", load_prompt_to_editor)

    tk.Label(win, text="Prompt Body:", bg=THEME["bg"], fg=THEME["fg2"],
             font=get_ui_font(9)).pack(anchor="w", padx=16, pady=(10,2))
    prompt_text = tk.Text(win, bg=THEME["input_bg"], fg=THEME["fg"],
                           insertbackground=THEME["fg"], relief="flat",
                           font=get_ui_font(10), padx=10, pady=8,
                           height=8, wrap=tk.WORD,
                           highlightthickness=1, highlightbackground=THEME["accent"])
    prompt_text.pack(fill="both", expand=True, padx=16)

    def save_prompt():
        name = name_e.get().strip()
        body = prompt_text.get("1.0", tk.END).strip()
        if not name or not body:
            return
        CUSTOM_PROMPTS[name] = body
        prompt_list.delete(0, tk.END)
        for n in CUSTOM_PROMPTS:
            prompt_list.insert(tk.END, n)
        prompt_combo["values"] = list(CUSTOM_PROMPTS.keys())
        try:
            chat_prompt_combo["values"] = list(CUSTOM_PROMPTS.keys())
        except Exception:
            pass
        save_config()
        log(f" Prompt saved: {name}", "success")

    def delete_prompt():
        sel = prompt_list.curselection()
        if not sel:
            return
        name = prompt_list.get(sel[0])
        if name == "Default Translation":
            log("⚠️ The 'Default Translation' prompt can't be deleted.", "warn")
            return
        del CUSTOM_PROMPTS[name]
        prompt_list.delete(0, tk.END)
        for n in CUSTOM_PROMPTS:
            prompt_list.insert(tk.END, n)
        prompt_combo["values"] = list(CUSTOM_PROMPTS.keys())
        try:
            chat_prompt_combo["values"] = list(CUSTOM_PROMPTS.keys())
        except Exception:
            pass
        save_config()
        log(f" Prompt deleted: {name}", "success")

    btn_row = tk.Frame(win, bg=THEME["bg"])
    btn_row.pack(pady=10)
    styled_btn(btn_row, "Save Prompt", save_prompt, color=THEME["accent"]).pack(side="left", padx=6)
    styled_btn(btn_row, "Delete Selected", delete_prompt, color=THEME["red"]).pack(side="left", padx=6)
    styled_btn(btn_row, "Close", win.destroy, color=THEME["bg3"]).pack(side="left", padx=6)


# ===================== HELP GUIDE =====================
_help_win = None

def open_help_guide():
    global _help_win
    if _help_win is not None and _help_win.winfo_exists():
        _help_win.deiconify(); _help_win.lift(); _help_win.focus_force()
        return

    win = tk.Toplevel(root)
    _help_win = win
    win.title("User Guide — The One Translator")
    win.geometry("1540x1060")
    win.configure(bg=THEME["bg"])
    win.resizable(True, True)
    win.minsize(620, 500)

    def _on_close():
        global _help_win
        _help_win = None
        win.destroy()
    win.protocol("WM_DELETE_WINDOW", _on_close)

    # ── Language selector ──
    GUIDE_LANG = tk.StringVar(value="English")

    GUIDE_CONTENT = {
        "English": {
            "title": "📖  The One Translator — Complete User Guide",
            "subtitle": "Everything you need to know, from first setup to advanced features.",
            "lang_label": "Guide Language:",
            "chapters": [
                "🚀 Getting Started",
                "🔤 Translate Mode",
                "💬 Chat Mode",
                "🗂 Sessions",
                "🎨 Appearance",
                "⚙ Advanced",
                "❌ Troubleshooting",
            ],
            "content": "en",
        },
        "ภาษาไทย": {
            "title": "📖  The One Translator — คู่มือการใช้งาน",
            "subtitle": "ทุกสิ่งที่คุณต้องรู้ ตั้งแต่การตั้งค่าครั้งแรกจนถึงฟีเจอร์ขั้นสูง",
            "lang_label": "ภาษาของคู่มือ:",
            "chapters": [
                "🚀 เริ่มต้นใช้งาน",
                "🔤 โหมดแปลภาษา",
                "💬 โหมดแชท",
                "🗂 เซสชัน",
                "🎨 ตกแต่งหน้าตา",
                "⚙ ขั้นสูง",
                "❌ แก้ปัญหา",
            ],
            "content": "th",
        },
        "Русский": {
            "title": "📖  The One Translator — Руководство пользователя",
            "subtitle": "Всё, что нужно знать: от первой настройки до продвинутых функций.",
            "lang_label": "Язык руководства:",
            "chapters": [
                "🚀 Начало работы",
                "🔤 Режим перевода",
                "💬 Режим чата",
                "🗂 Сессии",
                "🎨 Внешний вид",
                "⚙ Дополнительно",
                "❌ Устранение неполадок",
            ],
            "content": "ru",
        },
        "中文": {
            "title": "📖  The One Translator — 完整用户指南",
            "subtitle": "从首次设置到高级功能，一切您需要了解的内容。",
            "lang_label": "指南语言：",
            "chapters": [
                "🚀 快速入门",
                "🔤 翻译模式",
                "💬 聊天模式",
                "🗂 会话管理",
                "🎨 外观设置",
                "⚙ 高级功能",
                "❌ 故障排除",
            ],
            "content": "zh",
        },
        "日本語": {
            "title": "📖  The One Translator — 完全ユーザーガイド",
            "subtitle": "初期設定から高度な機能まで、知っておくべきすべてのこと。",
            "lang_label": "ガイド言語：",
            "chapters": [
                "🚀 はじめに",
                "🔤 翻訳モード",
                "💬 チャットモード",
                "🗂 セッション",
                "🎨 外観設定",
                "⚙ 高度な機能",
                "❌ トラブルシューティング",
            ],
            "content": "ja",
        },
    }

    # ── Gradient header ──
    hdr = tk.Canvas(win, height=60, highlightthickness=0, bg=THEME["accent"])
    hdr.pack(fill="x")

    hdr_title_text = tk.StringVar(value=GUIDE_CONTENT["English"]["title"])
    hdr_sub_text   = tk.StringVar(value=GUIDE_CONTENT["English"]["subtitle"])

    hdr_title_id = hdr.create_text(22, 20, text=GUIDE_CONTENT["English"]["title"],
                    anchor="w", fill="white", font=get_ui_font(13, True))
    hdr_sub_id   = hdr.create_text(22, 44, text=GUIDE_CONTENT["English"]["subtitle"],
                    anchor="w", fill="white", font=get_ui_font(9))

    # ── Language selector bar ──
    lang_bar = tk.Frame(win, bg=THEME["bg2"])
    lang_bar.pack(fill="x")

    tk.Label(lang_bar, text="Guide Language / ภาษาคู่มือ / Язык / 语言 / 言語:",
             bg=THEME["bg2"], fg=THEME["fg2"], font=get_ui_font(9)).pack(side="left", padx=(12,6), pady=6)

    lang_btns = {}
    LANG_FLAGS = {"English": "🇬🇧", "ภาษาไทย": "🇹🇭", "Русский": "🇷🇺", "中文": "🇨🇳", "日本語": "🇯🇵"}

    def switch_guide_lang(lang_name):
        GUIDE_LANG.set(lang_name)
        cfg = GUIDE_CONTENT[lang_name]
        hdr.itemconfig(hdr_title_id, text=cfg["title"])
        hdr.itemconfig(hdr_sub_id,   text=cfg["subtitle"])
        # Refresh tab buttons
        for n, b in lang_btns.items():
            b._bg = THEME["accent"] if n == lang_name else THEME["bg3"]
            b._fg = "white" if n == lang_name else THEME["fg2"]
            b._draw()
        # Rebuild content
        rebuild_guide()

    for lname in GUIDE_CONTENT:
        flag = LANG_FLAGS.get(lname, "")
        b = styled_btn(lang_bar, f"{flag} {lname}", lambda n=lname: switch_guide_lang(n),
                       color=THEME["bg3"], fg_col=THEME["fg2"], size=9)
        b.pack(side="left", padx=(2,0), pady=4)
        lang_btns[lname] = b

    # Highlight English by default
    lang_btns["English"]._bg = THEME["accent"]
    lang_btns["English"]._fg = "white"
    lang_btns["English"]._draw()

    # ── Tab bar for chapters ──
    tab_frame = tk.Frame(win, bg=THEME["bg2"])
    tab_frame.pack(fill="x")

    # ── Scrollable content ──
    content_outer = tk.Frame(win, bg=THEME["bg"])
    content_outer.pack(fill="both", expand=True)

    scroll_canvas = tk.Canvas(content_outer, bg=THEME["bg"], highlightthickness=0)
    scrollbar = tk.Scrollbar(content_outer, orient="vertical", command=scroll_canvas.yview)
    scroll_canvas.configure(yscrollcommand=scrollbar.set)
    scrollbar.pack(side="right", fill="y")
    scroll_canvas.pack(side="left", fill="both", expand=True)

    body_holder = [None]  # mutable reference so rebuild_guide can replace body

    def make_body():
        if body_holder[0] is not None:
            try: body_holder[0].destroy()
            except: pass
        b = tk.Frame(scroll_canvas, bg=THEME["bg"])
        body_holder[0] = b
        body_id = scroll_canvas.create_window((0, 0), window=b, anchor="nw")
        def _on_body_cfg(e):
            scroll_canvas.configure(scrollregion=scroll_canvas.bbox("all"))
        def _on_canvas_cfg(e):
            scroll_canvas.itemconfig(body_id, width=e.width)
        b.bind("<Configure>", _on_body_cfg)
        scroll_canvas.bind("<Configure>", _on_canvas_cfg)
        return b

    scroll_canvas.bind_all("<MouseWheel>",
        lambda e: scroll_canvas.yview_scroll(-1 * (e.delta // 120), "units"))

    # ── Helper renderers ──
    PAD = 20

    def chapter_header(body, text, color, chapter_widgets, chapter_key=None):
        f = tk.Frame(body, bg=color)
        f.pack(fill="x", pady=(20, 0))
        tk.Label(f, text=f"  {text}", bg=color, fg="white",
                 font=get_ui_font(15, True), anchor="w", pady=12).pack(fill="x", padx=PAD)
        if chapter_key:
            chapter_widgets[chapter_key] = f
        return f

    def section(body, title, color):
        f = tk.Frame(body, bg=THEME["bg2"])
        f.pack(fill="x", padx=PAD, pady=(10, 0))
        tk.Label(f, text=f"  {title}", bg=THEME["bg2"], fg=color,
                 font=get_ui_font(12, True), anchor="w", pady=8).pack(fill="x")
        return f

    def para(body, text, indent=0, color=None, bold=False):
        tk.Label(body, text=("    " * indent) + text,
                 bg=THEME["bg"], fg=color or THEME["fg"],
                 font=get_ui_font(11, bold),
                 anchor="w", wraplength=900, justify="left", pady=3
                 ).pack(fill="x", padx=PAD + 8 + indent * 12)

    def bullet(body, text, color=None):
        f = tk.Frame(body, bg=THEME["bg"])
        f.pack(fill="x", padx=PAD + 20, pady=2)
        tk.Label(f, text="•", bg=THEME["bg"], fg=color or THEME["accent"],
                 font=get_ui_font(12, True), width=2).pack(side="left", anchor="n")
        tk.Label(f, text=text, bg=THEME["bg"], fg=color or THEME["fg"],
                 font=get_ui_font(11), anchor="w", wraplength=860, justify="left"
                 ).pack(side="left", fill="x", expand=True)

    def step(body, num, text):
        f = tk.Frame(body, bg=THEME["bg"])
        f.pack(fill="x", padx=PAD + 16, pady=4)
        badge = tk.Label(f, text=str(num), bg=THEME["accent"], fg="white",
                         font=get_ui_font(11, True), width=2, pady=3)
        badge.pack(side="left", anchor="n", padx=(0, 10))
        tk.Label(f, text=text, bg=THEME["bg"], fg=THEME["fg"],
                 font=get_ui_font(11), anchor="w", wraplength=850, justify="left"
                 ).pack(side="left", fill="x", expand=True)

    def note(body, text):
        f = tk.Frame(body, bg=THEME["bg3"],
                     highlightthickness=1, highlightbackground=THEME["yellow"])
        f.pack(fill="x", padx=PAD + 4, pady=(6, 0))
        tk.Label(f, text=f"  💡 {text}", bg=THEME["bg3"], fg=THEME["yellow"],
                 font=get_ui_font(11), anchor="w", wraplength=890, justify="left", pady=8
                 ).pack(fill="x", padx=8)

    def tip(body, text):
        f = tk.Frame(body, bg=THEME["bg3"],
                     highlightthickness=1, highlightbackground=THEME["green"])
        f.pack(fill="x", padx=PAD + 4, pady=(4, 0))
        tk.Label(f, text=f"  ✅ {text}", bg=THEME["bg3"], fg=THEME["green"],
                 font=get_ui_font(11), anchor="w", wraplength=890, justify="left", pady=8
                 ).pack(fill="x", padx=8)

    def warn(body, text):
        f = tk.Frame(body, bg=THEME["bg3"],
                     highlightthickness=1, highlightbackground=THEME["red"])
        f.pack(fill="x", padx=PAD + 4, pady=(4, 0))
        tk.Label(f, text=f"  ⚠️ {text}", bg=THEME["bg3"], fg=THEME["red"],
                 font=get_ui_font(11), anchor="w", wraplength=890, justify="left", pady=8
                 ).pack(fill="x", padx=8)

    def divider(body):
        tk.Frame(body, bg=THEME["bg3"], height=1).pack(fill="x", padx=PAD, pady=10)

    # ── Chapter tab buttons (rebuilt per language) ──
    tab_btns_h = {}

    # chapter scroll fractions: index 0-6 → fraction 0.0-1.0
    # Keyed by chapter index so it works for every language identically.
    chapter_index_fractions = {}   # {0: frac, 1: frac, ...}
    _pending_chapter_frames = []   # [(index, frame), ...] waiting for measurement

    def _measure_chapters():
        """
        Measure each chapter frame's canvas-y by scanning scroll_canvas items.
        Each chapter frame is embedded in the canvas via create_window; we can
        get its canvas-y from the canvas item coords, then divide by total height.
        """
        chapter_index_fractions.clear()
        if not _pending_chapter_frames:
            return
        win.update_idletasks()
        # Total scrollable height from bbox
        bbox = scroll_canvas.bbox("all")
        if not bbox:
            return
        total_h = bbox[3] - bbox[1]
        if total_h <= 0:
            return
        for idx, frame in _pending_chapter_frames:
            try:
                # winfo_rooty relative to scroll_canvas rooty gives canvas-y
                canvas_top = scroll_canvas.winfo_rooty()
                frame_top  = frame.winfo_rooty()
                # Current scroll offset in pixels
                y_view = scroll_canvas.yview()[0]
                canvas_h_visible = scroll_canvas.winfo_height()
                # Absolute y within the full scrollable content
                scrolled_pixels = y_view * total_h
                frame_canvas_y = (frame_top - canvas_top) + scrolled_pixels
                chapter_index_fractions[idx] = max(0.0, frame_canvas_y / total_h)
            except Exception:
                pass

    def rebuild_tabs(chapters, chapter_widgets):
        for w in tab_frame.winfo_children():
            w.destroy()
        tab_btns_h.clear()

        # Build index→frame list for measurement
        _pending_chapter_frames.clear()
        for idx, ch in enumerate(chapters):
            if ch in chapter_widgets:
                _pending_chapter_frames.append((idx, chapter_widgets[ch]))

        def _scroll_to_index(idx):
            frac = chapter_index_fractions.get(idx)
            if frac is not None:
                scroll_canvas.yview_moveto(frac)

        def _switch_chapter(name, idx):
            for n, b in tab_btns_h.items():
                b._bg = THEME["accent"] if n == name else THEME["bg3"]
                b._fg = "white" if n == name else THEME["fg2"]
                b._draw()
            _scroll_to_index(idx)

        for idx, ch in enumerate(chapters):
            b = styled_btn(tab_frame, ch,
                           lambda n=ch, i=idx: _switch_chapter(n, i),
                           color=THEME["bg3"], fg_col=THEME["fg2"], size=8)
            b.pack(side="left", padx=(2, 0), pady=4)
            tab_btns_h[ch] = b

        if tab_btns_h:
            first = chapters[0]
            tab_btns_h[first]._bg = THEME["accent"]
            tab_btns_h[first]._fg = "white"
            tab_btns_h[first]._draw()

        # Give tkinter time to fully render before measuring positions
        win.after(300, _measure_chapters)

    def build_english(body):
        chapter_widgets = {}
        chapters = GUIDE_CONTENT["English"]["chapters"]

        chapter_header(body, "🚀  Chapter 1 — Getting Started", "#6c63ff", chapter_widgets, chapters[0])
        section(body, "What is The One Translator?", "#6c63ff")
        para(body, "The One Translator lets you capture any text visible on your screen, translate it using an AI of your choice, and see the result instantly in a popup. It also includes a full Chat Mode for ongoing conversations with AI.")
        section(body, "First-Time Setup", "#6c63ff")
        step(body, 1, "Choose a provider from the dropdown at the top (e.g. OpenAI, DeepSeek, Mistral, Claude).")
        step(body, 2, "Go to that provider's website and create an account. Find the 'API Keys' section and copy your key.")
        step(body, 3, "Paste the key into the API Key field in the app and click Save.")
        step(body, 4, "Select a model from the model dropdown (the default is a good starting point).")
        step(body, 5, "Choose your target language from the language dropdown.")
        step(body, 6, "Press the translate hotkey (default: Ctrl+Shift+S) to start capturing text.")
        note(body, "Your API key is stored locally on your computer in config.json. It is never sent anywhere except directly to the AI provider you selected.")
        tip(body, "DeepSeek and Mistral offer very cheap API pricing — good choices if you're just starting out.")
        section(body, "Main Window Layout", "#6c63ff")
        bullet(body, "Provider bar  —  top row: choose AI provider, model, and paste your API key.")
        bullet(body, "Status bar  —  second bar with session button, Appearance, and help and copy last result.")
        bullet(body, "Translation settings bar  —  third row: choose language, hotkey reminder.")
        bullet(body, "Prompt bar  —  fourth row: choose or create custom translation prompts and mode indicator.")
        bullet(body, "Output log  —  the large text area where all translations and results appear.")

        chapter_header(body, "🔤  Chapter 2 — Translate Mode", "#0369a1", chapter_widgets, chapters[1])
        section(body, "How to Capture & Translate Text", "#0369a1")
        step(body, 1, "Press the translate hotkey (default: Ctrl+Shift+S). A small popup appears.")
        step(body, 2, "Move your mouse to the top-left corner of the text you want to select.")
        step(body, 3, "Press the mark key (default: O) to lock the first corner.")
        step(body, 4, "Move your mouse to the bottom-right corner. A red rectangle shows the selection.")
        step(body, 5, "Wait about 2 seconds — the app captures that area, reads the text, and translates it.")
        step(body, 6, "The translation appears in a floating popup and in the output log.")
        note(body, "The app uses OCR (optical character recognition) to read text from the screen image. Clear, high-contrast text works best.")
        tip(body, "You can change both hotkeys in Appearance → Hotkeys tab.")
        section(body, "OCR Result Overlay", "#0369a1")
        bullet(body, "The popup shows the translated text near where you captured it.")
        bullet(body, "Click 'Copy & Close' to copy the translation to your clipboard and dismiss the popup.")
        bullet(body, "Click 'Keep Open' to close the popup without copying.")
        bullet(body, "The popup closes automatically after a set time (default 8 seconds).")
        section(body, "Custom Translation Prompts", "#0369a1")
        bullet(body, "By default the app uses a standard 'translate this text to X' prompt.")
        bullet(body, "Click 'Edit Prompts' in the prompt bar to open the prompt editor.")
        bullet(body, "Use {target_lang} where you want the language name, and {text} where the captured text goes.")
        section(body, "Target Language", "#0369a1")
        bullet(body, "Select from the built-in language list in the language dropdown.")
        bullet(body, "To add a language not in the list: click 'Add Language' → enter the name and Tesseract language code.")
        tip(body, "Common Tesseract codes: jpn (Japanese), tha (Thai), chi_sim (Chinese Simplified), kor (Korean), rus (Russian).")

        chapter_header(body, "💬  Chapter 3 — Chat Mode", "#059669", chapter_widgets, chapters[2])
        section(body, "Entering Chat Mode", "#059669")
        bullet(body, "Click '💬 Chat Mode →' in the prompt bar area of Translate Mode.")
        bullet(body, "Or open the Session Manager (🗂 Sessions button) and click 'Chat' in the mode buttons.")
        bullet(body, "To go back: click '← Translate Mode' in the chat header.")
        section(body, "Using Chat Mode", "#059669")
        bullet(body, "The text input box is always visible at the top — type your message and press Enter to send.")
        bullet(body, "Press Shift+Enter to add a new line without sending.")
        bullet(body, "The AI remembers the recent conversation so you can ask follow-up questions.")
        tip(body, "Use Chat Mode to ask the AI to explain a translation, ask questions about what you captured, or just have a conversation.")
        section(body, "Session Memory (AI Reminder Note)", "#059669")
        bullet(body, "Example: 'I am learning Japanese. Keep replies short and simple.'")
        bullet(body, "Example: 'You are a formal business translator. Never use casual language.'")
        bullet(body, "Type your note in the bar and click Save. It's stored per session.")

        chapter_header(body, "🗂  Chapter 4 — Sessions", "#b45309", chapter_widgets, chapters[3])
        section(body, "What Are Sessions?", "#b45309")
        para(body, "A session is a saved conversation. You can have multiple sessions — one for each topic, project, or language you work with.")
        section(body, "Creating & Managing Sessions", "#b45309")
        step(body, 1, "Click '+ New Session' in the Session Manager.")
        step(body, 2, "Give it a name — something descriptive like 'Japanese Manga' or 'Work Emails'.")
        step(body, 3, "Click 'Switch to This Session' to make it active.")
        step(body, 4, "To rename: select the session, edit the name at the top, click Rename.")
        step(body, 5, "To delete: select it and click Delete (you need at least one session at all times).")
        section(body, "Auto-Summarize", "#b45309")
        step(body, 1, "Open Session Manager → select a session.")
        step(body, 2, "Click '✨ Summarize' next to the history header.")
        step(body, 3, "The AI writes a 3-5 sentence summary and saves it as the session memory.")
        warn(body, "Clearing history is permanent — there is no undo. If you want to keep key context, summarize first.")

        chapter_header(body, "🎨  Chapter 5 — Appearance", "#7c3aed", chapter_widgets, chapters[4])
        section(body, "Opening Appearance Settings", "#7c3aed")
        bullet(body, "Click '🎨 Appearance' in the status bar.")
        bullet(body, "Tabs: Colors, Background, Animation, Fonts, Accent Fade, Window, Hotkeys.")
        section(body, "Key Settings", "#7c3aed")
        bullet(body, "Colors Tab — click any swatch to change colors. Click 'Apply Colors' to save.")
        bullet(body, "Background Tab — choose animated presets or set a custom image.")
        bullet(body, "Fonts Tab — change UI and log fonts, sizes, and corner radius.")
        bullet(body, "Window Tab — hide title bar, toggle animations, set card transparency.")
        bullet(body, "Hotkeys Tab — rebind translate hotkey and mark key.")

        chapter_header(body, "⚙  Chapter 6 — Advanced Features", "#0f766e", chapter_widgets, chapters[5])
        section(body, "Custom AI Providers", "#0f766e")
        step(body, 1, "Click '⚙ Providers' in the provider bar.")
        step(body, 2, "Click '+ Add' in the provider list.")
        step(body, 3, "Enter a name, the base URL, and your model names.")
        step(body, 4, "Click '✓ Add Provider'. Paste your API key and click Save.")
        tip(body, "OpenRouter gives you access to hundreds of models from one API key.")
        section(body, "Context Settings", "#0f766e")
        bullet(body, "Click '⚙ Context' in the status bar to open context settings.")
        bullet(body, "Adjust token budgets for Chat and Translate modes.")
        bullet(body, "Enable/disable message filtering and session summaries.")

        chapter_header(body, "❌  Chapter 7 — Troubleshooting", "#dc2626", chapter_widgets, chapters[6])
        section(body, "Error Messages Explained", "#dc2626")
        bullet(body, "❌ Wrong API key (401)  →  Go to your provider's website, generate a new key, paste it and click Save.")
        bullet(body, "❌ Access denied (403)  →  Your key may not have permission for this model.")
        bullet(body, "❌ Model not found (404)  →  The model name is wrong. Open ⚙ Providers and fix the name.")
        bullet(body, "⚠️ Rate limit (429)  →  Too many requests. Wait 10–30 seconds and try again.")
        bullet(body, "❌ Payment required (402)  →  You've run out of credits. Add more at your provider's billing page.")
        bullet(body, "❌ Can't connect  →  Check your internet connection. VPN or firewall might be blocking.")
        bullet(body, "❌ No text detected  →  OCR failed. Select a larger area, or make sure text is clear.")
        section(body, "App Feels Slow?", "#dc2626")
        bullet(body, "Turn off the animated background in Appearance → Window.")
        bullet(body, "Use a smaller/faster AI model — smaller models respond much faster.")
        return chapter_widgets

    def build_thai(body):
        chapter_widgets = {}
        chapters = GUIDE_CONTENT["ภาษาไทย"]["chapters"]

        chapter_header(body, "🚀  บทที่ 1 — เริ่มต้นใช้งาน", "#6c63ff", chapter_widgets, chapters[0])
        section(body, "The One Translator คืออะไร?", "#6c63ff")
        para(body, "The One Translator ช่วยให้คุณจับภาพข้อความที่มองเห็นบนหน้าจอ แปลด้วย AI ที่คุณเลือก และดูผลลัพธ์ได้ทันทีในป๊อปอัป นอกจากนี้ยังมี Chat Mode สำหรับการสนทนากับ AI อย่างต่อเนื่อง")
        section(body, "การตั้งค่าครั้งแรก", "#6c63ff")
        step(body, 1, "เลือก AI Provider จากเมนูดรอปดาวน์ด้านบน เช่น OpenAI, DeepSeek, Mistral, Claude")
        step(body, 2, "ไปที่เว็บไซต์ของ Provider นั้น สร้างบัญชี แล้วคัดลอก API Key จากหน้า 'API Keys'")
        step(body, 3, "วาง API Key ลงในช่อง API Key แล้วคลิก Save")
        step(body, 4, "เลือก Model จากเมนูดรอปดาวน์ (ค่าเริ่มต้นเหมาะสำหรับผู้เริ่มต้น)")
        step(body, 5, "เลือกภาษาเป้าหมายจากเมนูภาษา")
        step(body, 6, "กด Hotkey แปลภาษา (ค่าเริ่มต้น: Ctrl+Shift+S) เพื่อเริ่มจับภาพข้อความ")
        note(body, "API Key ของคุณถูกเก็บไว้ในเครื่องคอมพิวเตอร์ของคุณในไฟล์ config.json เท่านั้น ไม่ได้ส่งไปที่ใดนอกจาก Provider ที่คุณเลือก")
        tip(body, "DeepSeek และ Mistral มีราคา API ที่ถูกมาก — เหมาะสำหรับผู้เริ่มต้น")
        section(body, "ส่วนประกอบหน้าต่างหลัก", "#6c63ff")
        bullet(body, "แถบ Provider — แถวบนสุด: เลือก Provider, Model และวาง API Key")
        bullet(body, "แถบสถานะ — แถวที่สอง: มีปุ่ม Sessions, Appearance, Help และ Copy")
        bullet(body, "แถบตั้งค่าการแปล — แถวที่สาม: เลือกภาษา และดู Hotkey")
        bullet(body, "แถบ Prompt — แถวที่สี่: เลือกหรือสร้าง Prompt และเปลี่ยน Mode")
        bullet(body, "พื้นที่แสดงผล — กล่องข้อความขนาดใหญ่ที่แสดงผลการแปลทั้งหมด")

        chapter_header(body, "🔤  บทที่ 2 — โหมดแปลภาษา", "#0369a1", chapter_widgets, chapters[1])
        section(body, "วิธีจับภาพและแปลข้อความ", "#0369a1")
        step(body, 1, "กด Hotkey แปลภาษา (Ctrl+Shift+S) — จะมีป๊อปอัปเล็กๆ ปรากฏขึ้น")
        step(body, 2, "เลื่อนเมาส์ไปที่มุมบนซ้ายของข้อความที่ต้องการ")
        step(body, 3, "กดปุ่ม Mark Key (ค่าเริ่มต้น: O) เพื่อล็อคจุดแรก")
        step(body, 4, "เลื่อนเมาส์ไปที่มุมล่างขวา จะมีกรอบสีแดงแสดงพื้นที่ที่เลือก")
        step(body, 5, "รอประมาณ 2 วินาที — แอปจะจับภาพและอ่านข้อความด้วย OCR แล้วแปล")
        step(body, 6, "ผลการแปลจะปรากฏในป๊อปอัปและในพื้นที่แสดงผล")
        note(body, "แอปใช้ OCR (การอ่านข้อความจากรูปภาพ) ข้อความที่ชัดเจนและมีคอนทราสต์สูงจะให้ผลดีที่สุด")
        tip(body, "สามารถเปลี่ยน Hotkey ได้ใน Appearance → แท็บ Hotkeys")
        section(body, "OCR Result Overlay (ป๊อปอัปแสดงผล)", "#0369a1")
        bullet(body, "ป๊อปอัปแสดงข้อความที่แปลแล้วใกล้กับพื้นที่ที่จับภาพ")
        bullet(body, "คลิก 'Copy & Close' เพื่อคัดลอกผลการแปลและปิดป๊อปอัป")
        bullet(body, "คลิก 'Keep Open' เพื่อปิดป๊อปอัปโดยไม่คัดลอก")
        bullet(body, "ป๊อปอัปจะปิดอัตโนมัติหลัง 8 วินาที (ปรับได้ใน Appearance → Window)")

        chapter_header(body, "💬  บทที่ 3 — โหมดแชท", "#059669", chapter_widgets, chapters[2])
        section(body, "เข้าสู่โหมดแชท", "#059669")
        bullet(body, "คลิก '💬 Chat Mode →' ในแถบ Prompt")
        bullet(body, "หรือเปิด Session Manager แล้วคลิกปุ่ม 'Chat'")
        bullet(body, "หากต้องการกลับ: คลิก '← Translate Mode' ในส่วนหัวของแชท")
        section(body, "การใช้โหมดแชท", "#059669")
        bullet(body, "กล่องพิมพ์ข้อความอยู่ด้านบนเสมอ — พิมพ์ข้อความแล้วกด Enter เพื่อส่ง")
        bullet(body, "กด Shift+Enter เพื่อขึ้นบรรทัดใหม่โดยไม่ส่งข้อความ")
        bullet(body, "AI จะจำบทสนทนาล่าสุดเพื่อให้คุณถามคำถามต่อเนื่องได้")
        section(body, "Session Memory (บันทึกช่วยจำ AI)", "#059669")
        bullet(body, "ตัวอย่าง: 'ฉันกำลังเรียนภาษาญี่ปุ่น ขอให้ตอบสั้นๆ และเข้าใจง่าย'")
        bullet(body, "ตัวอย่าง: 'คุณเป็นนักแปลธุรกิจที่เป็นทางการ ห้ามใช้ภาษาลำลอง'")

        chapter_header(body, "🗂  บทที่ 4 — เซสชัน", "#b45309", chapter_widgets, chapters[3])
        section(body, "เซสชันคืออะไร?", "#b45309")
        para(body, "เซสชันคือบทสนทนาที่บันทึกไว้ คุณสามารถมีหลายเซสชันสำหรับแต่ละหัวข้อ โปรเจกต์ หรือภาษาที่คุณทำงานด้วย")
        section(body, "การสร้างและจัดการเซสชัน", "#b45309")
        step(body, 1, "คลิก '+ New Session' ใน Session Manager")
        step(body, 2, "ตั้งชื่อเซสชัน เช่น 'มังงะญี่ปุ่น' หรือ 'อีเมลงาน'")
        step(body, 3, "เพื่อเปลี่ยนชื่อ: เลือกเซสชัน แก้ไขชื่อ แล้วคลิก Rename")
        step(body, 4, "เพื่อลบ: เลือกเซสชันแล้วคลิก Delete (ต้องมีเซสชันอย่างน้อย 1 อัน)")
        warn(body, "การล้างประวัติเป็นการถาวร ไม่สามารถยกเลิกได้ หากต้องการเก็บบริบทสำคัญ ให้ใช้ฟังก์ชัน Summarize ก่อน")

        chapter_header(body, "🎨  บทที่ 5 — ตกแต่งหน้าตา", "#7c3aed", chapter_widgets, chapters[4])
        section(body, "เปิดการตั้งค่า Appearance", "#7c3aed")
        bullet(body, "คลิก '🎨 Appearance' ในแถบสถานะ")
        bullet(body, "แท็บที่มี: Colors, Background, Animation, Fonts, Accent Fade, Window, Hotkeys")
        section(body, "การตั้งค่าหลัก", "#7c3aed")
        bullet(body, "แท็บ Colors — คลิกที่สีใดก็ได้เพื่อเปลี่ยน แล้วคลิก 'Apply Colors'")
        bullet(body, "แท็บ Background — เลือก preset แอนิเมชันหรือตั้งภาพพื้นหลังเอง")
        bullet(body, "แท็บ Fonts — เปลี่ยนฟอนต์ UI และฟอนต์ log ขนาดและความโค้งมุม")
        bullet(body, "แท็บ Window — ซ่อน title bar เปิด/ปิดแอนิเมชัน ตั้งความโปร่งใสของการ์ด")

        chapter_header(body, "⚙  บทที่ 6 — ขั้นสูง", "#0f766e", chapter_widgets, chapters[5])
        section(body, "การเพิ่ม AI Provider เอง", "#0f766e")
        step(body, 1, "คลิก '⚙ Providers' ในแถบ Provider")
        step(body, 2, "คลิก '+ Add' ในรายการ Provider")
        step(body, 3, "ใส่ชื่อ, Base URL และชื่อ Model แล้วคลิก '✓ Add Provider'")
        step(body, 4, "วาง API Key สำหรับ Provider นั้นแล้วคลิก Save")
        tip(body, "OpenRouter ให้คุณเข้าถึง Model หลายร้อยตัวด้วย API Key เดียว เหมาะสำหรับการทดลอง")

        chapter_header(body, "❌  บทที่ 7 — แก้ปัญหา", "#dc2626", chapter_widgets, chapters[6])
        section(body, "รหัสข้อผิดพลาดและวิธีแก้ไข", "#dc2626")
        bullet(body, "❌ API Key ผิด (401)  →  ไปที่เว็บของ Provider สร้าง Key ใหม่ วางและคลิก Save")
        bullet(body, "❌ ไม่มีสิทธิ์ (403)  →  Key ของคุณอาจไม่มีสิทธิ์ใช้ Model นี้")
        bullet(body, "❌ ไม่พบ Model (404)  →  ชื่อ Model อาจผิด เปิด ⚙ Providers และแก้ไขชื่อ")
        bullet(body, "⚠️ Rate Limit (429)  →  ส่งคำขอมากเกินไป รอ 10-30 วินาที แล้วลองใหม่")
        bullet(body, "❌ เครดิตหมด (402)  →  เครดิตหมดแล้ว เพิ่มเครดิตที่เว็บของ Provider")
        bullet(body, "❌ เชื่อมต่อไม่ได้  →  ตรวจสอบการเชื่อมต่ออินเทอร์เน็ต VPN หรือ Firewall อาจบล็อก")
        bullet(body, "❌ ไม่พบข้อความ  →  OCR ล้มเหลว เลือกพื้นที่ที่ใหญ่กว่า หรือตรวจสอบว่าข้อความชัดเจน")
        return chapter_widgets

    def build_russian(body):
        chapter_widgets = {}
        chapters = GUIDE_CONTENT["Русский"]["chapters"]

        chapter_header(body, "🚀  Глава 1 — Начало работы", "#6c63ff", chapter_widgets, chapters[0])
        section(body, "Что такое The One Translator?", "#6c63ff")
        para(body, "The One Translator позволяет захватывать любой текст, видимый на экране, переводить его с помощью выбранного вами ИИ и мгновенно получать результат во всплывающем окне. Также включён режим Chat для общения с ИИ.")
        section(body, "Первоначальная настройка", "#6c63ff")
        step(body, 1, "Выберите провайдера из выпадающего списка (например, OpenAI, DeepSeek, Mistral, Claude).")
        step(body, 2, "Перейдите на сайт провайдера, создайте аккаунт и скопируйте ключ API из раздела 'API Keys'.")
        step(body, 3, "Вставьте ключ в поле API Key и нажмите Save.")
        step(body, 4, "Выберите модель из выпадающего списка (по умолчанию подходит для начала).")
        step(body, 5, "Выберите целевой язык из списка языков.")
        step(body, 6, "Нажмите горячую клавишу перевода (по умолчанию: Ctrl+Shift+S) для захвата текста.")
        note(body, "Ваш API-ключ хранится локально в файле config.json и никуда не передаётся, кроме выбранного вами провайдера.")
        tip(body, "DeepSeek и Mistral предлагают очень дешёвые тарифы API — хороший выбор для начинающих.")
        section(body, "Структура главного окна", "#6c63ff")
        bullet(body, "Панель провайдера — верхняя строка: выбор провайдера, модели и ввод API-ключа.")
        bullet(body, "Строка состояния — кнопки Sessions, Appearance, Help и Copy.")
        bullet(body, "Панель настроек перевода — выбор языка, напоминание о горячих клавишах.")
        bullet(body, "Панель Prompt — выбор или создание пользовательских промптов.")
        bullet(body, "Область вывода — большое текстовое поле со всеми переводами и результатами.")

        chapter_header(body, "🔤  Глава 2 — Режим перевода", "#0369a1", chapter_widgets, chapters[1])
        section(body, "Захват и перевод текста", "#0369a1")
        step(body, 1, "Нажмите горячую клавишу (Ctrl+Shift+S) — появится небольшое всплывающее окно.")
        step(body, 2, "Наведите мышь на верхний левый угол нужного текста.")
        step(body, 3, "Нажмите клавишу метки (по умолчанию: O) для фиксации первой точки.")
        step(body, 4, "Переместите мышь в правый нижний угол. Красный прямоугольник покажет выделение.")
        step(body, 5, "Подождите около 2 секунд — приложение захватит область, распознает текст и переведёт.")
        step(body, 6, "Перевод появится во всплывающем окне и в области вывода.")
        note(body, "Приложение использует OCR для чтения текста со скриншота. Чёткий, контрастный текст даёт наилучшие результаты.")
        tip(body, "Горячие клавиши можно изменить в Appearance → вкладка Hotkeys.")
        section(body, "Всплывающее окно OCR", "#0369a1")
        bullet(body, "Нажмите 'Copy & Close', чтобы скопировать перевод и закрыть окно.")
        bullet(body, "Нажмите 'Keep Open', чтобы закрыть без копирования.")
        bullet(body, "Окно закрывается автоматически через 8 секунд (настраивается в Appearance → Window).")

        chapter_header(body, "💬  Глава 3 — Режим чата", "#059669", chapter_widgets, chapters[2])
        section(body, "Переход в режим чата", "#059669")
        bullet(body, "Нажмите '💬 Chat Mode →' в панели Prompt.")
        bullet(body, "Или откройте Session Manager и нажмите кнопку 'Chat'.")
        bullet(body, "Для возврата: нажмите '← Translate Mode' в заголовке чата.")
        section(body, "Использование режима чата", "#059669")
        bullet(body, "Поле ввода всегда видно вверху — введите сообщение и нажмите Enter для отправки.")
        bullet(body, "Shift+Enter — новая строка без отправки.")
        bullet(body, "ИИ помнит последние сообщения, поэтому можно задавать уточняющие вопросы.")
        section(body, "Память сессии (заметка для ИИ)", "#059669")
        bullet(body, "Пример: 'Я изучаю японский язык. Отвечай кратко и просто.'")
        bullet(body, "Пример: 'Ты профессиональный деловой переводчик. Никогда не используй разговорный стиль.'")

        chapter_header(body, "🗂  Глава 4 — Сессии", "#b45309", chapter_widgets, chapters[3])
        section(body, "Что такое сессии?", "#b45309")
        para(body, "Сессия — это сохранённый разговор. Можно иметь несколько сессий — по одной для каждой темы, проекта или языка.")
        section(body, "Создание сессий и управление ими", "#b45309")
        step(body, 1, "Нажмите '+ New Session' в Менеджере сессий.")
        step(body, 2, "Дайте сессии имя, например 'Японская манга' или 'Рабочие письма'.")
        step(body, 3, "Для переименования: выберите сессию, отредактируйте имя, нажмите Rename.")
        step(body, 4, "Для удаления: выберите и нажмите Delete (нужна хотя бы одна сессия).")
        warn(body, "Очистка истории необратима. Если нужно сохранить важный контекст — сначала используйте Summarize.")

        chapter_header(body, "🎨  Глава 5 — Внешний вид", "#7c3aed", chapter_widgets, chapters[4])
        section(body, "Открытие настроек внешнего вида", "#7c3aed")
        bullet(body, "Нажмите '🎨 Appearance' в строке состояния.")
        bullet(body, "Вкладки: Colors, Background, Animation, Fonts, Accent Fade, Window, Hotkeys.")
        section(body, "Основные настройки", "#7c3aed")
        bullet(body, "Вкладка Colors — нажмите на любой цвет для изменения. 'Apply Colors' для сохранения.")
        bullet(body, "Вкладка Background — выбор анимированных пресетов или собственного изображения.")
        bullet(body, "Вкладка Fonts — шрифты UI и лога, размеры, радиус скругления углов.")
        bullet(body, "Вкладка Window — скрыть строку заголовка, анимации, прозрачность карточек.")

        chapter_header(body, "⚙  Глава 6 — Дополнительные функции", "#0f766e", chapter_widgets, chapters[5])
        section(body, "Собственные провайдеры ИИ", "#0f766e")
        step(body, 1, "Нажмите '⚙ Providers' в панели провайдера.")
        step(body, 2, "Нажмите '+ Add' в списке провайдеров.")
        step(body, 3, "Введите имя, базовый URL и названия моделей, затем нажмите '✓ Add Provider'.")
        step(body, 4, "Вставьте API-ключ и нажмите Save.")
        tip(body, "OpenRouter даёт доступ к сотням моделей по одному API-ключу — отлично для экспериментов.")

        chapter_header(body, "❌  Глава 7 — Устранение неполадок", "#dc2626", chapter_widgets, chapters[6])
        section(body, "Расшифровка сообщений об ошибках", "#dc2626")
        bullet(body, "❌ Неверный API-ключ (401)  →  Создайте новый ключ на сайте провайдера, вставьте и нажмите Save.")
        bullet(body, "❌ Доступ запрещён (403)  →  Ваш ключ может не иметь прав на эту модель.")
        bullet(body, "❌ Модель не найдена (404)  →  Неверное имя модели. Откройте ⚙ Providers и исправьте.")
        bullet(body, "⚠️ Лимит запросов (429)  →  Слишком много запросов. Подождите 10–30 секунд.")
        bullet(body, "❌ Требуется оплата (402)  →  Закончились кредиты. Пополните баланс на сайте провайдера.")
        bullet(body, "❌ Нет соединения  →  Проверьте интернет. VPN или брандмауэр могут блокировать запросы.")
        bullet(body, "❌ Текст не обнаружен  →  OCR не сработал. Выберите большую область или убедитесь в чёткости текста.")
        return chapter_widgets

    def build_chinese(body):
        chapter_widgets = {}
        chapters = GUIDE_CONTENT["中文"]["chapters"]

        chapter_header(body, "🚀  第一章 — 快速入门", "#6c63ff", chapter_widgets, chapters[0])
        section(body, "The One Translator 是什么？", "#6c63ff")
        para(body, "The One Translator 允许您捕获屏幕上可见的任何文本，使用您选择的 AI 进行翻译，并在弹出窗口中立即查看结果。它还包含完整的聊天模式，可与 AI 进行持续对话。")
        section(body, "初次设置", "#6c63ff")
        step(body, 1, "从顶部下拉菜单中选择 AI 提供商（例如 OpenAI、DeepSeek、Mistral、Claude）。")
        step(body, 2, "前往该提供商的网站创建账户，在 API Keys 部分找到并复制您的密钥。")
        step(body, 3, "将密钥粘贴到应用的 API Key 字段中，然后点击 Save。")
        step(body, 4, "从模型下拉菜单中选择一个模型（默认选项适合初学者）。")
        step(body, 5, "从语言下拉菜单中选择目标语言。")
        step(body, 6, "按翻译热键（默认：Ctrl+Shift+S）开始捕获文本。")
        note(body, "您的 API 密钥仅存储在本地计算机的 config.json 文件中，不会发送到您选择的 AI 提供商以外的任何地方。")
        tip(body, "DeepSeek 和 Mistral 提供非常便宜的 API 定价 — 非常适合初学者。")
        section(body, "主窗口布局", "#6c63ff")
        bullet(body, "提供商栏 — 顶部行：选择 AI 提供商、模型并粘贴 API 密钥。")
        bullet(body, "状态栏 — 第二行：会话按钮、外观、帮助和复制上次结果。")
        bullet(body, "翻译设置栏 — 第三行：选择语言，显示热键提醒。")
        bullet(body, "Prompt 栏 — 第四行：选择或创建自定义翻译提示词，以及模式指示器。")
        bullet(body, "输出日志 — 显示所有翻译和结果的大文本区域。")

        chapter_header(body, "🔤  第二章 — 翻译模式", "#0369a1", chapter_widgets, chapters[1])
        section(body, "如何捕获并翻译文本", "#0369a1")
        step(body, 1, "按翻译热键（Ctrl+Shift+S）— 会出现一个小弹出窗口。")
        step(body, 2, "将鼠标移至要选择文本的左上角。")
        step(body, 3, "按标记键（默认：O）锁定第一个角点。")
        step(body, 4, "将鼠标移至右下角，红色矩形显示选择区域。")
        step(body, 5, "等待约 2 秒 — 应用捕获区域、读取文本并翻译。")
        step(body, 6, "翻译结果显示在浮动弹出窗口和输出日志中。")
        note(body, "应用使用 OCR（光学字符识别）读取屏幕图像中的文字。清晰、高对比度的文字效果最佳。")
        tip(body, "可在外观→热键选项卡中更改两个热键。")
        section(body, "OCR 结果弹出窗口", "#0369a1")
        bullet(body, "点击 复制并关闭 将翻译复制到剪贴板并关闭弹窗。")
        bullet(body, "点击 保持打开 关闭弹窗但不复制。")
        bullet(body, "弹窗在设定时间后自动关闭（默认 8 秒，可在外观→窗口中调整）。")

        chapter_header(body, "💬  第三章 — 聊天模式", "#059669", chapter_widgets, chapters[2])
        section(body, "进入聊天模式", "#059669")
        bullet(body, "点击翻译模式提示栏中的 [💬 聊天模式] 按钮。")
        bullet(body, "或打开会话管理器（🗂 会话按钮），然后点击 Chat 按钮。")
        bullet(body, "返回请点击聊天标题中的 [← 翻译模式] 按钮。")
        section(body, "使用聊天模式", "#059669")
        bullet(body, "输入框始终显示在顶部 — 输入消息后按 Enter 发送。")
        bullet(body, "Shift+Enter 换行但不发送。")
        bullet(body, "AI 会记住最近的对话，因此可以提问跟进问题。")
        section(body, "会话记忆（AI 提示笔记）", "#059669")
        bullet(body, "示例：我正在学习日语，请保持回复简短易懂。")
        bullet(body, "示例：你是正式的商务翻译，绝不使用随意语言。")
        bullet(body, "在栏中输入笔记并点击 Save，按会话存储。")

        chapter_header(body, "🗂  第四章 — 会话管理", "#b45309", chapter_widgets, chapters[3])
        section(body, "什么是会话？", "#b45309")
        para(body, "会话是保存的对话记录。您可以有多个会话 — 每个主题、项目或语言各一个。")
        section(body, "创建和管理会话", "#b45309")
        step(body, 1, "在会话管理器中点击 + 新建会话。")
        step(body, 2, "给它起个描述性名称，例如日本漫画或工作邮件。")
        step(body, 3, "重命名：选择会话，编辑名称，点击 Rename。")
        step(body, 4, "删除：选择后点击 Delete（至少需要保留一个会话）。")
        warn(body, "清除历史记录是永久性的，无法撤销。如果要保留关键上下文，请先使用摘要功能。")

        chapter_header(body, "🎨  第五章 — 外观设置", "#7c3aed", chapter_widgets, chapters[4])
        section(body, "打开外观设置", "#7c3aed")
        bullet(body, "点击状态栏中的🎨 外观。")
        bullet(body, "选项卡：颜色、背景、动画、字体、强调色渐变、窗口、热键。")
        section(body, "主要设置", "#7c3aed")
        bullet(body, "颜色选项卡 — 点击任意色块更改颜色，点击应用颜色保存。")
        bullet(body, "背景选项卡 — 选择动画预设或设置自定义图片背景。")
        bullet(body, "字体选项卡 — 更改 UI 和日志字体、大小及圆角半径。")
        bullet(body, "窗口选项卡 — 隐藏标题栏、切换动画、设置卡片透明度。")

        chapter_header(body, "⚙  第六章 — 高级功能", "#0f766e", chapter_widgets, chapters[5])
        section(body, "自定义 AI 提供商", "#0f766e")
        step(body, 1, "点击提供商栏中的 ⚙ Providers 按钮。")
        step(body, 2, "在提供商列表中点击 + Add 按钮。")
        step(body, 3, "输入名称、基础 URL 和模型名称，然后点击 ✓ Add Provider。")
        step(body, 4, "粘贴该提供商的 API 密钥并点击 Save。")
        tip(body, "OpenRouter 让您通过一个 API 密钥访问数百个模型，非常适合实验。")

        chapter_header(body, "❌  第七章 — 故障排除", "#dc2626", chapter_widgets, chapters[6])
        section(body, "错误信息说明", "#dc2626")
        bullet(body, "❌ API 密钥错误 (401)  →  前往提供商网站生成新密钥，粘贴后点击保存。")
        bullet(body, "❌ 访问被拒绝 (403)  →  您的密钥可能没有使用此模型的权限。")
        bullet(body, "❌ 找不到模型 (404)  →  模型名称错误。打开 ⚙ Providers 修正。")
        bullet(body, "⚠️ 请求过多 (429)  →  达到速率限制。等待 10–30 秒后重试。")
        bullet(body, "❌ 需要付款 (402)  →  积分用完。在提供商的计费页面充值。")
        bullet(body, "❌ 无法连接  →  检查网络连接。VPN 或防火墙可能阻止了请求。")
        bullet(body, "❌ 未检测到文本  →  OCR 失败。选择更大的区域，或确保文字清晰。")
        return chapter_widgets

    def build_japanese(body):
        chapter_widgets = {}
        chapters = GUIDE_CONTENT["日本語"]["chapters"]

        chapter_header(body, "🚀  第1章 — はじめに", "#6c63ff", chapter_widgets, chapters[0])
        section(body, "The One Translator とは？", "#6c63ff")
        para(body, "The One Translator は、画面上に表示されている任意のテキストをキャプチャし、選んだ AI で翻訳して、ポップアップに結果を即座に表示するアプリです。AI との継続的な会話のためのチャットモードも搭載しています。")
        section(body, "初期設定", "#6c63ff")
        step(body, 1, "上部のドロップダウンから AI プロバイダーを選択します（例：OpenAI、DeepSeek、Mistral、Claude）。")
        step(body, 2, "そのプロバイダーのウェブサイトでアカウントを作成し、「API Keys」セクションからキーをコピーします。")
        step(body, 3, "API Key フィールドにキーを貼り付け、「Save」をクリックします。")
        step(body, 4, "モデルのドロップダウンからモデルを選択します（デフォルトでも十分です）。")
        step(body, 5, "言語ドロップダウンから翻訳先の言語を選択します。")
        step(body, 6, "翻訳ホットキー（デフォルト：Ctrl+Shift+S）を押してテキスト取得を開始します。")
        note(body, "API キーはローカルの config.json ファイルに保存されます。選択したプロバイダー以外には送信されません。")
        tip(body, "DeepSeek と Mistral は非常に安価な API 料金を提供しています — 初心者に最適です。")
        section(body, "メインウィンドウの構成", "#6c63ff")
        bullet(body, "プロバイダーバー — 上段：AI プロバイダー、モデルを選択し API キーを入力。")
        bullet(body, "ステータスバー — セッション、外観、ヘルプ、コピーのボタンが並ぶ。")
        bullet(body, "翻訳設定バー — 言語の選択とホットキーの確認。")
        bullet(body, "プロンプトバー — カスタム翻訳プロンプトの選択・作成とモード切り替え。")
        bullet(body, "出力ログ — すべての翻訳結果が表示される大きなテキストエリア。")

        chapter_header(body, "🔤  第2章 — 翻訳モード", "#0369a1", chapter_widgets, chapters[1])
        section(body, "テキストのキャプチャと翻訳", "#0369a1")
        step(body, 1, "翻訳ホットキー（Ctrl+Shift+S）を押します — 小さなポップアップが表示されます。")
        step(body, 2, "選択したいテキストの左上隅にマウスを移動します。")
        step(body, 3, "マークキー（デフォルト：O）を押して最初のコーナーを固定します。")
        step(body, 4, "右下隅にマウスを移動します。赤い矩形が選択範囲を示します。")
        step(body, 5, "約2秒待つと、アプリがその範囲をキャプチャし、テキストを読み取って翻訳します。")
        step(body, 6, "翻訳結果がフローティングポップアップと出力ログに表示されます。")
        note(body, "アプリは OCR（光学式文字認識）で画面画像からテキストを読み取ります。鮮明で高コントラストのテキストが最適です。")
        tip(body, "「外観」→「ホットキー」タブで両方のホットキーを変更できます。")
        section(body, "OCR 結果オーバーレイ", "#0369a1")
        bullet(body, "「コピーして閉じる」をクリックすると翻訳がクリップボードにコピーされポップアップが閉じます。")
        bullet(body, "「開いたままにする」をクリックするとコピーせずに閉じます。")
        bullet(body, "ポップアップは設定時間後に自動的に閉じます（デフォルト8秒、外観→ウィンドウで変更可能）。")

        chapter_header(body, "💬  第3章 — チャットモード", "#059669", chapter_widgets, chapters[2])
        section(body, "チャットモードへの切り替え", "#059669")
        bullet(body, "翻訳モードのプロンプトバーにある「💬 チャットモード →」をクリック。")
        bullet(body, "またはセッションマネージャー（🗂 セッションボタン）を開き、「Chat」をクリック。")
        bullet(body, "戻るには：チャットヘッダーの「← 翻訳モード」をクリック。")
        section(body, "チャットモードの使い方", "#059669")
        bullet(body, "入力ボックスは常に上部に表示 — メッセージを入力して Enter で送信。")
        bullet(body, "Shift+Enter で送信せずに改行。")
        bullet(body, "AI は最近の会話を記憶しているため、フォローアップの質問が可能です。")
        section(body, "セッションメモリ（AI へのリマインダーノート）", "#059669")
        bullet(body, "例：「日本語を学習中です。短く簡単に答えてください。」")
        bullet(body, "例：「あなたはフォーマルなビジネス翻訳者です。カジュアルな表現は使わないでください。」")
        bullet(body, "バーにメモを入力して「Save」をクリック。セッションごとに保存されます。")

        chapter_header(body, "🗂  第4章 — セッション", "#b45309", chapter_widgets, chapters[3])
        section(body, "セッションとは？", "#b45309")
        para(body, "セッションとは保存された会話のことです。各トピック、プロジェクト、または言語ごとに複数のセッションを持つことができます。")
        section(body, "セッションの作成と管理", "#b45309")
        step(body, 1, "セッションマネージャーで「+ 新しいセッション」をクリック。")
        step(body, 2, "「日本語マンガ」や「仕事のメール」など分かりやすい名前を付ける。")
        step(body, 3, "名前変更：セッションを選択し、名前を編集して「Rename」をクリック。")
        step(body, 4, "削除：選択して「Delete」をクリック（最低1つは必要）。")
        warn(body, "履歴の消去は永久的で元に戻せません。重要な文脈を保持したい場合は先に要約機能を使用してください。")

        chapter_header(body, "🎨  第5章 — 外観設定", "#7c3aed", chapter_widgets, chapters[4])
        section(body, "外観設定を開く", "#7c3aed")
        bullet(body, "ステータスバーの「🎨 外観」をクリック。")
        bullet(body, "タブ：カラー、背景、アニメーション、フォント、アクセントフェード、ウィンドウ、ホットキー。")
        section(body, "主な設定", "#7c3aed")
        bullet(body, "カラータブ — スウォッチをクリックして色を変更。「カラーを適用」で保存。")
        bullet(body, "背景タブ — アニメーションプリセットを選択またはカスタム画像を設定。")
        bullet(body, "フォントタブ — UI ログフォント、サイズ、角の丸みを変更。")
        bullet(body, "ウィンドウタブ — タイトルバーの非表示、アニメーション切り替え、カード透過。")

        chapter_header(body, "⚙  第6章 — 高度な機能", "#0f766e", chapter_widgets, chapters[5])
        section(body, "カスタム AI プロバイダー", "#0f766e")
        step(body, 1, "プロバイダーバーの「⚙ Providers」をクリック。")
        step(body, 2, "プロバイダーリストの「+ 追加」をクリック。")
        step(body, 3, "名前、ベース URL、モデル名を入力し「✓ プロバイダーを追加」をクリック。")
        step(body, 4, "API キーを貼り付けて「Save」をクリック。")
        tip(body, "OpenRouter は1つの API キーで数百のモデルにアクセスできます。実験に最適です。")

        chapter_header(body, "❌  第7章 — トラブルシューティング", "#dc2626", chapter_widgets, chapters[6])
        section(body, "エラーメッセージの説明", "#dc2626")
        bullet(body, "❌ API キーが無効 (401)  →  プロバイダーのサイトで新しいキーを生成し、貼り付けて Save。")
        bullet(body, "❌ アクセス拒否 (403)  →  このモデルへのアクセス権がない可能性があります。")
        bullet(body, "❌ モデルが見つからない (404)  →  モデル名が間違っています。⚙ Providers で修正。")
        bullet(body, "⚠️ レート制限 (429)  →  リクエストが多すぎます。10〜30秒待ってからやり直し。")
        bullet(body, "❌ 支払いが必要 (402)  →  クレジットが不足。プロバイダーの請求ページで追加。")
        bullet(body, "❌ 接続できない  →  インターネット接続を確認。VPN やファイアウォールがブロックしている可能性。")
        bullet(body, "❌ テキストが検出されない  →  OCR 失敗。より大きな範囲を選択するか、テキストが鮮明か確認。")
        return chapter_widgets

    BUILD_FNS = {
        "en": build_english,
        "th": build_thai,
        "ru": build_russian,
        "zh": build_chinese,
        "ja": build_japanese,
    }

    # ── Persistent footer (close button) — created once, always at the bottom ──
    footer_frame = tk.Frame(win, bg=THEME["bg"])
    footer_frame.pack(side="bottom", fill="x", pady=(0, 10))
    close_btn_holder = [None]

    def _update_close_btn(lang_name):
        labels = {
            "English":   "Close",
            "ภาษาไทย":  "ปิด (Close)",
            "Русский":   "Закрыть (Close)",
            "中文":      "关闭 (Close)",
            "日本語":    "閉じる (Close)",
        }
        # Destroy old button if any
        if close_btn_holder[0] is not None:
            try:
                close_btn_holder[0].destroy()
            except Exception:
                pass
        btn = styled_btn(footer_frame, labels.get(lang_name, "Close"),
                         _on_close, color=THEME["accent"])
        btn.pack(pady=(4, 0))
        close_btn_holder[0] = btn

    _update_close_btn("English")

    def rebuild_guide():
        body = make_body()
        lang = GUIDE_LANG.get()
        cfg = GUIDE_CONTENT[lang]
        build_fn = BUILD_FNS[cfg["content"]]
        chapter_widgets = build_fn(body)
        rebuild_tabs(cfg["chapters"], chapter_widgets)
        scroll_canvas.yview_moveto(0)
        _update_close_btn(lang)

    rebuild_guide()





# ===================== CONTEXT SETTINGS DIALOG =====================

# ===================== CONTEXT SETTINGS DIALOG =====================
_ctx_win = None

def open_context_settings():
    global _ctx_win
    if _ctx_win is not None and _ctx_win.winfo_exists():
        _ctx_win.deiconify(); _ctx_win.lift(); _ctx_win.focus_force()
        return

    win = tk.Toplevel(root)
    _ctx_win = win
    win.title("Context Manager Settings")
    win.geometry("560x620")
    win.configure(bg=THEME["bg"])
    win.resizable(True, True)

    def _on_close():
        global _ctx_win
        _ctx_win = None
        win.destroy()
    win.protocol("WM_DELETE_WINDOW", _on_close)

    # Header
    hdr = tk.Frame(win, bg=THEME["accent"], height=46)
    hdr.pack(fill="x"); hdr.pack_propagate(False)
    tk.Label(hdr, text="⚙  Context Manager Settings", bg=THEME["accent"], fg="white",
             font=get_ui_font(12, True)).pack(side="left", padx=16, pady=10)

    body = tk.Frame(win, bg=THEME["bg"])
    body.pack(fill="both", expand=True, padx=18, pady=12)

    def section(parent, title):
        tk.Label(parent, text=title, bg=THEME["bg"], fg=THEME["accent"],
                 font=get_ui_font(9, True)).pack(anchor="w", pady=(12, 2))
        sep = tk.Frame(parent, bg=THEME["accent"], height=1)
        sep.pack(fill="x", pady=(0, 8))

    def row(parent, label, widget_fn):
        f = tk.Frame(parent, bg=THEME["bg"])
        f.pack(fill="x", pady=3)
        tk.Label(f, text=label, bg=THEME["bg"], fg=THEME["fg2"],
                 font=get_ui_font(9), width=30, anchor="w").pack(side="left")
        return widget_fn(f)

    def int_entry(parent, key, width=8):
        e = styled_entry(parent, width=width)
        e.insert(0, str(CONTEXT_CONFIG.get(key, 0)))
        e.pack(side="left")
        return e

    def bool_check(parent, key):
        var = tk.BooleanVar(value=CONTEXT_CONFIG.get(key, True))
        cb = tk.Checkbutton(parent, variable=var, bg=THEME["bg"],
                             fg=THEME["fg"], selectcolor=THEME["bg3"],
                             activebackground=THEME["bg"], cursor="hand2")
        cb.pack(side="left")
        return var

    # ── Token Budget ──
    section(body, "TOKEN BUDGET")
    e_model_limit    = row(body, "Model Context Limit (tokens):",    lambda p: int_entry(p, "model_limit"))
    e_max_response   = row(body, "Reserved Response Tokens:",        lambda p: int_entry(p, "max_response_tokens"))

    # ── Per-Mode Limits ──
    section(body, "PER-MODE CONTEXT TOKENS")
    mode_limits = CONTEXT_CONFIG.get("mode_limits", {})

    f_chat = tk.Frame(body, bg=THEME["bg"]); f_chat.pack(fill="x", pady=3)
    tk.Label(f_chat, text="Chat mode history budget:", bg=THEME["bg"], fg=THEME["fg2"],
             font=get_ui_font(9), width=34, anchor="w").pack(side="left")
    e_chat_limit = styled_entry(f_chat, width=8)
    e_chat_limit.insert(0, str(mode_limits.get("chat", 1500)))
    e_chat_limit.pack(side="left")

    f_trans = tk.Frame(body, bg=THEME["bg"]); f_trans.pack(fill="x", pady=3)
    tk.Label(f_trans, text="Translate mode history budget:", bg=THEME["bg"], fg=THEME["fg2"],
             font=get_ui_font(9), width=34, anchor="w").pack(side="left")
    e_trans_limit = styled_entry(f_trans, width=8)
    e_trans_limit.insert(0, str(mode_limits.get("translate", 600)))
    e_trans_limit.pack(side="left")

    # ── Message Filtering ──
    section(body, "MESSAGE FILTERING")
    v_filtering  = row(body, "Enable message filtering:",          lambda p: bool_check(p, "enable_filtering"))

    f_minlen = tk.Frame(body, bg=THEME["bg"]); f_minlen.pack(fill="x", pady=3)
    tk.Label(f_minlen, text="Min content length to keep (chars):", bg=THEME["bg"], fg=THEME["fg2"],
             font=get_ui_font(9), width=34, anchor="w").pack(side="left")
    e_min_len = styled_entry(f_minlen, width=8)
    e_min_len.insert(0, str(CONTEXT_CONFIG.get("min_content_length", 3)))
    e_min_len.pack(side="left")

    # ── Feature Toggles ──
    section(body, "FEATURE TOGGLES")
    v_summary  = row(body, "Enable session summary (memory):",     lambda p: bool_check(p, "enable_summary"))
    v_mode_lim = row(body, "Use per-mode limits:",                 lambda p: bool_check(p, "enable_mode_limits"))
    v_reserve  = row(body, "Reserve tokens for response:",         lambda p: bool_check(p, "enable_response_reservation"))

    def _apply_settings():
        try:
            CONTEXT_CONFIG["model_limit"]    = max(100, int(e_model_limit.get()))
            CONTEXT_CONFIG["max_response_tokens"] = max(50, int(e_max_response.get()))
            CONTEXT_CONFIG["mode_limits"]["chat"]      = max(50, int(e_chat_limit.get()))
            CONTEXT_CONFIG["mode_limits"]["translate"] = max(50, int(e_trans_limit.get()))
            CONTEXT_CONFIG["min_content_length"]       = max(0, int(e_min_len.get()))
            CONTEXT_CONFIG["enable_filtering"]         = v_filtering.get()
            CONTEXT_CONFIG["enable_summary"]           = v_summary.get()
            CONTEXT_CONFIG["enable_mode_limits"]       = v_mode_lim.get()
            CONTEXT_CONFIG["enable_response_reservation"] = v_reserve.get()
            save_config()
            _update_chat_ctx_badge()
            log(" Context settings saved.", "success")
        except ValueError as ex:
            log("⚠️ One of the number fields has an invalid value — make sure they contain only whole numbers.", "error")

    def _reset_ctx():
        from copy import deepcopy
        CONTEXT_CONFIG.update({
            "model_limit": 4000, "max_response_tokens": 800,
            "mode_limits": {"chat": 1500, "translate": 600},
            "min_content_length": 3, "enable_filtering": True,
            "enable_summary": True, "enable_mode_limits": True,
            "enable_response_reservation": True,
        })
        save_config()
        win.destroy()
        open_context_settings()
        log(" Context settings reset to defaults.", "success")

    btn_row = tk.Frame(win, bg=THEME["bg"])
    btn_row.pack(pady=10)
    styled_btn(btn_row, "Apply & Save", _apply_settings, color=THEME["accent"]).pack(side="left", padx=6)
    styled_btn(btn_row, "Reset Defaults", _reset_ctx, color=THEME["yellow"]).pack(side="left", padx=6)
    styled_btn(btn_row, "Close", _on_close, color=THEME["bg3"]).pack(side="left", padx=6)


def _reset_colors():
    for k in ["bg","bg2","bg3","accent","accent2","fg","fg2","green","red","yellow","blue","input_bg"]:
        THEME[k] = DEFAULT_THEME[k]
    save_config(); refresh_all_widgets()
    log(" Colors reset to default.", "success")

def _reset_animation():
    for k in ["bg_anim_speed","bg_particle_count","bg_particle_opacity"]:
        THEME[k] = DEFAULT_THEME[k]
    save_config()
    log(" Animation reset to default.", "success")

def _reset_fonts():
    for k in ["font_family","font_size","log_font_family","log_font_size","corner_radius"]:
        THEME[k] = DEFAULT_THEME.get(k, THEME.get(k))
    save_config(); refresh_all_widgets()
    log(" Fonts reset to default.", "success")

def _reset_accent_fade():
    for k in ["accent_fade","accent_color2"]:
        THEME[k] = DEFAULT_THEME[k]
    save_config()
    root.after(100, lambda: header_canvas.event_generate("<Configure>"))
    log(" Accent fade reset to default.", "success")

def _reset_hotkeys():
    global translate_hotkey, mark_key
    translate_hotkey = "ctrl+shift+s"
    mark_key = "o"
    translate_btn.config(text=translate_hotkey.upper())
    mark_btn.config(text=mark_key.upper())
    apply_hotkeys()
    save_config()
    log(" Hotkeys reset to default.", "success")


# ===================== APPEARANCE DIALOG =====================
_appearance_win = None

def open_appearance():
    global _appearance_win
    if _appearance_win is not None and _appearance_win.winfo_exists():
        _appearance_win.deiconify()
        _appearance_win.lift()
        _appearance_win.focus_force()
        return

    win = tk.Toplevel(root)
    _appearance_win = win
    win.title("Appearance Settings")
    win.geometry("820x700")
    win.configure(bg=THEME["bg"])
    win.resizable(True, True)
    def _on_close():
        global _appearance_win
        _appearance_win = None
        win.destroy()
    win.protocol("WM_DELETE_WINDOW", _on_close)

    notebook_frame = tk.Frame(win, bg=THEME["bg"])
    notebook_frame.pack(fill="both", expand=True, padx=0, pady=0)

    # Tab bar
    tab_var = tk.StringVar(value="Colors")
    tab_bar = tk.Frame(notebook_frame, bg=THEME["bg2"], height=36)
    tab_bar.pack(fill="x")
    tab_content = tk.Frame(notebook_frame, bg=THEME["bg"])
    tab_content.pack(fill="both", expand=True)

    panels = {}
    tab_btns = {}

    def switch_tab(name):
        tab_var.set(name)
        for n, p in panels.items():
            p.pack_forget()
        panels[name].pack(fill="both", expand=True, padx=16, pady=12)
        for n, b in tab_btns.items():
            b._bg = THEME["accent"] if n == name else THEME["bg3"]
            b._fg = "white" if n == name else THEME["fg2"]
            b._draw()

    for tab_name in ["Colors", "Background", "Animation", "Fonts", "Accent Fade", "Window", "Hotkeys"]:
        p = tk.Frame(tab_content, bg=THEME["bg"])
        panels[tab_name] = p
        b = styled_btn(tab_bar, tab_name, lambda n=tab_name: switch_tab(n),
                       color=THEME["bg3"], fg_col=THEME["fg2"], size=9)
        b.pack(side="left", padx=(2, 0), pady=4)
        tab_btns[tab_name] = b

    #  Colors Tab 
    cp = panels["Colors"]
    color_keys = [("Background", "bg"), ("Card BG", "bg2"), ("Dark BG", "bg3"),
                   ("Accent", "accent"), ("Accent 2", "accent2"),
                   ("Foreground", "fg"), ("Subtle FG", "fg2"),
                   ("Green", "green"), ("Red", "red"), ("Yellow", "yellow"),
                   ("Blue", "blue"), ("Input BG", "input_bg")]

    color_entries = {}
    tk.Label(cp, text="Click a color swatch to change it", bg=THEME["bg"], fg=THEME["fg2"],
             font=get_ui_font(9)).grid(row=0, column=0, columnspan=6, sticky="w", pady=(0,8))

    for i, (label, key) in enumerate(color_keys):
        row, col = divmod(i, 3)
        fr = tk.Frame(cp, bg=THEME["bg"])
        fr.grid(row=row+1, column=col, padx=8, pady=4, sticky="w")
        tk.Label(fr, text=label, bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(9), width=10).pack(side="left")

        swatch = tk.Label(fr, bg=THEME[key], width=4, height=1, relief="flat",
                           cursor="hand2", bd=1)
        swatch.pack(side="left", padx=(4,0))

        e = styled_entry(fr, width=9)
        e.insert(0, THEME[key])
        e.pack(side="left", padx=(4,0))
        color_entries[key] = (swatch, e)

        def pick_color(k=key, sw=swatch, en=e):
            col = colorchooser.askcolor(color=THEME[k], title=f"Pick {k}", parent=win)
            if col and col[1]:
                THEME[k] = col[1]
                sw.config(bg=col[1])
                en.delete(0, tk.END)
                en.insert(0, col[1])
        swatch.bind("<Button-1>", lambda e, fn=pick_color: fn())

    def apply_colors():
        for key, (sw, e) in color_entries.items():
            val = e.get().strip()
            if val.startswith("#") and len(val) in (4, 7):
                THEME[key] = val
                sw.config(bg=val)
        save_config()
        refresh_all_widgets()
        log(" Colors applied.", "success")

    btn_row_c = tk.Frame(cp, bg=THEME["bg"])
    btn_row_c.grid(row=10, column=0, columnspan=3, pady=12, sticky="w", padx=8)
    styled_btn(btn_row_c, "Apply Colors", apply_colors, color=THEME["accent"]).pack(side="left", padx=(0,8))
    styled_btn(btn_row_c, "↺ Reset Colors", lambda: (_reset_colors(), win.destroy(), open_appearance()), color=THEME["bg3"]).pack(side="left")

    #  Background Tab 
    bp = tk.Frame(panels["Background"], bg=THEME["bg"])
    bp.pack(fill="both", expand=True)
    # Scrollable
    bg_canvas_inner = tk.Canvas(bp, bg=THEME["bg"], highlightthickness=0)
    bg_scroll = tk.Scrollbar(bp, orient="vertical", command=bg_canvas_inner.yview)
    bg_scroll.pack(side="right", fill="y")
    bg_canvas_inner.pack(side="left", fill="both", expand=True)
    bg_canvas_inner.configure(yscrollcommand=bg_scroll.set)
    bg_inner = tk.Frame(bg_canvas_inner, bg=THEME["bg"])
    bg_canvas_inner.create_window((0,0), window=bg_inner, anchor="nw")
    bg_inner.bind("<Configure>", lambda e: bg_canvas_inner.configure(scrollregion=bg_canvas_inner.bbox("all")))

    tk.Label(bg_inner, text="Background Style", bg=THEME["bg"], fg=THEME["fg"],
             font=get_ui_font(11, True)).pack(anchor="w", pady=(0, 8))

    preset_var = tk.StringVar(value=THEME.get("background_preset", "Deep Space"))
    preset_list_frame = tk.Frame(bg_inner, bg=THEME["bg"])
    preset_list_frame.pack(fill="x", pady=(2, 10))

    def rebuild_preset_list():
        for ch in preset_list_frame.winfo_children():
            ch.destroy()
        COLS = 2
        presets = list(BACKGROUND_PRESETS.items())
        for idx, (pn, p_info) in enumerate(presets):
            grid_row, grid_col = divmod(idx, COLS)
            cell = tk.Frame(preset_list_frame, bg=THEME["bg"])
            cell.grid(row=grid_row, column=grid_col, padx=(0, 16), pady=3, sticky="w")
            c1    = p_info.get("bg_start", "#050510")
            c2    = p_info.get("bg_end",   "#0a0a25")
            ptype = p_info.get("type", "particles")
            tk.Radiobutton(
                cell, text=pn, variable=preset_var, value=pn,
                bg=THEME["bg"], fg=THEME["fg"], activebackground=THEME["bg"],
                selectcolor=THEME["bg3"], font=get_ui_font(9), cursor="hand2",
                width=16, anchor="w"
            ).pack(side="left")
            tk.Label(cell, text="  ", bg=c1, width=2).pack(side="left", padx=(2, 0))
            tk.Label(cell, text="→", bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(8)).pack(side="left", padx=2)
            tk.Label(cell, text="  ", bg=c2, width=2).pack(side="left")
            tk.Label(cell, text=f" [{ptype}]", bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(8)).pack(side="left")

    rebuild_preset_list()

    tk.Frame(bg_inner, bg=THEME["fg2"], height=1).pack(fill="x", pady=(4, 10))
    tk.Label(bg_inner, text="Add Custom Background Style", bg=THEME["bg"], fg=THEME["fg"],
             font=get_ui_font(10, True)).pack(anchor="w", pady=(0, 6))

    def add_custom_style_dialog():
        d = tk.Toplevel(win)
        d.title("Add Custom Background Style")
        d.geometry("480x520")
        d.configure(bg=THEME["bg"])
        d.resizable(False, True)

        tk.Label(d, text="Style Name", bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", padx=14, pady=(12, 2))
        name_e = styled_entry(d, width=36)
        name_e.pack(anchor="w", padx=14)

        tk.Label(d, text="Type", bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", padx=14, pady=(8, 2))
        type_var = tk.StringVar(value="particles")
        type_combo = ttk.Combobox(d, textvariable=type_var, values=["particles", "waves", "grid", "gradient_mesh", "vaporwave", "solid", "solid_gradient"], state="readonly", width=24)
        type_combo.pack(anchor="w", padx=14)

        # ── helper to make a labeled color row ──────────────────────────────
        def make_color_row(parent, label, default):
            row = tk.Frame(parent, bg=THEME["bg"])
            row.pack(anchor="w", padx=14, pady=(6, 0), fill="x")
            tk.Label(row, text=label, bg=THEME["bg"], fg=THEME["fg2"],
                     font=get_ui_font(9), width=14, anchor="w").pack(side="left")
            e = styled_entry(row, width=10)
            e.insert(0, default)
            e.pack(side="left", padx=(4, 6))
            sw = tk.Label(row, bg=default, width=3, height=1, relief="flat", cursor="hand2")
            sw.pack(side="left")
            def choose(en=e, s=sw):
                c = colorchooser.askcolor(color=en.get().strip() or "#ffffff", parent=d)
                if c and c[1]:
                    en.delete(0, tk.END); en.insert(0, c[1]); s.config(bg=c[1])
            sw.bind("<Button-1>", lambda _ev: choose())
            e.bind("<KeyRelease>", lambda _ev, en=e, s=sw: (
                s.config(bg=en.get().strip()) if len(en.get().strip()) in (4,7) and en.get().startswith("#") else None))
            return e

        tk.Frame(d, bg=THEME["fg2"], height=1).pack(fill="x", padx=14, pady=(12, 4))
        tk.Label(d, text="Background Gradient", bg=THEME["bg"], fg=THEME["fg"],
                 font=get_ui_font(9, True)).pack(anchor="w", padx=14)
        start_e  = make_color_row(d, "Start Color",  "#050510")
        end_e    = make_color_row(d, "End Color",    "#0a0a25")

        # ── dynamic section rebuilt when type changes ────────────────────────
        dynamic_frame = tk.Frame(d, bg=THEME["bg"])
        dynamic_frame.pack(fill="x")

        color_entries = {}   # label -> entry widget

        def rebuild_dynamic(*_):
            for ch in dynamic_frame.winfo_children():
                ch.destroy()
            color_entries.clear()
            t = type_var.get()

            tk.Frame(dynamic_frame, bg=THEME["fg2"], height=1).pack(fill="x", padx=14, pady=(10, 4))

            if t == "vaporwave":
                tk.Label(dynamic_frame, text="Vaporwave Colors", bg=THEME["bg"], fg=THEME["fg"],
                         font=get_ui_font(9, True)).pack(anchor="w", padx=14)
                color_entries["grid_color"]  = make_color_row(dynamic_frame, "Grid Color 1 (magenta)", "#ff00ff")
                color_entries["grid_color2"] = make_color_row(dynamic_frame, "Grid Color 2 (cyan)",    "#00ffff")
                color_entries["sun_color1"]  = make_color_row(dynamic_frame, "Sun Top Color",          "#ff6ec7")
                color_entries["sun_color2"]  = make_color_row(dynamic_frame, "Sun Bottom Color",       "#ff9d00")
                color_entries["particle_color"]  = make_color_row(dynamic_frame, "Particle Color 1",   "#ff00ff")
                color_entries["particle_color2"] = make_color_row(dynamic_frame, "Particle Color 2",   "#00ffff")

            elif t in ("particles",):
                tk.Label(dynamic_frame, text="Particle Colors", bg=THEME["bg"], fg=THEME["fg"],
                         font=get_ui_font(9, True)).pack(anchor="w", padx=14)
                color_entries["particle_color"]  = make_color_row(dynamic_frame, "Particle Color 1",   "#6c63ff")
                color_entries["particle_color2"] = make_color_row(dynamic_frame, "Particle Color 2",   "#00e5a0")

            elif t == "grid":
                tk.Label(dynamic_frame, text="Grid Colors", bg=THEME["bg"], fg=THEME["fg"],
                         font=get_ui_font(9, True)).pack(anchor="w", padx=14)
                color_entries["grid_color"]    = make_color_row(dynamic_frame, "Grid Line Color",  "#1a1a4e")
                color_entries["accent_color"]  = make_color_row(dynamic_frame, "Accent / Glitch",  "#ff00ff")
                color_entries["particle_color"]  = make_color_row(dynamic_frame, "Particle Color 1","#ff00ff")
                color_entries["particle_color2"] = make_color_row(dynamic_frame, "Particle Color 2","#00ffff")

            elif t == "waves":
                tk.Label(dynamic_frame, text="Wave Colors", bg=THEME["bg"], fg=THEME["fg"],
                         font=get_ui_font(9, True)).pack(anchor="w", padx=14)
                color_entries["wave_color"]  = make_color_row(dynamic_frame, "Wave Color 1",       "#1a9fc0")
                color_entries["wave_color2"] = make_color_row(dynamic_frame, "Wave Color 2",       "#0d5f7a")
                color_entries["wave_color3"] = make_color_row(dynamic_frame, "Grid / Dark Color",  "#0a1520")
                color_entries["foam_color"]  = make_color_row(dynamic_frame, "Foam / Crest Color", "#e0f4ff")

            elif t == "gradient_mesh":
                tk.Label(dynamic_frame, text="Mesh Colors", bg=THEME["bg"], fg=THEME["fg"],
                         font=get_ui_font(9, True)).pack(anchor="w", padx=14)
                color_entries["mesh_color1"] = make_color_row(dynamic_frame, "Mesh Color 1", "#6c63ff")
                color_entries["mesh_color2"] = make_color_row(dynamic_frame, "Mesh Color 2", "#00e5a0")
                color_entries["mesh_color3"] = make_color_row(dynamic_frame, "Mesh Color 3", "#ff5f6d")
                color_entries["mesh_color4"] = make_color_row(dynamic_frame, "Mesh Color 4", "#ffd166")

            else:
                tk.Label(dynamic_frame, text="(No extra colors for this type)",
                         bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", padx=14)

            d.update_idletasks()

        type_combo.bind("<<ComboboxSelected>>", rebuild_dynamic)
        rebuild_dynamic()

        def do_add():
            name = name_e.get().strip()
            if not name:
                return
            t = type_var.get()
            new_style = {
                "type": t,
                "bg_start": start_e.get().strip() or "#050510",
                "bg_end":   end_e.get().strip()   or "#0a0a25",
                "particle_count":   int(THEME.get("bg_particle_count", 40)),
                "particle_opacity": float(THEME.get("bg_particle_opacity", 0.85)),
                "anim_speed":       float(THEME.get("bg_anim_speed", 1.0)),
            }
            for key, entry in color_entries.items():
                val = entry.get().strip()
                if key == "mesh_color1": new_style.setdefault("colors", [None,None,None,None])[0] = val or "#6c63ff"; continue
                if key == "mesh_color2": new_style.setdefault("colors", [None,None,None,None])[1] = val or "#00e5a0"; continue
                if key == "mesh_color3": new_style.setdefault("colors", [None,None,None,None])[2] = val or "#ff5f6d"; continue
                if key == "mesh_color4": new_style.setdefault("colors", [None,None,None,None])[3] = val or "#ffd166"; continue
                new_style[key] = val
            if t == "vaporwave":
                new_style.setdefault("scanline_opacity", 0.18)
                new_style.setdefault("glow_enabled", True)

            BACKGROUND_PRESETS[name] = new_style
            preset_var.set(name)
            rebuild_preset_list()
            save_config()
            log(f"Background style added: {name}", "success")
            d.destroy()

        styled_btn(d, "+ Add Custom Style", do_add, color="#0369a1").pack(anchor="w", padx=14, pady=14)

    styled_btn(bg_inner, "+ Add Custom Style", add_custom_style_dialog, color="#0369a1", size=9).pack(anchor="w", pady=(0, 10))

    def delete_selected_style():
        name = preset_var.get().strip()
        if not name:
            return
        if name in BUILTIN_PRESET_NAMES:
            log("⚠️ Built-in background styles can't be deleted — only custom ones you've added can be removed.", "warn")
            return
        if name in BACKGROUND_PRESETS:
            del BACKGROUND_PRESETS[name]
            fallback = "Deep Space" if "Deep Space" in BACKGROUND_PRESETS else next(iter(BACKGROUND_PRESETS.keys()))
            preset_var.set(fallback)
            THEME["background_preset"] = fallback
            rebuild_preset_list()
            bg_canvas.particles = []
            bg_canvas._render_bg()
            save_config()
            log(f"Background style deleted: {name}", "success")

    styled_btn(bg_inner, "Delete Selected Style", delete_selected_style, color=THEME["red"], size=9).pack(anchor="w", pady=(0, 10))

    # Custom gradient
    tk.Label(bg_inner, text=" Custom Background Colors ", bg=THEME["bg"],
             fg=THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", pady=(8,4))

    custom_bg_var = tk.BooleanVar(value=THEME.get("custom_bg_enabled", False))
    tk.Checkbutton(bg_inner, text="Override preset colors with custom gradient",
                    variable=custom_bg_var,
                    bg=THEME["bg"], fg=THEME["fg"], activebackground=THEME["bg"],
                    selectcolor=THEME["bg3"], font=get_ui_font(9), cursor="hand2"
                    ).pack(anchor="w", pady=(0,4))

    gradient_var = tk.BooleanVar(value=THEME.get("custom_bg_gradient", True))
    tk.Checkbutton(bg_inner, text="Use gradient (uncheck for solid color)",
                    variable=gradient_var,
                    bg=THEME["bg"], fg=THEME["fg"], activebackground=THEME["bg"],
                    selectcolor=THEME["bg3"], font=get_ui_font(9), cursor="hand2"
                    ).pack(anchor="w", pady=(0,4))

    custom_row = tk.Frame(bg_inner, bg=THEME["bg"])
    custom_row.pack(anchor="w", pady=4)
    tk.Label(custom_row, text="Start:", bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(9)).pack(side="left")
    bg_start_e = styled_entry(custom_row, width=10)
    bg_start_e.insert(0, THEME.get("custom_bg_start", "#050510"))
    bg_start_e.pack(side="left", padx=(4,6))
    bg_start_sw = tk.Label(custom_row, bg=THEME.get("custom_bg_start", "#050510"),
                            width=3, height=1, cursor="hand2", bd=1, relief="flat")
    bg_start_sw.pack(side="left")
    tk.Label(custom_row, text="  End:", bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(9)).pack(side="left")
    bg_end_e = styled_entry(custom_row, width=10)
    bg_end_e.insert(0, THEME.get("custom_bg_end", "#0a0a25"))
    bg_end_e.pack(side="left", padx=(4,6))
    bg_end_sw = tk.Label(custom_row, bg=THEME.get("custom_bg_end", "#0a0a25"),
                          width=3, height=1, cursor="hand2", bd=1, relief="flat")
    bg_end_sw.pack(side="left")

    def pick_bg_start():
        c = colorchooser.askcolor(color=THEME.get("custom_bg_start","#050510"), parent=win)
        if c and c[1]:
            bg_start_e.delete(0, tk.END); bg_start_e.insert(0, c[1])
            bg_start_sw.config(bg=c[1])
    def pick_bg_end():
        c = colorchooser.askcolor(color=THEME.get("custom_bg_end","#0a0a25"), parent=win)
        if c and c[1]:
            bg_end_e.delete(0, tk.END); bg_end_e.insert(0, c[1])
            bg_end_sw.config(bg=c[1])
    bg_start_sw.bind("<Button-1>", lambda e: pick_bg_start())
    bg_end_sw.bind("<Button-1>", lambda e: pick_bg_end())

    # Image background
    tk.Label(bg_inner, text=" Image Background ", bg=THEME["bg"],
             fg=THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", pady=(12,4))
    img_row = tk.Frame(bg_inner, bg=THEME["bg"])
    img_row.pack(anchor="w", pady=4)
    img_path_var = tk.StringVar(value=THEME.get("bg_image_path", ""))
    img_path_e = styled_entry(img_row, width=38)
    img_path_e.insert(0, THEME.get("bg_image_path", ""))
    img_path_e.pack(side="left", padx=(0, 8))

    def browse_image():
        from tkinter import filedialog
        path = filedialog.askopenfilename(
            parent=win,
            title="Select Background Image",
            filetypes=[("Image files", "*.png *.jpg *.jpeg *.bmp *.gif *.webp"), ("All files", "*.*")]
        )
        if path:
            img_path_e.delete(0, tk.END)
            img_path_e.insert(0, path)
    styled_btn(img_row, "Browse...", browse_image, color=THEME["bg3"], size=9).pack(side="left")
    styled_btn(img_row, "Clear", lambda: img_path_e.delete(0, tk.END), color=THEME["red"], size=9).pack(side="left", padx=(6,0))

    def apply_bg():
        THEME["background_preset"] = preset_var.get()
        THEME["custom_bg_enabled"] = custom_bg_var.get()
        THEME["custom_bg_gradient"] = gradient_var.get()
        THEME["custom_bg_start"] = bg_start_e.get().strip()
        THEME["custom_bg_end"] = bg_end_e.get().strip()
        THEME["bg_image_path"] = img_path_e.get().strip()
        bg_canvas.particles = []  # reset particles on preset change
        bg_canvas._render_bg()
        save_config()
        log(" Background applied.", "success")
    styled_btn(bg_inner, "Apply Background", apply_bg, color=THEME["accent"]).pack(anchor="w", pady=12)

    #  Animation Tab 
    ap = panels["Animation"]
    tk.Label(ap, text="Animation Settings", bg=THEME["bg"], fg=THEME["fg"],
             font=get_ui_font(12, True)).pack(anchor="w", pady=(0,8))
    tk.Label(ap, text="These settings apply to all animated backgrounds.",
             bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", pady=(0,12))

    def make_slider_row(parent, label, theme_key, from_, to_, resolution=0.1, fmt="{:.1f}"):
        row = tk.Frame(parent, bg=THEME["bg"])
        row.pack(anchor="w", fill="x", pady=6)
        tk.Label(row, text=label, bg=THEME["bg"], fg=THEME["fg2"],
                 font=get_ui_font(9), width=22, anchor="w").pack(side="left")
        var = tk.DoubleVar(value=THEME.get(theme_key, (from_ + to_) / 2))
        val_lbl = tk.Label(row, text=fmt.format(var.get()), bg=THEME["bg"],
                            fg=THEME["fg"], font=get_ui_font(9), width=5)
        def on_change(v, vl=val_lbl, f=fmt, var=var):
            try: vl.config(text=f.format(float(v)))
            except: pass
        scale = tk.Scale(row, from_=from_, to=to_, orient="horizontal",
                          variable=var, resolution=resolution,
                          bg=THEME["bg"], fg=THEME["fg"],
                          troughcolor=THEME["bg2"], highlightthickness=0,
                          length=250, sliderrelief="flat",
                          command=on_change, showvalue=False)
        scale.pack(side="left", padx=(8, 4))
        val_lbl.pack(side="left")
        return var

    speed_var = make_slider_row(ap, "Animation Speed", "bg_anim_speed", 0.1, 5.0, 0.1)
    count_var = make_slider_row(ap, "Particle Emit Rate (count)", "bg_particle_count", 5, 150, 1, "{:.0f}")
    opacity_var = make_slider_row(ap, "Particle Transparency (opacity)", "bg_particle_opacity", 0.05, 1.0, 0.05)

    tk.Label(ap, text="Higher opacity = more opaque. Lower = more transparent.",
             bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(8)).pack(anchor="w", pady=(0,12))

    def apply_animation():
        THEME["bg_anim_speed"] = round(speed_var.get(), 2)
        THEME["bg_particle_count"] = int(count_var.get())
        THEME["bg_particle_opacity"] = round(opacity_var.get(), 2)
        bg_canvas.particles = []  # respawn
        save_config()
        log(" Animation settings applied.", "success")
    anim_btn_row = tk.Frame(ap, bg=THEME["bg"])
    anim_btn_row.pack(anchor="w", pady=8)
    styled_btn(anim_btn_row, "Apply Animation", apply_animation, color=THEME["accent"]).pack(side="left", padx=(0,8))
    def _reset_anim_ui():
        speed_var.set(DEFAULT_THEME["bg_anim_speed"])
        count_var.set(DEFAULT_THEME["bg_particle_count"])
        opacity_var.set(DEFAULT_THEME["bg_particle_opacity"])
        _reset_animation()
    styled_btn(anim_btn_row, "↺ Reset Animation", _reset_anim_ui, color=THEME["bg3"]).pack(side="left")

    #  Fonts Tab 
    fp = panels["Fonts"]
    tk.Label(fp, text="UI Font", bg=THEME["bg"], fg=THEME["fg"],
             font=get_ui_font(11, True)).pack(anchor="w", pady=(0,6))

    ui_font_row = tk.Frame(fp, bg=THEME["bg"])
    ui_font_row.pack(anchor="w", pady=4)
    tk.Label(ui_font_row, text="Family:", bg=THEME["bg"], fg=THEME["fg2"],
             font=get_ui_font(9)).pack(side="left")
    ui_font_var = tk.StringVar(value=THEME.get("font_family", "Segoe UI"))
    ui_font_combo = ttk.Combobox(ui_font_row, textvariable=ui_font_var,
        values=AVAILABLE_FONTS_UI, state="normal", width=24)
    ui_font_combo.pack(side="left", padx=(8,16))
    tk.Label(ui_font_row, text="Size:", bg=THEME["bg"], fg=THEME["fg2"],
             font=get_ui_font(9)).pack(side="left")
    ui_size_var = tk.IntVar(value=THEME.get("font_size", 10))
    ui_size_spin = tk.Spinbox(ui_font_row, from_=7, to=24, textvariable=ui_size_var,
                               width=4, bg=THEME["input_bg"], fg=THEME["fg"],
                               relief="flat", font=get_ui_font(9),
                               buttonbackground=THEME["bg2"])
    ui_size_spin.pack(side="left")

    tk.Label(fp, text="Log / Output Font", bg=THEME["bg"], fg=THEME["fg"],
             font=get_ui_font(11, True)).pack(anchor="w", pady=(12,6))
    log_font_row = tk.Frame(fp, bg=THEME["bg"])
    log_font_row.pack(anchor="w", pady=4)
    tk.Label(log_font_row, text="Family:", bg=THEME["bg"], fg=THEME["fg2"],
             font=get_ui_font(9)).pack(side="left")
    log_font_var = tk.StringVar(value=THEME.get("log_font_family", "Cascadia Code"))
    log_font_combo = ttk.Combobox(log_font_row, textvariable=log_font_var,
        values=AVAILABLE_FONTS_MONO + AVAILABLE_FONTS_UI, state="normal", width=24)
    log_font_combo.pack(side="left", padx=(8,16))
    tk.Label(log_font_row, text="Size:", bg=THEME["bg"], fg=THEME["fg2"],
             font=get_ui_font(9)).pack(side="left")
    log_size_var = tk.IntVar(value=THEME.get("log_font_size", 10))
    log_size_spin = tk.Spinbox(log_font_row, from_=7, to=24, textvariable=log_size_var,
                                width=4, bg=THEME["input_bg"], fg=THEME["fg"],
                                relief="flat", font=get_ui_font(9),
                                buttonbackground=THEME["bg2"])
    log_size_spin.pack(side="left")

    # Custom font adder
    tk.Label(fp, text=" Add Custom Font ", bg=THEME["bg"], fg=THEME["fg2"],
             font=get_ui_font(9)).pack(anchor="w", pady=(12,4))
    add_font_row = tk.Frame(fp, bg=THEME["bg"])
    add_font_row.pack(anchor="w")
    custom_font_e = styled_entry(add_font_row, width=22)
    custom_font_e.pack(side="left", padx=(0,8))
    custom_font_e.insert(0, "e.g. Fira Code")
    def add_custom_font():
        fname = custom_font_e.get().strip()
        if not fname or fname == "e.g. Fira Code":
            return
        if fname not in AVAILABLE_FONTS_UI:
            AVAILABLE_FONTS_UI.append(fname)
            ui_font_combo["values"] = AVAILABLE_FONTS_UI
        if fname not in AVAILABLE_FONTS_MONO:
            AVAILABLE_FONTS_MONO.append(fname)
            log_font_combo["values"] = AVAILABLE_FONTS_MONO + AVAILABLE_FONTS_UI
        log(f" Font '{fname}' added to lists.", "success")
    styled_btn(add_font_row, "+ Add", add_custom_font, color=THEME["bg3"], size=9).pack(side="left")
    tk.Label(fp, text="(Font must be installed on your system to work)", bg=THEME["bg"],
             fg=THEME["fg2"], font=get_ui_font(8)).pack(anchor="w")

    # Corner radius
    tk.Label(fp, text="Corner Radius", bg=THEME["bg"], fg=THEME["fg"],
             font=get_ui_font(10, True)).pack(anchor="w", pady=(12,4))
    radius_row = tk.Frame(fp, bg=THEME["bg"])
    radius_row.pack(anchor="w")
    radius_var = tk.IntVar(value=THEME.get("corner_radius", 12))
    radius_scale = tk.Scale(radius_row, from_=0, to=28, orient="horizontal",
                             variable=radius_var, bg=THEME["bg"], fg=THEME["fg"],
                             troughcolor=THEME["bg2"], highlightthickness=0,
                             length=200, sliderrelief="flat")
    radius_scale.pack(side="left")
    tk.Label(radius_row, text="px", bg=THEME["bg"], fg=THEME["fg2"],
             font=get_ui_font(9)).pack(side="left", padx=4)

    preview_font_lbl = tk.Label(fp, text="Preview: The quick brown fox jumps over the lazy dog",
                                 bg=THEME["bg"], fg=THEME["fg"], font=get_ui_font(10))
    preview_font_lbl.pack(anchor="w", pady=(16,0))

    def update_font_preview(*args):
        try:
            preview_font_lbl.config(font=(ui_font_var.get(), ui_size_var.get()))
        except: pass
    ui_font_combo.bind("<<ComboboxSelected>>", update_font_preview)
    ui_font_combo.bind("<KeyRelease>", lambda e: root.after(300, update_font_preview))
    ui_size_spin.config(command=update_font_preview)

    def apply_fonts():
        THEME["font_family"] = ui_font_var.get()
        THEME["font_size"] = ui_size_var.get()
        THEME["log_font_family"] = log_font_var.get()
        THEME["log_font_size"] = log_size_var.get()
        THEME["corner_radius"] = radius_var.get()
        refresh_all_widgets()
        save_config()
        log(" Font settings applied.", "success")
    font_btn_row = tk.Frame(fp, bg=THEME["bg"])
    font_btn_row.pack(anchor="w", pady=12)
    styled_btn(font_btn_row, "Apply Fonts", apply_fonts, color=THEME["accent"]).pack(side="left", padx=(0,8))
    def _reset_fonts_ui():
        ui_font_var.set(DEFAULT_THEME.get("font_family","Segoe UI"))
        ui_size_var.set(DEFAULT_THEME.get("font_size",10))
        log_font_var.set(DEFAULT_THEME.get("log_font_family","Cascadia Code"))
        log_size_var.set(DEFAULT_THEME.get("log_font_size",10))
        radius_var.set(DEFAULT_THEME.get("corner_radius",12))
        _reset_fonts()
    styled_btn(font_btn_row, "↺ Reset Fonts", _reset_fonts_ui, color=THEME["bg3"]).pack(side="left")

    #  Accent Fade Tab 
    afp = panels["Accent Fade"]
    tk.Label(afp, text="Accent Gradient / Fade", bg=THEME["bg"], fg=THEME["fg"],
             font=get_ui_font(12, True)).pack(anchor="w", pady=(0,8))
    tk.Label(afp, text="The header and card borders can fade between two accent colors.",
             bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(9)).pack(anchor="w")

    fade_var = tk.BooleanVar(value=THEME.get("accent_fade", True))
    tk.Checkbutton(afp, text="Enable accent fade / gradient", variable=fade_var,
                    bg=THEME["bg"], fg=THEME["fg"], activebackground=THEME["bg"],
                    selectcolor=THEME["bg3"], font=get_ui_font(9), cursor="hand2"
                    ).pack(anchor="w", pady=(12,8))

    accent2_row = tk.Frame(afp, bg=THEME["bg"])
    accent2_row.pack(anchor="w", pady=4)
    tk.Label(accent2_row, text="Second accent color:", bg=THEME["bg"], fg=THEME["fg2"],
             font=get_ui_font(9)).pack(side="left")
    accent2_swatch = tk.Label(accent2_row, bg=THEME.get("accent_color2", "#00e5a0"),
                               width=4, height=1, relief="flat", cursor="hand2")
    accent2_swatch.pack(side="left", padx=(8,4))
    accent2_e = styled_entry(accent2_row, width=10)
    accent2_e.insert(0, THEME.get("accent_color2", "#00e5a0"))
    accent2_e.pack(side="left")

    def pick_accent2():
        c = colorchooser.askcolor(color=THEME.get("accent_color2","#00e5a0"), parent=win)
        if c and c[1]:
            accent2_e.delete(0, tk.END); accent2_e.insert(0, c[1])
            accent2_swatch.config(bg=c[1])
    accent2_swatch.bind("<Button-1>", lambda e: pick_accent2())

    grad_canvas = tk.Canvas(afp, height=30, bg=THEME["bg"], highlightthickness=0)
    grad_canvas.pack(fill="x", pady=(12,4))

    def draw_fade_preview(*args):
        grad_canvas.delete("all")
        w = grad_canvas.winfo_width()
        if w < 2: return
        c1 = THEME["accent"]
        c2 = accent2_e.get().strip() if fade_var.get() else THEME["accent"]
        if not (c2.startswith("#") and len(c2) in (4,7)):
            c2 = THEME["accent"]
        step = max(1, w // 80)
        for i in range(0, w, step):
            t = i / max(w-1, 1)
            try:
                col = interpolate_color(c1, c2, t)
                grad_canvas.create_rectangle(i, 0, i+step+1, 30, fill=col, outline="")
            except: pass
    grad_canvas.bind("<Configure>", draw_fade_preview)
    accent2_e.bind("<KeyRelease>", lambda e: root.after(100, draw_fade_preview))
    fade_var.trace("w", lambda *a: root.after(100, draw_fade_preview))
    root.after(300, draw_fade_preview)

    def apply_fade():
        THEME["accent_fade"] = fade_var.get()
        val = accent2_e.get().strip()
        if val.startswith("#") and len(val) in (4, 7):
            THEME["accent_color2"] = val
        save_config()
        root.after(100, lambda: header_canvas.event_generate("<Configure>"))
        log(" Accent fade applied.", "success")
    fade_btn_row = tk.Frame(afp, bg=THEME["bg"])
    fade_btn_row.pack(anchor="w", pady=12)
    styled_btn(fade_btn_row, "Apply Fade", apply_fade, color=THEME["accent"]).pack(side="left", padx=(0,8))
    def _reset_fade_ui():
        fade_var.set(DEFAULT_THEME["accent_fade"])
        accent2_e.delete(0,tk.END); accent2_e.insert(0, DEFAULT_THEME["accent_color2"])
        accent2_swatch.config(bg=DEFAULT_THEME["accent_color2"])
        _reset_accent_fade()
        draw_fade_preview()
    styled_btn(fade_btn_row, "↺ Reset Fade", _reset_fade_ui, color=THEME["bg3"]).pack(side="left")

    #  Window Tab 
    wp = panels["Window"]
    tk.Label(wp, text="Window Settings", bg=THEME["bg"], fg=THEME["fg"],
             font=get_ui_font(12, True)).pack(anchor="w", pady=(0,8))

    titlebar_var = tk.BooleanVar(value=THEME.get("titlebar_hidden", True))
    tk.Checkbutton(wp, text="Hide system title bar (use custom header bar with drag & window controls)",
                    variable=titlebar_var,
                    bg=THEME["bg"], fg=THEME["fg"], activebackground=THEME["bg"],
                    selectcolor=THEME["bg3"], font=get_ui_font(9), cursor="hand2"
                    ).pack(anchor="w", pady=(0,8))
    tk.Label(wp, text="Titlebar mode applies immediately.",
             bg=THEME["bg"], fg=THEME["yellow"], font=get_ui_font(9)).pack(anchor="w", pady=(0,12))

    fx_var = tk.BooleanVar(value=THEME.get("fx_overlay_enabled", True))
    tk.Checkbutton(
        wp, text="Show animated background over main interface",
        variable=fx_var, bg=THEME["bg"], fg=THEME["fg"],
        activebackground=THEME["bg"], selectcolor=THEME["bg3"],
        font=get_ui_font(9), cursor="hand2"
    ).pack(anchor="w", pady=(0, 6))

    fx_log_var = tk.BooleanVar(value=THEME.get("fx_over_log", False))
    tk.Checkbutton(
        wp, text="Enable animation over translate output panel (restarts app)",
        variable=fx_log_var, bg=THEME["bg"], fg=THEME["fg"],
        activebackground=THEME["bg"], selectcolor=THEME["bg3"],
        font=get_ui_font(9), cursor="hand2"
    ).pack(anchor="w", pady=(0, 10))

    # Card transparency
    tk.Frame(wp, bg=THEME["fg2"], height=1).pack(fill="x", pady=(2, 10))
    tk.Label(wp, text="Card Transparency", bg=THEME["bg"], fg=THEME["fg"],
             font=get_ui_font(10, True)).pack(anchor="w", pady=(0, 4))

    card_trans_var = tk.BooleanVar(value=THEME.get("card_transparency", False))
    tk.Checkbutton(
        wp, text="Show animated background through cards and output panel",
        variable=card_trans_var, bg=THEME["bg"], fg=THEME["fg"],
        activebackground=THEME["bg"], selectcolor=THEME["bg3"],
        font=get_ui_font(9), cursor="hand2"
    ).pack(anchor="w", pady=(0, 6))

    tk.Label(wp, text="Card fill opacity (0 = fully transparent, 1 = solid):",
             bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(9)).pack(anchor="w")
    card_op_row = tk.Frame(wp, bg=THEME["bg"])
    card_op_row.pack(anchor="w", pady=(4, 10))
    card_op_var = tk.DoubleVar(value=THEME.get("bg_card_opacity", 0.72))
    card_op_lbl = tk.Label(card_op_row, text=f"{card_op_var.get():.2f}",
                            bg=THEME["bg"], fg=THEME["fg"], font=get_ui_font(9), width=5)
    def _on_card_op(v):
        card_op_lbl.config(text=f"{float(v):.2f}")
    card_op_scale = tk.Scale(card_op_row, from_=0.05, to=1.0, orient="horizontal",
                              variable=card_op_var, resolution=0.05,
                              bg=THEME["bg"], fg=THEME["fg"],
                              troughcolor=THEME["bg2"], highlightthickness=0,
                              length=220, sliderrelief="flat",
                              command=_on_card_op, showvalue=False)
    card_op_scale.pack(side="left", padx=(0, 6))
    card_op_lbl.pack(side="left")
    tk.Frame(wp, bg=THEME["fg2"], height=1).pack(fill="x", pady=(2, 10))

    # OCR Overlay Settings
    tk.Label(wp, text="OCR Result Overlay", bg=THEME["bg"], fg=THEME["fg"],
             font=get_ui_font(10, True)).pack(anchor="w", pady=(0, 6))

    tk.Label(wp, text="How long the overlay stays on screen before closing automatically (0 = never auto-close):",
             bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(9), wraplength=520, justify="left"
             ).pack(anchor="w")

    lifetime_row = tk.Frame(wp, bg=THEME["bg"])
    lifetime_row.pack(anchor="w", pady=(4, 8))
    lifetime_var = tk.IntVar(value=int(THEME.get("ocr_overlay_lifetime", 8)))
    lifetime_lbl = tk.Label(lifetime_row, text=f"{lifetime_var.get()}s",
                             bg=THEME["bg"], fg=THEME["fg"], font=get_ui_font(9), width=4)
    def _on_lifetime(v):
        val = int(float(v))
        lifetime_lbl.config(text="∞" if val == 0 else f"{val}s")
    tk.Scale(lifetime_row, from_=0, to=30, orient="horizontal",
             variable=lifetime_var, resolution=1,
             bg=THEME["bg"], fg=THEME["fg"], troughcolor=THEME["bg2"],
             highlightthickness=0, length=200, sliderrelief="flat",
             command=_on_lifetime, showvalue=False).pack(side="left", padx=(0, 6))
    lifetime_lbl.pack(side="left")
    tk.Label(lifetime_row, text="  (0 = stays open forever)",
             bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(8)).pack(side="left", padx=(8, 0))

    copy_close_var = tk.BooleanVar(value=THEME.get("ocr_show_copy_close", True))
    tk.Checkbutton(
        wp, text="Show 'Copy & Close' and 'Keep Open' buttons on overlay",
        variable=copy_close_var, bg=THEME["bg"], fg=THEME["fg"],
        activebackground=THEME["bg"], selectcolor=THEME["bg3"],
        font=get_ui_font(9), cursor="hand2"
    ).pack(anchor="w", pady=(0, 10))

    tk.Frame(wp, bg=THEME["fg2"], height=1).pack(fill="x", pady=(2, 10))

    tk.Label(wp, text=" Window Position & Size ", bg=THEME["bg"],
             fg=THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", pady=(4,8))
    pos_row = tk.Frame(wp, bg=THEME["bg"])
    pos_row.pack(anchor="w")
    styled_btn(pos_row, "Center Window", lambda: root.eval('tk::PlaceWindow . center'),
               color=THEME["bg3"], size=9).pack(side="left", padx=(0,8))
    styled_btn(pos_row, "Reset Size (1080x720)",
               lambda: root.geometry("1080x720"), color=THEME["bg3"], size=9).pack(side="left")

    def apply_window():
        THEME["titlebar_hidden"] = titlebar_var.get()
        THEME["fx_overlay_enabled"] = fx_var.get()
        THEME["fx_over_log"] = fx_log_var.get()
        THEME["card_transparency"] = card_trans_var.get()
        THEME["bg_card_opacity"] = round(card_op_var.get(), 2)
        THEME["ocr_overlay_lifetime"] = int(lifetime_var.get())
        THEME["ocr_show_copy_close"] = copy_close_var.get()
        apply_titlebar_mode(titlebar_var.get())
        # Toggle animated background visibility
        if THEME["fx_overlay_enabled"]:
            bg_canvas.place(x=0, y=0, relwidth=1, relheight=1)
            bg_canvas.running = True
            bg_canvas._render_bg()
        else:
            bg_canvas.running = False
            bg_canvas.place_forget()
        # Force a sync so transparency changes apply immediately
        root.after(100, bg_canvas._sync_transparent_widgets)
        save_config()
        log("Window settings saved.", "success")
    styled_btn(wp, "Apply Window Settings", apply_window, color=THEME["accent"]).pack(anchor="w", pady=12)

    #  Hotkeys Tab 
    hkp = panels["Hotkeys"]
    tk.Label(hkp, text="Hotkey Settings", bg=THEME["bg"], fg=THEME["fg"],
             font=get_ui_font(12, True)).pack(anchor="w", pady=(0, 8))
    tk.Label(hkp, text="Click a button to re-bind that key. Press your new key combo when prompted.",
             bg=THEME["bg"], fg=THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", pady=(0, 14))

    def make_hk_row(parent, label, get_val, change_fn):
        row = tk.Frame(parent, bg=THEME["bg"])
        row.pack(anchor="w", fill="x", pady=6)
        tk.Label(row, text=label, bg=THEME["bg"], fg=THEME["fg2"],
                 font=get_ui_font(9), width=24, anchor="w").pack(side="left")
        cur_lbl = tk.Label(row, text=get_val(), bg=THEME["bg3"], fg=THEME["fg"],
                           font=get_ui_font(9, True), padx=10, pady=4, relief="flat")
        cur_lbl.pack(side="left", padx=(0, 8))
        def rebind(lbl=cur_lbl, fn=change_fn, gv=get_val):
            fn()
            lbl.after(1200, lambda: lbl.config(text=gv()))
        styled_btn(row, "Change", rebind, color=THEME["bg3"], size=9).pack(side="left")

    make_hk_row(hkp, "Translate hotkey:", lambda: translate_hotkey.upper(), change_translate_key)
    make_hk_row(hkp, "Mark key (region select):", lambda: mark_key.upper(), change_mark_key)

    tk.Frame(hkp, bg=THEME["fg2"], height=1).pack(fill="x", pady=(10, 10))
    styled_btn(hkp, "↺ Reset All Hotkeys to Default", _reset_hotkeys, color=THEME["bg3"]).pack(anchor="w")

    switch_tab("Colors")


# ===================== ADD LANGUAGE DIALOG =====================
def add_language_dialog():
    win = tk.Toplevel(root)
    win.title("Add Custom Language")
    win.geometry("360x200")
    win.configure(bg=THEME["bg"])
    win.resizable(False, False)

    tk.Label(win, text="Language Name  (e.g. Burmese)", bg=THEME["bg"], fg=THEME["fg2"],
             font=get_ui_font(9)).pack(pady=(18, 2))
    name_e = styled_entry(win, width=32)
    name_e.pack()

    tk.Label(win, text="Tesseract Code  (e.g. mya, tha, jpn)", bg=THEME["bg"], fg=THEME["fg2"],
             font=get_ui_font(9)).pack(pady=(10, 2))
    code_e = styled_entry(win, width=32)
    code_e.pack()

    def confirm():
        name = name_e.get().strip()
        code = code_e.get().strip()
        if not name or not code:
            return
        LANGUAGES[name] = code
        lang_combo["values"] = list(LANGUAGES.keys())
        save_config()
        log(f" Language added: {name} ({code})", "success")
        win.destroy()

    styled_btn(win, "Add Language", confirm, color=THEME["accent"]).pack(pady=14)


# ===================== OVERLAY =====================
def show_overlay(text, x, y):
    win = tk.Toplevel(root)
    win.overrideredirect(True)
    win.attributes("-topmost", True)
    win.configure(bg=THEME["accent"])

    inner = tk.Frame(win, bg=THEME["bg2"], padx=14, pady=10)
    inner.pack(padx=1, pady=1)

    tk.Label(inner, text=text, fg=THEME["green"], bg=THEME["bg2"],
             wraplength=480, font=get_ui_font(11), justify="left").pack(anchor="w")

    # Lifetime countdown label
    lifetime = int(THEME.get("ocr_overlay_lifetime", 8))
    show_btns = THEME.get("ocr_show_copy_close", True)

    if lifetime > 0 or show_btns:
        row = tk.Frame(inner, bg=THEME["bg2"])
        row.pack(fill="x", pady=(8, 0))

        if show_btns:
            def copy_close():
                pyperclip.copy(text)
                win.destroy()
            styled_btn(row, "Copy & Close", copy_close, color=THEME["accent"]).pack(side="left")
            styled_btn(row, "Keep Open", win.destroy, color=THEME["bg3"]).pack(side="left", padx=(6, 0))

        if lifetime > 0:
            countdown_lbl = tk.Label(row, text=f"  ⏱ {lifetime}s", bg=THEME["bg2"],
                                      fg=THEME["fg2"], font=get_ui_font(8))
            countdown_lbl.pack(side="right")

            remaining = [lifetime]
            def _tick():
                if not win.winfo_exists():
                    return
                remaining[0] -= 1
                if remaining[0] <= 0:
                    try:
                        win.destroy()
                    except Exception:
                        pass
                    return
                try:
                    countdown_lbl.config(text=f"  ⏱ {remaining[0]}s")
                    win.after(1000, _tick)
                except Exception:
                    pass
            win.after(1000, _tick)

    win.geometry(f"+{x+20}+{y+20}")


# ===================== LIVE RECTANGLE =====================
def live_rectangle(x1, y1):
    coords = {"x2": x1, "y2": y1}
    overlay = tk.Toplevel(root)
    overlay.overrideredirect(True)
    overlay.attributes("-topmost", True)
    overlay.attributes("-transparentcolor", "white")
    overlay.configure(bg="white")
    sw = overlay.winfo_screenwidth()
    sh = overlay.winfo_screenheight()
    overlay.geometry(f"{sw}x{sh}+0+0")

    canvas = tk.Canvas(overlay, bg="white", highlightthickness=0)
    canvas.pack(fill="both", expand=True)
    rect = canvas.create_rectangle(x1, y1, x1, y1, outline=THEME["accent"], width=3, dash=(6, 3))
    info = canvas.create_text(x1, y1 - 16, text="", fill=THEME["accent"],
                               font=("Consolas", 9, "bold"))

    def update():
        mx, my = pyautogui.position()
        coords["x2"], coords["y2"] = mx, my
        canvas.coords(rect, x1, y1, mx, my)
        w, h = abs(mx - x1), abs(my - y1)
        cx = min(x1, mx) + w // 2
        cy = min(y1, my) - 16
        canvas.coords(info, cx, cy)
        canvas.itemconfig(info, text=f"{w} x {h} px")
        overlay.after(10, update)

    update()
    overlay.after(2000, overlay.destroy)
    overlay.wait_window()
    return coords["x2"], coords["y2"]


# ===================== CORE TRANSLATE =====================
def wait_for_mark():
    while not keyboard.is_pressed(mark_key):
        time.sleep(0.01)
    while keyboard.is_pressed(mark_key):
        time.sleep(0.01)


def translate_area():
    global is_running, last_translation
    if is_running:
        return
    is_running = True
    root.after(0, set_status, "WORKING...", THEME["yellow"])

    try:
        mx, my = pyautogui.position()
        root.after(0, show_overlay, "Press mark key for point 1...", mx, my)
        log("-" * 50, "divider")
        log("Waiting for mark key (point 1)...", "info")

        wait_for_mark()
        x1, y1 = pyautogui.position()
        log("Point 1 set. Move mouse to far corner, wait 2s...", "info")
        x2, y2 = live_rectangle(x1, y1)

        left = min(x1, x2)
        top_y = min(y1, y2)
        w = abs(x2 - x1)
        h = abs(y2 - y1)

        if w < 10 or h < 10:
            log("⚠️ Selected area is too small — drag a bigger box around the text you want to translate.", "error")
            return

        pmode = "Custom: " + selected_prompt_name if use_custom_prompt else "Default"
        log(f"Captured {w}x{h}px - running OCR... [{pmode}]", "info")
        img = pyautogui.screenshot(region=(left, top_y, w, h))
        img = preprocess(img)
        text = smart_ocr(img)

        if not text:
            log("⚠️ No text found in that area. Try selecting a bigger region, or make sure the text is clear and not too blurry.", "error")
            return

        log("-- ORIGINAL ----------------------------------------", "divider")
        log(text, "original")

        pname = provider_var.get()
        model = model_var.get()
        api_key = api_key_entry.get().strip()

        if not api_key:
            log(f"❌ No API key entered for {pname} — paste your key in the provider bar and click Save.", "error")
            return

        log(f" Translating via {pname} / {model} ", "divider")
        translated = translate_text(text, lang_var.get(), pname, model, api_key)
        last_translation = translated

        # Save to session for context continuity
        session_add_message("user", f"[translate] {text[:200]}")
        session_add_message("assistant", translated[:200])

        log(translated, "translated")
        log("-" * 50, "divider")
        root.after(0, show_overlay, translated, left, top_y)

    except requests.exceptions.HTTPError as e:
        log(friendly_error(e, "Translation"), "error")
    except requests.exceptions.ConnectionError:
        log(friendly_error(Exception("connectionerror"), "Translation"), "error")
    except requests.exceptions.Timeout:
        log(friendly_error(Exception("timed out"), "Translation"), "error")
    except Exception as e:
        log(friendly_error(e, "Translation"), "error")
    finally:
        is_running = False
        root.after(0, set_status, "READY", THEME["green"])


# ===================== HOTKEYS =====================
def apply_hotkeys():
    global translate_hotkey_id, esc_hotkey_id
    for hid in [translate_hotkey_id, esc_hotkey_id]:
        try:
            if hid:
                keyboard.remove_hotkey(hid)
        except Exception:
            pass
    translate_hotkey_id = keyboard.add_hotkey(
        translate_hotkey,
        lambda: threading.Thread(target=translate_area, daemon=True).start(),
    )
    esc_hotkey_id = keyboard.add_hotkey("esc", lambda: root.destroy())
    log(f"Hotkeys: [{translate_hotkey.upper()}] translate | [ESC] quit", "success")


def capture_hotkey(callback):
    def listen():
        log("Press your desired shortcut combination...", "warn")
        event = keyboard.read_event()
        if event.event_type != keyboard.KEY_DOWN:
            return
        keys = []
        if keyboard.is_pressed("ctrl"):  keys.append("ctrl")
        if keyboard.is_pressed("shift"): keys.append("shift")
        if keyboard.is_pressed("alt"):   keys.append("alt")
        key = event.name.lower()
        if key not in keys:
            keys.append(key)
        callback("+".join(keys))
    threading.Thread(target=listen, daemon=True).start()


def change_translate_key():
    def set_key(hk):
        global translate_hotkey
        translate_hotkey = hk
        translate_btn.config(text=hk.upper())
        apply_hotkeys()
        save_config()
        log(f"Translate key -> {hk.upper()}", "success")
    capture_hotkey(set_key)


def change_mark_key():
    def set_key(hk):
        global mark_key
        mark_key = hk
        mark_btn.config(text=hk.upper())
        save_config()
        log(f"Mark key -> {hk.upper()}", "success")
    capture_hotkey(set_key)


# ===================== INIT =====================
on_provider_change()
translate_btn.config(text=translate_hotkey.upper())
mark_btn.config(text=mark_key.upper())
apply_hotkeys()
if not THEME.get("fx_overlay_enabled", True):
    bg_canvas.running = False
    bg_canvas.place_forget()
else:
    root.after(200, bg_canvas._render_bg)

_apply_mode()  # set up initial mode visibility (translate by default)

log("The One Translator Version 4 ready.", "success")
log("Select your AI provider, enter your API key, then press your translate hotkey.", "info")
log("Use the Mode selector to switch between Translate and Chat modes.", "info")
log("Sessions are saved automatically — create, rename, or delete them anytime.", "info")
log("Click 'Appearance' to customize colors, background, fonts, animations, and more.", "info")

root.mainloop()

