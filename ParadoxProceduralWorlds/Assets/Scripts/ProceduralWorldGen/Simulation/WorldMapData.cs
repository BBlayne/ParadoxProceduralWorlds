using System;
using ProceduralWorldGen.DualMesh;

namespace ProceduralWorldGen.Simulation
{
    public enum CrustType : byte
    {
        Oceanic = 0,
        Continental = 1
    }

    public enum PlateSizeTier : byte
    {
        Major = 0,
        Minor = 1,
        Microplate = 2
    }

    public enum LandmassCategory : byte
    {
        Ocean = 0,
        Continent = 1,
        MajorIsland = 2,
        Island = 3,
        Islet = 4
    }

    public enum BiomeType : byte
    {
        Ocean = 0,
        Lake = 1,
        IceCap = 2,
        Tundra = 3,
        BorealForest = 4,
        ColdSteppe = 5,
        TemperateRainforest = 6,
        TemperateForest = 7,
        TemperateGrassland = 8,
        Mediterranean = 9,
        Desert = 10,
        Savanna = 11,
        TropicalDryForest = 12,
        TropicalRainforest = 13,
        AlpineMountain = 14
    }

    public enum WorldGenerationStage
    {
        DualMesh,
        TectonicPlates,
        ContinentsAndOrogeny,
        ClimateAndRainfall,
        GlaciationAndErosion,
        HydrologyAndBiomes
    }

    public enum PlateBoundaryType : byte
    {
        None = 0,
        /// <summary>Continental-continental collision (Himalayas / Alps): towering inland orogeny.</summary>
        ConvergentCollision = 1,
        /// <summary>Oceanic-continental subduction (Andes / Cascades): trench + volcanic cordillera.</summary>
        ConvergentSubduction = 2,
        /// <summary>Oceanic-oceanic subduction (Japan / Marianas): deep trench + volcanic island arc.</summary>
        ConvergentOceanicArc = 3,
        /// <summary>Oceanic divergent spreading center (Mid-Atlantic Ridge).</summary>
        DivergentRidge = 4,
        /// <summary>Continental divergent rift zone (East African Rift).</summary>
        DivergentRift = 5,
        /// <summary>Strike-slip / transform fault (San Andreas).</summary>
        Transform = 6
    }

    public struct TectonicPlate
    {
        public int Id;
        public PlateSizeTier SizeTier;
        /// <summary>Predominant crust character of the plate (individual cells can still be either oceanic or continental).</summary>
        public CrustType DominantCrust;
        public bool IsContinental => DominantCrust == CrustType.Continental;
        public int SeedCell;
        public int CellCount;
        public float ContinentalCellFraction;

        // Spherical Euler pole unit axis + angular speed (rad/unit-time) driving globe-consistent plate rotation
        public double EulerPoleX;
        public double EulerPoleY;
        public double EulerPoleZ;
        public double AngularVelocity;

        // Representative tangent velocity at the plate's seed cell
        public double DriftX;
        public double DriftY;
        public float Speed;
        public float BaseElevation;
    }

    public struct LandmassInfo
    {
        public int Id; // 1-based (0 is ocean)
        public LandmassCategory Category;
        public int CellCount;
        public float ShareOfTotalLand;
        public int SeedCell;
        public bool IsMajorContinent; // True for the Eurasia-class landmass
    }

    /// <summary>
    /// Stationary mantle plume hotspot and the trailing chain of volcanic islands / seamounts
    /// carved as the overriding plate moves over the plume.
    /// </summary>
    public struct HotspotTrack
    {
        public int Id;
        public int PlumeCell;
        public Point2D PlumePosition;
        public int PlateId;
        public bool IsOceanic;
        /// <summary>Ordered cell IDs along the volcanic chain starting from the active plume head (index 0).</summary>
        public int[] TrackCells;
        /// <summary>Ordered world positions along the volcanic chain (index 0 = youngest/active plume).</summary>
        public Point2D[] TrackPositions;
    }

    /// <summary>
    /// Flat, cache-friendly geographical data layers attached to a <see cref="DualMesh"/>.
    /// Every layer is a parallel primitive array indexed by cellId (0..NumCells-1),
    /// edgeId (0..NumEdges-1), or triangleId (0..NumTriangles-1), making simulation passes,
    /// rendering, serialization, and downstream Paradox / RPG exporters simple and fast.
    /// </summary>
    public sealed class WorldMapData
    {
        public const int OceanContinentId = 0;

        public DualMesh.DualMesh Mesh { get; }
        public WorldGenerationConfig Config { get; }

        // Per-plate and global metadata
        public TectonicPlate[] Plates { get; internal set; }
        public HotspotTrack[] Hotspots { get; internal set; }
        public LandmassInfo[] Landmasses { get; internal set; }
        public int NumContinents { get; internal set; }
        public int NumMajorIslands { get; internal set; }
        public int NumSmallIslands { get; internal set; }
        public int NumLakes { get; internal set; }
        public int NumWatersheds { get; internal set; }
        public int NumRiverEdges { get; internal set; }
        public float MaxRiverFlux { get; internal set; }
        /// <summary>Landmass / Continent ID of the major "Eurasia" landmass when using Eurasia/Megacontinent modes (0 if none).</summary>
        public int MajorContinentId { get; internal set; }

