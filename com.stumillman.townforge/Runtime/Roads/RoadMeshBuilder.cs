using System.Collections.Generic;
using Clipper2Lib;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// Builds the road and pavement meshes from the state. The road surface is the town area
    /// minus every block; the pavement is each block's pavement strip, raised to kerb height with
    /// side faces. UVs are world-space (XZ on top, along-edge and height on the sides).
    /// </summary>
    public static class RoadMeshBuilder
    {
        /// <summary>Road surface at y = 0: everything inside the town area that isn't a block.</summary>
        public static Mesh BuildRoadSurface(TownGenerationState state, float uvPerMetre)
        {
            var blocks = new PathsD();
            foreach (var block in state.blocks)
            {
                if (block.outline.Count >= 3)
                {
                    blocks.Add(ClipperUtil.ToPath(block.outline));
                }
            }

            var shapes = ClipperUtil.DifferenceShapes(ClipperUtil.AreaPaths(state), ClipperUtil.Union(blocks));
            var data = new MeshData(1);
            foreach (var shape in shapes)
            {
                data.AddTop(shape, 0f, uvPerMetre, 0);
            }

            return data.ToMesh("TownForge Roads");
        }

        /// <summary>Pavement slabs: submesh 0 is the top, submesh 1 the side faces (kerbs).</summary>
        public static Mesh BuildPavement(TownGenerationState state, float height, float uvPerMetre)
        {
            var data = new MeshData(2);
            foreach (var block in state.blocks)
            {
                if (block.pavementWidth <= 0f || block.outline.Count < 3)
                {
                    continue;
                }

                foreach (var shape in BlockGeometry.Pavement(block))
                {
                    data.AddTop(shape, height, uvPerMetre, 0);
                    if (height > 0f)
                    {
                        data.AddSides(shape, height, uvPerMetre, 1);
                    }
                }
            }

            return data.ToMesh("TownForge Pavements");
        }
    }
}
