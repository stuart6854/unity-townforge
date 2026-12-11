using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>
    /// An open polyline on the XZ plane measured by plan arc length ("stations"): points,
    /// directions and normals at a distance along it, and the part between two distances.
    /// The normal is to the left of the direction, which is inside a counter-clockwise outline.
    /// </summary>
    public sealed class PolylineMeasure
    {
        private readonly List<float2> _points;
        private readonly float[] _cumulative;

        public PolylineMeasure(IReadOnlyList<float2> points)
        {
            _points = new List<float2>(points.Count);
            foreach (var point in points)
            {
                if (_points.Count == 0 || math.distancesq(_points[^1], point) > 1e-10f)
                {
                    _points.Add(point);
                }
            }

            _cumulative = new float[_points.Count];
            for (int i = 1; i < _points.Count; i++)
            {
                _cumulative[i] = _cumulative[i - 1] + math.distance(_points[i - 1], _points[i]);
            }
        }

        public IReadOnlyList<float2> Points => _points;

        public float Length => _cumulative.Length > 0 ? _cumulative[^1] : 0f;

        /// <summary>True for a single straight segment.</summary>
        public bool IsStraight => _points.Count == 2;

        public float2 PointAt(float distance)
        {
            if (_points.Count == 1)
            {
                return _points[0];
            }

            int i = Segment(distance);
            float span = _cumulative[i] - _cumulative[i - 1];
            float t = span > 0f ? math.saturate((distance - _cumulative[i - 1]) / span) : 0f;
            return math.lerp(_points[i - 1], _points[i], t);
        }

        /// <summary>Unit direction of the segment holding <paramref name="distance"/>.</summary>
        public float2 DirectionAt(float distance)
        {
            if (_points.Count < 2)
            {
                return new float2(1f, 0f);
            }

            int i = Segment(distance);
            return math.normalizesafe(_points[i] - _points[i - 1], new float2(1f, 0f));
        }

        /// <summary>Unit normal (left of the direction) of the segment holding <paramref name="distance"/>.</summary>
        public float2 NormalAt(float distance)
        {
            float2 direction = DirectionAt(distance);
            return new float2(-direction.y, direction.x);
        }

        /// <summary>
        /// Normal averaged over <paramref name="window"/> metres centred on the station, so side
        /// lines don't jitter with the facets of a flattened curve.
        /// </summary>
        public float2 SmoothNormalAt(float distance, float window)
        {
            float from = math.max(0f, distance - window * 0.5f);
            float to = math.min(Length, distance + window * 0.5f);
            float2 sum = float2.zero;
            for (int i = 1; i < _points.Count; i++)
            {
                float overlap = math.min(to, _cumulative[i]) - math.max(from, _cumulative[i - 1]);
                if (overlap > 0f)
                {
                    sum += math.normalizesafe(_points[i] - _points[i - 1]) * overlap;
                }
            }

            float2 direction = math.lengthsq(sum) > 1e-12f ? math.normalize(sum) : DirectionAt(distance);
            return new float2(-direction.y, direction.x);
        }

        /// <summary>The polyline between two stations, both ends included.</summary>
        public List<float2> Slice(float from, float to)
        {
            var result = new List<float2> { PointAt(from) };
            for (int i = 1; i + 1 < _points.Count; i++)
            {
                if (_cumulative[i] > from && _cumulative[i] < to)
                {
                    result.Add(_points[i]);
                }
            }

            result.Add(PointAt(to));
            return result;
        }

        /// <summary>Station of segment <paramref name="segment"/>'s start.</summary>
        public float StationOfVertex(int vertex)
        {
            return _cumulative[math.clamp(vertex, 0, _cumulative.Length - 1)];
        }

        public int SegmentCount => math.max(0, _points.Count - 1);

        /// <summary>Station of the point on the line nearest <paramref name="point"/>, and how far away it is.</summary>
        public float Project(float2 point, out float distance)
        {
            float best = float.MaxValue;
            float station = 0f;
            for (int i = 0; i + 1 < _points.Count; i++)
            {
                float2 a = _points[i];
                float2 ab = _points[i + 1] - a;
                float lengthSq = math.lengthsq(ab);
                float t = lengthSq > 1e-12f ? math.saturate(math.dot(point - a, ab) / lengthSq) : 0f;
                float d = math.distance(point, a + ab * t);
                if (d < best)
                {
                    best = d;
                    station = _cumulative[i] + t * math.sqrt(lengthSq);
                }
            }

            distance = _points.Count == 1 ? math.distance(point, _points[0]) : best;
            return station;
        }

        /// <summary>Index i of the segment (points[i - 1], points[i]) holding a distance.</summary>
        private int Segment(float distance)
        {
            for (int i = 1; i < _points.Count; i++)
            {
                if (distance <= _cumulative[i])
                {
                    return i;
                }
            }

            return _points.Count - 1;
        }
    }
}
