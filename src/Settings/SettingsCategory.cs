// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System.Collections.Generic;
using System.Windows.Forms;
using Grasshopper.GUI;

namespace Blendify
{
    /// <summary>
    /// Adds Blendify's preferences page to Grasshopper's Settings dialog. Grasshopper's
    /// generic placeholder icon is used because Blendify has no logo yet.
    /// </summary>
    public sealed class BlendifySettingsCategory : GH_SettingsCategory
    {
        public BlendifySettingsCategory() : base("Blendify", (System.Drawing.Bitmap)null)
        {
        }

        public override string Description => "Blendify mouse gestures, behaviours, colours, profiler thresholds and search weights";
    }

    public sealed class BlendifyBehaviourFrontend : IGH_SettingFrontend
    {
        public string Category => "Blendify";
        public string Name => "Behaviour";
        public IEnumerable<string> Keywords => new[] { "Blendify", "Auto insert", "Wire", "Search", "Profiler" };
        public Control SettingsUI() => new BehaviourSettingsControl();
    }

    public sealed class BlendifyColoursFrontend : IGH_SettingFrontend
    {
        public string Category => "Blendify";
        public string Name => "Colours";
        public IEnumerable<string> Keywords => new[] { "Blendify", "Colour", "Highlight", "Relay", "Cut" };
        public Control SettingsUI() => new ColourSettingsControl();
    }

    public sealed class BlendifyKeymapFrontend : IGH_SettingFrontend
    {
        public string Category => "Blendify";
        public string Name => "Keymap";
        public IEnumerable<string> Keywords => new[] { "Blendify", "Keymap", "Shortcuts", "Mouse", "Gestures", "Pan", "Relay", "Cut" };
        public Control SettingsUI() => new KeymapSettingsControl();
    }

    public sealed class BlendifyProfilerFrontend : IGH_SettingFrontend
    {
        public string Category => "Blendify";
        public string Name => "Profiler";
        public IEnumerable<string> Keywords => new[] { "Blendify", "Profiler", "Timing", "Threshold", "Colour" };
        public Control SettingsUI() => new ProfilerSettingsControl();
    }

    public sealed class BlendifySearchFrontend : IGH_SettingFrontend
    {
        public string Category => "Blendify";
        public string Name => "Search ranking";
        public IEnumerable<string> Keywords => new[] { "Blendify", "Search", "Ranking", "Weights", "Socket", "Alias", "Core" };
        public Control SettingsUI() => new SearchRankingSettingsControl();
    }

    public sealed class BlendifyVanillaFrontend : IGH_SettingFrontend
    {
        public string Category => "Blendify";
        public string Name => "Vanilla Grasshopper";
        public IEnumerable<string> Keywords => new[] { "Blendify", "Grasshopper", "Vanilla", "Stock", "Shortcuts", "Overlap", "Mouse", "Keys" };
        public Control SettingsUI() => new VanillaMappingsControl();
    }
}
