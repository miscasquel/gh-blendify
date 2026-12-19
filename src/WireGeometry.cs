// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Drawing;

namespace Blendify
{
    /// <summary>
    /// Pure wire-curve geometry. The wire curve mirrors GH_Painter.ConnectionPathBezier
    /// (horizontal handles of length max(0.5 * |dx|, 0.75 * |dy|)), so hit tests and
    /// previews match what Grasshopper renders.
    /// </summary>
    internal static class WireGeometry
    {
        public const int HitSampleCount = 14;
        public const int DrawSampleCount = 24;
        public const int IntersectionSampleCount = 48;

        private const float DuplicateDistanceSq = 4f; // 2 canvas units, avoiding joint duplicates

        public static float WireOffset(PointF source, PointF target)
        {
            float dy = 0.75f * Math.Abs(target.Y - source.Y);
            float dx = 0.5f * Math.Abs(target.X - source.X);
            return Math.Max(dx, dy);
        }

        public static PointF[] WirePolyline(PointF source, PointF target, int samples = DrawSampleCount)
        {
            float offset = WireOffset(source, target);
            var control1 = new PointF(source.X + offset, source.Y);
            var control2 = new PointF(target.X - offset, target.Y);

            var points = new PointF[samples + 1];
            for (int i = 0; i <= samples; i++)
            {
                float t = i / (float)samples;
                float u = 1f - t;
                float uu = u * u;
                float tt = t * t;
                points[i] = new PointF(
                    uu * u * source.X + 3f * uu * t * control1.X + 3f * u * tt * control2.X + tt * t * target.X,
                    uu * u * source.Y + 3f * uu * t * control1.Y + 3f * u * tt * control2.Y + tt * t * target.Y);
            }
            return points;
        }

        public static RectangleF WireBounds(PointF source, PointF target)
        {
            float offset = WireOffset(source, target);
            return RectangleF.FromLTRB(
                Math.Min(source.X, target.X) - offset,
                Math.Min(source.Y, target.Y) - offset,
                Math.Max(source.X, target.X) + offset,
                Math.Max(source.Y, target.Y) + offset);
        }

        public static PointF NearestPointOnWire(PointF source, PointF target, PointF point)
        {
            var curve = WirePolyline(source, target, IntersectionSampleCount);
            var best = curve[0];
            float bestDistance = float.MaxValue;
            foreach (var candidate in curve)
            {
                float dx = candidate.X - point.X;
                float dy = candidate.Y - point.Y;
                float distance = dx * dx + dy * dy;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }
            return best;
        }

        public static bool WireIntersectsStroke(
            PointF source,
            PointF target,
            IReadOnlyList<PointF> stroke,
            float tolerance)
        {
            var curve = WirePolyline(source, target, HitSampleCount);

            if (stroke.Count == 1)
            {
                var point = stroke[0];
                for (int i = 0; i < curve.Length - 1; i++)
                {
                    if (DistancePointSegment(point, curve[i], curve[i + 1]) <= tolerance)
                        return true;
                }
                return false;
            }

            for (int s = 0; s + 1 < stroke.Count; s++)
            {
                var a = stroke[s];
                var b = stroke[s + 1];
                for (int i = 0; i < curve.Length - 1; i++)
                {
                    var c = curve[i];
                    var d = curve[i + 1];
                    if (SegmentsIntersect(a, b, c, d)
                        || DistancePointSegment(c, a, b) <= tolerance
                        || DistancePointSegment(d, a, b) <= tolerance
                        || DistancePointSegment(a, c, d) <= tolerance
                        || DistancePointSegment(b, c, d) <= tolerance)
                        return true;
                }
            }
            return false;
        }

        public static void CollectIntersectionPoints(
            PointF source,
            PointF target,
            IReadOnlyList<PointF> stroke,
            float tolerance,
            List<PointF> points)
        {
            var curve = WirePolyline(source, target, IntersectionSampleCount);

            if (stroke.Count == 1)
            {
                AddClosestPoint(points, stroke[0], curve, tolerance);
                return;
            }

            var wirePoints = new List<PointF>();
            for (int s = 0; s + 1 < stroke.Count; s++)
            {
                var a = stroke[s];
                var b = stroke[s + 1];
                for (int i = 0; i + 1 < curve.Length; i++)
                {
                    if (TrySegmentIntersection(a, b, curve[i], curve[i + 1], out var point))
                        AddUnique(wirePoints, point);
                }
            }

            // A tolerance-only hit has no mathematical intersection; use its nearest
            // touch point as a single contribution instead.
            if (wirePoints.Count == 0)
                AddClosestPoint(wirePoints, stroke, curve, tolerance);

            foreach (var point in wirePoints)
                AddUnique(points, point);
        }

