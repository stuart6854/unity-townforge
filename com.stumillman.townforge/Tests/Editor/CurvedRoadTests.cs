using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Mathematics;

namespace StuMillman.TownForge.Tests
{
    /// <summary>v2 step 5: Bézier roads, flattening, and towns built on curves.</summary>
    public class CurvedRoadTests
    {
        public static IEnumerable<TestCaseData> Curves()
        {
            yield return new TestCaseData(new[] { K(-60, 0, KnotMode.Auto), K(0, 40, KnotMode.Auto), K(60, 0, KnotMode.Auto) }).SetName("Auto arch");
            yield return new TestCaseData(new[] { K(-80, -30, KnotMode.Corner), K(-20, 30, KnotMode.Auto), K(20, -30, KnotMode.Auto), K(80, 30, KnotMode.Corner) }).SetName("S-bend");
            yield return new TestCaseData(new[] { B(-50, 0, 40, 0), B(50, 0, 0, 60) }).SetName("Bezier hook");
        }

        [TestCaseSource(nameof(Curves))]
        public void FlatteningStaysWithinTheChordError(RoadKnot[] knots)
        {
            var points = RoadCurve.Flatten(knots);
            var line = new PolylineMeasure(points);
            for (int i = 0; i + 1 < knots.Length; i++)
            {
                RoadCurve.Segment(knots, i, out float2 p0, out float2 p1, out float2 p2, out float2 p3);
                for (int k = 0; k <= 400; k++)
                {
                    line.Project(RoadCurve.Evaluate(p0, p1, p2, p3, k / 400f), out float distance);
                    Assert.That(distance, Is.LessThan(RoadTolerance.ChordError + RoadTolerance.Grid), $"segment {i} at t={k / 400f}");
                }
            }
        }

        [TestCaseSource(nameof(Curves))]
        public void FlatteningIsRepeatableAndOnTheMillimetreGrid(RoadKnot[] knots)
        {
            var first = RoadCurve.Flatten(knots);
            var second = RoadCurve.Flatten(knots.ToList());
            Assert.That(second, Is.EqualTo(first));
            foreach (var point in first)
            {
                float2 millimetres = point * 1000f;
                Assert.That(math.all(math.abs(millimetres - math.round(millimetres)) < 0.01f), $"{point} is off the grid");
            }

            for (int i = 1; i < first.Count; i++)
            {
                Assert.That(math.distance(first[i - 1], first[i]), Is.GreaterThan(0f));
            }
        }

        [Test]
        public void CornerKnotsGiveStraightSegments()
        {
            var knots = new[] { K(0, 0, KnotMode.Corner), K(10.25f, 3, KnotMode.Corner), K(20, -7.5f, KnotMode.Corner) };
            var points = RoadCurve.Flatten(knots);
            Assert.That(points.Count, Is.EqualTo(knots.Length));
            for (int i = 0; i < knots.Length; i++)
            {
                Assert.That(math.distance(points[i], knots[i].position.xz), Is.LessThan(RoadTolerance.Grid));
            }
        }

        [Test]
        public void TightBendsAreMeasured()
        {
            // A quarter circle of radius 10, roughly, from Auto knots.
            var knots = new[] { K(0, 0, KnotMode.Auto), K(10, 3, KnotMode.Auto), K(13, 13, KnotMode.Auto) };
            float radius = RoadCurve.MinRadius(knots, out int segment, out _);
            Assert.That(segment, Is.GreaterThanOrEqualTo(0));
            Assert.That(radius, Is.InRange(3f, 20f));
            Assert.That(RoadCurve.MinRadius(new[] { K(0, 0, KnotMode.Corner), K(10, 0, KnotMode.Corner) }, out _, out _), Is.EqualTo(float.MaxValue));
        }

        public static IEnumerable<TestCaseData> Towns()
        {
            foreach (string town in new[] { "s-bend", "ring", "cul-de-sac" })
            {
                foreach (string strategy in new[] { "frontage", "corners", "terraced" })
                {
                    yield return new TestCaseData(town, strategy);
                }
            }
        }

