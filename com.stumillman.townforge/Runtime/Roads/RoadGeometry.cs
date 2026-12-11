using System.Collections.Generic;
using Clipper2Lib;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Plan shapes of the road network, built from the street graph (not serialized):
    /// the carriageway is a ribbon of half the road width either side of each centreline, plus a
    /// disc at every junction and dead end (inside a straight crossing the disc adds nothing; it
    /// rounds the outside of L corners and dead ends). Ribbons that leave the town run on past
    /// the boundary, so no wedge of block is left where a road meets the boundary at an angle.
    /// </summary>
    public sealed class RoadGeometry
    {
        /// <summary>Most a ribbon is run on past the boundary, in road widths.</summary>
        private const float MaxRunOn = 5f;
        private const float RunOnMargin = 0.1f;
        private const double ArcTolerance = 0.02;

        public PathsD Carriageway { get; private set; } = new();

        /// <summary>
        /// Each edge's centreline as the carriageway was built from it: boundary ends run on past
        /// the boundary. Keyed by edge id.
        /// </summary>
        public Dictionary<int, List<float2>> Centrelines { get; } = new();

        public static RoadGeometry Build(StreetGraph graph, TownArea area)
        {
            var nodes = new Dictionary<int, StreetNode>();
            foreach (var node in graph.nodes)
            {
                nodes[node.id] = node;
            }

            var geometry = new RoadGeometry();
            var shapes = new PathsD();
            var nodeWidths = new Dictionary<int, float>();
            foreach (var edge in graph.edges)
            {
                if (edge.points.Count < 2 || !nodes.TryGetValue(edge.fromNode, out var from) || !nodes.TryGetValue(edge.toNode, out var to))
                {
                    continue;
                }

                float half = edge.width * 0.5f;
                var line = edge.Points2D();
                if (from.kind == NodeKind.BoundaryExit)
                {
                    line[0] = RunOn(line[0], line[1], half, edge.width, area);
                }

                if (to.kind == NodeKind.BoundaryExit)
                {
                    line[^1] = RunOn(line[^1], line[^2], half, edge.width, area);
                }

                geometry.Centrelines[edge.id] = line;
                var ribbon = Clipper.InflatePaths(new PathsD { ClipperUtil.ToPath(line) }, half, JoinType.Round, EndType.Butt,
                    2.0, ClipperUtil.Precision, ArcTolerance);
                shapes.AddRange(ribbon);

                Widen(nodeWidths, from, half);
                Widen(nodeWidths, to, half);
            }

            foreach (var node in graph.nodes)
            {
                if (node.kind != NodeKind.BoundaryExit && nodeWidths.TryGetValue(node.id, out float radius))
                {
                    shapes.Add(Disc(node.position.xz, radius));
                }
            }

            geometry.Carriageway = ClipperUtil.Union(shapes);
            return geometry;
        }

        private static void Widen(Dictionary<int, float> widths, StreetNode node, float half)
        {
            widths[node.id] = widths.TryGetValue(node.id, out float current) ? math.max(current, half) : half;
        }

        /// <summary>
        /// Moves a boundary end outwards until the ribbon's corners are past the boundary:
        /// half the width over the tangent of the angle between road and boundary.
        /// </summary>
        private static float2 RunOn(float2 end, float2 inner, float half, float width, TownArea area)
        {
            float2 outward = math.normalizesafe(end - inner);
            float2 boundary = area.NearestBoundaryDirection(end);
            float cos = math.abs(math.dot(outward, boundary));
            float sin = math.sqrt(math.max(0f, 1f - cos * cos));
            float distance = sin > 1e-3f ? math.min(half * cos / sin, MaxRunOn * width) : MaxRunOn * width;
            return end + outward * (distance + RunOnMargin);
        }

        /// <summary>A circle with vertices on the same arc tolerance as Clipper's round joins.</summary>
        private static PathD Disc(float2 centre, float radius)
        {
            int steps = math.max(8, (int)math.ceil(math.PI / math.acos(math.max(-1f, 1f - (float)ArcTolerance / radius))));
            var path = new PathD(steps);
            for (int i = 0; i < steps; i++)
            {
                math.sincos(2f * math.PI * i / steps, out float sin, out float cos);
                path.Add(new PointD(centre.x + cos * radius, centre.y + sin * radius));
            }

            return path;
        }
    }
}
