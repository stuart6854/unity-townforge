using System.Collections.Generic;
using Clipper2Lib;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// v1 block builder: each cell between grid roads (and the town edge), shrunk by half a road
    /// width on its road sides and clipped to the town area. Blocks can be concave, can have
    /// holes, and one cell can give several blocks. Needs the grid from <see cref="GridRoadStage"/>.
    /// </summary>
    public sealed class GridBlockBuilder : IBlockBuilder
    {
        private const int MaxPiecesPerCell = 8;
        private const float EdgeTolerance = 0.02f;
        private const double MinBlockArea = 4.0;

        public void Build(GenerationContext context)
        {
            var state = context.State;
            var grid = state.roadGrid;
            state.blocks.Clear();

            if (grid.uLines.Count + grid.vLines.Count == 0)
            {
                return;
            }

            var areaPaths = ClipperUtil.AreaPaths(state);
            if (areaPaths.Count == 0)
            {
                Debug.LogWarning("TownForge: the town area is empty.");
                return;
            }

            var us = grid.GetBlockEdgesU();
            var vs = grid.GetBlockEdgesV();
            float halfRoad = grid.roadWidth * 0.5f;
            int cellsPerColumn = vs.Count - 1;
            var corners = new List<float2>(4);

            for (int i = 0; i + 1 < us.Count; i++)
            {
                for (int j = 0; j + 1 < vs.Count; j++)
                {
                    var cell = new Cell
                    {
                        roadU0 = i > 0,
                        roadU1 = i + 1 < us.Count - 1,
                        roadV0 = j > 0,
                        roadV1 = j + 1 < vs.Count - 1,
                    };
                    cell.u0 = us[i] + (cell.roadU0 ? halfRoad : 0f);
                    cell.u1 = us[i + 1] - (cell.roadU1 ? halfRoad : 0f);
                    cell.v0 = vs[j] + (cell.roadV0 ? halfRoad : 0f);
                    cell.v1 = vs[j + 1] - (cell.roadV1 ? halfRoad : 0f);
                    if (cell.u1 - cell.u0 < 0.1f || cell.v1 - cell.v0 < 0.1f)
                    {
                        continue;
                    }

                    corners.Clear();
                    corners.Add(grid.ToPlane(cell.u0, cell.v0));
                    corners.Add(grid.ToPlane(cell.u1, cell.v0));
                    corners.Add(grid.ToPlane(cell.u1, cell.v1));
                    corners.Add(grid.ToPlane(cell.u0, cell.v1));

                    var pieces = ClipperUtil.Intersect(new PathsD { ClipperUtil.ToPath(corners) }, areaPaths);
                    int cellIndex = i * cellsPerColumn + j;
                    for (int p = 0; p < pieces.Count && p < MaxPiecesPerCell; p++)
                    {
                        if (pieces[p].area < MinBlockArea)
                        {
                            continue;
                        }

                        int id = cellIndex * MaxPiecesPerCell + p + 1;
                        var block = CreateBlock(id, pieces[p], cell, grid, context.Heights);
                        block.pavementWidth = math.max(0f, state.roadSettings.pavementWidth);
                        state.blocks.Add(block);
                    }
                }
            }

            ApplyOverrides(state);
        }

        private static Block CreateBlock(int id, PolygonShape shape, Cell cell, RoadGrid grid, IHeightProvider heights)
        {
            var block = new Block { id = id, kind = BlockKind.Normal };
            block.outline = ToPoints3D(shape.outer, heights);
            foreach (var hole in shape.holes)
            {
                block.holes.Add(new PolygonRing { points = ToPoints3D(hole, heights) });
            }

            // An edge faces a road when it lies on one of the cell's road sides.
            for (int k = 0; k < shape.outer.Count; k++)
            {
                float2 a = grid.ToGrid(shape.outer[k]);
                float2 b = grid.ToGrid(shape.outer[(k + 1) % shape.outer.Count]);
                bool facesRoad =
                    (cell.roadU0 && Near(a.x, cell.u0) && Near(b.x, cell.u0)) ||
                    (cell.roadU1 && Near(a.x, cell.u1) && Near(b.x, cell.u1)) ||
                    (cell.roadV0 && Near(a.y, cell.v0) && Near(b.y, cell.v0)) ||
                    (cell.roadV1 && Near(a.y, cell.v1) && Near(b.y, cell.v1));
                block.roadEdges.Add(facesRoad);
            }

            return block;
        }

        private static bool Near(float a, float b)
        {
            return math.abs(a - b) <= EdgeTolerance;
        }

        private static List<float3> ToPoints3D(List<float2> points, IHeightProvider heights)
        {
            var result = new List<float3>(points.Count);
            foreach (var point in points)
            {
                var position = new float3(point.x, 0f, point.y);
                position.y = heights.SampleHeight(position);
                result.Add(position);
            }

            return result;
        }

        private static void ApplyOverrides(TownGenerationState state)
        {
            int removed = state.blockOverrides.RemoveAll(edit => FindMatchingBlock(state, edit) < 0);
            if (removed > 0)
            {
                Debug.LogWarning($"TownForge: {removed} block edit(s) no longer match a block and were removed.");
            }

            foreach (var edit in state.blockOverrides)
            {
                int index = FindMatchingBlock(state, edit);
                if (index >= 0)
                {
                    state.blocks[index].kind = edit.kind;
                }
            }
        }

        /// <summary>Index of the block an edit belongs to: same ID and centre still in place. -1 if none.</summary>
        public static int FindMatchingBlock(TownGenerationState state, BlockOverride edit)
        {
            int index = state.blocks.FindIndex(block => block.id == edit.blockId);
            if (index < 0)
            {
                return -1;
            }

            return math.distance(state.blocks[index].Centroid, edit.centroid) <= BlockOverride.MatchTolerance ? index : -1;
        }

        private struct Cell
        {
            public float u0, u1, v0, v1;
            public bool roadU0, roadU1, roadV0, roadV1;
        }
    }
}
