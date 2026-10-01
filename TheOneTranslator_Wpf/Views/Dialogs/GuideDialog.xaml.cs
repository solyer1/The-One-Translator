using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TheOneTranslator.Services;

namespace TheOneTranslator.Views.Dialogs
{
    public partial class GuideDialog : Window
    {
        private string _activeCategory = "snip";
        private bool _isThai = false;

        public GuideDialog()
        {
            InitializeComponent();

            _isThai = LocalizationService.Instance.IsThai;
            UpdateLanguageToggleButtons();
            RenderContent();
        }

        private void OnCloseClicked(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void OnLangEnClicked(object sender, RoutedEventArgs e)
        {
            _isThai = false;
            UpdateLanguageToggleButtons();
            UpdateSidebarCategoryLabels();
            RenderContent();
        }

        private void OnLangThClicked(object sender, RoutedEventArgs e)
        {
            _isThai = true;
            UpdateLanguageToggleButtons();
            UpdateSidebarCategoryLabels();
            RenderContent();
        }

        private void UpdateLanguageToggleButtons()
        {
            if (_isThai)
            {
                LangEnBtn.Background = Brushes.Transparent;
                LangEnBtn.Foreground = (SolidColorBrush)new BrushConverter().ConvertFrom("#A0A0C0")!;
                LangThBtn.Background = (SolidColorBrush)new BrushConverter().ConvertFrom("#6C63FF")!;
                LangThBtn.Foreground = Brushes.White;

                GuideTitleText.Text = "📖 คู่มือการใช้งาน The One Translator อย่างละเอียด";
                GuideSubtitleText.Text = "เรียนรู้วิธีใช้งานทุกฟังก์ชัน การตั้งค่า AI คีย์ลัด และเคล็ดลับการเล่นเกม";
                FooterHintText.Text = "💡 เคล็ดลับ: หากแปลเกมที่มี Anti-Cheat ให้เปิดโปรแกรมในฐานะผู้ดูแล (Run as Administrator)";
            }
            else
            {
                LangEnBtn.Background = (SolidColorBrush)new BrushConverter().ConvertFrom("#6C63FF")!;
                LangEnBtn.Foreground = Brushes.White;
                LangThBtn.Background = Brushes.Transparent;
                LangThBtn.Foreground = (SolidColorBrush)new BrushConverter().ConvertFrom("#A0A0C0")!;

                GuideTitleText.Text = "📖 The One Translator Comprehensive Guide";
                GuideSubtitleText.Text = "Master every feature, AI setup, hotkey, and gaming optimization tips.";
                FooterHintText.Text = "💡 Pro Tip: Run as Administrator if translating games with aggressive anti-cheat.";
            }
        }

        private void UpdateSidebarCategoryLabels()
        {
            if (_isThai)
            {
                CatSnipBtn.Content = "🎯 จับภาพแปลภาษา (Snip)";
                CatSetupBtn.Content = "✨ ตั้งค่า AI ฟรีใน 1 คลิก";
                CatFreeWebBtn.Content = "⚡ เว็บแปลฟรี (ไม่ต้องมีคีย์)";
                CatAiVisionBtn.Content = "👁️ AI Vision vs Local OCR";
                CatGlossaryBtn.Content = "📖 พจนานุกรมคำศัพท์เฉพาะ";
                CatAutoBtn.Content = "⚡ แปลหน้าจออัตโนมัติ";
                CatMangaBtn.Content = "🎨 สตูดิโอแปลมังงะ/ภาพ";
                CatChatBtn.Content = "💬 แชทกับ AI & ความจำ";
                CatVisualsBtn.Content = "🎨 ธีมและภาพกราฟิก";
                CatShortcutsBtn.Content = "⌨ ปุ่มลัด & เคล็ดลับเกม";
            }
            else
            {
                CatSnipBtn.Content = "🎯 Snip & Translate";
                CatSetupBtn.Content = "✨ 1-Click Free AI Setup";
                CatFreeWebBtn.Content = "⚡ Free Web (No Key)";
                CatAiVisionBtn.Content = "👁️ AI Vision vs Local OCR";
                CatGlossaryBtn.Content = "📖 Lore Glossary";
                CatAutoBtn.Content = "⚡ Auto-Translate Overlay";
                CatMangaBtn.Content = "🎨 Manga & Image Studio";
                CatChatBtn.Content = "💬 Chat & Memory";
                CatVisualsBtn.Content = "🎨 Themes & Customization";
                CatShortcutsBtn.Content = "⌨ Shortcuts & Gaming Tips";
            }
        }

        private void OnCatClicked(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
            {
                _activeCategory = tag;

                // Highlight active button
                foreach (var child in CategoryPanel.Children)
                {
                    if (child is Button b)
                    {
                        if (b == btn)
                        {
                            b.Background = (SolidColorBrush)new BrushConverter().ConvertFrom("#252545")!;
                            b.Foreground = (SolidColorBrush)new BrushConverter().ConvertFrom("#00F0FF")!;
                            b.FontWeight = FontWeights.SemiBold;
                        }
                        else
                        {
                            b.Background = Brushes.Transparent;
                            b.Foreground = (SolidColorBrush)new BrushConverter().ConvertFrom("#A0A0C0")!;
                            b.FontWeight = FontWeights.Normal;
                        }
                    }
                }

                RenderContent();
                ContentScrollViewer.ScrollToTop();
            }
        }

        private void RenderContent()
        {
            ContentContainer.Children.Clear();

            switch (_activeCategory)
            {
                case "snip":
                    RenderSnipGuide();
                    break;
                case "setup":
                    RenderSetupGuide();
                    break;
                case "free_web":
                    RenderFreeWebGuide();
                    break;
                case "vision":
                    RenderAiVisionGuide();
                    break;
                case "glossary":
                    RenderGlossaryGuide();
                    break;
                case "auto":
                    RenderAutoTranslateGuide();
                    break;
                case "manga":
                    RenderMangaGuide();
                    break;
                case "chat":
                    RenderChatGuide();
                    break;
                case "visuals":
                    RenderVisualsGuide();
                    break;
                case "shortcuts":
                    RenderShortcutsGuide();
                    break;
                default:
                    RenderSnipGuide();
                    break;
            }
        }

        private void AddHeader(string title, string tag = "")
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var tb = new TextBlock
            {
                Text = title,
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Foreground = (SolidColorBrush)new BrushConverter().ConvertFrom("#00F0FF")!
            };
            sp.Children.Add(tb);

            if (!string.IsNullOrEmpty(tag))
            {
                var tagBlock = new TextBlock
                {
                    Text = tag,
                    FontSize = 11,
                    Foreground = (SolidColorBrush)new BrushConverter().ConvertFrom("#8888AA")!,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                sp.Children.Add(tagBlock);
            }
            ContentContainer.Children.Add(sp);
        }

        private void AddCard(string title, string body, string colorHex = "#6C63FF")
        {
            var border = new Border
            {
                Background = (SolidColorBrush)new BrushConverter().ConvertFrom("#1B1B30")!,
                BorderBrush = (SolidColorBrush)new BrushConverter().ConvertFrom("#2D2D4A")!,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14),
                Margin = new Thickness(0, 0, 0, 12)
            };

            var stack = new StackPanel();

            if (!string.IsNullOrEmpty(title))
            {
                var h = new TextBlock
                {
                    Text = title,
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    Foreground = (SolidColorBrush)new BrushConverter().ConvertFrom(colorHex)!,
                    Margin = new Thickness(0, 0, 0, 6)
                };
                stack.Children.Add(h);
            }

            var b = new TextBlock
            {
                Text = body,
                FontSize = 12,
                Foreground = (SolidColorBrush)new BrushConverter().ConvertFrom("#E0E0F0")!,
                LineHeight = 18,
                TextWrapping = TextWrapping.Wrap
            };
            stack.Children.Add(b);

            border.Child = stack;
            ContentContainer.Children.Add(border);
        }

