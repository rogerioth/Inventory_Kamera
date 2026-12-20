using System;

namespace InventoryKamera
{
    /// <summary>
    /// Shared ascension math for characters and weapons. Both compute the
    /// ascension tier from level + ascended flag over the same bounds; only
    /// the maximum leveled tier differs (characters 100, weapons 90).
    /// </summary>
    internal static class AscensionMath
    {
        /// <summary>
        /// Returns the ascension tier (0-6) for a level/ascended pair.
        /// <paramref name="bounds"/> are the levels where the next tier
        /// becomes available; below a bound - or exactly on it while not
        /// ascended - the current tier applies. Levels beyond
        /// <paramref name="maxLevel"/> map back to 0.
        /// </summary>
        internal static int FromLevel(int level, bool ascended, int[] bounds, int maxLevel)
        {
            for (int i = 0; i < bounds.Length; i++)
            {
                int bound = bounds[i];
                if (level < bound || (level == bound && !ascended))
                {
                    return i;
                }
            }

            return level <= maxLevel ? bounds.Length : 0;
        }

        // The bounds Character and Weapon pass; the two helpers below work from an export alone.
        private static readonly int[] Bounds = { 20, 40, 50, 60, 70, 80 };

        /// <summary>
        /// The tier for a level and its ascended flag.
        /// </summary>
        internal static int AscensionOf(int level, bool ascended, int maxLevel)
        {
            return FromLevel(level, ascended, Bounds, maxLevel);
        }

        /// <summary>
        /// True when an export's ascension tier is above what its level alone gives: the item
        /// was ascended at a bound level. An export keeps the tier, not the flag.
        /// </summary>
        internal static bool AscendedAt(int level, int ascension, int maxLevel)
        {
            return ascension > FromLevel(level, false, Bounds, maxLevel);
        }
    }
}
