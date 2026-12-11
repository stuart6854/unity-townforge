using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    public enum DressingStripKind
    {
        Path,
        Driveway,
    }

    /// <summary>A flat strip on a lot (path or driveway) from <see cref="start"/> to <see cref="end"/> (XZ).</summary>
    [Serializable]
    public struct DressingStrip
    {
        public DressingStripKind kind;
        public float2 start;
        public float2 end;
        public float width;
    }

    /// <summary>The dressing of one lot.</summary>
    [Serializable]
    public class DressingRecord
    {
        public int lotId;
        /// <summary>Bumped to re-roll just this lot. Seed = SeedUtil.Derive(dressingStageSeed, lotId, rerollCount).</summary>
        public int rerollCount;
        /// <summary>Locked lots keep their paths and props when the stage regenerates.</summary>
        public bool locked;
        /// <summary>Paths and driveways, built as one mesh by the scene builder.</summary>
        public List<DressingStrip> strips = new();
        /// <summary>Street fence, driveway prop and yard props. Re-rolled with the lot.</summary>
        public List<PiecePlacement> pieces = new();
        /// <summary>Fences between lots. Worked out across the block, so not re-rolled per lot.</summary>
        public List<PiecePlacement> boundaryPieces = new();

        public uint GetSeed(uint stageSeed) => SeedUtil.Derive(stageSeed, lotId, rerollCount);
    }
}
