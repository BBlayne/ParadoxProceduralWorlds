using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using ProceduralWorldGen.DualMesh;
using ProceduralWorldGen.Simulation;
using TMPro;
using TriangleNet.Voronoi;
using UnityEngine;
using Debug = UnityEngine.Debug;
using TMesh = TriangleNet.Mesh;

public enum EMapViewMode
{
    Elevation,
    Continents,
    TectonicPlates,
    Temperature
}

public static class WorldEvents
{
    // Static global event
    public static Action OnWorldMapGenerationFinished;

    // Optional helper function for invoking safely
    public static void BroadcastWorldMapGenerationFinished()
    {
        OnWorldMapGenerationFinished?.Invoke();
    }
}

public class WorldGenerator : MonoBehaviour
{
	/* 
     * World & Noise Settings 
     * **********************
     * [todo] move to or link to a UI controller
     * 
     * World setting is to specify broader settings
     * like the size of the game world and number of 
     * continents. Noise Settings is for how the shapes
     * of the landmasses look like.
     */
	[System.Serializable]
	public struct WorldSettings
	{
		[Range(256, 8192)]
		public int _worldHeight;
		[Range(256, 8192)]
		public int _worldWidth;

		public NoiseSettings _worldNoiseSettings;
	}

	public WorldSettings worldSettings;
	public WorldSettings Settings
	{
		get
		{
			return worldSettings;
		}

		set
		{
			worldSettings = value;
		}
	}

	private static WorldGenerator Instance = null;
	public static WorldGenerator WorldGeneratorInstance => Instance;

	public string SeedString = "Blayne";

	private WorldSettings _oldWorldSettings;

	public MapDisplay mapDisplay = null;

	public Material WireframeMaterial = null;

	private RenderTexture _heightMap = null;
	private RenderTexture _silhouetteMap = null;
	private RenderTexture PolyMapRT = null;
	private RenderTexture ContinentMapRT = null;

	private UnityEngine.Mesh TestMesh = null;

	struct Edge
	{
		public Vector2Int StartPoint;
		public Vector2Int EndPoint;
	}

	private List<Edge> TestEdges = new List<Edge>();

	private bool bDisplayPossionPoints = true;
	private List<Vector3> PoissonPoints = new List<Vector3>();

	public Material UnlitMaterial;
	public Material UnlitTextureMaterial;

	NoiseGenerator noiseGen = null;
	ProceduralWorlds.ShapeGenerator shapeGen = null;
	ProceduralWorlds.PolygonalMapGenerator PolyMapGen = null;

	public Texture2D VoronoiTexture = null;

	public int TargetNumberOfCells = 4000;

	[Header("Dual-Mesh World Settings")]
	public WorldPreset Preset = WorldPreset.EarthLike;
	public EMapViewMode MapViewMode = EMapViewMode.Elevation;
	public bool CylindricalWrapX = true;
	public bool UseBurstTriangulator = true;
	[Range(0, 4)]
	public int LloydRelaxationIterations = 1;
	public SiteLayoutMode SiteLayout = SiteLayoutMode.JitteredGrid;

	[Range(10, 30)]
	public Vector2Int MapPadding = new Vector2Int(25, 25);

	[Range(2, 40)]
	public int NumberOfTectonicPlates = 30;

	[Range(1, 10)]
	public int NumberOfContinents = 3;

	[Range(-100, 100)]
	public int NudgeFactorSW = 1;

	[Range(-100, 100)]
	public int NudgeFactorNW = 1;

	[Range(-100, 100)]
	public int NudgeFactorNE = 1;

	[Range(-100, 100)]
	public int NudgeFactorSE = 1;

	[Range(0.1f, 1.0f)]
	public float WorldLandmassPercentage = 0.30f;
	public bool bIsRandomFloodFill = false;
	public bool bOutputDebugMaps = false;

	[Range(10, 60)]
	public int NumPoissonSamples = 30;

	public TMP_Text TestTMPText = null;

