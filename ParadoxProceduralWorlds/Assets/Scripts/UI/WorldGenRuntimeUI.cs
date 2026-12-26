using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ProceduralWorldGen.DualMesh;
using ProceduralWorldGen.Simulation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Self-contained Play-Mode HUD providing:
/// - Left Panel: World preset dropdown (starting with EarthLike), cell count slider (10k-100k, default 50k),
///   tectonic plates slider (12-20, default 16 for EarthLike), continents slider (default 7 with Eurasia ~50%),
///   land ratio, seed controls, base map view selector, stackable overlay toggles (terrain relief, color-coded
///   plate boundaries, plate direction arrows, ancient craton sutures, volcanic hotspots, wireframe), legend,
///   and Generate / Fit Map buttons.
/// - Right Panel: Cell Debug Inspector showing Cell ID, crust type, elevation, plate velocity &amp; boundary info,
///   ancient orogeny, hotspot intensity, and clickable Neighbor Cell buttons.
/// </summary>
#if UNITY_6000_7_OR_NEWER
[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
public class WorldGenRuntimeUI : MonoBehaviour
{
    private Font _font;
    private Canvas _canvas;

    // Left settings panel controls
    private RectTransform _settingsPanelRect;
    private GameObject _settingsScrollRoot;
    private ScrollRect _settingsScrollRect;
    private GameObject _settingsBody;
    private GameObject _settingsFooter;
    private Text _collapseBtnText;
    private Dropdown _presetDropdown;
    private Slider _cellCountSlider;
    private Text _cellCountValueText;
    private Slider _platesSlider;
    private Text _platesValueText;
    private Slider _continentsSlider;
    private Text _continentsValueText;
    private Slider _landRatioSlider;
    private Text _landRatioValueText;
    private Slider _roughnessSlider;
    private Text _roughnessValueText;
    private Slider _islandArcsSlider;
    private Text _islandArcsValueText;
    private Slider _rainfallSlider;
    private Text _rainfallValueText;
    private Slider _erosionSlider;
    private Text _erosionValueText;
    private Slider _glaciationSlider;
    private Text _glaciationValueText;
    private Slider _archipelagoSlider;
    private Text _archipelagoValueText;
    private Slider _craterSlider;
    private Text _craterValueText;
    private Slider _provincesSlider;
    private Text _provincesValueText;
    private Slider _realmsSlider;
    private Text _realmsValueText;
    private Slider _polarCordonSlider;
    private Text _polarCordonValueText;
    private Toggle _toggleFantasyOres;
    private InputField _seedInput;
    private Dropdown _projectionDropdown;
    private Dropdown _viewModeDropdown;
    private Toggle _toggleHidePolarCaps;
    private Toggle _togglePolarDebug;
    private Toggle _toggleCoastlines;
    private Toggle _toggleMicroIslands;
    private Toggle _toggleRivers;
    private Toggle _toggleMinorRivers;
    private Toggle _toggleStraits;
    private Toggle _togglePoliticalBorders;
    private Toggle _toggleMapLabels;
    private Toggle _toggleBoundaries;
    private Toggle _toggleArrows;
    private Toggle _toggleAncient;
    private Toggle _toggleHotspots;
    private Toggle _toggleCraters;
    private Toggle _toggleVolcanoes;
    private Toggle _toggleResources;
    private Toggle _toggleOceanCurrents;
    private Toggle _toggleWinds;
    private Toggle _toggleWireframe;
    private Text _statsText;

    // Save/Load, Map Sculpting & Regional 3D Preview controls
    private Dropdown _savedWorldsDropdown;
    private string[] _savedWorldPaths = Array.Empty<string>();
    private Dropdown _brushToolDropdown;
    private Slider _brushRadiusSlider;
    private Text _brushRadiusValueText;
    private Slider _brushStrengthSlider;
    private Text _brushStrengthValueText;
    private Dropdown _brushBiomeDropdown;
    private Text _brushHintText;

    private GameObject _regionalPanel;
    private Text _regionalHeaderText;
    private Text _regionalInfoText;
    private Slider _regRadiusSlider;
    private Text _regRadiusValText;
    private Slider _regErosionSlider;
    private Text _regErosionValText;
    private Slider _regGullyScaleSlider;
    private Text _regGullyScaleValText;
    private Slider _regDetailSlider;
    private Text _regDetailValText;
    private Slider _regRoundingSlider;
    private Text _regRoundingValText;
    private Slider _regHeightSlider;
    private Text _regHeightValText;
    private Slider _regSunSlider;
    private Text _regSunValText;

    private static readonly BiomeType[] PaintableBiomes =
    {
        BiomeType.TemperateForest,
        BiomeType.TemperateGrassland,
        BiomeType.TemperateRainforest,
        BiomeType.BorealForest,
        BiomeType.Tundra,
        BiomeType.IceCap,
        BiomeType.Mediterranean,
        BiomeType.Desert,
        BiomeType.Savanna,
        BiomeType.TropicalDryForest,
        BiomeType.TropicalRainforest,
        BiomeType.ColdSteppe,
        BiomeType.AlpineMountain,
        BiomeType.Wetland
    };

    private BeaverLoadingOverlay _loadingOverlay;
    private WorldMapLabelManager _labelManager;

    // Right cell debug inspector controls
    private GameObject _inspectorPanel;
    private Text _inspectorHeader;
    private Text _inspectorBody;
    private Transform _neighborButtonsRoot;
    private readonly List<GameObject> _spawnedNeighborButtons = new List<GameObject>();

    private bool _suppressCallbacks;

    // Theme colors
    private static readonly Color PanelBg = new Color(0.09f, 0.11f, 0.15f, 0.92f);
    private static readonly Color HeaderBg = new Color(0.14f, 0.18f, 0.25f, 0.98f);
    private static readonly Color ControlBg = new Color(0.18f, 0.22f, 0.30f, 1.0f);
    private static readonly Color AccentBtn = new Color(0.20f, 0.50f, 0.78f, 1.0f);
    private static readonly Color SecondaryBtn = new Color(0.25f, 0.30f, 0.38f, 1.0f);
    private static readonly Color TextLight = new Color(0.93f, 0.95f, 0.98f, 1.0f);
    private static readonly Color TextMuted = new Color(0.70f, 0.76f, 0.84f, 1.0f);

    private void OnEnable()
    {
        WorldEvents.OnWorldGenerationStarted += HandleGenerationStarted;
        WorldEvents.OnWorldGenerationProgress += HandleGenerationProgress;
        WorldEvents.OnWorldMapGenerationFinished += HandleWorldGenerated;
        WorldEvents.OnMapCellSelected += HandleCellSelected;
    }

    private void OnDisable()
    {
        WorldEvents.OnWorldGenerationStarted -= HandleGenerationStarted;
        WorldEvents.OnWorldGenerationProgress -= HandleGenerationProgress;
        WorldEvents.OnWorldMapGenerationFinished -= HandleWorldGenerated;
        WorldEvents.OnMapCellSelected -= HandleCellSelected;
    }

    private void Start()
    {
        // Hide the legacy empty CellDebugMenu stub in TestScene if present
        var legacyStub = FindAnyObjectByType<CellMapDebugMenu>();
        if (legacyStub != null)
            legacyStub.gameObject.SetActive(false);

        EnsureEventSystem();
        _font = LoadUIFont();

        BuildCanvas();
        BuildSettingsPanel();
        BuildCellInspectorPanel();
        BuildRegionalPreviewPanel();

        _loadingOverlay = gameObject.AddComponent<BeaverLoadingOverlay>();
        _loadingOverlay.BuildUI(_canvas.transform, _font);

        _labelManager = gameObject.AddComponent<WorldMapLabelManager>();
        _labelManager.Initialize(_canvas.transform, _font);

        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg != null)
            wg.OnRegionalPreviewToggled += HandleRegionalPreviewToggled;

        RefreshSavedWorldsDropdown();
        SyncControlsFromWorldGenerator();
    }

    private void OnDestroy()
    {
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg != null)
            wg.OnRegionalPreviewToggled -= HandleRegionalPreviewToggled;
    }

    private static void EnsureEventSystem()
    {
        if (EventSystem.current == null && FindAnyObjectByType<EventSystem>() == null)
        {
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
        }
    }

    private static Font LoadUIFont()
    {
        Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (f == null)
            f = Font.CreateDynamicFontFromOSFont("Segoe UI", 14);
        if (f == null)
            f = Font.CreateDynamicFontFromOSFont("Arial", 14);
        return f;
    }

    private void BuildCanvas()
    {
        var canvasGo = new GameObject("WorldGenHUDCanvas");
        canvasGo.transform.SetParent(transform, false);

        _canvas = canvasGo.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 50;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        canvasGo.AddComponent<GraphicRaycaster>();
    }

    #region Left Panel: Map Settings & Overlays

    private void BuildSettingsPanel()
    {
        GameObject panel = CreatePanel(_canvas.transform, "MapSettingsPanel", PanelBg);
        _settingsPanelRect = panel.GetComponent<RectTransform>();
        ApplySettingsPanelLayout(expanded: true);

        var vlg = panel.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(10, 10, 7, 8);
        vlg.spacing = 6f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        // Title bar with Main Menu & collapse toggle
        GameObject header = CreateHorizontalRow(panel.transform, "Header", 28f, HeaderBg, new RectOffset(8, 6, 3, 3));
        CreateLabel(header.transform, "World Generator", 14, FontStyle.Bold, TextLight, flexWidth: 1f);
        CreateButton(header.transform, "Menu", SecondaryBtn, 52f, 22f, () => SceneManager.LoadScene("MainMenu"));
        Button collapseBtn = CreateButton(header.transform, "Hide", SecondaryBtn, 50f, 22f, ToggleSettingsCollapsed);
        _collapseBtnText = collapseBtn.GetComponentInChildren<Text>();

        // Collapsible scrollable body (stretches to exact remaining screen height on any resolution/aspect ratio)
        _settingsScrollRoot = new GameObject("SettingsScrollArea", typeof(RectTransform));
        _settingsScrollRoot.transform.SetParent(panel.transform, false);
        var scrollBg = _settingsScrollRoot.AddComponent<Image>();
        scrollBg.color = new Color(0f, 0f, 0f, 0f);
        scrollBg.raycastTarget = true;

        var scrollLe = _settingsScrollRoot.AddComponent<LayoutElement>();
        scrollLe.minHeight = 0f;
        scrollLe.flexibleHeight = 1f;

        _settingsScrollRect = _settingsScrollRoot.AddComponent<ScrollRect>();
        _settingsScrollRect.horizontal = false;
        _settingsScrollRect.vertical = true;
        _settingsScrollRect.movementType = ScrollRect.MovementType.Clamped;
        _settingsScrollRect.inertia = true;
        _settingsScrollRect.decelerationRate = 0.135f;
        _settingsScrollRect.scrollSensitivity = 38f;

        var viewportGo = new GameObject("Viewport", typeof(RectTransform));
        viewportGo.transform.SetParent(_settingsScrollRoot.transform, false);
        var vpImg = viewportGo.AddComponent<Image>();
        vpImg.color = new Color(0f, 0f, 0f, 0f);
        vpImg.raycastTarget = true;
        viewportGo.AddComponent<RectMask2D>();
        var vpRt = viewportGo.GetComponent<RectTransform>();
        vpRt.anchorMin = Vector2.zero;
        vpRt.anchorMax = Vector2.one;
        vpRt.offsetMin = Vector2.zero;
        vpRt.offsetMax = new Vector2(-14f, 0f);
        _settingsScrollRect.viewport = vpRt;

        _settingsBody = new GameObject("SettingsBody", typeof(RectTransform));
        _settingsBody.transform.SetParent(viewportGo.transform, false);
        var bodyRt = _settingsBody.GetComponent<RectTransform>();
        bodyRt.anchorMin = new Vector2(0f, 1f);
        bodyRt.anchorMax = new Vector2(1f, 1f);
        bodyRt.pivot = new Vector2(0.5f, 1f);
        bodyRt.anchoredPosition = Vector2.zero;
        bodyRt.sizeDelta = Vector2.zero;

        var bodyVlg = _settingsBody.AddComponent<VerticalLayoutGroup>();
        bodyVlg.padding = new RectOffset(0, 4, 2, 8);
        bodyVlg.spacing = 4f;
        bodyVlg.childControlWidth = true;
        bodyVlg.childControlHeight = true;
        bodyVlg.childForceExpandWidth = true;
        bodyVlg.childForceExpandHeight = false;

        var bodyCsf = _settingsBody.AddComponent<ContentSizeFitter>();
        bodyCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        _settingsScrollRect.content = bodyRt;

        // Visible vertical scrollbar pinned along the right edge of SettingsScrollArea
        Scrollbar scrollbar = CreateVerticalScrollbar(_settingsScrollRoot.transform, "SettingsScrollbar", width: 10f);
        _settingsScrollRect.verticalScrollbar = scrollbar;
        _settingsScrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
        _settingsScrollRect.verticalScrollbarSpacing = 4f;

        // Preset dropdown
        _presetDropdown = CreateLabeledDropdown(
            _settingsBody.transform,
            "Preset",
            new[] { "EarthLike", "Pangaea", "TwinContinents", "Archipelago", "Custom" },
            OnPresetChanged);

        // Cell count slider: 10,000 - 100,000, default 50,000
        (_cellCountSlider, _cellCountValueText) = CreateLabeledSlider(
            _settingsBody.transform, "Cells", 10000f, 100000f, 50000f, wholeNumbers: true,
            val =>
            {
                int snapped = Mathf.RoundToInt(val / 1000f) * 1000;
                _cellCountValueText.text = $"{snapped:N0}";
            });

        // Tectonic plates slider: 12-20 default 16 for EarthLike
        (_platesSlider, _platesValueText) = CreateLabeledSlider(
            _settingsBody.transform, "Tectonic Plates", 12f, 20f, 16f, wholeNumbers: true,
            val => _platesValueText.text = $"{Mathf.RoundToInt(val)}");

        // Continents slider: default 7 (Eurasia ~50% + decreasing)
        (_continentsSlider, _continentsValueText) = CreateLabeledSlider(
            _settingsBody.transform, "Continents", 1f, 14f, 7f, wholeNumbers: true,
            val => _continentsValueText.text = $"{Mathf.RoundToInt(val)}");

        // Land ratio slider
        (_landRatioSlider, _landRatioValueText) = CreateLabeledSlider(
            _settingsBody.transform, "Landmass %", 10f, 70f, 30f, wholeNumbers: true,
            val => _landRatioValueText.text = $"{Mathf.RoundToInt(val)}%");

        // Coastline roughness / domain warp slider
        (_roughnessSlider, _roughnessValueText) = CreateLabeledSlider(
            _settingsBody.transform, "Coast Roughness", 10f, 100f, 68f, wholeNumbers: true,
            val => _roughnessValueText.text = $"{Mathf.RoundToInt(val)}%");

        // Volcanic island arcs slider
        (_islandArcsSlider, _islandArcsValueText) = CreateLabeledSlider(
            _settingsBody.transform, "Island Arcs", 0f, 100f, 75f, wholeNumbers: true,
            val => _islandArcsValueText.text = $"{Mathf.RoundToInt(val)}%");

        // Rainfall / Moisture slider
        (_rainfallSlider, _rainfallValueText) = CreateLabeledSlider(
            _settingsBody.transform, "Rainfall", 0f, 100f, 68f, wholeNumbers: true,
            val => _rainfallValueText.text = $"{Mathf.RoundToInt(val)}%");

        // Fluvial Erosion slider
        (_erosionSlider, _erosionValueText) = CreateLabeledSlider(
            _settingsBody.transform, "Fluvial Erosion", 0f, 100f, 60f, wholeNumbers: true,
            val => _erosionValueText.text = $"{Mathf.RoundToInt(val)}%");

        // Glaciation / Fjords slider
        (_glaciationSlider, _glaciationValueText) = CreateLabeledSlider(
            _settingsBody.transform, "Glaciation & Fjords", 0f, 100f, 62f, wholeNumbers: true,
            val => _glaciationValueText.text = $"{Mathf.RoundToInt(val)}%");

        // Sub-cell micro-island archipelagos slider
        (_archipelagoSlider, _archipelagoValueText) = CreateLabeledSlider(
            _settingsBody.transform, "Archipelagos", 0f, 100f, 72f, wholeNumbers: true,
            val => _archipelagoValueText.text = $"{Mathf.RoundToInt(val)}%");

        // Meteoric impact crater frequency slider
        (_craterSlider, _craterValueText) = CreateLabeledSlider(
            _settingsBody.transform, "Impact Craters", 0f, 100f, 55f, wholeNumbers: true,
            val => _craterValueText.text = $"{Mathf.RoundToInt(val)}%");

        // Natural-border Provinces target slider
        (_provincesSlider, _provincesValueText) = CreateLabeledSlider(
            _settingsBody.transform, "Land Provinces", 80f, 800f, 320f, wholeNumbers: true,
            val =>
            {
                int snapped = Mathf.RoundToInt(val / 20f) * 20;
                _provincesValueText.text = $"{snapped}";
            });

        // Civilizations slider (default 0 = pure physical geography; opt-in when exploring realms)
        (_realmsSlider, _realmsValueText) = CreateLabeledSlider(
            _settingsBody.transform, "Civilizations (Optional)", 0f, 36f, 0f, wholeNumbers: true,
            val => _realmsValueText.text = $"{Mathf.RoundToInt(val)}");

        // Polar Cordon latitude slider (consolidates extreme Arctic/Antarctic cells poleward of this latitude)
        (_polarCordonSlider, _polarCordonValueText) = CreateLabeledSlider(
            _settingsBody.transform, "Polar Cordon Lat", 65f, 86f, 77f, wholeNumbers: true,
            val => _polarCordonValueText.text = $"±{Mathf.RoundToInt(val)}°");

        _toggleFantasyOres = CreateToggle(_settingsBody.transform, "Include Fantasy Ores (Mithril / StarMetal)", false, null);

        // Seed row
        GameObject seedRow = CreateHorizontalRow(_settingsBody.transform, "SeedRow", 24f, Color.clear, new RectOffset(0, 0, 0, 0));
        CreateLabel(seedRow.transform, "Seed", 12, FontStyle.Normal, TextMuted, preferredWidth: 50f);
        _seedInput = CreateInputField(seedRow.transform, "Blayne");
        CreateButton(seedRow.transform, "Rand", SecondaryBtn, 52f, 24f, () =>
        {
            _seedInput.text = $"World-{UnityEngine.Random.Range(1000, 99999)}";
        });

        // Base Map View Mode & Projection Switcher
        CreateSectionHeader(_settingsBody.transform, "Projection, Layers & Overlays");
        _projectionDropdown = CreateLabeledDropdown(
            _settingsBody.transform,
            "Projection",
            new[]
            {
                "Equirectangular (2D)",
                "Equal Earth (Equal-Area)",
                "Goode Homolosine (2D)",
                "3D Interactive Globe"
            },
            OnProjectionChanged);

        _viewModeDropdown = CreateLabeledDropdown(
            _settingsBody.transform,
            "Base Layer",
            new[]
            {
                "Terrain Relief",
                "Biomes",
                "Realms (Civilizations)",
                "Provinces (Counties)",
                "States / Duchies",
                "Regions (Super-Regions)",
                "Soil Fertility",
                "Volcanism",
                "Resources",
                "Rainfall",
                "Glaciation & Fjords",
                "Watersheds",
                "Continents",
                "Tectonic Plates",
                "Crust Type",
                "Ancient Orogeny",
                "Temperature"
            },
            OnViewModeChanged);

        // Stackable Overlay Toggles
        _toggleHidePolarCaps = CreateToggle(_settingsBody.transform, "Consolidate / Hide Polar Caps", true, OnPolarDisplayToggleChanged);
        _togglePolarDebug = CreateToggle(_settingsBody.transform, "Polar Debug (Inspect Polar Cells)", false, OnPolarDisplayToggleChanged);
        _toggleCoastlines = CreateToggle(_settingsBody.transform, "Fractal Coastline Ink", true, OnOverlayToggleChanged);
        _toggleMicroIslands = CreateToggle(_settingsBody.transform, "Sub-Cell Archipelagos & Skerries", true, OnOverlayToggleChanged);
        _toggleRivers = CreateToggle(_settingsBody.transform, "Winding Rivers & Deltas", true, OnOverlayToggleChanged);
        _toggleMinorRivers = CreateToggle(_settingsBody.transform, "Zoom-LOD Tributary Creeks", true, OnOverlayToggleChanged);
        _toggleStraits = CreateToggle(_settingsBody.transform, "Strategic Maritime Straits", true, OnOverlayToggleChanged);
        _togglePoliticalBorders = CreateToggle(_settingsBody.transform, "Political & Province Borders + Capitals", false, OnOverlayToggleChanged);
        _toggleMapLabels = CreateToggle(_settingsBody.transform, "Atlas Map Labels (Zoom-Responsive)", true, OnOverlayToggleChanged);
        _toggleBoundaries = CreateToggle(_settingsBody.transform, "Tectonic Boundaries & Subduction Barbs", true, OnOverlayToggleChanged);
        _toggleArrows = CreateToggle(_settingsBody.transform, "Plate Direction Arrows (Euler Rotation)", true, OnOverlayToggleChanged);
        _toggleAncient = CreateToggle(_settingsBody.transform, "Ancient Orogeny Sutures (Cratons)", true, OnOverlayToggleChanged);
        _toggleHotspots = CreateToggle(_settingsBody.transform, "Hotspots & Volcanic Island Chains", true, OnOverlayToggleChanged);
        _toggleCraters = CreateToggle(_settingsBody.transform, "Meteoric Impact Crater Rings", true, OnOverlayToggleChanged);
        _toggleVolcanoes = CreateToggle(_settingsBody.transform, "Volcanoes, Calderas & Kimberlites", false, OnOverlayToggleChanged);
        _toggleResources = CreateToggle(_settingsBody.transform, "Resource & Fauna Deposit Icons", false, OnOverlayToggleChanged);
        _toggleOceanCurrents = CreateToggle(_settingsBody.transform, "Ocean Currents (Warm / Cold Gyres)", false, OnOverlayToggleChanged);
        _toggleWinds = CreateToggle(_settingsBody.transform, "Prevailing Planetary Wind Belts", false, OnOverlayToggleChanged);
        _toggleWireframe = CreateToggle(_settingsBody.transform, "Voronoi Cell Wireframe", false, OnOverlayToggleChanged);

        // Bold Color-Coded Boundary & Feature Legend
        BuildLegend(_settingsBody.transform);

        // Interactive Map Sculpting & Painting Tools
        CreateSectionHeader(_settingsBody.transform, "Map Sculpting & Painting");
        _brushToolDropdown = CreateLabeledDropdown(
            _settingsBody.transform,
            "Brush Tool",
            new[]
            {
                "Inspect (Off)",
                "Raise Terrain",
                "Lower Terrain",
                "Smooth Terrain",
                "Paint Land",
                "Paint Ocean / Strait",
                "Paint Mountains",
                "Paint Biome"
            },
            OnBrushToolChanged);

        (_brushRadiusSlider, _brushRadiusValueText) = CreateLabeledSlider(
            _settingsBody.transform, "Brush Radius", 10f, 140f, 48f, wholeNumbers: true,
            val =>
            {
                _brushRadiusValueText.text = $"{Mathf.RoundToInt(val)}";
                SyncBrushSettingsToWorldGenerator();
            });

        (_brushStrengthSlider, _brushStrengthValueText) = CreateLabeledSlider(
            _settingsBody.transform, "Brush Strength", 10f, 100f, 35f, wholeNumbers: true,
            val =>
            {
                _brushStrengthValueText.text = $"{Mathf.RoundToInt(val)}%";
                SyncBrushSettingsToWorldGenerator();
            });

        var biomeNames = new string[PaintableBiomes.Length];
        for (int i = 0; i < PaintableBiomes.Length; i++) biomeNames[i] = PaintableBiomes[i].ToString();
        _brushBiomeDropdown = CreateLabeledDropdown(
            _settingsBody.transform,
            "Biome Brush",
            biomeNames,
            _ => SyncBrushSettingsToWorldGenerator());

        GameObject editBtnRow = CreateHorizontalRow(_settingsBody.transform, "EditBtnRow", 24f, Color.clear, new RectOffset(0, 0, 0, 0));
        CreateButton(editBtnRow.transform, "Undo", SecondaryBtn, 54f, 24f, OnUndoClicked);
        CreateButton(editBtnRow.transform, "Redo", SecondaryBtn, 54f, 24f, OnRedoClicked);
        CreateButton(editBtnRow.transform, "Re-Sim Rivers & Biomes", new Color(0.20f, 0.48f, 0.42f, 1.0f), 0f, 24f, OnReSimAfterEditsClicked, flexWidth: 1f);

        _brushHintText = CreateLabel(_settingsBody.transform, "Select a brush to sculpt (Left-drag paint, Right/Mid pan).", 10, FontStyle.Italic, TextMuted, preferredHeight: 16f);

        // Regional 2D / 3D Eroded Preview quick launcher
        CreateSectionHeader(_settingsBody.transform, "Regional Map & 3D Erosion Preview");
        GameObject regBtnRow = CreateHorizontalRow(_settingsBody.transform, "RegionalBtnRow", 26f, Color.clear, new RectOffset(0, 0, 0, 0));
        CreateButton(regBtnRow.transform, "3D Eroded Preview", new Color(0.56f, 0.36f, 0.18f, 1.0f), 0f, 26f, () => OnOpenRegionalClicked(startIn3D: true), flexWidth: 1f);
        CreateButton(regBtnRow.transform, "Flat Regional Map", new Color(0.24f, 0.42f, 0.62f, 1.0f), 0f, 26f, () => OnOpenRegionalClicked(startIn3D: false), flexWidth: 1f);

        // Save / Load Worlds (.pworld)
        CreateSectionHeader(_settingsBody.transform, "Save / Load Worlds (.pworld)");
        GameObject saveRow = CreateHorizontalRow(_settingsBody.transform, "SaveRow", 24f, Color.clear, new RectOffset(0, 0, 0, 0));
        CreateButton(saveRow.transform, "Save World", new Color(0.22f, 0.50f, 0.32f, 1.0f), 0f, 24f, OnSaveWorldClicked, flexWidth: 1f);
        CreateButton(saveRow.transform, "Refresh", SecondaryBtn, 62f, 24f, RefreshSavedWorldsDropdown);

        _savedWorldsDropdown = CreateLabeledDropdown(
            _settingsBody.transform,
            "Saved",
            new[] { "(No saved worlds)" },
            null);

        GameObject loadRow = CreateHorizontalRow(_settingsBody.transform, "LoadRow", 24f, Color.clear, new RectOffset(0, 0, 0, 0));
        CreateButton(loadRow.transform, "Load Selected World", AccentBtn, 0f, 24f, OnLoadWorldClicked, flexWidth: 1f);

        // Pinned footer: Generate / Fit / Screenshot + Live Stats (always reachable without scrolling)
        _settingsFooter = CreatePanel(panel.transform, "SettingsFooter", new Color(0.07f, 0.09f, 0.13f, 0.96f));
        var footerVlg = _settingsFooter.AddComponent<VerticalLayoutGroup>();
        footerVlg.padding = new RectOffset(4, 4, 5, 4);
        footerVlg.spacing = 4f;
        footerVlg.childControlWidth = true;
        footerVlg.childControlHeight = true;
        footerVlg.childForceExpandWidth = true;
        footerVlg.childForceExpandHeight = false;

        GameObject actionRow = CreateHorizontalRow(_settingsFooter.transform, "ActionRow", 28f, Color.clear, new RectOffset(0, 0, 0, 0));
        CreateButton(actionRow.transform, "Generate World", AccentBtn, 0f, 28f, OnGenerateClicked, flexWidth: 1f);
        CreateButton(actionRow.transform, "Fit Map", SecondaryBtn, 62f, 28f, () =>
        {
            var pc = FindAnyObjectByType<PlayerController>();
            if (pc != null) pc.FitMapToView(instant: false);
        });
        CreateButton(actionRow.transform, "Screenshot", new Color(0.18f, 0.52f, 0.36f, 1.0f), 82f, 28f, OnScreenshotClicked);

        _statsText = CreateLabel(_settingsFooter.transform, "Ready...", 11, FontStyle.Italic, TextMuted, preferredHeight: 30f);
        _statsText.horizontalOverflow = HorizontalWrapMode.Wrap;

        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(bodyRt);
        _settingsScrollRect.verticalNormalizedPosition = 1f;
    }

    private void ApplySettingsPanelLayout(bool expanded)
    {
        if (_settingsPanelRect == null) return;
        const float panelWidth = 368f;
        const float margin = 14f;

        if (expanded)
        {
            _settingsPanelRect.anchorMin = new Vector2(0f, 0f);
            _settingsPanelRect.anchorMax = new Vector2(0f, 1f);
            _settingsPanelRect.pivot = new Vector2(0f, 1f);
            _settingsPanelRect.offsetMin = new Vector2(margin, margin);
            _settingsPanelRect.offsetMax = new Vector2(margin + panelWidth, -margin);
        }
        else
        {
            _settingsPanelRect.anchorMin = new Vector2(0f, 1f);
            _settingsPanelRect.anchorMax = new Vector2(0f, 1f);
            _settingsPanelRect.pivot = new Vector2(0f, 1f);
            _settingsPanelRect.anchoredPosition = new Vector2(margin, -margin);
            _settingsPanelRect.sizeDelta = new Vector2(panelWidth, 44f);
        }
    }

    private void BuildLegend(Transform parent)
    {
        GameObject box = CreatePanel(parent, "LegendBox", new Color(0.05f, 0.07f, 0.11f, 0.92f));
        var vlg = box.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(6, 6, 5, 5);
        vlg.spacing = 3f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;

        AddLegendRow(box.transform, WorldMapOverlayRenderer.ColorConvergentCollision, "Cont-Cont Collision",
            WorldMapOverlayRenderer.ColorConvergentSubduction, "▲ Subduction (O-C)");
        AddLegendRow(box.transform, WorldMapOverlayRenderer.ColorConvergentOceanicArc, "▲ Subduction (Arc)",
            WorldMapOverlayRenderer.ColorTransform, "Transform Fault");
        AddLegendRow(box.transform, WorldMapOverlayRenderer.ColorDivergentRidge, "Mid-Ocean Ridge",
            WorldMapOverlayRenderer.ColorDivergentRift, "Continental Rift");
        AddLegendRow(box.transform, WorldMapOverlayRenderer.ColorAncientSuture, "Ancient Suture",
            WorldMapOverlayRenderer.ColorHotspotPlume, "Hotspot Plume");
        AddLegendRow(box.transform, WorldMapOverlayRenderer.ColorRiver, "Voronoi Rivers",
            new Color32(72, 192, 255, 255), "Lakes & Glaciers");
        AddLegendRow(box.transform, new Color32(255, 76, 68, 255), "Maritime Strait",
            new Color32(255, 112, 58, 255), "Warm / Cold Current");
    }

    private void AddLegendRow(Transform parent, Color32 c1, string label1, Color32 c2, string label2)
    {
        GameObject row = CreateHorizontalRow(parent, "LegendRow", 16f, Color.clear, new RectOffset(0, 0, 0, 0));
        AddSwatch(row.transform, c1);
        CreateLabel(row.transform, label1, 10, FontStyle.Bold, c1, flexWidth: 1f);
        AddSwatch(row.transform, c2);
        CreateLabel(row.transform, label2, 10, FontStyle.Bold, c2, flexWidth: 1f);
    }

    private static void AddSwatch(Transform parent, Color32 color)
    {
        var go = new GameObject("Swatch");
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = color;
        var le = go.AddComponent<LayoutElement>();
        le.preferredWidth = 11f;
        le.preferredHeight = 11f;
        le.minWidth = 11f;
    }

    #endregion

    #region Right Panel: Cell Debug Inspector

    private void BuildCellInspectorPanel()
    {
        _inspectorPanel = CreatePanel(_canvas.transform, "CellInspectorPanel", PanelBg);
        RectTransform rt = _inspectorPanel.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(1f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-14f, -14f);
        rt.sizeDelta = new Vector2(315f, 0f);

        var vlg = _inspectorPanel.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(10, 10, 8, 10);
        vlg.spacing = 6f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        var csf = _inspectorPanel.AddComponent<ContentSizeFitter>();
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        GameObject header = CreateHorizontalRow(_inspectorPanel.transform, "InspectorHeader", 28f, HeaderBg, new RectOffset(8, 6, 4, 4));
        _inspectorHeader = CreateLabel(header.transform, "Cell Inspector", 14, FontStyle.Bold, TextLight, flexWidth: 1f);
        CreateButton(header.transform, "X", SecondaryBtn, 26f, 22f, () =>
        {
            WorldGenerator.WorldGeneratorInstance?.ClearSelection();
            _inspectorPanel.SetActive(false);
        });

        GameObject inspRegRow = CreateHorizontalRow(_inspectorPanel.transform, "InspectorRegionRow", 24f, Color.clear, new RectOffset(0, 0, 0, 0));
        CreateButton(inspRegRow.transform, "3D Eroded View", new Color(0.56f, 0.36f, 0.18f, 1.0f), 0f, 24f, () => OnOpenRegionalClicked(startIn3D: true), flexWidth: 1f);
        CreateButton(inspRegRow.transform, "Flat Regional", new Color(0.24f, 0.42f, 0.62f, 1.0f), 0f, 24f, () => OnOpenRegionalClicked(startIn3D: false), flexWidth: 1f);

        _inspectorBody = CreateLabel(_inspectorPanel.transform, "Click any cell on the map to inspect it.", 12, FontStyle.Normal, TextLight);
        _inspectorBody.supportRichText = true;
        _inspectorBody.horizontalOverflow = HorizontalWrapMode.Wrap;
        _inspectorBody.verticalOverflow = VerticalWrapMode.Overflow;

        CreateSectionHeader(_inspectorPanel.transform, "Neighbor Cells (Click to Jump)");

        var gridObj = new GameObject("NeighborsGrid");
        gridObj.transform.SetParent(_inspectorPanel.transform, false);
        var grid = gridObj.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(92f, 24f);
        grid.spacing = new Vector2(4f, 4f);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 3;
        _neighborButtonsRoot = gridObj.transform;

        _inspectorPanel.SetActive(false);
    }

    private void BuildRegionalPreviewPanel()
    {
        _regionalPanel = CreatePanel(_canvas.transform, "RegionalPreviewPanel", PanelBg);
        RectTransform rt = _regionalPanel.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(1f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-14f, -14f);
        rt.sizeDelta = new Vector2(325f, 0f);

        var vlg = _regionalPanel.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(10, 10, 8, 10);
        vlg.spacing = 5f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        var csf = _regionalPanel.AddComponent<ContentSizeFitter>();
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        GameObject header = CreateHorizontalRow(_regionalPanel.transform, "RegHeader", 28f, HeaderBg, new RectOffset(8, 6, 4, 4));
        _regionalHeaderText = CreateLabel(header.transform, "Regional 3D Preview", 13, FontStyle.Bold, TextLight, flexWidth: 1f);
        CreateButton(header.transform, "Back (Esc)", new Color(0.62f, 0.24f, 0.24f, 1.0f), 78f, 22f, () =>
        {
            WorldGenerator.WorldGeneratorInstance?.CloseRegionalPreview();
        });

        _regionalInfoText = CreateLabel(_regionalPanel.transform, "Lambert Azimuthal Equal-Area • Left-drag Orbit • Right/WASD Pan • Scroll Zoom", 10, FontStyle.Italic, TextMuted, preferredHeight: 28f);
        _regionalInfoText.horizontalOverflow = HorizontalWrapMode.Wrap;

        GameObject modeRow = CreateHorizontalRow(_regionalPanel.transform, "RegModeRow", 25f, Color.clear, new RectOffset(0, 0, 0, 0));
        CreateButton(modeRow.transform, "3D Eroded Terrain", new Color(0.56f, 0.36f, 0.18f, 1.0f), 0f, 25f, () => SetRegionalSubMode(true), flexWidth: 1f);
        CreateButton(modeRow.transform, "Flat 2D Regional", new Color(0.24f, 0.42f, 0.62f, 1.0f), 0f, 25f, () => SetRegionalSubMode(false), flexWidth: 1f);

        (_regRadiusSlider, _regRadiusValText) = CreateLabeledSlider(
            _regionalPanel.transform, "Region Radius (deg)", 6f, 45f, 18f, wholeNumbers: true,
            val =>
            {
                _regRadiusValText.text = $"{Mathf.RoundToInt(val)}°";
                var wg = WorldGenerator.WorldGeneratorInstance;
                if (!_suppressCallbacks && wg != null && wg.RegionalPreview != null && wg.CurrentWorld?.worldData != null)
                {
                    wg.RegionalPreview.SetAngularRadius(wg.CurrentWorld.worldData, val, wg.MapViewMode);
                    UpdateRegionalInfoText();
                }
            });

        CreateSectionHeader(_regionalPanel.transform, "Runevision Erosion Filter (Phacelle)");

        (_regErosionSlider, _regErosionValText) = CreateLabeledSlider(
            _regionalPanel.transform, "Erosion Strength", 0f, 120f, 58f, wholeNumbers: true,
            val => { _regErosionValText.text = $"{Mathf.RoundToInt(val)}%"; PushRegionalErosionParams(); });

        (_regGullyScaleSlider, _regGullyScaleValText) = CreateLabeledSlider(
            _regionalPanel.transform, "Gully Scale", 3f, 28f, 10f, wholeNumbers: true,
            val => { _regGullyScaleValText.text = $"{Mathf.RoundToInt(val)}"; PushRegionalErosionParams(); });

        (_regDetailSlider, _regDetailValText) = CreateLabeledSlider(
            _regionalPanel.transform, "Branching Detail", 20f, 260f, 125f, wholeNumbers: true,
            val => { _regDetailValText.text = $"{val / 100f:F2}"; PushRegionalErosionParams(); });

        (_regRoundingSlider, _regRoundingValText) = CreateLabeledSlider(
            _regionalPanel.transform, "Ridge Rounding", 0f, 100f, 22f, wholeNumbers: true,
            val => { _regRoundingValText.text = $"{Mathf.RoundToInt(val)}%"; PushRegionalErosionParams(); });

        (_regHeightSlider, _regHeightValText) = CreateLabeledSlider(
            _regionalPanel.transform, "Vertical Exaggeration", 50f, 700f, 340f, wholeNumbers: true,
            val => { _regHeightValText.text = $"{val / 100f:F1}x"; PushRegionalErosionParams(); });

        (_regSunSlider, _regSunValText) = CreateLabeledSlider(
            _regionalPanel.transform, "Sun Azimuth", 0f, 360f, 42f, wholeNumbers: true,
            val => { _regSunValText.text = $"{Mathf.RoundToInt(val)}°"; PushRegionalErosionParams(); });

        // Format initial display labels cleanly so units show immediately on first open
        _regRadiusValText.text = $"{Mathf.RoundToInt(_regRadiusSlider.value)}°";
        _regErosionValText.text = $"{Mathf.RoundToInt(_regErosionSlider.value)}%";
        _regGullyScaleValText.text = $"{Mathf.RoundToInt(_regGullyScaleSlider.value)}";
        _regDetailValText.text = $"{_regDetailSlider.value / 100f:F2}";
        _regRoundingValText.text = $"{Mathf.RoundToInt(_regRoundingSlider.value)}%";
        _regHeightValText.text = $"{_regHeightSlider.value / 100f:F1}x";
        _regSunValText.text = $"{Mathf.RoundToInt(_regSunSlider.value)}°";

        _regionalPanel.SetActive(false);
    }

    private void OnBrushToolChanged(int index)
    {
        SyncBrushSettingsToWorldGenerator();
        if (_brushHintText != null)
        {
            _brushHintText.text = index == 0
                ? "Inspect mode: Left-click cells, Left-drag to pan/orbit."
                : "Sculpt active: Left-drag to paint • Right/Mid-drag to pan.";
        }
    }

    private void SyncBrushSettingsToWorldGenerator()
    {
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null || _brushToolDropdown == null) return;

        int bIdx = Mathf.Clamp(_brushBiomeDropdown != null ? _brushBiomeDropdown.value : 0, 0, PaintableBiomes.Length - 1);
        wg.BrushSettings = new MapBrushSettings
        {
            Tool = (MapBrushTool)_brushToolDropdown.value,
            RadiusWorld = _brushRadiusSlider != null ? _brushRadiusSlider.value : 48f,
            Strength = (_brushStrengthSlider != null ? _brushStrengthSlider.value : 35f) / 100f,
            TargetBiome = PaintableBiomes[bIdx]
        };
    }

    private void OnUndoClicked()
    {
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg != null && wg.UndoMapEdit() && _statsText != null)
            _statsText.text = $"Undid brush stroke (Undo stack: {wg.EditEngine.UndoCount})";
    }

    private void OnRedoClicked()
    {
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg != null && wg.RedoMapEdit() && _statsText != null)
            _statsText.text = $"Redid brush stroke (Redo stack: {wg.EditEngine.RedoCount})";
    }

    private void OnReSimAfterEditsClicked()
    {
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null) return;
        wg.RecomputeGeographyAfterEdits();
        if (_statsText != null)
            _statsText.text = $"Re-simulated rivers, lakes, biomes & provinces ({wg.LastGenerationMs} ms)";
    }

    private void OnSaveWorldClicked()
    {
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null) return;
        string path = wg.SaveCurrentWorldToFile();
        RefreshSavedWorldsDropdown();
        if (!string.IsNullOrEmpty(path) && _statsText != null)
            _statsText.text = $"Saved world:\n{Path.GetFileName(path)}";
    }

    private void RefreshSavedWorldsDropdown()
    {
        if (_savedWorldsDropdown == null) return;
        var wg = WorldGenerator.WorldGeneratorInstance;
        _savedWorldPaths = wg != null ? wg.ListSavedWorldFiles() : Array.Empty<string>();

        _savedWorldsDropdown.ClearOptions();
        if (_savedWorldPaths.Length == 0)
        {
            _savedWorldsDropdown.AddOptions(new List<string> { "(No saved worlds)" });
        }
        else
        {
            var labels = new List<string>(_savedWorldPaths.Length);
            for (int i = 0; i < _savedWorldPaths.Length; i++)
                labels.Add(Path.GetFileNameWithoutExtension(_savedWorldPaths[i]));
            _savedWorldsDropdown.AddOptions(labels);
        }
        _savedWorldsDropdown.value = 0;
        _savedWorldsDropdown.RefreshShownValue();
    }

    private void OnLoadWorldClicked()
    {
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null || _savedWorldPaths == null || _savedWorldPaths.Length == 0 || _savedWorldsDropdown == null)
            return;

        int idx = Mathf.Clamp(_savedWorldsDropdown.value, 0, _savedWorldPaths.Length - 1);
        string path = _savedWorldPaths[idx];
        if (wg.LoadWorldFromFile(path) && _statsText != null)
            _statsText.text = $"Loaded {Path.GetFileName(path)} ({wg.LastGenerationMs} ms)";
    }

    private void OnOpenRegionalClicked(bool startIn3D)
    {
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null) return;
        float radius = _regRadiusSlider != null ? _regRadiusSlider.value : 18f;
        wg.OpenRegionalPreview(wg.SelectedCellId, startIn3D, radius);
    }

    private void SetRegionalSubMode(bool enable3D)
    {
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null || wg.RegionalPreview == null) return;
        wg.RegionalPreview.Set3DMode(enable3D);
        UpdateRegionalInfoText();
    }

    private void PushRegionalErosionParams()
    {
        if (_suppressCallbacks) return;
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null || wg.RegionalPreview == null) return;

        wg.RegionalPreview.SetErosionParameters(
            _regErosionSlider.value / 100f,
            _regGullyScaleSlider.value,
            _regDetailSlider.value / 100f,
            _regRoundingSlider.value / 100f,
            _regHeightSlider.value / 100f,
            _regSunSlider.value);
    }

    private void HandleRegionalPreviewToggled(bool active)
    {
        if (_regionalPanel != null)
            _regionalPanel.SetActive(active);
        if (_inspectorPanel != null && active)
            _inspectorPanel.SetActive(false);
        if (_labelManager != null)
            _labelManager.SetVisible(!active && _toggleMapLabels != null && _toggleMapLabels.isOn);

        if (active)
        {
            PushRegionalErosionParams();
            UpdateRegionalInfoText();
        }
    }

    private void UpdateRegionalInfoText()
    {
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null || wg.RegionalPreview == null || wg.RegionalPreview.CurrentPatch == null) return;
        var p = wg.RegionalPreview.CurrentPatch;
        string ns = p.CenterLatDeg >= 0 ? "N" : "S";
        string ew = p.CenterLonDeg >= 0 ? "E" : "W";
        if (_regionalHeaderText != null)
            _regionalHeaderText.text = wg.RegionalPreview.Is3DMode ? "3D Eroded Terrain Preview" : "Flat Regional Map (Equal-Area)";
        if (_regionalInfoText != null)
        {
            string controls = wg.RegionalPreview.Is3DMode
                ? "Left-drag Orbit • Right/WASD Pan • Scroll Zoom"
                : "Left-drag / WASD Pan • Scroll Zoom";
            _regionalInfoText.text = $"Center Cell #{p.CenterCellId} ({Math.Abs(p.CenterLatDeg):F1}°{ns}, {Math.Abs(p.CenterLonDeg):F1}°{ew}) • ±{p.AngularRadiusDeg:F0}°\n{controls}";
        }
    }

    private void HandleCellSelected(int cellId)
    {
        if (_inspectorPanel == null) return;

        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null || wg.CurrentWorld == null || wg.CurrentWorld.worldData == null ||
            cellId < 0 || cellId >= wg.CurrentWorld.worldData.NumCells)
        {
            _inspectorPanel.SetActive(false);
            return;
        }

        WorldMapData data = wg.CurrentWorld.worldData;
        DualMesh mesh = data.Mesh;
        Point2D pos = mesh.CellSites[cellId];
        int plateId = data.CellPlateId[cellId];
        int contId = data.CellContinentId[cellId];
        TectonicPlate plate = (plateId >= 0 && plateId < data.NumPlates) ? data.Plates[plateId] : default;

        // Inspect incident edges to report strongest tectonic boundary & river edge touching this cell
        Span<int> cellEdges = stackalloc int[64];
        int edgeCount = mesh.GetCellEdges(cellId, cellEdges);
        int edgeLim = Math.Min(edgeCount, cellEdges.Length);
        PlateBoundaryType strongestBoundary = PlateBoundaryType.None;
        float strongestStress = 0f;
        int strongestEdgeId = -1;
        bool hasAncientSuture = false;
        float maxAdjacentRiverFlux = 0f;
        byte maxAdjacentRiverOrder = 0;

        for (int i = 0; i < edgeLim; i++)
        {
            int eId = cellEdges[i];
            if (data.EdgeIsAncientSuture[eId]) hasAncientSuture = true;
            if (data.EdgeRiverFlux[eId] > maxAdjacentRiverFlux)
            {
                maxAdjacentRiverFlux = data.EdgeRiverFlux[eId];
                maxAdjacentRiverOrder = data.EdgeRiverOrder != null ? data.EdgeRiverOrder[eId] : (byte)3;
            }
            PlateBoundaryType bt = data.EdgePlateBoundary[eId];
            if (bt != PlateBoundaryType.None && (strongestBoundary == PlateBoundaryType.None || Mathf.Abs(data.EdgeBoundaryStress[eId]) > Mathf.Abs(strongestStress)))
            {
                strongestBoundary = bt;
                strongestStress = data.EdgeBoundaryStress[eId];
                strongestEdgeId = eId;
            }
        }

        float vx = data.CellPlateVelX[cellId];
        float vy = data.CellPlateVelY[cellId];
        float speed = Mathf.Sqrt(vx * vx + vy * vy);
        float headingDeg = (Mathf.Atan2(vx, vy) * Mathf.Rad2Deg + 360f) % 360f;
        float latDeg = data.CellLatitude[cellId] * 90f;

        LandmassCategory lmCat = data.CellLandmassCategory[cellId];
        string landmassLabel = contId == WorldMapData.OceanContinentId
            ? "Ocean"
            : (contId == data.MajorContinentId
                ? $"#{contId} Eurasia ({lmCat})"
                : $"#{contId} ({lmCat})");
        if (contId > 0 && contId <= data.NumLandmasses)
        {
            landmassLabel += $" [{data.Landmasses[contId - 1].CellCount:N0} cells]";
        }

        // Bold, color-coded tectonic boundary callout!
        string boundaryRichText;
        if (strongestBoundary == PlateBoundaryType.None)
        {
            boundaryRichText = "<color=#9AA6B8>Plate Interior</color>";
        }
        else
        {
            Color32 bCol = WorldMapOverlayRenderer.GetBoundaryColor(strongestBoundary);
            string hex = WorldMapOverlayRenderer.ColorToHex(bCol);
            string bName = WorldMapOverlayRenderer.GetBoundaryDisplayName(strongestBoundary);
            string subRole = "";
            if ((strongestBoundary == PlateBoundaryType.ConvergentSubduction ||
                 strongestBoundary == PlateBoundaryType.ConvergentOceanicArc) && strongestEdgeId >= 0)
            {
                int over = data.EdgeOverridingCell[strongestEdgeId];
                if (over >= 0)
                    subRole = over == cellId ? " [Overriding]" : " [Subducting]";
            }
            boundaryRichText = $"<b><color={hex}>{bName}{subRole}</color></b> ({strongestStress:+0.00;-0.00})";
        }

        BiomeType biome = (BiomeType)data.CellBiomeId[cellId];
        string biomeHex = WorldMapOverlayRenderer.ColorToHex(WorldMapOverlayRenderer.GetBiomeColor(biome));
        string surfaceText = data.CellIsLake[cellId]
            ? "<b><color=#48C0FF>Lake</color></b>"
            : (data.CellIsLand[cellId]
                ? "Land"
                : (data.CellModernIce[cellId] >= 0.35f ? "<b><color=#D6ECFF>Ocean (Sea Ice)</color></b>" : "Ocean"));

        string soilLine = data.CellIsLand[cellId] && !data.CellIsLake[cellId]
            ? $"{data.CellSoilFertility[cellId]:F2} ({WorldMapOverlayRenderer.GetSoilFertilityLabel(data.CellSoilFertility[cellId])})"
            : "N/A";

        string depositLine = "None";
        int depIdx = data.CellDepositIndex[cellId];
        if (depIdx >= 0 && depIdx < data.NumResourceDeposits)
        {
            ResourceDeposit dep = data.ResourceDeposits[depIdx];
            string rHex = WorldMapOverlayRenderer.ColorToHex(WorldMapOverlayRenderer.GetResourceColor(dep.Type));
            string stars = dep.Richness == 3 ? "★★★" : (dep.Richness == 2 ? "★★" : "★");
            depositLine = $"<b><color={rHex}>{dep.Type} {stars}</color></b> ({dep.Origin})";
        }

        string politicalLines = "";
        int pid = data.CellProvinceId[cellId];
        if (pid > 0 && pid <= data.NumProvinces)
        {
            ProvinceInfo prov = data.Provinces[pid - 1];
            string stName = (prov.StateId > 0 && prov.StateId <= data.NumStates) ? data.States[prov.StateId - 1].Name : "None";
            string regName = (prov.RegionId > 0 && prov.RegionId <= data.NumRegions) ? data.Regions[prov.RegionId - 1].Name : "None";
            string tradeStr = prov.TradeGood != ResourceType.None ? $" | Good: {prov.TradeGood}" : "";
            string provTag = prov.IsSeaZone ? "Sea Zone" : (prov.IsLake ? "Lake" : (prov.IsImpassable ? "Wasteland" : $"Dev {prov.Development:F0}"));
            politicalLines = $"Province: <b>{prov.Name}</b> (#{prov.Id}, {provTag}{tradeStr})\n" +
                             $"State: {stName}  |  Region: {regName}\n";

            if (prov.RealmId > 0 && prov.RealmId <= data.NumRealms)
            {
                RealmInfo realm = data.Realms[prov.RealmId - 1];
                string rCol = WorldMapOverlayRenderer.ColorToHex(WorldMapOverlayRenderer.GetRealmColor(realm.Id, data.Config.Seed));
                string capStar = realm.CapitalProvinceId == prov.Id ? " ★CAPITAL" : "";
                politicalLines += $"Realm: <b><color={rCol}>{realm.Name}{capStar}</color></b> ({realm.ProvinceCount} provs)\n" +
                                  $"Cradle: <color=#C8D6E8>{realm.CradleSummary}</color>\n";
            }
            else if (data.NumRealms > 0 && !prov.IsSeaZone && !prov.IsLake)
            {
                politicalLines += "Realm: <color=#9AA6B8>Uncolonized Frontier</color>\n";
            }
        }

        string straitLine = null;
        if (data.Straits != null && pid > 0)
        {
            for (int s = 0; s < data.Straits.Length; s++)
            {
                MaritimeStrait st = data.Straits[s];
                if (st.CellA == cellId || st.CellB == cellId || st.ProvinceA == pid || st.ProvinceB == pid)
                {
                    int otherPid = st.ProvinceA == pid ? st.ProvinceB : st.ProvinceA;
                    string otherName = (otherPid > 0 && otherPid <= data.NumProvinces) ? data.Provinces[otherPid - 1].Name : $"Prov #{otherPid}";
                    straitLine = $"<b><color=#FF645C>{st.Name}</color></b> -> {otherName}";
                    break;
                }
            }
        }

        string currentLine = null;
        if (data.CellSeaTempAnomaly != null)
        {
            float anom = data.CellSeaTempAnomaly[cellId];
            if (!data.CellIsLand[cellId] || Mathf.Abs(anom) > 0.01f)
            {
                string tag = anom > 0.015f ? "<color=#FF783A>Warm Current</color>"
                    : (anom < -0.015f ? "<color=#48D4FF>Cold Upwelling</color>" : "Neutral Gyre");
                currentLine = $"{tag} ({anom:+0.00;-0.00})";
            }
        }

        var sb = new StringBuilder();
        if (data.CellIsPolarCordoned != null && data.CellIsPolarCordoned[cellId])
            sb.AppendLine("<b><color=#A8DEFF>[Cordoned Polar Cap — Debug View]</color></b>");
        sb.AppendLine($"Position: ({pos.X:F1}, {pos.Y:F1})  |  Lat: {Mathf.Abs(latDeg):F1}°{(latDeg >= 0 ? "N" : "S")}");
        sb.AppendLine($"Surface: {surfaceText}  |  Crust: {data.CellCrustType[cellId]}");
        sb.AppendLine($"Biome: <b><color={biomeHex}>{biome}</color></b>  |  Landmass: {landmassLabel}");
        if (!string.IsNullOrEmpty(politicalLines)) sb.Append(politicalLines);
        if (!string.IsNullOrEmpty(straitLine)) sb.AppendLine($"Strait: {straitLine}");
        sb.AppendLine($"Elevation: {data.CellElevation[cellId]:+0.00;-0.00} (Δ{data.CellErosionDelta[cellId]:+0.00;-0.00})  |  Coast: {data.CellCoastDistance[cellId]}");
        sb.AppendLine($"Climate: Temp {data.CellTemperature[cellId]:F2} | Rain {data.CellRainfall[cellId]:F2} | Moist {data.CellMoisture[cellId]:F2}");
        if (!string.IsNullOrEmpty(currentLine)) sb.AppendLine($"Ocean Current: {currentLine}");
        sb.AppendLine($"Soil Fertility: <b>{soilLine}</b>");
        sb.AppendLine($"Resource: {depositLine}");
        string riverDesc = "None";
        if (maxAdjacentRiverFlux > 0f)
        {
            string tier = maxAdjacentRiverOrder >= 4 ? "Major" : (maxAdjacentRiverOrder == 3 ? "River" : (maxAdjacentRiverOrder == 2 ? "Tributary" : "Creek"));
            riverDesc = $"<b><color=#2AA2FF>{tier} O{maxAdjacentRiverOrder} ({maxAdjacentRiverFlux:F1})</color></b>";
        }
        float wetVal = data.CellWetlandIntensity != null ? data.CellWetlandIntensity[cellId] : 0f;
        string wetSuffix = wetVal >= 0.35f ? $"  |  Wetland {wetVal:F2}" : "";
        sb.AppendLine($"Hydrology: {riverDesc}  |  Basin #{data.CellWatershedId[cellId]}{wetSuffix}");
        sb.AppendLine($"Glaciation: Modern {data.CellModernIce[cellId]:F2}  |  Paleo-LGM {data.CellPaleoIce[cellId]:F2}");
        sb.AppendLine($"Volcanism: {data.CellVolcanism[cellId]:F2}  |  Impact Scar: {data.CellImpactIntensity[cellId]:F2}  |  Archipelago: {data.CellArchipelagoDensity[cellId]:F2}");
        sb.AppendLine($"Plate: #{plateId} [{plate.SizeTier}] ({plate.DominantCrust}, {plate.ContinentalCellFraction * 100f:F0}% Cont)");
        sb.AppendLine($"Motion: {speed:F2} u/t @ {headingDeg:F0}°");
        sb.AppendLine($"Boundary: {boundaryRichText}");
        sb.AppendLine($"Ancient Orogeny: {data.CellAncientOrogeny[cellId]:F2}{(hasAncientSuture ? " <b><color=#BE5FFF>[Suture]</color></b>" : "")}");
        sb.Append($"Hotspot Activity: {data.CellHotspotIntensity[cellId]:F2}");

        _inspectorHeader.text = $"Cell #{cellId}";
        _inspectorBody.text = sb.ToString();

        // Populate clickable neighbor buttons
        for (int i = 0; i < _spawnedNeighborButtons.Count; i++)
            Destroy(_spawnedNeighborButtons[i]);
        _spawnedNeighborButtons.Clear();

        Span<int> neighbors = stackalloc int[64];
        int nCount = mesh.GetCellNeighbors(cellId, neighbors);
        int limit = Math.Min(nCount, neighbors.Length);

        for (int i = 0; i < limit; i++)
        {
            int nbId = neighbors[i];
            string tag = data.CellIsLand[nbId] ? "L" : "W";
            Button btn = CreateButton(_neighborButtonsRoot, $"#{nbId} ({tag})", SecondaryBtn, 92f, 24f, () =>
            {
                WorldGenerator.WorldGeneratorInstance?.SelectCell(nbId);
            });
            btn.GetComponentInChildren<Text>().fontSize = 11;
            _spawnedNeighborButtons.Add(btn.gameObject);
        }

        _inspectorPanel.SetActive(true);
    }

    #endregion

    #region Callbacks & Sync

    private void ToggleSettingsCollapsed()
    {
        GameObject target = _settingsScrollRoot != null ? _settingsScrollRoot : _settingsBody;
        bool next = !target.activeSelf;
        target.SetActive(next);
        if (_settingsFooter != null)
            _settingsFooter.SetActive(next);
        ApplySettingsPanelLayout(expanded: next);
        _collapseBtnText.text = next ? "Hide" : "Show";
    }

    private void OnPresetChanged(int index)
    {
        if (_suppressCallbacks) return;

        WorldPreset preset = (WorldPreset)index;
        var cfg = WorldGenerationConfig.FromPreset(preset, seed: 42, targetCells: Mathf.RoundToInt(_cellCountSlider.value));

        _suppressCallbacks = true;
        if (preset == WorldPreset.EarthLike)
        {
            _platesSlider.minValue = 12f;
            _platesSlider.maxValue = 20f;
            _platesSlider.value = 16f;
        }
        else
        {
            _platesSlider.minValue = 4f;
            _platesSlider.maxValue = 30f;
            _platesSlider.value = cfg.NumTectonicPlates;
        }
        _platesValueText.text = $"{Mathf.RoundToInt(_platesSlider.value)}";

        _continentsSlider.value = cfg.NumContinents;
        _continentsValueText.text = $"{cfg.NumContinents}";

        _landRatioSlider.value = Mathf.RoundToInt(cfg.LandToWaterRatio * 100f);
        _landRatioValueText.text = $"{Mathf.RoundToInt(_landRatioSlider.value)}%";

        _roughnessSlider.value = Mathf.RoundToInt(cfg.CoastlineRoughness * 100f);
        _roughnessValueText.text = $"{Mathf.RoundToInt(_roughnessSlider.value)}%";

        _islandArcsSlider.value = Mathf.RoundToInt(cfg.IslandArcStrength * 100f);
        _islandArcsValueText.text = $"{Mathf.RoundToInt(_islandArcsSlider.value)}%";

        _rainfallSlider.value = Mathf.RoundToInt(cfg.RainfallIntensity * 100f);
        _rainfallValueText.text = $"{Mathf.RoundToInt(_rainfallSlider.value)}%";

        _erosionSlider.value = Mathf.RoundToInt(cfg.FluvialErosionStrength * 100f);
        _erosionValueText.text = $"{Mathf.RoundToInt(_erosionSlider.value)}%";

        _glaciationSlider.value = Mathf.RoundToInt(cfg.GlaciationIntensity * 100f);
        _glaciationValueText.text = $"{Mathf.RoundToInt(_glaciationSlider.value)}%";

        _archipelagoSlider.value = Mathf.RoundToInt(cfg.ArchipelagoDensity * 100f);
        _archipelagoValueText.text = $"{Mathf.RoundToInt(_archipelagoSlider.value)}%";

        _craterSlider.value = Mathf.RoundToInt(cfg.ImpactCraterFrequency * 100f);
        _craterValueText.text = $"{Mathf.RoundToInt(_craterSlider.value)}%";
        _suppressCallbacks = false;
    }

    private void OnProjectionChanged(int index)
    {
        if (_suppressCallbacks) return;
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null) return;

        wg.SetProjectionMode((MapProjectionMode)index);
    }

    private void OnViewModeChanged(int index)
    {
        if (_suppressCallbacks) return;
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null) return;

        EMapViewMode mode = (EMapViewMode)index;
        wg.MapViewMode = mode;
        wg.RefreshBaseMapView();

        // Automatically surface relevant markers when switching into Political, Volcanism, or Resources modes!
        if (mode == EMapViewMode.Volcanism && !_toggleVolcanoes.isOn)
        {
            _toggleVolcanoes.isOn = true;
        }
        else if (mode == EMapViewMode.Resources && !_toggleResources.isOn)
        {
            _toggleResources.isOn = true;
        }
        else if ((mode == EMapViewMode.Realms || mode == EMapViewMode.Provinces ||
                  mode == EMapViewMode.States || mode == EMapViewMode.Regions) && !_togglePoliticalBorders.isOn)
        {
            _togglePoliticalBorders.isOn = true;
        }
    }

    private void OnPolarDisplayToggleChanged(bool _)
    {
        if (_suppressCallbacks) return;
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null) return;

        wg.OverlayOptions = ReadOverlayOptionsFromUI();
        wg.RefreshBaseMapView();
        wg.RefreshOverlays();
    }

    private void OnOverlayToggleChanged(bool _)
    {
        if (_suppressCallbacks) return;
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null) return;

        wg.OverlayOptions = ReadOverlayOptionsFromUI();
        wg.RefreshOverlays();
        if (_labelManager != null)
            _labelManager.SetVisible(wg.OverlayOptions.ShowMapLabels);
    }

    private MapOverlayOptions ReadOverlayOptionsFromUI()
    {
        return new MapOverlayOptions
        {
            ShowCoastlines = _toggleCoastlines.isOn,
            ShowMicroIslands = _toggleMicroIslands.isOn,
            ShowRivers = _toggleRivers.isOn,
            ShowMinorRivers = _toggleMinorRivers.isOn,
            ShowStraits = _toggleStraits.isOn,
            ShowPoliticalBorders = _togglePoliticalBorders.isOn,
            ShowMapLabels = _toggleMapLabels.isOn,
            ShowPlateBoundaries = _toggleBoundaries.isOn,
            ShowPlateArrows = _toggleArrows.isOn,
            ShowAncientSutures = _toggleAncient.isOn,
            ShowHotspots = _toggleHotspots.isOn,
            ShowImpactCraters = _toggleCraters.isOn,
            ShowVolcanoes = _toggleVolcanoes.isOn,
            ShowResources = _toggleResources.isOn,
            ShowOceanCurrents = _toggleOceanCurrents.isOn,
            ShowWindArrows = _toggleWinds.isOn,
            ShowCellWireframe = _toggleWireframe.isOn,
            HidePolarCaps = _toggleHidePolarCaps.isOn,
            PolarDebugInspect = _togglePolarDebug.isOn
        };
    }

    private void OnScreenshotClicked()
    {
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null) return;

        string savedPath = wg.SaveFullMapScreenshot(widthPx: 4096, heightPx: 2048);
        if (!string.IsNullOrEmpty(savedPath) && _statsText != null)
        {
            _statsText.text = $"Saved 4K screenshot:\n{Path.GetFileName(savedPath)}";
        }
    }

    private void OnGenerateClicked()
    {
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null) return;

        WorldPreset preset = (WorldPreset)_presetDropdown.value;
        int targetCells = Mathf.Clamp(Mathf.RoundToInt(_cellCountSlider.value / 1000f) * 1000, 10000, 100000);
        int plates = Mathf.RoundToInt(_platesSlider.value);
        int continents = Mathf.RoundToInt(_continentsSlider.value);
        float landRatio = _landRatioSlider.value / 100f;
        string seedStr = string.IsNullOrWhiteSpace(_seedInput.text) ? "Blayne" : _seedInput.text.Trim();
        int seed = seedStr.GetHashCode();

        int width = wg.worldSettings._worldWidth >= 256 ? wg.worldSettings._worldWidth : 2048;
        int height = wg.worldSettings._worldHeight >= 256 ? wg.worldSettings._worldHeight : 1024;

        var config = WorldGenerationConfig.FromPreset(preset, seed: seed, targetCells: targetCells, width: width, height: height);
        config.NumTectonicPlates = plates;
        config.NumContinents = continents;
        config.LandToWaterRatio = landRatio;
        config.CoastlineRoughness = _roughnessSlider.value / 100f;
        config.IslandArcStrength = _islandArcsSlider.value / 100f;
        config.RainfallIntensity = _rainfallSlider.value / 100f;
        config.FluvialErosionStrength = _erosionSlider.value / 100f;
        config.GlaciationIntensity = _glaciationSlider.value / 100f;
        config.ArchipelagoDensity = _archipelagoSlider.value / 100f;
        config.ImpactCraterFrequency = _craterSlider.value / 100f;
        config.IncludeFantasyResources = _toggleFantasyOres.isOn;
        config.TargetLandProvinces = Mathf.Clamp(Mathf.RoundToInt(_provincesSlider.value / 20f) * 20, 80, 1200);
        config.NumCivilizations = Mathf.RoundToInt(_realmsSlider.value);
        config.ConsolidatePolarCaps = _toggleHidePolarCaps.isOn || wg.ConsolidatePolarCaps;
        config.PolarCordonLatitude = Mathf.Clamp(_polarCordonSlider.value / 90f, 0.65f, 0.96f);
        config.CylindricalWrapX = wg.CylindricalWrapX;
        config.LloydRelaxationIterations = wg.LloydRelaxationIterations;
        config.SiteLayout = wg.SiteLayout;

        wg.SeedString = seedStr;
        wg.Preset = preset;
        wg.TargetNumberOfCells = targetCells;
        wg.NumberOfTectonicPlates = plates;
        wg.NumberOfContinents = continents;
        wg.WorldLandmassPercentage = landRatio;
        wg.CoastlineRoughness = config.CoastlineRoughness;
        wg.IslandArcStrength = config.IslandArcStrength;
        wg.RainfallIntensity = config.RainfallIntensity;
        wg.FluvialErosionStrength = config.FluvialErosionStrength;
        wg.GlaciationIntensity = config.GlaciationIntensity;
        wg.ArchipelagoDensity = config.ArchipelagoDensity;
        wg.ImpactCraterFrequency = config.ImpactCraterFrequency;
        wg.IncludeFantasyResources = config.IncludeFantasyResources;
        wg.TargetLandProvinces = config.TargetLandProvinces;
        wg.NumCivilizations = config.NumCivilizations;
        wg.ConsolidatePolarCaps = config.ConsolidatePolarCaps;
        wg.PolarCordonLatitude = config.PolarCordonLatitude;
        wg.MapViewMode = (EMapViewMode)_viewModeDropdown.value;
        wg.OverlayOptions = ReadOverlayOptionsFromUI();

        wg.GenerateWorldWithConfig(config);
    }

    private void HandleGenerationStarted()
    {
        if (_loadingOverlay != null)
            _loadingOverlay.Show("Preparing World...", "Chomping timber & initializing simulation...", 0.03f);
    }

    private void HandleGenerationProgress(float progress01, string stageTitle, string stageDetail)
    {
        if (_loadingOverlay != null)
            _loadingOverlay.Show(stageTitle, stageDetail, progress01);
    }

    private void HandleWorldGenerated()
    {
        if (_loadingOverlay != null)
            _loadingOverlay.Hide();
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (_labelManager != null && wg != null && wg.CurrentWorld != null)
        {
            _labelManager.RebuildFromWorld(wg.CurrentWorld.worldData);
            _labelManager.SetVisible(wg.OverlayOptions.ShowMapLabels);
        }
        SyncControlsFromWorldGenerator();
    }

    private void SyncControlsFromWorldGenerator()
    {
        var wg = WorldGenerator.WorldGeneratorInstance;
        if (wg == null || _statsText == null) return;

        _suppressCallbacks = true;
        _presetDropdown.value = (int)wg.Preset;
        _presetDropdown.RefreshShownValue();
        _cellCountSlider.value = Mathf.Clamp(wg.TargetNumberOfCells, 10000, 100000);
        _cellCountValueText.text = $"{Mathf.RoundToInt(_cellCountSlider.value):N0}";

        if (wg.Preset == WorldPreset.EarthLike)
        {
            _platesSlider.minValue = 12f;
            _platesSlider.maxValue = 20f;
        }
        else
        {
            _platesSlider.minValue = 4f;
            _platesSlider.maxValue = 30f;
        }
        _platesSlider.value = Mathf.Clamp(wg.NumberOfTectonicPlates, _platesSlider.minValue, _platesSlider.maxValue);
        _platesValueText.text = $"{Mathf.RoundToInt(_platesSlider.value)}";

        _continentsSlider.value = Mathf.Clamp(wg.NumberOfContinents, 1, 14);
        _continentsValueText.text = $"{Mathf.RoundToInt(_continentsSlider.value)}";

        _landRatioSlider.value = Mathf.Clamp(Mathf.RoundToInt(wg.WorldLandmassPercentage * 100f), 10, 70);
        _landRatioValueText.text = $"{Mathf.RoundToInt(_landRatioSlider.value)}%";

        _roughnessSlider.value = Mathf.Clamp(Mathf.RoundToInt(wg.CoastlineRoughness * 100f), 10, 100);
        _roughnessValueText.text = $"{Mathf.RoundToInt(_roughnessSlider.value)}%";

        _islandArcsSlider.value = Mathf.Clamp(Mathf.RoundToInt(wg.IslandArcStrength * 100f), 0, 100);
        _islandArcsValueText.text = $"{Mathf.RoundToInt(_islandArcsSlider.value)}%";

        _rainfallSlider.value = Mathf.Clamp(Mathf.RoundToInt(wg.RainfallIntensity * 100f), 0, 100);
        _rainfallValueText.text = $"{Mathf.RoundToInt(_rainfallSlider.value)}%";

        _erosionSlider.value = Mathf.Clamp(Mathf.RoundToInt(wg.FluvialErosionStrength * 100f), 0, 100);
        _erosionValueText.text = $"{Mathf.RoundToInt(_erosionSlider.value)}%";

        _glaciationSlider.value = Mathf.Clamp(Mathf.RoundToInt(wg.GlaciationIntensity * 100f), 0, 100);
        _glaciationValueText.text = $"{Mathf.RoundToInt(_glaciationSlider.value)}%";

        _archipelagoSlider.value = Mathf.Clamp(Mathf.RoundToInt(wg.ArchipelagoDensity * 100f), 0, 100);
        _archipelagoValueText.text = $"{Mathf.RoundToInt(_archipelagoSlider.value)}%";

        _craterSlider.value = Mathf.Clamp(Mathf.RoundToInt(wg.ImpactCraterFrequency * 100f), 0, 100);
        _craterValueText.text = $"{Mathf.RoundToInt(_craterSlider.value)}%";

        _provincesSlider.value = Mathf.Clamp(wg.TargetLandProvinces, 80, 800);
        _provincesValueText.text = $"{Mathf.RoundToInt(_provincesSlider.value)}";

        _realmsSlider.value = Mathf.Clamp(wg.NumCivilizations, 0, 36);
        _realmsValueText.text = $"{Mathf.RoundToInt(_realmsSlider.value)}";

        float cordonDeg = Mathf.Clamp(Mathf.Round(wg.PolarCordonLatitude * 90f), 65f, 86f);
        _polarCordonSlider.value = cordonDeg;
        _polarCordonValueText.text = $"±{Mathf.RoundToInt(cordonDeg)}°";

        _toggleFantasyOres.isOn = wg.IncludeFantasyResources;

        if (!string.IsNullOrEmpty(wg.SeedString))
            _seedInput.text = wg.SeedString;

        _projectionDropdown.value = (int)wg.ProjectionMode;
        _projectionDropdown.RefreshShownValue();
        _viewModeDropdown.value = (int)wg.MapViewMode;
        _viewModeDropdown.RefreshShownValue();
        _toggleHidePolarCaps.isOn = wg.OverlayOptions.HidePolarCaps;
        _togglePolarDebug.isOn = wg.OverlayOptions.PolarDebugInspect;
        _toggleCoastlines.isOn = wg.OverlayOptions.ShowCoastlines;
        _toggleMicroIslands.isOn = wg.OverlayOptions.ShowMicroIslands;
        _toggleRivers.isOn = wg.OverlayOptions.ShowRivers;
        _toggleMinorRivers.isOn = wg.OverlayOptions.ShowMinorRivers;
        _toggleStraits.isOn = wg.OverlayOptions.ShowStraits;
        _togglePoliticalBorders.isOn = wg.OverlayOptions.ShowPoliticalBorders;
        _toggleMapLabels.isOn = wg.OverlayOptions.ShowMapLabels;
        _toggleBoundaries.isOn = wg.OverlayOptions.ShowPlateBoundaries;
        _toggleArrows.isOn = wg.OverlayOptions.ShowPlateArrows;
        _toggleAncient.isOn = wg.OverlayOptions.ShowAncientSutures;
        _toggleHotspots.isOn = wg.OverlayOptions.ShowHotspots;
        _toggleCraters.isOn = wg.OverlayOptions.ShowImpactCraters;
        _toggleVolcanoes.isOn = wg.OverlayOptions.ShowVolcanoes;
        _toggleResources.isOn = wg.OverlayOptions.ShowResources;
        _toggleOceanCurrents.isOn = wg.OverlayOptions.ShowOceanCurrents;
        _toggleWinds.isOn = wg.OverlayOptions.ShowWindArrows;
        _toggleWireframe.isOn = wg.OverlayOptions.ShowCellWireframe;
        if (_labelManager != null)
            _labelManager.SetVisible(wg.OverlayOptions.ShowMapLabels);
        _suppressCallbacks = false;

        WorldMapData data = wg.CurrentWorld?.worldData;
        if (data != null)
        {
            _statsText.text =
                $"{data.NumCells:N0} cells | {wg.LastGenerationMs} ms | Land {data.ComputeActualLandFraction() * 100f:F1}%\n" +
                $"Provs:{data.NumLandProvinces}+{data.NumSeaZones} | Realms:{data.NumRealms} | Straits:{data.NumStraits}";
        }
    }

    #endregion

    #region Minimal Procedural uGUI Factories

    private static GameObject CreatePanel(Transform parent, string name, Color bgColor)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = bgColor;
        return go;
    }

    private static GameObject CreateHorizontalRow(Transform parent, string name, float height, Color bgColor, RectOffset pad)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        if (bgColor.a > 0f)
        {
            var img = go.AddComponent<Image>();
            img.color = bgColor;
        }
        var hlg = go.AddComponent<HorizontalLayoutGroup>();
        hlg.padding = pad;
        hlg.spacing = 6f;
        hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = false;

        var le = go.AddComponent<LayoutElement>();
        le.preferredHeight = height;
        le.minHeight = height;
        return go;
    }

    private Text CreateLabel(
        Transform parent,
        string content,
        int fontSize,
        FontStyle style,
        Color color,
        float preferredWidth = -1f,
        float preferredHeight = -1f,
        float flexWidth = -1f)
    {
        var go = new GameObject("Label");
        go.transform.SetParent(parent, false);
        var text = go.AddComponent<Text>();
        text.font = _font;
        text.fontSize = fontSize;
        text.fontStyle = style;
        text.color = color;
        text.text = content;
        text.alignment = TextAnchor.MiddleLeft;
        text.raycastTarget = false;

        var le = go.AddComponent<LayoutElement>();
        if (preferredWidth >= 0f) le.preferredWidth = preferredWidth;
        if (preferredHeight >= 0f) le.preferredHeight = preferredHeight;
        if (flexWidth >= 0f) le.flexibleWidth = flexWidth;
        return text;
    }

    private void CreateSectionHeader(Transform parent, string title)
    {
        GameObject row = CreateHorizontalRow(parent, "SectionHeader", 22f, new Color(0.14f, 0.19f, 0.27f, 0.9f), new RectOffset(6, 6, 2, 2));
        CreateLabel(row.transform, title, 12, FontStyle.Bold, TextLight, flexWidth: 1f);
    }

    private Button CreateButton(Transform parent, string label, Color bg, float width, float height, Action onClick, float flexWidth = -1f)
    {
        var go = new GameObject("Btn_" + label);
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = bg;

        var btn = go.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.onClick.AddListener(() => onClick?.Invoke());

        var le = go.AddComponent<LayoutElement>();
        if (width > 0f) { le.preferredWidth = width; le.minWidth = width; }
        le.preferredHeight = height;
        le.minHeight = height;
        if (flexWidth >= 0f) le.flexibleWidth = flexWidth;

        var txtGo = new GameObject("Text");
        txtGo.transform.SetParent(go.transform, false);
        var txt = txtGo.AddComponent<Text>();
        txt.font = _font;
        txt.fontSize = 12;
        txt.fontStyle = FontStyle.Bold;
        txt.color = TextLight;
        txt.alignment = TextAnchor.MiddleCenter;
        txt.text = label;
        txt.raycastTarget = false;

        var trt = txtGo.GetComponent<RectTransform>();
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = Vector2.zero;
        trt.offsetMax = Vector2.zero;

        return btn;
    }

    private (Slider, Text) CreateLabeledSlider(
        Transform parent,
        string label,
        float min,
        float max,
        float initial,
        bool wholeNumbers,
        Action<float> onValueChanged)
    {
        var container = new GameObject("Slider_" + label);
        container.transform.SetParent(parent, false);
        var vlg = container.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 2f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;

        GameObject topRow = CreateHorizontalRow(container.transform, "TopRow", 15f, Color.clear, new RectOffset(0, 0, 0, 0));
        CreateLabel(topRow.transform, label, 11, FontStyle.Normal, TextMuted, flexWidth: 1f);
        Text valText = CreateLabel(topRow.transform, initial.ToString("N0"), 11, FontStyle.Bold, TextLight, preferredWidth: 68f);
        valText.alignment = TextAnchor.MiddleRight;

        var sliderGo = new GameObject("SliderControl");
        sliderGo.transform.SetParent(container.transform, false);
        var le = sliderGo.AddComponent<LayoutElement>();
        le.preferredHeight = 15f;
        le.minHeight = 15f;

        var bgGo = new GameObject("Background");
        bgGo.transform.SetParent(sliderGo.transform, false);
        var bgImg = bgGo.AddComponent<Image>();
        bgImg.color = ControlBg;
        var bgRt = bgGo.GetComponent<RectTransform>();
        bgRt.anchorMin = new Vector2(0f, 0.25f);
        bgRt.anchorMax = new Vector2(1f, 0.75f);
        bgRt.offsetMin = Vector2.zero;
        bgRt.offsetMax = Vector2.zero;

        var fillArea = new GameObject("Fill Area");
        fillArea.transform.SetParent(sliderGo.transform, false);
        var faRt = fillArea.AddComponent<RectTransform>();
        faRt.anchorMin = new Vector2(0f, 0.25f);
        faRt.anchorMax = new Vector2(1f, 0.75f);
        faRt.offsetMin = new Vector2(4f, 0f);
        faRt.offsetMax = new Vector2(-4f, 0f);

        var fillGo = new GameObject("Fill");
        fillGo.transform.SetParent(fillArea.transform, false);
        var fillImg = fillGo.AddComponent<Image>();
        fillImg.color = AccentBtn;
        var fillRt = fillGo.GetComponent<RectTransform>();
        fillRt.anchorMin = Vector2.zero;
        fillRt.anchorMax = Vector2.one;
        fillRt.offsetMin = Vector2.zero;
        fillRt.offsetMax = Vector2.zero;

        var handleArea = new GameObject("Handle Slide Area");
        handleArea.transform.SetParent(sliderGo.transform, false);
        var haRt = handleArea.AddComponent<RectTransform>();
        haRt.anchorMin = Vector2.zero;
        haRt.anchorMax = Vector2.one;
        haRt.offsetMin = new Vector2(6f, 0f);
        haRt.offsetMax = new Vector2(-6f, 0f);

        var handleGo = new GameObject("Handle");
        handleGo.transform.SetParent(handleArea.transform, false);
        var handleImg = handleGo.AddComponent<Image>();
        handleImg.color = TextLight;
        var handleRt = handleGo.GetComponent<RectTransform>();
        handleRt.sizeDelta = new Vector2(12f, 16f);

        var slider = sliderGo.AddComponent<Slider>();
        slider.fillRect = fillRt;
        slider.handleRect = handleRt;
        slider.targetGraphic = handleImg;
        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = min;
        slider.maxValue = max;
        slider.wholeNumbers = wholeNumbers;
        slider.value = initial;
        slider.onValueChanged.AddListener(v => onValueChanged?.Invoke(v));

        return (slider, valText);
    }

    private Dropdown CreateLabeledDropdown(Transform parent, string label, string[] options, Action<int> onChanged)
    {
        GameObject row = CreateHorizontalRow(parent, "Dropdown_" + label, 26f, Color.clear, new RectOffset(0, 0, 0, 0));
        CreateLabel(row.transform, label, 12, FontStyle.Normal, TextMuted, preferredWidth: 85f);

        var ddGo = new GameObject("Dropdown");
        ddGo.transform.SetParent(row.transform, false);
        var ddImg = ddGo.AddComponent<Image>();
        ddImg.color = ControlBg;
        var le = ddGo.AddComponent<LayoutElement>();
        le.flexibleWidth = 1f;
        le.preferredHeight = 26f;

        var dd = ddGo.AddComponent<Dropdown>();
        dd.targetGraphic = ddImg;

        var captionGo = new GameObject("Label");
        captionGo.transform.SetParent(ddGo.transform, false);
        var captionTxt = captionGo.AddComponent<Text>();
        captionTxt.font = _font;
        captionTxt.fontSize = 12;
        captionTxt.color = TextLight;
        captionTxt.alignment = TextAnchor.MiddleLeft;
        var crt = captionGo.GetComponent<RectTransform>();
        crt.anchorMin = Vector2.zero;
        crt.anchorMax = Vector2.one;
        crt.offsetMin = new Vector2(8f, 0f);
        crt.offsetMax = new Vector2(-22f, 0f);
        dd.captionText = captionTxt;

        // Dropdown arrow glyph
        var arrowGo = new GameObject("Arrow");
        arrowGo.transform.SetParent(ddGo.transform, false);
        var arrowTxt = arrowGo.AddComponent<Text>();
        arrowTxt.font = _font;
        arrowTxt.fontSize = 11;
        arrowTxt.color = TextMuted;
        arrowTxt.text = "v";
        arrowTxt.alignment = TextAnchor.MiddleCenter;
        var art = arrowGo.GetComponent<RectTransform>();
        art.anchorMin = new Vector2(1f, 0f);
        art.anchorMax = new Vector2(1f, 1f);
        art.sizeDelta = new Vector2(20f, 0f);
        art.anchoredPosition = new Vector2(-10f, 0f);

        // Template list
        var templateGo = new GameObject("Template");
        templateGo.transform.SetParent(ddGo.transform, false);
        var tImg = templateGo.AddComponent<Image>();
        tImg.color = new Color(0.12f, 0.15f, 0.21f, 0.98f);
        var trt = templateGo.GetComponent<RectTransform>();
        trt.anchorMin = new Vector2(0f, 0f);
        trt.anchorMax = new Vector2(1f, 0f);
        trt.pivot = new Vector2(0.5f, 1f);
        trt.sizeDelta = new Vector2(0f, 220f);

        var scrollRect = templateGo.AddComponent<ScrollRect>();
        scrollRect.horizontal = false;
        scrollRect.movementType = ScrollRect.MovementType.Clamped;
        scrollRect.scrollSensitivity = 28f;

        var viewportGo = new GameObject("Viewport", typeof(RectTransform));
        viewportGo.transform.SetParent(templateGo.transform, false);
        viewportGo.AddComponent<Image>().color = Color.white;
        viewportGo.AddComponent<Mask>().showMaskGraphic = false;
        var vrt = viewportGo.GetComponent<RectTransform>();
        vrt.anchorMin = Vector2.zero;
        vrt.anchorMax = Vector2.one;
        vrt.offsetMin = Vector2.zero;
        vrt.offsetMax = new Vector2(-10f, 0f);

        Scrollbar ddScrollbar = CreateVerticalScrollbar(templateGo.transform, "Scrollbar", width: 8f);
        scrollRect.verticalScrollbar = ddScrollbar;
        scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
        scrollRect.verticalScrollbarSpacing = 2f;

        var contentGo = new GameObject("Content");
        contentGo.transform.SetParent(viewportGo.transform, false);
        var contRt = contentGo.AddComponent<RectTransform>();
        contRt.anchorMin = new Vector2(0f, 1f);
        contRt.anchorMax = new Vector2(1f, 1f);
        contRt.pivot = new Vector2(0.5f, 1f);
        contRt.sizeDelta = new Vector2(0f, 26f);

        scrollRect.viewport = vrt;
        scrollRect.content = contRt;

        var itemGo = new GameObject("Item");
        itemGo.transform.SetParent(contentGo.transform, false);
        var itemToggle = itemGo.AddComponent<Toggle>();
        var irt = itemGo.GetComponent<RectTransform>();
        irt.anchorMin = new Vector2(0f, 0.5f);
        irt.anchorMax = new Vector2(1f, 0.5f);
        irt.sizeDelta = new Vector2(0f, 24f);

        var itemBgGo = new GameObject("Item Background");
        itemBgGo.transform.SetParent(itemGo.transform, false);
        var itemBgImg = itemBgGo.AddComponent<Image>();
        itemBgImg.color = new Color(0.18f, 0.24f, 0.34f, 1f);
        var ibRt = itemBgGo.GetComponent<RectTransform>();
        ibRt.anchorMin = Vector2.zero;
        ibRt.anchorMax = Vector2.one;
        ibRt.offsetMin = Vector2.zero;
        ibRt.offsetMax = Vector2.zero;

        var itemLabelGo = new GameObject("Item Label");
        itemLabelGo.transform.SetParent(itemGo.transform, false);
        var itemLabel = itemLabelGo.AddComponent<Text>();
        itemLabel.font = _font;
        itemLabel.fontSize = 12;
        itemLabel.color = TextLight;
        itemLabel.alignment = TextAnchor.MiddleLeft;
        var ilRt = itemLabelGo.GetComponent<RectTransform>();
        ilRt.anchorMin = Vector2.zero;
        ilRt.anchorMax = Vector2.one;
        ilRt.offsetMin = new Vector2(8f, 0f);
        ilRt.offsetMax = new Vector2(-4f, 0f);

        itemToggle.targetGraphic = itemBgImg;
        dd.template = trt;
        dd.itemText = itemLabel;
        templateGo.SetActive(false);

        var optList = new List<Dropdown.OptionData>(options.Length);
        for (int i = 0; i < options.Length; i++)
            optList.Add(new Dropdown.OptionData(options[i]));
        dd.AddOptions(optList);
        dd.RefreshShownValue();
        dd.onValueChanged.AddListener(v => onChanged?.Invoke(v));

        return dd;
    }

    private Toggle CreateToggle(Transform parent, string label, bool initial, Action<bool> onChanged)
    {
        GameObject row = CreateHorizontalRow(parent, "Toggle_" + label, 19f, Color.clear, new RectOffset(0, 0, 0, 0));

        var boxGo = new GameObject("Box");
        boxGo.transform.SetParent(row.transform, false);
        var boxImg = boxGo.AddComponent<Image>();
        boxImg.color = ControlBg;
        var boxLe = boxGo.AddComponent<LayoutElement>();
        boxLe.preferredWidth = 15f;
        boxLe.preferredHeight = 15f;
        boxLe.minWidth = 15f;

        var checkGo = new GameObject("Checkmark");
        checkGo.transform.SetParent(boxGo.transform, false);
        var checkImg = checkGo.AddComponent<Image>();
        checkImg.color = AccentBtn;
        var crt = checkGo.GetComponent<RectTransform>();
        crt.anchorMin = new Vector2(0.18f, 0.18f);
        crt.anchorMax = new Vector2(0.82f, 0.82f);
        crt.offsetMin = Vector2.zero;
        crt.offsetMax = Vector2.zero;

        CreateLabel(row.transform, label, 12, FontStyle.Normal, TextLight, flexWidth: 1f);

        var toggle = row.AddComponent<Toggle>();
        toggle.targetGraphic = boxImg;
        toggle.graphic = checkImg;
        toggle.isOn = initial;
        toggle.onValueChanged.AddListener(v => onChanged?.Invoke(v));

        return toggle;
    }

    private static Scrollbar CreateVerticalScrollbar(Transform parent, string name, float width)
    {
        var sbGo = new GameObject(name, typeof(RectTransform));
        sbGo.transform.SetParent(parent, false);
        var trackImg = sbGo.AddComponent<Image>();
        trackImg.color = new Color(0.05f, 0.07f, 0.11f, 0.90f);

        var sbRt = sbGo.GetComponent<RectTransform>();
        sbRt.anchorMin = new Vector2(1f, 0f);
        sbRt.anchorMax = new Vector2(1f, 1f);
        sbRt.pivot = new Vector2(1f, 0.5f);
        sbRt.offsetMin = new Vector2(-width, 0f);
        sbRt.offsetMax = Vector2.zero;

        var slidingArea = new GameObject("Sliding Area", typeof(RectTransform));
        slidingArea.transform.SetParent(sbGo.transform, false);
        var saRt = slidingArea.GetComponent<RectTransform>();
        saRt.anchorMin = Vector2.zero;
        saRt.anchorMax = Vector2.one;
        saRt.offsetMin = new Vector2(1f, 2f);
        saRt.offsetMax = new Vector2(-1f, -2f);

        var handleGo = new GameObject("Handle", typeof(RectTransform));
        handleGo.transform.SetParent(slidingArea.transform, false);
        var handleImg = handleGo.AddComponent<Image>();
        handleImg.color = new Color(0.36f, 0.50f, 0.68f, 0.95f);
        var handleRt = handleGo.GetComponent<RectTransform>();
        handleRt.anchorMin = Vector2.zero;
        handleRt.anchorMax = Vector2.one;
        handleRt.offsetMin = Vector2.zero;
        handleRt.offsetMax = Vector2.zero;

        var sb = sbGo.AddComponent<Scrollbar>();
        sb.handleRect = handleRt;
        sb.targetGraphic = handleImg;
        sb.direction = Scrollbar.Direction.BottomToTop;

        ColorBlock colors = sb.colors;
        colors.normalColor = new Color(0.36f, 0.50f, 0.68f, 0.95f);
        colors.highlightedColor = new Color(0.48f, 0.66f, 0.88f, 1.0f);
        colors.pressedColor = new Color(0.28f, 0.58f, 0.88f, 1.0f);
        colors.selectedColor = colors.normalColor;
        sb.colors = colors;

        return sb;
    }

    private InputField CreateInputField(Transform parent, string initialText)
    {
        var go = new GameObject("SeedInput");
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = ControlBg;
        var le = go.AddComponent<LayoutElement>();
        le.flexibleWidth = 1f;
        le.preferredHeight = 26f;

        var txtGo = new GameObject("Text");
        txtGo.transform.SetParent(go.transform, false);
        var txt = txtGo.AddComponent<Text>();
        txt.font = _font;
        txt.fontSize = 12;
        txt.color = TextLight;
        txt.alignment = TextAnchor.MiddleLeft;
        txt.supportRichText = false;
        var trt = txtGo.GetComponent<RectTransform>();
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = new Vector2(6f, 0f);
        trt.offsetMax = new Vector2(-6f, 0f);

        var input = go.AddComponent<InputField>();
        input.textComponent = txt;
        input.text = initialText;
        return input;
    }

    #endregion
}
