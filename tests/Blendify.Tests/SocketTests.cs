// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;

namespace Blendify.Tests
{
    internal static class SocketTests
    {
        private class Base { }
        private sealed class Derived : Base { }
        private sealed class Other { }
        private class Generic { }
        private sealed class DerivedGeneric : Generic { }

        public static void Register(List<(string Name, Action Run)> tests)
        {
            tests.Add(("socket score exact and generic", ExactAndGeneric));
            tests.Add(("socket score directed assignable and fallback", AssignableAndFallback));
            tests.Add(("socket score null types", NullTypes));
            tests.Add(("socket score converted types", ConvertedTypes));
            tests.Add(("socket compatibility predicate", Compatible));
            tests.Add(("search priority exact, alias and core", PriorityWeightDefault));
            tests.Add(("configurable socket ranking weights", ConfigurableWeights));
            tests.Add(("socket alias matching", AliasMatch));
            tests.Add(("weighted candidate ranking", CandidateRanking));
        }

        private static void AliasMatch()
        {
            Assert.True(SocketMatching.AliasMatch("Curve", "Curve"), "exact name");
            Assert.True(SocketMatching.AliasMatch(" curve ", "CURVE"), "trimmed case-insensitive");
            Assert.True(!SocketMatching.AliasMatch("Curve", "Surface"), "different names");
            Assert.True(!SocketMatching.AliasMatch("", "Curve"), "blank left");
            Assert.True(!SocketMatching.AliasMatch("Curve", "   "), "blank right");
            Assert.True(!SocketMatching.AliasMatch(null, "Curve"), "null left");
            Assert.True(!SocketMatching.AliasMatch("Curve", null), "null right");

            Assert.True(
                SocketMatching.AliasMatch(new[] { "Curve", "Crv" }, new[] { "CRV" }),
                "nickname matches alias list");
            Assert.True(
                SocketMatching.AliasMatch(new[] { "Crv" }, new[] { "Curve", "crv" }),
                "name or nickname accepted either way");
            Assert.True(
                !SocketMatching.AliasMatch(new[] { "Curve", "Crv" }, new[] { "Surface", "Srf" }),
                "no shared alias");
            Assert.True(
                !SocketMatching.AliasMatch(null, new[] { "Curve" }),
                "null alias list");
            Assert.True(
                !SocketMatching.AliasMatch(new[] { "Curve" }, null),
                "null other alias list");
        }

        private static bool IsBetter(int score, bool alias, int bestScore, bool bestAlias)
            => SocketMatching.IsBetter(score, alias, bestScore, bestAlias, SocketRankingWeights.Default);

        private static double PriorityWeight(double weight, int score, bool core, bool alias)
            => SocketMatching.PriorityWeight(weight, score, core, alias, SocketRankingWeights.Default);

        private static double MaximumPriorityWeight(double weight)
            => SocketMatching.MaximumPriorityWeight(weight, SocketRankingWeights.Default);

        private static void CandidateRanking()
        {
            Assert.True(IsBetter(4, false, 3, true), "exact type beats alias boost");
            Assert.True(IsBetter(3, true, 2, false), "alias raises a weaker match");
            Assert.True(IsBetter(3, true, 3, false), "alias breaks equal scores");
            Assert.True(IsBetter(2, false, 1, true), "compatible beats incompatible alias");
            Assert.True(!IsBetter(1, true, 2, false), "incompatible alias loses to compatible");
            Assert.True(!IsBetter(3, false, 3, true), "incumbent alias is kept");
            Assert.True(IsBetter(3, true, 2, true), "equal alias weights compare score");
            Assert.True(!IsBetter(2, true, 3, true), "lower score loses equal alias weight");
            Assert.True(!IsBetter(3, false, 3, false), "full tie keeps incumbent");
            Assert.True(!IsBetter(3, true, 3, true), "two alias matches keep incumbent");
        }

