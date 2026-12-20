// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
namespace Blendify
{
    /// <summary>Edits gesture bindings and the hold-to-suppress modifier.</summary>
    internal sealed class KeymapSettingsControl : SettingsControlBase
    {
        private const string Interrupted = "Input capture was interrupted. Click Change and try again.";
        private readonly Dictionary<GestureAction, (Label Binding, Button Change, Button Clear)> _rows =
            new Dictionary<GestureAction, (Label, Button, Button)>();
        private readonly CheckBox _ctrl, _shift, _alt;
        private readonly CaptureSurface _surface = new CaptureSurface();
        private readonly Timer _timer = new Timer { Interval = 25 };
        private GestureAction? _capturing;
        private ChordRecorder _recorder;
        private Form _form;
        private InputChord _preview = InputChord.Unbound;
        public KeymapSettingsControl()
        {
            var table = CreateTable(3);
            void Add(Control control, int column, int row, int span = 1)
            {
                table.Controls.Add(control, column, row);
                if (span > 1) table.SetColumnSpan(control, span);
            }
            int row = 0;
            Add(InfoLabel(
                "Click Change, then hold any keys plus one mouse button. The binding is saved when all "
                + "inputs are released; Esc cancels. Keyboard-only chords act during a left drag. Clear "
                + "unbinds a gesture and leaves that input to Grasshopper."), 0, row++, 3);
            foreach (var action in BlendifyOptions.KeymapActions)
            {
                var label = new Label
                {
                    AutoSize = true, MaximumSize = new Size(ContentWidth, 0),
                    Margin = new Padding(0, 8, 0, 1),
                    Text = BlendifyOptions.ActionName(action) + "\n" + BlendifyOptions.ActionDescription(action),
                };
                var binding = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 8, 4) };
                var change = ActionButton("Change…");
                var clear = ActionButton("Clear");
                clear.Margin = new Padding(4, 2, 0, 2);
                change.Click += (s, e) => BeginCapture(action);
                clear.Click += (s, e) => ClearBinding(action);
                Add(label, 0, row++, 3);
                Add(binding, 0, row);
                Add(change, 1, row);
                Add(clear, 2, row++);
                _rows[action] = (binding, change, clear);
            }
            Add(new Label
            {
                AutoSize = true, MaximumSize = new Size(ContentWidth, 0),
                Margin = new Padding(0, 10, 0, 2),
                Text = "Suppress auto-connect (modifiers only)\nHold while dropping a node on a wire to leave its inputs unconnected.",
            }, 0, row++, 3);
            var suppress = new FlowLayoutPanel
            {
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(0, 2, 0, 4), WrapContents = false,
            };
            _ctrl = new CheckBox { AutoSize = true, Margin = new Padding(0, 0, 12, 0), Text = "Ctrl" };
            _shift = new CheckBox { AutoSize = true, Margin = new Padding(0, 0, 12, 0), Text = "Shift" };
            _alt = new CheckBox { AutoSize = true, Margin = new Padding(0), Text = "Alt" };
            _ctrl.CheckedChanged += (s, e) => OnSuppressChanged();
            _shift.CheckedChanged += (s, e) => OnSuppressChanged();
            _alt.CheckedChanged += (s, e) => OnSuppressChanged();
            suppress.Controls.AddRange(new Control[] { _ctrl, _shift, _alt });
            Add(suppress, 0, row++, 3);
            var reset = ActionButton("Reset keymap to defaults");
            reset.Margin = new Padding(0, 10, 0, 2);
            reset.Click += (s, e) => ResetKeymap();
            Add(reset, 0, row++, 3);
            _surface.Dock = DockStyle.Fill;
            _surface.Margin = new Padding(0, 2, 0, 0);
            Add(_surface, 0, row, 3);
            FinishLayout(table);
            _surface.KeyDown += OnKeyDown;
            _surface.KeyUp += OnKeyUp;
            _surface.KeyPress += (s, e) => { if (_capturing != null) e.Handled = true; };
            _surface.MouseDown += (s, e) => HandleMouse(e.Button, true);
            _surface.MouseUp += (s, e) => HandleMouse(e.Button, false);
            _surface.MouseCaptureChanged += (s, e) => InterruptIfUnhealthy();
            _surface.LostFocus += (s, e) => InterruptIfUnhealthy();
            _timer.Tick += (s, e) => Tick();
            RefreshFromSettings();
        }
        protected override void RefreshFromSettings() => RunUpdate(() =>
        {
            var o = BlendifySettings.Current;
            foreach (var action in BlendifyOptions.KeymapActions)
            {
                var row = _rows[action];
                var chord = o.GetChord(action);
                row.Binding.Text = InputMapping.Describe(chord);
                row.Clear.Enabled = chord.IsBound;
                if (_capturing != action) row.Change.Text = "Change…";
            }
            var suppress = o.SuppressInsertConnectModifiers;
            _ctrl.Checked = (suppress & Modifiers.Control) != 0;
            _shift.Checked = (suppress & Modifiers.Shift) != 0;
            _alt.Checked = (suppress & Modifiers.Alt) != 0;
        });
        private void OnSuppressChanged()
        {
            if (Updating) return;
            Modifiers m = Modifiers.None;
            if (_ctrl.Checked) m |= Modifiers.Control;
            if (_shift.Checked) m |= Modifiers.Shift;
            if (_alt.Checked) m |= Modifiers.Alt;
            if (m == Modifiers.None)
            {
                RefreshFromSettings();
                SetStatus("Choose at least one modifier to hold, or disable auto-insert in Behaviour.", true);
                return;
            }
            Apply(o => o with { SuppressInsertConnectModifiers = m });
            SetStatus("Suppress modifier updated.", false);
        }
        private void ResetKeymap()
        {
            StopCapture();
            var d = BlendifyOptions.Default;
            Apply(o => o with
            {
                PanChord = d.PanChord, RelayChord = d.RelayChord, CutChord = d.CutChord,
                SuppressInsertConnectModifiers = d.SuppressInsertConnectModifiers,
            });
            SetStatus("Keymap reset to defaults.", false);
        }
        private void ClearBinding(GestureAction action)
        {
            StopCapture();
            Apply(o => o.WithChord(action, InputChord.Unbound));
            SetStatus(BlendifyOptions.ActionName(action) + " unbound; Grasshopper handles that input again.", false);
        }
        private void BeginCapture(GestureAction action)
        {
            StopCapture();
            _capturing = action;
            _recorder = new ChordRecorder();
            _preview = InputChord.Unbound;
            foreach (var pair in _rows)
                pair.Value.Change.Text = pair.Key == action ? "Press input…" : "Change…";
            ShowProgress(InputChord.Unbound);
            if (!_surface.BeginCapture())
            {
                StopCapture();
                SetStatus("Could not start input capture. Click Change and try again.", true);
                return;
            }
            _form = FindForm();
            if (_form != null) _form.Deactivate += OnFormDeactivate;
            _timer.Start();
        }
        private void ShowProgress(InputChord chord)
        {
            if (_capturing == null) return;
            if (!chord.IsBound)
            {
                SetStatus(
                    "Hold any keys and/or mouse buttons for " + BlendifyOptions.ActionName(_capturing.Value)
                    + ". Release all inputs to save; Esc cancels.", false);
                return;
            }
            SetStatus("Recording " + InputMapping.Describe(chord) + " — release all inputs to save, Esc cancels.", false);
        }
        private void StopCapture()
        {
            _timer.Stop();
            if (_form != null)
            {
                _form.Deactivate -= OnFormDeactivate;
                _form = null;
            }
            var action = _capturing;
            _capturing = null;
            _recorder = null;
            _surface.EndCapture();
            if (!action.HasValue) return;
            foreach (var pair in _rows) pair.Value.Change.Text = "Change…";
            if (_rows.TryGetValue(action.Value, out var row)) row.Change.Focus();
        }
        private void CancelCapture(string error = null)
        {
            if (_capturing == null) return;
            StopCapture();
            SetStatus(error ?? "Binding unchanged.", error != null);
        }
        private void OnFormDeactivate(object sender, EventArgs e) => CancelCapture();
        private void InterruptIfUnhealthy()
        {
            if (_capturing != null && !_surface.IsHealthy) CancelCapture(Interrupted);
        }
        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (_capturing == null) return;
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Escape) { CancelCapture(); return; }
            _recorder.KeyDown((int)e.KeyCode, InputMapping.GetHeldModifiers());
            AfterInput();
        }
        private void OnKeyUp(object sender, KeyEventArgs e)
        {
            if (_capturing == null) return;
            e.Handled = true;
            _recorder.KeyUp((int)e.KeyCode, InputMapping.GetHeldModifiers());
            AfterInput();
        }
        private void HandleMouse(MouseButtons button, bool down)
        {
            if (_capturing == null) return;
            var gesture = InputMapping.ToGestureButton(button);
            if (gesture == GestureButton.None) return;
            if (down) _recorder.MouseDown(gesture, InputMapping.GetHeldModifiers());
            else _recorder.MouseUp(gesture, InputMapping.GetHeldModifiers());
            AfterInput();
        }
        private void Tick()
        {
            if (_capturing == null) return;
            if (!_surface.IsHealthy) { CancelCapture(Interrupted); return; }
            _recorder.Sync(InputMapping.GetHeldModifiers());
            AfterInput();
        }
        private void AfterInput()
        {
            if (_capturing == null) return;
            var preview = _recorder.Recorded;
            if (preview != _preview) { _preview = preview; ShowProgress(preview); }
            if (_recorder.IsIdle && _recorder.HasPrimary) CompleteCapture(_recorder.Recorded);
        }
        private void CompleteCapture(InputChord chord)
        {
            if (_capturing == null) return;
            var action = _capturing.Value;
            StopCapture();
            if (!chord.TryValidate(out string error)) { SetStatus(error, true); return; }
            var conflict = BlendifySettings.Current.FindChordConflict(action, chord);
            if (conflict.HasValue)
            {
                SetStatus("Conflicts with " + BlendifyOptions.ActionName(conflict.Value) + ".", true);
                return;
            }
            Apply(o => o.WithChord(action, chord));
            string message = BlendifyOptions.ActionName(action) + " bound to " + InputMapping.Describe(chord) + ".";
            string canvas = VanillaMappings.FindOverlap(chord, VanillaMappings.CanvasControls);
            string menu = VanillaMappings.FindOverlap(chord, GrasshopperMenuShortcuts.GetCurrent());
            string overlap = string.IsNullOrEmpty(canvas) ? menu
                : string.IsNullOrEmpty(menu) ? canvas : canvas + "; " + menu;
            if (!string.IsNullOrEmpty(overlap)) message += " Overlaps vanilla Grasshopper: " + overlap + ".";
            SetStatus(message, false);
        }
        private void SetStatus(string text, bool error) => _surface.SetMessage(text, error);
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopCapture();
                _timer.Dispose();
            }
            base.Dispose(disposing);
        }
        private sealed class CaptureSurface : Control
        {
            private bool _recording;
            public CaptureSurface()
            {
                SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint
                    | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
                BackColor = SystemColors.Control;
                TabStop = false;
                UpdateHeight();
            }
            public bool IsHealthy => Focused && Capture;
            public bool BeginCapture()
            {
                _recording = true;
                Invalidate();
                Select();
                if (!Focus()) { _recording = false; Invalidate(); return false; }
                Capture = true;
                if (!Capture || !Focused) { EndCapture(); return false; }
                Invalidate();
                return true;
            }
            public void EndCapture()
            {
                if (Capture) Capture = false;
                if (_recording) { _recording = false; Invalidate(); }
            }
            public void SetMessage(string text, bool error)
            {
                Text = text ?? "";
                ForeColor = error ? Color.Firebrick : SystemColors.GrayText;
                Invalidate();
            }
            protected override void OnFontChanged(EventArgs e)
            {
                base.OnFontChanged(e);
                UpdateHeight();
                Invalidate();
            }
            private void UpdateHeight()
            {
                int line = Font?.Height ?? SystemFonts.MessageBoxFont?.Height ?? 13;
                int height = Math.Max(48, line * 4 + 8);
                MinimumSize = new Size(0, height);
                if (Height < height) Height = height;
            }
            protected override bool IsInputKey(Keys keyData) => _recording || base.IsInputKey(keyData);
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var bounds = ClientRectangle;
                if (_recording)
                {
                    using (var pen = new Pen(SystemColors.Highlight))
                        e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, Width - 1), Math.Max(0, Height - 1));
                    bounds.Inflate(-3, -2);
                }
                TextRenderer.DrawText(e.Graphics, Text ?? "", Font, bounds, ForeColor,
                    TextFormatFlags.WordBreak | TextFormatFlags.Top | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
            }
        }
    }
}