        private static void AddClosestPoint(
            List<PointF> points,
            PointF point,
            PointF[] curve,
            float tolerance)
        {
            var best = curve[0];
            float bestDistance = float.MaxValue;
            for (int i = 0; i + 1 < curve.Length; i++)
            {
                var candidate = ClosestPointOnSegment(point, curve[i], curve[i + 1]);
                float distance = Distance(point, candidate);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }

            if (bestDistance <= tolerance)
                AddUnique(points, best);
        }

        private static void AddClosestPoint(
            List<PointF> points,
            IReadOnlyList<PointF> stroke,
            PointF[] curve,
            float tolerance)
        {
            var best = curve[0];
            float bestDistance = float.MaxValue;
            for (int s = 0; s + 1 < stroke.Count; s++)
            {
                var a = stroke[s];
                var b = stroke[s + 1];
                for (int i = 0; i + 1 < curve.Length; i++)
                {
                    var candidate = ClosestPointOnWire(a, b, curve[i], curve[i + 1]);
                    float distance = DistancePointSegment(candidate, a, b);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = candidate;
                    }
                }
            }

            if (bestDistance <= tolerance)
                AddUnique(points, best);
        }

        private static PointF ClosestPointOnWire(PointF a, PointF b, PointF c, PointF d)
        {
            var best = c;
            float bestDistance = DistancePointSegment(c, a, b);

            float distance = DistancePointSegment(d, a, b);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = d;
            }

            var candidate = ClosestPointOnSegment(a, c, d);
            distance = DistancePointSegment(candidate, a, b);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
            }

            candidate = ClosestPointOnSegment(b, c, d);
            distance = DistancePointSegment(candidate, a, b);
            if (distance < bestDistance)
                best = candidate;

            return best;
        }

        private static void AddUnique(List<PointF> points, PointF point)
        {
            foreach (var existing in points)
            {
                float dx = existing.X - point.X;
                float dy = existing.Y - point.Y;
                if (dx * dx + dy * dy <= DuplicateDistanceSq)
                    return;
            }
            points.Add(point);
        }

        private static float Cross(PointF o, PointF a, PointF b)
        {
            return (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        }

        private static bool SegmentsIntersect(PointF a, PointF b, PointF c, PointF d)
        {
            float d1 = Cross(c, d, a);
            float d2 = Cross(c, d, b);
            float d3 = Cross(a, b, c);
            float d4 = Cross(a, b, d);
            return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0))
                && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
        }

        private static bool TrySegmentIntersection(PointF a, PointF b, PointF c, PointF d, out PointF point)
        {
            float rx = b.X - a.X;
            float ry = b.Y - a.Y;
            float sx = d.X - c.X;
            float sy = d.Y - c.Y;
            float denominator = rx * sy - ry * sx;
            if (Math.Abs(denominator) < 0.0001f)
            {
                point = PointF.Empty;
                return false;
            }

            float qx = c.X - a.X;
            float qy = c.Y - a.Y;
            float t = (qx * sy - qy * sx) / denominator;
            float u = (qx * ry - qy * rx) / denominator;
            if (t < 0f || t > 1f || u < 0f || u > 1f)
            {
                point = PointF.Empty;
                return false;
            }

            point = new PointF(a.X + t * rx, a.Y + t * ry);
            return true;
        }

        private static PointF ClosestPointOnSegment(PointF p, PointF a, PointF b)
        {
            float dx = b.X - a.X;
            float dy = b.Y - a.Y;
            float lengthSq = dx * dx + dy * dy;
            if (lengthSq < 0.0001f)
                return a;

            float t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lengthSq;
            if (t < 0f) t = 0f;
            else if (t > 1f) t = 1f;
            return new PointF(a.X + t * dx, a.Y + t * dy);
        }

        private static float DistancePointSegment(PointF p, PointF a, PointF b)
            => Distance(p, ClosestPointOnSegment(p, a, b));

        private static float Distance(PointF a, PointF b)
        {
            float dx = a.X - b.X;
            float dy = a.Y - b.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        public static RectangleF BoundsOf(IReadOnlyList<PointF> points)
        {
            float minX = points[0].X, minY = points[0].Y;
            float maxX = minX, maxY = minY;
            for (int i = 1; i < points.Count; i++)
            {
                var p = points[i];
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
            }
            return RectangleF.FromLTRB(minX, minY, maxX, maxY);
        }
    }
}
