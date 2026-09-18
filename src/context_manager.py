import src.state as state
from src.utils import estimate_tokens
from src.config_manager import save_sessions

def get_mode_token_limit(mode: str | None = None) -> int:
    """Return the token budget for message history based on the current mode."""
    cfg = state.CONTEXT_CONFIG
    if not cfg.get("enable_mode_limits", True):
        limit = cfg.get("model_limit", 4000)
        if cfg.get("enable_response_reservation", True):
            limit -= cfg.get("max_response_tokens", 800)
        return max(limit, 100)

    mode = mode or state.APP_MODE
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
    cfg = state.CONTEXT_CONFIG
    session_name = session_name or state.CURRENT_SESSION
    mode = mode or state.APP_MODE

    # --- Token budget ---
    max_tokens = get_mode_token_limit(mode)

    # --- Session history ---
    history: list[dict] = list(state.SESSIONS.get(session_name, []))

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
    session_name = session_name or state.CURRENT_SESSION
    state.CONTEXT_CONFIG["session_summaries"][session_name] = summary.strip()


def get_session_summary(session_name: str | None = None) -> str:
    """Retrieve the summary for the given session."""
    session_name = session_name or state.CURRENT_SESSION
    return state.CONTEXT_CONFIG["session_summaries"].get(session_name, "")


def session_messages(mode: str | None = None, new_input: str = "") -> list[dict]:
    """Return context-limited messages for the current session using the context manager."""
    if new_input:
        return build_context_messages(new_input, mode=mode)
    # Legacy path: just return recent history without injecting new_input
    cfg = state.CONTEXT_CONFIG
    max_tokens = get_mode_token_limit(mode)
    history = list(state.SESSIONS.get(state.CURRENT_SESSION, []))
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
    state.SESSIONS.setdefault(state.CURRENT_SESSION, []).append({"role": role, "content": content})
    save_sessions()
