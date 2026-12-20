// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;
using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Grasshopper.Kernel.Types;

namespace Blendify
{
    internal readonly record struct SocketPort(Type Type, string[] Aliases);

    internal readonly record struct SocketSignature(SocketPort[] Inputs, SocketPort[] Outputs)
    {
        public static readonly SocketSignature Empty =
            new SocketSignature(Array.Empty<SocketPort>(), Array.Empty<SocketPort>());
    }

    internal readonly record struct NativeHit(
        object Hit,
        IGH_ObjectProxy Proxy,
        GH_Cluster Cluster,
        double Weight);

    internal sealed class SearchRequest
    {
        public bool Suggestions;
        public Type DraggedType;
        public string[] DraggedAliases;
        public bool DraggedFromInput;
        public SocketRankingWeights Weights;
        public int Limit;
        public string Query;
        public bool Implied;
        public NativeHit[] NativeHits;
    }

    internal sealed class SearchTicket
    {
        private int _cancelled;

        public bool IsCancelled => Volatile.Read(ref _cancelled) != 0;

        public void Cancel() => Interlocked.Exchange(ref _cancelled, 1);
    }

    internal readonly record struct RankedHit(
        object Hit,
        IGH_ObjectProxy Proxy,
        int Compatibility,
        bool CoreLibrary,
        double MatchWeight,
        double Priority,
        string Name);

    /// <summary>
    /// Background search index. The catalog and goo-conversion results are cached on disk;
    /// all proxy instantiation, ranking, type probing and file IO happen on one low-priority
    /// STA worker, never on the UI thread.
    /// </summary>
    internal static class SearchEngine
    {
        private static readonly Type GenericType = typeof(IGH_Goo);
        private static readonly Func<Type, Type, bool> GooConverter = CanConvertGoo;
        private const double SuggestionWeight = 1.0;

        private static readonly object StartLock = new object();
        private static BlockingCollection<Action> _queue;
        private static int _scheduled;

        // Worker-thread-only state.
        private static SearchCatalog _catalog;
        private static readonly Dictionary<(Type, Type), bool> Conversions =
            new Dictionary<(Type, Type), bool>();
        private static readonly Dictionary<Type, string> TypeKeyLookup =
            new Dictionary<Type, string>();
        private static bool _conversionsDirty;

        private sealed class CatalogEntry
        {
            public Guid Guid;
            public IGH_ObjectProxy Proxy;
            public string Name;
            public bool Core;
            public GH_Exposure Exposure;
            public SocketSignature Signature;
        }

        private sealed class SearchCatalog
        {
            public int NodeCount;
            public ulong Fingerprint;
            public CatalogEntry[] Entries;
            public Dictionary<Guid, CatalogEntry> ByGuid;
        }

        private readonly record struct MatchQuery(
            Type DraggedType,
            string[] DraggedAliases,
            bool DraggedFromInput,
            SocketRankingWeights Weights);

        private readonly record struct SocketMatch(int Compatibility, bool AliasMatch);

        public static void ScheduleInitialization()
        {
            if (Interlocked.Exchange(ref _scheduled, 1) != 0)
                return;
            try
            {
                Application.Idle += StartOnIdle;
            }
            catch
            {
                EnsureStarted();
            }
        }

        private static void StartOnIdle(object sender, EventArgs e)
        {
            Application.Idle -= StartOnIdle;
            EnsureStarted();
        }

        public static void Submit(SearchRequest request, SearchTicket ticket, Action<RankedHit[]> completed)
        {
            if (request == null || ticket == null || completed == null)
                return;

            EnsureStarted();
            _queue.Add(() =>
            {
                if (ticket.IsCancelled)
                    return;

                RankedHit[] result = null;
                try
                {
                    result = Process(request, ticket);
                }
                catch
                {
                    result = null;
                }

                if (ticket.IsCancelled)
                    return;
                try
                {
                    completed(result);
                }
                catch
                {
                }
            });
        }

