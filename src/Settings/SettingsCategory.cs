// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Grasshopper.GUI;
namespace Blendify
{
    public sealed class BlendifySettingsCategory : GH_SettingsCategory
    {
        public BlendifySettingsCategory() : base("Blendify", (Bitmap)null) { }
        public override string Description => "Blendify gestures, behaviours, colours, profiler thresholds and search weights";
    }

    public abstract class BlendifyFrontendBase : IGH_SettingFrontend
    {
        public string Category => "Blendify";
        public abstract string Name { get; }
        public abstract IEnumerable<string> Keywords { get; }
        public abstract Control SettingsUI();
    }
    public sealed class BlendifyBehaviourFrontend : BlendifyFrontendBase
    {
        public override string Name => "Behaviour";
        public override IEnumerable<string> Keywords => new[] { "Blendify", "Behaviour", "Search", "Profiler" };
        public override Control SettingsUI() => new OptionsSettingsControl(SettingsSection.Behaviour);
    }

    public sealed class BlendifyColoursFrontend : BlendifyFrontendBase
    {
        public override string Name => "Colours";
        public override IEnumerable<string> Keywords => new[] { "Blendify", "Colour", "Highlight", "Relay", "Cut" };
        public override Control SettingsUI() => new OptionsSettingsControl(SettingsSection.Colours);
    }

    public sealed class BlendifyKeymapFrontend : BlendifyFrontendBase
    {
        public override string Name => "Keymap";
        public override IEnumerable<string> Keywords => new[] { "Blendify", "Keymap", "Shortcuts", "Mouse" };
        public override Control SettingsUI() => new KeymapSettingsControl();
    }

    public sealed class BlendifyProfilerFrontend : BlendifyFrontendBase
    {
        public override string Name => "Profiler";
        public override IEnumerable<string> Keywords => new[] { "Blendify", "Profiler", "Timing", "Threshold" };
        public override Control SettingsUI() => new OptionsSettingsControl(SettingsSection.Profiler);
    }

    public sealed class BlendifySearchFrontend : BlendifyFrontendBase
    {
        public override string Name => "Search ranking";
        public override IEnumerable<string> Keywords => new[] { "Blendify", "Search", "Ranking", "Weights" };
        public override Control SettingsUI() => new OptionsSettingsControl(SettingsSection.Search);
    }

    public sealed class BlendifyVanillaFrontend : BlendifyFrontendBase
    {
        public override string Name => "Vanilla Grasshopper";
        public override IEnumerable<string> Keywords => new[] { "Blendify", "Grasshopper", "Vanilla", "Overlap" };
        public override Control SettingsUI() => new OptionsSettingsControl(SettingsSection.Vanilla);
    }
}
