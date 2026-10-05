using System;
using System.Collections.Generic;

namespace TheOneTranslator.Services
{
    public class LocalizationService
    {
        public static LocalizationService Instance { get; private set; } = new(null);

        private readonly ConfigService? _configService;
        private string _currentLanguage = "en"; // "en" | "th"

        public string CurrentLanguage
        {
            get => _currentLanguage;
            set
            {
                string norm = value == "th" ? "th" : "en";
                if (_currentLanguage != norm)
                {
                    _currentLanguage = norm;
                    if (_configService?.Config != null)
                    {
                        _configService.Config.UiLanguage = norm;
                        _configService.SaveConfig();
                    }
                    LanguageChanged?.Invoke();
                }
            }
        }

        public bool IsThai => _currentLanguage == "th";

        public event Action? LanguageChanged;

        private readonly Dictionary<string, string> _thStrings = new(StringComparer.OrdinalIgnoreCase)
        {
            // Titlebar & Top Controls
            { "App_Title", "The One Translator v.5 โดย Solyer" },
            { "Manga_Studio", "📖 สตูดิโอมังงะ" },
            { "Manga_Studio_Tooltip", "เปิดสตูดิโอแปลมังงะและภาพ (Google Lens overlay, ลบตัวหนังสือในบอลลูน, แปลทีละหลายหน้า)" },
            { "Lang_Toggle", "🌐 ไทย" },
            { "Lang_Toggle_Tooltip", "คลิกเพื่อสลับภาษาเมนู (English / ภาษาไทย)" },

            // Mode Badge & Switches
            { "Mode_Simple_Badge", "🟢 โหมดง่าย (SIMPLE)" },
            { "Mode_Pro_Badge", "⚡ โหมดโปร (PRO)" },
            { "Switch_To_Pro", "⚙ สลับเป็นโหมดโปร" },
            { "Switch_To_Simple", "✨ สลับเป็นโหมดง่าย" },
            { "Mode_Translate", "🔤 แปลภาษา" },
            { "Mode_Chat", "💬 แชทกับ AI" },

            // 1-Click Free Setup Wizard
            { "Quick_Setup_Title", "✨ ติดตั้ง AI ฟรี 100%" },
            { "Quick_Setup_Desc", "ขอรับคีย์ API ฟรีของ Google Gemini ได้ใน 30 วินาที เพื่อการแปลบทสนทนาและเนื้อเรื่องเกมที่ฉลาดล้ำ (ไม่ต้องใช้บัตรเครดิต ฟรี 1,500 ครั้ง/วัน)" },
            { "Quick_Setup_Get_Key", "1. ขอรับคีย์ฟรีจาก Google ↗" },
            { "Quick_Setup_Placeholder", "วางคีย์ AI Studio ที่นี่..." },
            { "Quick_Setup_Activate", "⚡ เปิดใช้งาน" },
            { "Quick_Setup_Testing", "⏳ กำลังทดสอบ..." },
            { "Quick_Setup_Success", "✅ Gemini AI พร้อมใช้งาน!" },

            // Translation Engine (Simple Mode)
            { "Engine_Header", "เอนจินการแปลภาษา" },
            { "Engine_Free_Web", "⚡ เว็บแปลฟรีทันที (ไม่ต้องมีคีย์)" },
            { "Engine_Change", "เปลี่ยน" },

            // Pro Provider Settings
            { "Pro_Provider_Header", "ผู้ให้บริการ AI" },
            { "Pro_Model_Header", "โมเดล AI" },
            { "Pro_Key_Header", "คีย์ API" },
            { "Pro_Save_Key", "💾 บันทึกคีย์" },
            { "Pro_Ping", "⚡ ทดสอบปิง" },
            { "Pro_Providers_Btn", "⚙ จัดการผู้ให้บริการ" },

            // AI Vision OCR
            { "Vision_Header", "AI วิชั่นอ่านภาพ (OCR)" },
            { "Vision_Desc_On", "เปิด • AI วิชั่น (อ่านภาษาไทย & ทุกฟอนต์)" },
            { "Vision_Desc_Off", "ปิด • ใช้ Windows OCR ท้องถิ่น" },
            { "Vision_Btn_On", "เปิด" },
            { "Vision_Btn_Off", "ปิด" },
            { "Vision_Tooltip", "เปิด/ปิด AI Vision OCR: เมื่อเปิด จะอ่านฟอนต์เกมแฟนตาซี ลายมือ ภาษาไทย และภาษาญี่ปุ่นได้อย่างแม่นยำ เมื่อปิดจะใช้ Windows OCR เร็ว 50ms" },

            // Target Language & Hotkey
            { "Target_Lang_Header", "ภาษาปลายทาง" },
            { "Btn_Add_Lang", "+ เพิ่มภาษา" },
            { "Hotkey_Header", "ปุ่มลัดสากล" },
            { "Btn_Change_Hotkey", "⌨ เปลี่ยนปุ่ม" },
            { "Btn_Snip_Now", "🎯 เริ่มจับภาพแปลทันที" },
            { "Hotkey_Hint_Prefix", "ปุ่มลัด: " },
            { "Hotkey_Active", "(ใช้งานได้)" },
            { "Hotkey_Failed", "(ปุ่มนี้ถูกโปรแกรมอื่นใช้อยู่)" },

            // Lore Glossary
            { "Glossary_Header", "📖 พจนานุกรมเนื้อเรื่อง (GLOSSARY)" },
            { "Glossary_Active", "เปิดใช้" },
            { "Glossary_Manage", "📖 จัดการคำศัพท์เฉพาะ" },
            { "Glossary_Active_Log", "📖 เปิดใช้งานพจนานุกรมเนื้อเรื่องแล้ว" },
            { "Glossary_Disabled_Log", "📖 ปิดการใช้งานพจนานุกรมเนื้อเรื่อง" },

            // Prompts & Timeout
            { "Prompt_Style_Header", "สไตล์คำสั่ง (PROMPT)" },
            { "Btn_Edit_Prompts", "✏ แก้ไขคำสั่ง" },
            { "Timeout_Header", "หมดเวลาเชื่อมต่อ" },
            { "Show_Response_Time", "⏱️ แสดงเวลาตอบสนอง" },
            { "Show_Response_Time_Tooltip", "แสดงเวลาที่ใช้ตั้งแต่เริ่มส่งคำขอจนแสดงผลลัพธ์ (เช่น ⏱️ 1.24s)" },
            { "Manga_Prompt_Label", "คำสั่ง:" },
            { "Manga_Prompt_Tooltip", "เลือกสไตล์คำสั่งการแปล (บุคลิกตัวละคร/น้ำเสียง/พจนานุกรม) สำหรับมังงะสตูดิโอ" },
            { "Manga_Prompt_Edit_Tooltip", "แก้ไขหรือสร้างชุดคำสั่งแปลภาษาใหม่" },

            // Auto-Translate Section
            { "Auto_Translate_Header", "แปลหน้าจออัตโนมัติ" },
            { "Auto_Interval_Label", "ความถี่:" },
            { "Auto_Button_Size", "ขนาดแถบเครื่องมือ:" },
            { "Btn_Start_Auto", "⚡ เริ่มแปลอัตโนมัติ" },
            { "Btn_Stop_Auto", "⏹ หยุดแปลอัตโนมัติ" },
            { "Auto_Retarget", "🎯 เลือกพื้นที่ใหม่" },
            { "Auto_Status_Active", "กำลังตรวจสอบการเปลี่ยนแปลงข้อความ..." },

            // Chat Mode Settings
            { "Active_Session_Header", "เซสชันที่ใช้งาน" },
            { "Btn_Manage_Sessions", "🗂 จัดการเซสชัน" },
            { "Session_Memory_Header", "ความจำบริบทของเซสชัน" },
            { "Btn_Save_Memory", "💾 บันทึกความจำ" },

            // Bottom Quick Actions
            { "Quick_Visuals", "🎨 ธีมและภาพ" },
            { "Quick_Glossary", "📖 พจนานุกรม" },
            { "Quick_Context", "⚙ บริบท" },
            { "Quick_Guide", "📖 คู่มือใช้งาน" },

            // Main Content Area Header
            { "Status_Ready", "พร้อมใช้งาน" },
            { "Status_Cancelled", "ยกเลิกแล้ว" },
            { "Status_Translating", "กำลังแปลภาษา..." },
            { "Status_Vision_Translating", "กำลังแปลด้วย AI วิชั่น..." },
            { "Status_Reading_Ocr", "กำลังอ่านข้อความ OCR..." },
            { "Status_Ai_Vision_Ocr", "AI กำลังอ่านตัวอักษรในภาพ..." },
            { "Status_Ai_Thinking", "AI กำลังคิด..." },
            { "Status_Cancelling", "กำลังยกเลิก..." },
            { "Btn_Cancel", "⏹ ยกเลิก" },

            // Log Actions & Tooltips
            { "Log_Auto_Scroll", "เลื่อนอัตโนมัติ" },
            { "Log_Clear", "🗑 ล้างประวัติ" },
            { "Log_Copy_Last", "📋 คัดลอกล่าสุด" },
            { "Log_Auto_Summarize", "✨ สรุปอัตโนมัติ" },

            // Chat Input & Drag and Drop
            { "Chat_Input_Placeholder", "พิมพ์ข้อความที่นี่... (กด Enter เพื่อส่ง, Shift+Enter ขึ้นบรรทัดใหม่)" },
            { "Btn_Send", "ส่ง ➔" },
            { "Drag_Drop_Hint", "💡 เคล็ดลับ: ลากและวางรูปภาพ (.png, .jpg, .webp) ลงในโปรแกรมเพื่อแปลได้ทันที" },

            // Overlay HUD
            { "Hud_Copy", "คัดลอก" },
            { "Hud_Pin", "ตรึงหน้าต่าง" },
            { "Hud_Close", "ปิด" },

            // Log Notifications
            { "Log_Welcome", "The One Translator v.5 (.NET 10 WPF Edition) พร้อมใช้งาน" },
            { "Log_Snip_Hint", "กดปุ่ม [{0}] เพื่อครอบภาพและแปลส่วนใดก็ได้บนหน้าจอ" },
            { "Log_Fallback_Free", "ℹ️ ตรวจพบว่ายังไม่ได้ตั้งค่าคีย์ API ระบบจะสลับไปใช้ 'เว็บแปลฟรีทันที' ให้โดยอัตโนมัติ" },
            { "Log_Cancelled_User", "⏹ การแปลถูกยกเลิกโดยผู้ใช้" }
        };

        public LocalizationService(ConfigService? configService)
        {
            _configService = configService;
            if (_configService?.Config != null && !string.IsNullOrEmpty(_configService.Config.UiLanguage))
            {
                _currentLanguage = _configService.Config.UiLanguage == "th" ? "th" : "en";
            }
            Instance = this;
        }

        public string T(string key, string fallback = "")
        {
            if (IsThai && _thStrings.TryGetValue(key, out string? val))
            {
                return val;
            }
            return !string.IsNullOrEmpty(fallback) ? fallback : key;
        }

        public void ToggleLanguage()
        {
            CurrentLanguage = CurrentLanguage == "en" ? "th" : "en";
        }
    }
}
