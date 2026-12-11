using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Mathematics;

namespace StuMillman.TownForge.Tests
{
    /// <summary>v2 road network invariants: a planar graph, blocks that tile the area with the roads, stable ids.</summary>
    public class RoadNetworkTests
    {
        [TestCaseSource(typeof(GoldenTowns), nameof(GoldenTowns.Names))]
        public void StreetEdgesMeetOnlyAtNodes(string name)
        {
            using var town = Generate(name);
            NetworkChecks.AssertPlanar(town.State);
        }

        [TestCaseSource(typeof(GoldenTowns), nameof(GoldenTowns.Names))]
        public void BlocksAndRoadsTileTheTownArea(string name)
        {
            using var town = Generate(name);
            NetworkChecks.AssertBlocksTileTheArea(town.State);
        }

        [TestCaseSource(typeof(GoldenTowns), nameof(GoldenTowns.Names))]
        public void IdsAreUniqueAndRepeatable(string name)
        {
            using var town = Generate(name);
            var state = town.State;
            NetworkChecks.AssertUniqueIds(state);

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
    }
}
