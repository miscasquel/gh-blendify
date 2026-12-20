// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Drawing;
using Grasshopper.Kernel;

namespace Blendify
{
    /// <summary>
    /// Process-wide Blendify preferences. Changes are applied live, persisted through a
    /// Grasshopper settings server and broadcast to controls and overlays.
    /// </summary>
    internal static class BlendifySettings
    {
        private const string DatabaseName = "Blendify";

        private static class SettingKeys
        {
            public const string Pan = "Keymap.Pan";
            public const string Relay = "Keymap.Relay";
            public const string Cut = "Keymap.Cut";
            public const string SuppressInsertConnect = "Keymap.SuppressInsertConnect";
            public const string AutoInsert = "Behaviour.AutoInsert";
            public const string OpenSearchOnWireDrop = "Behaviour.OpenSearchOnWireDrop";
            public const string AutoConnectCreatedComponent = "Behaviour.AutoConnectCreatedComponent";
            public const string CompactProfiler = "Behaviour.CompactProfiler";
            public const string ProfilerZero = "Profiler.ZeroMilliseconds";
            public const string ProfilerFast = "Profiler.FastMilliseconds";
            public const string ProfilerSlow = "Profiler.SlowMilliseconds";
            public const string RelayStroke = "Colours.RelayStroke";
            public const string CutStroke = "Colours.CutStroke";
            public const string RelayHighlight = "Colours.RelayHighlight";
            public const string CutHighlight = "Colours.CutHighlight";
            public const string InsertHighlight = "Colours.InsertHighlight";
            public const string ExactBoost = "Search.ExactBoost";
            public const string CompatibleWeight = "Search.CompatibleWeight";
            public const string FallbackWeight = "Search.FallbackWeight";
            public const string AliasBoost = "Search.AliasBoost";
            public const string CoreBoost = "Search.CoreBoost";
        }

        private static BlendifyOptions _current = BlendifyOptions.Default;
        private static GH_SettingsServer _server;
        private static bool _loaded;

        public static BlendifyOptions Current => _current;

        public static string LastSaveError { get; private set; }

        public static event Action Changed;

        public static void Load()
        {
            if (_loaded)
                return;
            _loaded = true;
            try
            {
                _server = new GH_SettingsServer(DatabaseName);
                _current = Read(_server);
            }
            catch
            {
                _current = BlendifyOptions.Default;
            }
        }

        public static bool Update(BlendifyOptions options)
        {
            var normalized = (options ?? BlendifyOptions.Default).Normalize();
            if (normalized == _current)
                return true;
            _current = normalized;
            bool saved = true;
            try
            {
                Save();
                LastSaveError = null;
            }
            catch (Exception ex)
            {
                saved = false;
                LastSaveError = ex.Message;
            }
            RaiseChanged();
            return saved;
        }

        public static bool ResetAll() => Update(BlendifyOptions.Default);

        private static void RaiseChanged()
        {
            var handlers = Changed;
            if (handlers == null)
                return;
            foreach (Action handler in handlers.GetInvocationList())
            {
                try
                {
                    handler();
                }
                catch
                {
                    // A faulty listener must not prevent the remaining controls from refreshing.
                }
            }
        }

        private static BlendifyOptions Read(GH_SettingsServer server)
        {
            var defaults = BlendifyOptions.Default;
            var options = defaults with
            {
                PanChord = ReadChord(server, SettingKeys.Pan, defaults.PanChord),
                RelayChord = ReadChord(server, SettingKeys.Relay, defaults.RelayChord),
                CutChord = ReadChord(server, SettingKeys.Cut, defaults.CutChord),
                SuppressInsertConnectModifiers = (Modifiers)ReadInt(
                    server, SettingKeys.SuppressInsertConnect, (int)defaults.SuppressInsertConnectModifiers),
                AutoInsertEnabled = ReadBool(server, SettingKeys.AutoInsert, defaults.AutoInsertEnabled),
                OpenSearchOnWireDropEnabled = ReadBool(
                    server, SettingKeys.OpenSearchOnWireDrop, defaults.OpenSearchOnWireDropEnabled),
                AutoConnectCreatedComponent = ReadBool(
                    server, SettingKeys.AutoConnectCreatedComponent, defaults.AutoConnectCreatedComponent),
                CompactProfilerEnabled = ReadBool(
                    server, SettingKeys.CompactProfiler, defaults.CompactProfilerEnabled),
                ProfilerZeroMilliseconds = ReadDouble(
                    server, SettingKeys.ProfilerZero, defaults.ProfilerZeroMilliseconds),
                ProfilerFastMilliseconds = ReadDouble(
                    server, SettingKeys.ProfilerFast, defaults.ProfilerFastMilliseconds),
                ProfilerSlowMilliseconds = ReadDouble(
                    server, SettingKeys.ProfilerSlow, defaults.ProfilerSlowMilliseconds),
                RelayStrokeColor = ReadColor(server, SettingKeys.RelayStroke, defaults.RelayStrokeColor),
                CutStrokeColor = ReadColor(server, SettingKeys.CutStroke, defaults.CutStrokeColor),
                RelayHighlightColor = ReadColor(server, SettingKeys.RelayHighlight, defaults.RelayHighlightColor),
                CutHighlightColor = ReadColor(server, SettingKeys.CutHighlight, defaults.CutHighlightColor),
                InsertHighlightColor = ReadColor(server, SettingKeys.InsertHighlight, defaults.InsertHighlightColor),
                Ranking = new SocketRankingWeights(
                    ReadDouble(server, SettingKeys.ExactBoost, defaults.Ranking.ExactBoost),
                    ReadDouble(server, SettingKeys.CompatibleWeight, defaults.Ranking.CompatibleWeight),
                    ReadDouble(server, SettingKeys.FallbackWeight, defaults.Ranking.FallbackWeight),
                    ReadDouble(server, SettingKeys.AliasBoost, defaults.Ranking.AliasBoost),
                    ReadDouble(server, SettingKeys.CoreBoost, defaults.Ranking.CoreBoost)),
            };
            return options.Normalize();
        }

