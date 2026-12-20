// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Drawing;
using System.Windows.Forms;

namespace Blendify
{
    /// <summary>
    /// Visible status label that becomes the focused, mouse-captured input target while a
    /// binding is being recorded.
    /// </summary>
    internal sealed class CaptureSurfaceControl : Control, ICaptureSurface
    {
        private bool _recording;

        public CaptureSurfaceControl()
        {
            SetStyle(
                ControlStyles.Selectable
                | ControlStyles.UserPaint
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer,
                true);
            BackColor = SystemColors.Control;
            TabStop = false;
            UpdateMinimumHeight();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            UpdateMinimumHeight();
            Invalidate();
        }

        private void UpdateMinimumHeight()
        {
            int lineHeight = Font?.Height ?? SystemFonts.MessageBoxFont?.Height ?? 13;
            int height = Math.Max(48, lineHeight * 4 + 8);
            MinimumSize = new Size(0, height);
            if (Height < height)
                Height = height;
        }

        public bool IsHealthy => Focused && Capture;

        public bool BeginCapture()
        {
            _recording = true;
            Invalidate();
            Select();
            if (!Focus())
            {
                _recording = false;
                Invalidate();
                return false;
            }
            Capture = true;
            if (!Capture || !Focused)
            {
                EndCapture();
                return false;
            }
            Invalidate();
            return true;
        }

        public void EndCapture()
        {
            if (Capture)
                Capture = false;
            if (_recording)
            {
                _recording = false;
                Invalidate();
            }
        }

        public void SetMessage(string text, bool error)
        {
            Text = text ?? string.Empty;
            ForeColor = error ? Color.Firebrick : SystemColors.GrayText;
            Invalidate();
        }

        protected override bool IsInputKey(Keys keyData) => _recording || base.IsInputKey(keyData);

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var bounds = ClientRectangle;
            if (_recording)
            {
                var border = new Rectangle(0, 0, Math.Max(0, Width - 1), Math.Max(0, Height - 1));
                using (var pen = new Pen(SystemColors.Highlight))
                    e.Graphics.DrawRectangle(pen, border);
                bounds.Inflate(-3, -2);
            }
            TextRenderer.DrawText(
                e.Graphics,
                Text ?? string.Empty,
                Font,
                bounds,
                ForeColor,
                TextFormatFlags.WordBreak | TextFormatFlags.Top | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        }
    }
}
