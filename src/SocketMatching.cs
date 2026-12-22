// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;

namespace Blendify
{
    /// <summary>Multipliers controlling socket compatibility, alias and library ranking.</summary>
    internal readonly record struct SocketRankingWeights(
        double ExactBoost,
        double CompatibleWeight,
        double FallbackWeight,
        double AliasBoost,
        double CoreBoost)
    {
        public static SocketRankingWeights Default { get; } =
            new SocketRankingWeights(2.0, 1.0, 0.5, 1.5, 1.5);

        public SocketRankingWeights Normalize()
        {
            var defaults = Default;
            return new SocketRankingWeights(
                Sanitize(ExactBoost, defaults.ExactBoost),
                Sanitize(CompatibleWeight, defaults.CompatibleWeight),
                Sanitize(FallbackWeight, defaults.FallbackWeight),
                Sanitize(AliasBoost, defaults.AliasBoost),
                Sanitize(CoreBoost, defaults.CoreBoost));
        }

        private static double Sanitize(double value, double fallback)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.0)
                return fallback;
            return Math.Min(value, 100.0);
        }
    }

    /// <summary>Directed type-compatibility ranking for auto-connecting sockets.</summary>
    internal static class SocketMatching
    {
        /// <param name="producer">Type of the data the output produces.</param>
        /// <param name="consumer">Type of the data the input consumes.</param>
        /// <param name="genericType">Open-ended wire type, e.g. Grasshopper's IGH_Goo.</param>
        /// <param name="canConvert">
        /// Optional check for types Grasshopper can cast in the wire's direction.
        /// </param>
        public static int Score(
            Type producer,
            Type consumer,
            Type genericType,
            Func<Type, Type, bool> canConvert = null)
        {
            if (producer == null || consumer == null)
                return 2;
            if (producer == genericType || consumer == genericType)
                return 2; // Generic sockets are wildcards, never exact matches.
            if (producer == consumer)
                return 4;
            if (consumer.IsAssignableFrom(producer))
                return 3;
            if (canConvert != null && canConvert(producer, consumer))
                return 3; // Castable types are compatible with the wire's target.
            return 1; // Grasshopper itself allows any connection; keep this as a last resort.
        }

        /// <summary>Whether a producer can feed a consumer without Grasshopper's fallback conversion.</summary>
        public static bool IsCompatible(
            Type producer,
            Type consumer,
            Type genericType,
            Func<Type, Type, bool> canConvert = null)
            => Score(producer, consumer, genericType, canConvert) >= 2;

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

        /// <summary>
        /// Weight of a socket match: the configured multiplier for exact, compatible or
        /// fallback types, further multiplied when a socket alias matches.
        /// </summary>
        public static double SocketWeight(
            int compatibilityScore,
            bool aliasMatch,
            SocketRankingWeights weights)
        {
            double weight = compatibilityScore == ExactScore
                ? weights.ExactBoost
                : compatibilityScore >= 2 ? weights.CompatibleWeight : weights.FallbackWeight;
            if (aliasMatch)
                weight *= weights.AliasBoost;
            return weight;
        }

        /// <summary>
        /// Whether a candidate outranks the incumbent by socket weight, then compatibility.
        /// </summary>
        public static bool IsBetter(
            int score,
            bool aliasMatch,
            int bestScore,
            bool bestAliasMatch,
            SocketRankingWeights weights)
        {
            double weight = SocketWeight(score, aliasMatch, weights);
            double bestWeight = SocketWeight(bestScore, bestAliasMatch, weights);
            if (weight != bestWeight)
                return weight > bestWeight;
            return score > bestScore;
        }

        /// <summary>
        /// Priority weight for a search hit: Grasshopper's raw match weight multiplied by
        /// the socket weights and the core-library weight.
        /// </summary>
        public static double PriorityWeight(
            double matchWeight,
            int compatibilityScore,
            bool isCoreLibrary,
            bool aliasMatch,
            SocketRankingWeights weights)
        {
            double weight = matchWeight * SocketWeight(compatibilityScore, aliasMatch, weights);
            if (isCoreLibrary)
                weight *= weights.CoreBoost;
            return weight;
        }

        /// <summary>Upper bound on <see cref="PriorityWeight"/> for the given weights.</summary>
        public static double MaximumPriorityWeight(double matchWeight, SocketRankingWeights weights)
        {
            double baseMaximum = Math.Max(
                0.0,
                Math.Max(weights.ExactBoost, Math.Max(weights.CompatibleWeight, weights.FallbackWeight)));
            double aliasMaximum = Math.Max(1.0, weights.AliasBoost);
            double coreMaximum = Math.Max(1.0, weights.CoreBoost);
            return matchWeight * baseMaximum * aliasMaximum * coreMaximum;
        }
    }
}
