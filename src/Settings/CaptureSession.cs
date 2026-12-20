// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;

namespace Blendify
{
    /// <summary>Pure capture event state: forwards surface input events to the recorder.</summary>
    internal sealed class CaptureSession
    {
        private readonly Func<Modifiers> _heldModifiers;
        private ChordRecorder _recorder = new ChordRecorder();
        private InputChord _preview = InputChord.Unbound;

        public CaptureSession(Func<Modifiers> heldModifiers) => _heldModifiers = heldModifiers;
        public bool IsCapturing { get; private set; }
        public bool IsComplete => IsCapturing && _recorder.IsIdle && _recorder.HasPrimary;

        public void Begin()
        {
            _recorder = new ChordRecorder();
            _preview = InputChord.Unbound;
            IsCapturing = true;
        }

        public bool KeyDown(int virtualKey) => Forward(() => _recorder.KeyDown(virtualKey, _heldModifiers()));
        public bool KeyUp(int virtualKey) => Forward(() => _recorder.KeyUp(virtualKey, _heldModifiers()));
        public bool MouseDown(GestureButton button) => Forward(() => _recorder.MouseDown(button, _heldModifiers()));
        public bool MouseUp(GestureButton button) => Forward(() => _recorder.MouseUp(button, _heldModifiers()));
        public bool Tick() => Forward(() => _recorder.Sync(_heldModifiers()));

        public bool TryPreview(out InputChord preview)
        {
            preview = _recorder.Recorded;
            if (preview == _preview) return false;
            _preview = preview;
            return true;
        }

        public InputChord Finish()
        {
            var chord = _recorder.Recorded;
            IsCapturing = false;
            return chord;
        }

        public void Cancel() => IsCapturing = false;

        private bool Forward(Action action)
        {
            if (!IsCapturing) return false;
            action();
            return true;
        }
    }
}
