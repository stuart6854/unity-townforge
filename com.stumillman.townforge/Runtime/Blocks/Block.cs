using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    public enum BlockKind
    {
        /// <summary>Split into lots and built on.</summary>
        Normal,
        /// <summary>Left open as a park (no lots).</summary>
        Park,
        /// <summary>Left empty (no lots).</summary>
        Empty,
    }

    /// <summary>A closed ring of points, used for polygon holes.</summary>
    [Serializable]
    public class PolygonRing
    {
        public List<float3> points = new();
    }

    /// <summary>
    /// The area enclosed by roads (and the town edge), clipped to the town area.
    /// May be concave and may contain holes (ignore areas). Split into lots by the lot stage.
    /// </summary>
    [Serializable]
    public class Block
    {
        /// <summary>Stable ID from the block's place in the road grid (cell, piece).</summary>
        public int id;
        public BlockKind kind;
        /// <summary>Counter-clockwise outline (seen from above).</summary>
        public List<float3> outline = new();
        public List<PolygonRing> holes = new();
        /// <summary>roadEdges[i] is true when the edge outline[i] → outline[i + 1] runs along a road.</summary>
        public List<bool> roadEdges = new();
        /// <summary>Width of the pavement just inside each road edge. Lots are cut from what is left.</summary>
        public float pavementWidth;

        /// <summary>Centre of the outline on the XZ plane (vertex average).</summary>
        public float2 Centroid
        {
            get
            {
                float2 sum = float2.zero;
                foreach (var point in outline)
                {
                    sum += point.xz;
                }

                return outline.Count > 0 ? sum / outline.Count : float2.zero;
            }
        }
    }

    /// <summary>
    /// A designer change to a block's kind. Applies only to a block with the same ID whose centre
    /// is still within <see cref="MatchTolerance"/>; edits that no longer match are removed.
    /// </summary>
    [Serializable]
    public class BlockOverride
    {
        public const float MatchTolerance = 0.5f;

        public int blockId;
        public float2 centroid;
        public BlockKind kind;
    }
}
