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
            tests.Add(("search priority exact and core", PriorityWeight));
            tests.Add(("socket name matching", NameMatch));
            tests.Add(("tie-break candidate ranking", CandidateRanking));
        }

        private static void NameMatch()
        {
            Assert.True(SocketMatching.NameMatch("Curve", "Curve"), "exact name");
            Assert.True(SocketMatching.NameMatch(" curve ", "CURVE"), "trimmed case-insensitive");
            Assert.True(!SocketMatching.NameMatch("Curve", "Surface"), "different names");
            Assert.True(!SocketMatching.NameMatch("", "Curve"), "blank left");
            Assert.True(!SocketMatching.NameMatch("Curve", "   "), "blank right");
            Assert.True(!SocketMatching.NameMatch(null, "Curve"), "null left");
            Assert.True(!SocketMatching.NameMatch("Curve", null), "null right");
        }

        private static void CandidateRanking()
        {
            Assert.True(SocketMatching.IsBetter(4, false, 3, true), "higher score wins despite name");
            Assert.True(SocketMatching.IsBetter(3, true, 3, false), "name match breaks equal scores");
            Assert.True(!SocketMatching.IsBetter(3, false, 3, true), "incumbent name match is kept");
            Assert.True(!SocketMatching.IsBetter(3, false, 3, false), "full tie keeps incumbent");
            Assert.True(!SocketMatching.IsBetter(3, true, 3, true), "two name matches keep incumbent");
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
                SocketMatching.PriorityWeight(100, 4, false) > SocketMatching.PriorityWeight(100, 3, false),
                "exact outranks compatible");
            Assert.True(
                SocketMatching.PriorityWeight(100, 3, true) > SocketMatching.PriorityWeight(100, 3, false),
                "core outranks third-party");
            Assert.True(
                SocketMatching.PriorityWeight(100, 4, true) > SocketMatching.PriorityWeight(100, 3, true),
                "exact outranks compatible within core");
            Assert.True(
                SocketMatching.PriorityWeight(100, 4, true) > SocketMatching.PriorityWeight(100, 4, false),
                "core breaks exact ties");
            Assert.True(
                SocketMatching.PriorityWeight(0, 4, true) == 0,
                "zero weight stays zero");
            Assert.True(
                SocketMatching.MaximumPriorityWeight(100)
                    >= SocketMatching.PriorityWeight(100, 4, true),
                "maximum priority covers exact core matches");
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