        private static void EnsureStarted()
        {
            if (_queue != null)
                return;
            lock (StartLock)
            {
                if (_queue != null)
                    return;

                var queue = new BlockingCollection<Action>();
                queue.Add(InitializeCatalog);
                var thread = new Thread(() =>
                {
                    foreach (var work in queue.GetConsumingEnumerable())
                    {
                        try
                        {
                            work();
                        }
                        catch
                        {
                        }
                    }
                })
                {
                    IsBackground = true,
                    Name = "Blendify search",
                    Priority = ThreadPriority.BelowNormal,
                };
                try
                {
                    thread.SetApartmentState(ApartmentState.STA);
                }
                catch
                {
                }
                _queue = queue;
                thread.Start();
            }
        }

        private static RankedHit[] Process(SearchRequest request, SearchTicket ticket)
        {
            EnsureCatalog();
            if (_catalog == null)
                return Array.Empty<RankedHit>();

            var ranked = request.Suggestions
                ? BuildSuggestions(request, ticket)
                : BuildQuery(request, ticket);
            if (ranked == null)
                return null;

            SortAndTrim(ranked, request.Limit);
            if (_conversionsDirty)
                SaveCache();
            return ranked.ToArray();
        }

        private static void EnsureCatalog()
        {
            if (_catalog == null)
            {
                InitializeCatalog();
                return;
            }
            try
            {
                var proxies = Instances.ComponentServer?.ObjectProxies;
                if (proxies != null && proxies.Count != _catalog.NodeCount)
                    InitializeCatalog();
            }
            catch
            {
            }
        }

        private static void InitializeCatalog()
        {
            var proxyMap = SnapshotProxies();
            if (proxyMap == null || proxyMap.Count == 0)
            {
                _catalog = null;
                return;
            }

            ulong fingerprint = ComputeFingerprint(proxyMap);
            if (SearchCacheStore.TryLoad(out var cached)
                && cached.NodeCount == proxyMap.Count
                && cached.NodeHash == fingerprint
                && TryResolveTypes(cached.TypeKeys, out var types)
                && TryBuildCatalog(cached, proxyMap, types, out var loaded))
            {
                _catalog = loaded;
                LoadConversions(cached, types);
                return;
            }

            _catalog = BuildCatalog(proxyMap, fingerprint);
            Conversions.Clear();
            _conversionsDirty = false;
            SaveCache();
        }

        private static Dictionary<Guid, IGH_ObjectProxy> SnapshotProxies()
        {
            try
            {
                var proxies = Instances.ComponentServer?.ObjectProxies;
                if (proxies == null)
                    return null;
                var map = new Dictionary<Guid, IGH_ObjectProxy>(proxies.Count);
                foreach (var proxy in proxies)
                {
                    if (proxy != null && !map.ContainsKey(proxy.Guid))
                        map.Add(proxy.Guid, proxy);
                }
                return map;
            }
            catch
            {
                return null;
            }
        }

        private static ulong ComputeFingerprint(Dictionary<Guid, IGH_ObjectProxy> proxies)
        {
            const ulong offset = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;

            var ordered = new List<IGH_ObjectProxy>(proxies.Values);
            ordered.Sort((a, b) => a.Guid.CompareTo(b.Guid));
            ulong hash = offset;
            MixInt(ref hash, ordered.Count, prime);
            foreach (var proxy in ordered)
            {
                MixGuid(ref hash, proxy.Guid, prime);
                MixGuid(ref hash, proxy.LibraryGuid, prime);
                MixString(ref hash, proxy.Type?.AssemblyQualifiedName, prime);
                MixString(ref hash, proxy.Desc?.Name, prime);
                MixString(ref hash, proxy.Desc?.NickName, prime);
                MixInt(ref hash, (int)proxy.Exposure, prime);
                MixString(ref hash, proxy.Location, prime);
                MixInt(ref hash, proxy.Obsolete ? 1 : 0, prime);
            }
            return hash;
        }

