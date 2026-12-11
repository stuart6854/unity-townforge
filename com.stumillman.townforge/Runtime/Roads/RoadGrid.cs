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

        public void Clear()
        {
            uLines.Clear();
            vLines.Clear();
            min = max = float2.zero;
        }
    }
}
