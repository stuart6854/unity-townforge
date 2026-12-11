using NUnit.Framework;
using StuMillman.TownForge.Editor;
using UnityEngine;

namespace StuMillman.TownForge.Tests
{
    /// <summary>Which stage goes stale when a profile, catalog or dressing kit changes.</summary>
    public class StaleMarkerTests
    {
        [Test]
        public void ProfileChangesMarkTheStageTheyAffect()
        {
            using var town = new TestTown();
            Assert.That(StaleMarker.GetStageToMark(town.State, town.Profile, StaleMarker.Change.Lots), Is.EqualTo(StageId.Lots));
            Assert.That(StaleMarker.GetStageToMark(town.State, town.Profile, StaleMarker.Change.Buildings), Is.EqualTo(StageId.Buildings));
            Assert.That(StaleMarker.GetStageToMark(town.State, town.Profile, StaleMarker.Change.Dressing), Is.EqualTo(StageId.Dressing));
        }

        [Test]
        public void BuildingChangesReachBackToLotsForTerracedRows()
        {
            using var town = new TestTown(new TerracedLotStrategy());
            Assert.That(StaleMarker.GetStageToMark(town.State, town.Profile, StaleMarker.Change.Buildings), Is.EqualTo(StageId.Lots));
        }

        [Test]
        public void DressingKitChangesMarkDressing()
        {
            using var town = new TestTown();
            Assert.That(StaleMarker.GetStageToMark(town.State, town.Kit, StaleMarker.Change.Dressing), Is.EqualTo(StageId.Dressing));
        }

        [Test]
        public void AssetsTheTownDoesNotUseMarkNothing()
        {
            using var town = new TestTown();
            var other = ScriptableObject.CreateInstance<DressingKit>();
            try
            {
                Assert.That(StaleMarker.GetStageToMark(town.State, other, StaleMarker.Change.Dressing), Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(other);
            }
        }

        [Test]
        public void ADistrictsProfileCountsToo()
        {
            using var town = new TestTown();
            var districtProfile = ScriptableObject.CreateInstance<DistrictProfile>();
            try
            {
                town.State.districts.Add(new District { profile = districtProfile });
                Assert.That(StaleMarker.GetStageToMark(town.State, districtProfile, StaleMarker.Change.Lots), Is.EqualTo(StageId.Lots));
            }
            finally
            {
                Object.DestroyImmediate(districtProfile);
            }
        }
    }
}
