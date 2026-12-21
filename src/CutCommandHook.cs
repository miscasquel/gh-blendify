// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System.Windows.Forms;
using Grasshopper;
using Grasshopper.GUI;

namespace Blendify
{
    /// <summary>
    /// Replaces Grasshopper's Cut menu command so its Ctrl+X shortcut (which GH resolves
    /// through the menu item itself) deletes selected nodes with reconnect. Other
    /// selections fall back to the original command.
    /// </summary>
    internal static class CutCommandHook
    {
        private static GH_DocumentEditor _editor;

        public static void Install()
        {
            var editor = Instances.DocumentEditor;
            if (editor == null || editor.IsDisposed || ReferenceEquals(editor, _editor))
                return;

            var stock = FindCutItem(editor);
            if (stock?.Owner == null)
                return;

            var owner = stock.Owner;
            int index = owner.Items.IndexOf(stock);
            if (index < 0)
                return;

            var replacement = new ToolStripMenuItem
            {
                Name = stock.Name,
                Text = stock.Text,
                Image = stock.Image,
                ImageTransparentColor = stock.ImageTransparentColor,
                ImageScaling = stock.ImageScaling,
                DisplayStyle = stock.DisplayStyle,
                TextImageRelation = stock.TextImageRelation,
                ToolTipText = "Delete the selected nodes and reconnect their wires",
                ShortcutKeys = stock.ShortcutKeys,
                ShortcutKeyDisplayString = stock.ShortcutKeyDisplayString,
                AutoSize = stock.AutoSize,
                Margin = stock.Margin,
                Padding = stock.Padding,
                Size = stock.Size,
                Enabled = true,
            };
            replacement.Click += (sender, e) => CutOrReconnect(replacement, stock);

            owner.Items.RemoveAt(index);
            owner.Items.Insert(index, replacement);
            _editor = editor;
        }

        private static void CutOrReconnect(ToolStripMenuItem replacement, ToolStripMenuItem stock)
        {
            var canvas = Instances.ActiveCanvas;
            var document = canvas?.Document;
            if (document != null)
            {
                var nodes = GhOps.GetSelectedReconnectNodes(document);
                if (nodes != null && nodes.Count > 0)
                {
                    GhOps.DeleteWithReconnect(document, nodes);
                    canvas.Invalidate();
                    return;
                }
            }

            stock.Enabled = true;
            stock.PerformClick();
        }

        private static ToolStripMenuItem FindCutItem(GH_DocumentEditor editor)
        {
            foreach (Control control in editor.Controls)
            {
                var menu = FindMenuStrip(control);
                if (menu != null)
                {
                    var item = FindCutItem(menu.Items);
                    if (item != null)
                        return item;
                }
            }
            return null;
        }

        private static MenuStrip FindMenuStrip(Control control)
        {
            if (control is MenuStrip menu)
                return menu;
            foreach (Control child in control.Controls)
            {
                var found = FindMenuStrip(child);
                if (found != null)
                    return found;
            }
            return null;
        }

        private static ToolStripMenuItem FindCutItem(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                if (item is ToolStripMenuItem menu && menu.Name == "mnuCut")
                    return menu;
                if (item is ToolStripDropDownItem drop)
                {
                    var found = FindCutItem(drop.DropDownItems);
                    if (found != null)
                        return found;
                }
            }
            return null;
        }
    }
}
