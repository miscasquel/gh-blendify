// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Blendify.Tests
{
    internal static class SearchIndexTests
    {
        private const int Magic = 0x58444953;

        public static void Register(List<(string Name, Action Run)> tests)
        {
            tests.Add(("search index file round-trip", RoundTrip));
            tests.Add(("search index file rejects truncated and random data", TruncatedAndRandom));
            tests.Add(("search index file rejects wrong header", WrongHeader));
            tests.Add(("search index file rejects trailing data", TrailingData));
            tests.Add(("search index file reads header identity", HeaderIdentity));
            tests.Add(("search index file rejects out-of-range bounds", InvalidBounds));
        }

        private static SearchIndexSnapshot CreateSnapshot()
        {
            return new SearchIndexSnapshot
            {
                InstallIdentity = 0x0123456789ABCDEFUL,
                TypeKeys = new[]
                {
                    null,
                    "",
                    "System.String|System.Private.CoreLib",
                    "曲面|Blendify.测试",
                },
                Entries = new[]
                {
                    new SearchIndexEntry
                    {
                        Guid = new Guid("12345678-9abc-def0-1234-56789abcdef0"),
                        Name = "Nœud 曲面 🚀",
                        CoreLibrary = true,
                        Exposure = 4,
                        Inputs = new[]
                        {
                            new SearchIndexPort
                            {
                                TypeIndex = 2,
                                Aliases = new[] { "Crv", null, "", "曲线" },
                            },
                            new SearchIndexPort
                            {
                                TypeIndex = 0,
                                Aliases = Array.Empty<string>(),
                            },
                        },
                        Outputs = new[]
                        {
                            new SearchIndexPort
                            {
                                TypeIndex = 3,
                                Aliases = new[] { "Ü" },
                            },
                        },
                    },
                    new SearchIndexEntry
                    {
                        Guid = Guid.Empty,
                        Name = null,
                        CoreLibrary = false,
                        Exposure = -3,
                        Inputs = Array.Empty<SearchIndexPort>(),
                        Outputs = new[]
                        {
                            new SearchIndexPort
                            {
                                TypeIndex = 1,
                                Aliases = new[] { null, "输出" },
                            },
                        },
                    },
                },
                Compatibility = new[]
                {
                    new SearchCompatibilityRecord { ProducerType = 0, ConsumerType = 2, Result = false },
                    new SearchCompatibilityRecord { ProducerType = 3, ConsumerType = 1, Result = true },
                },
            };
        }

        private static void RoundTrip()
        {
            var expected = CreateSnapshot();
            byte[] bytes;
            using (var writeStream = new MemoryStream())
            {
                SearchIndexFile.Write(writeStream, expected);
                Assert.True(writeStream.Position == writeStream.Length, "write reaches end of stream");
                bytes = writeStream.ToArray();
            }

            using (var readStream = new MemoryStream(bytes))
            {
                Assert.True(SearchIndexFile.TryRead(readStream, out var actual), "read succeeds");
                Assert.True(actual != null, "snapshot returned");
                Assert.True(actual.InstallIdentity == expected.InstallIdentity, "install identity");
                Assert.Equal(expected.TypeKeys.Length, actual.TypeKeys.Length, "type key count");
                for (int i = 0; i < expected.TypeKeys.Length; i++)
                {
                    Assert.True(
                        expected.TypeKeys[i] == actual.TypeKeys[i],
                        "type key " + i + " round-trips null and empty distinctly");
                }
                Assert.Equal(expected.Entries.Length, actual.Entries.Length, "entry count");
                for (int i = 0; i < expected.Entries.Length; i++)
                {
                    var expectedEntry = expected.Entries[i];
                    var actualEntry = actual.Entries[i];
                    Assert.True(expectedEntry.Guid == actualEntry.Guid, "entry guid");
                    Assert.True(expectedEntry.Name == actualEntry.Name, "entry name");
                    Assert.True(expectedEntry.CoreLibrary == actualEntry.CoreLibrary, "entry core");
                    Assert.Equal(expectedEntry.Exposure, actualEntry.Exposure, "entry exposure");
                    AssertPorts(expectedEntry.Inputs, actualEntry.Inputs, "inputs " + i);
                    AssertPorts(expectedEntry.Outputs, actualEntry.Outputs, "outputs " + i);
                }
                Assert.Equal(
                    expected.Compatibility.Length,
                    actual.Compatibility.Length,
                    "compatibility count");
                for (int i = 0; i < expected.Compatibility.Length; i++)
                {
                    var expectedRecord = expected.Compatibility[i];
                    var actualRecord = actual.Compatibility[i];
                    Assert.Equal(
                        expectedRecord.ProducerType,
                        actualRecord.ProducerType,
                        "compatibility producer");
                    Assert.Equal(
                        expectedRecord.ConsumerType,
                        actualRecord.ConsumerType,
                        "compatibility consumer");
                    Assert.True(expectedRecord.Result == actualRecord.Result, "compatibility result");
                }
                Assert.True(readStream.Position == readStream.Length, "read consumes entire stream");
            }
        }

        private static void AssertPorts(SearchIndexPort[] expected, SearchIndexPort[] actual, string context)
        {
            Assert.True(expected != null && actual != null, context + " present");
            Assert.Equal(expected.Length, actual.Length, context + " count");
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.Equal(expected[i].TypeIndex, actual[i].TypeIndex, context + " type index");
                Assert.Equal(expected[i].Aliases.Length, actual[i].Aliases.Length, context + " aliases");
                for (int j = 0; j < expected[i].Aliases.Length; j++)
                {
                    Assert.True(
                        expected[i].Aliases[j] == actual[i].Aliases[j],
                        context + " alias " + j);
                }
            }
        }

        private static void AssertRejected(byte[] bytes, string message)
        {
            using (var stream = new MemoryStream(bytes))
            {
                Assert.True(!SearchIndexFile.TryRead(stream, out var snapshot), message);
                Assert.True(snapshot == null, message + " leaves snapshot null");
            }
        }

        private static byte[] Raw(int magic, int version, Action<BinaryWriter> body)
        {
            using (var stream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
                {
                    writer.Write(magic);
                    writer.Write(version);
                    writer.Write(0x1122334455667788UL);
                    body?.Invoke(writer);
                }
                return stream.ToArray();
            }
        }

        private static void WriteEmptyCounts(BinaryWriter writer)
        {
            writer.Write(0);
            writer.Write(0);
            writer.Write(0);
        }

        private static void TruncatedAndRandom()
        {
            byte[] valid;
            using (var stream = new MemoryStream())
            {
                SearchIndexFile.Write(stream, CreateSnapshot());
                valid = stream.ToArray();
            }

            for (int length = 0; length < valid.Length; length++)
            {
                byte[] prefix = new byte[length];
                Buffer.BlockCopy(valid, 0, prefix, 0, length);
                AssertRejected(prefix, "truncated at " + length);
            }

            var random = new byte[128];
            for (int i = 0; i < random.Length; i++)
                random[i] = (byte)(i * 37 + 11);
            AssertRejected(random, "random bytes");
        }

        private static void WrongHeader()
        {
            byte[] valid = Raw(Magic, SearchIndexFile.SchemaVersion, WriteEmptyCounts);
            using (var stream = new MemoryStream(valid))
            {
                Assert.True(SearchIndexFile.TryRead(stream, out var snapshot), "minimal file accepted");
                Assert.True(snapshot != null, "minimal snapshot");
            }
            AssertRejected(
                Raw(Magic + 1, SearchIndexFile.SchemaVersion, WriteEmptyCounts),
                "wrong magic");
            AssertRejected(
                Raw(Magic, SearchIndexFile.SchemaVersion + 1, WriteEmptyCounts),
                "wrong schema version");
        }

        private static void HeaderIdentity()
        {
            var expected = CreateSnapshot();
            byte[] bytes;
            using (var stream = new MemoryStream())
            {
                SearchIndexFile.Write(stream, expected);
                bytes = stream.ToArray();
            }
            using (var stream = new MemoryStream(bytes))
            {
                Assert.True(SearchIndexFile.TryReadHeader(stream, out ulong identity), "header reads");
                Assert.True(identity == expected.InstallIdentity, "header identity matches");
            }
            using (var stream = new MemoryStream(new byte[] { 1, 2, 3 }))
            {
                Assert.True(!SearchIndexFile.TryReadHeader(stream, out _), "short header rejected");
            }
        }

        private static void TrailingData()
        {
            byte[] valid;
            using (var stream = new MemoryStream())
            {
                SearchIndexFile.Write(stream, CreateSnapshot());
                valid = stream.ToArray();
            }
            byte[] extra = new byte[valid.Length + 1];
            Buffer.BlockCopy(valid, 0, extra, 0, valid.Length);
            extra[valid.Length] = 0x7F;
            AssertRejected(extra, "trailing byte");
        }

        private static void InvalidBounds()
        {
            AssertRejected(
                Raw(Magic, SearchIndexFile.SchemaVersion, writer =>
                {
                    writer.Write(-1);
                    writer.Write(0);
                    writer.Write(0);
                }),
                "negative type count");
            AssertRejected(
                Raw(Magic, SearchIndexFile.SchemaVersion, writer =>
                {
                    writer.Write(100001);
                    writer.Write(0);
                    writer.Write(0);
                }),
                "type count above maximum");
            AssertRejected(
                Raw(Magic, SearchIndexFile.SchemaVersion, writer =>
                {
                    writer.Write(0);
                    writer.Write(-1);
                    writer.Write(0);
                }),
                "negative entry count");
            AssertRejected(
                Raw(Magic, SearchIndexFile.SchemaVersion, writer =>
                {
                    writer.Write(0);
                    writer.Write(100001);
                    writer.Write(0);
                }),
                "entry count above maximum");
            AssertRejected(
                Raw(Magic, SearchIndexFile.SchemaVersion, writer =>
                {
                    writer.Write(0);
                    writer.Write(0);
                    writer.Write(-1);
                }),
                "negative compatibility count");
            AssertRejected(
                Raw(Magic, SearchIndexFile.SchemaVersion, writer =>
                {
                    writer.Write(0);
                    writer.Write(0);
                    writer.Write(2000001);
                }),
                "compatibility count above maximum");

            AssertRejected(
                Raw(Magic, SearchIndexFile.SchemaVersion, writer =>
                {
                    writer.Write(1);
                    writer.Write(0);
                    writer.Write(0);
                    writer.Write(-2);
                }),
                "negative string length");
            AssertRejected(
                Raw(Magic, SearchIndexFile.SchemaVersion, writer =>
                {
                    writer.Write(1);
                    writer.Write(0);
                    writer.Write(0);
                    writer.Write(65537);
                }),
                "string length above maximum");

            AssertRejected(
                Raw(Magic, SearchIndexFile.SchemaVersion, writer =>
                {
                    writer.Write(1);
                    writer.Write(1);
                    writer.Write(0);
                    writer.Write(0);
                    writer.Write(new byte[16]);
                    writer.Write(-1);
                    writer.Write(false);
                    writer.Write(0);
                    writer.Write(4097);
                }),
                "port count above maximum");

            AssertRejected(
                Raw(Magic, SearchIndexFile.SchemaVersion, writer =>
                {
                    writer.Write(1);
                    writer.Write(1);
                    writer.Write(0);
                    writer.Write(0);
                    writer.Write(new byte[16]);
                    writer.Write(-1);
                    writer.Write(false);
                    writer.Write(0);
                    writer.Write(1);
                    writer.Write(0);
                    writer.Write(65);
                }),
                "alias count above maximum");

            AssertRejected(
                Raw(Magic, SearchIndexFile.SchemaVersion, writer =>
                {
                    writer.Write(1);
                    writer.Write(1);
                    writer.Write(0);
                    writer.Write(0);
                    writer.Write(new byte[16]);
                    writer.Write(-1);
                    writer.Write(false);
                    writer.Write(0);
                    writer.Write(1);
                    writer.Write(1);
                }),
                "port type index out of range");

            AssertRejected(
                Raw(Magic, SearchIndexFile.SchemaVersion, writer =>
                {
                    writer.Write(1);
                    writer.Write(0);
                    writer.Write(1);
                    writer.Write(0);
                    writer.Write(1);
                    writer.Write(0);
                    writer.Write(false);
                }),
                "compatibility producer out of range");

            AssertRejected(
                Raw(Magic, SearchIndexFile.SchemaVersion, writer =>
                {
                    writer.Write(1);
                    writer.Write(0);
                    writer.Write(1);
                    writer.Write(0);
                    writer.Write(0);
                    writer.Write(-1);
                    writer.Write(false);
                }),
                "compatibility consumer out of range");
        }
    }
}
