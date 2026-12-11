using System.Linq;
using NUnit.Framework;
using StuMillman.TownForge.Editor;
using Unity.Mathematics;

namespace StuMillman.TownForge.Tests
{
    /// <summary>Hand-drawn roads (v2 step 2): junctions from drawn ends, giving way, stable ids, editing.</summary>
    public class HandDrawnRoadTests
    {
        // TestTown's bounds are 200 x 150 m centred on the origin: x -100..100, z -75..75.

        [Test]
        public void ADiagonalRoadAcrossTheGridKeepsEveryInvariant()
        {
            using var town = new TestTown();
            AddRoad(town, RoadClass.Main, new float2(-110f, -85f), new float2(110f, 70f));
            town.GenerateAll();

            NetworkChecks.AssertAll(town.State);
            NetworkChecks.AssertLotsFit(town.State);
            Assert.That(town.State.streets.edges.Any(e => e.pathId == 1), "the diagonal road is in the graph");
            Assert.That(town.State.buildings, Is.Not.Empty);
        }

        [Test]
        public void AnEndJustShortOfARoadJoinsIt()
        {
            using var town = HandDrawnOnly();
            AddRoad(town, RoadClass.Main, new float2(-110f, 0f), new float2(110f, 0f));
            AddRoad(town, RoadClass.Secondary, new float2(0f, 80f), new float2(0f, 1.5f));
            town.GenerateAll(StageId.Roads);

            AssertJunctionNear(town.State, float2.zero, 3);
            Assert.That(town.State.streets.nodes.Any(n => n.kind == NodeKind.DeadEnd), Is.False);
            NetworkChecks.AssertAll(town.State);
        }

        [Test]
        public void AnEndOvershootingARoadIsTrimmed()
        {
            using var town = HandDrawnOnly();
            AddRoad(town, RoadClass.Main, new float2(-110f, 0f), new float2(110f, 0f));
            AddRoad(town, RoadClass.Main, new float2(0f, 80f), new float2(0f, -3f));
            town.GenerateAll(StageId.Roads);

            AssertJunctionNear(town.State, float2.zero, 3);
            Assert.That(town.State.streets.nodes.Any(n => n.kind == NodeKind.DeadEnd), Is.False);
            NetworkChecks.AssertAll(town.State);
        }

        [Test]
        public void RoadsDrawnEndToEndMeetAtACorner()
        {
            using var town = HandDrawnOnly();
            AddRoad(town, RoadClass.Main, new float2(-110f, 0f), new float2(0f, 0f));
            AddRoad(town, RoadClass.Main, new float2(0.5f, 0.5f), new float2(0f, 80f));
            town.GenerateAll(StageId.Roads);

            AssertJunctionNear(town.State, float2.zero, 2);
            Assert.That(town.State.streets.nodes.Any(n => n.kind == NodeKind.DeadEnd), Is.False);
            NetworkChecks.AssertAll(town.State);
        }

        [Test]
        public void ARoadEndingInsideTheTownIsADeadEnd()
        {
            using var town = HandDrawnOnly();
            AddRoad(town, RoadClass.Main, new float2(-110f, 0f), new float2(110f, 0f));
            AddRoad(town, RoadClass.Alley, new float2(30f, 0f), new float2(30f, 40f));
            town.GenerateAll(StageId.Lots);

            Assert.That(town.State.streets.nodes.Count(n => n.kind == NodeKind.DeadEnd), Is.EqualTo(1));
            NetworkChecks.AssertAll(town.State);
            NetworkChecks.AssertLotsFit(town.State);
        }

        [Test]
        public void AddingARoadKeepsTheIdsOfRoadsItDoesNotTouch()
        {
            using var town = HandDrawnOnly();
            AddRoad(town, RoadClass.Main, new float2(-110f, 30f), new float2(110f, 30f));
            AddRoad(town, RoadClass.Main, new float2(-110f, -30f), new float2(110f, -30f));
            AddRoad(town, RoadClass.Main, new float2(-50f, -80f), new float2(-50f, 80f));
            var generator = town.GenerateAll(StageId.Roads);
            var before = Edges(town.State, 1);

            AddRoad(town, RoadClass.Main, new float2(40f, -80f), new float2(40f, -10f));
            generator.Clear(StageId.Roads);
            town.GenerateAll(StageId.Roads);

            Assert.That(Edges(town.State, 1), Is.EqualTo(before), "road 1 doesn't meet the new road");
            NetworkChecks.AssertAll(town.State);
        }

