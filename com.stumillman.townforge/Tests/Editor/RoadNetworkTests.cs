using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using NUnit.Framework;
using Unity.Mathematics;

namespace StuMillman.TownForge.Tests
{
    /// <summary>v2 road network invariants: a planar graph, blocks that tile the area with the roads, stable ids.</summary>
    public class RoadNetworkTests
    {
        private const double AreaTolerance = 0.5;
        private const int Precision = 4;

        [TestCaseSource(typeof(GoldenTowns), nameof(GoldenTowns.Names))]
        public void StreetEdgesMeetOnlyAtNodes(string name)
        {
            using var town = Generate(name);
            var edges = town.State.streets.edges;
            for (int i = 0; i < edges.Count; i++)
            {
                for (int j = i + 1; j < edges.Count; j++)
                {
                    Assert.That(Cross(edges[i].Points2D(), edges[j].Points2D()), Is.False, $"edges {edges[i].id} and {edges[j].id} cross away from a node");
                }
            }
        }

        [TestCaseSource(typeof(GoldenTowns), nameof(GoldenTowns.Names))]
        public void BlocksAndRoadsTileTheTownArea(string name)
        {
            using var town = Generate(name);
            var state = town.State;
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

            var covered = Clipper.Union(blockUnion, carriageway, FillRule.NonZero, Precision);
            double uncovered = Clipper.Area(Clipper.Difference(area, covered, FillRule.NonZero, Precision));
            Assert.That(uncovered, Is.LessThan(4.0 * (state.blocks.Count + 1)), "part of the area is neither block nor road");
        }

        [TestCaseSource(typeof(GoldenTowns), nameof(GoldenTowns.Names))]
        public void IdsAreUniqueAndRepeatable(string name)
        {
            using var town = Generate(name);
            var state = town.State;
            AssertUnique(state.streets.nodes.Select(n => n.id), "node");
            AssertUnique(state.streets.edges.Select(e => e.id), "edge");
            AssertUnique(state.blocks.Select(b => b.id), "block");

            var edgeIds = state.streets.edges.Select(e => e.id).ToList();
            var blockIds = state.blocks.Select(b => b.id).ToList();
            new TownGenerator(state, TownForgeStages.CreateDefault()).Clear(StageId.Roads);
            town.GenerateAll(StageId.Roads);

            Assert.That(state.streets.edges.Select(e => e.id), Is.EqualTo(edgeIds));
            Assert.That(state.blocks.Select(b => b.id), Is.EqualTo(blockIds));
        }

        [Test]
        public void TheLargestLotIdFitsInAnInt()
        {
            long largest = (long)RoadIds.MaxBlockId * LotSplitContext.MaxLotsPerBlock + LotSplitContext.MaxLotsPerBlock - 1;
            Assert.That(largest, Is.LessThanOrEqualTo(int.MaxValue));
        }

        [Test]
        public void EveryRoadEdgeOfABlockIsInAFrontage()
        {
            using var town = Generate("grid-l-shape");
            foreach (var block in town.State.blocks)
            {
                int inFrontages = block.frontages.Sum(f => f.count);
                Assert.That(inFrontages, Is.EqualTo(block.roadEdges.Count(isRoad => isRoad)), $"block {block.id}");
                foreach (var frontage in block.frontages)
                {
                    Assert.That(frontage.pathId, Is.EqualTo(RoadIds.PathOf(frontage.firstEdgeId)));
                    Assert.That(frontage.side, Is.EqualTo(1).Or.EqualTo(-1));
                }
            }

            Assert.That(town.State.blocks.SelectMany(b => b.frontages).Any(f => f.cornerNodeBefore >= 0 || f.cornerNodeAfter >= 0), "grid blocks have junction corners");
        }

        [Test]
        public void AVersion5StateMigratesAndKeepsItsBlockEdits()
        {
            using var town = new TestTown();
            var state = town.State;

            // Build a v1 town with a v1 block edit, then make it look like a saved v5 asset.
            var v1 = new TownGenerator(state, new IGenerationStage[] { new GridRoadStage(), new BlockLotStage(), new LotBuildingStage(), new LotDressingStage() });
            v1.Generate(StageId.Roads);
            var park = state.blocks[state.blocks.Count / 2];
            park.kind = BlockKind.Park;
            state.blockOverrides.Add(new BlockOverride { blockId = park.id, centroid = park.Centroid, kind = BlockKind.Park });
            v1.Accept(StageId.Roads);
            foreach (var edge in state.streets.edges)
            {
                edge.points.Clear();
            }

            state.dataVersion = 5;
            state.GetStage(StageId.Roads); // runs the migration

            Assert.That(state.dataVersion, Is.EqualTo(TownGenerationState.CurrentDataVersion));
            Assert.That(state.LegacyBlockIds, Is.True);
            Assert.That(state.streets.edges.All(e => e.points.Count == 2), "edges get their centreline");
            Assert.That(park.frontages.Count, Is.EqualTo(park.roadEdges.Count(isRoad => isRoad)), "blocks get frontages");

            float2 centroid = park.Centroid;
            town.CreateGenerator().Generate(StageId.Roads);

            Assert.That(state.LegacyBlockIds, Is.False);
            var block = state.blocks.Single(b => math.distance(b.Centroid, centroid) < BlockOverride.MatchTolerance);
            Assert.That(block.kind, Is.EqualTo(BlockKind.Park));
            Assert.That(state.blockOverrides.Single().blockId, Is.EqualTo(block.id));
        }

        private static TestTown Generate(string name)
        {
            var town = new TestTown();
            GoldenTowns.Configure(name, town);
            town.GenerateAll(StageId.Roads);
            Assert.That(town.State.blocks, Is.Not.Empty);
            return town;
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
