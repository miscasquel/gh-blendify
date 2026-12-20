// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Drawing;

namespace Blendify.Tests
{
    internal static class OptionsTests
    {
        private const int KeyJ = 0x4A;
        private const int KeyK = 0x4B;

        private static readonly Func<int, bool> NoKeys = _ => false;

        public static void Register(List<(string Name, Action Run)> tests)
        {
            tests.Add(("input chord parsing and formatting", ChordParsing));
            tests.Add(("input chord validation rules", ChordValidation));
            tests.Add(("input chord matching and conflicts", ChordMatching));
            tests.Add(("options normalisation", Normalization));
            tests.Add(("suppress insert-connect modifier", SuppressModifier));
            tests.Add(("chord recorder simultaneous inputs", ChordRecorderSimultaneous));
            tests.Add(("vanilla Grasshopper overlap lookup", VanillaOverlap));
            tests.Add(("keymap defaults and action metadata", Defaults));
        }

        private static bool KeyKDown(int virtualKey) => virtualKey == KeyK;

        private static bool KeysJAndKDown(int virtualKey) => virtualKey == KeyJ || virtualKey == KeyK;

        private static void ChordParsing()
        {
            Assert.True(InputChord.TryParse("ctrl+shift+alt+right", out var chord), "case-insensitive parse");
            Assert.True(
                chord == new InputChord(GestureButton.Right, Modifiers.Control | Modifiers.Shift | Modifiers.Alt),
                "parsed modifiers and button");
            Assert.True(chord.ToString() == "Ctrl+Shift+Alt+Right", "canonical storage form");
            Assert.True(chord.ToDisplayString() == "Ctrl+Shift+Alt+RMB", "display form");

            Assert.True(InputChord.TryParse("ctrl+middle", out var middle), "ctrl+middle parses");
            Assert.True(middle.ToString() == "Ctrl+Middle", "middle canonical form");

            Assert.True(InputChord.TryParse("Ctrl+Space", out var space), "keyboard key parses");
            Assert.True(space.KeyTokens == "Space", "space token");
            Assert.True(space.ToDisplayString() == "Ctrl+Space", "keyboard display");

            Assert.True(InputChord.TryParse("ctrl+k+right", out var keyMouse), "keyboard plus mouse parses");
            Assert.True(
                keyMouse == InputChord.Create(GestureButton.Right, Modifiers.Control, new[] { KeyK }),
                "keyboard plus mouse chord equality");
            Assert.True(keyMouse.ToString() == "Ctrl+K+Right", "keyboard plus mouse storage");
            Assert.True(keyMouse.ToDisplayString() == "Ctrl+K+RMB", "keyboard plus mouse display");

            Assert.True(InputChord.TryParse("ctrl+shift+k+j+ctrl", out var multi), "multiple keys parse");
            Assert.True(multi.KeyTokens == "J+K", "keys are canonically sorted and deduplicated");
            Assert.True(multi.ToString() == "Ctrl+Shift+J+K", "multi-key storage");
            Assert.True(multi.ToDisplayString() == "Ctrl+Shift+J+K", "multi-key display");

            Assert.True(InputChord.TryParse("F5", out var f5) && f5.KeyTokens == "F5", "function key token");
            Assert.True(InputChord.TryParse("VK190", out var vk) && vk.KeyTokens == "Period", "numeric token canonicalised");
            Assert.True(InputChord.TryParse("VK250", out var raw) && raw.KeyTokens == "VK250", "fallback VK token");

            Assert.True(InputChord.TryParse("None", out var unbound), "unbound literal");
            Assert.True(!unbound.IsBound && unbound.ToString() == "None", "unbound persists as None");
            Assert.True(InputChord.TryParse("Unbound", out _), "unbound alias");
            Assert.True(!InputChord.TryParse("Shift", out _), "modifier without primary");
            Assert.True(!InputChord.TryParse("", out _), "empty text invalid");
            Assert.True(!InputChord.TryParse("Ctrl+Middle+Right", out _), "two buttons rejected");
            Assert.True(!InputChord.TryParse("Ctrl+Unknown", out _), "unknown token rejected");
        }

