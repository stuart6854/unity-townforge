using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using NUnit.Framework;
using Unity.Mathematics;

namespace StuMillman.TownForge.Tests
{
    /// <summary>v2 step 4: fences, paths and road furniture along bent roads and rounded corners.</summary>
    public class PolylineDressingTests
    {
        private const float Step = 2.5f;

        public static readonly string[] Towns = { "kinked", "diagonal", "rounded" };

        [Test]
        public void FencesRoundASharpCornerCoverBothLegs()
        {
            var piece = new KitPiece { size = new float2(0.1f, Step) };
            var pieces = new List<PiecePlacement>();
            var line = new List<float2> { float2.zero, new(10f, 0f), new(10f, 7.3f) };
            LotDressingStage.TilePolyline(piece, line, new List<float2>(), 0f, pieces);

            var first = pieces.Where(p => math.abs(p.position.z) < 0.01f).Select(p => p.position.x).ToList();
            var second = pieces.Where(p => math.abs(p.position.x - 10f) < 0.01f).Select(p => p.position.z).ToList();
            Assert.That(first.Count + second.Count, Is.EqualTo(pieces.Count), "every piece lies on one leg");
            AssertCovers(first, 0f, 10f);
            AssertCovers(second, 0f, 7.3f);
        }

        [Test]
        public void FencesFollowAGentleBendInOneRun()
        {
            // A quarter circle of radius 20 m in 5 degree steps.
            var line = new List<float2>();
            for (int i = 0; i <= 18; i++)
            {
                float angle = math.radians(i * 5f);
                line.Add(new float2(math.cos(angle), math.sin(angle)) * 20f);
            }

            var piece = new KitPiece { size = new float2(0.1f, Step) };
            var pieces = new List<PiecePlacement>();
            LotDressingStage.TilePolyline(piece, line, new List<float2>(), 0f, pieces);

            var measure = new PolylineMeasure(line);
            Assert.That(pieces.Count, Is.EqualTo((int)math.ceil(measure.Length / Step - 0.02f)), "one run, end to end");
            var stations = new List<float>();
            foreach (var placed in pieces)
            {
                stations.Add(measure.Project(placed.position.xz, out float distance));
                Assert.That(distance, Is.LessThan(Step * Step / (8f * 20f) + 0.02f), "pieces sit on the bend (within the sagitta of a piece)");
            }

            AssertCovers(stations, 0f, measure.Length, 0.05f);
        }

        [TestCaseSource(nameof(Towns))]
        public void NoLotFenceStandsOnAStreet(string name)
        {
            using var town = FrontageLotTests.BentTown(name, "frontage");
            town.GenerateAll();

            var streets = town.State.lots.SelectMany(l => l.streetSides).Select(s => new PolylineMeasure(s.line.Select(p => p.xz).ToList())).ToList();
            var fences = town.State.dressing.SelectMany(d => d.boundaryPieces).ToList();
            Assert.That(fences, Is.Not.Empty);
            foreach (var fence in fences)
            {
                foreach (var street in streets)
                {
                    street.Project(fence.position.xz, out float distance);
                    // A side fence's first piece stands half a piece back from the street.
                    Assert.That(distance, Is.GreaterThan(0.2f), $"lot fence at {fence.position} stands on a street");
                }
            }

            var pickets = town.State.dressing.SelectMany(d => d.pieces).Where(p => p.prefab == town.Kit.streetFence.prefab).ToList();
            Assert.That(pickets, Is.Not.Empty);
            foreach (var picket in pickets)
            {
                float nearest = streets.Min(street =>
                {
                    street.Project(picket.position.xz, out float distance);
                    return distance;
                });
                // Round a rounded corner (here the pavement line has a radius of about 2 m) a straight piece sits inside the curve by its sagitta.
                Assert.That(nearest, Is.LessThan(town.Kit.streetFenceInset + 0.4f), $"street fence at {picket.position} is away from the street");
            }
        }

