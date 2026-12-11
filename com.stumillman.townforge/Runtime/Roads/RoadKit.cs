using System;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// A prefab used by the road kit, with the turn that makes its "forward" face +Z and its
    /// footprint (measured from the meshes) so off-centre pivots land in the right place.
    /// </summary>
    [Serializable]
    public class KitPiece
    {
        public GameObject prefab;

        [Tooltip("Turn (degrees around Y) that makes the prefab's forward face +Z. See each kit slot for what forward means.")]
        public float yaw;

        [Tooltip("Measure the footprint from the prefab's meshes whenever the prefab or yaw changes.")]
        public bool autoMeasure = true;
        [Tooltip("Size seen from above after the turn (x = width, y = length along forward).")]
        public float2 size;
        [Tooltip("Footprint centre relative to the pivot, after the turn.")]
        public float2 centre;

        [SerializeField, HideInInspector] private GameObject _measuredPrefab;
        [SerializeField, HideInInspector] private float _measuredYaw;

        public bool IsSet => prefab != null;

        public bool Measure(bool force = false)
        {
            if (!force && (!autoMeasure || (prefab == _measuredPrefab && yaw == _measuredYaw)))
            {
                return false;
            }

            _measuredPrefab = prefab;
            _measuredYaw = yaw;
            if (!PrefabMeasure.TryGetFootprint(prefab, yaw, out size, out centre))
            {
                size = float2.zero;
                centre = float2.zero;
            }

            return true;
        }

        /// <summary>Placement whose footprint centre is at <paramref name="position"/>, forward along <paramref name="forward"/> (XZ).</summary>
        public PiecePlacement Place(float3 position, float2 forward)
        {
            forward = math.normalizesafe(forward, new float2(0f, 1f));
            float2 right = new float2(forward.y, -forward.x);
            float2 pivot = position.xz - (right * centre.x + forward * centre.y);
            return new PiecePlacement
            {
                prefab = prefab,
                position = new float3(pivot.x, position.y, pivot.y),
                rotation = math.mul(
                    quaternion.LookRotationSafe(new float3(forward.x, 0f, forward.y), math.up()),
                    quaternion.RotateY(math.radians(yaw))),
            };
        }
    }

    /// <summary>
    /// How roads look: materials for the generated road and pavement meshes, and prefabs placed on
    /// them (crossings at junctions, street lamps, props at block corners). Changing it only needs
    /// Rebuild Scene Objects; the layout (road and pavement widths) is in the road settings.
    /// </summary>
    [CreateAssetMenu(menuName = "TownForge/Road Kit", fileName = "RoadKit")]
    public class RoadKit : ScriptableObject
    {
        /// <summary>Kerb height used when a state has no road kit.</summary>
        public const float DefaultKerbHeight = 0.15f;

        [Header("Surfaces")]
        public Material roadMaterial;
        public Material pavementMaterial;
        [Tooltip("Used for the pavement's side faces (the kerb). Empty uses the pavement material.")]
        public Material kerbMaterial;
        [Min(0f)] public float kerbHeight = DefaultKerbHeight;
        [Tooltip("Texture repeats per metre on the generated meshes (world-space UVs).")]
        [Min(0.001f)] public float uvPerMetre = 0.25f;
        public bool addColliders = true;

        [Header("Crossings (forward = along the road)")]
        [Tooltip("Placed across the road just outside each junction. Tiled across the road width.")]
        public KitPiece crossing = new();
        [Tooltip("Gap between the junction's kerb line and the crossing.")]
        [Min(0f)] public float crossingGap = 0.5f;

        [Header("Street lamps (forward = towards the road)")]
        public KitPiece lamp = new();
        [Min(1f)] public float lampSpacing = 24f;
        [Tooltip("Distance from the kerb into the pavement.")]
        [Min(0f)] public float lampKerbOffset = 0.5f;

        [Header("Corner props (forward = out of the corner)")]
        [Tooltip("For example a street sign or a hydrant, at each block corner where two roads meet.")]
        public KitPiece cornerProp = new();
        [Min(0f)] public float cornerInset = 1f;

        private void OnValidate()
        {
            crossing?.Measure();
            lamp?.Measure();
            cornerProp?.Measure();
        }
    }
}
