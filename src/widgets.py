import math
import random
import os
import tkinter as tk
from tkinter import ttk
from PIL import Image, ImageDraw, ImageTk, ImageEnhance, ImageOps, ImageFilter
import src.state as state
import src.ui_registry as ui_registry
from src.utils import hex_to_rgb, interpolate_color, make_gradient_color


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
    fam = state.THEME.get("font_family", "Segoe UI")
    sz = size or state.THEME.get("font_size", 10)
    return (fam, sz, "bold" if bold else "normal")


def get_log_font():
    fam = state.THEME.get("log_font_family", "Cascadia Code")
    sz = state.THEME.get("log_font_size", 10)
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


# ===================== BUILDERS =====================
def lbl(parent, text, size=None, bold=False, color=None, bg=None, **kw):
    return tk.Label(parent, text=text, bg=bg or state.THEME["bg2"], fg=color or state.THEME["fg"],
                    font=get_ui_font(size, bold), **kw)


def styled_entry(parent, show=None, width=28, **kw):
    return tk.Entry(parent, bg=state.THEME["input_bg"], fg=state.THEME["fg"],
                    insertbackground=state.THEME["fg"], relief="flat",
                    font=get_ui_font(), show=show, width=width,
                    highlightthickness=1, highlightbackground=state.THEME["bg3"],
                    highlightcolor=state.THEME["accent"], **kw)


def styled_btn(parent, text, cmd, color=None, fg_col=None, size=None, radius=None, **kw):
    color = color or state.THEME["accent"]
    # Use theme corner radius if not explicitly given (cap at reasonable size)
    if radius is None:
        radius = min(state.THEME.get("corner_radius", 12), 14)
    fg_col = fg_col or state.THEME["fg"]
    font_tuple = get_ui_font(size, True)

    btn = RoundedButton(parent, text=text, command=cmd,
                        bg_color=color, fg_color=fg_col,
                        hover_color=state.THEME["accent2"],
                        radius=radius, font=font_tuple, **kw)
    return btn


