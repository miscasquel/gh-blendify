// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;

namespace Blendify
{
    /// <summary>Directed type-compatibility ranking for auto-connecting sockets.</summary>
    internal static class SocketMatching
    {
        /// <param name="producer">Type of the data the output produces.</param>
        /// <param name="consumer">Type of the data the input consumes.</param>
        /// <param name="genericType">Open-ended wire type, e.g. Grasshopper's IGH_Goo.</param>
        public static int Score(Type producer, Type consumer, Type genericType)
        {
            if (producer == null || consumer == null)
                return 2;
            if (producer == consumer)
                return 4;
            if (consumer.IsAssignableFrom(producer))
                return 3;
            if (producer == genericType || consumer == genericType)
                return 2;
            return 1; // Grasshopper itself allows any connection; keep this as a last resort.
        }
    }
}