        private static int Score(Type producer, Type consumer)
            => SocketMatching.Score(producer, consumer, typeof(Generic));

        private static bool Compatible(Type producer, Type consumer)
            => SocketMatching.IsCompatible(producer, consumer, typeof(Generic));

        private static void Compatible()
        {
            Assert.True(Compatible(typeof(Base), typeof(Base)), "exact");
            Assert.True(Compatible(typeof(Derived), typeof(Base)), "base consumer accepts derived producer");
            Assert.True(!Compatible(typeof(Base), typeof(Derived)), "derived consumer rejects base producer");
            Assert.True(Compatible(typeof(Generic), typeof(Base)), "generic producer");
            Assert.True(Compatible(typeof(Base), typeof(Generic)), "generic consumer");
            Assert.True(Compatible(null, typeof(Base)), "null producer");
            Assert.True(Compatible(typeof(Base), null), "null consumer");
            Assert.True(!Compatible(typeof(Base), typeof(Other)), "unrelated");
        }

        private static void PriorityWeightDefault()
        {
            Assert.True(
                PriorityWeight(100, 4, false, false)
                    > PriorityWeight(100, 3, false, false),
                "exact outranks compatible");
            Assert.True(
                PriorityWeight(100, 3, true, false)
                    > PriorityWeight(100, 3, false, false),
                "core outranks third-party");
            Assert.True(
                PriorityWeight(100, 4, true, false)
                    > PriorityWeight(100, 3, true, false),
                "exact outranks compatible within core");
            Assert.True(
                PriorityWeight(100, 4, true, false)
                    > PriorityWeight(100, 4, false, false),
                "core breaks exact ties");
            Assert.True(
                PriorityWeight(100, 3, false, true)
                    > PriorityWeight(100, 3, false, false),
                "alias raises compatible priority");
            Assert.True(
                PriorityWeight(100, 3, false, true)
                    < PriorityWeight(100, 4, false, false),
                "alias does not overpower exact type");
            Assert.True(
                PriorityWeight(100, 4, false, true)
                    > PriorityWeight(100, 4, false, false),
                "alias raises exact priority");
            Assert.True(
                PriorityWeight(100, 1, false, true)
                    < PriorityWeight(100, 2, false, false),
                "alias does not lift incompatible fallback over compatible socket");
            Assert.True(
                PriorityWeight(0, 4, true, true) == 0,
                "zero weight stays zero");
            Assert.True(
                MaximumPriorityWeight(100)
                    >= PriorityWeight(100, 4, true, true),
                "maximum priority covers exact alias core matches");
        }

        private static void ConfigurableWeights()
        {
            var favorCompatible = new SocketRankingWeights(1.0, 2.0, 0.5, 1.5, 1.5);
            Assert.True(
                SocketMatching.IsBetter(3, false, 4, false, favorCompatible),
                "custom weights let compatible outrank exact");
            Assert.True(
                !SocketMatching.IsBetter(3, false, 4, false, SocketRankingWeights.Default),
                "default weights keep exact above compatible");
            Assert.True(
                SocketMatching.PriorityWeight(100, 3, false, false, favorCompatible)
                    > SocketMatching.PriorityWeight(100, 4, false, false, favorCompatible),
                "priority follows custom socket weights");
            Assert.True(
                SocketMatching.PriorityWeight(100, 4, true, false, new SocketRankingWeights(2, 1, 0.5, 1.5, 3))
                    > SocketMatching.PriorityWeight(100, 4, false, false, new SocketRankingWeights(2, 1, 0.5, 1.5, 3)),
                "custom core boost applies");
            Assert.True(
                SocketMatching.PriorityWeight(100, 4, false, true, new SocketRankingWeights(2, 1, 0.5, 4, 1.5))
                    > SocketMatching.PriorityWeight(100, 4, false, false, new SocketRankingWeights(2, 1, 0.5, 1, 1.5)),
                "custom alias boost applies");
            Assert.True(
                SocketMatching.SocketWeight(4, true, new SocketRankingWeights(2, 1, 0.5, 0.5, 1.5))
                    < SocketMatching.SocketWeight(4, false, new SocketRankingWeights(2, 1, 0.5, 0.5, 1.5)),
                "sub-one alias boost penalises alias");

            var weights = new SocketRankingWeights(3, 1.2, 0.4, 2, 4);
            Assert.True(
                SocketMatching.MaximumPriorityWeight(100, weights)
                    >= SocketMatching.PriorityWeight(100, 4, true, true, weights),
                "maximum priority covers custom weights");
            var subOne = new SocketRankingWeights(1, 1, 1, 0.5, 0.5);
            Assert.True(
                SocketMatching.MaximumPriorityWeight(100, subOne)
                    >= SocketMatching.PriorityWeight(100, 4, true, true, subOne),
                "maximum priority covers sub-one boosts");
        }

