// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Grasshopper.Kernel.Types;
using Grasshopper.Kernel.Undo;
using Grasshopper.Kernel.Undo.Actions;

namespace Blendify
{
    /// <summary>A single wire in the document.</summary>
    internal readonly struct WireInfo
    {
        public WireInfo(IGH_Param source, IGH_Param target)
        {
            Source = source;
            Target = target;
        }

        public readonly IGH_Param Source;
        public readonly IGH_Param Target;
    }

    /// <summary>A prepared insertion of a document object into an existing wire.</summary>
    internal readonly struct WireInsertion
    {
        public WireInsertion(IGH_Param wireSource, IGH_Param wireTarget, IGH_Param input, IGH_Param output)
        {
            WireSource = wireSource;
            WireTarget = wireTarget;
            Input = input;
            Output = output;
        }

        public readonly IGH_Param WireSource;
        public readonly IGH_Param WireTarget;

        /// <summary>Free input on the inserted object, or null when it has none.</summary>
        public readonly IGH_Param Input;

        /// <summary>Free output on the inserted object that feeds the wire target.</summary>
        public readonly IGH_Param Output;
    }

    /// <summary>
    /// Document wire queries and mutations. Mutations mirror Grasshopper's own wire
    /// operations, including undo records.
    /// </summary>
    internal static class GhOps
    {
        public static readonly Pen WireHighlightPen = new Pen(Color.FromArgb(255, 255, 200, 40), 3.5f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
        };

        /// <summary>Draws the given wires with a shared highlight pen.</summary>
        public static void DrawWires(Graphics graphics, IReadOnlyList<WireInfo> wires, Pen pen)
        {
            if (graphics == null)
                return;

            foreach (var wire in wires)
            {
                var sourceAttributes = wire.Source?.Attributes;
                var targetAttributes = wire.Target?.Attributes;
                if (sourceAttributes == null || targetAttributes == null)
                    continue;

                graphics.DrawLines(pen, WireGeometry.WirePolyline(sourceAttributes.OutputGrip, targetAttributes.InputGrip));
            }
        }

        public static IEnumerable<WireInfo> EnumerateWires(GH_Document document)
        {
            foreach (var obj in document.Objects)
            {
                switch (obj)
                {
                    case IGH_Component component:
                        foreach (var input in component.Params.Input)
                            foreach (var source in input.Sources)
                                yield return new WireInfo(source, input);
                        break;

                    case IGH_Param param:
                        foreach (var source in param.Sources)
                            yield return new WireInfo(source, param);
                        break;
                }
            }
        }

        /// <summary>All wires crossed by the given stroke (canvas coordinates).</summary>
        public static List<WireInfo> FindWiresAlong(GH_Document document, IReadOnlyList<PointF> stroke, float tolerance = 2f)
        {
            var result = new List<WireInfo>();
            if (stroke.Count == 0)
                return result;

            var strokeBounds = WireGeometry.BoundsOf(stroke);
            strokeBounds.Inflate(tolerance + 1f, tolerance + 1f);

            foreach (var wire in EnumerateWires(document))
            {
                var sourceAttributes = wire.Source.Attributes;
                var targetAttributes = wire.Target.Attributes;
                if (sourceAttributes == null || targetAttributes == null)
                    continue;

                var gripA = sourceAttributes.OutputGrip;
                var gripB = targetAttributes.InputGrip;

                // The curve is contained in the hull of its four control points.
                if (!strokeBounds.IntersectsWith(WireGeometry.WireBounds(gripA, gripB)))
                    continue;

                if (WireGeometry.WireIntersectsStroke(gripA, gripB, stroke, tolerance))
                    result.Add(wire);
            }
            return result;
        }

