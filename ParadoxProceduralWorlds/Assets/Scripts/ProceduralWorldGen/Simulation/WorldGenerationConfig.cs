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
        /// <summary>When true (default for worlds), builds a true equal-area Fibonacci-sphere closed DualMesh (Euler V-E+F = 2) with zero polar pinching.</summary>
        public bool SphericalGlobe;
        /// <summary>When true, consolidates cells poleward of <see cref="PolarCordonLatitude"/> into impassable polar caps (retaining underlying cells for debug/polar-map export).</summary>
        public bool ConsolidatePolarCaps;
        /// <summary>Normalized |latitude| threshold (0..1 -> 0°..90°, default 0.85 ≈ 76.5°) where playable cells end and consolidated polar caps begin.</summary>
        public float PolarCordonLatitude;

        public SiteLayoutMode SiteLayout;
        public double SiteJitter;
        public int LloydRelaxationIterations;

        public int NumTectonicPlates;
        public float ContinentalPlateRatio;
        /// <summary>Controls how strongly plate sizes follow an Earth-like Major/Minor/Microplate power law (0 = uniform, 1 = strong Earth-like hierarchy).</summary>
        public float PlateSizeVariance;
        public int NumContinents;
        public float LandToWaterRatio;
        public ContinentDistributionMode ContinentDistribution;

        public float PlateBoundaryMountainStrength;
        /// <summary>Controls volcanic island arc &amp; microplate island uplift along subduction margins (0..1).</summary>
        public float IslandArcStrength;
        /// <summary>Controls domain-warped fBM coastline fragmentation, peninsulas, bays, and shelf islands (0..1).</summary>
        public float CoastlineRoughness;
        public float AncientOrogenyStrength;
        public int AncientOrogenyEpochs;
        public int NumHotspots;
        public float ElevationNoiseAmplitude;
        public float PlateCohesionBias;

        /// <summary>Global moisture / precipitation multiplier (0 = hyper-arid, 1 = lush wet world).</summary>
        public float RainfallIntensity;
        /// <summary>Strength of fluvial stream-power valley carving &amp; alluvial deposition (0..1).</summary>
        public float FluvialErosionStrength;
        /// <summary>Strength of Pleistocene glacial ice sheets, fjord carving, and glacial lakes (0..1).</summary>
        public float GlaciationIntensity;
        /// <summary>Density of sub-cell micro-island archipelagos, coastal skerries, and volcanic atolls (0..1).</summary>
        public float ArchipelagoDensity;
        /// <summary>Frequency of ancient extinction-class &amp; recent meteoric impact craters (0..1).</summary>
        public float ImpactCraterFrequency;
        /// <summary>When true, adds rare fantasy ores (Mithril, Adamantite, StarMetal) tied to deep mountains &amp; meteoric impacts.</summary>
        public bool IncludeFantasyResources;
        /// <summary>Target number of land provinces (baronies/counties) built via natural-border cell consolidation.</summary>
        public int TargetLandProvinces;
        /// <summary>Number of emergent Guns, Germs, &amp; Steel civilization realms seeded across fertile cradles.</summary>
        public int NumCivilizations;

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
                SphericalGlobe = true,
                ConsolidatePolarCaps = true,
                PolarCordonLatitude = 0.85f,
                SiteLayout = SiteLayoutMode.JitteredGrid,
                SiteJitter = 0.75,
                LloydRelaxationIterations = 1,
                NumTectonicPlates = 16,
                ContinentalPlateRatio = 0.48f,
                PlateSizeVariance = 0.85f,
                NumContinents = 7,
                LandToWaterRatio = 0.30f,
                ContinentDistribution = ContinentDistributionMode.Eurasia,
                PlateBoundaryMountainStrength = 0.72f,
                IslandArcStrength = 0.75f,
                CoastlineRoughness = 0.68f,
                AncientOrogenyStrength = 0.42f,
                AncientOrogenyEpochs = 2,
                NumHotspots = 8,
                ElevationNoiseAmplitude = 0.22f,
                PlateCohesionBias = 0.45f,
                RainfallIntensity = 0.68f,
                FluvialErosionStrength = 0.60f,
                GlaciationIntensity = 0.62f,
                ArchipelagoDensity = 0.72f,
                ImpactCraterFrequency = 0.55f,
                IncludeFantasyResources = false,
                TargetLandProvinces = 320,
                NumCivilizations = 0
            };

            switch (preset)
            {
                case WorldPreset.EarthLike:
                    cfg.NumTectonicPlates = 16;
                    cfg.ContinentalPlateRatio = 0.48f;
                    cfg.PlateSizeVariance = 0.85f;
                    cfg.NumContinents = 7;
                    cfg.LandToWaterRatio = 0.30f;
                    cfg.ContinentDistribution = ContinentDistributionMode.Eurasia;
                    cfg.PlateBoundaryMountainStrength = 0.72f;
                    cfg.IslandArcStrength = 0.75f;
                    cfg.CoastlineRoughness = 0.68f;
                    cfg.AncientOrogenyStrength = 0.42f;
                    cfg.AncientOrogenyEpochs = 2;
                    cfg.NumHotspots = 8;
                    break;

                case WorldPreset.Pangaea:
                    cfg.NumTectonicPlates = 12;
                    cfg.ContinentalPlateRatio = 0.50f;
                    cfg.PlateSizeVariance = 0.75f;
                    cfg.NumContinents = 3;
                    cfg.LandToWaterRatio = 0.36f;
                    cfg.ContinentDistribution = ContinentDistributionMode.Megacontinent;
                    cfg.PlateBoundaryMountainStrength = 0.80f;
                    cfg.IslandArcStrength = 0.65f;
                    cfg.CoastlineRoughness = 0.62f;
                    cfg.AncientOrogenyStrength = 0.50f;
                    cfg.AncientOrogenyEpochs = 2;
                    cfg.NumHotspots = 6;
                    break;

                case WorldPreset.TwinContinents:
                    cfg.NumTectonicPlates = 14;
                    cfg.ContinentalPlateRatio = 0.45f;
                    cfg.PlateSizeVariance = 0.80f;
                    cfg.NumContinents = 2;
                    cfg.LandToWaterRatio = 0.32f;
                    cfg.ContinentDistribution = ContinentDistributionMode.Balanced;
                    cfg.PlateBoundaryMountainStrength = 0.68f;
                    cfg.IslandArcStrength = 0.70f;
                    cfg.CoastlineRoughness = 0.65f;
                    cfg.AncientOrogenyStrength = 0.38f;
                    cfg.AncientOrogenyEpochs = 2;
                    cfg.NumHotspots = 6;
                    break;

                case WorldPreset.Archipelago:
                    cfg.NumTectonicPlates = 18;
                    cfg.ContinentalPlateRatio = 0.25f;
                    cfg.PlateSizeVariance = 0.90f;
                    cfg.NumContinents = 12;
                    cfg.LandToWaterRatio = 0.22f;
                    cfg.ContinentDistribution = ContinentDistributionMode.Archipelago;
                    cfg.PlateBoundaryMountainStrength = 0.62f;
                    cfg.IslandArcStrength = 0.95f;
                    cfg.CoastlineRoughness = 0.85f;
                    cfg.AncientOrogenyStrength = 0.25f;
                    cfg.AncientOrogenyEpochs = 1;
                    cfg.NumHotspots = 12;
                    cfg.ArchipelagoDensity = 0.95f;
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