        private static void MixByte(ref ulong hash, byte value, ulong prime)
        {
            hash ^= value;
            hash *= prime;
        }

        private static void MixInt(ref ulong hash, int value, ulong prime)
        {
            uint v = unchecked((uint)value);
            for (int i = 0; i < 4; i++)
                MixByte(ref hash, (byte)(v >> (i * 8)), prime);
        }

        private static void MixString(ref ulong hash, string value, ulong prime)
        {
            if (value == null)
            {
                MixInt(ref hash, -1, prime);
                return;
            }
            MixInt(ref hash, value.Length, prime);
            foreach (char c in value)
            {
                MixByte(ref hash, (byte)(c & 0xFF), prime);
                MixByte(ref hash, (byte)(c >> 8), prime);
            }
        }

        private static void MixGuid(ref ulong hash, Guid value, ulong prime)
        {
            byte[] bytes = value.ToByteArray();
            for (int i = 0; i < bytes.Length; i++)
                MixByte(ref hash, bytes[i], prime);
        }

        private static SearchCatalog BuildCatalog(
            Dictionary<Guid, IGH_ObjectProxy> proxyMap, ulong fingerprint)
        {
            var ordered = new List<IGH_ObjectProxy>(proxyMap.Values);
            ordered.Sort((a, b) => a.Guid.CompareTo(b.Guid));
            var coreByLibrary = new Dictionary<Guid, bool>();
            var entries = new CatalogEntry[ordered.Count];
            var byGuid = new Dictionary<Guid, CatalogEntry>(ordered.Count);
            for (int i = 0; i < ordered.Count; i++)
            {
                var entry = CreateEntry(ordered[i], coreByLibrary);
                entries[i] = entry;
                byGuid[entry.Guid] = entry;
            }
            return new SearchCatalog
            {
                NodeCount = entries.Length,
                Fingerprint = fingerprint,
                Entries = entries,
                ByGuid = byGuid,
            };
        }

