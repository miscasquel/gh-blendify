// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System.Collections.Generic;

namespace Blendify
{
    /// <summary>
    /// Tracks inputs held while recording a binding. The recorded chord is the largest set
    /// of inputs held down together at any moment (latest wins on ties); the owner saves it
    /// when all inputs are released. At most one mouse button is kept.
    /// </summary>
    internal sealed class ChordRecorder
    {
        private readonly HashSet<int> _heldKeys = new HashSet<int>();
        private readonly List<GestureButton> _heldButtons = new List<GestureButton>();
        private readonly HashSet<int> _recordedKeys = new HashSet<int>();
        private Modifiers _heldModifiers;
        private Modifiers _recordedModifiers;
        private GestureButton _recordedButton = GestureButton.None;
        private int _recordedWeight;

        public bool HasPrimary => _recordedButton != GestureButton.None || _recordedKeys.Count > 0;

        public bool IsIdle => _heldKeys.Count == 0 && _heldButtons.Count == 0
            && _heldModifiers == Modifiers.None;

        public InputChord Recorded => InputChord.Create(_recordedButton, _recordedModifiers, _recordedKeys);

        public void KeyDown(int virtualKey, Modifiers heldModifiers)
        {
            _heldModifiers = heldModifiers & InputChord.ModifierMask;
            if (ChordKeys.IsValidKey(virtualKey))
                _heldKeys.Add(virtualKey);
            CaptureSnapshot();
        }

        public void KeyUp(int virtualKey, Modifiers heldModifiers)
        {
            _heldModifiers = heldModifiers & InputChord.ModifierMask;
            if (ChordKeys.IsValidKey(virtualKey))
                _heldKeys.Remove(virtualKey);
            CaptureSnapshot();
        }

        public void MouseDown(GestureButton button, Modifiers heldModifiers)
        {
            _heldModifiers = heldModifiers & InputChord.ModifierMask;
            if (button != GestureButton.None && !_heldButtons.Contains(button))
                _heldButtons.Add(button);
            CaptureSnapshot();
        }

        public void MouseUp(GestureButton button, Modifiers heldModifiers)
        {
            _heldModifiers = heldModifiers & InputChord.ModifierMask;
            _heldButtons.Remove(button);
            CaptureSnapshot();
        }

        public void Sync(Modifiers heldModifiers)
        {
            _heldModifiers = heldModifiers & InputChord.ModifierMask;
            CaptureSnapshot();
        }

        private void CaptureSnapshot()
        {
            // A chord binds one mouse button; extra simultaneously held buttons do not
            // inflate the snapshot weight.
            int buttonWeight = _heldButtons.Count > 0 ? 1 : 0;
            int weight = ModifierCount(_heldModifiers) + _heldKeys.Count + buttonWeight;
            if (weight == 0 || weight < _recordedWeight)
                return;

            _recordedWeight = weight;
            _recordedModifiers = _heldModifiers;
            _recordedKeys.Clear();
            foreach (int key in _heldKeys)
                _recordedKeys.Add(key);
            _recordedButton = _heldButtons.Count > 0 ? _heldButtons[0] : GestureButton.None;
        }

        private static int ModifierCount(Modifiers modifiers)
        {
            int count = 0;
            if ((modifiers & Modifiers.Control) != Modifiers.None)
                count++;
            if ((modifiers & Modifiers.Shift) != Modifiers.None)
                count++;
            if ((modifiers & Modifiers.Alt) != Modifiers.None)
                count++;
            return count;
        }
    }
}
