// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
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
        private readonly List<(Control Control, float Weight)> _wrappable =
            new List<(Control Control, float Weight)>();
        private bool _saveErrorShown;
        private bool _updatingWrap;

        protected bool Updating { get; private set; }

        protected SettingsControlBase(bool subscribeToSettings = true)
        {
            AutoScaleDimensions = new SizeF(6F, 13F);
            AutoScaleMode = AutoScaleMode.Font;
            AutoScroll = true;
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
            ApplyWrapWidths();
            int contentWidth = Math.Max(200, ClientSize.Width - Padding.Horizontal);
            table.Width = contentWidth;
            table.PerformLayout();
            Height = table.GetPreferredSize(new Size(contentWidth, 0)).Height + Padding.Vertical;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            ApplyWrapWidths();
        }

        protected T RegisterWrap<T>(T control, float weight = 1f)
            where T : Control
        {
            _wrappable.Add((control, weight));
            control.MaximumSize = new Size(ContentWidth, 0);
            return control;
        }

        private void ApplyWrapWidths()
        {
            if (_updatingWrap || _wrappable.Count == 0)
                return;
            _updatingWrap = true;
            try
            {
                int available = Math.Max(160, ClientSize.Width - Padding.Horizontal);
                foreach (var entry in _wrappable)
                {
                    int width = Math.Max(
                        80,
                        (int)Math.Round(available * entry.Weight) - entry.Control.Margin.Horizontal);
                    var maximum = new Size(width, 0);
                    if (entry.Control.MaximumSize != maximum)
                        entry.Control.MaximumSize = maximum;
                }
            }
            finally
            {
                _updatingWrap = false;
            }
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

        protected Label InfoLabel(string text)
        {
            return RegisterWrap(new Label
            {
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 8),
                Text = text,
            });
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

        protected static void AddResetButton(
            TableLayoutPanel table,
            int row,
            string text,
            Action reset,
            int columnSpan = 2)
        {
            var button = ActionButton(text);
            button.Margin = new Padding(0, 10, 0, 2);
            button.Click += (s, e) => reset();
            table.Controls.Add(button, 0, row);
            if (columnSpan > 1)
                table.SetColumnSpan(button, columnSpan);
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
