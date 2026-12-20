// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Blendify
{
    /// <summary>Edits the gesture bindings and the hold-to-suppress modifier.</summary>
    internal sealed class KeymapSettingsControl : SettingsControlBase
    {
        private readonly Dictionary<GestureAction, Label> _bindingLabels =
            new Dictionary<GestureAction, Label>();
        private readonly Dictionary<GestureAction, Button> _changeButtons =
            new Dictionary<GestureAction, Button>();
        private readonly Dictionary<GestureAction, Button> _clearButtons =
            new Dictionary<GestureAction, Button>();
        private readonly CheckBox _suppressCtrl;
        private readonly CheckBox _suppressShift;
        private readonly CheckBox _suppressAlt;
        private readonly Label _status;
        private readonly KeyCaptureBox _captureBox = new KeyCaptureBox();
        private readonly Timer _captureTimer = new Timer { Interval = 25 };

        private GestureAction? _capturingAction;
        private ChordRecorder _recorder;
        private Form _captureForm;
        private InputChord _lastCapturePreview = InputChord.Unbound;

        public KeymapSettingsControl()
        {
            var table = CreateTable(3);
            for (int i = 0; i < 3; i++)
                table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var info = InfoLabel(
                "Click Change, then hold any combination of keys and mouse buttons. "
                + "The binding is saved when all inputs are released; Esc cancels. "
                + "Keyboard-only chords act while held during a left-mouse drag. "
                + "Clear unbinds a gesture and leaves that input to Grasshopper.");
            table.Controls.Add(info, 0, 0);
            table.SetColumnSpan(info, 3);

            int row = 1;
            foreach (var action in BlendifyOptions.KeymapActions)
            {
                var actionLabel = new Label
                {
                    AutoSize = true,
                    MaximumSize = new Size(ContentWidth, 0),
                    Margin = new Padding(0, 8, 0, 1),
                    Text = BlendifyOptions.ActionName(action) + "\n" + BlendifyOptions.ActionDescription(action),
                };
                var bindingLabel = new Label
                {
                    AutoSize = true,
                    Anchor = AnchorStyles.Left,
                    Margin = new Padding(0, 4, 8, 4),
                };
                var change = ActionButton("Change…");
                var clear = ActionButton("Clear");
                clear.Margin = new Padding(4, 2, 0, 2);
                change.Click += (s, e) => BeginCapture(action);
                clear.Click += (s, e) => ClearBinding(action);

                table.Controls.Add(actionLabel, 0, row);
                table.SetColumnSpan(actionLabel, 3);
                row++;
                table.Controls.Add(bindingLabel, 0, row);
                table.Controls.Add(change, 1, row);
                table.Controls.Add(clear, 2, row);
                _bindingLabels[action] = bindingLabel;
                _changeButtons[action] = change;
                _clearButtons[action] = clear;
                row++;
            }

            var suppressLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(ContentWidth, 0),
                Margin = new Padding(0, 10, 0, 2),
                Text = "Suppress auto-connect\nHold while dropping a node on a wire to leave its inputs unconnected.",
            };
            var suppressPanel = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0, 2, 0, 4),
                WrapContents = false,
            };
            _suppressCtrl = new CheckBox { AutoSize = true, Margin = new Padding(0, 0, 12, 0), Text = "Ctrl" };
            _suppressShift = new CheckBox { AutoSize = true, Margin = new Padding(0, 0, 12, 0), Text = "Shift" };
            _suppressAlt = new CheckBox { AutoSize = true, Margin = new Padding(0), Text = "Alt" };
            _suppressCtrl.CheckedChanged += (s, e) => OnSuppressChanged();
            _suppressShift.CheckedChanged += (s, e) => OnSuppressChanged();
            _suppressAlt.CheckedChanged += (s, e) => OnSuppressChanged();
            suppressPanel.Controls.Add(_suppressCtrl);
            suppressPanel.Controls.Add(_suppressShift);
            suppressPanel.Controls.Add(_suppressAlt);

            table.Controls.Add(suppressLabel, 0, row);
            table.SetColumnSpan(suppressLabel, 3);
            row++;
            table.Controls.Add(suppressPanel, 0, row);
            table.SetColumnSpan(suppressPanel, 3);
            row++;

            var reset = ActionButton("Reset keymap to defaults");
            reset.Margin = new Padding(0, 10, 0, 6);
            reset.Click += (s, e) => ResetKeymap();
            table.Controls.Add(reset, 0, row);
            table.SetColumnSpan(reset, 3);
            row++;

            _status = new Label
            {
                AutoSize = false,
                Size = new Size(ContentWidth, 64),
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(0, 2, 0, 0),
                Text = "Any key/mouse combination can be bound. Unbound gestures fall back to Grasshopper.",
            };
            table.Controls.Add(_status, 0, row);
            table.SetColumnSpan(_status, 3);

            FinishLayout(table);
            Controls.Add(_captureBox);
            _captureBox.KeyDown += OnCaptureKeyDown;
            _captureBox.KeyUp += OnCaptureKeyUp;
            _captureBox.KeyPress += OnCaptureKeyPress;
            _captureBox.MouseDown += OnCaptureMouseDown;
            _captureBox.MouseUp += OnCaptureMouseUp;
            _captureBox.MouseCaptureChanged += OnCaptureMouseCaptureChanged;
            _captureBox.LostFocus += OnCaptureLostFocus;
            _captureTimer.Tick += OnCaptureTimerTick;
            RefreshFromSettings();
        }

        protected override void RefreshFromSettings()
        {
            RunUpdate(() =>
            {
                var options = BlendifySettings.Current;
                foreach (var action in BlendifyOptions.KeymapActions)
                {
                    var chord = options.GetChord(action);
                    _bindingLabels[action].Text = chord.ToDisplayString();
                    _clearButtons[action].Enabled = chord.IsBound;
                    if (_capturingAction != action)
                        _changeButtons[action].Text = "Change…";
                }

                var suppress = options.SuppressInsertConnectModifiers;
                _suppressCtrl.Checked = (suppress & Modifiers.Control) != 0;
                _suppressShift.Checked = (suppress & Modifiers.Shift) != 0;
                _suppressAlt.Checked = (suppress & Modifiers.Alt) != 0;
            });
        }

        private void OnSuppressChanged()
        {
            if (Updating)
                return;

            var modifiers = Modifiers.None;
            if (_suppressCtrl.Checked)
                modifiers |= Modifiers.Control;
            if (_suppressShift.Checked)
                modifiers |= Modifiers.Shift;
            if (_suppressAlt.Checked)
                modifiers |= Modifiers.Alt;

            if (modifiers == Modifiers.None)
            {
                RefreshFromSettings();
                SetStatus("Choose at least one modifier to hold, or disable auto-insert in Behaviour.", true);
                return;
            }

            Apply(o => o with { SuppressInsertConnectModifiers = modifiers });
            SetStatus("Suppress modifier updated.", false);
        }

        private void ResetKeymap()
        {
            StopCapture();
            var defaults = BlendifyOptions.Default;
            Apply(o => o with
            {
                PanChord = defaults.PanChord,
                RelayChord = defaults.RelayChord,
                CutChord = defaults.CutChord,
                SuppressInsertConnectModifiers = defaults.SuppressInsertConnectModifiers,
            });
            SetStatus("Keymap reset to defaults.", false);
        }

        private void ClearBinding(GestureAction action)
        {
            StopCapture();
            Apply(o => o.WithChord(action, InputChord.Unbound));
            SetStatus(
                BlendifyOptions.ActionName(action) + " unbound; Grasshopper handles that input again.",
                false);
        }

        private void BeginCapture(GestureAction action)
        {
            StopCapture();
            _capturingAction = action;
            _recorder = new ChordRecorder();
            _lastCapturePreview = InputChord.Unbound;
            foreach (var pair in _changeButtons)
                pair.Value.Text = pair.Key == action ? "Press input…" : "Change…";

            ShowCaptureProgress(InputChord.Unbound);
            _captureForm = FindForm();
            if (_captureForm != null)
                _captureForm.Deactivate += OnCaptureFormDeactivate;
            _captureBox.Select();
            bool focused = _captureBox.Focus();
            if (focused)
                _captureBox.Capture = true;
            if (!focused || !_captureBox.Focused || !_captureBox.Capture)
            {
                StopCapture();
                SetStatus("Could not start input capture. Click Change and try again.", true);
                return;
            }
            _captureTimer.Start();
        }

        private void ShowCaptureProgress(InputChord chord)
        {
            if (_capturingAction == null)
                return;
            if (!chord.IsBound)
            {
                SetStatus(
                    "Hold any keys and/or mouse buttons for "
                    + BlendifyOptions.ActionName(_capturingAction.Value)
                    + ". Release all inputs to save; Esc cancels.",
                    false);
                return;
            }
            SetStatus(
                "Recording " + chord.ToDisplayString() + " — release all inputs to save, Esc cancels.",
                false);
        }

        private void StopCapture()
        {
            _captureTimer.Stop();
            if (_captureForm != null)
            {
                _captureForm.Deactivate -= OnCaptureFormDeactivate;
                _captureForm = null;
            }
            var action = _capturingAction;
            _capturingAction = null;
            _recorder = null;
            if (_captureBox.Capture)
                _captureBox.Capture = false;
            if (!action.HasValue)
                return;

            foreach (var pair in _changeButtons)
                pair.Value.Text = "Change…";
            if (_changeButtons.TryGetValue(action.Value, out var button))
                button.Focus();
        }

        private void CancelCapture(string error = null)
        {
            if (_capturingAction == null)
                return;
            StopCapture();
            SetStatus(error ?? "Binding unchanged.", error != null);
        }

        private void OnCaptureFormDeactivate(object sender, EventArgs e)
        {
            CancelCapture();
        }

        private void OnCaptureMouseCaptureChanged(object sender, EventArgs e)
        {
            if (_capturingAction != null && !_captureBox.Capture)
                CancelCapture("Input capture was lost. Click Change and try again.");
        }

        private void OnCaptureLostFocus(object sender, EventArgs e)
        {
            if (_capturingAction != null && !_captureBox.Focused)
                CancelCapture("Input capture was interrupted. Click Change and try again.");
        }

        private void OnCaptureKeyDown(object sender, KeyEventArgs e)
        {
            if (_capturingAction == null)
                return;
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Escape)
            {
                CancelCapture();
                return;
            }
            _recorder.KeyDown((int)e.KeyCode, InputMapping.GetHeldModifiers());
            AfterCaptureInput();
        }

        private void OnCaptureKeyUp(object sender, KeyEventArgs e)
        {
            if (_capturingAction == null)
                return;
            e.Handled = true;
            _recorder.KeyUp((int)e.KeyCode, InputMapping.GetHeldModifiers());
            AfterCaptureInput();
        }

        private void OnCaptureKeyPress(object sender, KeyPressEventArgs e)
        {
            if (_capturingAction != null)
                e.Handled = true;
        }

        private void OnCaptureMouseDown(object sender, MouseEventArgs e)
        {
            if (_capturingAction == null)
                return;
            var button = InputMapping.ToGestureButton(e.Button);
            if (button == GestureButton.None)
                return;
            _recorder.MouseDown(button, InputMapping.GetHeldModifiers());
            AfterCaptureInput();
        }

        private void OnCaptureMouseUp(object sender, MouseEventArgs e)
        {
            if (_capturingAction == null)
                return;
            var button = InputMapping.ToGestureButton(e.Button);
            if (button == GestureButton.None)
                return;
            _recorder.MouseUp(button, InputMapping.GetHeldModifiers());
            AfterCaptureInput();
        }

        private void OnCaptureTimerTick(object sender, EventArgs e)
        {
            if (_capturingAction == null)
                return;
            if (!_captureBox.Focused || !_captureBox.Capture)
            {
                CancelCapture("Input capture was interrupted. Click Change and try again.");
                return;
            }
            _recorder.Sync(InputMapping.GetHeldModifiers());
            AfterCaptureInput();
        }

        private void AfterCaptureInput()
        {
            if (_capturingAction == null)
                return;
            var preview = _recorder.Recorded;
            if (preview != _lastCapturePreview)
            {
                _lastCapturePreview = preview;
                ShowCaptureProgress(preview);
            }
            if (_recorder.IsIdle && _recorder.HasPrimary)
                CompleteCapture(_recorder.Recorded);
        }

        private void CompleteCapture(InputChord chord)
        {
            if (_capturingAction == null)
                return;
            var action = _capturingAction.Value;
            StopCapture();
            if (!chord.TryValidate(out string error))
            {
                SetStatus(error, true);
                return;
            }

            var conflict = BlendifySettings.Current.FindChordConflict(action, chord);
            if (conflict.HasValue)
            {
                SetStatus("Conflicts with " + BlendifyOptions.ActionName(conflict.Value) + ".", true);
                return;
            }

            Apply(o => o.WithChord(action, chord));
            var message = BlendifyOptions.ActionName(action) + " bound to " + chord.ToDisplayString() + ".";
            var vanilla = VanillaMappings.FindOverlap(chord);
            if (!string.IsNullOrEmpty(vanilla))
                message += " Overlaps vanilla Grasshopper: " + vanilla + ".";
            SetStatus(message, false);
        }

        private void SetStatus(string text, bool error)
        {
            _status.Text = text;
            _status.ForeColor = error ? Color.Firebrick : SystemColors.GrayText;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopCapture();
                _captureTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        /// <summary>Tiny focusable control that receives all keys and captured mouse input.</summary>
        private sealed class KeyCaptureBox : Control
        {
            public KeyCaptureBox()
            {
                SetStyle(ControlStyles.Selectable, true);
                TabStop = false;
                Size = new Size(1, 1);
            }

            protected override bool IsInputKey(Keys keyData) => true;
        }
    }
}
