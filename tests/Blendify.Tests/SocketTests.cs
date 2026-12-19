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
        }

        private static int Score(Type producer, Type consumer)
            => SocketMatching.Score(producer, consumer, typeof(Generic));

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
