// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Blendify
{
    /// <summary>Virtual-key tokens used to persist and display keyboard inputs.</summary>
    internal static class ChordKeys
    {
        private static readonly Dictionary<string, int> NamedKeys = CreateNamedKeys();
        private static readonly Dictionary<int, string> NamesByCode = CreateReverseNames();

        public static string[] Split(string keyTokens)
            => string.IsNullOrEmpty(keyTokens) ? Array.Empty<string>() : keyTokens.Split('+');

        private static bool IsModifierKey(int virtualKey)
        {
            switch (virtualKey)
            {
                case 0x10: // Shift
                case 0x11: // Control
                case 0x12: // Alt
                case 0x5B: // Left Windows
                case 0x5C: // Right Windows
                case 0xA0: // Left Shift
                case 0xA1: // Right Shift
                case 0xA2: // Left Control
                case 0xA3: // Right Control
                case 0xA4: // Left Alt
                case 0xA5: // Right Alt
                    return true;
                default:
                    return false;
            }
        }

        public static bool IsValidKey(int virtualKey)
            => virtualKey > 0 && virtualKey < 255 && !IsModifierKey(virtualKey);

        public static bool TryParse(string token, out int virtualKey)
        {
            virtualKey = 0;
            if (string.IsNullOrWhiteSpace(token))
                return false;
            token = token.Trim();
            if (NamedKeys.TryGetValue(token, out virtualKey))
                return true;

            if (token.Length == 1)
            {
                char c = char.ToUpperInvariant(token[0]);
                if (c >= 'A' && c <= 'Z')
                {
                    virtualKey = c;
                    return true;
                }
                if (c >= '0' && c <= '9')
                {
                    virtualKey = 0x30 + (c - '0');
                    return true;
                }
            }

            if ((token[0] == 'F' || token[0] == 'f')
                && int.TryParse(token.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out int function)
                && function >= 1 && function <= 24)
            {
                virtualKey = 0x70 + function - 1;
                return true;
            }

            if (token.StartsWith("VK", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(token.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out int code)
                && IsValidKey(code))
            {
                virtualKey = code;
                return true;
            }
            return false;
        }

        private static string Token(int virtualKey)
        {
            if (virtualKey >= 'A' && virtualKey <= 'Z')
                return ((char)virtualKey).ToString();
            if (virtualKey >= 0x30 && virtualKey <= 0x39)
                return ((char)virtualKey).ToString();
            if (virtualKey >= 0x70 && virtualKey <= 0x87)
                return "F" + (virtualKey - 0x70 + 1).ToString(CultureInfo.InvariantCulture);
            if (NamesByCode.TryGetValue(virtualKey, out string name))
                return name;
            return "VK" + virtualKey.ToString(CultureInfo.InvariantCulture);
        }

        public static string Canonical(IEnumerable<int> virtualKeys)
        {
            if (virtualKeys == null)
                return string.Empty;
            var codes = new List<int>();
            foreach (int virtualKey in virtualKeys)
            {
                if (IsValidKey(virtualKey) && !codes.Contains(virtualKey))
                    codes.Add(virtualKey);
            }
            if (codes.Count == 0)
                return string.Empty;
            codes.Sort();
            var tokens = new List<string>(codes.Count);
            foreach (int virtualKey in codes)
                tokens.Add(Token(virtualKey));
            return string.Join("+", tokens);
        }

        private static Dictionary<string, int> CreateNamedKeys()
        {
            return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["Backspace"] = 0x08,
                ["Tab"] = 0x09,
                ["Enter"] = 0x0D,
                ["Escape"] = 0x1B,
                ["Space"] = 0x20,
                ["PageUp"] = 0x21,
                ["PageDown"] = 0x22,
                ["End"] = 0x23,
                ["Home"] = 0x24,
                ["LeftArrow"] = 0x25,
                ["UpArrow"] = 0x26,
                ["RightArrow"] = 0x27,
                ["DownArrow"] = 0x28,
                ["Insert"] = 0x2D,
                ["Delete"] = 0x2E,
                ["Semicolon"] = 0xBA,
                ["Equals"] = 0xBB,
                ["Comma"] = 0xBC,
                ["Minus"] = 0xBD,
                ["Period"] = 0xBE,
                ["Slash"] = 0xBF,
                ["Tilde"] = 0xC0,
                ["LeftBracket"] = 0xDB,
                ["Backslash"] = 0xDC,
                ["RightBracket"] = 0xDD,
                ["Quote"] = 0xDE,
            };
        }

        private static Dictionary<int, string> CreateReverseNames()
        {
            var result = new Dictionary<int, string>();
            foreach (var pair in NamedKeys)
                result[pair.Value] = pair.Key;
            return result;
        }
    }

}