	private string AppPath = "";
	private string ImageExportPath = "../ExportedImages";

	public delegate void OnRegionsGeneratedDelegate(RegionGenerator.RegionDebugInfo regionDebugInfo);
	public static OnRegionsGeneratedDelegate regionsGeneratedDelegate;

	public World CurrentWorld;

	void OnDrawGizmos()
	{
		//Gizmos.color = Color.white;
		//Vector3 pos = new Vector3(-width / 2 + x + .5f, 0, -height / 2 + y + .5f);
		//Gizmos.DrawCube(pos, Vector3.one);
		/*
        if (TestMesh != null)
        {
            Gizmos.color = Color.white;
            foreach (Edge mEdge in TestEdges)
            {
                Gizmos.DrawLine(
                    new Vector3(mEdge.StartPoint.x, mEdge.StartPoint.y, 0), 
                    new Vector3(mEdge.EndPoint.x, mEdge.EndPoint.y, 0)
                );
            }
        }

        if (bDisplayPossionPoints)
        {
            foreach (Vector2 PoissonPoint in PoissonPoints)
            {
                Gizmos.color = Color.green;
                Vector3 pos = new Vector3(PoissonPoint.x, PoissonPoint.y, 0);
                Gizmos.DrawCube(pos, 5*Vector3.one);
            }
        }
        */
	}

	// Start is called before the first frame update
	void Start()
	{
		//var timer = new System.Diagnostics.Stopwatch();
		//timer.Start();

		AppPath = Application.dataPath + "/../ExportedImages/";

		CurrentWorld = new World();

		_oldWorldSettings = worldSettings;

		//GenerateWorld();

		GenerateWorld2();
	}

	void Awake()
	{
		if (Instance == null)
		{
			Instance = this;
		}
		else if (Instance != this)
		{
			Destroy(this);
		}

		DontDestroyOnLoad(this);
	}

	public void GenerateWorld2()
	{
		if (ContinentMapRT != null && ContinentMapRT != PolyMapRT)
		{
			ResetRtx(ContinentMapRT);
		}
		ResetRtx(PolyMapRT);
		PolyMapRT = null;
		ContinentMapRT = null;

		if (CurrentWorld == null)
		{
			CurrentWorld = new World();
		}

		int mapWidth = worldSettings._worldWidth >= 256 ? worldSettings._worldWidth : 1024;
		int mapHeight = worldSettings._worldHeight >= 256 ? worldSettings._worldHeight : 512;
		Vector2Int renderSize = new Vector2Int(mapWidth, mapHeight);

		int seed = string.IsNullOrEmpty(SeedString) ? 42 : SeedString.GetHashCode();
		WorldGenerationConfig config = WorldGenerationConfig.FromPreset(
			Preset,
			seed: seed,
			targetCells: Mathf.Max(100, TargetNumberOfCells),
			width: mapWidth,
			height: mapHeight);

		config.CylindricalWrapX = CylindricalWrapX;
		config.SiteLayout = SiteLayout;
		config.LloydRelaxationIterations = LloydRelaxationIterations;
		if (Preset == WorldPreset.Custom)
		{
			config.NumTectonicPlates = Mathf.Max(2, NumberOfTectonicPlates);
			config.NumContinents = Mathf.Max(1, NumberOfContinents);
			config.LandToWaterRatio = Mathf.Clamp(WorldLandmassPercentage, 0.05f, 0.95f);
		}

		IDelaunayTriangulator triangulator = UseBurstTriangulator
			? (IDelaunayTriangulator)new BurstDelaunatorTriangulator()
			: new DelaunatorTriangulator();

		var sw = Stopwatch.StartNew();
		WorldMapData worldData = TectonicLandmassGenerator.GenerateWorld(config, triangulator);
		sw.Stop();

		DualMesh mesh = worldData.Mesh;
		Debug.Log(
			$"[WorldGenerator] Generated {mesh.NumCells} cells, {mesh.NumTriangles} tris, {mesh.NumEdges} edges " +
			$"({(mesh.IsCylindrical ? "Cylindrical" : "Planar")}, {triangulator.Name}) in {sw.ElapsedMilliseconds} ms | " +
			$"Land={worldData.ComputeActualLandFraction() * 100f:F1}% | Plates={worldData.NumPlates}");

		CurrentWorld.worldData = worldData;

		Mesh filledMesh = DualMeshUnityMeshBuilder.BuildVoronoiFilledMesh(mesh, duplicateSeamCells: mesh.IsCylindrical);
		Color32[] cellColors = BuildCellPaletteForViewMode(worldData, MapViewMode);
		Texture2D paletteTex = DualMeshUnityMeshBuilder.BuildCellColorTexture(mesh.NumCells, cellColors);

		ContinentMapRT = MapUtils.RenderPolygonalMap(
			filledMesh,
			renderSize,
			paletteTex,
			TextureGenerator.GetUnlitTextureMaterial(),
			bOutputDebugMaps);

		PolyMapRT = ContinentMapRT;
		UpdateMapDisplay(ContinentMapRT, renderSize);

		if (bOutputDebugMaps)
		{
			Mesh wireMesh = DualMeshUnityMeshBuilder.BuildVoronoiWireframeMesh(mesh);
			RenderTexture wireRT = MapUtils.RenderPolygonalWireframeMap(
				renderSize,
				wireMesh,
				TextureGenerator.GetUnlitMaterial(),
				Color.white,
				isBGTransparent: false);
			SaveMapAsPNG("DualMesh_VoronoiWire", wireRT);
			SaveMapAsPNG("DualMesh_WorldMap", ContinentMapRT);
			ResetRtx(wireRT);
			Destroy(wireMesh);
		}

		Destroy(paletteTex);
		Destroy(filledMesh);

		WorldEvents.BroadcastWorldMapGenerationFinished();
	}

