# The One Translator V4 🌐🎮

A modern, high-performance real-time game and screen translator built with **WPF (.NET 10.0 Windows SDK)** and **Python**.

Designed specifically for **visual novels, JRPGs, anime games (e.g. Genshin Impact, Fate/stay night), and desktop applications**.

---

## ✨ Key Features

### 🔍 Google Lens In-Place Text Replacement Mode
- **Line-Level Bounding Box Detection**: Uses `Windows.Media.Ocr` to detect exact bounding boxes `(X, Y, Width, Height)` for every line of text on screen with sub-millisecond local latency.
- **In-Place Floating Pills**: Replaces original Japanese/foreign text with localized, semi-transparent or solid rounded pills directly over the detected lines.
- **Zero Game Obstruction**: Keeps character portraits, animated background artwork, and dialogue frame borders 100% visible and untouched.
- **Dual Mode**: Switch seamlessly between **Google Lens Mode (`🔍 Lens`)** and **Classic Dialogue Box Mode (`📦 Box`)**.

### 👁️ Peek Original Text Button (`👁️` / `🙈`)
- Quickly toggle or peek at the original game text beneath the translation without having to pause, move, or close the overlay.
- Keyboard shortcut support (`O` / `H`).

### 🔲 Customizable Button Sizing
- Switch toolbar button size between **Normal (`🔲 S`)**, **Large (`🔲 M`)**, and **Extra Large (`🔲 L`)** directly on the floating overlay or from settings — perfect for 1440p and 4K displays.

### 👻 Ghost / Click-Through Mode
- Makes the overlay window completely transparent to mouse clicks (`WS_EX_TRANSPARENT`).
- Allows you to click straight through the overlay to advance game dialogue, attack, or make narrative choices without moving the translator.

### 🛡️ Topmost Keep-Alive for Games
- Uses native Win32 window management with continuous topmost reinforcement to stay visible over games like *Genshin Impact*.
- Excluded from screen capture (`WDA_EXCLUDEFROMCAPTURE`) so local OCR and AI Vision always capture the clean, unobstructed game screen.

### 📐 Live Calibration & Resizing
- Grab any of the 4 edges or 4 corners to stretch and align the monitored dialogue area to fit any game window.
- Adjust mode (`📐`) with live pixel dimension badges (`880 × 195 px`).
- Pixel-precision arrow key nudges (`1px` normal, `5px` with `Shift`, `Ctrl` + arrows for size).

### 🤖 Multi-Provider AI Support
- **Cloud Providers**: Mistral, OpenAI (GPT-4o / GPT-4o-mini), DeepSeek, Claude, Google Gemini, Groq, OpenRouter, xAI Grok.
- **Local Offline LLMs**: Ollama and LM Studio.
- **Multimodal AI Vision**: Direct image-to-text translation for difficult fonts, stylized calligraphy, handwriting, and complex scripts (e.g., Thai).

---

## 🚀 Getting Started

### Prerequisites
- Windows 10 (Build 19041+) or Windows 11
- [.NET 10.0 SDK](https://dotnet.microsoft.com/) (Windows Desktop runtime)

### Build & Run
```powershell
# Navigate to the WPF application directory
cd TheOneTranslator_Wpf

# Build the Release configuration
dotnet build -c Release

# Run the application
dotnet run -c Release --no-build
```

### Publish Standalone Executable
```powershell
dotnet publish -c Release -r win-x64 --self-contained false
```
The output binary will be located in:
`TheOneTranslator_Wpf/bin/Release/net10.0-windows10.0.19041.0/win-x64/publish/TheOneTranslator.exe`

---

## ⚙️ Configuration
Create a `config.json` file in the root directory (or use `config.example.json` as a starting point):
```bash
cp config.example.json config.json
```
Open `config.json` or configure your API keys and preferred models directly inside the application's visual settings sidebar.

---

## 📜 License
MIT License.
