// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel
using System;
using System.Drawing;
using System.Windows.Forms;
namespace Blendify
{
    /// <summary>Shared layout, live-update and save-error plumbing for settings controls.</summary>
    internal abstract class SettingsControlBase : UserControl
    {
        protected const int ContentWidth = 290;
        private readonly bool _subscribed;
        private bool _saveErrorShown;
        protected bool Updating { get; private set; }
        protected SettingsControlBase(bool subscribe = true)
        {
            AutoScaleDimensions = new SizeF(6F, 13F);
            AutoScaleMode = AutoScaleMode.Font;
            AutoScroll = true;
            var font = SystemFonts.MessageBoxFont;
            if (font != null) Font = font;
            BackColor = SystemColors.Control;
            Padding = new Padding(8);
            _subscribed = subscribe;
            if (subscribe) BlendifySettings.Changed += HandleSettingsChanged;
        }
        protected virtual void RefreshFromSettings() { }

        protected void RunUpdate(Action action)
        {
            bool previous = Updating;
            Updating = true;
            try { action(); }
            finally { Updating = previous; }
        }

        protected void Apply(Func<BlendifyOptions, BlendifyOptions> change)
        {
            if (Updating) return;
            if (BlendifySettings.Update(change(BlendifySettings.Current))) { _saveErrorShown = false; return; }
            if (_saveErrorShown) return;
            _saveErrorShown = true;
            ShowSaveError();
        }

        protected void ShowSaveError()
        {
            string message = "Blendify could not save preferences: " + BlendifySettings.LastSaveError;
            var owner = FindForm();
            if (owner != null) MessageBox.Show(owner, message, "Blendify", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else MessageBox.Show(message, "Blendify", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        protected void FinishLayout(TableLayoutPanel table, int width = 312)
        {
            Controls.Add(table);
            Width = width;
            int contentWidth = Math.Max(200, ClientSize.Width - Padding.Horizontal);
            table.Width = contentWidth;
            table.PerformLayout();
            Height = table.GetPreferredSize(new Size(contentWidth, 0)).Height + Padding.Vertical;
        }

        protected static TableLayoutPanel CreateTable(int columns)
        {
            var table = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = columns,
                GrowStyle = TableLayoutPanelGrowStyle.AddRows,
                Dock = DockStyle.Top,
                Margin = new Padding(0),
            };
            for (int i = 0; i < columns; i++) table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            return table;
        }
        protected static Label InfoLabel(string text) => WrapLabel(text, 0, 8);

        protected static Label WrapLabel(string text, int top = 0, int bottom = 0, int width = ContentWidth)
            => new Label { AutoSize = true, MaximumSize = new Size(width, 0), Margin = new Padding(0, top, 0, bottom), Text = text };

        protected static Label Caption(string text)
            => new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 12, 4), Text = text };

        protected static void AddRow(TableLayoutPanel table, int row, Control first, Control second)
        {
            table.Controls.Add(first, 0, row);
            table.Controls.Add(second, 1, row);
        }
        protected static Button ActionButton(string text) => new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(75, 25),
            Margin = new Padding(6, 2, 0, 2),
            Text = text,
            UseVisualStyleBackColor = true,
        };

        protected static void AddResetButton(
            TableLayoutPanel table, int row, string text, Action reset, int columnSpan = 2)
        {
            var button = ActionButton(text);
            button.Margin = new Padding(0, 10, 0, 2);
            button.Click += (s, e) => reset();
            table.Controls.Add(button, 0, row);
            if (columnSpan > 1) table.SetColumnSpan(button, columnSpan);
        }

        private void HandleSettingsChanged()
        {
            if (IsDisposed || Disposing) return;
            if (InvokeRequired)
            {
                if (IsHandleCreated) BeginInvoke(new Action(HandleSettingsChanged));
                return;
            }
            RefreshFromSettings();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && _subscribed) BlendifySettings.Changed -= HandleSettingsChanged;
            base.Dispose(disposing);
        }
    }
}