	private static Color32[] BuildCellPaletteForViewMode(WorldMapData data, EMapViewMode viewMode)
	{
		int n = data.NumCells;
		var colors = new Color32[n];

		switch (viewMode)
		{
			case EMapViewMode.TectonicPlates:
			{
				var platePalette = BuildDistinctPalette(data.NumPlates, data.Config.Seed + 17);
				for (int c = 0; c < n; c++)
				{
					int p = data.CellPlateId[c];
					colors[c] = (p >= 0 && p < platePalette.Length) ? platePalette[p] : new Color32(40, 40, 40, 255);
				}
				break;
			}
			case EMapViewMode.Continents:
			{
				var contPalette = BuildDistinctPalette(data.NumContinents + 1, data.Config.Seed + 31);
				contPalette[0] = new Color32(24, 62, 128, 255); // Ocean
				for (int c = 0; c < n; c++)
				{
					int cid = data.CellContinentId[c];
					colors[c] = (cid >= 0 && cid < contPalette.Length) ? contPalette[cid] : contPalette[0];
				}
				break;
			}
			case EMapViewMode.Temperature:
			{
				for (int c = 0; c < n; c++)
				{
					float t = data.CellTemperature[c];
					Color col = Color.Lerp(new Color(0.75f, 0.88f, 1.0f), new Color(0.95f, 0.28f, 0.12f), t);
					if (!data.CellIsLand[c]) col *= 0.6f;
					col.a = 1f;
					colors[c] = col;
				}
				break;
			}
			case EMapViewMode.Elevation:
			default:
			{
				for (int c = 0; c < n; c++)
				{
					float e = data.CellElevation[c];
					Color col;
					if (!data.CellIsLand[c])
					{
						float depth = Mathf.Clamp01(-e);
						col = Color.Lerp(new Color(0.18f, 0.45f, 0.72f), new Color(0.05f, 0.14f, 0.34f), depth);
					}
					else if (e < 0.25f)
					{
						col = Color.Lerp(new Color(0.26f, 0.56f, 0.25f), new Color(0.45f, 0.64f, 0.28f), e / 0.25f);
					}
					else if (e < 0.60f)
					{
						col = Color.Lerp(new Color(0.45f, 0.64f, 0.28f), new Color(0.58f, 0.47f, 0.32f), (e - 0.25f) / 0.35f);
					}
					else
					{
						col = Color.Lerp(new Color(0.58f, 0.47f, 0.32f), new Color(0.94f, 0.94f, 0.96f), Mathf.Clamp01((e - 0.60f) / 0.40f));
					}
					colors[c] = col;
				}
				break;
			}
		}

		return colors;
	}

