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
        public float AncientOrogenyStrength;
        public int AncientOrogenyEpochs;
        public int NumHotspots;
        public float ElevationNoiseAmplitude;
        public float PlateCohesionBias;

        public static WorldGenerationConfig FromPreset(
            WorldPreset preset,
            int seed = 42,
            int targetCells = 50000,
            double width = 2048.0,
            double height = 1024.0)
        {
            var cfg = new WorldGenerationConfig
            {
                Seed = seed,
                Preset = preset,
                WorldWidth = width,
                WorldHeight = height,
                TargetNumCells = Math.Max(100, targetCells),
                CylindricalWrapX = true,
                SiteLayout = SiteLayoutMode.JitteredGrid,
                SiteJitter = 0.75,
                LloydRelaxationIterations = 1,
                NumTectonicPlates = 16,
                ContinentalPlateRatio = 0.45f,
                NumContinents = 7,
                LandToWaterRatio = 0.30f,
                ContinentDistribution = ContinentDistributionMode.Eurasia,
                PlateBoundaryMountainStrength = 0.72f,
                AncientOrogenyStrength = 0.42f,
                AncientOrogenyEpochs = 2,
                NumHotspots = 8,
                ElevationNoiseAmplitude = 0.16f,
                PlateCohesionBias = 0.45f
            };

            switch (preset)
            {
                case WorldPreset.EarthLike:
                    cfg.NumTectonicPlates = 16;
                    cfg.ContinentalPlateRatio = 0.45f;
                    cfg.NumContinents = 7;
                    cfg.LandToWaterRatio = 0.30f;
                    cfg.ContinentDistribution = ContinentDistributionMode.Eurasia;
                    cfg.PlateBoundaryMountainStrength = 0.72f;
                    cfg.AncientOrogenyStrength = 0.42f;
                    cfg.AncientOrogenyEpochs = 2;
                    cfg.NumHotspots = 8;
                    break;

                case WorldPreset.Pangaea:
                    cfg.NumTectonicPlates = 12;
                    cfg.ContinentalPlateRatio = 0.50f;
                    cfg.NumContinents = 3;
                    cfg.LandToWaterRatio = 0.38f;
                    cfg.ContinentDistribution = ContinentDistributionMode.Megacontinent;
                    cfg.PlateBoundaryMountainStrength = 0.80f;
                    cfg.AncientOrogenyStrength = 0.50f;
                    cfg.AncientOrogenyEpochs = 2;
                    cfg.NumHotspots = 6;
                    break;

                case WorldPreset.TwinContinents:
                    cfg.NumTectonicPlates = 14;
                    cfg.ContinentalPlateRatio = 0.45f;
                    cfg.NumContinents = 2;
                    cfg.LandToWaterRatio = 0.32f;
                    cfg.ContinentDistribution = ContinentDistributionMode.Balanced;
                    cfg.PlateBoundaryMountainStrength = 0.65f;
                    cfg.AncientOrogenyStrength = 0.38f;
                    cfg.AncientOrogenyEpochs = 2;
                    cfg.NumHotspots = 6;
                    break;

                case WorldPreset.Archipelago:
                    cfg.NumTectonicPlates = 18;
                    cfg.ContinentalPlateRatio = 0.25f;
                    cfg.NumContinents = 12;
                    cfg.LandToWaterRatio = 0.22f;
                    cfg.ContinentDistribution = ContinentDistributionMode.Archipelago;
                    cfg.PlateBoundaryMountainStrength = 0.60f;
                    cfg.AncientOrogenyStrength = 0.25f;
                    cfg.AncientOrogenyEpochs = 1;
                    cfg.NumHotspots = 12;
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
