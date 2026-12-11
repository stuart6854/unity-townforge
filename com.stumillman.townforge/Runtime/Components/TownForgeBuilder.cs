using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Places a town in the scene: holds the state asset, turns its stored output into
    /// GameObjects under a "Generated" child, and draws the area, roads and lots as gizmos.
    /// The state's positions are in this object's local space.
    /// </summary>
    [AddComponentMenu("TownForge/Town Forge Builder")]
    public class TownForgeBuilder : MonoBehaviour
    {
        public const string GeneratedRootName = "Generated (TownForge)";

        [SerializeField] private TownGenerationState _state;
        [Tooltip("Used for roads and pavements when the state has no road kit.")]
        [SerializeField] private Material _roadMaterial;
        [SerializeField] private bool _drawBlockGizmos = true;
        [SerializeField] private bool _drawLotGizmos = true;
        [SerializeField] private bool _drawDistrictGizmos = true;

        /// <summary>Gizmo colour for a block kind (also used by the editor).</summary>
        public static Color GetBlockColor(BlockKind kind)
        {
            return kind switch
            {
                BlockKind.Park => new Color(0.35f, 0.9f, 0.35f),
                BlockKind.Empty => new Color(0.55f, 0.55f, 0.55f),
                _ => new Color(1f, 0.6f, 0.2f),
            };
        }

        public TownGenerationState State
        {
            get => _state;
            set => _state = value;
        }

        public TownGenerator CreateGenerator()
        {
            return new TownGenerator(_state, TownForgeStages.CreateDefault());
        }

        /// <summary>Destroys the generated GameObjects. The state asset is untouched.</summary>
        public void ClearGenerated()
        {
            var root = transform.Find(GeneratedRootName);
            if (root != null)
            {
                // Generated meshes aren't assets: destroy them with their objects.
                foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = filter.sharedMesh;
                    if (mesh != null && mesh.name.StartsWith("TownForge "))
                    {
                        if (Application.isPlaying) Destroy(mesh); else DestroyImmediate(mesh);
                    }
                }

                DestroySafe(root.gameObject);
            }
        }

        /// <summary>Recreates the generated GameObjects from the state asset.</summary>
        public void RebuildGenerated()
        {
            ClearGenerated();
            if (_state == null)
            {
                return;
            }

            var root = new GameObject(GeneratedRootName).transform;
            root.SetParent(transform, false);
            BuildRoads(root);
            BuildBuildings(root);
        }

        private void BuildRoads(Transform root)
        {
            var parent = new GameObject("Roads").transform;
            parent.SetParent(root, false);
            if (_state.streets.edges.Count == 0)
            {
                return;
            }

            var kit = _state.roadKit;
            float uvPerMetre = kit != null ? kit.uvPerMetre : 0.25f;
            float kerbHeight = kit != null ? kit.kerbHeight : 0.15f;
            bool colliders = kit == null || kit.addColliders;
            var roadMaterial = kit != null && kit.roadMaterial != null ? kit.roadMaterial : _roadMaterial;
            var pavementMaterial = kit != null && kit.pavementMaterial != null ? kit.pavementMaterial : _roadMaterial;
            var kerbMaterial = kit != null && kit.kerbMaterial != null ? kit.kerbMaterial : pavementMaterial;

            AddMeshObject(parent, "Road Surface", RoadMeshBuilder.BuildRoadSurface(_state, uvPerMetre), colliders, roadMaterial);
            AddMeshObject(parent, "Pavements", RoadMeshBuilder.BuildPavement(_state, kerbHeight, uvPerMetre), colliders, pavementMaterial, kerbMaterial);

            var furniture = new List<PiecePlacement>();
            RoadFurniture.Build(_state, kit, furniture);
            if (furniture.Count > 0)
            {
                var props = new GameObject("Road Props").transform;
                props.SetParent(parent, false);
                foreach (var placement in furniture)
                {
                    var instance = InstantiatePiece(placement.prefab, props);
                    instance.transform.localPosition = placement.position;
                    instance.transform.localRotation = placement.rotation;
                }
            }
        }

        private static void AddMeshObject(Transform parent, string name, Mesh mesh, bool collider, params Material[] materials)
        {
            if (mesh.vertexCount == 0)
            {
                return;
            }

            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = materials;
            if (collider)
            {
                go.AddComponent<MeshCollider>().sharedMesh = mesh;
            }
        }

        private void BuildBuildings(Transform root)
        {
            var parent = new GameObject("Buildings").transform;
            parent.SetParent(root, false);

            foreach (var record in _state.buildings)
            {
                foreach (var placement in record.pieces)
                {
                    var prefab = placement.prefab;
                    if (prefab == null)
                    {
                        continue;
                    }

                    var instance = InstantiatePiece(prefab, parent);
                    instance.name = $"Lot {record.lotId} - {prefab.name}";
                    instance.transform.localPosition = placement.position;
                    instance.transform.localRotation = placement.rotation;
                }
            }
        }

        private static GameObject InstantiatePiece(GameObject prefab, Transform parent)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                // Keep the prefab link in edit mode.
                return (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab, parent);
            }
#endif
            return Instantiate(prefab, parent);
        }

        private static void DestroySafe(GameObject target)
        {
            if (Application.isPlaying)
            {
                Destroy(target);
            }
            else
            {
                DestroyImmediate(target);
            }
        }

        private void OnDrawGizmos()
        {
            if (_state == null)
            {
                return;
            }

            Gizmos.matrix = transform.localToWorldMatrix;

            Gizmos.color = Color.yellow;
            if (_state.bounds != null)
            {
                DrawPolygon(_state.bounds.points);
            }

            Gizmos.color = new Color(1f, 0.3f, 0.3f);
            foreach (var area in _state.ignoreAreas)
            {
                if (area != null)
                {
                    DrawPolygon(area.points);
                }
            }

            if (_drawDistrictGizmos)
            {
                for (int i = 0; i < _state.districts.Count; i++)
                {
                    var district = _state.districts[i];
                    if (district?.area != null)
                    {
                        Gizmos.color = DistrictUtil.GetColor(i);
                        DrawPolygon(district.area.points, 0.2f);
                    }
                }
            }

            if (_drawBlockGizmos)
            {
                foreach (var block in _state.blocks)
                {
                    Gizmos.color = GetBlockColor(block.kind);
                    DrawLoop(block.outline, 0.1f);
                    foreach (var hole in block.holes)
                    {
                        DrawLoop(hole.points, 0.1f);
                    }
                }
            }

            if (_drawLotGizmos)
            {
                Gizmos.color = new Color(0.3f, 0.9f, 1f, 0.8f);
                foreach (var lot in _state.lots)
                {
                    DrawLoop(lot.outline, 0.15f);
                }
            }
        }

        private static void DrawPolygon(List<float2> points, float height = 0.1f)
        {
            for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
            {
                Gizmos.DrawLine(new Vector3(points[j].x, height, points[j].y), new Vector3(points[i].x, height, points[i].y));
            }
        }

        private static void DrawLoop(List<float3> points, float height)
        {
            var lift = new Vector3(0f, height, 0f);
            for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
            {
                Gizmos.DrawLine((Vector3)points[j] + lift, (Vector3)points[i] + lift);
            }
        }
    }
}
