using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>Tolerances shared by the road geometry. Consts only.</summary>
    public static class RoadTolerance
    {
        /// <summary>Largest distance between a flattened road and its true curve.</summary>
        public const float ChordError = 0.02f;
        /// <summary>Flattened segments are no shorter than this (unless the curve is).</summary>
        public const float MinSegment = 0.25f;
        /// <summary>Flattened points are rounded to this grid (1 mm, as Clipper's precision).</summary>
        public const float Grid = 0.001f;
        /// <summary>Most pieces one curve segment is flattened into.</summary>
        public const int MaxPieces = 256;
    }

    /// <summary>
    /// Cubic Bézier curves through a road's knots. Corner knots meet with straight segments, Auto
    /// knots are smooth with tangents from their neighbours, Bezier knots use their own tangents
    /// (<see cref="RoadKnot.tangentOut"/>, and <see cref="RoadKnot.tangentIn"/> pointing back).
    /// Flattening uses a fixed number of pieces per segment worked out from the control points
    /// (Wang's bound), and rounds every point to 1 mm, so the result is identical on every machine.
    /// </summary>
    public static class RoadCurve
    {
        /// <summary>The four control points of segment <paramref name="index"/> (knot index to index + 1).</summary>
        public static void Segment(IReadOnlyList<RoadKnot> knots, int index, out float2 p0, out float2 p1, out float2 p2, out float2 p3)
        {
            p0 = knots[index].position.xz;
            p3 = knots[index + 1].position.xz;
            p1 = p0 + OutHandle(knots, index);
            p2 = p3 + InHandle(knots, index + 1);
        }

        /// <summary>True when the segment is a straight line (both ends are corners, or the handles lie on it).</summary>
        public static bool IsStraight(IReadOnlyList<RoadKnot> knots, int index)
        {
            Segment(knots, index, out float2 p0, out float2 p1, out float2 p2, out float2 p3);
            return OffLine(p0, p3, p1) < 1e-4f && OffLine(p0, p3, p2) < 1e-4f;
        }

        /// <summary>Offset from a knot to its outgoing handle.</summary>
        public static float2 OutHandle(IReadOnlyList<RoadKnot> knots, int index)
        {
            var knot = knots[index];
            float2 here = knot.position.xz;
            if (index + 1 >= knots.Count)
            {
                return float2.zero;
            }

            float2 next = knots[index + 1].position.xz;
            return knot.mode switch
            {
                KnotMode.Bezier => knot.tangentOut.xz,
                KnotMode.Auto => AutoDirection(knots, index) * (math.distance(here, next) / 3f),
                _ => (next - here) / 3f,
            };
        }

        /// <summary>Offset from a knot to its incoming handle (pointing back along the road).</summary>
        public static float2 InHandle(IReadOnlyList<RoadKnot> knots, int index)
        {
            var knot = knots[index];
            float2 here = knot.position.xz;
            if (index == 0)
            {
                return float2.zero;
            }

            float2 previous = knots[index - 1].position.xz;
            return knot.mode switch
            {
                KnotMode.Bezier => knot.tangentIn.xz,
                KnotMode.Auto => -AutoDirection(knots, index) * (math.distance(here, previous) / 3f),
                _ => (previous - here) / 3f,
            };
        }

        /// <summary>Direction of the road through an Auto knot: from its previous to its next neighbour.</summary>
        public static float2 AutoDirection(IReadOnlyList<RoadKnot> knots, int index)
        {
            float2 here = knots[index].position.xz;
            float2 previous = index > 0 ? knots[index - 1].position.xz : here;
            float2 next = index + 1 < knots.Count ? knots[index + 1].position.xz : here;
            return math.normalizesafe(next - previous);
        }

        public static float2 Evaluate(float2 p0, float2 p1, float2 p2, float2 p3, float t)
        {
            float u = 1f - t;
            return u * u * u * p0 + 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t * p3;
        }

        public static float2 Derivative(float2 p0, float2 p1, float2 p2, float2 p3, float t)
        {
            float u = 1f - t;
            return 3f * u * u * (p1 - p0) + 6f * u * t * (p2 - p1) + 3f * t * t * (p3 - p2);
        }

        public static float2 SecondDerivative(float2 p0, float2 p1, float2 p2, float2 p3, float t)
        {
            return 6f * (1f - t) * (p2 - 2f * p1 + p0) + 6f * t * (p3 - 2f * p2 + p1);
        }

        /// <summary>How many straight pieces segment <paramref name="index"/> is flattened into.</summary>
        public static int PieceCount(IReadOnlyList<RoadKnot> knots, int index)
        {
            Segment(knots, index, out float2 p0, out float2 p1, out float2 p2, out float2 p3);
            if (OffLine(p0, p3, p1) < 1e-4f && OffLine(p0, p3, p2) < 1e-4f)
            {
                return 1;
            }

            // Wang's bound for a cubic: n = sqrt(3 * 2 / 8 * M / error), M the largest second difference.
            float m = math.max(math.length(p0 - 2f * p1 + p2), math.length(p1 - 2f * p2 + p3));
            int n = (int)math.ceil(math.sqrt(0.75f * m / RoadTolerance.ChordError));
            float hull = math.distance(p0, p1) + math.distance(p1, p2) + math.distance(p2, p3);
            int byLength = math.max(1, (int)math.floor(hull / RoadTolerance.MinSegment));
            return math.clamp(math.min(n, byLength), 1, RoadTolerance.MaxPieces);
        }

        /// <summary>The road as a polyline on the XZ plane, every point on the 1 mm grid.</summary>
        public static List<float2> Flatten(IReadOnlyList<RoadKnot> knots)
        {
            var points = new List<float2>();
            if (knots.Count == 0)
            {
                return points;
            }

            Add(points, knots[0].position.xz);
            for (int i = 0; i + 1 < knots.Count; i++)
            {
                FlattenSegment(knots, i, points);
            }

            return points;
        }

        /// <summary>Appends segment <paramref name="index"/>'s points after its first one.</summary>
        public static void FlattenSegment(IReadOnlyList<RoadKnot> knots, int index, List<float2> output)
        {
            Segment(knots, index, out float2 p0, out float2 p1, out float2 p2, out float2 p3);
            int pieces = PieceCount(knots, index);
            for (int k = 1; k < pieces; k++)
            {
                Add(output, Evaluate(p0, p1, p2, p3, (float)k / pieces));
            }

            Add(output, p3);
        }

        /// <summary>
        /// The tightest radius along the curve (bends at Corner knots don't count), with the
        /// segment it is on. float.MaxValue when the road is straight.
        /// </summary>
        public static float MinRadius(IReadOnlyList<RoadKnot> knots, out int segment, out float2 at)
        {
            float best = float.MaxValue;
            segment = -1;
            at = float2.zero;
            const int samples = 24;
            for (int i = 0; i + 1 < knots.Count; i++)
            {
                if (IsStraight(knots, i))
                {
                    continue;
                }

                Segment(knots, i, out float2 p0, out float2 p1, out float2 p2, out float2 p3);
                for (int k = 0; k <= samples; k++)
                {
                    float t = (float)k / samples;
                    float2 d1 = Derivative(p0, p1, p2, p3, t);
                    float2 d2 = SecondDerivative(p0, p1, p2, p3, t);
                    float speed = math.length(d1);
                    if (speed < 1e-4f)
                    {
                        continue; // a cusp: the handles are folded back
                    }

                    float curvature = math.abs(d1.x * d2.y - d1.y * d2.x) / (speed * speed * speed);
                    float radius = curvature > 1e-6f ? 1f / curvature : float.MaxValue;
                    if (radius < best)
                    {
                        best = radius;
                        segment = i;
                        at = Evaluate(p0, p1, p2, p3, t);
                    }
                }
            }

            return best;
        }

        /// <summary>
        /// The tightest bend a road of this width and pavement can take before its kerbs fold:
        /// half the road plus the pavement.
        /// </summary>
        public static float TightestRadius(float width, float pavement)
        {
            return width * 0.5f + math.max(0f, pavement);
        }

        private static void Add(List<float2> points, float2 point)
        {
            float2 snapped = math.round(point / RoadTolerance.Grid) * RoadTolerance.Grid;
            if (points.Count == 0 || math.distancesq(points[^1], snapped) > 1e-10f)
            {
                points.Add(snapped);
            }
        }

        private static float OffLine(float2 a, float2 b, float2 p)
        {
            float2 ab = b - a;
            float length = math.length(ab);
            return length > 1e-6f ? math.abs(ab.x * (p - a).y - ab.y * (p - a).x) / length : math.distance(a, p);
        }
    }
}
