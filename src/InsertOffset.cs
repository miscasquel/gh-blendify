// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Drawing;

namespace Blendify
{
    /// <summary>
    /// Pure calculation for pushing the canvas aside when a node is inserted onto a
    /// wire that has too little room. Mirrors Grasshopper's Alt+LMB canvas split:
    /// everything whose pivot lies right of the split point moves by the same amount.
    /// </summary>
    internal static class InsertOffset
    {
        public const float SplitThreshold = 1.3f;

        /// <summary>
        /// Plans a canvas split for an insertion. Returns true and a shift equal to the
        /// inserted node's width when the wire is shorter than 1.3 times that width.
        /// </summary>
        public static bool TryPlanShift(float wireSpanX, RectangleF insertedBounds, out float shift)
        {
            shift = 0f;
            if (insertedBounds.Width <= 0f
                || Math.Abs(wireSpanX) >= SplitThreshold * insertedBounds.Width)
                return false;

            shift = insertedBounds.Width;
            return true;
        }

        /// <summary>
        /// Pivot offset that centres the inserted node's bounding box on the midpoint
        /// between the two wire grips.
        /// </summary>
        public static PointF CentreShift(RectangleF insertedBounds, PointF sourceGrip, PointF targetGrip)
        {
            float boundsCentreX = insertedBounds.Left + insertedBounds.Width * 0.5f;
            float boundsCentreY = insertedBounds.Top + insertedBounds.Height * 0.5f;
            float midX = (sourceGrip.X + targetGrip.X) * 0.5f;
            float midY = (sourceGrip.Y + targetGrip.Y) * 0.5f;
            return new PointF(midX - boundsCentreX, midY - boundsCentreY);
        }
    }
}
