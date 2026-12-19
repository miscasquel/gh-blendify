// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System.Runtime.CompilerServices;
using Grasshopper.GUI.Canvas;

namespace Blendify
{
    internal static class CanvasHooks
    {
        private static readonly ConditionalWeakTable<GH_Canvas, CanvasState> States =
            new ConditionalWeakTable<GH_Canvas, CanvasState>();

        public static void Attach(GH_Canvas canvas)
        {
            if (canvas == null)
                return;

            // Install on the UI thread so the filter catches MMB before GH opens its radial menu.
            MmbInputFilter.Install();
            if (States.TryGetValue(canvas, out _))
                return;

            ProfilerOverlay.Install();
            var state = new CanvasState(canvas);
            States.Add(canvas, state);

            // Paint-event subscriptions keep the overlay alive; the validator is the filter backstop.
            _ = new ProfilerOverlay(canvas);
            canvas.AddValidator(new MmbCanvasValidator());

            // GH subscribes its handlers in the GH_Canvas constructor, so ours run afterwards
            // and see whatever the default behaviour already prepared.
            canvas.MouseDown += state.OnMouseDown;
            canvas.MouseMove += state.OnMouseMove;
            canvas.MouseUp += state.OnMouseUp;
            canvas.KeyDown += state.OnKeyDown;
            canvas.Document_ObjectsAdded += state.OnDocumentObjectsAdded;
        }
    }
}