        private static CatalogEntry CreateEntry(
            IGH_ObjectProxy proxy, Dictionary<Guid, bool> coreByLibrary = null)
        {
            SocketSignature signature = SocketSignature.Empty;
            try
            {
                IGH_DocumentObject instance = proxy?.CreateInstance();
                if (instance != null)
                    signature = BuildSignature(instance);
            }
            catch
            {
            }

            bool core = false;
            string name = string.Empty;
            GH_Exposure exposure = GH_Exposure.hidden;
            try
            {
                if (coreByLibrary != null && coreByLibrary.TryGetValue(proxy.LibraryGuid, out core))
                {
                }
                else
                {
                    core = Instances.ComponentServer?.FindAssembly(proxy.LibraryGuid)?.IsCoreLibrary == true;
                    if (coreByLibrary != null)
                        coreByLibrary[proxy.LibraryGuid] = core;
                }
                name = proxy.Desc?.Name ?? string.Empty;
                exposure = proxy.Exposure;
            }
            catch
            {
            }

            return new CatalogEntry
            {
                Guid = proxy.Guid,
                Proxy = proxy,
                Name = name,
                Core = core,
                Exposure = exposure,
                Signature = signature,
            };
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

        private static bool TryResolveTypes(string[] typeKeys, out Type[] types)
        {
            types = null;
            if (typeKeys == null)
                return false;
            var resolved = new Type[typeKeys.Length];
            for (int i = 0; i < typeKeys.Length; i++)
            {
                string key = typeKeys[i];
                if (string.IsNullOrEmpty(key))
                {
                    resolved[i] = null;
                    continue;
                }
                Type type = null;
                try
                {
                    type = Type.GetType(key, false);
                }
                catch
                {
                }
                if (type == null)
                    return false;
                resolved[i] = type;
            }
            types = resolved;
            return true;
        }

        private static bool TryBuildCatalog(
            CachedCatalog cached,
            Dictionary<Guid, IGH_ObjectProxy> proxyMap,
            Type[] types,
            out SearchCatalog catalog)
        {
            catalog = null;
            if (cached.NodeCount != proxyMap.Count
                || cached.Entries == null
                || cached.Entries.Length != proxyMap.Count)
                return false;

            var entries = new CatalogEntry[cached.Entries.Length];
            var byGuid = new Dictionary<Guid, CatalogEntry>(entries.Length);
            for (int i = 0; i < entries.Length; i++)
            {
                var ce = cached.Entries[i];
                if (ce == null
                    || !proxyMap.TryGetValue(ce.Guid, out var proxy)
                    || byGuid.ContainsKey(ce.Guid))
                    return false;

                var entry = new CatalogEntry
                {
                    Guid = ce.Guid,
                    Proxy = proxy,
                    Name = ce.Name ?? string.Empty,
                    Core = ce.Core,
                    Exposure = (GH_Exposure)ce.Exposure,
                    Signature = new SocketSignature(
                        ToPorts(ce.Inputs, types),
                        ToPorts(ce.Outputs, types)),
                };
                entries[i] = entry;
                byGuid.Add(entry.Guid, entry);
            }

            catalog = new SearchCatalog
            {
                NodeCount = cached.NodeCount,
                Fingerprint = cached.NodeHash,
                Entries = entries,
                ByGuid = byGuid,
            };
            return true;
        }

        private static SocketPort[] ToPorts(CachedPort[] ports, Type[] types)
        {
            if (ports == null || ports.Length == 0)
                return Array.Empty<SocketPort>();
            var result = new SocketPort[ports.Length];
            for (int i = 0; i < result.Length; i++)
            {
                var port = ports[i];
                result[i] = new SocketPort(
                    port == null ? null : types[port.TypeIndex],
                    port?.Aliases ?? Array.Empty<string>());
            }
            return result;
        }

        private static void LoadConversions(CachedCatalog cached, Type[] types)
        {
            Conversions.Clear();
            if (cached.Conversions != null)
            {
                foreach (var conversion in cached.Conversions)
                {
                    if (conversion == null
                        || conversion.ProducerType < 0 || conversion.ProducerType >= types.Length
                        || conversion.ConsumerType < 0 || conversion.ConsumerType >= types.Length)
                        continue;
                    var producer = types[conversion.ProducerType];
                    var consumer = types[conversion.ConsumerType];
                    if (producer == null || consumer == null)
                        continue;
                    Conversions[(producer, consumer)] = conversion.Result;
                }
            }
            _conversionsDirty = false;
        }

        private static void SaveCache()
        {
            if (_catalog == null)
                return;
            SearchCacheStore.TrySave(ToCachedCatalog(_catalog));
            _conversionsDirty = false;
        }

        private static CachedCatalog ToCachedCatalog(SearchCatalog catalog)
        {
            var typeKeys = new List<string>();
            var typeIndex = new Dictionary<string, int>();
            int IndexOfType(Type type)
            {
                string key = GetTypeKey(type);
                if (!typeIndex.TryGetValue(key, out int index))
                {
                    index = typeKeys.Count;
                    typeKeys.Add(key);
                    typeIndex.Add(key, index);
                }
                return index;
            }

            CachedPort[] FromPorts(SocketPort[] ports)
            {
                if (ports == null || ports.Length == 0)
                    return Array.Empty<CachedPort>();
                var result = new CachedPort[ports.Length];
                for (int i = 0; i < result.Length; i++)
                {
                    var port = ports[i];
                    result[i] = new CachedPort
                    {
                        TypeIndex = IndexOfType(port.Type),
                        Aliases = port.Aliases ?? Array.Empty<string>(),
                    };
                }
                return result;
            }

            var entries = new CachedEntry[catalog.Entries.Length];
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = catalog.Entries[i];
                entries[i] = new CachedEntry
                {
                    Guid = entry.Guid,
                    Name = entry.Name,
                    Core = entry.Core,
                    Exposure = (int)entry.Exposure,
                    Inputs = FromPorts(entry.Signature.Inputs),
                    Outputs = FromPorts(entry.Signature.Outputs),
                };
            }

            var conversions = new List<CachedConversion>(Conversions.Count);
            foreach (var pair in Conversions)
            {
                conversions.Add(new CachedConversion
                {
                    ProducerType = IndexOfType(pair.Key.Item1),
                    ConsumerType = IndexOfType(pair.Key.Item2),
                    Result = pair.Value,
                });
            }

            return new CachedCatalog
            {
                NodeCount = catalog.NodeCount,
                NodeHash = catalog.Fingerprint,
                TypeKeys = typeKeys.ToArray(),
                Entries = entries,
                Conversions = conversions.ToArray(),
            };
        }

