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
        /// <summary>Stable ID from the roads around the block (see <see cref="RoadIds.BlockId"/>).</summary>
        public int id;
        public BlockKind kind;
        /// <summary>Counter-clockwise outline (seen from above).</summary>
        public List<float3> outline = new();
        public List<PolygonRing> holes = new();
        /// <summary>
        /// roadEdges[i] is true when the edge outline[i] → outline[i + 1] faces road surface: along a
        /// road, or round a junction's rounded corner.
        /// </summary>
        public List<bool> roadEdges = new();
        /// <summary>
        /// The street edge each outline edge runs along, or -1 (not a road, or a junction corner).
        /// Empty for blocks from before v2 step 3.
        /// </summary>
        public List<int> edgeStreetIds = new();
        /// <summary>Pavement width inside each outline edge (0 where there is none). Empty: use <see cref="pavementWidth"/> on road edges.</summary>
        public List<float> edgePavements = new();
        /// <summary>The widest pavement round the block. Lots are cut from what is left.</summary>
        public float pavementWidth;
        /// <summary>Runs of the outline that face one road path, in outline order (v2).</summary>
        public List<BlockFrontage> frontages = new();

        /// <summary>Pavement width inside outline edge <paramref name="edge"/> (0 if it isn't a road edge).</summary>
        public float PavementAt(int edge)
        {
            if (edge < 0 || edge >= roadEdges.Count || !roadEdges[edge])
            {
                return 0f;
            }

            return edge < edgePavements.Count ? edgePavements[edge] : pavementWidth;
        }

        /// <summary>The street edge outline edge <paramref name="edge"/> runs along, or -1.</summary>
        public int StreetAt(int edge)
        {
            return edge >= 0 && edge < edgeStreetIds.Count ? edgeStreetIds[edge] : -1;
        }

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
    /// A run of consecutive block outline edges along one road path: outline edges
    /// startIndex .. startIndex + count - 1 (wrapping round), all on the same side of the path.
    /// </summary>
    [Serializable]
    public class BlockFrontage
    {
        /// <summary>The road path. -1 for blocks from before v2.</summary>
        public int pathId = -1;
        /// <summary>The street edge the first outline edge of the run faces. -1 if unknown.</summary>
        public int firstEdgeId = -1;
        /// <summary>+1 when the block is left of the path's direction, -1 when right, 0 if unknown.</summary>
        public int side;
        public int startIndex;
        public int count;
        /// <summary>Pavement width along this frontage.</summary>
        public float pavementWidth;
        /// <summary>Junction at the start of the run, or -1.</summary>
        public int cornerNodeBefore = -1;
        /// <summary>Junction at the end of the run, or -1.</summary>
        public int cornerNodeAfter = -1;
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
