using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>What lies along one edge of a lot.</summary>
    public enum LotEdgeKind
    {
        /// <summary>Faces a street (behind the pavement).</summary>
        Street,
        /// <summary>Shared with a neighbour, running back from the street.</summary>
        Side,
        /// <summary>Shared with a neighbour, across the back.</summary>
        Back,
        /// <summary>On the edge of the town or an ignore area.</summary>
        Boundary,
    }

    /// <summary>A run of a lot's outline facing one street.</summary>
    [Serializable]
    public class LotStreetSide
    {
        /// <summary>The street edge it faces, or -1 (a junction corner, or a block from before v2 step 3).</summary>
        public int edgeId = -1;
        /// <summary>The road path of that edge, or -1.</summary>
        public int pathId = -1;
        /// <summary>The lot's outline along the street, in outline order.</summary>
        public List<float3> line = new();
    }

    [Serializable]
    public class Lot
    {
        /// <summary>
        /// Stable ID built from the lot's place in the grid (block, row, index in row).
        /// Same roads give the same IDs; overrides also check the lot centre.
        /// </summary>
        public int id;
        public int blockId;
        /// <summary>Counter-clockwise outline (seen from above).</summary>
        public List<float3> outline = new();
        /// <summary>ID of the street edge this lot faces, or -1 if unknown.</summary>
        public int frontageEdgeId = -1;
        /// <summary>Unit direction from the lot towards the street it faces.</summary>
        public float3 frontDirection = new(0f, 0f, 1f);
        /// <summary>Width along the street.</summary>
        public float frontageWidth;
        /// <summary>Distance from the front to the back.</summary>
        public float depth;
        /// <summary>Index into <see cref="TownGenerationState.districts"/>, or -1 for the default profile.</summary>
        public int districtIndex = -1;
        /// <summary>The district profile's tags, plus "corner" when the lot also touches a crossing road.</summary>
        public List<string> tags = new();
        /// <summary>The runs of the outline facing streets; [0] is the one the lot faces. Empty for lots from before v2 step 3.</summary>
        public List<LotStreetSide> streetSides = new();
        /// <summary>edgeKinds[i] is what lies along outline[i] → outline[i + 1]. Empty for lots from before v2 step 3.</summary>
        public List<LotEdgeKind> edgeKinds = new();
        /// <summary>Straight distance between the ends of the front street side.</summary>
        public float chordWidth;

        /// <summary>Centre of the outline on the XZ plane.</summary>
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

    public enum LotOverrideKind
    {
        Delete,
        ReplaceOutline,
    }

    /// <summary>
    /// A designer edit to a generated lot. It applies only to a lot with the same ID whose
    /// centre is still within <see cref="MatchTolerance"/> of <see cref="centroid"/>, so it can't
    /// land on a different lot after a lot re-roll or settings change. Edits that no longer match
    /// are removed. A road re-roll clears all overrides.
    /// </summary>
    [Serializable]
    public class LotOverride
    {
        public const float MatchTolerance = 0.5f;

        public int lotId;
        /// <summary>Centre of the lot (XZ) when the edit was made.</summary>
        public float2 centroid;
        public LotOverrideKind kind;
        /// <summary>Only used when <see cref="kind"/> is <see cref="LotOverrideKind.ReplaceOutline"/>.</summary>
        public List<float3> outline = new();
    }
}
