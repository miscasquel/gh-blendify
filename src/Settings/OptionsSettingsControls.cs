// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Blendify
{
    internal enum SettingsSection { Behaviour, Colours, Profiler, Search, Vanilla }

    /// <summary>Generic settings panel configured per section.</summary>
    internal sealed class OptionsSettingsControl : SettingsControlBase
    {
        private readonly List<(CheckBox Box, Func<BlendifyOptions, bool> Get)> _checks =
            new List<(CheckBox, Func<BlendifyOptions, bool>)>();
        private readonly List<(Button Swatch, Func<BlendifyOptions, Color> Get)> _swatches =
            new List<(Button, Func<BlendifyOptions, Color>)>();
        private readonly List<(NumericUpDown Box, Func<BlendifyOptions, double> Get)> _numbers =
            new List<(NumericUpDown, Func<BlendifyOptions, double>)>();
        private readonly Font _boldFont;

        public OptionsSettingsControl(SettingsSection section) : base(section != SettingsSection.Vanilla)
        {
            if (section == SettingsSection.Vanilla) _boldFont = new Font(Font, FontStyle.Bold);
            var table = CreateTable(2);
            if (section == SettingsSection.Vanilla)
            {
                table.ColumnStyles[0] = new ColumnStyle(SizeType.Percent, 45f);
                table.ColumnStyles[1] = new ColumnStyle(SizeType.Percent, 55f);
            }
            else
            {
                table.ColumnStyles[0] = new ColumnStyle(SizeType.AutoSize);
                table.ColumnStyles[1] = new ColumnStyle(SizeType.Percent, 100f);
            }
            switch (section)
            {
                case SettingsSection.Behaviour: BuildBehaviour(table); break;
                case SettingsSection.Colours: BuildColours(table); break;
                case SettingsSection.Profiler: BuildProfiler(table); break;
                case SettingsSection.Search: BuildSearch(table); break;
                case SettingsSection.Vanilla: BuildVanilla(table); break;
            }
            FinishLayout(table);
            RefreshFromSettings();
        }

        private void BuildBehaviour(TableLayoutPanel table)
        {
            int row = AddInfo(table, 0, "Enable or disable Blendify's canvas behaviours. Changes apply immediately.");
            AddCheck(table, row++, "Auto-insert a dragged node into an intersecting wire",
                o => o.AutoInsertEnabled, (o, v) => o with { AutoInsertEnabled = v });
            AddCheck(table, row++, "Open search on unconnected wire drop",
                o => o.OpenSearchOnWireDropEnabled, (o, v) => o with { OpenSearchOnWireDropEnabled = v });
            AddCheck(table, row++, "Auto-connect the component created by search",
                o => o.AutoConnectCreatedComponent, (o, v) => o with { AutoConnectCreatedComponent = v });
            AddCheck(table, row++, "Compact profiler labels (replace GH tags)",
                o => o.CompactProfilerEnabled, (o, v) => o with { CompactProfilerEnabled = v });
            AddReset(table, row, "Reset all Blendify settings to defaults", ResetAll);
        }

        private void BuildColours(TableLayoutPanel table)
        {
            int row = AddInfo(table, 0,
                "Colours used while cutting wires, inserting relays and dragging a node over a wire. "
                + "Click a swatch to choose a new colour.");
            AddColourRow(table, row++, "Relay sweep trail",
                o => o.RelayStrokeColor, (o, c) => o with { RelayStrokeColor = c });
            AddColourRow(table, row++, "Relay wire highlight",
                o => o.RelayHighlightColor, (o, c) => o with { RelayHighlightColor = c });
            AddColourRow(table, row++, "Cut sweep trail",
                o => o.CutStrokeColor, (o, c) => o with { CutStrokeColor = c });
            AddColourRow(table, row++, "Cut wire highlight",
                o => o.CutHighlightColor, (o, c) => o with { CutHighlightColor = c });
            AddColourRow(table, row++, "Node insertion wire highlight",
                o => o.InsertHighlightColor, (o, c) => o with { InsertHighlightColor = c });
            AddReset(table, row, "Reset colours to defaults", ResetColours);
        }

        private void BuildProfiler(TableLayoutPanel table)
        {
            int row = AddInfo(table, 0,
                "Solve-time colour thresholds for compact profiler labels, in milliseconds. "
                + "Below neutral is grey, below fast is green, below slow is amber, and slow or above is red.");
            AddNumericRow(table, row++, "Neutral (grey) below (ms)", 3, 0m, 1_000_000m, 0.5m,
                o => o.ProfilerZeroMilliseconds, (o, v) => o with { ProfilerZeroMilliseconds = v });
            AddNumericRow(table, row++, "Fast (green) below (ms)", 3, 0m, 1_000_000m, 0.5m,
                o => o.ProfilerFastMilliseconds, (o, v) => o with { ProfilerFastMilliseconds = v });
            AddNumericRow(table, row++, "Slow (amber) below (ms)", 3, 0m, 1_000_000m, 0.5m,
                o => o.ProfilerSlowMilliseconds, (o, v) => o with { ProfilerSlowMilliseconds = v });
            AddReset(table, row, "Reset profiler thresholds", () =>
            {
                var d = BlendifyOptions.Default;
                Apply(o => o with
                {
                    ProfilerZeroMilliseconds = d.ProfilerZeroMilliseconds,
                    ProfilerFastMilliseconds = d.ProfilerFastMilliseconds,
                    ProfilerSlowMilliseconds = d.ProfilerSlowMilliseconds,
                });
            });
        }

        private void BuildSearch(TableLayoutPanel table)
        {
            int row = AddInfo(table, 0,
                "Multipliers applied to Grasshopper's match weight when ranking component-search hits "
                + "and choosing sockets for automatic connections. Higher weights rank a match higher.");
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
            AddReset(table, row, "Reset search weights",
                () => Apply(o => o with { Ranking = SocketRankingWeights.Default }));
        }

        private void BuildVanilla(TableLayoutPanel table)
        {
            int row = AddInfo(table, 0,
                "Grasshopper's built-in canvas controls and current menu shortcuts, read from "
                + "the active editor, listed only for reference so overlaps are easy to spot. "
                + "These are not Blendify bindings and Blendify cannot remap them; an "
                + "overlapping binding takes over that input while its gesture is active.");
            row = AddVanillaSection(table, row, "Stock canvas controls", VanillaMappings.CanvasControls);
            var shortcuts = GrasshopperMenuShortcuts.GetCurrent();
            if (shortcuts.Count > 0)
            {
                AddVanillaSection(table, row, "Current Grasshopper menu shortcuts", shortcuts);
            }
            else
            {
                var unavailable = WrapLabel(
                    "Grasshopper menu shortcuts are unavailable while no editor is active.", 10, 2);
                AddSpan(table, row, unavailable, 2);
            }
        }

        private int AddInfo(TableLayoutPanel table, int row, string text)
        {
            AddSpan(table, row, InfoLabel(text), 2);
            return row + 1;
        }

        private void AddCheck(TableLayoutPanel table, int row, string text,
            Func<BlendifyOptions, bool> get, Func<BlendifyOptions, bool, BlendifyOptions> set)
        {
            var box = new CheckBox
            {
                AutoSize = true,
                Margin = new Padding(0, 3, 0, 3),
                Text = text,
            };
            box.CheckedChanged += (s, e) => { if (!Updating) { bool value = box.Checked; Apply(o => set(o, value)); } };
            AddSpan(table, row, box, 2);
            _checks.Add((box, get));
        }

        private void AddColourRow(TableLayoutPanel table, int row, string name,
            Func<BlendifyOptions, Color> get, Func<BlendifyOptions, Color, BlendifyOptions> set)
        {
            var swatch = new Button
            {
                Height = 25, FlatStyle = FlatStyle.Flat, Margin = new Padding(6, 2, 0, 2),
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, UseVisualStyleBackColor = false,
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
            AddRow(table, row, Caption(name), swatch);
            _swatches.Add((swatch, get));
        }

        private void AddNumericRow(TableLayoutPanel table, int row, string label,
            int decimals, decimal min, decimal max, decimal increment,
            Func<BlendifyOptions, double> get, Func<BlendifyOptions, double, BlendifyOptions> set)
        {
            var box = new NumericUpDown
            {
                DecimalPlaces = decimals, Minimum = min, Maximum = max, Increment = increment,
                Dock = DockStyle.Fill, Margin = new Padding(6, 2, 0, 2), TextAlign = HorizontalAlignment.Right,
            };
            box.ValueChanged += (s, e) => { if (!Updating) { double value = (double)box.Value; Apply(o => set(o, value)); } };
            AddRow(table, row, Caption(label), box);
            _numbers.Add((box, get));
        }

        private static void AddSpan(TableLayoutPanel table, int row, Control control, int span)
        {
            table.Controls.Add(control, 0, row);
            table.SetColumnSpan(control, span);
        }

        private static void AddReset(TableLayoutPanel table, int row, string text, Action reset)
            => AddResetButton(table, row, text, reset, 2);

        private int AddVanillaSection(
            TableLayoutPanel table, int row, string title, IReadOnlyList<VanillaMapping> mappings)
        {
            var header = new Label { AutoSize = true, Font = _boldFont, Margin = new Padding(0, 10, 0, 3), Text = title };
            AddSpan(table, row++, header, 2);
            foreach (var mapping in mappings)
            {
                var input = WrapLabel(mapping.Input, 2, 2);
                input.Margin = new Padding(0, 2, 8, 2);
                var action = WrapLabel(mapping.Action, 2, 2);
                AddRow(table, row++, input, action);
            }
            return row;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _boldFont?.Dispose();
            base.Dispose(disposing);
        }

        private void ResetAll()
        {
            var result = MessageBox.Show(FindForm(), "Reset all Blendify preferences to their defaults?",
                "Blendify", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (result == DialogResult.OK && !BlendifySettings.ResetAll()) ShowSaveError();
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
            foreach (var entry in _checks) entry.Box.Checked = entry.Get(options);
            foreach (var entry in _swatches)
            {
                Color color = entry.Get(options);
                entry.Swatch.BackColor = color;
                int luminance = (color.R * 299 + color.G * 587 + color.B * 114) / 1000;
                entry.Swatch.ForeColor = luminance < 128 ? Color.White : Color.Black;
                entry.Swatch.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            }
            foreach (var entry in _numbers)
            {
                decimal value = (decimal)entry.Get(options);
                entry.Box.Value = Math.Min(entry.Box.Maximum, Math.Max(entry.Box.Minimum, value));
            }
        });
    }
}