        private void RenderSnipGuide()
        {
            if (_isThai)
            {
                AddHeader("🎯 การจับภาพหน้าจอและแปลภาษาทันที (Screen Snip & Translate)", "ฟังก์ชันหลักสำหรับแปลเกม ซับไตเติล และข้อความบนหน้าจอ");
                AddCard("1. กดปุ่มลัดสากล", "กดปุ่มลัดบนคีย์บอร์ด (ค่าเริ่มต้น: Ctrl+Shift+S) ได้จากทุกโปรแกรม ไม่ว่าคุณจะเล่นเกมบน Steam, ดูสตรีม หรืออ่านเว็บเบราว์เซอร์");
                AddCard("2. ลากกรอบครอบข้อความ", "หน้าจอจะหยุดนิ่งชั่วขณะ ให้คลิกซ้ายค้างไว้แล้วลากกรอบสี่เหลี่ยมครอบข้อความที่ต้องการแปล (สามารถกดปุ่ม ESC ได้ตลอดเวลาเพื่อยกเลิก)");
                AddCard("3. กล่องผลลัพธ์ลอย (Floating HUD Overlay)", "เมื่อปล่อยเมาส์ ระบบจะอ่านตัวหนังสือและแปลภาษาให้อัตโนมัติ กล่องข้อความแปลจะลอยขึ้นข้างบริเวณที่ครอบภาพทันที\n• มีปุ่มคัดลอก (Copy)\n• ปุ่มตรึงหน้าต่าง (Pin) ให้อยู่ด้านบนสุด\n• สามารถลากย้ายตำแหน่งกล่องข้อความได้อิสระ");
                AddCard("4. การปรับแต่งความเร็วและภาษา", "คุณสามารถเลือกภาษาปลายทาง (เช่น แปลเป็นภาษาไทย, อังกฤษ, ญี่ปุ่น ฯลฯ) และปรับเวลาการแสดงผลกล่องลอย (HUD Lifetime) ได้จากแถบด้านข้างของโปรแกรม");
            }
            else
            {
                AddHeader("🎯 Screen Snip & Instant Translation", "The primary workflow for games, subtitles, and desktop text.");
                AddCard("1. Trigger with Global Hotkey", "Press your global shortcut (default: Ctrl+Shift+S) from anywhere in Windows—even inside fullscreen borderless games, web browsers, or Discord.");
                AddCard("2. Drag a Selection Box", "Your screen will smoothly freeze. Click and drag a box over any dialogue box, UI menu, or subtitle line. Press ESC anytime to abort.");
                AddCard("3. Floating HUD Overlay Window", "Upon releasing the mouse, the text is extracted and translated in real-time. A floating card will pop up directly beside your selected region.\n• Copy button: copy the translated text to your clipboard\n• Pin button: keep the card floating on top\n• Draggable: move the translation card anywhere smoothly");
                AddCard("4. Target Languages & Lifetime", "Change your target language anytime in the sidebar (over 20+ languages supported). You can also adjust how many seconds the HUD card stays open before fading.");
            }
        }

