// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System.Drawing;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;

namespace Blendify
{
    /// <summary>
    /// Shift+RMB relay gesture: sweep across wires to preview and then insert one Relay
    /// per distinct source output, placed at the midpoint of its intersections (one undo
    /// step). A click with no drag does nothing.
    /// </summary>
    internal sealed class RelayInteraction : WireStrokeInteraction
    {
        private const float StrokeTolerance = 4f; // canvas units for sweep hits
        private const float DragThreshold = 8f;   // below this the gesture counts as a click

        private static readonly Pen TrailPen = new Pen(Color.FromArgb(230, 90, 200, 255), 1.6f);

        public RelayInteraction(GH_Canvas canvas, GH_CanvasMouseEvent e)
            : base(canvas, e, TrailPen)
        {
        }

        protected override float AppendStep => 1f;
        protected override bool ShouldDrawTrail => Stroke.Count > 1 && Travel() > DragThreshold;

        protected override void RefreshHits()
        {
            if (Travel() <= DragThreshold)
            {
                Hits.Clear();
                return;
            }
            Hits = GhOps.FindWiresAlong(Document, Stroke, StrokeTolerance);
        }

        protected override void PrepareRelease(GH_CanvasMouseEvent e)
        {
            Append(e.CanvasLocation);
            RefreshHits();
        }

        protected override void Commit()
            => GhOps.MergeWires(Document, Hits, Stroke, StrokeTolerance);
    }
}
