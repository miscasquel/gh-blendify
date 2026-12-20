// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Blendify
{
    /// <summary>Maps WinForms/physical input state onto keymap types and display names.</summary>
    internal static class InputMapping
    {
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        public static Modifiers ToModifiers(Keys keys)
        {
            Modifiers modifiers = Modifiers.None;
            if ((keys & Keys.Control) != Keys.None) modifiers |= Modifiers.Control;
            if ((keys & Keys.Shift) != Keys.None) modifiers |= Modifiers.Shift;
            if ((keys & Keys.Alt) != Keys.None) modifiers |= Modifiers.Alt;
            return modifiers;
        }

        public static GestureButton ToGestureButton(MouseButtons button) => button switch
        {
            MouseButtons.Left => GestureButton.Left,
            MouseButtons.Middle => GestureButton.Middle,
            MouseButtons.Right => GestureButton.Right,
            _ => GestureButton.None,
        };

        public static bool IsKeyDown(int virtualKey)
            => InputChord.IsValidKey(virtualKey) && (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

        public static Modifiers GetHeldModifiers()
        {
            var modifiers = ToModifiers(Control.ModifierKeys);
            if ((GetAsyncKeyState(0x10) & 0x8000) != 0) modifiers |= Modifiers.Shift;
            if ((GetAsyncKeyState(0x11) & 0x8000) != 0) modifiers |= Modifiers.Control;
            if ((GetAsyncKeyState(0x12) & 0x8000) != 0) modifiers |= Modifiers.Alt;
            return modifiers;
        }

        public static InputChord? ShortcutChord(Keys keys)
        {
            Keys key = keys & Keys.KeyCode;
            if (key == Keys.None) return null;
            return InputChord.Create(GestureButton.None, ToModifiers(keys), new[] { (int)key });
        }

        public static string Describe(InputChord chord)
        {
            if (!chord.IsBound) return "Unbound";
            var parts = new List<string>();
            if ((chord.Modifiers & Modifiers.Control) != Modifiers.None) parts.Add("Ctrl");
            if ((chord.Modifiers & Modifiers.Shift) != Modifiers.None) parts.Add("Shift");
            if ((chord.Modifiers & Modifiers.Alt) != Modifiers.None) parts.Add("Alt");
            if (chord.KeyCodes.Length > 0)
                foreach (string code in chord.KeyCodes.Split(','))
                    if (int.TryParse(code, out int vk)) parts.Add(KeyName(vk));
            if (chord.Button == GestureButton.Left) parts.Add("LMB");
            else if (chord.Button == GestureButton.Middle) parts.Add("MMB");
            else if (chord.Button == GestureButton.Right) parts.Add("RMB");
            return string.Join("+", parts);
        }

        private static string KeyName(int virtualKey)
        {
            Keys key = (Keys)virtualKey;
            if (key >= Keys.D0 && key <= Keys.D9) return ((int)(key - Keys.D0)).ToString();
            return key.ToString();
        }
    }
}
