// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;

namespace Blendify
{
    /// <summary>Type-compatibility ranking for auto-connecting sockets.</summary>
    internal static class SocketMatching
    {
        /// <param name="genericType">Open-ended wire type, e.g. Grasshopper's IGH_Goo.</param>
        public static int Score(Type candidate, Type other, Type genericType)
        {
            if (candidate == null || other == null)
                return 2;
            if (candidate == other)
                return 4;
            if (candidate == genericType || other == genericType)
                return 3;
            if (candidate.IsAssignableFrom(other) || other.IsAssignableFrom(candidate))
                return 2;
            return 1; // Grasshopper itself allows any connection; keep this as a last resort.
        }
    }
}
