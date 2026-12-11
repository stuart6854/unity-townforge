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
            if (lot.outline.Count < 3)
            {
                return;
            }

            float cellSize = state.pieceSet != null ? state.pieceSet.cellSize : 1f;
            var frame = new LotFrame(lot, state.buildingSettings.frontSetback);

            // Keep only pieces whose footprint fits inside the lot polygon, facing the street.
            var fitting = new List<PieceDefinition>();
            var positions = new List<float2>();
            float totalWeight = 0f;
            foreach (var piece in candidates)
            {
                float2 size = new float2(piece.footprintCells.x, piece.footprintCells.y) * cellSize;
                if (frame.TryPlace(size, out float2 centre))
                {
                    fitting.Add(piece);
                    positions.Add(centre);
                    totalWeight += piece.weight;
                }
            }

            if (fitting.Count == 0 || totalWeight <= 0f)
            {
                return;
            }

            var rng = SeedUtil.CreateRng(record.GetSeed(stageSeed));
            float pick = rng.NextFloat(0f, totalWeight);
            int chosen = fitting.Count - 1;
            for (int i = 0; i < fitting.Count; i++)
            {
                pick -= fitting[i].weight;
                if (pick < 0f)
                {
                    chosen = i;
                    break;
                }
            }

            var chosenPiece = fitting[chosen];
            int variant = rng.NextInt(0, chosenPiece.variants.Count);
            float2 position = positions[chosen];

            record.pieces.Add(new PiecePlacement
            {
                piece = chosenPiece,
                variantIndex = variant,
                position = new float3(position.x, frame.Height, position.y),
                rotation = quaternion.LookRotationSafe(new float3(frame.Front.x, 0f, frame.Front.y), math.up()),
            });
        }

        /// <summary>
        /// A lot seen from its street: <see cref="Front"/> points to the road, <see cref="Side"/> runs along it.
        /// Buildings are placed against the front (minus the setback), centred along the lot.
        /// </summary>
        private readonly struct LotFrame
        {
            private readonly TownArea _area;
            private readonly float _frontLine;
            private readonly float _sideCentre;
            private readonly float _setback;

            public LotFrame(Lot lot, float setback)
            {
                var outline = new List<float2>(lot.outline.Count);
                float height = 0f;
                foreach (var point in lot.outline)
                {
                    outline.Add(point.xz);
                    height += point.y;
                }

                float2 front = math.normalizesafe(lot.frontDirection.xz, new float2(0f, 1f));
                float2 sideAxis = new float2(-front.y, front.x);

                float frontLine = float.MinValue;
                float sideMin = float.MaxValue;
                float sideMax = float.MinValue;
                foreach (var point in outline)
                {
                    frontLine = math.max(frontLine, math.dot(point, front));
                    float side = math.dot(point, sideAxis);
                    sideMin = math.min(sideMin, side);
                    sideMax = math.max(sideMax, side);
                }

                Height = height / lot.outline.Count;
                Front = front;
                Side = sideAxis;
                _area = new TownArea(outline);
                _setback = setback;
                _frontLine = frontLine;
                _sideCentre = (sideMin + sideMax) * 0.5f;
            }

            public float2 Front { get; }
            public float2 Side { get; }
            public float Height { get; }

            /// <summary>Finds the footprint centre (x = width along the street, y = depth); false if it doesn't fit.</summary>
            public bool TryPlace(float2 size, out float2 centre)
            {
                // Against the front first, then step back from the street in case the front is narrow.
                for (int step = 0; step < 4; step++)
                {
                    float frontOffset = _setback + step * size.y * 0.25f;
                    centre = Side * _sideCentre + Front * (_frontLine - frontOffset - size.y * 0.5f);
                    float2 halfWidth = Side * (size.x * 0.5f);
                    float2 halfDepth = Front * (size.y * 0.5f);
                    var corners = new List<float2>
                    {
                        centre - halfWidth - halfDepth,
                        centre + halfWidth - halfDepth,
                        centre + halfWidth + halfDepth,
                        centre - halfWidth + halfDepth,
                    };

                    if (_area.ContainsPolygon(corners))
                    {
                        return true;
                    }
                }

                centre = float2.zero;
                return false;
            }
        }
    }
}
