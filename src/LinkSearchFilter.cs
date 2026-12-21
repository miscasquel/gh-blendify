// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Grasshopper;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;

namespace Blendify
{
    /// <summary>
    /// Filters the hit list of Grasshopper's link-search popup to candidates with a socket
    /// on the side of the wire: outputs when the wire was pulled from an input, inputs when
    /// it was pulled from an output. An empty query shows suggestions for all compatible
    /// objects. Hits are ranked with boosts for exact socket types and core Grasshopper
    /// libraries. Search work runs on the background worker; this filter only handles
    /// text sentinel handling, request submission and applying results on the UI thread.
    /// </summary>
    internal sealed class LinkSearchFilter
    {
        private static readonly PopupBridge Bridge = PopupBridge.Current;

        // Grasshopper's dialog refuses to insert a hit while its search box is empty.
        // A zero-width character keeps the visible box blank but passes that check.
        private const string EmptyQuerySentinel = "\u200B";

        private readonly GH_PopupSearchDialog _dialog;
        private readonly TextBox _searchBox;
        private readonly Type _draggedType;
        private readonly string[] _draggedAliases;
        private readonly bool _draggedFromInput;
        private readonly bool _nativeSuppressed;
        private bool _updatingText;
        private bool _disabled;
        private SearchTicket _pending;
        private ClusterCandidate[] _clusters;
        private int _clusterObjectCount = -1;

        private LinkSearchFilter(
            GH_PopupSearchDialog dialog,
            TextBox searchBox,
            Type draggedType,
            string[] draggedAliases,
            bool draggedFromInput,
            bool nativeSuppressed)
        {
            _dialog = dialog;
            _searchBox = searchBox;
            _draggedType = draggedType;
            _draggedAliases = draggedAliases;
            _draggedFromInput = draggedFromInput;
            _nativeSuppressed = nativeSuppressed;
        }

        public static void Attach(GH_PopupSearchDialog dialog, IGH_Param dragged, bool draggedFromInput)
        {
            if (dialog == null || dragged == null || Bridge == null)
                return;

            TextBox searchBox = null;
            foreach (Control control in dialog.Controls)
            {
                if (!(control is TextBox box))
                    continue;
                searchBox = box;
                break;
            }
            if (searchBox == null)
                return;

            Type draggedType;
            string[] draggedAliases;
            try
            {
                draggedType = dragged.Type;
                draggedAliases = GhOps.SocketAliases(dragged);
            }
            catch
            {
                return;
            }

            bool suppressed;
            try
            {
                // Remove Grasshopper's synchronous text-changed handler before adding ours.
                suppressed = Bridge.SuppressNativeTextChanged(dialog, searchBox);
            }
            catch
            {
                suppressed = false;
            }

            var filter = new LinkSearchFilter(
                dialog,
                searchBox,
                draggedType,
                draggedAliases,
                draggedFromInput,
                suppressed);
            searchBox.TextChanged += filter.OnTextChanged;
            dialog.Load += filter.OnDialogLoad;
            dialog.FormClosed += (s, e) =>
            {
                searchBox.TextChanged -= filter.OnTextChanged;
                dialog.Load -= filter.OnDialogLoad;
                filter.CancelPending();
            };
        }

        private void OnDialogLoad(object sender, EventArgs e)
        {
            try
            {
                if (!HasQueryText(_searchBox.Text))
                    SetSearchText(EmptyQuerySentinel, 1);
                if (_nativeSuppressed)
                    Bridge.SetImplied(_dialog, null);
                ApplyFilter();
            }
            catch
            {
                Disable();
            }
        }

