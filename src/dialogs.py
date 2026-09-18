import ctypes
import requests
import threading
import math
import random
import os
import tkinter as tk
from tkinter import ttk, colorchooser, scrolledtext
import src.state as state
import src.ui_registry as ui_registry
from src.utils import hex_to_rgb, interpolate_color, friendly_error, estimate_tokens
from src.config_manager import save_config, save_sessions
from src.context_manager import get_mode_token_limit, set_session_summary, get_session_summary
from src.widgets import (
    get_ui_font, get_log_font, _pick_unicode_font, lbl, styled_entry, styled_btn,
    RoundedButton, RoundedFrame, AVAILABLE_FONTS_UI, AVAILABLE_FONTS_MONO
)

_session_win = None
_provider_win = None
_help_win = None
_appearance_win = None
_ctx_win = None

# ===================== SESSION MANAGER WINDOW =====================
def open_session_manager():
    global _session_win
    root = ui_registry.widgets["root"]
    log = ui_registry.callbacks["log"]
    _apply_mode = ui_registry.callbacks["_apply_mode"]
    _update_session_manager_mode = ui_registry.callbacks["_update_session_manager_mode"]
    _load_chat_summary_display = ui_registry.callbacks["_load_chat_summary_display"]
    _update_chat_ctx_badge = ui_registry.callbacks["_update_chat_ctx_badge"]
    provider_var = ui_registry.widgets["provider_var"]
    model_var = ui_registry.widgets["model_var"]
    api_key_entry = ui_registry.widgets["api_key_entry"]
    mode_var = ui_registry.widgets["mode_var"]
    chat_session_lbl = ui_registry.widgets.get("chat_session_lbl")

    if _session_win is not None and _session_win.winfo_exists():
        _session_win.deiconify(); _session_win.lift(); _session_win.focus_force()
        return

    win = tk.Toplevel(root)
    _session_win = win
    win.title("Session Manager")
    win.geometry("1080x580")
    win.configure(bg=state.THEME["bg"])
    win.resizable(True, True)

    def _on_close():
        global _session_win
        _session_win = None
        win.destroy()
    win.protocol("WM_DELETE_WINDOW", _on_close)

    # ── Title ──
    hdr = tk.Frame(win, bg=state.THEME["accent"], height=48)
    hdr.pack(fill="x")
    hdr.pack_propagate(False)
    tk.Label(hdr, text="🗂  Session Manager", bg=state.THEME["accent"], fg="white",
             font=get_ui_font(13, True)).pack(side="left", padx=16, pady=10)

    # Mode badge on header
    mode_badge_var = tk.StringVar(value=f"Mode: {state.APP_MODE.upper()}")
    mode_badge = tk.Label(hdr, textvariable=mode_badge_var, bg=state.THEME["bg2"],
                           fg=state.THEME["green"], font=get_ui_font(9, True), padx=8, pady=4,
                           name="mode_badge_lbl")
    mode_badge.pack(side="right", padx=12, pady=10)

    body = tk.Frame(win, bg=state.THEME["bg"])
    body.pack(fill="both", expand=True, padx=0, pady=0)

    # ── Left panel: session list + controls ──
    left = tk.Frame(body, bg=state.THEME["bg2"], width=220)
    left.pack(side="left", fill="y", padx=0, pady=0)
    left.pack_propagate(False)

    tk.Label(left, text="SESSIONS", bg=state.THEME["bg2"], fg=state.THEME["fg2"],
             font=get_ui_font(8, True)).pack(anchor="w", padx=12, pady=(14, 4))

    # Session listbox
    sess_list = tk.Listbox(left, bg=state.THEME["input_bg"], fg=state.THEME["fg"],
                            selectbackground=state.THEME["accent"], selectforeground="white",
                            relief="flat", font=get_ui_font(10),
                            activestyle="none", borderwidth=0,
                            highlightthickness=0)
    sess_list.pack(fill="both", expand=True, padx=8, pady=(0, 4))

    def _rebuild_list(select_name=None):
        sess_list.delete(0, tk.END)
        for i, name in enumerate(state.SESSIONS.keys()):
            marker = "▶ " if name == state.CURRENT_SESSION else "   "
            sess_list.insert(tk.END, f"{marker}{name}")
            if name == (select_name or state.CURRENT_SESSION):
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
    btn_row1 = tk.Frame(left, bg=state.THEME["bg2"])
    btn_row1.pack(fill="x", padx=8, pady=(0, 4))

    def _sm_new():
        name = f"Session {len(state.SESSIONS)+1}"
        state.SESSIONS[name] = []
        state.CURRENT_SESSION = name
        save_sessions()
        _rebuild_list(name)
        _refresh_right()
        log(f" New session: {name}", "success")

    def _sm_delete():
        name = _get_selected_name()
        if not name:
            return
        if len(state.SESSIONS) <= 1:
            log("⚠️ You can't delete the last session — create another one first, then delete this one.", "warn")
            return
        del state.SESSIONS[name]
        if state.CURRENT_SESSION == name:
            state.CURRENT_SESSION = next(iter(state.SESSIONS))
        save_sessions()
        _rebuild_list()
        _refresh_right()
        log(f" Session deleted: {name}", "success")

    styled_btn(btn_row1, "+ New", _sm_new, color=state.THEME["accent"], size=9).pack(side="left", padx=(0,4))
    styled_btn(btn_row1, "🗑 Delete", _sm_delete, color=state.THEME["red"], size=9).pack(side="left")

    # ── Right panel: session detail + history ──
    right = tk.Frame(body, bg=state.THEME["bg"])
    right.pack(side="left", fill="both", expand=True, padx=0, pady=0)

    # Session name editing row
    name_bar = tk.Frame(right, bg=state.THEME["bg3"])
    name_bar.pack(fill="x", padx=12, pady=(14, 6))

    tk.Label(name_bar, text="Name:", bg=state.THEME["bg3"], fg=state.THEME["fg2"],
             font=get_ui_font(9)).pack(side="left")
    name_entry = styled_entry(name_bar, width=22)
    name_entry.pack(side="left", padx=(6, 8))

    def _sm_rename():
        old = _get_selected_name()
        new_name = name_entry.get().strip()
        if not old or not new_name or new_name == old:
            return
        if new_name in state.SESSIONS:
            log(f"⚠️ A session named '{new_name}' already exists — choose a different name.", "warn")
            return
        state.SESSIONS[new_name] = state.SESSIONS.pop(old)
        if state.CURRENT_SESSION == old:
            state.CURRENT_SESSION = new_name
        save_sessions()
        _rebuild_list(new_name)
        log(f" Renamed to: {new_name}", "success")

    styled_btn(name_bar, "Rename", _sm_rename, color=state.THEME["bg2"], size=9).pack(side="left")

    # ── Mode selector inside session manager ──
    mode_row = tk.Frame(right, bg=state.THEME["bg"])
    mode_row.pack(fill="x", padx=12, pady=(0, 8))

    tk.Label(mode_row, text="App Mode:", bg=state.THEME["bg"], fg=state.THEME["fg2"],
             font=get_ui_font(9)).pack(side="left")

    sm_mode_var = tk.StringVar(value=state.APP_MODE)

    def _make_mode_btn(parent, label, mode_val):
        def _set():
            sm_mode_var.set(mode_val)
            mode_var.set(mode_val)
            _apply_mode(mode_val)
            mode_badge_var.set(f"Mode: {mode_val.upper()}")
            _style_mode_btns()
            log(f"── Mode switched to: {mode_val} ──", "divider")
        btn = styled_btn(parent, label, _set,
                         color=state.THEME["bg3"], fg_col=state.THEME["fg2"], size=9)
        return btn

    btn_trans = _make_mode_btn(mode_row, "🔤 Translate", "translate")
    btn_chat  = _make_mode_btn(mode_row, "💬 Chat", "chat")
    btn_trans.pack(side="left", padx=(8, 4))
    btn_chat.pack(side="left", padx=(0, 4))

    def _style_mode_btns():
        cur = sm_mode_var.get()
        btn_trans._bg = state.THEME["accent"] if cur == "translate" else state.THEME["bg3"]
        btn_trans._fg = "white" if cur == "translate" else state.THEME["fg2"]
        btn_trans._draw()
        btn_chat._bg = state.THEME["accent"] if cur == "chat" else state.THEME["bg3"]
        btn_chat._fg = "white" if cur == "chat" else state.THEME["fg2"]
        btn_chat._draw()
    _style_mode_btns()

    # ── Divider ──
    tk.Frame(right, bg=state.THEME["bg3"], height=1).pack(fill="x", padx=12, pady=(0, 6))

    # ── History section ──
    hist_header = tk.Frame(right, bg=state.THEME["bg"])
    hist_header.pack(fill="x", padx=12, pady=(0, 4))

    hist_title = tk.Label(hist_header, text="📜  Conversation History", bg=state.THEME["bg"],
                           fg=state.THEME["fg2"], font=get_ui_font(9, True))
    hist_title.pack(side="left")

    msg_count_lbl = tk.Label(hist_header, text="", bg=state.THEME["bg"],
                              fg=state.THEME["fg2"], font=get_ui_font(8))
    msg_count_lbl.pack(side="left", padx=8)

    # Token count indicator
    token_count_lbl = tk.Label(hist_header, text="", bg=state.THEME["bg"],
                                fg=state.THEME["yellow"], font=get_ui_font(8, True))
    token_count_lbl.pack(side="left", padx=(0, 8))

    def _sm_clear_history():
        name = _get_selected_name()
        if not name:
            return
        state.SESSIONS[name] = []
        # Also clear the session summary
        if name in state.CONTEXT_CONFIG.get("session_summaries", {}):
            state.CONTEXT_CONFIG["session_summaries"][name] = ""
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
               color=state.THEME["red"], size=8).pack(side="right")

    # ── Summarize button ──
    def _sm_summarize():
        if getattr(_sm_summarize, '_running', False):
            return
        name = _get_selected_name()
        if not name:
            return
        msgs = state.SESSIONS.get(name, [])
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
                ptype = state.PROVIDERS[pname]["type"]
                base_url = state.PROVIDERS[pname]["base_url"]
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
        color=state.THEME["accent"], size=8,
    )
    summarize_btn.pack(side="right", padx=(0, 6))

    # History scrollable text
    hist_frame = tk.Frame(right, bg=state.THEME["input_bg"],
                           highlightthickness=1, highlightbackground=state.THEME["bg3"])
    hist_frame.pack(fill="both", expand=True, padx=12, pady=(0, 10))

    hist_box = scrolledtext.ScrolledText(
        hist_frame, font=(state.THEME.get("log_font_family", "Cascadia Code"), 9),
        bg=state.THEME["input_bg"], fg=state.THEME["fg"],
        relief="flat", padx=10, pady=8, wrap=tk.WORD, state="disabled",
        insertbackground=state.THEME["fg"],
    )
    hist_box.pack(fill="both", expand=True)
    hist_box.tag_configure("you",       foreground=state.THEME["blue"],   font=get_ui_font(9, True))
    hist_box.tag_configure("ai",        foreground=state.THEME["green"],  font=get_ui_font(9, True))
    hist_box.tag_configure("body",      foreground=state.THEME["fg"])
    hist_box.tag_configure("separator", foreground=state.THEME["bg3"])
    hist_box.tag_configure("empty",     foreground=state.THEME["fg2"])

    def _refresh_right():
        name = _get_selected_name()
        if not name:
            return
        # Fill name entry
        name_entry.delete(0, tk.END)
        name_entry.insert(0, name)
        # History
        msgs = state.SESSIONS.get(name, [])
        msg_count_lbl.config(text=f"({len(msgs)} messages)")

        # Token count indicator
        total_tokens = sum(estimate_tokens(m.get("content", "")) for m in msgs)
        chat_limit = get_mode_token_limit("chat")
        pct = min(100, int(total_tokens / max(chat_limit, 1) * 100))
        tok_color = state.THEME["green"] if pct < 60 else state.THEME["yellow"] if pct < 90 else state.THEME["red"]
        token_count_lbl.config(
            text=f"~{total_tokens} tokens ({pct}% of chat budget)",
            fg=tok_color,
        )

        hist_box.config(state="normal")
        hist_box.delete("1.0", tk.END)

        # Show existing summary at the top if present
        existing_summary = get_session_summary(name)
        if existing_summary:
            hist_box.tag_configure("summary_hdr", foreground=state.THEME["accent"], font=get_ui_font(8, True))
            hist_box.tag_configure("summary_body", foreground=state.THEME["yellow"], font=get_ui_font(9))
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
        name = _get_selected_name()
        if not name:
            return
        state.CURRENT_SESSION = name
        save_sessions()
        _rebuild_list(name)
        _refresh_right()
        if chat_session_lbl:
            chat_session_lbl.config(text=f"Session: {state.CURRENT_SESSION}")
        log(f" Switched to session: {state.CURRENT_SESSION}", "info")
        try:
            _load_chat_summary_display()
        except Exception:
            pass

    sess_list.bind("<<ListboxSelect>>", _on_sess_select)
    sess_list.bind("<Double-Button-1>", _on_sess_select)

    _refresh_right()


