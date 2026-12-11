using System.Collections.Generic;
using Clipper2Lib;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Collects triangles for generated meshes: flat tops of polygon shapes (triangulated by
    /// Clipper2, facing up) and vertical side faces, with world-space UVs and one submesh per slot.
    /// </summary>
    internal sealed class MeshData
    {
        private readonly List<Vector3> _vertices = new();
        private readonly List<Vector2> _uvs = new();
        private readonly List<int>[] _triangles;

        public MeshData(int submeshes)
        {
            _triangles = new List<int>[submeshes];
            for (int i = 0; i < submeshes; i++)
            {
                _triangles[i] = new List<int>();
            }
        }

        public void AddTop(PolygonShape shape, float height, float uvPerMetre, int submesh)
        {
            AddTop(ClipperUtil.ToPaths(shape), height, uvPerMetre, submesh);
        }

        /// <summary>Flat top of non-overlapping paths (outer rings and holes) at <paramref name="height"/>.</summary>
        public void AddTop(PathsD paths, float height, float uvPerMetre, int submesh)
        {
            if (paths.Count == 0)
            {
                return;
            }

            if (Clipper.Triangulate(paths, ClipperUtil.Precision, out var triangles) != TriangulateResult.success)
            {
                Debug.LogWarning("TownForge: a polygon could not be triangulated and was skipped.");
                return;
            }

            var list = _triangles[submesh];
            foreach (var triangle in triangles)
            {
                if (triangle.Count != 3)
                {
                    continue;
                }

                var a = new float2((float)triangle[0].x, (float)triangle[0].y);
                var b = new float2((float)triangle[1].x, (float)triangle[1].y);
                var c = new float2((float)triangle[2].x, (float)triangle[2].y);
                // Clockwise seen from above faces up in Unity.
                if (Polygon2D.Cross(b - a, c - a) > 0f)
                {
                    (b, c) = (c, b);
                }

                list.Add(AddVertex(a, height, a * uvPerMetre));
                list.Add(AddVertex(b, height, b * uvPerMetre));
                list.Add(AddVertex(c, height, c * uvPerMetre));
            }
        }

        public void AddSides(PolygonShape shape, float height, float uvPerMetre, int submesh)
        {
            AddRing(shape.outer, true, height, uvPerMetre, submesh);
            foreach (var hole in shape.holes)
            {
                AddRing(hole, false, height, uvPerMetre, submesh);
            }
        }

        /// <summary>Vertical faces along a ring, facing out of the solid (to the right of a counter-clockwise outer ring).</summary>
        private void AddRing(List<float2> ring, bool outer, float height, float uvPerMetre, int submesh)
        {
            if (ring.Count < 3)
            {
                return;
            }

            bool counterClockwise = Polygon2D.SignedArea(ring) > 0f;
            bool reverse = outer != counterClockwise; // outer rings CCW, holes CW
            var list = _triangles[submesh];
            float run = 0f;
            for (int i = 0; i < ring.Count; i++)
            {
                float2 p = ring[reverse ? ring.Count - 1 - i : i];
                float2 q = ring[reverse ? (2 * ring.Count - 2 - i) % ring.Count : (i + 1) % ring.Count];
                float length = math.distance(p, q);
                if (length < 1e-4f)
                {
                    continue;
                }

                float u0 = run * uvPerMetre;
                float u1 = (run + length) * uvPerMetre;
                float v1 = height * uvPerMetre;
                run += length;

                int p0 = AddVertex(p, 0f, new float2(u0, 0f));
                int p1 = AddVertex(p, height, new float2(u0, v1));
                int q1 = AddVertex(q, height, new float2(u1, v1));
                int q0 = AddVertex(q, 0f, new float2(u1, 0f));
                list.Add(p0); list.Add(p1); list.Add(q1);
                list.Add(p0); list.Add(q1); list.Add(q0);
            }
        }

        public Mesh ToMesh(string name)
        {
            var mesh = new Mesh { name = name };
            if (_vertices.Count > 65535)
            {
                mesh.indexFormat = IndexFormat.UInt32;
            }

            mesh.SetVertices(_vertices);
            mesh.SetUVs(0, _uvs);
            mesh.subMeshCount = _triangles.Length;
            for (int i = 0; i < _triangles.Length; i++)
            {
                mesh.SetTriangles(_triangles[i], i);
            }

            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private int AddVertex(float2 xz, float y, float2 uv)
        {
            _vertices.Add(new Vector3(xz.x, y, xz.y));
            _uvs.Add(uv);
            return _vertices.Count - 1;
        }
    }
}
