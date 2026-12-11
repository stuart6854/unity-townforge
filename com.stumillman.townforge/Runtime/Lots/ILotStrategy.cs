using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// How a district splits its blocks into lots (detached plots, terraced rows, one big lot...).
    /// Implementations must be [Serializable] classes (stored with [SerializeReference]) and must
    /// only use RNGs from <see cref="LotSplitContext.CreateRng"/>.
    /// </summary>
    public interface ILotStrategy
    {
        void Split(LotSplitContext context);
    }

    /// <summary>Lot settings clamped to safe values. [Min] only applies in the Inspector.</summary>
    public struct LotLimits
    {
        public float minFrontage, maxFrontage, minDepth, maxDepth, minArea;

        public static LotLimits From(LotSettings settings)
        {
            settings ??= new LotSettings();
            var limits = new LotLimits
            {
                minFrontage = math.max(1f, settings.minFrontage),
                minDepth = math.max(1f, settings.minDepth),
            };
            limits.maxFrontage = math.max(limits.minFrontage, settings.maxFrontage);
            limits.maxDepth = math.max(limits.minDepth, settings.maxDepth);
            limits.minArea = 0.5f * limits.minFrontage * limits.minDepth;
            return limits;
        }
    }

    /// <summary>One block being split: its district, profile and limits, and where new lots go.</summary>
    public sealed class LotSplitContext
    {
        /// <summary>Most lots one block can have (lot IDs are block ID × this + index).</summary>
        public const int MaxLotsPerBlock = 1024;

        /// <summary>Tag added to lots that face two different roads (or that a strategy cut as a corner).</summary>
        public const string CornerTag = "corner";

        private readonly GenerationContext _generation;
        private int _nextIndex;

        public LotSplitContext(GenerationContext generation, Block block, int districtIndex, DistrictProfile profile)
        {
            _generation = generation;
            Block = block;
            DistrictIndex = districtIndex;
            Profile = profile;
            Limits = LotLimits.From(profile != null ? profile.lots : null);

            Outline = new List<float2>(block.outline.Count);
            foreach (var point in block.outline)
            {
                Outline.Add(point.xz);
            }
        }

        public TownGenerationState State => _generation.State;
        public Block Block { get; }
        /// <summary>The block outline on the XZ plane (counter-clockwise).</summary>
        public List<float2> Outline { get; }
        public int DistrictIndex { get; }
        /// <summary>May be null (no default profile): use built-in settings and add no tags.</summary>
        public DistrictProfile Profile { get; }
        public LotLimits Limits { get; }

        /// <summary>RNG for one part of this block (for example an edge index). Same inputs, same numbers.</summary>
        public Unity.Mathematics.Random CreateRng(int stream)
        {
            return _generation.CreateRng(Block.id, stream);
        }

        /// <summary>
        /// Reserves the next lot ID in this block. IDs are allocated even for lots that end up dropped,
        /// so they depend only on the order of the cuts. Returns -1 when the block is full.
        /// </summary>
        public int AllocateId()
        {
            if (_nextIndex >= MaxLotsPerBlock)
            {
                return -1;
            }

            return Block.id * MaxLotsPerBlock + ++_nextIndex;
        }

        /// <summary>
        /// Adds a lot. <paramref name="along"/> is the street direction with the block on its left
        /// (counter-clockwise edge direction); the lot faces the street to its right.
        /// </summary>
        public Lot AddLot(int id, List<float2> outline, float2 along, float frontage, float depth, bool corner)
        {
            var lot = new Lot
            {
                id = id,
                blockId = Block.id,
                frontDirection = new float3(along.y, 0f, -along.x),
                frontageWidth = frontage,
                depth = depth,
                districtIndex = DistrictIndex,
            };

            foreach (var corner2 in outline)
            {
                var point = new float3(corner2.x, 0f, corner2.y);
                point.y = _generation.Heights.SampleHeight(point);
                lot.outline.Add(point);
            }

            if (Profile != null)
            {
                foreach (var tag in Profile.tags)
                {
                    if (!string.IsNullOrEmpty(tag) && !lot.tags.Contains(tag))
                    {
                        lot.tags.Add(tag);
                    }
                }
            }

            LotClassifier.Classify(lot, Block);
            // Corners: the strategy says so, or the lot faces two different roads. Blocks from
            // before v2 step 3 don't know their roads, so test for a crossing road edge instead.
            corner |= Block.edgeStreetIds.Count > 0
                ? LotClassifier.FacesTwoRoads(lot)
                : EdgeLotSplitter.TouchesCrossingRoad(outline, Outline, Block.roadEdges, along, Block.pavementWidth);
            if (corner)
            {
                lot.tags.Add(CornerTag);
            }

            _generation.State.lots.Add(lot);
            return lot;
        }

        /// <summary>Logs a warning once per block for a problem with the strategy's settings.</summary>
        public void Warn(string message)
        {
            Debug.LogWarning($"TownForge: block {Block.id}: {message}");
        }
    }
}
