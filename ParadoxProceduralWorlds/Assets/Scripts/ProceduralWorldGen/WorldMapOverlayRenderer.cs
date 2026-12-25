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
    Continents,
    TectonicPlates,
    CrustType,
    AncientOrogeny,
    Temperature
}

[Serializable]
public struct MapOverlayOptions
{
    public bool ShowPlateBoundaries;
    public bool ShowPlateArrows;
    public bool ShowAncientSutures;
    public bool ShowHotspots;
    public bool ShowCellWireframe;

    public static MapOverlayOptions Default => new MapOverlayOptions
    {
        ShowPlateBoundaries = true,
        ShowPlateArrows = true,
        ShowAncientSutures = true,
        ShowHotspots = true,
        ShowCellWireframe = false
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

    // Color legend constants shared with UI
    public static readonly Color32 ColorConvergentCollision = new Color32(235, 35, 85, 245);
    public static readonly Color32 ColorConvergentSubduction = new Color32(255, 115, 20, 245);
    public static readonly Color32 ColorConvergentOceanicArc = new Color32(255, 175, 55, 240);
    public static readonly Color32 ColorDivergentRidge = new Color32(0, 220, 255, 235);
    public static readonly Color32 ColorDivergentRift = new Color32(75, 130, 255, 240);
    public static readonly Color32 ColorTransform = new Color32(255, 235, 55, 235);
    public static readonly Color32 ColorAncientSuture = new Color32(185, 85, 255, 220);
    public static readonly Color32 ColorHotspotPlume = new Color32(255, 50, 210, 255);
    public static readonly Color32 ColorHotspotTrack = new Color32(255, 160, 75, 220);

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
    /// hillshading in TerrainRelief mode).
    /// </summary>
    public static Color32[] BuildCellPalette(WorldMapData data, EMapViewMode viewMode)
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
                        if (data.CellCrustType[c] == CrustType.Continental)
                        {
                            float t = Mathf.Clamp01((-e) / 0.25f);
                            col = Color.Lerp(new Color(0.22f, 0.56f, 0.76f), new Color(0.14f, 0.40f, 0.64f), t);
                        }
                        else
                        {
                            float t = Mathf.Clamp01((-e - 0.15f) / 0.85f);
                            col = Color.Lerp(new Color(0.11f, 0.30f, 0.54f), new Color(0.03f, 0.09f, 0.25f), t);
                        }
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

                        // Lightweight NW directional hillshade for crisp relief perception
                        int nCount = mesh.GetCellNeighbors(c, neighbors);
                        int limit = Math.Min(nCount, neighbors.Length);
                        float slopeLight = 0f;
                        Point2D p = mesh.CellSites[c];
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
                            // Light from NW (-X, +Y)
                            slopeLight += (float)((-dx + dy) > 0.0 ? -de : de);
                        }
                        if (limit > 0)
                        {
                            float shade = Mathf.Clamp(1.0f + (slopeLight / limit) * 1.4f, 0.78f, 1.22f);
                            col *= shade;
                        }
                    }

                    col.a = 1f;
                    colors[c] = col;
                }
                break;
            }
        }

        return colors;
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
