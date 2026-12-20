// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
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
        private static readonly BridgeInfo Bridge = BridgeInfo.TryCreate();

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

        private sealed class BridgeInfo
        {
            private readonly PropertyInfo _hitList;
            private readonly PropertyInfo _proxy;
            private readonly PropertyInfo _cluster;
            private readonly PropertyInfo _weight;
            private readonly PropertyInfo _region;
            private readonly ConstructorInfo _proxyHit;
            private readonly FieldInfo _itemHeight;
            private readonly FieldInfo _implied;
            private readonly PropertyInfo _selectedIndex;

            private BridgeInfo(
                PropertyInfo hitList,
                PropertyInfo proxy,
                PropertyInfo cluster,
                PropertyInfo weight,
                PropertyInfo region,
                ConstructorInfo proxyHit,
                FieldInfo itemHeight,
                FieldInfo implied,
                PropertyInfo selectedIndex)
            {
                _hitList = hitList;
                _proxy = proxy;
                _cluster = cluster;
                _weight = weight;
                _region = region;
                _proxyHit = proxyHit;
                _itemHeight = itemHeight;
                _implied = implied;
                _selectedIndex = selectedIndex;
            }

            public static BridgeInfo TryCreate()
            {
                try
                {
                    const BindingFlags flags =
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                    var dialogType = typeof(GH_PopupSearchDialog);
                    var hitList = dialogType.GetProperty("HitList", flags);
                    var listType = hitList?.PropertyType;
                    if (listType == null || !listType.IsGenericType)
                        return null;

                    var hitType = listType.GetGenericArguments()[0];
                    var proxy = hitType.GetProperty("Proxy", flags);
                    var cluster = hitType.GetProperty("Cluster", flags);
                    var weight = hitType.GetProperty("Weight", flags);
                    var region = hitType.GetProperty("Region", flags);
                    if (proxy == null || cluster == null || weight == null || region == null || !region.CanWrite)
                        return null;

                    ConstructorInfo proxyHit = null;
                    foreach (var candidate in hitType.GetConstructors(flags))
                    {
                        var parameters = candidate.GetParameters();
                        if (parameters.Length == 2
                            && parameters[0].ParameterType == typeof(double)
                            && parameters[1].ParameterType == typeof(IGH_ObjectProxy))
                        {
                            proxyHit = candidate;
                            break;
                        }
                    }
                    if (proxyHit == null)
                        return null;

                    var itemHeight = dialogType.GetField(
                        "ItemHeight", BindingFlags.Static | BindingFlags.NonPublic);
                    if (itemHeight == null || itemHeight.FieldType != typeof(int))
                        return null;

                    return new BridgeInfo(
                        hitList,
                        proxy,
                        cluster,
                        weight,
                        region,
                        proxyHit,
                        itemHeight,
                        dialogType.GetField("m_implied", flags),
                        dialogType.GetProperty("SelectedIndex", flags));
                }
                catch
                {
                    return null;
                }
            }

            public IList GetHitList(GH_PopupSearchDialog dialog)
                => _hitList.GetValue(dialog, null) as IList;

            public IGH_ObjectProxy GetProxy(object hit)
                => _proxy.GetValue(hit, null) as IGH_ObjectProxy;

            public GH_Cluster GetCluster(object hit)
                => _cluster.GetValue(hit, null) as GH_Cluster;

            public double GetWeight(object hit)
                => (double)_weight.GetValue(hit, null);

            public void SetRegion(object hit, Rectangle region)
                => _region.SetValue(hit, region, null);

            public object CreateProxyHit(double weight, IGH_ObjectProxy proxy)
                => _proxyHit.Invoke(new object[] { weight, proxy });

            public int ItemHeight => (int)_itemHeight.GetValue(null);

            public bool IsImplied(GH_PopupSearchDialog dialog)
                => _implied != null && _implied.GetValue(dialog) != null;

            public void SelectFirst(GH_PopupSearchDialog dialog)
            {
                if (_selectedIndex != null && _selectedIndex.CanWrite)
                    _selectedIndex.SetValue(dialog, 0, null);
            }
        }
    }
}
