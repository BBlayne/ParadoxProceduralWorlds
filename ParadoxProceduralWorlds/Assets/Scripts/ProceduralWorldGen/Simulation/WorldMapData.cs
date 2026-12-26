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
        AlpineMountain = 14,
        Wetland = 15
    }

    public enum WorldGenerationStage
    {
        DualMesh,
        TectonicPlates,
        ContinentsAndOrogeny,
        ClimateAndRainfall,
        GlaciationAndErosion,
        HydrologyAndBiomes,
        GeologyAndResources,
        ProvincesAndRealms
    }

    public enum CraterAgeTier : byte
    {
        AncientGiant = 0,
        RecentMajor = 1,
        Minor = 2
    }

    public enum VolcanoType : byte
    {
        SubductionStratovolcano = 0,
        HotspotShield = 1,
        RiftVolcano = 2,
        AncientKimberlitePipe = 3
    }

    public enum ResourceCategory : byte
    {
        None = 0,
        IndustrialMetal = 1,
        PreciousMetal = 2,
        EnergyAndMineral = 3,
        FantasyOre = 4,
        DomesticableFauna = 5
    }

    public enum ResourceType : byte
    {
        None = 0,
        // Industrial & Strategic Metals
        Iron = 1,
        Copper = 2,
        Tin = 3,
        Aluminium = 4,
        Chromium = 5,
        Uranium = 6,
        // Precious Metals & Gems
        Silver = 7,
        Gold = 8,
        Platinum = 9,
        Gems = 10,
        // Fuels & Industrial Minerals
        Coal = 11,
        Oil = 12,
        Salt = 13,
        Saltpeter = 14,
        Peat = 15,
        // Optional Fantasy Ores
        Mithril = 16,
        Adamantite = 17,
        StarMetal = 18,
        // Domesticable Fauna ("Guns, Germs, and Steel" regional origins)
        Horses = 19,
        Cattle = 20,
        Sheep = 21,
        Camels = 22,
        Elephants = 23,
        Llamas = 24
    }

    public struct ImpactCrater
    {
        public int Id;
        public int CenterCell;
        public Point2D Position;
        public float RadiusWorld;
        public CraterAgeTier AgeTier;
        public bool IsOceanic;
        public float MineralEnrichment;
    }

    public struct VolcanoSite
    {
        public int Id;
        public int CellId;
        public Point2D Position;
        public VolcanoType Type;
        public float Activity;
    }

    public struct ResourceDeposit
    {
        public int Id;
        public int CellId;
        public Point2D Position;
        public ResourceType Type;
        public ResourceCategory Category;
        public byte Richness; // 1 = Standard, 2 = Rich, 3 = World-Class
        public string Origin;
    }

    public struct MicroIsland
    {
        public int CellId;
        public Point2D Center;
        public float RadiusX;
        public float RadiusY;
        public float AngleRad;
        public float Elevation;
        public byte Archetype; // 0 = Continental Shelf Islet, 1 = Volcanic Arc / Atoll, 2 = Fjord Skerry, 3 = Hotspot Islet
    }

    public struct ProvinceInfo
    {
        public int Id; // 1-based (0 = unassigned)
        public string Name;
        public bool IsSeaZone;
        public bool IsLake;
        public bool IsImpassable;
        public bool IsPolarCap;
        public int LandmassId;
        public int StateId;
        public int RegionId;
        public int RealmId; // 0 = Uncolonized / Frontier / Sea
        public int CapitalCell;
        public Point2D CapitalPos;
        public int CellCount;
        public float AvgFertility;
        public float AvgElevation;
        public float Development; // 1..100
        public float CradleScore;
        public BiomeType DominantBiome;
        public ResourceType TradeGood;
        public bool HasRiver;
        public bool HasCoast;
        public int[] NeighborProvinceIds;
    }

    public struct StateInfo
    {
        public int Id; // 1-based
        public string Name;
        public int RegionId;
        public int CapitalProvinceId;
        public Point2D CapitalPos;
        public int ProvinceCount;
        public int CellCount;
        public float TotalDevelopment;
    }

    public struct RegionInfo
    {
        public int Id; // 1-based
        public string Name;
        public int LandmassId;
        public int CapitalStateId;
        public Point2D CapitalPos;
        public int StateCount;
        public int ProvinceCount;
        public int CellCount;
    }

    public struct RealmInfo
    {
        public int Id; // 1-based
        public string Name;
        public int CapitalProvinceId;
        public int CapitalCell;
        public Point2D CapitalPos;
        public int ProvinceCount;
        public int CellCount;
        public float TotalDevelopment;
        public float GgsPowerScore;
        public string CradleSummary; // e.g. "Alluvial Breadbasket + Horses + Iron"
    }

    /// <summary>
    /// Paradox-style strategic maritime strait crossing connecting two shores across a narrow sea channel
    /// (e.g. Gibraltar, Bosphorus, English Channel, Malacca, Hormuz, Messina).
    /// </summary>
    public struct MaritimeStrait
    {
        public int Id;
        public string Name;
        public int CellA;
        public int CellB;
        public Point2D PosA;
        public Point2D PosB;
        public int ProvinceA;
        public int ProvinceB;
        public int LandmassA;
        public int LandmassB;
        public byte WaterCellsWide;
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
        public ImpactCrater[] ImpactCraters { get; internal set; }
        public VolcanoSite[] Volcanoes { get; internal set; }
        public ResourceDeposit[] ResourceDeposits { get; internal set; }
        public MicroIsland[] MicroIslands { get; internal set; }
        public ProvinceInfo[] Provinces { get; internal set; }
        public StateInfo[] States { get; internal set; }
        public RegionInfo[] Regions { get; internal set; }
        public RealmInfo[] Realms { get; internal set; }
        public MaritimeStrait[] Straits { get; internal set; }
        public int NumContinents { get; internal set; }
        public int NumMajorIslands { get; internal set; }
        public int NumSmallIslands { get; internal set; }
        public int NumLakes { get; internal set; }
        public int NumWatersheds { get; internal set; }
        public int NumRiverEdges { get; internal set; }
        public int NumMajorRiverEdges { get; internal set; }
        public int NumMinorRiverEdges { get; internal set; }
        public int NumDeltaMouths { get; internal set; }
        public int NumWetlandCells { get; internal set; }
        public int NumLandProvinces { get; internal set; }
        public int NumSeaZones { get; internal set; }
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
        public float[] CellVolcanism { get; }
        public float[] CellImpactIntensity { get; }
        public float[] CellSoilFertility { get; }
        public float[] CellArchipelagoDensity { get; }
        public ResourceType[] CellPrimaryResource { get; }
        public int[] CellDepositIndex { get; }
        /// <summary>1-based Province / Sea-Zone ID from natural-border cell consolidation.</summary>
        public int[] CellProvinceId { get; }
        /// <summary>1-based State / Duchy ID (0 for sea zones / impassable ice).</summary>
        public int[] CellStateId { get; }
        /// <summary>1-based Region / Super-Region ID (0 for sea zones).</summary>
        public int[] CellRegionId { get; }
        /// <summary>1-based Sovereign Realm / Civilization ID (0 for uncolonized frontier or ocean).</summary>
        public int[] CellRealmId { get; }
        /// <summary>True for extreme Arctic/Antarctic cells consolidated into impassable polar caps (underlying data preserved for debug/regional polar maps).</summary>
        public bool[] CellIsPolarCordoned { get; }
        public int PolarCordonedCellCount { get; set; }
        public float[] CellLatitude { get; }
        public float[] CellTemperature { get; }
        public float[] CellWindX { get; }
        public float[] CellWindY { get; }
        /// <summary>Ocean gyre current velocity unit vector over ocean cells.</summary>
        public float[] CellCurrentX { get; }
        public float[] CellCurrentY { get; }
        /// <summary>Sea-surface &amp; coastal thermal anomaly from warm Gulf-Stream vs cold Humboldt currents (-1..+1).</summary>
        public float[] CellSeaTempAnomaly { get; }
        public float[] CellRainfall { get; }
        public float[] CellMoisture { get; }
        public float[] CellPaleoIce { get; }
        public float[] CellModernIce { get; }
        public float[] CellRiverFlux { get; }
        public int[] CellFlowDownstream { get; }
        public int[] CellWatershedId { get; }
        public byte[] CellBiomeId { get; }
        /// <summary>Emergent marsh / swamp / river-delta wetland saturation (0..1) on flat wet floodplains &amp; deltas.</summary>
        public float[] CellWetlandIntensity { get; }

        // Per-edge layers (length = Mesh.NumEdges)
        public PlateBoundaryType[] EdgePlateBoundary { get; }
        public float[] EdgeBoundaryStress { get; }
        /// <summary>For subduction boundaries, the cell ID on the overriding plate (used to orient subduction barbs); -1 otherwise.</summary>
        public int[] EdgeOverridingCell { get; }
        public bool[] EdgeIsAncientSuture { get; }
        public bool[] EdgeIsCoastline { get; }
        public float[] EdgeRiverFlux { get; }
        /// <summary>Strahler stream order per edge: 0=none, 1=headwater creek, 2=minor tributary, 3=regional river, 4-5+=major/continental river.</summary>
        public byte[] EdgeRiverOrder { get; }

        // Per-triangle / Voronoi-vertex layers (length = Mesh.NumTriangles)
        public float[] TriangleElevation { get; }

        public int NumCells => Mesh.NumCells;
        public int NumEdges => Mesh.NumEdges;
        public int NumTriangles => Mesh.NumTriangles;
        public int NumPlates => Plates != null ? Plates.Length : 0;
        public int NumHotspots => Hotspots != null ? Hotspots.Length : 0;
        public int NumLandmasses => Landmasses != null ? Landmasses.Length : 0;
        public int NumImpactCraters => ImpactCraters != null ? ImpactCraters.Length : 0;
        public int NumVolcanoes => Volcanoes != null ? Volcanoes.Length : 0;
        public int NumResourceDeposits => ResourceDeposits != null ? ResourceDeposits.Length : 0;
        public int NumMicroIslands => MicroIslands != null ? MicroIslands.Length : 0;
        public int NumProvinces => Provinces != null ? Provinces.Length : 0;
        public int NumStates => States != null ? States.Length : 0;
        public int NumRegions => Regions != null ? Regions.Length : 0;
        public int NumRealms => Realms != null ? Realms.Length : 0;
        public int NumStraits => Straits != null ? Straits.Length : 0;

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
            ImpactCraters = Array.Empty<ImpactCrater>();
            Volcanoes = Array.Empty<VolcanoSite>();
            ResourceDeposits = Array.Empty<ResourceDeposit>();
            MicroIslands = Array.Empty<MicroIsland>();
            Provinces = Array.Empty<ProvinceInfo>();
            States = Array.Empty<StateInfo>();
            Regions = Array.Empty<RegionInfo>();
            Realms = Array.Empty<RealmInfo>();
            Straits = Array.Empty<MaritimeStrait>();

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
            CellVolcanism = new float[numCells];
            CellImpactIntensity = new float[numCells];
            CellSoilFertility = new float[numCells];
            CellArchipelagoDensity = new float[numCells];
            CellPrimaryResource = new ResourceType[numCells];
            CellDepositIndex = new int[numCells];
            CellProvinceId = new int[numCells];
            CellStateId = new int[numCells];
            CellRegionId = new int[numCells];
            CellRealmId = new int[numCells];
            CellIsPolarCordoned = new bool[numCells];
            CellLatitude = new float[numCells];
            CellTemperature = new float[numCells];
            CellWindX = new float[numCells];
            CellWindY = new float[numCells];
            CellCurrentX = new float[numCells];
            CellCurrentY = new float[numCells];
            CellSeaTempAnomaly = new float[numCells];
            CellRainfall = new float[numCells];
            CellMoisture = new float[numCells];
            CellPaleoIce = new float[numCells];
            CellModernIce = new float[numCells];
            CellRiverFlux = new float[numCells];
            CellFlowDownstream = new int[numCells];
            CellWatershedId = new int[numCells];
            CellBiomeId = new byte[numCells];
            CellWetlandIntensity = new float[numCells];

            EdgePlateBoundary = new PlateBoundaryType[numEdges];
            EdgeBoundaryStress = new float[numEdges];
            EdgeOverridingCell = new int[numEdges];
            EdgeIsAncientSuture = new bool[numEdges];
            EdgeIsCoastline = new bool[numEdges];
            EdgeRiverFlux = new float[numEdges];
            EdgeRiverOrder = new byte[numEdges];

            TriangleElevation = new float[numTris];

            for (int i = 0; i < numCells; i++)
            {
                CellPlateId[i] = -1;
                CellContinentId[i] = OceanContinentId;
                CellCrustType[i] = CrustType.Oceanic;
                CellLandmassCategory[i] = LandmassCategory.Ocean;
                CellFlowDownstream[i] = -1;
                CellDepositIndex[i] = -1;
            }
            for (int e = 0; e < numEdges; e++)
            {
                EdgeOverridingCell[e] = -1;
            }
        }

        public static ResourceCategory GetResourceCategory(ResourceType type)
        {
            switch (type)
            {
                case ResourceType.Iron:
                case ResourceType.Copper:
                case ResourceType.Tin:
                case ResourceType.Aluminium:
                case ResourceType.Chromium:
                case ResourceType.Uranium:
                    return ResourceCategory.IndustrialMetal;

                case ResourceType.Silver:
                case ResourceType.Gold:
                case ResourceType.Platinum:
                case ResourceType.Gems:
                    return ResourceCategory.PreciousMetal;

                case ResourceType.Coal:
                case ResourceType.Oil:
                case ResourceType.Salt:
                case ResourceType.Saltpeter:
                case ResourceType.Peat:
                    return ResourceCategory.EnergyAndMineral;

                case ResourceType.Mithril:
                case ResourceType.Adamantite:
                case ResourceType.StarMetal:
                    return ResourceCategory.FantasyOre;

                case ResourceType.Horses:
                case ResourceType.Cattle:
                case ResourceType.Sheep:
                case ResourceType.Camels:
                case ResourceType.Elephants:
                case ResourceType.Llamas:
                    return ResourceCategory.DomesticableFauna;

                default:
                    return ResourceCategory.None;
            }
        }

        public static bool IsConvergent(PlateBoundaryType type) =>
            type == PlateBoundaryType.ConvergentCollision ||
            type == PlateBoundaryType.ConvergentSubduction ||
            type == PlateBoundaryType.ConvergentOceanicArc;

        public static bool IsDivergent(PlateBoundaryType type) =>
            type == PlateBoundaryType.DivergentRidge ||
            type == PlateBoundaryType.DivergentRift;

        public void RecomputePolarCordon(bool consolidate, float cordonLatitude)
        {
            int count = 0;
            float thresh = Math.Max(0.55f, Math.Min(0.99f, cordonLatitude));
            for (int c = 0; c < NumCells; c++)
            {
                bool cordoned = consolidate && Math.Abs(CellLatitude[c]) >= thresh;
                CellIsPolarCordoned[c] = cordoned;
                if (cordoned) count++;
            }
            PolarCordonedCellCount = count;
        }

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
