using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;

namespace StuMillman.TownForge.Tests
{
    /// <summary>v2 step 3: lots along any frontage, rounded corners, per-road pavements, lot street sides.</summary>
    public class FrontageLotTests
    {
        private const float Tolerance = 0.01f;

        public static IEnumerable<TestCaseData> GridTownsAndStrategies()
        {
            foreach (var name in GoldenTowns.Names())
            {
                yield return new TestCaseData(name, "frontage");
                yield return new TestCaseData(name, "corners");
                yield return new TestCaseData(name, "terraced");
            }
        }

        /// <summary>On straight frontages the frontage splitter must cut exactly what the v1 edge splitter cut.</summary>
        [TestCaseSource(nameof(GridTownsAndStrategies))]
        public void GridLotsMatchTheEdgeSplitter(string name, string strategy)
        {
            using var town = new TestTown();
            GoldenTowns.Configure(name, town);
            town.Profile.lotStrategy = new LegacyStrategy(strategy);
            var generator = town.GenerateAll(StageId.Lots);
            var expected = Capture(town.State);

            town.Profile.lotStrategy = Strategy(strategy);
            generator.Generate(StageId.Lots);
            var actual = Capture(town.State);

            Assert.That(actual.Count, Is.EqualTo(expected.Count), $"lot count; extra {string.Join(",", actual.Keys.Except(expected.Keys))}, missing {string.Join(",", expected.Keys.Except(actual.Keys))}");
            foreach (var pair in expected)
            {
                Assert.That(actual.ContainsKey(pair.Key), $"lot {pair.Key} is missing");
                var a = actual[pair.Key];
                var e = pair.Value;
                Assert.That(a.corner, Is.EqualTo(e.corner), $"lot {pair.Key} corner tag");
                Assert.That(a.outline.Count, Is.EqualTo(e.outline.Count), $"lot {pair.Key} corners: {string.Join(" ", a.outline)} vs {string.Join(" ", e.outline)}");
                for (int i = 0; i < e.outline.Count; i++)
                {
                    Assert.That(math.all(math.abs(a.outline[i] - e.outline[i]) <= Tolerance), $"lot {pair.Key} point {i}: {a.outline[i]} vs {e.outline[i]}");
                }
            }
        }

        public static IEnumerable<TestCaseData> BentTowns()
        {
            foreach (string strategy in new[] { "frontage", "corners", "terraced" })
            {
                yield return new TestCaseData("kinked", strategy);
                yield return new TestCaseData("diagonal", strategy);
                yield return new TestCaseData("rounded", strategy);
            }
        }

        [TestCaseSource(nameof(BentTowns))]
        public void BentTownsKeepEveryInvariant(string town, string strategy)
        {
            using var test = BentTown(town, strategy);
            test.GenerateAll();
            var state = test.State;

            Assert.That(state.lots, Is.Not.Empty);
            NetworkChecks.AssertAll(state);
            NetworkChecks.AssertLotsFit(state);
            NetworkChecks.AssertLotsKnowTheirStreets(state);
            NetworkChecks.AssertBuildingsInsideLots(state);
            Assert.That(state.buildings.Count(b => b.hasFootprint), Is.GreaterThan(state.lots.Count / 2), "most lots get a building");
        }

        [Test]
        public void LotsAlongABendFollowIt()
        {
            using var town = BentTown("kinked", "frontage");
            town.GenerateAll(StageId.Lots);

            // Lots on both legs of the bend, each facing its own leg.
            var road = town.State.streets.edges.Where(e => e.pathId == 1).SelectMany(e => e.Points2D()).ToList();
            float2 legA = math.normalize(road[1] - road[0]);
            float2 legB = math.normalize(road[^1] - road[^2]);
            var facingRoad = town.State.lots.Where(l => l.streetSides.Count > 0 && l.streetSides[0].pathId == 1).ToList();
            Assert.That(facingRoad.Count(l => math.abs(math.dot(math.normalize(l.frontDirection.xz), legA)) < 0.1f), Is.GreaterThan(1));
            Assert.That(facingRoad.Count(l => math.abs(math.dot(math.normalize(l.frontDirection.xz), legB)) < 0.1f), Is.GreaterThan(1));
        }