        [TestCaseSource(nameof(Towns))]
        public void PathsRunFromTheDoorToTheLotFront(string name)
        {
            using var town = FrontageLotTests.BentTown(name, "frontage");
            town.GenerateAll();

            int paths = 0;
            foreach (var record in town.State.dressing)
            {
                var building = town.State.buildings.FirstOrDefault(b => b.lotId == record.lotId);
                var lot = town.State.lots.First(l => l.id == record.lotId);
                var outline = lot.outline.Select(p => p.xz).ToList();
                foreach (var strip in record.strips.Where(s => s.kind == DressingStripKind.Path))
                {
                    paths++;
                    float2 front = math.normalize(lot.frontDirection.xz);
                    Assert.That(Polygon2D.Contains(outline, strip.start - front * 0.05f), Is.True, $"path on lot {lot.id} starts outside its lot");
                    Assert.That(Polygon2D.Contains(outline, strip.start + front * 0.05f), Is.False, $"path on lot {lot.id} stops short of the lot front");
                    Assert.That(math.dot(strip.end - building.door, front), Is.LessThan(0.01f), $"path on lot {lot.id} stops short of the door");
                }
            }

            Assert.That(paths, Is.GreaterThan(0));
        }

        [TestCaseSource(nameof(Towns))]
        public void LampsStandOnThePavement(string name)
        {
            using var town = FrontageLotTests.BentTown(name, "frontage");
            town.GenerateAll(StageId.Roads);

            var lamps = town.BuildFurniture().Where(p => p.prefab == town.Roads.lamp.prefab).ToList();
            Assert.That(lamps, Is.Not.Empty);
            foreach (var lamp in lamps)
            {
                float2 at = lamp.position.xz;
                var block = town.State.blocks.FirstOrDefault(b => Polygon2D.Contains(BlockGeometry.Outline2D(b), at));
                Assert.That(block, Is.Not.Null, $"lamp at {at} is not on a block");
                Assert.That(ClipperUtil.Contains(BlockGeometry.PavementStrips(block), at), Is.True, $"lamp at {at} is off the pavement of block {block.id}");
            }
        }

        [TestCaseSource(nameof(Towns))]
        public void CrossingsLieOnTheRoadOutsideJunctions(string name)
        {
            using var town = FrontageLotTests.BentTown(name, "frontage");
            town.GenerateAll(StageId.Roads);
            var state = town.State;
            var carriageway = RoadGeometry.Build(state.streets, TownArea.FromState(state), state.roadSettings.cornerRadius).Carriageway;

            var crossings = town.BuildFurniture().Where(p => p.prefab == town.Roads.crossing.prefab).ToList();
            Assert.That(crossings, Is.Not.Empty);
            var ribbons = state.streets.edges.Select(e => (line: new PolylineMeasure(e.Points2D()), half: e.width * 0.5f)).ToList();
            foreach (var crossing in crossings)
            {
                float2 at = crossing.position.xz;
                Assert.That(ClipperUtil.Contains(carriageway, at), Is.True, $"crossing at {at} is off the road");
                // Ribbons with square ends: the next piece of the same road ends at the junction node.
                int roads = ribbons.Count(r =>
                {
                    float station = r.line.Project(at, out float distance);
                    return distance < r.half + 0.05f && station > 0.01f && station < r.line.Length - 0.01f;
                });
                Assert.That(roads, Is.EqualTo(1), $"crossing at {at} is where roads overlap (in a junction)");
            }
        }

        [Test]
        public void RoundedCornersGetOnePropEach()
        {
            // The plain grid: rounding keeps every block (small triangles, as a diagonal cuts, can vanish).
            using var square = new TestTown();
            square.GenerateAll(StageId.Roads);
            using var rounded = new TestTown();
            rounded.State.roadSettings.cornerRadius = 5f;
            rounded.GenerateAll(StageId.Roads);

            List<float2> Props(TestTown town) => town.BuildFurniture().Where(p => p.prefab == town.Roads.cornerProp.prefab).Select(p => p.position.xz).ToList();
            var expected = Props(square);
            var actual = Props(rounded);
            Assert.That(expected, Is.Not.Empty);
            Assert.That(actual.Count, Is.EqualTo(expected.Count), "a rounded corner is still one corner");
            foreach (var prop in expected)
            {
                Assert.That(actual.Min(p => math.distance(p, prop)), Is.LessThan(3f), $"no prop at the rounded corner near {prop}");
            }
        }

