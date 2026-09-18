import os
import json
import src.state as state

def load_config():
    if not os.path.exists(state.CONFIG_PATH):
        return
    try:
        with open(state.CONFIG_PATH, "r", encoding="utf-8") as f:
            data = json.load(f)
        if isinstance(data, dict):
            state.RAW_CONFIG = dict(data)
        state.translate_hotkey = data.get("translate_hotkey", state.translate_hotkey)
        state.mark_key = data.get("mark_key", state.mark_key)
        state.LANGUAGES.update(data.get("custom_languages", {}))
        saved_theme = data.get("theme", {})
        state.THEME.update(saved_theme)
        # Ensure new fields have defaults
        state.THEME.setdefault("bg_anim_speed", 1.0)
        state.THEME.setdefault("bg_particle_count", 40)
        state.THEME.setdefault("bg_particle_opacity", 0.85)
        state.THEME.setdefault("bg_image_path", "")
        state.THEME.setdefault("custom_bg_gradient", True)
        state.THEME.setdefault("titlebar_hidden", True)
        state.THEME.setdefault("fx_overlay_enabled", True)
        state.THEME.setdefault("fx_over_log", False)
        state.THEME.setdefault("card_transparency", False)
        state.THEME.setdefault("bg_card_opacity", 0.72)
        state.THEME.setdefault("last_language", "English")
        state.THEME.setdefault("ocr_overlay_lifetime", 8)
        state.THEME.setdefault("ocr_show_copy_close", True)
        state.THEME.setdefault("sidebar_position", "left")
        # Load custom providers
        for pname, pdata in data.get("custom_providers", {}).items():
            if pname not in state.PROVIDERS:
                state.PROVIDERS[pname] = dict(pdata)
                state.PROVIDERS[pname].setdefault("api_key", "")
                state.PROVIDERS[pname].setdefault("selected_model",
                    state.PROVIDERS[pname].get("default_model", ""))
        # Load per-provider model lists (allows adding new models to built-ins too)
        for pname, models in data.get("provider_models", {}).items():
            if pname in state.PROVIDERS and isinstance(models, list) and models:
                state.PROVIDERS[pname]["models"] = models
                if state.PROVIDERS[pname].get("selected_model") not in models:
                    state.PROVIDERS[pname]["selected_model"] = models[0]
        # Restore saved api keys for all providers (including custom)
        for pname, pdata in data.get("providers", {}).items():
            if pname in state.PROVIDERS:
                state.PROVIDERS[pname]["api_key"] = pdata.get("api_key", "")
                state.PROVIDERS[pname]["selected_model"] = pdata.get(
                    "selected_model", state.PROVIDERS[pname].get("default_model",
                    state.PROVIDERS[pname]["models"][0] if state.PROVIDERS[pname].get("models") else ""))
        saved_prompts = data.get("custom_prompts", {})
        state.CUSTOM_PROMPTS.update(saved_prompts)
        for pname, pdata in data.get("custom_presets", {}).items():
            if isinstance(pdata, dict):
                state.BACKGROUND_PRESETS[pname] = pdata
        state.selected_prompt_name = data.get("selected_prompt_name", "Default Translation")
        state.use_custom_prompt = data.get("use_custom_prompt", False)
        # Load context manager config (merge so new keys get defaults)
        saved_ctx = data.get("context_config", {})
        state.CONTEXT_CONFIG.update({k: v for k, v in saved_ctx.items() if k != "session_summaries"})
        state.CONTEXT_CONFIG["session_summaries"].update(saved_ctx.get("session_summaries", {}))
    except Exception as e:
        print(f"Config load failed: {e}")


def save_config():
    try:
        provider_data = {
            pname: {
                "api_key": pinfo.get("api_key", ""),
                "selected_model": pinfo.get("selected_model", pinfo["default_model"]),
            }
            for pname, pinfo in state.PROVIDERS.items()
        }
        custom_langs = {k: v for k, v in state.LANGUAGES.items() if k not in state.DEFAULT_LANGUAGES}
        payload = dict(state.RAW_CONFIG) if isinstance(state.RAW_CONFIG, dict) else {}
        payload.update({
            "translate_hotkey": state.translate_hotkey,
            "mark_key": state.mark_key,
            "providers": provider_data,
            "custom_providers": {
                pname: {k: v for k, v in pinfo.items() if k != "api_key"}
                for pname, pinfo in state.PROVIDERS.items()
                if pname not in ("Mistral", "OpenAI", "DeepSeek", "Claude", "Gemini")
            },
            "provider_models": {
                pname: pinfo.get("models", [])
                for pname, pinfo in state.PROVIDERS.items()
            },
            "custom_languages": custom_langs,
            "theme": state.THEME,
            "custom_prompts": state.CUSTOM_PROMPTS,
            "custom_presets": {
                k: v for k, v in state.BACKGROUND_PRESETS.items()
                if k not in state.BUILTIN_PRESET_NAMES
            },
            "selected_prompt_name": state.selected_prompt_name,
            "use_custom_prompt": state.use_custom_prompt,
            "context_config": state.CONTEXT_CONFIG,
        })
        with open(state.CONFIG_PATH, "w", encoding="utf-8") as f:
            json.dump(payload, f, indent=4)
    except Exception as e:
        print(f"Config save failed: {e}")


def load_sessions():
    if not os.path.exists(state.SESSIONS_PATH):
        state.SESSIONS = {"Default": []}
        state.CURRENT_SESSION = "Default"
        return
    try:
        with open(state.SESSIONS_PATH, "r", encoding="utf-8") as f:
            data = json.load(f)
        state.SESSIONS = data.get("sessions", {"Default": []})
        state.CURRENT_SESSION = data.get("current_session", "Default")
        if state.CURRENT_SESSION not in state.SESSIONS:
            state.CURRENT_SESSION = next(iter(state.SESSIONS), "Default")
            state.SESSIONS.setdefault("Default", [])
    except Exception as e:
        print(f"Sessions load failed: {e}")
        state.SESSIONS = {"Default": []}
        state.CURRENT_SESSION = "Default"


def save_sessions():
    try:
        with open(state.SESSIONS_PATH, "w", encoding="utf-8") as f:
            json.dump({"sessions": state.SESSIONS, "current_session": state.CURRENT_SESSION}, f, indent=2)
    except Exception as e:
        print(f"Sessions save failed: {e}")
