// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System.Drawing;
using System.Windows.Forms;
using Grasshopper.GUI.Canvas;

namespace Blendify
{
    /// <summary>
    /// Backstop for the MMB intercept: no canvas menu while a claimed MMB chord is held,
    /// in case the message filter is bypassed by a host with a different message loop.
    /// Unclaimed MMB chords keep Grasshopper's radial menu.
    /// </summary>
    internal sealed class MmbCanvasValidator : GH_CanvasValidator
    {
        public override bool CanShowCanvasMenu(PointF pt)
        {
            // Leave canvases without a document or with modifiers disabled to Grasshopper.
            if (Document == null || Canvas == null || !Canvas.ModifiersEnabled)
                return base.CanShowCanvasMenu(pt);

            if ((Control.MouseButtons & MouseButtons.Middle) != MouseButtons.None
                && BlendifySettings.Current.TryMatchChord(
                    GestureButton.Middle,
                    InputMapping.ToModifiers(Control.ModifierKeys),
                    InputMapping.IsKeyDown,
                    out _))
                return false;
            return base.CanShowCanvasMenu(pt);
        }
    }
}
