using System.Collections.Generic;
using Clipper2Lib;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Lot cutting along block frontages (v2): any run of the block outline along one road,
    /// straight, bent or (later) curved. Optionally reserves a lot at each block corner where two
    /// roads meet, then walks the frontages (longest first), cutting lots at stations along the
    /// kerb with side lines along the local inward normal, each clipped to what is left of the block.
    /// On a straight frontage this cuts exactly what <see cref="EdgeLotSplitter"/> cut.
    /// </summary>
    public static class FrontageLotSplitter
    {
        private const float ParallelDot = 0.7f;
        private const float ProbeDepth = 0.25f;
        private const float RunGap = 0.05f;
        /// <summary>Side lines run this many row depths in; the row band then cuts the back.</summary>
        private const float SideReach = 2f;
        private const int DepthRays = 5;
        /// <summary>On the inside of a bend, rows are at most this share of the bend's radius deep (lots fan in).</summary>
        private const float InsideBendDepth = 0.5f;
        /// <summary>A lot on a bend spans at most this many times its picked width along the kerb.</summary>
        private const float MaxStretch = 2f;

        /// <summary>
        /// Cuts the block's lots. With <paramref name="cornerWidth"/>, a reserved corner lot is only as
        /// wide along its front road as that picker says (building-first), instead of the full depth of
        /// the crossing road's row.
        /// On a curved frontage a picked width is the lot's usable width: the narrower of its front and
        /// its width a building's depth in (the minimum lot depth), so a building of that width fits
        /// on either side of a bend.
        /// With <paramref name="maxWedgeGap"/> (terraces), where a lot on the inside of a bend is wider
        /// at the front than at the back by more than that, the row breaks for
        /// <paramref name="breakWidth"/> after it, so the gaps between buildings go into the breaks.
        /// </summary>
        public static void Split(LotSplitContext context, bool reserveCorners, LotWidthPicker pickWidth, LotWidthPicker cornerWidth = null,
            float maxWedgeGap = 0f, float breakWidth = 0f)
        {
            var block = context.Block;
            if (block.frontages.Count == 0)
            {
                // Blocks built by the v1 grid builder have road edges but no frontages.
                EdgeLotSplitter.Split(context, reserveCorners, pickWidth, cornerWidth);
                return;
            }

            var limits = context.Limits;
            var region = BlockGeometry.Buildable(block);
            var rows = new List<Row>(block.frontages.Count);
            foreach (var frontage in block.frontages)
            {
                rows.Add(new Row(context, frontage));
            }

            if (reserveCorners)
            {
                CutCorners(context, rows, cornerWidth, ref region);
            }

            // Longest first (outline index breaks ties), so lots line up along the long sides.
            var order = new List<Row>(rows);
            order.Sort((a, b) =>
            {
                int byLength = b.Kerb.Length.CompareTo(a.Kerb.Length);
                return byLength != 0 ? byLength : a.Frontage.startIndex.CompareTo(b.Frontage.startIndex);
            });

            var runs = new List<float2>();
            foreach (var row in order)
            {
                if (row.Depth < limits.minDepth)
                {
                    continue;
                }

                FreeRuns(row, region, runs);
                if (runs.Count == 0)
                {
                    continue;
                }

                // Per-frontage stream: the re-roll slot of the seed is used for the outline index.
                var rng = context.CreateRng(row.Frontage.startIndex + 1);
                foreach (var run in runs)
                {
                    float position = run.x;
                    float end = run.y;
                    while (end - position > 0.01f && pickWidth(ref rng, end - position, row.Depth, out float width))
                    {
                        width = math.clamp(width, 0.01f, end - position);
                        float next = row.Kerb.IsStraight ? position + width : row.Advance(position, width, end);
                        var cell = row.Cell(position, next);
                        float2 along = math.normalizesafe(row.Kerb.PointAt(next) - row.Kerb.PointAt(position), row.Kerb.DirectionAt(position));
                        float wedge = row.Kerb.IsStraight ? 0f : row.ChordAt(position, next, row.Pavement) - row.ChordAt(position, next, row.Reference);
                        float start = position;
                        position = next;
                        if (maxWedgeGap > 0f && wedge > maxWedgeGap)
                        {
                            position = math.min(end, position + breakWidth);
                        }

                        int id = context.AllocateId();
                        if (id < 0)
                        {
                            return;
                        }

                        var piece = EdgeLotSplitter.LargestPiece(ClipperUtil.Intersect(cell, region));
                        if (piece == null || piece.holes.Count > 0 || piece.area < limits.minArea)
                        {
                            continue;
                        }

                        region = ClipperUtil.Difference(region, new PathsD { ClipperUtil.ToPath(piece.outer) });
                        context.AddLot(id, piece.outer, along, row.Kerb.IsStraight ? width : next - start, row.Depth, false);
                    }
                }
            }
        }

        /// <summary>
        /// Lot depth for a frontage: half the block's reach from it when two rows fit back to back,
        /// otherwise all of it, capped at the max depth. A straight frontage measures the reach
        /// to the farthest outline point; a bent one takes the median of rays along its normals.
        /// </summary>
        public static float RowDepth(LotSplitContext context, PolylineMeasure kerb)
        {
            var outline = context.Outline;
            var limits = context.Limits;
            float reach = 0f;
            if (kerb.IsStraight)
            {
                float2 a = kerb.Points[0];
                float2 inward = kerb.NormalAt(0f);
                foreach (var point in outline)
                {
                    reach = math.max(reach, math.dot(point - a, inward));
                }
            }
            else
            {
                var reaches = new List<float>(DepthRays);
                var crossings = new List<float>();
                for (int i = 0; i < DepthRays; i++)
                {
                    float station = kerb.Length * (i + 0.5f) / DepthRays;
                    float2 normal = kerb.SmoothNormalAt(station, limits.minFrontage * 0.5f);
                    float2 origin = kerb.PointAt(station) + normal * 0.01f;
                    crossings.Clear();
                    Polygon2D.AddLineCrossings(outline, origin, normal, crossings);
                    float exit = float.MaxValue;
                    foreach (float t in crossings)
                    {
                        if (t > 0f)
                        {
                            exit = math.min(exit, t);
                        }
                    }

                    if (exit < float.MaxValue)
                    {
                        reaches.Add(exit + 0.01f);
                    }
                }

                reaches.Sort();
                reach = reaches.Count > 0 ? reaches[reaches.Count / 2] : 0f;
            }

            float depth = reach >= 2f * limits.minDepth ? reach * 0.5f : reach;
            depth = math.min(depth, limits.maxDepth);
            if (!kerb.IsStraight)
            {
                // On the inside of a bend the side lines converge: keep rows shallow enough to stay usable.
                float radius = InsideRadius(kerb, math.max(2f, limits.minFrontage * 0.5f));
                depth = math.min(depth, math.max(limits.minDepth, radius * InsideBendDepth));
            }

            return depth;
        }

        /// <summary>
        /// The tightest radius of the kerb where it turns towards the block (the block on the inside of
        /// the bend), from the turn of its smoothed direction over a window. float.MaxValue if none.
        /// </summary>
        private static float InsideRadius(PolylineMeasure kerb, float window)
        {
            float tightest = float.MaxValue;
            for (float station = window; station <= kerb.Length - window; station += window)
            {
                float2 before = math.normalizesafe(kerb.PointAt(station) - kerb.PointAt(station - window));
                float2 after = math.normalizesafe(kerb.PointAt(station + window) - kerb.PointAt(station));
                float turn = math.atan2(Polygon2D.Cross(before, after), math.dot(before, after));
                if (turn > 1e-3f)
                {
                    tightest = math.min(tightest, window / turn);
                }
            }

            return tightest;
        }

        /// <summary>
        /// One lot at each convex block corner where two frontages meet at a junction (round its
        /// fillet if it has one). It spans the depth of each row along the other road, so both rows
        /// end flush against it, and faces the longer frontage.
        /// </summary>
        private static void CutCorners(LotSplitContext context, List<Row> rows, LotWidthPicker cornerWidth, ref PathsD region)
        {
            var block = context.Block;
            var outline = context.Outline;
            var limits = context.Limits;
            int count = outline.Count;

            var corners = new List<(Row incoming, Row outgoing)>();
            for (int i = 0; i < rows.Count; i++)
            {
                var incoming = rows[(i - 1 + rows.Count) % rows.Count];
                var outgoing = rows[i];
                if (rows.Count > 1 && Meet(block, count, incoming.Frontage, outgoing.Frontage))
                {
                    corners.Add((incoming, outgoing));
                }
            }

            // In outline order of the corner, so random streams match the straight-edge splitter.
            corners.Sort((a, b) => a.outgoing.Frontage.startIndex.CompareTo(b.outgoing.Frontage.startIndex));

            foreach (var (incoming, outgoing) in corners)
            {
                if (incoming.Depth < limits.minDepth || outgoing.Depth < limits.minDepth)
                {
                    continue;
                }

                var kerbIn = incoming.Kerb;
                var kerbOut = outgoing.Kerb;
                float2 w = kerbIn.DirectionAt(kerbIn.Length);
                float2 u = kerbOut.DirectionAt(0f);
                if (math.abs(math.dot(u, w)) > ParallelDot || Polygon2D.Cross(w, u) <= 0f)
                {
                    continue; // nearly straight, or a concave corner
                }

                float lengthIn = kerbIn.Length;
                float lengthOut = kerbOut.Length;
                float spanOut = incoming.Depth; // along the outgoing road
                float spanIn = outgoing.Depth;  // back along the incoming road
                if (spanOut > lengthOut * 0.5f || spanIn > lengthIn * 0.5f)
                {
                    continue; // the frontage is too short to give a corner its own lot
                }

                bool facesOutgoing = lengthOut >= lengthIn;
                if (cornerWidth != null)
                {
                    // Corner streams come after the frontage streams (those use 1..count).
                    var rng = context.CreateRng(count + 1 + outgoing.Frontage.startIndex);
                    // The span starts at the crossing road's kerb, so its first stretch is that road's pavement.
                    float spanPavement = facesOutgoing ? incoming.Pavement : outgoing.Pavement;
                    float depthPavement = facesOutgoing ? outgoing.Pavement : incoming.Pavement;
                    float span = (facesOutgoing ? spanOut : spanIn) - spanPavement;
                    float depth = (facesOutgoing ? spanIn : spanOut) - depthPavement;
                    if (span > 0f && cornerWidth(ref rng, span, depth, out float width) && width > 0.01f && width < span)
                    {
                        width += spanPavement;
                        if (facesOutgoing)
                        {
                            spanOut = width;
                        }
                        else
                        {
                            spanIn = width;
                        }
                    }
                }

                var cell = CornerCell(context, incoming, outgoing, spanIn, spanOut);
                int id = context.AllocateId();
                if (id < 0)
                {
                    return;
                }

                var piece = EdgeLotSplitter.LargestPiece(ClipperUtil.Intersect(new PathsD { ClipperUtil.ToPath(cell) }, region));
                if (piece == null || piece.holes.Count > 0 || piece.area < limits.minArea)
                {
                    continue;
                }

                region = ClipperUtil.Difference(region, new PathsD { ClipperUtil.ToPath(piece.outer) });
                context.AddLot(id, piece.outer, facesOutgoing ? u : w, facesOutgoing ? spanOut : spanIn, facesOutgoing ? spanIn : spanOut, true);
            }
        }

        /// <summary>
        /// True when frontage <paramref name="b"/> follows <paramref name="a"/> round the outline: either
        /// straight on (their kerbs meet at a vertex, as at a square junction or where two roads leaving
        /// the town cross just outside it), or round a rounded corner of the junction they share.
        /// </summary>
        internal static bool Meet(Block block, int count, BlockFrontage a, BlockFrontage b)
        {
            int k = (a.startIndex + a.count) % count;
            if (k == b.startIndex)
            {
                return true;
            }

            for (int guard = 0; k != b.startIndex; guard++)
            {
                if (guard >= count || !block.roadEdges[k] || block.StreetAt(k) >= 0)
                {
                    return false;
                }

                k = (k + 1) % count;
            }

            return a.cornerNodeAfter >= 0 && a.cornerNodeAfter == b.cornerNodeBefore;
        }

        /// <summary>
        /// The corner lot before clipping: back along the incoming kerb, round the corner, along the
        /// outgoing kerb, then in to where the two rows' side lines meet.
        /// </summary>
        private static List<float2> CornerCell(LotSplitContext context, Row incoming, Row outgoing, float spanIn, float spanOut)
        {
            var outline = context.Outline;
            int count = outline.Count;
            var kerbIn = incoming.Kerb;
            var kerbOut = outgoing.Kerb;

            float2 start = kerbIn.PointAt(kerbIn.Length - spanIn);
            float2 end = kerbOut.PointAt(spanOut);
            float2 startNormal = kerbIn.NormalAt(kerbIn.Length - spanIn);
            float2 endNormal = kerbOut.NormalAt(spanOut);

            var cell = new List<float2>();
            var along = kerbIn.Slice(kerbIn.Length - spanIn, kerbIn.Length);
            cell.AddRange(along);

            // Round the corner: the outline vertices between the two frontages (none without a fillet).
            int k = (incoming.Frontage.startIndex + incoming.Frontage.count) % count;
            while (k != outgoing.Frontage.startIndex)
            {
                k = (k + 1) % count;
                cell.Add(outline[k]);
            }

            var away = kerbOut.Slice(0f, spanOut);
            for (int i = 1; i < away.Count; i++)
            {
                cell.Add(away[i]);
            }

            // Inner corner where the two side lines meet; fall back to the parallelogram corner.
            float denominator = Polygon2D.Cross(endNormal, startNormal);
            float2 inner = end + endNormal * spanIn;
            if (math.abs(denominator) > 1e-4f)
            {
                float t = Polygon2D.Cross(start - end, startNormal) / denominator;
                if (t > 0f && t < SideReach * math.max(spanIn, spanOut))
                {
                    inner = end + endNormal * t;
                }
            }

            cell.Add(inner);
            if (math.distancesq(cell[0], cell[^1]) < 1e-10f)
            {
                cell.RemoveAt(cell.Count - 1);
            }

            return cell;
        }

        /// <summary>The stretches of a frontage whose strip just inside the pavement is still free, as (start, end) stations.</summary>
        private static void FreeRuns(Row row, PathsD region, List<float2> runs)
        {
            runs.Clear();
            var kerb = row.Kerb;
            var points = kerb.Points;
            for (int s = 0; s + 1 < points.Count; s++)
            {
                float2 a0 = points[s];
                float2 b0 = points[s + 1];
                float length = math.distance(a0, b0);
                if (length < 1e-4f)
                {
                    continue;
                }

                float2 along = (b0 - a0) / length;
                float2 inward = new float2(-along.y, along.x);
                float2 a = a0 + inward * row.Pavement;
                var strip = new List<float2>
                {
                    a,
                    a + along * length,
                    a + along * length + inward * ProbeDepth,
                    a + inward * ProbeDepth,
                };

                float start = float.MaxValue;
                float end = float.MinValue;
                foreach (var piece in ClipperUtil.Intersect(new PathsD { ClipperUtil.ToPath(strip) }, region))
                {
                    if (piece.area < ProbeDepth * 0.1f)
                    {
                        continue;
                    }

                    foreach (var point in piece.outer)
                    {
                        float t = math.dot(point - a, along);
                        start = math.min(start, t);
                        end = math.max(end, t);
                    }
                }

                start = math.max(0f, start);
                end = math.min(length, end);
                if (end - start <= 0.01f)
                {
                    continue;
                }

                float offset = kerb.StationOfVertex(s);
                float2 run = new float2(offset + start, offset + end);
                if (runs.Count > 0 && run.x - runs[^1].y <= RunGap)
                {
                    runs[^1] = new float2(runs[^1].x, run.y);
                }
                else
                {
                    runs.Add(run);
                }
            }
        }

        /// <summary>One frontage being filled: its kerb line, pavement and row depth.</summary>
        private sealed class Row
        {
            private PathsD _band;

            public Row(LotSplitContext context, BlockFrontage frontage)
            {
                Frontage = frontage;
                var outline = context.Outline;
                var points = new List<float2>(frontage.count + 1);
                for (int i = 0; i <= frontage.count; i++)
                {
                    points.Add(outline[(frontage.startIndex + i) % outline.Count]);
                }

                Kerb = new PolylineMeasure(points);
                Pavement = math.max(0f, context.Block.PavementAt(frontage.startIndex));
                Depth = RowDepth(context, Kerb);
                Window = context.Limits.minFrontage * 0.5f;
                Reference = math.min(Depth, Pavement + context.Limits.minDepth);
            }

            public BlockFrontage Frontage { get; }
            public PolylineMeasure Kerb { get; }
            public float Pavement { get; }
            public float Depth { get; }
            /// <summary>Depth from the kerb at which a curved lot's usable width is measured: about a building's depth in.</summary>
            public float Reference { get; }
            private float Window { get; }

            /// <summary>Straight distance between the side lines from two stations, <paramref name="depth"/> in from the kerb.</summary>
            public float ChordAt(float from, float to, float depth)
            {
                float2 a = Kerb.PointAt(from) + Kerb.SmoothNormalAt(from, Window) * depth;
                float2 b = Kerb.PointAt(to) + Kerb.SmoothNormalAt(to, Window) * depth;
                return math.distance(a, b);
            }

            /// <summary>
            /// The station a lot starting at <paramref name="from"/> must reach so it is
            /// <paramref name="width"/> wide both at its front (behind the pavement) and a building's
            /// depth in, whichever is narrower: further along on the inside of a bend, less on the
            /// outside. At most <see cref="MaxStretch"/> times the width along the kerb.
            /// </summary>
            public float Advance(float from, float width, float limit)
            {
                limit = math.min(limit, from + width * MaxStretch);
                float to = math.min(limit, from + width);
                for (int i = 0; i < 6; i++)
                {
                    float usable = math.min(ChordAt(from, to, Pavement), ChordAt(from, to, Reference));
                    if (usable < 1e-3f || math.abs(usable - width) < 0.005f)
                    {
                        break;
                    }

                    to = math.min(limit, from + (to - from) * width / usable);
                    if (to >= limit)
                    {
                        break;
                    }
                }

                return to;
            }

            /// <summary>
            /// The lot cell between two stations, before clipping to the block. On a straight
            /// frontage a rectangle as deep as the row; on a bent one the side lines run along the
            /// smoothed normals and the back is the row band (within one row depth of the kerb).
            /// </summary>
            public PathsD Cell(float from, float to)
            {
                float2 p0 = Kerb.PointAt(from);
                float2 p1 = Kerb.PointAt(to);
                if (Kerb.IsStraight)
                {
                    float2 inward = Kerb.NormalAt(from);
                    return new PathsD
                    {
                        ClipperUtil.ToPath(new List<float2> { p0, p1, p1 + inward * Depth, p0 + inward * Depth }),
                    };
                }

                var cell = Kerb.Slice(from, to);
                cell.Add(p1 + Kerb.SmoothNormalAt(to, Window) * (Depth * SideReach));
                cell.Add(p0 + Kerb.SmoothNormalAt(from, Window) * (Depth * SideReach));

                // Side lines that cross (inside a bend) make a bow tie: keep only the positive part.
                _band ??= Clipper.InflatePaths(new PathsD { ClipperUtil.ToPath(Kerb.Points) }, Depth, JoinType.Round, EndType.Butt,
                    2.0, ClipperUtil.Precision);
                return Clipper.Intersect(new PathsD { ClipperUtil.ToPath(cell) }, _band, FillRule.Positive, ClipperUtil.Precision);
            }
        }
    }
}
