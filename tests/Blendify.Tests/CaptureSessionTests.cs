// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;

namespace Blendify.Tests
{
    internal static class CaptureSessionTests
    {
        private const int KeyJ = 0x4A;
        private const int KeyK = 0x4B;

        public static void Register(List<(string Name, Action Run)> tests)
        {
            tests.Add(("capture session forwards surface events", Forwarding));
            tests.Add(("capture session cancel and completion", CancelAndComplete));
        }

        private static void Forwarding()
        {
            Modifiers held = Modifiers.None;
            var session = new CaptureSession(() => held);
            Assert.True(!session.KeyDown(KeyK), "events ignored before begin");
            session.Begin();
            Assert.True(session.KeyDown(KeyK), "key down forwarded");
            Assert.True(session.KeyUp(KeyK), "key up forwarded");
            Assert.True(session.TryPreview(out var preview) && preview.KeyCodes == KeyK.ToString(), "preview forwarded");

            session.Begin();
            held = Modifiers.Shift;
            Assert.True(session.MouseDown(GestureButton.Right), "mouse down forwarded");
            Assert.True(session.TryPreview(out preview)
                && preview == new InputChord(GestureButton.Right, Modifiers.Shift), "modifier plus button preview");
            Assert.True(session.MouseUp(GestureButton.Right), "mouse up forwarded");
            Assert.True(!session.IsComplete, "modifier held prevents completion");
            held = Modifiers.None;
            Assert.True(session.Tick(), "tick forwarded");
            Assert.True(session.IsComplete, "release completes session");
        }

        private static void CancelAndComplete()
        {
            Modifiers held = Modifiers.None;
            var session = new CaptureSession(() => held);
            session.Begin();
            session.KeyDown(KeyJ);
            session.KeyDown(KeyK);
            Assert.True(session.TryPreview(out _), "multi-key preview");
            session.Cancel();
            Assert.True(!session.KeyDown(KeyK), "cancel stops forwarding");
            Assert.True(!session.IsComplete, "cancelled session not complete");

            session.Begin();
            Assert.True(session.MouseDown(GestureButton.Left), "new session starts");
            var chord = session.Finish();
            Assert.True(chord == new InputChord(GestureButton.Left, Modifiers.None), "finish returns chord");
            Assert.True(!session.KeyDown(KeyK), "finished session ignores events");
        }
    }
}
