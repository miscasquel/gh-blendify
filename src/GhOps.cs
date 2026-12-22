// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Grasshopper.Kernel.Types;
using Grasshopper.Kernel.Undo;
using Grasshopper.Kernel.Undo.Actions;

namespace Blendify
{
    /// <summary>A single wire in the document.</summary>
    internal readonly record struct WireInfo(IGH_Param Source, IGH_Param Target);

    /// <summary>Prepared wire insertion; Input is optional and Output feeds the wire target.</summary>
    internal readonly record struct WireInsertion(
        IGH_Param WireSource,
        IGH_Param WireTarget,
        IGH_Param Input,
        IGH_Param Output,
        IGH_DocumentObject Inserted,
        RectangleF InsertedBounds);

    /// <summary>Document wire queries and mutations, mirroring Grasshopper's undo records.</summary>
    internal static class GhOps
    {
        private static readonly ConcurrentDictionary<(Type, Type), Lazy<bool>> GooConversions =
            new ConcurrentDictionary<(Type, Type), Lazy<bool>>();
        private static readonly ConcurrentDictionary<Type, Lazy<MethodInfo>> CastToMethods =
            new ConcurrentDictionary<Type, Lazy<MethodInfo>>();
        private static readonly ConcurrentDictionary<Type, PropertyInfo> PersistentDataCountProperties =
            new ConcurrentDictionary<Type, PropertyInfo>();
        private static readonly MethodInfo CastToMethod =
            typeof(IGH_Goo).GetMethod(nameof(IGH_Goo.CastTo));

        internal static readonly Func<Type, Type, bool> GooConverter = CanConvertGoo;

        public static Pen CreateWireHighlightPen(Color color)
            => new Pen(color, 3.5f)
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
        /// Inserts one relay per distinct source, at the midpoint of its swept intersection
        /// points, and reroutes that source's swept links through it in one undo step.
        /// </summary>
        public static List<GH_Relay> MergeWires(
            GH_Document document,
            List<WireInfo> wires,
            IReadOnlyList<PointF> stroke,
            float tolerance)
        {
            var groups = wires.Where(wire => wire.Source != null)
                .GroupBy(wire => wire.Source, (IEqualityComparer<IGH_Param>)ReferenceEqualityComparer.Instance)
                .ToList();
            var relays = new List<GH_Relay>(groups.Count);
            if (groups.Count == 0)
                return relays;

            var record = new GH_UndoRecord(
                groups.Count == 1 ? "Blendify: Insert Relay" : "Blendify: Insert Relays");

            foreach (var group in groups)
            {
                var relay = new GH_Relay();
                relay.CreateAttributes();
                relay.Attributes.Pivot = MidpointOfIntersections(group, stroke, tolerance);
                relay.WireDisplay = group.First().Target.WireDisplay;
                relay.ExpirePreview(false);
                document.AddObject(relay, false, int.MaxValue);

                record.AddAction(new GH_AddObjectAction(relay));
                record.AddAction(new GH_WireAction(relay));

                relay.AddSource(group.Key);
                relay.ResolveDisplayName();
                relays.Add(relay);
            }

            AddWireActions(record, wires.Select(wire => wire.Target));

            for (int i = 0; i < groups.Count; i++)
            {
                var relay = relays[i];
                foreach (var wire in groups[i])
                    wire.Target.ReplaceSource(wire.Source, relay);
            }

            document.UndoUtil.RecordEvent(record);
            foreach (var relay in relays)
                relay.ExpireSolution(true);
            document.NewSolution(false);
            return relays;
        }

        private static void AddWireActions(GH_UndoRecord record, IEnumerable<IGH_Param> targets)
        {
            var recorded = new HashSet<IGH_Param>(ReferenceEqualityComparer.Instance);
            foreach (var target in targets)
            {
                if (target != null && recorded.Add(target))
                    record.AddAction(new GH_WireAction(target));
            }
        }

