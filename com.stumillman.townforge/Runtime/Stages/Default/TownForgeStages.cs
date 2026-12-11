namespace StuMillman.TownForge
{
    /// <summary>The built-in stage implementations.</summary>
    public static class TownForgeStages
    {
        /// <summary>v1 pipeline: grid roads and blocks, polygon lots, one building per lot from its district profile, and lot dressing.</summary>
        public static IGenerationStage[] CreateDefault()
        {
            return new IGenerationStage[]
            {
                new GridRoadStage(new GridBlockBuilder()),
                new BlockLotStage(),
                new LotBuildingStage(),
                new LotDressingStage(),
            };
        }
    }
}
