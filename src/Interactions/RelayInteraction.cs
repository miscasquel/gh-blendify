// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;

namespace Blendify
{
    /// <summary>Relay sweep: insert one Relay per distinct source at its intersection midpoint.</summary>
    internal sealed class RelayInteraction : WireStrokeInteraction
    {
        private const float StrokeTolerance = 4f; // canvas units for sweep hits
        private const float DragThreshold = 8f;   // below this the gesture counts as a click

        public RelayInteraction(GH_Canvas canvas, GH_CanvasMouseEvent e)
            : base(
                canvas,
                e,
                BlendifySettings.Current.RelayStrokeColor,
                230,
                BlendifySettings.Current.RelayHighlightColor)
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
