// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;

namespace Blendify.Tests
{
    internal static class InsertionRoutingTests
    {
        private sealed class Number { }
        private sealed class GenericGoo { }

        private static readonly RoutingSocket KInput = Socket(0, "Keys", "K", typeof(Number));
        private static readonly RoutingSocket AInput =
            Socket(1, "Values A", "A", typeof(GenericGoo), optional: true);
        private static readonly RoutingSocket KOutput = Socket(0, "Keys", "K", typeof(Number));
        private static readonly RoutingSocket AOutput = Socket(1, "Values A", "A", typeof(GenericGoo));

        public static void Register(List<(string Name, Action Run)> tests)
        {
            tests.Add(("insertion routing sort list uses same channel", SortListChannel));
            tests.Add(("insertion routing sort list ignores output order", SortListReversedOutputs));
            tests.Add(("insertion routing list item prefers primary input", ListItemPrimaryInput));
            tests.Add(("insertion routing active wired input drives output", ActiveInputDrivesOutput));
            tests.Add(("insertion routing unpaired component falls back to target", UnpairedFallback));
            tests.Add(("insertion routing channel pairing rejects index collision", ChannelPairRejectsCollision));
        }

        private static RoutingSocket Socket(
            int index,
            string name,
            string nickname,
            Type type,
            bool optional = false,
            bool persistent = false,
            bool stream = true)
            => new RoutingSocket(index, name, nickname, type, optional, persistent, stream);

        private static RoutingSocket Endpoint(string name, Type type)
            => Socket(-1, name, name, type);

        private static RoutingChoice Choose(
            IReadOnlyList<RoutingSocket> inputs,
            IReadOnlyList<RoutingSocket> outputs,
            RoutingSocket source,
            RoutingSocket target,
            IReadOnlyList<RoutingSocket> activeInputs = null)
            => InsertionRouting.Choose(
                inputs,
                activeInputs ?? Array.Empty<RoutingSocket>(),
                outputs,
                source,
                target,
                typeof(GenericGoo),
                null,
                SocketRankingWeights.Default);

        private static void SortListChannel()
        {
            var choice = Choose(
                new[] { KInput, AInput },
                new[] { KOutput, AOutput },
                Endpoint("Z", typeof(Number)),
                Endpoint("L", typeof(GenericGoo)));

            Assert.Equal(0, choice.InputIndex, "sort list chooses K input");
            Assert.Equal(0, choice.OutputIndex, "sort list chooses K output");
        }

        private static void SortListReversedOutputs()
        {
            var choice = Choose(
                new[]
                {
                    Socket(0, "Values A", "A", typeof(GenericGoo), optional: true),
                    Socket(1, "Keys", "K", typeof(Number)),
                },
                new[]
                {
                    Socket(0, "Values A", "A", typeof(GenericGoo)),
                    Socket(1, "Keys", "K", typeof(Number)),
                },
                Endpoint("Z", typeof(Number)),
                Endpoint("L", typeof(GenericGoo)));

            Assert.Equal(1, choice.InputIndex, "reversed sort list still chooses K input");
            Assert.Equal(1, choice.OutputIndex, "reversed sort list still chooses K output");
        }

        private static void ListItemPrimaryInput()
        {
            var listInput = Socket(0, "List", "L", typeof(GenericGoo));
            var indexInput = Socket(1, "Index", "i", typeof(Number), persistent: true, stream: false);
            var wrapInput = Socket(2, "Wrap", "W", typeof(bool), persistent: true, stream: false);
            var itemOutput = Socket(0, "Item", "i", typeof(GenericGoo), stream: false);

            var choice = Choose(
                new[] { listInput, indexInput, wrapInput },
                new[] { itemOutput },
                Endpoint("N", typeof(Number)),
                Endpoint("T", typeof(GenericGoo)));

            Assert.Equal(0, choice.InputIndex, "list item chooses List input over exact Index knob");
            Assert.Equal(0, choice.OutputIndex, "list item chooses its Item output");
        }

        private static void ActiveInputDrivesOutput()
        {
            var choice = Choose(
                Array.Empty<RoutingSocket>(),
                new[] { AOutput, KOutput },
                Endpoint("Z", typeof(Number)),
                Endpoint("L", typeof(GenericGoo)),
                activeInputs: new[] { KInput });

            Assert.Equal(-1, choice.InputIndex, "wired input side is untouched");
            Assert.Equal(KOutput.Index, choice.OutputIndex, "active K input drives K output");
        }

        private static void UnpairedFallback()
        {
            var choice = Choose(
                new[] { Socket(0, "Point", "P", typeof(Number)) },
                new[]
                {
                    Socket(0, "X component", "X", typeof(Number), stream: false),
                    Socket(1, "Y component", "Y", typeof(Number), stream: false),
                },
                Endpoint("Point", typeof(Number)),
                Endpoint("Target", typeof(Number)));

            Assert.Equal(0, choice.InputIndex, "single input is selected");
            Assert.Equal(0, choice.OutputIndex, "unpaired outputs tie-break in socket order");
        }

        private static void ChannelPairRejectsCollision()
        {
            var indexInput = Socket(1, "Index", "i", typeof(Number), persistent: true, stream: false);
            var itemOutput = Socket(0, "Item", "i", typeof(GenericGoo), stream: false);

            Assert.True(
                !InsertionRouting.IsChannelPair(indexInput, itemOutput),
                "label-only collision is not a channel pair");
            Assert.True(
                InsertionRouting.IsChannelPair(KInput, KOutput),
                "matching label, type and index is a channel pair");
        }
    }
}
