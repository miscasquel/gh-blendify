// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Grasshopper;
using Grasshopper.Kernel;

namespace Blendify
{
    /// <summary>
    /// Stores the persisted search index and fingerprints the installed
    /// Grasshopper, Rhino and custom-node environment.
    /// </summary>
    internal static class SearchIndexStore
    {
        private const string FileName = "Blendify.search-index.bin";
        private const string LegacyFileName = "Blendify.search-cache.bin";
        private const long MaxFileBytes = 64L * 1024L * 1024L;
        private const ulong FnvOffset = 14695981039346656037UL;
        private const ulong FnvPrime = 1099511628211UL;

        private sealed class LibraryInfo
        {
            public Guid Id;
            public string AssemblyName;
            public string Version;
            public string Location;
        }

        private sealed class ProxyInfo
        {
            public Guid Guid;
            public Guid LibraryGuid;
            public string TypeName;
            public string Location;
            public bool IsUserObject;
        }

        private sealed class FileFingerprint
        {
            public bool Exists;
            public long Length;
            public long LastWriteUtcTicks;
            public byte[] Sha256;
        }

        /// <summary>Loads the latest index snapshot; any failure returns false.</summary>
        public static bool TryLoad(out SearchIndexSnapshot snapshot)
        {
            snapshot = null;
            string path = PathInSettings(FileName);
            if (path == null)
                return false;
            try
            {
                if (!File.Exists(path))
                    return false;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (stream.Length <= 0 || stream.Length > MaxFileBytes)
                        return false;
                    if (!SearchIndexFile.TryRead(stream, out snapshot))
                    {
                        snapshot = null;
                        return false;
                    }
                    DeleteLegacyBestEffort();
                    return true;
                }
            }
            catch
            {
                snapshot = null;
                return false;
            }
        }

        /// <summary>Atomically writes the index snapshot and removes the legacy cache.</summary>
        public static bool TrySave(SearchIndexSnapshot snapshot)
        {
            if (snapshot == null)
                return false;
            string path = PathInSettings(FileName);
            if (path == null)
                return false;
            string temporary = path + ".tmp";
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                using (var stream = new FileStream(
                    temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    SearchIndexFile.Write(stream, snapshot);
                    stream.Flush(true);
                    if (stream.Length > MaxFileBytes)
                        throw new InvalidDataException("Search index exceeds maximum size.");
                }
                File.Move(temporary, path, true);
                DeleteLegacyBestEffort();
                return true;
            }
            catch
            {
                try
                {
                    if (File.Exists(temporary))
                        File.Delete(temporary);
                }
                catch
                {
                }
                return false;
            }
        }

        /// <summary>
        /// Computes a deterministic FNV-1a hash of the schema version, host
        /// assemblies, installed libraries, proxies and custom-node files.
        /// </summary>
        public static ulong ComputeInstallIdentity(IReadOnlyList<IGH_ObjectProxy> proxies)
        {
            ulong hash = FnvOffset;
            MixInt(ref hash, SearchIndexFile.SchemaVersion);
            MixAssemblyIdentity(ref hash, typeof(Rhino.RhinoApp));
            MixAssemblyIdentity(ref hash, typeof(Instances));
            MixLibraries(ref hash);
            List<ProxyInfo> records = SnapshotProxies(proxies);
            MixProxies(ref hash, records);
            MixCustomNodes(ref hash, records);
            return hash;
        }

        /// <summary>Returns the stable persisted key for a runtime type.</summary>
        public static string TypeKey(Type type)
        {
            if (type == null)
                return string.Empty;
            try
            {
                if (type.IsConstructedGenericType || type.IsGenericParameter
                    || type.IsArray || type.IsByRef || type.IsPointer)
                    return type.AssemblyQualifiedName ?? string.Empty;
                string name = type.FullName ?? type.Name ?? string.Empty;
                string assembly = type.Assembly.GetName().Name;
                return name + "|" + assembly;
            }
            catch
            {
                try
                {
                    return type.AssemblyQualifiedName ?? string.Empty;
                }
                catch
                {
                    return string.Empty;
                }
            }
        }