        /// <summary>
        /// Inserts one relay per distinct source among the given wires. Each relay is placed
        /// at the midpoint of all stroke/wire intersections for that source, and every swept
        /// link is rerouted so its target reads from its source's relay. All changes share one
        /// undo step.
        /// </summary>
        public static List<GH_Relay> MergeWires(
            GH_Document document,
            List<WireInfo> wires,
            IReadOnlyList<PointF> stroke,
            float tolerance)
        {
            var groups = GroupWiresBySource(wires);
            var relays = new List<GH_Relay>(groups.Count);
            if (groups.Count == 0)
                return relays;

            var record = new GH_UndoRecord(
                groups.Count == 1 ? "Blendify: Insert Relay" : "Blendify: Insert Relays");

            foreach (var group in groups)
            {
                var relay = new GH_Relay();
                relay.CreateAttributes();
                relay.Attributes.Pivot = MidpointOfIntersections(group.Wires, stroke, tolerance);
                relay.WireDisplay = group.Wires[0].Target.WireDisplay;
                relay.ExpirePreview(false);
                document.AddObject(relay, false, int.MaxValue);

                record.AddAction(new GH_AddObjectAction(relay));
                record.AddAction(new GH_WireAction(relay));

                relay.AddSource(group.Source);
                relay.ResolveDisplayName();
                relays.Add(relay);
            }

            var targets = new HashSet<IGH_Param>();
            foreach (var wire in wires)
            {
                if (targets.Add(wire.Target))
                    record.AddAction(new GH_WireAction(wire.Target));
            }

            for (int i = 0; i < groups.Count; i++)
            {
                var relay = relays[i];
                foreach (var wire in groups[i].Wires)
                    wire.Target.ReplaceSource(wire.Source, relay);
            }

            document.UndoUtil.RecordEvent(record);
            foreach (var relay in relays)
                relay.ExpireSolution(true);
            document.NewSolution(false);
            return relays;
        }

        private static List<RelayGroup> GroupWiresBySource(List<WireInfo> wires)
        {
            var groups = new List<RelayGroup>();
            var bySource = new Dictionary<IGH_Param, RelayGroup>(ReferenceEqualityComparer.Instance);
            foreach (var wire in wires)
            {
                if (wire.Source == null)
                    continue;

                if (!bySource.TryGetValue(wire.Source, out var group))
                {
                    group = new RelayGroup(wire.Source);
                    bySource.Add(wire.Source, group);
                    groups.Add(group);
                }
                group.Wires.Add(wire);
            }
            return groups;
        }

        private static PointF MidpointOfIntersections(
            List<WireInfo> wires,
            IReadOnlyList<PointF> stroke,
            float tolerance)
        {
            var points = new List<PointF>();
            foreach (var wire in wires)
            {
                var sourceAttributes = wire.Source.Attributes;
                var targetAttributes = wire.Target.Attributes;
                if (sourceAttributes == null || targetAttributes == null)
                    continue;

                WireGeometry.CollectIntersectionPoints(
                    sourceAttributes.OutputGrip,
                    targetAttributes.InputGrip,
                    stroke,
                    tolerance,
                    points);
            }

            if (points.Count == 0)
            {
                var wire = wires[0];
                if (stroke.Count > 0 && wire.Source.Attributes != null && wire.Target.Attributes != null)
                {
                    return WireGeometry.NearestPointOnWire(
                        wire.Source.Attributes.OutputGrip,
                        wire.Target.Attributes.InputGrip,
                        stroke[stroke.Count - 1]);
                }
                return stroke.Count > 0 ? stroke[stroke.Count - 1] : PointF.Empty;
            }

            float x = 0f, y = 0f;
            foreach (var point in points)
            {
                x += point.X;
                y += point.Y;
            }
            return new PointF(x / points.Count, y / points.Count);
        }

        private sealed class RelayGroup
        {
            public RelayGroup(IGH_Param source)
            {
                Source = source;
                Wires = new List<WireInfo>();
            }

            public IGH_Param Source { get; }
            public List<WireInfo> Wires { get; }
        }

        /// <summary>Removes the given wires in a single undo step.</summary>
        public static void CutWires(GH_Document document, List<WireInfo> wires)
        {
            if (wires.Count == 0)
                return;

            var record = new GH_UndoRecord("Blendify: Cut Wires");
            var recorded = new HashSet<IGH_Param>();
            foreach (var wire in wires)
            {
                if (recorded.Add(wire.Target))
                    record.AddAction(new GH_WireAction(wire.Target));
            }
            document.UndoUtil.RecordEvent(record);

            foreach (var wire in wires)
                wire.Target.RemoveSource(wire.Source);

            document.NewSolution(false);
        }

