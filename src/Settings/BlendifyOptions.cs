// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Drawing;

namespace Blendify
{
    internal enum GestureAction
    {
        PanCanvas,
        InsertRelay,
        CutWires,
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
            GestureAction? best = null;
            int bestKeys = -1;
            foreach (var candidate in KeymapActions)
            {
                var chord = GetChord(candidate);
                if (!chord.Matches(button, modifiers, isKeyDown))
                    continue;
                int keys = chord.KeyCount;
                if (keys > bestKeys)
                {
                    bestKeys = keys;
                    best = candidate;
                }
            }

            if (best.HasValue)
            {
                action = best.Value;
                return true;
            }
            action = default;
            return false;
        }

        public static bool ChordsConflict(InputChord a, InputChord b)
            => a.IsBound && b.IsBound
                && (a == b
                    || (a.Modifiers == b.Modifiers
                        && a.RequiredButton == b.RequiredButton
                        && a.KeyCount == b.KeyCount));

        public GestureAction? FindChordConflict(GestureAction action, InputChord chord)
        {
            if (!chord.IsBound)
                return null;
            foreach (var candidate in KeymapActions)
            {
                if (candidate != action && ChordsConflict(GetChord(candidate), chord))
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
                if (ConflictsWithAny(used, chord))
                {
                    var fallback = defaults.GetChord(action);
                    chord = fallback.IsBound && !ConflictsWithAny(used, fallback)
                        ? fallback
                        : InputChord.Unbound;
                }
                if (chord.IsBound)
                    used.Add(chord);
                result = result.WithChord(action, chord);
            }
            return result;
        }

        private static bool ConflictsWithAny(List<InputChord> used, InputChord chord)
        {
            foreach (var existing in used)
            {
                if (ChordsConflict(existing, chord))
                    return true;
            }
            return false;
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
