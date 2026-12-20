// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;

namespace Blendify.Tests
{
    internal static class LayoutTests
    {
        public static void Register(List<(string Name, Action Run)> tests)
        {
            tests.Add(("settings wrap width scales and clamps", WrapWidth));
        }

        private static void WrapWidth()
        {
            Assert.Equal(296, SettingsLayout.WrapWidth(296, 1f, 0), "full width");
            Assert.Equal(137, SettingsLayout.WrapWidth(296, 0.49f, 8), "weighted width minus margins");
            Assert.Equal(160, SettingsLayout.WrapWidth(100, 1f, 0), "minimum available width");
            Assert.Equal(
                SettingsLayout.MinimumWrapWidth,
                SettingsLayout.WrapWidth(296, 0.1f, 0),
                "minimum wrap width");
        }
    }
}
