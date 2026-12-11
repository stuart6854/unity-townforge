namespace StuMillman.TownForge
{
    /// <summary>The built-in stage implementations.</summary>
    public static class TownForgeStages
    {
        /// <summary>Road network (grid source) and blocks, polygon lots, one building per lot from its district profile, and lot dressing.</summary>
        public static IGenerationStage[] CreateDefault()
        {
            return new IGenerationStage[]
            {
                new NetworkRoadStage(),
                new BlockLotStage(),
                new LotBuildingStage(),
                new LotDressingStage(),
            };
        }
    }
}