        [Test]
        public void GeneratedRoadsGiveWayToAHandDrawnRoadAlongside()
        {
            using var town = new TestTown();
            var generator = town.GenerateAll(StageId.Roads);
            // A grid road running along z (north-south), away from the edges of the town.
            var gridRoad = town.State.streets.edges.First(e =>
                math.abs(e.points[0].x - e.points[^1].x) < 0.01f && math.abs(e.points[0].x) < 60f);
            float x = gridRoad.points[0].x;

            // 10 degrees off the grid road and 5 m from it at the middle: far too close to keep both.
            float2 direction = new float2(math.sin(math.radians(10f)), math.cos(math.radians(10f)));
            float2 middle = new float2(x + 5f, 0f);
            AddRoad(town, RoadClass.Main, middle - direction * 100f, middle + direction * 100f);
            generator.Clear(StageId.Roads);
            town.GenerateAll(StageId.Roads);

            var hand = town.State.streets.edges.Where(e => e.pathId == 1).SelectMany(e => e.Points2D()).ToList();
            foreach (var edge in town.State.streets.edges.Where(e => !RoadLayout.IsHandDrawn(e.pathId)))
            {
                var points = edge.Points2D();
                float2 along = math.normalizesafe(points[^1] - points[0]);
                if (math.abs(math.dot(along, direction)) < 0.866f)
                {
                    continue; // crossing roads are fine
                }

                for (int i = 0; i < points.Count; i++)
                {
                    float distance = DistanceToPolyline(points[i], hand);
                    Assert.That(distance, Is.GreaterThan(8f), $"generated edge {edge.id} still runs alongside the hand-drawn road");
                }
            }

            NetworkChecks.AssertAll(town.State);
        }

        [Test]
        public void TheGridCanBeTurnedOff()
        {
            using var town = HandDrawnOnly();
            AddRoad(town, RoadClass.Main, new float2(-110f, 0f), new float2(110f, 0f));
            town.GenerateAll(StageId.Roads);

            Assert.That(town.State.streets.edges.All(e => e.pathId == 1));
            Assert.That(town.State.blocks.Count, Is.EqualTo(2));
        }

        [Test]
        public void EditingARoadMarksRoadsStale()
        {
            using var town = new TestTown();
            var path = AddRoad(town, RoadClass.Main, new float2(-110f, -85f), new float2(110f, 70f));
            town.GenerateAll();

            RoadEditing.MoveKnot(town.State, path, 1, new float2(110f, 60f));

            for (var id = StageId.Roads; id <= StageId.Dressing; id++)
            {
                Assert.That(town.State.GetStage(id).status, Is.EqualTo(StageStatus.Stale), id.ToString());
            }
        }

        [Test]
        public void RoadClassesHaveTheirOwnWidths()
        {
            using var town = HandDrawnOnly();
            town.State.roadSettings.alleyWidth = 3.5f;
            AddRoad(town, RoadClass.Main, new float2(-110f, 0f), new float2(110f, 0f));
            AddRoad(town, RoadClass.Alley, new float2(20f, -80f), new float2(20f, 80f));
            town.GenerateAll(StageId.Roads);

            Assert.That(town.State.streets.edges.Where(e => e.pathId == 2).Select(e => e.width), Is.All.EqualTo(3.5f));
            Assert.That(town.State.streets.edges.Where(e => e.pathId == 1).Select(e => e.width), Is.All.EqualTo(town.State.roadSettings.roadWidth));
        }

        private static TestTown HandDrawnOnly()
        {
            var town = new TestTown();
            town.State.roadSettings.generator = RoadGenerator.None;
            return town;
        }

        private static RoadPath AddRoad(TestTown town, RoadClass roadClass, params float2[] points)
        {
            var path = town.State.roadLayout.AddPath(roadClass);
            foreach (var point in points)
            {
                path.knots.Add(new RoadKnot(point));
            }

            return path;
        }

        private static void AssertJunctionNear(TownGenerationState state, float2 point, int degree)
        {
            var node = state.streets.nodes.OrderBy(n => math.distance(n.position.xz, point)).First();
            Assert.That(math.distance(node.position.xz, point), Is.LessThan(0.5f), "a node at the junction");
            int edges = state.streets.edges.Count(e => e.fromNode == node.id) + state.streets.edges.Count(e => e.toNode == node.id);
            Assert.That(edges, Is.EqualTo(degree), "roads at the junction");
        }

        private static string Edges(TownGenerationState state, int pathId)
        {
            return string.Join("; ", state.streets.edges.Where(e => e.pathId == pathId)
                .Select(e => $"{e.id}: {string.Join(" ", e.Points2D().Select(p => $"{p.x:0.###},{p.y:0.###}"))}"));
        }

        private static float DistanceToPolyline(float2 point, System.Collections.Generic.List<float2> line)
        {
            float best = float.MaxValue;
            for (int i = 0; i + 1 < line.Count; i++)
            {
                float2 a = line[i];
                float2 ab = line[i + 1] - a;
                float t = math.saturate(math.dot(point - a, ab) / math.max(math.lengthsq(ab), 1e-8f));
                best = math.min(best, math.distance(point, a + ab * t));
            }

            return best;
        }
    }
}
