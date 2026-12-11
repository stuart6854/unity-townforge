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
        /// <summary>ID of the street edge this lot faces, or -1 if none.</summary>
        public int frontageEdgeId = -1;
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
