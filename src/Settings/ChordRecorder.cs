// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel
using System.Collections.Generic;
namespace Blendify
{
    /// <summary>Records the largest set of inputs held together (latest wins on ties).</summary>
    internal sealed class ChordRecorder
    {
        private readonly HashSet<int> _heldKeys = new HashSet<int>();
        private readonly List<GestureButton> _heldButtons = new List<GestureButton>();
        private readonly HashSet<int> _keys = new HashSet<int>();
        private Modifiers _heldModifiers, _modifiers;
        private GestureButton _button = GestureButton.None;
        private int _weight;
        public bool HasPrimary => _button != GestureButton.None || _keys.Count > 0;
        public bool IsIdle => _heldKeys.Count == 0 && _heldButtons.Count == 0 && _heldModifiers == Modifiers.None;
        public InputChord Recorded => InputChord.Create(_button, _modifiers, _keys);
        public void KeyDown(int virtualKey, Modifiers held)
        {
            _heldModifiers = held & InputChord.ModifierMask;
            if (InputChord.IsValidKey(virtualKey)) _heldKeys.Add(virtualKey);
            Capture();
        }
        public void KeyUp(int virtualKey, Modifiers held)
        {
            _heldModifiers = held & InputChord.ModifierMask;
            if (InputChord.IsValidKey(virtualKey)) _heldKeys.Remove(virtualKey);
            Capture();
        }
        public void MouseDown(GestureButton button, Modifiers held)
        {
            _heldModifiers = held & InputChord.ModifierMask;
            if (button != GestureButton.None && !_heldButtons.Contains(button)) _heldButtons.Add(button);
            Capture();
        }
        public void MouseUp(GestureButton button, Modifiers held)
        {
            _heldModifiers = held & InputChord.ModifierMask;
            _heldButtons.Remove(button);
            Capture();
        }
        public void Sync(Modifiers held)
        {
            _heldModifiers = held & InputChord.ModifierMask;
            Capture();
        }
        private void Capture()
        {
            int weight = ModifierCount(_heldModifiers) + _heldKeys.Count + (_heldButtons.Count > 0 ? 1 : 0);
            if (weight == 0 || weight < _weight) return;
            _weight = weight;
            _modifiers = _heldModifiers;
            _keys.Clear();
            foreach (int key in _heldKeys) _keys.Add(key);
            _button = _heldButtons.Count > 0 ? _heldButtons[0] : GestureButton.None;
        }
        private static int ModifierCount(Modifiers m)
        {
            int count = 0;
            if ((m & Modifiers.Control) != Modifiers.None) count++;
            if ((m & Modifiers.Shift) != Modifiers.None) count++;
            if ((m & Modifiers.Alt) != Modifiers.None) count++;
            return count;
        }
    }
}
