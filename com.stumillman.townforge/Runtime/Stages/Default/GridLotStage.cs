using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// v1 lot stage: splits each grid block into rectangular lots facing the roads.
    /// Needs the grid recorded by <see cref="GridRoadStage"/>. Lots that aren't fully inside
    /// the town area are dropped. Designer overrides are re-applied by lot ID afterwards.
    /// </summary>
    public sealed class GridLotStage : IGenerationStage
    {
        private const int MaxLotsPerRow = 1024;

        public StageId Id => StageId.Lots;

        /// <summary>Lot ID from its place in the grid: block, row (0 or 1), index along the row.</summary>
        public static int MakeLotId(int blockIndex, int row, int indexInRow)
        {
            return (blockIndex * 2 + row) * MaxLotsPerRow + indexInRow + 1;
        }

        public void Generate(GenerationContext context)
        {
            var state = context.State;
            var grid = state.roadGrid;
            var settings = state.lotSettings;
            state.lots.Clear();

            var area = TownArea.FromState(state);
            if (!area.IsValid || grid.uLines.Count + grid.vLines.Count == 0)
            {
                return;
            }

            // Block edges: the town extents (no road) plus every road line.
            var us = WithExtents(grid.uLines, grid.min.x, grid.max.x);
            var vs = WithExtents(grid.vLines, grid.min.y, grid.max.y);
            float halfRoad = grid.roadWidth * 0.5f;
            // [Min] only applies in the Inspector; clamp here so code-set values can't stall the loops.
            float minFrontage = math.max(1f, settings.minFrontage);
            float maxFrontage = math.max(minFrontage, settings.maxFrontage);
            float minDepth = math.max(1f, settings.minDepth);

            var corners = new List<float2>(4);
            int blocksPerColumn = vs.Count - 1;

            for (int i = 0; i + 1 < us.Count; i++)
            {
                for (int j = 0; j + 1 < vs.Count; j++)
                {
                    int blockIndex = i * blocksPerColumn + j;
                    int blockId = blockIndex + 1;
                    bool roadU0 = i > 0;
                    bool roadU1 = i + 1 < us.Count - 1;
                    bool roadV0 = j > 0;
                    bool roadV1 = j + 1 < vs.Count - 1;

                    float u0 = us[i] + (roadU0 ? halfRoad : 0f);
                    float u1 = us[i + 1] - (roadU1 ? halfRoad : 0f);
                    float v0 = vs[j] + (roadV0 ? halfRoad : 0f);
                    float v1 = vs[j + 1] - (roadV1 ? halfRoad : 0f);
                    if (u1 - u0 < minDepth || v1 - v0 < minDepth)
                    {
                        continue;
                    }

                    // Lots line up along one axis and face the roads on the other.
                    bool canAlongU = roadV0 || roadV1;
                    bool canAlongV = roadU0 || roadU1;
                    if (!canAlongU && !canAlongV)
                    {
                        continue;
                    }

                    bool preferAlongU = u1 - u0 >= v1 - v0;
                    bool alongU = preferAlongU ? canAlongU : !canAlongV;

                    float long0 = alongU ? u0 : v0;
                    float long1 = alongU ? u1 : v1;
                    float short0 = alongU ? v0 : u0;
                    float short1 = alongU ? v1 : u1;
                    bool roadShort0 = alongU ? roadV0 : roadU0;
                    bool roadShort1 = alongU ? roadV1 : roadU1;
                    float2 shortAxis = alongU ? grid.AxisV : grid.AxisU;

                    var rng = context.CreateRng(blockId);
                    float depth = short1 - short0;
                    bool twoRows = roadShort0 && roadShort1 && depth >= 2f * minDepth;
                    int rowCount = twoRows ? 2 : 1;
                    float rowDepth = depth / rowCount;

                    for (int row = 0; row < rowCount; row++)
                    {
                        float rowStart = short0 + row * rowDepth;
                        // Use the exact block edge for the last row, so it lands on the boundary precisely.
                        float rowEnd = row == rowCount - 1 ? short1 : rowStart + rowDepth;
                        // Row 0 faces the short0 road; row 1 (or a lone row without that road) faces short1.
                        float frontSign = twoRows ? (row == 0 ? -1f : 1f) : (roadShort0 ? -1f : 1f);
                        float2 front = shortAxis * frontSign;

                        float position = long0;
                        int indexInRow = 0;
                        while (long1 - position >= minFrontage && indexInRow < MaxLotsPerRow)
                        {
                            float width = rng.NextFloat(minFrontage, maxFrontage);
                            if (long1 - (position + width) < minFrontage)
                            {
                                width = long1 - position; // absorb the remainder
                            }

                            corners.Clear();
                            if (alongU)
                            {
                                corners.Add(grid.ToPlane(position, rowStart));
                                corners.Add(grid.ToPlane(position + width, rowStart));
                                corners.Add(grid.ToPlane(position + width, rowEnd));
                                corners.Add(grid.ToPlane(position, rowEnd));
                            }
                            else
                            {
                                corners.Add(grid.ToPlane(rowStart, position));
                                corners.Add(grid.ToPlane(rowEnd, position));
                                corners.Add(grid.ToPlane(rowEnd, position + width));
                                corners.Add(grid.ToPlane(rowStart, position + width));
                            }

                            // IDs come from the lot's place in the grid, so dropped lots don't shift others.
                            int id = MakeLotId(blockIndex, row, indexInRow++);
                            if (area.ContainsPolygon(corners))
                            {
                                state.lots.Add(CreateLot(id, blockId, corners, front, width, rowDepth, context.Heights));
                            }

                            position += width;
                        }
                    }
                }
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
            // New roads mean new lots, so edits keyed by the old lot IDs no longer apply.
            state.lotOverrides.Clear();
        }

        public bool HasDesignerEdits(TownGenerationState state)
        {
            return state.lotOverrides.Count > 0;
        }

        private static Lot CreateLot(int id, int blockId, List<float2> corners, float2 front, float width, float depth, IHeightProvider heights)
        {
            var lot = new Lot
            {
                id = id,
                blockId = blockId,
                frontDirection = new float3(front.x, 0f, front.y),
                frontageWidth = width,
                depth = depth,
            };

            foreach (var corner in corners)
            {
                var point = new float3(corner.x, 0f, corner.y);
                point.y = heights.SampleHeight(point);
                lot.outline.Add(point);
            }

            return lot;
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
                            state.lots[index].outline = new List<float3>(edit.outline);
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

            float distance = math.distance(state.lots[index].Centroid, edit.centroid);
            return distance <= LotOverride.MatchTolerance ? index : -1;
        }

        private static List<float> WithExtents(List<float> lines, float min, float max)
        {
            var result = new List<float>(lines.Count + 2) { min };
            result.AddRange(lines);
            result.Add(max);
            return result;
        }
    }
}
