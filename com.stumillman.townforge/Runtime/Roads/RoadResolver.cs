using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Turns road paths into the street graph: flattens each path, clips it to the town area,
    /// finds where paths cross, and writes one edge per piece between junctions. Ids follow
    /// <see cref="RoadIds"/>. Downstream stages only ever see the resolved polylines.
    /// </summary>
    public static class RoadResolver
    {
        /// <summary>Crossings closer than this to a piece's end don't split it (matches v1).</summary>
        private const float EndEpsilon = 0.01f;
        private const float MinEdgeLength = 0.01f;
        private const float BucketSize = 32f;

        public static void Resolve(List<RoadPath> paths, TownArea area, GridRoadSettings settings, IHeightProvider heights, StreetGraph graph)
        {
            graph.Clear();
            var runs = new List<Run>();
            foreach (var path in paths)
            {
                if (path.id <= 0 || path.id > RoadIds.MaxPathId)
                {
                    Debug.LogWarning($"TownForge: road path id {path.id} is outside 1-{RoadIds.MaxPathId}; the road was skipped.");
                    continue;
                }

                var points = Flatten(path);
                if (points.Count < 2)
                {
                    continue;
                }

                float width = path.Width(settings);
                foreach (var run in Clip(points, area))
                {
                    // Pieces shorter than the road is wide (slivers at concave corners) are skipped.
                    if (run.Length >= width)
                    {
                        run.path = path;
                        run.width = width;
                        run.pavement = path.Pavement(settings);
                        runs.Add(run);
                    }
                }
            }

            FindCrossings(runs);
            BuildGraph(runs, heights, graph);
        }

        /// <summary>The path as a polyline on the XZ plane. Step 1: straight segments between knots.</summary>
        public static List<float2> Flatten(RoadPath path)
        {
            var points = new List<float2>(path.knots.Count);
            foreach (var knot in path.knots)
            {
                float2 point = knot.position.xz;
                if (points.Count == 0 || math.distancesq(points[^1], point) > 1e-8f)
                {
                    points.Add(point);
                }
            }

            return points;
        }

        /// <summary>The parts of a polyline inside the area, in order along it.</summary>
        private static List<Run> Clip(List<float2> points, TownArea area)
        {
            var runs = new List<Run>();
            Run current = null;
            var cuts = new List<float>();
            for (int s = 0; s + 1 < points.Count; s++)
            {
                float2 a = points[s];
                float2 b = points[s + 1];
                cuts.Clear();
                cuts.Add(0f);
                cuts.Add(1f);
                area.AddSegmentCrossings(a, b, cuts);
                cuts.Sort();

                for (int k = 0; k + 1 < cuts.Count; k++)
                {
                    float t0 = cuts[k];
                    float t1 = cuts[k + 1];
                    if (t1 - t0 < 1e-6f)
                    {
                        continue;
                    }

                    float2 from = math.lerp(a, b, t0);
                    float2 to = math.lerp(a, b, t1);
                    if (!area.Contains(math.lerp(a, b, (t0 + t1) * 0.5f)))
                    {
                        if (current != null)
                        {
                            current.endCut = true;
                            runs.Add(current);
                            current = null;
                        }

                        continue;
                    }

                    if (current == null)
                    {
                        current = new Run { startCut = s > 0 || t0 > 0f };
                        current.points.Add(from);
                    }

                    if (math.distancesq(current.points[^1], to) > 1e-10f)
                    {
                        current.points.Add(to);
                    }
                }
            }

            if (current != null)
            {
                runs.Add(current);
            }

            foreach (var run in runs)
            {
                run.Measure();
            }

            return runs;
        }

        /// <summary>Finds every crossing between runs and records it on both runs as a station.</summary>
        private static void FindCrossings(List<Run> runs)
        {
            var buckets = new Dictionary<long, List<SegmentRef>>();
            for (int r = 0; r < runs.Count; r++)
            {
                var points = runs[r].points;
                for (int s = 0; s + 1 < points.Count; s++)
                {
                    float2 lo = math.min(points[s], points[s + 1]);
                    float2 hi = math.max(points[s], points[s + 1]);
                    int2 c0 = (int2)math.floor(lo / BucketSize);
                    int2 c1 = (int2)math.floor(hi / BucketSize);
                    for (int x = c0.x; x <= c1.x; x++)
                    {
                        for (int y = c0.y; y <= c1.y; y++)
                        {
                            long key = ((long)x << 32) ^ (uint)y;
                            if (!buckets.TryGetValue(key, out var list))
                            {
                                list = new List<SegmentRef>();
                                buckets.Add(key, list);
                            }

                            list.Add(new SegmentRef(r, s));
                        }
                    }
                }
            }

            var tested = new HashSet<(int, int, int, int)>();
            int nextCrossing = 0;
            foreach (var bucket in buckets.Values)
            {
                for (int i = 0; i < bucket.Count; i++)
                {
                    for (int j = i + 1; j < bucket.Count; j++)
                    {
                        var p = bucket[i];
                        var q = bucket[j];
                        if (p.run == q.run && math.abs(p.segment - q.segment) <= 1)
                        {
                            continue;
                        }

                        if (q.run < p.run || (q.run == p.run && q.segment < p.segment))
                        {
                            (p, q) = (q, p);
                        }

                        if (!tested.Add((p.run, p.segment, q.run, q.segment)))
                        {
                            continue;
                        }

                        var a = runs[p.run].points;
                        var b = runs[q.run].points;
                        if (!Intersect(a[p.segment], a[p.segment + 1], b[q.segment], b[q.segment + 1], out float t, out float u))
                        {
                            continue;
                        }

                        float2 point = math.lerp(a[p.segment], a[p.segment + 1], t);
                        int id = nextCrossing++;
                        runs[p.run].AddStation(p.segment, t, point, id);
                        runs[q.run].AddStation(q.segment, u, point, id);
                    }
                }
            }
        }

        private static void BuildGraph(List<Run> runs, IHeightProvider heights, StreetGraph graph)
        {
            // Crossing id -> graph node, and run ends -> graph nodes. Node ids are set at the end.
            var crossingNodes = new Dictionary<int, StreetNode>();
            var boundaryNodes = new HashSet<StreetNode>();
            var nodeEnds = new Dictionary<StreetNode, int>();
            var pieceCounts = new Dictionary<int, int>();
            var edges = new List<(StreetEdge edge, StreetNode from, StreetNode to)>();

            foreach (var run in runs)
            {
                run.stations.Sort((x, y) => x.distance.CompareTo(y.distance));
                int pathId = run.path.id;
                pieceCounts.TryGetValue(pathId, out int piece);

                StreetNode previous = NewNode(run.points[0], heights);
                if (run.startCut)
                {
                    boundaryNodes.Add(previous);
                }

                float previousDistance = 0f;
                foreach (var station in run.stations)
                {
                    if (station.distance <= EndEpsilon || station.distance >= run.Length - EndEpsilon)
                    {
                        continue;
                    }

                    if (!crossingNodes.TryGetValue(station.crossing, out var node))
                    {
                        node = NewNode(station.point, heights);
                        crossingNodes.Add(station.crossing, node);
                    }

                    AddEdge(run, previousDistance, station.distance, previous, node, ref piece, edges, heights);
                    previous = node;
                    previousDistance = station.distance;
                }

                var end = NewNode(run.points[^1], heights);
                if (run.endCut)
                {
                    boundaryNodes.Add(end);
                }

                AddEdge(run, previousDistance, run.Length, previous, end, ref piece, edges, heights);
                pieceCounts[pathId] = piece;
            }

            // Node id: from the lowest edge end at the node, so it only depends on the edges.
            var degrees = new Dictionary<StreetNode, int>();
            foreach (var (edge, from, to) in edges)
            {
                Touch(nodeEnds, degrees, from, edge.id * 2);
                Touch(nodeEnds, degrees, to, edge.id * 2 + 1);
            }

            foreach (var pair in nodeEnds)
            {
                var node = pair.Key;
                node.id = pair.Value;
                degrees.TryGetValue(node, out int degree);
                node.kind = boundaryNodes.Contains(node) ? NodeKind.BoundaryExit : degree <= 1 ? NodeKind.DeadEnd : NodeKind.Junction;
                graph.nodes.Add(node);
            }

            foreach (var (edge, from, to) in edges)
            {
                edge.fromNode = from.id;
                edge.toNode = to.id;
                graph.edges.Add(edge);
            }

            graph.nodes.Sort((a, b) => a.id.CompareTo(b.id));
            graph.edges.Sort((a, b) => a.id.CompareTo(b.id));
        }

        private static void Touch(Dictionary<StreetNode, int> nodeEnds, Dictionary<StreetNode, int> degrees, StreetNode node, int end)
        {
            nodeEnds[node] = nodeEnds.TryGetValue(node, out int lowest) ? math.min(lowest, end) : end;
            degrees.TryGetValue(node, out int degree);
            degrees[node] = degree + 1;
        }

        private static void AddEdge(Run run, float from, float to, StreetNode a, StreetNode b, ref int piece,
            List<(StreetEdge, StreetNode, StreetNode)> edges, IHeightProvider heights)
        {
            if (to - from < MinEdgeLength)
            {
                return;
            }

            if (piece >= RoadIds.MaxPiecesPerPath)
            {
                if (piece == RoadIds.MaxPiecesPerPath)
                {
                    Debug.LogWarning($"TownForge: road {run.path.id} has more than {RoadIds.MaxPiecesPerPath} pieces between junctions; the rest were skipped.");
                    piece++;
                }

                return;
            }

            var edge = new StreetEdge
            {
                id = RoadIds.EdgeId(run.path.id, piece++),
                pathId = run.path.id,
                roadClass = run.path.roadClass,
                width = run.width,
                pavementWidth = run.pavement,
            };

            foreach (float2 point in run.Slice(from, to))
            {
                edge.points.Add(Lift(point, heights));
            }

            edge.points[0] = a.position;
            edge.points[^1] = b.position;
            edges.Add((edge, a, b));
        }

        private static StreetNode NewNode(float2 point, IHeightProvider heights)
        {
            return new StreetNode { position = Lift(point, heights), kind = NodeKind.Junction };
        }

        private static float3 Lift(float2 point, IHeightProvider heights)
        {
            var position = new float3(point.x, 0f, point.y);
            position.y = heights.SampleHeight(position);
            return position;
        }

        /// <summary>Proper crossing of AB and CD: t along AB and u along CD, both strictly inside (0, 1).</summary>
        private static bool Intersect(float2 a, float2 b, float2 c, float2 d, out float t, out float u)
        {
            float2 r = b - a;
            float2 s = d - c;
            float denominator = Polygon2D.Cross(r, s);
            t = u = 0f;
            if (math.abs(denominator) < 1e-9f)
            {
                return false;
            }

            float2 ac = c - a;
            t = Polygon2D.Cross(ac, s) / denominator;
            u = Polygon2D.Cross(ac, r) / denominator;
            return t > 0f && t < 1f && u > 0f && u < 1f;
        }

        private readonly struct SegmentRef
        {
            public readonly int run;
            public readonly int segment;

            public SegmentRef(int run, int segment)
            {
                this.run = run;
                this.segment = segment;
            }
        }

        private struct Station
        {
            public float distance;
            public float2 point;
            public int crossing;
        }

        /// <summary>A piece of a path inside the area, with the crossings found along it.</summary>
        private sealed class Run
        {
            public readonly List<float2> points = new();
            public readonly List<Station> stations = new();
            public RoadPath path;
            public float width;
            public float pavement;
            public bool startCut;
            public bool endCut;
            private float[] _cumulative;

            public float Length => _cumulative[^1];

            public void Measure()
            {
                _cumulative = new float[points.Count];
                for (int i = 1; i < points.Count; i++)
                {
                    _cumulative[i] = _cumulative[i - 1] + math.distance(points[i - 1], points[i]);
                }
            }

            public void AddStation(int segment, float t, float2 point, int crossing)
            {
                float distance = _cumulative[segment] + t * (_cumulative[segment + 1] - _cumulative[segment]);
                stations.Add(new Station { distance = distance, point = point, crossing = crossing });
            }

            /// <summary>The polyline between two distances along the run.</summary>
            public List<float2> Slice(float from, float to)
            {
                var result = new List<float2> { PointAt(from) };
                for (int i = 1; i + 1 < points.Count; i++)
                {
                    if (_cumulative[i] > from && _cumulative[i] < to)
                    {
                        result.Add(points[i]);
                    }
                }

                result.Add(PointAt(to));
                return result;
            }

            private float2 PointAt(float distance)
            {
                for (int i = 1; i < points.Count; i++)
                {
                    if (distance <= _cumulative[i] || i == points.Count - 1)
                    {
                        float span = _cumulative[i] - _cumulative[i - 1];
                        float t = span > 0f ? math.saturate((distance - _cumulative[i - 1]) / span) : 0f;
                        return math.lerp(points[i - 1], points[i], t);
                    }
                }

                return points[0];
            }
        }
    }
}
