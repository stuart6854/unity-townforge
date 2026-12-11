using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    [Serializable]
    public class Lot
    {
        /// <summary>Stable ID. Deterministic for the same roads and lot-stage seed.</summary>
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
    }

    public enum LotOverrideKind
    {
        Delete,
        ReplaceOutline,
    }

    /// <summary>
    /// A designer edit to a generated lot, matched by lot ID. Valid while the roads are
    /// unchanged; a road re-roll clears all overrides.
    /// </summary>
    [Serializable]
    public class LotOverride
    {
        public int lotId;
        public LotOverrideKind kind;
        /// <summary>Only used when <see cref="kind"/> is <see cref="LotOverrideKind.ReplaceOutline"/>.</summary>
        public List<float3> outline = new();
    }
}
