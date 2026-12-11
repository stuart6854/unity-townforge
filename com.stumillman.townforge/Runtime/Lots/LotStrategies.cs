using System;
using System.Collections.Generic;
using Clipper2Lib;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Detached plots: lots of random width (the profile's frontage range) along every road edge.
    /// Suits suburbs, where buildings sit in their own plot with gaps around them.
    /// </summary>
    [Serializable]
    public class FrontageLotStrategy : ILotStrategy
    {
        [Tooltip("Give each block corner where two roads cross its own lot first (tagged 'corner').")]
        public bool reserveCorners;

        public void Split(LotSplitContext context)
        {
            FrontageLotSplitter.Split(context, reserveCorners, CreatePicker(context.Limits));
        }

        /// <summary>Random widths in the frontage range.</summary>
        internal static LotWidthPicker CreatePicker(LotLimits limits)
        {
            return (ref Unity.Mathematics.Random rng, float remaining, float depth, out float width) =>
                EdgeLotSplitter.PickRandomWidth(ref rng, limits, remaining, out width);
        }
    }

    /// <summary>
    /// Terraced rows: the building is picked first and each lot is cut to its width, so buildings
    /// stand wall to wall. Widths come from the profile's building providers (see
    /// <see cref="IFootprintSource"/>); the Buildings stage then prefers buildings that fill the lot.
    /// Pair with a profile whose building settings have Fill Frontage on and a side gap of 0.
    /// </summary>
    [Serializable]
    public class TerracedLotStrategy : ILotStrategy
    {
        [Tooltip("Give each block corner where two roads cross its own lot first (tagged 'corner').")]
        public bool reserveCorners = true;

        [Tooltip("Extra width added to each lot beyond its building (an alley). 0 = wall to wall.")]
        [Min(0f)] public float gap;

        [Tooltip("On the inside of a curved road, lots are wider at the front than the back, leaving wedge-shaped gaps between the buildings. Where a gap would be wider than this, the row breaks for an alley's width instead. 0 = never break.")]
        [Min(0f)] public float maxWedgeGap = 0.5f;

        private const float FitMargin = 0.05f;

        public void Split(LotSplitContext context)
        {
            var pick = CreatePicker(context);
            if (pick == null)
            {
                context.Warn("the terraced lot strategy found no building footprints in the profile; using random widths.");
                FrontageLotSplitter.Split(context, reserveCorners, FrontageLotStrategy.CreatePicker(context.Limits));
                return;
            }

            // Corner lots are cut to a building's width too, so the row stays wall to wall.
            FrontageLotSplitter.Split(context, reserveCorners, pick, pick, maxWedgeGap, context.State.roadSettings.alleyWidth);
        }

        /// <summary>Picks building widths from the profile's footprints. Null if the profile has none.</summary>
        internal LotWidthPicker CreatePicker(LotSplitContext context)
        {
            var options = new List<FootprintOption>();
            var profile = context.Profile;
            if (profile != null)
            {
                foreach (var provider in profile.providers)
                {
                    if (provider is IFootprintSource source && provider.Weight > 0f)
                    {
                        source.CollectFootprints(profile.tags, provider.Weight, options);
                    }
                }
            }

            if (options.Count == 0)
            {
                return null;
            }

            var settings = profile.buildings ?? new BuildingSettings();
            float extra = 2f * math.max(0f, settings.sideGap) + math.max(0f, gap) + FitMargin;
            float setback = math.max(0f, settings.frontSetback);
            var fitting = new List<FootprintOption>();

            return (ref Unity.Mathematics.Random rng, float remaining, float depth, out float width) =>
            {
                fitting.Clear();
                float total = 0f;
                float narrowest = float.MaxValue;
                foreach (var option in options)
                {
                    if (option.size.y + setback <= depth && option.size.x + extra <= remaining)
                    {
                        fitting.Add(option);
                        total += option.weight;
                    }

                    if (option.size.y + setback <= depth)
                    {
                        narrowest = math.min(narrowest, option.size.x + extra);
                    }
                }

                if (fitting.Count == 0 || total <= 0f)
                {
                    width = 0f;
                    return false;
                }

                float pick = rng.NextFloat(0f, total);
                var chosen = fitting[^1];
                foreach (var option in fitting)
                {
                    pick -= option.weight;
                    if (pick < 0f)
                    {
                        chosen = option;
                        break;
                    }
                }

                width = chosen.size.x + extra;
                if (remaining - width < narrowest)
                {
                    width = remaining; // nothing else fits: this lot takes the rest of the edge
                }

                return true;
            };
        }
    }

    /// <summary>
    /// One lot per block, facing its longest road. For warehouses, landmarks and other big
    /// buildings. Blocks with holes fall back to detached plots.
    /// </summary>
    [Serializable]
    public class WholeBlockLotStrategy : ILotStrategy
    {
        public void Split(LotSplitContext context)
        {
            var outline = context.Outline;
            var block = context.Block;
            var buildable = EdgeLotSplitter.LargestPiece(ClipperUtil.Intersect(BlockGeometry.Buildable(block), BlockGeometry.Area(block)));
            if (block.holes.Count > 0 || buildable == null || buildable.holes.Count > 0)
            {
                new FrontageLotStrategy().Split(context);
                return;
            }

            // Face the longest road edge, or the longest edge if none is a road.
            int front = -1;
            for (int pass = 0; pass < 2 && front < 0; pass++)
            {
                float best = 0f;
                for (int k = 0; k < outline.Count; k++)
                {
                    bool road = k < block.roadEdges.Count && block.roadEdges[k];
                    float length = EdgeLotSplitter.EdgeLength(outline, k);
                    if ((pass == 1 || road) && length > best)
                    {
                        best = length;
                        front = k;
                    }
                }
            }

            int id = context.AllocateId();
            if (front < 0 || id < 0 || buildable.area < context.Limits.minArea)
            {
                return;
            }

            float2 a = outline[front];
            float2 along = math.normalizesafe(outline[(front + 1) % outline.Count] - a);
            float2 inward = new float2(-along.y, along.x);
            float reach = 0f;
            foreach (var point in outline)
            {
                reach = math.max(reach, math.dot(point - a, inward));
            }

            bool corner = EdgeLotSplitter.TouchesCrossingRoad(buildable.outer, outline, block.roadEdges, along, block.pavementWidth);
            context.AddLot(id, buildable.outer, along, EdgeLotSplitter.EdgeLength(outline, front), reach, corner);
        }
    }
}
