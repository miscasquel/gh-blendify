// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.IO;
using System.Text;
using Grasshopper;

namespace Blendify
{
    internal sealed class CachedCatalog
    {
        public int NodeCount;
        public ulong NodeHash;
        public string[] TypeKeys;
        public CachedEntry[] Entries;
        public CachedConversion[] Conversions;
    }

    internal sealed class CachedEntry
    {
        public Guid Guid;
        public string Name;
        public bool Core;
        public int Exposure;
        public CachedPort[] Inputs;
        public CachedPort[] Outputs;
    }

    internal sealed class CachedPort
    {
        public int TypeIndex;
        public string[] Aliases;
    }

    internal sealed class CachedConversion
    {
        public int ProducerType;
        public int ConsumerType;
        public bool Result;
    }

    /// <summary>
    /// Compact, versioned binary cache of the search catalog and goo-conversion results.
    /// Reads and writes are only performed on the search worker thread.
    /// </summary>
    internal static class SearchCacheStore
    {
        private const int Magic = 0x424C5349; // "BLSI"
        private const int Version = 1;
        private const string FileName = "Blendify.search-cache.bin";
        private const int MaxEntries = 100000;
        private const int MaxTypes = 100000;
        private const int MaxPorts = 4096;
        private const int MaxAliases = 64;
        private const int MaxConversions = 2000000;
        private const int MaxStringBytes = 65536;
        private const long MaxFileBytes = 64L * 1024L * 1024L;

        public static bool TryLoad(out CachedCatalog catalog)
        {
            catalog = null;
            string path = CachePath();
            if (path == null || !File.Exists(path))
                return false;
            try
            {
                var info = new FileInfo(path);
                if (info.Length <= 0 || info.Length > MaxFileBytes)
                    return false;

                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var reader = new BinaryReader(stream, Encoding.UTF8, false))
                {
                    if (reader.ReadInt32() != Magic || reader.ReadInt32() != Version)
                        return false;

                    int nodeCount = ReadCount(reader, MaxEntries);
                    ulong nodeHash = reader.ReadUInt64();
                    int typeCount = ReadCount(reader, MaxTypes);
                    var typeKeys = new string[typeCount];
                    for (int i = 0; i < typeCount; i++)
                        typeKeys[i] = ReadString(reader);

                    int entryCount = ReadCount(reader, MaxEntries);
                    var entries = new CachedEntry[entryCount];
                    for (int i = 0; i < entryCount; i++)
                    {
                        var entry = new CachedEntry
                        {
                            Guid = new Guid(ReadBytes(reader, 16)),
                            Name = ReadString(reader),
                            Core = reader.ReadBoolean(),
                            Exposure = reader.ReadInt32(),
                        };
                        entry.Inputs = ReadPorts(reader, typeCount);
                        entry.Outputs = ReadPorts(reader, typeCount);
                        entries[i] = entry;
                    }

                    int conversionCount = ReadCount(reader, MaxConversions);
                    var conversions = new CachedConversion[conversionCount];
                    for (int i = 0; i < conversionCount; i++)
                    {
                        int producer = ReadIndex(reader, typeCount);
                        int consumer = ReadIndex(reader, typeCount);
                        conversions[i] = new CachedConversion
                        {
                            ProducerType = producer,
                            ConsumerType = consumer,
                            Result = reader.ReadBoolean(),
                        };
                    }

                    catalog = new CachedCatalog
                    {
                        NodeCount = nodeCount,
                        NodeHash = nodeHash,
                        TypeKeys = typeKeys,
                        Entries = entries,
                        Conversions = conversions,
                    };
                    return true;
                }
            }
            catch
            {
                catalog = null;
                return false;
            }
        }

        public static bool TrySave(CachedCatalog catalog)
        {
            if (catalog == null || catalog.TypeKeys == null
                || catalog.Entries == null || catalog.Conversions == null)
                return false;

            string path = CachePath();
            if (path == null)
                return false;
            string temporary = path + ".tmp";
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new BinaryWriter(stream, Encoding.UTF8, false))
                {
                    writer.Write(Magic);
                    writer.Write(Version);
                    writer.Write(catalog.NodeCount);
                    writer.Write(catalog.NodeHash);
                    writer.Write(catalog.TypeKeys.Length);
                    foreach (string key in catalog.TypeKeys)
                        WriteString(writer, key);

                    writer.Write(catalog.Entries.Length);
                    foreach (var entry in catalog.Entries)
                    {
                        writer.Write(entry.Guid.ToByteArray());
                        WriteString(writer, entry.Name);
                        writer.Write(entry.Core);
                        writer.Write(entry.Exposure);
                        WritePorts(writer, entry.Inputs);
                        WritePorts(writer, entry.Outputs);
                    }

                    writer.Write(catalog.Conversions.Length);
                    foreach (var conversion in catalog.Conversions)
                    {
                        writer.Write(conversion.ProducerType);
                        writer.Write(conversion.ConsumerType);
                        writer.Write(conversion.Result);
                    }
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

        private static string CachePath()
        {
            try
            {
                return Path.Combine(Folders.SettingsFolder, FileName);
            }
            catch
            {
                return null;
            }
        }

        private static CachedPort[] ReadPorts(BinaryReader reader, int typeCount)
        {
            int count = ReadCount(reader, MaxPorts);
            var ports = new CachedPort[count];
            for (int i = 0; i < count; i++)
            {
                var port = new CachedPort
                {
                    TypeIndex = ReadIndex(reader, typeCount),
                };
                int aliasCount = ReadCount(reader, MaxAliases);
                var aliases = new string[aliasCount];
                for (int j = 0; j < aliasCount; j++)
                    aliases[j] = ReadString(reader);
                port.Aliases = aliases;
                ports[i] = port;
            }
            return ports;
        }

        private static void WritePorts(BinaryWriter writer, CachedPort[] ports)
        {
            if (ports == null)
            {
                writer.Write(0);
                return;
            }
            writer.Write(ports.Length);
            foreach (var port in ports)
            {
                writer.Write(port.TypeIndex);
                if (port.Aliases == null)
                {
                    writer.Write(0);
                    continue;
                }
                writer.Write(port.Aliases.Length);
                foreach (string alias in port.Aliases)
                    WriteString(writer, alias);
            }
        }

        private static int ReadCount(BinaryReader reader, int maximum)
        {
            int value = reader.ReadInt32();
            if (value < 0 || value > maximum)
                throw new InvalidDataException();
            return value;
        }

        private static int ReadIndex(BinaryReader reader, int count)
        {
            int value = reader.ReadInt32();
            if (value < 0 || value >= count)
                throw new InvalidDataException();
            return value;
        }

        private static byte[] ReadBytes(BinaryReader reader, int count)
        {
            byte[] bytes = reader.ReadBytes(count);
            if (bytes.Length != count)
                throw new EndOfStreamException();
            return bytes;
        }

        private static void WriteString(BinaryWriter writer, string value)
        {
            if (value == null)
            {
                writer.Write(-1);
                return;
            }
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadString(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length == -1)
                return null;
            if (length < 0 || length > MaxStringBytes)
                throw new InvalidDataException();
            byte[] bytes = ReadBytes(reader, length);
            return Encoding.UTF8.GetString(bytes);
        }
    }
}