        [Test]
        public void CornerLotsFaceTwoRoads()
        {
            using var town = BentTown("diagonal", "corners");
            town.GenerateAll(StageId.Lots);

            var corners = town.State.lots.Where(l => l.tags.Contains(LotSplitContext.CornerTag)).ToList();
            Assert.That(corners, Is.Not.Empty);
            foreach (var lot in corners)
            {
                Assert.That(LotClassifier.FacesTwoRoads(lot), $"corner lot {lot.id} faces one road");
            }
        }

        [Test]
        public void ACornerRadiusRoundsBlockCornersAndKeepsTheirPavement()
        {
            using var square = new TestTown();
            square.GenerateAll(StageId.Roads);
            using var rounded = new TestTown();
            rounded.State.roadSettings.cornerRadius = 5f;
            rounded.GenerateAll(StageId.Roads);

            Assert.That(rounded.State.blocks.Count, Is.EqualTo(square.State.blocks.Count));
            int squareCorners = square.State.blocks.Sum(b => b.outline.Count);
            int roundedCorners = rounded.State.blocks.Sum(b => b.outline.Count);
            Assert.That(roundedCorners, Is.GreaterThan(squareCorners * 2), "junction corners are arcs");

            foreach (var block in rounded.State.blocks)
            {
                for (int k = 0; k < block.outline.Count; k++)
                {
                    if (block.roadEdges[k])
                    {
                        Assert.That(block.PavementAt(k), Is.EqualTo(rounded.State.roadSettings.pavementWidth), $"block {block.id} edge {k} has no pavement");
                    }
                }

                // Junction corners don't split a frontage, and each frontage knows its junctions.
                Assert.That(block.frontages.All(f => f.pathId >= 0));
            }

            Assert.That(rounded.State.blocks.SelectMany(b => b.frontages).Count(f => f.cornerNodeBefore >= 0), Is.GreaterThan(0));
            NetworkChecks.AssertAll(rounded.State);
        }

        [Test]
        public void EachRoadHasItsOwnPavement()
        {
            using var town = new TestTown();
            town.State.roadSettings.generator = RoadGenerator.None;
            AddRoad(town, RoadClass.Main, new float2(-110f, 0f), new float2(110f, 0f));
            var alley = AddRoad(town, RoadClass.Alley, new float2(20f, -80f), new float2(20f, 80f));
            alley.pavementOverride = 0f;
            town.GenerateAll(StageId.Lots);

            int alleyEdges = 0;
            foreach (var block in town.State.blocks)
            {
                for (int k = 0; k < block.outline.Count; k++)
                {
                    int street = block.StreetAt(k);
                    if (street < 0)
                    {
                        continue;
                    }

                    float expected = RoadIds.PathOf(street) == alley.id ? 0f : town.State.roadSettings.pavementWidth;
                    Assert.That(block.PavementAt(k), Is.EqualTo(expected), $"block {block.id} edge {k}");
                    alleyEdges += RoadIds.PathOf(street) == alley.id ? 1 : 0;
                }
            }

            Assert.That(alleyEdges, Is.EqualTo(4), "both sides of the alley, above and below the main road");
            NetworkChecks.AssertLotsFit(town.State);
        }

        [Test]
        public void RoadsCloserThanTwiceTheCornerRadiusWarn()
        {
            using var town = new TestTown();
            town.State.roadSettings.generator = RoadGenerator.None;
            town.State.roadSettings.cornerRadius = 6f;
            AddRoad(town, RoadClass.Main, new float2(-110f, 0f), new float2(110f, 0f));
            AddRoad(town, RoadClass.Main, new float2(-110f, 16f), new float2(110f, 16f));
            AddRoad(town, RoadClass.Main, new float2(0f, -80f), new float2(0f, 80f));

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("closer together than twice the corner radius"));
            town.GenerateAll(StageId.Roads);
        }