	private static Color32[] BuildDistinctPalette(int count, int seed)
	{
		var rng = new System.Random(seed);
		var palette = new Color32[Mathf.Max(1, count)];
		for (int i = 0; i < palette.Length; i++)
		{
			float h = ((i * 0.61803398875f) + (float)rng.NextDouble() * 0.08f) % 1.0f;
			float s = 0.60f + (float)rng.NextDouble() * 0.25f;
			float v = 0.72f + (float)rng.NextDouble() * 0.22f;
			palette[i] = Color.HSVToRGB(h, s, v);
		}
		return palette;
	}

	public void GenerateWorld()
	{
		ResetRtx(PolyMapRT);

		PolyMapGen = new ProceduralWorlds.PolygonalMapGenerator(SeedString, TargetNumberOfCells);
		PolyMapGen.SetDistributionMode(ESiteDistribution.RANDOM_MIRRORED);
		PolyMapGen.SetPadding(MapPadding);
		Vector2Int WorldSizes = new Vector2Int(worldSettings._worldWidth, worldSettings._worldHeight);
		PolyMapGen.MapDimensions = WorldSizes;
		int NumTectonicPlates = NumberOfTectonicPlates;

		TestTMPText.gameObject.SetActive(true);
		TestTMPText.SetText("");
		TestTMPText.ForceMeshUpdate();

		// World Map Generation
		Mesh WorldMapMesh = PolyMapGen.GeneratePolygonalMapMesh();
		int TotalNumberVorCells = PolyMapGen.BoundedVor.Faces.Count;

		BoundedVoronoi TheBoundedVoronoiGraph = PolyMapGen.BoundedVor;
		Mesh VoronoiUnityMesh = PolyMapGen.GenerateVoronoiUnityMesh(TheBoundedVoronoiGraph);
		RenderTexture VoronoiGraphRTex = PolyMapGen.RenderPolygonalWireframeMap(VoronoiUnityMesh, TextureGenerator.GetUnlitMaterial(), Color.white);
		SaveMapAsPNG("VoronoiGraphRTex", VoronoiGraphRTex);

		// Testing stuff
		//TMesh TVorTest = PolyMapGen.GetTriangulationFromBoundedVoronoi(TheBoundedVoronoiGraph);
		//Mesh TVorTestMesh = PolyMapGen.GenerateUnityMeshFromTriangleNetMesh(TVorTest);
		//PolyMapGen.GenerateVoronoiUVs(TheBoundedVoronoiGraph, TVorTestMesh);
		//Vector2Int TestHues = new Vector2Int(30, 330);
		//Vector2Int TestSaturation = new Vector2Int(50, 60);
		//Vector2Int TestBrightness = new Vector2Int(80, 90);
		//Texture2D TestVorColourTex = TextureGenerator.GenerateRandomColourTexture(TheBoundedVoronoiGraph.Faces.Count, TestHues, TestSaturation, TestBrightness);
		//SaveMapAsPNG("TestVorColourTex", TestVorColourTex);
		//RenderTexture TestVorRTex = PolyMapGen.RenderPolygonalMap(TVorTestMesh, TestVorColourTex, TextureGenerator.GetUnlitTextureMaterial());
		//SaveMapAsPNG("TestVorRTex", TestVorRTex);

		//RenderTexture TestWireframeVorRTex = PolyMapGen.RenderPolygonalWireframeMap(TVorTestMesh, TextureGenerator.GetUnlitMaterial(), Color.white);
		//SaveMapAsPNG("TestWireframeVorRTex", TestWireframeVorRTex);
		// End Testing stuff

		RenderTexture TriangRTex = PolyMapGen.RenderPolygonalWireframeMap(WorldMapMesh, null, TextureGenerator.GetUnlitMaterial(), Color.white);
		SaveMapAsPNG("TriangRTex", TriangRTex);

		RenderTexture CellIDRTex = PolyMapGen.GenerateVorCellIdTex(TheBoundedVoronoiGraph, WorldSizes, TestTMPText, 0.005f);
		SaveMapAsPNG("CellIDRTex", CellIDRTex);
		TestTMPText.gameObject.SetActive(false);

		Dictionary<int, int> MapEdges = PolyMapGen.DetermineHorizontalMapEdges(TheBoundedVoronoiGraph, TargetNumberOfCells, WorldSizes);

		//int PoissonPlatesRadius = 256; // relative to pixel dimensions of our target texture for rendering
		int[] VoronoiTectonicCells = GenerateTectonicPlates
		(
			PolyMapGen.MapDimensions,
			NumTectonicPlates,
			MapPadding.x,
			TheBoundedVoronoiGraph,
			bIsRandomFloodFill
		);

		EPlateDirections[] PlateDirections = new EPlateDirections[NumTectonicPlates];
		int NumDirections = (int)EPlateDirections.NUM_DIRECTIONS;
		for (int i = 0; i < NumTectonicPlates; i++)
		{
			int Direction = UnityEngine.Random.Range(0, NumDirections);
			EPlateDirections PlateDirection = (EPlateDirections)Direction;
			PlateDirections[i] = PlateDirection;
		}

		Vector2Int Hues = new Vector2Int(30, 330);
		Vector2Int Saturation = new Vector2Int(99, 100);
		Vector2Int Brightness = new Vector2Int(99, 100);
		List<Color> PlateColours = TextureGenerator.GenerateHSVColours(NumTectonicPlates + 1, Hues, Saturation, Brightness);
		PlateColours.Shuffle();

		PolyMapRT = PolyMapGen.MainRTex;

		ResetRtx(PolyMapRT);

		Texture2D PlateTexMap = TextureGenerator.GenerateTectonicPlateTextureMap(TotalNumberVorCells, VoronoiTectonicCells, PlateColours);
		PolyMapRT = PolyMapGen.RenderPolygonalMap(WorldMapMesh, PlateTexMap, TextureGenerator.GetUnlitTextureMaterial());
		RenderTexture OutlineTest = TextureGenerator.DrawTextureOutline(PolyMapRT);
		RenderTexture ThickenedOutlineTest = TextureGenerator.DrawTextureOutline(OutlineTest); // ARGH!!

		SaveMapAsPNG("PlateOutlineTexMap", OutlineTest);
		SaveMapAsPNG("PlateThickenedOutlineTexMap", ThickenedOutlineTest);
		SaveMapAsPNG("PlateTexMap", PolyMapRT);

		Mesh ArrowMesh = PolyMapGen.GenerateTectonicPlateCellArrows(TheBoundedVoronoiGraph, VoronoiTectonicCells, PlateDirections);
		RenderTexture ArrowRT = PolyMapGen.RenderArrows(ArrowMesh, Color.red);

		SaveMapAsPNG("ArrowTexMap", ArrowRT);

		//UpdateMapDisplay(PolyMapRT, WorldSizes);

		int[] VoronoiContinentCells = GenerateContinents
		(
			TheBoundedVoronoiGraph,
			WorldSizes,
			NumberOfContinents,
			MapPadding.x,
			WorldLandmassPercentage
		);

		List<Color> ContinentColours = TextureGenerator.GenerateHSVColours(NumberOfContinents + 1, Hues, Saturation, Brightness);
		ContinentColours[0] = Color.black;

		Texture2D ContinentTexMap = TextureGenerator.GenerateTectonicPlateTextureMap(TotalNumberVorCells, VoronoiContinentCells, ContinentColours);
		ContinentMapRT = PolyMapGen.RenderPolygonalMap(WorldMapMesh, ContinentTexMap, TextureGenerator.GetUnlitTextureMaterial());

		SaveMapAsPNG("ContinentTexMap", ContinentMapRT);
		UpdateMapDisplay(ContinentMapRT, WorldSizes);

		List<Texture> TexturesToMerge = new List<Texture>();
		TexturesToMerge.Add(ContinentMapRT);
		TexturesToMerge.Add(VoronoiGraphRTex);
		TexturesToMerge.Add(ArrowRT);
		TexturesToMerge.Add(ThickenedOutlineTest);
		//Texture2D OverlayedMapTex = TextureGenerator.MergeTextures(TexturesToMerge.ToArray());
		RenderTexture OverlayedMapTex = TextureGenerator.MergeTexturesToRenderTexture(TexturesToMerge.ToArray());
		SaveMapAsPNG("OverlayedMapTex", OverlayedMapTex);

		List<Texture> DebugTexturesToMerge = new List<Texture>();
		DebugTexturesToMerge.Add(ContinentMapRT);
		DebugTexturesToMerge.Add(VoronoiGraphRTex);
		DebugTexturesToMerge.Add(CellIDRTex);
		RenderTexture DebugOverlayedMapRTex = TextureGenerator.MergeTexturesToRenderTexture(DebugTexturesToMerge.ToArray());
		SaveMapAsPNG("DebugOverlayedMapRTex", DebugOverlayedMapRTex);

		UpdateMapDisplay(OverlayedMapTex, WorldSizes);
	}