        /// <summary>
        /// Resolves stable type keys against already loaded assemblies without
        /// touching disk. Null or empty keys resolve to null.
        /// </summary>
        public static bool TryResolveTypes(string[] typeKeys, out Type[] types)
        {
            types = null;
            if (typeKeys == null)
                return false;

            var assemblies = new Dictionary<string, Assembly>(StringComparer.Ordinal);
            try
            {
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly == null)
                        continue;
                    try
                    {
                        if (assembly.IsDynamic)
                            continue;
                        string name = assembly.GetName().Name;
                        if (!string.IsNullOrEmpty(name) && !assemblies.ContainsKey(name))
                            assemblies.Add(name, assembly);
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }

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
                int separator = key.LastIndexOf('|');
                bool simpleKey = separator > 0 && separator < key.Length - 1;
                if (simpleKey)
                {
                    string typeName = key.Substring(0, separator);
                    string assemblyName = key.Substring(separator + 1);
                    if (assemblies.TryGetValue(assemblyName, out var assembly))
                    {
                        try
                        {
                            type = assembly.GetType(typeName, false);
                        }
                        catch
                        {
                        }
                    }
                }
                else
                {
                    try
                    {
                        type = Type.GetType(key, false);
                    }
                    catch
                    {
                    }
                }
                if (type == null)
                    return false;
                resolved[i] = type;
            }
            types = resolved;
            return true;
        }

        private static string PathInSettings(string fileName)
        {
            try
            {
                return Path.Combine(Folders.SettingsFolder, fileName);
            }
            catch
            {
                return null;
            }
        }

        private static void DeleteLegacyBestEffort()
        {
            string path = PathInSettings(LegacyFileName);
            if (path == null)
                return;
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
            }
        }

        private static void MixAssemblyIdentity(ref ulong hash, Type marker)
        {
            Assembly assembly = null;
            try
            {
                assembly = marker?.Assembly;
            }
            catch
            {
            }

            string fullName = null;
            string location = null;
            try
            {
                fullName = assembly?.FullName;
            }
            catch
            {
            }
            try
            {
                location = assembly?.Location;
            }
            catch
            {
            }

            MixString(ref hash, fullName);
            MixString(ref hash, location);
            MixFileStat(ref hash, ReadFileFingerprint(location, false));
        }

        private static void MixLibraries(ref ulong hash)
        {
            var libraries = new List<LibraryInfo>();
            try
            {
                var source = Instances.ComponentServer?.Libraries;
                if (source != null)
                {
                    foreach (var library in source)
                    {
                        if (library == null)
                            continue;
                        var info = new LibraryInfo();
                        try
                        {
                            info.Id = library.Id;
                        }
                        catch
                        {
                        }
                        try
                        {
                            info.AssemblyName = library.AssemblyName;
                        }
                        catch
                        {
                        }
                        try
                        {
                            info.Version = library.Version;
                        }
                        catch
                        {
                        }
                        try
                        {
                            info.Location = library.Location;
                        }
                        catch
                        {
                        }
                        libraries.Add(info);
                    }
                }
            }
            catch
            {
            }

            libraries.Sort((a, b) =>
            {
                int result = a.Id.CompareTo(b.Id);
                if (result != 0)
                    return result;
                result = string.CompareOrdinal(a.AssemblyName, b.AssemblyName);
                if (result != 0)
                    return result;
                result = string.CompareOrdinal(a.Version, b.Version);
                if (result != 0)
                    return result;
                return string.CompareOrdinal(a.Location, b.Location);
            });

            MixInt(ref hash, libraries.Count);
            foreach (var library in libraries)
            {
                MixGuid(ref hash, library.Id);
                MixString(ref hash, library.AssemblyName);
                MixString(ref hash, library.Version);
                MixString(ref hash, library.Location);
                MixFileStat(ref hash, ReadFileFingerprint(library.Location, false));
            }
        }

        private static List<ProxyInfo> SnapshotProxies(IReadOnlyList<IGH_ObjectProxy> proxies)
        {
            var records = new List<ProxyInfo>();
            if (proxies == null)
                return records;
            try
            {
                for (int i = 0; i < proxies.Count; i++)
                {
                    IGH_ObjectProxy proxy = proxies[i];
                    if (proxy == null)
                        continue;
                    var info = new ProxyInfo();
                    try
                    {
                        info.Guid = proxy.Guid;
                    }
                    catch
                    {
                    }
                    try
                    {
                        info.LibraryGuid = proxy.LibraryGuid;
                    }
                    catch
                    {
                    }
                    bool hasType = false;
                    try
                    {
                        Type type = proxy.Type;
                        hasType = type != null;
                        info.TypeName = type?.AssemblyQualifiedName;
                    }
                    catch
                    {
                        hasType = false;
                    }
                    try
                    {
                        info.Location = proxy.Location;
                    }
                    catch
                    {
                    }
                    info.IsUserObject = !hasType && !string.IsNullOrEmpty(info.Location);
                    records.Add(info);
                }
            }
            catch
            {
            }

            records.Sort((a, b) =>
            {
                int result = a.Guid.CompareTo(b.Guid);
                if (result != 0)
                    return result;
                result = a.LibraryGuid.CompareTo(b.LibraryGuid);
                if (result != 0)
                    return result;
                result = string.CompareOrdinal(a.TypeName, b.TypeName);
                if (result != 0)
                    return result;
                return string.CompareOrdinal(a.Location, b.Location);
            });
            return records;
        }

        private static void MixProxies(ref ulong hash, List<ProxyInfo> proxies)
        {
            MixInt(ref hash, proxies.Count);
            foreach (var proxy in proxies)
            {
                MixGuid(ref hash, proxy.Guid);
                MixGuid(ref hash, proxy.LibraryGuid);
                MixString(ref hash, proxy.TypeName);
                MixString(ref hash, proxy.Location);
            }
        }

        private static void MixCustomNodes(ref ulong hash, List<ProxyInfo> proxies)
        {
            var custom = new List<ProxyInfo>();
            foreach (var proxy in proxies)
            {
                if (proxy.IsUserObject)
                    custom.Add(proxy);
            }
            custom.Sort((a, b) =>
            {
                int result = string.CompareOrdinal(a.Location, b.Location);
                if (result != 0)
                    return result;
                result = a.Guid.CompareTo(b.Guid);
                if (result != 0)
                    return result;
                return a.LibraryGuid.CompareTo(b.LibraryGuid);
            });

            MixInt(ref hash, custom.Count);
            var fingerprints = new Dictionary<string, FileFingerprint>(StringComparer.Ordinal);
            foreach (var proxy in custom)
            {
                if (!fingerprints.TryGetValue(proxy.Location, out var fingerprint))
                {
                    fingerprint = ReadFileFingerprint(proxy.Location, true);
                    fingerprints.Add(proxy.Location, fingerprint);
                }
                MixGuid(ref hash, proxy.Guid);
                MixString(ref hash, proxy.Location);
                MixFileStat(ref hash, fingerprint);
                MixFileDigest(ref hash, fingerprint);
            }
        }

        private static FileFingerprint ReadFileFingerprint(string path, bool computeHash)
        {
            var result = new FileFingerprint
            {
                Length = -1,
                LastWriteUtcTicks = -1,
            };
            if (string.IsNullOrEmpty(path))
                return result;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists)
                    return result;
                result.Length = info.Length;
                result.LastWriteUtcTicks = info.LastWriteTimeUtc.Ticks;
                if (computeHash)
                {
                    using (var stream = new FileStream(
                        path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        result.Sha256 = SHA256.HashData(stream);
                    }
                }
                result.Exists = true;
            }
            catch
            {
                result.Exists = false;
                result.Length = -1;
                result.LastWriteUtcTicks = -1;
                result.Sha256 = null;
            }
            return result;
        }

        private static void MixFileStat(ref ulong hash, FileFingerprint fingerprint)
        {
            if (fingerprint == null || !fingerprint.Exists)
            {
                MixByte(ref hash, 0);
                MixLong(ref hash, -1);
                MixLong(ref hash, -1);
                return;
            }
            MixByte(ref hash, 1);
            MixLong(ref hash, fingerprint.Length);
            MixLong(ref hash, fingerprint.LastWriteUtcTicks);
        }

        private static void MixFileDigest(ref ulong hash, FileFingerprint fingerprint)
        {
            if (fingerprint == null || !fingerprint.Exists
                || fingerprint.Sha256 == null || fingerprint.Sha256.Length == 0)
            {
                MixByte(ref hash, 0);
                return;
            }
            MixByte(ref hash, 1);
            MixInt(ref hash, fingerprint.Sha256.Length);
            MixBytes(ref hash, fingerprint.Sha256);
        }

        private static void MixByte(ref ulong hash, byte value)
        {
            hash ^= value;
            hash *= FnvPrime;
        }

        private static void MixBytes(ref ulong hash, byte[] bytes)
        {
            if (bytes == null)
                return;
            for (int i = 0; i < bytes.Length; i++)
                MixByte(ref hash, bytes[i]);
        }

        private static void MixInt(ref ulong hash, int value)
        {
            uint v = unchecked((uint)value);
            for (int i = 0; i < 4; i++)
                MixByte(ref hash, (byte)(v >> (i * 8)));
        }

        private static void MixLong(ref ulong hash, long value)
        {
            ulong v = unchecked((ulong)value);
            for (int i = 0; i < 8; i++)
                MixByte(ref hash, (byte)(v >> (i * 8)));
        }

        private static void MixGuid(ref ulong hash, Guid value)
        {
            MixBytes(ref hash, value.ToByteArray());
        }

        private static void MixString(ref ulong hash, string value)
        {
            if (value == null)
            {
                MixByte(ref hash, 0);
                return;
            }
            MixByte(ref hash, 1);
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            MixInt(ref hash, bytes.Length);
            MixBytes(ref hash, bytes);
        }
    }
}
