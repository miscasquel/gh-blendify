// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System.Collections.Generic;
using System.Drawing;

namespace Blendify.Tests
{
    internal static class GeometryTests
    {
        public static void Register(List<(string Name, System.Action Run)> tests)
        {
            tests.Add(("polyline straight and vertical", PolylineShape));
            tests.Add(("wire bounds contain curve", BoundsContainCurve));
            tests.Add(("single point hit tolerance", SinglePointHit));
            tests.Add(("stroke crossing and near miss", StrokeHit));
            tests.Add(("tolerance-only contact point", ToleranceOnlyContact));
            tests.Add(("crossing intersection point", CrossingIntersection));
            tests.Add(("nearby intersections deduplicated", DuplicateIntersections));
            tests.Add(("nearest point on sampled wire", NearestPoint));
            tests.Add(("stroke bounds", StrokeBounds));
            tests.Add(("wire intersects bounds", WireBoundsHit));
            tests.Add(("wire bounds near miss", WireBoundsMiss));
            tests.Add(("distance from point to wire", WireDistance));
        }

        private static void PolylineShape()
        {
            var horizontal = WireGeometry.WirePolyline(new PointF(0, 0), new PointF(100, 0), 2);
            Assert.Equal(3, horizontal.Length, "sample count");
            Assert.Near(50, horizontal[1].X, 0.001f, "straight midpoint X");
            Assert.Near(0, horizontal[1].Y, 0.001f, "straight midpoint Y");

            var vertical = WireGeometry.WirePolyline(new PointF(0, 0), new PointF(0, 100), 2);
            Assert.Near(0, vertical[1].X, 0.001f, "vertical midpoint X");
            Assert.Near(50, vertical[1].Y, 0.001f, "vertical midpoint Y");
        }

        private static void BoundsContainCurve()
        {
            var curve = WireGeometry.WirePolyline(new PointF(0, 0), new PointF(100, 140));
            var bounds = WireGeometry.WireBounds(new PointF(0, 0), new PointF(100, 140));
            foreach (var point in curve)
                Assert.True(bounds.Contains(point), $"point {point} outside {bounds}");
        }

        private static void SinglePointHit()
        {
            var source = new PointF(0, 0);
            var target = new PointF(100, 0);
            var hit = new PointF[] { new PointF(50, 3) };
            var miss = new PointF[] { new PointF(50, 5) };
            Assert.True(WireGeometry.WireIntersectsStroke(source, target, hit, 4f), "near point should hit");
            Assert.True(!WireGeometry.WireIntersectsStroke(source, target, miss, 4f), "far point should miss");
        }

        private static void StrokeHit()
        {
            var source = new PointF(50, 0);
            var target = new PointF(50, 100);
            var crossing = new PointF[] { new PointF(0, 50), new PointF(100, 50) };
            Assert.True(WireGeometry.WireIntersectsStroke(source, target, crossing, 2f), "crossing should hit");

            var parallelNear = new PointF[] { new PointF(0, 3), new PointF(100, 3) };
            Assert.True(WireGeometry.WireIntersectsStroke(new PointF(0, 0), new PointF(100, 0), parallelNear, 4f), "near parallel");
            Assert.True(!WireGeometry.WireIntersectsStroke(new PointF(0, 0), new PointF(100, 0), parallelNear, 2f), "far parallel");
        }

        private static void ToleranceOnlyContact()
        {
            var points = new List<PointF>();
            WireGeometry.CollectIntersectionPoints(
                new PointF(0, 0),
                new PointF(100, 0),
                new PointF[] { new PointF(50, 3) },
                4f,
                points);
            Assert.Equal(1, points.Count, "point count");
            Assert.Near(50, points[0].X, 0.001f, "closest X");
            Assert.Near(0, points[0].Y, 0.001f, "closest Y");

            points.Clear();
            WireGeometry.CollectIntersectionPoints(
                new PointF(0, 0),
                new PointF(100, 0),
                new PointF[] { new PointF(50, 3) },
                2f,
                points);
            Assert.Equal(0, points.Count, "outside tolerance");
        }

