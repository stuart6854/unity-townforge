using System.Linq;
using NUnit.Framework;
using StuMillman.TownForge.Editor;
using UnityEngine;

namespace StuMillman.TownForge.Tests
{
    /// <summary>Finding which catalogs, kits and profiles use an object.</summary>
    public class UsageFinderTests
    {
        [Test]
        public void FindsAPrefabInAKitAndAProvider()
        {
            using var town = new TestTown();
            var fence = town.Kit.lotFence.prefab;
            var houseBase = ((StackedBuildingProvider)town.Profile.providers[0]).basePrefab;

            var fenceUses = UsageFinder.Find(fence, new Object[] { town.Kit, town.Profile });
            Assert.That(fenceUses.Select(u => (u.Asset, u.Label)), Is.EquivalentTo(new[] { ((Object)town.Kit, "lotFence › prefab") }));

            var baseUses = UsageFinder.Find(houseBase, new Object[] { town.Kit, town.Profile });
            Assert.That(baseUses.Select(u => (u.Asset, u.Label)), Is.EquivalentTo(new[] { ((Object)town.Profile, "providers[0] › basePrefab") }));
        }

        [Test]
        public void FindsAMaterial()
        {
            using var town = new TestTown();
            var uses = UsageFinder.Find(town.Kit.pathMaterial, new Object[] { town.Kit, town.Profile });
            Assert.That(uses.Select(u => u.Label), Is.EquivalentTo(new[] { "pathMaterial" }));
        }

        [Test]
        public void FindsEveryPlaceInAList()
        {
            using var town = new TestTown();
            var tree = town.Kit.yardProps[0].piece.prefab;
            town.Kit.yardProps.Add(new DressingProp { piece = new KitPiece { prefab = tree } });

            var uses = UsageFinder.Find(tree, new Object[] { town.Kit });
            Assert.That(uses.Select(u => u.Label), Is.EquivalentTo(new[] { "yardProps[0] › piece › prefab", "yardProps[1] › piece › prefab" }));
        }

        [Test]
        public void AnUnusedObjectHasNoUsages()
        {
            using var town = new TestTown();
            var other = new GameObject("Unused") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                Assert.That(UsageFinder.Find(other, new Object[] { town.Kit, town.Profile }), Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(other);
            }
        }

        [TestCase("entries.Array.data[3].prefab", "entries[3] › prefab")]
        [TestCase("dressing", "dressing")]
        public void LabelsArePlain(string path, string label)
        {
            Assert.That(UsageFinder.ToLabel(path), Is.EqualTo(label));
        }
    }
}