        internal static TestTown BentTown(string name, string strategy)
        {
            var town = new TestTown(Strategy(strategy));
            switch (name)
            {
                case "kinked":
                    // Grid off; a main road with a 30 degree bend, a side road and a road along the top.
                    town.State.roadSettings.generator = RoadGenerator.None;
                    AddRoad(town, RoadClass.Main, new float2(-110f, -20f), new float2(0f, -20f), new float2(110f, 43.5f));
                    AddRoad(town, RoadClass.Secondary, new float2(-40f, -80f), new float2(-40f, 80f));
                    AddRoad(town, RoadClass.Main, new float2(-110f, 45f), new float2(110f, 45f));
                    break;
                case "diagonal":
                    AddRoad(town, RoadClass.Main, new float2(-110f, -85f), new float2(110f, 70f));
                    break;
                case "rounded":
                    town.State.roadSettings.cornerRadius = 5f;
                    AddRoad(town, RoadClass.Main, new float2(-110f, -60f), new float2(110f, 50f));
                    break;
            }

            return town;
        }

        private static ILotStrategy Strategy(string name)
        {
            return name switch
            {
                "corners" => new FrontageLotStrategy { reserveCorners = true },
                "terraced" => new TerracedLotStrategy(),
                _ => new FrontageLotStrategy(),
            };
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

        private static Dictionary<int, (List<float2> outline, bool corner)> Capture(TownGenerationState state)
        {
            var result = new Dictionary<int, (List<float2>, bool)>();
            foreach (var lot in state.lots)
            {
                var outline = Simplify(lot.outline.Select(p => math.round(p.xz * 1000f) / 1000f).ToList());
                int start = 0;
                for (int i = 1; i < outline.Count; i++)
                {
                    if (outline[i].x < outline[start].x || (outline[i].x == outline[start].x && outline[i].y < outline[start].y))
                    {
                        start = i;
                    }
                }

                var rotated = outline.Skip(start).Concat(outline.Take(start)).ToList();
                result.Add(lot.id, (rotated, lot.tags.Contains(LotSplitContext.CornerTag)));
            }

            return result;
        }

        /// <summary>
        /// Drops vertices that don't change the shape (within a few millimetres of the line through
        /// their neighbours): clipping leaves such slivers in slightly different places each run.
        /// </summary>
        private static List<float2> Simplify(List<float2> outline)
        {
            bool removed = true;
            while (removed && outline.Count > 3)
            {
                removed = false;
                for (int i = 0; i < outline.Count && outline.Count > 3; i++)
                {
                    float2 a = outline[(i - 1 + outline.Count) % outline.Count];
                    float2 p = outline[i];
                    float2 b = outline[(i + 1) % outline.Count];
                    float2 ab = b - a;
                    float length = math.length(ab);
                    float offLine = length > 1e-4f ? math.abs(Polygon2D.Cross(ab, p - a)) / length : math.distance(p, a);
                    if (offLine <= 0.003f)
                    {
                        outline.RemoveAt(i);
                        removed = true;
                        break;
                    }
                }
            }

            return outline;
        }

        /// <summary>The v1 edge splitter with the same width pickers, for the parity test.</summary>
        private sealed class LegacyStrategy : ILotStrategy
        {
            private readonly string _name;

            public LegacyStrategy(string name)
            {
                _name = name;
            }

            public void Split(LotSplitContext context)
            {
                if (_name == "terraced")
                {
                    var terraced = new TerracedLotStrategy();
                    var pick = terraced.CreatePicker(context);
                    EdgeLotSplitter.Split(context, terraced.reserveCorners, pick, pick);
                    return;
                }

                EdgeLotSplitter.Split(context, _name == "corners", FrontageLotStrategy.CreatePicker(context.Limits));
            }
        }
    }
}