# ===================== PROVIDER MANAGER DIALOG =====================
def open_provider_manager():
    global _provider_win
    root = ui_registry.widgets["root"]
    provider_combo = ui_registry.widgets["provider_combo"]
    model_combo = ui_registry.widgets["model_combo"]
    api_key_entry = ui_registry.widgets["api_key_entry"]
    provider_var = ui_registry.widgets["provider_var"]
    model_var = ui_registry.widgets["model_var"]
    on_provider_change = ui_registry.callbacks["on_provider_change"]
    log = ui_registry.callbacks["log"]

    if _provider_win is not None and _provider_win.winfo_exists():
        _provider_win.deiconify(); _provider_win.lift(); _provider_win.focus_force()
        return

    win = tk.Toplevel(root)
    _provider_win = win
    win.title("AI Provider Manager")
    win.geometry("700x560")
    win.configure(bg=state.THEME["bg"])
    win.resizable(True, True)

    def _on_close():
        global _provider_win
        _provider_win = None
        win.destroy()
    win.protocol("WM_DELETE_WINDOW", _on_close)

    # Header
    hdr = tk.Frame(win, bg=state.THEME["accent"], height=46)
    hdr.pack(fill="x"); hdr.pack_propagate(False)
    tk.Label(hdr, text="⚙  AI Provider Manager", bg=state.THEME["accent"], fg="white",
             font=get_ui_font(12, True)).pack(side="left", padx=16, pady=10)

    body = tk.Frame(win, bg=state.THEME["bg"])
    body.pack(fill="both", expand=True, padx=0, pady=0)

    # Left panel: provider list
    left = tk.Frame(body, bg=state.THEME["bg2"], width=190)
    left.pack(side="left", fill="y")
    left.pack_propagate(False)

    tk.Label(left, text="PROVIDERS", bg=state.THEME["bg2"], fg=state.THEME["fg2"],
             font=get_ui_font(8, True)).pack(anchor="w", padx=10, pady=(12, 4))

    prov_list = tk.Listbox(left, bg=state.THEME["input_bg"], fg=state.THEME["fg"],
                            selectbackground=state.THEME["accent"], selectforeground="white",
                            relief="flat", font=get_ui_font(10), activestyle="none",
                            borderwidth=0, highlightthickness=0)
    prov_list.pack(fill="both", expand=True, padx=6, pady=(0, 4))

    BUILTIN_PROVIDERS = ("Mistral", "OpenAI", "DeepSeek", "Claude", "Gemini")

    def _rebuild_prov_list(select=None):
        prov_list.delete(0, tk.END)
        for i, name in enumerate(state.PROVIDERS.keys()):
            tag = " ★" if name in BUILTIN_PROVIDERS else " +"
            prov_list.insert(tk.END, f"{tag} {name}")
            if name == select:
                prov_list.selection_set(i)
                prov_list.see(i)

    _rebuild_prov_list()

    left_btns = tk.Frame(left, bg=state.THEME["bg2"])
    left_btns.pack(fill="x", padx=6, pady=(0, 8))
    styled_btn(left_btns, "+ Add", lambda: _show_add_panel(), color=state.THEME["accent"], size=8).pack(side="left", padx=(0,4))
    styled_btn(left_btns, "🗑", lambda: _delete_provider(), color=state.THEME["red"], size=8).pack(side="left")

    # Right panel: edit selected provider
    right = tk.Frame(body, bg=state.THEME["bg"])
    right.pack(side="left", fill="both", expand=True, padx=16, pady=12)

    info_lbl = tk.Label(right, text="Select a provider to edit", bg=state.THEME["bg"],
                         fg=state.THEME["fg2"], font=get_ui_font(9))
    info_lbl.pack(anchor="w", pady=(0, 8))

    fields_frame = tk.Frame(right, bg=state.THEME["bg"])
    fields_frame.pack(fill="both", expand=True)

    # Name (read-only indicator)
    name_lbl = tk.Label(fields_frame, text="Provider Name", bg=state.THEME["bg"],
                         fg=state.THEME["fg2"], font=get_ui_font(9), anchor="w")
    name_lbl.grid(row=0, column=0, sticky="w", pady=(0, 2))
    name_disp = tk.Label(fields_frame, text="", bg=state.THEME["bg"],
                          fg=state.THEME["accent"], font=get_ui_font(11, True), anchor="w")
    name_disp.grid(row=1, column=0, sticky="w")

    type_lbl = tk.Label(fields_frame, text="API Type", bg=state.THEME["bg"],
                         fg=state.THEME["fg2"], font=get_ui_font(9), anchor="w")
    type_lbl.grid(row=2, column=0, sticky="w", pady=(10, 2))

    type_var = tk.StringVar(value="openai_compat")
    type_combo = ttk.Combobox(fields_frame, textvariable=type_var,
                               values=["openai_compat", "claude", "gemini"],
                               state="readonly", width=20)
    type_combo.grid(row=3, column=0, sticky="w")
    tk.Label(fields_frame, text="  Use openai_compat for OpenRouter, RouterAI, Groq, etc.",
             bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(8)).grid(row=4, column=0, sticky="w")

    url_lbl = tk.Label(fields_frame, text="Base URL", bg=state.THEME["bg"],
                        fg=state.THEME["fg2"], font=get_ui_font(9), anchor="w")
    url_lbl.grid(row=5, column=0, sticky="w", pady=(10, 2))
    url_e = styled_entry(fields_frame, width=52)
    url_e.grid(row=6, column=0, sticky="ew")
    tk.Label(fields_frame, text="  e.g. https://openrouter.ai/api/v1  or  https://api.groq.com/openai/v1",
             bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(8)).grid(row=7, column=0, sticky="w")

    models_lbl = tk.Label(fields_frame, text="Models  (one per line — first = default)",
                           bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(9), anchor="w")
    models_lbl.grid(row=8, column=0, sticky="w", pady=(10, 2))
    models_box = tk.Text(fields_frame, height=5, font=get_ui_font(9),
                          bg=state.THEME["input_bg"], fg=state.THEME["fg"], relief="flat",
                          insertbackground=state.THEME["fg"], padx=8, pady=6,
                          highlightthickness=1, highlightbackground=state.THEME["bg3"])
    models_box.grid(row=9, column=0, sticky="ew")
    tk.Label(fields_frame, text="  Tip: You can add new models to built-in providers too (e.g. deepseek-v4).",
             bg=state.THEME["bg"], fg=state.THEME["yellow"], font=get_ui_font(8)).grid(row=10, column=0, sticky="w")

    fields_frame.columnconfigure(0, weight=1)

    _current_prov = [None]

    def _load_provider(name):
        _current_prov[0] = name
        info = state.PROVIDERS.get(name, {})
        name_disp.config(text=name)
        type_var.set(info.get("type", "openai_compat"))
        url_e.delete(0, tk.END)
        url_e.insert(0, info.get("base_url", ""))
        models_box.delete("1.0", tk.END)
        models_box.insert("1.0", "\n".join(info.get("models", [])))
        # Lock type+url for built-ins but allow model editing
        state_mode = "disabled" if name in BUILTIN_PROVIDERS else "readonly"
        type_combo.config(state=state_mode)
        url_state = "disabled" if name in BUILTIN_PROVIDERS else "normal"
        url_e.config(state=url_state)

    def _on_prov_select(event=None):
        sel = prov_list.curselection()
        if not sel:
            return
        raw = prov_list.get(sel[0])
        name = raw.lstrip(" +★").strip()
        if name in state.PROVIDERS:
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
        state.PROVIDERS[name]["models"] = models
        if state.PROVIDERS[name].get("selected_model") not in models:
            state.PROVIDERS[name]["selected_model"] = models[0]
            state.PROVIDERS[name]["default_model"] = models[0]
        # Only update type/url for custom providers
        if name not in BUILTIN_PROVIDERS:
            state.PROVIDERS[name]["type"] = type_var.get()
            state.PROVIDERS[name]["base_url"] = url_e.get().strip()
        # Refresh provider combo in main UI
        provider_combo["values"] = list(state.PROVIDERS.keys())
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
        del state.PROVIDERS[name]
        _current_prov[0] = None
        _rebuild_prov_list()
        provider_combo["values"] = list(state.PROVIDERS.keys())
        save_config()
        log(f" Provider '{name}' deleted.", "success")

    # ── Add provider panel ──
    add_panel = tk.Frame(right, bg=state.THEME["bg2"])

    def _show_add_panel():
        add_panel.pack(fill="x", pady=(8, 0))

    def _hide_add_panel():
        add_panel.pack_forget()

    tk.Label(add_panel, text="New Provider Name:", bg=state.THEME["bg2"],
             fg=state.THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", padx=8, pady=(8,2))
    new_name_e = styled_entry(add_panel, width=28)
    new_name_e.pack(anchor="w", padx=8)
    tk.Label(add_panel, text="Base URL:", bg=state.THEME["bg2"],
             fg=state.THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", padx=8, pady=(6,2))
    new_url_e = styled_entry(add_panel, width=48)
    new_url_e.pack(anchor="w", padx=8)
    new_url_e.insert(0, "https://openrouter.ai/api/v1")
    tk.Label(add_panel, text="Type:", bg=state.THEME["bg2"],
             fg=state.THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", padx=8, pady=(6,2))
    new_type_var = tk.StringVar(value="openai_compat")
    ttk.Combobox(add_panel, textvariable=new_type_var,
                 values=["openai_compat", "claude", "gemini"],
                 state="readonly", width=20).pack(anchor="w", padx=8)
    tk.Label(add_panel, text="Models (comma-separated):", bg=state.THEME["bg2"],
             fg=state.THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", padx=8, pady=(6,2))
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
        if pname in state.PROVIDERS:
            log(f"⚠️ A provider called '{pname}' already exists — choose a different name.", "warn")
            return
        state.PROVIDERS[pname] = {
            "type": ptype,
            "base_url": base_url,
            "models": models,
            "default_model": models[0],
            "api_key": "",
            "selected_model": models[0],
        }
        provider_combo["values"] = list(state.PROVIDERS.keys())
        save_config()
        _rebuild_prov_list(select=pname)
        _load_provider(pname)
        _hide_add_panel()
        log(f" Provider '{pname}' added.", "success")

    add_btns = tk.Frame(add_panel, bg=state.THEME["bg2"])
    add_btns.pack(anchor="w", padx=8, pady=8)
    styled_btn(add_btns, "✓ Add Provider", _do_add, color=state.THEME["accent"], size=9).pack(side="left", padx=(0,6))
    styled_btn(add_btns, "Cancel", _hide_add_panel, color=state.THEME["bg3"], size=9).pack(side="left")

    # Save button at bottom
    save_row = tk.Frame(win, bg=state.THEME["bg"])
    save_row.pack(fill="x", padx=16, pady=(0, 12))
    styled_btn(save_row, "💾 Save Changes", _save_provider, color=state.THEME["accent"]).pack(side="left", padx=(0, 8))
    styled_btn(save_row, "Close", _on_close, color=state.THEME["bg3"]).pack(side="left")


# ===================== PROMPT EDITOR DIALOG =====================
def open_prompt_editor():
    root = ui_registry.widgets["root"]
    prompt_combo = ui_registry.widgets["prompt_combo"]
    chat_prompt_combo = ui_registry.widgets.get("chat_prompt_combo")
    log = ui_registry.callbacks["log"]

    win = tk.Toplevel(root)
    win.title("Prompt Editor")
    win.geometry("700x520")
    win.configure(bg=state.THEME["bg"])
    win.resizable(True, True)

    tk.Label(win, text="Custom Prompts", bg=state.THEME["bg"], fg=state.THEME["fg"],
             font=get_ui_font(13, True)).pack(pady=(16,4))
    tk.Label(win, text="Use {target_lang} for language, {text} for the captured text.",
             bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(9)).pack()

    row_top = tk.Frame(win, bg=state.THEME["bg"])
    row_top.pack(fill="x", padx=16, pady=(8,0))

    tk.Label(row_top, text="Prompt Name:", bg=state.THEME["bg"], fg=state.THEME["fg2"],
             font=get_ui_font(9)).pack(side="left")
    name_e = styled_entry(row_top, width=28)
    name_e.pack(side="left", padx=(8,0))

    prompt_list_frame = tk.Frame(win, bg=state.THEME["bg2"])
    prompt_list_frame.pack(fill="x", padx=16, pady=(8,0))
    prompt_list = tk.Listbox(prompt_list_frame, bg=state.THEME["input_bg"], fg=state.THEME["fg"],
                              selectbackground=state.THEME["accent"], relief="flat",
                              font=get_ui_font(9), height=4, activestyle="none")
    prompt_list.pack(fill="x")
    for name in state.CUSTOM_PROMPTS:
        prompt_list.insert(tk.END, name)

    tk.Label(win, text="Prompt Body:", bg=state.THEME["bg"], fg=state.THEME["fg2"],
             font=get_ui_font(9)).pack(anchor="w", padx=16, pady=(10,2))
    prompt_text = tk.Text(win, bg=state.THEME["input_bg"], fg=state.THEME["fg"],
                           insertbackground=state.THEME["fg"], relief="flat",
                           font=get_ui_font(10), padx=10, pady=8,
                           height=8, wrap=tk.WORD,
                           highlightthickness=1, highlightbackground=state.THEME["accent"])
    prompt_text.pack(fill="both", expand=True, padx=16)

    def load_prompt_to_editor(event=None):
        sel = prompt_list.curselection()
        if not sel:
            return
        name = prompt_list.get(sel[0])
        name_e.delete(0, tk.END)
        name_e.insert(0, name)
        prompt_text.delete("1.0", tk.END)
        prompt_text.insert("1.0", state.CUSTOM_PROMPTS.get(name, ""))

    prompt_list.bind("<<ListboxSelect>>", load_prompt_to_editor)

    def save_prompt():
        name = name_e.get().strip()
        body = prompt_text.get("1.0", tk.END).strip()
        if not name or not body:
            return
        state.CUSTOM_PROMPTS[name] = body
        prompt_list.delete(0, tk.END)
        for n in state.CUSTOM_PROMPTS:
            prompt_list.insert(tk.END, n)
        prompt_combo["values"] = list(state.CUSTOM_PROMPTS.keys())
        if chat_prompt_combo:
            chat_prompt_combo["values"] = list(state.CUSTOM_PROMPTS.keys())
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
        del state.CUSTOM_PROMPTS[name]
        prompt_list.delete(0, tk.END)
        for n in state.CUSTOM_PROMPTS:
            prompt_list.insert(tk.END, n)
        prompt_combo["values"] = list(state.CUSTOM_PROMPTS.keys())
        if chat_prompt_combo:
            chat_prompt_combo["values"] = list(state.CUSTOM_PROMPTS.keys())
        save_config()
        log(f" Prompt deleted: {name}", "success")

    btn_row = tk.Frame(win, bg=state.THEME["bg"])
    btn_row.pack(pady=10)
    styled_btn(btn_row, "Save Prompt", save_prompt, color=state.THEME["accent"]).pack(side="left", padx=6)
    styled_btn(btn_row, "Delete Selected", delete_prompt, color=state.THEME["red"]).pack(side="left", padx=6)
    styled_btn(btn_row, "Close", win.destroy, color=state.THEME["bg3"]).pack(side="left", padx=6)


# ===================== HELP GUIDE =====================
def open_help_guide():
    global _help_win
    root = ui_registry.widgets["root"]
    if _help_win is not None and _help_win.winfo_exists():
        _help_win.deiconify(); _help_win.lift(); _help_win.focus_force()
        return

    win = tk.Toplevel(root)
    _help_win = win
    win.title("User Guide — The One Translator")
    win.geometry("1540x1060")
    win.configure(bg=state.THEME["bg"])
    win.resizable(True, True)
    win.minsize(620, 500)

    def _on_close():
        global _help_win
        _help_win = None
        win.destroy()
    win.protocol("WM_DELETE_WINDOW", _on_close)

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
                "💬 👑 チャットモード",
                "🗂 セッション",
                "🎨 外観設定",
                "⚙ 高度な機能",
                "❌ トラブルシューティング",
            ],
            "content": "ja",
        },
    }

    hdr = tk.Canvas(win, height=60, highlightthickness=0, bg=state.THEME["accent"])
    hdr.pack(fill="x")

    hdr_title_id = hdr.create_text(22, 20, text=GUIDE_CONTENT["English"]["title"],
                    anchor="w", fill="white", font=get_ui_font(13, True))
    hdr_sub_id   = hdr.create_text(22, 44, text=GUIDE_CONTENT["English"]["subtitle"],
                    anchor="w", fill="white", font=get_ui_font(9))

    lang_bar = tk.Frame(win, bg=state.THEME["bg2"])
    lang_bar.pack(fill="x")

    tk.Label(lang_bar, text="Guide Language / ภาษาคู่มือ / Язык / 语言 / 言語:",
             bg=state.THEME["bg2"], fg=state.THEME["fg2"], font=get_ui_font(9)).pack(side="left", padx=(12,6), pady=6)

    lang_btns = {}
    LANG_FLAGS = {"English": "🇬🇧", "ภาษาไทย": "🇹🇭", "Русский": "🇷🇺", "中文": "🇨🇳", "日本語": "🇯🇵"}

    def switch_guide_lang(lang_name):
        GUIDE_LANG.set(lang_name)
        cfg = GUIDE_CONTENT[lang_name]
        hdr.itemconfig(hdr_title_id, text=cfg["title"])
        hdr.itemconfig(hdr_sub_id,   text=cfg["subtitle"])
        for n, b in lang_btns.items():
            b._bg = state.THEME["accent"] if n == lang_name else state.THEME["bg3"]
            b._fg = "white" if n == lang_name else state.THEME["fg2"]
            b._draw()
        rebuild_guide()

    for lname in GUIDE_CONTENT:
        flag = LANG_FLAGS.get(lname, "")
        b = styled_btn(lang_bar, f"{flag} {lname}", lambda n=lname: switch_guide_lang(n),
                       color=state.THEME["bg3"], fg_col=state.THEME["fg2"], size=9)
        b.pack(side="left", padx=(2,0), pady=4)
        lang_btns[lname] = b

    lang_btns["English"]._bg = state.THEME["accent"]
    lang_btns["English"]._fg = "white"
    lang_btns["English"]._draw()

    tab_frame = tk.Frame(win, bg=state.THEME["bg2"])
    tab_frame.pack(fill="x")

    content_outer = tk.Frame(win, bg=state.THEME["bg"])
    content_outer.pack(fill="both", expand=True)

    scroll_canvas = tk.Canvas(content_outer, bg=state.THEME["bg"], highlightthickness=0)
    scrollbar = tk.Scrollbar(content_outer, orient="vertical", command=scroll_canvas.yview)
    scroll_canvas.configure(yscrollcommand=scrollbar.set)
    scrollbar.pack(side="right", fill="y")
    scroll_canvas.pack(side="left", fill="both", expand=True)

    body_holder = [None]

    def make_body():
        if body_holder[0] is not None:
            try: body_holder[0].destroy()
            except: pass
        b = tk.Frame(scroll_canvas, bg=state.THEME["bg"])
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

    PAD = 20

    def divider(body):
        tk.Frame(body, bg=state.THEME["bg3"], height=1).pack(fill="x", padx=PAD, pady=10)
    def chapter_header(body, text, color, chapter_widgets, chapter_key=None):
        f = tk.Frame(body, bg=color)
        f.pack(fill="x", pady=(20, 0))
        tk.Label(f, text=f"  {text}", bg=color, fg="white",
                 font=get_ui_font(15, True), anchor="w", pady=12).pack(fill="x", padx=PAD)
        if chapter_key:
            chapter_widgets[chapter_key] = f
        return f

    def section(body, title, color):
        f = tk.Frame(body, bg=state.THEME["bg2"])
        f.pack(fill="x", padx=PAD, pady=(10, 0))
        tk.Label(f, text=f"  {title}", bg=state.THEME["bg2"], fg=color,
                 font=get_ui_font(12, True), anchor="w", pady=8).pack(fill="x")
        return f

    def para(body, text, indent=0, color=None, bold=False):
        tk.Label(body, text=("    " * indent) + text,
                 bg=state.THEME["bg"], fg=color or state.THEME["fg"],
                 font=get_ui_font(11, bold),
                 anchor="w", wraplength=900, justify="left", pady=3
                 ).pack(fill="x", padx=PAD + 8 + indent * 12)

    def bullet(body, text, color=None):
        f = tk.Frame(body, bg=state.THEME["bg"])
        f.pack(fill="x", padx=PAD + 20, pady=2)
        tk.Label(f, text="•", bg=state.THEME["bg"], fg=color or state.THEME["accent"],
                 font=get_ui_font(12, True), width=2).pack(side="left", anchor="n")
        tk.Label(f, text=text, bg=state.THEME["bg"], fg=color or state.THEME["fg"],
                 font=get_ui_font(11), anchor="w", wraplength=860, justify="left"
                 ).pack(side="left", fill="x", expand=True)

    def step(body, num, text):
        f = tk.Frame(body, bg=state.THEME["bg"])
        f.pack(fill="x", padx=PAD + 16, pady=4)
        badge = tk.Label(f, text=str(num), bg=state.THEME["accent"], fg="white",
                         font=get_ui_font(11, True), width=2, pady=3)
        badge.pack(side="left", anchor="n", padx=(0, 10))
        tk.Label(f, text=text, bg=state.THEME["bg"], fg=state.THEME["fg"],
                 font=get_ui_font(11), anchor="w", wraplength=850, justify="left"
                 ).pack(side="left", fill="x", expand=True)

    def note(body, text):
        f = tk.Frame(body, bg=state.THEME["bg3"],
                     highlightthickness=1, highlightbackground=state.THEME["yellow"])
        f.pack(fill="x", padx=PAD + 4, pady=(6, 0))
        tk.Label(f, text=f"  💡 {text}", bg=state.THEME["bg3"], fg=state.THEME["yellow"],
                 font=get_ui_font(11), anchor="w", wraplength=890, justify="left", pady=8
                 ).pack(fill="x", padx=8)

    def tip(body, text):
        f = tk.Frame(body, bg=state.THEME["bg3"],
                     highlightthickness=1, highlightbackground=state.THEME["green"])
        f.pack(fill="x", padx=PAD + 4, pady=(4, 0))
        tk.Label(f, text=f"  ✅ {text}", bg=state.THEME["bg3"], fg=state.THEME["green"],
                 font=get_ui_font(11), anchor="w", wraplength=890, justify="left", pady=8
                 ).pack(fill="x", padx=8)

    def warn(body, text):
        f = tk.Frame(body, bg=state.THEME["bg3"],
                     highlightthickness=1, highlightbackground=state.THEME["red"])
        f.pack(fill="x", padx=PAD + 4, pady=(4, 0))
        tk.Label(f, text=f"  ⚠️ {text}", bg=state.THEME["bg3"], fg=state.THEME["red"],
                 font=get_ui_font(11), anchor="w", wraplength=890, justify="left", pady=8
                 ).pack(fill="x", padx=8)

    chapter_index_fractions = {}
    _pending_chapter_frames = []

    def _measure_chapters():
        chapter_index_fractions.clear()
        if not _pending_chapter_frames:
            return
        win.update_idletasks()
        bbox = scroll_canvas.bbox("all")
        if not bbox:
            return
        total_h = bbox[3] - bbox[1]
        if total_h <= 0:
            return
        for idx, frame in _pending_chapter_frames:
            try:
                canvas_top = scroll_canvas.winfo_rooty()
                frame_top  = frame.winfo_rooty()
                y_view = scroll_canvas.yview()[0]
                scrolled_pixels = y_view * total_h
                frame_canvas_y = (frame_top - canvas_top) + scrolled_pixels
                chapter_index_fractions[idx] = max(0.0, frame_canvas_y / total_h)
            except Exception:
                pass

    def rebuild_tabs(chapters, chapter_widgets):
        for w in tab_frame.winfo_children():
            w.destroy()
        tab_btns = {}
        _pending_chapter_frames.clear()
        for idx, ch in enumerate(chapters):
            if ch in chapter_widgets:
                _pending_chapter_frames.append((idx, chapter_widgets[ch]))

        def _scroll_to_index(idx):
            frac = chapter_index_fractions.get(idx)
            if frac is not None:
                scroll_canvas.yview_moveto(frac)

        def _switch_chapter(name, idx):
            for n, b in tab_btns.items():
                is_active = (n == name)
                b.configure(
                    bg=state.THEME["accent"] if is_active else state.THEME["bg3"],
                    fg="white"         if is_active else state.THEME["fg2"],
                )
            _scroll_to_index(idx)

        for idx, ch in enumerate(chapters):
            lbl_btn = tk.Label(
                tab_frame, text=ch,
                bg=state.THEME["bg3"], fg=state.THEME["fg2"],
                font=get_ui_font(9, False),
                padx=10, pady=6, cursor="hand2",
                relief="flat", anchor="center",
            )
            lbl_btn.pack(side="left", padx=(2, 0), pady=4, expand=True, fill="x")
            lbl_btn.bind("<Button-1>", lambda e, n=ch, i=idx: _switch_chapter(n, i))
            lbl_btn.bind("<Enter>",  lambda e, b=lbl_btn: b.configure(bg=state.THEME["accent2"]))
            lbl_btn.bind("<Leave>",  lambda e, b=lbl_btn, n=ch: b.configure(
                bg=state.THEME["accent"] if tab_btns.get(n) and tab_btns[n].cget("bg") == state.THEME["accent"] else state.THEME["bg3"]
            ))
            tab_btns[ch] = lbl_btn

        if tab_btns:
            first = chapters[0]
            tab_btns[first].configure(bg=state.THEME["accent"], fg="white")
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

    footer_frame = tk.Frame(win, bg=state.THEME["bg"])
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
        if close_btn_holder[0] is not None:
            try: close_btn_holder[0].destroy()
            except Exception: pass
        btn = styled_btn(footer_frame, labels.get(lang_name, "Close"),
                         _on_close, color=state.THEME["accent"])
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
def open_context_settings():
    global _ctx_win
    root = ui_registry.widgets["root"]
    _update_chat_ctx_badge = ui_registry.callbacks["_update_chat_ctx_badge"]
    log = ui_registry.callbacks["log"]

    if _ctx_win is not None and _ctx_win.winfo_exists():
        _ctx_win.deiconify(); _ctx_win.lift(); _ctx_win.focus_force()
        return

    win = tk.Toplevel(root)
    _ctx_win = win
    win.title("Context Manager Settings")
    win.geometry("560x620")
    win.configure(bg=state.THEME["bg"])
    win.resizable(True, True)

    def _on_close():
        global _ctx_win
        _ctx_win = None
        win.destroy()
    win.protocol("WM_DELETE_WINDOW", _on_close)

    hdr = tk.Frame(win, bg=state.THEME["accent"], height=46)
    hdr.pack(fill="x"); hdr.pack_propagate(False)
    tk.Label(hdr, text="⚙  Context Manager Settings", bg=state.THEME["accent"], fg="white",
             font=get_ui_font(12, True)).pack(side="left", padx=16, pady=10)

    body = tk.Frame(win, bg=state.THEME["bg"])
    body.pack(fill="both", expand=True, padx=18, pady=12)

    def section(parent, title):
        tk.Label(parent, text=title, bg=state.THEME["bg"], fg=state.THEME["accent"],
                 font=get_ui_font(9, True)).pack(anchor="w", pady=(12, 2))
        sep = tk.Frame(parent, bg=state.THEME["accent"], height=1)
        sep.pack(fill="x", pady=(0, 8))

    def row(parent, label, widget_fn):
        f = tk.Frame(parent, bg=state.THEME["bg"])
        f.pack(fill="x", pady=3)
        tk.Label(f, text=label, bg=state.THEME["bg"], fg=state.THEME["fg2"],
                 font=get_ui_font(9), width=30, anchor="w").pack(side="left")
        return widget_fn(f)

    def int_entry(parent, key, width=8):
        e = styled_entry(parent, width=width)
        e.insert(0, str(state.CONTEXT_CONFIG.get(key, 0)))
        e.pack(side="left")
        return e

    def bool_check(parent, key):
        var = tk.BooleanVar(value=state.CONTEXT_CONFIG.get(key, True))
        cb = tk.Checkbutton(parent, variable=var, bg=state.THEME["bg"],
                             fg=state.THEME["fg"], selectcolor=state.THEME["bg3"],
                             activebackground=state.THEME["bg"], cursor="hand2")
        cb.pack(side="left")
        return var

    # ── Token Budget ──
    section(body, "TOKEN BUDGET")
    e_model_limit    = row(body, "Model Context Limit (tokens):",    lambda p: int_entry(p, "model_limit"))
    e_max_response   = row(body, "Reserved Response Tokens:",        lambda p: int_entry(p, "max_response_tokens"))

    # ── Per-Mode Limits ──
    section(body, "PER-MODE CONTEXT TOKENS")
    mode_limits = state.CONTEXT_CONFIG.get("mode_limits", {})

    f_chat = tk.Frame(body, bg=state.THEME["bg"]); f_chat.pack(fill="x", pady=3)
    tk.Label(f_chat, text="Chat mode history budget:", bg=state.THEME["bg"], fg=state.THEME["fg2"],
             font=get_ui_font(9), width=34, anchor="w").pack(side="left")
    e_chat_limit = styled_entry(f_chat, width=8)
    e_chat_limit.insert(0, str(mode_limits.get("chat", 1500)))
    e_chat_limit.pack(side="left")

    f_trans = tk.Frame(body, bg=state.THEME["bg"]); f_trans.pack(fill="x", pady=3)
    tk.Label(f_trans, text="Translate mode history budget:", bg=state.THEME["bg"], fg=state.THEME["fg2"],
             font=get_ui_font(9), width=34, anchor="w").pack(side="left")
    e_trans_limit = styled_entry(f_trans, width=8)
    e_trans_limit.insert(0, str(mode_limits.get("translate", 600)))
    e_trans_limit.pack(side="left")

    # ── Message Filtering ──
    section(body, "MESSAGE FILTERING")
    v_filtering  = row(body, "Enable message filtering:",          lambda p: bool_check(p, "enable_filtering"))

    f_minlen = tk.Frame(body, bg=state.THEME["bg"]); f_minlen.pack(fill="x", pady=3)
    tk.Label(f_minlen, text="Min content length to keep (chars):", bg=state.THEME["bg"], fg=state.THEME["fg2"],
             font=get_ui_font(9), width=34, anchor="w").pack(side="left")
    e_min_len = styled_entry(f_minlen, width=8)
    e_min_len.insert(0, str(state.CONTEXT_CONFIG.get("min_content_length", 3)))
    e_min_len.pack(side="left")

    # ── Feature Toggles ──
    section(body, "FEATURE TOGGLES")
    v_summary  = row(body, "Enable session summary (memory):",     lambda p: bool_check(p, "enable_summary"))
    v_mode_lim = row(body, "Use per-mode limits:",                 lambda p: bool_check(p, "enable_mode_limits"))
    v_reserve  = row(body, "Reserve tokens for response:",         lambda p: bool_check(p, "enable_response_reservation"))

    def _apply_settings():
        try:
            state.CONTEXT_CONFIG["model_limit"]    = max(100, int(e_model_limit.get()))
            state.CONTEXT_CONFIG["max_response_tokens"] = max(50, int(e_max_response.get()))
            state.CONTEXT_CONFIG["mode_limits"]["chat"]      = max(50, int(e_chat_limit.get()))
            state.CONTEXT_CONFIG["mode_limits"]["translate"] = max(50, int(e_trans_limit.get()))
            state.CONTEXT_CONFIG["min_content_length"]       = max(0, int(e_min_len.get()))
            state.CONTEXT_CONFIG["enable_filtering"]         = v_filtering.get()
            state.CONTEXT_CONFIG["enable_summary"]           = v_summary.get()
            state.CONTEXT_CONFIG["enable_mode_limits"]       = v_mode_lim.get()
            state.CONTEXT_CONFIG["enable_response_reservation"] = v_reserve.get()
            save_config()
            _update_chat_ctx_badge()
            log(" Context settings saved.", "success")
        except ValueError:
            log("⚠️ One of the number fields has an invalid value — make sure they contain only whole numbers.", "error")

    def _reset_ctx():
        state.CONTEXT_CONFIG.update({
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

    btn_row = tk.Frame(win, bg=state.THEME["bg"])
    btn_row.pack(pady=10)
    styled_btn(btn_row, "Apply & Save", _apply_settings, color=state.THEME["accent"]).pack(side="left", padx=6)
    styled_btn(btn_row, "Reset Defaults", _reset_ctx, color=state.THEME["yellow"]).pack(side="left", padx=6)
    styled_btn(btn_row, "Close", _on_close, color=state.THEME["bg3"]).pack(side="left", padx=6)


# ===================== APPEARANCE DIALOG =====================
def _reset_colors():
    log = ui_registry.callbacks["log"]
    refresh_all_widgets = ui_registry.callbacks["refresh_all_widgets"]
    for k in ["bg","bg2","bg3","accent","accent2","fg","fg2","green","red","yellow","blue","input_bg"]:
        state.THEME[k] = state.DEFAULT_THEME[k]
    save_config(); refresh_all_widgets()
    log(" Colors reset to default.", "success")

def _reset_animation():
    log = ui_registry.callbacks["log"]
    for k in ["bg_anim_speed","bg_particle_count","bg_particle_opacity"]:
        state.THEME[k] = state.DEFAULT_THEME[k]
    save_config()
    log(" Animation reset to default.", "success")

def _reset_fonts():
    log = ui_registry.callbacks["log"]
    refresh_all_widgets = ui_registry.callbacks["refresh_all_widgets"]
    for k in ["font_family","font_size","log_font_family","log_font_size","corner_radius"]:
        state.THEME[k] = state.DEFAULT_THEME.get(k, state.THEME.get(k))
    save_config(); refresh_all_widgets()
    log(" Fonts reset to default.", "success")

def _reset_accent_fade():
    log = ui_registry.callbacks["log"]
    header_canvas = ui_registry.widgets.get("header_canvas")
    for k in ["accent_fade","accent_color2"]:
        state.THEME[k] = state.DEFAULT_THEME[k]
    save_config()
    if header_canvas:
        root = ui_registry.widgets["root"]
        root.after(100, lambda: header_canvas.event_generate("<Configure>"))
    log(" Accent fade reset to default.", "success")

def _reset_hotkeys():
    log = ui_registry.callbacks["log"]
    translate_btn = ui_registry.widgets.get("translate_btn")
    mark_btn = ui_registry.widgets.get("mark_btn")
    apply_hotkeys = ui_registry.callbacks["apply_hotkeys"]

    state.translate_hotkey = "ctrl+shift+s"
    state.mark_key = "o"
    if translate_btn:
        translate_btn.config(text=state.translate_hotkey.upper())
    if mark_btn:
        mark_btn.config(text=state.mark_key.upper())
    apply_hotkeys()
    save_config()
    log(" Hotkeys reset to default.", "success")


def open_appearance():
    global _appearance_win
    root = ui_registry.widgets["root"]
    bg_canvas = ui_registry.widgets.get("bg_canvas")
    header_canvas = ui_registry.widgets.get("header_canvas")
    log = ui_registry.callbacks["log"]
    refresh_all_widgets = ui_registry.callbacks["refresh_all_widgets"]
    apply_titlebar_mode = ui_registry.callbacks["apply_titlebar_mode"]
    change_translate_key = ui_registry.callbacks["change_translate_key"]
    change_mark_key = ui_registry.callbacks["change_mark_key"]

    if _appearance_win is not None and _appearance_win.winfo_exists():
        _appearance_win.deiconify()
        _appearance_win.lift()
        _appearance_win.focus_force()
        return

    win = tk.Toplevel(root)
    _appearance_win = win
    win.title("Appearance Settings")
    win.geometry("820x700")
    win.configure(bg=state.THEME["bg"])
    win.resizable(True, True)
    def _on_close():
        global _appearance_win
        _appearance_win = None
        win.destroy()
    win.protocol("WM_DELETE_WINDOW", _on_close)

    notebook_frame = tk.Frame(win, bg=state.THEME["bg"])
    notebook_frame.pack(fill="both", expand=True, padx=0, pady=0)

    # Tab bar
    tab_var = tk.StringVar(value="Colors")
    tab_bar = tk.Frame(notebook_frame, bg=state.THEME["bg2"], height=36)
    tab_bar.pack(fill="x")
    tab_content = tk.Frame(notebook_frame, bg=state.THEME["bg"])
    tab_content.pack(fill="both", expand=True)

    panels = {}
    tab_btns = {}

    def switch_tab(name):
        tab_var.set(name)
        for n, p in panels.items():
            p.pack_forget()
        panels[name].pack(fill="both", expand=True, padx=16, pady=12)
        for n, b in tab_btns.items():
            b._bg = state.THEME["accent"] if n == name else state.THEME["bg3"]
            b._fg = "white" if n == name else state.THEME["fg2"]
            b._draw()

    for tab_name in ["Colors", "Background", "Animation", "Fonts", "Accent Fade", "Window", "Hotkeys"]:
        p = tk.Frame(tab_content, bg=state.THEME["bg"])
        panels[tab_name] = p
        b = styled_btn(tab_bar, tab_name, lambda n=tab_name: switch_tab(n),
                       color=state.THEME["bg3"], fg_col=state.THEME["fg2"], size=9)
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
    tk.Label(cp, text="Click a color swatch to change it", bg=state.THEME["bg"], fg=state.THEME["fg2"],
             font=get_ui_font(9)).grid(row=0, column=0, columnspan=6, sticky="w", pady=(0,8))

    for i, (label, key) in enumerate(color_keys):
        row, col = divmod(i, 3)
        fr = tk.Frame(cp, bg=state.THEME["bg"])
        fr.grid(row=row+1, column=col, padx=8, pady=4, sticky="w")
        tk.Label(fr, text=label, bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(9), width=10).pack(side="left")

        swatch = tk.Label(fr, bg=state.THEME[key], width=4, height=1, relief="flat",
                           cursor="hand2", bd=1)
        swatch.pack(side="left", padx=(4,0))

        e = styled_entry(fr, width=9)
        e.insert(0, state.THEME[key])
        e.pack(side="left", padx=(4,0))
        color_entries[key] = (swatch, e)

        def pick_color(k=key, sw=swatch, en=e):
            col = colorchooser.askcolor(color=state.THEME[k], title=f"Pick {k}", parent=win)
            if col and col[1]:
                state.THEME[k] = col[1]
                sw.config(bg=col[1])
                en.delete(0, tk.END)
                en.insert(0, col[1])
        swatch.bind("<Button-1>", lambda e, fn=pick_color: fn())

    def apply_colors():
        for key, (sw, e) in color_entries.items():
            val = e.get().strip()
            if val.startswith("#") and len(val) in (4, 7):
                state.THEME[key] = val
                sw.config(bg=val)
        save_config()
        refresh_all_widgets()
        log(" Colors applied.", "success")

    btn_row_c = tk.Frame(cp, bg=state.THEME["bg"])
    btn_row_c.grid(row=10, column=0, columnspan=3, pady=12, sticky="w", padx=8)
    styled_btn(btn_row_c, "Apply Colors", apply_colors, color=state.THEME["accent"]).pack(side="left", padx=(0,8))
    styled_btn(btn_row_c, "↺ Reset Colors", lambda: (_reset_colors(), win.destroy(), open_appearance()), color=state.THEME["bg3"]).pack(side="left")

    #  Background Tab 
    bp = tk.Frame(panels["Background"], bg=state.THEME["bg"])
    bp.pack(fill="both", expand=True)
    bg_canvas_inner = tk.Canvas(bp, bg=state.THEME["bg"], highlightthickness=0)
    bg_scroll = tk.Scrollbar(bp, orient="vertical", command=bg_canvas_inner.yview)
    bg_scroll.pack(side="right", fill="y")
    bg_canvas_inner.pack(side="left", fill="both", expand=True)
    bg_canvas_inner.configure(yscrollcommand=bg_scroll.set)
    bg_inner = tk.Frame(bg_canvas_inner, bg=state.THEME["bg"])
    bg_canvas_inner.create_window((0,0), window=bg_inner, anchor="nw")
    bg_inner.bind("<Configure>", lambda e: bg_canvas_inner.configure(scrollregion=bg_canvas_inner.bbox("all")))

    tk.Label(bg_inner, text="Background Style", bg=state.THEME["bg"], fg=state.THEME["fg"],
             font=get_ui_font(11, True)).pack(anchor="w", pady=(0, 8))

    preset_var = tk.StringVar(value=state.THEME.get("background_preset", "Deep Space"))
    preset_list_frame = tk.Frame(bg_inner, bg=state.THEME["bg"])
    preset_list_frame.pack(fill="x", pady=(2, 10))

    def rebuild_preset_list():
        for ch in preset_list_frame.winfo_children():
            ch.destroy()
        COLS = 2
        presets = list(state.BACKGROUND_PRESETS.items())
        for idx, (pn, p_info) in enumerate(presets):
            grid_row, grid_col = divmod(idx, COLS)
            cell = tk.Frame(preset_list_frame, bg=state.THEME["bg"])
            cell.grid(row=grid_row, column=grid_col, padx=(0, 16), pady=3, sticky="w")
            c1    = p_info.get("bg_start", "#050510")
            c2    = p_info.get("bg_end",   "#0a0a25")
            ptype = p_info.get("type", "particles")
            tk.Radiobutton(
                cell, text=pn, variable=preset_var, value=pn,
                bg=state.THEME["bg"], fg=state.THEME["fg"], activebackground=state.THEME["bg"],
                selectcolor=state.THEME["bg3"], font=get_ui_font(9), cursor="hand2",
                width=16, anchor="w"
            ).pack(side="left")
            tk.Label(cell, text="  ", bg=c1, width=2).pack(side="left", padx=(2, 0))
            tk.Label(cell, text="→", bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(8)).pack(side="left", padx=2)
            tk.Label(cell, text="  ", bg=c2, width=2).pack(side="left")
            tk.Label(cell, text=f" [{ptype}]", bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(8)).pack(side="left")

    rebuild_preset_list()

    tk.Frame(bg_inner, bg=state.THEME["fg2"], height=1).pack(fill="x", pady=(4, 10))
    tk.Label(bg_inner, text="Add Custom Background Style", bg=state.THEME["bg"], fg=state.THEME["fg"],
             font=get_ui_font(10, True)).pack(anchor="w", pady=(0, 6))

    def add_custom_style_dialog():
        d = tk.Toplevel(win)
        d.title("Add Custom Background Style")
        d.geometry("480x520")
        d.configure(bg=state.THEME["bg"])
        d.resizable(False, True)

        tk.Label(d, text="Style Name", bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", padx=14, pady=(12, 2))
        name_e = styled_entry(d, width=36)
        name_e.pack(anchor="w", padx=14)

        tk.Label(d, text="Type", bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", padx=14, pady=(8, 2))
        type_var = tk.StringVar(value="particles")
        type_combo = ttk.Combobox(d, textvariable=type_var, values=["particles", "waves", "grid", "gradient_mesh", "vaporwave", "solid", "solid_gradient"], state="readonly", width=24)
        type_combo.pack(anchor="w", padx=14)

        # ── helper to make a labeled color row ──────────────────────────────
        def make_color_row(parent, label, default):
            row = tk.Frame(parent, bg=state.THEME["bg"])
            row.pack(anchor="w", padx=14, pady=(6, 0), fill="x")
            tk.Label(row, text=label, bg=state.THEME["bg"], fg=state.THEME["fg2"],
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

        tk.Frame(d, bg=state.THEME["fg2"], height=1).pack(fill="x", padx=14, pady=(12, 4))
        tk.Label(d, text="Background Gradient", bg=state.THEME["bg"], fg=state.THEME["fg"],
                 font=get_ui_font(9, True)).pack(anchor="w", padx=14)
        start_e  = make_color_row(d, "Start Color",  "#050510")
        end_e    = make_color_row(d, "End Color",    "#0a0a25")

        # ── dynamic section rebuilt when type changes ────────────────────────
        dynamic_frame = tk.Frame(d, bg=state.THEME["bg"])
        dynamic_frame.pack(fill="x")

        color_entries = {}   # label -> entry widget

        def rebuild_dynamic(*_):
            for ch in dynamic_frame.winfo_children():
                ch.destroy()
            color_entries.clear()
            t = type_var.get()

            tk.Frame(dynamic_frame, bg=state.THEME["fg2"], height=1).pack(fill="x", padx=14, pady=(10, 4))

            if t == "vaporwave":
                tk.Label(dynamic_frame, text="Vaporwave Colors", bg=state.THEME["bg"], fg=state.THEME["fg"],
                         font=get_ui_font(9, True)).pack(anchor="w", padx=14)
                color_entries["grid_color"]  = make_color_row(dynamic_frame, "Grid Color 1 (magenta)", "#ff00ff")
                color_entries["grid_color2"] = make_color_row(dynamic_frame, "Grid Color 2 (cyan)",    "#00ffff")
                color_entries["sun_color1"]  = make_color_row(dynamic_frame, "Sun Top Color",          "#ff6ec7")
                color_entries["sun_color2"]  = make_color_row(dynamic_frame, "Sun Bottom Color",       "#ff9d00")
                color_entries["particle_color"]  = make_color_row(dynamic_frame, "Particle Color 1",   "#ff00ff")
                color_entries["particle_color2"] = make_color_row(dynamic_frame, "Particle Color 2",   "#00ffff")

            elif t in ("particles",):
                tk.Label(dynamic_frame, text="Particle Colors", bg=state.THEME["bg"], fg=state.THEME["fg"],
                         font=get_ui_font(9, True)).pack(anchor="w", padx=14)
                color_entries["particle_color"]  = make_color_row(dynamic_frame, "Particle Color 1",   "#6c63ff")
                color_entries["particle_color2"] = make_color_row(dynamic_frame, "Particle Color 2",   "#00e5a0")

            elif t == "grid":
                tk.Label(dynamic_frame, text="Grid Colors", bg=state.THEME["bg"], fg=state.THEME["fg"],
                         font=get_ui_font(9, True)).pack(anchor="w", padx=14)
                color_entries["grid_color"]    = make_color_row(dynamic_frame, "Grid Line Color",  "#1a1a4e")
                color_entries["accent_color"]  = make_color_row(dynamic_frame, "Accent / Glitch",  "#ff00ff")
                color_entries["particle_color"]  = make_color_row(dynamic_frame, "Particle Color 1","#ff00ff")
                color_entries["particle_color2"] = make_color_row(dynamic_frame, "Particle Color 2","#00ffff")

            elif t == "waves":
                tk.Label(dynamic_frame, text="Wave Colors", bg=state.THEME["bg"], fg=state.THEME["fg"],
                         font=get_ui_font(9, True)).pack(anchor="w", padx=14)
                color_entries["wave_color"]  = make_color_row(dynamic_frame, "Wave Color 1",       "#1a9fc0")
                color_entries["wave_color2"] = make_color_row(dynamic_frame, "Wave Color 2",       "#0d5f7a")
                color_entries["wave_color3"] = make_color_row(dynamic_frame, "Grid / Dark Color",  "#0a1520")
                color_entries["foam_color"]  = make_color_row(dynamic_frame, "Foam / Crest Color", "#e0f4ff")

            elif t == "gradient_mesh":
                tk.Label(dynamic_frame, text="Mesh Colors", bg=state.THEME["bg"], fg=state.THEME["fg"],
                         font=get_ui_font(9, True)).pack(anchor="w", padx=14)
                color_entries["mesh_color1"] = make_color_row(dynamic_frame, "Mesh Color 1", "#6c63ff")
                color_entries["mesh_color2"] = make_color_row(dynamic_frame, "Mesh Color 2", "#00e5a0")
                color_entries["mesh_color3"] = make_color_row(dynamic_frame, "Mesh Color 3", "#ff5f6d")
                color_entries["mesh_color4"] = make_color_row(dynamic_frame, "Mesh Color 4", "#ffd166")

            else:
                tk.Label(dynamic_frame, text="(No extra colors for this type)",
                         bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", padx=14)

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
                "particle_count":   int(state.THEME.get("bg_particle_count", 40)),
                "particle_opacity": float(state.THEME.get("bg_particle_opacity", 0.85)),
                "anim_speed":       float(state.THEME.get("bg_anim_speed", 1.0)),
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

            state.BACKGROUND_PRESETS[name] = new_style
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
        if name in state.BUILTIN_PRESET_NAMES:
            log("⚠️ Built-in background styles can't be deleted — only custom ones you've added can be removed.", "warn")
            return
        if name in state.BACKGROUND_PRESETS:
            del state.BACKGROUND_PRESETS[name]
            fallback = "Deep Space" if "Deep Space" in state.BACKGROUND_PRESETS else next(iter(state.BACKGROUND_PRESETS.keys()))
            preset_var.set(fallback)
            state.THEME["background_preset"] = fallback
            rebuild_preset_list()
            if bg_canvas:
                bg_canvas.particles = []
                bg_canvas._render_bg()
            save_config()
            log(f"Background style deleted: {name}", "success")

    styled_btn(bg_inner, "Delete Selected Style", delete_selected_style, color=state.THEME["red"], size=9).pack(anchor="w", pady=(0, 10))

    # Custom gradient
    tk.Label(bg_inner, text=" Custom Background Colors ", bg=state.THEME["bg"],
             fg=state.THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", pady=(8,4))

    custom_bg_var = tk.BooleanVar(value=state.THEME.get("custom_bg_enabled", False))
    tk.Checkbutton(bg_inner, text="Override preset colors with custom gradient",
                    variable=custom_bg_var,
                    bg=state.THEME["bg"], fg=state.THEME["fg"], activebackground=state.THEME["bg"],
                    selectcolor=state.THEME["bg3"], font=get_ui_font(9), cursor="hand2"
                    ).pack(anchor="w", pady=(0,4))

    gradient_var = tk.BooleanVar(value=state.THEME.get("custom_bg_gradient", True))
    tk.Checkbutton(bg_inner, text="Use gradient (uncheck for solid color)",
                    variable=gradient_var,
                    bg=state.THEME["bg"], fg=state.THEME["fg"], activebackground=state.THEME["bg"],
                    selectcolor=state.THEME["bg3"], font=get_ui_font(9), cursor="hand2"
                    ).pack(anchor="w", pady=(0,4))

    custom_row = tk.Frame(bg_inner, bg=state.THEME["bg"])
    custom_row.pack(anchor="w", pady=4)
    tk.Label(custom_row, text="Start:", bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(9)).pack(side="left")
    bg_start_e = styled_entry(custom_row, width=10)
    bg_start_e.insert(0, state.THEME.get("custom_bg_start", "#050510"))
    bg_start_e.pack(side="left", padx=(4,6))
    bg_start_sw = tk.Label(custom_row, bg=state.THEME.get("custom_bg_start", "#050510"),
                            width=3, height=1, cursor="hand2", bd=1, relief="flat")
    bg_start_sw.pack(side="left")
    tk.Label(custom_row, text="  End:", bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(9)).pack(side="left")
    bg_end_e = styled_entry(custom_row, width=10)
    bg_end_e.insert(0, state.THEME.get("custom_bg_end", "#0a0a25"))
    bg_end_e.pack(side="left", padx=(4,6))
    bg_end_sw = tk.Label(custom_row, bg=state.THEME.get("custom_bg_end", "#0a0a25"),
                          width=3, height=1, cursor="hand2", bd=1, relief="flat")
    bg_end_sw.pack(side="left")

    def pick_bg_start():
        c = colorchooser.askcolor(color=state.THEME.get("custom_bg_start","#050510"), parent=win)
        if c and c[1]:
            bg_start_e.delete(0, tk.END); bg_start_e.insert(0, c[1])
            bg_start_sw.config(bg=c[1])
    def pick_bg_end():
        c = colorchooser.askcolor(color=state.THEME.get("custom_bg_end","#0a0a25"), parent=win)
        if c and c[1]:
            bg_end_e.delete(0, tk.END); bg_end_e.insert(0, c[1])
            bg_end_sw.config(bg=c[1])
    bg_start_sw.bind("<Button-1>", lambda e: pick_bg_start())
    bg_end_sw.bind("<Button-1>", lambda e: pick_bg_end())

    # Image background
    tk.Label(bg_inner, text=" Image Background ", bg=state.THEME["bg"],
             fg=state.THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", pady=(12,4))
    img_row = tk.Frame(bg_inner, bg=state.THEME["bg"])
    img_row.pack(anchor="w", pady=4)
    img_path_e = styled_entry(img_row, width=38)
    img_path_e.insert(0, state.THEME.get("bg_image_path", ""))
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
    styled_btn(img_row, "Browse...", browse_image, color=state.THEME["bg3"], size=9).pack(side="left")
    styled_btn(img_row, "Clear", lambda: img_path_e.delete(0, tk.END), color=state.THEME["red"], size=9).pack(side="left", padx=(6,0))

    def apply_bg():
        state.THEME["background_preset"] = preset_var.get()
        state.THEME["custom_bg_enabled"] = custom_bg_var.get()
        state.THEME["custom_bg_gradient"] = gradient_var.get()
        state.THEME["custom_bg_start"] = bg_start_e.get().strip()
        state.THEME["custom_bg_end"] = bg_end_e.get().strip()
        state.THEME["bg_image_path"] = img_path_e.get().strip()
        if bg_canvas:
            bg_canvas.particles = []  # reset particles on preset change
            bg_canvas._render_bg()
        save_config()
        log(" Background applied.", "success")
    styled_btn(bg_inner, "Apply Background", apply_bg, color=state.THEME["accent"]).pack(anchor="w", pady=12)

    #  Animation Tab 
    ap = panels["Animation"]
    tk.Label(ap, text="Animation Settings", bg=state.THEME["bg"], fg=state.THEME["fg"],
             font=get_ui_font(12, True)).pack(anchor="w", pady=(0,8))
    tk.Label(ap, text="These settings apply to all animated backgrounds.",
             bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", pady=(0,12))

    def make_slider_row(parent, label, theme_key, from_, to_, resolution=0.1, fmt="{:.1f}"):
        row = tk.Frame(parent, bg=state.THEME["bg"])
        row.pack(anchor="w", fill="x", pady=6)
        tk.Label(row, text=label, bg=state.THEME["bg"], fg=state.THEME["fg2"],
                 font=get_ui_font(9), width=22, anchor="w").pack(side="left")
        var = tk.DoubleVar(value=state.THEME.get(theme_key, (from_ + to_) / 2))
        val_lbl = tk.Label(row, text=fmt.format(var.get()), bg=state.THEME["bg"],
                            fg=state.THEME["fg"], font=get_ui_font(9), width=5)
        def on_change(v, vl=val_lbl, f=fmt, var=var):
            try: vl.config(text=f.format(float(v)))
            except: pass
        scale = tk.Scale(row, from_=from_, to=to_, orient="horizontal",
                          variable=var, resolution=resolution,
                          bg=state.THEME["bg"], fg=state.THEME["fg"],
                          troughcolor=state.THEME["bg2"], highlightthickness=0,
                          length=250, sliderrelief="flat",
                          command=on_change, showvalue=False)
        scale.pack(side="left", padx=(8, 4))
        val_lbl.pack(side="left")
        return var

    speed_var = make_slider_row(ap, "Animation Speed", "bg_anim_speed", 0.1, 5.0, 0.1)
    count_var = make_slider_row(ap, "Particle Emit Rate (count)", "bg_particle_count", 5, 150, 1, "{:.0f}")
    opacity_var = make_slider_row(ap, "Particle Transparency (opacity)", "bg_particle_opacity", 0.05, 1.0, 0.05)

    tk.Label(ap, text="Higher opacity = more opaque. Lower = more transparent.",
             bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(8)).pack(anchor="w", pady=(0,12))

    def apply_animation():
        state.THEME["bg_anim_speed"] = round(speed_var.get(), 2)
        state.THEME["bg_particle_count"] = int(count_var.get())
        state.THEME["bg_particle_opacity"] = round(opacity_var.get(), 2)
        if bg_canvas:
            bg_canvas.particles = []  # respawn
        save_config()
        log(" Animation settings applied.", "success")
    anim_btn_row = tk.Frame(ap, bg=state.THEME["bg"])
    anim_btn_row.pack(anchor="w", pady=8)
    styled_btn(anim_btn_row, "Apply Animation", apply_animation, color=state.THEME["accent"]).pack(side="left", padx=(0,8))
    def _reset_anim_ui():
        speed_var.set(state.DEFAULT_THEME["bg_anim_speed"])
        count_var.set(state.DEFAULT_THEME["bg_particle_count"])
        opacity_var.set(state.DEFAULT_THEME["bg_particle_opacity"])
        _reset_animation()
    styled_btn(anim_btn_row, "↺ Reset Animation", _reset_anim_ui, color=state.THEME["bg3"]).pack(side="left")

    #  Fonts Tab 
    fp = panels["Fonts"]
    tk.Label(fp, text="UI Font", bg=state.THEME["bg"], fg=state.THEME["fg"],
             font=get_ui_font(11, True)).pack(anchor="w", pady=(0,6))

    ui_font_row = tk.Frame(fp, bg=state.THEME["bg"])
    ui_font_row.pack(anchor="w", pady=4)
    tk.Label(ui_font_row, text="Family:", bg=state.THEME["bg"], fg=state.THEME["fg2"],
             font=get_ui_font(9)).pack(side="left")
    ui_font_var = tk.StringVar(value=state.THEME.get("font_family", "Segoe UI"))
    ui_font_combo = ttk.Combobox(ui_font_row, textvariable=ui_font_var,
        values=AVAILABLE_FONTS_UI, state="normal", width=24)
    ui_font_combo.pack(side="left", padx=(8,16))
    tk.Label(ui_font_row, text="Size:", bg=state.THEME["bg"], fg=state.THEME["fg2"],
             font=get_ui_font(9)).pack(side="left")
    ui_size_var = tk.IntVar(value=state.THEME.get("font_size", 10))
    ui_size_spin = tk.Spinbox(ui_font_row, from_=7, to=24, textvariable=ui_size_var,
                               width=4, bg=state.THEME["input_bg"], fg=state.THEME["fg"],
                               relief="flat", font=get_ui_font(9),
                               buttonbackground=state.THEME["bg2"])
    ui_size_spin.pack(side="left")

    tk.Label(fp, text="Log / Output Font", bg=state.THEME["bg"], fg=state.THEME["fg"],
             font=get_ui_font(11, True)).pack(anchor="w", pady=(12,6))
    log_font_row = tk.Frame(fp, bg=state.THEME["bg"])
    log_font_row.pack(anchor="w", pady=4)
    tk.Label(log_font_row, text="Family:", bg=state.THEME["bg"], fg=state.THEME["fg2"],
             font=get_ui_font(9)).pack(side="left")
    log_font_var = tk.StringVar(value=state.THEME.get("log_font_family", "Cascadia Code"))
    log_font_combo = ttk.Combobox(log_font_row, textvariable=log_font_var,
        values=AVAILABLE_FONTS_MONO + AVAILABLE_FONTS_UI, state="normal", width=24)
    log_font_combo.pack(side="left", padx=(8,16))
    tk.Label(log_font_row, text="Size:", bg=state.THEME["bg"], fg=state.THEME["fg2"],
             font=get_ui_font(9)).pack(side="left")
    log_size_var = tk.IntVar(value=state.THEME.get("log_font_size", 10))
    log_size_spin = tk.Spinbox(log_font_row, from_=7, to=24, textvariable=log_size_var,
                                width=4, bg=state.THEME["input_bg"], fg=state.THEME["fg"],
                                relief="flat", font=get_ui_font(9),
                                buttonbackground=state.THEME["bg2"])
    log_size_spin.pack(side="left")

    # Custom font adder
    tk.Label(fp, text=" Add Custom Font ", bg=state.THEME["bg"], fg=state.THEME["fg2"],
             font=get_ui_font(9)).pack(anchor="w", pady=(12,4))
    add_font_row = tk.Frame(fp, bg=state.THEME["bg"])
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
    styled_btn(add_font_row, "+ Add", add_custom_font, color=state.THEME["bg3"], size=9).pack(side="left")
    tk.Label(fp, text="(Font must be installed on your system to work)", bg=state.THEME["bg"],
             fg=state.THEME["fg2"], font=get_ui_font(8)).pack(anchor="w")

    # Corner radius
    tk.Label(fp, text="Corner Radius", bg=state.THEME["bg"], fg=state.THEME["fg"],
             font=get_ui_font(10, True)).pack(anchor="w", pady=(12,4))
    radius_row = tk.Frame(fp, bg=state.THEME["bg"])
    radius_row.pack(anchor="w")
    radius_var = tk.IntVar(value=state.THEME.get("corner_radius", 12))
    radius_scale = tk.Scale(radius_row, from_=0, to=28, orient="horizontal",
                             variable=radius_var, bg=state.THEME["bg"], fg=state.THEME["fg"],
                             troughcolor=state.THEME["bg2"], highlightthickness=0,
                             length=200, sliderrelief="flat")
    radius_scale.pack(side="left")
    tk.Label(radius_row, text="px", bg=state.THEME["bg"], fg=state.THEME["fg2"],
             font=get_ui_font(9)).pack(side="left", padx=4)

    preview_font_lbl = tk.Label(fp, text="Preview: The quick brown fox jumps over the lazy dog",
                                 bg=state.THEME["bg"], fg=state.THEME["fg"], font=get_ui_font(10))
    preview_font_lbl.pack(anchor="w", pady=(16,0))

    def update_font_preview(*args):
        try:
            preview_font_lbl.config(font=(ui_font_var.get(), ui_size_var.get()))
        except: pass
    ui_font_combo.bind("<<ComboboxSelected>>", update_font_preview)
    ui_font_combo.bind("<KeyRelease>", lambda e: root.after(300, update_font_preview))
    ui_size_spin.config(command=update_font_preview)

    def apply_fonts():
        state.THEME["font_family"] = ui_font_var.get()
        state.THEME["font_size"] = ui_size_var.get()
        state.THEME["log_font_family"] = log_font_var.get()
        state.THEME["log_font_size"] = log_size_var.get()
        state.THEME["corner_radius"] = radius_var.get()
        refresh_all_widgets()
        save_config()
        log(" Font settings applied.", "success")
    font_btn_row = tk.Frame(fp, bg=state.THEME["bg"])
    font_btn_row.pack(anchor="w", pady=12)
    styled_btn(font_btn_row, "Apply Fonts", apply_fonts, color=state.THEME["accent"]).pack(side="left", padx=(0,8))
    def _reset_fonts_ui():
        ui_font_var.set(state.DEFAULT_THEME.get("font_family","Segoe UI"))
        ui_size_var.set(state.DEFAULT_THEME.get("font_size",10))
        log_font_var.set(state.DEFAULT_THEME.get("log_font_family","Cascadia Code"))
        log_size_var.set(state.DEFAULT_THEME.get("log_font_size",10))
        radius_var.set(state.DEFAULT_THEME.get("corner_radius",12))
        _reset_fonts()
    styled_btn(font_btn_row, "↺ Reset Fonts", _reset_fonts_ui, color=state.THEME["bg3"]).pack(side="left")

    #  Accent Fade Tab 
    afp = panels["Accent Fade"]
    tk.Label(afp, text="Accent Gradient / Fade", bg=state.THEME["bg"], fg=state.THEME["fg"],
             font=get_ui_font(12, True)).pack(anchor="w", pady=(0,8))
    tk.Label(afp, text="The header and card borders can fade between two accent colors.",
             bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(9)).pack(anchor="w")

    fade_var = tk.BooleanVar(value=state.THEME.get("accent_fade", True))
    tk.Checkbutton(afp, text="Enable accent fade / gradient", variable=fade_var,
                    bg=state.THEME["bg"], fg=state.THEME["fg"], activebackground=state.THEME["bg"],
                    selectcolor=state.THEME["bg3"], font=get_ui_font(9), cursor="hand2"
                    ).pack(anchor="w", pady=(12,8))

    accent2_row = tk.Frame(afp, bg=state.THEME["bg"])
    accent2_row.pack(anchor="w", pady=4)
    tk.Label(accent2_row, text="Second accent color:", bg=state.THEME["bg"], fg=state.THEME["fg2"],
             font=get_ui_font(9)).pack(side="left")
    accent2_swatch = tk.Label(accent2_row, bg=state.THEME.get("accent_color2", "#00e5a0"),
                               width=4, height=1, relief="flat", cursor="hand2")
    accent2_swatch.pack(side="left", padx=(8,4))
    accent2_e = styled_entry(accent2_row, width=10)
    accent2_e.insert(0, state.THEME.get("accent_color2", "#00e5a0"))
    accent2_e.pack(side="left")

    def pick_accent2():
        c = colorchooser.askcolor(color=state.THEME.get("accent_color2","#00e5a0"), parent=win)
        if c and c[1]:
            accent2_e.delete(0, tk.END); accent2_e.insert(0, c[1])
            accent2_swatch.config(bg=c[1])
    accent2_swatch.bind("<Button-1>", lambda e: pick_accent2())

    grad_canvas = tk.Canvas(afp, height=30, bg=state.THEME["bg"], highlightthickness=0)
    grad_canvas.pack(fill="x", pady=(12,4))

    def draw_fade_preview(*args):
        grad_canvas.delete("all")
        w = grad_canvas.winfo_width()
        if w < 2: return
        c1 = state.THEME["accent"]
        c2 = accent2_e.get().strip() if fade_var.get() else state.THEME["accent"]
        if not (c2.startswith("#") and len(c2) in (4,7)):
            c2 = state.THEME["accent"]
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
        state.THEME["accent_fade"] = fade_var.get()
        val = accent2_e.get().strip()
        if val.startswith("#") and len(val) in (4, 7):
            state.THEME["accent_color2"] = val
        save_config()
        if header_canvas:
            root.after(100, lambda: header_canvas.event_generate("<Configure>"))
        log(" Accent fade applied.", "success")
    fade_btn_row = tk.Frame(afp, bg=state.THEME["bg"])
    fade_btn_row.pack(anchor="w", pady=12)
    styled_btn(fade_btn_row, "Apply Fade", apply_fade, color=state.THEME["accent"]).pack(side="left", padx=(0,8))
    def _reset_fade_ui():
        fade_var.set(state.DEFAULT_THEME["accent_fade"])
        accent2_e.delete(0,tk.END); accent2_e.insert(0, state.DEFAULT_THEME["accent_color2"])
        accent2_swatch.config(bg=state.DEFAULT_THEME["accent_color2"])
        _reset_accent_fade()
        draw_fade_preview()
    styled_btn(fade_btn_row, "↺ Reset Fade", _reset_fade_ui, color=state.THEME["bg3"]).pack(side="left")

    #  Window Tab 
    wp = panels["Window"]
    tk.Label(wp, text="Window Settings", bg=state.THEME["bg"], fg=state.THEME["fg"],
             font=get_ui_font(12, True)).pack(anchor="w", pady=(0,8))

    titlebar_var = tk.BooleanVar(value=state.THEME.get("titlebar_hidden", True))
    tk.Checkbutton(wp, text="Hide system title bar (use custom header bar with drag & window controls)",
                    variable=titlebar_var, bg=state.THEME["bg"], fg=state.THEME["fg"],
                    activebackground=state.THEME["bg"], selectcolor=state.THEME["bg3"],
                    font=get_ui_font(9), cursor="hand2").pack(anchor="w", pady=(0,8))
    tk.Label(wp, text="Titlebar mode applies immediately.",
             bg=state.THEME["bg"], fg=state.THEME["yellow"], font=get_ui_font(9)).pack(anchor="w", pady=(0,12))

    fx_var = tk.BooleanVar(value=state.THEME.get("fx_overlay_enabled", True))
    tk.Checkbutton(wp, text="Show animated background over main interface",
                    variable=fx_var, bg=state.THEME["bg"], fg=state.THEME["fg"],
                    activebackground=state.THEME["bg"], selectcolor=state.THEME["bg3"],
                    font=get_ui_font(9), cursor="hand2").pack(anchor="w", pady=(0, 6))

    fx_log_var = tk.BooleanVar(value=state.THEME.get("fx_over_log", False))
    tk.Checkbutton(wp, text="Enable animation over translate output panel (restarts app)",
                    variable=fx_log_var, bg=state.THEME["bg"], fg=state.THEME["fg"],
                    activebackground=state.THEME["bg"], selectcolor=state.THEME["bg3"],
                    font=get_ui_font(9), cursor="hand2").pack(anchor="w", pady=(0, 10))

    # Card transparency
    tk.Frame(wp, bg=state.THEME["fg2"], height=1).pack(fill="x", pady=(2, 10))
    tk.Label(wp, text="Card Transparency", bg=state.THEME["bg"], fg=state.THEME["fg"],
             font=get_ui_font(10, True)).pack(anchor="w", pady=(0, 4))

    card_trans_var = tk.BooleanVar(value=state.THEME.get("card_transparency", False))
    tk.Checkbutton(wp, text="Show animated background through cards and output panel",
                    variable=card_trans_var, bg=state.THEME["bg"], fg=state.THEME["fg"],
                    activebackground=state.THEME["bg"], selectcolor=state.THEME["bg3"],
                    font=get_ui_font(9), cursor="hand2").pack(anchor="w", pady=(0, 6))

    tk.Label(wp, text="Card fill opacity (0 = fully transparent, 1 = solid):",
             bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(9)).pack(anchor="w")
    card_op_row = tk.Frame(wp, bg=state.THEME["bg"])
    card_op_row.pack(anchor="w", pady=(4, 10))
    card_op_var = tk.DoubleVar(value=state.THEME.get("bg_card_opacity", 0.72))
    card_op_lbl = tk.Label(card_op_row, text=f"{card_op_var.get():.2f}",
                            bg=state.THEME["bg"], fg=state.THEME["fg"], font=get_ui_font(9), width=5)
    def _on_card_op(v):
        card_op_lbl.config(text=f"{float(v):.2f}")
    card_op_scale = tk.Scale(card_op_row, from_=0.05, to=1.0, orient="horizontal",
                              variable=card_op_var, resolution=0.05,
                              bg=state.THEME["bg"], fg=state.THEME["fg"],
                              troughcolor=state.THEME["bg2"], highlightthickness=0,
                              length=220, sliderrelief="flat",
                              command=_on_card_op, showvalue=False)
    card_op_scale.pack(side="left", padx=(0, 6))
    card_op_lbl.pack(side="left")
    tk.Frame(wp, bg=state.THEME["fg2"], height=1).pack(fill="x", pady=(2, 10))

    # OCR Overlay Settings
    tk.Label(wp, text="OCR Result Overlay", bg=state.THEME["bg"], fg=state.THEME["fg"],
             font=get_ui_font(10, True)).pack(anchor="w", pady=(0, 6))

    tk.Label(wp, text="How long the overlay stays on screen before closing automatically (0 = never auto-close):",
             bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(9), wraplength=520, justify="left"
             ).pack(anchor="w")

    lifetime_row = tk.Frame(wp, bg=state.THEME["bg"])
    lifetime_row.pack(anchor="w", pady=(4, 8))
    lifetime_var = tk.IntVar(value=int(state.THEME.get("ocr_overlay_lifetime", 8)))
    lifetime_lbl = tk.Label(lifetime_row, text=f"{lifetime_var.get()}s",
                             bg=state.THEME["bg"], fg=state.THEME["fg"], font=get_ui_font(9), width=4)
    def _on_lifetime(v):
        val = int(float(v))
        lifetime_lbl.config(text="∞" if val == 0 else f"{val}s")
    tk.Scale(lifetime_row, from_=0, to=30, orient="horizontal",
             variable=lifetime_var, resolution=1,
             bg=state.THEME["bg"], fg=state.THEME["fg"], troughcolor=state.THEME["bg2"],
             highlightthickness=0, length=200, sliderrelief="flat",
             command=_on_lifetime, showvalue=False).pack(side="left", padx=(0, 6))
    lifetime_lbl.pack(side="left")
    tk.Label(lifetime_row, text="  (0 = stays open forever)",
             bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(8)).pack(side="left", padx=(8, 0))

    copy_close_var = tk.BooleanVar(value=state.THEME.get("ocr_show_copy_close", True))
    tk.Checkbutton(wp, text="Show 'Copy & Close' and 'Keep Open' buttons on overlay",
                    variable=copy_close_var, bg=state.THEME["bg"], fg=state.THEME["fg"],
                    activebackground=state.THEME["bg"], selectcolor=state.THEME["bg3"],
                    font=get_ui_font(9), cursor="hand2").pack(anchor="w", pady=(0, 10))

    tk.Frame(wp, bg=state.THEME["fg2"], height=1).pack(fill="x", pady=(2, 10))

    tk.Label(wp, text=" Window Position & Size ", bg=state.THEME["bg"],
             fg=state.THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", pady=(4,8))
    pos_row = tk.Frame(wp, bg=state.THEME["bg"])
    pos_row.pack(anchor="w")
    styled_btn(pos_row, "Center Window", lambda: root.eval('tk::PlaceWindow . center'),
               color=state.THEME["bg3"], size=9).pack(side="left", padx=(0,8))
    styled_btn(pos_row, "Reset Size (1080x720)",
               lambda: root.geometry("1080x720"), color=state.THEME["bg3"], size=9).pack(side="left")

    def apply_window():
        state.THEME["titlebar_hidden"] = titlebar_var.get()
        state.THEME["fx_overlay_enabled"] = fx_var.get()
        state.THEME["fx_over_log"] = fx_log_var.get()
        state.THEME["card_transparency"] = card_trans_var.get()
        state.THEME["bg_card_opacity"] = round(card_op_var.get(), 2)
        state.THEME["ocr_overlay_lifetime"] = int(lifetime_var.get())
        state.THEME["ocr_show_copy_close"] = copy_close_var.get()
        apply_titlebar_mode(titlebar_var.get())
        if bg_canvas:
            if state.THEME["fx_overlay_enabled"]:
                bg_canvas.place(x=0, y=0, relwidth=1, relheight=1)
                bg_canvas.running = True
                bg_canvas._render_bg()
            else:
                bg_canvas.running = False
                bg_canvas.place_forget()
            root.after(100, bg_canvas._sync_transparent_widgets)
        save_config()
        log("Window settings saved.", "success")
    styled_btn(wp, "Apply Window Settings", apply_window, color=state.THEME["accent"]).pack(anchor="w", pady=12)

    #  Hotkeys Tab 
    hkp = panels["Hotkeys"]
    tk.Label(hkp, text="Hotkey Settings", bg=state.THEME["bg"], fg=state.THEME["fg"],
             font=get_ui_font(12, True)).pack(anchor="w", pady=(0, 8))
    tk.Label(hkp, text="Click a button to re-bind that key. Press your new key combo when prompted.",
             bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(9)).pack(anchor="w", pady=(0, 14))

    def make_hk_row(parent, label, get_val, change_fn):
        row_f = tk.Frame(parent, bg=state.THEME["bg"])
        row_f.pack(anchor="w", fill="x", pady=6)
        tk.Label(row_f, text=label, bg=state.THEME["bg"], fg=state.THEME["fg2"],
                 font=get_ui_font(9), width=24, anchor="w").pack(side="left")
        cur_lbl = tk.Label(row_f, text=get_val(), bg=state.THEME["bg3"], fg=state.THEME["fg"],
                           font=get_ui_font(9, True), padx=10, pady=4, relief="flat")
        cur_lbl.pack(side="left", padx=(0, 8))
        def rebind(lbl_ref=cur_lbl, fn=change_fn, gv=get_val):
            fn()
            lbl_ref.after(1200, lambda: lbl_ref.config(text=gv()))
        styled_btn(row_f, "Change", rebind, color=state.THEME["bg3"], size=9).pack(side="left")

    make_hk_row(hkp, "Translate hotkey:", lambda: state.translate_hotkey.upper(), change_translate_key)
    make_hk_row(hkp, "Mark key (region select):", lambda: state.mark_key.upper(), change_mark_key)

    tk.Frame(hkp, bg=state.THEME["fg2"], height=1).pack(fill="x", pady=(10, 10))
    styled_btn(hkp, "↺ Reset All Hotkeys to Default", _reset_hotkeys, color=state.THEME["bg3"]).pack(anchor="w")

    switch_tab("Colors")


# ===================== ADD LANGUAGE DIALOG =====================
def add_language_dialog():
    root = ui_registry.widgets["root"]
    lang_combo = ui_registry.widgets["lang_combo"]
    log = ui_registry.callbacks["log"]

    win = tk.Toplevel(root)
    win.title("Add Custom Language")
    win.geometry("360x200")
    win.configure(bg=state.THEME["bg"])
    win.resizable(False, False)

    tk.Label(win, text="Language Name  (e.g. Burmese)", bg=state.THEME["bg"], fg=state.THEME["fg2"],
             font=get_ui_font(9)).pack(pady=(18, 2))
    name_e = styled_entry(win, width=32)
    name_e.pack()

    tk.Label(win, text="Tesseract Code  (e.g. mya, tha, jpn)", bg=state.THEME["bg"], fg=state.THEME["fg2"],
             font=get_ui_font(9)).pack(pady=(10, 2))
    code_e = styled_entry(win, width=32)
    code_e.pack()

    def confirm():
        name = name_e.get().strip()
        code = code_e.get().strip()
        if not name or not code:
            return
        state.LANGUAGES[name] = code
        lang_combo["values"] = list(state.LANGUAGES.keys())
        save_config()
        log(f" Language added: {name} ({code})", "success")
        win.destroy()

    styled_btn(win, "Add Language", confirm, color=state.THEME["accent"]).pack(pady=14)
