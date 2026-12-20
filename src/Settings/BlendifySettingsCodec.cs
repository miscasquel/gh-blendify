// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml.Linq;

namespace Blendify
{
    /// <summary>
    /// Versioned, fault-tolerant persistence format for Blendify preferences. File I/O is
    /// explicit and throws on failure so callers can report save errors.
    /// </summary>
    internal static class BlendifySettingsCodec
    {
        public const int CurrentVersion = 1;

        private const string RootName = "BlendifySettings";

        public static string Serialize(BlendifyOptions options)
        {
            var root = new XElement(
                RootName,
                new XAttribute("version", CurrentVersion),
                new XElement(
                    "Keymap",
                    Attr("pan", options.PanChord.ToString()),
                    Attr("relay", options.RelayChord.ToString()),
                    Attr("cut", options.CutChord.ToString()),
                    Attr("suppressInsertConnect", (int)options.SuppressInsertConnectModifiers)),
                new XElement(
                    "Behaviour",
                    Attr("autoInsert", options.AutoInsertEnabled),
                    Attr("openSearchOnWireDrop", options.OpenSearchOnWireDropEnabled),
                    Attr("autoConnectCreatedComponent", options.AutoConnectCreatedComponent),
                    Attr("compactProfiler", options.CompactProfilerEnabled)),
                new XElement(
                    "Profiler",
                    Attr("zeroMilliseconds", FormatDouble(options.ProfilerZeroMilliseconds)),
                    Attr("fastMilliseconds", FormatDouble(options.ProfilerFastMilliseconds)),
                    Attr("slowMilliseconds", FormatDouble(options.ProfilerSlowMilliseconds))),
                new XElement(
                    "Colours",
                    Attr("relayStroke", FormatColor(options.RelayStrokeColor)),
                    Attr("cutStroke", FormatColor(options.CutStrokeColor)),
                    Attr("relayHighlight", FormatColor(options.RelayHighlightColor)),
                    Attr("cutHighlight", FormatColor(options.CutHighlightColor)),
                    Attr("insertHighlight", FormatColor(options.InsertHighlightColor))),
                new XElement(
                    "Search",
                    Attr("exactBoost", FormatDouble(options.Ranking.ExactBoost)),
                    Attr("compatibleWeight", FormatDouble(options.Ranking.CompatibleWeight)),
                    Attr("fallbackWeight", FormatDouble(options.Ranking.FallbackWeight)),
                    Attr("aliasBoost", FormatDouble(options.Ranking.AliasBoost)),
                    Attr("coreBoost", FormatDouble(options.Ranking.CoreBoost))));
            return new XDocument(new XDeclaration("1.0", "utf-8", null), root).ToString();
        }