        private void RenderSetupGuide()
        {
            if (_isThai)
            {
                AddHeader("✨ ตั้งค่า AI ฟรี 100% (Google Gemini)", "วิธีขอรับคีย์ API ฟรีจาก Google เพื่อการแปลบทสนทนาและเนื้อเรื่องที่ฉลาดล้ำ");
                AddCard("1. ขอรับคีย์ฟรีจาก Google (ใช้เวลาเพียง 30 วินาที)", "คลิกปุ่ม '1. ขอรับคีย์ฟรีจาก Google ↗' บนการ์ดแนะนำในแถบด้านข้าง เพื่อเปิด Google AI Studio บนเบราว์เซอร์\n• ล็อกอินด้วยบัญชี Google ของคุณ\n• คลิกปุ่ม 'Create API key'\n• คัดลอก (Copy) รหัสคีย์ที่ได้");
                AddCard("2. โควต้าใช้งานฟรี 1,500 ครั้งต่อวัน ($0.00)", "Google ให้โควต้าฟรีถึง 1,500 ครั้งต่อวัน โดยไม่ต้องกรอกบัตรเครดิต รีเซ็ตทุก 24 ชั่วโมง ซึ่งเพียงพอต่อการเล่นเกมเนื้อเรื่องยาว 4-6 ชั่วโมงได้อย่างสบายๆ");
                AddCard("3. เปิดใช้งานใน 1 คลิก", "นำคีย์มาวางในช่อง 'วางคีย์ AI Studio ที่นี่...' แล้วคลิก '⚡ เปิดใช้งาน'\n• ระบบจะสแกนหาโมเดล Gemini ที่ทำงานได้บนบัญชีของคุณโดยอัตโนมัติ (เช่น Gemini 2.5 Flash / 1.5 Flash)\n• ทดสอบความเร็วปิง และพร้อมใช้งานทันที การ์ดแนะนำจะซ่อนตัวให้อัตโนมัติเมื่อติดตั้งเสร็จ");
            }
            else
            {
                AddHeader("✨ 1-Click Free AI Setup (Google Gemini)", "How to get a free Google API key for smart dialogue translation.");
                AddCard("1. Get Your Free Key in 30 Seconds", "Click '1. Get Free Key from Google ↗' on the setup card in the sidebar. This opens Google AI Studio in your default browser.\n• Sign in with your Google account\n• Click 'Create API key'\n• Copy the generated key to your clipboard");
                AddCard("2. Generous Free Quota: 1,500 Requests / Day ($0.00)", "Google provides 1,500 requests per day completely free of charge. No credit card is required. Quotas reset every 24 hours at midnight UTC—more than enough for hours of continuous visual novels or RPGs.");
                AddCard("3. 1-Click Activation & Auto-Discovery", "Paste the key into the setup card and click '⚡ Activate'.\n• The app queries Google's API to detect active, non-deprecated Flash models (e.g. Gemini 2.5 Flash, Gemini 1.5 Flash)\n• Automatically tests latency and saves credentials\n• Seamlessly enables smart AI translation");
            }
        }

