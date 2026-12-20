// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;

namespace Blendify
{
    /// <summary>The focus/capture surface used while recording a binding.</summary>
    internal interface ICaptureSurface
    {
        bool IsHealthy { get; }

        bool BeginCapture();

        void EndCapture();
    }

    /// <summary>
    /// UI-independent state machine for recording a key/mouse chord. The owner forwards
    /// input events and timer ticks; the surface owns focus and mouse capture.
    /// </summary>
    internal sealed class KeyCaptureController
    {
        public const string InterruptedMessage =
            "Input capture was interrupted. Click Change and try again.";

        private readonly ICaptureSurface _surface;
        private readonly Func<Modifiers> _heldModifiers;
        private readonly Action<InputChord> _onProgress;
        private readonly Action<InputChord> _onCompleted;
        private readonly Action<string> _onInterrupted;
        private ChordRecorder _recorder;
        private InputChord _lastProgress = InputChord.Unbound;

        public KeyCaptureController(
            ICaptureSurface surface,
            Func<Modifiers> heldModifiers,
            Action<InputChord> onProgress,
            Action<InputChord> onCompleted,
            Action<string> onInterrupted)
        {
            _surface = surface;
            _heldModifiers = heldModifiers;
            _onProgress = onProgress;
            _onCompleted = onCompleted;
            _onInterrupted = onInterrupted;
        }

        public bool IsCapturing { get; private set; }

        public bool Start()
        {
            if (IsCapturing)
                StopInternal();
            _recorder = new ChordRecorder();
            _lastProgress = InputChord.Unbound;
            if (!_surface.BeginCapture())
            {
                _recorder = null;
                _surface.EndCapture();
                return false;
            }
            IsCapturing = true;
            _onProgress?.Invoke(InputChord.Unbound);
            return true;
        }

        public bool KeyDown(int virtualKey)
        {
            if (!IsCapturing)
                return false;
            _recorder.KeyDown(virtualKey, _heldModifiers());
            AfterInput();
            return true;
        }

        public bool KeyUp(int virtualKey)
        {
            if (!IsCapturing)
                return false;
            _recorder.KeyUp(virtualKey, _heldModifiers());
            AfterInput();
            return true;
        }

        public bool MouseDown(GestureButton button)
        {
            if (!IsCapturing)
                return false;
            _recorder.MouseDown(button, _heldModifiers());
            AfterInput();
            return true;
        }

        public bool MouseUp(GestureButton button)
        {
            if (!IsCapturing)
                return false;
            _recorder.MouseUp(button, _heldModifiers());
            AfterInput();
            return true;
        }

        public bool Tick()
        {
            if (!IsCapturing)
                return false;
            if (InterruptIfUnhealthy(InterruptedMessage))
                return true;
            _recorder.Sync(_heldModifiers());
            AfterInput();
            return true;
        }

        public bool InterruptIfUnhealthy(string reason)
        {
            if (!IsCapturing || _surface.IsHealthy)
                return false;
            StopInternal();
            _onInterrupted?.Invoke(reason);
            return true;
        }

        public bool Cancel()
        {
            if (!IsCapturing)
                return false;
            StopInternal();
            return true;
        }

        private void AfterInput()
        {
            var preview = _recorder.Recorded;
            if (preview != _lastProgress)
            {
                _lastProgress = preview;
                _onProgress?.Invoke(preview);
            }
            if (_recorder.IsIdle && _recorder.HasPrimary)
            {
                var chord = _recorder.Recorded;
                StopInternal();
                _onCompleted?.Invoke(chord);
            }
        }

        private void StopInternal()
        {
            IsCapturing = false;
            _recorder = null;
            _lastProgress = InputChord.Unbound;
            _surface.EndCapture();
        }
    }
}
