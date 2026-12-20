// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using Grasshopper.GUI.Canvas.Interaction;
using Grasshopper.Kernel;

namespace Blendify
{
    /// <summary>Shared stroke sampling, live wire highlighting and overlay painting.</summary>
    internal abstract class WireStrokeInteraction : GH_AbstractInteraction, IGestureInteraction
    {
        protected readonly GH_Document Document;
        protected readonly List<PointF> Stroke = new List<PointF>();
        protected List<WireInfo> Hits = new List<WireInfo>();
        private readonly GH_Canvas _canvas;
        private readonly MouseButtons _button;
        private readonly Pen _trailPen;
        private readonly Pen _highlightPen;

        protected WireStrokeInteraction(
            GH_Canvas canvas,
            GH_CanvasMouseEvent e,
            Color trailColor,
            int trailAlpha,
            Color highlightColor)
            : base(canvas, e, false)
        {
            _canvas = canvas;
            _button = e.Button;
            _trailPen = new Pen(Color.FromArgb(trailAlpha, trailColor.R, trailColor.G, trailColor.B), 1.6f);
            _highlightPen = GhOps.CreateWireHighlightPen(highlightColor);
            Document = canvas.Document;
            Stroke.Add(e.CanvasLocation);
            _canvas.CanvasPostPaintObjects += DrawOverlay;
        }

        protected abstract float AppendStep { get; }
        protected abstract bool ShouldDrawTrail { get; }
        protected abstract void RefreshHits();
        protected abstract void Commit();
        protected virtual void PrepareRelease(GH_CanvasMouseEvent e) => RefreshHits();

        protected void Append(PointF point)
        {
            var last = Stroke[Stroke.Count - 1];
            if (Math.Abs(point.X - last.X) + Math.Abs(point.Y - last.Y) > AppendStep)
                Stroke.Add(point);
        }

        protected float Travel()
        {
            float travel = 0f;
            for (int i = 1; i < Stroke.Count; i++)
                travel += Math.Abs(Stroke[i].X - Stroke[i - 1].X) + Math.Abs(Stroke[i].Y - Stroke[i - 1].Y);
            return travel;
        }

        public override GH_ObjectResponse RespondToMouseMove(GH_Canvas sender, GH_CanvasMouseEvent e)
        {
            if (e.Button != _button)
                return GH_ObjectResponse.Release;
            Append(e.CanvasLocation);
            RefreshHits();
            sender.Invalidate();
            return GH_ObjectResponse.Handled;
        }

        public override GH_ObjectResponse RespondToMouseUp(GH_Canvas sender, GH_CanvasMouseEvent e)
        {
            PrepareRelease(e);
            if (Hits.Count > 0)
            {
                Commit();
                Hits.Clear();
            }
            sender.Invalidate();
            return GH_ObjectResponse.Release;
        }

        public override void Destroy()
        {
            _canvas.CanvasPostPaintObjects -= DrawOverlay;
            _trailPen.Dispose();
            _highlightPen.Dispose();
            base.Destroy();
        }

        private void DrawOverlay(GH_Canvas sender)
        {
            var graphics = sender.Graphics;
            if (graphics == null)
                return;
            GhOps.DrawWires(graphics, Hits, _highlightPen);
            if (ShouldDrawTrail)
                graphics.DrawLines(_trailPen, Stroke.ToArray());
        }
    }
}
