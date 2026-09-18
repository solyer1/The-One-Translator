import pyautogui
import keyboard
import pyperclip
import threading
import time
import sys
import os
import ctypes
import requests
import tkinter as tk
from tkinter import ttk, scrolledtext, colorchooser
from PIL import Image, ImageTk

import src.state as state
import src.ui_registry as ui_registry
from src.utils import hex_to_rgb, interpolate_color, friendly_error, estimate_tokens
from src.config_manager import load_config, save_config, load_sessions, save_sessions
from src.context_manager import (
    get_mode_token_limit, build_context_messages, set_session_summary,
    get_session_summary, session_messages, session_add_message
)
from src.ai_service import translate_text, chat_with_ai
from src.ocr_service import preprocess, smart_ocr
from src.widgets import (
    get_ui_font, get_log_font, _pick_unicode_font, lbl, styled_entry, styled_btn,
    RoundedFrame, RoundedButton, AnimatedBackground,
    CollapsibleSection, ModeToggle
)
from src.dialogs import (
    open_provider_manager, open_session_manager, open_prompt_editor,
    open_help_guide, open_context_settings, open_appearance, add_language_dialog
)

# ===================== ROOT WINDOW =====================
root = tk.Tk()
root.title("The One Translator v.4 - By Solyer")
root.geometry("1080x720")
root.configure(bg=state.THEME["bg"])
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
        # Flush style changes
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


# ===================== TTK STYLE =====================
style = ttk.Style()
style.theme_use("clam")
for widget in ("TCombobox",):
    style.configure(widget,
        fieldbackground=state.THEME["input_bg"], background=state.THEME["bg2"],
        foreground=state.THEME["fg"], selectbackground=state.THEME["accent"],
        selectforeground=state.THEME["fg"], borderwidth=0, arrowcolor=state.THEME["fg2"],
    )
    style.map(widget, fieldbackground=[("readonly", state.THEME["input_bg"])])


def refresh_ttk_style():
    for widget in ("TCombobox",):
        style.configure(widget,
            fieldbackground=state.THEME["input_bg"], background=state.THEME["bg2"],
            foreground=state.THEME["fg"], selectbackground=state.THEME["accent"],
            selectforeground=state.THEME["fg"],
        )
        style.map(widget, fieldbackground=[("readonly", state.THEME["input_bg"])])


def _refresh_widget_tree(w, parent_bg=None):
    cls = w.__class__.__name__
    if cls.startswith("T") and cls not in ("Text",):
        for child in w.winfo_children():
            _refresh_widget_tree(child, parent_bg)
        return

    bg = parent_bg or state.THEME["bg"]
    font = get_ui_font()

    try:
        if cls == "Label":
            w.configure(bg=bg, font=font)
        elif cls == "Frame":
            w.configure(bg=bg)
        elif cls in ("Checkbutton", "Radiobutton"):
            w.configure(
                bg=bg, fg=state.THEME["fg"], selectcolor=state.THEME["bg3"],
                activebackground=bg, activeforeground=state.THEME["fg"], font=font
            )
        elif cls == "Button":
            w.configure(font=font)
        elif cls == "Entry":
            w.configure(
                bg=state.THEME["input_bg"], fg=state.THEME["fg"],
                insertbackground=state.THEME["fg"], font=font,
                highlightbackground=state.THEME["bg3"],
                highlightcolor=state.THEME["accent"],
            )
        elif cls == "Scale":
            w.configure(bg=bg, fg=state.THEME["fg"], troughcolor=state.THEME["bg2"])
        elif cls == "Listbox":
            w.configure(
                bg=state.THEME["input_bg"], fg=state.THEME["fg"],
                selectbackground=state.THEME["accent"], font=font
            )
        elif cls == "Text":
            w.configure(
                bg=state.THEME["input_bg"], fg=state.THEME["fg"],
                insertbackground=state.THEME["fg"], font=font
            )
        elif cls == "Spinbox":
            w.configure(
                bg=state.THEME["input_bg"], fg=state.THEME["fg"],
                buttonbackground=state.THEME["bg2"], font=font
            )
        elif cls == "Canvas":
            if w not in (bg_canvas,) and not isinstance(w, (RoundedButton, RoundedFrame)):
                w.configure(bg=bg)
    except Exception:
        pass

    if isinstance(w, RoundedButton):
        try:
            new_outer = w._get_parent_bg(w.master)
            if w.cget("bg") != new_outer:
                super(RoundedButton, w).config(bg=new_outer)
            w._draw()
        except Exception:
            pass

    if isinstance(w, RoundedFrame):
        try:
            inner_bg = w.bg_inner
            w.bg_outer = state.THEME["bg"]
            w.border_color = state.THEME["accent"]
            if not state.THEME.get("card_transparency", False):
                w._inner_frame.configure(bg=inner_bg)
            w.event_generate("<Configure>")
        except Exception:
            pass

    if isinstance(w, CollapsibleSection):
        try:
            w.refresh_colors()
        except Exception:
            pass

    if isinstance(w, ModeToggle):
        try:
            w.refresh_colors()
        except Exception:
            pass

    for child in w.winfo_children():
        _refresh_widget_tree(child, bg if cls == "Frame" else parent_bg)