        private void RenderFreeWebGuide()
        {
            if (_isThai)
            {
                AddHeader("⚡ โหมดเว็บแปลฟรี ไม่ต้องมี API Key", "เหมาะสำหรับผู้ใช้ทั่วไปที่ไม่ต้องการตั้งค่าใดๆ เปิดโปรแกรมแล้วแปลได้ทันที");
                AddCard("1. ใช้งานได้ทันที ไม่ต้องมีคีย์", "หากคุณไม่มีคีย์ AI หรือไม่ได้กรอกคีย์ โปรแกรมจะไม่แสดงข้อผิดพลาดบล็อกการใช้งาน แต่จะสลับไปใช้ 'เว็บแปลฟรีทันที' ให้โดยอัตโนมัติ");
                AddCard("2. ระบบสำรองข้อมูลคู่ (Google Web + MyMemory)", "โปรแกรมเชื่อมต่อเอนจินแปลภาษาของ Google Web และมี MyMemory เป็นระบบสำรอง เพื่อให้มั่นใจว่าการแปลจะรวดเร็วและไม่มีสะดุด");
                AddCard("3. แปลได้ไม่จำกัดจำนวนครั้ง", "ไม่มีการจำกัดโควต้าต่อวัน และยังคงทำงานร่วมกับระบบพจนานุกรมคำศัพท์เฉพาะ (Lore Glossary) เพื่อรักษาชื่อตัวละครให้ถูกต้องเป๊ะเสมอ");
            }
            else
            {
                AddHeader("⚡ Zero-Setup Free Web Translation", "For casual or non-tech users who want zero configuration.");
                AddCard("1. Instant Out-Of-The-Box Translation", "If you don't enter an API key, The One Translator never blocks you with an error. It automatically routes translations to the high-speed Free Web engine.");
                AddCard("2. Dual-Engine Web Resilience", "Uses Google Web API as primary and MyMemory API as automatic fallback, providing fast and reliable translations without any accounts or setups.");
                AddCard("3. Unlimited Usage & Lore Integration", "No daily request quotas. Even in Free Web mode, the app's Terminology Lore Glossary still enforces correct character and organization names via deterministic regex correction.");
            }
        }

        private void RenderAiVisionGuide()
        {
            if (_isThai)
            {
                AddHeader("👁️ ระบบ AI Vision OCR กับ Windows OCR ท้องถิ่น", "เลือกเอนจินอ่านตัวหนังสือให้เหมาะกับเกมและสถานการณ์");
                AddCard("1. Windows Local OCR (ออฟไลน์ เร็ว ~50ms)", "ใช้ระบบอ่านภาพที่มีมาในตัว Windows 10/11 ข้อดีคือทำงานในเครื่อง 100% เร็วมาก เหมาะกับข้อความภาษาอังกฤษทั่วไป ซับไตเติลตัวพิมพ์ และเมนูเกมมาตรฐาน");
                AddCard("2. AI Vision OCR (ระบบวิชั่นอัจฉริยะ)", "ส่งภาพให้โมเดล AI (เช่น Gemini Multimodal Vision) วิเคราะห์และอ่านตัวหนังสือโดยตรง ข้อดีคือสามารถอ่านตัวหนังสือที่มีความซับซ้อนสูงได้แม่นยำเทียบเท่ามนุษย์");
                AddCard("3. เมื่อใดที่ควรเปิดสวิตช์ AI Vision:", "• เมื่อเกมใช้ฟอนต์ตัวเขียนแฟนตาซี, ลายมือ, ฟอนต์สไตล์ยุคกลาง\n• เมื่อภาพมีภาษาไทย ซึ่งมักมีสระและวรรณยุกต์ซ้อนกัน\n• เมื่ออ่านคันจิและฟุริงะนะตัวเล็กในเกมภาษาญี่ปุ่น\n• เมื่อภาพแตก ไม่คมชัด หรือมีพื้นหลังลวดลายซับซ้อน");
            }
            else
            {
                AddHeader("👁️ AI Vision OCR vs Regular Local OCR", "Choose the right text recognition engine for your games.");
                AddCard("1. Regular Windows Native OCR (Offline & 50ms Fast)", "Uses the built-in Windows.Media.Ocr engine. Runs 100% offline on your machine with near-zero latency (~50ms). Best for clean English subtitles, standard UI text, and high-FPS gaming.");
                AddCard("2. AI Vision OCR (Multimodal Intelligence)", "Sends cropped images directly to multimodal AI vision models (Gemini Flash, Claude Vision, GPT Vision). The AI 'looks' at the pixels just like a human eye.");
                AddCard("3. When to Turn ON AI Vision:", "• Stylized fantasy fonts, medieval calligraphy, or handwritten notes\n• Thai text with layered vowels and tone marks\n• Japanese manga with tiny furigana and kanji radicals\n• Low-resolution screenshots or text with noisy backgrounds");
            }
        }

