using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>
    /// The buildable area: the bounds polygon minus every ignore area (treated as holes).
    /// Built from the state at the start of a stage; not serialized.
    /// </summary>
    public sealed class TownArea
    {
        private readonly List<float2> _outer;
        private readonly List<List<float2>> _holes = new();
        private readonly List<float> _crossings = new();
        private readonly List<float2> _shrunk = new();

        public TownArea(IEnumerable<float2> outer, IEnumerable<IEnumerable<float2>> holes = null)
        {
            _outer = new List<float2>(outer);
            if (holes == null)
            {
                return;
            }

            foreach (var hole in holes)
            {
                var points = new List<float2>(hole);
                if (points.Count >= 3)
                {
                    _holes.Add(points);
                }
            }
        }

        public static TownArea FromState(TownGenerationState state)
        {
            var holes = new List<IEnumerable<float2>>();
            foreach (var area in state.ignoreAreas)
            {
                if (area != null && area.IsValid)
                {
                    holes.Add(area.points);
                }
            }

            return new TownArea(state.bounds != null ? state.bounds.points : new List<float2>(), holes);
        }

        public bool IsValid => _outer.Count >= 3 && math.abs(Polygon2D.SignedArea(_outer)) > 1e-3f;

        public bool Contains(float2 point)
        {
            if (!Polygon2D.Contains(_outer, point))
            {
                return false;
            }

            foreach (var hole in _holes)
            {
                if (Polygon2D.Contains(hole, point))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// True if the polygon lies fully inside the area (no edge crossings, no area vertex inside it).
        /// The polygon is shrunk by <paramref name="tolerance"/> towards its centroid first, so a
        /// polygon touching the boundary counts as inside on every side.
        /// </summary>
        public bool ContainsPolygon(IReadOnlyList<float2> polygon, float tolerance = 0.01f)
        {
            if (polygon.Count < 3)
            {
                return false;
            }

            float2 centre = Polygon2D.Centroid(polygon);
            _shrunk.Clear();
            for (int i = 0; i < polygon.Count; i++)
            {
                float2 toCentre = centre - polygon[i];
                float distance = math.length(toCentre);
                _shrunk.Add(distance > tolerance ? polygon[i] + toCentre / distance * tolerance : centre);
            }

            for (int i = 0; i < _shrunk.Count; i++)
            {
                if (!Contains(_shrunk[i]))
                {
                    return false;
                }
            }

            if (EdgesCross(_shrunk, _outer) || AnyVertexInside(_outer, _shrunk))
            {
                return false;
            }

            foreach (var hole in _holes)
            {
                if (EdgesCross(_shrunk, hole) || AnyVertexInside(hole, _shrunk))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Extents of the outer polygon projected onto two axes (x = along axisU, y = along axisV).</summary>
        public void GetProjectedBounds(float2 axisU, float2 axisV, out float2 min, out float2 max)
        {
            min = new float2(float.MaxValue);
            max = new float2(float.MinValue);
            foreach (var point in _outer)
            {
                var projected = new float2(math.dot(point, axisU), math.dot(point, axisV));
                min = math.min(min, projected);
                max = math.max(max, projected);
            }
        }

        /// <summary>
        /// Clips the line origin + t * direction (t in [tMin, tMax]) to the area.
        /// Writes the inside intervals as (start t, end t), in increasing order.
        /// </summary>
        public void ClipLine(float2 origin, float2 direction, float tMin, float tMax, List<float2> intervals)
        {
            intervals.Clear();
            _crossings.Clear();
            _crossings.Add(tMin);
            _crossings.Add(tMax);
            Polygon2D.AddLineCrossings(_outer, origin, direction, _crossings);
            foreach (var hole in _holes)
            {
                Polygon2D.AddLineCrossings(hole, origin, direction, _crossings);
            }

            _crossings.Sort();
            for (int k = 0; k + 1 < _crossings.Count; k++)
            {
                float a = math.max(_crossings[k], tMin);
                float b = math.min(_crossings[k + 1], tMax);
                if (b - a < 1e-4f)
                {
                    continue;
                }

                if (!Contains(origin + direction * ((a + b) * 0.5f)))
                {
                    continue;
                }

                int last = intervals.Count - 1;
                if (last >= 0 && math.abs(intervals[last].y - a) < 1e-4f)
                {
                    intervals[last] = new float2(intervals[last].x, b);
                }
                else
                {
                    intervals.Add(new float2(a, b));
                }
            }
        }

        /// <summary>
        /// Adds where segment AB crosses the area's boundary (outer ring and holes), as fractions
        /// of AB strictly between 0 and 1. Unsorted.
        /// </summary>
        public void AddSegmentCrossings(float2 a, float2 b, List<float> results)
        {
            _crossings.Clear();
            Polygon2D.AddLineCrossings(_outer, a, b - a, _crossings);
            foreach (var hole in _holes)
            {
                Polygon2D.AddLineCrossings(hole, a, b - a, _crossings);
            }

            foreach (float t in _crossings)
            {
                if (t > 0f && t < 1f)
                {
                    results.Add(t);
                }
            }
        }

        /// <summary>Direction of the boundary edge (outer ring or hole) nearest to a point.</summary>
        public float2 NearestBoundaryDirection(float2 point)
        {
            float best = float.MaxValue;
            float2 direction = new float2(1f, 0f);
            Nearest(_outer, point, ref best, ref direction);
            foreach (var hole in _holes)
            {
                Nearest(hole, point, ref best, ref direction);
            }

            return direction;
        }

        private static void Nearest(List<float2> ring, float2 point, ref float best, ref float2 direction)
        {
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                float2 a = ring[j];
                float2 edge = ring[i] - a;
                float lengthSq = math.lengthsq(edge);
                if (lengthSq < 1e-10f)
                {
                    continue;
                }

                float t = math.saturate(math.dot(point - a, edge) / lengthSq);
                float distance = math.distancesq(point, a + edge * t);
                if (distance < best)
                {
                    best = distance;
                    direction = edge / math.sqrt(lengthSq);
                }
            }
        }

        /// <summary>True if any vertex of <paramref name="points"/> lies inside <paramref name="polygon"/>.</summary>
        private static bool AnyVertexInside(IReadOnlyList<float2> points, IReadOnlyList<float2> polygon)
        {
            for (int i = 0; i < points.Count; i++)
            {
                if (Polygon2D.Contains(polygon, points[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool EdgesCross(IReadOnlyList<float2> a, IReadOnlyList<float2> b)
        {
            for (int i = 0, j = a.Count - 1; i < a.Count; j = i++)
            {
                for (int k = 0, l = b.Count - 1; k < b.Count; l = k++)
                {
                    if (Polygon2D.SegmentsCross(a[j], a[i], b[l], b[k]))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
