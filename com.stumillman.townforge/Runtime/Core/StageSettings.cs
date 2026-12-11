using System;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>Where the generated roads come from. Hand-drawn roads are always added.</summary>
    public enum RoadGenerator
    {
        /// <summary>Only hand-drawn roads.</summary>
        None,
        /// <summary>A grid across the bounds, plus any hand-drawn roads.</summary>
        Grid,
    }

    /// <summary>Road settings: the generator, its grid, and the width of each road class.</summary>
    [Serializable]
    public class GridRoadSettings
    {
        [Tooltip("Generated roads. Hand-drawn roads are always added; generated roads give way to them where they run alongside.")]
        public RoadGenerator generator = RoadGenerator.Grid;

        [Tooltip("Distance between road centre lines (x = along the grid's X axis, y = along its Z axis).")]
        public float2 blockSize = new(60f, 44f);

        [Tooltip("Random variation of each spacing, as a fraction of the block size.")]
        [Range(0f, 0.45f)] public float spacingJitter = 0.15f;

        [Tooltip("Kerb to kerb, for Main roads (the grid's roads are Main).")]
        [Min(1f)] public float roadWidth = 8f;

        [Tooltip("Kerb to kerb, for Secondary roads.")]
        [Min(1f)] public float secondaryWidth = 6f;

        [Tooltip("Kerb to kerb, for Alleys.")]
        [Min(1f)] public float alleyWidth = 4f;

        [Tooltip("Pavement along each side of a road, inside the block. 0 = no pavement.")]
        [Min(0f)] public float pavementWidth = 2.5f;

        [Tooltip("Radius of the kerb round block corners at junctions. 0 = square corners. Roads closer together than twice this are joined into one road surface.")]
        [Min(0f)] public float cornerRadius;

        [Tooltip("Rotation of the road grid around Y.")]
        public float yawDegrees;

        [Tooltip("Most roads meeting at a junction where a hand-drawn road crosses the grid. Junctions closer together than a road width plus twice the corner radius are merged first; then grid roads (never hand-drawn ones) are dropped back to their next junction, the sharpest angle first.")]
        [Min(3)] public int maxJunctionArms = 4;

        [Tooltip("Limit how many generated roads run out of town. Off: every grid road does. Hand-drawn roads always go where they are drawn.")]
        public bool limitExits;

        [Tooltip("With Limit Exits: how many generated roads leave town, spread round the edge (picked with the roads seed). The others stop at their last junction inside.")]
        [Min(0)] public int maxExits = 4;

        /// <summary>Kerb-to-kerb width of a road class.</summary>
        public float ClassWidth(RoadClass roadClass)
        {
            float width = roadClass switch
            {
                RoadClass.Secondary => secondaryWidth,
                RoadClass.Alley => alleyWidth,
                _ => roadWidth,
            };
            return Mathf.Max(0.1f, width);
        }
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
