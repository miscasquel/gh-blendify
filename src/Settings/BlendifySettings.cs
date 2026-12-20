// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Grasshopper.Kernel;

namespace Blendify
{
    /// <summary>Maps WinForms input state onto the settings keymap types.</summary>
    internal static class InputMapping
    {
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        public static Modifiers ToModifiers(Keys keys)
        {
            Modifiers modifiers = Modifiers.None;
            if ((keys & Keys.Control) != Keys.None)
                modifiers |= Modifiers.Control;
            if ((keys & Keys.Shift) != Keys.None)
                modifiers |= Modifiers.Shift;
            if ((keys & Keys.Alt) != Keys.None)
                modifiers |= Modifiers.Alt;
            return modifiers;
        }

        public static GestureButton ToGestureButton(MouseButtons button)
        {
            switch (button)
            {
                case MouseButtons.Left:
                    return GestureButton.Left;
                case MouseButtons.Middle:
                    return GestureButton.Middle;
                case MouseButtons.Right:
                    return GestureButton.Right;
                default:
                    return GestureButton.None;
            }
        }

        public static bool IsKeyDown(int virtualKey)
            => ChordKeys.IsValidKey(virtualKey) && IsRawKeyDown(virtualKey);

        public static bool IsRawKeyDown(int virtualKey)
            => virtualKey > 0 && virtualKey < 255
                && (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

        public static Modifiers GetHeldModifiers()
        {
            var modifiers = ToModifiers(Control.ModifierKeys);
            if (IsRawKeyDown(0x10))
                modifiers |= Modifiers.Shift;
            if (IsRawKeyDown(0x11))
                modifiers |= Modifiers.Control;
            if (IsRawKeyDown(0x12))
                modifiers |= Modifiers.Alt;
            return modifiers;
        }

        public static bool IsModifierVirtualKey(int virtualKey)
            => ChordKeys.IsModifierKey(virtualKey);

        public static Modifiers ModifierFromVirtualKey(int virtualKey)
        {
            switch (virtualKey)
            {
                case 0x10:
                case 0xA0:
                case 0xA1:
                    return Modifiers.Shift;
                case 0x11:
                case 0xA2:
                case 0xA3:
                    return Modifiers.Control;
                case 0x12:
                case 0xA4:
                case 0xA5:
                    return Modifiers.Alt;
                default:
                    return Modifiers.None;
            }
        }
    }

    /// <summary>
    /// Process-wide Blendify preferences. Changes are applied live, persisted through a
    /// Grasshopper settings server and broadcast to controls and overlays.
    /// </summary>
    internal static class BlendifySettings
    {
        private const string DatabaseName = "Blendify";

        private static BlendifyOptions _current = BlendifyOptions.Default;
        private static GH_SettingsServer _server;
        private static bool _loaded;

        public static BlendifyOptions Current => _current;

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

        public static void Update(BlendifyOptions options)
        {
            var normalized = (options ?? BlendifyOptions.Default).Normalize();
            if (normalized == _current)
                return;
            _current = normalized;
            try
            {
                Save();
            }
            catch
            {
                // A settings write failure must not break the canvas gestures.
            }
            Changed?.Invoke();
        }

        public static void ResetAll() => Update(BlendifyOptions.Default);

