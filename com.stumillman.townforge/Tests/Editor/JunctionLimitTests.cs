using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Mathematics;

namespace StuMillman.TownForge.Tests
{
    /// <summary>Hand-drawn roads passing through or near grid junctions: one junction, at most four roads.</summary>
    public class JunctionLimitTests
    {
        [TestCase(0f, 0f)]
        [TestCase(3f, 0f)]
        [TestCase(6f, 0f)]
        [TestCase(3f, 5f)]
        public void AHandRoadNearAGridJunctionMakesOneFourWayJunction(float offset, float cornerRadius)
        {
            float2 junction = CentralGridJunction();
            using var town = new TestTown();
            town.State.roadSettings.cornerRadius = cornerRadius;
            // A 35 degree road passing the grid junction, `offset` metres to the side.
            float2 along = math.normalize(new float2(1f, 0.7f));
            float2 side = new float2(-along.y, along.x);
            float2 through = junction + side * offset;
            var road = town.State.roadLayout.AddPath(RoadClass.Main);
            road.knots.Add(new RoadKnot(through - along * 300f));
            road.knots.Add(new RoadKnot(through + along * 300f));
            town.GenerateAll(StageId.Lots);
            var streets = town.State.streets;

            var degree = streets.nodes.ToDictionary(n => n.id, n => streets.edges.Count(e => e.fromNode == n.id) + streets.edges.Count(e => e.toNode == n.id));
            foreach (var node in streets.nodes)
            {
                Assert.That(degree[node.id], Is.LessThanOrEqualTo(4), $"junction at {node.position.xz} has {degree[node.id]} roads");
            }

            var junctions = streets.nodes.Where(n => degree[n.id] >= 3).ToList();
            float reach = town.State.roadSettings.roadWidth + 2f * cornerRadius;
            for (int i = 0; i < junctions.Count; i++)
            {
                for (int j = i + 1; j < junctions.Count; j++)
                {
                    Assert.That(math.distance(junctions[i].position.xz, junctions[j].position.xz), Is.GreaterThanOrEqualTo(reach - 0.01f),
                        $"junctions at {junctions[i].position.xz} and {junctions[j].position.xz} are too close");
                }
            }

            // The hand-drawn road is still straight and unbroken.
            var hand = streets.edges.Where(e => e.pathId == road.id).ToList();
            Assert.That(hand, Is.Not.Empty);
            foreach (var point in hand.SelectMany(e => e.Points2D()))
            {
                Assert.That(math.abs(math.dot(point - through, side)), Is.LessThan(0.01f), $"hand-drawn road moved at {point}");
            }

            Assert.That(streets.nodes.Count(n => n.kind == NodeKind.BoundaryExit && streets.edges.Any(e => e.pathId == road.id && (e.fromNode == n.id || e.toNode == n.id))), Is.EqualTo(2));
            NetworkChecks.AssertAll(town.State);
            NetworkChecks.AssertLotsFit(town.State);
        }

        [Test]
        public void GridRoadsGivingWayLeaveNoDeadEnds()
        {
            using var town = new TestTown();
            // 15 degrees off the grid: the grid roads running alongside give way.
            var road = town.State.roadLayout.AddPath(RoadClass.Main);
            road.knots.Add(new RoadKnot(new float2(-200f, -30f)));
            road.knots.Add(new RoadKnot(new float2(200f, 77f)));
            town.GenerateAll(StageId.Lots);

            Assert.That(town.State.streets.nodes.Count(n => n.kind == NodeKind.DeadEnd), Is.EqualTo(0));
            NetworkChecks.AssertAll(town.State);
            NetworkChecks.AssertLotsFit(town.State);
        }

        [Test]
        public void HandDrawnJunctionsCloseTogetherAreLeftAsDrawn()
        {
            using var town = new TestTown();
            town.State.roadSettings.generator = RoadGenerator.None;
            var main = town.State.roadLayout.AddPath(RoadClass.Main);
            main.knots.Add(new RoadKnot(new float2(-110f, 0f)));
            main.knots.Add(new RoadKnot(new float2(110f, 0f)));
            foreach (float x in new[] { 0f, 6f })
            {
                var side = town.State.roadLayout.AddPath(RoadClass.Secondary);
                side.knots.Add(new RoadKnot(new float2(x, 0f)));
                side.knots.Add(new RoadKnot(new float2(x + (x > 0f ? 60f : -60f), 80f)));
            }

            town.GenerateAll(StageId.Roads);
            var streets = town.State.streets;
            int junctions = streets.nodes.Count(n => streets.edges.Count(e => e.fromNode == n.id || e.toNode == n.id) >= 3);
            Assert.That(junctions, Is.EqualTo(2));
        }

        [Test]
        public void TheLimitAppliesToGridJunctionsToo()
        {
            using var limited = new TestTown();
            limited.State.roadSettings.maxJunctionArms = 3;
            limited.GenerateAll(StageId.Roads);
            using var plain = new TestTown();
            plain.GenerateAll(StageId.Roads);

            // The limit applies to grid junctions too: with 3, four-way grid junctions lose an arm.
            Assert.That(limited.State.streets.edges.Count, Is.LessThan(plain.State.streets.edges.Count));
            NetworkChecks.AssertAll(limited.State);
        }

        private static float2 CentralGridJunction()
        {
            using var grid = new TestTown();
            grid.GenerateAll(StageId.Roads);
            var streets = grid.State.streets;
            return streets.nodes
                .Where(n => streets.edges.Count(e => e.fromNode == n.id || e.toNode == n.id) == 4)
                .OrderBy(n => math.lengthsq(n.position.xz))
                .First().position.xz;
        }
    }
}
