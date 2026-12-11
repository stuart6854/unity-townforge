using System.Collections.Generic;
using Clipper2Lib;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// v2 block builder for any street graph: blocks are the town area minus the carriageway
    /// (<see cref="RoadGeometry"/>). Which road each outline edge faces is then recovered by
    /// distance to the centrelines, giving <see cref="Block.roadEdges"/>, the frontages and the
    /// block ids (<see cref="RoadIds.BlockId"/>).
    /// </summary>
    public sealed class NetworkBlockBuilder : IBlockBuilder
    {
        private const double MinBlockArea = 4.0;
        /// <summary>How far an outline edge may be from half a road width off the centreline.</summary>
        private const float MatchTolerance = 0.05f;
        private const float ParallelDot = 0.98f;

        public void Build(GenerationContext context)
        {
            var state = context.State;
            state.blocks.Clear();
            if (state.streets.edges.Count == 0)
            {
                return;
            }

            var areaPaths = ClipperUtil.AreaPaths(state);
            if (areaPaths.Count == 0)
            {
                Debug.LogWarning("TownForge: the town area is empty.");
                return;
            }

            var geometry = RoadGeometry.Build(state.streets, TownArea.FromState(state));
            var shapes = ClipperUtil.DifferenceShapes(areaPaths, geometry.Carriageway);
            var lookup = new EdgeLookup(state.streets, geometry);
            float pavement = math.max(0f, state.roadSettings.pavementWidth);

            var groups = new SortedDictionary<int, List<Block>>();
            foreach (var shape in shapes)
            {
                if (shape.area < MinBlockArea)
                {
                    continue;
                }

                var block = CreateBlock(shape, lookup, context.Heights, out int lowestHalfEdge);
                block.pavementWidth = pavement;
                if (!groups.TryGetValue(lowestHalfEdge, out var group))
                {
                    group = new List<Block>();
                    groups.Add(lowestHalfEdge, group);
                }

                group.Add(block);
            }

            foreach (var pair in groups)
            {
                var group = pair.Value;
                group.Sort((a, b) => CompareCentroids(a.Centroid, b.Centroid));
                for (int p = 0; p < group.Count; p++)
                {
                    if (p >= RoadIds.MaxBlocksPerHalfEdge)
                    {
                        Debug.LogWarning($"TownForge: more than {RoadIds.MaxBlocksPerHalfEdge} blocks share one road side; the rest were skipped.");
                        break;
                    }

                    // Blocks with no road at all (key -1) get ids 0-7, below every road-based id.
                    group[p].id = pair.Key < 0 ? p : RoadIds.BlockId(pair.Key, p);
                    state.blocks.Add(group[p]);
                }
            }

            state.blocks.Sort((a, b) => a.id.CompareTo(b.id));
            ApplyOverrides(state);
        }

        /// <summary>
        /// Re-applies block kind edits that still match a block. After a v5 state is migrated the
        /// first build matches edits by position alone, because v2 block ids differ from v1.
        /// </summary>
        public static void ApplyOverrides(TownGenerationState state)
        {
            if (state.LegacyBlockIds)
            {
                foreach (var edit in state.blockOverrides)
                {
                    int nearest = -1;
                    float best = BlockOverride.MatchTolerance;
                    for (int i = 0; i < state.blocks.Count; i++)
                    {
                        float distance = math.distance(state.blocks[i].Centroid, edit.centroid);
                        if (distance <= best)
                        {
                            best = distance;
                            nearest = i;
                        }
                    }

                    if (nearest >= 0)
                    {
                        edit.blockId = state.blocks[nearest].id;
                    }
                }

                state.LegacyBlockIds = false;
            }

            int removed = state.blockOverrides.RemoveAll(edit => GridBlockBuilder.FindMatchingBlock(state, edit) < 0);
            if (removed > 0)
            {
                Debug.LogWarning($"TownForge: {removed} block edit(s) no longer match a block and were removed.");
            }

            foreach (var edit in state.blockOverrides)
            {
                int index = GridBlockBuilder.FindMatchingBlock(state, edit);
                if (index >= 0)
                {
                    state.blocks[index].kind = edit.kind;
                }
            }
        }

        private static Block CreateBlock(PolygonShape shape, EdgeLookup lookup, IHeightProvider heights, out int lowestHalfEdge)
        {
            var block = new Block { kind = BlockKind.Normal, outline = ToPoints3D(shape.outer, heights) };
            foreach (var hole in shape.holes)
            {
                block.holes.Add(new PolygonRing { points = ToPoints3D(hole, heights) });
            }

            var outline = shape.outer;
            int count = outline.Count;
            var matches = new Match[count];
            lowestHalfEdge = -1;
            for (int k = 0; k < count; k++)
            {
                matches[k] = lookup.Find(outline[k], outline[(k + 1) % count], MatchTolerance, ParallelDot);
                block.roadEdges.Add(matches[k].edge != null);
                if (matches[k].edge != null)
                {
                    int halfEdge = RoadIds.HalfEdge(matches[k].edge.id, matches[k].left);
                    lowestHalfEdge = lowestHalfEdge < 0 ? halfEdge : math.min(lowestHalfEdge, halfEdge);
                }
            }

            AddFrontages(block, matches);
            return block;
        }

        /// <summary>Groups consecutive outline edges on the same path and side into frontages.</summary>
        private static void AddFrontages(Block block, Match[] matches)
        {
            int count = matches.Length;
            int start = -1;
            for (int k = 0; k < count; k++)
            {
                if (matches[k].edge != null && !SameRun(matches[k], matches[(k - 1 + count) % count]))
                {
                    start = k;
                    break;
                }
            }

            if (start < 0)
            {
                if (count > 0 && matches[0].edge != null)
                {
                    // One path all the way round (a loop road): a single frontage.
                    block.frontages.Add(NewFrontage(matches, 0, count, -1, -1));
                }

                return;
            }

            for (int step = 0; step < count;)
            {
                int k = (start + step) % count;
                if (matches[k].edge == null)
                {
                    step++;
                    continue;
                }

                int length = 1;
                while (step + length < count && SameRun(matches[k], matches[(k + length) % count]))
                {
                    length++;
                }

                var before = matches[(k - 1 + count) % count];
                var after = matches[(k + length) % count];
                var last = matches[(k + length - 1) % count];
                int cornerBefore = SharedNode(matches[k].edge, before.edge);
                int cornerAfter = SharedNode(last.edge, after.edge);
                block.frontages.Add(NewFrontage(matches, k, length, cornerBefore, cornerAfter));
                step += length;
            }
        }

        private static BlockFrontage NewFrontage(Match[] matches, int start, int length, int cornerBefore, int cornerAfter)
        {
            var first = matches[start];
            return new BlockFrontage
            {
                pathId = first.edge.pathId,
                firstEdgeId = first.edge.id,
                side = first.left ? 1 : -1,
                startIndex = start,
                count = length,
                cornerNodeBefore = cornerBefore,
                cornerNodeAfter = cornerAfter,
            };
        }

        private static bool SameRun(Match a, Match b)
        {
            return a.edge != null && b.edge != null && a.edge.pathId == b.edge.pathId && a.left == b.left;
        }

        /// <summary>The node two edges of different paths meet at, or -1.</summary>
        private static int SharedNode(StreetEdge a, StreetEdge b)
        {
            if (a == null || b == null || a.pathId == b.pathId)
            {
                return -1;
            }

            if (a.fromNode == b.fromNode || a.fromNode == b.toNode)
            {
                return a.fromNode;
            }

            return a.toNode == b.fromNode || a.toNode == b.toNode ? a.toNode : -1;
        }

        private static int CompareCentroids(float2 a, float2 b)
        {
            int x = a.x.CompareTo(b.x);
            return x != 0 ? x : a.y.CompareTo(b.y);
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

        private struct Match
        {
            public StreetEdge edge;
            /// <summary>True when the outline edge lies left of the street edge's direction.</summary>
            public bool left;
        }

        /// <summary>Street edge centrelines with their bounds, for matching outline edges to roads.</summary>
        private sealed class EdgeLookup
        {
            private readonly List<StreetEdge> _edges = new();
            private readonly List<List<float2>> _lines = new();
            private readonly List<float4> _bounds = new();

            public EdgeLookup(StreetGraph graph, RoadGeometry geometry)
            {
                foreach (var edge in graph.edges)
                {
                    // The run-on past the boundary counts: its kerb faces road surface too.
                    if (!geometry.Centrelines.TryGetValue(edge.id, out var line) || line.Count < 2)
                    {
                        continue;
                    }

                    float2 min = line[0];
                    float2 max = line[0];
                    foreach (var point in line)
                    {
                        min = math.min(min, point);
                        max = math.max(max, point);
                    }

                    float pad = edge.width * 0.5f + 1f;
                    _edges.Add(edge);
                    _lines.Add(line);
                    _bounds.Add(new float4(min - pad, max + pad));
                }
            }

            /// <summary>The road an outline edge AB runs along at half its width, if any.</summary>
            public Match Find(float2 a, float2 b, float tolerance, float parallelDot)
            {
                var best = new Match();
                float2 direction = math.normalizesafe(b - a);
                if (math.lengthsq(direction) < 0.5f)
                {
                    return best;
                }

                float2 middle = (a + b) * 0.5f;
                float bestError = tolerance;
                for (int e = 0; e < _edges.Count; e++)
                {
                    float4 bounds = _bounds[e];
                    if (middle.x < bounds.x || middle.y < bounds.y || middle.x > bounds.z || middle.y > bounds.w)
                    {
                        continue;
                    }

                    var line = _lines[e];
                    float half = _edges[e].width * 0.5f;
                    for (int s = 0; s + 1 < line.Count; s++)
                    {
                        float2 p = line[s];
                        float2 segment = line[s + 1] - p;
                        float lengthSq = math.lengthsq(segment);
                        if (lengthSq < 1e-8f)
                        {
                            continue;
                        }

                        float2 along = segment / math.sqrt(lengthSq);
                        if (math.abs(math.dot(along, direction)) < parallelDot)
                        {
                            continue;
                        }

                        float t = math.dot(middle - p, segment) / lengthSq;
                        if (t < 0f || t > 1f)
                        {
                            continue;
                        }

                        float2 offset = middle - (p + segment * t);
                        float error = math.abs(math.length(offset) - half);
                        if (error <= bestError)
                        {
                            bestError = error;
                            best = new Match { edge = _edges[e], left = Polygon2D.Cross(along, offset) > 0f };
                        }
                    }
                }

                return best;
            }
        }
    }
}