def refresh_all_widgets():
    """Re-apply theme colors and fonts to major widgets."""
    refresh_ttk_style()
    bg_canvas.configure(bg=state.THEME["bg"])
    root.configure(bg=state.THEME["bg"])

    # Sidebar
    try:
        sidebar_container.bg_inner = state.THEME["bg2"]
        sidebar_container.bg_outer = state.THEME["bg"]
        sidebar_container.border_color = state.THEME["accent"]
        sidebar_container.radius = state.THEME.get("corner_radius", 12)
        if not state.THEME.get("card_transparency", False):
            sidebar_container._inner_frame.configure(bg=state.THEME["bg2"])
        sidebar_container.event_generate("<Configure>")
        for child in sidebar_container.inner.winfo_children():
            _refresh_widget_tree(child, state.THEME["bg2"])
    except Exception:
        pass

    # Content area
    try:
        content.configure(bg=state.THEME["bg"])
    except Exception:
        pass

    # Status strip
    try:
        status_frame.configure(bg=state.THEME["bg"])
        status_dot.configure(fg=state.THEME["green"])
        status_txt.configure(fg=state.THEME["green"])
    except Exception:
        pass

    # Log card
    for card, inner_bg in [
        (log_card, state.THEME["input_bg"]),
    ]:
        if card is None:
            continue
        card.bg_inner = inner_bg
        card.bg_outer = state.THEME["bg"]
        card.border_color = state.THEME["accent"]
        card.radius = state.THEME.get("corner_radius", 12)
        if not state.THEME.get("card_transparency", False):
            card._inner_frame.configure(bg=inner_bg)
        card.event_generate("<Configure>")
        for child in card.inner.winfo_children():
            _refresh_widget_tree(child, inner_bg)

    # Log box fonts
    uf = _pick_unicode_font(state.THEME.get("log_font_size", 10))
    log_box.configure(font=uf, bg=state.THEME["input_bg"], fg=state.THEME["fg"])
    log_box.tag_configure("info", foreground=state.THEME["fg2"])
    log_box.tag_configure("success", foreground=state.THEME["green"])
    log_box.tag_configure("error", foreground=state.THEME["red"])
    log_box.tag_configure("warn", foreground=state.THEME["yellow"])
    log_box.tag_configure("original",   foreground=state.THEME["blue"],  font=uf)
    log_box.tag_configure("translated", foreground=state.THEME["green"], font=uf)
    log_box.tag_configure("divider", foreground="#333355")

    for child in status_frame.winfo_children():
        _refresh_widget_tree(child, state.THEME["bg"])

    for child in content.winfo_children():
        _refresh_widget_tree(child, state.THEME["bg"])

    # Mode toggle
    try:
        mode_toggle.refresh_colors()
    except Exception:
        pass

    # Collapsible sections
    for sec in (provider_section, translate_section, prompt_section, chat_section):
        try:
            sec.refresh_colors()
            for child in sec.inner.winfo_children():
                _refresh_widget_tree(child, state.THEME["bg2"])
        except Exception:
            pass

    root.after(50, lambda: header_canvas.event_generate("<Configure>"))
    root.after(100, bg_canvas._render_bg)


# ===================== ANIMATED BG =====================
bg_canvas = AnimatedBackground(root, bg=state.THEME["bg"])
bg_canvas.place(x=0, y=0, relwidth=1, relheight=1)


# ===================== MAIN SCROLL CONTAINER (kept for compatibility) =====================
main_frame = tk.Frame(root, bg=state.THEME["bg"])
main_frame.place(relx=0.0, rely=0.0, relwidth=0.0, relheight=0.0)


