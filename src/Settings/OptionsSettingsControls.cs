// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
namespace Blendify
{
    internal sealed class BehaviourSettingsControl : SettingsControlBase
    {
        private readonly List<(CheckBox Box, Func<BlendifyOptions, bool> Get)> _checks =
            new List<(CheckBox, Func<BlendifyOptions, bool>)>();
        public BehaviourSettingsControl()
        {
            var table = CreateTable(1);
            table.Controls.Add(InfoLabel("Enable or disable Blendify's canvas behaviours. Changes apply immediately."), 0, 0);
            AddCheck(table, 1, "Auto-insert a dragged node into an intersecting wire",
                o => o.AutoInsertEnabled, (o, v) => o with { AutoInsertEnabled = v });
            AddCheck(table, 2, "Open search on unconnected wire drop",
                o => o.OpenSearchOnWireDropEnabled, (o, v) => o with { OpenSearchOnWireDropEnabled = v });
            AddCheck(table, 3, "Auto-connect the component created by search",
                o => o.AutoConnectCreatedComponent, (o, v) => o with { AutoConnectCreatedComponent = v });
            AddCheck(table, 4, "Compact profiler labels (replace GH tags)",
                o => o.CompactProfilerEnabled, (o, v) => o with { CompactProfilerEnabled = v });
            AddResetButton(table, 5, "Reset all Blendify settings to defaults", ResetAll, 1);
            FinishLayout(table);
            RefreshFromSettings();
        }
        private void AddCheck(
            TableLayoutPanel table, int row, string text,
            Func<BlendifyOptions, bool> get, Func<BlendifyOptions, bool, BlendifyOptions> set)
        {
            var box = new CheckBox
            {
                AutoSize = true,
                MaximumSize = new Size(ContentWidth, 0),
                Margin = new Padding(0, 3, 0, 3),
                Text = text,
            };
            box.CheckedChanged += (s, e) =>
            {
                if (!Updating) { bool value = box.Checked; Apply(o => set(o, value)); }
            };
            table.Controls.Add(box, 0, row);
            _checks.Add((box, get));
        }
        private void ResetAll()
        {
            var result = MessageBox.Show(
                FindForm(), "Reset all Blendify preferences to their defaults?",
                "Blendify", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (result == DialogResult.OK && !BlendifySettings.ResetAll()) ShowSaveError();
        }
        protected override void RefreshFromSettings() => RunUpdate(() =>
        {
            var options = BlendifySettings.Current;
            foreach (var entry in _checks) entry.Box.Checked = entry.Get(options);
        });
    }
    internal sealed class ColourSettingsControl : SettingsControlBase
    {
        private readonly List<(Button Swatch, Func<BlendifyOptions, Color> Get)> _swatches =
            new List<(Button, Func<BlendifyOptions, Color>)>();
        public ColourSettingsControl()
        {
            var table = CreateTable(2);
            var info = InfoLabel(
                "Colours used while cutting wires, inserting relays and dragging a node over a wire. "
                + "Click a swatch to choose a new colour.");
            table.Controls.Add(info, 0, 0);
            table.SetColumnSpan(info, 2);
            int row = 1;
            AddRow(table, row++, "Relay sweep trail", o => o.RelayStrokeColor, (o, c) => o with { RelayStrokeColor = c });
            AddRow(table, row++, "Relay wire highlight", o => o.RelayHighlightColor, (o, c) => o with { RelayHighlightColor = c });
            AddRow(table, row++, "Cut sweep trail", o => o.CutStrokeColor, (o, c) => o with { CutStrokeColor = c });
            AddRow(table, row++, "Cut wire highlight", o => o.CutHighlightColor, (o, c) => o with { CutHighlightColor = c });
            AddRow(table, row++, "Node insertion wire highlight", o => o.InsertHighlightColor, (o, c) => o with { InsertHighlightColor = c });
            AddResetButton(table, row, "Reset colours to defaults", ResetColours);
            FinishLayout(table);
            RefreshFromSettings();
        }
        private void AddRow(
            TableLayoutPanel table, int row, string name,
            Func<BlendifyOptions, Color> get, Func<BlendifyOptions, Color, BlendifyOptions> set)
        {
            var caption = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 12, 4), Text = name };
            var swatch = new Button
            {
                Width = 105, Height = 25, FlatStyle = FlatStyle.Flat,
                Margin = new Padding(6, 2, 0, 2), TextAlign = ContentAlignment.MiddleCenter, UseVisualStyleBackColor = false,
            };
            swatch.FlatAppearance.BorderColor = SystemColors.ControlDark;
            swatch.Click += (s, e) =>
            {
                using (var dialog = new ColorDialog { AnyColor = true, Color = get(BlendifySettings.Current), FullOpen = true })
                {
                    if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
                    Color color = dialog.Color;
                    Apply(o => set(o, color));
                }
            };
            table.Controls.Add(caption, 0, row);
            table.Controls.Add(swatch, 1, row);
            _swatches.Add((swatch, get));
        }
        private void ResetColours()
        {
            var d = BlendifyOptions.Default;
            Apply(o => o with
            {
                RelayStrokeColor = d.RelayStrokeColor, CutStrokeColor = d.CutStrokeColor,
                RelayHighlightColor = d.RelayHighlightColor, CutHighlightColor = d.CutHighlightColor,
                InsertHighlightColor = d.InsertHighlightColor,
            });
        }
        protected override void RefreshFromSettings() => RunUpdate(() =>
        {
            var options = BlendifySettings.Current;
            foreach (var entry in _swatches)
            {
                Color color = entry.Get(options);
                entry.Swatch.BackColor = color;
                int luminance = (color.R * 299 + color.G * 587 + color.B * 114) / 1000;
                entry.Swatch.ForeColor = luminance < 128 ? Color.White : Color.Black;
                entry.Swatch.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            }
        });
    }
    internal abstract class NumericSettingsControlBase : SettingsControlBase
    {
        private readonly List<(NumericUpDown Box, Func<BlendifyOptions, double> Get)> _boxes =
            new List<(NumericUpDown, Func<BlendifyOptions, double>)>();
        protected TableLayoutPanel CreateNumericTable(string infoText)
        {
            var table = CreateTable(2);
            var info = InfoLabel(infoText);
            table.Controls.Add(info, 0, 0);
            table.SetColumnSpan(info, 2);
            return table;
        }
        protected void AddNumericRow(
            TableLayoutPanel table, int row, string label,
            int decimals, decimal min, decimal max, decimal increment,
            Func<BlendifyOptions, double> get, Func<BlendifyOptions, double, BlendifyOptions> set)
        {
            var caption = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 12, 4), Text = label };
            var box = new NumericUpDown
            {
                DecimalPlaces = decimals, Minimum = min, Maximum = max, Increment = increment,
                Width = 85, Margin = new Padding(6, 2, 0, 2), TextAlign = HorizontalAlignment.Right,
            };
            box.ValueChanged += (s, e) =>
            {
                if (!Updating) { double value = (double)box.Value; Apply(o => set(o, value)); }
            };
            table.Controls.Add(caption, 0, row);
            table.Controls.Add(box, 1, row);
            _boxes.Add((box, get));
        }
        protected override void RefreshFromSettings() => RunUpdate(() =>
        {
            var options = BlendifySettings.Current;
            foreach (var entry in _boxes)
            {
                decimal value = (decimal)entry.Get(options);
                value = Math.Min(entry.Box.Maximum, Math.Max(entry.Box.Minimum, value));
                entry.Box.Value = value;
            }
        });
    }
    internal sealed class ProfilerSettingsControl : NumericSettingsControlBase
    {
        public ProfilerSettingsControl()
        {
            var table = CreateNumericTable(
                "Solve-time colour thresholds for compact profiler labels, in milliseconds. "
                + "Below neutral is grey, below fast is green, below slow is amber, and slow or above is red.");
            int row = 1;
            AddNumericRow(table, row++, "Neutral (grey) below (ms)", 3, 0m, 1_000_000m, 0.5m,
                o => o.ProfilerZeroMilliseconds, (o, v) => o with { ProfilerZeroMilliseconds = v });
            AddNumericRow(table, row++, "Fast (green) below (ms)", 3, 0m, 1_000_000m, 0.5m,
                o => o.ProfilerFastMilliseconds, (o, v) => o with { ProfilerFastMilliseconds = v });
            AddNumericRow(table, row++, "Slow (amber) below (ms)", 3, 0m, 1_000_000m, 0.5m,
                o => o.ProfilerSlowMilliseconds, (o, v) => o with { ProfilerSlowMilliseconds = v });
            AddResetButton(table, row, "Reset profiler thresholds", () =>
            {
                var d = BlendifyOptions.Default;
                Apply(o => o with
                {
                    ProfilerZeroMilliseconds = d.ProfilerZeroMilliseconds,
                    ProfilerFastMilliseconds = d.ProfilerFastMilliseconds,
                    ProfilerSlowMilliseconds = d.ProfilerSlowMilliseconds,
                });
            });
            FinishLayout(table);
            RefreshFromSettings();
        }
    }
    internal sealed class SearchRankingSettingsControl : NumericSettingsControlBase
    {
        public SearchRankingSettingsControl()
        {
            var table = CreateNumericTable(
                "Multipliers applied to Grasshopper's match weight when ranking component-search hits "
                + "and choosing sockets for automatic connections. Higher weights rank a match higher.");
            int row = 1;
            AddNumericRow(table, row++, "Exact type boost", 2, 0m, 100m, 0.1m,
                o => o.Ranking.ExactBoost, (o, v) => o with { Ranking = o.Ranking with { ExactBoost = v } });
            AddNumericRow(table, row++, "Compatible type weight", 2, 0m, 100m, 0.1m,
                o => o.Ranking.CompatibleWeight, (o, v) => o with { Ranking = o.Ranking with { CompatibleWeight = v } });
            AddNumericRow(table, row++, "Fallback type weight", 2, 0m, 100m, 0.1m,
                o => o.Ranking.FallbackWeight, (o, v) => o with { Ranking = o.Ranking with { FallbackWeight = v } });
            AddNumericRow(table, row++, "Alias boost (name/nickname)", 2, 0m, 100m, 0.1m,
                o => o.Ranking.AliasBoost, (o, v) => o with { Ranking = o.Ranking with { AliasBoost = v } });
            AddNumericRow(table, row++, "Core library boost", 2, 0m, 100m, 0.1m,
                o => o.Ranking.CoreBoost, (o, v) => o with { Ranking = o.Ranking with { CoreBoost = v } });
            AddResetButton(table, row, "Reset search weights",
                () => Apply(o => o with { Ranking = SocketRankingWeights.Default }));
            FinishLayout(table);
            RefreshFromSettings();
        }
    }
    internal sealed class VanillaSettingsControl : SettingsControlBase
    {
        private readonly Font _boldFont;
        public VanillaSettingsControl() : base(false)
        {
            _boldFont = new Font(Font, FontStyle.Bold);
            var table = CreateTable(2);
            var info = InfoLabel(
                "Grasshopper's built-in canvas controls and current menu shortcuts, read from "
                + "the active editor, listed only for reference so overlaps are easy to spot. "
                + "These are not Blendify bindings and Blendify cannot remap them; an "
                + "overlapping binding takes over that input while its gesture is active.");
            table.Controls.Add(info, 0, 0);
            table.SetColumnSpan(info, 2);
            int row = AddSection(table, 1, "Stock canvas controls", VanillaMappings.CanvasControls);
            var shortcuts = GrasshopperMenuShortcuts.GetCurrent();
            if (shortcuts.Count > 0)
            {
                AddSection(table, row, "Current Grasshopper menu shortcuts", shortcuts);
            }
            else
            {
                var unavailable = new Label
                {
                    AutoSize = true, MaximumSize = new Size(ContentWidth, 0),
                    Margin = new Padding(0, 10, 0, 2),
                    Text = "Grasshopper menu shortcuts are unavailable while no editor is active.",
                };
                table.Controls.Add(unavailable, 0, row);
                table.SetColumnSpan(unavailable, 2);
            }
            FinishLayout(table);
        }
        private int AddSection(
            TableLayoutPanel table, int row, string title, IReadOnlyList<VanillaMapping> mappings)
        {
            var header = new Label { AutoSize = true, Font = _boldFont, Margin = new Padding(0, 10, 0, 3), Text = title };
            table.Controls.Add(header, 0, row++);
            table.SetColumnSpan(header, 2);
            foreach (var mapping in mappings)
            {
                var input = new Label
                {
                    AutoSize = true, MaximumSize = new Size(ContentWidth / 2, 0),
                    Margin = new Padding(0, 2, 8, 2), Text = mapping.Input,
                };
                var action = new Label
                {
                    AutoSize = true, MaximumSize = new Size(ContentWidth / 2, 0),
                    Margin = new Padding(0, 2, 0, 2), Text = mapping.Action,
                };
                table.Controls.Add(input, 0, row);
                table.Controls.Add(action, 1, row);
                row++;
            }
            return row;
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) _boldFont.Dispose();
            base.Dispose(disposing);
        }
    }
}
