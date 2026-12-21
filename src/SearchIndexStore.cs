// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Grasshopper;
using Grasshopper.Kernel;

namespace Blendify
{
    /// <summary>
    /// Stores the persisted search index and computes a cheap deterministic identity
    /// of the installed Grasshopper, Rhino, libraries and component proxies.
    /// </summary>
    internal static class SearchIndexStore
    {
        private const string FileName = "Blendify.search-index.bin";
        private const long MaxFileBytes = 64L * 1024L * 1024L;
        private const ulong FnvOffset = 14695981039346656037UL;
        private const ulong FnvPrime = 1099511628211UL;

        private sealed class LibraryInfo
        {
            public Guid Id;
            public string AssemblyName;
            public string Version;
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
                    return true;
                }
            }
            catch
            {
                snapshot = null;
                return false;
            }
        }

        /// <summary>Reads only the install identity from the saved snapshot header.</summary>
        public static bool TryReadIdentity(out ulong identity)
        {
            identity = 0;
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
                    return SearchIndexFile.TryReadHeader(stream, out identity);
                }
            }
            catch
            {
                identity = 0;
                return false;
            }
        }

        /// <summary>Atomically writes the index snapshot.</summary>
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

        public static void DeleteBestEffort()
        {
            string path = PathInSettings(FileName);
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

        /// <summary>
        /// Deterministic in-memory FNV-1a hash of schema, host assembly versions,
        /// loaded library identities and the ordered proxy set with user-object
        /// metadata. No file contents or timestamps are read.
        /// </summary>
        public static ulong ComputeInstallIdentity(IReadOnlyList<IGH_ObjectProxy> proxies)
        {
            ulong hash = FnvOffset;
            MixInt(ref hash, SearchIndexFile.SchemaVersion);
            MixString(ref hash, AssemblyIdentity(typeof(Rhino.RhinoApp)));
            MixString(ref hash, AssemblyIdentity(typeof(Instances)));
            MixLibraries(ref hash);

            int count = proxies?.Count ?? 0;
            MixInt(ref hash, count);
            for (int i = 0; i < count; i++)
            {
                var proxy = proxies[i];
                if (proxy == null)
                {
                    MixByte(ref hash, 0);
                    continue;
                }
                MixByte(ref hash, 1);
                bool userObject = true;
                try
                {
                    Guid guid = proxy.Guid;
                    Guid libraryGuid = proxy.LibraryGuid;
                    Type type = proxy.Type;
                    MixGuid(ref hash, guid);
                    MixGuid(ref hash, libraryGuid);
                    MixString(ref hash, type?.AssemblyQualifiedName);
                    userObject = type == null;
                    MixInt(ref hash, (int)proxy.Exposure);
                }
                catch
                {
                }
                if (userObject)
                {
                    try
                    {
                        MixString(ref hash, proxy.Desc?.Name);
                        MixString(ref hash, proxy.Desc?.NickName);
                        MixString(ref hash, proxy.Location);
                    }
                    catch
                    {
                    }
                }
            }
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

        private static string AssemblyIdentity(Type marker)
        {
            try
            {
                return marker?.Assembly?.FullName;
            }
            catch
            {
                return null;
            }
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
                return string.CompareOrdinal(a.Version, b.Version);
            });

            MixInt(ref hash, libraries.Count);
            foreach (var library in libraries)
            {
                MixGuid(ref hash, library.Id);
                MixString(ref hash, library.AssemblyName);
                MixString(ref hash, library.Version);
            }
        }

        private static void MixByte(ref ulong hash, byte value)
        {
            hash ^= value;
            hash *= FnvPrime;
        }

        private static void MixInt(ref ulong hash, int value)
        {
            uint v = unchecked((uint)value);
            for (int i = 0; i < 4; i++)
                MixByte(ref hash, (byte)(v >> (i * 8)));
        }

        private static void MixGuid(ref ulong hash, Guid value)
        {
            Span<byte> bytes = stackalloc byte[16];
            value.TryWriteBytes(bytes);
            for (int i = 0; i < bytes.Length; i++)
                MixByte(ref hash, bytes[i]);
        }

        private static void MixString(ref ulong hash, string value)
        {
            if (value == null)
            {
                MixInt(ref hash, -1);
                return;
            }
            MixInt(ref hash, value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                MixByte(ref hash, (byte)(c & 0xFF));
                MixByte(ref hash, (byte)(c >> 8));
            }
        }
    }
}