        private void RenderGlossaryGuide()
        {
            if (_isThai)
            {
                AddHeader("📖 พจนานุกรมคำศัพท์เฉพาะเกมและเนื้อเรื่อง (Lore Glossary)", "แก้ปัญหาตัวแปลภาษาแปลชื่อตัวละครและศัพท์เกมเพี้ยน");
                AddCard("1. ปัญหาการแปลชื่อเฉพาะ", "ตัวแปลภาษาทั่วไปมักแปลชื่อเฉพาะเพี้ยน เช่น แปล 'N Corp.' เป็นบริษัทตัวเอ็น หรือแปลชื่อ 'Meursault' ผิดเป็นคำอื่น ทำให้เสียอรรถรสในการเล่นเกม");
                AddCard("2. ระบบป้องกันความถูกต้อง 2 ชั้น", "• ชั้นที่ 1 (Prompt Injection): ส่งข้อกำหนดคำศัพท์เฉพาะให้ AI เรียนรู้ก่อนเริ่มแปล\n• ชั้นที่ 2 (Regex Post-Correction): ตรวจสอบคำแปลที่ได้และบังคับแทนที่ด้วยคำที่ถูกต้อง 100% เสมอ");
                AddCard("3. ชุดคำศัพท์เริ่มต้นที่มีให้ในตัว", "มีชุดคำศัพท์สำหรับเกม *Project Moon's Limbus Company* (N Corp, Dante, Faust, Meursault, E.G.O, Distortion ฯลฯ) และชุดคำศัพท์ *Anime & Visual Novel* มาให้พร้อมใช้งาน");
                AddCard("4. เพิ่มคำศัพท์และส่งออกไฟล์", "คลิกปุ่ม '📖 จัดการคำศัพท์เฉพาะ' เพื่อเพิ่มคำศัพท์คู่ใหม่ สร้างชุดคำศัพท์สำหรับเกมอื่นๆ และสามารถนำเข้า/ส่งออกเป็นไฟล์ JSON เพื่อแบ่งปันให้เพื่อนได้");
            }
            else
            {
                AddHeader("📖 Game Lore & Terminology Dictionary", "Guarantee 100% lore accuracy for names, organizations, and game terms.");
                AddCard("1. The Translation Problem", "Generic machine translation often ruins game dialogue by translating proper nouns literally (e.g. translating 'N Corp.' as a generic phrase or misinterpreting character names like 'Meursault').");
                AddCard("2. Dual-Layer Enforcement", "• Pre-translation AI prompt injection: Injects mandatory glossary rules directly into the AI's translation prompt.\n• Post-translation regex auto-correction: Runs exact word-boundary regex over raw outputs to ensure proper nouns never slip through untranslated.");
                AddCard("3. Built-In Lore Packs", "Includes official terminology for *Project Moon's Limbus Company* (28 curated terms: N Corp., Dante, Faust, Meursault, E.G.O, Distortions, Abnormalities, Golden Bough) and *Anime/Visual Novels*.");
                AddCard("4. Custom Packs & JSON Sharing", "Click '📖 Manage Glossary Terms' to add new word pairs, create packs for any game, and Import/Export .json files to share with the gaming community.");
            }
        }

