using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// A building made of a base, a random number of floors and an optional top, all sharing one
    /// pivot (as in kits where each stack mesh already sits on the base). Floor N is raised by
    /// N × <see cref="floorPitch"/>; the top goes where the next floor would.
    /// </summary>
    [Serializable]
    public class StackedBuildingProvider : IBuildingProvider, IFootprintSource
    {
        [Min(0f)] public float weight = 1f;

        [Tooltip("The lot must have all of these tags.")]
        public List<string> requiredTags = new();

        public GameObject basePrefab;
        [Tooltip("One is picked per floor.")]
        public List<GameObject> floorPrefabs = new();
        [Tooltip("Optional. One is picked for the top, in place of one more floor.")]
        public List<GameObject> topPrefabs = new();
        [Range(0f, 1f)] public float topChance = 1f;

        [Min(1)] public int minFloors = 2;
        [Min(1)] public int maxFloors = 6;

        [FrontYaw(nameof(basePrefab), nameof(doorOffset)), Tooltip("Applies to every piece.")]
        public float frontYaw;

        [Tooltip("Front door, seen from the street: x = metres right of the footprint centre, y = how far it's set back from the front face.")]
        public float2 doorOffset;

        [Tooltip("Moves every piece up (+) or down (-) from the lot's ground.")]
        public float heightOffset;

        [Tooltip("Measure the footprint (from the base) and the floor pitch when the prefabs or turn change.")]
        public bool autoMeasure = true;
        public float2 footprint;
        public float2 footprintCentre;
        [Tooltip("Height added per floor.")]
        [Min(0.1f)] public float floorPitch = 3f;

        [SerializeField, HideInInspector] private GameObject _measuredBase;
        [SerializeField, HideInInspector] private GameObject _measuredFloor;
        [SerializeField, HideInInspector] private float _measuredYaw;

        public float Weight => weight;

        public void CollectFootprints(IReadOnlyList<string> tags, float providerWeight, List<FootprintOption> output)
        {
            if (basePrefab != null && footprint.x > 0.01f && footprint.y > 0.01f && BuildingRequest.HasAll(tags, requiredTags))
            {
                output.Add(new FootprintOption { size = footprint, weight = providerWeight });
            }
        }

        /// <summary>Re-measures if auto-measure is on and the base, first floor or turn changed (or <paramref name="force"/>).</summary>
        public bool Measure(bool force = false)
        {
            var floor = floorPrefabs.Count > 0 ? floorPrefabs[0] : null;
            if (!force && (!autoMeasure || (basePrefab == _measuredBase && floor == _measuredFloor && frontYaw == _measuredYaw)))
            {
                return false;
            }

            _measuredBase = basePrefab;
            _measuredFloor = floor;
            _measuredYaw = frontYaw;

            if (!PrefabMeasure.TryGetBounds(basePrefab, frontYaw, out var baseBounds))
            {
                footprint = float2.zero;
                return true;
            }

            footprint = new float2(baseBounds.size.x, baseBounds.size.z);
            footprintCentre = new float2(baseBounds.center.x, baseBounds.center.z);
            if (PrefabMeasure.TryGetBounds(floor, frontYaw, out var floorBounds))
            {
                // The floor mesh starts on top of the base; the next one starts where this one ends.
                float pitch = floorBounds.max.y - baseBounds.max.y;
                floorPitch = pitch > 0.1f ? pitch : math.max(0.1f, floorBounds.size.y);
            }

            return true;
        }

        public bool TryBuild(BuildingRequest request, ref Unity.Mathematics.Random rng, List<PiecePlacement> output)
        {
            if (weight <= 0f || basePrefab == null || footprint.x <= 0.01f || footprint.y <= 0.01f || !request.HasTags(requiredTags))
            {
                return false;
            }

            var frame = request.Frame;
            if (!frame.TryPlace(footprint, request.Settings.frontSetback, request.Settings.sideGap, out float2 centre))
            {
                return false;
            }

            output.Add(frame.Place(basePrefab, centre, frontYaw, footprintCentre, heightOffset));
            request.SetFootprint(centre, footprint, doorOffset);

            int floors = floorPrefabs.Count > 0 ? rng.NextInt(math.max(1, minFloors), math.max(minFloors, maxFloors) + 1) : 0;
            for (int i = 0; i < floors; i++)
            {
                var floor = floorPrefabs[rng.NextInt(0, floorPrefabs.Count)];
                if (floor != null)
                {
                    output.Add(frame.Place(floor, centre, frontYaw, footprintCentre, heightOffset + i * floorPitch));
                }
            }

            if (topPrefabs.Count > 0 && rng.NextFloat() < topChance)
            {
                var top = topPrefabs[rng.NextInt(0, topPrefabs.Count)];
                if (top != null)
                {
                    output.Add(frame.Place(top, centre, frontYaw, footprintCentre, heightOffset + floors * floorPitch));
                }
            }

            return true;
        }
    }
}
