using System;
using System.Collections.Generic;
using Nothke.Utils;
using ProceduralWorldGen.DualMesh;
using ProceduralWorldGen.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

public enum EMapViewMode
{
    TerrainRelief,
    Biomes,
    Realms,
    Provinces,
    States,
    Regions,
    SoilFertility,
    Volcanism,
    Resources,
    Rainfall,
    Glaciation,
    Watersheds,
    Continents,
    TectonicPlates,
    CrustType,
    AncientOrogeny,
    Temperature
}

[Serializable]
public struct MapOverlayOptions
{
    public bool ShowCoastlines;
    public bool ShowMicroIslands;
    public bool ShowRivers;
    public bool ShowMinorRivers;
    public bool ShowStraits;
    public bool ShowPoliticalBorders;
    public bool ShowMapLabels;
    public bool ShowPlateBoundaries;
    public bool ShowPlateArrows;
    public bool ShowAncientSutures;
    public bool ShowHotspots;
    public bool ShowImpactCraters;
    public bool ShowVolcanoes;
    public bool ShowResources;
    public bool ShowOceanCurrents;
    public bool ShowWindArrows;
    public bool ShowCellWireframe;
    public bool HidePolarCaps;
    public bool PolarDebugInspect;

    public static MapOverlayOptions Default => new MapOverlayOptions
    {
        ShowCoastlines = true,
        ShowMicroIslands = true,
        ShowRivers = true,
        ShowMinorRivers = true,
        ShowStraits = true,
        ShowPoliticalBorders = false,
        ShowMapLabels = true,
        ShowPlateBoundaries = true,
        ShowPlateArrows = true,
        ShowAncientSutures = true,
        ShowHotspots = true,
        ShowImpactCraters = true,
        ShowVolcanoes = false,
        ShowResources = false,
        ShowOceanCurrents = false,
        ShowWindArrows = false,
        ShowCellWireframe = false,
        HidePolarCaps = true,
        PolarDebugInspect = false
    };
}