        [TestCaseSource(nameof(Towns))]
        public void CurvedTownsKeepEveryInvariant(string name, string strategy)
        {
            using var town = CurvedTown(name, strategy);
            town.GenerateAll();
            var state = town.State;

            Assert.That(state.lots, Is.Not.Empty);
            NetworkChecks.AssertAll(state);
            NetworkChecks.AssertLotsFit(state);
            NetworkChecks.AssertLotsKnowTheirStreets(state);
            NetworkChecks.AssertBuildingsInsideLots(state);
            Assert.That(state.buildings.Count(b => b.hasFootprint), Is.GreaterThan(state.lots.Count / 2), "most lots get a building");
            if (name == "cul-de-sac")
            {
                Assert.That(state.streets.nodes.Count(n => n.kind == NodeKind.DeadEnd), Is.EqualTo(1));
            }
        }

        [Test]
        public void LotsOnTheInsideOfABendFanWithoutBecomingSlivers()
        {
            using var town = CurvedTown("ring", "frontage");
            town.GenerateAll(StageId.Lots);
            var limits = LotLimits.From(town.Profile.lots);

            int checkedLots = 0;
            foreach (var lot in town.State.lots.Where(l => !l.tags.Contains(LotSplitContext.CornerTag) && l.streetSides.Count == 1 && l.streetSides[0].pathId == 1))
            {
                float back = BackChord(lot);
                if (back <= 0f)
                {
                    continue;
                }

                checkedLots++;
                Assert.That(lot.chordWidth, Is.GreaterThanOrEqualTo(limits.minFrontage * 0.9f), $"lot {lot.id} is narrow at the front");
                Assert.That(back, Is.GreaterThan(lot.chordWidth * 0.3f), $"lot {lot.id} narrows to a sliver at the back ({lot.chordWidth:0.0} m to {back:0.0} m)");
            }

            Assert.That(checkedLots, Is.GreaterThan(4));
        }

        [Test]
        public void TerracesBreakWhereTheWedgeWouldBeTooWide()
        {
            using var town = CurvedTown("ring", "terraced");
            var terraced = (TerracedLotStrategy)town.Profile.lotStrategy;
            terraced.maxWedgeGap = 0.3f;
            town.GenerateAll(StageId.Lots);

            var lots = town.State.lots.Where(l => l.streetSides.Count == 1 && l.streetSides[0].pathId == 1 && !l.tags.Contains(LotSplitContext.CornerTag)).ToList();
            int breaks = 0;
            foreach (var lot in lots)
            {
                float back = BackChord(lot);
                if (back <= 0f)
                {
                    continue;
                }

                float wedge = lot.chordWidth - back;
                // The next lot along (a later id: the ring's last lot meets its first, which is earlier).
                bool hasNextDoor = lots.Any(other => other.id > lot.id && SharesFollowingSide(lot, other));
                if (wedge > terraced.maxWedgeGap + 0.1f)
                {
                    Assert.That(hasNextDoor, Is.False, $"lot {lot.id} has a {wedge:0.00} m wedge but no break after it");
                    breaks++;
                }
            }

            Assert.That(breaks, Is.GreaterThan(0), "the ring is tight enough to need breaks");
        }