        // Per-cell layers (length = Mesh.NumCells)
        public int[] CellPlateId { get; }
        public CrustType[] CellCrustType { get; }
        public float[] CellPlateVelX { get; }
        public float[] CellPlateVelY { get; }
        /// <summary>Connected landmass ID after sea-level slicing (0 = Ocean, 1..Landmasses.Length sorted largest to smallest).</summary>
        public int[] CellContinentId { get; }
        public LandmassCategory[] CellLandmassCategory { get; }
        public bool[] CellIsLand { get; }
        public bool[] CellIsLake { get; }
        public int[] CellCoastDistance { get; }
        public float[] CellElevation { get; }
        public float[] CellErosionDelta { get; }
        public float[] CellAncientOrogeny { get; }
        public float[] CellHotspotIntensity { get; }
        public float[] CellLatitude { get; }
        public float[] CellTemperature { get; }
        public float[] CellWindX { get; }
        public float[] CellWindY { get; }
        public float[] CellRainfall { get; }
        public float[] CellMoisture { get; }
        public float[] CellPaleoIce { get; }
        public float[] CellModernIce { get; }
        public float[] CellRiverFlux { get; }
        public int[] CellFlowDownstream { get; }
        public int[] CellWatershedId { get; }
        public byte[] CellBiomeId { get; }

        // Per-edge layers (length = Mesh.NumEdges)
        public PlateBoundaryType[] EdgePlateBoundary { get; }
        public float[] EdgeBoundaryStress { get; }
        /// <summary>For subduction boundaries, the cell ID on the overriding plate (used to orient subduction barbs); -1 otherwise.</summary>
        public int[] EdgeOverridingCell { get; }
        public bool[] EdgeIsAncientSuture { get; }
        public bool[] EdgeIsCoastline { get; }
        public float[] EdgeRiverFlux { get; }

        // Per-triangle / Voronoi-vertex layers (length = Mesh.NumTriangles)
        public float[] TriangleElevation { get; }

        public int NumCells => Mesh.NumCells;
        public int NumEdges => Mesh.NumEdges;
        public int NumTriangles => Mesh.NumTriangles;
        public int NumPlates => Plates != null ? Plates.Length : 0;
        public int NumHotspots => Hotspots != null ? Hotspots.Length : 0;
        public int NumLandmasses => Landmasses != null ? Landmasses.Length : 0;

        public WorldMapData(DualMesh.DualMesh mesh, WorldGenerationConfig config)
        {
            Mesh = mesh ?? throw new ArgumentNullException(nameof(mesh));
            Config = config;

            int numCells = mesh.NumCells;
            int numEdges = mesh.NumEdges;
            int numTris = mesh.NumTriangles;

            Plates = Array.Empty<TectonicPlate>();
            Hotspots = Array.Empty<HotspotTrack>();
            Landmasses = Array.Empty<LandmassInfo>();

            CellPlateId = new int[numCells];
            CellCrustType = new CrustType[numCells];
            CellPlateVelX = new float[numCells];
            CellPlateVelY = new float[numCells];
            CellContinentId = new int[numCells];
            CellLandmassCategory = new LandmassCategory[numCells];
            CellIsLand = new bool[numCells];
            CellIsLake = new bool[numCells];
            CellCoastDistance = new int[numCells];
            CellElevation = new float[numCells];
            CellErosionDelta = new float[numCells];
            CellAncientOrogeny = new float[numCells];
            CellHotspotIntensity = new float[numCells];
            CellLatitude = new float[numCells];
            CellTemperature = new float[numCells];
            CellWindX = new float[numCells];
            CellWindY = new float[numCells];
            CellRainfall = new float[numCells];
            CellMoisture = new float[numCells];
            CellPaleoIce = new float[numCells];
            CellModernIce = new float[numCells];
            CellRiverFlux = new float[numCells];
            CellFlowDownstream = new int[numCells];
            CellWatershedId = new int[numCells];
            CellBiomeId = new byte[numCells];

            EdgePlateBoundary = new PlateBoundaryType[numEdges];
            EdgeBoundaryStress = new float[numEdges];
            EdgeOverridingCell = new int[numEdges];
            EdgeIsAncientSuture = new bool[numEdges];
            EdgeIsCoastline = new bool[numEdges];
            EdgeRiverFlux = new float[numEdges];

            TriangleElevation = new float[numTris];

            for (int i = 0; i < numCells; i++)
            {
                CellPlateId[i] = -1;
                CellContinentId[i] = OceanContinentId;
                CellCrustType[i] = CrustType.Oceanic;
                CellLandmassCategory[i] = LandmassCategory.Ocean;
                CellFlowDownstream[i] = -1;
            }
            for (int e = 0; e < numEdges; e++)
            {
                EdgeOverridingCell[e] = -1;
            }
        }

        public static bool IsConvergent(PlateBoundaryType type) =>
            type == PlateBoundaryType.ConvergentCollision ||
            type == PlateBoundaryType.ConvergentSubduction ||
            type == PlateBoundaryType.ConvergentOceanicArc;

        public static bool IsDivergent(PlateBoundaryType type) =>
            type == PlateBoundaryType.DivergentRidge ||
            type == PlateBoundaryType.DivergentRift;

        public float ComputeActualLandFraction()
        {
            if (NumCells == 0) return 0f;
            int land = 0;
            for (int i = 0; i < NumCells; i++)
            {
                if (CellIsLand[i]) land++;
            }
            return (float)land / NumCells;
        }
    }
}
