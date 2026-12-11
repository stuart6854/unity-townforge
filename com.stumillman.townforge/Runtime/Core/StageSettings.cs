using System;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    [Serializable]
    public class GridRoadSettings
    {
        [Tooltip("Distance between road centre lines (x = along the grid's X axis, y = along its Z axis).")]
        public float2 blockSize = new(60f, 44f);

        [Tooltip("Random variation of each spacing, as a fraction of the block size.")]
        [Range(0f, 0.45f)] public float spacingJitter = 0.15f;

        [Min(1f)] public float roadWidth = 8f;

        [Tooltip("Rotation of the road grid around Y.")]
        public float yawDegrees;
    }

    [Serializable]
    public class LotSettings
    {
        [Min(1f)] public float minFrontage = 10f;
        [Min(1f)] public float maxFrontage = 18f;
        [Min(1f)] public float minDepth = 10f;
        [Tooltip("Lots never reach further than this from their road. Deeper blocks keep an open middle.")]
        [Min(1f)] public float maxDepth = 24f;
    }

    [Serializable]
    public class BuildingSettings
    {
        [Tooltip("Only pieces with this tag are used as buildings. Empty uses every piece.")]
        public string requiredTag = "building";

        [Tooltip("Gap between the lot front and the building front.")]
        [Min(0f)] public float frontSetback = 1f;
    }
}
