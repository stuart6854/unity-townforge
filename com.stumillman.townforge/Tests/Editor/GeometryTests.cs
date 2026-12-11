using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using NUnit.Framework;
using Unity.Mathematics;

namespace StuMillman.TownForge.Tests
{
    /// <summary>Layout rules: lots inside blocks and apart, buildings inside lots, paths and fences in place.</summary>
    public class GeometryTests
    {
        private const float AreaTolerance = 0.05f;
        private const int Precision = 4; // Clipper's default rounds to 2 decimals, which adds up along long outlines

        private static IEnumerable<ILotStrategy> Strategies()
        {
            yield return new FrontageLotStrategy();
            yield return new FrontageLotStrategy { reserveCorners = true };
            yield return new TerracedLotStrategy();
        }

        [TestCaseSource(nameof(Strategies))]
        public void LotsLieInsideTheBuildableAreaOfTheirBlock(ILotStrategy strategy)
        {
            using var town = new TestTown(strategy);
            town.GenerateAll(StageId.Lots);
            Assert.That(town.State.lots, Is.Not.Empty);

            foreach (var lot in town.State.lots)
            {
                var block = town.State.blocks.First(b => b.id == lot.blockId);
                var buildable = Clipper.Intersect(BlockGeometry.Buildable(block), BlockGeometry.Area(block), FillRule.NonZero);
                double outside = Clipper.Area(Clipper.Difference(new PathsD { ClipperUtil.ToPath(lot.outline) }, buildable, FillRule.NonZero));
                Assert.That(outside, Is.LessThan(AreaTolerance), $"lot {lot.id} pokes out of block {block.id}'s buildable area");
            }
        }

        [TestCaseSource(nameof(Strategies))]
        public void LotsDoNotOverlap(ILotStrategy strategy)
        {
            using var town = new TestTown(strategy);
            town.GenerateAll(StageId.Lots);

            foreach (var group in town.State.lots.GroupBy(l => l.blockId))
            {
                var paths = new PathsD(group.Select(l => ClipperUtil.ToPath(l.outline)));
                double sum = group.Sum(l => math.abs(Clipper.Area(ClipperUtil.ToPath(l.outline))));
                double union = Clipper.Area(Clipper.Union(paths, new PathsD(), FillRule.NonZero, Precision));
                Assert.That(sum - union, Is.LessThan(AreaTolerance), $"lots in block {group.Key} overlap: {DescribeOverlaps(group.ToList())}");
            }
        }

        [Test]
        public void DetachedLotsStayWithinTheFrontageRange()
        {
            using var town = new TestTown();
            town.GenerateAll(StageId.Lots);
            var limits = town.Profile.lots;
            // A left-over shorter than the minimum is merged or split in two, so a lot can reach
            // twice the minimum when that is more than the maximum.
            float widest = math.max(limits.maxFrontage, 2f * limits.minFrontage) + 0.01f;

            foreach (var lot in town.State.lots.Where(l => !l.tags.Contains("corner")))
            {
                Assert.That(lot.frontageWidth, Is.LessThanOrEqualTo(widest), $"lot {lot.id} is too wide");
            }
        }

        [TestCaseSource(nameof(Strategies))]
        public void BuildingsStandInsideTheirLots(ILotStrategy strategy)
        {
            using var town = new TestTown(strategy);
            town.GenerateAll(StageId.Buildings);
            Assert.That(town.State.buildings.Count(b => b.hasFootprint), Is.GreaterThan(0));

            foreach (var building in town.State.buildings.Where(b => b.hasFootprint))
            {
                var lot = town.State.lots.First(l => l.id == building.lotId);
                var outline = lot.outline.Select(p => p.xz).ToList();
                float2 front = math.normalize(lot.frontDirection.xz);
                float2 right = new float2(front.y, -front.x);
                float2 half = building.footprintSize * 0.5f - 0.05f; // small slack for rounding
                foreach (var corner in new[] { new float2(-1, -1), new float2(1, -1), new float2(1, 1), new float2(-1, 1) })
                {
                    float2 p = building.footprintCentre + right * corner.x * half.x + front * corner.y * half.y;
                    Assert.That(Polygon2D.Contains(outline, p), Is.True, $"building on lot {lot.id} pokes out at {p}");
                }
            }
        }

