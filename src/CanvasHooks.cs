// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Grasshopper.GUI.Canvas;

namespace Blendify
{
    internal static class CanvasHooks
    {
        private static readonly ConditionalWeakTable<GH_Canvas, CanvasState> States =
            new ConditionalWeakTable<GH_Canvas, CanvasState>();
        private static readonly List<WeakReference<GH_Canvas>> Canvases =
            new List<WeakReference<GH_Canvas>>();

        public static void Attach(GH_Canvas canvas)
        {
            if (canvas == null)
                return;

            // Load or validate the search index; a valid saved index loads on the worker,
            // while a missing or changed index is rebuilt synchronously here.
            if (!SearchEngine.Initialize(canvas))
            {
                void Retry(GH_Canvas sender)
                {
                    if (!SearchEngine.Initialize(sender))
                        return;
                    canvas.CanvasPostPaintObjects -= Retry;
                }
                canvas.CanvasPostPaintObjects += Retry;
            }

            // Install on the UI thread so the filter catches MMB before GH opens its radial menu.
            MmbInputFilter.Install();
            CutCommandHook.Install();
            if (States.TryGetValue(canvas, out _))
                return;

            Canvases.Add(new WeakReference<GH_Canvas>(canvas));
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

        public static CanvasState GetState(GH_Canvas canvas)
        {
            if (canvas == null)
                return null;
            if (States.TryGetValue(canvas, out var state))
                return state;
            Attach(canvas);
            return States.TryGetValue(canvas, out state) ? state : null;
        }

        public static void InvalidateAll()
        {
            for (int i = Canvases.Count - 1; i >= 0; i--)
            {
                if (!Canvases[i].TryGetTarget(out var canvas) || canvas.IsDisposed)
                {
                    Canvases.RemoveAt(i);
                    continue;
                }
                canvas.Invalidate();
            }
        }
    }
}
