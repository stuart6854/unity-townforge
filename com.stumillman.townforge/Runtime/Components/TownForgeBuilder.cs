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

            var positions = new Dictionary<int, float3>();
            foreach (var node in _state.streets.nodes)
            {
                positions[node.id] = node.position;
            }

            foreach (var edge in _state.streets.edges)
            {
                if (!positions.TryGetValue(edge.fromNode, out var a) || !positions.TryGetValue(edge.toNode, out var b))
                {
                    continue;
                }

                float3 delta = b - a;
                float length = math.length(delta);
                if (length < 0.01f)
                {
                    continue;
                }

                // Greybox road: a flat box whose top sits at the road height.
                var segment = GameObject.CreatePrimitive(PrimitiveType.Cube);
                segment.name = $"Road {edge.id}";
                segment.transform.SetParent(parent, false);
                segment.transform.localPosition = (a + b) * 0.5f - new float3(0f, 0.05f, 0f);
                segment.transform.localRotation = Quaternion.LookRotation(delta / length, Vector3.up);
                segment.transform.localScale = new Vector3(edge.width, 0.1f, length);
                if (_roadMaterial != null)
                {
                    segment.GetComponent<Renderer>().sharedMaterial = _roadMaterial;
                }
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
