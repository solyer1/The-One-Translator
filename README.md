<div align="center">

# The One Translator (v5.0)

**โปรแกรมแปลภาษาหน้าจอ เกม และมังงะแบบเรียลไทม์บน Windows ประสิทธิภาพสูง**

พัฒนาด้วย **C# / WPF (.NET 10)** · **Win32 P/Invoke** · **Windows Runtime OCR** · **Multimodal LLMs** · **Real-Time WASAPI Audio DSP**

[![.NET](https://img.shields.io/badge/.NET-10.0%20Windows-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/)
[![WPF](https://img.shields.io/badge/UI-WPF%20%2B%20Win32%20Interop-0078D6?style=flat-square&logo=windows)](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/)
[![AI Providers](https://img.shields.io/badge/AI%20Backends-12%20Cloud%20%26%20Local-00E5A0?style=flat-square)](#architecture)
[![Audio DSP](https://img.shields.io/badge/Audio%20DSP-WASAPI%20512--pt%20FFT-FF2A85?style=flat-square)](#wasapi-fft)
[![License](https://img.shields.io/badge/License-MIT-blue?style=flat-square)](#license)

[ภาพรวมโปรเจกต์](#overview) · [สถาปัตยกรรมระบบ](#architecture) · [จุดเด่นทางวิศวกรรม](#engineering) · [ตัวอย่าง Manga Studio](#showcase) · [โครงสร้างโปรเจกต์](#structure) · [การติดตั้งและรัน](#getting-started)

<br/>

<img src="docs/assets/app_main_v5.png" alt="หน้าจอหลัก The One Translator v5.0" width="820"/>

</div>

---

<a id="overview"></a>
## ภาพรวมโปรเจกต์ (Overview)

**The One Translator** คือแอปพลิเคชันเดสก์ท็อปบน Windows สำหรับ **แปลภาษาหน้าจอ เกม PC (Fullscreen / Borderless), Visual Novel, มังงะดิบ (Raw Manga) และคอมิกแบบเรียลไทม์**

โปรเจกต์นี้ถูกออกแบบมาเพื่อแก้ปัญหาของโปรแกรมแปลทั่วไปที่มักแย่ง Focus หน้าต่างเกม, แปลวนลูปซ้ำข้อความของตัวเอง, หรือบดบังภาพและตัวละครในเกม โดยผสานการทำงานระหว่าง **Windows OCR ท้องถิ่น (`Windows.Media.Ocr`)** ที่ความหน่วงต่ำ, **Multimodal Vision LLMs** และ **Manga & Image Lens Studio** สำหรับลบข้อความในบอลลูนด้วยอัลกอริทึมสุ่มสีพื้นหลังอัตโนมัติ (Adaptive Inpainting) พร้อมจัดวางตัวอักษรภาษาไทยและ CJK อย่างเป็นธรรมชาติ

> พัฒนาต่อยอดจากต้นแบบ Python / Tesseract (`v1–v4`) สู่สถาปัตยกรรม **Native C# / .NET 10 WPF** เต็มรูปแบบ รองรับ **Named Pipe IPC** แบบ Single-Instance, เมนูคลิกขวาบน Windows Explorer และตัวติดตั้ง **Inno Setup 6** แบบ Self-Contained

---

<a id="architecture"></a>
## สถาปัตยกรรมระบบ (System Architecture)

```mermaid
flowchart TD
    subgraph Inputs ["ช่องทางการรับข้อมูล (Triggers & Inputs)"]
        HK["Win32 Global Hotkeys (RegisterHotKey / WndProc)"]
        AT["Auto-Translate Monitor (SemaphoreSlim + Region Loop)"]
        SH["Windows Explorer Shell (Open With / Context Menu)"]
        UI["หน้าจอหลัก / Drag & Drop / Clipboard"]
    end

    subgraph IPC ["การจัดการ Single-Instance"]
        PIPE["Named Pipe IPC (TheOneTranslator_IPC_Pipe)"]
    end

    subgraph CaptureVision ["ระบบจับภาพและประมวลผลข้อความ"]
        CAP["GDI+ Screen Capture (WDA_EXCLUDEFROMCAPTURE)"]
        DIFF["24x24 Pixel-Diff & Typewriter Debounce 220ms"]
        OCR["Windows.Media.Ocr + Union-Find จัดกลุ่มบอลลูน"]
        IMGOPT["Bicubic Upscale + Contrast Matrix + JPEG 88"]
    end

    subgraph AIEngine ["ระบบเชื่อมต่อ AI และความจำบริบท"]
        ROUTER["AiService (12 Providers + SSE Streaming + CoT Filter)"]
        CTX["ContextManager (Token Budget + สรุปบทสนทนา + Glossary)"]
    end

    subgraph Output ["การแสดงผล เสียง และตัวแก้ไขภาพ"]
        HUD["Topmost HUD / Ghost Click-Through Overlay"]
        STUDIO["Manga & Image Lens Studio (Inpainting + Ctrl+Z Editor)"]
        AUDIO["AudioVisualizerService (WASAPI Loopback 36-Band FFT)"]
        TTS["SpeechService (System.Speech + SAPI TTS)"]
    end

    HK --> CAP
    AT --> CAP
    SH --> PIPE --> STUDIO
    UI --> ROUTER
    CAP --> DIFF
    DIFF -->|"Local OCR"| OCR --> CTX
    DIFF -->|"AI Vision"| IMGOPT --> ROUTER
    CTX --> ROUTER
    ROUTER --> HUD
    ROUTER --> STUDIO
    ROUTER --> TTS
    AUDIO -->|"CompositionTarget.Rendering"| UI
```

---

<a id="engineering"></a>
## จุดเด่นทางวิศวกรรมและการแก้ปัญหาเชิงเทคนิค

### 1. ระบบป้องกันการแปลวนลูปตัวเอง (Anti-Feedback-Loop Screen Capture)
ปัญหาสำคัญของโปรแกรมแปลแบบ Overlay ทับหน้าจอ คือตัวโปรแกรมอาจเผลอแคปข้อความที่ตัวเองเพิ่งแปลขึ้นมาแปลซ้ำไม่รู้จบ
- **ซ่อน Overlay ในระดับ Display Affinity**: เรียกใช้ Win32 API `SetWindowDisplayAffinity(..., WDA_EXCLUDEFROMCAPTURE)` ร่วมกับ `SafeCaptureRegion` ใน `AutoTranslateOverlayWindow` เพื่อให้การแคปภาพ GDI `CopyFromScreen` มองไม่เห็นหน้าต่าง Overlay
- **ตรวจจับความเปลี่ยนแปลงด้วย 24×24 Pixel-Diff (`AutoTranslateService.HasVisualChanged`)**: ย่อภาพเป็น Thumbnail ระดับเทาขนาด `24×24` แล้วข้ามการเรียก OCR / AI ทันทีหากภาพแทบไม่เปลี่ยน (จะทำงานต่อเมื่อพิกเซลเปลี่ยน >= 4.5% และค่าต่างความสว่าง > 10 หรือค่าเฉลี่ย > 3.0)
- **Typewriter Debounce & Echo Filter**: หน่วงเวลา `220ms` เมื่อภาพเริ่มเปลี่ยนเพื่อรอให้บทสนทนาที่พิมพ์ทีละตัวอักษรในเกม/VN แสดงครบประโยคก่อนอ่าน และกรองข้อความซ้ำกับ `_lastRecognizedText` / `_lastTranslatedText`

### 2. หน้าต่าง Game Overlay แบบไม่แย่ง Focus และโหมดทะลุการคลิก (Ghost Click-Through)
- **สไตล์หน้าต่างระดับ Win32 (`NativeMethods.cs`)**: ใช้ `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE` ผ่าน `user32.dll` เพื่อซ่อนจาก `Alt+Tab` และไม่แย่ง Focus จากเกม Fullscreen/Borderless พร้อม Timer `HWND_TOPMOST` ทุก `350ms`
- **โหมดทะลุการคลิก (`WS_EX_TRANSPARENT | WS_EX_LAYERED`)**: สลับสไตล์หน้าต่างแบบ Runtime ผ่าน `GetWindowLong` / `SetWindowLongPtr` (รองรับทั้ง 32/64-bit) ทำให้ผู้ใช้คลิกผ่านข้อความแปลเพื่อเล่นเกมหรือกดข้ามบทสนทนาได้ทันที
- **รองรับหลายหน้าจอและ High-DPI**: เปิด `DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2` และคำนวณขอบเขตเสมือน (`SM_XVIRTUALSCREEN`–`SM_CYVIRTUALSCREEN`) ร่วมกับ `GetDpiForWindow`

### 3. จัดกลุ่มข้อความด้วย Union-Find และลบคำในบอลลูนแบบปรับสีอัตโนมัติ
ผลลัพธ์ดิบจาก OCR มักแยกเป็นบรรทัดย่อย ๆ จึงต้องมีระบบรวมกลับเป็นหนึ่งกล่องคำพูด (Speech Bubble)
- **จัดกลุ่มด้วย Disjoint-Set / Union-Find (`OcrService.ClusterSegments`)**: รวมบรรทัดที่อยู่ใกล้กันโดยคำนวณระยะห่างตามสัดส่วนความสูงบรรทัด (`max(avgHeight * 1.6, 38px)`), การซ้อนทับแกน X, การจัดกึ่งกลางบอลลูน และแยกทิศทางการอ่านอัตโนมัติ (แนวตั้ง *Tategaki* บนลงล่าง-ขวาไปซ้าย กับแนวนอนซ้ายไปขวา)
- **สุ่มสีพื้นหลังด้วย Percentile Sampling (`ImageLensService.SampleBubbleColors`)**: สุ่มพิกเซลภายในกล่องโดยเว้นขอบ (Inset) เพื่อหลบเส้นขอบบอลลูนสีดำ นำมาเรียงตามค่าความสว่าง (Luminance) แล้วเฉลี่ยช่วง Percentile ที่ 40–90 สำหรับกระดาษสว่าง (หรือช่วง 10–50 สำหรับกล่องพื้นมืด) เพื่อลบข้อความเดิมโดยไม่เกิดขอบสี่เหลี่ยมเพี้ยนสี
- **จัดวางฟอนต์ตามภาษา (`Leelawadee UI` & CJK Scaling)**: ประเมินขนาดฟอนต์เดิมจากจำนวนบรรทัดและพื้นที่ตัวอักษร (แยกสัดส่วน CJK กับ Latin/Thai) พร้อมเลือกใช้ `Leelawadee UI` ให้สระและวรรณยุกต์ภาษาไทยแสดงผลคมชัด

<a id="wasapi-fft"></a>
### 4. Audio Visualizer แบบเรียลไทม์ด้วย WASAPI Loopback + 512-pt FFT
- พัฒนา `AudioVisualizerService` โดยใช้ `NAudio.Wasapi.WasapiLoopbackCapture` ดักฟังเสียงออกจากระบบปฏิบัติการโดยตรงลงสู่ Circular PCM Buffer (รองรับ 32-bit float stereo และ 16-bit PCM)
- คำนวณ **512-point Radix-2 Cooley–Tukey FFT** พร้อม Hann Window แปลงสเปกตรัมเป็น **36 แถบความถี่ลอการิทึม (20 Hz – 16 kHz)** และ Waveform 128 จุด บน Render Path แบบ Zero-Allocation เพื่อวาดกราฟิกลง WPF `DrawingContext` ผ่าน `CompositionTarget.Rendering` และหยุด Capture อัตโนมัติเมื่อเปลี่ยนออกจากธีม *Sound Wave* เพื่อลดภาระ CPU

### 5. ระบบเชื่อมต่อ Multi-LLM, การจัดการ Token Budget และตัวกรอง Reasoning (CoT)
- **รองรับ 12 AI Providers + Custom Endpoints (`AiService.cs`)**: Google Gemini, OpenAI, Claude, DeepSeek, Groq, Mistral (รวม Pixtral Vision), OpenRouter, xAI Grok, Together AI, **Ollama / LM Studio (ออฟไลน์บนเครื่อง)** และโหมด **Free (No API Key)** พร้อมรองรับ **SSE Token Streaming**
- **ปรับแต่งภาพก่อนส่ง Vision AI (`PrepareOptimizedImage`)**: ขยายภาพข้อความขนาดเล็ก (`<120px` สูงขึ้น `1.5x–2.0x` แบบ Bicubic) เพื่อให้ AI อ่านวรรณยุกต์ไทยและตัวคันจิได้แม่นยำขึ้น เพิ่ม Contrast `1.20x` ด้วย GDI+ ColorMatrix จำกัดขนาดสูงสุด `1280×800` และบีบอัด JPEG คุณภาพ 88
- **กรองความคิดส่วนเกินของโมเดล (`CleanReasoningOutput`)**: ลบแท็ก `<think>`, `<thought>`, `<reasoning>`, บล็อก Markdown Reasoning และย่อหน้าวิเคราะห์ก่อนคำแปลจริงออกจากผลลัพธ์
- **Context Budget & Lore Glossary (`ContextManager.cs`)**: จำกัด Token ตามโหมดใช้งานแบบ Sliding Window (ไล่จากข้อความล่าสุด), ระบบสรุปประวัติสนทนา และ **พจนานุกรมคำศัพท์เฉพาะ (Lore Glossary)** ที่แทรกทั้งใน Prompt และตรวจแก้คำทับศัพท์หลังแปล
- **การควบคุม Timeout และวัดความหน่วง**: Slider ปรับ Timeout ได้ตั้งแต่ `3s–200s` (ควบคุมด้วย `CancellationTokenSource`) พร้อมปุ่ม Badge แสดงเวลาประมวลผลรวมและแยกเวลา OCR กับ AI Inference เมื่อนำเมาส์ไปชี้

### 6. เชื่อมต่อ Windows Explorer Shell และ Named-Pipe Single-Instance IPC
- **เพิ่มเมนูคลิกขวาโดยไม่ต้องใช้สิทธิ์ Admin (`ShellIntegrationService.cs`)**: เขียน Registry ภายใต้ `HKCU` (`Applications\TheOneTranslator.exe` และ `SystemFileAssociations\image\shell\TheOneTranslatorStudio`) แล้วแจ้งระบบด้วย `SHChangeNotify` เพื่อให้คลิกขวาไฟล์ภาพ (`.png`, `.jpg`, `.jpeg`, `.webp`, `.bmp`, `.gif`, `.tiff`, `.tif`, `.jfif`) แล้วเลือก **"Translate in Manga Studio"** ได้ทันที
- **ส่งต่อไฟล์ระหว่าง Process ด้วย Named Pipe (`SingleInstanceIpcService.cs`)**: เมื่อเปิดไฟล์ภาพซ้ำขณะที่โปรแกรมเปิดอยู่ Instance ใหม่จะส่งพาธไฟล์เป็น JSON ผ่าน Pipe ชื่อ `TheOneTranslator_IPC_Pipe` รอสัญญาณ `"OK"` แล้วดึงหน้าต่างเดิมขึ้นมาแสดง (`SetForegroundWindow`) โดยไม่เปิดโปรแกรมซ้ำซ้อน

---

<a id="showcase"></a>
## ตัวอย่าง Manga Studio และการแปลเป็นภาษาไทย

โหมด **Manga & Image Lens Studio** รองรับการจัดคิวแปลมังงะทั้งตอน, โหมด **Comic Bubble** (ลบและถมพื้นหลังบอลลูน) และ **Google Lens Pill**, มุมมองเปรียบเทียบ **Split View / Side-by-Side / Peek Original** รวมถึง **Edit Mode** (ลาก-ย่อขยาย 8 จุด, แปรงลบแต่ง, เส้นตรง, Eyedropper ดูดสี และระบบ Undo `Ctrl+Z` หลายขั้นตอน)

| ภาพต้นฉบับ (Raw Source Page) | ผลลัพธ์หลัง Inpaint และแปลไทย (Output) |
| :---: | :---: |
| <img src="docs/assets/manga_raw.png" alt="หน้ามังงะต้นฉบับ" width="380"/> | <img src="docs/assets/manga_translated.png" alt="หน้ามังงะที่แปลเป็นภาษาไทยพร้อมลบคำเดิม" width="380"/> |
| *ภาพมังงะต้นฉบับก่อนประมวลผล* | *ลบคำเดิมด้วย Percentile Background Inpainting + ฟอนต์ไทย `Leelawadee UI`* |

ความสามารถเสริมด้าน UI และการใช้งาน:
- **หน้าตาโปรแกรมสองภาษา ไทย / อังกฤษ (`LocalizationService`)**: สลับภาษาเมนูได้ทันทีระหว่างภาษาไทยและภาษาอังกฤษ
- **โหมด Simple และ Pro**: ผู้ใช้ทั่วไปสามารถเริ่มใช้งานผ่านโหมดฟรีไร้คีย์ หรือ 1-Click Free Gemini Setup ส่วนผู้ใช้ระดับสูงสามารถปรับแต่ง Endpoint, Prompt, Glossary และบริบทการคุยได้ละเอียด
- **ธีมพื้นหลังเคลื่อนไหว (`BackgroundCanvas`)**: วาดกราฟิกด้วย GPU/WPF `DrawingContext` (*Deep Space*, *Aurora Borealis*, *Vaporwave*, *Sound Wave*, *Rainy Forest*, *Stormy Night*, *Cyberpunk Tokyo Rain*, *Animated Grid*, *Solid Dark/Gradient*) พร้อมปรับชุดสีอัตโนมัติตามธีม

---

## เทคโนโลยีที่ใช้ (Tech Stack)

| ส่วนประกอบ | เทคโนโลยีและไลบรารี |
| :--- | :--- |
| **Desktop Framework** | C#, .NET 10.0 (`net10.0-windows10.0.19041.0`), WPF, XAML |
| **Native OS & Interop** | Win32 P/Invoke (`user32.dll`, `dwmapi.dll`, `gdi32.dll`, `shell32.dll`), Per-Monitor DPI v2, `HKCU` Registry |
| **OCR & ประมวลผลภาพ** | `Windows.Media.Ocr` (WinRT), GDI+ (`System.Drawing`, `ColorMatrix`, `GraphicsPath`), Bicubic Resampling |
| **AI & Networking** | Async `HttpClient`, Server-Sent Events (SSE) Streaming, Multimodal Vision Base64 APIs |
| **Audio & Speech** | `NAudio.Wasapi` (3.1.0) Loopback Capture + Custom Cooley–Tukey FFT, `System.Speech` (10.0.12) + SAPI COM |
| **IPC & Packaging** | `System.IO.Pipes` (`NamedPipeServerStream`), Inno Setup 6 (`lzma2/ultra64` Self-Contained Installer) |
| **เว็บไซต์โปรเจกต์** | Static HTML / CSS / JS Landing Page & Docs (`docs/`, Vercel config) |

---

<a id="structure"></a>
## โครงสร้างโปรเจกต์ (Project Structure)

```text
.
├── TheOneTranslator_Wpf/
│   ├── Core/
│   │   ├── NativeMethods.cs              # Win32 P/Invoke (Hotkeys, Ghost Mode, ExcludeFromCapture, DPI v2, DWM)
│   │   └── ObservableObject.cs           # ตัวช่วยแจ้งเตือนการเปลี่ยนค่า MVVM
│   ├── Controls/
│   │   └── BackgroundCanvas.cs           # ธีมพื้นหลังเคลื่อนไหว DrawingContext + ตัวแสดงผลคลื่นเสียง Sound Wave
│   ├── Models/
│   │   ├── AppConfig.cs                  # โครงสร้าง Config, ธีม, ชุดสี, คีย์ลัด และ Glossary
│   │   ├── ImageLensItem.cs              # โมเดลคิวรูปภาพใน Manga Studio
│   │   ├── MangaTextBubble.cs            # พิกัดบอลลูน ประเภทข้อความ และสี Inpaint
│   │   ├── OcrTextSegment.cs             # ขอบเขตข้อความ OCR ที่จัดกลุ่มแล้วและสีพื้นหลัง
│   │   └── SessionModel.cs               # ประวัติเซสชันการแปลและแชท
│   ├── Services/
│   │   ├── AiService.cs                  # ตัวจัดการ AI 12 ผู้ให้บริการ, SSE Streaming, Vision OCR, CoT Filter
│   │   ├── AudioVisualizerService.cs     # ดักฟังเสียง WASAPI Loopback + คำนวณ 512-pt Hann FFT (36 แถบ)
│   │   ├── AutoTranslateService.cs       # ตรวจจับพื้นที่อัตโนมัติ, Pixel-Diff, Settle Debounce, Echo Guard
│   │   ├── ConfigService.cs              # จัดการการบันทึก JSON Config/Sessions และ Lore Glossaries เริ่มต้น
│   │   ├── ContextManager.cs             # บริหาร Token Budget และแทรกบทสรุปความจำบริบท
│   │   ├── HotkeyService.cs              # จัดการ Global Hotkey ผ่าน Win32 WM_HOTKEY
│   │   ├── ImageLensService.cs           # แปลงผล Vision Manga JSON, Percentile Color Sampling, GDI+ Inpaint
│   │   ├── LocalizationService.cs        # ระบบสลับภาษา UI อังกฤษ / ไทย แบบ Runtime
│   │   ├── OcrService.cs                 # เชื่อมต่อ Windows.Media.Ocr + อัลกอริทึม Union-Find รวมบรรทัด
│   │   ├── ScreenCaptureService.cs       # จับภาพหน้าจอเสมือนหลายจอ (Virtual Screen GDI+)
│   │   ├── ShellIntegrationService.cs    # ลงทะเบียน HKCU "Open With" และเมนูคลิกขวาบน Explorer
│   │   ├── SingleInstanceIpcService.cs   # Named Pipe Server/Client สำหรับส่งไฟล์เข้าโปรแกรมที่เปิดอยู่
│   │   └── SpeechService.cs              # ระบบอ่านออกเสียง TTS แบบ Async ผ่าน System.Speech / SAPI
│   ├── Views/
│   │   ├── MainWindow.xaml(.cs)          # หน้าจอหลัก, Streaming Cards และ Latency Telemetry Badge
│   │   ├── AutoTranslateOverlayWindow    # หน้าต่าง Overlay ลอยบนเกม 6 โหมด Mask + Ghost Click-Through
│   │   ├── ImageLensWindow               # Manga & Image Lens Studio (Batch Queue, Split View, Edit + Ctrl+Z)
│   │   ├── SnippingOverlayWindow         # หน้าต่างครอบพื้นที่จับภาพรองรับหลายจอและ DPI
│   │   ├── TranslationHudWindow          # หน้าต่าง HUD แสดงคำแปลแบบพกพา
│   │   └── Dialogs/                      # หน้าต่างตั้งค่า Visuals, Providers, Glossaries, Prompts, Context, Guide
│   └── TheOneTranslator.csproj
├── docs/                                 # หน้าเว็บ Landing Page, เอกสาร และไฟล์ดาวน์โหลด (.zip)
├── config.example.json                   # ไฟล์ตั้งค่าตัวอย่าง (config.json จริงถูกกันไม่ให้ Commit)
├── installer.iss                         # สคริปต์ Inno Setup 6 (Self-Contained + Registry Association)
├── build_installer.bat                   # สคริปต์ Build อัตโนมัติ: dotnet publish -> Inno Setup -> บีบอัด zip
└── TOTV4.py / The_One_Translator_*.py    # โค้ดต้นแบบยุคแรก (Python / Tkinter + Tesseract)
```

---

<a id="getting-started"></a>
## การติดตั้งและรันโปรเจกต์ (Getting Started)

### วิธีที่ 1: ใช้ตัวติดตั้งสำหรับ Windows (ผู้ใช้ทั่วไป)
1. ดาวน์โหลดและแตกไฟล์ [`docs/TheOneTranslator_v5.0_Setup.zip`](docs/TheOneTranslator_v5.0_Setup.zip) (หรือสั่งสร้างใหม่ด้วย `build_installer.bat`)
2. รันไฟล์ `TheOneTranslator_v5.0_Setup.exe` (ติดตั้งระดับ Per-User โดยไม่ต้องขอสิทธิ์ Admin และไม่เขียนทับ `config.json` เดิมเมื่ออัปเดต)
3. เปิดใช้งานทันทีด้วยโหมด **Free (No API Key)** หรือใส่คีย์จาก **Google Gemini** / **Groq** / **Ollama** ในเมนูตั้งค่า **Providers**

### วิธีที่ 2: Build จาก Source Code (นักพัฒนา)

#### สิ่งที่ต้องติดตั้งล่วงหน้า
- **Windows 10 (Build 19041 ขึ้นไป)** หรือ **Windows 11**
- [**.NET 10.0 SDK**](https://dotnet.microsoft.com/download) (พร้อม Windows Desktop workload)

```powershell
# Clone repository
git clone https://github.com/solyer1/The-One-Translater.git
cd The-One-Translater

# (ทางเลือก) สร้างไฟล์ config เริ่มต้นจากตัวอย่าง
Copy-Item config.example.json config.json

# Build แบบ Release
dotnet build TheOneTranslator_Wpf\TheOneTranslator.csproj -c Release

# รันโปรแกรม
dotnet run --project TheOneTranslator_Wpf\TheOneTranslator.csproj -c Release --no-build
```

#### สร้างไฟล์ Self-Contained และ Installer
```powershell
# Publish แพ็กเกจแบบไม่ต้องลง .NET Runtime เพิ่ม (win-x64)
dotnet publish TheOneTranslator_Wpf\TheOneTranslator.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o "Publish_SelfContained"

# หรือรันสคริปต์ Build + Inno Setup 6 + สร้าง zip แบบครบวงจร:
.\build_installer.bat
```

### ความปลอดภัยและความเป็นส่วนตัว
- API Key, Prompt ที่กำหนดเอง และประวัติบทสนทนาทั้งหมดถูกจัดเก็บไว้เฉพาะในเครื่องผู้ใช้ (`config.json` และ `sessions.json` ซึ่งถูกซ่อนไว้ใน [`.gitignore`](.gitignore))
- โปรแกรมไม่มีการเก็บ Telemetry หรือส่งข้อมูลผ่าน Proxy ตัวกลาง ข้อมูลทั้งหมดจะถูกส่งตรงไปยัง AI Endpoint ที่ผู้ใช้เลือกเท่านั้น

---

## วิวัฒนาการของโปรเจกต์ (Version Evolution)

- **v1.0**: ต้นแบบแรกด้วย Python / Tkinter และ local Tesseract OCR สำหรับแปลหน้าจอพื้นฐาน
- **v2.x**: เพิ่มขั้นตอนปรับความคมชัดภาพก่อนทำ OCR, เชื่อมต่อ Mistral AI, รองรับ Global Hotkeys และบันทึกค่าเป็น JSON
- **v3.0**: รองรับการสลับหลาย AI Providers, ระบบ Auto-Translate จับหน้าจออัตโนมัติ, Prompt Presets และการตัดคำภาษาไทย
- **v4.0**: ย้ายโครงสร้างทั้งหมดสู่ **C# / WPF (.NET 10)**, พัฒนา Google Lens Overlay และเปิดตัว **Manga Studio** พร้อมระบบลบคำในบอลลูนและ `Ctrl+Z`
- **v5.0**: เพิ่มเมนูคลิกขวาบน Explorer *"Translate in Manga Studio"*, Named Pipe IPC, ระบบป้องกันแปลวนลูป, WASAPI Loopback Audio FFT Visualizer, พจนานุกรม Lore Glossary, ตัวกรอง CoT Reasoning, UI ไทย/อังกฤษ และตัววัด Latency แยกขั้นตอน

---

<a id="license"></a>
## สัญญาอนุญาต (License)

เผยแพร่ภายใต้สัญญาอนุญาต **MIT License** — พัฒนาโดย **Solyer**
