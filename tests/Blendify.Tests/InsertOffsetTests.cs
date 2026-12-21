// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System.Collections.Generic;
using System.Drawing;

namespace Blendify.Tests
{
    internal static class InsertOffsetTests
    {
        public static void Register(List<(string Name, System.Action Run)> tests)
        {
            tests.Add(("insert offset long wire stays put", LongWireStaysPut));
            tests.Add(("insert offset just under threshold splits", JustUnderThresholdSplits));
            tests.Add(("insert offset shifts by node width", ShiftsByWidth));
            tests.Add(("insert offset at threshold stays put", AtThresholdStaysPut));
            tests.Add(("insert offset zero width stays put", ZeroWidthStaysPut));
            tests.Add(("insert offset centres node on wire midpoint", CentresOnWireMidpoint));
            tests.Add(("insert offset centre uses bounds centre", CentreUsesBoundsCentre));
        }

        private static void LongWireStaysPut()
        {
            bool moved = InsertOffset.TryPlanShift(
                200f, new RectangleF(0, 0, 100, 40), out float shift);
            Assert.True(!moved, "200 is not shorter than 1.3 x 100");
            Assert.Near(0f, shift, 0.001f, "shift");
        }

        private static void JustUnderThresholdSplits()
        {
            bool moved = InsertOffset.TryPlanShift(
                129f, new RectangleF(0, 0, 100, 40), out float shift);
            Assert.True(moved, "129 is shorter than 1.3 x 100");
            Assert.Near(100f, shift, 0.001f, "shift equals node width");
        }

        private static void ShiftsByWidth()
        {
            bool moved = InsertOffset.TryPlanShift(
                100f, new RectangleF(40, 0, 100, 40), out float shift);
            Assert.True(moved, "expected split");
            Assert.Near(100f, shift, 0.001f, "shift equals node width");
        }

        private static void AtThresholdStaysPut()
        {
            bool moved = InsertOffset.TryPlanShift(
                130f, new RectangleF(0, 0, 100, 40), out float shift);
            Assert.True(!moved, "must be strictly shorter than 1.3 times the width");
            Assert.Near(0f, shift, 0.001f, "shift");
        }

        private static void ZeroWidthStaysPut()
        {
            bool moved = InsertOffset.TryPlanShift(
                0f, new RectangleF(0, 0, 0, 40), out float shift);
            Assert.True(!moved, "zero-width node cannot shift");
            Assert.Near(0f, shift, 0.001f, "shift");
        }

        private static void CentresOnWireMidpoint()
        {
            var delta = InsertOffset.CentreShift(
                new RectangleF(40, 0, 100, 40),
                new PointF(0, 10),
                new PointF(200, 30));
            Assert.Near(10f, delta.X, 0.001f, "X pivot delta");
            Assert.Near(0f, delta.Y, 0.001f, "Y pivot delta");
        }

        private static void CentreUsesBoundsCentre()
        {
            var delta = InsertOffset.CentreShift(
                new RectangleF(20, 10, 80, 60),
                new PointF(50, 40),
                new PointF(150, 100));
            // Bounds centre (60, 40), grip midpoint (100, 70).
            Assert.Near(40f, delta.X, 0.001f, "X pivot delta");
            Assert.Near(30f, delta.Y, 0.001f, "Y pivot delta");
        }
    }
}