	private List<Vector3> PickPoissonRandomPoints(Vector2Int InWorldSizes, int InNumPoints, int InPadding, int InRadius)
	{
		List<Vector3> OutPoints = MapUtils.GetPoissonDistributedPoints2D
		(
			InWorldSizes, InRadius, NumPoissonSamples, InPadding, new List<Vector3>(), InNumPoints
		);

		return OutPoints;
	}

	private List<Vector3> GenerateTectonicPlateSeedPoints(Vector2Int InWorldSizes, int InPadding, int InNumPlates)
	{
		// If I can't end up with a different implementation for continents might need to rename this to something
		// More generic, like "GenerateWorldFeaturePoints(...)" for landmasses, plates, etc.

		List<Vector3> OutPlateSites = new List<Vector3>();

		// Get Initial Sample Sites either Randomly or via Poisson Disc Sampling
		int PoissonRadius = MapUtils.DetermineRadiusForPoissonDisc(InWorldSizes, InNumPlates);
		ESiteDistribution PlateSiteDistribution = ESiteDistribution.RANDOM;
		List<Vector3> InitialSamplePoints = MapUtils.GenerateSiteDistribution(
			PlateSiteDistribution,
			InNumPlates,
			InWorldSizes,
			InPadding,
			PoissonRadius,
			null
		);

		// Get the barycentric dual mesh, we'll extract the tectonic plate seed points from the voronoi diagram
		TMesh PlateTriang = PolyMapGen.GenerateDelaunayTriangulation(InitialSamplePoints.ToArray(), 5);
		BoundedVoronoi PlateVor = PolyMapGen.GetBoundedVoronoiTesselationFromTriangulation(PlateTriang);
		if (bOutputDebugMaps)
		{
			Mesh PlateTriangMesh = PolyMapGen.GenerateUnityMeshFromTriangleNetMesh(PlateTriang);
			RenderTexture PlateTriangMeshRT = TextureGenerator.BlitMeshToRT(PlateTriangMesh, InWorldSizes, TextureGenerator.GetUnlitMaterial());
			TextureGenerator.SaveMapAsPNG("PlateTriangRT", PlateTriangMeshRT);
			ResetRtx(PlateTriangMeshRT);
			Mesh PlateSiteMesh = PolyMapGen.GenerateVoronoiUnityMesh(PlateVor);
			RenderTexture PlateRT = TextureGenerator.BlitMeshToRT(PlateSiteMesh, InWorldSizes, TextureGenerator.GetUnlitMaterial());
			TextureGenerator.SaveMapAsPNG("PlateVoronoiRT", PlateRT);
			ResetRtx(PlateRT);
		}

		foreach (var VorFace in PlateVor.Faces)
		{
			if (VorFace.ID != -1 && VorFace.bounded)
			{
				float Jitter = UnityEngine.Random.Range(-PoissonRadius / 2, PoissonRadius / 2);
				float NuEcks = (float)VorFace.generator.X + Jitter;
				float NuWhy = (float)VorFace.generator.Y + Jitter;
				OutPlateSites.Add(new Vector3(NuEcks, NuWhy));
			}
		}

		return OutPlateSites;
	}

