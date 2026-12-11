using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge.Editor
{
    /// <summary>
    /// Works out where a building prefab's front door is, for setting a catalog entry's Front Yaw,
    /// Door Offset and Height Offset. Two ways in: a child object named like a door, or a point
    /// picked on the mesh (a click on the street preview). All points are in the prefab's space
    /// after the front turn, so the street is +Z.
    /// </summary>
    public static class DoorFinder
    {
        /// <summary>A door higher than this above the ground in front of it needs a step.</summary>
        public const float MaxStep = 0.35f;

        private const float ProbeSpacing = 0.25f;
        private const float ProbeReach = 4f;
        private const float ProbeHeight = 0.5f;

        /// <summary>What was found: offsets ready to copy into an entry.</summary>
        public struct Suggestion
        {
            /// <summary>The door point (bottom middle of the door), after the turn.</summary>
            public float3 door;
            /// <summary>Door Offset: x = metres right of the footprint centre seen from the street, y = set-back from the front face.</summary>
            public float2 doorOffset;
            /// <summary>Height of the bottom of the door above the prefab's pivot.</summary>
            public float threshold;
            /// <summary>The biggest drop met walking straight out from the door to the ground (a step, or a plinth edge).</summary>
            public float biggestDrop;
            /// <summary>Height Offset that brings the door down to the ground when the way out has a drop too big for a step; else 0.</summary>
            public float heightOffset;
        }

        /// <summary>The first child whose name contains "door" or "entrance" (case ignored), or null.</summary>
        public static Transform FindDoorChild(GameObject prefab)
        {
            if (prefab == null)
            {
                return null;
            }

            foreach (var child in prefab.GetComponentsInChildren<Transform>(true))
            {
                if (child == prefab.transform)
                {
                    continue;
                }

                string name = child.name.ToLowerInvariant();
                if ((name.Contains("door") && !name.Contains("indoor")) || name.Contains("entrance"))
                {
                    return child;
                }
            }

            return null;
        }

        /// <summary>
        /// The front turn that brings the side <paramref name="door"/> is on to +Z: the footprint side
        /// nearest the door child. One of 0, -90, 180 or 90, as the door-side buttons use.
        /// </summary>
        public static float GuessFrontYaw(GameObject prefab, Transform door)
        {
            if (!PrefabMeasure.TryGetBounds(prefab, 0f, out var bounds))
            {
                return 0f;
            }

            var p = DoorPoint(prefab, door, 0f);
            // Distance from the door to each face: +Z, +X, -Z, -X.
            float plusZ = bounds.max.z - p.z;
            float plusX = bounds.max.x - p.x;
            float minusZ = p.z - bounds.min.z;
            float minusX = p.x - bounds.min.x;
            float best = math.min(math.min(plusZ, plusX), math.min(minusZ, minusX));
            return best == plusZ ? 0f : best == plusX ? -90f : best == minusZ ? 180f : 90f;
        }

        /// <summary>Suggests offsets from a child named like a door.</summary>
        public static bool TrySuggestFromChild(GameObject prefab, float frontYaw, out Suggestion suggestion)
        {
            suggestion = default;
            var door = FindDoorChild(prefab);
            return door != null && TrySuggest(prefab, frontYaw, DoorPoint(prefab, door, frontYaw), out suggestion);
        }

        /// <summary>
        /// Suggests offsets for a door whose bottom middle is <paramref name="point"/> (after the
        /// turn): the door's x, set-back and threshold height come from the point, and what you'd
        /// step on outside is found by casting down onto the mesh just in front of it.
        /// </summary>
        public static bool TrySuggest(GameObject prefab, float frontYaw, float3 point, out Suggestion suggestion)
        {
            suggestion = default;
            if (!PrefabMeasure.TryGetFootprint(prefab, frontYaw, out var size, out var centre))
            {
                return false;
            }

            // Walk straight out from the door, casting down for porch, step or plinth tops, until
            // reaching the ground. A drop bigger than a step means there's no way down.
            float threshold = math.max(0f, point.y);
            var triangles = GetTriangles(prefab, frontYaw);
            float previous = threshold;
            float biggestDrop = 0f;
            for (float d = ProbeSpacing; d <= ProbeReach && previous > 0.05f; d += ProbeSpacing)
            {
                float height = DownHeight(triangles, new float3(point.x, previous + ProbeHeight, point.z + d), previous + 0.05f);
                biggestDrop = math.max(biggestDrop, previous - height);
                previous = height;
            }

            biggestDrop = math.max(biggestDrop, previous); // still above the ground at the end of the walk

            suggestion.door = new float3(point.x, threshold, point.z);
            suggestion.doorOffset = new float2(centre.x - point.x, centre.y + size.y * 0.5f - point.z);
            suggestion.threshold = threshold;
            suggestion.biggestDrop = biggestDrop;
            suggestion.heightOffset = biggestDrop > MaxStep ? -threshold : 0f;
            return true;
        }

        /// <summary>
        /// Suggests offsets from a click on the door in the street preview: <paramref name="ray"/> is
        /// after the turn. A click on a closed door slides down its face to the bottom; for an open
        /// doorway, click its bottom (the preview looks slightly down, so the click lands on the sill).
        /// </summary>
        public static bool TrySuggestFromClick(GameObject prefab, float frontYaw, Ray ray, out Suggestion suggestion)
        {
            suggestion = default;
            if (!Raycast(prefab, frontYaw, ray, out var hit))
            {
                return false;
            }

            // A click higher up a closed door slides down its face to the bottom: step down while a
            // ray straight in still meets the same face.
            var triangles = GetTriangles(prefab, frontYaw);
            var back = new float3(0f, 0f, -1f);
            float bottom = hit.y;
            for (float y = hit.y - SlideStep; y > 0f; y -= SlideStep)
            {
                var from = new float3(hit.x, y, hit.z + 1f);
                if (!RaycastTriangles(triangles, from, back, out float t) || math.abs(from.z - t - hit.z) > SameFace)
                {
                    break;
                }

                bottom = y;
            }

            return TrySuggest(prefab, frontYaw, new float3(hit.x, bottom, hit.z), out suggestion);
        }

        private const float SlideStep = 0.02f;
        private const float SameFace = 0.03f;

        /// <summary>The nearest point where <paramref name="ray"/> (after the turn) meets the prefab's meshes.</summary>
        public static bool Raycast(GameObject prefab, float frontYaw, Ray ray, out float3 hit)
        {
            float3 origin = ray.origin;
            float3 direction = math.normalize((float3)ray.direction);
            bool found = RaycastTriangles(GetTriangles(prefab, frontYaw), origin, direction, out float nearest);
            hit = origin + direction * nearest;
            return found;
        }

        private static bool RaycastTriangles(List<float3> triangles, float3 origin, float3 direction, out float nearest)
        {
            nearest = float.MaxValue;
            for (int i = 0; i + 2 < triangles.Count; i += 3)
            {
                if (RayTriangle(origin, direction, triangles[i], triangles[i + 1], triangles[i + 2], out float t) && t < nearest)
                {
                    nearest = t;
                }
            }

            return nearest < float.MaxValue;
        }

        /// <summary>Highest surface at or below <paramref name="below"/> under the point; 0 (the ground) if there is none.</summary>
        private static float DownHeight(List<float3> triangles, float3 from, float below)
        {
            float best = 0f;
            float3 down = new float3(0f, -1f, 0f);
            for (int i = 0; i + 2 < triangles.Count; i += 3)
            {
                if (RayTriangle(from, down, triangles[i], triangles[i + 1], triangles[i + 2], out float t))
                {
                    float y = from.y - t;
                    if (y <= below && y > best)
                    {
                        best = y;
                    }
                }
            }

            return best;
        }

        /// <summary>Bottom middle of a door child, after the turn: its meshes' bounds if it has any, else its position.</summary>
        private static float3 DoorPoint(GameObject prefab, Transform door, float frontYaw)
        {
            var turn = Matrix4x4.Rotate(Quaternion.Euler(0f, frontYaw, 0f));
            var toRoot = turn * prefab.transform.worldToLocalMatrix;
            bool found = false;
            var bounds = new Bounds();
            foreach (var filter in door.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null)
                {
                    continue;
                }

                var b = filter.sharedMesh.bounds;
                var matrix = toRoot * filter.transform.localToWorldMatrix;
                for (int corner = 0; corner < 8; corner++)
                {
                    var local = b.center + Vector3.Scale(b.extents, new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));
                    var p = matrix.MultiplyPoint3x4(local);
                    if (found)
                    {
                        bounds.Encapsulate(p);
                    }
                    else
                    {
                        bounds = new Bounds(p, Vector3.zero);
                        found = true;
                    }
                }
            }

            if (found)
            {
                return new float3(bounds.center.x, bounds.min.y, bounds.max.z);
            }

            Vector3 position = toRoot.MultiplyPoint3x4(door.position);
            return position;
        }

        /// <summary>Every mesh triangle of the prefab, three points each, after the turn.</summary>
        private static List<float3> GetTriangles(GameObject prefab, float frontYaw)
        {
            var result = new List<float3>();
            if (prefab == null)
            {
                return result;
            }

            var turn = Matrix4x4.Rotate(Quaternion.Euler(0f, frontYaw, 0f));
            var toRoot = turn * prefab.transform.worldToLocalMatrix;
            foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null)
                {
                    continue;
                }

                var matrix = toRoot * filter.transform.localToWorldMatrix;
                var vertices = mesh.vertices;
                var indices = mesh.triangles;
                for (int i = 0; i < indices.Length; i++)
                {
                    result.Add(matrix.MultiplyPoint3x4(vertices[indices[i]]));
                }
            }

            return result;
        }

        /// <summary>Möller–Trumbore, both faces.</summary>
        private static bool RayTriangle(float3 origin, float3 direction, float3 a, float3 b, float3 c, out float t)
        {
            t = 0f;
            float3 ab = b - a;
            float3 ac = c - a;
            float3 p = math.cross(direction, ac);
            float det = math.dot(ab, p);
            if (math.abs(det) < 1e-8f)
            {
                return false;
            }

            float inverse = 1f / det;
            float3 s = origin - a;
            float u = math.dot(s, p) * inverse;
            if (u < 0f || u > 1f)
            {
                return false;
            }

            float3 q = math.cross(s, ab);
            float v = math.dot(direction, q) * inverse;
            if (v < 0f || u + v > 1f)
            {
                return false;
            }

            t = math.dot(ac, q) * inverse;
            return t > 1e-4f;
        }
    }
}
