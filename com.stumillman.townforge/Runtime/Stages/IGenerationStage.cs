namespace StuMillman.TownForge
{
    /// <summary>
    /// One step of the town pipeline (roads, lots, buildings, dressing).
    /// A stage reads the outputs of earlier stages from the state and writes its own outputs.
    /// It must be deterministic: the same state and seed always give the same result.
    /// </summary>
    public interface IGenerationStage
    {
        StageId Id { get; }

        /// <summary>
        /// Generates (or regenerates) this stage's output into <see cref="GenerationContext.State"/>.
        /// The stage replaces its own previous output. It is responsible for keeping per-item
        /// data that must survive regeneration, such as re-roll counters, locks and overrides.
        /// </summary>
        void Generate(GenerationContext context);

        /// <summary>Removes this stage's output and any per-item data from the state.</summary>
        void Clear(TownGenerationState state);

        /// <summary>
        /// Called when an earlier stage has been regenerated, so this stage's inputs changed.
        /// Use it to drop designer edits that can no longer be matched (for example lot overrides
        /// after a road re-roll). Not called when replaying a saved state.
        /// </summary>
        void OnUpstreamRegenerated(TownGenerationState state)
        {
        }

        /// <summary>
        /// True if this stage holds designer edits that <see cref="OnUpstreamRegenerated"/> would discard.
        /// Editors use this to warn before regenerating an earlier stage.
        /// </summary>
        bool HasDesignerEdits(TownGenerationState state)
        {
            return false;
        }
    }
}
