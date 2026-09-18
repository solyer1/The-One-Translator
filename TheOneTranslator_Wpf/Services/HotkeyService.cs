using System;
using System.Collections.Generic;
using System.Windows.Input;
using System.Windows.Interop;
using TheOneTranslator.Core;

namespace TheOneTranslator.Services
{
    public class HotkeyService : IDisposable
    {
        private readonly IntPtr _hWnd;
        private readonly HwndSource? _source;
        private readonly Dictionary<int, Action> _hotkeyActions = new();
        private int _currentId = 9000;

        public HotkeyService(IntPtr hWnd)
        {
            _hWnd = hWnd;
            _source = HwndSource.FromHwnd(hWnd);
            _source?.AddHook(HwndHook);
        }

        private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (_hotkeyActions.TryGetValue(id, out var action))
                {
                    action.Invoke();
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }

        public int Register(string keyGestureString, Action action)
        {
            if (string.IsNullOrWhiteSpace(keyGestureString)) return 0;

            uint modifiers = NativeMethods.MOD_NOREPEAT;
            Key key = Key.None;

            string[] parts = keyGestureString.Split(new[] { '+', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts)
            {
                string p = part.Trim().ToLowerInvariant();
                if (p == "ctrl" || p == "control") modifiers |= NativeMethods.MOD_CONTROL;
                else if (p == "alt") modifiers |= NativeMethods.MOD_ALT;
                else if (p == "shift") modifiers |= NativeMethods.MOD_SHIFT;
                else if (p == "win" || p == "windows") modifiers |= NativeMethods.MOD_WIN;
                else
                {
                    if (Enum.TryParse<Key>(part, true, out var parsedKey))
                    {
                        key = parsedKey;
                    }
                    else if (part.Length == 1)
                    {
                        char c = char.ToUpperInvariant(part[0]);
                        if (c >= 'A' && c <= 'Z')
                        {
                            key = (Key)((int)Key.A + (c - 'A'));
                        }
                        else if (c >= '0' && c <= '9')
                        {
                            key = (Key)((int)Key.D0 + (c - '0'));
                        }
                    }
                }
            }

            if (key == Key.None) return 0;

            int virtualKey = KeyInterop.VirtualKeyFromKey(key);
            int id = ++_currentId;

            if (NativeMethods.RegisterHotKey(_hWnd, id, modifiers, (uint)virtualKey))
            {
                _hotkeyActions[id] = action;
                return id;
            }

            return 0;
        }

        public void Unregister(int id)
        {
            if (id > 0 && _hotkeyActions.ContainsKey(id))
            {
                NativeMethods.UnregisterHotKey(_hWnd, id);
                _hotkeyActions.Remove(id);
            }
        }

        public void UnregisterAll()
        {
            foreach (var id in _hotkeyActions.Keys)
            {
                NativeMethods.UnregisterHotKey(_hWnd, id);
            }
            _hotkeyActions.Clear();
        }

        public void Dispose()
        {
            UnregisterAll();
            _source?.RemoveHook(HwndHook);
        }
    }
}
