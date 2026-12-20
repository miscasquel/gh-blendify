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
        private readonly Font _boldFont;

        public VanillaMappingsControl()
            : base(false)
        {
            _boldFont = new Font(Font, FontStyle.Bold);
            var table = CreateTable(2);
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var info = InfoLabel(
                "Grasshopper's built-in canvas controls and current menu shortcuts, read from "
                + "the active editor, listed only for reference so overlaps are easy to spot. "
                + "These are not Blendify bindings and Blendify cannot remap them; an "
                + "overlapping binding takes over that input while its gesture is active.");
            table.Controls.Add(info, 0, 0);
            table.SetColumnSpan(info, 2);

            int row = 1;
            row = AddSection(table, row, "Stock canvas controls", VanillaMappings.CanvasControls);
            var menuShortcuts = GrasshopperMenuShortcuts.GetCurrent();
            if (menuShortcuts.Count > 0)
            {
                row = AddSection(table, row, "Current Grasshopper menu shortcuts", menuShortcuts);
            }
            else
            {
                var unavailable = RegisterWrap(new Label
                {
                    AutoSize = true,
                    Margin = new Padding(0, 10, 0, 2),
                    Text = "Grasshopper menu shortcuts are unavailable while no editor is active.",
                });
                table.Controls.Add(unavailable, 0, row);
                table.SetColumnSpan(unavailable, 2);
            }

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
                Font = _boldFont,
                Margin = new Padding(0, 10, 0, 3),
                Text = title,
            };
            table.Controls.Add(header, 0, row);
            table.SetColumnSpan(header, 2);
            row++;

            foreach (var mapping in mappings)
            {
                var input = RegisterWrap(new Label
                {
                    AutoSize = true,
                    Margin = new Padding(0, 2, 8, 2),
                    Text = mapping.Input,
                }, 0.49f);
                var action = RegisterWrap(new Label
                {
                    AutoSize = true,
                    Margin = new Padding(0, 2, 0, 2),
                    Text = mapping.Action,
                }, 0.49f);
                table.Controls.Add(input, 0, row);
                table.Controls.Add(action, 1, row);
                row++;
            }
            return row;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _boldFont.Dispose();
            base.Dispose(disposing);
        }
    }
}