        private void OnTextChanged(object sender, EventArgs e)
        {
            if (_updatingText)
                return;

            try
            {
                string raw = _searchBox.Text ?? string.Empty;
                bool hasSentinel = raw.IndexOf(EmptyQuerySentinel, StringComparison.Ordinal) >= 0;
                string query = hasSentinel
                    ? raw.Replace(EmptyQuerySentinel, string.Empty)
                    : raw;

                if (!hasSentinel && !HasQueryText(query))
                {
                    SetSearchText(EmptyQuerySentinel, 1);
                    ApplyFilter();
                    return;
                }

                if (hasSentinel && HasQueryText(query))
                {
                    int caret = Math.Min(_searchBox.SelectionStart, raw.Length);
                    int removedBeforeCaret = 0;
                    for (int i = 0; i < caret; i++)
                    {
                        if (raw[i] == EmptyQuerySentinel[0])
                            removedBeforeCaret++;
                    }
                    SetSearchText(query, caret - removedBeforeCaret);
                    ApplyFilter();
                    return;
                }

                ApplyFilter();
            }
            catch
            {
                // Leave stock Grasshopper search working if its private layout changes.
                Disable();
            }
        }

        private static bool HasQueryText(string text)
            => !string.IsNullOrWhiteSpace(text);

        private static string StripSentinel(string text)
            => text.Replace(EmptyQuerySentinel, string.Empty);

        private void SetSearchText(string text, int caret)
        {
            _updatingText = true;
            try
            {
                _searchBox.Text = text;
                _searchBox.SelectionStart = Math.Max(0, Math.Min(caret, _searchBox.TextLength));
                _searchBox.SelectionLength = 0;
            }
            finally
            {
                _updatingText = false;
            }
        }

        private void CancelPending()
        {
            var pending = _pending;
            _pending = null;
            pending?.Cancel();
        }

        private void Disable()
        {
            if (_disabled)
                return;
            _disabled = true;
            CancelPending();
            _searchBox.TextChanged -= OnTextChanged;
            _dialog.Load -= OnDialogLoad;
            try
            {
                string text = _searchBox.Text;
                if (text != null && text.IndexOf(EmptyQuerySentinel, StringComparison.Ordinal) >= 0)
                {
                    _updatingText = true;
                    try
                    {
                        _searchBox.Text = text.Replace(EmptyQuerySentinel, string.Empty);
                    }
                    finally
                    {
                        _updatingText = false;
                    }
                }
            }
            catch
            {
            }
            if (_nativeSuppressed)
                Bridge.RestoreNativeTextChanged(_dialog, _searchBox);
        }

        private void ApplyFilter()
        {
            CancelPending();
            var hitList = Bridge.GetHitList(_dialog);
            if (hitList == null)
                return;

            string query = StripSentinel(_searchBox.Text ?? string.Empty);
            var weights = BlendifySettings.Current.Ranking;
            int limit = ResultLimit;
            if (!HasQueryText(query)
                && SearchEngine.TryGetPreparedSuggestions(
                    _draggedType,
                    _draggedAliases,
                    _draggedFromInput,
                    weights,
                    limit,
                    out var prepared)
                && prepared != null)
            {
                if (_nativeSuppressed)
                    Bridge.SetImplied(_dialog, null);
                int count = ApplyHits(hitList, prepared);
                if (count == 0)
                    _dialog.SetMessage("No compatible results…");
                return;
            }

            var ticket = new SearchTicket();
            _pending = ticket;
            var request = new SearchRequest
            {
                DraggedType = _draggedType,
                DraggedAliases = _draggedAliases,
                DraggedFromInput = _draggedFromInput,
                Weights = weights,
                Limit = limit,
            };

            if (!HasQueryText(query))
            {
                request.Suggestions = true;
                hitList.Clear();
                _dialog.SetMessage("Loading suggestions…");
            }
            else
            {
                request.Query = query;
                if (_nativeSuppressed)
                {
                    request.NativeHandlerSuppressed = true;
                    request.Clusters = CaptureClusters();
                    try
                    {
                        request.ImpliedObject = Bridge.CreateImpliedObject(_dialog, query);
                    }
                    catch
                    {
                        request.ImpliedObject = null;
                    }
                    if (request.ImpliedObject != null)
                    {
                        try
                        {
                            request.ImpliedProxy = Instances.ComponentServer?.EmitObjectProxy(
                                request.ImpliedObject.ComponentGuid);
                        }
                        catch
                        {
                            request.ImpliedProxy = null;
                        }
                    }
                }
                else
                {
                    request.Implied = Bridge.IsImplied(_dialog);
                    var nativeHits = new List<NativeHit>();
                    foreach (var hit in hitList)
                    {
                        if (hit == null)
                            continue;
                        var proxy = Bridge.GetProxy(hit);
                        var cluster = Bridge.GetCluster(hit);
                        SocketSignature signature = SocketSignature.Empty;
                        if (cluster != null)
                        {
                            try
                            {
                                signature = SearchEngine.BuildSocketSignature(cluster);
                            }
                            catch
                            {
                            }
                        }
                        nativeHits.Add(new NativeHit(
                            hit,
                            proxy,
                            cluster,
                            Bridge.GetWeight(hit),
                            signature));
                    }
                    request.NativeHits = nativeHits.ToArray();
                }
                hitList.Clear();
                _dialog.SetMessage("Searching…");
            }

            SearchEngine.Submit(request, ticket, result => PostToUi(() => ApplyResult(ticket, result)));
        }

