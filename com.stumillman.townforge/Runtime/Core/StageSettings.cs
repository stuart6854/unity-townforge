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

        [Tooltip("Kerb to kerb.")]
        [Min(1f)] public float roadWidth = 8f;

        [Tooltip("Pavement along each side of a road, inside the block. 0 = no pavement.")]
        [Min(0f)] public float pavementWidth = 2.5f;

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
        [Tooltip("Gap between the lot front and the building front. 0 builds right up to the pavement.")]
        [Min(0f)] public float frontSetback = 1f;

        [Tooltip("Smallest gap kept to each side of the lot. 0 lets buildings sit wall-to-wall (terraced).")]
        [Min(0f)] public float sideGap = 1f;

        [Tooltip("Prefer buildings that fill most of the lot's width (terraced streets).")]
        public bool fillFrontage;

        [Tooltip("With Fill Frontage: buildings at least this fraction of the lot width are preferred.")]
        [Range(0.3f, 1f)] public float fillRatio = 0.75f;
    }
}
