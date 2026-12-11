namespace StuMillman.TownForge
{
    /// <summary>
    /// Builds the blocks (areas between roads) after a road stage has generated its roads.
    /// Part of the Roads stage, but kept separate so a road generator can be paired with a
    /// different block builder (for example one that traces blocks from any street graph).
    /// </summary>
    public interface IBlockBuilder
    {
        /// <summary>
        /// Replaces <see cref="TownGenerationState.blocks"/> from the roads in the state, then
        /// re-applies the block overrides that still match.
        /// </summary>
        void Build(GenerationContext context);
    }
}
