using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// v1 building stage: one weighted-random piece per lot, picked from the pieces that fit.
    /// Each lot keeps its re-roll counter and lock across regeneration.
    /// Piece convention: the prefab's front faces local +Z; footprintCells.x is the width
    /// along the street and footprintCells.y the depth.
    /// </summary>
    public sealed class SimpleBuildingStage : IGenerationStage
    {
        public StageId Id => StageId.Buildings;

        public void Generate(GenerationContext context)
        {
            var state = context.State;
            var existing = new Dictionary<int, BuildingRecord>();
            foreach (var record in state.buildings)
            {
                if (record != null)
                {
                    existing[record.lotId] = record;
                }
            }

            var candidates = GetCandidates(state);
            if (candidates.Count == 0)
            {
                Debug.LogWarning("TownForge: no building pieces found. Assign a Piece Set with pieces tagged '" + state.buildingSettings.requiredTag + "'.");
            }

            var records = new List<BuildingRecord>(state.lots.Count);
            foreach (var lot in state.lots)
            {
                if (!existing.TryGetValue(lot.id, out var record))
                {
                    record = new BuildingRecord { lotId = lot.id };
                }

                if (!record.locked || record.pieces.Count == 0)
                {
                    Build(state, context.Seed, lot, record, candidates);
                }

                records.Add(record);
            }

            state.buildings.Clear();
            state.buildings.AddRange(records);
        }

        public void Clear(TownGenerationState state)
        {
            state.buildings.Clear();
        }

        public void OnUpstreamRegenerated(TownGenerationState state)
        {
            // The lots changed, so per-lot re-rolls and locks no longer match.
            state.buildings.Clear();
        }

        public bool HasDesignerEdits(TownGenerationState state)
        {
            foreach (var record in state.buildings)
            {
                if (record.locked || record.rerollCount > 0)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Re-rolls the building on one lot only. Returns false if the lot has no record or is locked.</summary>
        public bool RerollLot(TownGenerationState state, int lotId)
        {
            var lot = state.lots.Find(l => l.id == lotId);
            var record = state.buildings.Find(b => b.lotId == lotId);
            if (lot == null || record == null || record.locked)
            {
                return false;
            }

            record.rerollCount++;
            Build(state, state.GetStage(StageId.Buildings).seed, lot, record, GetCandidates(state));
            return true;
        }

        private static List<PieceDefinition> GetCandidates(TownGenerationState state)
        {
            var result = new List<PieceDefinition>();
            if (state.pieceSet == null)
            {
                return result;
            }

            string tag = state.buildingSettings.requiredTag;
            foreach (var piece in state.pieceSet.pieces)
            {
                if (piece == null || piece.weight <= 0f || piece.variants.Count == 0)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(tag) && !piece.tags.Contains(tag))
                {
                    continue;
                }

                result.Add(piece);
            }

            return result;
        }

        private static void Build(TownGenerationState state, uint stageSeed, Lot lot, BuildingRecord record, List<PieceDefinition> candidates)
        {
            record.pieces.Clear();
            float cellSize = state.pieceSet != null ? state.pieceSet.cellSize : 1f;

            var fitting = new List<PieceDefinition>();
            float totalWeight = 0f;
            foreach (var piece in candidates)
            {
                if (piece.footprintCells.x * cellSize <= lot.frontageWidth + 0.01f &&
                    piece.footprintCells.y * cellSize <= lot.depth + 0.01f)
                {
                    fitting.Add(piece);
                    totalWeight += piece.weight;
                }
            }

            if (fitting.Count == 0 || totalWeight <= 0f)
            {
                return;
            }

            var rng = SeedUtil.CreateRng(record.GetSeed(stageSeed));
            float pick = rng.NextFloat(0f, totalWeight);
            var chosen = fitting[fitting.Count - 1];
            foreach (var piece in fitting)
            {
                pick -= piece.weight;
                if (pick < 0f)
                {
                    chosen = piece;
                    break;
                }
            }

            int variant = rng.NextInt(0, chosen.variants.Count);

            float3 centre = float3.zero;
            foreach (var point in lot.outline)
            {
                centre += point;
            }

            centre /= math.max(1, lot.outline.Count);

            // Push the building towards the street, leaving the setback.
            float pieceDepth = chosen.footprintCells.y * cellSize;
            float offset = math.max(0f, lot.depth * 0.5f - pieceDepth * 0.5f - state.buildingSettings.frontSetback);
            float3 front = math.normalizesafe(lot.frontDirection, new float3(0f, 0f, 1f));

            record.pieces.Add(new PiecePlacement
            {
                piece = chosen,
                variantIndex = variant,
                position = centre + front * offset,
                rotation = quaternion.LookRotationSafe(front, math.up()),
            });
        }
    }
}
