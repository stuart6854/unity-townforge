using System;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>One placed piece: which definition, which variant, and where.</summary>
    [Serializable]
    public struct PiecePlacement
    {
        public PieceDefinition piece;
        public int variantIndex;
        public float3 position;
        public quaternion rotation;
    }
}
