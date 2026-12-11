using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>One premade building prefab and how it sits on a lot.</summary>
    [Serializable]
    public class PremadeEntry
    {
        public GameObject prefab;

        [FrontYaw(nameof(prefab), nameof(doorOffset))]
        public float frontYaw;

        [Tooltip("Front door, seen from the street: x = metres right of the footprint centre, y = how far it's set back from the front face. Paths lead here; the preview marks it.")]
        public float2 doorOffset;

        [Tooltip("Moves the building up (+) or down (-) from the lot's ground, for example to sink a tall plinth.")]
        public float heightOffset;

        [Tooltip("The lot must have all of these tags (district tags, or 'corner').")]
        public List<string> requiredTags = new();

        [Min(0f)] public float weight = 1f;

        [Tooltip("Measure the footprint from the prefab's meshes whenever the prefab or front yaw changes.")]
        public bool autoMeasure = true;

        [Tooltip("Size seen from above after the front turn: x = width along the street, y = depth.")]
        public float2 footprint;

        [Tooltip("Footprint centre relative to the prefab pivot, after the front turn.")]
        public float2 footprintCentre;

        [SerializeField, HideInInspector] private GameObject _measuredPrefab;
        [SerializeField, HideInInspector] private float _measuredYaw;

        public bool IsUsable => prefab != null && weight > 0f && footprint.x > 0.01f && footprint.y > 0.01f;

        /// <summary>Re-measures the footprint if auto-measure is on and the prefab or turn changed (or <paramref name="force"/>).</summary>
        public bool Measure(bool force = false)
        {
            if (!force && (!autoMeasure || (prefab == _measuredPrefab && frontYaw == _measuredYaw)))
            {
                return false;
            }

            _measuredPrefab = prefab;
            _measuredYaw = frontYaw;
            if (!PrefabMeasure.TryGetFootprint(prefab, frontYaw, out footprint, out footprintCentre))
            {
                footprint = float2.zero;
                footprintCentre = float2.zero;
            }

            return true;
        }
    }

    /// <summary>
    /// A list of premade buildings, shared by any number of district profiles.
    /// Note: picks depend on the order of <see cref="entries"/>; reordering changes layouts.
    /// </summary>
    [CreateAssetMenu(menuName = "TownForge/Premade Catalog", fileName = "PremadeCatalog")]
    public class PremadeCatalog : ScriptableObject
    {
        public List<PremadeEntry> entries = new();

        /// <summary>Measures every entry. Returns how many changed.</summary>
        public int MeasureAll(bool force = false)
        {
            int changed = 0;
            foreach (var entry in entries)
            {
                if (entry != null && entry.Measure(force))
                {
                    changed++;
                }
            }

            return changed;
        }

        private void OnValidate()
        {
            MeasureAll();
        }
    }

    /// <summary>Places one premade building from a catalog, picked by weight from the entries that fit.</summary>
    [Serializable]
    public class PremadeBuildingProvider : IBuildingProvider, IFootprintSource
    {
        [Min(0f)] public float weight = 1f;
        public PremadeCatalog catalog;

        public float Weight => weight;

        public void CollectFootprints(IReadOnlyList<string> tags, float providerWeight, List<FootprintOption> output)
        {
            if (catalog == null)
            {
                return;
            }

            float total = 0f;
            foreach (var entry in catalog.entries)
            {
                if (entry != null && entry.IsUsable && BuildingRequest.HasAll(tags, entry.requiredTags))
                {
                    total += entry.weight;
                }
            }

            if (total <= 0f)
            {
                return;
            }

            // Share the provider's weight between its entries, as the Buildings stage does.
            foreach (var entry in catalog.entries)
            {
                if (entry != null && entry.IsUsable && BuildingRequest.HasAll(tags, entry.requiredTags))
                {
                    output.Add(new FootprintOption { size = entry.footprint, weight = providerWeight * entry.weight / total });
                }
            }
        }

        public bool TryBuild(BuildingRequest request, ref Unity.Mathematics.Random rng, List<PiecePlacement> output)
        {
            if (catalog == null)
            {
                return false;
            }

            var settings = request.Settings;
            var frame = request.Frame;
            var fitting = new List<(PremadeEntry entry, float2 centre)>();
            foreach (var entry in catalog.entries)
            {
                if (entry == null || !entry.IsUsable || !request.HasTags(entry.requiredTags))
                {
                    continue;
                }

                if (frame.TryPlace(entry.footprint, settings.frontSetback, settings.sideGap, out float2 centre))
                {
                    fitting.Add((entry, centre));
                }
            }

            if (settings.fillFrontage)
            {
                // Terraced streets: keep the wide ones if there are any.
                float wanted = settings.fillRatio * (frame.Width - 2f * settings.sideGap);
                var wide = fitting.FindAll(item => item.entry.footprint.x >= wanted);
                if (wide.Count > 0)
                {
                    fitting = wide;
                }
            }

            float total = 0f;
            foreach (var item in fitting)
            {
                total += item.entry.weight;
            }

            if (fitting.Count == 0 || total <= 0f)
            {
                return false;
            }

            float pick = rng.NextFloat(0f, total);
            var chosen = fitting[^1];
            foreach (var item in fitting)
            {
                pick -= item.entry.weight;
                if (pick < 0f)
                {
                    chosen = item;
                    break;
                }
            }

            output.Add(frame.Place(chosen.entry.prefab, chosen.centre, chosen.entry.frontYaw, chosen.entry.footprintCentre, chosen.entry.heightOffset));
            request.SetFootprint(chosen.centre, chosen.entry.footprint, chosen.entry.doorOffset);
            return true;
        }
    }
}
