namespace StuMillman.TownForge
{
    /// <summary>Everything a stage needs to generate: the state, its seed and the ground height.</summary>
    public sealed class GenerationContext
    {
        public GenerationContext(TownGenerationState state, uint seed, IHeightProvider heights)
        {
            State = state;
            Seed = seed;
            Heights = heights;
        }

        public TownGenerationState State { get; }

        /// <summary>The stage seed. Derive per-item seeds from it with <see cref="SeedUtil.Derive"/>.</summary>
        public uint Seed { get; }

        public IHeightProvider Heights { get; }

        /// <summary>Creates an RNG for one item, identified by a stable ID and its re-roll count.</summary>
        public Unity.Mathematics.Random CreateRng(int id = 0, int reroll = 0)
        {
            return SeedUtil.CreateRng(SeedUtil.Derive(Seed, id, reroll));
        }
    }
}