/// <summary>
/// GPU-accelerated base palette, tectonic overlay (color-coded plate boundaries, ancient sutures,
/// Euler-pole direction arrows, volcanic hotspot tracks, wireframe), and cell+neighbor selection
/// highlight renderer for <see cref="WorldMapData"/>.
/// </summary>
#if UNITY_6000_7_OR_NEWER
[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
public static class WorldMapOverlayRenderer
{
    private static Material _vertexColorMat;

    // High-contrast color legend constants shared with UI & live vector renderer
    public static readonly Color32 ColorConvergentCollision = new Color32(235, 30, 80, 250);
    public static readonly Color32 ColorConvergentSubduction = new Color32(255, 95, 10, 255);
    public static readonly Color32 ColorConvergentOceanicArc = new Color32(255, 195, 25, 255);
    public static readonly Color32 ColorDivergentRidge = new Color32(0, 225, 255, 245);
    public static readonly Color32 ColorDivergentRift = new Color32(75, 135, 255, 250);
    public static readonly Color32 ColorTransform = new Color32(70, 235, 115, 245);
    public static readonly Color32 ColorAncientSuture = new Color32(190, 95, 255, 225);
    public static readonly Color32 ColorHotspotPlume = new Color32(255, 50, 210, 255);
    public static readonly Color32 ColorHotspotTrack = new Color32(255, 160, 75, 220);
    public static readonly Color32 ColorRiver = new Color32(42, 162, 255, 245);

    public static string GetBoundaryDisplayName(PlateBoundaryType type)
    {
        switch (type)
        {
            case PlateBoundaryType.ConvergentCollision: return "Continental Collision";
            case PlateBoundaryType.ConvergentSubduction: return "Subduction (Ocean-Cont)";
            case PlateBoundaryType.ConvergentOceanicArc: return "Subduction (Island Arc)";
            case PlateBoundaryType.DivergentRidge: return "Mid-Ocean Ridge";
            case PlateBoundaryType.DivergentRift: return "Continental Rift";
            case PlateBoundaryType.Transform: return "Transform Fault";
            default: return "Plate Interior";
        }
    }

    public static string ColorToHex(Color32 c) => $"#{c.r:X2}{c.g:X2}{c.b:X2}";

    public static Color32 GetResourceColor(ResourceType type)
    {
        switch (type)
        {
            // Industrial Metals
            case ResourceType.Iron: return new Color32(175, 185, 198, 255);
            case ResourceType.Copper: return new Color32(226, 126, 66, 255);
            case ResourceType.Tin: return new Color32(150, 178, 178, 255);
            case ResourceType.Aluminium: return new Color32(215, 130, 118, 255);
            case ResourceType.Chromium: return new Color32(128, 212, 232, 255);
            case ResourceType.Uranium: return new Color32(115, 255, 78, 255);
            // Precious Metals & Gems
            case ResourceType.Silver: return new Color32(236, 242, 250, 255);
            case ResourceType.Gold: return new Color32(255, 212, 42, 255);
            case ResourceType.Platinum: return new Color32(198, 234, 255, 255);
            case ResourceType.Gems: return new Color32(255, 68, 212, 255);
            // Fuels & Minerals
            case ResourceType.Coal: return new Color32(62, 68, 78, 255);
            case ResourceType.Oil: return new Color32(34, 38, 48, 255);
            case ResourceType.Salt: return new Color32(248, 246, 238, 255);
            case ResourceType.Saltpeter: return new Color32(242, 224, 152, 255);
            case ResourceType.Peat: return new Color32(118, 86, 54, 255);
            // Fantasy Ores
            case ResourceType.Mithril: return new Color32(130, 238, 255, 255);
            case ResourceType.Adamantite: return new Color32(255, 82, 82, 255);
            case ResourceType.StarMetal: return new Color32(188, 118, 255, 255);
            // Domesticable Fauna
            case ResourceType.Horses: return new Color32(198, 136, 74, 255);
            case ResourceType.Cattle: return new Color32(168, 116, 82, 255);
            case ResourceType.Sheep: return new Color32(238, 232, 212, 255);
            case ResourceType.Camels: return new Color32(228, 186, 108, 255);
            case ResourceType.Elephants: return new Color32(158, 166, 174, 255);
            case ResourceType.Llamas: return new Color32(218, 172, 134, 255);
            default: return new Color32(180, 180, 180, 255);
        }
    }

    public static string GetSoilFertilityLabel(float f)
    {
        if (f >= 0.80f) return "Prime Breadbasket";
        if (f >= 0.62f) return "Rich Farmland";
        if (f >= 0.42f) return "Arable";
        if (f >= 0.22f) return "Marginal";
        return "Barren";
    }

    public static Color32 GetRealmColor(int realmId, int seed)
    {
        if (realmId <= 0) return new Color32(148, 152, 146, 255);
        float h = ((realmId * 0.61803398875f) + ((seed & 0xFF) / 255f) * 0.37f) % 1.0f;
        float s = 0.62f + ((realmId * 37) % 10) * 0.025f;
        float v = 0.72f + ((realmId * 53) % 8) * 0.028f;
        return Color.HSVToRGB(h, Mathf.Clamp(s, 0.55f, 0.88f), Mathf.Clamp(v, 0.66f, 0.92f));
    }

    public static Color32 GetBiomeColor(BiomeType biome)
    {
        switch (biome)
        {
            case BiomeType.Ocean: return new Color32(18, 52, 108, 255);
            case BiomeType.Lake: return new Color32(48, 148, 226, 255);
            case BiomeType.IceCap: return new Color32(236, 244, 252, 255);
            case BiomeType.Tundra: return new Color32(142, 156, 138, 255);
            case BiomeType.BorealForest: return new Color32(48, 96, 68, 255);
            case BiomeType.ColdSteppe: return new Color32(158, 152, 112, 255);
            case BiomeType.TemperateRainforest: return new Color32(34, 118, 72, 255);
            case BiomeType.TemperateForest: return new Color32(72, 138, 66, 255);
            case BiomeType.TemperateGrassland: return new Color32(146, 174, 88, 255);
            case BiomeType.Mediterranean: return new Color32(154, 150, 74, 255);
            case BiomeType.Desert: return new Color32(218, 188, 126, 255);
            case BiomeType.Savanna: return new Color32(186, 168, 82, 255);
            case BiomeType.TropicalDryForest: return new Color32(106, 148, 62, 255);
            case BiomeType.TropicalRainforest: return new Color32(26, 108, 46, 255);
            case BiomeType.AlpineMountain: return new Color32(146, 138, 132, 255);
            case BiomeType.Wetland: return new Color32(52, 124, 96, 255);
            default: return new Color32(128, 128, 128, 255);
        }
    }

    private static Material GetVertexColorMaterial()
    {
        if (_vertexColorMat == null)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null)
                shader = Shader.Find("Unlit/Color");
            _vertexColorMat = new Material(shader);
            _vertexColorMat.SetColor("_Color", Color.white);
        }
        return _vertexColorMat;
    }

    /// <summary>
    /// Builds per-cell RGBA32 colors for the selected base view mode (including subtle directional
    /// hillshading in TerrainRelief mode). When <paramref name="hidePolarCaps"/> is true, cordoned
    /// extreme polar cells render as a unified smooth impassable ice cap while keeping underlying data intact.
    /// </summary>
    public static Color32[] BuildCellPalette(WorldMapData data, EMapViewMode viewMode)
    {
        return BuildCellPalette(data, viewMode, hidePolarCaps: false);
    }

    public static Color32[] BuildCellPalette(WorldMapData data, EMapViewMode viewMode, bool hidePolarCaps)
    {
        int n = data.NumCells;
        var colors = new Color32[n];
        DualMesh mesh = data.Mesh;

        switch (viewMode)
        {
            case EMapViewMode.TectonicPlates:
            {
                Color32[] platePalette = BuildDistinctPalette(data.NumPlates, data.Config.Seed + 17);
                for (int c = 0; c < n; c++)
                {
                    int p = data.CellPlateId[c];
                    Color col = (p >= 0 && p < platePalette.Length) ? (Color)platePalette[p] : Color.gray;
                    // Differentiate continental crust (brighter) vs oceanic crust (darker) within the SAME plate
                    if (data.CellCrustType[c] == CrustType.Oceanic)
                        col *= 0.55f;
                    else if (!data.CellIsLand[c])
                        col *= 0.78f; // submerged continental shelf
                    col.a = 1f;
                    colors[c] = col;
                }
                break;
            }

            case EMapViewMode.Continents:
            {
                int totalLandmasses = Math.Max(1, data.NumLandmasses);
                Color32[] contPalette = BuildDistinctPalette(totalLandmasses + 1, data.Config.Seed + 31);
                contPalette[0] = new Color32(20, 56, 114, 255);
                for (int c = 0; c < n; c++)
                {
                    int cid = data.CellContinentId[c];
                    if (!data.CellIsLand[c])
                    {
                        colors[c] = data.CellCrustType[c] == CrustType.Continental
                            ? new Color32(36, 92, 152, 255)
                            : new Color32(16, 44, 96, 255);
                    }
                    else
                    {
                        Color col = (cid >= 0 && cid < contPalette.Length) ? (Color)contPalette[cid] : new Color(0.55f, 0.7f, 0.4f);
                        // Make Major Islands & Islands slightly brighter/warmer so they pop clearly next to mainlands
                        if (data.CellLandmassCategory[c] == LandmassCategory.MajorIsland)
                            col = Color.Lerp(col, new Color(1.0f, 0.90f, 0.55f), 0.22f);
                        float elevShade = 0.84f + 0.32f * Mathf.Clamp01(data.CellElevation[c]);
                        col *= elevShade;
                        col.a = 1f;
                        colors[c] = col;
                    }
                }
                break;
            }

            case EMapViewMode.CrustType:
            {
                for (int c = 0; c < n; c++)
                {
                    if (data.CellIsLand[c])
                    {
                        float e = Mathf.Clamp01(data.CellElevation[c]);
                        colors[c] = Color.Lerp(new Color(0.76f, 0.56f, 0.34f), new Color(0.95f, 0.86f, 0.68f), e);
                    }
                    else if (data.CellCrustType[c] == CrustType.Continental)
                    {
                        // Submerged continental shelf
                        colors[c] = new Color32(95, 165, 200, 255);
                    }
                    else
                    {
                        // Deep oceanic basaltic crust
                        float depth = Mathf.Clamp01(-data.CellElevation[c]);
                        colors[c] = Color.Lerp(new Color(0.14f, 0.32f, 0.56f), new Color(0.05f, 0.11f, 0.28f), depth);
                    }
                }
                break;
            }

            case EMapViewMode.AncientOrogeny:
            {
                for (int c = 0; c < n; c++)
                {
                    if (!data.CellIsLand[c])
                    {
                        float hs = data.CellHotspotIntensity[c];
                        Color ocean = data.CellCrustType[c] == CrustType.Continental
                            ? new Color(0.14f, 0.25f, 0.38f)
                            : new Color(0.07f, 0.13f, 0.24f);
                        colors[c] = Color.Lerp(ocean, new Color(1.0f, 0.35f, 0.75f), Mathf.Clamp01(hs * 1.2f));
                    }
                    else
                    {
                        float anc = Mathf.Clamp01(data.CellAncientOrogeny[c]);
                        float hs = Mathf.Clamp01(data.CellHotspotIntensity[c]);
                        Color col = Color.Lerp(new Color(0.28f, 0.32f, 0.30f), new Color(0.76f, 0.38f, 1.0f), anc);
                        col = Color.Lerp(col, new Color(1.0f, 0.55f, 0.15f), hs);
                        colors[c] = col;
                    }
                }
                break;
            }

            case EMapViewMode.Temperature:
            {
                for (int c = 0; c < n; c++)
                {
                    float t = data.CellTemperature[c];
                    Color col = t < 0.5f
                        ? Color.Lerp(new Color(0.78f, 0.90f, 1.0f), new Color(0.32f, 0.78f, 0.42f), t * 2f)
                        : Color.Lerp(new Color(0.32f, 0.78f, 0.42f), new Color(0.95f, 0.26f, 0.10f), (t - 0.5f) * 2f);
                    if (!data.CellIsLand[c]) col *= 0.62f;
                    col.a = 1f;
                    colors[c] = col;
                }
                break;
            }

            case EMapViewMode.Biomes:
            {
                Span<int> neighbors = stackalloc int[64];
                double halfW = mesh.WorldWidth * 0.5;
                for (int c = 0; c < n; c++)
                {
                    if (!data.CellIsLand[c])
                    {
                        Color seaCol = EvaluateOceanBathymetryColor(mesh, data, c, halfW, neighbors, reliefStrength: 0.28f);
                        float seaIce = data.CellModernIce[c];
                        if (seaIce > 0.12f)
                            seaCol = Color.Lerp(seaCol, new Color(0.84f, 0.92f, 0.98f), Mathf.Clamp01((seaIce - 0.12f) / 0.60f));
                        colors[c] = seaCol;
                        continue;
                    }

                    Color col = GetBiomeColor((BiomeType)data.CellBiomeId[c]);
                    if (!data.CellIsLake[c])
                    {
                        col *= ComputeHillshade(mesh, data, c, halfW, neighbors);
                    }
                    col.a = 1f;
                    colors[c] = col;
                }
                break;
            }

            case EMapViewMode.Realms:
            {
                Span<int> neighbors = stackalloc int[64];
                double halfW = mesh.WorldWidth * 0.5;
                for (int c = 0; c < n; c++)
                {
                    if (!data.CellIsLand[c])
                    {
                        Color sea = EvaluateOceanBathymetryColor(mesh, data, c, halfW, neighbors, reliefStrength: 0.18f) * 0.82f;
                        sea.a = 1f;
                        float seaIce = data.CellModernIce[c];
                        if (seaIce > 0.18f) sea = Color.Lerp(sea, new Color(0.80f, 0.88f, 0.96f), (seaIce - 0.18f) * 0.85f);
                        colors[c] = sea;
                        continue;
                    }
                    if (data.CellIsLake[c])
                    {
                        colors[c] = new Color32(46, 138, 206, 255);
                        continue;
                    }

                    int rId = data.CellRealmId[c];
                    Color col;
                    if (rId > 0)
                    {
                        col = GetRealmColor(rId, data.Config.Seed);
                        // Slight brightness variation by province development so rich heartlands glow
                        int pid = data.CellProvinceId[c];
                        if (pid > 0 && pid <= data.NumProvinces)
                        {
                            float devT = Mathf.Clamp01(data.Provinces[pid - 1].Development / 85f);
                            col *= (0.86f + devT * 0.22f);
                        }
                    }
                    else
                    {
                        // Uncolonized frontier / polar wasteland shown in clean muted parchment relief
                        col = data.CellModernIce[c] >= 0.35f
                            ? new Color(0.86f, 0.90f, 0.94f)
                            : Color.Lerp(new Color(0.56f, 0.54f, 0.48f), new Color(0.42f, 0.39f, 0.34f), Mathf.Clamp01(data.CellElevation[c]));
                    }
                    col *= ComputeHillshade(mesh, data, c, halfW, neighbors);
                    col.a = 1f;
                    colors[c] = col;
                }
                break;
            }

            case EMapViewMode.Provinces:
            {
                Span<int> neighbors = stackalloc int[64];
                double halfW = mesh.WorldWidth * 0.5;
                int pCount = Math.Max(1, data.NumProvinces + 1);
                Color32[] provPalette = BuildDistinctPalette(pCount, data.Config.Seed + 409);

                for (int c = 0; c < n; c++)
                {
                    int pid = data.CellProvinceId[c];
                    if (pid <= 0 || pid > data.NumProvinces)
                    {
                        colors[c] = new Color32(18, 42, 82, 255);
                        continue;
                    }

                    ProvinceInfo p = data.Provinces[pid - 1];
                    if (p.IsSeaZone)
                    {
                        // Subtle distinct maritime tones for Paradox sea zones!
                        Color seaCol = Color.Lerp(new Color(0.08f, 0.22f, 0.44f), (Color)provPalette[pid], 0.16f);
                        if (data.CellCrustType[c] == CrustType.Continental) seaCol *= 1.25f;
                        seaCol.a = 1f;
                        colors[c] = seaCol;
                    }
                    else if (p.IsLake)
                    {
                        colors[c] = new Color32(55, 165, 232, 255);
                    }
                    else if (p.IsImpassable)
                    {
                        colors[c] = new Color32(198, 208, 218, 255);
                    }
                    else
                    {
                        Color col = Color.Lerp(provPalette[pid], new Color(0.88f, 0.85f, 0.78f), 0.18f);
                        col *= ComputeHillshade(mesh, data, c, halfW, neighbors);
                        col.a = 1f;
                        colors[c] = col;
                    }
                }
                break;
            }

            case EMapViewMode.States:
            {
                Span<int> neighbors = stackalloc int[64];
                double halfW = mesh.WorldWidth * 0.5;
                Color32[] stPalette = BuildDistinctPalette(Math.Max(1, data.NumStates + 1), data.Config.Seed + 733);

                for (int c = 0; c < n; c++)
                {
                    if (!data.CellIsLand[c])
                    {
                        colors[c] = data.CellCrustType[c] == CrustType.Continental
                            ? new Color32(26, 70, 118, 255)
                            : new Color32(12, 32, 66, 255);
                        continue;
                    }
                    if (data.CellIsLake[c])
                    {
                        colors[c] = new Color32(52, 155, 224, 255);
                        continue;
                    }
                    int sid = data.CellStateId[c];
                    Color col = (sid > 0 && sid < stPalette.Length) ? (Color)stPalette[sid] : new Color(0.45f, 0.48f, 0.46f);
                    col *= ComputeHillshade(mesh, data, c, halfW, neighbors);
                    col.a = 1f;
                    colors[c] = col;
                }
                break;
            }

            case EMapViewMode.Regions:
            {
                Span<int> neighbors = stackalloc int[64];
                double halfW = mesh.WorldWidth * 0.5;
                Color32[] regPalette = BuildDistinctPalette(Math.Max(1, data.NumRegions + 1), data.Config.Seed + 919);

                for (int c = 0; c < n; c++)
                {
                    if (!data.CellIsLand[c])
                    {
                        colors[c] = data.CellCrustType[c] == CrustType.Continental
                            ? new Color32(26, 70, 118, 255)
                            : new Color32(12, 32, 66, 255);
                        continue;
                    }
                    if (data.CellIsLake[c])
                    {
                        colors[c] = new Color32(52, 155, 224, 255);
                        continue;
                    }
                    int rid = data.CellRegionId[c];
                    Color col = (rid > 0 && rid < regPalette.Length) ? (Color)regPalette[rid] : new Color(0.45f, 0.48f, 0.46f);
                    col *= ComputeHillshade(mesh, data, c, halfW, neighbors);
                    col.a = 1f;
                    colors[c] = col;
                }
                break;
            }

            case EMapViewMode.SoilFertility:
            {
                for (int c = 0; c < n; c++)
                {
                    if (!data.CellIsLand[c])
                    {
                        colors[c] = new Color32(16, 36, 66, 255);
                    }
                    else if (data.CellIsLake[c])
                    {
                        colors[c] = new Color32(55, 168, 238, 255);
                    }
                    else if (data.CellModernIce[c] >= 0.35f)
                    {
                        colors[c] = new Color32(218, 230, 242, 255);
                    }
                    else
                    {
                        float f = Mathf.Clamp01(data.CellSoilFertility[c]);
                        Color col;
                        if (f < 0.25f)
                            col = Color.Lerp(new Color(0.56f, 0.48f, 0.38f), new Color(0.76f, 0.64f, 0.34f), f / 0.25f);
                        else if (f < 0.58f)
                            col = Color.Lerp(new Color(0.76f, 0.64f, 0.34f), new Color(0.28f, 0.68f, 0.30f), (f - 0.25f) / 0.33f);
                        else
                            col = Color.Lerp(new Color(0.28f, 0.68f, 0.30f), new Color(0.06f, 0.48f, 0.22f), (f - 0.58f) / 0.42f);
                        if (f > 0.82f)
                            col = Color.Lerp(col, new Color(0.45f, 0.92f, 0.32f), (f - 0.82f) / 0.18f);
                        colors[c] = col;
                    }
                }
                break;
            }

            case EMapViewMode.Volcanism:
            {
                for (int c = 0; c < n; c++)
                {
                    float v = Mathf.Clamp01(data.CellVolcanism[c]);
                    float imp = Mathf.Clamp01(data.CellImpactIntensity[c]);
                    Color baseCol = data.CellIsLand[c]
                        ? Color.Lerp(new Color(0.18f, 0.20f, 0.22f), new Color(0.32f, 0.30f, 0.28f), Mathf.Clamp01(data.CellElevation[c]))
                        : (data.CellCrustType[c] == CrustType.Continental ? new Color(0.09f, 0.15f, 0.24f) : new Color(0.04f, 0.07f, 0.14f));

                    if (v > 0.05f)
                    {
                        Color glow = v < 0.5f
                            ? Color.Lerp(new Color(0.45f, 0.10f, 0.08f), new Color(0.95f, 0.36f, 0.06f), v * 2f)
                            : Color.Lerp(new Color(0.95f, 0.36f, 0.06f), new Color(1.00f, 0.92f, 0.35f), (v - 0.5f) * 2f);
                        baseCol = Color.Lerp(baseCol, glow, Mathf.Clamp01(v * 1.25f));
                    }
                    if (imp > 0.25f)
                    {
                        baseCol = Color.Lerp(baseCol, new Color(0.68f, 0.32f, 0.95f), imp * 0.45f);
                    }
                    colors[c] = baseCol;
                }
                break;
            }

            case EMapViewMode.Resources:
            {
                Span<int> neighbors = stackalloc int[64];
                double halfW = mesh.WorldWidth * 0.5;
                for (int c = 0; c < n; c++)
                {
                    if (!data.CellIsLand[c])
                    {
                        colors[c] = data.CellCrustType[c] == CrustType.Continental
                            ? new Color32(28, 56, 86, 255)
                            : new Color32(12, 24, 44, 255);
                    }
                    else if (data.CellIsLake[c])
                    {
                        colors[c] = new Color32(42, 108, 162, 255);
                    }
                    else
                    {
                        float e = Mathf.Clamp01(data.CellElevation[c]);
                        Color col = Color.Lerp(new Color(0.24f, 0.28f, 0.26f), new Color(0.44f, 0.42f, 0.39f), e);
                        if (data.CellImpactIntensity[c] > 0.20f)
                            col = Color.Lerp(col, new Color(0.55f, 0.34f, 0.72f), data.CellImpactIntensity[c] * 0.55f);
                        else if (data.CellAncientOrogeny[c] > 0.20f)
                            col = Color.Lerp(col, new Color(0.46f, 0.36f, 0.30f), data.CellAncientOrogeny[c] * 0.35f);
                        col *= ComputeHillshade(mesh, data, c, halfW, neighbors);
                        col.a = 1f;
                        colors[c] = col;
                    }
                }
                break;
            }

            case EMapViewMode.Rainfall:
            {
                for (int c = 0; c < n; c++)
                {
                    if (!data.CellIsLand[c])
                    {
                        colors[c] = new Color32(16, 36, 68, 255);
                    }
                    else if (data.CellIsLake[c])
                    {
                        colors[c] = new Color32(70, 195, 255, 255);
                    }
                    else
                    {
                        float r = Mathf.Clamp01(data.CellRainfall[c]);
                        Color col;
                        if (r < 0.25f)
                            col = Color.Lerp(new Color(0.84f, 0.64f, 0.34f), new Color(0.76f, 0.78f, 0.36f), r / 0.25f);
                        else if (r < 0.58f)
                            col = Color.Lerp(new Color(0.76f, 0.78f, 0.36f), new Color(0.22f, 0.68f, 0.42f), (r - 0.25f) / 0.33f);
                        else
                            col = Color.Lerp(new Color(0.22f, 0.68f, 0.42f), new Color(0.06f, 0.34f, 0.62f), (r - 0.58f) / 0.42f);
                        colors[c] = col;
                    }
                }
                break;
            }

            case EMapViewMode.Glaciation:
            {
                for (int c = 0; c < n; c++)
                {
                    float paleo = Mathf.Clamp01(data.CellPaleoIce[c]);
                    float modern = Mathf.Clamp01(data.CellModernIce[c]);
                    float scour = Mathf.Clamp01(-data.CellErosionDelta[c] * 6.5f);

                    if (!data.CellIsLand[c])
                    {
                        // Highlight fjord coastal scour + Arctic/Antarctic sea ice pack!
                        Color baseSea = data.CellCrustType[c] == CrustType.Continental
                            ? new Color(0.12f, 0.28f, 0.44f)
                            : new Color(0.05f, 0.11f, 0.24f);
                        if (scour > 0.15f)
                            baseSea = Color.Lerp(baseSea, new Color(0.18f, 0.85f, 0.92f), scour * 0.85f);
                        else if (paleo > 0.1f)
                            baseSea = Color.Lerp(baseSea, new Color(0.32f, 0.56f, 0.78f), paleo * 0.55f);
                        if (modern > 0.12f)
                            baseSea = Color.Lerp(baseSea, new Color(0.86f, 0.94f, 1.00f), Mathf.Clamp01((modern - 0.12f) / 0.60f));
                        colors[c] = baseSea;
                    }
                    else if (data.CellIsLake[c])
                    {
                        colors[c] = new Color32(55, 185, 255, 255);
                    }
                    else
                    {
                        Color col = Color.Lerp(new Color(0.28f, 0.33f, 0.30f), new Color(0.42f, 0.74f, 0.95f), paleo);
                        col = Color.Lerp(col, new Color(0.96f, 0.98f, 1.00f), modern);
                        if (scour > 0.12f && modern < 0.5f)
                            col = Color.Lerp(col, new Color(0.55f, 0.42f, 0.96f), scour * 0.55f);
                        colors[c] = col;
                    }
                }
                break;
            }

            case EMapViewMode.Watersheds:
            {
                int wsCount = Math.Max(1, data.NumWatersheds + 1);
                Color32[] wsPalette = BuildDistinctPalette(Math.Min(256, wsCount), data.Config.Seed + 97);
                for (int c = 0; c < n; c++)
                {
                    if (!data.CellIsLand[c])
                    {
                        colors[c] = new Color32(14, 38, 76, 255);
                    }
                    else if (data.CellIsLake[c])
                    {
                        colors[c] = new Color32(65, 190, 255, 255);
                    }
                    else
                    {
                        int ws = data.CellWatershedId[c];
                        Color col = ws > 0 ? (Color)wsPalette[ws % wsPalette.Length] : new Color(0.35f, 0.38f, 0.36f);
                        float elevShade = 0.82f + 0.30f * Mathf.Clamp01(data.CellElevation[c]);
                        col *= elevShade;
                        col.a = 1f;
                        colors[c] = col;
                    }
                }
                break;
            }

            case EMapViewMode.TerrainRelief:
            default:
            {
                Span<int> neighbors = stackalloc int[64];
                double halfW = mesh.WorldWidth * 0.5;

                for (int c = 0; c < n; c++)
                {
                    float e = data.CellElevation[c];
                    Color col;
                    if (!data.CellIsLand[c])
                    {
                        col = EvaluateOceanBathymetryColor(mesh, data, c, halfW, neighbors, reliefStrength: 0.35f);

                        // Polar Arctic / Antarctic pack ice over freezing oceans
                        float seaIce = data.CellModernIce[c];
                        if (seaIce > 0.12f)
                            col = Color.Lerp(col, new Color(0.84f, 0.92f, 0.98f), Mathf.Clamp01((seaIce - 0.12f) / 0.60f));
                    }
                    else if (data.CellIsLake[c])
                    {
                        col = new Color(0.20f, 0.62f, 0.92f);
                    }
                    else
                    {
                        if (e < 0.14f)
                            col = Color.Lerp(new Color(0.20f, 0.50f, 0.24f), new Color(0.36f, 0.60f, 0.27f), e / 0.14f);
                        else if (e < 0.36f)
                            col = Color.Lerp(new Color(0.36f, 0.60f, 0.27f), new Color(0.66f, 0.62f, 0.34f), (e - 0.14f) / 0.22f);
                        else if (e < 0.62f)
                            col = Color.Lerp(new Color(0.66f, 0.62f, 0.34f), new Color(0.50f, 0.38f, 0.28f), (e - 0.36f) / 0.26f);
                        else if (e < 0.82f)
                            col = Color.Lerp(new Color(0.50f, 0.38f, 0.28f), new Color(0.62f, 0.58f, 0.56f), (e - 0.62f) / 0.20f);
                        else
                            col = Color.Lerp(new Color(0.62f, 0.58f, 0.56f), new Color(0.96f, 0.97f, 0.99f), Mathf.Clamp01((e - 0.82f) / 0.18f));

                        // Emergent delta & floodplain wetlands add a subtle lush marshland tint in Terrain Relief
                        float wet = data.CellWetlandIntensity != null ? data.CellWetlandIntensity[c] : 0f;
                        if (wet > 0.48f)
                            col = Color.Lerp(col, new Color(0.18f, 0.46f, 0.36f), Mathf.Clamp01((wet - 0.48f) / 0.42f) * 0.65f);

                        // Present-day ice caps & alpine glaciers blend cleanly onto terrain relief
                        float modernIce = data.CellModernIce[c];
                        if (modernIce > 0.15f)
                            col = Color.Lerp(col, new Color(0.93f, 0.96f, 1.0f), Mathf.Clamp01((modernIce - 0.15f) / 0.65f));

                        col *= ComputeHillshade(mesh, data, c, halfW, neighbors);
                    }

                    col.a = 1f;
                    colors[c] = col;
                }
                break;
            }
        }

        // Visually consolidate cordoned extreme polar caps into one clean frosted impassable cap
        // (toggleable off via Polar Debug so underlying polar cells remain inspectable anytime)
        if (hidePolarCaps && data.CellIsPolarCordoned != null && data.PolarCordonedCellCount > 0)
        {
            Color32 capColor;
            switch (viewMode)
            {
                case EMapViewMode.Volcanism:
                case EMapViewMode.Resources:
                case EMapViewMode.AncientOrogeny:
                case EMapViewMode.SoilFertility:
                case EMapViewMode.Rainfall:
                    capColor = new Color32(30, 42, 58, 255);
                    break;
                case EMapViewMode.TectonicPlates:
                case EMapViewMode.CrustType:
                case EMapViewMode.Watersheds:
                    capColor = new Color32(46, 62, 82, 255);
                    break;
                default:
                    capColor = new Color32(214, 226, 238, 255);
                    break;
            }

            for (int c = 0; c < n; c++)
            {
                if (data.CellIsPolarCordoned[c])
                    colors[c] = capColor;
            }
        }

        return colors;
    }

    /// <summary>
    /// Smooth multi-stop oceanographic bathymetry palette driven continuously by actual seafloor depth
    /// (littoral shallows -> continental shelf -> slope/mid-ocean ridge -> abyssal plain -> hadal trench)
    /// with subtle underwater relief hillshading and zero harsh binary shelf-color cliff.
    /// </summary>
    private static Color EvaluateOceanBathymetryColor(
        DualMesh mesh, WorldMapData data, int cellId, double halfW, Span<int> neighbors, float reliefStrength)
    {
        float depth = Mathf.Clamp01(-data.CellElevation[cellId]);
        Color col;

        if (depth < 0.08f)
        {
            // Littoral coastal shallows & turquoise bays
            col = Color.Lerp(new Color(0.25f, 0.60f, 0.78f), new Color(0.18f, 0.49f, 0.70f), depth / 0.08f);
        }
        else if (depth < 0.24f)
        {
            // Continental shelf & shallow banks
            col = Color.Lerp(new Color(0.18f, 0.49f, 0.70f), new Color(0.11f, 0.34f, 0.57f), (depth - 0.08f) / 0.16f);
        }
        else if (depth < 0.48f)
        {
            // Continental slope & elevated mid-ocean ridges
            col = Color.Lerp(new Color(0.11f, 0.34f, 0.57f), new Color(0.07f, 0.20f, 0.43f), (depth - 0.24f) / 0.24f);
        }
        else if (depth < 0.76f)
        {
            // Deep abyssal plain
            col = Color.Lerp(new Color(0.07f, 0.20f, 0.43f), new Color(0.035f, 0.10f, 0.27f), (depth - 0.48f) / 0.28f);
        }
        else
        {
            // Hadal subduction trenches
            col = Color.Lerp(new Color(0.035f, 0.10f, 0.27f), new Color(0.015f, 0.04f, 0.14f), (depth - 0.76f) / 0.24f);
        }

        // Subtle coastal shimmer on immediate 1-cell shoreline water (except right on sheer abyssal trenches)
        if (data.CellCoastDistance[cellId] == 1 && depth < 0.55f)
        {
            col = Color.Lerp(col, new Color(0.28f, 0.64f, 0.80f), 0.22f);
        }

        if (reliefStrength > 0.01f)
        {
            float hs = ComputeHillshade(mesh, data, cellId, halfW, neighbors);
            col *= Mathf.Lerp(1.0f, hs, reliefStrength);
            col.a = 1f;
        }
        return col;
    }

    private static float ComputeHillshade(DualMesh mesh, WorldMapData data, int cellId, double halfW, Span<int> neighbors)
    {
        float e = data.CellElevation[cellId];
        int nCount = mesh.GetCellNeighbors(cellId, neighbors);
        int limit = Math.Min(nCount, neighbors.Length);
        if (limit <= 0) return 1f;

        float slopeLight = 0f;
        if (mesh.IsSpherical)
        {
            Point3D p3 = mesh.CellSites3D[cellId];
            // Fixed global 3D directional illumination eliminates any polar lighting pinwheel
            const double sunX = -0.55, sunY = 0.55, sunZ = -0.62;
            for (int i = 0; i < limit; i++)
            {
                int nb = neighbors[i];
                Point3D q3 = mesh.CellSites3D[nb];
                double dot = (q3.X - p3.X) * sunX + (q3.Y - p3.Y) * sunY + (q3.Z - p3.Z) * sunZ;
                float de = data.CellElevation[nb] - e;
                slopeLight += dot > 0.0 ? -de : de;
            }
            return Mathf.Clamp(1.0f + (slopeLight / limit) * 1.45f, 0.76f, 1.24f);
        }

        Point2D p = mesh.CellSites[cellId];
        for (int i = 0; i < limit; i++)
        {
            int nb = neighbors[i];
            Point2D q = mesh.CellSites[nb];
            double dx = q.X - p.X;
            if (mesh.IsCylindrical)
            {
                if (dx > halfW) dx -= mesh.WorldWidth;
                else if (dx < -halfW) dx += mesh.WorldWidth;
            }
            double dy = q.Y - p.Y;
            float de = data.CellElevation[nb] - e;
            slopeLight += (float)((-dx + dy) > 0.0 ? -de : de);
        }
        return Mathf.Clamp(1.0f + (slopeLight / limit) * 1.45f, 0.76f, 1.24f);
    }

    /// <summary>
    /// Renders all enabled stackable overlays (color-coded tectonic boundaries, ancient sutures,
    /// plate motion direction arrows, volcanic hotspots + tracks, and optional cell wireframe)
    /// into a single transparent <see cref="RenderTexture"/>.
    /// </summary>
    public static RenderTexture RenderOverlays(WorldMapData data, Vector2Int renderSize, MapOverlayOptions options)
    {
        if (data == null || data.Mesh == null) return null;

        bool anyEnabled = options.ShowPlateBoundaries || options.ShowPlateArrows ||
                          options.ShowAncientSutures || options.ShowHotspots || options.ShowCellWireframe;
        if (!anyEnabled) return null;

        DualMesh mesh = data.Mesh;
        var verts = new List<Vector3>(16384);
        var cols = new List<Color32>(16384);
        var tris = new List<int>(24576);

        float worldScale = (float)mesh.WorldWidth;

        // 1. Optional subtle Voronoi cell wireframe
        if (options.ShowCellWireframe)
        {
            float wireWidth = Mathf.Max(0.35f, worldScale / 2600f);
            Color32 wireCol = new Color32(255, 255, 255, 42);
            double halfW = mesh.WorldWidth * 0.5;
            for (int e = 0; e < mesh.NumEdges; e++)
            {
                mesh.GetEdgeTriangles(e, out int tA, out int tB);
                if (tB < 0) continue;
                Point2D a = mesh.TriangleCentroids[tA];
                Point2D b = mesh.TriangleCentroids[tB];
                if (mesh.IsCylindrical && Math.Abs(a.X - b.X) > halfW) continue;
                AppendSegmentQuad(verts, cols, tris, a, b, wireWidth, wireCol);
            }
        }

        // 2. Ancient orogeny suture lines (purple)
        if (options.ShowAncientSutures)
        {
            float sutureWidth = Mathf.Max(1.4f, worldScale / 550f);
            double halfW = mesh.WorldWidth * 0.5;
            for (int e = 0; e < mesh.NumEdges; e++)
            {
                if (!data.EdgeIsAncientSuture[e]) continue;
                mesh.GetEdgeCells(e, out int cA, out int cB);
                Point2D a = mesh.CellSites[cA];
                Point2D b = mesh.CellSites[cB];
                if (mesh.IsCylindrical && Math.Abs(a.X - b.X) > halfW) continue;
                AppendSegmentQuad(verts, cols, tris, a, b, sutureWidth, ColorAncientSuture);
            }
        }

        // 3. Color-coded active tectonic plate boundaries along dual Voronoi edges
        if (options.ShowPlateBoundaries)
        {
            float bndWidth = Mathf.Max(2.2f, worldScale / 360f);
            double halfW = mesh.WorldWidth * 0.5;
            for (int e = 0; e < mesh.NumEdges; e++)
            {
                PlateBoundaryType bType = data.EdgePlateBoundary[e];
                if (bType == PlateBoundaryType.None) continue;

                mesh.GetEdgeTriangles(e, out int tA, out int tB);
                if (tB < 0) continue;

                Point2D a = mesh.TriangleCentroids[tA];
                Point2D b = mesh.TriangleCentroids[tB];
                if (mesh.IsCylindrical && Math.Abs(a.X - b.X) > halfW) continue;

                Color32 color = GetBoundaryColor(bType);
                AppendSegmentQuad(verts, cols, tris, a, b, bndWidth, color);
            }
        }

        // 4. Volcanic hotspots & trailing island/seamount tracks
        if (options.ShowHotspots && data.Hotspots != null)
        {
            float trackWidth = Mathf.Max(1.5f, worldScale / 620f);
            float plumeRadius = Mathf.Max(5.5f, worldScale / 180f);
            double halfW = mesh.WorldWidth * 0.5;

            for (int h = 0; h < data.Hotspots.Length; h++)
            {
                HotspotTrack track = data.Hotspots[h];
                if (track.TrackPositions != null && track.TrackPositions.Length > 1)
                {
                    for (int s = 0; s < track.TrackPositions.Length - 1; s++)
                    {
                        Point2D p0 = track.TrackPositions[s];
                        Point2D p1 = track.TrackPositions[s + 1];
                        if (mesh.IsCylindrical && Math.Abs(p0.X - p1.X) > halfW) continue;
                        float fade = 1f - (float)s / track.TrackPositions.Length;
                        byte alpha = (byte)Mathf.Clamp(Mathf.RoundToInt(230f * fade), 60, 230);
                        AppendSegmentQuad(verts, cols, tris, p0, p1, trackWidth, new Color32(255, 165, 60, alpha));
                        AppendDiamond(verts, cols, tris, p1, plumeRadius * (0.35f + 0.35f * fade), new Color32(255, 140, 50, alpha));
                    }
                }

                // Active mantle plume head marker (dark ring + vivid magenta core)
                AppendDiamond(verts, cols, tris, track.PlumePosition, plumeRadius * 1.25f, new Color32(20, 10, 25, 240));
                AppendDiamond(verts, cols, tris, track.PlumePosition, plumeRadius * 0.85f, ColorHotspotPlume);
            }
        }

        // 5. Spherical Euler-pole plate direction arrows sampled evenly across the globe
        if (options.ShowPlateArrows)
        {
            int colsGrid = 14;
            int rowsGrid = 7;
            float baseArrowLen = worldScale / 36f;
            float baseArrowThick = Mathf.Max(1.8f, worldScale / 520f);

            for (int r = 0; r < rowsGrid; r++)
            {
                double y = ((r + 0.5) / rowsGrid) * mesh.WorldHeight;
                for (int c = 0; c < colsGrid; c++)
                {
                    double x = ((c + 0.5) / colsGrid) * mesh.WorldWidth;
                    int cellId = mesh.FindNearestCell(new Point2D(x, y));
                    if (cellId < 0) continue;

                    float vx = data.CellPlateVelX[cellId];
                    float vy = data.CellPlateVelY[cellId];
                    float speed = Mathf.Sqrt(vx * vx + vy * vy);
                    if (speed < 0.05f) continue;

                    float len = baseArrowLen * Mathf.Clamp(speed, 0.35f, 1.35f);
                    Vector2 dir = new Vector2(vx / speed, vy / speed);
                    Point2D center = new Point2D(x, y);

                    // Dark outline behind crisp white arrow so it's legible on both snowcaps and ocean
                    AppendArrow(verts, cols, tris, center, dir, len + 2.5f, baseArrowThick * 1.85f, new Color32(15, 20, 28, 220));
                    AppendArrow(verts, cols, tris, center, dir, len, baseArrowThick, new Color32(250, 252, 255, 240));
                }
            }
        }

        if (verts.Count == 0) return null;

        return BlitVertexColorGeometry(verts, cols, tris, mesh.WorldWidth, mesh.WorldHeight, renderSize, "DualMesh_Overlays");
    }

    /// <summary>
    /// Renders the selected cell (bright gold/red) and all its immediate neighboring cells (cyan)
    /// into a transparent <see cref="RenderTexture"/> (supports cylindrical seam wrapping).
    /// </summary>
    public static RenderTexture RenderSelectionHighlight(WorldMapData data, int selectedCellId, Vector2Int renderSize)
    {
        if (data == null || data.Mesh == null || selectedCellId < 0 || selectedCellId >= data.NumCells)
            return null;

        DualMesh mesh = data.Mesh;
        var verts = new List<Vector3>(256);
        var cols = new List<Color32>(256);
        var tris = new List<int>(512);

        Span<int> neighbors = stackalloc int[64];
        int nCount = mesh.GetCellNeighbors(selectedCellId, neighbors);
        int limit = Math.Min(nCount, neighbors.Length);

        float borderWidth = Mathf.Max(1.0f, (float)mesh.WorldWidth / 900f);

        // Draw neighbor highlights first (cyan fill + brighter cyan border)
        Color32 nbFill = new Color32(40, 225, 255, 115);
        Color32 nbBorder = new Color32(120, 245, 255, 235);
        for (int i = 0; i < limit; i++)
        {
            AppendCellPolygonWithBorder(mesh, neighbors[i], verts, cols, tris, nbFill, nbBorder, borderWidth);
        }

        // Draw selected cell on top (vivid gold/orange fill + crisp white/red border)
        Color32 selFill = new Color32(255, 210, 35, 165);
        Color32 selBorder = new Color32(255, 55, 45, 255);
        AppendCellPolygonWithBorder(mesh, selectedCellId, verts, cols, tris, selFill, selBorder, borderWidth * 1.5f);

        if (verts.Count == 0) return null;

        return BlitVertexColorGeometry(verts, cols, tris, mesh.WorldWidth, mesh.WorldHeight, renderSize, "DualMesh_Selection");
    }

    public static Color32 GetBoundaryColor(PlateBoundaryType type)
    {
        switch (type)
        {
            case PlateBoundaryType.ConvergentCollision: return ColorConvergentCollision;
            case PlateBoundaryType.ConvergentSubduction: return ColorConvergentSubduction;
            case PlateBoundaryType.ConvergentOceanicArc: return ColorConvergentOceanicArc;
            case PlateBoundaryType.DivergentRidge: return ColorDivergentRidge;
            case PlateBoundaryType.DivergentRift: return ColorDivergentRift;
            case PlateBoundaryType.Transform: return ColorTransform;
            default: return new Color32(0, 0, 0, 0);
        }
    }

    private static void AppendCellPolygonWithBorder(
        DualMesh mesh,
        int cellId,
        List<Vector3> verts,
        List<Color32> cols,
        List<int> tris,
        Color32 fillColor,
        Color32 borderColor,
        float borderWidth)
    {
        Span<Point2D> poly = stackalloc Point2D[64];
        int count = mesh.GetCellPolygon(cellId, poly);
        if (count < 3 || count > poly.Length) return;

        AppendFilledPoly(verts, cols, tris, poly, count, 0.0, fillColor);
        AppendPolyOutline(verts, cols, tris, poly, count, 0.0, borderWidth, borderColor);

        if (mesh.IsCylindrical)
        {
            double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                if (poly[i].X < minX) minX = poly[i].X;
                if (poly[i].X > maxX) maxX = poly[i].X;
            }
            if (minX < 0.0)
            {
                AppendFilledPoly(verts, cols, tris, poly, count, mesh.WorldWidth, fillColor);
                AppendPolyOutline(verts, cols, tris, poly, count, mesh.WorldWidth, borderWidth, borderColor);
            }
            else if (maxX > mesh.WorldWidth)
            {
                AppendFilledPoly(verts, cols, tris, poly, count, -mesh.WorldWidth, fillColor);
                AppendPolyOutline(verts, cols, tris, poly, count, -mesh.WorldWidth, borderWidth, borderColor);
            }
        }
    }

    private static void AppendFilledPoly(
        List<Vector3> verts, List<Color32> cols, List<int> tris,
        Span<Point2D> poly, int count, double shiftX, Color32 color)
    {
        int baseIdx = verts.Count;
        for (int i = 0; i < count; i++)
        {
            verts.Add(new Vector3((float)(poly[i].X + shiftX), (float)poly[i].Y, 0f));
            cols.Add(color);
        }
        for (int j = 1; j < count - 1; j++)
        {
            tris.Add(baseIdx);
            tris.Add(baseIdx + j + 1);
            tris.Add(baseIdx + j);
        }
    }

    private static void AppendPolyOutline(
        List<Vector3> verts, List<Color32> cols, List<int> tris,
        Span<Point2D> poly, int count, double shiftX, float width, Color32 color)
    {
        for (int i = 0; i < count; i++)
        {
            Point2D a = new Point2D(poly[i].X + shiftX, poly[i].Y);
            Point2D b = new Point2D(poly[(i + 1) % count].X + shiftX, poly[(i + 1) % count].Y);
            AppendSegmentQuad(verts, cols, tris, a, b, width, color);
        }
    }

    private static void AppendSegmentQuad(
        List<Vector3> verts, List<Color32> cols, List<int> tris,
        Point2D a, Point2D b, float thickness, Color32 color)
    {
        float dx = (float)(b.X - a.X);
        float dy = (float)(b.Y - a.Y);
        float len = Mathf.Sqrt(dx * dx + dy * dy);
        if (len < 1e-4f) return;

        float half = thickness * 0.5f;
        float nx = (-dy / len) * half;
        float ny = (dx / len) * half;

        int idx = verts.Count;
        verts.Add(new Vector3((float)a.X + nx, (float)a.Y + ny, 0f));
        verts.Add(new Vector3((float)a.X - nx, (float)a.Y - ny, 0f));
        verts.Add(new Vector3((float)b.X - nx, (float)b.Y - ny, 0f));
        verts.Add(new Vector3((float)b.X + nx, (float)b.Y + ny, 0f));

        cols.Add(color); cols.Add(color); cols.Add(color); cols.Add(color);

        tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
        tris.Add(idx); tris.Add(idx + 3); tris.Add(idx + 2);
    }

    private static void AppendDiamond(
        List<Vector3> verts, List<Color32> cols, List<int> tris,
        Point2D center, float radius, Color32 color)
    {
        int idx = verts.Count;
        float cx = (float)center.X;
        float cy = (float)center.Y;
        verts.Add(new Vector3(cx, cy + radius, 0f));
        verts.Add(new Vector3(cx + radius, cy, 0f));
        verts.Add(new Vector3(cx, cy - radius, 0f));
        verts.Add(new Vector3(cx - radius, cy, 0f));

        cols.Add(color); cols.Add(color); cols.Add(color); cols.Add(color);

        tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
        tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
    }

    private static void AppendArrow(
        List<Vector3> verts, List<Color32> cols, List<int> tris,
        Point2D center, Vector2 dir, float totalLen, float stemThickness, Color32 color)
    {
        float halfLen = totalLen * 0.5f;
        float headLen = totalLen * 0.36f;
        float headHalfWidth = stemThickness * 2.1f;

        Vector2 tail = new Vector2((float)center.X, (float)center.Y) - dir * halfLen;
        Vector2 headBase = new Vector2((float)center.X, (float)center.Y) + dir * (halfLen - headLen);
        Vector2 tip = new Vector2((float)center.X, (float)center.Y) + dir * halfLen;

        AppendSegmentQuad(verts, cols, tris, new Point2D(tail.x, tail.y), new Point2D(headBase.x, headBase.y), stemThickness, color);

        Vector2 perp = new Vector2(-dir.y, dir.x) * headHalfWidth;
        int idx = verts.Count;
        verts.Add(new Vector3(headBase.x + perp.x, headBase.y + perp.y, 0f));
        verts.Add(new Vector3(headBase.x - perp.x, headBase.y - perp.y, 0f));
        verts.Add(new Vector3(tip.x, tip.y, 0f));

        cols.Add(color); cols.Add(color); cols.Add(color);

        tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
    }

    private static RenderTexture BlitVertexColorGeometry(
        List<Vector3> verts,
        List<Color32> cols,
        List<int> tris,
        double worldWidth,
        double worldHeight,
        Vector2Int renderSize,
        string meshName)
    {
        var mesh = new Mesh { name = meshName };
        if (verts.Count > 65535)
            mesh.indexFormat = IndexFormat.UInt32;

        mesh.SetVertices(verts);
        mesh.SetColors(cols);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();

        var rt = new RenderTexture(renderSize.x, renderSize.y, 0, RenderTextureFormat.ARGB32);
        rt.filterMode = FilterMode.Bilinear;
        rt.Create();

        // Scale from world coordinates [0..worldWidth, 0..worldHeight] into RT pixel coordinates [0..renderSize]
        float sx = renderSize.x / (float)worldWidth;
        float sy = renderSize.y / (float)worldHeight;
        Matrix4x4 mat = Matrix4x4.Scale(new Vector3(sx, sy, 1f));

        GL.wireframe = false;
        rt.BeginPixelRendering();
        {
            GL.Clear(true, true, Color.clear);
            rt.DrawMesh(mesh, GetVertexColorMaterial(), mat);
        }
        rt.EndRendering();

        UnityEngine.Object.Destroy(mesh);
        return rt;
    }

    private static Color32[] BuildDistinctPalette(int count, int seed)
    {
        var rng = new System.Random(seed);
        var palette = new Color32[Mathf.Max(1, count)];
        for (int i = 0; i < palette.Length; i++)
        {
            float h = ((i * 0.61803398875f) + (float)rng.NextDouble() * 0.06f) % 1.0f;
            float s = 0.56f + (float)rng.NextDouble() * 0.24f;
            float v = 0.72f + (float)rng.NextDouble() * 0.20f;
            palette[i] = Color.HSVToRGB(h, s, v);
        }
        return palette;
    }
}
