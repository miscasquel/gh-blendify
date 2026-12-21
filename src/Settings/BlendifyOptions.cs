// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel
using System;
using System.Collections.Generic;
using System.Drawing;
namespace Blendify
{
    internal enum GestureAction { PanCanvas, InsertRelay, CutWires }
    /// <summary>User preferences, stored in Grasshopper's settings folder.</summary>
    internal sealed record BlendifyOptions
    {
        private const double MaxThreshold = 1_000_000.0;
        public const double MinProfilerFontSize = 4.0;
        public const double MaxProfilerFontSize = 32.0;
        public InputChord PanChord { get; init; } = new InputChord(GestureButton.Middle, Modifiers.None);
        public InputChord RelayChord { get; init; } = new InputChord(GestureButton.Right, Modifiers.Shift);
        public InputChord CutChord { get; init; } = new InputChord(GestureButton.Right, Modifiers.Control);
        public Modifiers SuppressInsertConnectModifiers { get; init; } = Modifiers.Alt;
        public bool AutoInsertEnabled { get; init; } = true;
        public bool InsertOffsetEnabled { get; init; } = true;
        public bool OpenSearchOnWireDropEnabled { get; init; } = true;
        public bool AutoConnectCreatedComponent { get; init; } = true;
        public bool CompactProfilerEnabled { get; init; } = true;
        public double ProfilerFontSize { get; init; } = 6.0;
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
            GestureAction.PanCanvas, GestureAction.InsertRelay, GestureAction.CutWires,
        };

        public static string ActionName(GestureAction action) => action switch
        {
            GestureAction.PanCanvas => "Pan canvas",
            GestureAction.InsertRelay => "Insert relay(s)",
            GestureAction.CutWires => "Cut wires",
            _ => action.ToString(),
        };
        public static string ActionDescription(GestureAction action) => action switch
        {
            GestureAction.PanCanvas => "Drag to pan the canvas.",
            GestureAction.InsertRelay => "Sweep across wires to insert one Relay per source.",
            GestureAction.CutWires => "Stroke across wires to cut them.",
            _ => "",
        };

        public InputChord GetChord(GestureAction action) => action switch
        {
            GestureAction.PanCanvas => PanChord,
            GestureAction.InsertRelay => RelayChord,
            GestureAction.CutWires => CutChord,
            _ => InputChord.Unbound,
        };
        public BlendifyOptions WithChord(GestureAction action, InputChord chord) => action switch
        {
            GestureAction.PanCanvas => this with { PanChord = chord },
            GestureAction.InsertRelay => this with { RelayChord = chord },
            GestureAction.CutWires => this with { CutChord = chord },
            _ => this,
        };

        public bool TryMatchChord(
            GestureButton button, Modifiers modifiers, Func<int, bool> isKeyDown, out GestureAction action)
        {
            modifiers &= InputChord.ModifierMask;
            GestureAction? best = null;
            int bestKeys = -1;
            foreach (var candidate in KeymapActions)
            {
                var chord = GetChord(candidate);
                if (!chord.Matches(button, modifiers, isKeyDown)) continue;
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
                && (a == b || (a.Modifiers == b.Modifiers
                    && a.RequiredButton == b.RequiredButton && a.KeyCount == b.KeyCount));
        public GestureAction? FindChordConflict(GestureAction action, InputChord chord)
        {
            if (!chord.IsBound) return null;
            foreach (var candidate in KeymapActions)
                if (candidate != action && ChordsConflict(GetChord(candidate), chord)) return candidate;
            return null;
        }
        public bool IsInsertConnectSuppressed(Modifiers held)
        {
            var required = SuppressInsertConnectModifiers & InputChord.ModifierMask;
            return required != Modifiers.None && (held & required) == required;
        }

        public BlendifyOptions Normalize()
        {
            var d = Default;
            var result = this with
            {
                ProfilerFontSize = FontSize(ProfilerFontSize, d.ProfilerFontSize),
                ProfilerZeroMilliseconds = Threshold(ProfilerZeroMilliseconds, d.ProfilerZeroMilliseconds),
                ProfilerFastMilliseconds = Threshold(ProfilerFastMilliseconds, d.ProfilerFastMilliseconds),
                ProfilerSlowMilliseconds = Threshold(ProfilerSlowMilliseconds, d.ProfilerSlowMilliseconds),
                RelayStrokeColor = ColorValue(RelayStrokeColor, d.RelayStrokeColor),
                CutStrokeColor = ColorValue(CutStrokeColor, d.CutStrokeColor),
                RelayHighlightColor = ColorValue(RelayHighlightColor, d.RelayHighlightColor),
                CutHighlightColor = ColorValue(CutHighlightColor, d.CutHighlightColor),
                InsertHighlightColor = ColorValue(InsertHighlightColor, d.InsertHighlightColor),
                Ranking = Ranking.Normalize(),
                SuppressInsertConnectModifiers = SuppressModifiers(SuppressInsertConnectModifiers),
            };
            double fast = Math.Max(result.ProfilerFastMilliseconds, result.ProfilerZeroMilliseconds);
            result = result with
            {
                ProfilerFastMilliseconds = fast,
                ProfilerSlowMilliseconds = Math.Max(result.ProfilerSlowMilliseconds, fast),
            };
            var used = new List<InputChord>();
            foreach (var action in KeymapActions)
            {
                var chord = result.GetChord(action);
                if (!chord.TryValidate(out _)) chord = d.GetChord(action);
                if (ConflictsWithAny(used, chord))
                {
                    var fallback = d.GetChord(action);
                    chord = !ConflictsWithAny(used, fallback) ? fallback : InputChord.Unbound;
                }
                if (chord.IsBound) used.Add(chord);
                result = result.WithChord(action, chord);
            }
            return result;
        }
        private static bool ConflictsWithAny(List<InputChord> used, InputChord chord)
        {
            foreach (var existing in used)
                if (ChordsConflict(existing, chord)) return true;
            return false;
        }
        private static Modifiers SuppressModifiers(Modifiers modifiers)
        {
            var masked = modifiers & InputChord.ModifierMask;
            return masked == Modifiers.None ? Default.SuppressInsertConnectModifiers : masked;
        }

        private static double FontSize(double value, double fallback)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0.0)
                return fallback;
            return Math.Min(MaxProfilerFontSize, Math.Max(MinProfilerFontSize, value));
        }
        private static double Threshold(double value, double fallback)
            => double.IsNaN(value) || double.IsInfinity(value) || value < 0.0 ? fallback : Math.Min(value, MaxThreshold);
        private static Color ColorValue(Color value, Color fallback)
            => value.IsEmpty || value.A == 0 ? fallback : Color.FromArgb(255, value.R, value.G, value.B);
    }
}
