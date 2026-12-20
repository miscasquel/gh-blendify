// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Drawing;

namespace Blendify.Tests
{
    internal static class OptionsTests
    {
        public static void Register(List<(string Name, Action Run)> tests)
        {
            tests.Add(("mouse chord parsing and formatting", ChordParsing));
            tests.Add(("mouse chord validation rules", ChordValidation));
            tests.Add(("exact chord matching and conflicts", ChordMatching));
            tests.Add(("options normalisation", Normalization));
            tests.Add(("suppress insert-connect modifier", SuppressModifier));
            tests.Add(("keymap defaults and action metadata", Defaults));
        }

        private static void ChordParsing()
        {
            Assert.True(MouseChord.TryParse("ctrl+shift+alt+right", out var chord), "case-insensitive parse");
            Assert.True(
                chord == new MouseChord(GestureButton.Right, Modifiers.Control | Modifiers.Shift | Modifiers.Alt),
                "parsed modifiers and button");
            Assert.True(chord.ToString() == "Ctrl+Shift+Alt+Right", "canonical storage form");
            Assert.True(chord.ToDisplayString() == "Ctrl+Shift+Alt+RMB", "display form");

            Assert.True(MouseChord.TryParse("Ctrl+Space", out _) == false, "keyboard key rejected");
            Assert.True(MouseChord.TryParse("ctrl+middle", out var middle), "ctrl+middle parses");
            Assert.True(middle.ToString() == "Ctrl+Middle", "middle canonical form");

            Assert.True(MouseChord.TryParse("None", out var unbound), "unbound literal");
            Assert.True(!unbound.IsBound && unbound.ToString() == "None", "unbound persists as None");
            Assert.True(MouseChord.TryParse("Unbound", out _), "unbound alias");
            Assert.True(!MouseChord.TryParse("Shift", out _), "modifier without button");
            Assert.True(!MouseChord.TryParse("", out _), "empty text invalid");
            Assert.True(!MouseChord.TryParse("Ctrl+Middle+Right", out _), "two buttons rejected");
            Assert.True(!MouseChord.TryParse("Ctrl+Unknown", out _), "unknown token rejected");
        }

        private static void ChordValidation()
        {
            Assert.True(new MouseChord(GestureButton.Middle, Modifiers.None).TryValidate(out _), "plain middle allowed");
            Assert.True(
                new MouseChord(GestureButton.Right, Modifiers.Shift).TryValidate(out _),
                "modified right allowed");
            Assert.True(!new MouseChord(GestureButton.Left, Modifiers.None).TryValidate(out _), "plain left reserved");
            Assert.True(
                !new MouseChord(GestureButton.Left, Modifiers.Control).TryValidate(out _),
                "modified left reserved");
            Assert.True(!new MouseChord(GestureButton.Right, Modifiers.None).TryValidate(out _), "plain right reserved");
            Assert.True(MouseChord.Unbound.TryValidate(out _), "unbound allowed");
            Assert.True(
                !new MouseChord(GestureButton.None, Modifiers.Alt).TryValidate(out _),
                "unbound cannot carry modifiers");
        }

        private static void ChordMatching()
        {
            var options = BlendifyOptions.Default;
            Assert.True(
                options.TryMatchChord(GestureButton.Middle, Modifiers.None, out var action)
                    && action == GestureAction.PanCanvas,
                "default pan");
            Assert.True(
                !options.TryMatchChord(GestureButton.Middle, Modifiers.Shift, out _),
                "exact modifiers required for pan");
            Assert.True(
                options.TryMatchChord(GestureButton.Right, Modifiers.Shift, out action)
                    && action == GestureAction.InsertRelay,
                "default relay");
            Assert.True(
                options.TryMatchChord(GestureButton.Right, Modifiers.Control, out action)
                    && action == GestureAction.CutWires,
                "default cut");
            Assert.True(
                !options.TryMatchChord(GestureButton.Right, Modifiers.Control | Modifiers.Shift, out _),
                "ctrl+shift+rmb is not relay or cut");
            Assert.True(!options.TryMatchChord(GestureButton.Right, Modifiers.None, out _), "plain rmb stock");
            Assert.True(!options.TryMatchChord(GestureButton.Left, Modifiers.None, out _), "left stock");

            var unboundCut = options.WithChord(GestureAction.CutWires, MouseChord.Unbound);
            Assert.True(!unboundCut.TryMatchChord(GestureButton.Right, Modifiers.Control, out _), "unbound disabled");

            Assert.True(
                options.FindChordConflict(GestureAction.PanCanvas, new MouseChord(GestureButton.Right, Modifiers.Shift))
                    == GestureAction.InsertRelay,
                "conflict reports owning action");
            Assert.True(
                options.FindChordConflict(GestureAction.InsertRelay, new MouseChord(GestureButton.Right, Modifiers.Shift)) == null,
                "same action is not a conflict");
            Assert.True(
                options.FindChordConflict(GestureAction.PanCanvas, MouseChord.Unbound) == null,
                "unbound never conflicts");
        }

