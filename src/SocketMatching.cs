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
        /// Whether two socket names or nicknames match, ignoring case and outer whitespace.
        /// Either spelling can act as the socket's alias.
        /// </summary>
        public static bool AliasMatch(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
                return false;
            return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Whether either side has a name or nickname matching the other.</summary>
        public static bool AliasMatch(string[] a, string[] b)
        {
            if (a == null || b == null)
                return false;
            foreach (var alias in a)
            {
                if (string.IsNullOrWhiteSpace(alias))
                    continue;
                foreach (var other in b)
                    if (AliasMatch(alias, other))
                        return true;
            }
            return false;
        }

        private const int ExactScore = 4;
        private const double ExactBoost = 2.0;
        private const double AliasBoost = 1.5;
        private const double CoreBoost = 1.5;

        /// <summary>
        /// Weight of a socket match: exact types outrank compatible ones, incompatible
        /// fallbacks stay below both, and an alias match adds a strong boost without
        /// outranking an exact type or lifting an incompatible fallback over a compatible one.
        /// </summary>
        public static double SocketWeight(int compatibilityScore, bool aliasMatch)
        {
            double weight = compatibilityScore == ExactScore
                ? ExactBoost
                : compatibilityScore >= 2 ? 1.0 : 0.5;
            if (aliasMatch)
                weight *= AliasBoost;
            return weight;
        }

        /// <summary>
        /// Whether a candidate outranks the incumbent by socket weight, then compatibility.
        /// </summary>
        public static bool IsBetter(int score, bool aliasMatch, int bestScore, bool bestAliasMatch)
        {
            double weight = SocketWeight(score, aliasMatch);
            double bestWeight = SocketWeight(bestScore, bestAliasMatch);
            if (weight != bestWeight)
                return weight > bestWeight;
            return score > bestScore;
        }

        /// <summary>
        /// Priority weight for a search hit: exact socket types outrank merely compatible
        /// ones, a socket alias match adds a strong boost, and core Grasshopper libraries
        /// outrank third-party, user or cluster objects.
        /// </summary>
        public static double PriorityWeight(
            double matchWeight,
            int compatibilityScore,
            bool isCoreLibrary,
            bool aliasMatch)
        {
            double weight = matchWeight * SocketWeight(compatibilityScore, aliasMatch);
            if (isCoreLibrary)
                weight *= CoreBoost;
            return weight;
        }

        /// <summary>Upper bound on <see cref="PriorityWeight"/> for a raw match weight.</summary>
        public static double MaximumPriorityWeight(double matchWeight)
            => matchWeight * ExactBoost * AliasBoost * CoreBoost;
    }
}