        private void RenderAutoTranslateGuide()
        {
            if (_isThai)
            {
                AddHeader("⚡ การแปลหน้าจอแบบเรียลไทม์อัตโนมัติ (Auto-Translate Overlay)", "อ่านบทสนทนาในเกมได้ต่อเนื่องโดยไม่ต้องคอยกดปุ่มลัด");
                AddCard("1. เริ่มต้นแปลอัตโนมัติ", "คลิกปุ่ม '⚡ เริ่มแปลอัตโนมัติ' ในแถบด้านข้าง หรือกดปุ่มลัด Ctrl+Shift+A จากนั้นลากกรอบครอบบริเวณกล่องข้อความหรือซับไตเติลของเกม");
                AddCard("2. ตรวจจับการเปลี่ยนประโยคแบบเรียลไทม์", "โปรแกรมจะเฝ้าดูข้อความในกรอบอย่างชาญฉลาดโดยกิน CPU ต่ำมาก เมื่อบทสนทนาเลื่อนไปประโยคใหม่ ระบบจะแปลและแสดงผลแทนที่ให้อัตโนมัติทันที");
                AddCard("3. แถบเครื่องมือควบคุมบนหน้าจอ", "จะมีแถบควบคุมลอยอยู่เหนือกรอบ:\n• ปุ่มเลือกพื้นที่ใหม่ (Retarget)\n• โหมดคลิกทะลุ (Ghost Mode) เพื่อให้คุณคลิกเมาส์เล่นเกมผ่านหน้าต่างแปลได้\n• ปรับความโปร่งใสของกล่องแปล");
                AddCard("4. เคล็ดลับสำคัญสำหรับเกมที่มี Anti-Cheat", "หากเล่นเกมอย่าง Genshin Impact, Honkai Star Rail หรือเกมบน Steam ให้เปิดโปรแกรมในฐานะผู้ดูแล (Run as Administrator) และตั้งค่าการแสดงผลในเกมเป็น 'Borderless Windowed' (หน้าต่างไร้ขอบ)");
            }
            else
            {
                AddHeader("⚡ Real-Time Auto-Translate Screen Overlay", "Continuous dialogue translation without pressing keys repeatedly.");
                AddCard("1. Starting Auto-Translate", "Click '⚡ Start Auto-Translate' in the sidebar or press Ctrl+Shift+A. Click and drag a box over your game's dialogue box or subtitle area.");
                AddCard("2. Smart Change Detection", "The service monitors screen pixels with minimal CPU usage. Whenever dialogue advances, it immediately transcribes and renders translated text directly over the monitored box.");
                AddCard("3. On-Screen Overlay Controls", "A floating mini-toolbar sits above your monitored region:\n• Retarget button: quickly reposition the monitored box\n• Ghost Mode button: makes the overlay click-through so your mouse clicks pass into the game\n• Opacity slider & button size adjustments");
                AddCard("4. Essential Anti-Cheat Game Tip", "For games with kernel anti-cheat (Genshin Impact, Honkai Star Rail, etc.), always launch The One Translator as Administrator and configure your game display mode to 'Borderless Windowed'.");
            }
        }

        private void RenderMangaGuide()
        {
            if (_isThai)
            {
                AddHeader("🎨 สตูดิโอแปลมังงะและภาพ (Manga & Comic Studio)", "ระบบลบตัวหนังสือในบอลลูนคำพูดและแทนที่คำแปลอย่างแนบเนียน");
                AddCard("1. เปิดใช้งานสตูดิโอมังงะ", "คลิกปุ่ม '📖 สตูดิโอมังงะ' ที่มุมขวาบนของโปรแกรม หรือกดปุ่มลัด Ctrl+Shift+M");
                AddCard("2. ตรวจจับบอลลูนคำพูดอัตโนมัติ", "โหลดภาพมังงะหรือคอมิกส์เข้ามา ระบบจะตรวจหาตำแหน่งบอลลูนคำพูด (Speech Bubbles) และอ่านข้อความทั้งแนวนอนและแนวตั้ง (Vertical Japanese)");
                AddCard("3. ลบตัวอักษรเดิมอย่างเนียนตา (Inpainting)", "โปรแกรมจะลบตัวหนังสือภาษาเดิมออกจากช่องคำพูด เติมพื้นหลังให้เนียนตา และจัดวางคำแปลภาษาไทยลงในบอลลูนคำพูดให้อัตโนมัติ");
                AddCard("4. แปลทีละหลายหน้า & บันทึกภาพ", "สามารถลากและวางรูปภาพทั้งตอน (Batch Pages) เข้ามา แปลทีละหน้าอย่างรวดเร็ว และกดส่งออกเป็นไฟล์รูปภาพที่แปลเสร็จแล้วได้ทันที");
            }
            else
            {
                AddHeader("🎨 Manga & Comic Studio (Google Lens Inpainting)", "Speech bubble replacement and comic book translation studio.");
                AddCard("1. Launching the Studio", "Click '📖 Manga Studio' at the top-right header or press Ctrl+Shift+M anywhere in Windows.");
                AddCard("2. Automatic Bubble Detection", "Loads comic pages and detects dialogue bubbles, reading direction, and both horizontal and vertical Japanese/Korean text.");
                AddCard("3. Bubble Inpainting & Text Fitting", "Automatically inpaints/erases original Japanese text, samples the bubble's background color, and formats the translated text neatly inside the bubble with matching typography.");
                AddCard("4. Batch Page Processing & Export", "Drop entire chapters of manga pages into the studio, navigate through pages, and export completed translated chapters with high visual quality.");
            }
        }

