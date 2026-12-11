using System.Collections.Generic;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Building stage: one building per lot, from the building providers of the lot's district
    /// profile. A provider is picked by weight; if nothing it offers fits, the next is tried.
    /// Each lot keeps its re-roll counter and lock across regeneration.
    /// </summary>
    public sealed class LotBuildingStage : IGenerationStage
    {
        public StageId Id => StageId.Buildings;

        public void Generate(GenerationContext context)
        {
            var state = context.State;
            var existing = new Dictionary<int, BuildingRecord>();
            foreach (var record in state.buildings)
            {
                if (record != null)
                {
                    existing[record.lotId] = record;
                }
            }

            var records = new List<BuildingRecord>(state.lots.Count);
            int empty = 0;
            foreach (var lot in state.lots)
            {
                if (!existing.TryGetValue(lot.id, out var record))
                {
                    record = new BuildingRecord { lotId = lot.id };
                }

                if (!record.locked || record.pieces.Count == 0)
                {
                    Build(state, context.Seed, lot, record);
                }

                if (record.pieces.Count == 0)
                {
                    empty++;
                }

                records.Add(record);
            }

            state.buildings.Clear();
            state.buildings.AddRange(records);

            if (empty > 0)
            {
                Debug.Log($"TownForge: {empty} of {state.lots.Count} lots have no building (nothing in their profile fits).");
            }
        }

        public void Clear(TownGenerationState state)
        {
            state.buildings.Clear();
        }

        public void OnUpstreamRegenerated(TownGenerationState state)
        {
            // The lots changed, so per-lot re-rolls and locks no longer match.
            state.buildings.Clear();
        }

        public bool HasDesignerEdits(TownGenerationState state)
        {
            foreach (var record in state.buildings)
            {
                if (record.locked || record.rerollCount > 0)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Re-rolls the building on one lot only. Returns false if the lot has no record or is locked.</summary>
        public bool RerollLot(TownGenerationState state, int lotId)
        {
            var lot = state.lots.Find(l => l.id == lotId);
            var record = state.buildings.Find(b => b.lotId == lotId);
            if (lot == null || record == null || record.locked)
            {
                return false;
            }

            record.rerollCount++;
            Build(state, state.GetStage(StageId.Buildings).seed, lot, record);
            return true;
        }

        private static void Build(TownGenerationState state, uint stageSeed, Lot lot, BuildingRecord record)
        {
            record.pieces.Clear();
            record.hasFootprint = false;
            var profile = state.GetProfile(lot.districtIndex);
            if (profile == null || lot.outline.Count < 3)
            {
                return;
            }

            // Weighted order without replacement: try the picked provider, then the rest.
            var remaining = new List<IBuildingProvider>();
            foreach (var provider in profile.providers)
            {
                if (provider != null && provider.Weight > 0f)
                {
                    remaining.Add(provider);
                }
            }

            var request = new BuildingRequest(lot, profile.buildings, state.KerbHeight);
            var rng = SeedUtil.CreateRng(record.GetSeed(stageSeed));
            while (remaining.Count > 0)
            {
                float total = 0f;
                foreach (var provider in remaining)
                {
                    total += provider.Weight;
                }

                float pick = rng.NextFloat(0f, total);
                int chosen = remaining.Count - 1;
                for (int i = 0; i < remaining.Count; i++)
                {
                    pick -= remaining[i].Weight;
                    if (pick < 0f)
                    {
                        chosen = i;
                        break;
                    }
                }

                if (remaining[chosen].TryBuild(request, ref rng, record.pieces))
                {
                    record.hasFootprint = request.HasFootprint;
                    record.footprintCentre = request.FootprintCentre;
                    record.footprintSize = request.FootprintSize;
                    record.door = request.Door;
                    return;
                }

                record.pieces.Clear();
                request.ClearFootprint();
                remaining.RemoveAt(chosen);
            }
        }
    }
}
