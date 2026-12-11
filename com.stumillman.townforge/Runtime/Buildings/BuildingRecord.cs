using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>The generated building for one lot.</summary>
    [Serializable]
    public class BuildingRecord
    {
        public int lotId;
        /// <summary>
        /// Bumped to re-roll just this lot. Seed = SeedUtil.Derive(buildingStageSeed, lotId, rerollCount).
        /// </summary>
        public int rerollCount;
        /// <summary>Locked lots are skipped by "re-roll all".</summary>
        public bool locked;
        public List<PiecePlacement> pieces = new();

        /// <summary>False if the provider didn't report a footprint (or nothing was built).</summary>
        public bool hasFootprint;
        /// <summary>Centre of the building's footprint (XZ).</summary>
        public float2 footprintCentre;
        /// <summary>x = width along the street, y = depth.</summary>
        public float2 footprintSize;
        /// <summary>Front door position (XZ).</summary>
        public float2 door;

        public uint GetSeed(uint stageSeed) => SeedUtil.Derive(stageSeed, lotId, rerollCount);
    }
}