        internal static TestTown CurvedTown(string name, string strategy)
        {
            var town = new TestTown(strategy switch
            {
                "corners" => new FrontageLotStrategy { reserveCorners = true },
                "terraced" => new TerracedLotStrategy(),
                _ => new FrontageLotStrategy(),
            });
            town.State.roadSettings.generator = RoadGenerator.None;
            var layout = town.State.roadLayout;
            switch (name)
            {
                case "s-bend":
                    Road(layout, RoadClass.Main, K(-120, -40, KnotMode.Corner), K(-40, 40, KnotMode.Auto), K(40, -40, KnotMode.Auto), K(120, 40, KnotMode.Corner));
                    Road(layout, RoadClass.Main, K(-120, 70, KnotMode.Corner), K(120, 70, KnotMode.Corner));
                    Road(layout, RoadClass.Main, K(-120, -75, KnotMode.Corner), K(120, -75, KnotMode.Corner));
                    break;
                case "ring":
                {
                    // A ring of radius 45 (eight smooth points), with roads out to the edge.
                    var knots = new List<RoadKnot>();
                    for (int i = 0; i <= 8; i++)
                    {
                        float angle = 2f * math.PI * i / 8f;
                        knots.Add(K(math.cos(angle) * 45f, math.sin(angle) * 45f, KnotMode.Auto));
                    }

                    Road(layout, RoadClass.Main, knots.ToArray());
                    Road(layout, RoadClass.Secondary, K(-120, 0, KnotMode.Corner), K(-45, 0, KnotMode.Corner));
                    Road(layout, RoadClass.Secondary, K(45, 0, KnotMode.Corner), K(120, 0, KnotMode.Corner));
                    Road(layout, RoadClass.Secondary, K(0, 45, KnotMode.Corner), K(0, 120, KnotMode.Corner));
                    Road(layout, RoadClass.Secondary, K(0, -45, KnotMode.Corner), K(0, -120, KnotMode.Corner));
                    break;
                }
                case "cul-de-sac":
                    Road(layout, RoadClass.Main, K(-120, -40, KnotMode.Corner), K(120, -40, KnotMode.Corner));
                    Road(layout, RoadClass.Secondary, K(-20, -40, KnotMode.Auto), K(-10, 10, KnotMode.Auto), K(30, 40, KnotMode.Auto));
                    break;
            }

            return town;
        }

        private static float BackChord(Lot lot)
        {
            var line = lot.streetSides[0].line;
            int count = lot.outline.Count;
            int first = lot.outline.FindIndex(p => math.distance(p.xz, line[0].xz) < 0.01f);
            int last = lot.outline.FindIndex(p => math.distance(p.xz, line[^1].xz) < 0.01f);
            if (first < 0 || last < 0)
            {
                return 0f;
            }

            float2 afterEnd = lot.outline[(last + 1) % count].xz;
            float2 beforeStart = lot.outline[(first - 1 + count) % count].xz;
            return math.distance(afterEnd, beforeStart);
        }

        /// <summary>True when <paramref name="other"/> shares the side edge leaving the end of <paramref name="lot"/>'s street side.</summary>
        private static bool SharesFollowingSide(Lot lot, Lot other)
        {
            var line = lot.streetSides[0].line;
            int count = lot.outline.Count;
            int last = lot.outline.FindIndex(p => math.distance(p.xz, line[^1].xz) < 0.01f);
            if (last < 0)
            {
                return false;
            }

            float2 a = lot.outline[last].xz;
            float2 b = lot.outline[(last + 1) % count].xz;
            float2 middle = (a + b) * 0.5f;
            var outline = other.outline.Select(p => p.xz).ToList();
            for (int i = 0; i < outline.Count; i++)
            {
                float2 c = outline[i];
                float2 d = outline[(i + 1) % outline.Count];
                float2 cd = d - c;
                float t = math.saturate(math.dot(middle - c, cd) / math.max(1e-6f, math.lengthsq(cd)));
                if (math.distance(middle, c + cd * t) < 0.02f)
                {
                    return true;
                }
            }

            return false;
        }

        private static void Road(RoadLayout layout, RoadClass roadClass, params RoadKnot[] knots)
        {
            var path = layout.AddPath(roadClass);
            path.knots.AddRange(knots);
        }

        private static RoadKnot K(float x, float z, KnotMode mode)
        {
            return new RoadKnot(new float2(x, z)) { mode = mode };
        }

        private static RoadKnot B(float x, float z, float outX, float outZ)
        {
            return new RoadKnot(new float2(x, z))
            {
                mode = KnotMode.Bezier,
                tangentOut = new float3(outX, 0f, outZ),
                tangentIn = new float3(-outX, 0f, -outZ),
            };
        }
    }
}