        private static void CrossingIntersection()
        {
            var points = new List<PointF>();
            WireGeometry.CollectIntersectionPoints(
                new PointF(50, 0),
                new PointF(50, 100),
                new PointF[] { new PointF(0, 50), new PointF(100, 50) },
                2f,
                points);
            Assert.Equal(1, points.Count, "point count");
            Assert.Near(50, points[0].X, 0.001f, "intersection X");
            Assert.Near(50, points[0].Y, 0.001f, "intersection Y");

            points.Clear();
            WireGeometry.CollectIntersectionPoints(
                new PointF(0, 0),
                new PointF(100, 0),
                new PointF[] { new PointF(0, 3), new PointF(100, 3) },
                4f,
                points);
            Assert.Equal(1, points.Count, "tolerance fallback count");
        }

        private static void DuplicateIntersections()
        {
            var points = new List<PointF>();
            var stroke = new PointF[]
            {
                new PointF(50, 10),
                new PointF(50, -10),
                new PointF(51, -10),
                new PointF(51, 10),
            };
            WireGeometry.CollectIntersectionPoints(
                new PointF(0, 0),
                new PointF(100, 0),
                stroke,
                2f,
                points);
            Assert.Equal(1, points.Count, "duplicate count");
        }

        private static void NearestPoint()
        {
            var source = new PointF(0, 0);
            var target = new PointF(96, 0);
            var curve = WireGeometry.WirePolyline(source, target, WireGeometry.IntersectionSampleCount);
            var expected = curve[12];
            var point = WireGeometry.NearestPointOnWire(source, target, new PointF(expected.X, 10));
            Assert.Near(expected.X, point.X, 0.001f, "nearest X");
            Assert.Near(0, point.Y, 0.001f, "nearest Y");
        }

        private static void StrokeBounds()
        {
            var bounds = WireGeometry.BoundsOf(new PointF[] { new PointF(5, -2), new PointF(-3, 8), new PointF(1, 4) });
            Assert.True(bounds == RectangleF.FromLTRB(-3, -2, 5, 8), $"unexpected bounds {bounds}");
        }

        private static void WireBoundsHit()
        {
            var source = new PointF(0, 0);
            var target = new PointF(100, 0);
            Assert.True(
                WireGeometry.WireIntersectsBounds(source, target, RectangleF.FromLTRB(40, -10, 60, 10)),
                "wire through bounds");
            Assert.True(
                WireGeometry.WireIntersectsBounds(source, target, RectangleF.FromLTRB(-5, -5, 5, 5)),
                "endpoint inside bounds");
            Assert.True(
                WireGeometry.WireIntersectsBounds(source, target, RectangleF.FromLTRB(-10, -10, 110, 10)),
                "wire inside bounds");
            // Narrow box between sampled vertices: crossing segment must still register.
            Assert.True(
                WireGeometry.WireIntersectsBounds(source, target, RectangleF.FromLTRB(50.5f, -10, 50.6f, 10)),
                "segment crosses bounds between samples");
        }

        private static void WireBoundsMiss()
        {
            var source = new PointF(0, 0);
            var target = new PointF(100, 0);
            Assert.True(
                !WireGeometry.WireIntersectsBounds(source, target, RectangleF.FromLTRB(40, 5, 60, 15)),
                "box below wire should miss");
            Assert.True(
                !WireGeometry.WireIntersectsBounds(source, target, RectangleF.FromLTRB(110, -10, 130, 10)),
                "box past target should miss");
        }

        private static void WireDistance()
        {
            var source = new PointF(0, 0);
            var target = new PointF(100, 0);
            Assert.Near(10f, WireGeometry.DistanceToWire(source, target, new PointF(50, 10)), 0.001f, "perpendicular");
            Assert.Near(10f, WireGeometry.DistanceToWire(source, target, new PointF(110, 0)), 0.001f, "past endpoint");
        }
    }
}
