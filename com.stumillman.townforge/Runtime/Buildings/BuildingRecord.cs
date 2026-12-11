using System;
using System.Collections.Generic;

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

        public uint GetSeed(uint stageSeed) => SeedUtil.Derive(stageSeed, lotId, rerollCount);
    }
}
