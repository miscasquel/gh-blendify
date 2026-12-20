// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System.Drawing;
using System.Windows.Forms;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using Grasshopper.GUI.Canvas.Interaction;

namespace Blendify
{
    /// <summary>Blender-style drag pan bound to the configured mouse chord.</summary>
    internal sealed class PanInteraction : GH_AbstractInteraction, IGestureInteraction
    {
        private readonly Point _start;
        private readonly Point _origin;
        private readonly MouseButtons _button;

        public PanInteraction(GH_Canvas canvas, GH_CanvasMouseEvent e)
            : base(canvas, e, false)
        {
            _start = e.ControlLocation;
            _origin = canvas.Viewport.Target;
            _button = e.Button;
        }

        public override GH_ObjectResponse RespondToMouseMove(GH_Canvas sender, GH_CanvasMouseEvent e)
        {
            if (e.Button != _button)
                return GH_ObjectResponse.Release;
            var viewport = sender.Viewport;
            viewport.Tx = _origin.X + (e.ControlX - _start.X);
            viewport.Ty = _origin.Y + (e.ControlY - _start.Y);
            sender.Refresh();
            sender.OnViewportChanged();
            return GH_ObjectResponse.Handled;
        }

        public override GH_ObjectResponse RespondToMouseUp(GH_Canvas sender, GH_CanvasMouseEvent e)
            => GH_ObjectResponse.Release;
    }
}