	private int[] GenerateTectonicPlates(Vector2Int InWorldSizes, int InNumPlates, int InPadding, BoundedVoronoi InMapCells, bool bIsRandom)
	{
		List<Vector3> PlatePointCenters = GenerateTectonicPlateSeedPoints(InWorldSizes, InPadding, InNumPlates);

		List<int> PlateCentersFaceIndices = PolyMapGen.GetCellIDsFromCoordinates(InMapCells, PlatePointCenters);

		/* Random Flood Fill Algorithm */
		return PolyMapGen.TectonicPlatesFloodFill2D(InMapCells, PlateCentersFaceIndices, bIsRandom);
	}



	private int[] GenerateContinents(BoundedVoronoi InVor, Vector2Int InWorldSizes, int InNumContinents, int InPadding, float LandWaterRatio)
	{
		// Initial Continents are generated semi-randomly similar to plates, but instead of random flood-filling
		// until the entire map is filled, we halt for each continent once its reached a specified number of cells.
		// As such, given a total number of cells, we derive the amount of land cells from the ratio. i.e 30% Land vs 70% Water.
		int TotalLandCellCount = Mathf.RoundToInt(LandWaterRatio * InVor.Faces.Count);
		int TotalWaterCellCount = InVor.Faces.Count - TotalLandCellCount;

		List<Vector3> ContinentPointCenters = GenerateTectonicPlateSeedPoints(InWorldSizes, InPadding, InNumContinents);

		float SplitFactor = 0.6f;
		// N Continents with X - % of the Land Area
		// Two Continents: 60% to 40%
		// Three Continents 60 25% 16% 
		List<ContinentInfo> ContinentInfos = new List<ContinentInfo>();
		int RemainingCells = TotalLandCellCount;
		for (int i = 0; i < InNumContinents; i++)
		{
			ContinentInfo CurrentContintentInfo = new ContinentInfo();
			CurrentContintentInfo.NumCells = 1;
			RemainingCells--;
			ContinentInfos.Add(CurrentContintentInfo);
		}

		for (int i = 0; i < InNumContinents; i++)
		{
			if (RemainingCells > 0)
			{
				ContinentInfo CurrentContinentInfo = ContinentInfos[i];
				CurrentContinentInfo.NumCells = Mathf.RoundToInt(RemainingCells * SplitFactor) + ContinentInfos[i].NumCells;
				ContinentInfos[i] = CurrentContinentInfo;
				RemainingCells = RemainingCells - CurrentContinentInfo.NumCells;
			}
		}

		ContinentInfo FirstContinentInfo = ContinentInfos[0];
		FirstContinentInfo.NumCells += RemainingCells; // assign remaining cells to largest continent
		ContinentInfos[0] = FirstContinentInfo;

		List<int> ContinentCentersFaceIndices = PolyMapGen.GetCellIDsFromCoordinates(InVor, ContinentPointCenters);

		return PolyMapGen.ContinentsFloodFill2D(InVor, ContinentCentersFaceIndices, ContinentInfos);
	}