        /// <summary>
        /// Connects a newly created object to the socket a wire was pulled from.
        /// Mirrors Grasshopper's wire-drop semantics (replace sources) and undo handling.
        /// Returns false when the object has no compatible socket.
        /// </summary>
        public static bool ConnectToNewObject(GH_Document document, IGH_DocumentObject obj, IGH_Param dragged, bool draggedFromInput)
        {
            var candidate = FindCompatibleParam(obj, dragged, wantOutput: draggedFromInput);
            if (candidate == null)
                return false;

            // Pulling from an input needs a source on the new object, and vice versa.
            var target = draggedFromInput ? dragged : candidate;
            var source = draggedFromInput ? candidate : dragged;
            if (target == null || source == null || ReferenceEquals(target, source))
                return false;

            var record = new GH_UndoRecord("Blendify: Connect");
            record.AddAction(new GH_WireAction(target));
            document.UndoUtil.RecordEvent(record);

            target.RemoveAllSources();
            target.AddSource(source);
            document.NewSolution(false);
            return true;
        }

        /// <summary>
        /// Whether an object can be spliced onto a wire. Its outputs must all be free;
        /// inputs may already be connected. A free input is optional because Blender also
        /// allows nodes without inputs to be inserted on the output side.
        /// </summary>
        public static bool IsOutputSideUnconnected(IGH_DocumentObject obj)
        {
            switch (obj)
            {
                case IGH_Component component:
                    if (component.Params.Output.Count == 0)
                        return false;
                    foreach (var output in component.Params.Output)
                    {
                        if (output.Recipients != null && output.Recipients.Count > 0)
                            return false;
                    }
                    return true;

                case IGH_Param param:
                    var attributes = param.Attributes;
                    if (attributes != null && !attributes.HasOutputGrip)
                        return false;
                    return param.Recipients == null || param.Recipients.Count == 0;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Whether none of an object's inputs are connected. The wire's source is only
        /// wired into the object when this is true; otherwise its input wiring is left
        /// untouched and only the downstream side is reconnected.
        /// </summary>
        public static bool IsInputSideUnconnected(IGH_DocumentObject obj)
        {
            switch (obj)
            {
                case IGH_Component component:
                    foreach (var input in component.Params.Input)
                    {
                        if (input.SourceCount != 0)
                            return false;
                    }
                    return true;

                case IGH_Param param:
                    return !HasInputGrip(param) || param.SourceCount == 0;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Finds the wire under a canvas point and prepares an insertion for the object.
        /// The wire's source feeds a free node input only when none of its inputs are
        /// connected. Otherwise just the downstream side is connected to the object's
        /// output, leaving the old source unconnected.
        /// </summary>
        public static bool TryFindWireInsertion(
            GH_Document document,
            IGH_DocumentObject obj,
            PointF point,
            float radius,
            out WireInsertion insertion)
        {
            insertion = default(WireInsertion);
            if (document == null || obj == null || !IsOutputSideUnconnected(obj))
                return false;

            IGH_Param wireSource = null;
            IGH_Param wireTarget = null;
            if (!document.FindWireAt(point, radius, ref wireSource, ref wireTarget))
                return false;
            if (wireSource == null || wireTarget == null)
                return false;

            // Never splice an object onto one of its own wires.
            if (OwnsParam(obj, wireSource) || OwnsParam(obj, wireTarget))
                return false;

            // Feeding the wire target from this object must not create a cycle.
            if (obj is IGH_ActiveObject active
                && wireTarget.Attributes?.GetTopLevel?.DocObject is IGH_ActiveObject targetObject
                && active.DependsOn(targetObject))
                return false;

            var output = FindBestOutput(obj, wireTarget);
            if (output == null)
                return false;

            var input = IsInputSideUnconnected(obj) ? FindBestFreeInput(obj, wireSource) : null;
            insertion = new WireInsertion(wireSource, wireTarget, input, output);
            return true;
        }

        /// <summary>Applies a prepared wire insertion in one undo step.</summary>
        public static void InsertIntoWire(GH_Document document, WireInsertion insertion)
        {
            if (document == null
                || insertion.WireSource == null
                || insertion.WireTarget == null
                || insertion.Output == null)
                return;

            var record = new GH_UndoRecord("Blendify: Insert Into Wire");
            var recorded = new HashSet<IGH_Param>(ReferenceEqualityComparer.Instance);

            if (insertion.Input != null && recorded.Add(insertion.Input))
                record.AddAction(new GH_WireAction(insertion.Input));
            if (recorded.Add(insertion.WireTarget))
                record.AddAction(new GH_WireAction(insertion.WireTarget));

            document.UndoUtil.RecordEvent(record);

            if (insertion.Input != null)
                insertion.Input.AddSource(insertion.WireSource);

            insertion.WireTarget.ReplaceSource(insertion.WireSource, insertion.Output);

            document.NewSolution(false);
        }

        private static IGH_Param FindBestOutput(IGH_DocumentObject obj, IGH_Param wireTarget)
        {
            IGH_Param best = null;
            int bestScore = int.MinValue;

            if (obj is IGH_Component component)
            {
                foreach (var candidate in component.Params.Output)
                {
                    if (!HasOutputGrip(candidate) || !IsFreeOutput(candidate))
                        continue;
                    int score = CompatibilityScore(candidate, wireTarget);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = candidate;
                    }
                }
            }
            else if (obj is IGH_Param param)
            {
                if (HasOutputGrip(param) && IsFreeOutput(param))
                    best = param;
            }

            return best;
        }

        private static IGH_Param FindBestFreeInput(IGH_DocumentObject obj, IGH_Param wireSource)
        {
            IGH_Param best = null;
            int bestScore = int.MinValue;

            if (obj is IGH_Component component)
            {
                foreach (var candidate in component.Params.Input)
                {
                    if (!HasInputGrip(candidate) || !IsFreeInput(candidate))
                        continue;
                    int score = CompatibilityScore(candidate, wireSource);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = candidate;
                    }
                }
            }
            else if (obj is IGH_Param param)
            {
                if (HasInputGrip(param) && IsFreeInput(param))
                    best = param;
            }

            return best;
        }

        private static bool HasInputGrip(IGH_Param param)
            => param.Attributes == null || param.Attributes.HasInputGrip;

        private static bool HasOutputGrip(IGH_Param param)
            => param.Attributes == null || param.Attributes.HasOutputGrip;

        private static bool IsFreeInput(IGH_Param param) => param.SourceCount == 0;

        private static bool IsFreeOutput(IGH_Param param)
            => param.Recipients == null || param.Recipients.Count == 0;

        private static bool OwnsParam(IGH_DocumentObject obj, IGH_Param param)
        {
            if (param == null)
                return false;
            if (ReferenceEquals(obj, param))
                return true;

            if (obj is IGH_Component component)
            {
                foreach (var input in component.Params.Input)
                    if (ReferenceEquals(input, param))
                        return true;
                foreach (var output in component.Params.Output)
                    if (ReferenceEquals(output, param))
                        return true;
            }

            return false;
        }

        private static IGH_Param FindCompatibleParam(IGH_DocumentObject obj, IGH_Param other, bool wantOutput)
        {
            var candidates = new List<IGH_Param>();
            if (obj is IGH_Param param)
            {
                var attributes = param.Attributes;
                bool hasGrip = attributes == null || (wantOutput ? attributes.HasOutputGrip : attributes.HasInputGrip);
                if (hasGrip)
                    candidates.Add(param);
            }
            else if (obj is IGH_Component component)
            {
                candidates.AddRange(wantOutput ? component.Params.Output : component.Params.Input);
            }

            IGH_Param best = null;
            int bestScore = int.MinValue;
            foreach (var candidate in candidates)
            {
                int score = CompatibilityScore(candidate, other);
                if (!wantOutput && candidate.Sources != null && candidate.Sources.Count > 0)
                    score -= 1; // Prefer sockets that are still free.
                if (score > bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }
            }
            return best;
        }

        private static int CompatibilityScore(IGH_Param candidate, IGH_Param other)
        {
            var candidateType = candidate.Type;
            var otherType = other?.Type;
            if (candidateType == null || otherType == null)
                return 2;
            if (candidateType == otherType)
                return 4;
            if (candidateType == typeof(IGH_Goo) || otherType == typeof(IGH_Goo))
                return 3;
            if (candidateType.IsAssignableFrom(otherType) || otherType.IsAssignableFrom(candidateType))
                return 2;
            return 1; // Grasshopper itself allows any connection; keep this as a last resort.
        }

    }
}
