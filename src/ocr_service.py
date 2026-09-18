import pytesseract
import time
from PIL import Image, ImageEnhance, ImageOps, ImageFilter
import src.state as state

# Configure tesseract executable path
pytesseract.pytesseract.tesseract_cmd = state.TESS_PATH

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
    for code in state.LANGUAGES.values():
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