        [Test]
        public void NarrowNecksOfABlockArePaved()
        {
            // A side road stopping just short of a main road: the block pinches between them.
            using var town = new TestTown();
            town.State.roadSettings.generator = RoadGenerator.None;
            AddRoad(town, RoadClass.Main, new float2(-110f, 0f), new float2(110f, 0f));
            float main = town.State.roadSettings.ClassWidth(RoadClass.Main);
            float side = town.State.roadSettings.ClassWidth(RoadClass.Secondary);
            // Kerbs 4.4 m apart with 2.2 m pavements: too far to snap, and only 0.0 m left between the pavements.
            town.State.roadSettings.pavementWidth = 2.2f;
            float gap = 4.4f;
            Assert.That(gap + main * 0.5f + side * 0.5f, Is.GreaterThan(side * 0.5f + main), "the test road must not snap");
            AddRoad(town, RoadClass.Secondary, new float2(20f, 80f), new float2(20f, main * 0.5f + gap + side * 0.5f));
            town.GenerateAll(StageId.Lots);

            // Either side of the dead end, between its pavement and the main road's, is a wedge
            // about 0.25 m wide: paved over, not left as ground.
            foreach (float x in new[] { 18.8f, 21.2f })
            {
                float2 wedge = new float2(x, main * 0.5f + 2.3f);
                foreach (var block in town.State.blocks)
                {
                    Assert.That(ClipperUtil.Contains(BlockGeometry.Buildable(block), wedge), Is.False, $"ground showing at {wedge} in block {block.id}");
                }
            }

            foreach (var block in town.State.blocks)
            {
                var buildable = BlockGeometry.Buildable(block);

                double covered = Clipper.Area(buildable) + BlockGeometry.Pavement(block).Sum(shape => Clipper.Area(ClipperUtil.ToPaths(shape)));
                Assert.That(covered, Is.EqualTo(Clipper.Area(BlockGeometry.Area(block))).Within(0.05), $"block {block.id}: pavement and buildable ground don't cover it");
            }

            NetworkChecks.AssertLotsFit(town.State);
        }

        [Test]
        public void RoadsStoppingWithinTwoCornerRadiiJoin()
        {
            using var town = new TestTown();
            town.State.roadSettings.generator = RoadGenerator.None;
            town.State.roadSettings.cornerRadius = 5f;
            AddRoad(town, RoadClass.Main, new float2(-110f, 0f), new float2(110f, 0f));
            float main = town.State.roadSettings.ClassWidth(RoadClass.Main);
            float side = town.State.roadSettings.ClassWidth(RoadClass.Secondary);
            // Kerbs 8 m apart: rounding 5 m corners would fuse them.
            AddRoad(town, RoadClass.Secondary, new float2(20f, 80f), new float2(20f, main * 0.5f + 8f + side * 0.5f));
            town.GenerateAll(StageId.Roads);

            Assert.That(town.State.streets.nodes.Count(n => n.kind == NodeKind.DeadEnd), Is.EqualTo(0), "the side road should reach the main road");
            NetworkChecks.AssertAll(town.State);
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

        private static void AssertCovers(List<float> centres, float start, float end, float tolerance = 0.01f)
        {
            Assert.That(centres, Is.Not.Empty);
            centres.Sort();
            Assert.That(centres[0] - Step * 0.5f, Is.EqualTo(start).Within(tolerance), "the first piece should be flush with the run start");
            Assert.That(centres[^1] + Step * 0.5f, Is.EqualTo(end).Within(tolerance), "the last piece should be flush with the run end");
            for (int i = 1; i < centres.Count; i++)
            {
                Assert.That(centres[i] - centres[i - 1], Is.LessThanOrEqualTo(Step + tolerance), "gap between fence pieces");
            }
        }
    }
}
