// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.IO;
using Grasshopper;

namespace Blendify
{
    /// <summary>Process-wide Blendify preferences and change notification.</summary>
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
                _current = SettingsStore.Load(_path);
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

        private static void Save()
        {
            if (string.IsNullOrEmpty(_path)) _path = Path.Combine(Folders.SettingsFolder, FileName);
            SettingsStore.Save(_path, _current);
        }
    }
}
