// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;

namespace Blendify
{
    /// <summary>Side-independent view of a component socket used by insertion routing.</summary>
    internal readonly record struct RoutingSocket(
        int Index,
        string Name,
        string NickName,
        Type Type,
        bool Optional,
        bool HasPersistentData,
        bool StreamAccess);

    /// <summary>The original socket indices selected by the insertion router.</summary>
    internal readonly record struct RoutingChoice(int InputIndex, int OutputIndex)
    {
        public static RoutingChoice None => new RoutingChoice(-1, -1);
    }

    /// <summary>
    /// Picks the input and output of an inserted component together so that the old wire
    /// continues through the same active channel of the component.
    /// </summary>
    internal static class InsertionRouting
    {
        public static RoutingChoice Choose(
            IReadOnlyList<RoutingSocket> freeInputs,
            IReadOnlyList<RoutingSocket> activeInputs,
            IReadOnlyList<RoutingSocket> freeOutputs,
            RoutingSocket source,
            RoutingSocket target,
            Type genericType,
            Func<Type, Type, bool> canConvert,
            SocketRankingWeights weights)
        {
            if (freeOutputs == null || freeOutputs.Count == 0)
                return RoutingChoice.None;
            if (freeInputs == null || freeInputs.Count == 0)
                return new RoutingChoice(-1, ChooseOutput(activeInputs, freeOutputs, target, genericType, canConvert, weights));
            return ChoosePair(freeInputs, freeOutputs, source, target, genericType, canConvert, weights);
        }

        public static bool IsChannelPair(RoutingSocket input, RoutingSocket output)
        {
            bool label = AliasesMatch(input, output);
            bool sameType = input.Type != null && input.Type == output.Type;
            bool sameIndex = input.Index == output.Index;
            bool sameAccess = input.StreamAccess == output.StreamAccess;

            return (label && sameType) || (sameIndex && sameType) || (label && sameIndex && sameAccess);
        }

        private static int PrimaryInputRank(RoutingSocket socket)
            => (socket.Optional ? 0 : 2)
                + (socket.HasPersistentData ? 0 : 2)
                + (socket.StreamAccess ? 1 : 0);

        private static RoutingChoice ChoosePair(
            IReadOnlyList<RoutingSocket> freeInputs,
            IReadOnlyList<RoutingSocket> freeOutputs,
            RoutingSocket source,
            RoutingSocket target,
            Type genericType,
            Func<Type, Type, bool> canConvert,
            SocketRankingWeights weights)
        {
            RoutingChoice best = RoutingChoice.None;
            (int Supported, int Primary, int Linked, double Joint, double Entry, int Exit) bestKey = default;
            bool haveBest = false;

            foreach (var input in freeInputs)
            {
                int entryScore = SocketMatching.Score(source.Type, input.Type, genericType, canConvert);
                double entryWeight = SocketMatching.SocketWeight(
                    entryScore, AliasesMatch(source, input), weights);
                int primary = PrimaryInputRank(input);

                foreach (var output in freeOutputs)
                {
                    int exitScore = SocketMatching.Score(output.Type, target.Type, genericType, canConvert);
                    double exitWeight = SocketMatching.SocketWeight(
                        exitScore, AliasesMatch(output, target), weights);
                    var key = (
                        Supported: entryScore >= 2 && exitScore >= 2 ? 1 : 0,
                        Primary: primary,
                        Linked: IsChannelPair(input, output) ? 1 : 0,
                        Joint: entryWeight + exitWeight,
                        Entry: entryWeight,
                        Exit: exitScore);

                    if (haveBest && !IsBetter(key, bestKey))
                        continue;
                    haveBest = true;
                    bestKey = key;
                    best = new RoutingChoice(input.Index, output.Index);
                }
            }

            return best;
        }

        private static int ChooseOutput(
            IReadOnlyList<RoutingSocket> activeInputs,
            IReadOnlyList<RoutingSocket> freeOutputs,
            RoutingSocket target,
            Type genericType,
            Func<Type, Type, bool> canConvert,
            SocketRankingWeights weights)
        {
            int bestIndex = -1;
            (int Supported, int Linked, int LinkedPrimary, double Weight) bestKey = default;
            bool haveBest = false;

            foreach (var output in freeOutputs)
            {
                int exitScore = SocketMatching.Score(output.Type, target.Type, genericType, canConvert);
                double weight = SocketMatching.SocketWeight(
                    exitScore, AliasesMatch(output, target), weights);
                bool linked = false;
                int linkedPrimary = int.MinValue;
                if (activeInputs != null)
                {
                    foreach (var input in activeInputs)
                    {
                        if (!IsChannelPair(input, output))
                            continue;
                        linked = true;
                        linkedPrimary = Math.Max(linkedPrimary, PrimaryInputRank(input));
                    }
                }

                var key = (
                    Supported: exitScore >= 2 ? 1 : 0,
                    Linked: linked ? 1 : 0,
                    LinkedPrimary: linkedPrimary,
                    Weight: weight);
                if (haveBest && !IsBetter(key, bestKey))
                    continue;
                haveBest = true;
                bestKey = key;
                bestIndex = output.Index;
            }

            return bestIndex;
        }

        private static bool IsBetter<T>(T candidate, T incumbent)
            => Comparer<T>.Default.Compare(candidate, incumbent) > 0;

        private static bool AliasesMatch(RoutingSocket a, RoutingSocket b)
            => SocketMatching.AliasMatch(a.Name, b.Name)
                || SocketMatching.AliasMatch(a.Name, b.NickName)
                || SocketMatching.AliasMatch(a.NickName, b.Name)
                || SocketMatching.AliasMatch(a.NickName, b.NickName);
    }
}
