using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using ProceduralWorldGen.DualMesh;
using ProceduralWorldGen.Simulation;
using TMPro;
using TriangleNet.Voronoi;
using UnityEngine;
using Debug = UnityEngine.Debug;
using TMesh = TriangleNet.Mesh;

#if UNITY_6000_7_OR_NEWER
[Unity.Scripting.LifecycleManagement.AutoStaticsCleanup]
#endif
public static partial class WorldEvents
{
    public static Action OnWorldGenerationStarted;
    public static Action<float, string, string> OnWorldGenerationProgress;
    public static Action OnWorldMapGenerationFinished;
    public static Action<int> OnMapCellSelected;

    public static void BroadcastWorldGenerationStarted()
    {
        OnWorldGenerationStarted?.Invoke();
    }

    public static void BroadcastWorldGenerationProgress(float progress01, string stageTitle, string stageDetail)
    {
        OnWorldGenerationProgress?.Invoke(progress01, stageTitle, stageDetail);
    }

    public static void BroadcastWorldMapGenerationFinished()
    {
        OnWorldMapGenerationFinished?.Invoke();
    }

    public static void BroadcastMapCellSelected(int cellId)
    {
        OnMapCellSelected?.Invoke(cellId);
    }
}

#if UNITY_6000_7_OR_NEWER
[Unity.Scripting.LifecycleManagement.AutoStaticsCleanup]
#endif
public partial class WorldGenerator : MonoBehaviour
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

	private RenderTexture _silhouetteMap = null;
	private RenderTexture PolyMapRT = null;
	private RenderTexture ContinentMapRT = null;
	private RenderTexture _overlayRT = null;
	private RenderTexture _selectionRT = null;
	private Mesh _cachedFilledMesh = null;
	private Vector2Int _lastRenderSize = new Vector2Int(2048, 1024);
	private VectorWorldMapRenderer _vectorMapRenderer = null;

	public long LastGenerationMs { get; private set; }
	public int SelectedCellId { get; private set; } = -1;
	public bool IsGenerating { get; private set; }
	public VectorWorldMapRenderer VectorRenderer => _vectorMapRenderer;
	public readonly MapEditEngine EditEngine = new MapEditEngine();
	public MapBrushSettings BrushSettings = MapBrushSettings.Default;
	public RegionalMapPreviewController RegionalPreview { get; private set; }
	public bool IsSculptingToolActive => BrushSettings.Tool != MapBrushTool.None && (RegionalPreview == null || !RegionalPreview.IsActive);
	public event Action<bool> OnRegionalPreviewToggled;
	private Coroutine _generationCoroutine;

	struct Edge
	{
		public Vector2Int StartPoint;
		public Vector2Int EndPoint;
	}

	private List<Edge> TestEdges = new List<Edge>();

	private List<Vector3> PoissonPoints = new List<Vector3>();

	public Material UnlitMaterial;
	public Material UnlitTextureMaterial;

	NoiseGenerator noiseGen = null;
	ProceduralWorlds.PolygonalMapGenerator PolyMapGen = null;

	public Texture2D VoronoiTexture = null;

	public int TargetNumberOfCells = 50000;

	[Header("Dual-Mesh World Settings")]
	public WorldPreset Preset = WorldPreset.EarthLike;
	public MapProjectionMode ProjectionMode = MapProjectionMode.Equirectangular;
	public EMapViewMode MapViewMode = EMapViewMode.TerrainRelief;
	public MapOverlayOptions OverlayOptions = MapOverlayOptions.Default;
	public bool CylindricalWrapX = true;
	public bool UseBurstTriangulator = true;
	[Range(0, 4)]
	public int LloydRelaxationIterations = 1;
	public SiteLayoutMode SiteLayout = SiteLayoutMode.JitteredGrid;

	[Range(10, 30)]
	public Vector2Int MapPadding = new Vector2Int(25, 25);

	[Range(2, 40)]
	public int NumberOfTectonicPlates = 16;

	[Range(1, 14)]
	public int NumberOfContinents = 7;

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
	[Range(0f, 1f)]
	public float CoastlineRoughness = 0.68f;
	[Range(0f, 1f)]
	public float IslandArcStrength = 0.75f;
	[Range(0f, 1f)]
	public float RainfallIntensity = 0.68f;
	[Range(0f, 1f)]
	public float FluvialErosionStrength = 0.60f;
	[Range(0f, 1f)]
	public float GlaciationIntensity = 0.62f;
	[Range(0f, 1f)]
	public float ArchipelagoDensity = 0.72f;
	[Range(0f, 1f)]
	public float ImpactCraterFrequency = 0.55f;
	public bool IncludeFantasyResources = false;
	[Range(80, 1200)]
	public int TargetLandProvinces = 320;
	[Range(0, 40)]
	public int NumCivilizations = 0;
	public bool ConsolidatePolarCaps = true;
	[Range(0.65f, 0.96f)]
	public float PolarCordonLatitude = 0.85f;
	public bool ShowLiveGenerationStages = true;
	public bool bIsRandomFloodFill = false;
	public bool bOutputDebugMaps = false;

	[Range(10, 60)]
	public int NumPoissonSamples = 30;

	public TMP_Text TestTMPText = null;

	private string AppPath = "";

	public delegate void OnRegionsGeneratedDelegate(RegionGenerator.RegionDebugInfo regionDebugInfo);
	public static OnRegionsGeneratedDelegate regionsGeneratedDelegate;

	[NonSerialized]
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
		AppPath = Application.dataPath + "/../ExportedImages/";
		CurrentWorld = new World();
		_oldWorldSettings = worldSettings;

		// Ensure play-mode defaults & HUD exist so TestScene opens directly into a full-globe 50k EarthLike view
		bOutputDebugMaps = false;
		if (FindAnyObjectByType<WorldGenRuntimeUI>() == null)
		{
			var hudObj = new GameObject("WorldGenRuntimeUI");
			hudObj.AddComponent<WorldGenRuntimeUI>();
		}

		var defaultCfg = WorldGenerationConfig.FromPreset(
			WorldPreset.EarthLike,
			seed: string.IsNullOrEmpty(SeedString) ? 42 : SeedString.GetHashCode(),
			targetCells: 50000,
			width: worldSettings._worldWidth >= 256 ? worldSettings._worldWidth : 2048,
			height: worldSettings._worldHeight >= 256 ? worldSettings._worldHeight : 1024);

		TargetNumberOfCells = defaultCfg.TargetNumCells;
		NumberOfTectonicPlates = defaultCfg.NumTectonicPlates;
		NumberOfContinents = defaultCfg.NumContinents;
		WorldLandmassPercentage = defaultCfg.LandToWaterRatio;
		CoastlineRoughness = defaultCfg.CoastlineRoughness;
		IslandArcStrength = defaultCfg.IslandArcStrength;
		RainfallIntensity = defaultCfg.RainfallIntensity;
		FluvialErosionStrength = defaultCfg.FluvialErosionStrength;
		GlaciationIntensity = defaultCfg.GlaciationIntensity;
		ArchipelagoDensity = defaultCfg.ArchipelagoDensity;
		ImpactCraterFrequency = defaultCfg.ImpactCraterFrequency;
		IncludeFantasyResources = defaultCfg.IncludeFantasyResources;
		TargetLandProvinces = defaultCfg.TargetLandProvinces;
		NumCivilizations = defaultCfg.NumCivilizations;
		ConsolidatePolarCaps = defaultCfg.ConsolidatePolarCaps;
		PolarCordonLatitude = defaultCfg.PolarCordonLatitude;
		Preset = WorldPreset.EarthLike;
		MapViewMode = EMapViewMode.TerrainRelief;
		OverlayOptions = MapOverlayOptions.Default;

		GenerateWorldWithConfig(defaultCfg);
	}

	void Awake()
	{
		if (Instance == null || Instance == this)
		{
			Instance = this;
		}
		else
		{
			Destroy(this);
		}
	}

	void OnDestroy()
	{
		if (_generationCoroutine != null)
		{
			StopCoroutine(_generationCoroutine);
			_generationCoroutine = null;
		}
		IsGenerating = false;

		if (_cachedFilledMesh != null)
		{
			Destroy(_cachedFilledMesh);
			_cachedFilledMesh = null;
		}

		ResetRtx(_selectionRT);
		ResetRtx(_overlayRT);

		if (Instance == this)
			Instance = null;
	}

	public void GenerateWorld2()
	{
		int mapWidth = worldSettings._worldWidth >= 256 ? worldSettings._worldWidth : 2048;
		int mapHeight = worldSettings._worldHeight >= 256 ? worldSettings._worldHeight : 1024;
		int seed = string.IsNullOrEmpty(SeedString) ? 42 : SeedString.GetHashCode();

		WorldGenerationConfig config = WorldGenerationConfig.FromPreset(
			Preset,
			seed: seed,
			targetCells: Mathf.Clamp(TargetNumberOfCells, 1000, 100000),
			width: mapWidth,
			height: mapHeight);

		config.CylindricalWrapX = CylindricalWrapX;
		config.SiteLayout = SiteLayout;
		config.LloydRelaxationIterations = LloydRelaxationIterations;
		config.NumTectonicPlates = Mathf.Clamp(NumberOfTectonicPlates, 4, 30);
		config.NumContinents = Mathf.Clamp(NumberOfContinents, 1, 14);
		config.LandToWaterRatio = Mathf.Clamp(WorldLandmassPercentage, 0.05f, 0.90f);
		config.ConsolidatePolarCaps = ConsolidatePolarCaps;
		config.PolarCordonLatitude = Mathf.Clamp(PolarCordonLatitude, 0.65f, 0.96f);

		GenerateWorldWithConfig(config);
	}

	private void EnsureVectorMapRenderer()
	{
		if (_vectorMapRenderer == null)
		{
			_vectorMapRenderer = FindAnyObjectByType<VectorWorldMapRenderer>();
			if (_vectorMapRenderer == null)
			{
				var go = new GameObject("VectorWorldMapRenderer");
				_vectorMapRenderer = go.AddComponent<VectorWorldMapRenderer>();
			}
		}

		RectTransform mapRect = mapDisplay != null && mapDisplay.MapDisplayImgTarget != null
			? mapDisplay.MapDisplayImgTarget.rectTransform
			: null;
		_vectorMapRenderer.Initialize(mapRect, Camera.main);
	}

	public void GenerateWorldWithConfig(WorldGenerationConfig config)
	{
		if (_generationCoroutine != null)
		{
			StopCoroutine(_generationCoroutine);
			_generationCoroutine = null;
		}

		if (ShowLiveGenerationStages && Application.isPlaying)
		{
			_generationCoroutine = StartCoroutine(GenerateWorldStagedCoroutine(config));
		}
		else
		{
			GenerateWorldWithConfigSync(config);
		}
	}

	private IEnumerator GenerateWorldStagedCoroutine(WorldGenerationConfig config)
	{
		IsGenerating = true;
		WorldEvents.BroadcastWorldGenerationStarted();

		if (CurrentWorld == null)
			CurrentWorld = new World();

		int mapWidth = Mathf.Max(256, (int)config.WorldWidth);
		int mapHeight = Mathf.Max(256, (int)config.WorldHeight);
		_lastRenderSize = new Vector2Int(mapWidth, mapHeight);

		if (mapDisplay != null)
			mapDisplay.UpdateMapDisplayRatio(mapWidth, mapHeight);

		EnsureVectorMapRenderer();
		CloseRegionalPreview();
		EditEngine.ClearHistory();
		ClearSelection();

		var totalSw = Stopwatch.StartNew();
		var bgTriangulator = new DelaunatorTriangulator();

		// Stage 1: Dual Mesh Triangulation & Cylindrical Seam Welding
		WorldEvents.BroadcastWorldGenerationProgress(0.06f, "Stage 1/8 — Dual Mesh", $"Triangulating {config.TargetNumCells:N0} Voronoi-Delaunay cells...");
		yield return null;

		DualMesh mesh = null;
		var tMesh = Task.Run(() => TectonicLandmassGenerator.BuildMesh(config, bgTriangulator));
		while (!tMesh.IsCompleted) yield return null;
		if (tMesh.IsFaulted)
		{
			IsGenerating = false;
			Debug.LogException(tMesh.Exception);
			WorldEvents.BroadcastWorldMapGenerationFinished();
			yield break;
		}
		mesh = tMesh.Result;

		if (_cachedFilledMesh != null) Destroy(_cachedFilledMesh);
		_cachedFilledMesh = DualMeshUnityMeshBuilder.BuildVoronoiFilledMesh(mesh, ProjectionMode, duplicateSeamCells: mesh.IsCylindrical);
		_vectorMapRenderer.SetProjectionMode(ProjectionMode);
		var worldData = new WorldMapData(mesh, config);
		CurrentWorld.worldData = worldData;

		// Preview raw dual-mesh grid
		_vectorMapRenderer.SetBaseMeshAndPalette(mesh, _cachedFilledMesh, WorldMapOverlayRenderer.BuildCellPalette(worldData, EMapViewMode.CrustType));
		_vectorMapRenderer.SetOverlays(worldData, new MapOverlayOptions { ShowCellWireframe = mesh.NumCells <= 25000 });
		yield return WaitBriefStagePreview(0.06f);

		// Stage 2: 3-Tier Tectonic Plates & Spherical Euler-Pole Drift
		WorldEvents.BroadcastWorldGenerationProgress(0.18f, "Stage 2/8 — Tectonic Plates", $"Forming {config.NumTectonicPlates} Major/Minor/Microplates & Euler drift...");
		var tPlates = Task.Run(() => TectonicLandmassGenerator.RunTectonicPlatesStage(worldData));
		while (!tPlates.IsCompleted) yield return null;
		if (tPlates.IsFaulted) { Debug.LogException(tPlates.Exception); IsGenerating = false; yield break; }

		_vectorMapRenderer.UpdatePaletteOnly(worldData.NumCells, WorldMapOverlayRenderer.BuildCellPalette(worldData, EMapViewMode.TectonicPlates));
		_vectorMapRenderer.SetOverlays(worldData, new MapOverlayOptions { ShowPlateArrows = true });
		yield return WaitBriefStagePreview(0.10f);

		// Stage 3: Accreted Continents, Subduction Zones, Ancient Cratons, Hotspots & Giant Impacts
		WorldEvents.BroadcastWorldGenerationProgress(0.34f, "Stage 3/8 — Continents & Impacts", "Accreting cratons, subduction arcs, hotspots & ancient astroblemes...");
		var tCont = Task.Run(() => TectonicLandmassGenerator.RunContinentsAndOrogenyStage(worldData, bgTriangulator));
		while (!tCont.IsCompleted) yield return null;
		if (tCont.IsFaulted) { Debug.LogException(tCont.Exception); IsGenerating = false; yield break; }

		_vectorMapRenderer.UpdatePaletteOnly(worldData.NumCells, WorldMapOverlayRenderer.BuildCellPalette(worldData, EMapViewMode.TerrainRelief));
		_vectorMapRenderer.SetOverlays(worldData, new MapOverlayOptions { ShowPlateBoundaries = true, ShowHotspots = true, ShowAncientSutures = true, ShowImpactCraters = true });
		yield return WaitBriefStagePreview(0.11f);

		// Stage 4: Prevailing Planetary Wind Belts & Orographic Rainfall
		WorldEvents.BroadcastWorldGenerationProgress(0.48f, "Stage 4/8 — Winds & Rainfall", "Advecting ocean moisture & carving mountain rain shadows...");
		var tRain = Task.Run(() => TectonicLandmassGenerator.RunClimateAndRainfallStage(worldData));
		while (!tRain.IsCompleted) yield return null;
		if (tRain.IsFaulted) { Debug.LogException(tRain.Exception); IsGenerating = false; yield break; }

		_vectorMapRenderer.UpdatePaletteOnly(worldData.NumCells, WorldMapOverlayRenderer.BuildCellPalette(worldData, EMapViewMode.Rainfall));
		_vectorMapRenderer.SetOverlays(worldData, new MapOverlayOptions { ShowWindArrows = true });
		yield return WaitBriefStagePreview(0.11f);

		// Stage 5: Paleoclimate Glaciation (Fjords & Scour) + Fluvial Erosion
		WorldEvents.BroadcastWorldGenerationProgress(0.62f, "Stage 5/8 — Glaciers & Erosion", "Carving Pleistocene fjords, glacial basins & river valleys...");
		var tErode = Task.Run(() => TectonicLandmassGenerator.RunGlaciationAndErosionStage(worldData));
		while (!tErode.IsCompleted) yield return null;
		if (tErode.IsFaulted) { Debug.LogException(tErode.Exception); IsGenerating = false; yield break; }

		_vectorMapRenderer.UpdatePaletteOnly(worldData.NumCells, WorldMapOverlayRenderer.BuildCellPalette(worldData, EMapViewMode.Glaciation));
		_vectorMapRenderer.SetOverlays(worldData, default);
		yield return WaitBriefStagePreview(0.11f);

		// Stage 6: Recent Impacts, Final Priority-Flood Rivers, Lakes, Watersheds & Biomes
		WorldEvents.BroadcastWorldGenerationProgress(0.75f, "Stage 6/8 — Rivers & Biomes", "Routing Voronoi-edge rivers, crater lakes & emergent biomes...");
		var tHydro = Task.Run(() => TectonicLandmassGenerator.RunHydrologyAndBiomesStage(worldData));
		while (!tHydro.IsCompleted) yield return null;
		if (tHydro.IsFaulted) { Debug.LogException(tHydro.Exception); IsGenerating = false; yield break; }

		_vectorMapRenderer.UpdatePaletteOnly(worldData.NumCells, WorldMapOverlayRenderer.BuildCellPalette(worldData, EMapViewMode.Biomes));
		_vectorMapRenderer.SetOverlays(worldData, new MapOverlayOptions { ShowRivers = true, ShowImpactCraters = true });
		yield return WaitBriefStagePreview(0.09f);

		// Stage 7: Volcanism, Sub-Cell Archipelagos, Natural Soils & Economic Geology Resources
		WorldEvents.BroadcastWorldGenerationProgress(0.86f, "Stage 7/8 — Soils, Ores & Islands", "Seeding volcanism, archipelagos, fertile soils & mineral deposits...");
		var tGeo = Task.Run(() => TectonicLandmassGenerator.RunGeologyAndResourcesStage(worldData));
		while (!tGeo.IsCompleted) yield return null;
		if (tGeo.IsFaulted) { Debug.LogException(tGeo.Exception); IsGenerating = false; yield break; }

		_vectorMapRenderer.UpdatePaletteOnly(worldData.NumCells, WorldMapOverlayRenderer.BuildCellPalette(worldData, EMapViewMode.SoilFertility));
		_vectorMapRenderer.SetOverlays(worldData, new MapOverlayOptions { ShowMicroIslands = true, ShowRivers = true });
		yield return WaitBriefStagePreview(0.09f);

		// Stage 8: Natural-Border Provinces, States, Regions & Strategic Maritime Straits
		string stage8Desc = config.NumCivilizations > 0
			? $"Consolidating {config.TargetLandProvinces} provinces, straits & {config.NumCivilizations} realms..."
			: $"Consolidating {config.TargetLandProvinces} natural provinces & detecting maritime straits...";
		WorldEvents.BroadcastWorldGenerationProgress(0.95f, "Stage 8/8 — Provinces & Straits", stage8Desc);
		var tPol = Task.Run(() => TectonicLandmassGenerator.RunProvincesAndRealmsStage(worldData));
		while (!tPol.IsCompleted) yield return null;
		if (tPol.IsFaulted) { Debug.LogException(tPol.Exception); IsGenerating = false; yield break; }

		totalSw.Stop();
		LastGenerationMs = totalSw.ElapsedMilliseconds;

		FinalizeRenderedWorld(worldData, config, bgTriangulator.Name);

		WorldEvents.BroadcastWorldGenerationProgress(1.0f, "World Ready!", $"Generated {mesh.NumCells:N0} cells in {LastGenerationMs} ms");
		IsGenerating = false;
		_generationCoroutine = null;
		WorldEvents.BroadcastWorldMapGenerationFinished();
	}

	private static IEnumerator WaitBriefStagePreview(float seconds)
	{
		float end = Time.unscaledTime + seconds;
		while (Time.unscaledTime < end)
			yield return null;
	}

	public void GenerateWorldWithConfigSync(WorldGenerationConfig config)
	{
		if (CurrentWorld == null)
			CurrentWorld = new World();

		int mapWidth = Mathf.Max(256, (int)config.WorldWidth);
		int mapHeight = Mathf.Max(256, (int)config.WorldHeight);
		_lastRenderSize = new Vector2Int(mapWidth, mapHeight);

		if (mapDisplay != null)
		{
			mapDisplay.UpdateMapDisplayRatio(mapWidth, mapHeight);
		}
		EnsureVectorMapRenderer();

		if (_cachedFilledMesh != null)
		{
			Destroy(_cachedFilledMesh);
			_cachedFilledMesh = null;
		}
		ClearSelection();

		IDelaunayTriangulator triangulator = UseBurstTriangulator
			? (IDelaunayTriangulator)new BurstDelaunatorTriangulator()
			: new DelaunatorTriangulator();

		var sw = Stopwatch.StartNew();
		WorldMapData worldData = TectonicLandmassGenerator.GenerateWorld(config, triangulator);
		DualMesh mesh = worldData.Mesh;
		_cachedFilledMesh = DualMeshUnityMeshBuilder.BuildVoronoiFilledMesh(mesh, ProjectionMode, duplicateSeamCells: mesh.IsCylindrical);
		_vectorMapRenderer.SetProjectionMode(ProjectionMode);
		sw.Stop();
		LastGenerationMs = sw.ElapsedMilliseconds;

		CurrentWorld.worldData = worldData;
		FinalizeRenderedWorld(worldData, config, triangulator.Name);
		WorldEvents.BroadcastWorldMapGenerationFinished();
	}

	private void FinalizeRenderedWorld(WorldMapData worldData, WorldGenerationConfig config, string triangulatorName)
	{
		DualMesh mesh = worldData.Mesh;
		Debug.Log(
			$"[WorldGenerator] Generated {mesh.NumCells} cells, {mesh.NumTriangles} tris, {mesh.NumEdges} edges " +
			$"({config.Preset}, {(mesh.IsCylindrical ? "Cylindrical" : "Planar")}, {triangulatorName}) in {LastGenerationMs} ms | " +
			$"Land={worldData.ComputeActualLandFraction() * 100f:F1}% | Plates={worldData.NumPlates} | " +
			$"Rivers={worldData.NumRiverEdges} edges | Lakes={worldData.NumLakes}");

		Color32[] cellColors = WorldMapOverlayRenderer.BuildCellPalette(worldData, MapViewMode, ShouldHidePolarCaps());
		_vectorMapRenderer.SetBaseMeshAndPalette(mesh, _cachedFilledMesh, cellColors);
		_vectorMapRenderer.SetOverlays(worldData, OverlayOptions);

		AppendGenerationLog(worldData, config, triangulatorName);

		if (bOutputDebugMaps)
		{
			Texture2D paletteTex = DualMeshUnityMeshBuilder.BuildCellColorTexture(worldData.NumCells, cellColors);
			RenderTexture exportRT = MapUtils.RenderPolygonalMap(
				_cachedFilledMesh,
				_lastRenderSize,
				paletteTex,
				TextureGenerator.GetUnlitTextureMaterial(),
				false);
			if (exportRT != null)
			{
				SaveMapAsPNG("DualMesh_WorldMap", exportRT);
				ResetRtx(exportRT);
			}
			Destroy(paletteTex);
		}
	}

	/// <summary>Switches map projection / 3D Globe view mode live without regenerating the world.</summary>
	public void SetProjectionMode(MapProjectionMode mode)
	{
		ProjectionMode = mode;
		EnsureVectorMapRenderer();
		_vectorMapRenderer.SetProjectionMode(mode);

		var pc = FindAnyObjectByType<PlayerController>();
		if (pc != null)
		{
			pc.SetGlobeMode(mode == MapProjectionMode.Globe3D);
		}

		if (CurrentWorld == null || CurrentWorld.worldData == null || CurrentWorld.DualMesh == null)
			return;

		WorldMapData worldData = CurrentWorld.worldData;
		DualMesh mesh = CurrentWorld.DualMesh;

		if (_cachedFilledMesh != null) Destroy(_cachedFilledMesh);
		_cachedFilledMesh = DualMeshUnityMeshBuilder.BuildVoronoiFilledMesh(mesh, ProjectionMode, duplicateSeamCells: mesh.IsCylindrical);

		Color32[] cellColors = WorldMapOverlayRenderer.BuildCellPalette(worldData, MapViewMode, ShouldHidePolarCaps());
		_vectorMapRenderer.SetBaseMeshAndPalette(mesh, _cachedFilledMesh, cellColors);
		_vectorMapRenderer.SetOverlays(worldData, OverlayOptions);

		if (SelectedCellId >= 0 && SelectedCellId < worldData.NumCells)
			_vectorMapRenderer.SetSelection(worldData, SelectedCellId);
	}

	public bool ShouldHidePolarCaps() => OverlayOptions.HidePolarCaps && !OverlayOptions.PolarDebugInspect;

	/// <summary>Updates the live GPU vector map's cell palette texture instantaneously without rebuilding geometry.</summary>
	public void RefreshBaseMapView()
	{
		if (CurrentWorld == null || CurrentWorld.worldData == null || _cachedFilledMesh == null)
			return;

		EnsureVectorMapRenderer();
		WorldMapData worldData = CurrentWorld.worldData;
		Color32[] cellColors = WorldMapOverlayRenderer.BuildCellPalette(worldData, MapViewMode, ShouldHidePolarCaps());
		_vectorMapRenderer.UpdatePaletteOnly(worldData.NumCells, cellColors);

		if (RegionalPreview != null && RegionalPreview.IsActive)
		{
			RegionalPreview.RefreshPatchColors(worldData, MapViewMode);
		}
	}

	#region Save / Load Worlds (.pworld)

	public string GetSavedWorldsDirectory()
	{
		string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "SavedWorlds"));
		Directory.CreateDirectory(folder);
		return folder;
	}

	public string[] ListSavedWorldFiles()
	{
		try
		{
			string folder = GetSavedWorldsDirectory();
			string[] files = Directory.GetFiles(folder, "*.pworld");
			Array.Sort(files, (a, b) => File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));
			return files;
		}
		catch
		{
			return Array.Empty<string>();
		}
	}

	public string SaveCurrentWorldToFile(string customName = null)
	{
		if (CurrentWorld == null || CurrentWorld.worldData == null)
			return null;

		string raw = string.IsNullOrWhiteSpace(customName)
			? (string.IsNullOrWhiteSpace(SeedString) ? "World" : SeedString.Trim())
			: customName.Trim();

		char[] invalid = Path.GetInvalidFileNameChars();
		var safeChars = new char[raw.Length];
		for (int i = 0; i < raw.Length; i++)
		{
			char ch = raw[i];
			safeChars[i] = (ch == ' ' || Array.IndexOf(invalid, ch) >= 0) ? '_' : ch;
		}

		string folder = GetSavedWorldsDirectory();
		string fileName = $"{new string(safeChars)}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.pworld";
		string fullPath = Path.Combine(folder, fileName);

		var sw = Stopwatch.StartNew();
		WorldMapSerializer.SaveToFile(fullPath, CurrentWorld.worldData, SeedString);
		sw.Stop();

		Debug.Log($"[WorldGenerator] Saved world ({CurrentWorld.worldData.NumCells:N0} cells) to {fullPath} in {sw.ElapsedMilliseconds} ms.");
		return fullPath;
	}

	public bool LoadWorldFromFile(string filePath)
	{
		if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
			return false;

		try
		{
			CloseRegionalPreview();
			ClearSelection();
			EditEngine.ClearHistory();

			var sw = Stopwatch.StartNew();
			WorldMapData loaded = WorldMapSerializer.LoadFromFile(filePath, out string seedLabel);
			DualMesh mesh = loaded.Mesh;
			WorldGenerationConfig cfg = loaded.Config;

			if (CurrentWorld == null)
				CurrentWorld = new World();

			int mapWidth = Mathf.Max(256, (int)cfg.WorldWidth);
			int mapHeight = Mathf.Max(256, (int)cfg.WorldHeight);
			_lastRenderSize = new Vector2Int(mapWidth, mapHeight);
			if (mapDisplay != null)
				mapDisplay.UpdateMapDisplayRatio(mapWidth, mapHeight);

			EnsureVectorMapRenderer();
			if (_cachedFilledMesh != null) Destroy(_cachedFilledMesh);
			_cachedFilledMesh = DualMeshUnityMeshBuilder.BuildVoronoiFilledMesh(mesh, ProjectionMode, duplicateSeamCells: mesh.IsCylindrical);
			_vectorMapRenderer.SetProjectionMode(ProjectionMode);

			SeedString = string.IsNullOrWhiteSpace(seedLabel) ? Path.GetFileNameWithoutExtension(filePath) : seedLabel;
			Preset = cfg.Preset;
			TargetNumberOfCells = cfg.TargetNumCells;
			NumberOfTectonicPlates = cfg.NumTectonicPlates;
			NumberOfContinents = cfg.NumContinents;
			WorldLandmassPercentage = cfg.LandToWaterRatio;
			CoastlineRoughness = cfg.CoastlineRoughness;
			IslandArcStrength = cfg.IslandArcStrength;
			RainfallIntensity = cfg.RainfallIntensity;
			FluvialErosionStrength = cfg.FluvialErosionStrength;
			GlaciationIntensity = cfg.GlaciationIntensity;
			ArchipelagoDensity = cfg.ArchipelagoDensity;
			ImpactCraterFrequency = cfg.ImpactCraterFrequency;
			IncludeFantasyResources = cfg.IncludeFantasyResources;
			TargetLandProvinces = cfg.TargetLandProvinces;
			NumCivilizations = cfg.NumCivilizations;
			ConsolidatePolarCaps = cfg.ConsolidatePolarCaps;
			PolarCordonLatitude = cfg.PolarCordonLatitude;

			CurrentWorld.worldData = loaded;
			sw.Stop();
			LastGenerationMs = sw.ElapsedMilliseconds;

			Color32[] cellColors = WorldMapOverlayRenderer.BuildCellPalette(loaded, MapViewMode, ShouldHidePolarCaps());
			_vectorMapRenderer.SetBaseMeshAndPalette(mesh, _cachedFilledMesh, cellColors);
			_vectorMapRenderer.SetOverlays(loaded, OverlayOptions);

			Debug.Log($"[WorldGenerator] Loaded world '{SeedString}' ({mesh.NumCells:N0} cells) from {filePath} in {LastGenerationMs} ms.");
			WorldEvents.BroadcastWorldMapGenerationFinished();
			return true;
		}
		catch (Exception ex)
		{
			Debug.LogError($"[WorldGenerator] Failed to load .pworld file '{filePath}': {ex.Message}");
			return false;
		}
	}

	#endregion

	#region Interactive Map Sculpting & Regional 3D / Flat Preview

	public void BeginBrushStroke()
	{
		EditEngine.BeginStroke();
	}

	public int ApplyBrushAtCell(int cellId)
	{
		if (CurrentWorld == null || CurrentWorld.worldData == null) return 0;
		int modified = EditEngine.ApplyBrush(CurrentWorld.worldData, cellId, BrushSettings);
		if (modified > 0)
		{
			RefreshBaseMapView();
		}
		return modified;
	}

	public void EndBrushStroke()
	{
		if (EditEngine.EndStroke())
		{
			RefreshOverlays();
		}
	}

	public bool UndoMapEdit()
	{
		if (CurrentWorld == null || CurrentWorld.worldData == null) return false;
		if (!EditEngine.Undo(CurrentWorld.worldData)) return false;
		RefreshBaseMapView();
		RefreshOverlays();
		return true;
	}

	public bool RedoMapEdit()
	{
		if (CurrentWorld == null || CurrentWorld.worldData == null) return false;
		if (!EditEngine.Redo(CurrentWorld.worldData)) return false;
		RefreshBaseMapView();
		RefreshOverlays();
		return true;
	}

	public void RecomputeGeographyAfterEdits()
	{
		if (CurrentWorld == null || CurrentWorld.worldData == null) return;
		var sw = Stopwatch.StartNew();
		EditEngine.RecomputeGeography(CurrentWorld.worldData, preserveManualBiomes: true);
		sw.Stop();
		LastGenerationMs = sw.ElapsedMilliseconds;

		RefreshBaseMapView();
		RefreshOverlays();
		WorldEvents.BroadcastWorldMapGenerationFinished();
		if (SelectedCellId >= 0)
			WorldEvents.BroadcastMapCellSelected(SelectedCellId);
		Debug.Log($"[WorldGenerator] Re-simulated coastlines, rivers, biomes & provinces after manual edits in {sw.ElapsedMilliseconds} ms.");
	}

	private void EnsureRegionalPreview()
	{
		if (RegionalPreview != null) return;
		RegionalPreview = FindAnyObjectByType<RegionalMapPreviewController>();
		if (RegionalPreview == null)
		{
			var go = new GameObject("RegionalMapPreviewController");
			RegionalPreview = go.AddComponent<RegionalMapPreviewController>();
		}
	}

	public void OpenRegionalPreview(int centerCellId, bool startIn3D = true, float angularRadiusDeg = 18f)
	{
		if (CurrentWorld == null || CurrentWorld.worldData == null) return;
		EnsureRegionalPreview();

		int targetCell = centerCellId;
		if (targetCell < 0 || targetCell >= CurrentWorld.worldData.NumCells)
		{
			targetCell = SelectedCellId >= 0 ? SelectedCellId : FindBestMountainRegionCenter(CurrentWorld.worldData);
		}

		// Close sculpting brush while inspecting regional 3D view
		RegionalPreview.OpenRegion(CurrentWorld.worldData, targetCell, startIn3D, angularRadiusDeg, MapViewMode);
		OnRegionalPreviewToggled?.Invoke(true);
	}

	public void CloseRegionalPreview()
	{
		if (RegionalPreview == null || !RegionalPreview.IsActive) return;
		RegionalPreview.CloseRegion();
		OnRegionalPreviewToggled?.Invoke(false);
	}

	private static int FindBestMountainRegionCenter(WorldMapData data)
	{
		int bestCell = 0;
		float bestScore = -10f;
		for (int c = 0; c < data.NumCells; c++)
		{
			if (!data.CellIsLand[c] || data.CellIsPolarCordoned[c]) continue;
			float score = data.CellElevation[c] + (data.CellCoastDistance[c] <= 4 ? 0.15f : 0f);
			if (score > bestScore)
			{
				bestScore = score;
				bestCell = c;
			}
		}
		return bestCell;
	}

	#endregion

	/// <summary>Rebuilds the live GPU vector overlays (boundaries, arrows, ancient sutures, hotspots, wireframe).</summary>
	public void RefreshOverlays()
	{
		if (CurrentWorld == null || CurrentWorld.worldData == null)
			return;

		EnsureVectorMapRenderer();
		if (SelectedCellId >= 0 && SelectedCellId < CurrentWorld.worldData.NumCells &&
		    CurrentWorld.worldData.CellIsPolarCordoned[SelectedCellId] && ShouldHidePolarCaps())
		{
			ClearSelection();
		}
		_vectorMapRenderer.SetOverlays(CurrentWorld.worldData, OverlayOptions);
	}

	/// <summary>
	/// Captures the entire full-globe vector map (cleanly excluding HUD panels) to a high-resolution PNG
	/// named after the current seed and local date-time under the project's Screenshots folder.
	/// </summary>
	public string SaveFullMapScreenshot(int widthPx = 4096, int heightPx = 2048)
	{
		if (CurrentWorld == null || CurrentWorld.worldData == null || _vectorMapRenderer == null)
			return null;

		string rawSeed = string.IsNullOrWhiteSpace(SeedString) ? "World" : SeedString.Trim();
		char[] invalid = Path.GetInvalidFileNameChars();
		var safeChars = new char[rawSeed.Length];
		for (int i = 0; i < rawSeed.Length; i++)
		{
			char ch = rawSeed[i];
			bool bad = ch == ' ' || Array.IndexOf(invalid, ch) >= 0;
			safeChars[i] = bad ? '_' : ch;
		}
		string safeSeed = new string(safeChars);
		string timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
		string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Screenshots"));
		Directory.CreateDirectory(folder);

		string fileName = $"{safeSeed}_{timestamp}.png";
		string fullPath = Path.Combine(folder, fileName);
		if (File.Exists(fullPath))
		{
			fileName = $"{safeSeed}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.png";
			fullPath = Path.Combine(folder, fileName);
		}

		bool ok = _vectorMapRenderer.CaptureFullMapToPng(fullPath, widthPx, heightPx, includeSelection: false);
		if (!ok) return null;

		try
		{
			string sidecarPath = Path.ChangeExtension(fullPath, ".txt");
			File.WriteAllText(sidecarPath, BuildWorldSummaryReport(CurrentWorld.worldData, CurrentWorld.worldData.Config, "Vector4K", fileName));
		}
		catch (Exception ex)
		{
			Debug.LogWarning($"[WorldGenerator] Could not write screenshot metadata sidecar: {ex.Message}");
		}

		Debug.Log($"[WorldGenerator] Saved full-map screenshot ({widthPx}x{heightPx}) to: {fullPath}");
		return fullPath;
	}

	private void AppendGenerationLog(WorldMapData worldData, WorldGenerationConfig config, string triangulatorName)
	{
		try
		{
			string logFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
			Directory.CreateDirectory(logFolder);
			string logPath = Path.Combine(logFolder, "WorldGenLog.txt");
			string report = BuildWorldSummaryReport(worldData, config, triangulatorName, screenshotFile: null);
			File.AppendAllText(logPath, report + Environment.NewLine);
		}
		catch (Exception ex)
		{
			Debug.LogWarning($"[WorldGenerator] Could not write generation log: {ex.Message}");
		}
	}

	private string BuildWorldSummaryReport(WorldMapData data, WorldGenerationConfig cfg, string triangulatorName, string screenshotFile)
	{
		var sb = new StringBuilder(1024);
		sb.AppendLine("========================================================================");
		sb.AppendLine($"Timestamp   : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
		sb.AppendLine($"Seed        : \"{SeedString}\" (hash={cfg.Seed}) | Preset: {cfg.Preset} | View: {MapViewMode} | Projection: {ProjectionMode}");
		if (!string.IsNullOrEmpty(screenshotFile))
			sb.AppendLine($"Screenshot  : {screenshotFile}");
		sb.AppendLine($"Settings    : Cells={cfg.TargetNumCells:N0} (actual={data.NumCells:N0}) | Size={cfg.WorldWidth:F0}x{cfg.WorldHeight:F0} | WrapX={cfg.CylindricalWrapX} | Layout={cfg.SiteLayout} | Lloyd={cfg.LloydRelaxationIterations}");
		sb.AppendLine($"Tectonics   : Plates={cfg.NumTectonicPlates} | Continents={cfg.NumContinents} | LandTarget={cfg.LandToWaterRatio * 100f:F0}% | Roughness={cfg.CoastlineRoughness * 100f:F0}% | IslandArcs={cfg.IslandArcStrength * 100f:F0}%");
		sb.AppendLine($"Climate     : Rainfall={cfg.RainfallIntensity * 100f:F0}% | Erosion={cfg.FluvialErosionStrength * 100f:F0}% | Glaciation={cfg.GlaciationIntensity * 100f:F0}% | Archipelagos={cfg.ArchipelagoDensity * 100f:F0}% | Craters={cfg.ImpactCraterFrequency * 100f:F0}% | FantasyOres={cfg.IncludeFantasyResources}");
		sb.AppendLine($"Performance : {LastGenerationMs} ms ({triangulatorName})");

		int maxPlate = 0, minPlate = int.MaxValue;
		int majorP = 0, minorP = 0, microP = 0;
		for (int p = 0; p < data.NumPlates; p++)
		{
			int cc = data.Plates[p].CellCount;
			if (cc > maxPlate) maxPlate = cc;
			if (cc < minPlate) minPlate = cc;
			if (data.Plates[p].SizeTier == PlateSizeTier.Major) majorP++;
			else if (data.Plates[p].SizeTier == PlateSizeTier.Minor) minorP++;
			else microP++;
		}

		int subEdges = 0, collEdges = 0, ridgeEdges = 0, riftEdges = 0, transEdges = 0;
		for (int e = 0; e < data.NumEdges; e++)
		{
			switch (data.EdgePlateBoundary[e])
			{
				case PlateBoundaryType.ConvergentCollision: collEdges++; break;
				case PlateBoundaryType.ConvergentSubduction:
				case PlateBoundaryType.ConvergentOceanicArc: subEdges++; break;
				case PlateBoundaryType.DivergentRidge: ridgeEdges++; break;
				case PlateBoundaryType.DivergentRift: riftEdges++; break;
				case PlateBoundaryType.Transform: transEdges++; break;
			}
		}

		sb.AppendLine($"Geography   : Land={data.ComputeActualLandFraction() * 100f:F1}% | Continents={data.NumContinents} | MajIslands={data.NumMajorIslands} | SmallIslands={data.NumSmallIslands} | MicroIslands={data.NumMicroIslands:N0} | Lakes={data.NumLakes} | Rivers={data.NumMajorRiverEdges:N0} major + {data.NumMinorRiverEdges:N0} minor | Deltas={data.NumDeltaMouths} | Wetlands={data.NumWetlandCells:N0} | Watersheds={data.NumWatersheds:N0}");
		sb.AppendLine($"Geology     : Craters={data.NumImpactCraters} | Volcanoes={data.NumVolcanoes} | Deposits={data.NumResourceDeposits}");
		sb.AppendLine($"Political   : Provinces={data.NumLandProvinces} land + {data.NumSeaZones} sea | States={data.NumStates} | Regions={data.NumRegions} | Realms={data.NumRealms} | Straits={data.NumStraits}");
		sb.AppendLine($"Plate Stats : Tiers(Maj/Min/Mic)={majorP}/{minorP}/{microP} | SizeRange={minPlate}..{maxPlate} ({(minPlate > 0 ? (float)maxPlate / minPlate : 0f):F1}x)");
		sb.AppendLine($"Boundaries  : Collision={collEdges} | Subduction={subEdges} | Ridge={ridgeEdges} | Rift={riftEdges} | Transform={transEdges}");

		var biomeCounts = new int[16];
		int landCells = 0;
		int seaIceCells = 0;
		for (int c = 0; c < data.NumCells; c++)
		{
			if (data.CellIsLand[c])
			{
				landCells++;
				byte b = data.CellBiomeId[c];
				if (b < biomeCounts.Length) biomeCounts[b]++;
			}
			else if (data.CellModernIce[c] >= 0.35f)
			{
				seaIceCells++;
			}
		}

		sb.Append($"Biomes (%L) : ");
		bool first = true;
		for (int b = 1; b <= (int)BiomeType.Wetland; b++)
		{
			if (biomeCounts[b] <= 0) continue;
			if (!first) sb.Append(", ");
			first = false;
			sb.Append($"{(BiomeType)b}={100f * biomeCounts[b] / Math.Max(1, landCells):F1}%");
		}
		sb.AppendLine($" | PolarSeaIce={seaIceCells:N0} ocean cells");
		return sb.ToString();
	}

	/// <summary>Selects a cell, renders crisp vector highlights for the cell + its neighbors, and notifies the Cell Inspector UI.</summary>
	public void SelectCell(int cellId)
	{
		if (CurrentWorld == null || CurrentWorld.worldData == null || cellId < 0 || cellId >= CurrentWorld.worldData.NumCells)
		{
			ClearSelection();
			return;
		}

		// Cordoned polar cap cells are unclickable by default unless Polar Debug Inspect is enabled
		if (CurrentWorld.worldData.CellIsPolarCordoned[cellId] && ShouldHidePolarCaps())
		{
			return;
		}

		SelectedCellId = cellId;
		EnsureVectorMapRenderer();
		_vectorMapRenderer.SetSelection(CurrentWorld.worldData, cellId);
		WorldEvents.BroadcastMapCellSelected(cellId);
	}

	public void ClearSelection()
	{
		SelectedCellId = -1;
		if (_vectorMapRenderer != null)
		{
			_vectorMapRenderer.SetSelection(null, -1);
		}
		ResetRtx(_selectionRT);
		_selectionRT = null;
		ResetRtx(_overlayRT);
		_overlayRT = null;

		WorldEvents.BroadcastMapCellSelected(-1);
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
		double px = uv.x * mesh.WorldWidth;
		double py = uv.y * mesh.WorldHeight;
		if (!MapProjection.Inverse2D(px, py, mesh.WorldWidth, mesh.WorldHeight, ProjectionMode, out Point2D mapPt))
			return -1;

		return mesh.FindNearestCell(mapPt);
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
