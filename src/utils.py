import time

# ===================== COLOR HELPERS =====================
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


def get_accent():
    """Return the current accent color. Both branches return THEME['accent'];
    the function exists so future animated-accent logic can be added here."""
    import src.state as state
    if state.THEME.get("accent_fade") and state.THEME.get("accent_color2"):
        return state.THEME["accent"]
    return state.THEME["accent"]


# ===================== TOKEN ESTIMATOR =====================
def estimate_tokens(text: str) -> int:
    """Estimate token count. Always returns at least 1."""
    return max(1, int(len(text) / 4))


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
        return _fmt("❌ The request took too long and timed out. Try again — if it keeps happening, try a different model.")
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
