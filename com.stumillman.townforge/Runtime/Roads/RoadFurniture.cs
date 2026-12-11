using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Places the road kit's prefabs: crossings just outside each junction, street lamps along
    /// the pavements, and props at block corners. Fully determined by the roads and blocks (no RNG).
    /// </summary>
    public static class RoadFurniture
    {
        private const float CrossingLift = 0.01f;
        private const float ParallelDot = 0.7f;

        public static void Build(TownGenerationState state, RoadKit kit, List<PiecePlacement> output)
        {
            if (kit == null)
            {
                return;
            }

            if (kit.crossing.IsSet && kit.crossing.size.x > 0.01f && kit.crossing.size.y > 0.01f)
            {
                AddCrossings(state, kit, output);
            }

            if (kit.lamp.IsSet || kit.cornerProp.IsSet)
            {
                foreach (var block in state.blocks)
                {
                    if (block.outline.Count >= 3 && block.pavementWidth > 0f)
                    {
                        AddBlockProps(block, kit, output);
                    }
                }
            }
        }

        private static void AddCrossings(TownGenerationState state, RoadKit kit, List<PiecePlacement> output)
        {
            var nodes = new Dictionary<int, StreetNode>();
            foreach (var node in state.streets.nodes)
            {
                nodes[node.id] = node;
            }

            // Edges per node, in edge order (deterministic).
            var edgesAt = new Dictionary<int, List<StreetEdge>>();
            foreach (var edge in state.streets.edges)
            {
                AddEdge(edgesAt, edge.fromNode, edge);
                AddEdge(edgesAt, edge.toNode, edge);
            }

            var piece = kit.crossing;
            foreach (var node in state.streets.nodes)
            {
                if (!edgesAt.TryGetValue(node.id, out var edges) || edges.Count < 3)
                {
                    continue; // only real junctions get crossings
                }

                float widest = 0f;
                foreach (var edge in edges)
                {
                    widest = math.max(widest, edge.width);
                }

                foreach (var edge in edges)
                {
                    int otherId = edge.fromNode == node.id ? edge.toNode : edge.fromNode;
                    if (!nodes.TryGetValue(otherId, out var other))
                    {
                        continue;
                    }

                    float2 delta = other.position.xz - node.position.xz;
                    float length = math.length(delta);
                    float distance = widest * 0.5f + kit.crossingGap + piece.size.y * 0.5f;
                    if (length < 1e-3f || distance + piece.size.y * 0.5f > length * 0.5f)
                    {
                        continue; // too short: the crossings from both ends would meet
                    }

                    float2 forward = delta / length;
                    float2 across = new float2(forward.y, -forward.x);
                    int tiles = math.max(1, (int)math.round(edge.width / piece.size.x));
                    float2 centre = node.position.xz + forward * distance;
                    float y = node.position.y + CrossingLift;
                    for (int i = 0; i < tiles; i++)
                    {
                        float offset = (i - (tiles - 1) * 0.5f) * piece.size.x;
                        float2 at = centre + across * offset;
                        output.Add(piece.Place(new float3(at.x, y, at.y), forward));
                    }
                }
            }
        }

        private static void AddEdge(Dictionary<int, List<StreetEdge>> edgesAt, int nodeId, StreetEdge edge)
        {
            if (!edgesAt.TryGetValue(nodeId, out var list))
            {
                list = new List<StreetEdge>();
                edgesAt[nodeId] = list;
            }

            list.Add(edge);
        }

        private static void AddBlockProps(Block block, RoadKit kit, List<PiecePlacement> output)
        {
            var outline = BlockGeometry.Outline2D(block);
            int count = outline.Count;
            float pavement = block.pavementWidth;
            float height = block.outline[0].y + kit.kerbHeight;

            for (int k = 0; k < count; k++)
            {
                if (k >= block.roadEdges.Count || !block.roadEdges[k])
                {
                    continue;
                }

                float2 a = outline[k];
                float2 b = outline[(k + 1) % count];
                float length = math.distance(a, b);
                if (length < 1e-3f)
                {
                    continue;
                }

                float2 along = (b - a) / length;
                float2 inward = new float2(-along.y, along.x);

                if (kit.lamp.IsSet)
                {
                    // Evenly spaced, centred on the edge, clear of the corners.
                    float clearance = pavement + 2f;
                    float usable = length - 2f * clearance;
                    if (usable >= 0f)
                    {
                        float spacing = math.max(1f, kit.lampSpacing);
                        int lamps = (int)math.floor(usable / spacing) + 1;
                        float start = (length - (lamps - 1) * spacing) * 0.5f;
                        float offset = math.min(kit.lampKerbOffset, pavement);
                        for (int i = 0; i < lamps; i++)
                        {
                            float2 at = a + along * (start + i * spacing) + inward * offset;
                            if (Polygon2D.Contains(outline, at))
                            {
                                output.Add(kit.lamp.Place(new float3(at.x, height, at.y), -inward));
                            }
                        }
                    }
                }

                // Corner prop where this road edge meets the previous one.
                int previous = (k - 1 + count) % count;
                if (kit.cornerProp.IsSet && previous < block.roadEdges.Count && block.roadEdges[previous])
                {
                    float2 w = math.normalizesafe(a - outline[previous]);
                    if (math.abs(math.dot(w, along)) <= ParallelDot && Polygon2D.Cross(w, along) > 0f)
                    {
                        float2 inwardPrevious = new float2(-w.y, w.x);
                        float2 bisector = math.normalizesafe(inward + inwardPrevious);
                        float2 at = a + bisector * (kit.cornerInset * math.SQRT2);
                        if (Polygon2D.Contains(outline, at))
                        {
                            output.Add(kit.cornerProp.Place(new float3(at.x, height, at.y), -bisector));
                        }
                    }
                }
            }
        }
    }
}