# ===================== ROUNDED FRAME =====================
class RoundedFrame(tk.Canvas):
    """A canvas that draws a rounded rectangle as card background,
    with proper transparency / glassmorphism support."""
    INNER_PAD = 10

    def __init__(self, parent, radius=14, bg_outer=None, bg_inner=None,
                 border_color=None, border_width=1, gradient=False,
                 gradient_color2=None, **kwargs):
        bg_outer = bg_outer or state.THEME["bg"]
        bg_inner = bg_inner or state.THEME["bg2"]
        kwargs.pop("height", None)
        super().__init__(parent, bg=bg_outer, highlightthickness=0, **kwargs)
        self.radius = radius
        self.bg_inner = bg_inner
        self.bg_outer = bg_outer
        self.border_color = border_color or state.THEME["accent"]
        self.border_width = border_width
        self.gradient = gradient
        self.gradient_color2 = gradient_color2 or bg_inner
        self._trans_pil = None
        self._trans_mask = None
        self._fill_photo = None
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

    # ------------------------------------------------------------------
    # Core draw helper
    # ------------------------------------------------------------------
    @staticmethod
    def _make_rounded_mask(w, h, r, scale=2):
        """Return an anti-aliased 'L' mask image for a rounded rectangle."""
        from PIL import ImageDraw as _ID
        mask_big = Image.new("L", (w * scale, h * scale), 0)
        md = _ID.Draw(mask_big)
        md.rounded_rectangle([0, 0, w * scale - 1, h * scale - 1],
                              radius=r * scale, fill=255)
        return mask_big.resize((w, h), Image.LANCZOS)

    # ------------------------------------------------------------------
    # Main redraw
    # ------------------------------------------------------------------
    def _redraw(self, event=None):
        self.delete("all")
        w, h = self.winfo_width(), self.winfo_height()
        if w < 4 or h < 4:
            return
        r = min(self.radius, w // 2, h // 2)
        bw = self.border_width if self.border_width > 0 else 0

        card_transparent = state.THEME.get("card_transparency", False)
        trans_pil = self._trans_pil if card_transparent else None

        if trans_pil is not None:
            try:
                from PIL import ImageDraw as _ID
                # Scale blended image to current canvas size
                if trans_pil.size != (w, h):
                    trans_pil = trans_pil.resize((w, h), Image.LANCZOS)

                # Anti-aliased rounded-rect mask
                mask = self._make_rounded_mask(w, h, r)

                # Composite: blended backdrop inside rounded rect,
                # canvas bg_outer fills corners (matches the background canvas)
                co_rgb = hex_to_rgb(self.bg_outer)
                base = Image.new("RGB", (w, h), co_rgb)
                base.paste(trans_pil.convert("RGB"), (0, 0), mask)

                # --- Glassmorphism highlights ---
                glass = Image.new("RGBA", (w, h), (0, 0, 0, 0))
                gd = _ID.Draw(glass)
                # Top-edge white sheen
                shine_h = max(4, h // 7)
                for yi in range(shine_h):
                    alpha = int(70 * (1.0 - yi / shine_h))
                    gd.line([(r, yi), (w - r, yi)], fill=(255, 255, 255, alpha))
                # Left-edge very subtle lighter strip
                shine_w = max(3, w // 20)
                for xi in range(shine_w):
                    alpha = int(25 * (1.0 - xi / shine_w))
                    gd.line([(xi, r), (xi, h - r)], fill=(255, 255, 255, alpha))

                base_rgba = base.convert("RGBA")
                # Apply glass layer only inside rounded rect
                glass_masked = Image.new("RGBA", (w, h), (0, 0, 0, 0))
                glass_masked.paste(glass, (0, 0), mask.convert("L"))
                base_final = Image.alpha_composite(base_rgba, glass_masked).convert("RGB")

                photo = ImageTk.PhotoImage(base_final)
                if not hasattr(self, '_fill_photo_buf'):
                    self._fill_photo_buf = []
                self._fill_photo_buf.append(photo)
                if len(self._fill_photo_buf) > 3:
                    self._fill_photo_buf.pop(0)
                self._fill_photo = photo  # prevent GC
                self.create_image(0, 0, anchor="nw", image=photo, tags="card_fill")
            except Exception:
                trans_pil = None  # fall through to solid

        if trans_pil is None:
            # ----------------------------------------------------------------
            # Solid / gradient fill mode
            # ----------------------------------------------------------------
            fill_col = self.bg_inner

            if self.gradient and w > 1 and h > 1:
                colors = make_gradient_color(self.bg_inner, self.gradient_color2, min(h, 40))
                step_h = h / len(colors)
                for i, col in enumerate(colors):
                    y0 = int(i * step_h)
                    y1 = int((i + 1) * step_h) + 1
                    self.create_rectangle(r, y0, w - r, y1, fill=col, outline="")
                # Side bars - fill each row slice
                for i, col in enumerate(colors):
                    y0 = int(i * step_h)
                    y1 = int((i + 1) * step_h) + 1
                    self.create_rectangle(0, max(r, y0), r, min(h - r, y1), fill=col, outline="")
                    self.create_rectangle(w - r, max(r, y0), w, min(h - r, y1), fill=col, outline="")
                # Corner arcs
                self.create_arc(0, 0, r*2, r*2, start=90, extent=90, fill=colors[0], outline="")
                self.create_arc(w-r*2, 0, w, r*2, start=0, extent=90, fill=colors[0], outline="")
                self.create_arc(0, h-r*2, r*2, h, start=180, extent=90, fill=colors[-1], outline="")
                self.create_arc(w-r*2, h-r*2, w, h, start=270, extent=90, fill=colors[-1], outline="")
            else:
                self.create_arc(0, 0, r*2, r*2, start=90, extent=90, fill=fill_col, outline="")
                self.create_arc(w-r*2, 0, w, r*2, start=0, extent=90, fill=fill_col, outline="")
                self.create_arc(0, h-r*2, r*2, h, start=180, extent=90, fill=fill_col, outline="")
                self.create_arc(w-r*2, h-r*2, w, h, start=270, extent=90, fill=fill_col, outline="")
                self.create_rectangle(r, 0, w-r, h, fill=fill_col, outline="")
                self.create_rectangle(0, r, w, h-r, fill=fill_col, outline="")

            # Subtle top-edge shine (premium feel even in solid mode)
            try:
                ri2, gi2, bi2 = hex_to_rgb(fill_col)
                shine_h = max(2, h // 12)
                for yi in range(shine_h):
                    t_sh = 1.0 - yi / shine_h
                    rv = min(255, ri2 + int(50 * t_sh))
                    gv = min(255, gi2 + int(50 * t_sh))
                    bv = min(255, bi2 + int(50 * t_sh))
                    shine_col = f"#{rv:02x}{gv:02x}{bv:02x}"
                    self.create_line(r, yi, w - r, yi, fill=shine_col)
                # Top corners shine
                self.create_arc(0, 0, r*2, r*2, start=90, extent=90, fill=fill_col, outline="")
                self.create_arc(w-r*2, 0, w, r*2, start=0, extent=90, fill=fill_col, outline="")
            except Exception:
                pass

        # ----------------------------------------------------------------
        # Border drawn on top of everything
        # ----------------------------------------------------------------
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


# ===================== ROUNDED BUTTON =====================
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
        self._bg = bg_color or state.THEME["accent"]
        self._fg = fg_color or state.THEME["fg"]
        self._hover = hover_color or state.THEME["accent2"]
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
            return state.THEME["bg"]

    def _current_color(self):
        if self._pressed:
            return state.THEME.get("accent2", self._hover)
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


# ===================== COLLAPSIBLE SECTION =====================
class CollapsibleSection(tk.Frame):
    """A sidebar section with a clickable header that toggles content visibility."""
    def __init__(self, parent, title="", expanded=True, accent_stripe=True, **kwargs):
        bg = kwargs.pop("bg", state.THEME["bg2"])
        super().__init__(parent, bg=bg, **kwargs)
        self._expanded = expanded
        self._title = title

        # Header row
        self._header = tk.Frame(self, bg=state.THEME["bg3"], cursor="hand2")
        self._header.pack(fill="x")

        if accent_stripe:
            tk.Frame(self._header, bg=state.THEME["accent"], width=3).pack(
                side="left", fill="y")

        self._arrow = tk.Label(self._header, text="▾" if expanded else "▸",
                               bg=state.THEME["bg3"], fg=state.THEME["fg2"],
                               font=get_ui_font(9), cursor="hand2")
        self._arrow.pack(side="left", padx=(6, 4), pady=5)

        self._title_lbl = tk.Label(self._header, text=title.upper(),
                                   bg=state.THEME["bg3"], fg=state.THEME["fg2"],
                                   font=get_ui_font(8, True), cursor="hand2")
        self._title_lbl.pack(side="left", pady=5)

        # Content area
        self._content = tk.Frame(self, bg=bg)
        if expanded:
            self._content.pack(fill="x", padx=10, pady=(6, 8))

        # Bind click to header elements
        for w in (self._header, self._arrow, self._title_lbl):
            w.bind("<Button-1>", self._toggle)
            w.bind("<Enter>", lambda e, h=self._header:
                   h.configure(bg=state.THEME.get("accent2", "#5a52e0")))
            w.bind("<Leave>", lambda e, h=self._header:
                   h.configure(bg=state.THEME["bg3"]))

    def _toggle(self, event=None):
        self._expanded = not self._expanded
        self._arrow.config(text="▾" if self._expanded else "▸")
        if self._expanded:
            self._content.pack(fill="x", padx=10, pady=(6, 8))
        else:
            self._content.pack_forget()

    @property
    def inner(self):
        return self._content

    def refresh_colors(self):
        """Re-apply theme colors after a theme change."""
        self.configure(bg=state.THEME["bg2"])
        self._header.configure(bg=state.THEME["bg3"])
        self._arrow.configure(bg=state.THEME["bg3"], fg=state.THEME["fg2"])
        self._title_lbl.configure(bg=state.THEME["bg3"], fg=state.THEME["fg2"])
        self._content.configure(bg=state.THEME["bg2"])


# ===================== MODE TOGGLE =====================
class ModeToggle(tk.Frame):
    """A segmented control with two buttons for mode switching."""
    def __init__(self, parent, modes, active=0, command=None, **kwargs):
        bg = kwargs.pop("bg", state.THEME["bg2"])
        super().__init__(parent, bg=bg, **kwargs)
        self._modes = modes   # list of (label, value) tuples
        self._active = active
        self._command = command
        self._buttons = []

        for i, (label, value) in enumerate(modes):
            is_active = (i == active)
            btn = RoundedButton(
                self, text=label,
                command=lambda v=value, idx=i: self._select(idx, v),
                bg_color=state.THEME["accent"] if is_active else state.THEME["bg3"],
                fg_color="white" if is_active else state.THEME["fg2"],
                hover_color=state.THEME["accent2"],
                radius=8, font=get_ui_font(10, True),
                padx=14, pady=8,
            )
            btn.pack(side="left", fill="x", expand=True,
                     padx=(0 if i == 0 else 3, 0))
            self._buttons.append(btn)

    def _select(self, index, value):
        self._active = index
        for i, btn in enumerate(self._buttons):
            btn._bg = state.THEME["accent"] if i == index else state.THEME["bg3"]
            btn._fg = "white" if i == index else state.THEME["fg2"]
            btn._draw()
        if self._command:
            self._command(value)

    def set_active(self, index):
        if 0 <= index < len(self._buttons):
            self._active = index
            for i, btn in enumerate(self._buttons):
                btn._bg = state.THEME["accent"] if i == index else state.THEME["bg3"]
                btn._fg = "white" if i == index else state.THEME["fg2"]
                btn._draw()

    def refresh_colors(self):
        self.configure(bg=state.THEME["bg2"])
        for i, btn in enumerate(self._buttons):
            btn._bg = state.THEME["accent"] if i == self._active else state.THEME["bg3"]
            btn._fg = "white" if i == self._active else state.THEME["fg2"]
            btn._hover = state.THEME["accent2"]
            btn._draw()



# ===================== ANIMATED BACKGROUND =====================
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
        path = state.THEME.get("bg_image_path", "")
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
        if state.THEME.get("bg_image_path"):
            user_img = self._load_user_bg()
            if user_img:
                overlay = Image.new("RGBA", (w, h), (0, 0, 0, 120))
                base = user_img.convert("RGBA")
                base = Image.alpha_composite(base, overlay)
                result = base.convert("RGB")
                self._update_canvas(result)
                return

        preset_name = state.THEME.get("background_preset", "Deep Space")
        preset = state.BACKGROUND_PRESETS.get(preset_name, state.BACKGROUND_PRESETS["Deep Space"])

        if state.THEME.get("custom_bg_enabled"):
            c1, c2 = state.THEME.get("custom_bg_start", "#050510"), state.THEME.get("custom_bg_end", "#0a0a25")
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
            if state.THEME.get("custom_bg_enabled") and not state.THEME.get("custom_bg_gradient", True):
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

        self._update_canvas(img, is_static=True)

    def _update_canvas(self, img, is_static=False):
        if not hasattr(self, '_photo_buf'):
            self._photo_buf = []
        photo = ImageTk.PhotoImage(img)
        self._photo_buf.append(photo)
        if len(self._photo_buf) > 3:
            self._photo_buf.pop(0)
        self._photo = photo
        self.create_image(0, 0, anchor="nw", image=photo, tags="bg")
        self.tag_lower("bg")
        if is_static:
            self._bg_pil = img

    def _px(self, img, x, y):
        iw, ih = img.size
        x = max(0, min(int(x), iw - 1))
        y = max(0, min(int(y), ih - 1))
        r, g, b = img.getpixel((x, y))
        return f"#{r:02x}{g:02x}{b:02x}"

    def _sync_transparent_widgets(self):
        try:
            composite = getattr(self, '_composite_pil', None)
            static = getattr(self, '_bg_pil', None)
            src = composite if composite is not None else static
            if src is None:
                return

            rx = self.winfo_rootx()
            ry = self.winfo_rooty()
            sw, sh = src.size

            card_transparent = state.THEME.get("card_transparency", False)
            card_opacity = float(state.THEME.get("bg_card_opacity", 0.72))

            def get_widget_region(widget):
                try:
                    wx = widget.winfo_rootx() - rx
                    wy = widget.winfo_rooty() - ry
                    ww = widget.winfo_width()
                    wh = widget.winfo_height()
                    return wx, wy, ww, wh
                except Exception:
                    return None

            def sample_color_at(widget):
                try:
                    region = get_widget_region(widget)
                    if region is None:
                        return None
                    wx, wy, ww, wh = region
                    if ww < 2 or wh < 2:
                        return None
                    corners_px = []
                    for cx2, cy2 in [(wx, wy), (wx+ww-1, wy), (wx, wy+wh-1), (wx+ww-1, wy+wh-1)]:
                        x2c = max(0, min(int(cx2), sw - 1))
                        y2c = max(0, min(int(cy2), sh - 1))
                        px = static.getpixel((x2c, y2c)) if static else (15, 15, 26)
                        corners_px.append(px)
                    ar = sum(c[0] for c in corners_px) // 4
                    ag = sum(c[1] for c in corners_px) // 4
                    ab = sum(c[2] for c in corners_px) // 4
                    return f"#{ar:02x}{ag:02x}{ab:02x}"
                except Exception:
                    return None

            def crop_src(widget):
                try:
                    region = get_widget_region(widget)
                    if region is None:
                        return None
                    wx, wy, ww, wh = region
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

            def propagate_color(widget, color):
                COLORABLE = ("Label", "Frame", "Checkbutton", "Radiobutton", "Canvas",
                             "LabelFrame", "Message")
                try:
                    for child in widget.winfo_children():
                        try:
                            cls = child.__class__.__name__
                            if cls in COLORABLE:
                                child.configure(bg=color)
                                propagate_color(child, color)
                        except Exception:
                            pass
                except Exception:
                    pass

            def apply_card_transparency(card, base_inner_hex, custom_opacity=None):
                """Blend background under card and push glass image to card._trans_pil."""
                crop = crop_src(card)
                if crop is None:
                    return
                cr, cg, cb = hex_to_rgb(base_inner_hex)
                overlay = Image.new("RGB", crop.size, (cr, cg, cb))
                actual_opacity = custom_opacity if custom_opacity is not None else max(card_opacity, 0.4)
                blended = Image.blend(crop, overlay, actual_opacity)
                card._trans_pil = blended
                card._redraw()
                # Propagate blended average colour to inner frame tree ONLY if changed
                try:
                    # Using Resampling.BILINEAR on a 1x1 resize computes the average color of the crop
                    avg_img = blended.resize((1, 1), Image.Resampling.BILINEAR)
                    cpx = avg_img.getpixel((0, 0))
                except Exception:
                    cw2, ch2 = blended.size
                    cpx = blended.getpixel((cw2 // 2, ch2 // 2))

                blended_col = "#{:02x}{:02x}{:02x}".format(*cpx[:3])
                if card.bg_inner != blended_col:
                    card.bg_inner = blended_col
                    card._inner_frame.configure(bg=blended_col)
                    propagate_color(card._inner_frame, blended_col)

            def clear_card_transparency(card, base_inner_hex):
                """Switch card back to solid fill."""
                card._trans_pil = None
                card._trans_mask = None
                if card.bg_inner != base_inner_hex:
                    card.bg_inner = base_inner_hex
                    card._inner_frame.configure(bg=base_inner_hex)
                    propagate_color(card._inner_frame, base_inner_hex)
                    card._redraw()

            # ------------------------------------------------------------------
            # Sync container canvases (sidebar and content)
            # ------------------------------------------------------------------
            for cid in ("content",):
                c_widget = ui_registry.widgets.get(cid)
                if c_widget is not None and isinstance(c_widget, tk.Canvas):
                    try:
                        region = get_widget_region(c_widget)
                        if region is not None:
                            wx, wy, ww, wh = region
                            if ww > 2 and wh > 2:
                                c_crop = crop_src(c_widget)
                                if c_crop is not None:
                                    photo = ImageTk.PhotoImage(c_crop)
                                    if not hasattr(c_widget, '_bg_photo_buf'):
                                        c_widget._bg_photo_buf = []
                                    c_widget._bg_photo_buf.append(photo)
                                    if len(c_widget._bg_photo_buf) > 2:
                                        c_widget._bg_photo_buf.pop(0)
                                    c_widget.delete("bg_fill")
                                    c_widget.create_image(0, 0, anchor="nw", image=photo, tags="bg_fill")
                                    c_widget.tag_lower("bg_fill")
                    except Exception:
                        pass

            # ------------------------------------------------------------------
            # Cards
            # ------------------------------------------------------------------
            prov_card   = ui_registry.widgets.get("prov_card")
            ctrl_card   = ui_registry.widgets.get("ctrl_card")
            prompt_card = ui_registry.widgets.get("prompt_card")
            log_card    = ui_registry.widgets.get("log_card")
            log_box     = ui_registry.widgets.get("log_box")
            status_frame = ui_registry.widgets.get("status_frame")

            top_cards_info = []
            sidebar_container = ui_registry.widgets.get("sidebar_container")
            if sidebar_container:
                top_cards_info.append((sidebar_container, state.THEME["bg2"], 0.85))
            if prov_card:   top_cards_info.append((prov_card,   state.THEME["bg2"], None))
            if ctrl_card:   top_cards_info.append((ctrl_card,   state.THEME["bg2"], None))
            if prompt_card: top_cards_info.append((prompt_card, state.THEME["bg2"], None))
            if log_card and state.THEME.get("fx_over_log", False):
                top_cards_info.append((log_card, state.THEME["bg2"], None))

            for card_info in top_cards_info:
                card = card_info[0]
                base_inner = card_info[1]
                custom_op = card_info[2]
                try:
                    # Always sync bg_outer so rounded corners perfectly match background
                    corner_col = sample_color_at(card)
                    if corner_col and card.bg_outer != corner_col:
                        card.bg_outer = corner_col
                        card.configure(bg=corner_col)

                    is_log = (card == log_card)
                    use_trans = card_transparent or (is_log and state.THEME.get("fx_over_log", False))
                    # Sidebar is always transparent glass
                    is_sidebar = (card == sidebar_container)

                    if use_trans or is_sidebar:
                        apply_card_transparency(card, base_inner, custom_op)
                    else:
                        clear_card_transparency(card, base_inner)
                except Exception:
                    pass

            # log_card: solid when fx_over_log is off
            if log_card and not state.THEME.get("fx_over_log", False):
                try:
                    clear_card_transparency(log_card, state.THEME["input_bg"])
                    corner_col = sample_color_at(log_card)
                    if corner_col and log_card.bg_outer != corner_col:
                        log_card.bg_outer = corner_col
                        log_card.configure(bg=corner_col)
                    # Ensure log_card solid fill uses input_bg
                    if log_card.bg_inner != state.THEME["input_bg"]:
                        log_card.bg_inner = state.THEME["input_bg"]
                        log_card._inner_frame.configure(bg=state.THEME["input_bg"])
                        log_card._redraw()
                except Exception:
                    pass

            # log_box tint
            if log_box:
                use_trans = card_transparent or state.THEME.get("fx_over_log", False)
                if use_trans and state.THEME.get("fx_over_log", False):
                    try:
                        crop = crop_src(log_box)
                        if crop:
                            # Use bg2 for the frosted glass effect, exactly like the sidebar!
                            cr, cg, cb = hex_to_rgb(state.THEME["bg2"])
                            overlay = Image.new("RGB", crop.size, (cr, cg, cb))
                            # Blend with a minimum opacity so it never becomes pitch black
                            actual_opacity = max(card_opacity, 0.4) 
                            blended = Image.blend(crop, overlay, actual_opacity)
                            try:
                                avg_img = blended.resize((1, 1), Image.Resampling.BILINEAR)
                                cpx = avg_img.getpixel((0, 0))
                            except Exception:
                                cw2, ch2 = blended.size
                                cpx = blended.getpixel((cw2 // 2, ch2 // 2))
                            # Apply the frosted glass average color to the text widget!
                            log_box.configure(bg="#{:02x}{:02x}{:02x}".format(*cpx[:3]))
                    except Exception:
                        pass
                elif not use_trans:
                    try:
                        if log_box.cget("bg") != state.THEME["input_bg"]:
                            log_box.configure(bg=state.THEME["input_bg"])
                    except Exception:
                        pass

            # status_frame: always match background
            if status_frame:
                try:
                    col = sample_color_at(status_frame)
                    if col:
                        status_frame.configure(bg=col)
                        propagate_color(status_frame, col)
                except Exception:
                    pass

        except Exception:
            pass

    def _get_anim_interval(self):
        speed = state.THEME.get("bg_anim_speed", 1.0)
        base = 50
        return max(16, int(base / max(speed, 0.1)))

    def _build_composite_pil(self):
        bg = getattr(self, '_bg_pil', None)
        if bg is None:
            return
        w, h = bg.size
        if w < 2 or h < 2:
            return

        from PIL import ImageDraw as _ID
        frame = bg.copy()
        draw = _ID.Draw(frame)

        preset_name = state.THEME.get("background_preset", "Deep Space")
        preset = state.BACKGROUND_PRESETS.get(preset_name, state.BACKGROUND_PRESETS["Deep Space"])
        ptype = preset.get("type", "particles")

        if ptype in ("particles", "vaporwave", "grid"):
            for p in self.particles:
                s = max(1, int(p["size"]))
                x, y = int(p["x"]), int(p["y"])
                if 0 <= x <= w and 0 <= y <= h:
                    try:
                        r2, g2, b2 = hex_to_rgb(p["color"])
                        # Draw a filled circle
                        draw.ellipse([x - s, y - s, x + s, y + s],
                                     fill=(r2, g2, b2))
                    except Exception:
                        pass

        elif ptype == "waves":
            wc1 = preset.get("wave_color",  "#1a7fa0")
            wc2_hex = preset.get("wave_color2", "#0d4f6b")
            grid_col_hex = preset.get("wave_color3", "#051520")
            speed = state.THEME.get("bg_anim_speed", 1.0)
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
        speed = state.THEME.get("bg_anim_speed", 1.0)
        self.wave_offset += speed
        self.grid_offset += speed
        self.delete("particle")
        self.delete("wave")
        self.delete("vwave")
        self.delete("grid_anim")

        preset_name = state.THEME.get("background_preset", "Deep Space")
        preset = state.BACKGROUND_PRESETS.get(preset_name, state.BACKGROUND_PRESETS["Deep Space"])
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

        # Every frame: rebuild composite PIL and sync card bg_outer / transparency
        self._build_composite_pil()
        self._trans_tick = getattr(self, '_trans_tick', 0) + 1
        if self._trans_tick >= 3:
            self._trans_tick = 0
            self._sync_transparent_widgets()

        self.after(self._get_anim_interval(), self._animate)

    def _get_particle_count(self, preset):
        return int(state.THEME.get("bg_particle_count", preset.get("particle_count", 40)))

    def _get_particle_opacity(self, preset):
        return float(state.THEME.get("bg_particle_opacity", preset.get("particle_opacity", 0.85)))

    def _animate_particles(self, preset):
        self.delete("particle")
        w, h = self.winfo_width(), self.winfo_height()
        if w < 2 or h < 2:
            return
        max_p = self._get_particle_count(preset)
        base_opacity = self._get_particle_opacity(preset)
        speed = state.THEME.get("bg_anim_speed", 1.0)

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
        self.delete("wave")
        w, h = self.winfo_width(), self.winfo_height()
        if w < 2 or h < 2:
            return

        speed    = state.THEME.get("bg_anim_speed", 1.0)
        t        = self.wave_offset * speed * 0.05
        wc2      = preset.get("wave_color2", "#0d4f6b")
        foam     = preset.get("foam_color",  "#ffffff")
        grid_col = preset.get("wave_color3", "#051520")

        cx_y          = h // 2
        grid_spacing_x = max(60, w // 12)
        grid_spacing_y = max(50, h // 10)

        for gx in range(0, w, grid_spacing_x):
            self.create_line(gx, 0, gx, h, fill=grid_col, width=1, tags="wave")
        for gy in range(0, h, grid_spacing_y):
            self.create_line(0, gy, w, gy, fill=grid_col, width=1, tags="wave")

        # Crosshair
        self.create_line(w // 2, 0, w // 2, h,  fill=wc2, width=1, tags="wave")
        self.create_line(0, cx_y,  w, cx_y,      fill=wc2, width=1, tags="wave")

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
        # Ensure 'bg' tag exists before placing 'wave' above it
        bg_tags = self.find_withtag("bg")
        if bg_tags:
            self.tag_raise("wave", "bg")

    def _animate_vaporwave(self, preset):
        self.delete("vwave")
        w, h = self.winfo_width(), self.winfo_height()
        if w < 2 or h < 2:
            return
        speed  = state.THEME.get("bg_anim_speed", 1.0)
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

        # Sun geometry
        sun_r  = int(min(w, h) * 0.18)
        sun_cx = int(w * 0.90)
        sun_cy = int(horizon * 0.62)

        # Star field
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

        # Pulsing glow rings
        pulse = 0.85 + 0.15 * math.sin(t_offset * 0.08)
        for gi in range(2, 0, -1):
            gr = int(sun_r * (1.30 + gi * 0.12) * pulse)
            stipple = "gray25" if gi > 1 else ""
            self.create_oval(sun_cx - gr, sun_cy - gr, sun_cx + gr, sun_cy + gr,
                             fill="", outline=gc1, width=1, tags="vwave", stipple=stipple)

        def _get_color_cache(key, c_a, c_b, steps):
            cache = getattr(self, '_vw_color_cache', {})
            if key not in cache:
                cache[key] = [interpolate_color(c_a, c_b, i / max(steps - 1, 1))
                               for i in range(steps)]
                self._vw_color_cache = cache
            return cache[key]

        h_colors = _get_color_cache(('h', gc1, gc2, 10), gc1, gc2, 10)
        v_colors = _get_color_cache(('v', gc2, gc1, 21), gc2, gc1, 21)

        # Perspective horizontal lines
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

        # Vertical grid lines
        vp_x = w // 2
        n_v  = 20
        for i in range(n_v + 1):
            bx  = int((i / n_v) * w)
            col = v_colors[i]
            self.create_line(vp_x, horizon, bx, h + 10,
                             fill=col, width=1, tags="vwave")

        # Horizon glow
        glow_pulse = int(4 + 3 * math.sin(t_offset * 0.12))
        self.create_line(0, horizon, w, horizon, fill=gc1, width=glow_pulse,            tags="vwave")
        self.create_line(0, horizon, w, horizon, fill=gc2, width=max(1, glow_pulse // 2), tags="vwave")

        # CRT scanlines
        scanline_alpha = preset.get("scanline_opacity", 0.18)
        if scanline_alpha > 0.05:
            stipple = "gray12" if scanline_alpha < 0.25 else ("gray25" if scanline_alpha < 0.5 else "gray50")
            self.create_rectangle(0, 0, w, h,
                                  fill="#000000", outline="", stipple=stipple, tags="vwave")

        # Neon floating particles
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

        self.tag_lower("vwave")
        bg_tags = self.find_withtag("bg")
        if bg_tags:
            self.tag_raise("vwave", "bg")

    def _animate_grid_glitch(self, preset):
        self.delete("grid_anim")
        w, h = self.winfo_width(), self.winfo_height()
        if w < 2 or h < 2:
            return
        speed = state.THEME.get("bg_anim_speed", 1.0)
        opacity = self._get_particle_opacity(preset)
        ac = preset.get("accent_color", "#ff00ff")
        pc = preset.get("particle_color", "#ff00ff")
        pc2 = preset.get("particle_color2", "#00ffff")

        spacing = 40
        for x in range(0, w, spacing):
            for y in range(0, h, spacing):
                if random.random() > 0.97:
                    sz = random.randint(1, 4)
                    self.create_oval(x-sz, y-sz, x+sz, y+sz, fill=ac, outline="", tags="grid_anim")

        scan_y = int((self.grid_offset * speed * 2) % h)
        stipple = "" if opacity > 0.7 else "gray50"
        self.create_line(0, scan_y, w, scan_y, fill=ac, width=1, tags="grid_anim", stipple=stipple)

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
