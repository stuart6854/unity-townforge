using System.Linq;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Turns road paths into the street graph. In order:
    /// <list type="number">
    /// <item>Flattens each path and clips it to the town area; pieces shorter than the road is wide are dropped.</item>
    /// <item>Generated roads give way to hand-drawn ones: where a generated road runs alongside a hand-drawn
    /// road (under 30 degrees, closer than one road width between kerbs) that stretch is removed.</item>
    /// <item>Free road ends just short of another road are run on to meet it (T-junctions).</item>
    /// <item>Crossings split roads into edges; road ends that touch a road join it.</item>
    /// <item>Junctions closer than half a road width are merged, and dead-end stubs shorter than a road width
    /// (a drawn road overshooting another) are removed.</item>
    /// </list>
    /// Ids follow <see cref="RoadIds"/>. Downstream stages only ever see the resolved polylines.
    /// </summary>
    public static class RoadResolver
    {
        /// <summary>Crossings closer than this to a piece's end join it there instead of splitting it.</summary>
        private const float EndEpsilon = 0.01f;
        private const float MinEdgeLength = 0.01f;
        private const float BucketSize = 32f;
        private const float TouchEpsilon = 1e-5f;
        /// <summary>A snapped end runs this far past the road it meets, so the crossing is found.</summary>
        private const float SnapOvershoot = 0.005f;
        /// <summary>cos 30 degrees: roads closer to parallel than this count as running alongside.</summary>
        private const float AlongsideDot = 0.866f;
        private const float TrimStep = 0.5f;

        /// <param name="exitSeed">Seeds the pick of generated roads that leave town when <see cref="GridRoadSettings.limitExits"/> is on.</param>
        public static void Resolve(List<RoadPath> paths, TownArea area, GridRoadSettings settings, IHeightProvider heights, StreetGraph graph, uint exitSeed = 1)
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
                float tightest = RoadCurve.TightestRadius(width, path.Pavement(settings));
                if (RoadCurve.MinRadius(path.knots, out _, out float2 at) < tightest)
                {
                    Debug.LogWarning($"TownForge: road {path.id} bends tighter than {tightest:0.#} m near {at}; its kerbs fold there. Ease the bend or narrow the road.");
                }

                foreach (var run in Clip(points, area))
                {
                    run.path = path;
                    run.width = width;
                    run.pavement = path.Pavement(settings);
                    run.handDrawn = RoadLayout.IsHandDrawn(path.id);
                    AddIfLongEnough(runs, run);
                }
            }

            runs = GiveWayToHandDrawn(runs);
            SnapEnds(runs, math.max(0f, settings.cornerRadius));
            FindCrossings(runs);
            BuildGraph(runs, heights, graph, settings, exitSeed);
        }

        /// <summary>The path as a polyline on the XZ plane (see <see cref="RoadCurve.Flatten"/>).</summary>
        public static List<float2> Flatten(RoadPath path)
        {
            return RoadCurve.Flatten(path.knots);
        }

        private static void AddIfLongEnough(List<Run> runs, Run run)
        {
            run.Measure();
            // Pieces shorter than the road is wide (slivers at concave corners) are skipped.
            if (run.Length >= run.width)
            {
                runs.Add(run);
            }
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

            return runs;
        }

        /// <summary>
        /// Removes the stretches of generated roads that run alongside a hand-drawn road, which
        /// would otherwise leave sliver blocks between them. Cut ends become dead ends.
        /// </summary>
        private static List<Run> GiveWayToHandDrawn(List<Run> runs)
        {
            var hand = runs.FindAll(run => run.handDrawn);
            if (hand.Count == 0)
            {
                return runs;
            }

            var result = new List<Run>(runs.Count);
            var kept = new List<bool>();
            foreach (var run in runs)
            {
                if (run.handDrawn)
                {
                    result.Add(run);
                    continue;
                }

                int samples = math.max(1, (int)math.ceil(run.Length / TrimStep));
                kept.Clear();
                bool anyRemoved = false;
                for (int i = 0; i <= samples; i++)
                {
                    float distance = math.min(i * TrimStep, run.Length);
                    run.Sample(distance, out float2 point, out float2 direction);
                    bool alongside = IsAlongside(point, direction, run.width, hand);
                    kept.Add(!alongside);
                    anyRemoved |= alongside;
                }

                if (!anyRemoved)
                {
                    result.Add(run);
                    continue;
                }

                for (int i = 0; i <= samples;)
                {
                    if (!kept[i])
                    {
                        i++;
                        continue;
                    }

                    int first = i;
                    while (i + 1 <= samples && kept[i + 1])
                    {
                        i++;
                    }

                    int last = i++;
                    float from = first == 0 ? 0f : math.min(first * TrimStep, run.Length);
                    float to = last == samples ? run.Length : last * TrimStep;
                    var piece = new Run
                    {
                        path = run.path,
                        width = run.width,
                        pavement = run.pavement,
                        startCut = first == 0 && run.startCut,
                        endCut = last == samples && run.endCut,
                    };
                    piece.points.AddRange(run.Slice(from, to));
                    AddIfLongEnough(result, piece);
                }
            }

            return result;
        }

        private static bool IsAlongside(float2 point, float2 direction, float width, List<Run> hand)
        {
            foreach (var other in hand)
            {
                float reach = (width + other.width) * 0.5f + math.max(width, other.width);
                var points = other.points;
                for (int s = 0; s + 1 < points.Count; s++)
                {
                    float2 a = points[s];
                    float2 segment = points[s + 1] - a;
                    float lengthSq = math.lengthsq(segment);
                    if (lengthSq < 1e-8f)
                    {
                        continue;
                    }

                    float t = math.saturate(math.dot(point - a, segment) / lengthSq);
                    if (math.distancesq(point, a + segment * t) >= reach * reach)
                    {
                        continue;
                    }

                    if (math.abs(math.dot(direction, segment)) >= AlongsideDot * math.sqrt(lengthSq))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Runs free road ends on to a road just ahead of them, so they form a T-junction.</summary>
        private static void SnapEnds(List<Run> runs, float cornerRadius)
        {
            for (int r = 0; r < runs.Count; r++)
            {
                var run = runs[r];
                bool changed = false;
                if (!run.startCut)
                {
                    changed |= SnapEnd(runs, r, true, cornerRadius);
                }

                if (!run.endCut)
                {
                    changed |= SnapEnd(runs, r, false, cornerRadius);
                }

                if (changed)
                {
                    run.Measure();
                }
            }
        }

        private static bool SnapEnd(List<Run> runs, int index, bool atStart, float cornerRadius)
        {
            var run = runs[index];
            var points = run.points;
            float2 end = atStart ? points[0] : points[^1];
            float2 inner = atStart ? points[1] : points[^2];
            float2 direction = math.normalizesafe(end - inner);
            if (math.lengthsq(direction) < 0.5f)
            {
                return false;
            }

            float best = float.MaxValue;
            for (int o = 0; o < runs.Count; o++)
            {
                if (o == index)
                {
                    continue;
                }

                var other = runs[o];
                // Up to a road's width short; or, with rounded corners, short by less than twice the
                // radius (rounding would fuse the kerbs anyway and leave a thin neck of block).
                float reach = math.max(run.width * 0.5f + other.width, (run.width + other.width) * 0.5f + 2f * cornerRadius + 0.5f);
                for (int s = 0; s + 1 < other.points.Count; s++)
                {
                    if (RayHit(end, direction, other.points[s], other.points[s + 1], out float distance) && distance <= reach && distance < best)
                    {
                        best = distance;
                    }
                }
            }

            if (best == float.MaxValue)
            {
                return false;
            }

            float2 snapped = end + direction * (best + SnapOvershoot);
            if (atStart)
            {
                points[0] = snapped;
            }
            else
            {
                points[^1] = snapped;
            }

            return true;
        }

        /// <summary>Distance along a ray from <paramref name="origin"/> to segment AB (ends included), if it hits.</summary>
        private static bool RayHit(float2 origin, float2 direction, float2 a, float2 b, out float distance)
        {
            float2 segment = b - a;
            float denominator = Polygon2D.Cross(direction, segment);
            distance = 0f;
            if (math.abs(denominator) < 1e-9f)
            {
                return false;
            }

            float2 offset = a - origin;
            distance = Polygon2D.Cross(offset, segment) / denominator;
            float u = Polygon2D.Cross(offset, direction) / denominator;
            return distance >= -SnapOvershoot && u >= -TouchEpsilon && u <= 1f + TouchEpsilon;
        }

        /// <summary>Finds every crossing or touch between runs and records it on both runs as a station.</summary>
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

        private static void BuildGraph(List<Run> runs, IHeightProvider heights, StreetGraph graph, GridRoadSettings settings, uint exitSeed)
        {
            var crossingNodes = new Dictionary<int, Node>();
            var nodes = new List<Node>();
            var pieceCounts = new Dictionary<int, int>();
            var edges = new List<Edge>();

            Node CrossingNode(Station station)
            {
                if (!crossingNodes.TryGetValue(station.crossing, out var node))
                {
                    node = new Node(station.point, crossing: true);
                    nodes.Add(node);
                    crossingNodes.Add(station.crossing, node);
                }

                return node;
            }

            foreach (var run in runs)
            {
                run.stations.Sort((x, y) => x.distance.CompareTo(y.distance));
                int pathId = run.path.id;
                pieceCounts.TryGetValue(pathId, out int piece);

                // A road end that touches another road joins it there (cut ends keep their own node, as in v1).
                Node start = null;
                Node end = null;
                foreach (var station in run.stations)
                {
                    if (!run.startCut && start == null && station.distance <= EndEpsilon)
                    {
                        start = CrossingNode(station);
                    }

                    if (!run.endCut && station.distance >= run.Length - EndEpsilon)
                    {
                        end ??= CrossingNode(station);
                    }
                }

                if (start == null)
                {
                    start = new Node(run.points[0], crossing: false) { boundary = run.startCut };
                    nodes.Add(start);
                }

                var previous = start;
                float previousDistance = 0f;
                foreach (var station in run.stations)
                {
                    if (station.distance <= EndEpsilon || station.distance >= run.Length - EndEpsilon)
                    {
                        continue;
                    }

                    var node = CrossingNode(station);
                    AddEdge(run, previousDistance, station.distance, previous, node, ref piece, edges);
                    previous = node;
                    previousDistance = station.distance;
                }

                if (end == null)
                {
                    end = new Node(run.points[^1], crossing: false) { boundary = run.endCut };
                    nodes.Add(end);
                }

                AddEdge(run, previousDistance, run.Length, previous, end, ref piece, edges);
                pieceCounts[pathId] = piece;
            }

            MergeCloseNodes(nodes, edges);
            MergeJunctionClusters(edges, math.max(0f, settings.cornerRadius));
            LimitArms(edges, math.max(3, settings.maxJunctionArms));
            if (settings.limitExits)
            {
                LimitExits(edges, math.max(0, settings.maxExits), exitSeed);
            }

            RemoveDegenerateEdges(edges);
            Publish(edges, heights, graph);
        }

        /// <summary>
        /// Keeps <paramref name="maxExits"/> of the generated roads that run out of town, spread round
        /// the edge, and cuts the others back to their last junction inside. Hand-drawn exits stay.
        /// </summary>
        private static void LimitExits(List<Edge> edges, int maxExits, uint seed)
        {
            var edgesAt = new Dictionary<Node, List<Edge>>();
            foreach (var edge in edges)
            {
                AddAt(edgesAt, edge.from, edge);
                AddAt(edgesAt, edge.to, edge);
            }

            // Generated exits, in a fixed order: by edge id.
            var exits = new List<(Node node, Edge edge)>();
            foreach (var edge in edges)
            {
                if (RoadLayout.IsHandDrawn(edge.pathId))
                {
                    continue;
                }

                foreach (var node in new[] { edge.from, edge.to })
                {
                    if (node.boundary && edgesAt[node].Count == 1)
                    {
                        exits.Add((node, edge));
                    }
                }
            }

            if (exits.Count <= maxExits)
            {
                return;
            }

            // Spread round the edge: aim at evenly spaced angles round the exits' centre, from a random start.
            float2 centre = float2.zero;
            foreach (var exit in exits)
            {
                centre += exit.node.point;
            }

            centre /= exits.Count;
            var angles = new float[exits.Count];
            for (int i = 0; i < exits.Count; i++)
            {
                float2 offset = exits[i].node.point - centre;
                angles[i] = math.atan2(offset.y, offset.x);
            }

            var rng = SeedUtil.CreateRng(seed);
            float start = rng.NextFloat(-math.PI, math.PI);
            var keep = new bool[exits.Count];
            for (int k = 0; k < maxExits; k++)
            {
                float target = start + k * 2f * math.PI / maxExits;
                int best = -1;
                float bestGap = float.MaxValue;
                for (int i = 0; i < exits.Count; i++)
                {
                    if (keep[i])
                    {
                        continue;
                    }

                    float gap = math.abs(math.atan2(math.sin(angles[i] - target), math.cos(angles[i] - target)));
                    if (gap < bestGap)
                    {
                        bestGap = gap;
                        best = i;
                    }
                }

                keep[best] = true;
            }

            var removed = new HashSet<Edge>();
            for (int i = 0; i < exits.Count; i++)
            {
                if (keep[i])
                {
                    continue;
                }

                // Walk back from the edge of town through bends until a junction (or the road's other end).
                var node = exits[i].node;
                var edge = exits[i].edge;
                while (edge != null && removed.Add(edge))
                {
                    edgesAt[edge.from].Remove(edge);
                    edgesAt[edge.to].Remove(edge);
                    var next = edge.from == node ? edge.to : edge.from;
                    var rest = edgesAt[next];
                    edge = !next.boundary && rest.Count == 1 && !RoadLayout.IsHandDrawn(rest[0].pathId) ? rest[0] : null;
                    node = next;
                }
            }

            edges.RemoveAll(removed.Contains);
        }

        /// <summary>
        /// Merges junctions closer together than the widest road at them plus twice the corner radius,
        /// where a grid road is involved (a hand-drawn road passing near a grid junction), so they
        /// become one junction. The junction on the most hand-drawn roads keeps its place, so
        /// hand-drawn roads stay as drawn; the stretches of road between the merged junctions go.
        /// </summary>
        private static void MergeJunctionClusters(List<Edge> edges, float cornerRadius)
        {
            var edgesAt = new Dictionary<Node, List<Edge>>();
            var order = new List<Node>();
            foreach (var edge in edges)
            {
                foreach (var node in new[] { edge.from, edge.to })
                {
                    if (!edgesAt.ContainsKey(node))
                    {
                        order.Add(node);
                    }

                    AddAt(edgesAt, node, edge);
                }
            }

            var junctions = order.FindAll(node => !node.boundary && edgesAt[node].Count >= 3);
            var parent = new int[junctions.Count];
            for (int i = 0; i < parent.Length; i++)
            {
                parent[i] = i;
            }

            int Find(int i)
            {
                while (parent[i] != i)
                {
                    parent[i] = parent[parent[i]];
                    i = parent[i];
                }

                return i;
            }

            float Widest(Node node) => edgesAt[node].Max(edge => edge.width);
            bool HasGrid(Node node) => edgesAt[node].Exists(edge => !RoadLayout.IsHandDrawn(edge.pathId));
            int HandCount(Node node) => edgesAt[node].Count(edge => RoadLayout.IsHandDrawn(edge.pathId));

            bool any = false;
            for (int i = 0; i < junctions.Count; i++)
            {
                for (int j = i + 1; j < junctions.Count; j++)
                {
                    var a = junctions[i];
                    var b = junctions[j];
                    float reach = math.max(Widest(a), Widest(b)) + 2f * cornerRadius;
                    if ((HasGrid(a) || HasGrid(b)) && math.distancesq(a.point, b.point) < reach * reach)
                    {
                        parent[Find(j)] = Find(i);
                        any = true;
                    }
                }
            }

            if (!any)
            {
                return;
            }

            var groups = new Dictionary<int, List<Node>>();
            for (int i = 0; i < junctions.Count; i++)
            {
                int root = Find(i);
                if (!groups.TryGetValue(root, out var group))
                {
                    group = new List<Node>();
                    groups.Add(root, group);
                }

                group.Add(junctions[i]);
            }

            var inCluster = new HashSet<Node>();
            foreach (var group in groups.Values)
            {
                if (group.Count < 2)
                {
                    continue;
                }

                // Most hand-drawn roads, then most roads, then first found.
                var keep = group[0];
                foreach (var node in group)
                {
                    int hand = HandCount(node) - HandCount(keep);
                    if (hand > 0 || (hand == 0 && edgesAt[node].Count > edgesAt[keep].Count))
                    {
                        keep = node;
                    }
                }

                foreach (var node in group)
                {
                    node.mergedInto = node == keep ? null : keep;
                    inCluster.Add(node);
                }
            }

            // Edges between junctions of one cluster collapse: drop them. The rest now meet at the kept junction.
            edges.RemoveAll(edge => inCluster.Contains(edge.from) && inCluster.Contains(edge.to) && edge.from.Resolved == edge.to.Resolved);
            foreach (var edge in edges)
            {
                edge.from = edge.from.Resolved;
                edge.to = edge.to.Resolved;
                edge.points[0] = edge.from.point;
                edge.points[^1] = edge.to.point;
            }
        }

        /// <summary>
        /// Junctions with more than <paramref name="maxArms"/> roads drop grid roads (never hand-drawn
        /// ones), the one at the sharpest angle to a neighbour first, each back to its next junction.
        /// Grid roads left ending inside town are cut back the same way.
        /// </summary>
        private static void LimitArms(List<Edge> edges, int maxArms)
        {
            var edgesAt = new Dictionary<Node, List<Edge>>();
            var order = new List<Node>();
            foreach (var edge in edges)
            {
                foreach (var node in new[] { edge.from, edge.to })
                {
                    if (!edgesAt.ContainsKey(node))
                    {
                        order.Add(node);
                    }

                    AddAt(edgesAt, node, edge);
                }
            }

            var removed = new HashSet<Edge>();
            foreach (var node in order)
            {
                var arms = edgesAt[node];
                while (!node.boundary && arms.Count > maxArms)
                {
                    Edge drop = null;
                    float sharpest = float.MaxValue;
                    foreach (var arm in arms)
                    {
                        if (RoadLayout.IsHandDrawn(arm.pathId) || arm.from == arm.to)
                        {
                            continue;
                        }

                        float angle = SmallestAngle(node, arm, arms);
                        if (angle < sharpest - 1e-4f || (angle < sharpest + 1e-4f && drop != null && arm.id < drop.id))
                        {
                            sharpest = angle;
                            drop = arm;
                        }
                    }

                    if (drop == null)
                    {
                        break; // only hand-drawn roads left to drop
                    }

                    // Remove it back to the next junction, through bends.
                    var from = node;
                    var edge = drop;
                    while (edge != null && removed.Add(edge))
                    {
                        edgesAt[edge.from].Remove(edge);
                        edgesAt[edge.to].Remove(edge);
                        var next = edge.from == from ? edge.to : edge.from;
                        var rest = edgesAt[next];
                        edge = !next.boundary && rest.Count == 1 && !RoadLayout.IsHandDrawn(rest[0].pathId) ? rest[0] : null;
                        from = next;
                    }
                }
            }

            // Grid roads only end inside town where they gave way to a hand-drawn road: rather than
            // leave a dead-end stub beside it, cut them back to their last junction too.
            foreach (var node in order)
            {
                var arms = edgesAt[node];
                if (!node.boundary && arms.Count == 1 && !RoadLayout.IsHandDrawn(arms[0].pathId))
                {
                    var from = node;
                    var edge = arms[0];
                    while (edge != null && removed.Add(edge))
                    {
                        edgesAt[edge.from].Remove(edge);
                        edgesAt[edge.to].Remove(edge);
                        var next = edge.from == from ? edge.to : edge.from;
                        var rest = edgesAt[next];
                        edge = !next.boundary && rest.Count == 1 && !RoadLayout.IsHandDrawn(rest[0].pathId) ? rest[0] : null;
                        from = next;
                    }
                }
            }

            edges.RemoveAll(removed.Contains);
        }

        /// <summary>The smallest angle between an arm at a node and any other arm there.</summary>
        private static float SmallestAngle(Node node, Edge arm, List<Edge> arms)
        {
            float2 direction = ArmDirection(node, arm);
            float smallest = float.MaxValue;
            foreach (var other in arms)
            {
                if (other != arm)
                {
                    float dot = math.clamp(math.dot(direction, ArmDirection(node, other)), -1f, 1f);
                    smallest = math.min(smallest, math.acos(dot));
                }
            }

            return smallest;
        }

        private static float2 ArmDirection(Node node, Edge edge)
        {
            var points = edge.points;
            return edge.from == node
                ? math.normalizesafe(points[1] - points[0])
                : math.normalizesafe(points[^2] - points[^1]);
        }

        private static void AddAt(Dictionary<Node, List<Edge>> edgesAt, Node node, Edge edge)
        {
            if (!edgesAt.TryGetValue(node, out var list))
            {
                list = new List<Edge>();
                edgesAt[node] = list;
            }

            list.Add(edge);
        }

        /// <summary>Merges junctions and road ends closer than half the widest road at them. Boundary exits stay put.</summary>
        private static void MergeCloseNodes(List<Node> nodes, List<Edge> edges)
        {
            var handRoads = new Dictionary<Node, int>();
            foreach (var edge in edges)
            {
                edge.from.reach = math.max(edge.from.reach, edge.width * 0.5f);
                edge.to.reach = math.max(edge.to.reach, edge.width * 0.5f);
                int hand = RoadLayout.IsHandDrawn(edge.pathId) ? 1 : 0;
                handRoads.TryGetValue(edge.from, out int from);
                handRoads[edge.from] = from + hand;
                handRoads.TryGetValue(edge.to, out int to);
                handRoads[edge.to] = to + hand;
            }

            var live = nodes.FindAll(node => !node.boundary && node.reach > 0f);
            var parent = new int[live.Count];
            for (int i = 0; i < parent.Length; i++)
            {
                parent[i] = i;
            }

            int Find(int i)
            {
                while (parent[i] != i)
                {
                    parent[i] = parent[parent[i]];
                    i = parent[i];
                }

                return i;
            }

            bool any = false;
            for (int i = 0; i < live.Count; i++)
            {
                for (int j = i + 1; j < live.Count; j++)
                {
                    float reach = math.max(live[i].reach, live[j].reach);
                    if (math.distancesq(live[i].point, live[j].point) < reach * reach)
                    {
                        parent[Find(j)] = Find(i);
                        any = true;
                    }
                }
            }

            if (!any)
            {
                return;
            }

            var groups = new Dictionary<int, List<Node>>();
            for (int i = 0; i < live.Count; i++)
            {
                int root = Find(i);
                if (!groups.TryGetValue(root, out var group))
                {
                    group = new List<Node>();
                    groups.Add(root, group);
                }

                group.Add(live[i]);
            }

            foreach (var group in groups.Values)
            {
                if (group.Count < 2)
                {
                    continue;
                }

                // Junctions win over plain road ends, and those on the most hand-drawn roads win
                // (so hand-drawn roads stay as drawn); average the winners in a fixed order.
                var points = new List<float2>();
                bool hasCrossing = group.Exists(node => node.crossing);
                int mostHand = 0;
                foreach (var node in group)
                {
                    if (node.crossing || !hasCrossing)
                    {
                        mostHand = math.max(mostHand, handRoads.TryGetValue(node, out int hand) ? hand : 0);
                    }
                }

                foreach (var node in group)
                {
                    int hand = handRoads.TryGetValue(node, out int count) ? count : 0;
                    if ((node.crossing || !hasCrossing) && hand == mostHand)
                    {
                        points.Add(node.point);
                    }
                }

                points.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
                float2 sum = float2.zero;
                foreach (var point in points)
                {
                    sum += point;
                }

                var merged = group[0];
                merged.point = sum / points.Count;
                merged.crossing = hasCrossing;
                foreach (var node in group)
                {
                    node.mergedInto = merged;
                }

                merged.mergedInto = null;
            }

            foreach (var edge in edges)
            {
                edge.from = edge.from.Resolved;
                edge.to = edge.to.Resolved;
                edge.points[0] = edge.from.point;
                edge.points[^1] = edge.to.point;
            }
        }

        /// <summary>Drops edges merged down to a point and dead-end stubs shorter than their road is wide.</summary>
        private static void RemoveDegenerateEdges(List<Edge> edges)
        {
            edges.RemoveAll(edge => edge.from == edge.to && edge.Length < edge.width);

            var degrees = new Dictionary<Node, int>();
            foreach (var edge in edges)
            {
                degrees.TryGetValue(edge.from, out int from);
                degrees[edge.from] = from + 1;
                degrees.TryGetValue(edge.to, out int to);
                degrees[edge.to] = to + 1;
            }

            bool IsStub(Edge edge, Node free, Node other)
            {
                return !free.boundary && degrees[free] == 1 && degrees[other] >= 3 && edge.Length < edge.width;
            }

            edges.RemoveAll(edge => IsStub(edge, edge.from, edge.to) || IsStub(edge, edge.to, edge.from));
        }

        /// <summary>Writes the graph. Node ids come from the lowest edge end at the node, so they only depend on the edges.</summary>
        private static void Publish(List<Edge> edges, IHeightProvider heights, StreetGraph graph)
        {
            var lowest = new Dictionary<Node, int>();
            var degrees = new Dictionary<Node, int>();
            foreach (var edge in edges)
            {
                Touch(lowest, degrees, edge.from, edge.id * 2);
                Touch(lowest, degrees, edge.to, edge.id * 2 + 1);
            }

            var published = new Dictionary<Node, StreetNode>();
            foreach (var pair in lowest)
            {
                var node = pair.Key;
                degrees.TryGetValue(node, out int degree);
                var streetNode = new StreetNode
                {
                    id = pair.Value,
                    position = Lift(node.point, heights),
                    kind = node.boundary ? NodeKind.BoundaryExit : degree <= 1 ? NodeKind.DeadEnd : NodeKind.Junction,
                };
                published.Add(node, streetNode);
                graph.nodes.Add(streetNode);
            }

            foreach (var edge in edges)
            {
                var streetEdge = new StreetEdge
                {
                    id = edge.id,
                    pathId = edge.pathId,
                    roadClass = edge.roadClass,
                    width = edge.width,
                    pavementWidth = edge.pavement,
                    fromNode = published[edge.from].id,
                    toNode = published[edge.to].id,
                };

                foreach (float2 point in edge.points)
                {
                    streetEdge.points.Add(Lift(point, heights));
                }

                streetEdge.points[0] = published[edge.from].position;
                streetEdge.points[^1] = published[edge.to].position;
                graph.edges.Add(streetEdge);
            }

            graph.nodes.Sort((a, b) => a.id.CompareTo(b.id));
            graph.edges.Sort((a, b) => a.id.CompareTo(b.id));
        }

        private static void Touch(Dictionary<Node, int> lowest, Dictionary<Node, int> degrees, Node node, int end)
        {
            lowest[node] = lowest.TryGetValue(node, out int current) ? math.min(current, end) : end;
            degrees.TryGetValue(node, out int degree);
            degrees[node] = degree + 1;
        }

        private static void AddEdge(Run run, float from, float to, Node a, Node b, ref int piece, List<Edge> edges)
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

            var points = run.Slice(from, to);
            points[0] = a.point;
            points[^1] = b.point;
            edges.Add(new Edge
            {
                id = RoadIds.EdgeId(run.path.id, piece++),
                pathId = run.path.id,
                roadClass = run.path.roadClass,
                width = run.width,
                pavement = run.pavement,
                from = a,
                to = b,
                points = points,
            });
        }

        private static float3 Lift(float2 point, IHeightProvider heights)
        {
            var position = new float3(point.x, 0f, point.y);
            position.y = heights.SampleHeight(position);
            return position;
        }

        /// <summary>Crossing or touch of AB and CD: t along AB and u along CD, both within [0, 1].</summary>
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
            const float lo = -TouchEpsilon;
            const float hi = 1f + TouchEpsilon;
            if (t < lo || t > hi || u < lo || u > hi)
            {
                return false;
            }

            t = math.saturate(t);
            u = math.saturate(u);
            return true;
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

        private sealed class Node
        {
            public float2 point;
            public bool crossing;
            public bool boundary;
            /// <summary>Half the widest road at the node: other nodes closer than this merge with it.</summary>
            public float reach;
            public Node mergedInto;

            public Node(float2 point, bool crossing)
            {
                this.point = point;
                this.crossing = crossing;
            }

            public Node Resolved => mergedInto ?? this;
        }

        private sealed class Edge
        {
            public int id;
            public int pathId;
            public RoadClass roadClass;
            public float width;
            public float pavement;
            public Node from;
            public Node to;
            public List<float2> points;

            public float Length
            {
                get
                {
                    float length = 0f;
                    for (int i = 1; i < points.Count; i++)
                    {
                        length += math.distance(points[i - 1], points[i]);
                    }

                    return length;
                }
            }
        }

        /// <summary>A piece of a path inside the area, with the crossings found along it.</summary>
        private sealed class Run
        {
            public readonly List<float2> points = new();
            public readonly List<Station> stations = new();
            public RoadPath path;
            public float width;
            public float pavement;
            public bool handDrawn;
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

            /// <summary>Point and unit direction at a distance along the run.</summary>
            public void Sample(float distance, out float2 point, out float2 direction)
            {
                int i = Segment(distance);
                float span = _cumulative[i] - _cumulative[i - 1];
                float t = span > 0f ? math.saturate((distance - _cumulative[i - 1]) / span) : 0f;
                point = math.lerp(points[i - 1], points[i], t);
                direction = math.normalizesafe(points[i] - points[i - 1]);
            }

            /// <summary>The polyline between two distances along the run.</summary>
            public List<float2> Slice(float from, float to)
            {
                Sample(from, out float2 start, out _);
                Sample(to, out float2 end, out _);
                var result = new List<float2> { start };
                for (int i = 1; i + 1 < points.Count; i++)
                {
                    if (_cumulative[i] > from && _cumulative[i] < to)
                    {
                        result.Add(points[i]);
                    }
                }

                result.Add(end);
                return result;
            }

            /// <summary>Index i of the segment (points[i - 1], points[i]) holding a distance.</summary>
            private int Segment(float distance)
            {
                for (int i = 1; i < points.Count; i++)
                {
                    if (distance <= _cumulative[i])
                    {
                        return i;
                    }
                }

                return points.Count - 1;
            }
        }
    }
}
