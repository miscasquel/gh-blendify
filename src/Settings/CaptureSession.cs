// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Numerics;

namespace Blendify
{
    /// <summary>
    /// Captures surface key/mouse events and records the largest set of inputs held
    /// together (latest wins on ties).
    /// </summary>
    internal sealed class CaptureSession
    {
        private readonly Func<Modifiers> _heldModifiers;
        private readonly HashSet<int> _heldKeys = new HashSet<int>();
        private readonly List<GestureButton> _heldButtons = new List<GestureButton>();
        private readonly HashSet<int> _recordedKeys = new HashSet<int>();
        private Modifiers _modifiers;
        private Modifiers _recordedModifiers;
        private GestureButton _button = GestureButton.None;
        private int _weight;
        private InputChord _preview = InputChord.Unbound;

        public CaptureSession(Func<Modifiers> heldModifiers) => _heldModifiers = heldModifiers;

        public bool IsCapturing { get; private set; }

        public bool IsComplete => IsCapturing && IsIdle && HasPrimary;

        private bool IsIdle => _heldKeys.Count == 0 && _heldButtons.Count == 0
            && _modifiers == Modifiers.None;

        private bool HasPrimary => _button != GestureButton.None || _recordedKeys.Count > 0;

        public void Begin()
        {
            _modifiers = Modifiers.None;
            _heldKeys.Clear();
            _heldButtons.Clear();
            _recordedKeys.Clear();
            _recordedModifiers = Modifiers.None;
            _button = GestureButton.None;
            _weight = 0;
            _preview = InputChord.Unbound;
            IsCapturing = true;
        }

        public bool KeyDown(int key) => Forward(() => { UpdateModifiers(); if (InputChord.IsValidKey(key)) _heldKeys.Add(key); Capture(); });
        public bool KeyUp(int key) => Forward(() => { UpdateModifiers(); if (InputChord.IsValidKey(key)) _heldKeys.Remove(key); Capture(); });
        public bool MouseDown(GestureButton b) => Forward(() => { UpdateModifiers(); if (b != GestureButton.None && !_heldButtons.Contains(b)) _heldButtons.Add(b); Capture(); });
        public bool MouseUp(GestureButton b) => Forward(() => { UpdateModifiers(); _heldButtons.Remove(b); Capture(); });
        public bool Tick() => Forward(() => { UpdateModifiers(); Capture(); });

        public bool TryPreview(out InputChord preview)
        {
            preview = InputChord.Create(_button, _recordedModifiers, _recordedKeys);
            if (preview == _preview) return false;
            _preview = preview;
            return true;
        }

        public InputChord Finish()
        {
            var chord = InputChord.Create(_button, _recordedModifiers, _recordedKeys);
            IsCapturing = false;
            return chord;
        }

        public void Cancel() => IsCapturing = false;

        public bool Interrupted(bool surfaceHealthy)
        {
            if (!IsCapturing || surfaceHealthy) return false;
            IsCapturing = false;
            return true;
        }

        private bool Forward(Action action)
        {
            if (!IsCapturing) return false;
            action();
            return true;
        }

        private void UpdateModifiers()
        {
            _modifiers = _heldModifiers() & InputChord.ModifierMask;
        }

        private void Capture()
        {
            int weight = ModifierCount(_modifiers) + _heldKeys.Count + (_heldButtons.Count > 0 ? 1 : 0);
            if (weight == 0 || weight < _weight) return;
            _weight = weight;
            _recordedModifiers = _modifiers;
            _recordedKeys.Clear();
            foreach (int key in _heldKeys) _recordedKeys.Add(key);
            _button = _heldButtons.Count > 0 ? _heldButtons[0] : GestureButton.None;
        }

        private static int ModifierCount(Modifiers m) => BitOperations.PopCount((uint)m);
    }
}
