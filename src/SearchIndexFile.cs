// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.IO;
using System.Text;

namespace Blendify
{
    internal sealed class SearchIndexSnapshot
    {
        public ulong InstallIdentity;
        public string[] TypeKeys;
        public SearchIndexEntry[] Entries;
        public SearchCompatibilityRecord[] Compatibility;
    }

    internal sealed class SearchIndexEntry
    {
        public Guid Guid;
        public string Name;
        public bool CoreLibrary;
        public int Exposure;
        public SearchIndexPort[] Inputs;
        public SearchIndexPort[] Outputs;
    }

    internal sealed class SearchIndexPort
    {
        public int TypeIndex;
        public string[] Aliases;
    }

    internal sealed class SearchCompatibilityRecord
    {
        public int ProducerType;
        public int ConsumerType;
        public bool Result;
    }

    /// <summary>
    /// Compact, versioned binary serialization of the persisted search index.
    /// </summary>
    internal static class SearchIndexFile
    {
        public const int SchemaVersion = 1;

        private const int Magic = 0x58444953; // "SIDX"
        private const int MaxTypes = 100000;
        private const int MaxEntries = 100000;
        private const int MaxPorts = 4096;
        private const int MaxAliases = 64;
        private const int MaxCompatibility = 2000000;
        private const int MaxStringBytes = 65536;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        public static void Write(Stream stream, SearchIndexSnapshot snapshot)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));

            string[] typeKeys = snapshot.TypeKeys ?? Array.Empty<string>();
            SearchIndexEntry[] entries = snapshot.Entries ?? Array.Empty<SearchIndexEntry>();
            SearchCompatibilityRecord[] compatibility =
                snapshot.Compatibility ?? Array.Empty<SearchCompatibilityRecord>();
            CheckCount(typeKeys.Length, MaxTypes);
            CheckCount(entries.Length, MaxEntries);
            CheckCount(compatibility.Length, MaxCompatibility);

            using (var writer = new BinaryWriter(stream, Utf8, true))
            {
                writer.Write(Magic);
                writer.Write(SchemaVersion);
                writer.Write(snapshot.InstallIdentity);
                writer.Write(typeKeys.Length);
                writer.Write(entries.Length);
                writer.Write(compatibility.Length);

                foreach (string key in typeKeys)
                    WriteString(writer, key);

                foreach (var entry in entries)
                {
                    if (entry == null)
                        throw new InvalidDataException("Null search index entry.");
                    writer.Write(entry.Guid.ToByteArray());
                    WriteString(writer, entry.Name);
                    writer.Write(entry.CoreLibrary);
                    writer.Write(entry.Exposure);
                    WritePorts(writer, entry.Inputs, typeKeys.Length);
                    WritePorts(writer, entry.Outputs, typeKeys.Length);
                }

                foreach (var record in compatibility)
                {
                    if (record == null)
                        throw new InvalidDataException("Null compatibility record.");
                    CheckIndex(record.ProducerType, typeKeys.Length);
                    CheckIndex(record.ConsumerType, typeKeys.Length);
                    writer.Write(record.ProducerType);
                    writer.Write(record.ConsumerType);
                    writer.Write(record.Result);
                }
            }
        }

        public static bool TryRead(Stream stream, out SearchIndexSnapshot snapshot)
        {
            snapshot = null;
            if (stream == null)
                return false;
            try
            {
                snapshot = Read(stream);
                return true;
            }
            catch
            {
                snapshot = null;
                return false;
            }
        }

        /// <summary>
        /// Reads only the magic, schema and install identity without parsing the entries.
        /// </summary>
        public static bool TryReadHeader(Stream stream, out ulong installIdentity)
        {
            installIdentity = 0;
            if (stream == null)
                return false;
            try
            {
                using (var reader = new BinaryReader(stream, Utf8, true))
                {
                    if (reader.ReadInt32() != Magic || reader.ReadInt32() != SchemaVersion)
                        return false;
                    installIdentity = reader.ReadUInt64();
                    return true;
                }
            }
            catch
            {
                installIdentity = 0;
                return false;
            }
        }

        private static SearchIndexSnapshot Read(Stream stream)
        {
            using (var reader = new BinaryReader(stream, Utf8, true))
            {
                if (reader.ReadInt32() != Magic || reader.ReadInt32() != SchemaVersion)
                    throw new InvalidDataException("Invalid search index header.");

                ulong installIdentity = reader.ReadUInt64();
                int typeCount = ReadCount(reader, MaxTypes);
                int entryCount = ReadCount(reader, MaxEntries);
                int compatibilityCount = ReadCount(reader, MaxCompatibility);

                var typeKeys = new string[typeCount];
                for (int i = 0; i < typeCount; i++)
                    typeKeys[i] = ReadString(reader);

                var entries = new SearchIndexEntry[entryCount];
                for (int i = 0; i < entryCount; i++)
                {
                    entries[i] = new SearchIndexEntry
                    {
                        Guid = new Guid(ReadBytes(reader, 16)),
                        Name = ReadString(reader),
                        CoreLibrary = ReadBool(reader),
                        Exposure = reader.ReadInt32(),
                        Inputs = ReadPorts(reader, typeCount),
                        Outputs = ReadPorts(reader, typeCount),
                    };
                }

                var compatibility = new SearchCompatibilityRecord[compatibilityCount];
                for (int i = 0; i < compatibilityCount; i++)
                {
                    compatibility[i] = new SearchCompatibilityRecord
                    {
                        ProducerType = ReadIndex(reader, typeCount),
                        ConsumerType = ReadIndex(reader, typeCount),
                        Result = ReadBool(reader),
                    };
                }

                if (reader.BaseStream.Position != reader.BaseStream.Length)
                    throw new InvalidDataException("Trailing data after search index.");
                return new SearchIndexSnapshot
                {
                    InstallIdentity = installIdentity,
                    TypeKeys = typeKeys,
                    Entries = entries,
                    Compatibility = compatibility,
                };
            }
        }

        private static void WritePorts(BinaryWriter writer, SearchIndexPort[] ports, int typeCount)
        {
            ports = ports ?? Array.Empty<SearchIndexPort>();
            CheckCount(ports.Length, MaxPorts);
            writer.Write(ports.Length);
            foreach (var port in ports)
            {
                if (port == null)
                    throw new InvalidDataException("Null search index port.");
                CheckIndex(port.TypeIndex, typeCount);
                writer.Write(port.TypeIndex);
                string[] aliases = port.Aliases ?? Array.Empty<string>();
                CheckCount(aliases.Length, MaxAliases);
                writer.Write(aliases.Length);
                foreach (string alias in aliases)
                    WriteString(writer, alias);
            }
        }

        private static SearchIndexPort[] ReadPorts(BinaryReader reader, int typeCount)
        {
            int count = ReadCount(reader, MaxPorts);
            var ports = new SearchIndexPort[count];
            for (int i = 0; i < count; i++)
            {
                int typeIndex = ReadIndex(reader, typeCount);
                int aliasCount = ReadCount(reader, MaxAliases);
                var aliases = new string[aliasCount];
                for (int j = 0; j < aliasCount; j++)
                    aliases[j] = ReadString(reader);
                ports[i] = new SearchIndexPort
                {
                    TypeIndex = typeIndex,
                    Aliases = aliases,
                };
            }
            return ports;
        }

        private static void WriteString(BinaryWriter writer, string value)
        {
            if (value == null)
            {
                writer.Write(-1);
                return;
            }
            byte[] bytes = Utf8.GetBytes(value);
            if (bytes.Length > MaxStringBytes)
                throw new InvalidDataException("Search index string is too long.");
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadString(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length == -1)
                return null;
            if (length < 0 || length > MaxStringBytes)
                throw new InvalidDataException("Invalid search index string length.");
            if (length == 0)
                return string.Empty;
            byte[] bytes = ReadBytes(reader, length);
            try
            {
                return Utf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                throw new InvalidDataException("Invalid UTF-8 string.");
            }
        }

        private static bool ReadBool(BinaryReader reader)
        {
            byte value = reader.ReadByte();
            if (value > 1)
                throw new InvalidDataException("Invalid boolean value.");
            return value != 0;
        }

        private static byte[] ReadBytes(BinaryReader reader, int count)
        {
            byte[] bytes = reader.ReadBytes(count);
            if (bytes.Length != count)
                throw new EndOfStreamException();
            return bytes;
        }

        private static int ReadCount(BinaryReader reader, int maximum)
        {
            int value = reader.ReadInt32();
            if (value < 0 || value > maximum)
                throw new InvalidDataException("Search index count out of range.");
            return value;
        }

        private static int ReadIndex(BinaryReader reader, int count)
        {
            int value = reader.ReadInt32();
            if (value < 0 || value >= count)
                throw new InvalidDataException("Search index type index out of range.");
            return value;
        }

        private static void CheckCount(int value, int maximum)
        {
            if (value < 0 || value > maximum)
                throw new InvalidDataException("Search index count out of range.");
        }

        private static void CheckIndex(int value, int count)
        {
            if (value < 0 || value >= count)
                throw new InvalidDataException("Search index type index out of range.");
        }
    }
}