        [Test]
        public void TerracedCornerLotsFitABuilding()
        {
            using var town = new TestTown(new TerracedLotStrategy());
            town.GenerateAll(StageId.Buildings);
            var corners = town.State.lots.Where(l => l.tags.Contains("corner")).ToList();
            Assert.That(corners, Is.Not.Empty);

            foreach (var lot in corners)
            {
                var building = town.State.buildings.FirstOrDefault(b => b.lotId == lot.id);
                Assert.That(building != null && building.hasFootprint, Is.True, $"corner lot {lot.id} ({lot.frontageWidth:0.0} m) has no building");
            }
        }

        [Test]
        public void PathsRunFromTheDoorToTheLotFront()
        {
            using var town = new TestTown();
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
                    Assert.That(building, Is.Not.Null);
                    float2 front = math.normalize(lot.frontDirection.xz);
                    // The street end lies on the lot edge; the other end runs on under the building, past the door.
                    Assert.That(Polygon2D.Contains(outline, strip.start - front * 0.05f), Is.True, $"path on lot {lot.id} starts outside its lot");
                    Assert.That(math.dot(strip.end - building.door, front), Is.LessThan(0.01f), $"path on lot {lot.id} stops short of the door");
                }
            }

            Assert.That(paths, Is.GreaterThan(0), "the test town should have paths");
        }

        [TestCase(2.5f)]
        [TestCase(11.3f)]
        [TestCase(20f)]
        public void FencesCoverTheWholeRunWithoutGaps(float length)
        {
            var piece = new KitPiece { size = new float2(0.1f, 2.5f) };
            var pieces = new List<PiecePlacement>();
            LotDressingStage.Tile(piece, float2.zero, new float2(length, 0f), new List<float2>(), 0f, pieces);

            AssertCovers(pieces.Select(p => p.position.x).ToList(), 2.5f, 0f, length);
        }

        [Test]
        public void FencesStopAtGapsAndCoverEitherSide()
        {
            var piece = new KitPiece { size = new float2(0.1f, 2.5f) };
            var pieces = new List<PiecePlacement>();
            // A gate from 6 to 7.5 along a 15 m run.
            LotDressingStage.Tile(piece, float2.zero, new float2(15f, 0f), new List<float2> { new(6f, 7.5f) }, 0f, pieces);

            var centres = pieces.Select(p => p.position.x).ToList();
            AssertCovers(centres.Where(x => x < 6.75f).ToList(), 2.5f, 0f, 6f);
            AssertCovers(centres.Where(x => x > 6.75f).ToList(), 2.5f, 7.5f, 15f);
        }

        private static string DescribeOverlaps(List<Lot> lots)
        {
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < lots.Count; i++)
            {
                for (int j = i + 1; j < lots.Count; j++)
                {
                    var overlap = Clipper.Intersect(new PathsD { ClipperUtil.ToPath(lots[i].outline) }, new PathsD { ClipperUtil.ToPath(lots[j].outline) }, FillRule.NonZero, Precision);
                    double area = Clipper.Area(overlap);
                    if (area > 0.001)
                    {
                        text.Append($"[lots {lots[i].id}{(lots[i].tags.Contains("corner") ? "c" : "")} & {lots[j].id}{(lots[j].tags.Contains("corner") ? "c" : "")}: {area:0.###} m2, ");
                        foreach (var path in overlap)
                        {
                            text.Append(string.Join(" ", path.Select(p => $"({p.x:0.##},{p.y:0.##})")));
                        }

                        text.Append("] ");
                    }
                }
            }

            return text.ToString();
        }

        private static void AssertCovers(List<float> centres, float step, float start, float end)
        {
            Assert.That(centres, Is.Not.Empty);
            centres.Sort();
            const float tolerance = 0.01f;
            Assert.That(centres[0] - step * 0.5f, Is.EqualTo(start).Within(tolerance), "the first piece should be flush with the run start");
            Assert.That(centres[^1] + step * 0.5f, Is.EqualTo(end).Within(tolerance), "the last piece should be flush with the run end");
            for (int i = 1; i < centres.Count; i++)
            {
                Assert.That(centres[i] - centres[i - 1], Is.LessThanOrEqualTo(step + tolerance), "gap between fence pieces");
            }
        }
    }
}
