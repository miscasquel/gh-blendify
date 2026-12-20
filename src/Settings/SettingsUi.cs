// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Drawing;
using System.Windows.Forms;

namespace Blendify
{
    /// <summary>Shared layout, live-update and cleanup plumbing for settings controls.</summary>
    internal abstract class SettingsControlBase : UserControl
    {
        protected const int ContentWidth = 290;

        private const int DefaultControlWidth = 312;

        private readonly bool _subscribedToSettings;
        private bool _saveErrorShown;

        protected bool Updating { get; private set; }

        protected SettingsControlBase(bool subscribeToSettings = true)
        {
            AutoScaleMode = AutoScaleMode.Font;
            var font = SystemFonts.MessageBoxFont;
            if (font != null)
                Font = font;
            BackColor = SystemColors.Control;
            Padding = new Padding(8);
            _subscribedToSettings = subscribeToSettings;
            if (subscribeToSettings)
                BlendifySettings.Changed += HandleSettingsChanged;
        }

        protected virtual void RefreshFromSettings()
        {
        }

        protected void RunUpdate(Action action)
        {
            bool previous = Updating;
            Updating = true;
            try
            {
                action();
            }
            finally
            {
                Updating = previous;
            }
        }

        protected void Apply(Func<BlendifyOptions, BlendifyOptions> change)
        {
            if (Updating)
                return;
            bool saved = BlendifySettings.Update(change(BlendifySettings.Current));
            if (saved)
            {
                _saveErrorShown = false;
                return;
            }
            if (!_saveErrorShown)
            {
                _saveErrorShown = true;
                ShowSaveError();
            }
        }

        protected void ShowSaveError()
        {
            const string message = "Blendify could not save preferences: ";
            var owner = FindForm();
            if (owner != null)
            {
                MessageBox.Show(
                    owner, message + BlendifySettings.LastSaveError, "Blendify",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            else
            {
                MessageBox.Show(
                    message + BlendifySettings.LastSaveError, "Blendify",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        protected void FinishLayout(TableLayoutPanel table, int width = DefaultControlWidth)
        {
            Controls.Add(table);
            Width = width;
            int contentWidth = width - Padding.Horizontal;
            table.Width = contentWidth;
            table.PerformLayout();
            Height = table.GetPreferredSize(new Size(contentWidth, 0)).Height + Padding.Vertical;
        }

        protected static TableLayoutPanel CreateTable(int columns)
        {
            return new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = columns,
                GrowStyle = TableLayoutPanelGrowStyle.AddRows,
                Dock = DockStyle.Top,
                Margin = new Padding(0),
                Padding = new Padding(0),
            };
        }

        protected static Label InfoLabel(string text)
        {
            return new Label
            {
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 8),
                MaximumSize = new Size(ContentWidth, 0),
                Text = text,
            };
        }

        protected static Label RowLabel(string text, int rightMargin = 12)
        {
            return new Label
            {
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 4, rightMargin, 4),
                Text = text,
            };
        }

        protected static Button ActionButton(string text)
        {
            return new Button
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(75, 25),
                Margin = new Padding(6, 2, 0, 2),
                Text = text,
                UseVisualStyleBackColor = true,
            };
        }

        private void HandleSettingsChanged()
        {
            if (IsDisposed || Disposing)
                return;
            if (InvokeRequired)
            {
                if (IsHandleCreated)
                    BeginInvoke(new Action(HandleSettingsChanged));
                return;
            }
            RefreshFromSettings();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _subscribedToSettings)
                BlendifySettings.Changed -= HandleSettingsChanged;
            base.Dispose(disposing);
        }
    }
}
