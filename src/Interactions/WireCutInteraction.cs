// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System.Drawing;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;

namespace Blendify
{
    /// <summary>
    /// Ctrl+RMB wire cutting: every wire the stroke crosses is removed in a single undo
    /// step. A plain click also cuts the wire under the cursor.
    /// </summary>
    internal sealed class WireCutInteraction : WireStrokeInteraction
    {
        private static readonly Pen StrokePen = new Pen(Color.FromArgb(235, 255, 70, 70), 1.6f);

        public WireCutInteraction(GH_Canvas canvas, GH_CanvasMouseEvent e)
            : base(canvas, e, StrokePen)
        {
            RefreshHits();
        }

        protected override float AppendStep => 1.5f;
        protected override bool ShouldDrawTrail => Stroke.Count > 1;

        protected override void RefreshHits()
            => Hits = GhOps.FindWiresAlong(Document, Stroke);

        protected override void Commit()
            => GhOps.CutWires(Document, Hits);
    }
}
