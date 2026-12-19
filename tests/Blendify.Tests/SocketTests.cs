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
        private sealed class Generic { }

        public static void Register(List<(string Name, Action Run)> tests)
        {
            tests.Add(("socket score exact and generic", ExactAndGeneric));
            tests.Add(("socket score directed assignable and fallback", AssignableAndFallback));
            tests.Add(("socket score null types", NullTypes));
            tests.Add(("socket compatibility predicate", Compatible));
            tests.Add(("search priority exact, alias and core", PriorityWeight));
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

        private static void CandidateRanking()
        {
            Assert.True(SocketMatching.IsBetter(4, false, 3, true), "exact type beats alias boost");
            Assert.True(SocketMatching.IsBetter(3, true, 2, false), "alias raises a weaker match");
            Assert.True(SocketMatching.IsBetter(3, true, 3, false), "alias breaks equal scores");
            Assert.True(SocketMatching.IsBetter(2, false, 1, true), "compatible beats incompatible alias");
            Assert.True(!SocketMatching.IsBetter(1, true, 2, false), "incompatible alias loses to compatible");
            Assert.True(!SocketMatching.IsBetter(3, false, 3, true), "incumbent alias is kept");
            Assert.True(SocketMatching.IsBetter(3, true, 2, true), "equal alias weights compare score");
            Assert.True(!SocketMatching.IsBetter(2, true, 3, true), "lower score loses equal alias weight");
            Assert.True(!SocketMatching.IsBetter(3, false, 3, false), "full tie keeps incumbent");
            Assert.True(!SocketMatching.IsBetter(3, true, 3, true), "two alias matches keep incumbent");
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

        private static void PriorityWeight()
        {
            Assert.True(
                SocketMatching.PriorityWeight(100, 4, false, false)
                    > SocketMatching.PriorityWeight(100, 3, false, false),
                "exact outranks compatible");
            Assert.True(
                SocketMatching.PriorityWeight(100, 3, true, false)
                    > SocketMatching.PriorityWeight(100, 3, false, false),
                "core outranks third-party");
            Assert.True(
                SocketMatching.PriorityWeight(100, 4, true, false)
                    > SocketMatching.PriorityWeight(100, 3, true, false),
                "exact outranks compatible within core");
            Assert.True(
                SocketMatching.PriorityWeight(100, 4, true, false)
                    > SocketMatching.PriorityWeight(100, 4, false, false),
                "core breaks exact ties");
            Assert.True(
                SocketMatching.PriorityWeight(100, 3, false, true)
                    > SocketMatching.PriorityWeight(100, 3, false, false),
                "alias raises compatible priority");
            Assert.True(
                SocketMatching.PriorityWeight(100, 3, false, true)
                    < SocketMatching.PriorityWeight(100, 4, false, false),
                "alias does not overpower exact type");
            Assert.True(
                SocketMatching.PriorityWeight(100, 4, false, true)
                    > SocketMatching.PriorityWeight(100, 4, false, false),
                "alias raises exact priority");
            Assert.True(
                SocketMatching.PriorityWeight(100, 1, false, true)
                    < SocketMatching.PriorityWeight(100, 2, false, false),
                "alias does not lift incompatible fallback over compatible socket");
            Assert.True(
                SocketMatching.PriorityWeight(0, 4, true, true) == 0,
                "zero weight stays zero");
            Assert.True(
                SocketMatching.MaximumPriorityWeight(100)
                    >= SocketMatching.PriorityWeight(100, 4, true, true),
                "maximum priority covers exact alias core matches");
        }

        private static void ExactAndGeneric()
        {
            Assert.Equal(4, Score(typeof(Base), typeof(Base)), "exact");
            Assert.Equal(4, Score(typeof(Generic), typeof(Generic)), "generic exact");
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
    }
}
