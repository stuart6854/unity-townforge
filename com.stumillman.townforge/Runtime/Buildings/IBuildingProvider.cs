using System.Collections.Generic;
using Unity.Mathematics;

namespace StuMillman.TownForge
{
    /// <summary>What a building provider is asked to fill: one lot, its tags and the district's settings.</summary>
    public sealed class BuildingRequest
    {
        /// <param name="groundOffset">Raises the lot's ground for buildings (the kerb height).</param>
        public BuildingRequest(Lot lot, BuildingSettings settings, float groundOffset = 0f)
        {
            Lot = lot;
            Frame = new LotFrame(lot, groundOffset);
            Settings = settings ?? new BuildingSettings();
        }

        public Lot Lot { get; }
        public LotFrame Frame { get; }
        public IReadOnlyList<string> Tags => Lot.tags;
        public BuildingSettings Settings { get; }

        /// <summary>True once the provider has reported where its building stands (see <see cref="SetFootprint"/>).</summary>
        public bool HasFootprint { get; private set; }

        /// <summary>Centre of the building's footprint (XZ).</summary>
        public float2 FootprintCentre { get; private set; }

        /// <summary>Footprint size: x = width along the street, y = depth.</summary>
        public float2 FootprintSize { get; private set; }

        /// <summary>Front door position (XZ).</summary>
        public float2 Door { get; private set; }

        /// <summary>
        /// Reports the placed building's footprint, so later stages (dressing) can find its front
        /// door and keep props clear of it. Providers should call this when they build.
        /// <paramref name="doorOffset"/>: x = to the right of the footprint centre as seen from the
        /// street, y = how far the door is set back from the footprint's front face.
        /// </summary>
        public void SetFootprint(float2 centre, float2 size, float2 doorOffset = default)
        {
            HasFootprint = true;
            FootprintCentre = centre;
            FootprintSize = size;
            Door = centre - Frame.Right * doorOffset.x + Frame.Front * (size.y * 0.5f - doorOffset.y);
        }

        /// <summary>Forgets a reported footprint (when a provider's attempt is thrown away).</summary>
        public void ClearFootprint()
        {
            HasFootprint = false;
        }

        /// <summary>True when the lot has every tag in <paramref name="required"/>.</summary>
        public bool HasTags(List<string> required)
        {
            return HasAll(Lot.tags, required);
        }

        /// <summary>True when <paramref name="have"/> contains every non-empty tag in <paramref name="required"/>.</summary>
        public static bool HasAll(IReadOnlyList<string> have, List<string> required)
        {
            if (required == null)
            {
                return true;
            }

            foreach (var tag in required)
            {
                if (string.IsNullOrEmpty(tag))
                {
                    continue;
                }

                bool found = false;
                if (have != null)
                {
                    for (int i = 0; i < have.Count && !found; i++)
                    {
                        found = have[i] == tag;
                    }
                }

                if (!found)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>A building footprint a provider can place (x = width along the street, y = depth).</summary>
    public struct FootprintOption
    {
        public float2 size;
        public float weight;
    }

    /// <summary>
    /// Optional for building providers: lists the footprints they can build, so lot strategies
    /// (for example <see cref="TerracedLotStrategy"/>) can cut lots to fit them.
    /// </summary>
    public interface IFootprintSource
    {
        /// <summary>
        /// Adds the footprints usable on a lot with <paramref name="tags"/> (district tags only, so
        /// entries that need "corner" are left out). Weights are multiplied by <paramref name="providerWeight"/>.
        /// </summary>
        void CollectFootprints(IReadOnlyList<string> tags, float providerWeight, List<FootprintOption> output);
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