        private static void ExactAndGeneric()
        {
            Assert.Equal(4, Score(typeof(Base), typeof(Base)), "exact");
            Assert.Equal(4, Score(typeof(DerivedGeneric), typeof(DerivedGeneric)), "exact generic-derived");
            Assert.Equal(2, Score(typeof(Generic), typeof(Generic)), "generic-to-generic is wildcard");
            Assert.Equal(2, Score(typeof(DerivedGeneric), typeof(Generic)), "generic consumer is wildcard");
            Assert.Equal(2, Score(typeof(Generic), typeof(Base)), "generic producer");
            Assert.Equal(2, Score(typeof(Base), typeof(Generic)), "generic consumer");
        }

        private static void AssignableAndFallback()
        {
            Assert.Equal(3, Score(typeof(Derived), typeof(Base)), "base consumer accepts derived producer");
            Assert.Equal(1, Score(typeof(Base), typeof(Derived)), "derived consumer rejects base producer");
            Assert.Equal(1, Score(typeof(Base), typeof(Other)), "unrelated");
        }

        private static void NullTypes()
        {
            Assert.Equal(2, Score(null, typeof(Base)), "null producer");
            Assert.Equal(2, Score(typeof(Base), null), "null consumer");
        }

        private static void ConvertedTypes()
        {
            Func<Type, Type, bool> baseToOther = (p, c) => p == typeof(Base) && c == typeof(Other);
            Assert.Equal(
                3,
                SocketMatching.Score(typeof(Base), typeof(Other), typeof(Generic), baseToOther),
                "converted type is compatible");
            Assert.Equal(
                1,
                SocketMatching.Score(typeof(Other), typeof(Base), typeof(Generic), baseToOther),
                "conversion is directed");
            Assert.True(
                SocketMatching.IsCompatible(typeof(Base), typeof(Other), typeof(Generic), baseToOther),
                "converted type reports compatible");
            Assert.Equal(
                1,
                SocketMatching.Score(typeof(Base), typeof(Other), typeof(Generic), null),
                "no converter keeps fallback");
            Assert.True(
                SocketMatching.IsBetter(3, true, 2, false, SocketRankingWeights.Default),
                "alias boost raises a converted match");
            Assert.True(
                SocketMatching.PriorityWeight(100, 3, false, true, SocketRankingWeights.Default)
                    > SocketMatching.PriorityWeight(100, 3, false, false, SocketRankingWeights.Default),
                "converted match keeps alias weighting");

            int calls = 0;
            Func<Type, Type, bool> counting = (p, c) =>
            {
                calls++;
                return true;
            };
            SocketMatching.Score(typeof(Base), typeof(Base), typeof(Generic), counting);
            SocketMatching.Score(typeof(Derived), typeof(Base), typeof(Generic), counting);
            SocketMatching.Score(typeof(Generic), typeof(Base), typeof(Generic), counting);
            SocketMatching.Score(null, typeof(Base), typeof(Generic), counting);
            Assert.Equal(0, calls, "converter skipped when an earlier match applies");
        }
    }
}
