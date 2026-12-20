// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;

namespace Blendify
{
    [Flags]
    internal enum Modifiers
    {
        None = 0,
        Control = 1,
        Shift = 2,
        Alt = 4,
    }

    internal enum GestureButton
    {
        None = 0,
        Left,
        Middle,
        Right,
    }

    internal enum GestureAction
    {
        PanCanvas,
        InsertRelay,
        CutWires,
    }

    /// <summary>Virtual-key tokens used to persist and display keyboard inputs.</summary>
    internal static class ChordKeys
    {
        private static readonly Dictionary<string, int> NamedKeys = CreateNamedKeys();
        private static readonly Dictionary<int, string> NamesByCode = CreateReverseNames();

        public static string[] Split(string keyTokens)
            => string.IsNullOrEmpty(keyTokens) ? Array.Empty<string>() : keyTokens.Split('+');

        public static bool IsModifierKey(int virtualKey)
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

        public static string Token(int virtualKey)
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
            var names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["Backspace"] = 0x08,
                ["Tab"] = 0x09,
                ["Enter"] = 0x0D,
                ["Pause"] = 0x13,
                ["CapsLock"] = 0x14,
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
                ["PrintScreen"] = 0x2C,
                ["Insert"] = 0x2D,
                ["Delete"] = 0x2E,
                ["Multiply"] = 0x6A,
                ["Add"] = 0x6B,
                ["Separator"] = 0x6C,
                ["Subtract"] = 0x6D,
                ["Decimal"] = 0x6E,
                ["Divide"] = 0x6F,
                ["NumLock"] = 0x90,
                ["ScrollLock"] = 0x91,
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
            for (int i = 0; i <= 9; i++)
                names["Numpad" + i] = 0x60 + i;
            return names;
        }

