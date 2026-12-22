// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;

namespace Blendify.Tests
{
    internal static class Program
    {
        private static int Main()
        {
            var tests = new List<(string Name, Action Run)>();
            GeometryTests.Register(tests);
            InsertOffsetTests.Register(tests);
            SocketTests.Register(tests);
            InsertionRoutingTests.Register(tests);
            OptionsTests.Register(tests);
            SettingsStoreTests.Register(tests);
            CaptureSessionTests.Register(tests);
            SearchIndexTests.Register(tests);

            int failed = 0;
            foreach (var test in tests)
            {
                try
                {
                    test.Run();
                }
                catch (Exception ex)
                {
                    failed++;
                    Console.WriteLine("FAIL " + test.Name + ": " + ex.Message);
                }
            }

            Console.WriteLine($"{tests.Count - failed}/{tests.Count} tests passed");
            return failed == 0 ? 0 : 1;
        }
    }

    internal static class Assert
    {
        public static void True(bool condition, string message)
        {
            if (!condition)
                throw new Exception(message);
        }

        public static void Equal(int expected, int actual, string message)
        {
            if (expected != actual)
                throw new Exception($"{message}: expected {expected}, got {actual}");
        }

        public static void Near(float expected, float actual, float tolerance, string message)
        {
            if (Math.Abs(expected - actual) > tolerance)
                throw new Exception($"{message}: expected {expected} ± {tolerance}, got {actual}");
        }
    }
}
