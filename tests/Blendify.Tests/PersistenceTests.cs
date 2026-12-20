// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace Blendify.Tests
{
    internal static class PersistenceTests
    {
        private const int KeyJ = 0x4A;
        private const int KeyK = 0x4B;

        public static void Register(List<(string Name, Action Run)> tests)
        {
            tests.Add(("settings codec round-trip", CodecRoundTrip));
            tests.Add(("settings codec tolerant fields", CodecTolerantFields));
            tests.Add(("settings codec rejects invalid documents", CodecInvalidDocuments));
            tests.Add(("settings file save and load", FileRoundTrip));
        }

        private static BlendifyOptions CustomOptions()
        {
            return (BlendifyOptions.Default with
            {
                PanChord = InputChord.Create(GestureButton.None, Modifiers.None, new[] { KeyK }),
                RelayChord = InputChord.Create(GestureButton.Right, Modifiers.Shift, new[] { KeyJ, KeyK }),
                CutChord = new InputChord(GestureButton.Left, Modifiers.Control),
                SuppressInsertConnectModifiers = Modifiers.Control | Modifiers.Shift,
                AutoInsertEnabled = false,
                OpenSearchOnWireDropEnabled = false,
                AutoConnectCreatedComponent = false,
                CompactProfilerEnabled = false,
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
        }

        private static void CodecRoundTrip()
        {
            var options = CustomOptions();
            string xml = BlendifySettingsCodec.Serialize(options);
            Assert.True(xml.Contains("version=\"1\""), "versioned document");
            Assert.True(
                BlendifySettingsCodec.TryDeserialize(xml, out var loaded, out string error),
                "deserialize success: " + error);
            Assert.True(loaded == options, "all settings survive round-trip");
        }

        private static void CodecTolerantFields()
        {
            const string xml =
                "<BlendifySettings version=\"1\">"
                + "<Keymap pan=\"K+Left\" relay=\"Bad+Chord\" cut=\"None\" suppressInsertConnect=\"8\"/>"
                + "<Behaviour autoInsert=\"notbool\" openSearchOnWireDrop=\"false\"/>"
                + "<Profiler zeroMilliseconds=\"nan\" fastMilliseconds=\"-5\" slowMilliseconds=\"25\"/>"
                + "<Colours relayStroke=\"#80102030\" cutStroke=\"oops\"/>"
                + "<Search exactBoost=\"-2\" coreBoost=\"3.5\"/>"
                + "</BlendifySettings>";
            Assert.True(
                BlendifySettingsCodec.TryDeserialize(xml, out var options, out string error),
                "tolerant parse: " + error);
            var defaults = BlendifyOptions.Default;
            Assert.True(
                options.PanChord == InputChord.Create(GestureButton.Left, Modifiers.None, new[] { KeyK }),
                "valid field kept");
            Assert.True(options.RelayChord == defaults.RelayChord, "invalid chord falls back");
            Assert.True(!options.CutChord.IsBound, "explicit unbound kept");
            Assert.True(
                options.SuppressInsertConnectModifiers == defaults.SuppressInsertConnectModifiers,
                "invalid suppress mask falls back");
            Assert.True(options.AutoInsertEnabled == defaults.AutoInsertEnabled, "invalid bool falls back");
            Assert.True(!options.OpenSearchOnWireDropEnabled, "valid bool kept");
            Assert.True(options.CompactProfilerEnabled == defaults.CompactProfilerEnabled, "missing bool default");
            Assert.True(options.ProfilerZeroMilliseconds == defaults.ProfilerZeroMilliseconds, "NaN fallback");
            Assert.True(options.ProfilerFastMilliseconds == defaults.ProfilerFastMilliseconds, "negative fallback");
            Assert.Near(25f, (float)options.ProfilerSlowMilliseconds, 0.001f, "valid threshold kept");
            Assert.True(options.RelayStrokeColor == Color.FromArgb(255, 16, 32, 48), "alpha forced opaque");
            Assert.True(options.CutStrokeColor == defaults.CutStrokeColor, "invalid colour falls back");
            Assert.True(options.Ranking.ExactBoost == defaults.Ranking.ExactBoost, "negative weight fallback");
            Assert.True(options.Ranking.CoreBoost == 3.5, "valid weight kept");
        }

        private static void CodecInvalidDocuments()
        {
            Assert.True(!BlendifySettingsCodec.TryDeserialize("", out _, out _), "empty rejected");
            Assert.True(!BlendifySettingsCodec.TryDeserialize("<Other/>", out _, out _), "wrong root rejected");
            Assert.True(
                !BlendifySettingsCodec.TryDeserialize("<BlendifySettings version=\"2\"/>", out _, out _),
                "future version rejected");
            Assert.True(
                !BlendifySettingsCodec.TryDeserialize("<BlendifySettings", out _, out _),
                "malformed XML rejected");
        }

        private static void FileRoundTrip()
        {
            string directory = Path.Combine(Path.GetTempPath(), "blendify-tests-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(directory, "preferences.xml");
            try
            {
                var options = CustomOptions();
                BlendifySettingsCodec.Save(path, options);
                Assert.True(BlendifySettingsCodec.TryLoad(path, out var loaded, out string error), "load: " + error);
                Assert.True(loaded == options, "file round-trip equals");

                var changed = (options with { ProfilerSlowMilliseconds = 90.0 }).Normalize();
                BlendifySettingsCodec.Save(path, changed);
                Assert.True(BlendifySettingsCodec.TryLoad(path, out loaded, out error), "reload: " + error);
                Assert.True(loaded == changed, "overwrite equals");
                Assert.True(!File.Exists(path + ".tmp"), "temporary file cleaned up");

                File.WriteAllText(path, "not xml");
                Assert.True(!BlendifySettingsCodec.TryLoad(path, out _, out _), "corrupt file rejected");
                Assert.True(
                    !BlendifySettingsCodec.TryLoad(Path.Combine(directory, "missing.xml"), out _, out _),
                    "missing file rejected");
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }
    }
}
