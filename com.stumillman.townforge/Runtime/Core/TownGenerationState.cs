using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace StuMillman.TownForge
{
    /// <summary>
    /// The saved state of one town: inputs, per-stage settings, seeds and status, stage outputs
    /// and designer overrides. Regenerating from this asset always reproduces the same layout.
    /// Positions are in the builder's local space.
    /// </summary>
    [CreateAssetMenu(menuName = "TownForge/Town Generation State", fileName = "TownGenerationState")]
    public class TownGenerationState : ScriptableObject
    {
        /// <summary>
        /// Bump when the serialized layout changes, so old assets can be migrated.
        /// 2: (pre-release) separate Blocks stage between Roads and Lots.
        /// 3: blocks are part of the Roads stage again; stage order matches version 1.
        /// 4: districts and profiles replace the piece set and the state's lot and building settings.
        /// 5: dressing is stored per lot (DressingRecord) instead of as loose placements.
        /// 6: road network (v2): street edges store centrelines, blocks store frontages, new block ids.
        /// </summary>
        public const int CurrentDataVersion = 6;

        public int dataVersion = CurrentDataVersion;

        [Header("Area")]
        [Tooltip("Outline of the town on the XZ plane. Convex or concave.")]
        public AreaPolygon bounds = AreaPolygon.Rectangle(new float2(240f, 180f));
        [Tooltip("Areas inside the bounds where nothing is generated.")]
        public List<AreaPolygon> ignoreAreas = new();

        [Header("Roads")]
        public GridRoadSettings roadSettings = new();
        [Tooltip("Hand-drawn roads (v2). Generated roads come from the road settings.")]
        public RoadLayout roadLayout = new();
        [Tooltip("How roads look: materials and prefabs (crossings, lamps). Only affects the scene objects.")]
        public RoadKit roadKit;

        [Header("Districts")]
        [Tooltip("Style used for blocks outside every district.")]
        public DistrictProfile defaultProfile;
        [Tooltip("Painted areas with their own style. Each block uses the district under its centre.")]
        public List<District> districts = new();

        [Header("Stages (indexed by StageId)")]
        [SerializeField]
        private StageRecord[] stages = CreateStageRecords();

        [Header("Outputs")]
        public StreetGraph streets = new();
        [HideInInspector] public RoadGrid roadGrid = new();
        public List<Block> blocks = new();
        /// <summary>Designer changes to block kinds. Replayed by block ID after the block stage regenerates.</summary>
        public List<BlockOverride> blockOverrides = new();
        public List<Lot> lots = new();
        /// <summary>Designer edits to lots. Replayed by lot ID after the lot stage regenerates.</summary>
        public List<LotOverride> lotOverrides = new();
        public List<BuildingRecord> buildings = new();
        public List<DressingRecord> dressing = new();

        /// <summary>
        /// Set when a v5 state is migrated: block ids changed in v6, so the next block build
        /// matches <see cref="blockOverrides"/> by position alone and then clears this.
        /// </summary>
        [SerializeField, HideInInspector]
        private bool legacyBlockIds;

        internal bool LegacyBlockIds
        {
            get => legacyBlockIds;
            set => legacyBlockIds = value;
        }

        /// <summary>Height of the pavement and the dressed lots above the road.</summary>
        public float KerbHeight => roadKit != null ? roadKit.kerbHeight : RoadKit.DefaultKerbHeight;

        public StageRecord GetStage(StageId id)
        {
            EnsureStages();
            return stages[(int)id];
        }

        /// <summary>Profile for a district index (-1 = outside every district). Falls back to the default profile.</summary>
        public DistrictProfile GetProfile(int districtIndex)
        {
            if (districtIndex >= 0 && districtIndex < districts.Count && districts[districtIndex]?.profile != null)
            {
                return districts[districtIndex].profile;
            }

            return defaultProfile;
        }

        private void OnValidate()
        {
            EnsureStages();
        }

        private void EnsureStages()
        {
            Migrate();
            int count = StageIds.Count;
            if (stages == null || stages.Length != count)
            {
                var resized = CreateStageRecords();
                if (stages != null)
                {
                    for (int i = 0; i < Mathf.Min(stages.Length, count); i++)
                    {
                        if (stages[i] != null) resized[i] = stages[i];
                    }
                }
                stages = resized;
            }

            for (int i = 0; i < stages.Length; i++)
            {
                stages[i] ??= new StageRecord();
            }
        }

        private void Migrate()
        {
            if (dataVersion >= CurrentDataVersion)
            {
                return;
            }

            // Version 1 already has the current stage order. Version 2 had an extra Blocks
            // record at index 1 (Roads, Blocks, Lots, Buildings, Dressing): drop it.
            if (dataVersion == 2 && stages != null && stages.Length == 5)
            {
                stages = new[] { stages[0], stages[2], stages[3], stages[4] };
            }

            // Version 4: lot and building settings moved into district profiles, and placements
            // store prefabs. Old buildings can't be read, and old lots used other settings.
            if (dataVersion < 4)
            {
                buildings.Clear();
                if (stages != null)
                {
                    for (int i = (int)StageId.Lots; i < stages.Length; i++)
                    {
                        if (stages[i] != null && stages[i].status != StageStatus.Empty)
                        {
                            stages[i].status = StageStatus.Stale;
                        }
                    }
                }
            }

            // Version 5: the old loose dressing placements were never generated.
            if (dataVersion < 5)
            {
                dressing.Clear();
            }

            if (dataVersion < 6)
            {
                MigrateToRoadNetwork();
            }

            dataVersion = CurrentDataVersion;
        }

        /// <summary>
        /// Version 6: fills the v2 road fields from the v1 grid output, so the town draws and
        /// rebuilds unchanged. Block ids stay v1 ids until Roads is next generated.
        /// </summary>
        private void MigrateToRoadNetwork()
        {
            var positions = new Dictionary<int, float3>();
            foreach (var node in streets.nodes)
            {
                positions[node.id] = node.position;
            }

            foreach (var edge in streets.edges)
            {
                edge.pathId = -1;
                edge.pavementWidth = Mathf.Max(0f, roadSettings.pavementWidth);
                if (edge.points.Count == 0 && positions.TryGetValue(edge.fromNode, out var from) && positions.TryGetValue(edge.toNode, out var to))
                {
                    edge.points.Add(from);
                    edge.points.Add(to);
                }
            }

            foreach (var block in blocks)
            {
                block.frontages ??= new List<BlockFrontage>();
                if (block.frontages.Count > 0)
                {
                    continue;
                }

                for (int k = 0; k < block.roadEdges.Count; k++)
                {
                    if (block.roadEdges[k])
                    {
                        block.frontages.Add(new BlockFrontage { startIndex = k, count = 1 });
                    }
                }
            }

            legacyBlockIds = blocks.Count > 0 || blockOverrides.Count > 0;
        }

        private static StageRecord[] CreateStageRecords()
        {
            int count = StageIds.Count;
            var records = new StageRecord[count];
            for (int i = 0; i < count; i++) records[i] = new StageRecord();
            return records;
        }
    }
}
