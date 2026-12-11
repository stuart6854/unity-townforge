using NUnit.Framework;

namespace StuMillman.TownForge.Tests
{
    /// <summary>The v2 road network must reproduce the v1 grid towns recorded in Tests/Editor/Golden.</summary>
    public class GridParityTests
    {
        [TestCaseSource(typeof(GoldenTowns), nameof(GoldenTowns.Names))]
        public void RoadsAndBlocksMatchTheRecordedGrid(string name)
        {
            using var town = new TestTown();
            GoldenTowns.Configure(name, town);
            town.GenerateAll(StageId.Roads);

            var problems = GoldenTowns.Diff(GoldenTowns.Load(name), GoldenTowns.Capture(town.State));

            Assert.That(problems, Is.Empty, string.Join("\n", problems));
        }

        /// <summary>Rewrites the golden files from the v1 grid stage. Run by hand only.</summary>
        [Explicit("Rewrites the golden files")]
        [TestCaseSource(typeof(GoldenTowns), nameof(GoldenTowns.Names))]
        public void RecordGoldenFiles(string name)
        {
            using var town = new TestTown();
            GoldenTowns.Configure(name, town);
            var generator = new TownGenerator(town.State, new IGenerationStage[]
            {
                new GridRoadStage(new GridBlockBuilder()),
                new BlockLotStage(),
                new LotBuildingStage(),
                new LotDressingStage(),
            });
            generator.Generate(StageId.Roads);
            generator.Accept(StageId.Roads);

            GoldenTowns.Save(name, GoldenTowns.Capture(town.State));
        }
    }
}
