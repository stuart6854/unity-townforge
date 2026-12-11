using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// v1 road stage: a (rotatable, jittered) grid of straight roads clipped to the town area,
    /// followed by the blocks between them (built by an <see cref="IBlockBuilder"/>).
    /// Also records the grid in <see cref="TownGenerationState.roadGrid"/> for the block builder.
    /// Block kind edits belong to this stage: they're kept while they still match a block.
    /// </summary>
    public sealed class GridRoadStage : IGenerationStage
    {
        private const float Epsilon = 0.01f;

        private readonly IBlockBuilder _blockBuilder;

        public GridRoadStage(IBlockBuilder blockBuilder = null)
        {
            _blockBuilder = blockBuilder ?? new GridBlockBuilder();
        }

        public StageId Id => StageId.Roads;

        public void Generate(GenerationContext context)
        {
            GenerateRoads(context);
            _blockBuilder.Build(context);
        }

        public void Clear(TownGenerationState state)
        {
            ClearOutputs(state);
            state.blockOverrides.Clear();
        }

        public bool HasDesignerEdits(TownGenerationState state)
        {
            return state.blockOverrides.Count > 0;
        }

        private static void ClearOutputs(TownGenerationState state)
        {
            state.streets.Clear();
            state.roadGrid.Clear();
            state.blocks.Clear();
        }

        private static void GenerateRoads(GenerationContext context)
        {
            var state = context.State;
            var settings = state.roadSettings;
            var grid = state.roadGrid;
            ClearOutputs(state);

            var area = TownArea.FromState(state);
            if (!area.IsValid)
            {
                Debug.LogWarning("TownForge: the town bounds need at least 3 points.");
                return;
            }

            grid.yawDegrees = settings.yawDegrees;
            float2 axisU = grid.AxisU;
            float2 axisV = grid.AxisV;
            area.GetProjectedBounds(axisU, axisV, out float2 min, out float2 max);
            grid.min = min;
            grid.max = max;

            var rng = context.CreateRng();
            BuildLines(ref rng, min.x, max.x, settings.blockSize.x, settings.spacingJitter, grid.uLines);
            BuildLines(ref rng, min.y, max.y, settings.blockSize.y, settings.spacingJitter, grid.vLines);

            float roadWidth = math.max(0.1f, settings.roadWidth);
            grid.roadWidth = roadWidth;
            var builder = new GraphBuilder(state.streets, context.Heights, roadWidth);
            var intervals = new List<float2>();
            // Pieces shorter than a road is wide (slivers at concave corners) are skipped.
            float minRoadLength = roadWidth;

            // Roads running along v, one per u line.
            for (int i = 0; i < grid.uLines.Count; i++)
            {
                float u = grid.uLines[i];
                int uIndex = i;
                area.ClipLine(grid.ToPlane(u, 0f), axisV, min.y - 1f, max.y + 1f, intervals);
                foreach (var interval in intervals)
                {
                    if (interval.y - interval.x < minRoadLength)
                    {
                        continue;
                    }

                    builder.AddLine(interval, grid.vLines, t => grid.ToPlane(u, t), j => LatticeKey(uIndex, j));
                }
            }

            // Roads running along u, one per v line.
            for (int j = 0; j < grid.vLines.Count; j++)
            {
                float v = grid.vLines[j];
                int vIndex = j;
                area.ClipLine(grid.ToPlane(0f, v), axisU, min.x - 1f, max.x + 1f, intervals);
                foreach (var interval in intervals)
                {
                    if (interval.y - interval.x < minRoadLength)
                    {
                        continue;
                    }

                    builder.AddLine(interval, grid.uLines, t => grid.ToPlane(t, v), i => LatticeKey(i, vIndex));
                }
            }

            builder.AssignNodeKinds();
        }

        private static void BuildLines(ref Unity.Mathematics.Random rng, float min, float max, float spacing, float jitter, List<float> lines)
        {
            spacing = math.max(spacing, 1f);
            jitter = math.clamp(jitter, 0f, 0.45f);
            float position = min + spacing * rng.NextFloat(0.25f, 0.75f);
            while (position < max)
            {
                lines.Add(position);
                position += spacing * (1f + rng.NextFloat(-jitter, jitter));
            }
        }

        private static long LatticeKey(int uIndex, int vIndex)
        {
            return ((long)uIndex << 32) | (uint)vIndex;
        }

        private sealed class GraphBuilder
        {
            private readonly StreetGraph _graph;
            private readonly IHeightProvider _heights;
            private readonly float _width;
            private readonly Dictionary<long, int> _latticeNodes = new();
            private readonly Dictionary<int, float3> _positions = new();
            private readonly HashSet<int> _boundaryNodes = new();

            public GraphBuilder(StreetGraph graph, IHeightProvider heights, float width)
            {
                _graph = graph;
                _heights = heights;
                _width = width;
            }

            /// <summary>Adds one clipped road: boundary node, a node at every grid crossing inside it, boundary node.</summary>
            public void AddLine(float2 interval, List<float> crossings, Func<float, float2> pointAt, Func<int, long> keyFor)
            {
                int previous = AddNode(pointAt(interval.x));
                _boundaryNodes.Add(previous);

                for (int k = 0; k < crossings.Count; k++)
                {
                    float t = crossings[k];
                    if (t <= interval.x + Epsilon || t >= interval.y - Epsilon)
                    {
                        continue;
                    }

                    long key = keyFor(k);
                    if (!_latticeNodes.TryGetValue(key, out int node))
                    {
                        node = AddNode(pointAt(t));
                        _latticeNodes.Add(key, node);
                    }

                    AddEdge(previous, node);
                    previous = node;
                }

                int end = AddNode(pointAt(interval.y));
                _boundaryNodes.Add(end);
                AddEdge(previous, end);
            }

            public void AssignNodeKinds()
            {
                var degrees = new Dictionary<int, int>();
                foreach (var edge in _graph.edges)
                {
                    degrees.TryGetValue(edge.fromNode, out int from);
                    degrees[edge.fromNode] = from + 1;
                    degrees.TryGetValue(edge.toNode, out int to);
                    degrees[edge.toNode] = to + 1;
                }

                foreach (var node in _graph.nodes)
                {
                    degrees.TryGetValue(node.id, out int degree);
                    if (_boundaryNodes.Contains(node.id))
                    {
                        node.kind = NodeKind.BoundaryExit;
                    }
                    else
                    {
                        node.kind = degree <= 1 ? NodeKind.DeadEnd : NodeKind.Junction;
                    }
                }
            }

            private int AddNode(float2 point)
            {
                int id = _graph.AllocateId();
                var position = new float3(point.x, 0f, point.y);
                position.y = _heights.SampleHeight(position);
                _graph.nodes.Add(new StreetNode { id = id, position = position, kind = NodeKind.Junction });
                _positions.Add(id, position);
                return id;
            }

            private void AddEdge(int from, int to)
            {
                if (math.distance(_positions[from], _positions[to]) < Epsilon)
                {
                    return;
                }

                _graph.edges.Add(new StreetEdge
                {
                    id = _graph.AllocateId(),
                    fromNode = from,
                    toNode = to,
                    roadClass = RoadClass.Main,
                    width = _width,
                });
            }
        }
    }
}
