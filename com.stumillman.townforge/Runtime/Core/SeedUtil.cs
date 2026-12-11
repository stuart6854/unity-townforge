using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Deterministic seed derivation. Every random choice in generation should use an RNG
    /// created from a seed derived here: never UnityEngine.Random, and never anything that
    /// depends on collection iteration order.
    /// </summary>
    public static class SeedUtil
    {
        /// <summary>
        /// Derives a child seed from a stage seed, a stable ID and a re-roll counter.
        /// Re-rolling one item (bumping <paramref name="reroll"/>) changes only that item.
        /// </summary>
        public static uint Derive(uint stageSeed, int id, int reroll = 0)
        {
            uint hash = math.hash(new uint3(stageSeed, (uint)id, (uint)reroll));
            return hash == 0 ? 1u : hash; // Unity.Mathematics.Random requires a non-zero seed.
        }

        public static Unity.Mathematics.Random CreateRng(uint seed)
        {
            return new Unity.Mathematics.Random(seed == 0 ? 1u : seed);
        }
    }
}
