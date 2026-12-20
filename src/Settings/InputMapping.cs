// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Blendify
{
    /// <summary>Maps WinForms and physical input state onto the keymap types.</summary>
    internal static class InputMapping
    {
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        private static Modifiers ToModifiers(Keys keys)
        {
            Modifiers modifiers = Modifiers.None;
            if ((keys & Keys.Control) != Keys.None)
                modifiers |= Modifiers.Control;
            if ((keys & Keys.Shift) != Keys.None)
                modifiers |= Modifiers.Shift;
            if ((keys & Keys.Alt) != Keys.None)
                modifiers |= Modifiers.Alt;
            return modifiers;
        }

        public static GestureButton ToGestureButton(MouseButtons button)
        {
            switch (button)
            {
                case MouseButtons.Left:
                    return GestureButton.Left;
                case MouseButtons.Middle:
                    return GestureButton.Middle;
                case MouseButtons.Right:
                    return GestureButton.Right;
                default:
                    return GestureButton.None;
            }
        }

        public static bool IsKeyDown(int virtualKey)
            => ChordKeys.IsValidKey(virtualKey) && IsRawKeyDown(virtualKey);

        public static InputChord? ShortcutChord(Keys keys)
        {
            Keys key = keys & Keys.KeyCode;
            if (key == Keys.None)
                return null;
            return InputChord.Create(
                GestureButton.None,
                ToModifiers(keys),
                new[] { (int)key });
        }

        public static Modifiers GetHeldModifiers()
        {
            var modifiers = ToModifiers(Control.ModifierKeys);
            if (IsRawKeyDown(0x10))
                modifiers |= Modifiers.Shift;
            if (IsRawKeyDown(0x11))
                modifiers |= Modifiers.Control;
            if (IsRawKeyDown(0x12))
                modifiers |= Modifiers.Alt;
            return modifiers;
        }

        private static bool IsRawKeyDown(int virtualKey)
            => virtualKey > 0 && virtualKey < 255
                && (GetAsyncKeyState(virtualKey) & 0x8000) != 0;
    }
}
