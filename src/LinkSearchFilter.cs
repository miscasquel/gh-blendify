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
using Grasshopper.Kernel.Types;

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
        private static readonly Type GenericType = typeof(IGH_Goo);
        private static readonly BridgeInfo Bridge = BridgeInfo.TryCreate();
        private static readonly Dictionary<Guid, SocketSignature> ProxySignatures =
            new Dictionary<Guid, SocketSignature>();
        private static readonly Dictionary<Guid, bool> CoreLibraries =
            new Dictionary<Guid, bool>();

        // Grasshopper's dialog refuses to insert a hit while its search box is empty.
        // A zero-width character keeps the visible box blank but passes that check.
        private const string EmptyQuerySentinel = "\u200B";
        private const double SuggestionWeight = 1.0;

        private readonly GH_PopupSearchDialog _dialog;
        private readonly TextBox _searchBox;
        private readonly Type _draggedType;
        private readonly string[] _draggedAliases;
        private readonly bool _draggedFromInput;
        private bool _updatingText;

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

        private void Disable()
        {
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
            var hitList = Bridge.GetHitList(_dialog);
            if (hitList == null)
                return;

            string query = (_searchBox.Text ?? string.Empty)
                .Replace(EmptyQuerySentinel, string.Empty);
            var ranked = new List<RankedHit>();
            if (!HasQueryText(query))
            {
                AddSuggestions(ranked);
            }
            else
            {
                bool implied = Bridge.IsImplied(_dialog);
                foreach (var hit in hitList)
                {
                    var candidate = RankHit(hit);
                    if (candidate.HasValue)
                        ranked.Add(candidate.Value);
                }

                if (!implied)
                    AddSearchHits(ranked, hitList);
            }

            ranked.Sort((a, b) => CompareRank(b, a));
            int limit = ResultLimit;
            if (ranked.Count > limit)
                ranked.RemoveRange(limit, ranked.Count - limit);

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

        private void AddSuggestions(List<RankedHit> ranked)
        {
            var proxies = Instances.ComponentServer.ObjectProxies;
            if (proxies == null)
                return;

            var seen = new HashSet<Guid>();
            foreach (var proxy in proxies)
            {
                if (proxy == null || proxy.Exposure == GH_Exposure.hidden
                    || !seen.Add(proxy.Guid))
                    continue;

                var candidate = MakeProxyRank(proxy, null, SuggestionWeight);
                if (candidate.HasValue)
                    ranked.Add(candidate.Value);
            }
        }

        private static int ResultLimit
            => Math.Min(Math.Max(CentralSettings.CanvasMaxSearchResults, 3), 30);

        private void AddSearchHits(List<RankedHit> ranked, IList existingHits)
        {
            string text = (_searchBox.Text ?? string.Empty)
                .Replace(EmptyQuerySentinel, string.Empty)
                .Trim();
            if (text.Length == 0)
                return;

            int equals = text.IndexOf('=');
            if (equals > 0)
                text = text.Substring(0, equals);

            var terms = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (terms.Length == 0)
                return;

            IGH_ObjectProxy[] results = null;
            double[] weights = null;
            Instances.ComponentServer.FindObjects(terms, int.MaxValue, ref results, ref weights);
            if (results == null)
                return;

            var existing = new HashSet<Guid>();
            foreach (var hit in existingHits)
            {
                var proxy = Bridge.GetProxy(hit);
                if (proxy != null)
                    existing.Add(proxy.Guid);
            }

            int limit = ResultLimit;
            int worstIndex = ranked.Count >= limit ? WorstIndex(ranked) : -1;
            for (int i = 0; i < results.Length; i++)
            {
                double weight = weights != null && i < weights.Length ? weights[i] : 0.0;
                if (worstIndex >= 0
                    && SocketMatching.MaximumPriorityWeight(weight, BlendifySettings.Current.Ranking)
                        < ranked[worstIndex].Priority)
                    break; // Results are ordered by raw weight; later ones cannot enter the top.

                var proxy = results[i];
                if (proxy == null || existing.Contains(proxy.Guid))
                    continue;

                var candidate = MakeProxyRank(proxy, null, weight);
                if (!candidate.HasValue)
                    continue;
                if (worstIndex >= 0 && CompareRank(candidate.Value, ranked[worstIndex]) <= 0)
                    continue;

                var hit = candidate.Value with { Hit = Bridge.CreateProxyHit(weight, proxy) };
                existing.Add(proxy.Guid);
                if (worstIndex >= 0)
                {
                    ranked[worstIndex] = hit;
                    worstIndex = WorstIndex(ranked);
                }
                else
                {
                    ranked.Add(hit);
                    if (ranked.Count == limit)
                        worstIndex = WorstIndex(ranked);
                }
            }
        }

        private static int WorstIndex(List<RankedHit> ranked)
        {
            int worst = 0;
            for (int i = 1; i < ranked.Count; i++)
            {
                if (CompareRank(ranked[i], ranked[worst]) < 0)
                    worst = i;
            }
            return worst;
        }

        private static int CompareRank(RankedHit a, RankedHit b)
        {
            int result = a.Priority.CompareTo(b.Priority);
            if (result != 0)
                return result;
            result = a.Compatibility.CompareTo(b.Compatibility);
            if (result != 0)
                return result;
            result = a.CoreLibrary.CompareTo(b.CoreLibrary);
            if (result != 0)
                return result;
            result = a.MatchWeight.CompareTo(b.MatchWeight);
            if (result != 0)
                return result;
            // Earlier alphabetically wins: CompareRank treats higher values as better.
            return string.Compare(b.Name, a.Name, StringComparison.OrdinalIgnoreCase);
        }

        private RankedHit? MakeProxyRank(IGH_ObjectProxy proxy, object hit, double weight)
        {
            var match = MatchSignature(GetProxySignature(proxy));
            if (match.Compatibility < 2)
                return null;
            bool core = IsCoreLibrary(proxy);
            return new RankedHit(
                hit,
                proxy,
                match.Compatibility,
                core,
                weight,
                SocketMatching.PriorityWeight(
                    weight, match.Compatibility, core, match.AliasMatch, BlendifySettings.Current.Ranking),
                proxy.Desc?.Name ?? string.Empty);
        }

        private RankedHit? RankHit(object hit)
        {
            var proxy = Bridge.GetProxy(hit);
            if (proxy != null)
                return MakeProxyRank(proxy, hit, Bridge.GetWeight(hit));

            var cluster = Bridge.GetCluster(hit);
            if (cluster == null)
                return null;
            var match = MatchSignature(BuildSignature(cluster));
            if (match.Compatibility < 2)
                return null;
            double weight = Bridge.GetWeight(hit);
            return new RankedHit(
                hit,
                null,
                match.Compatibility,
                false,
                weight,
                SocketMatching.PriorityWeight(
                    weight, match.Compatibility, false, match.AliasMatch, BlendifySettings.Current.Ranking),
                cluster.NickName ?? string.Empty);
        }

        private SocketMatch MatchSignature(SocketSignature signature)
        {
            int bestCompatibility = 0;
            bool bestAliasMatch = false;
            var ports = _draggedFromInput ? signature.Outputs : signature.Inputs;
            foreach (var port in ports)
            {
                // Pulling from an input needs a producer, and vice versa.
                int compatibility = _draggedFromInput
                    ? SocketMatching.Score(port.Type, _draggedType, GenericType, GhOps.GooConverter)
                    : SocketMatching.Score(_draggedType, port.Type, GenericType, GhOps.GooConverter);
                bool aliasMatch = SocketMatching.AliasMatch(_draggedAliases, port.Aliases);
                if (SocketMatching.IsBetter(
                    compatibility,
                    aliasMatch,
                    bestCompatibility,
                    bestAliasMatch,
                    BlendifySettings.Current.Ranking))
                {
                    bestCompatibility = compatibility;
                    bestAliasMatch = aliasMatch;
                }
            }
            return new SocketMatch(bestCompatibility, bestAliasMatch);
        }

        private static bool IsCoreLibrary(IGH_ObjectProxy proxy)
        {
            if (CoreLibraries.TryGetValue(proxy.LibraryGuid, out var core))
                return core;
            core = Instances.ComponentServer.FindAssembly(proxy.LibraryGuid)?.IsCoreLibrary == true;
            CoreLibraries[proxy.LibraryGuid] = core;
            return core;
        }

        private static SocketSignature GetProxySignature(IGH_ObjectProxy proxy)
        {
            if (ProxySignatures.TryGetValue(proxy.Guid, out var signature))
                return signature;

            IGH_DocumentObject instance = null;
            try
            {
                instance = proxy.CreateInstance();
            }
            catch
            {
            }
            signature = instance == null ? SocketSignature.Empty : BuildSignature(instance);
            ProxySignatures[proxy.Guid] = signature;
            return signature;
        }

        private static SocketSignature BuildSignature(IGH_DocumentObject obj)
        {
            var inputs = new List<SocketPort>();
            var outputs = new List<SocketPort>();
            switch (obj)
            {
                case IGH_Component component:
                    if (component.Params != null)
                    {
                        foreach (var input in component.Params.Input)
                        {
                            if (input != null)
                                inputs.Add(new SocketPort(input.Type, GhOps.SocketAliases(input)));
                        }
                        foreach (var output in component.Params.Output)
                        {
                            if (output != null)
                                outputs.Add(new SocketPort(output.Type, GhOps.SocketAliases(output)));
                        }
                    }
                    break;

                case IGH_Param param:
                {
                    var aliases = GhOps.SocketAliases(param);
                    if (GhOps.HasGrip(param, false))
                        inputs.Add(new SocketPort(param.Type, aliases));
                    if (GhOps.HasGrip(param, true))
                        outputs.Add(new SocketPort(param.Type, aliases));
                    break;
                }
            }
            return new SocketSignature(inputs.ToArray(), outputs.ToArray());
        }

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

        private readonly record struct RankedHit(
            object Hit,
            IGH_ObjectProxy Proxy,
            int Compatibility,
            bool CoreLibrary,
            double MatchWeight,
            double Priority,
            string Name);

        private readonly record struct SocketMatch(int Compatibility, bool AliasMatch);

        private readonly record struct SocketPort(Type Type, string[] Aliases);

        private readonly record struct SocketSignature(SocketPort[] Inputs, SocketPort[] Outputs)
        {
            public static readonly SocketSignature Empty =
                new SocketSignature(Array.Empty<SocketPort>(), Array.Empty<SocketPort>());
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
