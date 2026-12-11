using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    public enum KnotMode
    {
        /// <summary>Straight segments meet here (v2 step 1-4: every knot behaves like this).</summary>
        Corner,
        /// <summary>Smooth curve through the knot, tangents worked out automatically.</summary>
        Auto,
        /// <summary>Smooth curve with hand-set tangents.</summary>
        Bezier,
    }

    /// <summary>One control point of a road path, in the builder's local space (y = 0 until v3).</summary>
    [Serializable]
    public struct RoadKnot
    {
        public float3 position;
        public float3 tangentIn;
        public float3 tangentOut;
        public KnotMode mode;

        public RoadKnot(float2 position)
        {
            this.position = new float3(position.x, 0f, position.y);
            tangentIn = tangentOut = float3.zero;
            mode = KnotMode.Corner;
        }
    }

    /// <summary>
    /// A road as drawn or generated: an open curve through its knots. Paths may cross each other;
    /// the <see cref="RoadResolver"/> finds the junctions.
    /// </summary>
    [Serializable]
    public class RoadPath
    {
        /// <summary>Stable id. Hand-drawn paths use 1-255; each <see cref="IRoadSource"/> owns a block of 256.</summary>
        public int id;
        public RoadClass roadClass;
        /// <summary>Kerb to kerb. 0 or less uses the town's road width.</summary>
        public float widthOverride;
        /// <summary>Pavement on each side. Less than 0 uses the town's pavement width.</summary>
        public float pavementOverride = -1f;
        public List<RoadKnot> knots = new();

        public float Width(GridRoadSettings settings)
        {
            return widthOverride > 0f ? widthOverride : math.max(0.1f, settings.roadWidth);
        }

        public float Pavement(GridRoadSettings settings)
        {
            return pavementOverride >= 0f ? pavementOverride : math.max(0f, settings.pavementWidth);
        }
    }

    /// <summary>Road input stored on the state: the hand-drawn roads (edited from v2 step 2).</summary>
    [Serializable]
    public class RoadLayout
    {
        public const int MaxHandDrawnId = 255;

        public List<RoadPath> handDrawn = new();
        /// <summary>Next id for a hand-drawn path. Ids are never reused.</summary>
        public int nextHandDrawnId = 1;
    }
}
