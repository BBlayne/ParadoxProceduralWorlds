using System;
using System.Collections.Generic;
using System.IO;
using ProceduralWorldGen.DualMesh;
using ProceduralWorldGen.Simulation;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

/// <summary>
/// Live GPU vector map renderer for <see cref="DualMesh"/> + <see cref="WorldMapData"/>.
/// Renders the Voronoi polygons, color-coded tectonic boundaries, ancient sutures, plate direction arrows,
/// volcanic hotspots, Voronoi wireframe, and selected cell+neighbor highlights directly as hardware-rasterized
/// GPU meshes in World Space (aligned 1:1 with the map RawImage bounds).
///
/// Strokes, arrows, and markers extrude in screen-pixel space via <c>Unlit/MapVectorOverlay</c>, keeping
/// lines razor-sharp and constant pixel thickness at any zoom level (SVG-like infinite zoom with zero CPU rebuilds).
/// </summary>
public class VectorWorldMapRenderer : MonoBehaviour
{
    private MeshFilter _baseFilter;
    private MeshRenderer _baseRenderer;
    private Material _baseMaterial;
    private Texture2D _paletteTexture;

    private MeshFilter _overlayFilter;
    private MeshRenderer _overlayRenderer;
    private Material _overlayMaterial;
    private Mesh _overlayMesh;

    private MeshFilter _selectionFilter;
    private MeshRenderer _selectionRenderer;
    private Material _selectionMaterial;
    private Mesh _selectionMesh;

    private RectTransform _boundsTarget;
    private Camera _camera;
    private double _worldWidth = 2048.0;
    private double _worldHeight = 1024.0;
    private bool _initialized;

    public void Initialize(RectTransform mapBoundsRect, Camera targetCamera)
    {
        _boundsTarget = mapBoundsRect;
        _camera = targetCamera != null ? targetCamera : Camera.main;

        if (!_initialized)
        {
            Shader baseShader = Shader.Find("Unlit/MapVectorBase");
            if (baseShader == null)
                baseShader = Resources.Load<Shader>("Shaders/MapVectorBase");
            if (baseShader == null)
                baseShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (baseShader == null)
                baseShader = Shader.Find("Unlit/Texture");

            Shader overlayShader = Shader.Find("Unlit/MapVectorOverlay");
            if (overlayShader == null)
                overlayShader = Resources.Load<Shader>("Shaders/MapVectorOverlay");
            if (overlayShader == null)
                overlayShader = Shader.Find("Sprites/Default");

            _baseMaterial = new Material(baseShader);
            _overlayMaterial = new Material(overlayShader);
            _selectionMaterial = new Material(overlayShader);

            (_baseFilter, _baseRenderer) = CreateLayerObject("VectorBaseLayer", 0f, _baseMaterial, sortingOrder: 1);
            (_overlayFilter, _overlayRenderer) = CreateLayerObject("VectorOverlayLayer", -0.05f, _overlayMaterial, sortingOrder: 2);
            (_selectionFilter, _selectionRenderer) = CreateLayerObject("VectorSelectionLayer", -0.10f, _selectionMaterial, sortingOrder: 3);

            _initialized = true;
        }

        // Keep the scene's OutputImage RawImage as an invisible click/bounds proxy so raycasts & camera bounds stay intact
        if (_boundsTarget != null)
        {
            var rawImg = _boundsTarget.GetComponent<RawImage>();
            if (rawImg != null)
            {
                rawImg.color = Color.clear;
                rawImg.raycastTarget = true;
            }
        }

        SyncTransformToBounds();
    }

    public void SetBaseMeshAndPalette(DualMesh mesh, Mesh filledMesh, Color32[] cellColors)
    {
        if (!_initialized || mesh == null || filledMesh == null)
            return;

        _worldWidth = mesh.WorldWidth;
        _worldHeight = mesh.WorldHeight;

        _baseFilter.sharedMesh = filledMesh;

        if (_paletteTexture != null)
            Destroy(_paletteTexture);

        _paletteTexture = DualMeshUnityMeshBuilder.BuildCellColorTexture(mesh.NumCells, cellColors);
        _baseMaterial.SetTexture("_MainTex", _paletteTexture);
        _baseMaterial.SetFloat("_WorldWidth", (float)_worldWidth);
        _baseMaterial.SetFloat("_WorldHeight", (float)_worldHeight);

        _overlayMaterial.SetFloat("_WorldWidth", (float)_worldWidth);
        _overlayMaterial.SetFloat("_WorldHeight", (float)_worldHeight);
        _selectionMaterial.SetFloat("_WorldWidth", (float)_worldWidth);
        _selectionMaterial.SetFloat("_WorldHeight", (float)_worldHeight);

        SyncTransformToBounds();
    }

    public void UpdatePaletteOnly(int numCells, Color32[] cellColors)
    {
        if (!_initialized || cellColors == null)
            return;

        if (_paletteTexture != null)
            Destroy(_paletteTexture);

        _paletteTexture = DualMeshUnityMeshBuilder.BuildCellColorTexture(numCells, cellColors);
        _baseMaterial.SetTexture("_MainTex", _paletteTexture);
    }

    public void SetOverlays(WorldMapData data, MapOverlayOptions options)
    {
        if (!_initialized) return;

        if (_overlayMesh != null)
        {
            Destroy(_overlayMesh);
            _overlayMesh = null;
        }

        _overlayMesh = BuildVectorOverlayMesh(data, options);
        _overlayFilter.sharedMesh = _overlayMesh;
        _overlayRenderer.enabled = _overlayMesh != null;
    }

    public void SetSelection(WorldMapData data, int selectedCellId)
    {
        if (!_initialized) return;

        if (_selectionMesh != null)
        {
            Destroy(_selectionMesh);
            _selectionMesh = null;
        }

        if (data == null || data.Mesh == null || selectedCellId < 0 || selectedCellId >= data.NumCells)
        {
            _selectionFilter.sharedMesh = null;
            _selectionRenderer.enabled = false;
            return;
        }

        _selectionMesh = BuildVectorSelectionMesh(data, selectedCellId);
        _selectionFilter.sharedMesh = _selectionMesh;
        _selectionRenderer.enabled = _selectionMesh != null;
    }

