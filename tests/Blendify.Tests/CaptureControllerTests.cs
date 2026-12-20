// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;

namespace Blendify.Tests
{
    internal static class CaptureControllerTests
    {
        private const int KeyK = 0x4B;

        public static void Register(List<(string Name, Action Run)> tests)
        {
            tests.Add(("capture controller surface start and loss", SurfaceStartAndLoss));
            tests.Add(("capture controller completes simultaneous chord", CompletesChord));
            tests.Add(("capture controller cancel and keyboard-only chord", CancelAndKeyboardOnly));
        }

        private sealed class FakeSurface : ICaptureSurface
        {
            public bool AllowBegin = true;
            public bool Healthy;
            public bool CaptureActive;

            public bool IsHealthy => Healthy;

            public bool BeginCapture()
            {
                if (!AllowBegin)
                    return false;
                CaptureActive = true;
                Healthy = true;
                return true;
            }

            public void EndCapture()
            {
                CaptureActive = false;
                Healthy = false;
            }
        }

        private static void SurfaceStartAndLoss()
        {
            var surface = new FakeSurface { AllowBegin = false };
            var completed = new List<InputChord>();
            var interrupted = new List<string>();
            var controller = NewController(surface, () => Modifiers.None, completed, interrupted);
            Assert.True(!controller.Start(), "start fails without focus/capture");
            Assert.True(!controller.IsCapturing && !surface.CaptureActive, "failed start leaves capture off");
            Assert.True(controller.KeyDown(KeyK) == false, "input ignored before capture");

            surface.AllowBegin = true;
            Assert.True(controller.Start(), "start succeeds with healthy surface");
            Assert.True(controller.IsCapturing && surface.CaptureActive, "capture active");
            surface.Healthy = false;
            Assert.True(controller.Tick(), "tick sees lost surface");
            Assert.True(!controller.IsCapturing && !surface.CaptureActive, "lost surface ends capture");
            Assert.True(interrupted.Count == 1 && interrupted[0].Length > 0, "interruption reported");
            Assert.True(completed.Count == 0, "no completion on interruption");
        }

        private static void CompletesChord()
        {
            var surface = new FakeSurface();
            var progress = new List<InputChord>();
            var completed = new List<InputChord>();
            var interrupted = new List<string>();
            var modifiers = Modifiers.None;
            var controller = new KeyCaptureController(
                surface,
                () => modifiers,
                progress.Add,
                completed.Add,
                interrupted.Add);

            Assert.True(controller.Start(), "start");
            Assert.True(progress.Count == 1 && !progress[0].IsBound, "initial progress");

            modifiers = Modifiers.Shift;
            Assert.True(controller.MouseDown(GestureButton.Right), "mouse down");
            Assert.True(
                progress[progress.Count - 1] == new InputChord(GestureButton.Right, Modifiers.Shift),
                "progress shows held chord");
            Assert.True(controller.MouseUp(GestureButton.Right), "mouse up");
            Assert.True(completed.Count == 0, "modifier still held prevents completion");
            Assert.True(controller.IsCapturing, "still capturing while modifier held");

            modifiers = Modifiers.None;
            Assert.True(controller.Tick(), "tick after modifier release");
            Assert.True(!controller.IsCapturing && !surface.CaptureActive, "capture complete and ended");
            Assert.True(completed.Count == 1, "chord reported");
            Assert.True(
                completed[0] == new InputChord(GestureButton.Right, Modifiers.Shift),
                "completed chord value");
            Assert.True(interrupted.Count == 0, "no interruption");
        }

        private static void CancelAndKeyboardOnly()
        {
            var surface = new FakeSurface();
            var completed = new List<InputChord>();
            var interrupted = new List<string>();
            var controller = NewController(surface, () => Modifiers.None, completed, interrupted);

            Assert.True(controller.Start(), "start");
            controller.MouseDown(GestureButton.Left);
            Assert.True(controller.Cancel(), "cancel active capture");
            Assert.True(!controller.IsCapturing && !surface.CaptureActive, "cancel releases capture");
            Assert.True(completed.Count == 0 && interrupted.Count == 0, "cancel reports nothing");
            Assert.True(!controller.Cancel(), "cancel when idle is ignored");

            Assert.True(controller.Start(), "restart");
            Assert.True(controller.KeyDown(KeyK), "key down");
            Assert.True(controller.KeyUp(KeyK), "key up completes");
            Assert.True(completed.Count == 1, "keyboard-only chord completed");
            Assert.True(
                completed[0] == InputChord.Create(GestureButton.None, Modifiers.None, new[] { KeyK }),
                "keyboard-only chord value");
            Assert.True(controller.KeyDown(KeyK) == false, "input after completion ignored");
        }

        private static KeyCaptureController NewController(
            ICaptureSurface surface,
            Func<Modifiers> heldModifiers,
            List<InputChord> completed,
            List<string> interrupted)
        {
            return new KeyCaptureController(
                surface,
                heldModifiers,
                _ => { },
                completed.Add,
                interrupted.Add);
        }
    }
}
