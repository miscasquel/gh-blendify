// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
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
        public bool IsComplete;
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
    /// Background search index. A single low-priority worker owns the catalog state,
    /// ranking, compatibility results and index file IO. Proxy construction is posted
    /// to the UI thread in short slices so component constructors run on Grasshopper's
    /// expected thread without blocking input; the UI reads prepared suggestions and
    /// otherwise only submits requests and applies their small results.
    /// </summary>
    internal static class SearchEngine
    {
        private static readonly Type GenericType = typeof(IGH_Goo);
        private static readonly Func<Type, Type, bool> GooConverter = CanConvertGoo;
        private const double SuggestionWeight = 1.0;
        private const int BatchSize = 64;
        private const int UiBatchBudgetMs = 6;
        private const int PreparedLimit = 64;

        private static readonly object StartLock = new object();
        private static readonly object QueueLock = new object();
        private static readonly Queue<Action> Commands = new Queue<Action>();
        private static readonly AutoResetEvent CommandSignal = new AutoResetEvent(false);
        private static Thread _worker;
        private static Func<Action, bool> _uiDispatcher;

        // Worker-thread-only state.
        private static SearchCatalog _catalog;
        private static readonly Dictionary<(Type, Type), bool> Conversions =
            new Dictionary<(Type, Type), bool>();
        private static readonly Dictionary<Guid, bool> CoreByLibrary = new Dictionary<Guid, bool>();
        private static readonly List<LiveRequest> LiveRequests = new List<LiveRequest>();
        private static bool _snapshotDirty;

        // Cross-thread state: worker writes, UI reads without locks.
        private static int _generation;
        private static PreparedMap _prepared;
        private static int _indexReady;
        private static long _nextSaveAttemptTicks;
        private static DateTime _nextLiveUpdateUtc;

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
            public IGH_ObjectProxy[] OrderedProxies;
            public CatalogEntry[] Entries;
            public Dictionary<Guid, CatalogEntry> ByGuid;
            public int BuiltCount;
            public bool Complete;
        }

        private sealed class LiveRequest
        {
            public readonly SearchRequest Request;
            public readonly SearchTicket Ticket;
            public readonly Action<SearchResult> Completed;

            public LiveRequest(SearchRequest request, SearchTicket ticket, Action<SearchResult> completed)
            {
                Request = request;
                Ticket = ticket;
                Completed = completed;
            }
        }

        private sealed class PreparedKey : IEquatable<PreparedKey>
        {
            private readonly Type _draggedType;
            private readonly string[] _draggedAliases;
            private readonly bool _draggedFromInput;
            private readonly SocketRankingWeights _weights;
            private readonly int _limit;
            private readonly int _generation;

            public int Generation => _generation;

            public PreparedKey(
                Type draggedType,
                string[] draggedAliases,
                bool draggedFromInput,
                SocketRankingWeights weights,
                int limit,
                int generation)
            {
                _draggedType = draggedType;
                _draggedAliases = draggedAliases == null
                    ? Array.Empty<string>()
                    : (string[])draggedAliases.Clone();
                _draggedFromInput = draggedFromInput;
                _weights = weights;
                _limit = limit;
                _generation = generation;
            }

            public bool Equals(PreparedKey other)
            {
                if (other == null)
                    return false;
                if (!Equals(_draggedType, other._draggedType)
                    || _draggedFromInput != other._draggedFromInput
                    || !_weights.Equals(other._weights)
                    || _limit != other._limit
                    || _generation != other._generation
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
                    hash = hash * 31 + _generation;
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
            public readonly int Generation;
            public readonly Dictionary<PreparedKey, RankedHit[]> Hits;
            public readonly List<PreparedKey> Order;

            public PreparedMap(
                int generation,
                Dictionary<PreparedKey, RankedHit[]> hits,
                List<PreparedKey> order)
            {
                Generation = generation;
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

        /// <summary>Starts the background search worker once; safe to call repeatedly.</summary>
        public static void EnsureStarted()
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
        /// Registers the UI-thread message pump used to construct proxies safely in
        /// short slices. The dispatcher returns false if the UI cannot accept work.
        /// Must be called on the UI thread.
        /// </summary>
        public static void SetUiDispatcher(Func<Action, bool> dispatcher)
        {
            if (dispatcher == null)
                return;
            Volatile.Write(ref _uiDispatcher, dispatcher);
            CommandSignal.Set();
        }

        /// <summary>
        /// Queues a search request. The callback runs on the worker thread, receives
        /// progressive results while the index is incomplete, and never runs for a
        /// cancelled ticket.
        /// </summary>
        public static void Submit(SearchRequest request, SearchTicket ticket, Action<SearchResult> completed)
        {
            if (request == null || ticket == null || completed == null || ticket.IsCancelled)
                return;
            EnsureStarted();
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

            EnsureStarted();
            Enqueue(() => HandlePrefetch(draggedType, draggedAliases, draggedFromInput, weights, limit));
        }

        /// <summary>
        /// Lock-free UI read of a prepared suggestion array for the current index generation.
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
            int generation = Volatile.Read(ref _generation);
            var map = Volatile.Read(ref _prepared);
            if (map == null || map.Generation != generation)
                return false;
            var key = new PreparedKey(
                draggedType, draggedAliases, draggedFromInput, weights, ClampLimit(limit), generation);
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
            WaitForComponentServer();
            while (true)
            {
                try
                {
                    if (_catalog == null)
                    {
                        InitializeIndex();
                        UpdateLiveRequests();
                    }

                    bool processed = ProcessCommands();
                    var catalog = _catalog;
                    if (catalog == null)
                        continue;
                    if (!catalog.Complete)
                    {
                        if (BuildBatch())
                        {
                            ProcessCommands();
                            if (catalog.Complete || DateTime.UtcNow >= _nextLiveUpdateUtc)
                            {
                                UpdateLiveRequests();
                                _nextLiveUpdateUtc = DateTime.UtcNow.AddMilliseconds(200);
                            }
                            SaveSnapshotIfDirty();
                        }
                        else
                        {
                            CommandSignal.WaitOne(25);
                        }
                        continue;
                    }

                    if (!processed)
                        CommandSignal.WaitOne();
                }
                catch
                {
                    Thread.Sleep(25);
                }
            }
        }

        /// <summary>
        /// Invalidates the in-memory index after the component server changes (late
        /// plugin load or user-object update); safe to call from any thread.
        /// </summary>
        public static void NotifyComponentServerChanged()
        {
            if (Volatile.Read(ref _indexReady) == 0)
                return;
            Enqueue(InvalidateIndex);
        }

        private static void InvalidateIndex()
        {
            Volatile.Write(ref _indexReady, 0);
            _catalog = null;
            Conversions.Clear();
            CoreByLibrary.Clear();
            _snapshotDirty = false;
            _nextSaveAttemptTicks = 0;
            _nextLiveUpdateUtc = DateTime.MinValue;
            Interlocked.Increment(ref _generation);
            Volatile.Write(ref _prepared, (PreparedMap)null);
        }

        private static bool RefreshIndexIfProxyCountChanged()
        {
            var catalog = _catalog;
            if (catalog == null || !catalog.Complete)
                return false;
            try
            {
                var proxies = Instances.ComponentServer?.ObjectProxies;
                if (proxies != null && proxies.Count != catalog.OrderedProxies.Length)
                {
                    InvalidateIndex();
                    return true;
                }
            }
            catch
            {
            }
            return false;
        }

        private static void WaitForComponentServer()
        {
            while (true)
            {
                try
                {
                    if (Instances.IsComponentServer)
                    {
                        var server = Instances.ComponentServer;
                        if (server != null && !server.IsLoading)
                            return;
                    }
                }
                catch
                {
                }
                Thread.Sleep(25);
            }
        }

        private static void InitializeIndex()
        {
            Dictionary<Guid, IGH_ObjectProxy> proxyMap = SnapshotProxies();
            while (proxyMap == null || proxyMap.Count == 0)
            {
                Thread.Sleep(25);
                proxyMap = SnapshotProxies();
            }

            IGH_ObjectProxy[] ordered;
            try
            {
                ordered = OrderProxies(proxyMap);
            }
            catch
            {
                ordered = Array.Empty<IGH_ObjectProxy>();
            }

            ulong identity = 0;
            try
            {
                identity = SearchIndexStore.ComputeInstallIdentity(ordered);
            }
            catch
            {
            }

            CoreByLibrary.Clear();
            if (TryLoadCatalog(identity, ordered))
            {
                Volatile.Write(ref _indexReady, 1);
                Interlocked.Increment(ref _generation);
                Volatile.Write(ref _prepared, (PreparedMap)null);
                return;
            }
            BeginFreshBuild(identity, ordered);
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

        private static bool TryLoadCatalog(ulong identity, IGH_ObjectProxy[] ordered)
        {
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
                    string loadedName = saved.Name ?? string.Empty;
                    GH_Exposure loadedExposure = (GH_Exposure)saved.Exposure;
                    try
                    {
                        string liveName = proxy.Desc?.Name;
                        if (liveName != null)
                            loadedName = liveName;
                        loadedExposure = proxy.Exposure;
                    }
                    catch
                    {
                    }
                    var entry = new CatalogEntry
                    {
                        Guid = saved.Guid,
                        Proxy = proxy,
                        Name = loadedName,
                        Core = saved.CoreLibrary,
                        Exposure = loadedExposure,
                        Signature = new SocketSignature(inputs, outputs),
                    };
                    entries[i] = entry;
                    byGuid.Add(entry.Guid, entry);
                }

                LoadConversions(snapshot, types);
                _catalog = new SearchCatalog
                {
                    InstallIdentity = identity,
                    OrderedProxies = ordered,
                    Entries = entries,
                    ByGuid = byGuid,
                    BuiltCount = entries.Length,
                    Complete = true,
                };
                _snapshotDirty = false;
                return true;
            }
            catch
            {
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

        private static void LoadConversions(SearchIndexSnapshot snapshot, Type[] types)
        {
            Conversions.Clear();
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
                Conversions[(producer, consumer)] = record.Result;
            }
        }

        private static void BeginFreshBuild(ulong identity, IGH_ObjectProxy[] ordered)
        {
            Conversions.Clear();
            _snapshotDirty = false;
            CoreByLibrary.Clear();
            _catalog = new SearchCatalog
            {
                InstallIdentity = identity,
                OrderedProxies = ordered,
                Entries = new CatalogEntry[ordered.Length],
                ByGuid = new Dictionary<Guid, CatalogEntry>(ordered.Length),
            };
        }

        private static bool BuildBatch()
        {
            var catalog = _catalog;
            if (catalog == null || catalog.Complete)
                return false;

            var ordered = catalog.OrderedProxies;
            int total = ordered?.Length ?? 0;
            if (catalog.BuiltCount >= total)
            {
                CompleteCatalog(catalog);
                return true;
            }

            var dispatcher = Volatile.Read(ref _uiDispatcher);
            if (dispatcher == null)
                return false;

            var done = new ManualResetEventSlim(false);
            try
            {
                bool posted = dispatcher(() =>
                {
                    try
                    {
                        BuildBatchOnUi(catalog);
                    }
                    catch
                    {
                    }
                    finally
                    {
                        done.Set();
                    }
                });
                if (!posted)
                {
                    done.Dispose();
                    return false;
                }
            }
            catch
            {
                done.Dispose();
                return false;
            }
            if (!done.Wait(5000))
            {
                // The callback may still run against this discarded catalog; invalidate
                // so the worker starts from a clean state.
                InvalidateIndex();
                return false;
            }
            done.Dispose();

            if (catalog.BuiltCount >= total)
                CompleteCatalog(catalog);
            return true;
        }

        /// <summary>
        /// Runs on the UI thread in short slices. Component construction stays on
        /// Grasshopper's UI thread (as it does in stock Grasshopper); only a small
        /// time slice runs per posted message so input and repaints interleave.
        /// </summary>
        private static void BuildBatchOnUi(SearchCatalog catalog)
        {
            if (catalog == null || catalog.Complete)
                return;
            var ordered = catalog.OrderedProxies;
            int total = ordered?.Length ?? 0;
            var stopwatch = Stopwatch.StartNew();
            int processed = 0;
            while (catalog.BuiltCount < total && processed < BatchSize)
            {
                if (processed > 0 && stopwatch.ElapsedMilliseconds >= UiBatchBudgetMs)
                    break;
                int index = catalog.BuiltCount;
                var proxy = ordered[index];
                CatalogEntry entry;
                try
                {
                    entry = CreateEntry(proxy, CoreByLibrary);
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
                catalog.Entries[index] = entry;
                if (entry != null && !catalog.ByGuid.ContainsKey(entry.Guid))
                    catalog.ByGuid[entry.Guid] = entry;
                catalog.BuiltCount = index + 1;
                processed++;
            }
        }

        private static void CompleteCatalog(SearchCatalog catalog)
        {
            if (catalog == null || catalog.Complete)
                return;
            catalog.Complete = true;
            Volatile.Write(ref _indexReady, 1);
            Interlocked.Increment(ref _generation);
            Volatile.Write(ref _prepared, (PreparedMap)null);
            _snapshotDirty = true;
            SaveSnapshotIfDirty();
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
            if (_catalog != null && _catalog.ByGuid.TryGetValue(guid, out var entry))
                return entry;
            return CreateEntryOnUi(proxy);
        }

        private static CatalogEntry CreateEntryOnUi(IGH_ObjectProxy proxy)
        {
            var dispatcher = Volatile.Read(ref _uiDispatcher);
            if (dispatcher == null)
                return null;
            CatalogEntry entry = null;
            var done = new ManualResetEventSlim(false);
            try
            {
                bool posted = dispatcher(() =>
                {
                    try
                    {
                        entry = CreateEntry(proxy, CoreByLibrary);
                    }
                    catch
                    {
                        entry = null;
                    }
                    finally
                    {
                        done.Set();
                    }
                });
                if (!posted)
                {
                    done.Dispose();
                    return null;
                }
            }
            catch
            {
                done.Dispose();
                return null;
            }
            if (!done.Wait(5000))
                return null;
            done.Dispose();
            return entry;
        }

        private static void HandleSubmit(
            SearchRequest request, SearchTicket ticket, Action<SearchResult> completed)
        {
            if (request == null || ticket == null || completed == null)
                return;
            LiveRequest live = null;
            try
            {
                if (ticket.IsCancelled)
                    return;

                bool incomplete = _catalog == null || !_catalog.Complete;
                if (incomplete)
                {
                    live = new LiveRequest(request, ticket, completed);
                    LiveRequests.Add(live);
                }

                SearchResult result = null;
                bool failed = false;
                try
                {
                    result = Evaluate(request, ticket);
                }
                catch
                {
                    failed = true;
                }

                if (ticket.IsCancelled)
                {
                    if (live != null)
                        LiveRequests.Remove(live);
                    return;
                }
                if (failed || result == null)
                {
                    if (live != null)
                        LiveRequests.Remove(live);
                    Deliver(completed, ticket, null);
                    return;
                }

                Deliver(completed, ticket, result);
                if (live != null && result.IsComplete)
                    LiveRequests.Remove(live);
            }
            finally
            {
                SaveSnapshotIfDirty();
            }
        }

        private static void UpdateLiveRequests()
        {
            if (LiveRequests.Count == 0)
                return;
            for (int i = LiveRequests.Count - 1; i >= 0; i--)
            {
                var live = LiveRequests[i];
                if (live.Ticket.IsCancelled)
                {
                    LiveRequests.RemoveAt(i);
                    continue;
                }
                SearchResult result = null;
                bool failed = false;
                try
                {
                    result = Evaluate(live.Request, live.Ticket);
                }
                catch
                {
                    failed = true;
                }
                if (live.Ticket.IsCancelled)
                {
                    LiveRequests.RemoveAt(i);
                    continue;
                }
                if (failed || result == null)
                {
                    LiveRequests.RemoveAt(i);
                    Deliver(live.Completed, live.Ticket, null);
                    continue;
                }
                Deliver(live.Completed, live.Ticket, result);
                if (result.IsComplete)
                    LiveRequests.RemoveAt(i);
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
                if (catalog == null || !catalog.Complete)
                    return;
                if (RefreshIndexIfProxyCountChanged())
                    return;
                int generation = Volatile.Read(ref _generation);
                var key = new PreparedKey(
                    draggedType, draggedAliases, draggedFromInput, weights, limit, generation);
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
                if (hits != null
                    && ReferenceEquals(_catalog, catalog)
                    && catalog.Complete
                    && Volatile.Read(ref _generation) == generation)
                {
                    StorePrepared(key, hits);
                }
            }
            finally
            {
                SaveSnapshotIfDirty();
            }
        }

        private static bool HasPrepared(PreparedKey key)
        {
            var map = Volatile.Read(ref _prepared);
            return map != null
                && map.Generation == key.Generation
                && map.Hits.ContainsKey(key);
        }

        private static void StorePrepared(PreparedKey key, RankedHit[] hits)
        {
            var current = Volatile.Read(ref _prepared);
            Dictionary<PreparedKey, RankedHit[]> map;
            List<PreparedKey> order;
            if (current != null && current.Generation == key.Generation)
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
                new PreparedMap(key.Generation, map, order));
        }

        private static void SaveSnapshotIfDirty()
        {
            var catalog = _catalog;
            if (catalog == null || !catalog.Complete || !_snapshotDirty)
                return;
            long now = DateTime.UtcNow.Ticks;
            if (now < _nextSaveAttemptTicks)
                return;
            SearchIndexSnapshot snapshot;
            try
            {
                snapshot = BuildSnapshot(catalog);
            }
            catch
            {
                _nextSaveAttemptTicks = now + TimeSpan.FromSeconds(5).Ticks;
                return;
            }
            if (snapshot == null)
            {
                _nextSaveAttemptTicks = now + TimeSpan.FromSeconds(5).Ticks;
                return;
            }
            bool saved = false;
            try
            {
                saved = SearchIndexStore.TrySave(snapshot);
            }
            catch
            {
                saved = false;
            }
            if (saved)
            {
                _snapshotDirty = false;
                _nextSaveAttemptTicks = 0;
            }
            else
            {
                _nextSaveAttemptTicks = now + TimeSpan.FromSeconds(5).Ticks;
            }
        }

        private static SearchIndexSnapshot BuildSnapshot(SearchCatalog catalog)
        {
            if (catalog == null || !catalog.Complete
                || catalog.Entries == null
                || catalog.BuiltCount < catalog.Entries.Length)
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
            bool complete = _catalog != null && _catalog.Complete;
            if (request.Suggestions)
            {
                var ranked = BuildSuggestions(request, ticket);
                if (ranked == null)
                    return null;
                SortAndTrim(ranked, request.Limit);
                return new SearchResult
                {
                    Hits = ranked.ToArray(),
                    IsComplete = complete,
                    Implied = null,
                };
            }
            if (request.NativeHandlerSuppressed)
                return BuildSuppressedQuery(request, ticket, complete);

            var fallback = BuildQuery(request, ticket);
            if (fallback == null)
                return null;
            SortAndTrim(fallback, request.Limit);
            return new SearchResult
            {
                Hits = fallback.ToArray(),
                IsComplete = complete,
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
            int built = Math.Min(catalog.BuiltCount, catalog.Entries.Length);
            for (int i = 0; i < built; i++)
            {
                if ((i & 63) == 0 && ticket.IsCancelled)
                    return null;
                var entry = catalog.Entries[i];
                if (entry == null || entry.Exposure == GH_Exposure.hidden)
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
            SearchRequest request, SearchTicket ticket, bool complete)
        {
            string text = (request.Query ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                return new SearchResult
                {
                    Hits = Array.Empty<RankedHit>(),
                    IsComplete = complete,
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
                    IsComplete = complete,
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
                    IsComplete = complete,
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
                IsComplete = complete,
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
            if (match.Compatibility < 2)
                return null;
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
