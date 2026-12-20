// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using Grasshopper;
namespace Blendify
{
    /// <summary>Process-wide Blendify preferences with simple key=value persistence.</summary>
    internal static class BlendifySettings
    {
        private const string FileName = "Blendify.preferences";
        private static BlendifyOptions _current = BlendifyOptions.Default;
        private static string _path;
        private static bool _loaded;
        public static BlendifyOptions Current => _current;
        public static string LastSaveError { get; private set; }
        public static event Action Changed;
        public static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                _path = Path.Combine(Folders.SettingsFolder, FileName);
                _current = Parse(ReadValues(_path));
            }
            catch { _current = BlendifyOptions.Default; }
        }
        public static bool Update(BlendifyOptions options)
        {
            var normalized = (options ?? BlendifyOptions.Default).Normalize();
            if (normalized == _current) return true;
            _current = normalized;
            bool saved = true;
            try { Save(); LastSaveError = null; }
            catch (Exception ex) { saved = false; LastSaveError = ex.Message; }
            RaiseChanged();
            return saved;
        }
        public static bool ResetAll() => Update(BlendifyOptions.Default);
        private static void RaiseChanged()
        {
            var handlers = Changed;
            if (handlers == null) return;
            foreach (Action handler in handlers.GetInvocationList())
            {
                try { handler(); }
                catch { }
            }
        }
        private static Dictionary<string, string> ReadValues(string path)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return values;
            foreach (string line in File.ReadAllLines(path))
            {
                int separator = line.IndexOf('=');
                if (separator > 0) values[line.Substring(0, separator).Trim()] = line.Substring(separator + 1);
            }
            return values;
        }
        private static BlendifyOptions Parse(Dictionary<string, string> v)
        {
            var d = BlendifyOptions.Default;
            return (new BlendifyOptions
            {
                PanChord = Chord(v, "keymap.pan", d.PanChord),
                RelayChord = Chord(v, "keymap.relay", d.RelayChord),
                CutChord = Chord(v, "keymap.cut", d.CutChord),
                SuppressInsertConnectModifiers = (Modifiers)Int(v, "keymap.suppressInsertConnect", (int)d.SuppressInsertConnectModifiers),
                AutoInsertEnabled = Bool(v, "behaviour.autoInsert", d.AutoInsertEnabled),
                OpenSearchOnWireDropEnabled = Bool(v, "behaviour.openSearchOnWireDrop", d.OpenSearchOnWireDropEnabled),
                AutoConnectCreatedComponent = Bool(v, "behaviour.autoConnectCreatedComponent", d.AutoConnectCreatedComponent),
                CompactProfilerEnabled = Bool(v, "behaviour.compactProfiler", d.CompactProfilerEnabled),
                ProfilerZeroMilliseconds = Double(v, "profiler.zero", d.ProfilerZeroMilliseconds),
                ProfilerFastMilliseconds = Double(v, "profiler.fast", d.ProfilerFastMilliseconds),
                ProfilerSlowMilliseconds = Double(v, "profiler.slow", d.ProfilerSlowMilliseconds),
                RelayStrokeColor = ColorValue(v, "colour.relayStroke", d.RelayStrokeColor),
                CutStrokeColor = ColorValue(v, "colour.cutStroke", d.CutStrokeColor),
                RelayHighlightColor = ColorValue(v, "colour.relayHighlight", d.RelayHighlightColor),
                CutHighlightColor = ColorValue(v, "colour.cutHighlight", d.CutHighlightColor),
                InsertHighlightColor = ColorValue(v, "colour.insertHighlight", d.InsertHighlightColor),
                Ranking = new SocketRankingWeights(
                    Double(v, "search.exact", d.Ranking.ExactBoost),
                    Double(v, "search.compatible", d.Ranking.CompatibleWeight),
                    Double(v, "search.fallback", d.Ranking.FallbackWeight),
                    Double(v, "search.alias", d.Ranking.AliasBoost),
                    Double(v, "search.core", d.Ranking.CoreBoost)),
            }).Normalize();
        }
        private static string Read(Dictionary<string, string> values, string key)
            => values.TryGetValue(key, out string value) ? value : null;
        private static InputChord Chord(Dictionary<string, string> v, string key, InputChord fallback)
            => InputChord.TryParse(Read(v, key), out var chord) ? chord : fallback;
        private static bool Bool(Dictionary<string, string> v, string key, bool fallback)
            => bool.TryParse(Read(v, key), out bool value) ? value : fallback;
        private static int Int(Dictionary<string, string> v, string key, int fallback)
            => int.TryParse(Read(v, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;
        private static double Double(Dictionary<string, string> v, string key, double fallback)
            => double.TryParse(Read(v, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : fallback;
        private static Color ColorValue(Dictionary<string, string> v, string key, Color fallback)
            => int.TryParse(Read(v, key), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int argb)
                ? Color.FromArgb(argb) : fallback;
        private static void Save()
        {
            if (string.IsNullOrEmpty(_path)) _path = Path.Combine(Folders.SettingsFolder, FileName);
            string directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var o = _current;
            string[] lines =
            {
                "version=1",
                "keymap.pan=" + o.PanChord,
                "keymap.relay=" + o.RelayChord,
                "keymap.cut=" + o.CutChord,
                "keymap.suppressInsertConnect=" + (int)o.SuppressInsertConnectModifiers,
                "behaviour.autoInsert=" + o.AutoInsertEnabled,
                "behaviour.openSearchOnWireDrop=" + o.OpenSearchOnWireDropEnabled,
                "behaviour.autoConnectCreatedComponent=" + o.AutoConnectCreatedComponent,
                "behaviour.compactProfiler=" + o.CompactProfilerEnabled,
                "profiler.zero=" + F(o.ProfilerZeroMilliseconds),
                "profiler.fast=" + F(o.ProfilerFastMilliseconds),
                "profiler.slow=" + F(o.ProfilerSlowMilliseconds),
                "colour.relayStroke=" + Hex(o.RelayStrokeColor),
                "colour.cutStroke=" + Hex(o.CutStrokeColor),
                "colour.relayHighlight=" + Hex(o.RelayHighlightColor),
                "colour.cutHighlight=" + Hex(o.CutHighlightColor),
                "colour.insertHighlight=" + Hex(o.InsertHighlightColor),
                "search.exact=" + F(o.Ranking.ExactBoost),
                "search.compatible=" + F(o.Ranking.CompatibleWeight),
                "search.fallback=" + F(o.Ranking.FallbackWeight),
                "search.alias=" + F(o.Ranking.AliasBoost),
                "search.core=" + F(o.Ranking.CoreBoost),
            };
            string temporary = _path + ".tmp";
            try
            {
                File.WriteAllText(temporary, string.Join(Environment.NewLine, lines), new UTF8Encoding(false));
                File.Move(temporary, _path, true);
            }
            catch
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch { }
                throw;
            }
        }
        private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        private static string Hex(Color color) => color.ToArgb().ToString("X8", CultureInfo.InvariantCulture);
    }
}
