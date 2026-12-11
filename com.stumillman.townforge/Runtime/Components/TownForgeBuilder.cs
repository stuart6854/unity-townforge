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
        [Tooltip("Mark the generated objects Static (batching and reflection probes) in the editor, so Unity can batch the thousands of fence and prop pieces. Turn off to move pieces at runtime.")]
        [SerializeField] private bool _markStatic = true;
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
            BuildDressing(root);
#if UNITY_EDITOR
            if (_markStatic)
            {
                const UnityEditor.StaticEditorFlags flags = UnityEditor.StaticEditorFlags.BatchingStatic
                    | UnityEditor.StaticEditorFlags.ReflectionProbeStatic;
                foreach (var child in root.GetComponentsInChildren<Transform>(true))
                {
                    UnityEditor.GameObjectUtility.SetStaticEditorFlags(child.gameObject, flags);
                }
            }
#endif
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
            float kerbHeight = _state.KerbHeight;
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

        private void BuildDressing(Transform root)
        {
            if (_state.dressing.Count == 0)
            {
                return;
            }

            var parent = new GameObject("Dressing").transform;
            parent.SetParent(root, false);
            bool colliders = _state.roadKit == null || _state.roadKit.addColliders;

            // Lot surfaces: each block behind its pavement, with its district's material.
            var lotDistrict = new Dictionary<int, int>();
            foreach (var lot in _state.lots)
            {
                lotDistrict.TryAdd(lot.blockId, lot.districtIndex);
            }

            var surfaces = new List<(Material material, float uv, Block block)>();
            var surfaceMaterials = new List<Material>();
            foreach (var block in _state.blocks)
            {
                if (block.outline.Count < 3)
                {
                    continue;
                }

                int district = lotDistrict.TryGetValue(block.id, out int index) ? index : DistrictUtil.Find(_state.districts, block.Centroid);
                var kit = _state.GetProfile(district)?.dressing;
                if (kit != null && kit.lotMaterial != null)
                {
                    surfaces.Add((kit.lotMaterial, kit.uvPerMetre, block));
                    if (!surfaceMaterials.Contains(kit.lotMaterial)) surfaceMaterials.Add(kit.lotMaterial);
                }
            }

            if (surfaces.Count > 0)
            {
                var data = new MeshData(surfaceMaterials.Count);
                foreach (var (material, uv, block) in surfaces)
                {
                    data.AddTop(BlockGeometry.Buildable(block), block.outline[0].y + _state.KerbHeight, uv, surfaceMaterials.IndexOf(material));
                }

                AddMeshObject(parent, "Lot Surfaces", data.ToMesh("TownForge Lot Surfaces"), colliders, surfaceMaterials.ToArray());
            }

            // Paths and driveways, just above the lot surface.
            var lots = new Dictionary<int, Lot>();
            foreach (var lot in _state.lots)
            {
                lots[lot.id] = lot;
            }

            var strips = new List<(Material material, float uv, PolygonShape shape, float y)>();
            var stripMaterials = new List<Material>();
            foreach (var record in _state.dressing)
            {
                if (record.strips.Count == 0 || !lots.TryGetValue(record.lotId, out var lot))
                {
                    continue;
                }

                var kit = _state.GetProfile(lot.districtIndex)?.dressing;
                if (kit == null)
                {
                    continue;
                }

                float y = (lot.outline.Count > 0 ? lot.outline[0].y : 0f) + _state.KerbHeight + 0.02f;
                foreach (var strip in record.strips)
                {
                    var material = strip.kind == DressingStripKind.Driveway ? kit.DrivewayMaterial : kit.pathMaterial;
                    if (material == null)
                    {
                        continue;
                    }

                    strips.Add((material, kit.uvPerMetre, StripShape(strip), y));
                    if (!stripMaterials.Contains(material)) stripMaterials.Add(material);
                }
            }

            if (strips.Count > 0)
            {
                var data = new MeshData(stripMaterials.Count);
                foreach (var (material, uv, shape, y) in strips)
                {
                    data.AddTop(shape, y, uv, stripMaterials.IndexOf(material));
                }

                AddMeshObject(parent, "Paths", data.ToMesh("TownForge Paths"), false, stripMaterials.ToArray());
            }

            var props = new GameObject("Props").transform;
            props.SetParent(parent, false);
            foreach (var record in _state.dressing)
            {
                AddPieces(record.pieces, props, record.lotId);
                AddPieces(record.boundaryPieces, props, record.lotId);
            }
        }

        private static PolygonShape StripShape(DressingStrip strip)
        {
            float2 along = math.normalizesafe(strip.end - strip.start, new float2(0f, 1f));
            float2 half = new float2(along.y, -along.x) * (strip.width * 0.5f);
            var shape = new PolygonShape();
            shape.outer.Add(strip.start - half);
            shape.outer.Add(strip.end - half);
            shape.outer.Add(strip.end + half);
            shape.outer.Add(strip.start + half);
            if (Polygon2D.SignedArea(shape.outer) < 0f)
            {
                shape.outer.Reverse();
            }

            return shape;
        }

        private static void AddPieces(List<PiecePlacement> pieces, Transform parent, int lotId)
        {
            foreach (var placement in pieces)
            {
                if (placement.prefab == null)
                {
                    continue;
                }

                var instance = InstantiatePiece(placement.prefab, parent);
                instance.name = $"Lot {lotId} - {placement.prefab.name}";
                instance.transform.localPosition = placement.position;
                instance.transform.localRotation = placement.rotation;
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