        private static string GetTypeKey(Type type)
        {
            if (type == null)
                return string.Empty;
            if (TypeKeyLookup.TryGetValue(type, out var key))
                return key;
            key = type.AssemblyQualifiedName ?? type.FullName ?? type.Name ?? string.Empty;
            TypeKeyLookup[type] = key;
            return key;
        }

        private static List<RankedHit> BuildSuggestions(SearchRequest request, SearchTicket ticket)
        {
            var context = new MatchQuery(
                request.DraggedType, request.DraggedAliases, request.DraggedFromInput, request.Weights);
            var entries = _catalog.Entries;
            var ranked = new List<RankedHit>();
            for (int i = 0; i < entries.Length; i++)
            {
                if ((i & 63) == 0 && ticket.IsCancelled)
                    return null;
                var entry = entries[i];
                if (entry.Exposure == GH_Exposure.hidden)
                    continue;
                var candidate = MakeProxyRank(entry, null, SuggestionWeight, context);
                if (candidate.HasValue)
                    ranked.Add(candidate.Value);
            }
            return ranked;
        }

        private static List<RankedHit> BuildQuery(SearchRequest request, SearchTicket ticket)
        {
            var context = new MatchQuery(
                request.DraggedType, request.DraggedAliases, request.DraggedFromInput, request.Weights);
            var ranked = new List<RankedHit>();
            if (request.NativeHits != null)
            {
                foreach (var hit in request.NativeHits)
                {
                    if (ticket.IsCancelled)
                        return null;
                    var candidate = RankHit(hit, context);
                    if (candidate.HasValue)
                        ranked.Add(candidate.Value);
                }
            }

            if (!request.Implied)
                AddSearchHits(ranked, request, context, ticket);
            return ranked;
        }

        private static RankedHit? RankHit(NativeHit hit, in MatchQuery query)
        {
            if (hit.Proxy != null)
            {
                var entry = GetEntry(hit.Proxy);
                return entry == null ? (RankedHit?)null : MakeProxyRank(entry, hit.Hit, hit.Weight, query);
            }
            if (hit.Cluster == null)
                return null;

            SocketSignature signature;
            try
            {
                signature = BuildSignature(hit.Cluster);
            }
            catch
            {
                signature = SocketSignature.Empty;
            }
            var match = MatchSignature(signature, query);
            if (match.Compatibility < 2)
                return null;
            return new RankedHit(
                hit.Hit,
                null,
                match.Compatibility,
                false,
                hit.Weight,
                SocketMatching.PriorityWeight(
                    hit.Weight, match.Compatibility, false, match.AliasMatch, query.Weights),
                hit.Cluster.NickName ?? string.Empty);
        }

        private static CatalogEntry GetEntry(IGH_ObjectProxy proxy)
        {
            if (_catalog != null && _catalog.ByGuid.TryGetValue(proxy.Guid, out var entry))
                return entry;
            return CreateEntry(proxy);
        }