        private static BlendifyOptions Read(GH_SettingsServer server)
        {
            var defaults = BlendifyOptions.Default;
            var options = defaults with
            {
                PanChord = ReadChord(server, "Keymap.Pan", defaults.PanChord),
                RelayChord = ReadChord(server, "Keymap.Relay", defaults.RelayChord),
                CutChord = ReadChord(server, "Keymap.Cut", defaults.CutChord),
                SuppressInsertConnectModifiers = (Modifiers)server.GetValue(
                    "Keymap.SuppressInsertConnect", (int)defaults.SuppressInsertConnectModifiers),
                AutoInsertEnabled = server.GetValue("Behaviour.AutoInsert", defaults.AutoInsertEnabled),
                OpenSearchOnWireDropEnabled = server.GetValue(
                    "Behaviour.OpenSearchOnWireDrop", defaults.OpenSearchOnWireDropEnabled),
                AutoConnectCreatedComponent = server.GetValue(
                    "Behaviour.AutoConnectCreatedComponent", defaults.AutoConnectCreatedComponent),
                CompactProfilerEnabled = server.GetValue(
                    "Behaviour.CompactProfiler", defaults.CompactProfilerEnabled),
                ProfilerZeroMilliseconds = server.GetValue(
                    "Profiler.ZeroMilliseconds", defaults.ProfilerZeroMilliseconds),
                ProfilerFastMilliseconds = server.GetValue(
                    "Profiler.FastMilliseconds", defaults.ProfilerFastMilliseconds),
                ProfilerSlowMilliseconds = server.GetValue(
                    "Profiler.SlowMilliseconds", defaults.ProfilerSlowMilliseconds),
                RelayStrokeColor = server.GetValue("Colours.RelayStroke", defaults.RelayStrokeColor),
                CutStrokeColor = server.GetValue("Colours.CutStroke", defaults.CutStrokeColor),
                RelayHighlightColor = server.GetValue("Colours.RelayHighlight", defaults.RelayHighlightColor),
                CutHighlightColor = server.GetValue("Colours.CutHighlight", defaults.CutHighlightColor),
                InsertHighlightColor = server.GetValue("Colours.InsertHighlight", defaults.InsertHighlightColor),
                Ranking = new SocketRankingWeights(
                    server.GetValue("Search.ExactBoost", defaults.Ranking.ExactBoost),
                    server.GetValue("Search.CompatibleWeight", defaults.Ranking.CompatibleWeight),
                    server.GetValue("Search.FallbackWeight", defaults.Ranking.FallbackWeight),
                    server.GetValue("Search.AliasBoost", defaults.Ranking.AliasBoost),
                    server.GetValue("Search.CoreBoost", defaults.Ranking.CoreBoost)),
            };
            return options.Normalize();
        }

        private static InputChord ReadChord(GH_SettingsServer server, string key, InputChord fallback)
        {
            string stored = server.GetValue(key, fallback.ToString());
            return InputChord.TryParse(stored, out var chord) ? chord : fallback;
        }

        private static void Save()
        {
            if (_server == null)
                _server = new GH_SettingsServer(DatabaseName, false);

            var options = _current;
            _server.SetValue("Keymap.Pan", options.PanChord.ToString());
            _server.SetValue("Keymap.Relay", options.RelayChord.ToString());
            _server.SetValue("Keymap.Cut", options.CutChord.ToString());
            _server.SetValue("Keymap.SuppressInsertConnect", (int)options.SuppressInsertConnectModifiers);
            _server.SetValue("Behaviour.AutoInsert", options.AutoInsertEnabled);
            _server.SetValue("Behaviour.OpenSearchOnWireDrop", options.OpenSearchOnWireDropEnabled);
            _server.SetValue("Behaviour.AutoConnectCreatedComponent", options.AutoConnectCreatedComponent);
            _server.SetValue("Behaviour.CompactProfiler", options.CompactProfilerEnabled);
            _server.SetValue("Profiler.ZeroMilliseconds", options.ProfilerZeroMilliseconds);
            _server.SetValue("Profiler.FastMilliseconds", options.ProfilerFastMilliseconds);
            _server.SetValue("Profiler.SlowMilliseconds", options.ProfilerSlowMilliseconds);
            _server.SetValue("Colours.RelayStroke", options.RelayStrokeColor);
            _server.SetValue("Colours.CutStroke", options.CutStrokeColor);
            _server.SetValue("Colours.RelayHighlight", options.RelayHighlightColor);
            _server.SetValue("Colours.CutHighlight", options.CutHighlightColor);
            _server.SetValue("Colours.InsertHighlight", options.InsertHighlightColor);
            _server.SetValue("Search.ExactBoost", options.Ranking.ExactBoost);
            _server.SetValue("Search.CompatibleWeight", options.Ranking.CompatibleWeight);
            _server.SetValue("Search.FallbackWeight", options.Ranking.FallbackWeight);
            _server.SetValue("Search.AliasBoost", options.Ranking.AliasBoost);
            _server.SetValue("Search.CoreBoost", options.Ranking.CoreBoost);
            _server.WritePersistentSettings();
        }
    }
}
