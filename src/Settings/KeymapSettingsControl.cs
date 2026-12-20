// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Blendify
{
    /// <summary>Edits the mouse gesture bindings and the hold-to-suppress modifier.</summary>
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

        private GestureAction? _capturingAction;
        private KeyCaptureFilter _captureFilter;

        public KeymapSettingsControl()
        {
            var table = CreateTable(3);
            for (int i = 0; i < 3; i++)
                table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var info = InfoLabel(
                "Click Change, then press a mouse button with modifiers to rebind it. Esc cancels. "
                + "Clear unbinds a Blendify gesture and leaves that chord to Grasshopper. "
                + "Left mouse and unmodified Right mouse stay reserved for Grasshopper.");
            table.Controls.Add(info, 0, 0);
            table.SetColumnSpan(info, 3);

            int row = 1;
            foreach (var action in BlendifyOptions.KeymapActions)
            {
                var actionLabel = new Label
                {
                    AutoSize = true,
                    MaximumSize = new Size(290, 0),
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
                MaximumSize = new Size(290, 0),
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
                AutoSize = true,
                MaximumSize = new Size(290, 0),
                MinimumSize = new Size(0, 34),
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(0, 2, 0, 0),
                Text = "Bindings use exact modifiers. Unbound gestures fall back to Grasshopper.",
            };
            table.Controls.Add(_status, 0, row);
            table.SetColumnSpan(_status, 3);

            FinishLayout(table);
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
            Apply(o => o.WithChord(action, MouseChord.Unbound));
            SetStatus(
                BlendifyOptions.ActionName(action) + " unbound; Grasshopper handles that input again.",
                false);
        }

        private void BeginCapture(GestureAction action)
        {
            StopCapture();
            _capturingAction = action;
            foreach (var pair in _changeButtons)
                pair.Value.Text = pair.Key == action ? "Press mouse…" : "Change…";

            SetStatus(
                "Press a mouse button with optional modifiers for "
                + BlendifyOptions.ActionName(action) + ". Esc cancels.",
                false);
            _captureFilter = new KeyCaptureFilter(this);
            Application.AddMessageFilter(_captureFilter);
        }

        private void StopCapture()
        {
            if (_captureFilter != null)
            {
                Application.RemoveMessageFilter(_captureFilter);
                _captureFilter = null;
            }
            if (_capturingAction == null)
                return;
            _capturingAction = null;
            foreach (var pair in _changeButtons)
                pair.Value.Text = "Change…";
        }

        private void CancelCapture()
        {
            if (_capturingAction == null)
                return;
            StopCapture();
            SetStatus("Binding unchanged.", false);
        }

        private void OnCaptureChord(MouseChord chord)
        {
            if (IsDisposed || Disposing)
            {
                StopCapture();
                return;
            }
            if (_capturingAction == null)
                return;

            var action = _capturingAction.Value;
            if (!chord.TryValidate(out string error))
            {
                SetStatus(error + " Press another chord or Esc to cancel.", true);
                return;
            }

            var conflict = BlendifySettings.Current.FindChordConflict(action, chord);
            if (conflict.HasValue)
            {
                SetStatus(
                    "Already assigned to " + BlendifyOptions.ActionName(conflict.Value)
                    + ". Press another chord or Esc to cancel.",
                    true);
                return;
            }

            StopCapture();
            Apply(o => o.WithChord(action, chord));
            SetStatus(
                BlendifyOptions.ActionName(action) + " bound to " + chord.ToDisplayString() + ".",
                false);
        }

        private void SetStatus(string text, bool error)
        {
            _status.Text = text;
            _status.ForeColor = error ? Color.Firebrick : SystemColors.GrayText;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                StopCapture();
            base.Dispose(disposing);
        }

        /// <summary>Consumes the next mouse click or Esc while a binding is being recorded.</summary>
        private sealed class KeyCaptureFilter : IMessageFilter
        {
            private const int WmKeyDown = 0x0100;
            private const int VkEscape = 0x1B;
            private const int WmLeftButtonDown = 0x0201;
            private const int WmRightButtonDown = 0x0204;
            private const int WmMiddleButtonDown = 0x0207;

            private readonly KeymapSettingsControl _owner;

            public KeyCaptureFilter(KeymapSettingsControl owner)
            {
                _owner = owner;
            }

            bool IMessageFilter.PreFilterMessage(ref Message m)
            {
                if (m.Msg == WmKeyDown && m.WParam.ToInt32() == VkEscape)
                {
                    Post(new Action(_owner.CancelCapture));
                    return true;
                }

                GestureButton button;
                switch (m.Msg)
                {
                    case WmLeftButtonDown:
                        button = GestureButton.Left;
                        break;
                    case WmRightButtonDown:
                        button = GestureButton.Right;
                        break;
                    case WmMiddleButtonDown:
                        button = GestureButton.Middle;
                        break;
                    default:
                        return false;
                }

                var chord = new MouseChord(button, InputMapping.ToModifiers(Control.ModifierKeys));
                Post(new Action(() => _owner.OnCaptureChord(chord)));
                return true;
            }

            private void Post(Action action)
            {
                if (_owner.IsDisposed || !_owner.IsHandleCreated)
                    return;
                _owner.BeginInvoke(action);
            }
        }
    }
}
