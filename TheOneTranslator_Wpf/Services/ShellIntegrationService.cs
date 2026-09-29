using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TheOneTranslator.Services
{
    public static class ShellIntegrationService
    {
        [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        private const uint SHCNE_ASSOCCHANGED = 0x08000000;
        private const uint SHCNF_IDLIST = 0x0000;

        public static readonly string[] SupportedExtensions = new[]
        {
            ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".tiff", ".tif", ".jfif"
        };

        public static bool IsImageFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            try
            {
                string ext = Path.GetExtension(path);
                return SupportedExtensions.Any(e => e.Equals(ext, StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                return false;
            }
        }

        public static bool Register(string? exePath = null)
        {
            try
            {
                exePath ??= Environment.ProcessPath;
                if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
                {
                    // Fallback to current domain
                    exePath = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\') + "\\TheOneTranslator.exe";
                }

                if (!File.Exists(exePath))
                {
                    return false;
                }

                string exeName = Path.GetFileName(exePath); // "TheOneTranslator.exe"
                string quotedExe = $"\"{exePath}\"";
                string openCommand = $"\"{exePath}\" \"%1\"";

                // 1. Register in HKCU\Software\Classes\Applications\<exeName>
                using (var appKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\Applications\{exeName}"))
                {
                    if (appKey != null)
                    {
                        appKey.SetValue("FriendlyAppName", "The One Translator");
                        appKey.SetValue("ApplicationCompany", "Solyer");

                        using (var iconKey = appKey.CreateSubKey("DefaultIcon"))
                        {
                            iconKey?.SetValue("", $"{quotedExe},0");
                        }

                        using (var supportedKey = appKey.CreateSubKey("SupportedTypes"))
                        {
                            if (supportedKey != null)
                            {
                                foreach (var ext in SupportedExtensions)
                                {
                                    supportedKey.SetValue(ext, "");
                                }
                            }
                        }

                        using (var cmdKey = appKey.CreateSubKey(@"shell\open\command"))
                        {
                            cmdKey?.SetValue("", openCommand);
                        }
                    }
                }

                // 2. Register Windows Explorer direct context menu for all images
                // HKCU\Software\Classes\SystemFileAssociations\image\shell\TheOneTranslatorStudio
                using (var sfaKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\SystemFileAssociations\image\shell\TheOneTranslatorStudio"))
                {
                    if (sfaKey != null)
                    {
                        sfaKey.SetValue("", "Translate in Manga Studio");
                        sfaKey.SetValue("Icon", $"{quotedExe},0");

                        using (var sfaCmdKey = sfaKey.CreateSubKey("command"))
                        {
                            sfaCmdKey?.SetValue("", openCommand);
                        }
                    }
                }

                // 3. Register in Explorer FileExts OpenWithList & OpenWithProgids for each supported extension
                foreach (var ext in SupportedExtensions)
                {
                    try
                    {
                        using var fileExtKey = Registry.CurrentUser.CreateSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{ext}\OpenWithList");
                        if (fileExtKey != null)
                        {
                            // Check if exe is already assigned a letter
                            string? assignedLetter = null;
                            var valueNames = fileExtKey.GetValueNames();
                            foreach (var name in valueNames)
                            {
                                if (name.Equals("MRUList", StringComparison.OrdinalIgnoreCase)) continue;
                                var val = fileExtKey.GetValue(name)?.ToString();
                                if (string.Equals(val, exeName, StringComparison.OrdinalIgnoreCase))
                                {
                                    assignedLetter = name;
                                    break;
                                }
                            }

                            if (assignedLetter == null)
                            {
                                // Find an available letter (a-z)
                                for (char c = 'a'; c <= 'z'; c++)
                                {
                                    string s = c.ToString();
                                    if (!valueNames.Contains(s, StringComparer.OrdinalIgnoreCase))
                                    {
                                        assignedLetter = s;
                                        fileExtKey.SetValue(assignedLetter, exeName);
                                        break;
                                    }
                                }
                            }

                            if (assignedLetter != null)
                            {
                                string mru = fileExtKey.GetValue("MRUList")?.ToString() ?? "";
                                string cleanedMru = mru.Replace(assignedLetter, "");
                                fileExtKey.SetValue("MRUList", assignedLetter + cleanedMru);
                            }
                        }

                        using var progidsKey = Registry.CurrentUser.CreateSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{ext}\OpenWithProgids");
                        progidsKey?.SetValue($"Applications\\{exeName}", Array.Empty<byte>(), RegistryValueKind.None);
                    }
                    catch { }
                }

                // Notify shell that associations have changed
                SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to register shell integration: {ex.Message}");
                return false;
            }
        }

        public static bool Unregister()
        {
            try
            {
                string exeName = "TheOneTranslator.exe";

                // Remove Applications entry
                try { Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\Applications\{exeName}", false); } catch { }

                // Remove SystemFileAssociations entry
                try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\SystemFileAssociations\image\shell\TheOneTranslatorStudio", false); } catch { }

                // Remove from OpenWithList
                foreach (var ext in SupportedExtensions)
                {
                    try
                    {
                        using var fileExtKey = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{ext}\OpenWithList", true);
                        if (fileExtKey != null)
                        {
                            var names = fileExtKey.GetValueNames();
                            foreach (var name in names)
                            {
                                if (name.Equals("MRUList", StringComparison.OrdinalIgnoreCase)) continue;
                                var val = fileExtKey.GetValue(name)?.ToString();
                                if (string.Equals(val, exeName, StringComparison.OrdinalIgnoreCase))
                                {
                                    fileExtKey.DeleteValue(name, false);
                                    string mru = fileExtKey.GetValue("MRUList")?.ToString() ?? "";
                                    fileExtKey.SetValue("MRUList", mru.Replace(name, ""));
                                    break;
                                }
                            }
                        }

                        using var progidsKey = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{ext}\OpenWithProgids", true);
                        progidsKey?.DeleteValue($"Applications\\{exeName}", false);
                    }
                    catch { }
                }

                SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
