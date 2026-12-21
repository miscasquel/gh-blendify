// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Drawing;
using System.Windows.Forms;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using Grasshopper.GUI.Canvas.Interaction;
using Grasshopper.Kernel;

namespace Blendify
{
    /// <summary>
    /// Per-canvas gesture router. Implements the Blender-style input scheme, with
    /// mouse chords, modifiers and behaviour switches supplied by BlendifySettings:
    ///
    ///   MMB drag                      pan (default; rebindable)
    ///   Shift + RMB sweep across      merge swept wires into one
    ///   wires                         Relay (reroute hub, default; rebindable)
    ///   Ctrl + RMB drag across wires  cut them (default; rebindable)
    ///   drag a wire from a socket     open component search and auto-connect
    ///   and release unconnected       the created component
    ///   drop a node with free         insert it into the wire its bounds intersect
    ///   outputs onto a wire           that is closest to the cursor
    /// </summary>
    internal sealed class CanvasState
    {
        // GH_WireInteraction searches this far for the socket a wire would connect to.
        private const int WireTargetSearchRadius = 20;

        // Control-pixel travel before a left press counts as a drag.
        private const int InsertDragThreshold = 4;

        private readonly GH_Canvas _canvas;

        // Wire-drag bookkeeping. Grasshopper owns the drag itself; we only remember
        // what its GH_WireInteraction reports while the wire is on the cursor.
        private bool _wireDragArmed;
        private bool _wireDragHasTarget;
        private bool _wirePrefetched;
        private IGH_Param _wireDragSource;
        private bool _wireDragFromInput;

        // Link-drag search: the socket a wire was pulled from.
        private PendingConnect _pending;

        // Left-drag insertion: the top-level object under the press and the wire its
        // bounds currently intersect that is closest to the cursor.
        private bool _leftDown;
        private Point _leftDownControl;
        private IGH_DocumentObject _insertCandidate;
        private PointF _leftDownPivot;
        private RectangleF _leftDownBounds;
        private bool _leftDownPivotValid;
        private WireInsertion? _insertHover;

        public CanvasState(GH_Canvas canvas)
        {
            _canvas = canvas;
            canvas.CanvasPostPaintObjects += DrawInsertHighlight;
        }

        public void OnMouseDown(object sender, MouseEventArgs e)
        {
            var canvas = _canvas;
            var document = canvas.Document;

            _pending = null;
            ResetWireDrag();
            ResetWireInsert();

            if (document == null || !canvas.ModifiersEnabled)
                return;

            var mouseEvent = new GH_CanvasMouseEvent(canvas.Viewport, e);

            switch (e.Button)
            {
                case MouseButtons.Left:
                    if (!TryBeginBoundGesture(e.Button, mouseEvent))
                        BeginInsertTracking(mouseEvent);
                    return;

                case MouseButtons.Middle:
                case MouseButtons.Right:
                    TryBeginBoundGesture(e.Button, mouseEvent);
                    return;
            }
        }

        private bool TryBeginBoundGesture(MouseButtons button, GH_CanvasMouseEvent mouseEvent)
        {
            var gestureButton = InputMapping.ToGestureButton(button);
            var modifiers = InputMapping.GetHeldModifiers();
            if (!BlendifySettings.Current.TryMatchChord(
                gestureButton, modifiers, InputMapping.IsKeyDown, out var action))
                return false;

            // MmbInputFilter normally claims MMB before GH sees it; don't replace an
            // interaction that was already started for the same chord.
            if (!(_canvas.ActiveInteraction is IGestureInteraction))
                StartInteraction(action, mouseEvent);
            return true;
        }

        /// <summary>
        /// Starts the interaction bound to <paramref name="action"/>. Called by MmbInputFilter
        /// for chords claimed before Grasshopper's canvas handler runs.
        /// </summary>
        internal bool BeginGesture(GestureAction action, GH_CanvasMouseEvent mouseEvent)
        {
            _pending = null;
            ResetWireDrag();
            ResetWireInsert();
            return StartInteraction(action, mouseEvent);
        }

        private bool StartInteraction(GestureAction action, GH_CanvasMouseEvent mouseEvent)
        {
            switch (action)
            {
                case GestureAction.PanCanvas:
                    _canvas.ActiveInteraction = new PanInteraction(_canvas, mouseEvent);
                    return true;
                case GestureAction.InsertRelay:
                    _canvas.ActiveInteraction = new RelayInteraction(_canvas, mouseEvent);
                    return true;
                case GestureAction.CutWires:
                    _canvas.ActiveInteraction = new WireCutInteraction(_canvas, mouseEvent);
                    return true;
                default:
                    return false;
            }
        }