    /// <summary>
    /// Renders the entire full-globe vector map (active base layer + active vector overlays,
    /// cleanly excluding HUD panels) offscreen at high resolution and writes a PNG to <paramref name="filePath"/>.
    /// </summary>
    public bool CaptureFullMapToPng(string filePath, int widthPx = 4096, int heightPx = 2048, bool includeSelection = false)
    {
        if (!_initialized || _baseFilter == null || _baseFilter.sharedMesh == null || string.IsNullOrEmpty(filePath))
            return false;

        int w = Mathf.Clamp(widthPx, 512, 8192);
        int h = Mathf.Clamp(heightPx, 256, 4096);

        // Preserve exact world aspect ratio
        if (_worldWidth > 0.0 && _worldHeight > 0.0)
        {
            h = Mathf.Clamp(Mathf.RoundToInt((float)(w * (_worldHeight / _worldWidth))), 256, 4096);
        }

        string dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32)
        {
            filterMode = FilterMode.Bilinear,
            antiAliasing = 4
        };
        rt.Create();

        // Scale constant-pixel vector strokes proportionally for 4K output (relative to 1080p baseline)
        float prevOverlayMupp = _overlayMaterial.GetFloat("_MapUnitsPerPixel");
        float prevSelectMupp = _selectionMaterial.GetFloat("_MapUnitsPerPixel");
        float strokeScale = Mathf.Max(1.0f, h / 1080f);
        float exportMupp = (float)(_worldWidth / w) * strokeScale;

        _overlayMaterial.SetFloat("_MapUnitsPerPixel", exportMupp);
        _selectionMaterial.SetFloat("_MapUnitsPerPixel", exportMupp);

        Texture2D tex = null;
        RenderTexture prevActive = RenderTexture.active;
        try
        {
            // SRP / URP-native offscreen CommandBuffer render (sets unity_MatrixVP + unity_ObjectToWorld cleanly)
            Matrix4x4 ortho = Matrix4x4.Ortho(0f, (float)_worldWidth, 0f, (float)_worldHeight, -10f, 10f);
            Matrix4x4 gpuProj = GL.GetGPUProjectionMatrix(ortho, renderIntoTexture: true);

            using (var cmd = new CommandBuffer { name = "CaptureFullMapToPng" })
            {
                cmd.SetRenderTarget(rt);
                cmd.ClearRenderTarget(true, true, new Color(0.03f, 0.06f, 0.12f, 1f));
                cmd.SetViewProjectionMatrices(Matrix4x4.identity, gpuProj);

                cmd.DrawMesh(_baseFilter.sharedMesh, Matrix4x4.identity, _baseMaterial, 0, 0);

                if (_overlayRenderer != null && _overlayRenderer.enabled && _overlayFilter.sharedMesh != null)
                {
                    cmd.DrawMesh(_overlayFilter.sharedMesh, Matrix4x4.identity, _overlayMaterial, 0, 0);
                }

                if (includeSelection && _selectionRenderer != null && _selectionRenderer.enabled && _selectionFilter.sharedMesh != null)
                {
                    cmd.DrawMesh(_selectionFilter.sharedMesh, Matrix4x4.identity, _selectionMaterial, 0, 0);
                }

                Graphics.ExecuteCommandBuffer(cmd);
            }

            RenderTexture.active = rt;
            tex = new Texture2D(w, h, TextureFormat.RGB24, mipChain: false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, recalculateMipMaps: false);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);

