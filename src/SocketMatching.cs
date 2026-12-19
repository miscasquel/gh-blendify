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

        /// <summary>Whether a producer can feed a consumer without Grasshopper's fallback conversion.</summary>
        public static bool IsCompatible(Type producer, Type consumer, Type genericType)
            => Score(producer, consumer, genericType) >= 2;

        /// <summary>
        /// Whether two socket names match, ignoring case and outer whitespace.
        /// The idea of using matching socket names to break tie-breaks between equally
        /// </summary>
        public static bool NameMatch(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
                return false;
            return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Whether a candidate outranks the incumbent: higher score, then matching name.</summary>
        public static bool IsBetter(int score, bool nameMatch, int bestScore, bool bestNameMatch)
            => score > bestScore || (score == bestScore && nameMatch && !bestNameMatch);

        private const int ExactScore = 4;
        private const double ExactBoost = 2.0;
        private const double CoreBoost = 1.5;

        /// <summary>
        /// Priority weight for a search hit: exact socket types outrank merely compatible
        /// ones and core Grasshopper libraries outrank third-party, user or cluster objects.
        /// </summary>
        public static double PriorityWeight(double matchWeight, int compatibilityScore, bool isCoreLibrary)
        {
            double weight = matchWeight;
            if (compatibilityScore == ExactScore)
                weight *= ExactBoost;
            if (isCoreLibrary)
                weight *= CoreBoost;
            return weight;
        }

        /// <summary>Upper bound on <see cref="PriorityWeight"/> for a raw match weight.</summary>
        public static double MaximumPriorityWeight(double matchWeight)
            => matchWeight * ExactBoost * CoreBoost;
    }
}
