// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Threading;
using Grasshopper;
using Grasshopper.GUI.Canvas;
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
        double Weight,
        SocketSignature Signature);

    internal readonly record struct ClusterCandidate(
        GH_Cluster Cluster, string NickName, SocketSignature Signature);

    internal sealed class SearchRequest
    {
        public bool Suggestions;
        public Type DraggedType;
        public string[] DraggedAliases;
        public bool DraggedFromInput;
        public SocketRankingWeights Weights;
        public int Limit;
        public string Query;
        public bool NativeHandlerSuppressed;
        public ClusterCandidate[] Clusters;
        public IGH_DocumentObject ImpliedObject;
        public IGH_ObjectProxy ImpliedProxy;
        public bool Implied;
        public NativeHit[] NativeHits;
    }

    internal sealed class SearchResult
    {
        public RankedHit[] Hits;
        public IGH_DocumentObject Implied;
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
    /// Search engine. The catalog is loaded or built synchronously on the UI thread
    /// during Grasshopper startup and is immutable afterwards. A single low-priority
    /// worker runs ranking and wire-drag prefetching off the UI thread and persists
    /// compatibility results to the index file.
    /// </summary>
    internal static class SearchEngine
    {
        private static readonly Type GenericType = typeof(IGH_Goo);
        private static readonly Func<Type, Type, bool> GooConverter = CanConvertGoo;
        private const double SuggestionWeight = 1.0;
        private const int PreparedLimit = 64;

        private static readonly object StartLock = new object();
        private static readonly object QueueLock = new object();
        private static readonly Queue<Action> Commands = new Queue<Action>();
        private static readonly AutoResetEvent CommandSignal = new AutoResetEvent(false);
        private static Thread _worker;

        // Catalog and worker-thread-only state.
        private static SearchCatalog _catalog;
        private static readonly Dictionary<(Type, Type), bool> Conversions =
            new Dictionary<(Type, Type), bool>();
        private static bool _snapshotDirty;
        private static bool _initialized;
        private static GH_Canvas _uiCanvas;

        // Cross-thread state: worker writes, UI reads without locks.
        private static PreparedMap _prepared;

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
            public ulong InstallIdentity;
            public CatalogEntry[] Entries;
            public Dictionary<Guid, CatalogEntry> ByGuid;
        }

        private sealed class PreparedKey : IEquatable<PreparedKey>
        {
            private readonly Type _draggedType;
            private readonly string[] _draggedAliases;
            private readonly bool _draggedFromInput;
            private readonly SocketRankingWeights _weights;
            private readonly int _limit;

            public PreparedKey(
                Type draggedType,
                string[] draggedAliases,
                bool draggedFromInput,
                SocketRankingWeights weights,
                int limit)
            {
                _draggedType = draggedType;
                _draggedAliases = draggedAliases == null
                    ? Array.Empty<string>()
                    : (string[])draggedAliases.Clone();
                _draggedFromInput = draggedFromInput;
                _weights = weights;
                _limit = limit;
            }

            public bool Equals(PreparedKey other)
            {
                if (other == null)
                    return false;
                if (!Equals(_draggedType, other._draggedType)
                    || _draggedFromInput != other._draggedFromInput
                    || !_weights.Equals(other._weights)
                    || _limit != other._limit
                    || _draggedAliases.Length != other._draggedAliases.Length)
                    return false;
                for (int i = 0; i < _draggedAliases.Length; i++)
                {
                    if (!string.Equals(
                        _draggedAliases[i], other._draggedAliases[i], StringComparison.Ordinal))
                        return false;
                }
                return true;
            }

            public override bool Equals(object obj) => Equals(obj as PreparedKey);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = 17;
                    hash = hash * 31 + (_draggedType?.GetHashCode() ?? 0);
                    hash = hash * 31 + _draggedFromInput.GetHashCode();
                    hash = hash * 31 + _weights.GetHashCode();
                    hash = hash * 31 + _limit;
                    hash = hash * 31 + _draggedAliases.Length;
                    for (int i = 0; i < _draggedAliases.Length; i++)
                    {
                        hash = hash * 31 + (_draggedAliases[i] == null
                            ? 0
                            : StringComparer.Ordinal.GetHashCode(_draggedAliases[i]));
                    }
                    return hash;
                }
            }
        }

        private sealed class PreparedMap
        {
            public readonly Dictionary<PreparedKey, RankedHit[]> Hits;
            public readonly List<PreparedKey> Order;

            public PreparedMap(
                Dictionary<PreparedKey, RankedHit[]> hits,
                List<PreparedKey> order)
            {
                Hits = hits;
                Order = order;
            }
        }

        private readonly record struct MatchQuery(
            Type DraggedType,
            string[] DraggedAliases,
            bool DraggedFromInput,
            SocketRankingWeights Weights);

        private readonly record struct SocketMatch(int Compatibility, bool AliasMatch);

        /// <summary>
        /// Validates a saved index quickly on the UI thread, then loads and maps it on
        /// the background worker. Returns false while the component server is still
        /// loading or has no proxies so the caller can retry on the next canvas paint.
        /// A missing/changed index is rebuilt synchronously (accepted startup freeze).
        /// </summary>
        public static bool Initialize(GH_Canvas canvas)
        {
            if (_initialized)
                return true;
            try
            {
                if (!Instances.IsComponentServer)
                    return false;
                var server = Instances.ComponentServer;
                if (server == null || server.IsLoading)
                    return false;

                var proxyMap = SnapshotProxies();
                if (proxyMap == null || proxyMap.Count == 0)
                    return false;
                var ordered = OrderProxies(proxyMap);
                if (ordered.Length == 0)
                    return false;

                Volatile.Write(ref _uiCanvas, canvas);
                ulong identity = SearchIndexStore.ComputeInstallIdentity(ordered);
                if (SearchIndexStore.TryReadIdentity(out ulong saved) && saved == identity)
                {
                    _initialized = true;
                    EnsureWorkerStarted();
                    Enqueue(() => LoadCatalogOnWorker(ordered, identity));
                    return true;
                }

                BuildCatalogSynchronously(ordered, identity);
                _initialized = true;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void BuildCatalogSynchronously(
            IGH_ObjectProxy[] ordered, ulong identity)
        {
            Conversions.Clear();
            var coreByLibrary = new Dictionary<Guid, bool>();
            var entries = new CatalogEntry[ordered.Length];
            var byGuid = new Dictionary<Guid, CatalogEntry>(ordered.Length);
            for (int i = 0; i < ordered.Length; i++)
            {
                var proxy = ordered[i];
                CatalogEntry entry;
                try
                {
                    entry = CreateEntry(proxy, coreByLibrary);
                }
                catch
                {
                    entry = new CatalogEntry
                    {
                        Guid = SafeGuid(proxy),
                        Proxy = proxy,
                        Name = string.Empty,
                        Core = false,
                        Exposure = GH_Exposure.hidden,
                        Signature = SocketSignature.Empty,
                    };
                }
                entries[i] = entry;
                if (entry != null && !byGuid.ContainsKey(entry.Guid))
                    byGuid[entry.Guid] = entry;
            }

            Volatile.Write(ref _prepared, (PreparedMap)null);
            Volatile.Write(ref _catalog, new SearchCatalog
            {
                InstallIdentity = identity,
                Entries = entries,
                ByGuid = byGuid,
            });
            _snapshotDirty = true;
            SaveSnapshotIfDirty();
        }

        private static void LoadCatalogOnWorker(
            IGH_ObjectProxy[] ordered, ulong identity)
        {
            try
            {
                if (TryLoadCatalog(identity, ordered, out var loaded, out var loadedConversions))
                {
                    Conversions.Clear();
                    if (loadedConversions != null)
                    {
                        foreach (var pair in loadedConversions)
                            Conversions[pair.Key] = pair.Value;
                    }
                    _snapshotDirty = false;
                    Volatile.Write(ref _prepared, (PreparedMap)null);
                    Volatile.Write(ref _catalog, loaded);
                    return;
                }
            }
            catch
            {
            }

            // Header matched but the body is corrupt or no longer resolvable: rebuild
            // synchronously on the UI thread (same accepted startup freeze).
            var canvas = Volatile.Read(ref _uiCanvas);
            if (canvas == null || canvas.IsDisposed)
            {
                SearchIndexStore.DeleteBestEffort();
                return;
            }
            using (var done = new ManualResetEventSlim(false))
            {
                try
                {
                    canvas.BeginInvoke((Action)(() =>
                    {
                        try
                        {
                            if (_catalog == null)
                                BuildCatalogSynchronously(ordered, identity);
                        }
                        catch
                        {
                        }
                        finally
                        {
                            done.Set();
                        }
                    }));
                    done.Wait();
                }
                catch
                {
                    SearchIndexStore.DeleteBestEffort();
                }
            }
        }

        private static void EnsureWorkerStarted()
        {
            if (Volatile.Read(ref _worker) != null)
                return;
            lock (StartLock)
            {
                if (_worker != null)
                    return;
                var thread = new Thread(WorkerLoop)
                {
                    IsBackground = true,
                    Name = "Blendify search",
                    Priority = ThreadPriority.BelowNormal,
                };
                _worker = thread;
                thread.Start();
            }
        }

        /// <summary>
        /// Queues a search request. The callback runs once on the worker thread with the
        /// final result and never runs for a cancelled ticket.
        /// </summary>
        public static void Submit(SearchRequest request, SearchTicket ticket, Action<SearchResult> completed)
        {
            if (request == null || ticket == null || completed == null || ticket.IsCancelled)
                return;
            EnsureWorkerStarted();
            Enqueue(() => HandleSubmit(request, ticket, completed));
        }

        /// <summary>
        /// Captures the wire context on the UI thread and queues a suggestion prefetch
        /// for the background worker.
        /// </summary>
        public static void PrefetchSuggestions(IGH_Param dragged, bool draggedFromInput)
        {
            if (dragged == null)
                return;

            Type draggedType;
            string[] draggedAliases;
            SocketRankingWeights weights;
            int limit;
            try
            {
                draggedType = dragged.Type;
                draggedAliases = GhOps.SocketAliases(dragged);
                weights = BlendifySettings.Current.Ranking;
                limit = ClampLimit(CentralSettings.CanvasMaxSearchResults);
            }
            catch
            {
                return;
            }
            draggedAliases = draggedAliases == null
                ? Array.Empty<string>()
                : (string[])draggedAliases.Clone();

            EnsureWorkerStarted();
            Enqueue(() => HandlePrefetch(draggedType, draggedAliases, draggedFromInput, weights, limit));
        }

        /// <summary>
        /// Lock-free UI read of a prepared suggestion array.
        /// </summary>
        public static bool TryGetPreparedSuggestions(
            Type draggedType,
            string[] draggedAliases,
            bool draggedFromInput,
            SocketRankingWeights weights,
            int limit,
            out RankedHit[] hits)
        {
            hits = null;
            var map = Volatile.Read(ref _prepared);
            if (map == null)
                return false;
            var key = new PreparedKey(
                draggedType, draggedAliases, draggedFromInput, weights, ClampLimit(limit));
            if (!map.Hits.TryGetValue(key, out var prepared))
                return false;
            hits = prepared;
            return true;
        }

        private static int ClampLimit(int limit) => Math.Min(Math.Max(limit, 3), 30);

        private static void Enqueue(Action command)
        {
            lock (QueueLock)
                Commands.Enqueue(command);
            CommandSignal.Set();
        }

        private static bool ProcessCommands()
        {
            bool processed = false;
            while (true)
            {
                Action command;
                lock (QueueLock)
                {
                    if (Commands.Count == 0)
                        break;
                    command = Commands.Dequeue();
                }
                processed = true;
                try
                {
                    command();
                }
                catch
                {
                }
            }
            return processed;
        }

        private static void WorkerLoop()
        {
            while (true)
            {
                try
                {
                    if (!ProcessCommands())
                        CommandSignal.WaitOne();
                }
                catch
                {
                    Thread.Sleep(25);
                }
            }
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
                    if (proxy == null)
                        continue;
                    Guid guid;
                    try
                    {
                        guid = proxy.Guid;
                    }
                    catch
                    {
                        continue;
                    }
                    if (!map.ContainsKey(guid))
                        map.Add(guid, proxy);
                }
                return map;
            }
            catch
            {
                return null;
            }
        }

        private static IGH_ObjectProxy[] OrderProxies(Dictionary<Guid, IGH_ObjectProxy> proxyMap)
        {
            var visible = new List<IGH_ObjectProxy>(proxyMap.Count);
            var hidden = new List<IGH_ObjectProxy>();
            foreach (var proxy in proxyMap.Values)
            {
                bool isHidden;
                try
                {
                    isHidden = proxy.Exposure == GH_Exposure.hidden;
                }
                catch
                {
                    isHidden = true;
                }
                if (isHidden)
                    hidden.Add(proxy);
                else
                    visible.Add(proxy);
            }

            Comparison<IGH_ObjectProxy> byGuid = (a, b) => SafeGuid(a).CompareTo(SafeGuid(b));
            visible.Sort(byGuid);
            hidden.Sort(byGuid);
            visible.AddRange(hidden);
            return visible.ToArray();
        }

        private static Guid SafeGuid(IGH_ObjectProxy proxy)
        {
            if (proxy == null)
                return Guid.Empty;
            try
            {
                return proxy.Guid;
            }
            catch
            {
                return Guid.Empty;
            }
        }

        private static bool TryLoadCatalog(
            ulong identity,
            IGH_ObjectProxy[] ordered,
            out SearchCatalog catalog,
            out Dictionary<(Type, Type), bool> conversions)
        {
            catalog = null;
            conversions = null;
            try
            {
                if (!SearchIndexStore.TryLoad(out var snapshot) || snapshot == null)
                    return false;
                if (snapshot.InstallIdentity != identity)
                    return false;
                if (snapshot.Entries == null || snapshot.Entries.Length != ordered.Length)
                    return false;
                for (int i = 0; i < ordered.Length; i++)
                {
                    if (snapshot.Entries[i] == null
                        || snapshot.Entries[i].Guid != SafeGuid(ordered[i]))
                        return false;
                }
                if (!SearchIndexStore.TryResolveTypes(snapshot.TypeKeys, out var types))
                    return false;

                var entries = new CatalogEntry[ordered.Length];
                var byGuid = new Dictionary<Guid, CatalogEntry>(ordered.Length);
                for (int i = 0; i < ordered.Length; i++)
                {
                    var saved = snapshot.Entries[i];
                    var proxy = ordered[i];
                    var inputs = ToPorts(saved.Inputs, types);
                    var outputs = ToPorts(saved.Outputs, types);
                    if (inputs == null || outputs == null)
                        return false;
                    var entry = new CatalogEntry
                    {
                        Guid = saved.Guid,
                        Proxy = proxy,
                        Name = saved.Name ?? string.Empty,
                        Core = saved.CoreLibrary,
                        Exposure = (GH_Exposure)saved.Exposure,
                        Signature = new SocketSignature(inputs, outputs),
                    };
                    entries[i] = entry;
                    byGuid.Add(entry.Guid, entry);
                }

                var loadedConversions = new Dictionary<(Type, Type), bool>();
                LoadConversions(snapshot, types, loadedConversions);
                catalog = new SearchCatalog
                {
                    InstallIdentity = identity,
                    Entries = entries,
                    ByGuid = byGuid,
                };
                conversions = loadedConversions;
                return true;
            }
            catch
            {
                catalog = null;
                conversions = null;
                return false;
            }
        }

        private static SocketPort[] ToPorts(SearchIndexPort[] ports, Type[] types)
        {
            if (ports == null || ports.Length == 0)
                return Array.Empty<SocketPort>();
            if (types == null)
                return null;
            var result = new SocketPort[ports.Length];
            for (int i = 0; i < result.Length; i++)
            {
                var port = ports[i];
                if (port == null || port.TypeIndex < 0 || port.TypeIndex >= types.Length)
                    return null;
                result[i] = new SocketPort(
                    types[port.TypeIndex],
                    port.Aliases ?? Array.Empty<string>());
            }
            return result;
        }

        private static void LoadConversions(
            SearchIndexSnapshot snapshot,
            Type[] types,
            Dictionary<(Type, Type), bool> conversions)
        {
            conversions.Clear();
            var records = snapshot.Compatibility;
            if (records == null || types == null)
                return;
            foreach (var record in records)
            {
                if (record == null)
                    continue;
                if (record.ProducerType < 0 || record.ProducerType >= types.Length
                    || record.ConsumerType < 0 || record.ConsumerType >= types.Length)
                    continue;
                Type producer = types[record.ProducerType];
                Type consumer = types[record.ConsumerType];
                if (producer == null || consumer == null)
                    continue;
                conversions[(producer, consumer)] = record.Result;
            }
        }

        private static CatalogEntry CreateEntry(
            IGH_ObjectProxy proxy, Dictionary<Guid, bool> coreByLibrary)
        {
            Guid guid = Guid.Empty;
            string name = string.Empty;
            bool core = false;
            GH_Exposure exposure = GH_Exposure.hidden;
            SocketSignature signature = SocketSignature.Empty;
            if (proxy == null)
            {
                return new CatalogEntry
                {
                    Guid = guid,
                    Proxy = proxy,
                    Name = name,
                    Core = core,
                    Exposure = exposure,
                    Signature = signature,
                };
            }

            try
            {
                guid = proxy.Guid;
            }
            catch
            {
            }
            try
            {
                name = proxy.Desc?.Name ?? string.Empty;
            }
            catch
            {
            }
            try
            {
                exposure = proxy.Exposure;
            }
            catch
            {
            }
            try
            {
                Guid libraryGuid = proxy.LibraryGuid;
                if (coreByLibrary == null || !coreByLibrary.TryGetValue(libraryGuid, out core))
                {
                    core = Instances.ComponentServer?.FindAssembly(libraryGuid)?.IsCoreLibrary == true;
                    if (coreByLibrary != null)
                        coreByLibrary[libraryGuid] = core;
                }
            }
            catch
            {
            }
            try
            {
                IGH_DocumentObject instance = proxy.CreateInstance();
                if (instance != null)
                    signature = BuildSocketSignature(instance);
            }
            catch
            {
            }

            return new CatalogEntry
            {
                Guid = guid,
                Proxy = proxy,
                Name = name,
                Core = core,
                Exposure = exposure,
                Signature = signature,
            };
        }

        internal static SocketSignature BuildSocketSignature(IGH_DocumentObject obj)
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

        private static CatalogEntry GetEntry(IGH_ObjectProxy proxy)
        {
            if (proxy == null)
                return null;
            Guid guid;
            try
            {
                guid = proxy.Guid;
            }
            catch
            {
                return null;
            }
            var catalog = _catalog;
            if (catalog == null || !catalog.ByGuid.TryGetValue(guid, out var entry))
                return null;
            return entry;
        }

        private static void HandleSubmit(
            SearchRequest request, SearchTicket ticket, Action<SearchResult> completed)
        {
            if (request == null || ticket == null || completed == null)
                return;
            try
            {
                if (ticket.IsCancelled)
                    return;
                SearchResult result = null;
                try
                {
                    result = Evaluate(request, ticket);
                }
                catch
                {
                    result = null;
                }
                if (ticket.IsCancelled)
                    return;
                Deliver(completed, ticket, result);
            }
            finally
            {
                SaveSnapshotIfDirty();
            }
        }

        private static void Deliver(
            Action<SearchResult> completed, SearchTicket ticket, SearchResult result)
        {
            if (ticket != null && ticket.IsCancelled)
                return;
            try
            {
                completed?.Invoke(result);
            }
            catch
            {
            }
        }

        private static void HandlePrefetch(
            Type draggedType,
            string[] draggedAliases,
            bool draggedFromInput,
            SocketRankingWeights weights,
            int limit)
        {
            try
            {
                var catalog = _catalog;
                if (catalog == null)
                    return;
                var key = new PreparedKey(
                    draggedType, draggedAliases, draggedFromInput, weights, limit);
                if (HasPrepared(key))
                    return;

                var request = new SearchRequest
                {
                    Suggestions = true,
                    DraggedType = draggedType,
                    DraggedAliases = draggedAliases,
                    DraggedFromInput = draggedFromInput,
                    Weights = weights,
                    Limit = limit,
                };
                var ticket = new SearchTicket();
                RankedHit[] hits = null;
                try
                {
                    var ranked = BuildSuggestions(request, ticket);
                    if (ranked != null)
                    {
                        SortAndTrim(ranked, limit);
                        hits = ranked.ToArray();
                    }
                }
                catch
                {
                    hits = null;
                }
                if (hits != null)
                    StorePrepared(key, hits);
            }
            finally
            {
                SaveSnapshotIfDirty();
            }
        }

        private static bool HasPrepared(PreparedKey key)
        {
            var map = Volatile.Read(ref _prepared);
            return map != null && map.Hits.ContainsKey(key);
        }

        private static void StorePrepared(PreparedKey key, RankedHit[] hits)
        {
            var current = Volatile.Read(ref _prepared);
            Dictionary<PreparedKey, RankedHit[]> map;
            List<PreparedKey> order;
            if (current != null)
            {
                map = new Dictionary<PreparedKey, RankedHit[]>(current.Hits, current.Hits.Comparer);
                order = new List<PreparedKey>(current.Order);
                if (map.ContainsKey(key))
                {
                    map[key] = hits;
                }
                else
                {
                    if (map.Count >= PreparedLimit)
                    {
                        var oldest = order[0];
                        order.RemoveAt(0);
                        map.Remove(oldest);
                    }
                    map.Add(key, hits);
                    order.Add(key);
                }
            }
            else
            {
                map = new Dictionary<PreparedKey, RankedHit[]>();
                map.Add(key, hits);
                order = new List<PreparedKey> { key };
            }
            Volatile.Write(
                ref _prepared,
                new PreparedMap(map, order));
        }

        private static void SaveSnapshotIfDirty()
        {
            var catalog = _catalog;
            if (catalog == null || !_snapshotDirty)
                return;
            try
            {
                var snapshot = BuildSnapshot(catalog);
                if (snapshot != null && SearchIndexStore.TrySave(snapshot))
                    _snapshotDirty = false;
            }
            catch
            {
            }
        }

        private static SearchIndexSnapshot BuildSnapshot(SearchCatalog catalog)
        {
            if (catalog == null || catalog.Entries == null)
                return null;

            var typeKeys = new List<string>();
            var typeIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            int IndexOfType(Type type)
            {
                string key = SearchIndexStore.TypeKey(type);
                if (key == null)
                    key = string.Empty;
                if (!typeIndex.TryGetValue(key, out int index))
                {
                    index = typeKeys.Count;
                    typeKeys.Add(key);
                    typeIndex.Add(key, index);
                }
                return index;
            }

            SearchIndexPort[] FromPorts(SocketPort[] ports)
            {
                if (ports == null || ports.Length == 0)
                    return Array.Empty<SearchIndexPort>();
                var result = new SearchIndexPort[ports.Length];
                for (int i = 0; i < ports.Length; i++)
                {
                    var port = ports[i];
                    result[i] = new SearchIndexPort
                    {
                        TypeIndex = IndexOfType(port.Type),
                        Aliases = port.Aliases ?? Array.Empty<string>(),
                    };
                }
                return result;
            }

            var entries = new SearchIndexEntry[catalog.Entries.Length];
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = catalog.Entries[i];
                if (entry == null)
                    return null;
                entries[i] = new SearchIndexEntry
                {
                    Guid = entry.Guid,
                    Name = entry.Name ?? string.Empty,
                    CoreLibrary = entry.Core,
                    Exposure = (int)entry.Exposure,
                    Inputs = FromPorts(entry.Signature.Inputs),
                    Outputs = FromPorts(entry.Signature.Outputs),
                };
            }

            var compatibility = new List<SearchCompatibilityRecord>(Conversions.Count);
            foreach (var pair in Conversions)
            {
                compatibility.Add(new SearchCompatibilityRecord
                {
                    ProducerType = IndexOfType(pair.Key.Item1),
                    ConsumerType = IndexOfType(pair.Key.Item2),
                    Result = pair.Value,
                });
            }

            return new SearchIndexSnapshot
            {
                InstallIdentity = catalog.InstallIdentity,
                TypeKeys = typeKeys.ToArray(),
                Entries = entries,
                Compatibility = compatibility.ToArray(),
            };
        }

        private static SearchResult Evaluate(SearchRequest request, SearchTicket ticket)
        {
            if (request.Suggestions)
            {
                var ranked = BuildSuggestions(request, ticket);
                if (ranked == null)
                    return null;
                SortAndTrim(ranked, request.Limit);
                return new SearchResult
                {
                    Hits = ranked.ToArray(),
                    Implied = null,
                };
            }
            if (request.NativeHandlerSuppressed)
                return BuildSuppressedQuery(request, ticket);

            var fallback = BuildQuery(request, ticket);
            if (fallback == null)
                return null;
            SortAndTrim(fallback, request.Limit);
            return new SearchResult
            {
                Hits = fallback.ToArray(),
                Implied = null,
            };
        }

        private static List<RankedHit> BuildSuggestions(SearchRequest request, SearchTicket ticket)
        {
            var context = new MatchQuery(
                request.DraggedType, request.DraggedAliases, request.DraggedFromInput, request.Weights);
            var ranked = new List<RankedHit>();
            var catalog = _catalog;
            if (catalog == null || catalog.Entries == null)
                return ranked;
            for (int i = 0; i < catalog.Entries.Length; i++)
            {
                if ((i & 63) == 0 && ticket.IsCancelled)
                    return null;
                var entry = catalog.Entries[i];
                if (entry == null || entry.Exposure == GH_Exposure.hidden)
                    continue;
                var candidate = MakeProxyRank(entry, null, SuggestionWeight, context, true);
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
            var existing = new HashSet<Guid>();
            if (request.NativeHits != null)
            {
                foreach (var hit in request.NativeHits)
                {
                    if (ticket.IsCancelled)
                        return null;
                    if (hit.Proxy != null)
                        existing.Add(hit.Proxy.Guid);
                    var candidate = RankHit(hit, context);
                    if (candidate.HasValue)
                        ranked.Add(candidate.Value);
                }
            }

            if (!request.Implied)
                AddSearchHits(ranked, request, context, ticket, existing);
            return ranked;
        }

        private static SearchResult BuildSuppressedQuery(
            SearchRequest request, SearchTicket ticket)
        {
            string text = (request.Query ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                return new SearchResult
                {
                    Hits = Array.Empty<RankedHit>(),
                    Implied = null,
                };
            }
            if (ticket.IsCancelled)
                return null;

            var context = new MatchQuery(
                request.DraggedType, request.DraggedAliases, request.DraggedFromInput, request.Weights);

            IGH_DocumentObject implied = request.ImpliedObject;
            IGH_ObjectProxy impliedProxy = request.ImpliedProxy;
            if (implied != null)
            {
                var ranked = new List<RankedHit>();
                if (impliedProxy != null)
                {
                    var candidate = RankHit(
                        new NativeHit(
                            null, impliedProxy, null, int.MaxValue, SocketSignature.Empty),
                        context);
                    if (candidate.HasValue)
                        ranked.Add(candidate.Value);
                }
                SortAndTrim(ranked, request.Limit);
                return new SearchResult
                {
                    Hits = ranked.ToArray(),
                    Implied = implied,
                };
            }

            if (ticket.IsCancelled)
                return null;

            int equals = text.IndexOf('=');
            if (equals > 0)
                text = text.Substring(0, equals);
            var terms = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (terms.Length == 0)
            {
                return new SearchResult
                {
                    Hits = Array.Empty<RankedHit>(),
                    Implied = null,
                };
            }

            var nativeHits = new List<NativeHit>();
            var existing = new HashSet<Guid>();

            IGH_ObjectProxy[] results = null;
            double[] weights = null;
            try
            {
                Instances.ComponentServer?.FindObjects(terms, request.Limit, ref results, ref weights);
            }
            catch
            {
                results = null;
                weights = null;
            }
            if (results != null)
            {
                for (int i = 0; i < results.Length; i++)
                {
                    if ((i & 63) == 0 && ticket.IsCancelled)
                        return null;
                    var proxy = results[i];
                    if (proxy == null)
                        continue;
                    double weight = weights != null && i < weights.Length ? weights[i] : 0.0;
                    nativeHits.Add(new NativeHit(
                        null, proxy, null, weight, SocketSignature.Empty));
                }
            }

            var clusters = request.Clusters;
            if (clusters != null)
            {
                for (int c = 0; c < clusters.Length; c++)
                {
                    if (ticket.IsCancelled)
                        return null;
                    var candidate = clusters[c];
                    if (candidate.Cluster == null)
                        continue;
                    string nickname = candidate.NickName ?? string.Empty;
                    int clusterWeight = 0;
                    for (int t = 0; t < terms.Length; t++)
                    {
                        int raw = 0;
                        try
                        {
                            raw = GH_StringMatcher.ComputeWeight(
                                nickname, text, StringComparison.OrdinalIgnoreCase);
                        }
                        catch
                        {
                            raw = 0;
                        }
                        clusterWeight += 10 * raw;
                        nativeHits.Add(new NativeHit(
                            null, null, candidate.Cluster, clusterWeight, candidate.Signature));
                    }
                }
            }

            SortNativeHitsStableDescending(nativeHits);
            TrimNativeHits(nativeHits, request.Limit);
            for (int i = 0; i < nativeHits.Count; i++)
            {
                if (nativeHits[i].Proxy != null)
                    existing.Add(nativeHits[i].Proxy.Guid);
            }

            var rankedHits = new List<RankedHit>();
            for (int i = 0; i < nativeHits.Count; i++)
            {
                if (ticket.IsCancelled)
                    return null;
                var candidate = RankHit(nativeHits[i], context);
                if (candidate.HasValue)
                    rankedHits.Add(candidate.Value);
            }

            AddSearchHits(rankedHits, request, context, ticket, existing);
            SortAndTrim(rankedHits, request.Limit);
            return new SearchResult
            {
                Hits = rankedHits.ToArray(),
                Implied = null,
            };
        }

        private static void SortNativeHitsStableDescending(List<NativeHit> hits)
        {
            if (hits.Count < 2)
                return;
            var indexed = new List<(NativeHit Hit, int Index)>(hits.Count);
            for (int i = 0; i < hits.Count; i++)
                indexed.Add((hits[i], i));
            indexed.Sort((a, b) =>
            {
                int result = b.Hit.Weight.CompareTo(a.Hit.Weight);
                return result != 0 ? result : a.Index.CompareTo(b.Index);
            });
            for (int i = 0; i < hits.Count; i++)
                hits[i] = indexed[i].Hit;
        }

        private static void TrimNativeHits(List<NativeHit> hits, int limit)
        {
            if (limit < 0)
                limit = 0;
            if (hits.Count > limit)
                hits.RemoveRange(limit, hits.Count - limit);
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

            SocketSignature signature =
                hit.Signature.Inputs == null || hit.Signature.Outputs == null
                    ? SocketSignature.Empty
                    : hit.Signature;
            var match = MatchSignature(signature, query);
            object hitObject = hit.Hit;
            if (hitObject == null)
            {
                try
                {
                    hitObject = PopupBridge.Current?.CreateClusterHit(hit.Weight, hit.Cluster);
                }
                catch
                {
                    hitObject = null;
                }
                if (hitObject == null)
                    return null;
            }
            string clusterName = string.Empty;
            try
            {
                clusterName = hit.Cluster.NickName ?? string.Empty;
            }
            catch
            {
            }
            return new RankedHit(
                hitObject,
                null,
                match.Compatibility,
                false,
                hit.Weight,
                SocketMatching.PriorityWeight(
                    hit.Weight, match.Compatibility, false, match.AliasMatch, query.Weights),
                clusterName);
        }

        private static RankedHit? MakeProxyRank(
            CatalogEntry entry, object hit, double weight, in MatchQuery query,
            bool compatibleOnly = false)
        {
            var match = MatchSignature(entry.Signature, query);
            if (compatibleOnly && match.Compatibility < 2)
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
            _snapshotDirty = true;
            return converted;
        }

        private static void AddSearchHits(
            List<RankedHit> ranked,
            SearchRequest request,
            in MatchQuery query,
            SearchTicket ticket,
            HashSet<Guid> existing)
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
            if (existing == null)
                existing = new HashSet<Guid>();

            int limit = request.Limit;
            if (limit <= 0)
                return;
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
            if (limit < 0)
                limit = 0;
            if (ranked.Count > limit)
                ranked.RemoveRange(limit, ranked.Count - limit);
        }
    }
}
