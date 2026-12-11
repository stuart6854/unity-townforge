using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace StuMillman.TownForge.Tests
{
    /// <summary>
    /// A small town built from in-memory assets (greybox cubes), so tests need no scene or project
    /// assets. Dispose it to destroy everything it made.
    /// </summary>
    internal sealed class TestTown : IDisposable
    {
        public readonly TownGenerationState State;
        public readonly DistrictProfile Profile;
        public readonly DressingKit Kit;
        /// <summary>Crossings, lamps and corner props, for <see cref="RoadFurniture"/>.</summary>
        public readonly RoadKit Roads;

        private readonly List<Object> _owned = new();

        public TestTown(ILotStrategy lotStrategy = null, uint seed = 1)
        {
            Kit = Own(ScriptableObject.CreateInstance<DressingKit>());
            Kit.pathMaterial = Own(new Material(Shader.Find("Hidden/InternalErrorShader"))); // paths and driveways need a material
            Kit.streetFence = Piece(Box("Picket", new Vector3(0.1f, 1f, 2.5f)));
            Kit.lotFence = Piece(Box("Fence", new Vector3(0.1f, 1.8f, 2.5f)));
            Kit.yardProps.Add(new DressingProp { piece = Piece(Box("Tree", new Vector3(1.5f, 4f, 1.5f))) });
            Kit.drivewayProps.Add(new DressingProp { piece = Piece(Box("Car", new Vector3(1.8f, 1.4f, 4.2f))) });
            Roads = Own(ScriptableObject.CreateInstance<RoadKit>());
            Roads.crossing = Piece(Box("Crossing", new Vector3(3f, 0.02f, 0.6f)));
            Roads.lamp = Piece(Box("Lamp", new Vector3(0.3f, 4f, 0.3f)));
            Roads.cornerProp = Piece(Box("Bin", new Vector3(0.6f, 1f, 0.6f)));
            Kit.minYardProps = 1;
            Kit.maxYardProps = 3;

            Profile = Own(ScriptableObject.CreateInstance<DistrictProfile>());
            Profile.lotStrategy = lotStrategy ?? new FrontageLotStrategy();
            Profile.dressing = Kit;
            Profile.providers.Add(new StackedBuildingProvider
            {
                basePrefab = Box("House Base", new Vector3(8f, 3f, 9f)),
                floorPrefabs = { Box("House Floor", new Vector3(8f, 3f, 9f)) },
                minFloors = 1,
                maxFloors = 2,
            });
            Profile.providers.Add(new StackedBuildingProvider
            {
                basePrefab = Box("Narrow Base", new Vector3(5f, 3f, 7f)),
                floorPrefabs = { Box("Narrow Floor", new Vector3(5f, 3f, 7f)) },
                minFloors = 2,
                maxFloors = 3,
            });

            foreach (var provider in Profile.providers)
            {
                (provider as StackedBuildingProvider)?.Measure(true);
            }

            State = Own(ScriptableObject.CreateInstance<TownGenerationState>());
            State.bounds = AreaPolygon.Rectangle(new float2(200f, 150f));
            State.defaultProfile = Profile;
            for (int i = 0; i < 4; i++)
            {
                State.GetStage((StageId)i).seed = seed + (uint)i * 7u;
            }
        }

        public TownGenerator CreateGenerator()
        {
            return new TownGenerator(State, TownForgeStages.CreateDefault());
        }

        /// <summary>Generates and accepts every stage up to and including <paramref name="last"/>.</summary>
        public TownGenerator GenerateAll(StageId last = StageId.Dressing)
        {
            var generator = CreateGenerator();
            for (var id = StageId.Roads; id <= last; id++)
            {
                generator.Generate(id);
                generator.Accept(id);
            }

            return generator;
        }

        /// <summary>The road kit's pieces for the current roads and blocks.</summary>
        public List<PiecePlacement> BuildFurniture()
        {
            var output = new List<PiecePlacement>();
            RoadFurniture.Build(State, Roads, output);
            return output;
        }

        /// <summary>The generated output as JSON, for comparing two runs.</summary>
        public string Snapshot()
        {
            return JsonUtility.ToJson(new Output
            {
                blocks = State.blocks,
                lots = State.lots,
                buildings = State.buildings,
                dressing = State.dressing,
            });
        }

        public void Dispose()
        {
            for (int i = _owned.Count - 1; i >= 0; i--)
            {
                if (_owned[i] != null)
                {
                    Object.DestroyImmediate(_owned[i]);
                }
            }

            _owned.Clear();
        }

        private T Own<T>(T obj) where T : Object
        {
            obj.hideFlags = HideFlags.HideAndDontSave;
            _owned.Add(obj);
            return obj;
        }

        /// <summary>An empty root with a cube child, so the measured size is the child's scale.</summary>
        private GameObject Box(string name, Vector3 size)
        {
            var root = Own(new GameObject(name));
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(cube.GetComponent<Collider>());
            cube.hideFlags = HideFlags.HideAndDontSave;
            cube.transform.SetParent(root.transform, false);
            cube.transform.localScale = size;
            cube.transform.localPosition = new Vector3(0f, size.y * 0.5f, 0f);
            return root;
        }

        private static KitPiece Piece(GameObject prefab)
        {
            var piece = new KitPiece { prefab = prefab };
            piece.Measure(true);
            return piece;
        }

        [Serializable]
        private class Output
        {
            public List<Block> blocks;
            public List<Lot> lots;
            public List<BuildingRecord> buildings;
            public List<DressingRecord> dressing;
        }
    }
}
