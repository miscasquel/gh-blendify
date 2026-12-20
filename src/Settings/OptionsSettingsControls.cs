// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Blendify
{
    /// <summary>Feature on/off switches and the global reset.</summary>
    internal sealed class BehaviourSettingsControl : SettingsControlBase
    {
        private readonly List<(CheckBox Box, Func<BlendifyOptions, bool> Get)> _checks =
            new List<(CheckBox, Func<BlendifyOptions, bool>)>();

        public BehaviourSettingsControl()
        {
            var table = CreateTable(1);
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var info = InfoLabel("Enable or disable Blendify's canvas behaviours. Changes apply immediately.");
            table.Controls.Add(info, 0, 0);

            AddCheck(table, 1, "Auto-insert a dragged node into an intersecting wire",
                o => o.AutoInsertEnabled, (o, v) => o with { AutoInsertEnabled = v });
            AddCheck(table, 2, "Open search on unconnected wire drop",
                o => o.OpenSearchOnWireDropEnabled, (o, v) => o with { OpenSearchOnWireDropEnabled = v });
            AddCheck(table, 3, "Auto-connect the component created by search",
                o => o.AutoConnectCreatedComponent, (o, v) => o with { AutoConnectCreatedComponent = v });
            AddCheck(table, 4, "Compact profiler labels (replace GH tags)",
                o => o.CompactProfilerEnabled, (o, v) => o with { CompactProfilerEnabled = v });

            var reset = ActionButton("Reset all Blendify settings to defaults");
            reset.Margin = new Padding(0, 10, 0, 2);
            reset.Click += (s, e) => ResetAll();
            table.Controls.Add(reset, 0, 5);

            FinishLayout(table);
            RefreshFromSettings();
        }

        private void AddCheck(
            TableLayoutPanel table,
            int row,
            string text,
            Func<BlendifyOptions, bool> get,
            Func<BlendifyOptions, bool, BlendifyOptions> set)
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
                if (Updating)
                    return;
                bool value = box.Checked;
                Apply(o => set(o, value));
            };
            table.Controls.Add(box, 0, row);
            _checks.Add((box, get));
        }

        private void ResetAll()
        {
            var owner = FindForm();
            var result = MessageBox.Show(
                owner,
                "Reset all Blendify preferences (keymap, behaviours, colours, thresholds "
                + "and search weights) to their defaults?",
                "Blendify",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question);
            if (result == DialogResult.OK && !BlendifySettings.ResetAll())
                ShowSaveError();
        }

        protected override void RefreshFromSettings()
        {
            RunUpdate(() =>
            {
                var options = BlendifySettings.Current;
                foreach (var entry in _checks)
                    entry.Box.Checked = entry.Get(options);
            });
        }
    }

    /// <summary>Wire highlight and sweep-trail colour pickers.</summary>
    internal sealed class ColourSettingsControl : SettingsControlBase
    {
        private readonly List<(Button Swatch, Func<BlendifyOptions, Color> Get)> _swatches =
            new List<(Button, Func<BlendifyOptions, Color>)>();

        public ColourSettingsControl()
        {
            var table = CreateTable(2);
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var info = InfoLabel(
                "Colours used while cutting wires, inserting relays and dragging a node over a wire. "
                + "Click a swatch to choose a new colour.");
            table.Controls.Add(info, 0, 0);
            table.SetColumnSpan(info, 2);

            int row = 1;
            AddColorRow(table, row++, "Relay sweep trail",
                o => o.RelayStrokeColor, (o, c) => o with { RelayStrokeColor = c });
            AddColorRow(table, row++, "Relay wire highlight",
                o => o.RelayHighlightColor, (o, c) => o with { RelayHighlightColor = c });
            AddColorRow(table, row++, "Cut sweep trail",
                o => o.CutStrokeColor, (o, c) => o with { CutStrokeColor = c });
            AddColorRow(table, row++, "Cut wire highlight",
                o => o.CutHighlightColor, (o, c) => o with { CutHighlightColor = c });
            AddColorRow(table, row++, "Node insertion wire highlight",
                o => o.InsertHighlightColor, (o, c) => o with { InsertHighlightColor = c });

            var reset = ActionButton("Reset colours to defaults");
            reset.Margin = new Padding(0, 12, 0, 2);
            reset.Click += (s, e) =>
            {
                var defaults = BlendifyOptions.Default;
                Apply(o => o with
                {
                    RelayStrokeColor = defaults.RelayStrokeColor,
                    CutStrokeColor = defaults.CutStrokeColor,
                    RelayHighlightColor = defaults.RelayHighlightColor,
                    CutHighlightColor = defaults.CutHighlightColor,
                    InsertHighlightColor = defaults.InsertHighlightColor,
                });
            };
            table.Controls.Add(reset, 0, row);
            table.SetColumnSpan(reset, 2);

            FinishLayout(table);
            RefreshFromSettings();
        }

        private void AddColorRow(
            TableLayoutPanel table,
            int row,
            string name,
            Func<BlendifyOptions, Color> get,
            Func<BlendifyOptions, Color, BlendifyOptions> set)
        {
            var label = RowLabel(name);
            var swatch = new Button
            {
                Width = 105,
                Height = 25,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(6, 2, 0, 2),
                TabStop = true,
                TextAlign = ContentAlignment.MiddleCenter,
                UseVisualStyleBackColor = false,
            };
            swatch.FlatAppearance.BorderColor = SystemColors.ControlDark;
            swatch.Click += (s, e) =>
            {
                using (var dialog = new ColorDialog
                {
                    AnyColor = true,
                    Color = get(BlendifySettings.Current),
                    FullOpen = true,
                })
                {
                    if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
                        return;
                    var color = dialog.Color;
                    Apply(o => set(o, color));
                }
            };

            table.Controls.Add(label, 0, row);
            table.Controls.Add(swatch, 1, row);
            _swatches.Add((swatch, get));
        }

        protected override void RefreshFromSettings()
        {
            RunUpdate(() =>
            {
                var options = BlendifySettings.Current;
                foreach (var entry in _swatches)
                {
                    var color = entry.Get(options);
                    entry.Swatch.BackColor = color;
                    entry.Swatch.ForeColor = Luminance(color) < 128 ? Color.White : Color.Black;
                    entry.Swatch.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
                }
            });
        }

        private static int Luminance(Color color)
            => (color.R * 299 + color.G * 587 + color.B * 114) / 1000;
    }

    /// <summary>Shared layout and refresh logic for two-column numeric settings tables.</summary>
    internal abstract class NumericSettingsControlBase : SettingsControlBase
    {
        private readonly List<(NumericUpDown Box, Func<BlendifyOptions, double> Get)> _boxes =
            new List<(NumericUpDown, Func<BlendifyOptions, double>)>();

        protected static TableLayoutPanel CreateNumericTable(string infoText)
        {
            var table = CreateTable(2);
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var info = InfoLabel(infoText);
            table.Controls.Add(info, 0, 0);
            table.SetColumnSpan(info, 2);
            return table;
        }

        protected void AddNumericRow(
            TableLayoutPanel table,
            int row,
            string label,
            int decimalPlaces,
            decimal minimum,
            decimal maximum,
            decimal increment,
            Func<BlendifyOptions, double> get,
            Func<BlendifyOptions, double, BlendifyOptions> set)
        {
            var caption = RowLabel(label);
            var box = new NumericUpDown
            {
                DecimalPlaces = decimalPlaces,
                Minimum = minimum,
                Maximum = maximum,
                Increment = increment,
                Width = 85,
                Margin = new Padding(6, 2, 0, 2),
                TextAlign = HorizontalAlignment.Right,
            };
            box.ValueChanged += (s, e) =>
            {
                if (Updating)
                    return;
                double value = (double)box.Value;
                Apply(o => set(o, value));
            };
            table.Controls.Add(caption, 0, row);
            table.Controls.Add(box, 1, row);
            _boxes.Add((box, get));
        }

        protected static void AddResetButton(TableLayoutPanel table, int row, string text, Action reset)
        {
            var button = ActionButton(text);
            button.Margin = new Padding(0, 12, 0, 2);
            button.Click += (s, e) => reset();
            table.Controls.Add(button, 0, row);
            table.SetColumnSpan(button, 2);
        }

        protected override void RefreshFromSettings()
        {
            RunUpdate(() =>
            {
                var options = BlendifySettings.Current;
                foreach (var entry in _boxes)
                {
                    var value = (decimal)entry.Get(options);
                    value = Math.Min(entry.Box.Maximum, Math.Max(entry.Box.Minimum, value));
                    entry.Box.Value = value;
                }
            });
        }
    }

    /// <summary>Solve-time colour thresholds for compact profiler labels.</summary>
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
                var defaults = BlendifyOptions.Default;
                Apply(o => o with
                {
                    ProfilerZeroMilliseconds = defaults.ProfilerZeroMilliseconds,
                    ProfilerFastMilliseconds = defaults.ProfilerFastMilliseconds,
                    ProfilerSlowMilliseconds = defaults.ProfilerSlowMilliseconds,
                });
            });

            FinishLayout(table);
            RefreshFromSettings();
        }
    }

    /// <summary>Weights for link-search ranking and automatic socket matching.</summary>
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
}
