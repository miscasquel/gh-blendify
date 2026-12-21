// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace Blendify.Tests
{
    internal static class SettingsStoreTests
    {
        private const int KeyJ = 0x4A;
        private const int KeyK = 0x4B;

        public static void Register(List<(string Name, Action Run)> tests)
        {
            tests.Add(("settings store round-trip and overwrite", RoundTrip));
            tests.Add(("settings store tolerant fields", TolerantFields));
            tests.Add(("settings store reports write failure", WriteFailure));
        }

        private static BlendifyOptions Custom() => (BlendifyOptions.Default with
        {
            PanChord = InputChord.Create(GestureButton.None, Modifiers.None, new[] { KeyK }),
            RelayChord = InputChord.Create(GestureButton.Right, Modifiers.Shift, new[] { KeyJ, KeyK }),
            CutChord = new InputChord(GestureButton.Left, Modifiers.Control),
            SuppressInsertConnectModifiers = Modifiers.Control | Modifiers.Shift,
            AutoInsertEnabled = false,
            InsertOffsetEnabled = false,
            OpenSearchOnWireDropEnabled = false,
            AutoConnectCreatedComponent = false,
            CompactProfilerEnabled = false,
            ProfilerFontSize = 9.5,
            ProfilerZeroMilliseconds = 0.25,
            ProfilerFastMilliseconds = 7.5,
            ProfilerSlowMilliseconds = 75.0,
            RelayStrokeColor = Color.FromArgb(10, 20, 30),
            CutStrokeColor = Color.FromArgb(40, 50, 60),
            RelayHighlightColor = Color.FromArgb(70, 80, 90),
            CutHighlightColor = Color.FromArgb(100, 110, 120),
            InsertHighlightColor = Color.FromArgb(130, 140, 150),
            Ranking = new SocketRankingWeights(3.0, 1.2, 0.3, 2.1, 1.7),
        }).Normalize();

        private static void RoundTrip()
        {
            string dir = Path.Combine(Path.GetTempPath(), "blendify-store-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir, "prefs");
            try
            {
                var options = Custom();
                SettingsStore.Save(path, options);
                Assert.True(SettingsStore.Load(path) == options, "file round-trip");
                Assert.True(!File.Exists(path + ".tmp"), "temp file cleaned up");
                var changed = (options with { ProfilerSlowMilliseconds = 90.0 }).Normalize();
                SettingsStore.Save(path, changed);
                Assert.True(SettingsStore.Load(path) == changed, "overwrite held");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void WriteFailure()
        {
            string dir = Path.Combine(Path.GetTempPath(), "blendify-store-" + Guid.NewGuid().ToString("N"));
            string blocker = Path.Combine(dir, "blocker");
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(blocker, "x");
                bool threw = false;
                try { SettingsStore.Save(Path.Combine(blocker, "prefs"), BlendifyOptions.Default); }
                catch { threw = true; }
                Assert.True(threw, "write failure surfaces as exception");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static void TolerantFields()
        {
            string dir = Path.Combine(Path.GetTempPath(), "blendify-store-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir, "prefs");
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllLines(path, new[]
                {
                    "keymap.pan=Left|None|75",
                    "keymap.relay=Bad",
                    "keymap.cut=None",
                    "keymap.suppressInsertConnect=8",
                    "behaviour.autoInsert=notbool",
                    "behaviour.insertOffset=notbool",
                    "behaviour.openSearchOnWireDrop=false",
                    "profiler.size=nan",
                    "profiler.zero=nan",
                    "profiler.fast=-5",
                    "colour.relayStroke=0x80102030",
                    "colour.cutStroke=oops",
                    "search.exact=-2",
                    "search.core=3.5",
                });
                var o = SettingsStore.Load(path);
                var d = BlendifyOptions.Default;
                Assert.True(o.PanChord == InputChord.Create(GestureButton.Left, Modifiers.None, new[] { KeyK }), "valid chord kept");
                Assert.True(o.RelayChord == d.RelayChord, "invalid chord falls back");
                Assert.True(!o.CutChord.IsBound, "explicit unbound kept");
                Assert.True(o.SuppressInsertConnectModifiers == d.SuppressInsertConnectModifiers, "invalid mask fallback");
                Assert.True(o.AutoInsertEnabled == d.AutoInsertEnabled, "invalid bool fallback");
                Assert.True(o.InsertOffsetEnabled == d.InsertOffsetEnabled, "invalid insert offset fallback");
                Assert.True(!o.OpenSearchOnWireDropEnabled, "valid bool kept");
                Assert.True(o.ProfilerFontSize == d.ProfilerFontSize, "NaN profiler size fallback");
                Assert.True(o.ProfilerZeroMilliseconds == d.ProfilerZeroMilliseconds, "NaN fallback");
                Assert.True(o.ProfilerFastMilliseconds == d.ProfilerFastMilliseconds, "negative fallback");
                Assert.True(o.RelayStrokeColor == d.RelayStrokeColor, "invalid colour fallback");
                Assert.True(o.Ranking.ExactBoost == d.Ranking.ExactBoost, "negative weight fallback");
                Assert.True(o.Ranking.CoreBoost == 3.5, "valid weight kept");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