        private static void ChordValidation()
        {
            Assert.True(new InputChord(GestureButton.Middle, Modifiers.None).TryValidate(out _), "plain middle");
            Assert.True(new InputChord(GestureButton.Left, Modifiers.None).TryValidate(out _), "plain left allowed");
            Assert.True(new InputChord(GestureButton.Right, Modifiers.None).TryValidate(out _), "plain right allowed");
            Assert.True(
                new InputChord(GestureButton.Right, Modifiers.Shift).TryValidate(out _),
                "modified right allowed");
            Assert.True(
                InputChord.Create(GestureButton.None, Modifiers.Control, new[] { KeyK }).TryValidate(out _),
                "keyboard-only chord allowed");
            Assert.True(
                InputChord.Create(GestureButton.Left, Modifiers.None, new[] { KeyJ, KeyK }).TryValidate(out _),
                "multi-key plus mouse allowed");
            Assert.True(InputChord.Unbound.TryValidate(out _), "unbound allowed");
            Assert.True(
                !new InputChord(GestureButton.None, Modifiers.Alt).TryValidate(out _),
                "modifiers alone are not a binding");
            Assert.True(
                !(InputChord.Unbound with { KeyTokens = "Bogus" }).TryValidate(out _),
                "unknown key token rejected");
            Assert.True(
                !(InputChord.Unbound with { Modifiers = (Modifiers)8 }).TryValidate(out _),
                "unknown modifier rejected");
        }

        private static void ChordMatching()
        {
            var options = BlendifyOptions.Default;
            Assert.True(
                options.TryMatchChord(GestureButton.Middle, Modifiers.None, NoKeys, out var action)
                    && action == GestureAction.PanCanvas,
                "default pan");
            Assert.True(
                !options.TryMatchChord(GestureButton.Middle, Modifiers.Shift, NoKeys, out _),
                "exact modifiers required for pan");
            Assert.True(
                options.TryMatchChord(GestureButton.Right, Modifiers.Shift, NoKeys, out action)
                    && action == GestureAction.InsertRelay,
                "default relay");
            Assert.True(
                options.TryMatchChord(GestureButton.Right, Modifiers.Control, NoKeys, out action)
                    && action == GestureAction.CutWires,
                "default cut");
            Assert.True(
                !options.TryMatchChord(
                    GestureButton.Right, Modifiers.Control | Modifiers.Shift, NoKeys, out _),
                "ctrl+shift+rmb is not relay or cut");
            Assert.True(!options.TryMatchChord(GestureButton.Right, Modifiers.None, NoKeys, out _), "plain rmb stock");

            var keyOnly = options.WithChord(
                GestureAction.PanCanvas,
                InputChord.Create(GestureButton.None, Modifiers.None, new[] { KeyK }));
            Assert.True(
                keyOnly.TryMatchChord(GestureButton.Left, Modifiers.None, KeyKDown, out action)
                    && action == GestureAction.PanCanvas,
                "keyboard-only chord matches left drag while held");
            Assert.True(
                !keyOnly.TryMatchChord(GestureButton.Left, Modifiers.None, NoKeys, out _),
                "keyboard-only chord needs key held");
            Assert.True(
                !keyOnly.TryMatchChord(GestureButton.Middle, Modifiers.None, KeyKDown, out _),
                "keyboard-only chord does not match another mouse button");

            var multiKey = options.WithChord(
                GestureAction.CutWires,
                InputChord.Create(GestureButton.None, Modifiers.None, new[] { KeyJ, KeyK }));
            Assert.True(
                multiKey.TryMatchChord(GestureButton.Left, Modifiers.None, KeysJAndKDown, out action)
                    && action == GestureAction.CutWires,
                "multi-key chord matches when all keys held");
            Assert.True(
                !multiKey.TryMatchChord(GestureButton.Left, Modifiers.None, KeyKDown, out _),
                "multi-key chord needs every key held");

            var keyMouse = options.WithChord(
                GestureAction.InsertRelay,
                InputChord.Create(GestureButton.Right, Modifiers.Shift, new[] { KeyK }));
            Assert.True(
                keyMouse.TryMatchChord(GestureButton.Right, Modifiers.Shift, KeyKDown, out action)
                    && action == GestureAction.InsertRelay,
                "keyboard plus mouse chord matches");
            Assert.True(
                !keyMouse.TryMatchChord(GestureButton.Right, Modifiers.Shift, NoKeys, out _),
                "keyboard plus mouse chord needs key held");
            Assert.True(
                !keyMouse.TryMatchChord(GestureButton.Left, Modifiers.Shift, KeyKDown, out _),
                "keyboard plus mouse chord needs mouse button");

            var leftBinding = options.WithChord(
                GestureAction.CutWires,
                new InputChord(GestureButton.Left, Modifiers.None));
            Assert.True(
                leftBinding.TryMatchChord(GestureButton.Left, Modifiers.None, NoKeys, out action)
                    && action == GestureAction.CutWires,
                "left mouse binding matches");

            var unboundCut = options.WithChord(GestureAction.CutWires, InputChord.Unbound);
            Assert.True(
                !unboundCut.TryMatchChord(GestureButton.Right, Modifiers.Control, NoKeys, out _),
                "unbound disabled");

            var specificCut = options.WithChord(
                GestureAction.CutWires,
                InputChord.Create(GestureButton.Middle, Modifiers.None, new[] { KeyK }));
            Assert.True(
                specificCut.TryMatchChord(GestureButton.Middle, Modifiers.None, KeyKDown, out action)
                    && action == GestureAction.CutWires,
                "more specific key plus button binding outranks plain button binding");
            Assert.True(
                specificCut.TryMatchChord(GestureButton.Middle, Modifiers.None, NoKeys, out action)
                    && action == GestureAction.PanCanvas,
                "plain button binding still works without the key");
            Assert.True(
                specificCut.FindChordConflict(
                    GestureAction.CutWires,
                    InputChord.Create(GestureButton.Middle, Modifiers.None, new[] { KeyK })) == null,
                "different specificity on same button is not a conflict");

            var keyPan = options.WithChord(
                GestureAction.PanCanvas,
                InputChord.Create(GestureButton.None, Modifiers.None, new[] { KeyK }));
            var keyPanAndLeftCut = keyPan.WithChord(
                GestureAction.CutWires,
                new InputChord(GestureButton.Left, Modifiers.None));
            Assert.True(
                keyPanAndLeftCut.TryMatchChord(GestureButton.Left, Modifiers.None, KeyKDown, out action)
                    && action == GestureAction.PanCanvas,
                "keyboard-only chord outranks bare left button");
            Assert.True(
                keyPanAndLeftCut.TryMatchChord(GestureButton.Left, Modifiers.None, NoKeys, out action)
                    && action == GestureAction.CutWires,
                "bare left button works without the key");
            Assert.True(
                keyPanAndLeftCut.FindChordConflict(
                    GestureAction.CutWires,
                    new InputChord(GestureButton.Left, Modifiers.None)) == null,
                "keyboard-only and bare left button have different specificity");

            var ambiguous = keyPan.WithChord(
                GestureAction.CutWires,
                InputChord.Create(GestureButton.Left, Modifiers.None, new[] { KeyJ }));
            Assert.True(
                ambiguous.FindChordConflict(
                    GestureAction.CutWires,
                    InputChord.Create(GestureButton.Left, Modifiers.None, new[] { KeyJ }))
                    == GestureAction.PanCanvas,
                "equal specificity overlapping bindings conflict");

            var keyChord = InputChord.Create(GestureButton.Right, Modifiers.Shift, new[] { KeyK });
            Assert.True(
                options.FindChordConflict(GestureAction.PanCanvas, new InputChord(GestureButton.Right, Modifiers.Shift))
                    == GestureAction.InsertRelay,
                "conflict reports owning action");
            Assert.True(
                options.WithChord(GestureAction.PanCanvas, keyChord)
                    .FindChordConflict(GestureAction.CutWires, keyChord) == GestureAction.PanCanvas,
                "keyboard chord conflicts by value");
            Assert.True(
                options.FindChordConflict(GestureAction.InsertRelay, new InputChord(GestureButton.Right, Modifiers.Shift)) == null,
                "same action is not a conflict");
            Assert.True(
                options.FindChordConflict(GestureAction.PanCanvas, InputChord.Unbound) == null,
                "unbound never conflicts");
        }

