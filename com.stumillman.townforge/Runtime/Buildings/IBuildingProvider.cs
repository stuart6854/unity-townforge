using System.Collections.Generic;

namespace StuMillman.TownForge
{
    /// <summary>What a building provider is asked to fill: one lot, its tags and the district's settings.</summary>
    public sealed class BuildingRequest
    {
        public BuildingRequest(Lot lot, BuildingSettings settings)
        {
            Lot = lot;
            Frame = new LotFrame(lot);
            Settings = settings ?? new BuildingSettings();
        }

        public Lot Lot { get; }
        public LotFrame Frame { get; }
        public IReadOnlyList<string> Tags => Lot.tags;
        public BuildingSettings Settings { get; }

        /// <summary>True when the lot has every tag in <paramref name="required"/>.</summary>
        public bool HasTags(List<string> required)
        {
            if (required == null)
            {
                return true;
            }

            foreach (var tag in required)
            {
                if (!string.IsNullOrEmpty(tag) && !Lot.tags.Contains(tag))
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// A source of buildings for a district profile: premade prefabs, stacked pieces, and later
    /// modular assembly. Implementations must be [Serializable] classes (they're stored with
    /// [SerializeReference]) and must only use <paramref name="rng"/> for randomness.
    /// </summary>
    public interface IBuildingProvider
    {
        /// <summary>Relative chance of this provider being tried first.</summary>
        float Weight { get; }

        /// <summary>Adds the building's pieces to <paramref name="output"/>. False if nothing fits the lot.</summary>
        bool TryBuild(BuildingRequest request, ref Unity.Mathematics.Random rng, List<PiecePlacement> output);
    }
}
