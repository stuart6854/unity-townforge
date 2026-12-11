using System.Collections.Generic;
using System.IO;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace StuMillman.TownForge.Editor
{
    /// <summary>
    /// Creates placeholder building pieces (boxes with a roof and a door on the front),
    /// a piece set and a state asset, so the pipeline can be tried without any art.
    /// Running it again updates the same assets.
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
            EnsureFolder(Folder + "/Pieces");

            CreateMaterial("Road", new Color(0.22f, 0.22f, 0.24f));
            var roof = CreateMaterial("Roof", new Color(0.36f, 0.3f, 0.3f));
            var door = CreateMaterial("Door", new Color(0.9f, 0.55f, 0.15f));
            var bodies = new[]
            {
                CreateMaterial("Body_Light", new Color(0.82f, 0.82f, 0.8f)),
                CreateMaterial("Body_Warm", new Color(0.8f, 0.68f, 0.55f)),
                CreateMaterial("Body_Cool", new Color(0.58f, 0.66f, 0.74f)),
            };

            // name, width cells (along street), depth cells, height, weight
            var specs = new (string name, int width, int depth, float height, float weight)[]
            {
                ("House", 2, 2, 5f, 3f),
                ("WideHouse", 3, 2, 6f, 2f),
                ("Shop", 3, 3, 8f, 1.5f),
                ("Block", 4, 4, 14f, 1f),
                ("Tower", 2, 3, 22f, 0.4f),
            };

            var pieceSet = LoadOrCreate<PieceSet>(Folder + "/Greybox Piece Set.asset");
            pieceSet.cellSize = CellSize;
            pieceSet.pieces.Clear();

            foreach (var spec in specs)
            {
                var piece = LoadOrCreate<PieceDefinition>($"{Folder}/Pieces/{spec.name}.asset");
                piece.variants.Clear();
                for (int v = 0; v < bodies.Length; v++)
                {
                    piece.variants.Add(CreateBuildingPrefab($"{spec.name}_{v}", spec.width, spec.depth, spec.height, bodies[v], roof, door));
                }

                piece.footprintCells = new int2(spec.width, spec.depth);
                piece.tags = new List<string> { "building" };
                piece.weight = spec.weight;
                piece.sockets.Clear();
                EditorUtility.SetDirty(piece);
                pieceSet.pieces.Add(piece);
            }

            EditorUtility.SetDirty(pieceSet);

            var state = LoadOrCreate<TownGenerationState>(Folder + "/Greybox Town.asset");
            state.pieceSet = pieceSet;
            EditorUtility.SetDirty(state);

            AssetDatabase.SaveAssets();
            Selection.activeObject = state;
            EditorGUIUtility.PingObject(state);
            Debug.Log($"TownForge: greybox sample created in {Folder}. Assign 'Greybox Town' to a Town Forge Builder, and 'Road' as its road material.");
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