        private void RenderChatGuide()
        {
            if (_isThai)
            {
                AddHeader("💬 โหมดแชทและหน่วยความจำบทสนทนา (Chat Mode & Session Memory)", "สนทนากับ AI ปรึกษาเนื้อเรื่อง และระบบจำข้อมูลระยะยาว");
                AddCard("1. สลับเป็นโหมดแชท", "คลิกปุ่ม '💬 แชทกับ AI' ที่แถบด้านซ้ายบนของโปรแกรมเพื่อเข้าสู่หน้าต่างการสนทนา");
                AddCard("2. การส่งข้อความ", "พิมพ์คำถามหรือเนื้อเรื่องที่ต้องการคุย กดปุ่ม Enter เพื่อส่งข้อความ หรือกด Shift+Enter หากต้องการขึ้นบรรทัดใหม่");
                AddCard("3. ระบบสรุปความจำอัตโนมัติ (Auto Summarize)", "เมื่อสนทนากันไปนานๆ คุณสามารถคลิกปุ่ม '✨ สรุปอัตโนมัติ' เพื่อให้ AI ย่อความจำบทสนทนาหลักเก็บไว้ใน Memory ช่วยให้ AI จำเนื้อหาได้แม่นยำและไม่เปลืองโควต้าโทเคน");
                AddCard("4. จัดการแยกเซสชัน", "คลิก '🗂 จัดการเซสชัน' เพื่อสร้างห้องแชทแยกตามเกม เช่น ห้องสำหรับ Limbus Company, ห้องสำหรับถามคำศัพท์, หรือห้องทั่วไป");
            }
            else
            {
                AddHeader("💬 Chat Mode & Session Memory", "Conversational AI companion with smart memory retention.");
                AddCard("1. Switch to Chat Mode", "Click '💬 Chat' in the top-left sidebar mode switcher to open the conversation interface.");
                AddCard("2. Messaging & Multi-Line", "Type your prompt in the bottom input box. Press Enter to send, or press Shift+Enter to create a new line.");
                AddCard("3. Smart Context Memory & Auto-Summarize", "Click '✨ Auto Summarize' above the log stream to compress long chat dialogues into compact bullet points stored in session memory, preventing context window limits.");
                AddCard("4. Session Management", "Click '🗂 Manage Sessions' to create distinct chat histories for different games, study topics, or lore discussions.");
            }
        }

        private void RenderVisualsGuide()
        {
            if (_isThai)
            {
                AddHeader("🎨 การปรับแต่งธีมและภาพกราฟิก (Themes & Visual Customization)", "ปรับแต่งหน้าตาโปรแกรมให้สวยงาม ล้ำสมัย และสบายตา");
                AddCard("1. ธีมสำเร็จรูปยอดนิยม", "• ธีมป่าไม้ (Forest Tree): โทนสีเขียวธรรมชาติ บรรยากาศเงียบสงบสบายตา\n• คืนพายุฝน (Stormy Night): แสงไฟอบอุ่นในบ้านพร้อมเอฟเฟกต์ฟ้าร้องและสายฝน\n• ไซเบอร์พังก์โตเกียว (Cyberpunk Tokyo): แสงไฟนีออนชมพู-ฟ้าสะท้อนน้ำฝน\n• เวเปอร์เวฟ (Vaporwave) และ อวกาศลึก (Deep Space)");
                AddCard("2. คลื่นเสียงตามจังหวะเพลง (Sound Wave)", "ธีม Sound Wave จะตรวจจับเสียงที่เล่นอยู่ในคอมพิวเตอร์ของคุณ (เพลง, เสียงในเกม) แล้วขยับแอนิเมชันคลื่นเสียงแบบเรียลไทม์");
                AddCard("3. ความโปร่งใสสไตล์ Glassmorphism", "สามารถเปิดใช้ Card Transparency และปรับความโปร่งใสของกล่องการ์ด เพื่อให้มองเห็นพื้นหลังแอนิเมชันสวยงามทะลุผ่านกล่องควบคุมได้");
            }
            else
            {
                AddHeader("🎨 Themes & Visual Customization", "Personalize your workspace with dynamic themes and rich aesthetics.");
                AddCard("1. Curated Atmospheric Presets", "• Forest Tree: Calming deep emerald woodland with subtle sunlit foliage.\n• Stormy Night: Cozy golden cabin lighting with thunderstorm rain.\n• Cyberpunk Tokyo Rain: Vibrant magenta and cyan neon rain reflections.\n• Vaporwave & Deep Space: Retro synthwave and cosmic particle fields.");
                AddCard("2. Live Audio Sound Wave Visualizer", "The Sound Wave preset captures desktop audio in real-time, animating pulsating equalizer bars to your game music or background soundtrack.");
                AddCard("3. Glassmorphism Card Transparency", "Enable card transparency and fine-tune opacity to let animated background particles and gradients shine through the sidebar and main cards.");
            }
        }

