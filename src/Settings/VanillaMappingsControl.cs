// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Blendify
{
    /// <summary>Reference list of stock Grasshopper controls and default shortcuts.</summary>
    internal sealed class VanillaMappingsControl : SettingsControlBase
    {
        public VanillaMappingsControl()
        {
            var table = CreateTable(2);
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var info = InfoLabel(
                "Grasshopper's built-in canvas controls and menu shortcuts, listed only for "
                + "reference so overlaps are easy to spot. These are not Blendify bindings "
                + "and Blendify cannot remap them; an overlapping binding takes over that "
                + "input while its gesture is active.");
            table.Controls.Add(info, 0, 0);
            table.SetColumnSpan(info, 2);

            int row = 1;
            row = AddSection(table, row, "Stock canvas controls", VanillaMappings.CanvasControls);
            row = AddSection(table, row, "Stock menu shortcuts", VanillaMappings.MenuShortcuts);

            FinishLayout(table);
        }

        private int AddSection(
            TableLayoutPanel table,
            int row,
            string title,
            IReadOnlyList<VanillaMapping> mappings)
        {
            var header = new Label
            {
                AutoSize = true,
                Font = new Font(Font, FontStyle.Bold),
                Margin = new Padding(0, 10, 0, 3),
                Text = title,
            };
            table.Controls.Add(header, 0, row);
            table.SetColumnSpan(header, 2);
            row++;

            foreach (var mapping in mappings)
            {
                var input = new Label
                {
                    AutoSize = true,
                    MaximumSize = new Size(135, 0),
                    Margin = new Padding(0, 2, 8, 2),
                    Text = mapping.Input,
                };
                var action = new Label
                {
                    AutoSize = true,
                    MaximumSize = new Size(155, 0),
                    Margin = new Padding(0, 2, 0, 2),
                    Text = mapping.Action,
                };
                table.Controls.Add(input, 0, row);
                table.Controls.Add(action, 1, row);
                row++;
            }
            return row;
        }

        protected override void RefreshFromSettings()
        {
        }
    }
}