# ===================== HEADER / CUSTOM TITLEBAR =====================
def make_gradient_header():
    hf = tk.Canvas(root, height=52, highlightthickness=0, bg=state.THEME["bg"])
    hf.place(relx=0.0, rely=0.0, relwidth=1.0, height=52)

    def draw_header(e=None):
        hf.delete("all")
        w = hf.winfo_width()
        if w < 2:
            return
        c1 = state.THEME["accent"]
        c2 = state.THEME.get("accent_color2", state.THEME["accent"]) if state.THEME.get("accent_fade") else state.THEME["accent"]
        step = max(1, w // 80)
        for i in range(0, w, step):
            t = i / max(w - 1, 1)
            col = interpolate_color(c1, c2, t)
            hf.create_rectangle(i, 0, i + step + 1, 52, fill=col, outline="")
        hf.create_rectangle(0, 0, w - 108, 52, fill="", outline="", tags="drag_zone")
        ff = state.THEME.get("font_family", "Segoe UI")
        hf.create_text(20, 26, text="The One Translator", anchor="w", tags="drag_zone",
                       fill="white", font=(ff, 15, "bold"))
        hf.create_text(188, 30, text="     version 4 By Solyer", anchor="w", tags="drag_zone",
                       fill="#ffffff", font=(ff, 10))

        if state.THEME.get("titlebar_hidden", True):
            hf.create_rectangle(w-100, 10, w-72, 42, fill="#1f2937", outline="", tags="btn_min")
            hf.create_text(w-86, 26, text="-", fill="white", font=(ff, 11), tags="btn_min")
            hf.create_rectangle(w-68, 10, w-40, 42, fill="#1f2937", outline="", tags="btn_max")
            hf.create_text(w-54, 26, text="[]", fill="white", font=(ff, 10), tags="btn_max")
            hf.create_rectangle(w-36, 10, w-8, 42, fill="#b91c1c", outline="", tags="btn_close")
            hf.create_text(w-22, 26, text="X", fill="white", font=(ff, 11, "bold"), tags="btn_close")
        else:
            hf.create_text(w - 16, 26, text="ESC to quit", anchor="e",
                           fill="#c4b5fd", font=(ff, 9))

    def on_min(_e):
        _stop_drag()
        try:
            if root.overrideredirect():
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
                SW_RESTORE   = 9
                import ctypes.wintypes
                placement = ctypes.create_string_buffer(44)
                ctypes.windll.user32.GetWindowPlacement(hwnd, placement)
                show_cmd = int.from_bytes(placement.raw[8:12], "little")
                SW_SHOWMAXIMIZED = 3
                if show_cmd == SW_SHOWMAXIMIZED:
                    ctypes.windll.user32.ShowWindow(hwnd, SW_RESTORE)
                else:
                    ctypes.windll.user32.ShowWindow(hwnd, SW_SHOWMAXIMIZED)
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


# ===================== SIDEBAR + CONTENT LAYOUT =====================
SIDEBAR_WIDTH = 280
HEADER_HEIGHT = 52

# --- Sidebar container ---
sidebar_container = RoundedFrame(root, radius=state.THEME.get("corner_radius", 12),
                                 bg_outer=state.THEME["bg"], bg_inner=state.THEME["bg2"],
                                 border_color=state.THEME["accent"], border_width=1)
# No divider needed with floating layout

# --- Content container ---
content = tk.Canvas(root, bg=state.THEME["bg"], highlightthickness=0)

def _reposition_sidebar():
    """Place sidebar and content based on the current sidebar_position theme setting."""
    pos = state.THEME.get("sidebar_position", "left")
    # Forget all first
    sidebar_container.place_forget()
    content.place_forget()

    GAP = 16
    if pos == "right":
        content.place(x=GAP, y=HEADER_HEIGHT + GAP,
                      relwidth=1.0, width=-SIDEBAR_WIDTH - GAP * 3,
                      relheight=1.0, height=-(HEADER_HEIGHT + GAP * 2))
        sidebar_container.place(relx=1.0, x=-SIDEBAR_WIDTH - GAP, y=HEADER_HEIGHT + GAP,
                                width=SIDEBAR_WIDTH, relheight=1.0, height=-(HEADER_HEIGHT + GAP * 2))
    else:
        sidebar_container.place(x=GAP, y=HEADER_HEIGHT + GAP,
                                width=SIDEBAR_WIDTH, relheight=1.0, height=-(HEADER_HEIGHT + GAP * 2))
        content.place(x=SIDEBAR_WIDTH + GAP * 2, y=HEADER_HEIGHT + GAP,
                      relwidth=1.0, width=-SIDEBAR_WIDTH - GAP * 3,
                      relheight=1.0, height=-(HEADER_HEIGHT + GAP * 2))

_reposition_sidebar()


# ===================== SIDEBAR CONTENTS =====================
# Mode variable
mode_var = tk.StringVar(value=state.APP_MODE)

# --- Mode Toggle ---
def _on_mode_toggle(value):
    _apply_mode(value)
    _update_session_manager_mode()

mode_toggle = ModeToggle(
    sidebar_container.inner,
    modes=[("🔤  Translate", "translate"), ("💬  Chat", "chat")],
    active=0 if state.APP_MODE == "translate" else 1,
    command=_on_mode_toggle,
)
mode_toggle.pack(fill="x", padx=8, pady=(10, 6))


# ===================== PROVIDER SECTION =====================
provider_section = CollapsibleSection(sidebar_container.inner, title="AI Provider", expanded=True)
provider_section.pack(fill="x", padx=4, pady=(0, 4))
pf = provider_section.inner

tk.Label(pf, text="Provider", bg=state.THEME["bg2"], fg=state.THEME["fg2"],
         font=get_ui_font(8)).pack(anchor="w")
provider_var = tk.StringVar(value="Mistral")
provider_combo = ttk.Combobox(pf, textvariable=provider_var,
    values=list(state.PROVIDERS.keys()), state="readonly", width=28)
provider_combo.pack(fill="x", pady=(2, 6))

tk.Label(pf, text="Model", bg=state.THEME["bg2"], fg=state.THEME["fg2"],
         font=get_ui_font(8)).pack(anchor="w")
model_var = tk.StringVar()
model_combo = ttk.Combobox(pf, textvariable=model_var, width=28, state="readonly")
model_combo.pack(fill="x", pady=(2, 6))

tk.Label(pf, text="API Key", bg=state.THEME["bg2"], fg=state.THEME["fg2"],
         font=get_ui_font(8)).pack(anchor="w")
api_key_row = tk.Frame(pf, bg=state.THEME["bg2"])
api_key_row.pack(fill="x", pady=(2, 6))
api_key_entry = styled_entry(api_key_row, show="*", width=20)
api_key_entry.pack(side="left", fill="x", expand=True)

show_key_var = tk.BooleanVar(value=False)
def toggle_key_vis():
    api_key_entry.config(show="" if show_key_var.get() else "*")
tk.Checkbutton(api_key_row, text="👁", variable=show_key_var, command=toggle_key_vis,
    bg=state.THEME["bg2"], fg=state.THEME["fg2"], activebackground=state.THEME["bg2"],
    activeforeground=state.THEME["fg"], selectcolor=state.THEME["bg2"], font=get_ui_font(9),
    cursor="hand2", borderwidth=0).pack(side="left", padx=(4, 0))

prov_btn_row = tk.Frame(pf, bg=state.THEME["bg2"])
prov_btn_row.pack(fill="x", pady=(0, 2))

def save_provider_key():
    pname = provider_var.get()
    state.PROVIDERS[pname]["api_key"] = api_key_entry.get().strip()
    state.PROVIDERS[pname]["selected_model"] = model_var.get()
    save_config()
    log(f" Saved {pname}  {model_var.get()}", "success")

styled_btn(prov_btn_row, "💾 Save", save_provider_key, color="#0d7377", size=9).pack(
    side="left", padx=(0, 4))
styled_btn(prov_btn_row, "⚙ Providers", lambda: open_provider_manager(),
           color=state.THEME["bg3"], size=9).pack(side="left")

def on_provider_change(event=None):
    pname = provider_var.get()
    info = state.PROVIDERS[pname]
    model_combo["values"] = info["models"]
    model_var.set(info.get("selected_model", info["default_model"]))
    api_key_entry.delete(0, tk.END)
    api_key_entry.insert(0, info.get("api_key", ""))

provider_combo.bind("<<ComboboxSelected>>", on_provider_change)


# ===================== TRANSLATE SETTINGS SECTION =====================
translate_section = CollapsibleSection(sidebar_container.inner, title="Translation", expanded=True)
translate_section.pack(fill="x", padx=4, pady=(0, 4))
tf = translate_section.inner

tk.Label(tf, text="Target Language", bg=state.THEME["bg2"], fg=state.THEME["fg2"],
         font=get_ui_font(8)).pack(anchor="w")
lang_var = tk.StringVar(value=state.THEME.get("last_language", "English"))
lang_combo = ttk.Combobox(tf, textvariable=lang_var,
    values=list(state.LANGUAGES.keys()), state="readonly", width=28)
lang_combo.pack(fill="x", pady=(2, 6))

def _on_lang_change(event=None):
    state.THEME["last_language"] = lang_var.get()
    save_config()
lang_combo.bind("<<ComboboxSelected>>", _on_lang_change)

# Hotkeys
hk_frame = tk.Frame(tf, bg=state.THEME["bg2"])
hk_frame.pack(fill="x", pady=(0, 6))

tk.Label(hk_frame, text="Translate Key", bg=state.THEME["bg2"], fg=state.THEME["fg2"],
         font=get_ui_font(8)).pack(anchor="w")
translate_btn = styled_btn(hk_frame, "CTRL+SHIFT+S", lambda: change_translate_key(),
                           color=state.THEME["bg3"], size=9)
translate_btn.pack(fill="x", pady=(2, 4))

tk.Label(hk_frame, text="Mark Key", bg=state.THEME["bg2"], fg=state.THEME["fg2"],
         font=get_ui_font(8)).pack(anchor="w")
mark_btn = styled_btn(hk_frame, "O", lambda: change_mark_key(),
                      color=state.THEME["bg3"], size=9)
mark_btn.pack(fill="x", pady=(2, 4))

styled_btn(tf, "+ Add Language", lambda: add_language_dialog(), color="#0369a1", size=9).pack(
    anchor="w", pady=(0, 2))


# ===================== PROMPT SECTION =====================
prompt_section = CollapsibleSection(sidebar_container.inner, title="Prompt Mode", expanded=True)
prompt_section.pack(fill="x", padx=4, pady=(0, 4))
pmf = prompt_section.inner

use_prompt_var = tk.BooleanVar(value=state.use_custom_prompt)

def make_radio(parent, text, var, value, bg=None):
    return tk.Radiobutton(parent, text=text, variable=var, value=value,
                          bg=bg or state.THEME["bg2"], fg=state.THEME["fg"],
                          activebackground=state.THEME["bg2"], activeforeground=state.THEME["fg"],
                          selectcolor=state.THEME["bg3"], font=get_ui_font(9), cursor="hand2")

radio_row = tk.Frame(pmf, bg=state.THEME["bg2"])
radio_row.pack(fill="x", pady=(0, 4))
rb_default = make_radio(radio_row, "Default", use_prompt_var, False)
rb_default.pack(side="left")
rb_custom = make_radio(radio_row, "Custom", use_prompt_var, True)
rb_custom.pack(side="left", padx=(8, 0))

tk.Label(pmf, text="Prompt", bg=state.THEME["bg2"], fg=state.THEME["fg2"],
         font=get_ui_font(8)).pack(anchor="w")

prompt_sel_var = tk.StringVar(value=state.selected_prompt_name)
prompt_combo = ttk.Combobox(pmf, textvariable=prompt_sel_var,
    values=list(state.CUSTOM_PROMPTS.keys()), state="readonly", width=28)
prompt_combo.pack(fill="x", pady=(2, 6))

styled_btn(pmf, "✏ Edit Prompts", lambda: open_prompt_editor(), color=state.THEME["bg3"],
           size=9).pack(anchor="w")

# Prompt preview
preview_label = tk.Label(pmf, text="", bg=state.THEME["bg2"], fg=state.THEME["fg2"],
                          font=get_ui_font(8), wraplength=240, justify="left")
preview_label.pack(fill="x", pady=(4, 0))

def on_prompt_select(event=None):
    state.selected_prompt_name = prompt_sel_var.get()
    state.use_custom_prompt = use_prompt_var.get()
    save_config()

prompt_combo.bind("<<ComboboxSelected>>", on_prompt_select)
use_prompt_var.trace("w", lambda *a: on_prompt_select())

def update_prompt_preview(*args):
    name = prompt_sel_var.get()
    if name in state.CUSTOM_PROMPTS:
        preview = state.CUSTOM_PROMPTS[name][:80].replace("\n", " ")
        if len(state.CUSTOM_PROMPTS[name]) > 80:
            preview += "..."
        preview_label.config(text=f" {preview}")
prompt_combo.bind("<<ComboboxSelected>>", lambda e: (on_prompt_select(e), update_prompt_preview()))
root.after(200, update_prompt_preview)


# ===================== CHAT SETTINGS SECTION =====================
chat_section = CollapsibleSection(sidebar_container.inner, title="Chat Settings", expanded=True)
# Initially hidden — shown in chat mode
cf = chat_section.inner

chat_session_lbl = tk.Label(cf, text=f"Session: {state.CURRENT_SESSION}",
                             bg=state.THEME["bg2"], fg=state.THEME["accent"],
                             font=get_ui_font(9, True))
chat_session_lbl.pack(anchor="w", pady=(0, 4))

styled_btn(cf, "🗂 Sessions", lambda: open_session_manager(),
           color=state.THEME["accent"], size=9).pack(fill="x", pady=(0, 6))

tk.Label(cf, text="Session Memory", bg=state.THEME["bg2"], fg=state.THEME["fg2"],
         font=get_ui_font(8)).pack(anchor="w")
chat_summary_entry = tk.Entry(cf, bg=state.THEME["input_bg"], fg=state.THEME["fg"],
                               insertbackground=state.THEME["fg"], relief="flat",
                               font=get_ui_font(9),
                               highlightthickness=1, highlightbackground=state.THEME["bg3"])
chat_summary_entry.pack(fill="x", pady=(2, 4))

def _save_chat_summary():
    summary = chat_summary_entry.get().strip()
    set_session_summary(summary)
    save_config()
    log(f" Session memory saved: {summary[:60]}{'...' if len(summary)>60 else ''}", "success")

styled_btn(cf, "💾 Save Memory", _save_chat_summary,
           color=state.THEME["accent"], size=8).pack(anchor="w", pady=(0, 4))

chat_ctx_lbl = tk.Label(cf, text="", bg=state.THEME["bg2"], fg=state.THEME["fg2"],
                          font=get_ui_font(8))
chat_ctx_lbl.pack(anchor="w")

def _update_chat_ctx_badge():
    limit = get_mode_token_limit("chat")
    chat_ctx_lbl.config(text=f"Context: {limit} tokens")
root.after(300, _update_chat_ctx_badge)

def _load_chat_summary_display():
    chat_summary_entry.delete(0, tk.END)
    chat_summary_entry.insert(0, get_session_summary())


# ===================== SIDEBAR SEPARATOR =====================
tk.Frame(sidebar_container.inner, bg=state.THEME["bg3"], height=1).pack(
    fill="x", padx=8, pady=(4, 4))


# ===================== QUICK ACTIONS (bottom of sidebar) =====================
actions_frame = tk.Frame(sidebar_container.inner, bg=state.THEME["bg2"])
actions_frame.pack(fill="x", padx=8, pady=(0, 4), side="bottom")

styled_btn(actions_frame, "🎨 Appearance", lambda: open_appearance(),
           color=state.THEME["bg3"], size=9).pack(fill="x", pady=(0, 3))
styled_btn(actions_frame, "📖 Guide", lambda: open_help_guide(),
           color=state.THEME["green"], fg_col=state.THEME["bg"], size=9).pack(fill="x", pady=(0, 3))
styled_btn(actions_frame, "⚙ Context Settings", lambda: open_context_settings(),
           color=state.THEME["bg3"], size=9).pack(fill="x", pady=(0, 3))

def _toggle_sidebar_position():
    current = state.THEME.get("sidebar_position", "left")
    state.THEME["sidebar_position"] = "right" if current == "left" else "left"
    save_config()
    _reposition_sidebar()
    root.after(100, bg_canvas._render_bg)

styled_btn(actions_frame, "⇄ Swap Sidebar", _toggle_sidebar_position,
           color=state.THEME["bg3"], size=9).pack(fill="x", pady=(0, 3))


# ===================== CONTENT AREA =====================
# Log card fills most of the content area
log_card = RoundedFrame(content, radius=state.THEME.get("corner_radius", 12),
                         bg_outer=state.THEME["bg"], bg_inner=state.THEME["input_bg"],
                         border_color=state.THEME["accent"], border_width=1)
log_card.pack(fill="both", expand=True, padx=8, pady=(8, 4))

log_box = scrolledtext.ScrolledText(
    log_card.inner, font=get_log_font(),
    bg=state.THEME["input_bg"], fg=state.THEME["fg"], insertbackground=state.THEME["fg"],
    relief="flat", padx=14, pady=10, wrap=tk.WORD,
)
log_box.pack(fill="both", expand=True)
log_box.tag_configure("info",       foreground=state.THEME["fg2"])
log_box.tag_configure("success",    foreground=state.THEME["green"])
log_box.tag_configure("error",      foreground=state.THEME["red"])
log_box.tag_configure("warn",       foreground=state.THEME["yellow"])
log_box.tag_configure("original",   foreground=state.THEME["blue"])
log_box.tag_configure("translated", foreground=state.THEME["green"])
log_box.tag_configure("divider",    foreground="#333355")

def _apply_unicode_font_to_log():
    uf = _pick_unicode_font(state.THEME.get("log_font_size", 10))
    log_box.tag_configure("original",   foreground=state.THEME["blue"],  font=uf)
    log_box.tag_configure("translated", foreground=state.THEME["green"], font=uf)
    log_box.configure(font=uf)
root.after(200, _apply_unicode_font_to_log)


def log(msg, tag="info"):
    log_box.insert(tk.END, msg + "\n", tag)
    log_box.see(tk.END)


def set_status(text, color):
    status_dot.config(fg=color)
    status_txt.config(text=" " + text, fg=color)


def copy_last():
    if state.last_translation:
        pyperclip.copy(state.last_translation)
        log(" Copied to clipboard.", "success")
    else:
        log("⚠️ Nothing to copy yet — translate something first, then click Copy.", "warn")


# ===================== CHAT INPUT PANEL (content area, below log) =====================
chat_panel = tk.Frame(content, bg=state.THEME["bg"])

chat_input_frame = tk.Frame(chat_panel, bg=state.THEME["bg"])
chat_input_frame.pack(fill="x", padx=8, pady=(0, 2))

chat_entry = tk.Text(chat_input_frame, height=3, font=get_ui_font(10),
                     bg=state.THEME["input_bg"], fg=state.THEME["fg"], insertbackground=state.THEME["fg"],
                     relief="flat", padx=10, pady=6, wrap=tk.WORD,
                     highlightthickness=1, highlightbackground=state.THEME["accent"])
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
    root.after(0, set_status, "THINKING...", state.THEME["yellow"])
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
            root.after(0, set_status, "READY", state.THEME["green"])
            root.after(0, lambda: chat_send_btn.config(state="normal"))

    threading.Thread(target=_do, daemon=True).start()

send_btn_frame = tk.Frame(chat_input_frame, bg=state.THEME["bg"])
send_btn_frame.pack(side="right", fill="y")

chat_send_btn = styled_btn(
    send_btn_frame,
    text="Send ▶",
    cmd=_send_chat,
    color=state.THEME["accent"],
    fg_col="white",
    size=10,
)
chat_send_btn.pack(fill="both", expand=True)

chat_send_btn.bind("<Enter>", lambda e: chat_send_btn.config(bg=state.THEME["accent2"]))
chat_send_btn.bind("<Leave>", lambda e: chat_send_btn.config(bg=state.THEME["accent"]))

chat_entry.bind("<Return>", lambda e: (_send_chat(), "break") if not (e.state & 0x1) else None)
chat_entry.bind("<Shift-Return>", lambda e: None)  # allow newline

tk.Label(chat_panel, text="Enter to send  •  Shift+Enter for newline",
         bg=state.THEME["bg"], fg=state.THEME["fg2"], font=get_ui_font(8)).pack(
    anchor="w", padx=10)


# ===================== STATUS STRIP (bottom of content) =====================
status_frame = tk.Frame(content, bg=state.THEME["bg"])
status_frame.pack(fill="x", padx=8, pady=(0, 6), side="bottom")

status_dot = tk.Label(status_frame, text="●", bg=state.THEME["bg"], fg=state.THEME["green"],
                       font=get_ui_font(11))
status_dot.pack(side="left")
status_txt = tk.Label(status_frame, text=" READY", bg=state.THEME["bg"], fg=state.THEME["green"],
                       font=get_ui_font(9))
status_txt.pack(side="left")

styled_btn(status_frame, " Copy Last", lambda: copy_last(), color=state.THEME["bg2"], size=9
           ).pack(side="right")
styled_btn(status_frame, " Clear", lambda: log_box.delete("1.0", tk.END), color=state.THEME["bg2"], size=9
           ).pack(side="right", padx=(0, 6))

help_btn = styled_btn(
    status_frame, " Guide ", lambda: open_help_guide(),
    color=state.THEME["green"], fg_col=state.THEME["bg"], size=9,
)
help_btn.pack(side="left", padx=(10, 0))


# ===================== MODE SWITCH LOGIC =====================
def _update_session_manager_mode():
    from src.dialogs import _session_win
    try:
        if _session_win is not None and _session_win.winfo_exists():
            def _walk(w):
                for child in w.winfo_children():
                    if child.__class__.__name__ == "Label":
                        try:
                            if child.cget("text").startswith("Mode:"):
                                child.config(text=f"Mode: {state.APP_MODE.upper()}")
                        except Exception:
                            pass
                    _walk(child)
            _walk(_session_win)
    except Exception:
        pass


def _apply_mode(new_mode=None):
    if new_mode:
        state.APP_MODE = new_mode
        mode_var.set(new_mode)
    else:
        state.APP_MODE = mode_var.get()

    is_chat = (state.APP_MODE == "chat")

    # Update mode toggle visual
    mode_toggle.set_active(1 if is_chat else 0)

    # Show/hide sidebar sections
    if is_chat:
        translate_section.pack_forget()
        prompt_section.pack_forget()
        chat_section.pack(fill="x", padx=4, pady=(0, 4), after=provider_section)
    else:
        chat_section.pack_forget()
        translate_section.pack(fill="x", padx=4, pady=(0, 4), after=provider_section)
        prompt_section.pack(fill="x", padx=4, pady=(0, 4), after=translate_section)

    # Show/hide chat input in content area
    if is_chat:
        chat_panel.pack(fill="x", pady=(0, 4), before=status_frame)
        chat_session_lbl.config(text=f"Session: {state.CURRENT_SESSION}")
        _load_chat_summary_display()
        _update_chat_ctx_badge()
        chat_entry.focus_set()
        log(f"── Chat mode  ·  Session: {state.CURRENT_SESSION} ──", "divider")
    else:
        chat_panel.pack_forget()
        log("── Translate mode active ──", "divider")

    _update_session_manager_mode()


# ===================== OVERLAY =====================
def show_overlay(text, x, y):
    win = tk.Toplevel(root)
    win.overrideredirect(True)
    win.attributes("-topmost", True)
    win.configure(bg=state.THEME["accent"])

    inner = tk.Frame(win, bg=state.THEME["bg2"], padx=14, pady=10)
    inner.pack(padx=1, pady=1)

    tk.Label(inner, text=text, fg=state.THEME["green"], bg=state.THEME["bg2"],
             wraplength=480, font=get_ui_font(11), justify="left").pack(anchor="w")

    lifetime = int(state.THEME.get("ocr_overlay_lifetime", 8))
    show_btns = state.THEME.get("ocr_show_copy_close", True)

    if lifetime > 0 or show_btns:
        row = tk.Frame(inner, bg=state.THEME["bg2"])
        row.pack(fill="x", pady=(8, 0))

        if show_btns:
            def copy_close():
                pyperclip.copy(text)
                win.destroy()
            styled_btn(row, "Copy & Close", copy_close, color=state.THEME["accent"]).pack(side="left")
            styled_btn(row, "Keep Open", win.destroy, color=state.THEME["bg3"]).pack(side="left", padx=(6, 0))

        if lifetime > 0:
            countdown_lbl = tk.Label(row, text=f"  ⏱ {lifetime}s", bg=state.THEME["bg2"],
                                      fg=state.THEME["fg2"], font=get_ui_font(8))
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
    rect = canvas.create_rectangle(x1, y1, x1, y1, outline=state.THEME["accent"], width=3, dash=(6, 3))
    info = canvas.create_text(x1, y1 - 16, text="", fill=state.THEME["accent"],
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
    while not keyboard.is_pressed(state.mark_key):
        time.sleep(0.01)
    while keyboard.is_pressed(state.mark_key):
        time.sleep(0.01)


def translate_area():
    if state.is_running:
        return
    state.is_running = True
    root.after(0, set_status, "WORKING...", state.THEME["yellow"])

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
            log("⚠️ Selected area is too small — drag a box around the text you want.", "error")
            return

        pmode = "Custom: " + state.selected_prompt_name if state.use_custom_prompt else "Default"
        log(f"Captured {w}x{h}px - running OCR... [{pmode}]", "info")
        img = pyautogui.screenshot(region=(left, top_y, w, h))
        img = preprocess(img)
        text = smart_ocr(img)

        if not text:
            log("⚠️ No text found in that area. Try selecting a bigger region.", "error")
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
        state.last_translation = translated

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
        state.is_running = False
        root.after(0, set_status, "READY", state.THEME["green"])


# ===================== HOTKEYS =====================
def apply_hotkeys():
    for hid in [state.translate_hotkey_id, state.esc_hotkey_id]:
        try:
            if hid: keyboard.remove_hotkey(hid)
        except Exception:
            pass
    state.translate_hotkey_id = keyboard.add_hotkey(
        state.translate_hotkey,
        lambda: threading.Thread(target=translate_area, daemon=True).start(),
    )
    state.esc_hotkey_id = keyboard.add_hotkey("esc", lambda: root.destroy())
    log(f"Hotkeys: [{state.translate_hotkey.upper()}] translate | [ESC] quit", "success")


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
        state.translate_hotkey = hk
        translate_btn.config(text=hk.upper())
        apply_hotkeys()
        save_config()
        log(f"Translate key -> {hk.upper()}", "success")
    capture_hotkey(set_key)


def change_mark_key():
    def set_key(hk):
        state.mark_key = hk
        mark_btn.config(text=hk.upper())
        save_config()
        log(f"Mark key -> {hk.upper()}", "success")
    capture_hotkey(set_key)


# ===================== POPULATE REGISTRY =====================
# These are the same keys that dialogs.py expects.
# prov_card, ctrl_card, prompt_card are set to None since they no longer exist as
# separate RoundedFrame cards — their functionality is now in sidebar sections.
ui_registry.widgets["root"] = root
ui_registry.widgets["provider_combo"] = provider_combo
ui_registry.widgets["model_combo"] = model_combo
ui_registry.widgets["api_key_entry"] = api_key_entry
ui_registry.widgets["provider_var"] = provider_var
ui_registry.widgets["model_var"] = model_var
ui_registry.widgets["lang_combo"] = lang_combo
ui_registry.widgets["prompt_combo"] = prompt_combo
ui_registry.widgets["bg_canvas"] = bg_canvas
ui_registry.widgets["header_canvas"] = header_canvas
ui_registry.widgets["main_frame"] = main_frame
ui_registry.widgets["content"] = content
ui_registry.widgets["sidebar_container"] = sidebar_container
ui_registry.widgets["status_frame"] = status_frame
ui_registry.widgets["status_dot"] = status_dot
ui_registry.widgets["status_txt"] = status_txt
ui_registry.widgets["log_box"] = log_box
ui_registry.widgets["log_card"] = log_card
ui_registry.widgets["prov_card"] = None      # no longer a separate card
ui_registry.widgets["ctrl_card"] = None      # no longer a separate card
ui_registry.widgets["prompt_card"] = None    # no longer a separate card
ui_registry.widgets["chat_session_lbl"] = chat_session_lbl
ui_registry.widgets["chat_summary_entry"] = chat_summary_entry
ui_registry.widgets["mode_var"] = mode_var
ui_registry.widgets["translate_btn"] = translate_btn
ui_registry.widgets["mark_btn"] = mark_btn

ui_registry.callbacks["log"] = log
ui_registry.callbacks["set_status"] = set_status
ui_registry.callbacks["on_provider_change"] = on_provider_change
ui_registry.callbacks["_apply_mode"] = _apply_mode
ui_registry.callbacks["_update_session_manager_mode"] = _update_session_manager_mode
ui_registry.callbacks["_load_chat_summary_display"] = _load_chat_summary_display
ui_registry.callbacks["_update_chat_ctx_badge"] = _update_chat_ctx_badge
ui_registry.callbacks["refresh_all_widgets"] = refresh_all_widgets
ui_registry.callbacks["apply_titlebar_mode"] = apply_titlebar_mode
ui_registry.callbacks["apply_hotkeys"] = apply_hotkeys
ui_registry.callbacks["change_translate_key"] = change_translate_key
ui_registry.callbacks["change_mark_key"] = change_mark_key


# ===================== APPLICATION BOOTSTRAPPER =====================
def start_app():
    # Load persistence settings early
    load_config()
    load_sessions()

    # Re-apply titlebar setting after config load
    apply_titlebar_mode(state.THEME.get("titlebar_hidden", True))

    # Re-apply sidebar position after config load
    _reposition_sidebar()

    # Initialize widgets with loaded provider keys/configs
    on_provider_change()
    translate_btn.config(text=state.translate_hotkey.upper())
    mark_btn.config(text=state.mark_key.upper())
    apply_hotkeys()

    if not state.THEME.get("fx_overlay_enabled", True):
        bg_canvas.running = False
        bg_canvas.place_forget()
    else:
        root.after(200, bg_canvas._render_bg)

    _apply_mode()

    # Welcome messages
    log("The One Translator Version 4 ready.", "success")
    log("Select your AI provider, enter your API key, then press your translate hotkey.", "info")
    log("Use the Mode toggle on the sidebar to switch between Translate and Chat.", "info")
    log("Sessions are saved automatically — create, rename, or delete them anytime.", "info")
    log("Click 'Appearance' in the sidebar to customize colors, background, fonts, and more.", "info")

    root.mainloop()
