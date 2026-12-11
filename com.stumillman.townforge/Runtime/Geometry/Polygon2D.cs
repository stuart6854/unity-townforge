using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>
    /// 2D polygon helpers on the XZ plane (x = world X, y = world Z).
    /// Polygons may be convex or concave; they must not self-intersect.
    /// </summary>
    public static class Polygon2D
    {
        public static float Cross(float2 a, float2 b)
        {
            return a.x * b.y - a.y * b.x;
        }

        /// <summary>Positive for counter-clockwise polygons (seen from above).</summary>
        public static float SignedArea(IReadOnlyList<float2> points)
        {
            float area = 0f;
            for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
            {
                area += Cross(points[j], points[i]);
            }

            return area * 0.5f;
        }

        /// <summary>Even-odd point-in-polygon test.</summary>
        public static bool Contains(IReadOnlyList<float2> polygon, float2 point)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                float2 a = polygon[i];
                float2 b = polygon[j];
                if ((a.y > point.y) != (b.y > point.y))
                {
                    float x = (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x;
                    if (point.x < x)
                    {
                        inside = !inside;
                    }
                }
            }

            return inside;
        }

        /// <summary>True if segments AB and CD cross at a point inside both (touching ends and parallel overlap don't count).</summary>
        public static bool SegmentsCross(float2 a, float2 b, float2 c, float2 d)
        {
            float2 r = b - a;
            float2 s = d - c;
            float denominator = Cross(r, s);
            if (math.abs(denominator) < 1e-6f)
            {
                return false;
            }

            float2 ac = c - a;
            float t = Cross(ac, s) / denominator;
            float u = Cross(ac, r) / denominator;
            return t > 1e-5f && t < 1f - 1e-5f && u > 1e-5f && u < 1f - 1e-5f;
        }

        /// <summary>
        /// Adds the parameter t of every point where the infinite line origin + t * direction
        /// crosses an edge of the polygon.
        /// Each vertex is classified once as left or right of the line, and an edge counts only
        /// when its ends are on different sides. A line through a vertex is therefore never missed,
        /// and edges lying along the line are ignored consistently.
        /// </summary>
        public static void AddLineCrossings(IReadOnlyList<float2> polygon, float2 origin, float2 direction, List<float> results)
        {
            float lengthSq = math.lengthsq(direction);
            if (lengthSq < 1e-12f)
            {
                return;
            }

            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                float2 a = polygon[j];
                float2 b = polygon[i];
                float sideA = Cross(direction, a - origin);
                float sideB = Cross(direction, b - origin);
                if (sideA >= 0f == sideB >= 0f)
                {
                    continue;
                }

                float2 hit = a + (b - a) * (sideA / (sideA - sideB));
                results.Add(math.dot(hit - origin, direction) / lengthSq);
            }
        }

        public static float2 Centroid(IReadOnlyList<float2> points)
        {
            float2 sum = float2.zero;
            for (int i = 0; i < points.Count; i++)
            {
                sum += points[i];
            }

            return points.Count > 0 ? sum / points.Count : float2.zero;
        }
    }
}
