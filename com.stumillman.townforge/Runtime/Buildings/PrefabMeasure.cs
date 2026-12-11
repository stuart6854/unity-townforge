using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>Measures prefabs from their meshes, without instantiating them.</summary>
    public static class PrefabMeasure
    {
        /// <summary>
        /// Bounds of every mesh in <paramref name="prefab"/>, relative to its root pivot, after turning
        /// it by <paramref name="yawDegrees"/> around Y. False if it has no meshes.
        /// </summary>
        public static bool TryGetBounds(GameObject prefab, float yawDegrees, out Bounds bounds)
        {
            bounds = default;
            if (prefab == null)
            {
                return false;
            }

            var turn = Matrix4x4.Rotate(Quaternion.Euler(0f, yawDegrees, 0f));
            var toRoot = turn * prefab.transform.worldToLocalMatrix;
            bool found = false;

            foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh != null)
                {
                    Add(toRoot * filter.transform.localToWorldMatrix, filter.sharedMesh.bounds, ref bounds, ref found);
                }
            }

            foreach (var skinned in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (skinned.sharedMesh != null)
                {
                    Add(toRoot * skinned.transform.localToWorldMatrix, skinned.sharedMesh.bounds, ref bounds, ref found);
                }
            }

            return found;
        }

        /// <summary>
        /// Footprint seen from above after the turn: size (x = width, y = depth) and the footprint
        /// centre relative to the pivot.
        /// </summary>
        public static bool TryGetFootprint(GameObject prefab, float yawDegrees, out float2 size, out float2 centre)
        {
            if (TryGetBounds(prefab, yawDegrees, out var bounds))
            {
                size = new float2(bounds.size.x, bounds.size.z);
                centre = new float2(bounds.center.x, bounds.center.z);
                return true;
            }

            size = float2.zero;
            centre = float2.zero;
            return false;
        }

        private static void Add(Matrix4x4 matrix, Bounds local, ref Bounds bounds, ref bool found)
        {
            for (int i = 0; i < 8; i++)
            {
                var corner = local.center + Vector3.Scale(local.extents, new Vector3(
                    (i & 1) == 0 ? -1f : 1f,
                    (i & 2) == 0 ? -1f : 1f,
                    (i & 4) == 0 ? -1f : 1f));
                var point = matrix.MultiplyPoint3x4(corner);
                if (found)
                {
                    bounds.Encapsulate(point);
                }
                else
                {
                    bounds = new Bounds(point, Vector3.zero);
                    found = true;
                }
            }
        }
    }
}
