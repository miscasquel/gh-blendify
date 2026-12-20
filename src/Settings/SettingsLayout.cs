// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;

namespace Blendify
{
    /// <summary>Pure width math shared by the responsive settings layout.</summary>
    internal static class SettingsLayout
    {
        public const int MinimumWrapWidth = 80;

        public static int WrapWidth(int availableWidth, float weight, int horizontalMargin)
        {
            int available = Math.Max(160, availableWidth);
            int scaled = (int)Math.Round(available * weight) - horizontalMargin;
            return Math.Max(MinimumWrapWidth, scaled);
        }
    }
}