        public void OnMouseMove(object sender, MouseEventArgs e)
        {
            var canvas = _canvas;

            if (canvas.ActiveInteraction is GH_WireInteraction wire)
            {
                if (!wire.IsActive)
                    return;

                if (!TryCaptureWireDragSource(wire))
                {
                    ResetWireDrag();
                    return;
                }

                _wireDragArmed = true;
                if (!_wirePrefetched && BlendifySettings.Current.OpenSearchOnWireDropEnabled)
                {
                    _wirePrefetched = true;
                    SearchEngine.PrefetchSuggestions(_wireDragSource, _wireDragFromInput);
                }

                // GH_WireInteraction updates its target on every mouse move and does not
                // re-test it on mouse-up, so the last move is the state it will act on.
                UpdateWireDragTarget(new GH_CanvasMouseEvent(canvas.Viewport, e));
                return;
            }

            // The wire interaction ended or was replaced before the release we act on.
            ResetWireDrag();

            // A lost MouseUp (for example after the cursor leaves the control) must not
            // leave stale insertion state behind.
            if (_leftDown && (Control.MouseButtons & MouseButtons.Left) == MouseButtons.None)
                ResetWireInsert();
            else
                UpdateInsertHover(new GH_CanvasMouseEvent(canvas.Viewport, e));
        }

        public void OnMouseUp(object sender, MouseEventArgs e)
        {
            var canvas = _canvas;
            var insertion = e.Button == MouseButtons.Left ? CaptureInsertionOnMouseUp(e) : (WireInsertion?)null;
            var source = _wireDragSource;
            var fromInput = _wireDragFromInput;
            var openSearch = _wireDragArmed && !_wireDragHasTarget
                && BlendifySettings.Current.OpenSearchOnWireDropEnabled;

            ResetWireDrag();

            if (insertion.HasValue)
            {
                var insertDocument = canvas.Document;
                if (insertDocument != null)
                {
                    GhOps.InsertIntoWire(insertDocument, insertion.Value);
                    canvas.Invalidate();
                }
            }

            if (!openSearch || source == null || e.Button != MouseButtons.Left)
                return;

            // MouseUp is subscribed after Grasshopper's handler, so a normally completed
            // wire drag has already been destroyed here. If it is still active, GH did not
            // finish the drag normally (for example a Rhino 9 search or disabled interaction)
            // and we must not open a second popup.
            if (canvas.ActiveInteraction is GH_WireInteraction)
                return;

            if (!canvas.ClientRectangle.Contains(e.Location))
                return;

            var document = canvas.Document;
            if (document == null)
                return;

            var dialog = OpenSearch(canvas, canvas.PointToScreen(e.Location), source, fromInput);
            if (dialog != null && !dialog.IsDisposed)
                _pending = new PendingConnect(source, fromInput, dialog);
        }

        public void OnKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Escape:
                    _pending = null;
                    ResetWireDrag();
                    ResetWireInsert();
                    break;

