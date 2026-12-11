using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Places the road kit's prefabs: crossings just outside each junction, street lamps along
    /// each block frontage, and props at block corners. Everything follows the road centrelines and
    /// kerbs as polylines, so bent roads and rounded corners work. Fully determined by the roads and
    /// blocks (no RNG).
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
                    if (block.outline.Count >= 3)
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

            // How far along each arm its kerbs clear the junction, at both ends of every edge.
            float radius = math.max(0f, state.roadSettings.cornerRadius);
            var trims = new Dictionary<(int node, int edge), float>();
            var arms = new Dictionary<(int node, int edge), PolylineMeasure>();
            foreach (var pair in edgesAt)
            {
                var list = pair.Value;
                foreach (var edge in list)
                {
                    arms[(pair.Key, edge.id)] = Arm(nodes, edge, pair.Key);
                }

                foreach (var edge in list)
                {
                    trims[(pair.Key, edge.id)] = list.Count < 3 ? 0f : Trim(pair.Key, edge, list, arms, radius);
                }
            }

            var piece = kit.crossing;
            foreach (var node in state.streets.nodes)
            {
                if (!edgesAt.TryGetValue(node.id, out var edges) || edges.Count < 3)
                {
                    continue; // only real junctions get crossings
                }

                foreach (var edge in edges)
                {
                    var line = arms[(node.id, edge.id)];
                    int otherNode = edge.fromNode == node.id ? edge.toNode : edge.fromNode;
                    float otherTrim = otherNode == node.id ? 0f : trims.TryGetValue((otherNode, edge.id), out float t) ? t : 0f;
                    float distance = trims[(node.id, edge.id)] + kit.crossingGap + piece.size.y * 0.5f;
                    float far = distance + piece.size.y * 0.5f;
                    // Crossings come from both ends only when the other end is a junction too.
                    bool otherJunction = edgesAt.TryGetValue(otherNode, out var otherEdges) && otherEdges.Count >= 3;
                    if (line.Length < 1e-3f || (otherJunction && far > line.Length * 0.5f) || far > line.Length - otherTrim)
                    {
                        continue; // too short: inside the next junction, or the crossings from both ends would meet
                    }

                    float2 forward = line.DirectionAt(distance);
                    float2 across = new float2(forward.y, -forward.x);
                    int tiles = math.max(1, (int)math.round(edge.width / piece.size.x));
                    float2 centre = line.PointAt(distance);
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

        /// <summary>The edge's centreline running away from <paramref name="nodeId"/>.</summary>
        private static PolylineMeasure Arm(Dictionary<int, StreetNode> nodes, StreetEdge edge, int nodeId)
        {
            var points = edge.points.Count >= 2 ? edge.Points2D() : new List<float2> { EndPosition(nodes, edge.fromNode), EndPosition(nodes, edge.toNode) };
            if (edge.fromNode != nodeId)
            {
                points.Reverse();
            }

            return new PolylineMeasure(points);
        }

        /// <summary>
        /// Distance along an arm from the junction to where both its kerbs have left the junction:
        /// for the neighbouring arm on each side, the point where the two kerbs meet, plus the
        /// length of the rounded corner there.
        /// </summary>
        private static float Trim(int nodeId, StreetEdge edge, List<StreetEdge> edges, Dictionary<(int, int), PolylineMeasure> arms, float radius)
        {
            var arm = arms[(nodeId, edge.id)];
            float2 direction = arm.DirectionAt(0f);
            float angleLeft = float.MaxValue, angleRight = float.MaxValue;
            float halfLeft = 0f, halfRight = 0f;
            foreach (var other in edges)
            {
                if (other == edge)
                {
                    continue;
                }

                float2 otherDirection = arms[(nodeId, other.id)].DirectionAt(0f);
                // Angle from this arm to the other, anticlockwise (0..2π).
                float angle = math.atan2(Polygon2D.Cross(direction, otherDirection), math.dot(direction, otherDirection));
                if (angle < 0f)
                {
                    angle += 2f * math.PI;
                }

                if (angle < angleLeft)
                {
                    angleLeft = angle;
                    halfLeft = other.width * 0.5f;
                }

                float clockwise = 2f * math.PI - angle;
                if (clockwise < angleRight)
                {
                    angleRight = clockwise;
                    halfRight = other.width * 0.5f;
                }
            }

            // The junction's disc (half the widest road) can bulge past a narrower arm's kerbs.
            float half = edge.width * 0.5f;
            float disc = 0f;
            foreach (var other in edges)
            {
                disc = math.max(disc, other.width * 0.5f);
            }

            float clearDisc = math.sqrt(math.max(0f, disc * disc - half * half));
            return math.max(clearDisc, math.max(KerbsMeet(half, halfLeft, angleLeft, radius), KerbsMeet(half, halfRight, angleRight, radius)));
        }

        /// <summary>
        /// Along an arm of half width <paramref name="half"/>, where its kerb meets the kerb of a
        /// neighbouring arm of half width <paramref name="otherHalf"/> at <paramref name="angle"/> to it,
        /// plus a rounded corner's tangent length. 0 when the roads run on nearly straight.
        /// </summary>
        private static float KerbsMeet(float half, float otherHalf, float angle, float radius)
        {
            if (angle > math.PI * 0.95f || angle < 1e-3f)
            {
                return 0f;
            }

            float meet = (otherHalf + half * math.cos(angle)) / math.sin(angle);
            return math.max(0f, meet) + radius / math.tan(angle * 0.5f);
        }

        private static float2 EndPosition(Dictionary<int, StreetNode> nodes, int id)
        {
            return nodes.TryGetValue(id, out var node) ? node.position.xz : float2.zero;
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
            float height = block.outline[0].y + kit.kerbHeight;
            var runs = Runs(block, count);

            foreach (var run in runs)
            {
                float pavement = block.PavementAt(run.startIndex);
                if (pavement <= 0f)
                {
                    continue;
                }

                var kerb = new PolylineMeasure(Slice(outline, run.startIndex, run.count));
                if (kit.lamp.IsSet)
                {
                    // Evenly spaced by arc length, centred on the run, clear of the corners.
                    float clearance = pavement + 2f;
                    float usable = kerb.Length - 2f * clearance;
                    if (usable >= 0f)
                    {
                        float spacing = math.max(1f, kit.lampSpacing);
                        int lamps = (int)math.floor(usable / spacing) + 1;
                        float start = (kerb.Length - (lamps - 1) * spacing) * 0.5f;
                        float offset = math.min(kit.lampKerbOffset, pavement);
                        for (int i = 0; i < lamps; i++)
                        {
                            float station = start + i * spacing;
                            float2 inward = kerb.NormalAt(station);
                            float2 at = kerb.PointAt(station) + inward * offset;
                            if (Polygon2D.Contains(outline, at))
                            {
                                output.Add(kit.lamp.Place(new float3(at.x, height, at.y), -inward));
                            }
                        }
                    }
                }

                if (kit.cornerProp.IsSet)
                {
                    foreach (var before in runs)
                    {
                        if (before != run && FrontageLotSplitter.Meet(block, count, before, run))
                        {
                            AddCornerProp(outline, before, run, kit, height, output);
                        }
                    }
                }
            }
        }

        /// <summary>A prop at the corner where frontage <paramref name="b"/> follows <paramref name="a"/>, if the corner is convex.</summary>
        private static void AddCornerProp(List<float2> outline, BlockFrontage a, BlockFrontage b, RoadKit kit, float height, List<PiecePlacement> output)
        {
            int count = outline.Count;
            int end = (a.startIndex + a.count) % count;
            float2 w = math.normalizesafe(outline[end] - outline[(end - 1 + count) % count]);
            float2 along = math.normalizesafe(outline[(b.startIndex + 1) % count] - outline[b.startIndex]);
            if (math.abs(math.dot(w, along)) > ParallelDot || Polygon2D.Cross(w, along) <= 0f)
            {
                return; // nearly straight on, or a reflex corner
            }

            float2 at;
            float2 inward;
            if (end == b.startIndex)
            {
                // Square corner: on the bisector, the inset from both kerbs.
                inward = math.normalizesafe(new float2(-along.y, along.x) + new float2(-w.y, w.x));
                at = outline[end] + inward * (kit.cornerInset * math.SQRT2);
            }
            else
            {
                // Rounded corner: the middle of the arc, the inset in from the kerb.
                int edges = (b.startIndex - end + count) % count;
                var arc = new PolylineMeasure(Slice(outline, end, edges));
                inward = arc.NormalAt(arc.Length * 0.5f);
                at = arc.PointAt(arc.Length * 0.5f) + inward * kit.cornerInset;
            }

            if (Polygon2D.Contains(outline, at))
            {
                output.Add(kit.cornerProp.Place(new float3(at.x, height, at.y), -inward));
            }
        }

        /// <summary>The block's frontages, or for blocks without any (from before v2) each road edge on its own.</summary>
        private static List<BlockFrontage> Runs(Block block, int count)
        {
            if (block.frontages.Count > 0)
            {
                return block.frontages;
            }

            var runs = new List<BlockFrontage>();
            for (int k = 0; k < count && k < block.roadEdges.Count; k++)
            {
                if (block.roadEdges[k])
                {
                    runs.Add(new BlockFrontage { startIndex = k, count = 1 });
                }
            }

            return runs;
        }

        /// <summary>outline[start .. start + edges], wrapping round.</summary>
        private static List<float2> Slice(List<float2> outline, int start, int edges)
        {
            var points = new List<float2>(edges + 1);
            for (int i = 0; i <= edges; i++)
            {
                points.Add(outline[(start + i) % outline.Count]);
            }

            return points;
        }
    }
}
