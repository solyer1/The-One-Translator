import requests
import src.state as state
from src.context_manager import session_messages, build_context_messages, session_add_message

def build_prompt(text, target_lang):
    if state.use_custom_prompt and state.selected_prompt_name in state.CUSTOM_PROMPTS:
        template = state.CUSTOM_PROMPTS[state.selected_prompt_name]
        return template.replace("{target_lang}", target_lang).replace("{text}", text)
    return state.DEFAULT_PROMPT.replace("{target_lang}", target_lang).replace("{text}", text)


def translate_text(text, target_lang, provider_name, model, api_key):
    prompt = build_prompt(text, target_lang)
    ptype = state.PROVIDERS[provider_name]["type"]
    base_url = state.PROVIDERS[provider_name]["base_url"]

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
    state.SESSIONS.setdefault(state.CURRENT_SESSION, []).pop()  # remove the user msg we just added
    messages = build_context_messages(
        new_input=user_message,
        mode="chat",
        chat_system_prompt=system_prompt,
    )
    # Now add the user message back to session for persistence
    session_add_message("user", user_message)

    ptype = state.PROVIDERS[provider_name]["type"]
    base_url = state.PROVIDERS[provider_name]["base_url"]

    # Strip system messages for providers that don't support them
    def strip_system(msgs):
        return [m for m in msgs if m.get("role") != "system"]

    if ptype == "openai_compat":
        resp = requests.post(
            f"{base_url}/chat/completions",
            headers={"Authorization": f"Bearer {api_key}", "Content-Type": "application/json"},
            json={"model": model, "messages": messages, "max_tokens": state.CONTEXT_CONFIG.get("max_response_tokens", 800)},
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
            "max_tokens": state.CONTEXT_CONFIG.get("max_response_tokens", 800),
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
            json={"contents": contents, "generationConfig": {"maxOutputTokens": state.CONTEXT_CONFIG.get("max_response_tokens", 800)}},
            timeout=30,
        )
        resp.raise_for_status()
        reply = resp.json()["candidates"][0]["content"]["parts"][0]["text"].strip()
    else:
        raise ValueError(f"Unknown provider type: {ptype}")

    session_add_message("assistant", reply)
    return reply
