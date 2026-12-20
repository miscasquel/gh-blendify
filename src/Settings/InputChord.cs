// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
namespace Blendify
{
    [Flags]
    internal enum Modifiers { None = 0, Control = 1, Shift = 2, Alt = 4 }
    internal enum GestureButton { None = 0, Left, Middle, Right }
    /// <summary>Modifiers, any keyboard keys and at most one mouse button.</summary>
    internal readonly record struct InputChord
    {
        internal const Modifiers ModifierMask = Modifiers.Control | Modifiers.Shift | Modifiers.Alt;
        public GestureButton Button { get; init; }
        public Modifiers Modifiers { get; init; }
        public string KeyCodes { get; init; }
        public InputChord(GestureButton button, Modifiers modifiers) : this(button, modifiers, "") { }
        private InputChord(GestureButton button, Modifiers modifiers, string keyCodes)
        {
            Button = button;
            Modifiers = modifiers & ModifierMask;
            KeyCodes = keyCodes ?? "";
        }
        public static InputChord Unbound => new InputChord(GestureButton.None, Modifiers.None);
        public static InputChord Create(GestureButton button, Modifiers modifiers, IEnumerable<int> virtualKeys)
        {
            var codes = new List<int>();
            if (virtualKeys != null)
                foreach (int key in virtualKeys)
                    if (IsValidKey(key) && !codes.Contains(key)) codes.Add(key);
            codes.Sort();
            var text = new StringBuilder();
            foreach (int key in codes)
            {
                if (text.Length > 0) text.Append(',');
                text.Append(key.ToString(CultureInfo.InvariantCulture));
            }
            return new InputChord(button, modifiers, text.ToString());
        }
        public bool IsBound => Button != GestureButton.None || KeyCodes.Length > 0;
        public GestureButton RequiredButton
            => Button != GestureButton.None ? Button : IsBound ? GestureButton.Left : GestureButton.None;
        public int KeyCount => ParseKeys().Length;
        public bool Matches(GestureButton button, Modifiers modifiers, Func<int, bool> isKeyDown)
        {
            if (!IsBound || Modifiers != (modifiers & ModifierMask)) return false;
            int[] keys = ParseKeys();
            foreach (int key in keys)
                if (isKeyDown == null || !isKeyDown(key)) return false;
            if (Button != GestureButton.None) return Button == button;
            return keys.Length > 0 && button == GestureButton.Left;
        }
        public bool TryValidate(out string error)
        {
            error = null;
            if (Modifiers != (Modifiers & ModifierMask)) { error = "Unsupported modifier key."; return false; }
            if (KeyCodes.Length > 0 && ParseKeys().Length != KeyCodes.Split(',').Length)
            { error = "Unsupported key."; return false; }
            if (Button < GestureButton.None || Button > GestureButton.Right)
            { error = "Unsupported mouse button."; return false; }
            if (!IsBound && Modifiers != Modifiers.None)
            { error = "Include a key or mouse button."; return false; }
            return true;
        }
        private int[] ParseKeys()
        {
            if (KeyCodes.Length == 0) return Array.Empty<int>();
            string[] parts = KeyCodes.Split(',');
            var keys = new List<int>(parts.Length);
            foreach (string part in parts)
                if (int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int key)
                    && IsValidKey(key)) keys.Add(key);
            return keys.ToArray();
        }
        internal static bool IsValidKey(int virtualKey)
        {
            if (virtualKey <= 0 || virtualKey >= 255) return false;
            switch (virtualKey)
            {
                case 0x10: case 0x11: case 0x12: case 0x5B: case 0x5C:
                case 0xA0: case 0xA1: case 0xA2: case 0xA3: case 0xA4: case 0xA5:
                    return false;
                default:
                    return true;
            }
        }
        public override string ToString()
            => !IsBound ? "None" : Button + "|" + Modifiers + "|" + KeyCodes;
        public static bool TryParse(string text, out InputChord chord)
        {
            chord = Unbound;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string trimmed = text.Trim();
            if (trimmed.Equals("None", StringComparison.OrdinalIgnoreCase)) return true;
            string[] parts = trimmed.Split('|');
            if (parts.Length != 3) return false;
            if (!Enum.TryParse(parts[0], true, out GestureButton button)) return false;
            Modifiers modifiers = Modifiers.None;
            if (parts[1].Length > 0 && !Enum.TryParse(parts[1], true, out modifiers)) return false;
            var value = new InputChord(button, modifiers, parts[2].Trim());
            if (!value.TryValidate(out _)) return false;
            chord = value;
            return true;
        }
    }
}
