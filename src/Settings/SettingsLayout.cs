// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;

namespace Blendify
{
    /// <summary>Pure wrap-width math shared by responsive settings layout.</summary>
    internal static class SettingsLayout
    {
        public static int WrapWidth(int availableWidth, float weight, int horizontalMargin)
        {
            int available = Math.Max(160, availableWidth);
            return Math.Max(80, (int)Math.Round(available * weight) - horizontalMargin);
        }
    }
}