            byte[] png = tex.EncodeToPNG();
            File.WriteAllBytes(filePath, png);
            return true;
        }
        finally
        {
            RenderTexture.active = prevActive;
            _overlayMaterial.SetFloat("_MapUnitsPerPixel", prevOverlayMupp);
            _selectionMaterial.SetFloat("_MapUnitsPerPixel", prevSelectMupp);

            if (tex != null) Destroy(tex);
            rt.Release();
            Destroy(rt);
        }
    }

    public void SyncTransformToBounds()
    {
        if (_boundsTarget == null || _worldWidth <= 0.0 || _worldHeight <= 0.0)
            return;

        Vector3[] corners = new Vector3[4];
        _boundsTarget.GetWorldCorners(corners);

        float rectW = Mathf.Abs(corners[2].x - corners[0].x);
        float rectH = Mathf.Abs(corners[2].y - corners[0].y);
        if (rectW < 1e-4f || rectH < 1e-4f)
            return;

        transform.position = new Vector3(corners[0].x, corners[0].y, corners[0].z);
        transform.rotation = Quaternion.identity;
        transform.localScale = new Vector3(rectW / (float)_worldWidth, rectH / (float)_worldHeight, 1f);
    }

    private void LateUpdate()
    {
        if (!_initialized) return;

        if (_camera == null)
            _camera = Camera.main;
        if (_camera == null) return;

        SyncTransformToBounds();

        // Update screen-space pixel scaling uniform so all vector strokes/arrows stay crisp at any zoom
        float worldUnitsPerPixel = (2f * _camera.orthographicSize) / Mathf.Max(1, Screen.height);
        float scaleX = Mathf.Max(1e-5f, Mathf.Abs(transform.lossyScale.x));
        float mapUnitsPerPixel = worldUnitsPerPixel / scaleX;

        _overlayMaterial.SetFloat("_MapUnitsPerPixel", mapUnitsPerPixel);
        _selectionMaterial.SetFloat("_MapUnitsPerPixel", mapUnitsPerPixel);
    }

    private void OnDestroy()
    {
        if (_paletteTexture != null) Destroy(_paletteTexture);
        if (_overlayMesh != null) Destroy(_overlayMesh);
        if (_selectionMesh != null) Destroy(_selectionMesh);
        if (_baseMaterial != null) Destroy(_baseMaterial);
        if (_overlayMaterial != null) Destroy(_overlayMaterial);
        if (_selectionMaterial != null) Destroy(_selectionMaterial);
    }

    private (MeshFilter, MeshRenderer) CreateLayerObject(string layerName, float zOffset, Material mat, int sortingOrder)
    {
        var go = new GameObject(layerName);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, 0f, zOffset);
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;

        var mf = go.AddComponent<MeshFilter>();
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.sortingOrder = sortingOrder;
        return (mf, mr);
    }

    #region Vector Mesh Builders (Constant-Pixel Screen-Space Extrusion)

    private static Mesh BuildVectorOverlayMesh(WorldMapData data, MapOverlayOptions options)
    {
        if (data == null || data.Mesh == null) return null;

        bool anyEnabled = options.ShowMicroIslands || options.ShowRivers || options.ShowPoliticalBorders ||
                          options.ShowPlateBoundaries || options.ShowPlateArrows || options.ShowAncientSutures ||
                          options.ShowHotspots || options.ShowImpactCraters || options.ShowVolcanoes ||
                          options.ShowResources || options.ShowWindArrows || options.ShowCellWireframe;
        if (!anyEnabled) return null;

        DualMesh mesh = data.Mesh;
        var verts = new List<Vector3>(32768);
        var normals = new List<Vector3>(32768);
        var uvs = new List<Vector2>(32768);
        var cols = new List<Color32>(32768);
        var tris = new List<int>(49152);
        double halfW = mesh.WorldWidth * 0.5;

        // 0. Sub-Cell Micro-Island Archipelagos, Volcanic Atolls, & Fjord Skerries (true map-space vector polygons!)
        if (options.ShowMicroIslands && data.MicroIslands != null && data.MicroIslands.Length > 0)
        {
            for (int i = 0; i < data.MicroIslands.Length; i++)
            {
                MicroIsland isl = data.MicroIslands[i];
                float temp = (isl.CellId >= 0 && isl.CellId < data.NumCells) ? data.CellTemperature[isl.CellId] : 0.5f;
                Color32 reefCol = isl.Archetype == 2
                    ? new Color32(46, 108, 148, 175)
                    : new Color32(52, 168, 198, 185);
                Color32 landCol;
                if (isl.Archetype == 1 || isl.Archetype == 3) // Volcanic arc / hotspot islet
                    landCol = temp > 0.55f ? new Color32(62, 134, 68, 255) : new Color32(106, 114, 88, 255);
                else if (isl.Archetype == 2) // Glaciated fjord skerry
                    landCol = new Color32(118, 126, 114, 255);
                else // Continental shelf archipelago
                    landCol = temp > 0.65f ? new Color32(94, 152, 74, 255) : new Color32(82, 134, 72, 255);

                AppendOrganicMicroIsland(mesh, verts, normals, uvs, cols, tris, isl, scaleMult: 1.42f, reefCol);
                AppendOrganicMicroIsland(mesh, verts, normals, uvs, cols, tris, isl, scaleMult: 1.0f, landCol);
            }
        }

        // 1. Voronoi wireframe (always crisp 0.9 px wide at any zoom!)
        if (options.ShowCellWireframe)
        {
            Color32 wireCol = new Color32(255, 255, 255, 58);
            for (int e = 0; e < mesh.NumEdges; e++)
            {
                mesh.GetEdgeTriangles(e, out int tA, out int tB);
                if (tB < 0) continue;
                Point2D a = mesh.TriangleCentroids[tA];
                Point2D b = mesh.TriangleCentroids[tB];
                AppendWrappedScreenStroke(mesh, verts, normals, uvs, cols, tris, a, b, halfW, pixelWidth: 0.9f, wireCol);
            }
        }

        // 2. Paradox-style Voronoi-Edge Rivers scaled smoothly by sqrt(discharge flux)
        if (options.ShowRivers && data.NumRiverEdges > 0)
        {
            float invSqrtMax = 1.0f / Mathf.Sqrt(Mathf.Max(1f, data.MaxRiverFlux));
            Color32 riverCase = new Color32(10, 42, 86, 210);
            Color32 riverCore = WorldMapOverlayRenderer.ColorRiver;

            for (int e = 0; e < mesh.NumEdges; e++)
            {
                float flux = data.EdgeRiverFlux[e];
                if (flux <= 0f) continue;

                mesh.GetEdgeTriangles(e, out int tA, out int tB);
                if (tB < 0) continue;

                Point2D a = mesh.TriangleCentroids[tA];
                Point2D b = mesh.TriangleCentroids[tB];
                float t = Mathf.Clamp01(Mathf.Sqrt(flux) * invSqrtMax);
                float widthPx = 1.25f + t * 3.65f;

                AppendWrappedScreenStroke(mesh, verts, normals, uvs, cols, tris, a, b, halfW, pixelWidth: widthPx + 1.1f, riverCase);
                AppendWrappedScreenStroke(mesh, verts, normals, uvs, cols, tris, a, b, halfW, pixelWidth: widthPx, riverCore);
            }
        }

        // 2b. Hierarchical Political Borders (Province -> State -> Realm) + Golden Realm Capital Markers!
        if (options.ShowPoliticalBorders && data.NumProvinces > 0)
        {
            Color32 seaZoneBorder = new Color32(130, 185, 230, 52);
            Color32 provBorder = new Color32(20, 22, 28, 128);
            Color32 stateBorder = new Color32(18, 18, 24, 195);
            Color32 realmCase = new Color32(12, 10, 16, 245);
            Color32 realmEdge = new Color32(252, 232, 156, 235);

            for (int e = 0; e < mesh.NumEdges; e++)
            {
                mesh.GetEdgeCells(e, out int cA, out int cB);
                int pA = data.CellProvinceId[cA];
                int pB = data.CellProvinceId[cB];
                if (pA == pB) continue;

                mesh.GetEdgeTriangles(e, out int tA, out int tB);
                if (tB < 0) continue;

                Point2D a = mesh.TriangleCentroids[tA];
                Point2D b = mesh.TriangleCentroids[tB];

                int rA = data.CellRealmId[cA];
                int rB = data.CellRealmId[cB];
                int sA = data.CellStateId[cA];
                int sB = data.CellStateId[cB];
                bool bothSea = !data.CellIsLand[cA] && !data.CellIsLand[cB];

                if (rA != rB && (rA > 0 || rB > 0))
                {
                    // Sovereign Realm border (bold dark casing + warm golden highlight)
                    AppendWrappedScreenStroke(mesh, verts, normals, uvs, cols, tris, a, b, halfW, pixelWidth: 3.4f, realmCase);
                    AppendWrappedScreenStroke(mesh, verts, normals, uvs, cols, tris, a, b, halfW, pixelWidth: 1.5f, realmEdge);
                }
                else if (sA != sB && (sA > 0 || sB > 0))
                {
                    // State / Duchy border
                    AppendWrappedScreenStroke(mesh, verts, normals, uvs, cols, tris, a, b, halfW, pixelWidth: 1.85f, stateBorder);
                }
                else if (bothSea)
                {
                    // Subtle sea-zone maritime divider
                    AppendWrappedScreenStroke(mesh, verts, normals, uvs, cols, tris, a, b, halfW, pixelWidth: 0.85f, seaZoneBorder);
                }
                else
                {
                    // Crisp Province / County border
                    AppendWrappedScreenStroke(mesh, verts, normals, uvs, cols, tris, a, b, halfW, pixelWidth: 1.05f, provBorder);
                }
            }

            // Golden Capital Star / Diamond markers for every Sovereign Realm
            if (data.Realms != null)
            {
                Color32 capDark = new Color32(18, 14, 10, 250);
                Color32 capGold = new Color32(255, 220, 68, 255);
                Color32 capCore = new Color32(255, 252, 232, 255);
                for (int r = 0; r < data.Realms.Length; r++)
                {
                    Point2D cp = data.Realms[r].CapitalPos;
                    AppendScreenDiamond(verts, normals, uvs, cols, tris, cp, pixelRadius: 9.2f, capDark);
                    AppendScreenDiamond(verts, normals, uvs, cols, tris, cp, pixelRadius: 6.8f, capGold);
                    AppendScreenSquare(verts, normals, uvs, cols, tris, cp, pixelRadius: 3.2f, capCore);
                }
            }
        }

        // 3. Ancient orogeny craton sutures (2.2 px purple)
        if (options.ShowAncientSutures)
        {
            for (int e = 0; e < mesh.NumEdges; e++)
            {
                if (!data.EdgeIsAncientSuture[e]) continue;
                mesh.GetEdgeCells(e, out int cA, out int cB);
                Point2D a = mesh.CellSites[cA];
                Point2D b = mesh.CellSites[cB];
                AppendWrappedScreenStroke(mesh, verts, normals, uvs, cols, tris, a, b, halfW, pixelWidth: 2.2f, WorldMapOverlayRenderer.ColorAncientSuture);
            }
        }

        // 4. Bold, high-contrast color-coded tectonic plate boundaries + directional subduction sawtooth barbs!
        if (options.ShowPlateBoundaries)
        {
            Color32 darkCasing = new Color32(12, 14, 20, 215);
            int subBarbCounter = 0;

            for (int e = 0; e < mesh.NumEdges; e++)
            {
                PlateBoundaryType bType = data.EdgePlateBoundary[e];
                if (bType == PlateBoundaryType.None) continue;

                mesh.GetEdgeTriangles(e, out int tA, out int tB);
                if (tB < 0) continue;

                Point2D a = mesh.TriangleCentroids[tA];
                Point2D b = mesh.TriangleCentroids[tB];
                Color32 color = WorldMapOverlayRenderer.GetBoundaryColor(bType);

                float strokePx = (bType == PlateBoundaryType.ConvergentSubduction ||
                                  bType == PlateBoundaryType.ConvergentOceanicArc ||
                                  bType == PlateBoundaryType.ConvergentCollision) ? 3.2f : 2.7f;

                AppendWrappedScreenStroke(mesh, verts, normals, uvs, cols, tris, a, b, halfW, pixelWidth: strokePx + 1.8f, darkCasing);
                AppendWrappedScreenStroke(mesh, verts, normals, uvs, cols, tris, a, b, halfW, pixelWidth: strokePx, color);

                // Draw crisp geological sawtooth barbs pointing onto the OVERRIDING plate for subduction zones!
                if (bType == PlateBoundaryType.ConvergentSubduction || bType == PlateBoundaryType.ConvergentOceanicArc)
                {
                    subBarbCounter++;
                    int stride = mesh.NumCells >= 40000 ? 3 : 2;
                    if (subBarbCounter % stride == 0)
                    {
                        int overCell = data.EdgeOverridingCell[e];
                        if (overCell >= 0)
                        {
                            AppendWrappedSubductionBarb(mesh, verts, normals, uvs, cols, tris, a, b, mesh.CellSites[overCell], halfW, darkCasing, color);
                        }
                    }
                }
            }
        }

        // 4. Volcanic hotspots & trailing island/seamount chains
        if (options.ShowHotspots && data.Hotspots != null)
        {
            for (int h = 0; h < data.Hotspots.Length; h++)
            {
                HotspotTrack track = data.Hotspots[h];
                if (track.TrackPositions != null && track.TrackPositions.Length > 1)
                {
                    for (int s = 0; s < track.TrackPositions.Length - 1; s++)
                    {
                        Point2D p0 = track.TrackPositions[s];
                        Point2D p1 = track.TrackPositions[s + 1];
                        float fade = 1f - (float)s / track.TrackPositions.Length;
                        byte alpha = (byte)Mathf.Clamp(Mathf.RoundToInt(235f * fade), 65, 235);
                        AppendWrappedScreenStroke(mesh, verts, normals, uvs, cols, tris, p0, p1, halfW, pixelWidth: 2.2f, new Color32(255, 165, 60, alpha));
                        AppendScreenDiamond(verts, normals, uvs, cols, tris, p1, pixelRadius: 3.5f + 2.5f * fade, new Color32(255, 140, 50, alpha));
                    }
                }

                // Active mantle plume head (dark halo + vivid magenta core)
                AppendScreenDiamond(verts, normals, uvs, cols, tris, track.PlumePosition, pixelRadius: 8.5f, new Color32(15, 10, 22, 240));
                AppendScreenDiamond(verts, normals, uvs, cols, tris, track.PlumePosition, pixelRadius: 5.8f, WorldMapOverlayRenderer.ColorHotspotPlume);
            }
        }

        // 5. Spherical Euler-pole plate direction arrows (crisp constant pixel size at any zoom!)
        if (options.ShowPlateArrows)
        {
            int colsGrid = 14;
            int rowsGrid = 7;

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

                    float pxLen = 28f * Mathf.Clamp(speed, 0.40f, 1.35f);
                    Vector2 dir = new Vector2(vx / speed, vy / speed);
                    Point2D center = new Point2D(x, y);

                    AppendScreenArrow(verts, normals, uvs, cols, tris, center, dir, pxLen + 4f, stemPxWidth: 4.8f, new Color32(12, 16, 24, 225));
                    AppendScreenArrow(verts, normals, uvs, cols, tris, center, dir, pxLen, stemPxWidth: 2.4f, new Color32(250, 252, 255, 245));
                }
            }
        }

        // 6. Optional Prevailing Planetary Wind Arrows (Trades / Westerlies / Polar Easterlies)
        if (options.ShowWindArrows)
        {
            int colsGrid = 16;
            int rowsGrid = 8;
            for (int r = 0; r < rowsGrid; r++)
            {
                double y = ((r + 0.5) / rowsGrid) * mesh.WorldHeight;
                for (int c = 0; c < colsGrid; c++)
                {
                    double x = ((c + 0.5) / colsGrid) * mesh.WorldWidth;
                    int cellId = mesh.FindNearestCell(new Point2D(x, y));
                    if (cellId < 0) continue;

                    Vector2 dir = new Vector2(data.CellWindX[cellId], data.CellWindY[cellId]);
                    if (dir.sqrMagnitude < 0.01f) continue;
                    dir.Normalize();

                    Point2D center = new Point2D(x, y);
                    AppendScreenArrow(verts, normals, uvs, cols, tris, center, dir, totalPxLen: 22f, stemPxWidth: 3.2f, new Color32(10, 24, 34, 180));
                    AppendScreenArrow(verts, normals, uvs, cols, tris, center, dir, totalPxLen: 19f, stemPxWidth: 1.7f, new Color32(145, 240, 255, 230));
                }
            }
        }

        // 7. Meteoric Impact Crater Rings (Ancient Giant Extinction Scars + Recent Major/Minor Craters)
        if (options.ShowImpactCraters && data.ImpactCraters != null && data.ImpactCraters.Length > 0)
        {
            Color32 darkCase = new Color32(12, 10, 20, 200);
            for (int i = 0; i < data.ImpactCraters.Length; i++)
            {
                ImpactCrater cr = data.ImpactCraters[i];
                Color32 ringCol = cr.AgeTier == CraterAgeTier.AncientGiant
                    ? new Color32(215, 130, 255, 220)
                    : (cr.AgeTier == CraterAgeTier.RecentMajor ? new Color32(255, 235, 130, 235) : new Color32(225, 225, 240, 195));
                float widthPx = cr.AgeTier == CraterAgeTier.AncientGiant ? 2.4f : (cr.AgeTier == CraterAgeTier.RecentMajor ? 2.0f : 1.5f);
                int segs = cr.AgeTier == CraterAgeTier.AncientGiant ? 36 : 22;

                AppendWrappedCraterRing(mesh, verts, normals, uvs, cols, tris, cr.Position, cr.RadiusWorld, segs, halfW, widthPx + 1.4f, darkCase, dashed: cr.AgeTier == CraterAgeTier.AncientGiant);
                AppendWrappedCraterRing(mesh, verts, normals, uvs, cols, tris, cr.Position, cr.RadiusWorld, segs, halfW, widthPx, ringCol, dashed: cr.AgeTier == CraterAgeTier.AncientGiant);
            }
        }

        // 8. Discrete Volcano / Caldera / Kimberlite Pipe Markers
        if (options.ShowVolcanoes && data.Volcanoes != null && data.Volcanoes.Length > 0)
        {
            Color32 darkCase = new Color32(16, 10, 12, 235);
            for (int i = 0; i < data.Volcanoes.Length; i++)
            {
                VolcanoSite v = data.Volcanoes[i];
                if (v.Type == VolcanoType.AncientKimberlitePipe)
                {
                    AppendScreenDiamond(verts, normals, uvs, cols, tris, v.Position, pixelRadius: 6.8f, darkCase);
                    AppendScreenDiamond(verts, normals, uvs, cols, tris, v.Position, pixelRadius: 4.5f, new Color32(185, 105, 255, 255));
                }
                else
                {
                    Color32 vCol = v.Type == VolcanoType.HotspotShield
                        ? new Color32(255, 75, 195, 255)
                        : (v.Type == VolcanoType.RiftVolcano ? new Color32(255, 140, 45, 255) : new Color32(255, 58, 32, 255));
                    AppendScreenTriangleMarker(verts, normals, uvs, cols, tris, v.Position, pixelRadius: 7.8f, darkCase);
                    AppendScreenTriangleMarker(verts, normals, uvs, cols, tris, v.Position, pixelRadius: 5.4f, vCol);
                }
            }
        }

        // 9. Geological Resource & Domesticable Fauna Deposit Icons
        if (options.ShowResources && data.ResourceDeposits != null && data.ResourceDeposits.Length > 0)
        {
            Color32 darkCase = new Color32(10, 12, 18, 240);
            for (int i = 0; i < data.ResourceDeposits.Length; i++)
            {
                ResourceDeposit dep = data.ResourceDeposits[i];
                Color32 col = WorldMapOverlayRenderer.GetResourceColor(dep.Type);
                float r = 4.6f + dep.Richness * 1.15f;

                switch (dep.Category)
                {
                    case ResourceCategory.PreciousMetal:
                    case ResourceCategory.FantasyOre:
                        AppendScreenDiamond(verts, normals, uvs, cols, tris, dep.Position, pixelRadius: r + 2.2f, darkCase);
                        AppendScreenDiamond(verts, normals, uvs, cols, tris, dep.Position, pixelRadius: r, col);
                        break;

                    case ResourceCategory.DomesticableFauna:
                        AppendScreenTriangleMarker(verts, normals, uvs, cols, tris, dep.Position, pixelRadius: r + 2.2f, darkCase);
                        AppendScreenTriangleMarker(verts, normals, uvs, cols, tris, dep.Position, pixelRadius: r, col);
                        break;

                    default: // IndustrialMetal, EnergyAndMineral -> crisp square badge
                        AppendScreenSquare(verts, normals, uvs, cols, tris, dep.Position, pixelRadius: r + 1.8f, darkCase);
                        AppendScreenSquare(verts, normals, uvs, cols, tris, dep.Position, pixelRadius: r - 0.2f, col);
                        break;
                }
            }
        }

        return FinalizeVectorMesh(verts, normals, uvs, cols, tris, mesh.WorldWidth, mesh.WorldHeight, "DualMesh_VectorOverlays");
    }

    private static void AppendOrganicMicroIsland(
        DualMesh mesh,
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        MicroIsland isl, float scaleMult, Color32 color)
    {
        const int sides = 7;
        Span<Point2D> poly = stackalloc Point2D[sides];
        float cosA = Mathf.Cos(isl.AngleRad);
        float sinA = Mathf.Sin(isl.AngleRad);
        float rx = isl.RadiusX * scaleMult;
        float ry = isl.RadiusY * scaleMult;

        for (int i = 0; i < sides; i++)
        {
            float theta = (i / (float)sides) * Mathf.PI * 2f;
            // Deterministic organic coastal lobes so islets look natural rather than perfect ellipses
            float lobe = 0.78f + 0.34f * Mathf.Sin(theta * 3f + isl.CellId * 0.7f);
            float lx = Mathf.Cos(theta) * rx * lobe;
            float ly = Mathf.Sin(theta) * ry * lobe;
            double wx = isl.Center.X + (lx * cosA - ly * sinA);
            double wy = isl.Center.Y + (lx * sinA + ly * cosA);
            poly[i] = new Point2D(wx, wy);
        }

        AppendMapSpaceFilledPoly(verts, normals, uvs, cols, tris, poly, sides, 0.0, color);
        if (mesh.IsCylindrical)
        {
            if (isl.Center.X < rx * 1.5f)
                AppendMapSpaceFilledPoly(verts, normals, uvs, cols, tris, poly, sides, mesh.WorldWidth, color);
            else if (isl.Center.X > mesh.WorldWidth - rx * 1.5f)
                AppendMapSpaceFilledPoly(verts, normals, uvs, cols, tris, poly, sides, -mesh.WorldWidth, color);
        }
    }

    private static void AppendWrappedCraterRing(
        DualMesh mesh,
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D center, float radius, int segments, double halfW, float pixelWidth, Color32 color, bool dashed)
    {
        for (int i = 0; i < segments; i++)
        {
            if (dashed && (i & 1) == 1) continue;
            double a0 = (i / (double)segments) * Math.PI * 2.0;
            double a1 = ((i + 1) / (double)segments) * Math.PI * 2.0;

            double x0 = center.X + Math.Cos(a0) * radius;
            double y0 = center.Y + Math.Sin(a0) * radius;
            double x1 = center.X + Math.Cos(a1) * radius;
            double y1 = center.Y + Math.Sin(a1) * radius;

            if (mesh.IsCylindrical)
            {
                x0 %= mesh.WorldWidth; if (x0 < 0.0) x0 += mesh.WorldWidth;
                x1 %= mesh.WorldWidth; if (x1 < 0.0) x1 += mesh.WorldWidth;
            }
            AppendWrappedScreenStroke(mesh, verts, normals, uvs, cols, tris, new Point2D(x0, y0), new Point2D(x1, y1), halfW, pixelWidth, color);
        }
    }

    private static void AppendScreenSquare(
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D center, float pixelRadius, Color32 color)
    {
        Vector3 c = new Vector3((float)center.X, (float)center.Y, 0f);
        Vector2 mode = new Vector2(1f, 0f);
        float r = pixelRadius * 0.85f;

        int idx = verts.Count;
        verts.Add(c); normals.Add(new Vector3(-r, r, 0f)); uvs.Add(mode); cols.Add(color);
        verts.Add(c); normals.Add(new Vector3(r, r, 0f)); uvs.Add(mode); cols.Add(color);
        verts.Add(c); normals.Add(new Vector3(r, -r, 0f)); uvs.Add(mode); cols.Add(color);
        verts.Add(c); normals.Add(new Vector3(-r, -r, 0f)); uvs.Add(mode); cols.Add(color);

        tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
        tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
    }

    private static void AppendScreenTriangleMarker(
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D center, float pixelRadius, Color32 color)
    {
        Vector3 c = new Vector3((float)center.X, (float)center.Y, 0f);
        Vector2 mode = new Vector2(1f, 0f);

        int idx = verts.Count;
        verts.Add(c); normals.Add(new Vector3(0f, pixelRadius * 1.15f, 0f)); uvs.Add(mode); cols.Add(color);
        verts.Add(c); normals.Add(new Vector3(pixelRadius * 0.95f, -pixelRadius * 0.75f, 0f)); uvs.Add(mode); cols.Add(color);
        verts.Add(c); normals.Add(new Vector3(-pixelRadius * 0.95f, -pixelRadius * 0.75f, 0f)); uvs.Add(mode); cols.Add(color);

        tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
    }

    private static void AppendWrappedSubductionBarb(
        DualMesh mesh,
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D a, Point2D b, Point2D overridingSite, double halfW, Color32 outlineColor, Color32 fillColor)
    {
        if (mesh.IsCylindrical && Math.Abs(a.X - b.X) > halfW)
            return;

        Point2D mid = new Point2D((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);
        double tx = b.X - a.X;
        double ty = b.Y - a.Y;
        double tLen = Math.Sqrt(tx * tx + ty * ty);
        if (tLen < 1e-5) return;
        tx /= tLen;
        ty /= tLen;

        // Perpendicular unit normal oriented toward the overriding plate cell
        double nx = -ty;
        double ny = tx;
        double ox = overridingSite.X - mid.X;
        if (mesh.IsCylindrical)
        {
            if (ox > halfW) ox -= mesh.WorldWidth;
            else if (ox < -halfW) ox += mesh.WorldWidth;
        }
        double oy = overridingSite.Y - mid.Y;
        if (nx * ox + ny * oy < 0.0)
        {
            nx = -nx;
            ny = -ny;
        }

        Vector2 tan = new Vector2((float)tx, (float)ty);
        Vector2 nrm = new Vector2((float)nx, (float)ny);

        // Dark outer triangle + crisp colored geological subduction tooth pointing onto overriding plate
        AppendScreenBarbTriangle(verts, normals, uvs, cols, tris, mid, tan, nrm, baseHalfPx: 5.2f, heightPx: 9.8f, outlineColor);
        AppendScreenBarbTriangle(verts, normals, uvs, cols, tris, mid, tan, nrm, baseHalfPx: 3.7f, heightPx: 7.4f, fillColor);
    }

    private static void AppendScreenBarbTriangle(
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D anchor, Vector2 tan, Vector2 nrm, float baseHalfPx, float heightPx, Color32 color)
    {
        Vector3 c = new Vector3((float)anchor.X, (float)anchor.Y, 0f);
        Vector2 mode = new Vector2(1f, 0f);

        Vector2 p0 = -tan * baseHalfPx + nrm * 0.8f;
        Vector2 p1 = tan * baseHalfPx + nrm * 0.8f;
        Vector2 tip = nrm * (heightPx + 0.8f);

        int idx = verts.Count;
        verts.Add(c); normals.Add(p0); uvs.Add(mode); cols.Add(color);
        verts.Add(c); normals.Add(p1); uvs.Add(mode); cols.Add(color);
        verts.Add(c); normals.Add(tip); uvs.Add(mode); cols.Add(color);

        // Double-sided safe winding so barb always renders regardless of edge direction
        tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
        tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
    }

    private static Mesh BuildVectorSelectionMesh(WorldMapData data, int selectedCellId)
    {
        DualMesh mesh = data.Mesh;
        var verts = new List<Vector3>(256);
        var normals = new List<Vector3>(256);
        var uvs = new List<Vector2>(256);
        var cols = new List<Color32>(256);
        var tris = new List<int>(512);

        Span<int> neighbors = stackalloc int[64];
        int nCount = mesh.GetCellNeighbors(selectedCellId, neighbors);
        int limit = Math.Min(nCount, neighbors.Length);

        Color32 nbFill = new Color32(40, 225, 255, 115);
        Color32 nbBorder = new Color32(130, 245, 255, 245);
        for (int i = 0; i < limit; i++)
        {
            AppendVectorCellHighlight(mesh, neighbors[i], verts, normals, uvs, cols, tris, nbFill, nbBorder, borderPx: 2.0f);
        }

        Color32 selFill = new Color32(255, 210, 35, 165);
        Color32 selBorder = new Color32(255, 55, 45, 255);
        AppendVectorCellHighlight(mesh, selectedCellId, verts, normals, uvs, cols, tris, selFill, selBorder, borderPx: 3.0f);

        return FinalizeVectorMesh(verts, normals, uvs, cols, tris, mesh.WorldWidth, mesh.WorldHeight, "DualMesh_VectorSelection");
    }

    private static void AppendVectorCellHighlight(
        DualMesh mesh,
        int cellId,
        List<Vector3> verts,
        List<Vector3> normals,
        List<Vector2> uvs,
        List<Color32> cols,
        List<int> tris,
        Color32 fillColor,
        Color32 borderColor,
        float borderPx)
    {
        Span<Point2D> poly = stackalloc Point2D[64];
        int count = mesh.GetCellPolygon(cellId, poly);
        if (count < 3 || count > poly.Length) return;

        AppendMapSpaceFilledPoly(verts, normals, uvs, cols, tris, poly, count, 0.0, fillColor);
        AppendPolyScreenOutline(verts, normals, uvs, cols, tris, poly, count, 0.0, borderPx, borderColor);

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
                AppendMapSpaceFilledPoly(verts, normals, uvs, cols, tris, poly, count, mesh.WorldWidth, fillColor);
                AppendPolyScreenOutline(verts, normals, uvs, cols, tris, poly, count, mesh.WorldWidth, borderPx, borderColor);
            }
            else if (maxX > mesh.WorldWidth)
            {
                AppendMapSpaceFilledPoly(verts, normals, uvs, cols, tris, poly, count, -mesh.WorldWidth, fillColor);
                AppendPolyScreenOutline(verts, normals, uvs, cols, tris, poly, count, -mesh.WorldWidth, borderPx, borderColor);
            }
        }
    }

    private static void AppendMapSpaceFilledPoly(
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Span<Point2D> poly, int count, double shiftX, Color32 color)
    {
        int baseIdx = verts.Count;
        for (int i = 0; i < count; i++)
        {
            verts.Add(new Vector3((float)(poly[i].X + shiftX), (float)poly[i].Y, 0f));
            normals.Add(Vector3.zero);
            uvs.Add(Vector2.zero); // mode 0 = map-space filled geometry
            cols.Add(color);
        }
        for (int j = 1; j < count - 1; j++)
        {
            tris.Add(baseIdx);
            tris.Add(baseIdx + j + 1);
            tris.Add(baseIdx + j);
        }
    }

    private static void AppendPolyScreenOutline(
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Span<Point2D> poly, int count, double shiftX, float pixelWidth, Color32 color)
    {
        for (int i = 0; i < count; i++)
        {
            Point2D a = new Point2D(poly[i].X + shiftX, poly[i].Y);
            Point2D b = new Point2D(poly[(i + 1) % count].X + shiftX, poly[(i + 1) % count].Y);
            AppendScreenStroke(verts, normals, uvs, cols, tris, a, b, pixelWidth, color);
        }
    }

    private static void AppendWrappedScreenStroke(
        DualMesh mesh,
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D a, Point2D b, double halfW, float pixelWidth, Color32 color)
    {
        if (mesh.IsCylindrical && Math.Abs(a.X - b.X) > halfW)
        {
            Point2D bNearA = a.X < b.X ? new Point2D(b.X - mesh.WorldWidth, b.Y) : new Point2D(b.X + mesh.WorldWidth, b.Y);
            Point2D aNearB = b.X < a.X ? new Point2D(a.X - mesh.WorldWidth, a.Y) : new Point2D(a.X + mesh.WorldWidth, a.Y);
            AppendScreenStroke(verts, normals, uvs, cols, tris, a, bNearA, pixelWidth, color);
            AppendScreenStroke(verts, normals, uvs, cols, tris, aNearB, b, pixelWidth, color);
        }
        else
        {
            AppendScreenStroke(verts, normals, uvs, cols, tris, a, b, pixelWidth, color);
        }
    }

    /// <summary>
    /// Emits a quad anchored at exact map points a..b whose width extrudes in screen pixels
    /// inside the vertex shader (constant pixel thickness at any zoom level).
    /// </summary>
    private static void AppendScreenStroke(
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D a, Point2D b, float pixelWidth, Color32 color)
    {
        float dx = (float)(b.X - a.X);
        float dy = (float)(b.Y - a.Y);
        float len = Mathf.Sqrt(dx * dx + dy * dy);
        if (len < 1e-5f) return;

        float halfPx = pixelWidth * 0.5f;
        Vector3 nPos = new Vector3((-dy / len) * halfPx, (dx / len) * halfPx, 0f);
        Vector3 nNeg = -nPos;

        Vector3 va = new Vector3((float)a.X, (float)a.Y, 0f);
        Vector3 vb = new Vector3((float)b.X, (float)b.Y, 0f);
        Vector2 mode = new Vector2(1f, 0f);

        int idx = verts.Count;
        verts.Add(va); normals.Add(nPos); uvs.Add(mode); cols.Add(color);
        verts.Add(va); normals.Add(nNeg); uvs.Add(mode); cols.Add(color);
        verts.Add(vb); normals.Add(nNeg); uvs.Add(mode); cols.Add(color);
        verts.Add(vb); normals.Add(nPos); uvs.Add(mode); cols.Add(color);

        tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
        tris.Add(idx); tris.Add(idx + 3); tris.Add(idx + 2);
    }

    private static void AppendScreenDiamond(
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D center, float pixelRadius, Color32 color)
    {
        Vector3 c = new Vector3((float)center.X, (float)center.Y, 0f);
        Vector2 mode = new Vector2(1f, 0f);

        int idx = verts.Count;
        verts.Add(c); normals.Add(new Vector3(0f, pixelRadius, 0f)); uvs.Add(mode); cols.Add(color);
        verts.Add(c); normals.Add(new Vector3(pixelRadius, 0f, 0f)); uvs.Add(mode); cols.Add(color);
        verts.Add(c); normals.Add(new Vector3(0f, -pixelRadius, 0f)); uvs.Add(mode); cols.Add(color);
        verts.Add(c); normals.Add(new Vector3(-pixelRadius, 0f, 0f)); uvs.Add(mode); cols.Add(color);

        tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
        tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
    }

    private static void AppendScreenArrow(
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D center, Vector2 dir, float totalPxLen, float stemPxWidth, Color32 color)
    {
        Vector3 c = new Vector3((float)center.X, (float)center.Y, 0f);
        Vector2 mode = new Vector2(1f, 0f);
        Vector2 perp = new Vector2(-dir.y, dir.x);

        float halfLen = totalPxLen * 0.5f;
        float headLen = totalPxLen * 0.38f;
        float stemHalf = stemPxWidth * 0.5f;
        float headHalf = stemPxWidth * 1.95f;

        Vector2 tail = -dir * halfLen;
        Vector2 headBase = dir * (halfLen - headLen);
        Vector2 tip = dir * halfLen;

        // Stem quad
        int idx = verts.Count;
        verts.Add(c); normals.Add(tail + perp * stemHalf); uvs.Add(mode); cols.Add(color);
        verts.Add(c); normals.Add(tail - perp * stemHalf); uvs.Add(mode); cols.Add(color);
        verts.Add(c); normals.Add(headBase - perp * stemHalf); uvs.Add(mode); cols.Add(color);
        verts.Add(c); normals.Add(headBase + perp * stemHalf); uvs.Add(mode); cols.Add(color);

        tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
        tris.Add(idx); tris.Add(idx + 3); tris.Add(idx + 2);

        // Arrowhead triangle
        int hIdx = verts.Count;
        verts.Add(c); normals.Add(headBase + perp * headHalf); uvs.Add(mode); cols.Add(color);
        verts.Add(c); normals.Add(headBase - perp * headHalf); uvs.Add(mode); cols.Add(color);
        verts.Add(c); normals.Add(tip); uvs.Add(mode); cols.Add(color);

        tris.Add(hIdx); tris.Add(hIdx + 2); tris.Add(hIdx + 1);
    }

    private static Mesh FinalizeVectorMesh(
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        double worldWidth, double worldHeight, string name)
    {
        if (verts.Count == 0 || tris.Count == 0)
            return null;

        var mesh = new Mesh { name = name };
        if (verts.Count > 65535)
            mesh.indexFormat = IndexFormat.UInt32;

        mesh.SetVertices(verts);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetColors(cols);
        mesh.SetTriangles(tris, 0);
        // Generous map-wide bounds prevent frustum culling from clipping screen-space extruded strokes/arrows
        mesh.bounds = new Bounds(
            new Vector3((float)(worldWidth * 0.5), (float)(worldHeight * 0.5), 0f),
            new Vector3((float)worldWidth * 1.2f, (float)worldHeight * 1.2f, 10f));
        return mesh;
    }

    #endregion
}
