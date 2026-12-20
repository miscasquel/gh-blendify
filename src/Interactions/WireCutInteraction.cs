// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;

namespace Blendify
{
    /// <summary>Wire-cut sweep or click: cut crossed wires in one undo step.</summary>
    internal sealed class WireCutInteraction : WireStrokeInteraction
    {
        public WireCutInteraction(GH_Canvas canvas, GH_CanvasMouseEvent e)
            : base(
                canvas,
                e,
                BlendifySettings.Current.CutStrokeColor,
                235,
                BlendifySettings.Current.CutHighlightColor)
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
