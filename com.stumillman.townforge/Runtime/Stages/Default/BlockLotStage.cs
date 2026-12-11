using System.Collections.Generic;
using Clipper2Lib;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// v1 lot stage: splits each Normal block into lots along its road-facing edges.
    /// Lots are cut at right angles to the road, then clipped to what is left of the block,
    /// so lots at corners, boundaries and holes come out as polygons. Edges are filled
    /// longest first; each lot is removed from the block before the next one is cut.
    /// Each block uses the lot settings of the district under its centre, and its lots get that
    /// district's tags (plus "corner" where a lot also touches a crossing road).
    /// Designer overrides are re-applied afterwards.
    /// </summary>
    public sealed class BlockLotStage : IGenerationStage
    {
        private const int MaxLotsPerBlock = 1024;
        private const float OnEdgeTolerance = 0.05f;
        private const float ParallelDot = 0.7f;

        /// <summary>Tag added to lots that touch two roads that cross.</summary>
        public const string CornerTag = "corner";

        public StageId Id => StageId.Lots;

        /// <summary>Lot ID from its block and its index within the block.</summary>
        public static int MakeLotId(int blockId, int indexInBlock)
        {
            return blockId * MaxLotsPerBlock + indexInBlock + 1;
        }

        public void Generate(GenerationContext context)
        {
            var state = context.State;
            state.lots.Clear();
            if (state.defaultProfile == null)
            {
                Debug.LogWarning("TownForge: no default district profile; blocks outside every district use built-in lot settings and get no buildings.");
            }

            foreach (var block in state.blocks)
            {
                if (block.kind != BlockKind.Normal || block.outline.Count < 3)
                {
                    continue;
                }

                if (block.id > int.MaxValue / MaxLotsPerBlock - 1)
                {
                    Debug.LogWarning($"TownForge: block {block.id} has too large an ID for lot IDs; skipped.");
                    continue;
                }

                int district = DistrictUtil.Find(state.districts, block.Centroid);
                var profile = state.GetProfile(district);
                var target = new Target
                {
                    districtIndex = district,
                    tags = profile != null ? profile.tags : null,
                    limits = Limits.From(profile != null ? profile.lots : null),
                };
                SplitBlock(context, block, target);
            }

            ApplyOverrides(state);
        }

        public void Clear(TownGenerationState state)
        {
            state.lots.Clear();
            state.lotOverrides.Clear();
        }

        public void OnUpstreamRegenerated(TownGenerationState state)
        {
            // New blocks mean new lots, so edits keyed by the old lots no longer apply.
            state.lotOverrides.Clear();
        }

        public bool HasDesignerEdits(TownGenerationState state)
        {
            return state.lotOverrides.Count > 0;
        }

        private static void SplitBlock(GenerationContext context, Block block, Target target)
        {
            var limits = target.limits;
            var outline = new List<float2>(block.outline.Count);
            foreach (var point in block.outline)
            {
                outline.Add(point.xz);
            }

            // What is left of the block to cut lots from.
            var region = new PathsD { ClipperUtil.ToPath(outline) };
            foreach (var hole in block.holes)
            {
                region.Add(ClipperUtil.ToPath(hole.points));
            }

            // Road edges, longest first (index breaks ties), so lots line up along the long sides.
            var edges = new List<int>();
            for (int k = 0; k < outline.Count && k < block.roadEdges.Count; k++)
            {
                if (block.roadEdges[k])
                {
                    edges.Add(k);
                }
            }

            edges.Sort((a, b) =>
            {
                int byLength = EdgeLength(outline, b).CompareTo(EdgeLength(outline, a));
                return byLength != 0 ? byLength : a.CompareTo(b);
            });

            int indexInBlock = 0;
            var quad = new List<float2>(4);

            foreach (int edge in edges)
            {
                float2 a = outline[edge];
                float2 b = outline[(edge + 1) % outline.Count];
                float length = math.distance(a, b);
                if (length < limits.minFrontage)
                {
                    continue;
                }

                float2 along = (b - a) / length;
                // Outline is counter-clockwise, so the inside is to the left of each edge.
                float2 inward = new float2(-along.y, along.x);

                // How far the block reaches from this edge. Two roads facing each other share it.
                float reach = 0f;
                foreach (var point in outline)
                {
                    reach = math.max(reach, math.dot(point - a, inward));
                }

                if (reach < limits.minDepth)
                {
                    continue;
                }

                float depth = reach >= 2f * limits.minDepth ? reach * 0.5f : reach;
                depth = math.min(depth, limits.maxDepth);

                // Per-edge stream: the re-roll slot of the seed is used for the edge index.
                var rng = context.CreateRng(block.id, edge + 1);
                float position = 0f;
                while (length - position >= limits.minFrontage && indexInBlock < MaxLotsPerBlock)
                {
                    float width = rng.NextFloat(limits.minFrontage, limits.maxFrontage);
                    if (length - (position + width) < limits.minFrontage)
                    {
                        width = length - position; // absorb the remainder
                    }

                    quad.Clear();
                    quad.Add(a + along * position);
                    quad.Add(a + along * (position + width));
                    quad.Add(a + along * (position + width) + inward * depth);
                    quad.Add(a + along * position + inward * depth);
                    position += width;

                    // IDs are allocated even for dropped lots, so they depend only on the block.
                    int id = MakeLotId(block.id, indexInBlock++);

                    var piece = LargestPiece(ClipperUtil.Intersect(new PathsD { ClipperUtil.ToPath(quad) }, region));
                    if (piece == null || piece.holes.Count > 0 || piece.area < limits.minArea)
                    {
                        continue;
                    }

                    region = ClipperUtil.Difference(region, new PathsD { ClipperUtil.ToPath(piece.outer) });
                    var lot = CreateLot(id, block.id, piece.outer, along, width, depth, context.Heights);
                    lot.districtIndex = target.districtIndex;
                    if (target.tags != null)
                    {
                        foreach (var tag in target.tags)
                        {
                            if (!string.IsNullOrEmpty(tag) && !lot.tags.Contains(tag))
                            {
                                lot.tags.Add(tag);
                            }
                        }
                    }

                    if (TouchesCrossingRoad(piece.outer, outline, block.roadEdges, along) && !lot.tags.Contains(CornerTag))
                    {
                        lot.tags.Add(CornerTag);
                    }

                    context.State.lots.Add(lot);
                }
            }
        }

        /// <summary>True when an edge of the lot lies along a road edge of the block that isn't parallel to its frontage.</summary>
        private static bool TouchesCrossingRoad(List<float2> lot, List<float2> block, List<bool> roadEdges, float2 along)
        {
            for (int k = 0; k < block.Count && k < roadEdges.Count; k++)
            {
                if (!roadEdges[k])
                {
                    continue;
                }

                float2 c = block[k];
                float2 d = block[(k + 1) % block.Count];
                float2 direction = math.normalizesafe(d - c);
                if (math.abs(math.dot(direction, along)) > ParallelDot)
                {
                    continue; // the frontage road, or the one behind
                }

                for (int i = 0; i < lot.Count; i++)
                {
                    float2 p = lot[i];
                    float2 q = lot[(i + 1) % lot.Count];
                    if (math.distancesq(p, q) > 0.25f &&
                        DistanceToSegment(p, c, d) < OnEdgeTolerance &&
                        DistanceToSegment(q, c, d) < OnEdgeTolerance)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static float DistanceToSegment(float2 point, float2 a, float2 b)
        {
            float2 ab = b - a;
            float lengthSq = math.lengthsq(ab);
            float t = lengthSq > 0f ? math.saturate(math.dot(point - a, ab) / lengthSq) : 0f;
            return math.distance(point, a + ab * t);
        }

        private static float EdgeLength(List<float2> outline, int edge)
        {
            return math.distance(outline[edge], outline[(edge + 1) % outline.Count]);
        }

        private static PolygonShape LargestPiece(List<PolygonShape> pieces)
        {
            PolygonShape best = null;
            foreach (var piece in pieces)
            {
                if (best == null || piece.area > best.area)
                {
                    best = piece;
                }
            }

            return best;
        }

        private static Lot CreateLot(int id, int blockId, List<float2> outline, float2 along, float width, float depth, IHeightProvider heights)
        {
            var lot = new Lot
            {
                id = id,
                blockId = blockId,
                // Outward normal of a counter-clockwise edge: towards the road.
                frontDirection = new float3(along.y, 0f, -along.x),
                frontageWidth = width,
                depth = depth,
            };

            foreach (var corner in outline)
            {
                var point = new float3(corner.x, 0f, corner.y);
                point.y = heights.SampleHeight(point);
                lot.outline.Add(point);
            }

            return lot;
        }

        private static void ApplyOverrides(TownGenerationState state)
        {
            int removed = state.lotOverrides.RemoveAll(edit => FindMatchingLot(state, edit) < 0);
            if (removed > 0)
            {
                Debug.LogWarning($"TownForge: {removed} lot edit(s) no longer match a lot and were removed.");
            }

            foreach (var edit in state.lotOverrides)
            {
                int index = FindMatchingLot(state, edit);
                if (index < 0)
                {
                    continue;
                }

                switch (edit.kind)
                {
                    case LotOverrideKind.Delete:
                        state.lots.RemoveAt(index);
                        break;
                    case LotOverrideKind.ReplaceOutline:
                        if (edit.outline.Count >= 3)
                        {
                            state.lots[index].outline = new List<float3>(edit.outline);
                        }
                        break;
                }
            }
        }

        /// <summary>Index of the lot the edit belongs to: same ID and centre still in place. -1 if none.</summary>
        private static int FindMatchingLot(TownGenerationState state, LotOverride edit)
        {
            int index = state.lots.FindIndex(lot => lot.id == edit.lotId);
            if (index < 0)
            {
                return -1;
            }

            return math.distance(state.lots[index].Centroid, edit.centroid) <= LotOverride.MatchTolerance ? index : -1;
        }

        private struct Limits
        {
            public float minFrontage, maxFrontage, minDepth, maxDepth, minArea;

            /// <summary>[Min] only applies in the Inspector; clamp here so code-set values can't stall the loops.</summary>
            public static Limits From(LotSettings settings)
            {
                settings ??= new LotSettings();
                var limits = new Limits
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

        private struct Target
        {
            public int districtIndex;
            public List<string> tags;
            public Limits limits;
        }
    }
}
