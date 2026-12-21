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
    /// libraries. The popup's hit list is private, so it is reached through a guard that
    /// disables filtering if Grasshopper's internals change.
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
        private bool _updatingText;
        private SearchTicket _pending;

        private LinkSearchFilter(
            GH_PopupSearchDialog dialog,
            TextBox searchBox,
            Type draggedType,
            string[] draggedAliases,
            bool draggedFromInput)
        {
            _dialog = dialog;
            _searchBox = searchBox;
            _draggedType = draggedType;
            _draggedAliases = draggedAliases;
            _draggedFromInput = draggedFromInput;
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

            var filter = new LinkSearchFilter(
                dialog,
                searchBox,
                dragged.Type,
                GhOps.SocketAliases(dragged),
                draggedFromInput);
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
        }

        private void ApplyFilter()
        {
            CancelPending();
            var hitList = Bridge.GetHitList(_dialog);
            if (hitList == null)
                return;

            string query = (_searchBox.Text ?? string.Empty)
                .Replace(EmptyQuerySentinel, string.Empty);
            var ticket = new SearchTicket();
            _pending = ticket;
            var request = new SearchRequest
            {
                DraggedType = _draggedType,
                DraggedAliases = _draggedAliases,
                DraggedFromInput = _draggedFromInput,
                Weights = BlendifySettings.Current.Ranking,
                Limit = ResultLimit,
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
                request.Implied = Bridge.IsImplied(_dialog);
                var nativeHits = new List<NativeHit>();
                foreach (var hit in hitList)
                {
                    if (hit == null)
                        continue;
                    nativeHits.Add(new NativeHit(
                        hit,
                        Bridge.GetProxy(hit),
                        Bridge.GetCluster(hit),
                        Bridge.GetWeight(hit)));
                }
                request.NativeHits = nativeHits.ToArray();
                hitList.Clear();
                _dialog.SetMessage("Searching…");
            }

            SearchEngine.Submit(request, ticket, result => PostToUi(() => ApplyResult(ticket, result)));
        }

        private void ApplyResult(SearchTicket ticket, RankedHit[] ranked)
        {
            try
            {
                if (!ReferenceEquals(_pending, ticket) || ticket.IsCancelled || _dialog.IsDisposed)
                    return;
                _pending = null;
                if (ranked == null)
                {
                    Disable();
                    return;
                }

                var hitList = Bridge.GetHitList(_dialog);
                if (hitList != null)
                    PopulateHits(hitList, ranked);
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

        private void PopulateHits(IList hitList, RankedHit[] ranked)
        {
            hitList.Clear();
            foreach (var candidate in ranked)
            {
                object hit = candidate.Hit;
                if (hit == null && candidate.Proxy != null)
                    hit = Bridge.CreateProxyHit(candidate.MatchWeight, candidate.Proxy);
                if (hit != null)
                    hitList.Add(hit);
            }

            if (hitList.Count == 0)
            {
                _dialog.SetMessage("No compatible results…");
                return;
            }

            LayoutHits(hitList);
            _dialog.ClearMessage();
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
