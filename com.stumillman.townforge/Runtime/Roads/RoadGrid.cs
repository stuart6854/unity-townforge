using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>
    /// The grid the grid road stage used, kept so the grid lot stage can find blocks.
    /// Grid space (u, v) is the XZ plane rotated by <see cref="yawDegrees"/>.
    /// </summary>
    [Serializable]
    public class RoadGrid
    {
        public float yawDegrees;
        public float roadWidth;
        /// <summary>Extents of the town bounds in grid space.</summary>
        public float2 min;
        public float2 max;
        /// <summary>u positions of the roads running along v.</summary>
        public List<float> uLines = new();
        /// <summary>v positions of the roads running along u.</summary>
        public List<float> vLines = new();

        /// <summary>Grid u axis on the XZ plane (local +X rotated by yaw).</summary>
        public float2 AxisU
        {
            get
            {
                math.sincos(math.radians(yawDegrees), out float sin, out float cos);
                return new float2(cos, -sin);
            }
        }

        /// <summary>Grid v axis on the XZ plane (local +Z rotated by yaw).</summary>
        public float2 AxisV
        {
            get
            {
                math.sincos(math.radians(yawDegrees), out float sin, out float cos);
                return new float2(sin, cos);
            }
        }

        public float2 ToPlane(float u, float v)
        {
            return AxisU * u + AxisV * v;
        }

        /// <summary>Grid coordinates (u, v) of a point on the XZ plane.</summary>
        public float2 ToGrid(float2 point)
        {
            return new float2(math.dot(point, AxisU), math.dot(point, AxisV));
        }

        /// <summary>
        /// Block edges along u: the town extent, every road line, then the other extent.
        /// Only the inner entries are roads.
        /// </summary>
        public List<float> GetBlockEdgesU()
        {
            return WithExtents(uLines, min.x, max.x);
        }

        /// <summary>Block edges along v. See <see cref="GetBlockEdgesU"/>.</summary>
        public List<float> GetBlockEdgesV()
        {
            return WithExtents(vLines, min.y, max.y);
        }

        private static List<float> WithExtents(List<float> lines, float from, float to)
        {
            var result = new List<float>(lines.Count + 2) { from };
            result.AddRange(lines);
            result.Add(to);
            return result;
        }

        public void Clear()
        {
            uLines.Clear();
            vLines.Clear();
            min = max = float2.zero;
        }
    }
}