                // Rhino 9 uses Space to open its own link search while a wire is being
                // dragged, and Alt to turn an empty drop into a Relay. Grasshopper handles
                // those paths; do not also open our search on the subsequent release.
                case Keys.Space:
                case Keys.Menu:
                    ResetWireDrag();
                    break;
            }
        }

        public void OnDocumentObjectsAdded(GH_Document sender, GH_DocObjectEventArgs e)
        {
            var pending = _pending;
            if (pending == null || e.ObjectCount != 1)
                return;

            foreach (var added in e.Objects)
            {
                if (added == null)
                    return;
                _pending = null;
                if (BlendifySettings.Current.AutoConnectCreatedComponent)
                    GhOps.ConnectToNewObject(sender, added, pending.Param, pending.FromInput);
                return;
            }
        }

        private void BeginInsertTracking(GH_CanvasMouseEvent e)
        {
            if (!BlendifySettings.Current.AutoInsertEnabled)
                return;
            _leftDown = true;
            _leftDownControl = e.ControlLocation;
            _insertCandidate = FindTopLevelObjectAt(_canvas.Document, e.CanvasLocation);
            var attributes = _insertCandidate?.Attributes;
            _leftDownPivotValid = attributes != null;
            _leftDownPivot = attributes?.Pivot ?? PointF.Empty;
            _leftDownBounds = attributes?.Bounds ?? RectangleF.Empty;
        }

        private WireInsertion? CaptureInsertionOnMouseUp(MouseEventArgs e)
        {
            WireInsertion? result = null;
            if (_leftDown && _insertCandidate != null
                && TryGetInsertionAt(new GH_CanvasMouseEvent(_canvas.Viewport, e), out var insertion))
                result = insertion;

            ResetWireInsert();
            return result;
        }

        private void UpdateInsertHover(GH_CanvasMouseEvent e)
        {
            WireInsertion? hover = null;
            if (TryGetInsertionAt(e, out var insertion))
                hover = insertion;

            if (!SameInsertion(hover, _insertHover))
            {
                _insertHover = hover;
                _canvas.Invalidate();
            }
        }

        private bool TryGetInsertionAt(GH_CanvasMouseEvent e, out WireInsertion insertion)
        {
            insertion = default;
            var canvas = _canvas;
            var document = canvas.Document;
            var candidate = _insertCandidate;
            var options = BlendifySettings.Current;
            if (!options.AutoInsertEnabled
                || !_leftDown || candidate == null || document == null
                || options.IsInsertConnectSuppressed(InputMapping.GetHeldModifiers())
                || !DistanceExceeds(e.ControlLocation, _leftDownControl, InsertDragThreshold)
                || !CandidateHasMoved(candidate)
                || !canvas.ClientRectangle.Contains(e.ControlLocation)
                || document.SelectedCount != 1
                || !TryGetCandidateBounds(candidate, out var bounds))
                return false;

            return GhOps.TryFindWireInsertion(document, candidate, bounds, e.CanvasLocation, out insertion);
        }

        private bool TryGetCandidateBounds(IGH_DocumentObject candidate, out RectangleF bounds)
        {
            bounds = RectangleF.Empty;
            var attributes = candidate?.Attributes;
            if (!_leftDownPivotValid || attributes == null
                || _leftDownBounds.Width <= 0f || _leftDownBounds.Height <= 0f)
                return false;

            var pivot = attributes.Pivot;
            bounds = _leftDownBounds;
            bounds.Offset(pivot.X - _leftDownPivot.X, pivot.Y - _leftDownPivot.Y);
            return true;
        }

        private static bool DistanceExceeds(PointF a, PointF b, float threshold)
            => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) > threshold;

        private bool CandidateHasMoved(IGH_DocumentObject candidate)
        {
            if (!_leftDownPivotValid || candidate?.Attributes == null)
                return false;
            return DistanceExceeds(candidate.Attributes.Pivot, _leftDownPivot, 0.5f);
        }

        private void ResetWireInsert()
        {
            _leftDown = false;
            _insertCandidate = null;
            _leftDownPivotValid = false;
            _leftDownBounds = RectangleF.Empty;
            if (_insertHover.HasValue)
            {
                _insertHover = null;
                _canvas.Invalidate();
            }
        }

        private static IGH_DocumentObject FindTopLevelObjectAt(GH_Document document, PointF canvasPoint)
        {
            if (document == null)
                return null;

            var data = document.RelevantObjectAtPoint(canvasPoint);
            if (data?.TopLevelObject == null)
                return null;

            // Components and floating parameters report doc_object when their body
            // (rather than a grip or balloon) is picked.
            var species = data.ObjectType;
            if (species != GH_ObjectSpecies.doc_object
                && species != GH_ObjectSpecies.component
                && species != GH_ObjectSpecies.parameter)
                return null;

            var obj = data.TopLevelObject;
            return obj is IGH_Component || obj is IGH_Param ? obj : null;
        }

        private static bool SameInsertion(WireInsertion? a, WireInsertion? b)
        {
            if (!a.HasValue || !b.HasValue)
                return a.HasValue == b.HasValue;

            var first = a.Value;
            var second = b.Value;
            return ReferenceEquals(first.WireSource, second.WireSource)
                && ReferenceEquals(first.WireTarget, second.WireTarget)
                && ReferenceEquals(first.Input, second.Input)
                && ReferenceEquals(first.Output, second.Output)
                && ReferenceEquals(first.Inserted, second.Inserted);
        }

        private void DrawInsertHighlight(GH_Canvas sender)
        {
            var insertion = _insertHover;
            if (!insertion.HasValue)
                return;

            var graphics = sender.Graphics;
            if (graphics == null)
                return;

            var sourceAttributes = insertion.Value.WireSource?.Attributes;
            var targetAttributes = insertion.Value.WireTarget?.Attributes;
            if (sourceAttributes == null || targetAttributes == null)
                return;

            using (var pen = GhOps.CreateWireHighlightPen(BlendifySettings.Current.InsertHighlightColor))
            {
                graphics.DrawLines(
                    pen,
                    WireGeometry.WirePolyline(sourceAttributes.OutputGrip, targetAttributes.InputGrip));
            }
        }

        /// <summary>
        /// Recovers the socket Grasshopper is dragging from. GH_WireInteraction exposes the
        /// mouse-down point publicly but not its source, so ask the document the same
        /// question Grasshopper asked when it started the drag.
        /// </summary>
        private bool TryCaptureWireDragSource(GH_WireInteraction wire)
        {
            if (_wireDragSource != null)
                return true;

            var document = _canvas.Document;
            if (document == null)
                return false;

            var grip = document.RelevantObjectAtPoint(wire.CanvasPointDown);
            var species = grip?.ObjectType;
            if (species != GH_ObjectSpecies.grip_in
                && species != GH_ObjectSpecies.grip_out
                && species != GH_ObjectSpecies.grip)
                return false;

            var param = grip.Parameter;
            if (param?.Attributes == null)
                return false;

            _wireDragSource = param;
            _wireDragFromInput = IsInputGrip(param, param.Attributes, wire.CanvasPointDown.X);
            return true;
        }

        /// <summary>
        /// Mirrors GH_WireInteraction.RespondToMouseMove: a release connects when the last
        /// move found a grip on a different top-level object.
        /// </summary>
        private void UpdateWireDragTarget(GH_CanvasMouseEvent e)
        {
            var document = _canvas.Document;
            var source = _wireDragSource;
            if (document == null || source?.Attributes == null)
            {
                _wireDragHasTarget = false;
                return;
            }

            var target = document.FindAttributeByGrip(
                e.CanvasLocation, false, !_wireDragFromInput, _wireDragFromInput, WireTargetSearchRadius);

            var sourceTopLevel = source.Attributes.GetTopLevel?.DocObject;
            var targetTopLevel = target?.GetTopLevel?.DocObject;
            _wireDragHasTarget = target?.DocObject is IGH_Param
                && sourceTopLevel != null
                && targetTopLevel != null
                && !ReferenceEquals(targetTopLevel, sourceTopLevel);
        }

        private void ResetWireDrag()
        {
            _wireDragArmed = false;
            _wireDragHasTarget = false;
            _wirePrefetched = false;
            _wireDragSource = null;
            _wireDragFromInput = false;
        }

        /// <summary>Opens Grasshopper's native component search popup, centred on a screen point.</summary>
        private GH_PopupSearchDialog OpenSearch(
            GH_Canvas canvas,
            Point screenPoint,
            IGH_Param dragged,
            bool draggedFromInput)
        {
            if (!canvas.ModifiersEnabled)
                return null;

            var validator = canvas.Validator;
            if (validator != null && !validator.CanShowComponentSearchBox(screenPoint))
                return null;

            var dialog = new GH_PopupSearchDialog
            {
                BasePoint = screenPoint,
                Canvas = canvas,
            };
            LinkSearchFilter.Attach(dialog, dragged, draggedFromInput);

            dialog.FormClosed += (s, e) =>
            {
                if (_pending != null && ReferenceEquals(_pending.Dialog, dialog))
                    _pending = null;
            };

            var owner = canvas.FindForm();
            if (owner != null)
                dialog.Show(owner);
            else
                dialog.Show();
            return dialog;
        }

        private static bool IsInputGrip(IGH_Param param, IGH_Attributes attributes, float canvasX)
        {
            if (param.Kind == GH_ParamKind.input)
                return true;
            if (param.Kind == GH_ParamKind.output)
                return false;
            if (!attributes.HasInputGrip)
                return false;
            if (!attributes.HasOutputGrip)
                return true;

            // Floating parameters have both grips; the nearer one is the one being dragged.
            return Math.Abs(attributes.OutputGrip.X - canvasX) >= Math.Abs(attributes.InputGrip.X - canvasX);
        }

        private sealed record PendingConnect(IGH_Param Param, bool FromInput, GH_PopupSearchDialog Dialog);
    }
}