	private void UpdateMapDisplay(RenderTexture InMapRtx, Vector2Int InWorldSizes)
	{
		if (mapDisplay != null && InMapRtx != null && mapDisplay.MapDisplayImgTarget != null)
		{
			InMapRtx.filterMode = FilterMode.Point;

			mapDisplay.UpdateMapDisplayTexture(TextureGenerator.CreateTexture2D(InMapRtx));
			mapDisplay.MapDisplayImgTarget.texture = InMapRtx;
			mapDisplay.CurrentDisplayTex = TextureGenerator.CreateTexture2D(InMapRtx);
			mapDisplay.UpdateMapDisplayRatio(InWorldSizes.x, InWorldSizes.y);
		}
	}

	private void ResetRtx(RenderTexture InRtx)
	{
		if (InRtx != null)
		{
			InRtx.Release();
			// ???
			if (InRtx != null)
			{
				Destroy(InRtx);
			}
		}
	}

	private RenderTexture GetHeightMap()
	{
		noiseGen.Settings = worldSettings._worldNoiseSettings;

		RenderTexture heightMap = noiseGen.GenerateHeightMapRenderTexture
		(
			worldSettings._worldNoiseSettings,
			worldSettings._worldWidth,
			worldSettings._worldHeight
		);

		return heightMap;
	}