        private static RankedHit? MakeProxyRank(
            CatalogEntry entry, object hit, double weight, in MatchQuery query)
        {
            var match = MatchSignature(entry.Signature, query);
            if (match.Compatibility < 2)
                return null;
            return new RankedHit(
                hit,
                entry.Proxy,
                match.Compatibility,
                entry.Core,
                weight,
                SocketMatching.PriorityWeight(
                    weight, match.Compatibility, entry.Core, match.AliasMatch, query.Weights),
                entry.Name);
        }

        private static SocketMatch MatchSignature(SocketSignature signature, in MatchQuery query)
        {
            int bestCompatibility = 0;
            bool bestAliasMatch = false;
            var ports = query.DraggedFromInput ? signature.Outputs : signature.Inputs;
            foreach (var port in ports)
            {
                // Pulling from an input needs a producer, and vice versa.
                int compatibility = query.DraggedFromInput
                    ? SocketMatching.Score(port.Type, query.DraggedType, GenericType, GooConverter)
                    : SocketMatching.Score(query.DraggedType, port.Type, GenericType, GooConverter);
                bool aliasMatch = SocketMatching.AliasMatch(query.DraggedAliases, port.Aliases);
                if (SocketMatching.IsBetter(
                    compatibility,
                    aliasMatch,
                    bestCompatibility,
                    bestAliasMatch,
                    query.Weights))
                {
                    bestCompatibility = compatibility;
                    bestAliasMatch = aliasMatch;
                }
            }
            return new SocketMatch(bestCompatibility, bestAliasMatch);
        }

        private static bool CanConvertGoo(Type producer, Type consumer)
        {
            if (producer == null || consumer == null || producer == consumer)
                return false;
            if (Conversions.TryGetValue((producer, consumer), out bool cached))
                return cached;
            bool converted = GhOps.ComputeGooConversion(producer, consumer);
            Conversions[(producer, consumer)] = converted;
            _conversionsDirty = true;
            return converted;
        }

        private static void AddSearchHits(
            List<RankedHit> ranked, SearchRequest request, in MatchQuery query, SearchTicket ticket)
        {
            string text = (request.Query ?? string.Empty).Trim();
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
            try
            {
                Instances.ComponentServer?.FindObjects(terms, int.MaxValue, ref results, ref weights);
            }
            catch
            {
                return;
            }
            if (results == null)
                return;

            var existing = new HashSet<Guid>();
            if (request.NativeHits != null)
            {
                foreach (var hit in request.NativeHits)
                {
                    if (hit.Proxy != null)
                        existing.Add(hit.Proxy.Guid);
                }
            }

            int limit = request.Limit;
            int worstIndex = ranked.Count >= limit ? WorstIndex(ranked) : -1;
            for (int i = 0; i < results.Length; i++)
            {
                if ((i & 63) == 0 && ticket.IsCancelled)
                    return;
                double weight = weights != null && i < weights.Length ? weights[i] : 0.0;
                if (worstIndex >= 0
                    && SocketMatching.MaximumPriorityWeight(weight, query.Weights)
                        < ranked[worstIndex].Priority)
                    break; // Results are ordered by raw weight; later ones cannot enter the top.

                var proxy = results[i];
                if (proxy == null || existing.Contains(proxy.Guid))
                    continue;

                var entry = GetEntry(proxy);
                if (entry == null)
                    continue;
                var candidate = MakeProxyRank(entry, null, weight, query);
                if (!candidate.HasValue)
                    continue;
                if (worstIndex >= 0 && CompareRank(candidate.Value, ranked[worstIndex]) <= 0)
                    continue;

                existing.Add(proxy.Guid);
                if (worstIndex >= 0)
                {
                    ranked[worstIndex] = candidate.Value;
                    worstIndex = WorstIndex(ranked);
                }
                else
                {
                    ranked.Add(candidate.Value);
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

        private static void SortAndTrim(List<RankedHit> ranked, int limit)
        {
            ranked.Sort((a, b) => CompareRank(b, a));
            if (ranked.Count > limit)
                ranked.RemoveRange(limit, ranked.Count - limit);
        }
    }
}
