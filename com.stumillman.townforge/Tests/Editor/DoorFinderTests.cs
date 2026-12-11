using System.Collections.Generic;
using NUnit.Framework;
using StuMillman.TownForge.Editor;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge.Tests
{
    /// <summary>
    /// Door finding on a box house 6 m wide and 8 m deep, standing on a 1 m plinth, with its door
    /// on the +X side 1.5 m along from the middle (towards +Z).
    /// </summary>
    public class DoorFinderTests
    {
        private const float Plinth = 1f;
        private readonly List<Object> _owned = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _owned)
            {
                if (obj != null)
                {
                    Object.DestroyImmediate(obj);
                }
            }

            _owned.Clear();
        }

        [Test]
        public void FindsAChildNamedLikeADoor()
        {
            var house = BuildHouse(withSteps: false);
            Assert.That(DoorFinder.FindDoorChild(house)?.name, Is.EqualTo("Front Door"));
        }

        [Test]
        public void GuessesTheSideTheDoorIsOn()
        {
            var house = BuildHouse(withSteps: false);
            Assert.That(DoorFinder.GuessFrontYaw(house, DoorFinder.FindDoorChild(house)), Is.EqualTo(-90f));
        }

        [Test]
        public void SuggestsOffsetsFromTheDoorChild()
        {
            var house = BuildHouse(withSteps: false);
            Assert.That(DoorFinder.TrySuggestFromChild(house, -90f, out var suggestion), Is.True);

            // Turned -90, the +X side faces the street (+Z) and the door lands at x = -1.5: the
            // viewer looks along -Z, so that is 1.5 m to their right.
            Assert.That(suggestion.doorOffset.x, Is.EqualTo(1.5f).Within(0.05f), "door x");
            Assert.That(suggestion.doorOffset.y, Is.EqualTo(0f).Within(0.05f), "set-back");
            Assert.That(suggestion.threshold, Is.EqualTo(Plinth).Within(0.05f));
            Assert.That(suggestion.heightOffset, Is.EqualTo(-Plinth).Within(0.05f), "no step: sink to the door");
        }

        [Test]
        public void StepsDownToTheGroundNeedNoSinking()
        {
            var house = BuildHouse(withSteps: true);
            Assert.That(DoorFinder.TrySuggestFromChild(house, -90f, out var suggestion), Is.True);
            Assert.That(suggestion.heightOffset, Is.EqualTo(0f), $"biggest drop {suggestion.biggestDrop:0.00}");
        }

        [Test]
        public void AClickHigherUpTheDoorSlidesDownToItsBottom()
        {
            var house = BuildHouse(withSteps: false);
            // Aim at the middle of the door the child gives.
            DoorFinder.TrySuggestFromChild(house, -90f, out var expected);
            var target = new Vector3(expected.door.x, Plinth + 1.5f, expected.door.z);
            var from = target + new Vector3(0.5f, 1f, 6f);

            Assert.That(DoorFinder.TrySuggestFromClick(house, -90f, new Ray(from, target - from), out var clicked), Is.True);
            Assert.That(clicked.doorOffset.x, Is.EqualTo(expected.doorOffset.x).Within(0.05f));
            Assert.That(clicked.doorOffset.y, Is.EqualTo(expected.doorOffset.y).Within(0.1f));
            Assert.That(clicked.threshold, Is.EqualTo(Plinth).Within(0.05f));
            Assert.That(clicked.heightOffset, Is.EqualTo(-Plinth).Within(0.05f));
        }

        [Test]
        public void ARayThatMissesSuggestsNothing()
        {
            var house = BuildHouse(withSteps: false);
            var ray = new Ray(new Vector3(50f, 2f, 50f), Vector3.up);
            Assert.That(DoorFinder.TrySuggestFromClick(house, -90f, ray, out _), Is.False);
        }

        private GameObject BuildHouse(bool withSteps)
        {
            var root = new GameObject("House") { hideFlags = HideFlags.HideAndDontSave };
            _owned.Add(root);
            // Plinth and walls share the +X face (x = 3).
            Box(root, "Plinth", new Vector3(0f, Plinth * 0.5f, 0f), new Vector3(6f, Plinth, 8f));
            Box(root, "Walls", new Vector3(0f, Plinth + 1.5f, 0f), new Vector3(6f, 3f, 8f));
            // The door stands 5 cm proud of the wall.
            Box(root, "Front Door", new Vector3(3.025f, Plinth + 1.05f, 1.5f), new Vector3(0.05f, 2.1f, 1f));
            if (withSteps)
            {
                // 0.33 m risers down to the ground, 0.3 m deep each.
                for (int i = 0; i < 3; i++)
                {
                    float top = Plinth - i * Plinth / 3f; // a landing at door level, then two steps down
                    Box(root, "Step", new Vector3(3f + 0.15f + i * 0.3f, top * 0.5f, 1.5f), new Vector3(0.3f, top, 1.2f));
                }
            }

            return root;
        }

        private static void Box(GameObject root, string name, Vector3 centre, Vector3 size)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(cube.GetComponent<Collider>());
            cube.name = name;
            cube.hideFlags = HideFlags.HideAndDontSave;
            cube.transform.SetParent(root.transform, false);
            cube.transform.localPosition = centre;
            cube.transform.localScale = size;
        }
    }
}
