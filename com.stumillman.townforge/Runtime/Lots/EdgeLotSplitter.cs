using System.Collections.Generic;
using Clipper2Lib;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Picks the frontage width of the next lot along a street edge.
    /// <paramref name="remaining"/> is the free length left on the edge, <paramref name="depth"/> the
    /// row depth. Return false to stop filling this edge.
    /// </summary>
    public delegate bool LotWidthPicker(ref Random rng, float remaining, float depth, out float width);

    /// <summary>
    /// Shared lot cutting for strategies that line lots up along road edges. Optionally reserves
    /// a corner lot where two crossing roads meet, then walks the road edges (longest first),
    /// cutting lots at right angles to the road and clipping each one to what is left of the block.
    /// </summary>
    public static class EdgeLotSplitter
    {
        private const float ParallelDot = 0.7f;
        private const float OnEdgeTolerance = 0.05f;
        private const float ProbeDepth = 0.25f;

        /// <summary>
        /// Cuts the block's lots. With <paramref name="cornerWidth"/>, a reserved corner lot is only as
        /// wide along its front road as that picker says (building-first), instead of the full depth of
        /// the crossing road's row; the rest of that stretch goes to the front road's next lots.
        /// </summary>
        public static void Split(LotSplitContext context, bool reserveCorners, LotWidthPicker pickWidth, LotWidthPicker cornerWidth = null)
        {
            var outline = context.Outline;
            var block = context.Block;
            var limits = context.Limits;

            // What is left of the block (minus its pavement) to cut lots from.
            var region = BlockGeometry.Buildable(block);
            float pavement = math.max(0f, block.pavementWidth);

            var depths = new float[outline.Count];
            for (int k = 0; k < outline.Count; k++)
            {
                depths[k] = IsRoad(block, k) ? RowDepth(outline, k, limits) : 0f;
            }

            if (reserveCorners)
            {
                CutCorners(context, depths, cornerWidth, ref region);
            }

            // Road edges, longest first (index breaks ties), so lots line up along the long sides.
            var edges = new List<int>();
            for (int k = 0; k < outline.Count; k++)
            {
                if (IsRoad(block, k))
                {
                    edges.Add(k);
                }
            }

            edges.Sort((a, b) =>
            {
                int byLength = EdgeLength(outline, b).CompareTo(EdgeLength(outline, a));
                return byLength != 0 ? byLength : a.CompareTo(b);
            });

            var quad = new List<float2>(4);
            foreach (int edge in edges)
            {
                float depth = depths[edge];
                if (depth < limits.minDepth)
                {
                    continue;
                }

                float2 a = outline[edge];
                float2 b = outline[(edge + 1) % outline.Count];
                float length = math.distance(a, b);
                float2 along = (b - a) / length;
                // Outline is counter-clockwise, so the inside is to the left of each edge.
                float2 inward = new float2(-along.y, along.x);

                // Only fill the part of the edge that is still free (corners may be taken).
                if (!FreeInterval(region, a + inward * pavement, along, inward, length, out float start, out float end))
                {
                    continue;
                }

                // Per-edge stream: the re-roll slot of the seed is used for the edge index.
                var rng = context.CreateRng(edge + 1);
                float position = start;
                while (end - position > 0.01f && pickWidth(ref rng, end - position, depth, out float width))
                {
                    width = math.clamp(width, 0.01f, end - position);
                    quad.Clear();
                    quad.Add(a + along * position);
                    quad.Add(a + along * (position + width));
                    quad.Add(a + along * (position + width) + inward * depth);
                    quad.Add(a + along * position + inward * depth);
                    position += width;

                    int id = context.AllocateId();
                    if (id < 0)
                    {
                        return;
                    }

                    var piece = LargestPiece(ClipperUtil.Intersect(new PathsD { ClipperUtil.ToPath(quad) }, region));
                    if (piece == null || piece.holes.Count > 0 || piece.area < limits.minArea)
                    {
                        continue;
                    }

                    region = ClipperUtil.Difference(region, new PathsD { ClipperUtil.ToPath(piece.outer) });
                    bool corner = TouchesCrossingRoad(piece.outer, outline, block.roadEdges, along, pavement);
                    context.AddLot(id, piece.outer, along, width, depth, corner);
                }
            }
        }

        /// <summary>Picks a random width in the frontage range; the last lot on an edge takes the remainder.</summary>
        public static bool PickRandomWidth(ref Random rng, LotLimits limits, float remaining, out float width)
        {
            if (remaining < limits.minFrontage)
            {
                width = 0f;
                return false;
            }

            width = rng.NextFloat(limits.minFrontage, limits.maxFrontage);
            if (remaining - width < limits.minFrontage)
            {
                // The rest would be too narrow for a lot of its own. Take all of it if that stays
                // within the max, otherwise split it into two equal lots (each at least the min).
                width = remaining <= limits.maxFrontage || remaining < 2f * limits.minFrontage ? remaining : remaining * 0.5f;
            }

            return true;
        }

        /// <summary>
        /// How deep lots along this edge go: half the block's reach from the edge when two rows fit
        /// back to back, otherwise all of it, capped at the max depth.
        /// </summary>
        public static float RowDepth(List<float2> outline, int edge, LotLimits limits)
        {
            float2 a = outline[edge];
            float2 b = outline[(edge + 1) % outline.Count];
            float2 along = math.normalizesafe(b - a);
            float2 inward = new float2(-along.y, along.x);

            float reach = 0f;
            foreach (var point in outline)
            {
                reach = math.max(reach, math.dot(point - a, inward));
            }

            float depth = reach >= 2f * limits.minDepth ? reach * 0.5f : reach;
            return math.min(depth, limits.maxDepth);
        }

        public static float EdgeLength(List<float2> outline, int edge)
        {
            return math.distance(outline[edge], outline[(edge + 1) % outline.Count]);
        }

        public static PolygonShape LargestPiece(List<PolygonShape> pieces)
        {
            PolygonShape best = null;
            foreach (var piece in pieces)
            {
                if (best == null || piece.area > best.area)
                {
                    best = piece;
                }
            }

            return best;
        }

        /// <summary>
        /// True when an edge of the lot lies along a road edge of the block that isn't parallel to its
        /// frontage, <paramref name="pavement"/> metres in from the kerb.
        /// </summary>
        public static bool TouchesCrossingRoad(List<float2> lot, List<float2> block, List<bool> roadEdges, float2 along, float pavement = 0f)
        {
            for (int k = 0; k < block.Count && k < roadEdges.Count; k++)
            {
                if (!roadEdges[k])
                {
                    continue;
                }

                float2 c = block[k];
                float2 d = block[(k + 1) % block.Count];
                float2 direction = math.normalizesafe(d - c);
                if (math.abs(math.dot(direction, along)) > ParallelDot)
                {
                    continue; // the frontage road, or the one behind
                }

                for (int i = 0; i < lot.Count; i++)
                {
                    float2 p = lot[i];
                    float2 q = lot[(i + 1) % lot.Count];
                    if (math.distancesq(p, q) > 0.25f &&
                        math.abs(DistanceToSegment(p, c, d) - pavement) < OnEdgeTolerance &&
                        math.abs(DistanceToSegment(q, c, d) - pavement) < OnEdgeTolerance)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsRoad(Block block, int edge)
        {
            return edge < block.roadEdges.Count && block.roadEdges[edge];
        }

        /// <summary>
        /// One lot at each convex corner where two crossing road edges meet. It spans the depth of
        /// each row along the other road, so both rows end flush against it, and faces the longer road.
        /// </summary>
        private static void CutCorners(LotSplitContext context, float[] depths, LotWidthPicker cornerWidth, ref PathsD region)
        {
            var outline = context.Outline;
            var limits = context.Limits;
            int count = outline.Count;
            var quad = new List<float2>(4);

            for (int i = 0; i < count; i++)
            {
                int incoming = (i - 1 + count) % count;
                int outgoing = i;
                if (depths[incoming] < limits.minDepth || depths[outgoing] < limits.minDepth)
                {
                    continue;
                }

                float2 v = outline[i];
                float2 w = math.normalizesafe(v - outline[incoming]);
                float2 u = math.normalizesafe(outline[(i + 1) % count] - v);
                if (math.abs(math.dot(u, w)) > ParallelDot || Polygon2D.Cross(w, u) <= 0f)
                {
                    continue; // nearly straight, or a concave corner
                }

                float lengthIn = EdgeLength(outline, incoming);
                float lengthOut = EdgeLength(outline, outgoing);
                float spanOut = depths[incoming]; // along the outgoing road
                float spanIn = depths[outgoing];  // back along the incoming road
                if (spanOut > lengthOut * 0.5f || spanIn > lengthIn * 0.5f)
                {
                    continue; // the edge is too short to give a corner its own lot
                }

                // The lot fronts the longer road. Building-first: its width along that road comes
                // from the picker, at most the crossing row's depth.
                bool facesOutgoing = lengthOut >= lengthIn;
                if (cornerWidth != null)
                {
                    // Corner streams come after the edge streams (edges use 1..count).
                    var rng = context.CreateRng(count + 1 + i);
                    // Spans run from the road edge, so the first stretch of each is pavement.
                    float pavement = math.max(0f, context.Block.pavementWidth);
                    float span = (facesOutgoing ? spanOut : spanIn) - pavement;
                    float depth = (facesOutgoing ? spanIn : spanOut) - pavement;
                    if (span > 0f && cornerWidth(ref rng, span, depth, out float width) && width > 0.01f && width < span)
                    {
                        width += pavement;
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

                quad.Clear();
                quad.Add(v);
                quad.Add(v + u * spanOut);
                quad.Add(v + u * spanOut - w * spanIn);
                quad.Add(v - w * spanIn);

                int id = context.AllocateId();
                if (id < 0)
                {
                    return;
                }

                var piece = LargestPiece(ClipperUtil.Intersect(new PathsD { ClipperUtil.ToPath(quad) }, region));
                if (piece == null || piece.holes.Count > 0 || piece.area < limits.minArea)
                {
                    continue;
                }

                region = ClipperUtil.Difference(region, new PathsD { ClipperUtil.ToPath(piece.outer) });
                context.AddLot(id, piece.outer, facesOutgoing ? u : w, facesOutgoing ? spanOut : spanIn, facesOutgoing ? spanIn : spanOut, true);
            }
        }

        /// <summary>The span of the edge whose strip just inside the block is still part of the region.</summary>
        private static bool FreeInterval(PathsD region, float2 a, float2 along, float2 inward, float length, out float start, out float end)
        {
            var strip = new List<float2>
            {
                a,
                a + along * length,
                a + along * length + inward * ProbeDepth,
                a + inward * ProbeDepth,
            };

            start = float.MaxValue;
            end = float.MinValue;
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
            return end - start > 0.01f;
        }

        private static float DistanceToSegment(float2 point, float2 a, float2 b)
        {
            float2 ab = b - a;
            float lengthSq = math.lengthsq(ab);
            float t = lengthSq > 0f ? math.saturate(math.dot(point - a, ab) / lengthSq) : 0f;
            return math.distance(point, a + ab * t);
        }
    }
}