        private static void RecordWireActions(GH_Document document, string title, IEnumerable<IGH_Param> targets)
        {
            var record = new GH_UndoRecord(title);
            AddWireActions(record, targets);
            document.UndoUtil.RecordEvent(record);
        }

        private static PointF MidpointOfIntersections(
            IEnumerable<WireInfo> wires,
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
                var wire = wires.First();
                var sourceAttributes = wire.Source.Attributes;
                var targetAttributes = wire.Target.Attributes;
                if (stroke.Count > 0 && sourceAttributes != null && targetAttributes != null)
                {
                    return WireGeometry.NearestPointOnWire(
                        sourceAttributes.OutputGrip,
                        targetAttributes.InputGrip,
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

        /// <summary>Removes the given wires in a single undo step.</summary>
        public static void CutWires(GH_Document document, List<WireInfo> wires)
        {
            if (wires.Count == 0)
                return;

            RecordWireActions(document, "Blendify: Cut Wires", wires.Select(wire => wire.Target));

            foreach (var wire in wires)
                wire.Target.RemoveSource(wire.Source);

            document.NewSolution(false);
        }

        /// <summary>
        /// Selected components and parameters eligible for delete-with-reconnect. Returns
        /// null when the selection is empty or contains anything else.
        /// </summary>
        public static List<IGH_DocumentObject> GetSelectedReconnectNodes(GH_Document document)
        {
            if (document == null || document.SelectedCount == 0)
                return null;
            var selected = document.SelectedObjects();
            if (selected == null || selected.Count == 0)
                return null;
            foreach (var obj in selected)
                if (!(obj is IGH_Component) && !(obj is IGH_Param))
                    return null;
            return selected;
        }

        /// <summary>
        /// Removes the nodes, reattaching every outgoing wire to the best type-compatible
        /// source among the nodes' connected inputs. Inputs are considered top to bottom
        /// and may feed several outgoing wires. Recorded as one undo step.
        /// </summary>
        public static void DeleteWithReconnect(GH_Document document, IReadOnlyList<IGH_DocumentObject> nodes)
        {
            if (document == null || nodes == null || nodes.Count == 0)
                return;

            var ownedParams = new HashSet<IGH_Param>(ReferenceEqualityComparer.Instance);
            foreach (var node in nodes)
            {
                foreach (var param in NodeParams(node, false))
                    ownedParams.Add(param);
                foreach (var param in NodeParams(node, true))
                    ownedParams.Add(param);
            }

            var externalTargets = new List<IGH_Param>();
            var seenTargets = new HashSet<IGH_Param>(ReferenceEqualityComparer.Instance);
            foreach (var node in nodes)
            {
                foreach (var output in NodeParams(node, true))
                {
                    if (output?.Recipients == null)
                        continue;
                    foreach (var target in output.Recipients)
                        if (target != null && !ownedParams.Contains(target) && seenTargets.Add(target))
                            externalTargets.Add(target);
                }
            }

            var record = new GH_UndoRecord("Blendify: Delete with Reconnect");
            AddWireActions(record, externalTargets);
            foreach (var node in nodes)
                record.AddAction(new GH_RemoveObjectAction(node));
            document.UndoUtil.RecordEvent(record);

            foreach (var node in nodes)
                ReconnectNode(node);
            document.RemoveObjects(nodes, false);
            document.NewSolution(false);
        }

        private static IEnumerable<IGH_Param> NodeParams(IGH_DocumentObject node, bool output)
        {
            if (node is IGH_Component component)
                return output ? component.Params.Output : component.Params.Input;
            if (node is IGH_Param param)
                return new[] { param };
            return Array.Empty<IGH_Param>();
        }

        private static void ReconnectNode(IGH_DocumentObject node)
        {
            var candidates = new List<IGH_Param>();
            foreach (var input in NodeParams(node, false))
            {
                if (input?.Sources == null)
                    continue;
                foreach (var source in input.Sources)
                    if (source != null)
                        candidates.Add(source);
            }

            foreach (var output in NodeParams(node, true))
            {
                if (output?.Recipients == null)
                    continue;
                foreach (var target in output.Recipients.ToList())
                {
                    if (target == null)
                        continue;

                    IGH_Param best = null;
                    int bestScore = int.MinValue;
                    foreach (var candidate in candidates)
                    {
                        if (ReferenceEquals(candidate, target) || ReferenceEquals(candidate, output))
                            continue;
                        int score = CompatibilityScore(candidate, target);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            best = candidate;
                        }
                    }

                    if (best != null)
                        target.ReplaceSource(output, best);
                    else
                        target.RemoveSource(output);
                }
            }
        }

        /// <summary>
        /// Connects a newly created object to the socket a wire was pulled from, replacing
        /// sources like Grasshopper's wire drop. Returns false when no socket is compatible.
        /// </summary>
        public static bool ConnectToNewObject(GH_Document document, IGH_DocumentObject obj, IGH_Param dragged, bool draggedFromInput)
        {
            var candidate = FindBestConnectionParam(obj, dragged, wantOutput: draggedFromInput);
            if (candidate == null)
                return false;

            // Pulling from an input needs a source on the new object, and vice versa.
            var target = draggedFromInput ? dragged : candidate;
            var source = draggedFromInput ? candidate : dragged;
            if (target == null || source == null || ReferenceEquals(target, source))
                return false;

            RecordWireActions(document, "Blendify: Connect", new[] { target });

            target.RemoveAllSources();
            target.AddSource(source);
            document.NewSolution(false);
            return true;
        }

        /// <summary>Whether every output is free, so the object can be spliced onto a wire.</summary>
        public static bool IsOutputSideUnconnected(IGH_DocumentObject obj)
        {
            switch (obj)
            {
                case IGH_Component component:
                    return component.Params.Output.Count > 0
                        && AllFree(component.Params.Output, true);
                case IGH_Param param:
                    return HasGrip(param, true) && IsFree(param, true);
                default:
                    return false;
            }
        }

        /// <summary>Whether none of the object's inputs are connected.</summary>
        public static bool IsInputSideUnconnected(IGH_DocumentObject obj)
        {
            switch (obj)
            {
                case IGH_Component component:
                    return AllFree(component.Params.Input, false);
                case IGH_Param param:
                    return !HasGrip(param, false) || IsFree(param, false);
                default:
                    return false;
            }
        }

        private static bool AllFree(IEnumerable<IGH_Param> parameters, bool output)
        {
            foreach (var parameter in parameters)
            {
                if (!IsFree(parameter, output))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Prepares an insertion for the wire intersecting the dragged object's bounds
        /// that is closest to the cursor. The old source also feeds a free input only
        /// when none of the object's inputs are connected.
        /// </summary>
        public static bool TryFindWireInsertion(
            GH_Document document,
            IGH_DocumentObject obj,
            RectangleF bounds,
            PointF cursor,
            out WireInsertion insertion)
        {
            insertion = default(WireInsertion);
            if (document == null || obj == null || !IsOutputSideUnconnected(obj))
                return false;

            bool inputSideFree = IsInputSideUnconnected(obj);
            WireInsertion? best = null;
            float bestDistance = float.MaxValue;

            foreach (var wire in EnumerateWires(document))
            {
                var wireSource = wire.Source;
                var wireTarget = wire.Target;
                var sourceAttributes = wireSource?.Attributes;
                var targetAttributes = wireTarget?.Attributes;
                if (sourceAttributes == null || targetAttributes == null)
                    continue;

                var gripA = sourceAttributes.OutputGrip;
                var gripB = targetAttributes.InputGrip;
                if (!bounds.IntersectsWith(WireGeometry.WireBounds(gripA, gripB))
                    || !WireGeometry.WireIntersectsBounds(gripA, gripB, bounds))
                    continue;

                // Never splice an object onto one of its own wires.
                if (OwnsParam(obj, wireSource) || OwnsParam(obj, wireTarget))
                    continue;

                // Feeding the wire target from this object must not create a cycle.
                if (obj is IGH_ActiveObject active
                    && wireTarget.Attributes?.GetTopLevel?.DocObject is IGH_ActiveObject targetObject
                    && active.DependsOn(targetObject))
                    continue;

                if (!FindInsertionSockets(obj, wireSource, wireTarget, inputSideFree, out var input, out var output))
                    continue;
                float distance = WireGeometry.DistanceToWire(gripA, gripB, cursor);
                if (!best.HasValue || distance < bestDistance)
                {
                    best = new WireInsertion(wireSource, wireTarget, input, output, obj, bounds);
                    bestDistance = distance;
                }
            }

            if (!best.HasValue)
                return false;

            insertion = best.Value;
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

            var shifted = PlanInsertionShift(document, insertion, out float shift);

            const string title = "Blendify: Insert Into Wire";
            GH_UndoRecord record;
            if (shifted.Count > 0)
            {
                var pivoted = new List<IGH_DocumentObject>(shifted.Count + 1) { insertion.Inserted };
                pivoted.AddRange(shifted);
                record = document.UndoUtil.CreatePivotEvent(title, pivoted);
            }
            else
            {
                record = new GH_UndoRecord(title);
            }
            AddWireActions(record, new[] { insertion.Input, insertion.WireTarget });

            if (insertion.Input != null)
                insertion.Input.AddSource(insertion.WireSource);

            insertion.WireTarget.ReplaceSource(insertion.WireSource, insertion.Output);

            foreach (var obj in shifted)
            {
                var attributes = obj.Attributes;
                var pivot = attributes.Pivot;
                attributes.Pivot = new PointF(pivot.X + shift, pivot.Y);
                attributes.ExpireLayout();
                attributes.PerformLayout();
            }

            if (shifted.Count > 0)
            {
                var sourceAttributes = insertion.WireSource.Attributes;
                var targetAttributes = insertion.WireTarget.Attributes;
                var insertedAttributes = insertion.Inserted.Attributes;
                if (sourceAttributes != null && targetAttributes != null && insertedAttributes != null)
                {
                    var centreShift = InsertOffset.CentreShift(
                        insertion.InsertedBounds,
                        sourceAttributes.OutputGrip,
                        targetAttributes.InputGrip);
                    var pivot = insertedAttributes.Pivot;
                    insertedAttributes.Pivot = new PointF(pivot.X + centreShift.X, pivot.Y + centreShift.Y);
                    insertedAttributes.ExpireLayout();
                    insertedAttributes.PerformLayout();
                }
            }

            document.UndoUtil.RecordEvent(record);
            document.NewSolution(false);
        }

        /// <summary>
        /// When the wire is shorter than 1.3 times the inserted node's width, plans the
        /// same rightward canvas split as Grasshopper's Alt+LMB split: every non-group
        /// object whose pivot is right of the insertion point moves by one shift.
        /// Group outlines follow their moved members. Returns the objects to move.
        /// </summary>
        private static List<IGH_DocumentObject> PlanInsertionShift(
            GH_Document document, WireInsertion insertion, out float shift)
        {
            shift = 0f;
            var moved = new List<IGH_DocumentObject>();
            if (!BlendifySettings.Current.InsertOffsetEnabled)
                return moved;
            var inserted = insertion.Inserted;
            var insertedAttributes = inserted?.Attributes;
            var sourceAttributes = insertion.WireSource?.Attributes;
            var targetAttributes = insertion.WireTarget?.Attributes;
            if (insertedAttributes == null || sourceAttributes == null || targetAttributes == null)
                return moved;

            float splitX = insertedAttributes.Pivot.X;
            float wireSpanX = Math.Abs(targetAttributes.InputGrip.X - sourceAttributes.OutputGrip.X);
            if (!InsertOffset.TryPlanShift(wireSpanX, insertion.InsertedBounds, out shift))
                return moved;

            foreach (var obj in document.Objects)
            {
                if (obj == null || ReferenceEquals(obj, inserted) || obj is GH_Group)
                    continue;

                var attributes = obj.Attributes;
                if (attributes != null && attributes.Pivot.X > splitX)
                    moved.Add(obj);
            }
            return moved;
        }

        private static bool FindInsertionSockets(
            IGH_DocumentObject obj,
            IGH_Param wireSource,
            IGH_Param wireTarget,
            bool inputSideFree,
            out IGH_Param input,
            out IGH_Param output)
        {
            input = null;
            output = null;
            if (obj is IGH_Param param)
            {
                if (!HasGrip(param, true) || !IsFree(param, true))
                    return false;
                output = param;
                if (inputSideFree && HasGrip(param, false) && IsFree(param, false))
                    input = param;
                return true;
            }

            if (!(obj is IGH_Component component))
                return false;

            IReadOnlyList<RoutingSocket> freeInputs = inputSideFree
                ? DescribeSockets(component.Params.Input, false, false)
                : Array.Empty<RoutingSocket>();
            IReadOnlyList<RoutingSocket> activeInputs = inputSideFree
                ? Array.Empty<RoutingSocket>()
                : DescribeSockets(component.Params.Input, false, true);
            var freeOutputs = DescribeSockets(component.Params.Output, true, false);
            if (freeOutputs.Count == 0)
                return false;

            var choice = InsertionRouting.Choose(
                freeInputs,
                activeInputs,
                freeOutputs,
                DescribeEndpoint(wireSource),
                DescribeEndpoint(wireTarget),
                typeof(IGH_Goo),
                GooConverter,
                BlendifySettings.Current.Ranking);
            if (choice.OutputIndex < 0 || choice.OutputIndex >= component.Params.Output.Count)
                return false;
            output = component.Params.Output[choice.OutputIndex];
            if (choice.InputIndex >= 0)
            {
                if (choice.InputIndex >= component.Params.Input.Count)
                    return false;
                input = component.Params.Input[choice.InputIndex];
            }
            return true;
        }

        private static List<RoutingSocket> DescribeSockets(
            IEnumerable<IGH_Param> parameters, bool output, bool activeOnly)
        {
            var sockets = new List<RoutingSocket>();
            int index = 0;
            foreach (var candidate in parameters)
            {
                int socketIndex = index++;
                if (candidate == null)
                    continue;
                bool include = activeOnly
                    ? candidate.SourceCount > 0
                    : HasGrip(candidate, output) && IsFree(candidate, output);
                if (include)
                    sockets.Add(DescribeSocket(candidate, socketIndex));
            }
            return sockets;
        }

        private static RoutingSocket DescribeSocket(IGH_Param param, int index)
            => new RoutingSocket(
                index,
                param.Name,
                param.NickName,
                param.Type,
                param.Optional,
                HasPersistentData(param),
                param.Access != GH_ParamAccess.item);

        private static RoutingSocket DescribeEndpoint(IGH_Param param)
            => new RoutingSocket(-1, param?.Name, param?.NickName, param?.Type, false, false, false);

        private static bool HasPersistentData(IGH_Param param)
        {
            if (param == null)
                return false;
            var property = PersistentDataCountProperties.GetOrAdd(
                param.GetType(),
                type => type.GetProperty("PersistentDataCount", BindingFlags.Public | BindingFlags.Instance));
            try
            {
                return property?.GetValue(param, null) is int count && count > 0;
            }
            catch
            {
                return false;
            }
        }

        internal static string[] SocketAliases(IGH_Param param)
        {
            if (param == null)
                return Array.Empty<string>();
            if (string.IsNullOrWhiteSpace(param.Name))
                return string.IsNullOrWhiteSpace(param.NickName)
                    ? Array.Empty<string>()
                    : new[] { param.NickName };
            if (string.IsNullOrWhiteSpace(param.NickName))
                return new[] { param.Name };
            return new[] { param.Name, param.NickName };
        }

        internal static bool HasGrip(IGH_Param param, bool output)
        {
            var attributes = param.Attributes;
            return attributes == null || (output ? attributes.HasOutputGrip : attributes.HasInputGrip);
        }

        private static bool IsFree(IGH_Param param, bool output)
            => output ? param.Recipients == null || param.Recipients.Count == 0 : param.SourceCount == 0;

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

        private static IGH_Param FindBestConnectionParam(
            IGH_DocumentObject obj, IGH_Param other, bool wantOutput)
        {
            IEnumerable<IGH_Param> candidates;
            if (obj is IGH_Param param)
                candidates = HasGrip(param, wantOutput) ? new[] { param } : Array.Empty<IGH_Param>();
            else if (obj is IGH_Component component)
                candidates = wantOutput ? component.Params.Output : component.Params.Input;
            else
                return null;

            IGH_Param best = null;
            int bestScore = int.MinValue;
            bool bestAliasMatch = false;
            foreach (var candidate in candidates)
            {
                int score = wantOutput
                    ? CompatibilityScore(candidate, other)
                    : CompatibilityScore(other, candidate);
                if (!wantOutput && candidate.Sources != null && candidate.Sources.Count > 0)
                    score -= 1; // Prefer sockets that are still free.
                bool aliasMatch = SocketMatching.AliasMatch(
                    SocketAliases(other), SocketAliases(candidate));
                if (SocketMatching.IsBetter(
                    score, aliasMatch, bestScore, bestAliasMatch, BlendifySettings.Current.Ranking))
                {
                    bestScore = score;
                    bestAliasMatch = aliasMatch;
                    best = candidate;
                }
            }
            return best;
        }

        private static int CompatibilityScore(IGH_Param producer, IGH_Param consumer)
            => SocketMatching.Score(producer?.Type, consumer?.Type, typeof(IGH_Goo), GooConverter);

        /// <summary>
        /// Whether Grasshopper's goo casting accepts the producer type as the consumer type.
        /// Mirrors the conversion fallback used by Grasshopper's data access.
        /// </summary>
        private static bool CanConvertGoo(Type producer, Type consumer)
        {
            if (producer == null || consumer == null || producer == consumer)
                return false;
            if (!typeof(IGH_Goo).IsAssignableFrom(producer))
                return false;

            return GooConversions.GetOrAdd(
                (producer, consumer),
                key => new Lazy<bool>(() => ComputeGooConversion(key.Item1, key.Item2))).Value;
        }

        internal static bool ComputeGooConversion(Type producer, Type consumer)
        {
            if (producer == null || consumer == null || producer == consumer)
                return false;
            if (!typeof(IGH_Goo).IsAssignableFrom(producer))
                return false;
            try
            {
                if (Activator.CreateInstance(producer) is IGH_Goo source)
                {
                    if (CanCastTo(source, consumer))
                        return true;
                    if (typeof(IGH_Goo).IsAssignableFrom(consumer)
                        && !consumer.IsAbstract
                        && !consumer.IsInterface
                        && Activator.CreateInstance(consumer) is IGH_Goo target)
                        return target.CastFrom(source);
                }
            }
            catch
            {
            }
            return false;
        }

        private static bool CanCastTo(IGH_Goo source, Type consumer)
        {
            if (CastToMethod == null || consumer.ContainsGenericParameters)
                return false;
            var method = CastToMethods.GetOrAdd(
                consumer,
                type => new Lazy<MethodInfo>(() => CreateCastToMethod(type))).Value;
            if (method == null)
                return false;
            try
            {
                object[] arguments = { consumer.IsValueType ? Activator.CreateInstance(consumer) : null };
                return method.Invoke(source, arguments) is true;
            }
            catch
            {
                return false;
            }
        }

        private static MethodInfo CreateCastToMethod(Type consumer)
        {
            try
            {
                return CastToMethod.MakeGenericMethod(consumer);
            }
            catch
            {
                return null;
            }
        }
    }
}
