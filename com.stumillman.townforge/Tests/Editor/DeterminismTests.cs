using NUnit.Framework;

namespace StuMillman.TownForge.Tests
{
    /// <summary>The same seeds must always give the same town.</summary>
    public class DeterminismTests
    {
        [TestCase(1u)]
        [TestCase(12345u)]
        public void RegeneratingWithTheSameSeedsGivesTheSameTown(uint seed)
        {
            using var town = new TestTown(seed: seed);
            var generator = town.GenerateAll();
            string first = town.Snapshot();
            Assert.That(town.State.buildings, Is.Not.Empty, "the test town should have buildings");
            Assert.That(town.State.dressing, Is.Not.Empty, "the test town should have dressing");

            generator.Clear(StageId.Roads);
            town.GenerateAll();

            Assert.That(town.Snapshot(), Is.EqualTo(first));
        }

        [Test]
        public void TerracedTownRegeneratesTheSame()
        {
            using var town = new TestTown(new TerracedLotStrategy());
            var generator = town.GenerateAll();
            string first = town.Snapshot();

            generator.Clear(StageId.Roads);
            town.GenerateAll();

            Assert.That(town.Snapshot(), Is.EqualTo(first));
        }

        [Test]
        public void ReplayRebuildsTheSameTown()
        {
            using var town = new TestTown();
            var generator = town.GenerateAll();
            string first = town.Snapshot();

            generator.Replay();

            Assert.That(town.Snapshot(), Is.EqualTo(first));
        }

        [Test]
        public void ADifferentSeedGivesADifferentTown()
        {
            using var town = new TestTown();
            var generator = town.GenerateAll();
            string first = town.Snapshot();

            generator.Reroll(StageId.Roads);

            Assert.That(town.Snapshot(), Is.Not.EqualTo(first));
        }

        [Test]
        public void RerollingOneStageLeavesEarlierStagesAlone()
        {
            using var town = new TestTown();
            var generator = town.GenerateAll();
            string lots = UnityEngine.JsonUtility.ToJson(new LotList { lots = town.State.lots });

            generator.Unaccept(StageId.Buildings);
            generator.Reroll(StageId.Buildings);

            Assert.That(UnityEngine.JsonUtility.ToJson(new LotList { lots = town.State.lots }), Is.EqualTo(lots));
        }

        [System.Serializable]
        private class LotList
        {
            public System.Collections.Generic.List<Lot> lots;
        }
    }
}