        private static void Normalization()
        {
            Assert.True(BlendifyOptions.Default.Normalize() == BlendifyOptions.Default, "default is stable");

            var duplicate = BlendifyOptions.Default with
            {
                PanChord = new MouseChord(GestureButton.Right, Modifiers.Alt),
                RelayChord = new MouseChord(GestureButton.Right, Modifiers.Alt),
                CutChord = new MouseChord(GestureButton.Left, Modifiers.None),
            };
            var normalized = duplicate.Normalize();
            Assert.True(
                normalized.PanChord == new MouseChord(GestureButton.Right, Modifiers.Alt),
                "first valid chord kept");
            Assert.True(
                normalized.RelayChord == new MouseChord(GestureButton.Right, Modifiers.Shift),
                "duplicate returns to its free default");
            Assert.True(
                normalized.CutChord == new MouseChord(GestureButton.Right, Modifiers.Control),
                "invalid chord returns to default");

            var conflictingDefault = BlendifyOptions.Default with
            {
                PanChord = new MouseChord(GestureButton.Right, Modifiers.Shift),
                RelayChord = new MouseChord(GestureButton.Right, Modifiers.Shift),
            };
            var resolved = conflictingDefault.Normalize();
            Assert.True(
                resolved.PanChord == new MouseChord(GestureButton.Right, Modifiers.Shift),
                "custom pan kept");
            Assert.True(!resolved.RelayChord.IsBound, "conflicting default becomes unbound");

            var unbound = (BlendifyOptions.Default with { RelayChord = MouseChord.Unbound }).Normalize();
            Assert.True(!unbound.RelayChord.IsBound, "unbound survives normalisation");

            var thresholds = (BlendifyOptions.Default with
            {
                ProfilerZeroMilliseconds = 20.0,
                ProfilerFastMilliseconds = 5.0,
                ProfilerSlowMilliseconds = 1.0,
            }).Normalize();
            Assert.Near(20f, (float)thresholds.ProfilerFastMilliseconds, 0.001f, "fast clamped to zero");
            Assert.Near(20f, (float)thresholds.ProfilerSlowMilliseconds, 0.001f, "slow clamped to fast");

            var invalidThreshold = (BlendifyOptions.Default with
            {
                ProfilerZeroMilliseconds = double.NaN,
                ProfilerFastMilliseconds = -1.0,
                ProfilerSlowMilliseconds = double.PositiveInfinity,
            }).Normalize();
            Assert.True(invalidThreshold == BlendifyOptions.Default, "invalid thresholds revert to defaults");

            var colour = (BlendifyOptions.Default with
            {
                CutStrokeColor = Color.FromArgb(120, 10, 20, 30),
                RelayHighlightColor = Color.Empty,
            }).Normalize();
            Assert.True(colour.CutStrokeColor == Color.FromArgb(255, 10, 20, 30), "colour forced opaque");
            Assert.True(colour.RelayHighlightColor == BlendifyOptions.Default.RelayHighlightColor, "empty colour fallback");

            var weights = (BlendifyOptions.Default with
            {
                Ranking = new SocketRankingWeights(double.NaN, -1.0, 500.0, 0.0, 1.25),
            }).Normalize();
            var defaults = SocketRankingWeights.Default;
            Assert.True(weights.Ranking.ExactBoost == defaults.ExactBoost, "NaN weight fallback");
            Assert.True(weights.Ranking.CompatibleWeight == defaults.CompatibleWeight, "negative weight fallback");
            Assert.True(weights.Ranking.FallbackWeight == 100.0, "oversized weight clamped");
            Assert.True(weights.Ranking.AliasBoost == 0.0, "zero weight allowed");
            Assert.True(weights.Ranking.CoreBoost == 1.25, "valid weight kept");

            var noSuppress = (BlendifyOptions.Default with { SuppressInsertConnectModifiers = Modifiers.None }).Normalize();
            Assert.True(
                noSuppress.SuppressInsertConnectModifiers == Modifiers.Alt,
                "empty suppress modifier returns to Alt");
        }

        private static void SuppressModifier()
        {
            var options = BlendifyOptions.Default;
            Assert.True(options.IsInsertConnectSuppressed(Modifiers.Alt), "default Alt suppresses");
            Assert.True(options.IsInsertConnectSuppressed(Modifiers.Control | Modifiers.Alt), "superset suppresses");
            Assert.True(!options.IsInsertConnectSuppressed(Modifiers.Shift), "other modifier does not");
            Assert.True(!options.IsInsertConnectSuppressed(Modifiers.None), "no modifier does not");

            var combo = options with { SuppressInsertConnectModifiers = Modifiers.Control | Modifiers.Shift };
            Assert.True(!combo.IsInsertConnectSuppressed(Modifiers.Control), "all required modifiers needed");
            Assert.True(combo.IsInsertConnectSuppressed(Modifiers.Control | Modifiers.Shift | Modifiers.Alt), "all held");
        }

        private static void Defaults()
        {
            var options = BlendifyOptions.Default;
            Assert.True(options.PanChord.IsBound, "pan bound");
            Assert.True(options.RelayChord == new MouseChord(GestureButton.Right, Modifiers.Shift), "relay default");
            Assert.True(options.CutChord == new MouseChord(GestureButton.Right, Modifiers.Control), "cut default");
            Assert.True(options.AutoInsertEnabled, "auto insert default");
            Assert.True(options.OpenSearchOnWireDropEnabled, "wire search default");
            Assert.True(options.AutoConnectCreatedComponent, "auto connect default");
            Assert.True(options.CompactProfilerEnabled, "compact profiler default");
            Assert.True(options.ProfilerZeroMilliseconds == 0.05, "zero threshold default");
            Assert.True(options.ProfilerFastMilliseconds == 5.0, "fast threshold default");
            Assert.True(options.ProfilerSlowMilliseconds == 50.0, "slow threshold default");
            Assert.True(options.Ranking == SocketRankingWeights.Default, "ranking defaults");
            foreach (var action in BlendifyOptions.KeymapActions)
            {
                Assert.True(BlendifyOptions.ActionName(action).Length > 0, "action name");
                Assert.True(BlendifyOptions.ActionDescription(action).Length > 0, "action description");
                Assert.True(options.GetChord(action).IsBound, "default chord bound");
            }
        }
    }
}