        private static Dictionary<int, string> CreateReverseNames()
        {
            var result = new Dictionary<int, string>();
            foreach (var pair in NamedKeys)
            {
                if (!result.ContainsKey(pair.Value))
                    result[pair.Value] = pair.Key;
            }
            return result;
        }
    }

    /// <summary>
    /// A binding made of optional modifiers, any number of keyboard keys and one optional
    /// mouse button. Keyboard-only bindings act while the chord is held during a left drag.
    /// </summary>
    internal readonly record struct InputChord
    {
        internal const Modifiers ModifierMask = Modifiers.Control | Modifiers.Shift | Modifiers.Alt;

        public GestureButton Button { get; init; }

        public Modifiers Modifiers { get; init; }

        public string KeyTokens { get; init; }

        public InputChord(GestureButton button, Modifiers modifiers)
            : this(button, modifiers, string.Empty)
        {
        }

        private InputChord(GestureButton button, Modifiers modifiers, string keyTokens)
        {
            Button = button;
            Modifiers = modifiers & ModifierMask;
            KeyTokens = keyTokens ?? string.Empty;
        }

        public static InputChord Unbound => new InputChord(GestureButton.None, Modifiers.None);

        public static InputChord Create(GestureButton button, Modifiers modifiers, IEnumerable<int> virtualKeys)
            => new InputChord(button, modifiers, ChordKeys.Canonical(virtualKeys));

        public bool IsBound => Button != GestureButton.None || !string.IsNullOrEmpty(KeyTokens);

        public bool HasKeys => !string.IsNullOrEmpty(KeyTokens);

        public bool Matches(GestureButton button, Modifiers modifiers, Func<int, bool> isKeyDown)
        {
            if (!IsBound || Modifiers != (modifiers & ModifierMask))
                return false;
            bool sawKey = false;
            foreach (string token in ChordKeys.Split(KeyTokens))
            {
                sawKey = true;
                if (!ChordKeys.TryParse(token, out int virtualKey)
                    || !ChordKeys.IsValidKey(virtualKey)
                    || isKeyDown == null
                    || !isKeyDown(virtualKey))
                    return false;
            }
            if (Button != GestureButton.None)
                return Button == button;
            return sawKey && button == GestureButton.Left;
        }

        /// <summary>Whether this chord is a valid binding for a canvas gesture.</summary>
        public bool TryValidate(out string error)
        {
            error = null;
            if (Modifiers != (Modifiers & ModifierMask))
            {
                error = "Unsupported modifier key.";
                return false;
            }

            bool sawKey = false;
            foreach (string token in ChordKeys.Split(KeyTokens))
            {
                sawKey = true;
                if (!ChordKeys.TryParse(token, out int virtualKey) || !ChordKeys.IsValidKey(virtualKey))
                {
                    error = "Unsupported key: " + token + ".";
                    return false;
                }
            }

            if (Button != GestureButton.None
                && Button != GestureButton.Left
                && Button != GestureButton.Middle
                && Button != GestureButton.Right)
            {
                error = "Unsupported mouse button.";
                return false;
            }

            if (!sawKey && Button == GestureButton.None)
            {
                if (!string.IsNullOrEmpty(KeyTokens))
                {
                    error = "Unsupported key combination.";
                    return false;
                }
                if (Modifiers != Modifiers.None)
                {
                    error = "Include a key or mouse button.";
                    return false;
                }
                return true;
            }
            return true;
        }

        /// <summary>Compact binding label for the settings UI.</summary>
        public string ToDisplayString() => Format("Unbound", true);

        /// <summary>Stable compact form used in persisted settings.</summary>
        public override string ToString() => Format("None", false);

        private string Format(string unbound, bool abbreviateButton)
        {
            if (!IsBound)
                return unbound;
            var parts = new List<string>();
            if ((Modifiers & Modifiers.Control) != Modifiers.None)
                parts.Add("Ctrl");
            if ((Modifiers & Modifiers.Shift) != Modifiers.None)
                parts.Add("Shift");
            if ((Modifiers & Modifiers.Alt) != Modifiers.None)
                parts.Add("Alt");
            foreach (string token in ChordKeys.Split(KeyTokens))
                parts.Add(token);
            if (Button != GestureButton.None)
                parts.Add(abbreviateButton ? ButtonAbbreviation(Button) : Button.ToString());
            return string.Join("+", parts);
        }

        private static string ButtonAbbreviation(GestureButton button)
        {
            switch (button)
            {
                case GestureButton.Left:
                    return "LMB";
                case GestureButton.Middle:
                    return "MMB";
                case GestureButton.Right:
                    return "RMB";
                default:
                    return button.ToString();
            }
        }

        public static bool TryParse(string text, out InputChord chord)
        {
            chord = Unbound;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            string trimmed = text.Trim();
            if (trimmed.Equals("none", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("unbound", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("disabled", StringComparison.OrdinalIgnoreCase))
                return true;

            Modifiers modifiers = Modifiers.None;
            GestureButton button = GestureButton.None;
            bool hasButton = false;
            var keys = new List<int>();
            foreach (string rawToken in trimmed.Split('+'))
            {
                string token = rawToken.Trim();
                if (token.Length == 0)
                    return false;
                if (token.Equals("ctrl", StringComparison.OrdinalIgnoreCase)
                    || token.Equals("control", StringComparison.OrdinalIgnoreCase))
                    modifiers |= Modifiers.Control;
                else if (token.Equals("shift", StringComparison.OrdinalIgnoreCase))
                    modifiers |= Modifiers.Shift;
                else if (token.Equals("alt", StringComparison.OrdinalIgnoreCase))
                    modifiers |= Modifiers.Alt;
                else if (TryParseButton(token, out GestureButton parsed))
                {
                    if (hasButton)
                        return false;
                    hasButton = true;
                    button = parsed;
                }
                else
                {
                    if (!ChordKeys.TryParse(token, out int virtualKey) || !ChordKeys.IsValidKey(virtualKey))
                        return false;
                    if (!keys.Contains(virtualKey))
                        keys.Add(virtualKey);
                }
            }

            if (!hasButton && keys.Count == 0)
                return false;
            chord = Create(button, modifiers, keys);
            return true;
        }

        private static bool TryParseButton(string token, out GestureButton button)
        {
            switch (token.ToLowerInvariant())
            {
                case "left":
                case "lmb":
                    button = GestureButton.Left;
                    return true;
                case "middle":
                case "mmb":
                    button = GestureButton.Middle;
                    return true;
                case "right":
                case "rmb":
                    button = GestureButton.Right;
                    return true;
                default:
                    button = GestureButton.None;
                    return false;
            }
        }
    }

    /// <summary>User preferences, stored in Grasshopper's settings folder.</summary>
    internal sealed record BlendifyOptions
    {
        private const double MaxThreshold = 1_000_000.0;

        public InputChord PanChord { get; init; } = new InputChord(GestureButton.Middle, Modifiers.None);

        public InputChord RelayChord { get; init; } = new InputChord(GestureButton.Right, Modifiers.Shift);

        public InputChord CutChord { get; init; } = new InputChord(GestureButton.Right, Modifiers.Control);

        public Modifiers SuppressInsertConnectModifiers { get; init; } = Modifiers.Alt;

        public bool AutoInsertEnabled { get; init; } = true;

        public bool OpenSearchOnWireDropEnabled { get; init; } = true;

        public bool AutoConnectCreatedComponent { get; init; } = true;

        public bool CompactProfilerEnabled { get; init; } = true;

        public double ProfilerZeroMilliseconds { get; init; } = 0.05;

        public double ProfilerFastMilliseconds { get; init; } = 5.0;

        public double ProfilerSlowMilliseconds { get; init; } = 50.0;

        public Color RelayStrokeColor { get; init; } = Color.FromArgb(90, 200, 255);

        public Color CutStrokeColor { get; init; } = Color.FromArgb(255, 70, 70);

        public Color RelayHighlightColor { get; init; } = Color.FromArgb(255, 200, 40);

        public Color CutHighlightColor { get; init; } = Color.FromArgb(255, 200, 40);

        public Color InsertHighlightColor { get; init; } = Color.FromArgb(255, 200, 40);

        public SocketRankingWeights Ranking { get; init; } = SocketRankingWeights.Default;

        public static BlendifyOptions Default { get; } = new BlendifyOptions();

        public static readonly GestureAction[] KeymapActions =
        {
            GestureAction.PanCanvas,
            GestureAction.InsertRelay,
            GestureAction.CutWires,
        };

        public static string ActionName(GestureAction action)
        {
            switch (action)
            {
                case GestureAction.PanCanvas:
                    return "Pan canvas";
                case GestureAction.InsertRelay:
                    return "Insert relay(s)";
                case GestureAction.CutWires:
                    return "Cut wires";
                default:
                    return action.ToString();
            }
        }

        public static string ActionDescription(GestureAction action)
        {
            switch (action)
            {
                case GestureAction.PanCanvas:
                    return "Drag to pan the canvas.";
                case GestureAction.InsertRelay:
                    return "Sweep across wires to insert one Relay per source.";
                case GestureAction.CutWires:
                    return "Stroke across wires to cut them.";
                default:
                    return string.Empty;
            }
        }

        public InputChord GetChord(GestureAction action)
        {
            switch (action)
            {
                case GestureAction.PanCanvas:
                    return PanChord;
                case GestureAction.InsertRelay:
                    return RelayChord;
                case GestureAction.CutWires:
                    return CutChord;
                default:
                    return InputChord.Unbound;
            }
        }

        public BlendifyOptions WithChord(GestureAction action, InputChord chord)
        {
            switch (action)
            {
                case GestureAction.PanCanvas:
                    return this with { PanChord = chord };
                case GestureAction.InsertRelay:
                    return this with { RelayChord = chord };
                case GestureAction.CutWires:
                    return this with { CutChord = chord };
                default:
                    return this;
            }
        }

        public bool TryMatchChord(
            GestureButton button,
            Modifiers modifiers,
            Func<int, bool> isKeyDown,
            out GestureAction action)
        {
            modifiers &= InputChord.ModifierMask;
            foreach (var candidate in KeymapActions)
            {
                if (GetChord(candidate).Matches(button, modifiers, isKeyDown))
                {
                    action = candidate;
                    return true;
                }
            }
            action = default;
            return false;
        }

        public GestureAction? FindChordConflict(GestureAction action, InputChord chord)
        {
            if (!chord.IsBound)
                return null;
            foreach (var candidate in KeymapActions)
            {
                if (candidate != action && GetChord(candidate) == chord)
                    return candidate;
            }
            return null;
        }

        public bool IsInsertConnectSuppressed(Modifiers held)
        {
            var required = SuppressInsertConnectModifiers & InputChord.ModifierMask;
            if (required == Modifiers.None)
                return false;
            return (held & required) == required;
        }

        public BlendifyOptions Normalize()
        {
            var defaults = Default;
            var result = this with
            {
                ProfilerZeroMilliseconds = SanitizeThreshold(
                    ProfilerZeroMilliseconds, defaults.ProfilerZeroMilliseconds),
                ProfilerFastMilliseconds = SanitizeThreshold(
                    ProfilerFastMilliseconds, defaults.ProfilerFastMilliseconds),
                ProfilerSlowMilliseconds = SanitizeThreshold(
                    ProfilerSlowMilliseconds, defaults.ProfilerSlowMilliseconds),
                RelayStrokeColor = SanitizeColor(RelayStrokeColor, defaults.RelayStrokeColor),
                CutStrokeColor = SanitizeColor(CutStrokeColor, defaults.CutStrokeColor),
                RelayHighlightColor = SanitizeColor(RelayHighlightColor, defaults.RelayHighlightColor),
                CutHighlightColor = SanitizeColor(CutHighlightColor, defaults.CutHighlightColor),
                InsertHighlightColor = SanitizeColor(InsertHighlightColor, defaults.InsertHighlightColor),
                Ranking = Ranking.Normalize(),
                SuppressInsertConnectModifiers = SanitizeSuppressModifiers(SuppressInsertConnectModifiers),
            };

            double zero = result.ProfilerZeroMilliseconds;
            double fast = Math.Max(result.ProfilerFastMilliseconds, zero);
            double slow = Math.Max(result.ProfilerSlowMilliseconds, fast);
            result = result with
            {
                ProfilerFastMilliseconds = fast,
                ProfilerSlowMilliseconds = slow,
            };
            return NormalizeKeymap(result, defaults);
        }

        private static BlendifyOptions NormalizeKeymap(BlendifyOptions options, BlendifyOptions defaults)
        {
            var used = new List<InputChord>();
            var result = options;
            foreach (var action in KeymapActions)
            {
                var chord = result.GetChord(action);
                if (!chord.TryValidate(out _))
                    chord = defaults.GetChord(action);
                if (chord.IsBound && used.Contains(chord))
                {
                    var fallback = defaults.GetChord(action);
                    chord = fallback.IsBound && !used.Contains(fallback) ? fallback : InputChord.Unbound;
                }
                if (chord.IsBound)
                    used.Add(chord);
                result = result.WithChord(action, chord);
            }
            return result;
        }

        private static Modifiers SanitizeSuppressModifiers(Modifiers modifiers)
        {
            var masked = modifiers & InputChord.ModifierMask;
            return masked == Modifiers.None ? Default.SuppressInsertConnectModifiers : masked;
        }

        private static double SanitizeThreshold(double value, double fallback)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.0)
                return fallback;
            return Math.Min(value, MaxThreshold);
        }

        private static Color SanitizeColor(Color value, Color fallback)
        {
            if (value.IsEmpty || value.A == 0)
                return fallback;
            return Color.FromArgb(255, value.R, value.G, value.B);
        }
    }
}