        private static InputChord ReadChord(GH_SettingsServer server, string key, InputChord fallback)
        {
            try
            {
                string stored = server.GetValue(key, fallback.ToString());
                return InputChord.TryParse(stored, out var chord) ? chord : fallback;
            }
            catch
            {
                return fallback;
            }
        }

        private static bool ReadBool(GH_SettingsServer server, string key, bool fallback)
        {
            try
            {
                return server.GetValue(key, fallback);
            }
            catch
            {
                return fallback;
            }
        }

        private static int ReadInt(GH_SettingsServer server, string key, int fallback)
        {
            try
            {
                return server.GetValue(key, fallback);
            }
            catch
            {
                return fallback;
            }
        }

        private static double ReadDouble(GH_SettingsServer server, string key, double fallback)
        {
            try
            {
                return server.GetValue(key, fallback);
            }
            catch
            {
                return fallback;
            }
        }

        private static Color ReadColor(GH_SettingsServer server, string key, Color fallback)
        {
            try
            {
                return server.GetValue(key, fallback);
            }
            catch
            {
                return fallback;
            }
        }

        private static void Save()
        {
            if (_server == null)
                _server = new GH_SettingsServer(DatabaseName, false);

            var options = _current;
            _server.SetValue(SettingKeys.Pan, options.PanChord.ToString());
            _server.SetValue(SettingKeys.Relay, options.RelayChord.ToString());
            _server.SetValue(SettingKeys.Cut, options.CutChord.ToString());
            _server.SetValue(SettingKeys.SuppressInsertConnect, (int)options.SuppressInsertConnectModifiers);
            _server.SetValue(SettingKeys.AutoInsert, options.AutoInsertEnabled);
            _server.SetValue(SettingKeys.OpenSearchOnWireDrop, options.OpenSearchOnWireDropEnabled);
            _server.SetValue(SettingKeys.AutoConnectCreatedComponent, options.AutoConnectCreatedComponent);
            _server.SetValue(SettingKeys.CompactProfiler, options.CompactProfilerEnabled);
            _server.SetValue(SettingKeys.ProfilerZero, options.ProfilerZeroMilliseconds);
            _server.SetValue(SettingKeys.ProfilerFast, options.ProfilerFastMilliseconds);
            _server.SetValue(SettingKeys.ProfilerSlow, options.ProfilerSlowMilliseconds);
            _server.SetValue(SettingKeys.RelayStroke, options.RelayStrokeColor);
            _server.SetValue(SettingKeys.CutStroke, options.CutStrokeColor);
            _server.SetValue(SettingKeys.RelayHighlight, options.RelayHighlightColor);
            _server.SetValue(SettingKeys.CutHighlight, options.CutHighlightColor);
            _server.SetValue(SettingKeys.InsertHighlight, options.InsertHighlightColor);
            _server.SetValue(SettingKeys.ExactBoost, options.Ranking.ExactBoost);
            _server.SetValue(SettingKeys.CompatibleWeight, options.Ranking.CompatibleWeight);
            _server.SetValue(SettingKeys.FallbackWeight, options.Ranking.FallbackWeight);
            _server.SetValue(SettingKeys.AliasBoost, options.Ranking.AliasBoost);
            _server.SetValue(SettingKeys.CoreBoost, options.Ranking.CoreBoost);
            _server.WritePersistentSettings();
        }
    }
}
