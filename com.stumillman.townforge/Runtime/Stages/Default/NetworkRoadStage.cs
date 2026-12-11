using System.Collections.Generic;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// v2 road stage: collects road paths from its sources (the grid for now; hand-drawn roads and
    /// other generators later), resolves them into the street graph, then builds the blocks.
    /// Block kind edits belong to this stage: they're kept while they still match a block.
    /// </summary>
    public sealed class NetworkRoadStage : IGenerationStage
    {
        private readonly IBlockBuilder _blockBuilder;
        private readonly List<IRoadSource> _sources;

        public NetworkRoadStage(IBlockBuilder blockBuilder = null, IEnumerable<IRoadSource> sources = null)
        {
            _blockBuilder = blockBuilder ?? new NetworkBlockBuilder();
            _sources = sources != null ? new List<IRoadSource>(sources) : new List<IRoadSource> { new GridRoadSource() };
        }

        public StageId Id => StageId.Roads;

        public void Generate(GenerationContext context)
        {
            var state = context.State;
            ClearOutputs(state);

            var area = TownArea.FromState(state);
            if (!area.IsValid)
            {
                Debug.LogWarning("TownForge: the town bounds need at least 3 points.");
                return;
            }

            var paths = new List<RoadPath>();
            foreach (var source in _sources)
            {
                source.Collect(context, paths);
            }

            RoadResolver.Resolve(paths, area, state.roadSettings, context.Heights, state.streets);
            _blockBuilder.Build(context);
        }

        public void Clear(TownGenerationState state)
        {
            ClearOutputs(state);
            state.blockOverrides.Clear();
        }

        public bool HasDesignerEdits(TownGenerationState state)
        {
            return state.blockOverrides.Count > 0;
        }

        private static void ClearOutputs(TownGenerationState state)
        {
            state.streets.Clear();
            state.roadGrid.Clear();
            state.blocks.Clear();
        }
    }
}
