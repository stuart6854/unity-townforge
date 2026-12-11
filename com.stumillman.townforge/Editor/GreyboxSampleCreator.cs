using System.Collections.Generic;
using System.IO;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace StuMillman.TownForge.Editor
{
    /// <summary>
    /// Creates placeholder buildings (boxes with a roof and a door on the front), a catalog,
    /// a suburb and a downtown profile, and a state asset, so the pipeline can be tried
    /// without any art. Running it again updates the same assets.
    /// </summary>
    public static class GreyboxSampleCreator
    {
        private const string Folder = "Assets/TownForge Greybox";
        private const float CellSize = 4f;
        private const float FootprintFill = 0.85f;

        [MenuItem("Tools/TownForge/Create Greybox Sample")]
        public static void Create()
        {
            EnsureFolder(Folder);
            EnsureFolder(Folder + "/Materials");
            EnsureFolder(Folder + "/Prefabs");
            // Left over from older versions of this sample.
            AssetDatabase.DeleteAsset(Folder + "/Pieces");
            AssetDatabase.DeleteAsset(Folder + "/Greybox Piece Set.asset");

            var roadMaterial = CreateMaterial("Road", new Color(0.22f, 0.22f, 0.24f));
            var pavementMaterial = CreateMaterial("Pavement", new Color(0.62f, 0.62f, 0.6f));
            var kerbMaterial = CreateMaterial("Kerb", new Color(0.78f, 0.78f, 0.76f));
            var markingMaterial = CreateMaterial("Marking", new Color(0.95f, 0.95f, 0.92f));
            var lampMaterial = CreateMaterial("Lamp", new Color(0.15f, 0.17f, 0.2f));
            var grassMaterial = CreateMaterial("Grass", new Color(0.36f, 0.5f, 0.3f));
            var pathMaterial = CreateMaterial("Path", new Color(0.72f, 0.68f, 0.6f));
            var drivewayMaterial = CreateMaterial("Driveway", new Color(0.4f, 0.4f, 0.42f));
            var woodMaterial = CreateMaterial("Wood", new Color(0.55f, 0.42f, 0.3f));
            var leafMaterial = CreateMaterial("Leaves", new Color(0.25f, 0.42f, 0.22f));
            var carMaterial = CreateMaterial("Car", new Color(0.6f, 0.15f, 0.15f));
            var roof = CreateMaterial("Roof", new Color(0.36f, 0.3f, 0.3f));
            var door = CreateMaterial("Door", new Color(0.9f, 0.55f, 0.15f));
            var bodies = new[]
            {
                CreateMaterial("Body_Light", new Color(0.82f, 0.82f, 0.8f)),
                CreateMaterial("Body_Warm", new Color(0.8f, 0.68f, 0.55f)),
                CreateMaterial("Body_Cool", new Color(0.58f, 0.66f, 0.74f)),
            };

            // name, width cells (along street), depth cells, height, weight, district tag
            var specs = new (string name, int width, int depth, float height, float weight, string tag)[]
            {
                ("House", 2, 2, 5f, 3f, "suburb"),
                ("WideHouse", 3, 2, 6f, 2f, "suburb"),
                ("Shop", 3, 3, 8f, 1.5f, "downtown"),
                ("Block", 4, 4, 14f, 1f, "downtown"),
                ("Tower", 2, 3, 22f, 0.4f, "downtown"),
            };

            var catalog = LoadOrCreate<PremadeCatalog>(Folder + "/Greybox Catalog.asset");
            catalog.entries.Clear();
            foreach (var spec in specs)
            {
                for (int v = 0; v < bodies.Length; v++)
                {
                    var entry = new PremadeEntry
                    {
                        prefab = CreateBuildingPrefab($"{spec.name}_{v}", spec.width, spec.depth, spec.height, bodies[v], roof, door),
                        requiredTags = new List<string> { spec.tag },
                        weight = spec.weight,
                    };
                    entry.Measure(true);
                    catalog.entries.Add(entry);
                }
            }

            EditorUtility.SetDirty(catalog);

            var suburb = CreateProfile("Greybox Suburb", "suburb", catalog, new FrontageLotStrategy(), new LotSettings(), new BuildingSettings { frontSetback = 3f, sideGap = 1.5f });
            var downtown = CreateProfile("Greybox Downtown", "downtown", catalog, new TerracedLotStrategy(),
                new LotSettings { minFrontage = 9f, maxFrontage = 16f, minDepth = 10f, maxDepth = 18f },
                new BuildingSettings { frontSetback = 0f, sideGap = 0f, fillFrontage = true });

            var tree = new DressingProp { piece = Piece(CreateTreePrefab(woodMaterial, leafMaterial)), weight = 2f };
            var bin = new DressingProp { piece = Piece(CreateBoxPrefab("Bin", new Vector3(0.7f, 1.1f, 0.7f), lampMaterial)), zone = YardZone.Back };
            var shed = new DressingProp { piece = Piece(CreateBoxPrefab("Shed", new Vector3(2.4f, 2.2f, 2f), woodMaterial)), weight = 0.5f, zone = YardZone.Back };

            var suburbDressing = LoadOrCreate<DressingKit>(Folder + "/Greybox Suburb Dressing.asset");
            suburbDressing.lotMaterial = grassMaterial;
            suburbDressing.pathMaterial = pathMaterial;
            suburbDressing.drivewayMaterial = drivewayMaterial;
            suburbDressing.drivewayProps = new List<DressingProp> { new() { piece = Piece(CreateCarPrefab(carMaterial, lampMaterial)) } };
            suburbDressing.streetFence = Piece(CreateFencePrefab("Picket Fence", 0.8f, woodMaterial));
            suburbDressing.lotFence = Piece(CreateFencePrefab("Fence", 1.6f, woodMaterial));
            suburbDressing.yardProps = new List<DressingProp> { tree, bin, shed };
            suburbDressing.minYardProps = 1;
            suburbDressing.maxYardProps = 4;
            EditorUtility.SetDirty(suburbDressing);
            suburb.dressing = suburbDressing;
            EditorUtility.SetDirty(suburb);

            var downtownDressing = LoadOrCreate<DressingKit>(Folder + "/Greybox Downtown Dressing.asset");
            downtownDressing.lotMaterial = pavementMaterial;
            downtownDressing.pathMaterial = null;
            downtownDressing.drivewayChance = 0f;
            downtownDressing.yardProps = new List<DressingProp> { new() { piece = bin.piece, zone = YardZone.Back } };
            downtownDressing.minYardProps = 0;
            downtownDressing.maxYardProps = 2;
            EditorUtility.SetDirty(downtownDressing);
            downtown.dressing = downtownDressing;
            EditorUtility.SetDirty(downtown);

            var roadKit = LoadOrCreate<RoadKit>(Folder + "/Greybox Road Kit.asset");
            roadKit.roadMaterial = roadMaterial;
            roadKit.pavementMaterial = pavementMaterial;
            roadKit.kerbMaterial = kerbMaterial;
            roadKit.crossing = new KitPiece { prefab = CreateCrossingPrefab(markingMaterial) };
            roadKit.crossing.Measure(true);
            roadKit.lamp = new KitPiece { prefab = CreateLampPrefab(lampMaterial) };
            roadKit.lamp.Measure(true);
            EditorUtility.SetDirty(roadKit);

            var state = LoadOrCreate<TownGenerationState>(Folder + "/Greybox Town.asset");
            state.roadKit = roadKit;
            state.defaultProfile = suburb;
            if (state.districts.Count == 0)
            {
                state.districts.Add(new District { name = "Downtown", profile = downtown, area = AreaPolygon.Rectangle(new float2(90f, 70f)) });
            }

            EditorUtility.SetDirty(state);

            AssetDatabase.SaveAssets();
            Selection.activeObject = state;
            EditorGUIUtility.PingObject(state);
            Debug.Log($"TownForge: greybox sample created in {Folder}. Assign 'Greybox Town' to a Town Forge Builder, and 'Road' as its road material.");
        }

        private static DistrictProfile CreateProfile(string name, string tag, PremadeCatalog catalog, ILotStrategy lotStrategy, LotSettings lots, BuildingSettings buildings)
        {
            var profile = LoadOrCreate<DistrictProfile>($"{Folder}/{name}.asset");
            profile.tags = new List<string> { tag };
            profile.lotStrategy = lotStrategy;
            profile.lots = lots;
            profile.buildings = buildings;
            profile.providers = new List<IBuildingProvider> { new PremadeBuildingProvider { catalog = catalog } };
            EditorUtility.SetDirty(profile);
            return profile;
        }

        private static GameObject CreateBuildingPrefab(string name, int widthCells, int depthCells, float height, Material body, Material roof, Material door)
        {
            var root = new GameObject(name);
            float width = widthCells * CellSize * FootprintFill;
            float depth = depthCells * CellSize * FootprintFill;

            AddCube(root.transform, "Body", new Vector3(0f, height * 0.5f, 0f), new Vector3(width, height, depth), body);
            AddCube(root.transform, "Roof", new Vector3(0f, height + 0.2f, 0f), new Vector3(width + 0.4f, 0.4f, depth + 0.4f), roof);
            // Door on the +Z face marks the front.
            AddCube(root.transform, "Door", new Vector3(0f, 1.1f, depth * 0.5f + 0.05f), new Vector3(1.2f, 2.2f, 0.1f), door);

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{Folder}/Prefabs/{name}.prefab");
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static KitPiece Piece(GameObject prefab)
        {
            var piece = new KitPiece { prefab = prefab };
            piece.Measure(true);
            return piece;
        }

        /// <summary>A 2 m fence panel; forward (+Z) runs along the fence line.</summary>
        private static GameObject CreateFencePrefab(string name, float height, Material material)
        {
            var root = new GameObject(name);
            AddCube(root.transform, "Post", new Vector3(0f, height * 0.5f, -0.95f), new Vector3(0.1f, height, 0.1f), material);
            AddCube(root.transform, "Rail Top", new Vector3(0f, height * 0.85f, 0f), new Vector3(0.05f, 0.1f, 2f), material);
            AddCube(root.transform, "Rail Low", new Vector3(0f, height * 0.35f, 0f), new Vector3(0.05f, 0.1f, 2f), material);
            return SavePrefab(root, name);
        }

        private static GameObject CreateTreePrefab(Material trunk, Material leaves)
        {
            var root = new GameObject("Tree");
            AddCube(root.transform, "Trunk", new Vector3(0f, 1.25f, 0f), new Vector3(0.35f, 2.5f, 0.35f), trunk);
            AddCube(root.transform, "Crown", new Vector3(0f, 3.4f, 0f), new Vector3(2.6f, 2.4f, 2.6f), leaves);
            return SavePrefab(root, "Tree");
        }

        private static GameObject CreateBoxPrefab(string name, Vector3 size, Material material)
        {
            var root = new GameObject(name);
            AddCube(root.transform, "Body", new Vector3(0f, size.y * 0.5f, 0f), size, material);
            return SavePrefab(root, name);
        }

        /// <summary>A car facing +Z (forward = towards the street when parked).</summary>
        private static GameObject CreateCarPrefab(Material body, Material cabin)
        {
            var root = new GameObject("Car");
            AddCube(root.transform, "Body", new Vector3(0f, 0.55f, 0f), new Vector3(1.8f, 0.7f, 4.2f), body);
            AddCube(root.transform, "Cabin", new Vector3(0f, 1.2f, -0.3f), new Vector3(1.6f, 0.6f, 2.2f), cabin);
            return SavePrefab(root, "Car");
        }

        /// <summary>Zebra stripes 4 m wide and 3 m long; forward (+Z) runs along the road.</summary>
        private static GameObject CreateCrossingPrefab(Material marking)
        {
            var root = new GameObject("Crossing");
            for (int i = 0; i < 5; i++)
            {
                AddCube(root.transform, $"Stripe {i}", new Vector3(-1.6f + i * 0.8f, 0.01f, 0f), new Vector3(0.4f, 0.02f, 3f), marking);
            }

            return SavePrefab(root, "Crossing");
        }

        /// <summary>A pole with an arm reaching forward (+Z), over the road.</summary>
        private static GameObject CreateLampPrefab(Material material)
        {
            var root = new GameObject("Lamp");
            AddCube(root.transform, "Pole", new Vector3(0f, 2.5f, 0f), new Vector3(0.15f, 5f, 0.15f), material);
            AddCube(root.transform, "Arm", new Vector3(0f, 4.95f, 0.6f), new Vector3(0.12f, 0.12f, 1.3f), material);
            return SavePrefab(root, "Lamp");
        }

        private static GameObject SavePrefab(GameObject root, string name)
        {
            foreach (var collider in root.GetComponentsInChildren<Collider>())
            {
                Object.DestroyImmediate(collider);
            }

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{Folder}/Prefabs/{name}.prefab");
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static void AddCube(Transform parent, string name, Vector3 position, Vector3 scale, Material material)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            cube.transform.SetParent(parent, false);
            cube.transform.localPosition = position;
            cube.transform.localScale = scale;
            cube.GetComponent<Renderer>().sharedMaterial = material;
        }

        private static Material CreateMaterial(string name, Color color)
        {
            string path = $"{Folder}/Materials/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null)
                {
                    shader = Shader.Find("Standard");
                }

                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }

            material.color = color;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static T LoadOrCreate<T>(string path) where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null)
            {
                return asset;
            }

            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
