// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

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

    /// <summary>A mouse button plus the exact modifier keys held with it.</summary>
    internal readonly record struct MouseChord(GestureButton Button, Modifiers Modifiers)
    {
        internal const Modifiers ModifierMask = Modifiers.Control | Modifiers.Shift | Modifiers.Alt;

        public static MouseChord Unbound => new MouseChord(GestureButton.None, Modifiers.None);

        public bool IsBound => Button != GestureButton.None;

        public bool Matches(GestureButton button, Modifiers modifiers)
            => IsBound && Button == button && Modifiers == (modifiers & ModifierMask);

        /// <summary>Whether this chord can be assigned without displacing stock canvas input.</summary>
        public bool TryValidate(out string error)
        {
            error = null;
            if (!IsBound)
            {
                if (Modifiers != Modifiers.None)
                {
                    error = "An unbound gesture cannot have modifiers.";
                    return false;
                }
                return true;
            }
            if (Modifiers != (Modifiers & ModifierMask))
            {
                error = "Unsupported modifier key.";
                return false;
            }
            switch (Button)
            {
                case GestureButton.Left:
                    error = "Left mouse is reserved for selection, wire dragging and node insertion.";
                    return false;
                case GestureButton.Right when Modifiers == Modifiers.None:
                    error = "Right click without modifiers is reserved for Grasshopper's context menu.";
                    return false;
                case GestureButton.Middle:
                case GestureButton.Right:
                    return true;
                default:
                    error = "Unsupported mouse button.";
                    return false;
            }
        }

        /// <summary>Compact binding label for the settings UI.</summary>
        public string ToDisplayString() => Format("Unbound", true);

        /// <summary>Stable compact form used in persisted settings.</summary>
        public override string ToString() => Format("None", false);

        private string Format(string unbound, bool abbreviateButton)
        {
            if (!IsBound)
                return unbound;
            var text = new StringBuilder();
            AppendModifier(text, Modifiers.Control, "Ctrl");
            AppendModifier(text, Modifiers.Shift, "Shift");
            AppendModifier(text, Modifiers.Alt, "Alt");
            if (text.Length > 0)
                text.Append('+');
            text.Append(abbreviateButton ? ButtonAbbreviation(Button) : Button.ToString());
            return text.ToString();
        }

        private void AppendModifier(StringBuilder text, Modifiers flag, string name)
        {
            if ((Modifiers & flag) == Modifiers.None)
                return;
            if (text.Length > 0)
                text.Append('+');
            text.Append(name);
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

        public static bool TryParse(string text, out MouseChord chord)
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
                else
                {
                    GestureButton parsed;
                    switch (token.ToLowerInvariant())
                    {
                        case "left":
                        case "lmb":
                            parsed = GestureButton.Left;
                            break;
                        case "middle":
                        case "mmb":
                            parsed = GestureButton.Middle;
                            break;
                        case "right":
                        case "rmb":
                            parsed = GestureButton.Right;
                            break;
                        default:
                            return false;
                    }
                    if (hasButton)
                        return false;
                    hasButton = true;
                    button = parsed;
                }
            }

            if (!hasButton)
                return false;
            chord = new MouseChord(button, modifiers);
            return true;
        }
    }

    /// <summary>User preferences, stored in Grasshopper's settings folder.</summary>
    internal sealed record BlendifyOptions
    {
        private const double MaxThreshold = 1_000_000.0;

        public MouseChord PanChord { get; init; } = new MouseChord(GestureButton.Middle, Modifiers.None);

        public MouseChord RelayChord { get; init; } = new MouseChord(GestureButton.Right, Modifiers.Shift);

        public MouseChord CutChord { get; init; } = new MouseChord(GestureButton.Right, Modifiers.Control);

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

        public MouseChord GetChord(GestureAction action)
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
                    return MouseChord.Unbound;
            }
        }

        public BlendifyOptions WithChord(GestureAction action, MouseChord chord)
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

        public bool TryMatchChord(GestureButton button, Modifiers modifiers, out GestureAction action)
        {
            modifiers &= MouseChord.ModifierMask;
            foreach (var candidate in KeymapActions)
            {
                if (GetChord(candidate).Matches(button, modifiers))
                {
                    action = candidate;
                    return true;
                }
            }
            action = default;
            return false;
        }

        public GestureAction? FindChordConflict(GestureAction action, MouseChord chord)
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
            var required = SuppressInsertConnectModifiers & MouseChord.ModifierMask;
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
            var used = new List<MouseChord>();
            var result = options;
            foreach (var action in KeymapActions)
            {
                var chord = result.GetChord(action);
                if (!chord.TryValidate(out _))
                    chord = defaults.GetChord(action);
                if (chord.IsBound && used.Contains(chord))
                {
                    var fallback = defaults.GetChord(action);
                    chord = fallback.IsBound && !used.Contains(fallback) ? fallback : MouseChord.Unbound;
                }
                if (chord.IsBound)
                    used.Add(chord);
                result = result.WithChord(action, chord);
            }
            return result;
        }

        private static Modifiers SanitizeSuppressModifiers(Modifiers modifiers)
        {
            var masked = modifiers & MouseChord.ModifierMask;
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