        private ClusterCandidate[] CaptureClusters()
        {
            var document = _dialog.Canvas?.Document;
            if (document == null)
                return _clusters ?? Array.Empty<ClusterCandidate>();

            int objectCount = document.ObjectCount;
            if (_clusters != null && _clusterObjectCount == objectCount)
                return _clusters;

            var clusters = new List<ClusterCandidate>();
            try
            {
                foreach (var obj in document.Objects)
                {
                    if (obj is GH_Cluster cluster)
                    {
                        SocketSignature signature = SocketSignature.Empty;
                        try
                        {
                            signature = SearchEngine.BuildSocketSignature(cluster);
                        }
                        catch
                        {
                        }
                        clusters.Add(new ClusterCandidate(
                            cluster, cluster.NickName ?? string.Empty, signature));
                    }
                }
            }
            catch
            {
                return _clusters ?? Array.Empty<ClusterCandidate>();
            }
            _clusters = clusters.ToArray();
            _clusterObjectCount = objectCount;
            return _clusters;
        }

        private void ApplyResult(SearchTicket ticket, SearchResult result)
        {
            try
            {
                if (!ReferenceEquals(_pending, ticket) || ticket.IsCancelled || _dialog.IsDisposed)
                    return;

                if (result == null)
                {
                    _pending = null;
                    Disable();
                    return;
                }

                if (_nativeSuppressed)
                    Bridge.SetImplied(_dialog, result.Implied);

                var hitList = Bridge.GetHitList(_dialog);
                if (hitList == null)
                {
                    _pending = null;
                    Disable();
                    return;
                }

                int count = ApplyHits(hitList, result.Hits);
                if (count == 0 && result.IsComplete)
                    _dialog.SetMessage("No compatible results…");

                if (result.IsComplete)
                    _pending = null;
            }
            catch
            {
                Disable();
            }
        }

        private void PostToUi(Action action)
        {
            try
            {
                _dialog.BeginInvoke(action);
            }
            catch (InvalidOperationException)
            {
            }
        }

        private int ApplyHits(IList hitList, RankedHit[] ranked)
        {
            hitList.Clear();
            if (ranked != null)
            {
                foreach (var candidate in ranked)
                {
                    object hit = candidate.Hit;
                    if (hit == null && candidate.Proxy != null)
                        hit = Bridge.CreateProxyHit(candidate.MatchWeight, candidate.Proxy);
                    if (hit != null)
                        hitList.Add(hit);
                }
            }

            if (hitList.Count == 0)
                return 0;

            LayoutHits(hitList);
            _dialog.ClearMessage();
            return hitList.Count;
        }

        private static int ResultLimit
            => Math.Min(Math.Max(CentralSettings.CanvasMaxSearchResults, 3), 30);

        private void LayoutHits(IList hitList)
        {
            int count = hitList.Count;
            int height = Bridge.ItemHeight;
            int width = _dialog.Width;
            for (int i = 0; i < count; i++)
            {
                int y = (count - 1 - i) * height;
                Bridge.SetRegion(hitList[i], new Rectangle(0, y, width, height));
            }
            Bridge.SelectFirst(_dialog);
        }
    }
}