	private RenderTexture GetHeightMapSilhouette()
	{
		noiseGen.Settings = worldSettings._worldNoiseSettings;

		RenderTexture silhouette = noiseGen.GenerateHeightMapSilhouetteRTx
		(
			worldSettings._worldNoiseSettings,
			worldSettings._worldWidth,
			worldSettings._worldHeight
		);

		return silhouette;
	}

	async void SaveMapAsPNG(string InFileName, Texture2D InTex)
	{
		if (InTex != null)
		{
			// attempting C# aync functionality
			await TextureGenerator.SaveTextureAsPng(
				InTex,
				AppPath,
				InFileName + ".png"
			);
		}
	}

	async void SaveMapAsPNG(string InFileName, RenderTexture InTex)
	{
		if (InTex != null)
		{
			// attempting C# aync functionality
			await TextureGenerator.SaveTextureAsPng(
				TextureGenerator.CreateTexture2D(InTex),
				AppPath,
				InFileName + ".png"
			);
		}
	}

	// Update is called once per frame
	void Update()
	{
		// the rendering seems to be killing my frames
		// so probably these functions should only be called
		// if/when there's a change in the settings.
		if (!_oldWorldSettings.Equals(worldSettings))
		{
			_oldWorldSettings = worldSettings;
			//GenerateWorld();
			if (_silhouetteMap != null)
			{
				UpdateMapDisplay(_silhouetteMap, new Vector2Int(worldSettings._worldWidth, worldSettings._worldHeight));
			}
		}
	}

	public int GetDualMeshCellFromUV(Vector2 uv)
	{
		if (CurrentWorld == null || CurrentWorld.DualMesh == null)
			return -1;

		DualMesh mesh = CurrentWorld.DualMesh;
		var worldPt = new Point2D(uv.x * mesh.WorldWidth, uv.y * mesh.WorldHeight);
		return mesh.FindNearestCell(worldPt);
	}

	public VCell GetCellFromUV(Vector2 uvs)
	{
		if (mapDisplay == null || CurrentWorld == null || CurrentWorld.nodeGraph == null)
		{
			return null;
		}

		Texture2D tex = mapDisplay.CurrentDisplayTex;
		Vector2Int pixelCoords = MapUtils.UVToPixel(uvs, tex);

		int CellID = CurrentWorld.nodeGraph.GetCellIDFromCoordinate(new Vector3(pixelCoords.x, pixelCoords.y, 0f));
		if (CellID >= 0 && CellID < CurrentWorld.nodeGraph.GetNumCells())
		{
			return CurrentWorld.nodeGraph.Cells[CellID];
		}

		return null;
	}
}