        public static bool TryDeserialize(string xml, out BlendifyOptions options, out string error)
        {
            options = BlendifyOptions.Default;
            error = null;
            if (string.IsNullOrWhiteSpace(xml))
            {
                error = "Settings document is empty.";
                return false;
            }

            try
            {
                var root = XDocument.Parse(xml).Root;
                if (root == null || root.Name.LocalName != RootName)
                {
                    error = "Unrecognized settings document.";
                    return false;
                }
                int version = ReadInt(root.Attribute("version")?.Value, 0);
                if (version < 1 || version > CurrentVersion)
                {
                    error = "Unsupported settings version " + version.ToString(CultureInfo.InvariantCulture) + ".";
                    return false;
                }

                var defaults = BlendifyOptions.Default;
                var keymap = root.Element("Keymap");
                var behaviour = root.Element("Behaviour");
                var profiler = root.Element("Profiler");
                var colours = root.Element("Colours");
                var search = root.Element("Search");
                options = (defaults with
                {
                    PanChord = ReadChord(keymap, "pan", defaults.PanChord),
                    RelayChord = ReadChord(keymap, "relay", defaults.RelayChord),
                    CutChord = ReadChord(keymap, "cut", defaults.CutChord),
                    SuppressInsertConnectModifiers = (Modifiers)ReadInt(
                        Display(keymap, "suppressInsertConnect"),
                        (int)defaults.SuppressInsertConnectModifiers),
                    AutoInsertEnabled = ReadBool(
                        Display(behaviour, "autoInsert"), defaults.AutoInsertEnabled),
                    OpenSearchOnWireDropEnabled = ReadBool(
                        Display(behaviour, "openSearchOnWireDrop"), defaults.OpenSearchOnWireDropEnabled),
                    AutoConnectCreatedComponent = ReadBool(
                        Display(behaviour, "autoConnectCreatedComponent"), defaults.AutoConnectCreatedComponent),
                    CompactProfilerEnabled = ReadBool(
                        Display(behaviour, "compactProfiler"), defaults.CompactProfilerEnabled),
                    ProfilerZeroMilliseconds = ReadDouble(
                        Display(profiler, "zeroMilliseconds"), defaults.ProfilerZeroMilliseconds),
                    ProfilerFastMilliseconds = ReadDouble(
                        Display(profiler, "fastMilliseconds"), defaults.ProfilerFastMilliseconds),
                    ProfilerSlowMilliseconds = ReadDouble(
                        Display(profiler, "slowMilliseconds"), defaults.ProfilerSlowMilliseconds),
                    RelayStrokeColor = ReadColor(
                        Display(colours, "relayStroke"), defaults.RelayStrokeColor),
                    CutStrokeColor = ReadColor(
                        Display(colours, "cutStroke"), defaults.CutStrokeColor),
                    RelayHighlightColor = ReadColor(
                        Display(colours, "relayHighlight"), defaults.RelayHighlightColor),
                    CutHighlightColor = ReadColor(
                        Display(colours, "cutHighlight"), defaults.CutHighlightColor),
                    InsertHighlightColor = ReadColor(
                        Display(colours, "insertHighlight"), defaults.InsertHighlightColor),
                    Ranking = new SocketRankingWeights(
                        ReadDouble(Display(search, "exactBoost"), defaults.Ranking.ExactBoost),
                        ReadDouble(Display(search, "compatibleWeight"), defaults.Ranking.CompatibleWeight),
                        ReadDouble(Display(search, "fallbackWeight"), defaults.Ranking.FallbackWeight),
                        ReadDouble(Display(search, "aliasBoost"), defaults.Ranking.AliasBoost),
                        ReadDouble(Display(search, "coreBoost"), defaults.Ranking.CoreBoost)),
                }).Normalize();
                return true;
            }
            catch (Exception ex)
            {
                options = BlendifyOptions.Default;
                error = ex.Message;
                return false;
            }
        }

        public static bool TryLoad(string path, out BlendifyOptions options, out string error)
        {
            options = BlendifyOptions.Default;
            error = null;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                error = "Settings file not found.";
                return false;
            }
            try
            {
                return TryDeserialize(File.ReadAllText(path, Encoding.UTF8), out options, out error);
            }
            catch (Exception ex)
            {
                options = BlendifyOptions.Default;
                error = ex.Message;
                return false;
            }
        }

        public static void Save(string path, BlendifyOptions options)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new InvalidOperationException("Settings path is unavailable.");
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            string temporary = path + ".tmp";
            try
            {
                File.WriteAllText(temporary, Serialize(options), new UTF8Encoding(false));
                File.Move(temporary, path, true);
            }
            catch
            {
                try
                {
                    if (File.Exists(temporary))
                        File.Delete(temporary);
                }
                catch
                {
                }
                throw;
            }
        }

        private static XAttribute Attr(string name, object value)
            => new XAttribute(name, Convert.ToString(value, CultureInfo.InvariantCulture));

        private static XAttribute Attr(string name, bool value)
            => new XAttribute(name, value ? "true" : "false");

        private static string FormatDouble(double value)
            => value.ToString("R", CultureInfo.InvariantCulture);

        private static string FormatColor(Color color)
            => "#" + color.ToArgb().ToString("X8", CultureInfo.InvariantCulture);

        private static string Display(XElement element, string attribute)
            => element?.Attribute(attribute)?.Value;

        private static InputChord ReadChord(XElement element, string attribute, InputChord fallback)
        {
            string text = Display(element, attribute);
            return InputChord.TryParse(text, out var chord) ? chord : fallback;
        }

        private static bool ReadBool(string text, bool fallback)
            => bool.TryParse((text ?? string.Empty).Trim(), out bool value) ? value : fallback;

        private static int ReadInt(string text, int fallback)
            => int.TryParse(
                (text ?? string.Empty).Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int value)
                ? value
                : fallback;

        private static double ReadDouble(string text, double fallback)
            => double.TryParse(
                (text ?? string.Empty).Trim(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double value)
                ? value
                : fallback;

        private static Color ReadColor(string text, Color fallback)
        {
            if (string.IsNullOrWhiteSpace(text))
                return fallback;
            string hex = text.Trim();
            if (hex.StartsWith("#", StringComparison.Ordinal))
                hex = hex.Substring(1);
            if (hex.Length != 8
                || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int argb))
                return fallback;
            return Color.FromArgb(argb);
        }
    }
}
