using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using NUnit.Framework;
using Unity.Mathematics;

namespace StuMillman.TownForge.Tests
{
    /// <summary>Invariants every generated road network must keep, shared by the road tests.</summary>
    internal static class NetworkChecks
    {
        private const double AreaTolerance = 0.5;
        private const double LotTolerance = 0.05;
        private const int Precision = 4;

        /// <summary>Street edges only meet at their end nodes.</summary>
        public static void AssertPlanar(TownGenerationState state)
        {
            var edges = state.streets.edges;
            for (int i = 0; i < edges.Count; i++)
            {
                for (int j = i + 1; j < edges.Count; j++)
                {
                    Assert.That(Cross(edges[i].Points2D(), edges[j].Points2D()), Is.False, $"edges {edges[i].id} and {edges[j].id} cross away from a node");
                }
            }
        }

        /// <summary>Blocks don't overlap each other or the carriageway, stay inside the area, and with the roads cover it.</summary>
        public static void AssertBlocksTileTheArea(TownGenerationState state)
        {
            var area = ClipperUtil.AreaPaths(state);
            var carriageway = RoadGeometry.Build(state.streets, TownArea.FromState(state)).Carriageway;
            var blocks = new PathsD();
            double blockSum = 0;
            foreach (var block in state.blocks)
            {
                var paths = BlockGeometry.Area(block);
                blocks.AddRange(paths);
                blockSum += Clipper.Area(Clipper.Union(paths, new PathsD(), FillRule.EvenOdd, Precision));
            }

            var blockUnion = Clipper.Union(blocks, new PathsD(), FillRule.EvenOdd, Precision);
            Assert.That(blockSum - Clipper.Area(blockUnion), Is.LessThan(AreaTolerance), "blocks overlap each other");

            double onRoad = Clipper.Area(Clipper.Intersect(blockUnion, carriageway, FillRule.NonZero, Precision));
            Assert.That(onRoad, Is.LessThan(AreaTolerance), "blocks overlap the carriageway");

            double outside = Clipper.Area(Clipper.Difference(blockUnion, area, FillRule.NonZero, Precision));
            Assert.That(outside, Is.LessThan(AreaTolerance), "blocks reach outside the town area");

            // Pieces under the minimum block size are dropped, so allow a little uncovered area per block.
            var covered = Clipper.Union(blockUnion, carriageway, FillRule.NonZero, Precision);
            double uncovered = Clipper.Area(Clipper.Difference(area, covered, FillRule.NonZero, Precision));
            Assert.That(uncovered, Is.LessThan(4.0 * (state.blocks.Count + 1)), "part of the area is neither block nor road");
        }

        public static void AssertUniqueIds(TownGenerationState state)
        {
            AssertUnique(state.streets.nodes.Select(n => n.id), "node");
            AssertUnique(state.streets.edges.Select(e => e.id), "edge");
            AssertUnique(state.blocks.Select(b => b.id), "block");
        }

        /// <summary>Lots lie inside their block's buildable area and don't overlap.</summary>
        public static void AssertLotsFit(TownGenerationState state)
        {
            foreach (var group in state.lots.GroupBy(l => l.blockId))
            {
                var block = state.blocks.First(b => b.id == group.Key);
                var buildable = Clipper.Intersect(BlockGeometry.Buildable(block), BlockGeometry.Area(block), FillRule.NonZero);
                foreach (var lot in group)
                {
                    double outside = Clipper.Area(Clipper.Difference(new PathsD { ClipperUtil.ToPath(lot.outline) }, buildable, FillRule.NonZero));
                    Assert.That(outside, Is.LessThan(LotTolerance), $"lot {lot.id} pokes out of block {block.id}'s buildable area");
                }

                var paths = new PathsD(group.Select(l => ClipperUtil.ToPath(l.outline)));
                double sum = group.Sum(l => math.abs(Clipper.Area(ClipperUtil.ToPath(l.outline))));
                double union = Clipper.Area(Clipper.Union(paths, new PathsD(), FillRule.NonZero, Precision));
                Assert.That(sum - union, Is.LessThan(LotTolerance), $"lots in block {group.Key} overlap");
            }
        }

        public static void AssertAll(TownGenerationState state)
        {
            AssertPlanar(state);
            AssertBlocksTileTheArea(state);
            AssertUniqueIds(state);
        }

        private static void AssertUnique(IEnumerable<int> ids, string what)
        {
            var list = ids.ToList();
            Assert.That(list.Distinct().Count(), Is.EqualTo(list.Count), $"{what} ids repeat");
        }

        private static bool Cross(List<float2> a, List<float2> b)
        {
            for (int i = 0; i + 1 < a.Count; i++)
            {
                for (int j = 0; j + 1 < b.Count; j++)
                {
                    if (Polygon2D.SegmentsCross(a[i], a[i + 1], b[j], b[j + 1]))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
