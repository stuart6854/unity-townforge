using System;
using System.Collections.Generic;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>Where on a lot a yard prop may go, relative to the building.</summary>
    public enum YardZone
    {
        /// <summary>Anywhere clear of the building, paths and driveway.</summary>
        Any,
        /// <summary>Between the building and the street.</summary>
        Front,
        /// <summary>Behind the building.</summary>
        Back,
    }

    /// <summary>A prop picked by weight, with where it may stand.</summary>
    [Serializable]
    public class DressingProp
    {
        public KitPiece piece = new();
        [Min(0f)] public float weight = 1f;
        public YardZone zone = YardZone.Any;
        [Tooltip("Ground the prop needs, in metres from its centre, kept clear of fences, paths and other props. 0 = half its measured size. Give trees their trunk's spread so the canopy can overhang fences; the canopy is still kept mostly off the building.")]
        [Min(0f)] public float groundRadius;

        /// <summary>Half the widest measured side: how far the canopy or body reaches.</summary>
        public float Reach => 0.5f * Unity.Mathematics.math.max(piece.size.x, piece.size.y);

        /// <summary><see cref="groundRadius"/>, or <see cref="Reach"/> when it is 0.</summary>
        public float GroundRadius => groundRadius > 0f ? Unity.Mathematics.math.min(groundRadius, Reach) : Reach;
    }

    /// <summary>
    /// How a district's lots are dressed: the lot surface, a path from each front door to the
    /// pavement, optional driveways, fences or hedges along lot edges, and props in the yards.
    /// Set on a <see cref="DistrictProfile"/>. Everything sits at the road kit's kerb height.
    /// </summary>
    [CreateAssetMenu(menuName = "TownForge/Dressing Kit", fileName = "DressingKit")]
    public class DressingKit : ScriptableObject
    {
        [Header("Lot surface")]
        [Tooltip("Covers the block behind the pavement (lots and the gaps between them), at kerb height. Empty leaves the ground bare.")]
        public Material lotMaterial;
        [Tooltip("Texture repeats per metre (world-space UVs).")]
        [Min(0.001f)] public float uvPerMetre = 0.25f;

        [Header("Paths (front door to pavement)")]
        [Tooltip("Empty: no paths.")]
        public Material pathMaterial;
        [Min(0.2f)] public float pathWidth = 1.2f;
        [Tooltip("Paths shorter than this (buildings at the pavement) are left out.")]
        [Min(0f)] public float minPathLength = 1f;
        [Tooltip("How far the path runs on past the door point, under the building, so it meets the wall or steps behind a roof overhang.")]
        [Min(0f)] public float pathUnderBuilding = 1f;

        [Header("Driveways")]
        [Tooltip("Empty uses the path material.")]
        public Material drivewayMaterial;
        [Range(0f, 1f)] public float drivewayChance = 0.6f;
        [Min(1f)] public float drivewayWidth = 3f;
        [Tooltip("Length from the pavement, beside the building.")]
        [Min(1f)] public float drivewayLength = 8f;
        [Tooltip("Parked on the driveway (forward = towards the street). One is picked by weight; zones are ignored.")]
        public List<DressingProp> drivewayProps = new();
        [Range(0f, 1f)] public float drivewayPropChance = 0.5f;

        [Header("Boundaries (forward = along the edge)")]
        [Tooltip("Along lot edges facing the street, with gaps for paths and driveways. Tiled by its length.")]
        public KitPiece streetFence = new();
        [Tooltip("Distance from the pavement into the lot.")]
        [Min(0f)] public float streetFenceInset = 0.3f;
        [Tooltip("Along the edges between lots and at the back. Shared edges get one fence.")]
        public KitPiece lotFence = new();
        public bool fenceSides = true;
        public bool fenceBack = true;

        [Header("Yard props (random turn)")]
        public List<DressingProp> yardProps = new();
        [Min(0)] public int minYardProps;
        [Min(0)] public int maxYardProps = 3;
        [Tooltip("Clear space kept around the building, and between props.")]
        [Min(0f)] public float propClearance = 1f;

        public Material DrivewayMaterial => drivewayMaterial != null ? drivewayMaterial : pathMaterial;

        private void OnValidate()
        {
            streetFence?.Measure();
            lotFence?.Measure();
            MeasureAll(drivewayProps);
            MeasureAll(yardProps);
            maxYardProps = Mathf.Max(minYardProps, maxYardProps);
        }

        private static void MeasureAll(List<DressingProp> props)
        {
            if (props == null)
            {
                return;
            }

            foreach (var prop in props)
            {
                prop?.piece?.Measure();
            }
        }
    }
}
