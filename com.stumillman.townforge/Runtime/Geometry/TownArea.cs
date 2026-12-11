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

        /// <summary>True if the polygon lies fully inside the area (no edge crossings, no hole inside it).</summary>
        public bool ContainsPolygon(IReadOnlyList<float2> polygon)
        {
            for (int i = 0; i < polygon.Count; i++)
            {
                if (!Contains(polygon[i]))
                {
                    return false;
                }
            }

            if (EdgesCross(polygon, _outer))
            {
                return false;
            }

            foreach (var hole in _holes)
            {
                if (EdgesCross(polygon, hole) || Polygon2D.Contains(polygon, hole[0]))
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
