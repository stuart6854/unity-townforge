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
        /// <summary>How far outside an outline edge to test for road surface.</summary>
        private const float ProbeOffset = 0.05f;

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

            var area = TownArea.FromState(state);
            var geometry = RoadGeometry.Build(state.streets, area, state.roadSettings.cornerRadius);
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

                var block = CreateBlock(shape, lookup, geometry.Carriageway, area, pavement, context.Heights, out int lowestHalfEdge);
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

        private static Block CreateBlock(PolygonShape shape, EdgeLookup lookup, PathsD carriageway, TownArea area, float defaultPavement,
            IHeightProvider heights, out int lowestHalfEdge)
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
                float2 a = outline[k];
                float2 b = outline[(k + 1) % count];
                matches[k] = lookup.Find(a, b, MatchTolerance, ParallelDot);
                var edge = matches[k].edge;
                // Rounded junction corners face road surface without running along one road.
                matches[k].road = edge != null || FacesCarriageway(a, b, carriageway, area);
                block.roadEdges.Add(matches[k].road);
                block.edgeStreetIds.Add(edge != null ? edge.id : -1);
                block.edgePavements.Add(edge != null ? math.max(0f, edge.pavementWidth) : 0f);
                if (edge != null)
                {
                    int halfEdge = RoadIds.HalfEdge(edge.id, matches[k].left);
                    lowestHalfEdge = lowestHalfEdge < 0 ? halfEdge : math.min(lowestHalfEdge, halfEdge);
                }
            }

            // A corner takes the wider pavement of the roads either side of it.
            float widest = 0f;
            for (int k = 0; k < count; k++)
            {
                if (matches[k].road && matches[k].edge == null)
                {
                    var before = Neighbour(matches, k, -1);
                    var after = Neighbour(matches, k, 1);
                    float width = math.max(before.edge?.pavementWidth ?? 0f, after.edge?.pavementWidth ?? 0f);
                    block.edgePavements[k] = before.edge == null && after.edge == null ? defaultPavement : math.max(0f, width);
                }

                widest = math.max(widest, block.edgePavements[k]);
            }

            block.pavementWidth = block.roadEdges.Contains(true) ? widest : defaultPavement;
            AddFrontages(block, matches, lookup);
            return block;
        }

        /// <summary>True when the outside of outline edge AB (counter-clockwise outline) is road surface inside the town.</summary>
        private static bool FacesCarriageway(float2 a, float2 b, PathsD carriageway, TownArea area)
        {
            float2 along = math.normalizesafe(b - a);
            if (math.lengthsq(along) < 0.5f)
            {
                return false;
            }

            float2 probe = (a + b) * 0.5f + new float2(along.y, -along.x) * ProbeOffset;
            return area.Contains(probe) && ClipperUtil.Contains(carriageway, probe);
        }

        /// <summary>The nearest road-matched outline edge in a direction, crossing only corner edges.</summary>
        private static Match Neighbour(Match[] matches, int from, int step)
        {
            int count = matches.Length;
            for (int i = 1; i < count; i++)
            {
                var match = matches[((from + step * i) % count + count) % count];
                if (!match.road)
                {
                    break;
                }

                if (match.edge != null)
                {
                    return match;
                }
            }

            return default;
        }

        /// <summary>
        /// Groups outline edges along the same path and side into frontages. A run carries on over
        /// a rounded corner on the inside of a bend in the same road; corners between different
        /// roads end it, and give the junction node at each end.
        /// </summary>
        private static void AddFrontages(Block block, Match[] matches, EdgeLookup lookup)
        {
            int count = matches.Length;
            int start = -1;
            for (int k = 0; k < count; k++)
            {
                if (matches[k].edge != null && !SameRun(Neighbour(matches, k, -1), matches[k]))
                {
                    start = k;
                    break;
                }
            }

            if (start < 0)
            {
                int first = System.Array.FindIndex(matches, m => m.edge != null);
                if (first >= 0)
                {
                    // One path all the way round (a loop road): a single frontage.
                    block.frontages.Add(NewFrontage(matches, first, count, -1, -1));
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

                // Extend over matched edges of the same run and over corner edges leading back to it.
                int length = 1;
                int lastMatched = 0;
                while (step + length < count)
                {
                    var next = matches[(k + length) % count];
                    if (next.edge != null)
                    {
                        if (!SameRun(matches[k], next))
                        {
                            break;
                        }

                        lastMatched = length;
                    }
                    else if (!next.road || !SameRun(matches[k], Neighbour(matches, (k + length) % count, 1)))
                    {
                        break;
                    }

                    length++;
                }

                length = lastMatched + 1;
                int last = (k + length - 1) % count;
                int cornerBefore = lookup.MeetingNode(matches[k].edge, Neighbour(matches, k, -1).edge, block.outline[k].xz);
                int cornerAfter = lookup.MeetingNode(matches[last].edge, Neighbour(matches, last, 1).edge, block.outline[(last + 1) % count].xz);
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
                pavementWidth = math.max(0f, first.edge.pavementWidth),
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
            /// <summary>Faces road surface (along a road or round a junction corner).</summary>
            public bool road;
            /// <summary>True when the outline edge lies left of the street edge's direction.</summary>
            public bool left;
        }

        /// <summary>Street edge centrelines with their bounds, for matching outline edges to roads.</summary>
        private sealed class EdgeLookup
        {
            private readonly List<StreetEdge> _edges = new();
            private readonly List<List<float2>> _lines = new();
            private readonly List<float4> _bounds = new();

            /// <summary>
            /// The junction where the roads of two edges meet near <paramref name="near"/>: the node the
            /// edges share, or else the nearest node shared by any edges of the two roads (the kerb can
            /// run past a node where a third road crosses on the far side). -1 if there is none close by.
            /// </summary>
            public int MeetingNode(StreetEdge a, StreetEdge b, float2 near)
            {
                int direct = SharedNode(a, b);
                if (direct >= 0 || a == null || b == null || a.pathId == b.pathId)
                {
                    return direct;
                }

                float reach = 4f * math.max(a.width, b.width) + 10f;
                int best = -1;
                float bestDistance = reach;
                foreach (var e in _edges)
                {
                    if (e.pathId != a.pathId || e.points.Count < 2)
                    {
                        continue;
                    }

                    foreach (var f in _edges)
                    {
                        if (f.pathId != b.pathId)
                        {
                            continue;
                        }

                        int node = SharedNode(e, f);
                        if (node < 0)
                        {
                            continue;
                        }

                        float2 at = node == e.fromNode ? e.points[0].xz : e.points[^1].xz;
                        float distance = math.distance(at, near);
                        if (distance < bestDistance || (distance == bestDistance && node < best))
                        {
                            bestDistance = distance;
                            best = node;
                        }
                    }
                }

                return best;
            }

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
