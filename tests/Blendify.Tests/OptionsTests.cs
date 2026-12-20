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
            Assert.True(InputChord.TryParse("Right|Control, Shift, Alt|", out var chord), "flags parse");
            Assert.True(
                chord == new InputChord(GestureButton.Right, Modifiers.Control | Modifiers.Shift | Modifiers.Alt),
                "parsed chord value");
            Assert.True(
                InputChord.TryParse(chord.ToString(), out var roundTrip) && roundTrip == chord,
                "canonical round-trip");
            Assert.True(InputChord.TryParse("Right|Control|75", out var keyMouse), "key plus mouse parse");
            Assert.True(
                keyMouse == InputChord.Create(GestureButton.Right, Modifiers.Control, new[] { KeyK }),
                "numeric key chord equality");
            Assert.True(keyMouse.ToString() == "Right|Control|75", "canonical key storage");
            var multi = InputChord.Create(
                GestureButton.None, Modifiers.None, new[] { KeyK, KeyJ, KeyK, 0, 16, 999 });
            Assert.True(multi.KeyCodes == "74,75", "keys sorted, deduplicated, invalid filtered");
            Assert.True(InputChord.TryParse("None", out var unbound), "unbound literal");
            Assert.True(!unbound.IsBound && unbound.ToString() == "None", "unbound round-trip");
            Assert.True(!InputChord.TryParse("", out _), "empty rejected");
            Assert.True(!InputChord.TryParse("Ctrl+Middle", out _), "old text format rejected");
            Assert.True(!InputChord.TryParse("Right|Bad|75", out _), "bad modifiers rejected");
            Assert.True(!InputChord.TryParse("Right|Control|16", out _), "modifier key rejected");
            Assert.True(!InputChord.TryParse("Right|Control|999", out _), "invalid vk rejected");
            Assert.True(!InputChord.TryParse("Right|Control|0", out _), "zero vk rejected");
        }
        private static void ChordValidation()
        {
            Assert.True(new InputChord(GestureButton.Middle, Modifiers.None).TryValidate(out _), "plain middle");
            Assert.True(new InputChord(GestureButton.Left, Modifiers.None).TryValidate(out _), "plain left");
            Assert.True(new InputChord(GestureButton.Right, Modifiers.None).TryValidate(out _), "plain right");
            Assert.True(
                InputChord.Create(GestureButton.None, Modifiers.Control, new[] { KeyK }).TryValidate(out _),
                "keyboard-only chord");
            Assert.True(
                InputChord.Create(GestureButton.Left, Modifiers.None, new[] { KeyJ, KeyK }).TryValidate(out _),
                "multi-key plus mouse");
            Assert.True(InputChord.Unbound.TryValidate(out _), "unbound");
            Assert.True(
                !new InputChord(GestureButton.None, Modifiers.Alt).TryValidate(out _),
                "modifiers alone rejected");
            Assert.True(
                !(InputChord.Unbound with { KeyCodes = "Bogus" }).TryValidate(out _),
                "bad key codes rejected");
            Assert.True(
                !(InputChord.Unbound with { Modifiers = (Modifiers)8 }).TryValidate(out _),
                "unknown modifier rejected");
            Assert.True(
                !(InputChord.Unbound with { Button = (GestureButton)9 }).TryValidate(out _),
                "unknown button rejected");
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
                "exact modifiers required");
            Assert.True(
                options.TryMatchChord(GestureButton.Right, Modifiers.Shift, NoKeys, out action)
                    && action == GestureAction.InsertRelay,
                "default relay");
            Assert.True(
                options.TryMatchChord(GestureButton.Right, Modifiers.Control, NoKeys, out action)
                    && action == GestureAction.CutWires,
                "default cut");
            Assert.True(
                !options.TryMatchChord(GestureButton.Right, Modifiers.Control | Modifiers.Shift, NoKeys, out _),
                "combined modifiers unbound");
            Assert.True(!options.TryMatchChord(GestureButton.Right, Modifiers.None, NoKeys, out _), "plain rmb stock");
            var keyOnly = options.WithChord(
                GestureAction.PanCanvas,
                InputChord.Create(GestureButton.None, Modifiers.None, new[] { KeyK }));
            Assert.True(
                keyOnly.TryMatchChord(GestureButton.Left, Modifiers.None, KeyKDown, out action)
                    && action == GestureAction.PanCanvas,
                "keyboard-only chord matches left drag");
            Assert.True(
                !keyOnly.TryMatchChord(GestureButton.Left, Modifiers.None, NoKeys, out _),
                "keyboard-only chord needs key");
            Assert.True(
                !keyOnly.TryMatchChord(GestureButton.Middle, Modifiers.None, KeyKDown, out _),
                "keyboard-only chord uses left button");
            var multiKey = options.WithChord(
                GestureAction.CutWires,
                InputChord.Create(GestureButton.None, Modifiers.None, new[] { KeyJ, KeyK }));
            Assert.True(
                multiKey.TryMatchChord(GestureButton.Left, Modifiers.None, KeysJAndKDown, out action)
                    && action == GestureAction.CutWires,
                "multi-key chord matches when all keys held");
            Assert.True(
                !multiKey.TryMatchChord(GestureButton.Left, Modifiers.None, KeyKDown, out _),
                "multi-key chord needs every key");
            var keyMouse = options.WithChord(
                GestureAction.InsertRelay,
                InputChord.Create(GestureButton.Right, Modifiers.Shift, new[] { KeyK }));
            Assert.True(
                keyMouse.TryMatchChord(GestureButton.Right, Modifiers.Shift, KeyKDown, out action)
                    && action == GestureAction.InsertRelay,
                "keyboard plus mouse chord matches");
            Assert.True(
                !keyMouse.TryMatchChord(GestureButton.Right, Modifiers.Shift, NoKeys, out _),
                "keyboard plus mouse chord needs key");
            Assert.True(
                !keyMouse.TryMatchChord(GestureButton.Left, Modifiers.Shift, KeyKDown, out _),
                "keyboard plus mouse chord needs button");
            var specificCut = options.WithChord(
                GestureAction.CutWires,
                InputChord.Create(GestureButton.Middle, Modifiers.None, new[] { KeyK }));
            Assert.True(
                specificCut.TryMatchChord(GestureButton.Middle, Modifiers.None, KeyKDown, out action)
                    && action == GestureAction.CutWires,
                "more specific chord outranks plain button");
            Assert.True(
                specificCut.TryMatchChord(GestureButton.Middle, Modifiers.None, NoKeys, out action)
                    && action == GestureAction.PanCanvas,
                "plain binding works without key");
            Assert.True(
                specificCut.FindChordConflict(
                    GestureAction.CutWires,
                    InputChord.Create(GestureButton.Middle, Modifiers.None, new[] { KeyK })) == null,
                "different specificity is not a conflict");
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
                "bare left button works without key");
            Assert.True(
                keyPanAndLeftCut.FindChordConflict(
                    GestureAction.CutWires,
                    new InputChord(GestureButton.Left, Modifiers.None)) == null,
                "different key counts are not a conflict");
            var ambiguous = keyPan.WithChord(
                GestureAction.CutWires,
                InputChord.Create(GestureButton.Left, Modifiers.None, new[] { KeyJ }));
            Assert.True(
                ambiguous.FindChordConflict(
                    GestureAction.CutWires,
                    InputChord.Create(GestureButton.Left, Modifiers.None, new[] { KeyJ }))
                    == GestureAction.PanCanvas,
                "same specificity conflicts");
            var unboundCut = options.WithChord(GestureAction.CutWires, InputChord.Unbound);
            Assert.True(
                !unboundCut.TryMatchChord(GestureButton.Right, Modifiers.Control, NoKeys, out _),
                "unbound disabled");
            var keyChord = InputChord.Create(GestureButton.Right, Modifiers.Shift, new[] { KeyK });
            Assert.True(
                options.FindChordConflict(GestureAction.PanCanvas, new InputChord(GestureButton.Right, Modifiers.Shift))
                    == GestureAction.InsertRelay,
                "conflict reports owner");
            Assert.True(
                options.WithChord(GestureAction.PanCanvas, keyChord)
                    .FindChordConflict(GestureAction.CutWires, keyChord) == GestureAction.PanCanvas,
                "keyboard conflict by value");
            Assert.True(
                options.FindChordConflict(
                    GestureAction.InsertRelay, new InputChord(GestureButton.Right, Modifiers.Shift)) == null,
                "same action is not a conflict");
            Assert.True(
                options.FindChordConflict(GestureAction.PanCanvas, InputChord.Unbound) == null,
                "unbound never conflicts");
        }
        private static void Normalization()
        {
            Assert.True(BlendifyOptions.Default.Normalize() == BlendifyOptions.Default, "default stable");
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
                "duplicate returns to free default");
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
            Assert.True(!resolved.RelayChord.IsBound, "conflicting default unbound");
            var unbound = (BlendifyOptions.Default with { RelayChord = InputChord.Unbound }).Normalize();
            Assert.True(!unbound.RelayChord.IsBound, "unbound survives");
            var semantic = (BlendifyOptions.Default with
            {
                PanChord = InputChord.Create(GestureButton.Left, Modifiers.None, new[] { KeyK }),
                CutChord = InputChord.Create(GestureButton.Left, Modifiers.None, new[] { KeyJ }),
            }).Normalize();
            Assert.True(
                semantic.PanChord == InputChord.Create(GestureButton.Left, Modifiers.None, new[] { KeyK }),
                "first semantic chord kept");
            Assert.True(semantic.CutChord == BlendifyOptions.Default.CutChord, "semantic conflict falls back");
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
            Assert.True(invalidThreshold == BlendifyOptions.Default, "invalid thresholds default");
            var colour = (BlendifyOptions.Default with
            {
                CutStrokeColor = Color.FromArgb(120, 10, 20, 30),
                RelayHighlightColor = Color.Empty,
            }).Normalize();
            Assert.True(colour.CutStrokeColor == Color.FromArgb(255, 10, 20, 30), "colour forced opaque");
            Assert.True(colour.RelayHighlightColor == BlendifyOptions.Default.RelayHighlightColor, "empty fallback");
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
            Assert.True(options.IsInsertConnectSuppressed(Modifiers.Alt), "Alt suppresses");
            Assert.True(options.IsInsertConnectSuppressed(Modifiers.Control | Modifiers.Alt), "superset suppresses");
            Assert.True(!options.IsInsertConnectSuppressed(Modifiers.Shift), "other modifier");
            Assert.True(!options.IsInsertConnectSuppressed(Modifiers.None), "no modifier");
            var combo = options with { SuppressInsertConnectModifiers = Modifiers.Control | Modifiers.Shift };
            Assert.True(!combo.IsInsertConnectSuppressed(Modifiers.Control), "all required needed");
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
            Assert.True(recorder.IsIdle && recorder.HasPrimary, "released");
            Assert.True(
                recorder.Recorded == new InputChord(GestureButton.Right, Modifiers.Shift),
                "button and modifier recorded together");
            recorder = new ChordRecorder();
            recorder.MouseDown(GestureButton.Right, Modifiers.None);
            recorder.Sync(Modifiers.Shift);
            recorder.Sync(Modifiers.None);
            recorder.KeyDown(KeyK, Modifiers.None);
            recorder.KeyUp(KeyK, Modifiers.None);
            recorder.MouseUp(GestureButton.Right, Modifiers.None);
            Assert.True(recorder.IsIdle, "overlap released");
            Assert.True(
                recorder.Recorded == InputChord.Create(GestureButton.Right, Modifiers.None, new[] { KeyK }),
                "non-simultaneous inputs not merged");
            recorder = new ChordRecorder();
            recorder.KeyDown(KeyJ, Modifiers.None);
            recorder.KeyDown(KeyK, Modifiers.None);
            recorder.KeyUp(KeyJ, Modifiers.None);
            recorder.KeyUp(KeyK, Modifiers.None);
            Assert.True(recorder.Recorded.KeyCodes == "74,75", "simultaneous keys recorded");
            recorder = new ChordRecorder();
            recorder.Sync(Modifiers.Shift);
            recorder.Sync(Modifiers.None);
            recorder.KeyDown(KeyK, Modifiers.None);
            recorder.KeyUp(KeyK, Modifiers.None);
            Assert.True(
                recorder.Recorded == InputChord.Create(GestureButton.None, Modifiers.None, new[] { KeyK }),
                "released modifier does not leak");
            recorder = new ChordRecorder();
            recorder.MouseDown(GestureButton.Left, Modifiers.None);
            recorder.MouseDown(GestureButton.Right, Modifiers.None);
            recorder.MouseUp(GestureButton.Right, Modifiers.None);
            recorder.MouseUp(GestureButton.Left, Modifiers.None);
            Assert.True(
                recorder.Recorded == new InputChord(GestureButton.Left, Modifiers.None),
                "first mouse button kept");
        }
        private static void VanillaOverlap()
        {
            var canvas = VanillaMappings.CanvasControls;
            Assert.True(
                VanillaMappings.FindOverlap(new InputChord(GestureButton.Middle, Modifiers.None), canvas)
                    ?.Contains("Radial menu") == true,
                "middle overlaps radial menu");
            Assert.True(
                VanillaMappings.FindOverlap(new InputChord(GestureButton.Right, Modifiers.Control), canvas)
                    ?.Contains("Zoom canvas") == true,
                "ctrl+rmb overlaps zoom");
            Assert.True(
                VanillaMappings.FindOverlap(new InputChord(GestureButton.Left, Modifiers.None), canvas)
                    ?.Contains("Select") == true,
                "left overlaps selection");
            Assert.True(
                VanillaMappings.FindOverlap(new InputChord(GestureButton.Left, Modifiers.Alt), canvas) == null,
                "unused chord no overlap");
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
            Assert.True(options.ProfilerZeroMilliseconds == 0.05, "zero default");
            Assert.True(options.ProfilerFastMilliseconds == 5.0, "fast default");
            Assert.True(options.ProfilerSlowMilliseconds == 50.0, "slow default");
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
