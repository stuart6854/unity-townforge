using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Lot stage: splits each Normal block into lots with the lot strategy of the district under
    /// the block's centre (detached plots by default). Lots get that district's tags, plus
    /// "corner" where they touch two crossing roads. Designer overrides are re-applied afterwards.
    /// </summary>
    public sealed class BlockLotStage : IGenerationStage
    {
        /// <summary>Tag added to lots that touch two roads that cross.</summary>
        public const string CornerTag = LotSplitContext.CornerTag;

        public StageId Id => StageId.Lots;

        public void Generate(GenerationContext context)
        {
            var state = context.State;
            state.lots.Clear();
            if (state.defaultProfile == null)
            {
                Debug.LogWarning("TownForge: no default district profile; blocks outside every district use built-in lot settings and get no buildings.");
            }

            foreach (var block in state.blocks)
            {
                if (block.kind != BlockKind.Normal || block.outline.Count < 3)
                {
                    continue;
                }

                if (block.id > int.MaxValue / LotSplitContext.MaxLotsPerBlock - 1)
                {
                    Debug.LogWarning($"TownForge: block {block.id} has too large an ID for lot IDs; skipped.");
                    continue;
                }

                int district = DistrictUtil.Find(state.districts, block.Centroid);
                var profile = state.GetProfile(district);
                var strategy = profile != null && profile.lotStrategy != null ? profile.lotStrategy : new FrontageLotStrategy();
                strategy.Split(new LotSplitContext(context, block, district, profile));
            }

            ApplyOverrides(state);
        }

        public void Clear(TownGenerationState state)
        {
            state.lots.Clear();
            state.lotOverrides.Clear();
        }

        public void OnUpstreamRegenerated(TownGenerationState state)
        {
            // New blocks mean new lots, so edits keyed by the old lots no longer apply.
            state.lotOverrides.Clear();
        }

        public bool HasDesignerEdits(TownGenerationState state)
        {
            return state.lotOverrides.Count > 0;
        }

        private static void ApplyOverrides(TownGenerationState state)
        {
            int removed = state.lotOverrides.RemoveAll(edit => FindMatchingLot(state, edit) < 0);
            if (removed > 0)
            {
                Debug.LogWarning($"TownForge: {removed} lot edit(s) no longer match a lot and were removed.");
            }

            foreach (var edit in state.lotOverrides)
            {
                int index = FindMatchingLot(state, edit);
                if (index < 0)
                {
                    continue;
                }

                switch (edit.kind)
                {
                    case LotOverrideKind.Delete:
                        state.lots.RemoveAt(index);
                        break;
                    case LotOverrideKind.ReplaceOutline:
                        if (edit.outline.Count >= 3)
                        {
                            var lot = state.lots[index];
                            lot.outline = new List<float3>(edit.outline);
                            LotClassifier.Classify(lot, state.blocks.Find(block => block.id == lot.blockId));
                        }
                        break;
                }
            }
        }

        /// <summary>Index of the lot the edit belongs to: same ID and centre still in place. -1 if none.</summary>
        private static int FindMatchingLot(TownGenerationState state, LotOverride edit)
        {
            int index = state.lots.FindIndex(lot => lot.id == edit.lotId);
            if (index < 0)
            {
                return -1;
            }

            return math.distance(state.lots[index].Centroid, edit.centroid) <= LotOverride.MatchTolerance ? index : -1;
        }
    }
}
