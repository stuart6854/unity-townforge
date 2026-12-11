using System.Linq;
using NUnit.Framework;
using Unity.Mathematics;

namespace StuMillman.TownForge.Tests
{
    /// <summary>Limiting how many generated roads run out of town.</summary>
    public class RoadExitTests
    {
        [TestCase(0)]
        [TestCase(3)]
        [TestCase(6)]
        public void OnlyTheChosenNumberOfGridRoadsLeaveTown(int maxExits)
        {
            using var all = new TestTown();
            all.GenerateAll(StageId.Roads);
            int unlimited = Exits(all.State);
            Assert.That(unlimited, Is.GreaterThan(maxExits));

            using var town = new TestTown();
            town.State.roadSettings.limitExits = true;
            town.State.roadSettings.maxExits = maxExits;
            town.GenerateAll(StageId.Lots);

            Assert.That(Exits(town.State), Is.EqualTo(maxExits));
            Assert.That(town.State.streets.nodes.Count(n => n.kind == NodeKind.DeadEnd), Is.EqualTo(0), "cut roads stop at a junction, not in a dead end");
            NetworkChecks.AssertAll(town.State);
            NetworkChecks.AssertLotsFit(town.State);
        }

        [Test]
        public void ExitsAreSpreadRoundTheEdge()
        {
            using var town = new TestTown();
            town.State.roadSettings.limitExits = true;
            town.State.roadSettings.maxExits = 4;
            town.GenerateAll(StageId.Roads);

            var exits = town.State.streets.nodes.Where(n => n.kind == NodeKind.BoundaryExit).Select(n => n.position.xz).ToList();
            float2 centre = exits.Aggregate(float2.zero, (sum, p) => sum + p) / exits.Count;
            var angles = exits.Select(p => math.atan2(p.y - centre.y, p.x - centre.x)).OrderBy(a => a).ToList();
            for (int i = 0; i < angles.Count; i++)
            {
                float next = i + 1 < angles.Count ? angles[i + 1] : angles[0] + 2f * math.PI;
                Assert.That(next - angles[i], Is.LessThan(math.PI), "no half of the town without an exit");
            }
        }

        [Test]
        public void HandDrawnRoadsAlwaysLeaveTown()
        {
            using var town = new TestTown();
            town.State.roadSettings.limitExits = true;
            town.State.roadSettings.maxExits = 0;
            var road = town.State.roadLayout.AddPath(RoadClass.Main);
            road.knots.Add(new RoadKnot(new float2(-130f, -70f)));
            road.knots.Add(new RoadKnot(new float2(130f, 75f)));
            town.GenerateAll(StageId.Roads);

            var exits = town.State.streets.nodes.Where(n => n.kind == NodeKind.BoundaryExit).ToList();
            Assert.That(exits.Count, Is.EqualTo(2));
            foreach (var exit in exits)
            {
                Assert.That(town.State.streets.edges.Any(e => (e.fromNode == exit.id || e.toNode == exit.id) && e.pathId == road.id));
            }

            NetworkChecks.AssertAll(town.State);
        }

        [Test]
        public void TheSameSeedPicksTheSameExits()
        {
            string Run()
            {
                using var town = new TestTown();
                town.State.roadSettings.limitExits = true;
                town.State.roadSettings.maxExits = 5;
                town.GenerateAll(StageId.Roads);
                return string.Join(",", town.State.streets.edges.Select(e => e.id));
            }

            Assert.That(Run(), Is.EqualTo(Run()));
        }

        private static int Exits(TownGenerationState state)
        {
            return state.streets.nodes.Count(n => n.kind == NodeKind.BoundaryExit);
        }
    }
}