        private static void Normalization()
        {
            Assert.True(BlendifyOptions.Default.Normalize() == BlendifyOptions.Default, "default is stable");

            var duplicate = BlendifyOptions.Default with
            {
                PanChord = new InputChord(GestureButton.Right, Modifiers.Alt),
                RelayChord = new InputChord(GestureButton.Right, Modifiers.Alt),
                CutChord = new InputChord(GestureButton.None, Modifiers.Control),
            };
            var normalized = duplicate.Normalize();
            Assert.True(
                normalized.PanChord == new InputChord(GestureButton.Right, Modifiers.Alt),
                "first valid chord kept");
            Assert.True(
                normalized.RelayChord == new InputChord(GestureButton.Right, Modifiers.Shift),
                "duplicate returns to its free default");
            Assert.True(
                normalized.CutChord == new InputChord(GestureButton.Right, Modifiers.Control),
                "invalid chord returns to default");

            var conflictingDefault = BlendifyOptions.Default with
            {
                PanChord = new InputChord(GestureButton.Right, Modifiers.Shift),
                RelayChord = new InputChord(GestureButton.Right, Modifiers.Shift),
            };
            var resolved = conflictingDefault.Normalize();
            Assert.True(
                resolved.PanChord == new InputChord(GestureButton.Right, Modifiers.Shift),
                "custom pan kept");
            Assert.True(!resolved.RelayChord.IsBound, "conflicting default becomes unbound");

            var unbound = (BlendifyOptions.Default with { RelayChord = InputChord.Unbound }).Normalize();
            Assert.True(!unbound.RelayChord.IsBound, "unbound survives normalisation");

            var semantic = (BlendifyOptions.Default with
            {
                PanChord = InputChord.Create(GestureButton.Left, Modifiers.None, new[] { KeyK }),
                CutChord = InputChord.Create(GestureButton.Left, Modifiers.None, new[] { KeyJ }),
            }).Normalize();
            Assert.True(
                semantic.PanChord == InputChord.Create(GestureButton.Left, Modifiers.None, new[] { KeyK }),
                "first chord of semantic conflict kept");
            Assert.True(
                semantic.CutChord == BlendifyOptions.Default.CutChord,
                "semantic conflict falls back to free default");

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

        private static void ChordRecorderSimultaneous()
        {
            var recorder = new ChordRecorder();
            recorder.MouseDown(GestureButton.Right, Modifiers.None);
            recorder.Sync(Modifiers.Shift);
            recorder.MouseUp(GestureButton.Right, Modifiers.Shift);
            Assert.True(!recorder.IsIdle, "modifier still held");
            recorder.Sync(Modifiers.None);
            Assert.True(recorder.IsIdle && recorder.HasPrimary, "all inputs released");
            Assert.True(
                recorder.Recorded == new InputChord(GestureButton.Right, Modifiers.Shift),
                "right button combined with modifier held together");

            recorder = new ChordRecorder();
            recorder.MouseDown(GestureButton.Right, Modifiers.None);
            recorder.Sync(Modifiers.Shift);
            recorder.Sync(Modifiers.None);
            recorder.KeyDown(KeyK, Modifiers.None);
            recorder.KeyUp(KeyK, Modifiers.None);
            recorder.MouseUp(GestureButton.Right, Modifiers.None);
            Assert.True(recorder.IsIdle, "overlap sequence released");
            Assert.True(
                recorder.Recorded == InputChord.Create(GestureButton.Right, Modifiers.None, new[] { KeyK }),
                "inputs not held simultaneously are not merged");

            recorder = new ChordRecorder();
            recorder.KeyDown(KeyJ, Modifiers.None);
            recorder.KeyDown(KeyK, Modifiers.None);
            recorder.KeyUp(KeyJ, Modifiers.None);
            recorder.KeyUp(KeyK, Modifiers.None);
            Assert.True(recorder.Recorded.KeyTokens == "J+K", "simultaneous keys recorded together");

            recorder = new ChordRecorder();
            recorder.Sync(Modifiers.Shift);
            recorder.Sync(Modifiers.None);
            recorder.KeyDown(KeyK, Modifiers.None);
            recorder.KeyUp(KeyK, Modifiers.None);
            Assert.True(
                recorder.Recorded == InputChord.Create(GestureButton.None, Modifiers.None, new[] { KeyK }),
                "released modifier does not leak into a later chord");

            recorder = new ChordRecorder();
            recorder.MouseDown(GestureButton.Left, Modifiers.None);
            recorder.MouseDown(GestureButton.Right, Modifiers.None);
            recorder.MouseUp(GestureButton.Right, Modifiers.None);
            recorder.MouseUp(GestureButton.Left, Modifiers.None);
            Assert.True(
                recorder.Recorded == new InputChord(GestureButton.Left, Modifiers.None),
                "only the first simultaneous mouse button is bound");
        }

        private static void VanillaOverlap()
        {
            var canvas = VanillaMappings.CanvasControls;
            Assert.True(
                VanillaMappings.FindOverlap(new InputChord(GestureButton.Middle, Modifiers.None), canvas)
                    ?.Contains("Radial menu") == true,
                "middle click overlaps radial menu");
            Assert.True(
                VanillaMappings.FindOverlap(new InputChord(GestureButton.Right, Modifiers.Control), canvas)
                    ?.Contains("Zoom canvas") == true,
                "ctrl+rmb overlaps zoom");
            Assert.True(
                VanillaMappings.FindOverlap(new InputChord(GestureButton.Left, Modifiers.None), canvas)
                    ?.Contains("Select") == true,
                "left mouse overlaps selection");
            Assert.True(
                VanillaMappings.FindOverlap(new InputChord(GestureButton.Left, Modifiers.Alt), canvas) == null,
                "unused chord has no overlap");

            var saveChord = InputChord.Create(GestureButton.None, Modifiers.Control, new[] { 0x53 });
            var menu = new[]
            {
                new VanillaMapping("Ctrl+S", "File → Save Document", new[] { saveChord }),
            };
            Assert.True(
                VanillaMappings.FindOverlap(saveChord, menu)?.Contains("Save Document") == true,
                "provided menu shortcut overlaps");
        }

        private static void Defaults()
        {
            var options = BlendifyOptions.Default;
            Assert.True(options.PanChord.IsBound, "pan bound");
            Assert.True(options.RelayChord == new InputChord(GestureButton.Right, Modifiers.Shift), "relay default");
            Assert.True(options.CutChord == new InputChord(GestureButton.Right, Modifiers.Control), "cut default");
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
