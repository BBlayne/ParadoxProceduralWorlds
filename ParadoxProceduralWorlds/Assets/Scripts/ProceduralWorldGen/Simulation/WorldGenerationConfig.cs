using System;
using ProceduralWorldGen.DualMesh;

namespace ProceduralWorldGen.Simulation
{
    public enum WorldPreset
    {
        EarthLike,
        Pangaea,
        TwinContinents,
        Archipelago,
        Custom
    }

    public enum ContinentDistributionMode
    {
        Eurasia,
        Balanced,
        Megacontinent,
        Archipelago
    }

    public enum SiteLayoutMode
    {
        JitteredGrid,
        PoissonDisc,
        UniformRandom
    }

    /// <summary>
    /// Top-down Civilization-style world presets and simulation dials driving emergent
    /// dual-mesh world generation (suitable for Paradox grand strategy maps, D&amp;D realms, and RPG worlds).
    /// </summary>
    [Serializable]
    public struct WorldGenerationConfig
    {
        public int Seed;
        public WorldPreset Preset;
        public double WorldWidth;
        public double WorldHeight;
        public int TargetNumCells;
        public bool CylindricalWrapX;

        public SiteLayoutMode SiteLayout;
        public double SiteJitter;
        public int LloydRelaxationIterations;

        public int NumTectonicPlates;
        public float ContinentalPlateRatio;
        public int NumContinents;
        public float LandToWaterRatio;
        public ContinentDistributionMode ContinentDistribution;

        public float PlateBoundaryMountainStrength;
        public float ElevationNoiseAmplitude;
        public float PlateCohesionBias;

        public static WorldGenerationConfig FromPreset(
            WorldPreset preset,
            int seed = 42,
            int targetCells = 4000,
            double width = 2048.0,
            double height = 1024.0)
        {
            var cfg = new WorldGenerationConfig
            {
                Seed = seed,
                Preset = preset,
                WorldWidth = width,
                WorldHeight = height,
                TargetNumCells = Math.Max(50, targetCells),
                CylindricalWrapX = true,
                SiteLayout = SiteLayoutMode.JitteredGrid,
                SiteJitter = 0.75,
                LloydRelaxationIterations = 1,
                NumTectonicPlates = 14,
                ContinentalPlateRatio = 0.45f,
                NumContinents = 5,
                LandToWaterRatio = 0.30f,
                ContinentDistribution = ContinentDistributionMode.Eurasia,
                PlateBoundaryMountainStrength = 0.65f,
                ElevationNoiseAmplitude = 0.18f,
                PlateCohesionBias = 0.45f
            };

            switch (preset)
            {
                case WorldPreset.EarthLike:
                    cfg.NumTectonicPlates = 14;
                    cfg.ContinentalPlateRatio = 0.45f;
                    cfg.NumContinents = 5;
                    cfg.LandToWaterRatio = 0.30f;
                    cfg.ContinentDistribution = ContinentDistributionMode.Eurasia;
                    cfg.PlateBoundaryMountainStrength = 0.65f;
                    break;

                case WorldPreset.Pangaea:
                    cfg.NumTectonicPlates = 10;
                    cfg.ContinentalPlateRatio = 0.50f;
                    cfg.NumContinents = 3;
                    cfg.LandToWaterRatio = 0.38f;
                    cfg.ContinentDistribution = ContinentDistributionMode.Megacontinent;
                    cfg.PlateBoundaryMountainStrength = 0.75f;
                    break;

                case WorldPreset.TwinContinents:
                    cfg.NumTectonicPlates = 12;
                    cfg.ContinentalPlateRatio = 0.45f;
                    cfg.NumContinents = 2;
                    cfg.LandToWaterRatio = 0.32f;
                    cfg.ContinentDistribution = ContinentDistributionMode.Balanced;
                    cfg.PlateBoundaryMountainStrength = 0.60f;
                    break;

                case WorldPreset.Archipelago:
                    cfg.NumTectonicPlates = 18;
                    cfg.ContinentalPlateRatio = 0.25f;
                    cfg.NumContinents = 12;
                    cfg.LandToWaterRatio = 0.22f;
                    cfg.ContinentDistribution = ContinentDistributionMode.Archipelago;
                    cfg.PlateBoundaryMountainStrength = 0.55f;
                    cfg.PlateCohesionBias = 0.25f;
                    break;
            }

            return cfg;
        }

        public DualMeshBuildOptions ToDualMeshBuildOptions()
        {
            return new DualMeshBuildOptions
            {
                WorldWidth = WorldWidth,
                WorldHeight = WorldHeight,
                CylindricalWrapX = CylindricalWrapX,
                LloydRelaxationIterations = LloydRelaxationIterations,
                VertexMode = DualVertexMode.BarycentricCentroid
            };
        }
    }
}