        private void RenderShortcutsGuide()
        {
            if (_isThai)
            {
                AddHeader("⌨ ตารางปุ่มลัดและเคล็ดลับสำหรับเกมเมอร์", "รวมคีย์ลัดสำคัญทั้งหมดและการตั้งค่าเพื่อให้เล่นเกมได้อย่างราบรื่น");
                AddCard("ตารางปุ่มลัดมาตรฐาน (ปรับแต่งได้):", "• Ctrl+Shift+S : จับภาพหน้าจอเพื่อแปลภาษาทันที (Snip Translate)\n• Ctrl+Shift+A : เริ่มหรือหยุดการแปลหน้าจออัตโนมัติ (Toggle Auto-Translate)\n• Ctrl+Shift+M : เปิดสตูดิโอแปลมังงะและภาพ (Manga Studio)\n• Ctrl+Shift+H : ซ่อนหรือแสดงแถบเครื่องมือแปลอัตโนมัติ (Toggle Overlay)\n• Ctrl+Shift+C : คัดลอกข้อความคำแปลล่าสุดเข้า Clipboard\n• ESC : ยกเลิกการครอบภาพหน้าจอ");
                AddCard("🎮 เคล็ดลับสำคัญสำหรับเกมเมอร์ (Genshin, Honkai, Visual Novels):", "1. รันโปรแกรมในฐานะผู้ดูแล (Run as Administrator): เกมที่มีระบบ Anti-Cheat ระดับเคอร์เนลอาจบล็อกไม่ให้โปรแกรมอื่นจับภาพหน้าจอได้ การเปิดในฐานะผู้ดูแลจะแก้ปัญหานี้ได้อย่างสมบูรณ์\n\n2. ตั้งค่าหน้าจอเกมเป็น 'Borderless Windowed' (หน้าต่างไร้ขอบ): หลีกเลี่ยงโหมด Exclusive Fullscreen เพื่อให้กล่องข้อความแปลและแถบเครื่องมือลอยอยู่เหนือเกมได้ราบรื่นโดยเกมไม่พับจอ");
            }
            else
            {
                AddHeader("⌨ Shortcuts Cheat Sheet & Gaming Tips", "All essential hotkeys and critical configurations for gamers.");
                AddCard("Default Global Shortcuts (Fully Customizable):", "• Ctrl+Shift+S : Snip and translate any region on screen\n• Ctrl+Shift+A : Toggle Real-Time Auto-Translate monitoring\n• Ctrl+Shift+M : Open Manga & Image Lens Studio\n• Ctrl+Shift+H : Toggle Auto-Translate overlay visibility\n• Ctrl+Shift+C : Copy the most recent translation to clipboard\n• ESC : Cancel active screen snipping");
                AddCard("🎮 Critical Gaming Configuration (Anti-Cheat & Fullscreen):", "1. Run as Administrator: Games with kernel-level anti-cheat (Genshin Impact, Honkai Star Rail, Steam anti-cheat) can restrict screen capture access. Running The One Translator as Administrator completely fixes this.\n\n2. Use 'Borderless Windowed' Display Mode: Always configure your game to Borderless Windowed rather than Exclusive Fullscreen so floating overlays render smoothly without minimizing the game.");
            }
        }
    }
}
