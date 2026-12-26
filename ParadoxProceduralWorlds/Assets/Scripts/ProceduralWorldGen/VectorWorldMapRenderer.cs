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
/// Supports all 4 projection / view modes:
/// - Equirectangular 2D (cylindrical)
/// - Equal Earth 2D (Šavrič et al. continuous equal-area)
/// - Goode Homolosine 2D (interrupted equal-area preserving landmass fidelity)
/// - Interactive 3D Globe (sphere mesh with soft atlas lighting, atmosphere rim, and tangent-plane vector overlays)
///
/// Strokes, arrows, subduction barbs, straits, and markers extrude in constant screen-pixel units,
/// staying razor-sharp at any zoom level across both 2D projections and the 3D Globe.
/// </summary>
public class VectorWorldMapRenderer : MonoBehaviour
{
    public const float GlobeRadius = DualMeshUnityMeshBuilder.DefaultGlobeRadius;
    private const float GlobeOverlayLift = 0.028f;
    private const float GlobeSelectionLift = 0.056f;

    private MeshFilter _baseFilter;
    private MeshRenderer _baseRenderer;
    private Material _baseMaterial2D;
    private Material _baseMaterialGlobe;
    private Texture2D _paletteTexture;

    private MeshFilter _overlayFilter;
    private MeshRenderer _overlayRenderer;
    private Material _overlayMaterial2D;
    private Material _overlayMaterialGlobe;
    private Mesh _overlayMesh;

    private MeshFilter _selectionFilter;
    private MeshRenderer _selectionRenderer;
    private Material _selectionMaterial2D;
    private Material _selectionMaterialGlobe;
    private Mesh _selectionMesh;

    private RectTransform _boundsTarget;
    private Camera _camera;
    private PlayerController _playerController;
    private double _worldWidth = 2048.0;
    private double _worldHeight = 1024.0;
    private bool _initialized;

    public MapProjectionMode ProjectionMode { get; private set; } = MapProjectionMode.Equirectangular;

    public void Initialize(RectTransform mapBoundsRect, Camera targetCamera)
    {
        _boundsTarget = mapBoundsRect;
        _camera = targetCamera != null ? targetCamera : Camera.main;

        if (!_initialized)
        {
            Shader baseShader2D = FindShader("Unlit/MapVectorBase", "Shaders/MapVectorBase", "Universal Render Pipeline/Unlit");
            Shader overlayShader2D = FindShader("Unlit/MapVectorOverlay", "Shaders/MapVectorOverlay", "Sprites/Default");
            Shader baseShaderGlobe = FindShader("Unlit/MapGlobeBase", "Shaders/MapGlobeBase", "Universal Render Pipeline/Unlit");
            Shader overlayShaderGlobe = FindShader("Unlit/MapGlobeOverlay", "Shaders/MapGlobeOverlay", "Sprites/Default");

            _baseMaterial2D = new Material(baseShader2D);
            _overlayMaterial2D = new Material(overlayShader2D);
            _selectionMaterial2D = new Material(overlayShader2D);

            _baseMaterialGlobe = new Material(baseShaderGlobe);
            _overlayMaterialGlobe = new Material(overlayShaderGlobe);
            _selectionMaterialGlobe = new Material(overlayShaderGlobe);
            _overlayMaterialGlobe.SetFloat("_GlobeRadius", GlobeRadius + GlobeOverlayLift);
            _selectionMaterialGlobe.SetFloat("_GlobeRadius", GlobeRadius + GlobeSelectionLift);

            (_baseFilter, _baseRenderer) = CreateLayerObject("VectorBaseLayer", 0f, _baseMaterial2D, sortingOrder: 1);
            (_overlayFilter, _overlayRenderer) = CreateLayerObject("VectorOverlayLayer", -0.05f, _overlayMaterial2D, sortingOrder: 2);
            (_selectionFilter, _selectionRenderer) = CreateLayerObject("VectorSelectionLayer", -0.10f, _selectionMaterial2D, sortingOrder: 3);

            _initialized = true;
        }

        // Keep the scene's OutputImage RawImage as an invisible click/bounds proxy so 2D bounds & raycasts stay intact
        if (_boundsTarget != null)
        {
            var rawImg = _boundsTarget.GetComponent<RawImage>();
            if (rawImg != null)
            {
                rawImg.color = Color.clear;
                rawImg.raycastTarget = ProjectionMode != MapProjectionMode.Globe3D;
            }
        }

        ApplyProjectionMaterialState();
        SyncTransformToBounds();
    }

    private static Shader FindShader(string shaderName, string resourcePath, string fallbackName)
    {
        Shader s = Shader.Find(shaderName);
        if (s == null) s = Resources.Load<Shader>(resourcePath);
        if (s == null) s = Shader.Find(fallbackName);
        if (s == null) s = Shader.Find("Unlit/Texture");
        return s;
    }

    public void SetProjectionMode(MapProjectionMode mode)
    {
        ProjectionMode = mode;
        if (!_initialized) return;

        if (_boundsTarget != null)
        {
            var rawImg = _boundsTarget.GetComponent<RawImage>();
            if (rawImg != null)
                rawImg.raycastTarget = mode != MapProjectionMode.Globe3D;
        }

        ApplyProjectionMaterialState();
        SyncTransformToBounds();
    }

    private void ApplyProjectionMaterialState()
    {
        bool isGlobe = ProjectionMode == MapProjectionMode.Globe3D;
        float clipBounds = ProjectionMode == MapProjectionMode.Equirectangular ? 1f : 0f;

        _baseMaterial2D.SetFloat("_ClipBounds", clipBounds);
        _overlayMaterial2D.SetFloat("_ClipBounds", clipBounds);
        _selectionMaterial2D.SetFloat("_ClipBounds", clipBounds);

        _baseRenderer.sharedMaterial = isGlobe ? _baseMaterialGlobe : _baseMaterial2D;
        _overlayRenderer.sharedMaterial = isGlobe ? _overlayMaterialGlobe : _overlayMaterial2D;
        _selectionRenderer.sharedMaterial = isGlobe ? _selectionMaterialGlobe : _selectionMaterial2D;

        _baseFilter.transform.localPosition = Vector3.zero;
        _overlayFilter.transform.localPosition = isGlobe ? Vector3.zero : new Vector3(0f, 0f, -0.05f);
        _selectionFilter.transform.localPosition = isGlobe ? Vector3.zero : new Vector3(0f, 0f, -0.10f);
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
        _baseMaterial2D.SetTexture("_MainTex", _paletteTexture);
        _baseMaterialGlobe.SetTexture("_MainTex", _paletteTexture);

        _baseMaterial2D.SetFloat("_WorldWidth", (float)_worldWidth);
        _baseMaterial2D.SetFloat("_WorldHeight", (float)_worldHeight);

        _overlayMaterial2D.SetFloat("_WorldWidth", (float)_worldWidth);
        _overlayMaterial2D.SetFloat("_WorldHeight", (float)_worldHeight);
        _selectionMaterial2D.SetFloat("_WorldWidth", (float)_worldWidth);
        _selectionMaterial2D.SetFloat("_WorldHeight", (float)_worldHeight);

        ApplyProjectionMaterialState();
        SyncTransformToBounds();
    }

    public void UpdatePaletteOnly(int numCells, Color32[] cellColors)
    {
        if (!_initialized || cellColors == null)
            return;

        if (_paletteTexture != null)
            Destroy(_paletteTexture);

        _paletteTexture = DualMeshUnityMeshBuilder.BuildCellColorTexture(numCells, cellColors);
        _baseMaterial2D.SetTexture("_MainTex", _paletteTexture);
        _baseMaterialGlobe.SetTexture("_MainTex", _paletteTexture);
    }

    public void SetOverlays(WorldMapData data, MapOverlayOptions options)
    {
        if (!_initialized) return;

        if (_overlayMesh != null)
        {
            Destroy(_overlayMesh);
            _overlayMesh = null;
        }

        _overlayMesh = BuildVectorOverlayMesh(data, options, ProjectionMode);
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

        _selectionMesh = BuildVectorSelectionMesh(data, selectedCellId, ProjectionMode);
        _selectionFilter.sharedMesh = _selectionMesh;
        _selectionRenderer.enabled = _selectionMesh != null;
    }

    /// <summary>
    /// Converts canonical map coordinates (x, y) into current Unity World Space coordinates
    /// (for on-map atlas labels, gizmos, or camera focus across all 4 projection modes).
    /// </summary>
    public Vector3 MapToWorldPosition(Point2D mapPos, float extraGlobeLift = 0.12f)
    {
        if (ProjectionMode == MapProjectionMode.Globe3D)
        {
            MapProjection.MapToSphere(mapPos.X, mapPos.Y, _worldWidth, _worldHeight, GlobeRadius + extraGlobeLift,
                out double sx, out double sy, out double sz);
            return transform.TransformPoint(new Vector3((float)sx, (float)sy, (float)sz));
        }

        Point2D p = MapProjection.Forward2D(mapPos.X, mapPos.Y, _worldWidth, _worldHeight, ProjectionMode);
        return transform.TransformPoint(new Vector3((float)p.X, (float)p.Y, -0.15f));
    }

    /// <summary>
    /// Renders the map cleanly offscreen at high resolution (excluding HUD panels) and saves a PNG.
    /// In 2D projections, captures the full projected globe at 4K. In 3D Globe mode, captures the active globe view.
    /// </summary>
    public bool CaptureFullMapToPng(string filePath, int widthPx = 4096, int heightPx = 2048, bool includeSelection = false)
    {
        if (!_initialized || _baseFilter == null || _baseFilter.sharedMesh == null || string.IsNullOrEmpty(filePath))
            return false;

        int w = Mathf.Clamp(widthPx, 512, 8192);
        int h = Mathf.Clamp(heightPx, 256, 4096);

        bool isGlobe = ProjectionMode == MapProjectionMode.Globe3D;
        if (!isGlobe && _worldWidth > 0.0 && _worldHeight > 0.0)
        {
            h = Mathf.Clamp(Mathf.RoundToInt((float)(w * (_worldHeight / _worldWidth))), 256, 4096);
        }
        else if (isGlobe)
        {
            h = Mathf.Clamp(Mathf.RoundToInt(w * 9f / 16f), 256, 4096);
        }

        string dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var rt = new RenderTexture(w, h, isGlobe ? 24 : 0, RenderTextureFormat.ARGB32)
        {
            filterMode = FilterMode.Bilinear,
            antiAliasing = 4
        };
        rt.Create();

        Material activeBase = isGlobe ? _baseMaterialGlobe : _baseMaterial2D;
        Material activeOverlay = isGlobe ? _overlayMaterialGlobe : _overlayMaterial2D;
        Material activeSelection = isGlobe ? _selectionMaterialGlobe : _selectionMaterial2D;

        float prevOverlayScale = isGlobe ? _overlayMaterialGlobe.GetFloat("_GlobeUnitsPerPixel") : _overlayMaterial2D.GetFloat("_MapUnitsPerPixel");
        float prevSelectScale = isGlobe ? _selectionMaterialGlobe.GetFloat("_GlobeUnitsPerPixel") : _selectionMaterial2D.GetFloat("_MapUnitsPerPixel");
        float prevZoom = isGlobe ? _overlayMaterialGlobe.GetFloat("_Zoom01") : _overlayMaterial2D.GetFloat("_Zoom01");
        // Show major + medium tributaries cleanly on 4K poster exports
        if (isGlobe) _overlayMaterialGlobe.SetFloat("_Zoom01", Mathf.Max(prevZoom, 0.34f));
        else _overlayMaterial2D.SetFloat("_Zoom01", 0.34f);

        Texture2D tex = null;
        RenderTexture prevActive = RenderTexture.active;
        try
        {
            Matrix4x4 viewMat;
            Matrix4x4 projMat;
            if (isGlobe && _camera != null)
            {
                viewMat = _camera.worldToCameraMatrix;
                float aspect = (float)w / Mathf.Max(1, h);
                projMat = Matrix4x4.Perspective(_camera.fieldOfView, aspect, _camera.nearClipPlane, _camera.farClipPlane);

                float dist = Mathf.Max(1.0f, _camera.transform.position.magnitude - GlobeRadius);
                float exportGupp = (2f * dist * Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad)) / Mathf.Max(1, h) * Mathf.Max(1f, h / 1080f);
                _overlayMaterialGlobe.SetFloat("_GlobeUnitsPerPixel", exportGupp);
                _selectionMaterialGlobe.SetFloat("_GlobeUnitsPerPixel", exportGupp);
            }
            else
            {
                viewMat = Matrix4x4.identity;
                projMat = Matrix4x4.Ortho(0f, (float)_worldWidth, 0f, (float)_worldHeight, -10f, 10f);
                float strokeScale = Mathf.Max(1.0f, h / 1080f);
                float exportMupp = (float)(_worldWidth / w) * strokeScale;
                _overlayMaterial2D.SetFloat("_MapUnitsPerPixel", exportMupp);
                _selectionMaterial2D.SetFloat("_MapUnitsPerPixel", exportMupp);
            }

            // Use renderIntoTexture: false so NDC +Y (North) maps directly to the top of the ReadPixels/PNG output
            // without a double Y-flip on D3D11/Metal/Vulkan (and preserves front-face Cull Back winding in 3D Globe).
            Matrix4x4 gpuProj = GL.GetGPUProjectionMatrix(projMat, renderIntoTexture: false);

            using (var cmd = new CommandBuffer { name = "CaptureFullMapToPng" })
            {
                cmd.SetRenderTarget(rt);
                cmd.ClearRenderTarget(true, true, new Color(0.03f, 0.06f, 0.12f, 1f));
                cmd.SetViewProjectionMatrices(viewMat, gpuProj);

                cmd.DrawMesh(_baseFilter.sharedMesh, Matrix4x4.identity, activeBase, 0, 0);

                if (_overlayRenderer != null && _overlayRenderer.enabled && _overlayFilter.sharedMesh != null)
                    cmd.DrawMesh(_overlayFilter.sharedMesh, Matrix4x4.identity, activeOverlay, 0, 0);

                if (includeSelection && _selectionRenderer != null && _selectionRenderer.enabled && _selectionFilter.sharedMesh != null)
                    cmd.DrawMesh(_selectionFilter.sharedMesh, Matrix4x4.identity, activeSelection, 0, 0);

                Graphics.ExecuteCommandBuffer(cmd);
            }

            RenderTexture.active = rt;
            tex = new Texture2D(w, h, TextureFormat.RGB24, mipChain: false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, recalculateMipMaps: false);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);

            File.WriteAllBytes(filePath, tex.EncodeToPNG());
            return true;
        }
        finally
        {
            RenderTexture.active = prevActive;
            if (isGlobe)
            {
                _overlayMaterialGlobe.SetFloat("_GlobeUnitsPerPixel", prevOverlayScale);
                _selectionMaterialGlobe.SetFloat("_GlobeUnitsPerPixel", prevSelectScale);
                _overlayMaterialGlobe.SetFloat("_Zoom01", prevZoom);
            }
            else
            {
                _overlayMaterial2D.SetFloat("_MapUnitsPerPixel", prevOverlayScale);
                _selectionMaterial2D.SetFloat("_MapUnitsPerPixel", prevSelectScale);
                _overlayMaterial2D.SetFloat("_Zoom01", prevZoom);
            }

            if (tex != null) Destroy(tex);
            rt.Release();
            Destroy(rt);
        }
    }

    public void SyncTransformToBounds()
    {
        if (ProjectionMode == MapProjectionMode.Globe3D)
        {
            transform.position = Vector3.zero;
            transform.rotation = Quaternion.identity;
            transform.localScale = Vector3.one;
            return;
        }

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

        if (_playerController == null)
            _playerController = _camera.GetComponent<PlayerController>();

        SyncTransformToBounds();

        float zoom01 = _playerController != null ? _playerController.NormalizedZoom01 : 0f;

        if (ProjectionMode == MapProjectionMode.Globe3D)
        {
            float distToSurface = Mathf.Max(1.0f, _camera.transform.position.magnitude - GlobeRadius);
            float fovRad = _camera.fieldOfView * Mathf.Deg2Rad;
            float globeUnitsPerPixel = (2f * distToSurface * Mathf.Tan(fovRad * 0.5f)) / Mathf.Max(1, Screen.height);
            _overlayMaterialGlobe.SetFloat("_GlobeUnitsPerPixel", globeUnitsPerPixel);
            _selectionMaterialGlobe.SetFloat("_GlobeUnitsPerPixel", globeUnitsPerPixel);
            _overlayMaterialGlobe.SetFloat("_Zoom01", zoom01);

            // Soft headlight angled slightly up-left of camera so whichever side of the globe you inspect stays well-lit
            Vector3 camDir = _camera.transform.position.normalized;
            Vector3 lightDir = (camDir + _camera.transform.up * 0.32f - _camera.transform.right * 0.25f).normalized;
            _baseMaterialGlobe.SetVector("_LightDir", new Vector4(lightDir.x, lightDir.y, lightDir.z, 0f));
        }
        else
        {
            float worldUnitsPerPixel = (2f * _camera.orthographicSize) / Mathf.Max(1, Screen.height);
            float scaleX = Mathf.Max(1e-5f, Mathf.Abs(transform.lossyScale.x));
            float mapUnitsPerPixel = worldUnitsPerPixel / scaleX;

            _overlayMaterial2D.SetFloat("_MapUnitsPerPixel", mapUnitsPerPixel);
            _selectionMaterial2D.SetFloat("_MapUnitsPerPixel", mapUnitsPerPixel);
            _overlayMaterial2D.SetFloat("_Zoom01", zoom01);
        }
    }

    private void OnDestroy()
    {
        if (_paletteTexture != null) Destroy(_paletteTexture);
        if (_overlayMesh != null) Destroy(_overlayMesh);
        if (_selectionMesh != null) Destroy(_selectionMesh);
        if (_baseMaterial2D != null) Destroy(_baseMaterial2D);
        if (_overlayMaterial2D != null) Destroy(_overlayMaterial2D);
        if (_selectionMaterial2D != null) Destroy(_selectionMaterial2D);
        if (_baseMaterialGlobe != null) Destroy(_baseMaterialGlobe);
        if (_overlayMaterialGlobe != null) Destroy(_overlayMaterialGlobe);
        if (_selectionMaterialGlobe != null) Destroy(_selectionMaterialGlobe);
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

    #region Vector Mesh Builders (Projection-Aware Constant-Pixel Extrusion)

    private static Mesh BuildVectorOverlayMesh(WorldMapData data, MapOverlayOptions options, MapProjectionMode mode)
    {
        if (data == null || data.Mesh == null) return null;

        bool anyEnabled = options.ShowCoastlines || options.ShowMicroIslands || options.ShowRivers ||
                          options.ShowStraits || options.ShowPoliticalBorders ||
                          options.ShowPlateBoundaries || options.ShowPlateArrows || options.ShowAncientSutures ||
                          options.ShowHotspots || options.ShowImpactCraters || options.ShowVolcanoes ||
                          options.ShowResources || options.ShowOceanCurrents || options.ShowWindArrows ||
                          options.ShowCellWireframe || (options.HidePolarCaps && !options.PolarDebugInspect && data.PolarCordonedCellCount > 0);
        if (!anyEnabled) return null;

        bool maskPoles = options.HidePolarCaps && !options.PolarDebugInspect &&
                         data.CellIsPolarCordoned != null && data.PolarCordonedCellCount > 0;
        bool[] cordoned = data.CellIsPolarCordoned;

        DualMesh mesh = data.Mesh;
        var verts = new List<Vector3>(49152);
        var normals = new List<Vector3>(49152);
        var uvs = new List<Vector2>(49152);
        var cols = new List<Color32>(49152);
        var tris = new List<int>(65536);

        // 0. Two-Pass Non-Overlapping 16-Vertex Fractal Micro-Islands (ALL reefs first -> ALL land & highlands second!)
        if (options.ShowMicroIslands && data.MicroIslands != null && data.MicroIslands.Length > 0)
        {
            // Pass 1: Shallow turquoise reef halos underneath every island
            for (int i = 0; i < data.MicroIslands.Length; i++)
            {
                MicroIsland isl = data.MicroIslands[i];
                if (maskPoles && isl.CellId >= 0 && isl.CellId < data.NumCells && cordoned[isl.CellId]) continue;
                Color32 reefCol = isl.Archetype == 2
                    ? new Color32(42, 108, 152, 140)
                    : new Color32(58, 184, 212, 155);
                AppendFractalMicroIsland(mesh, mode, verts, normals, uvs, cols, tris, isl, i, scaleMult: 1.24f, reefCol, GlobeRadius + 0.014f);
            }

            // Pass 2: Dark coastal rim + biome-tinted land body + interior highland / tropical atoll lagoon
            Color32 coastRim = new Color32(18, 42, 62, 230);
            Color32 lagoonCol = new Color32(62, 198, 224, 240);

            for (int i = 0; i < data.MicroIslands.Length; i++)
            {
                MicroIsland isl = data.MicroIslands[i];
                if (maskPoles && isl.CellId >= 0 && isl.CellId < data.NumCells && cordoned[isl.CellId]) continue;
                float temp = (isl.CellId >= 0 && isl.CellId < data.NumCells) ? data.CellTemperature[isl.CellId] : 0.5f;
                float rain = (isl.CellId >= 0 && isl.CellId < data.NumCells) ? data.CellRainfall[isl.CellId] : 0.5f;

                Color32 landCol;
                Color32 coreCol;
                if (isl.Archetype == 2) // Glaciated fjord skerry
                {
                    landCol = temp < 0.25f ? new Color32(178, 192, 200, 255) : new Color32(114, 126, 108, 255);
                    coreCol = temp < 0.25f ? new Color32(226, 236, 244, 255) : new Color32(142, 148, 136, 255);
                }
                else if (isl.Archetype == 1 || isl.Archetype == 3) // Volcanic arc / hotspot island / coral atoll
                {
                    landCol = temp > 0.56f ? new Color32(68, 142, 72, 255) : new Color32(98, 122, 82, 255);
                    coreCol = new Color32(118, 108, 92, 255);
                }
                else // Continental shelf archipelago
                {
                    landCol = (temp > 0.65f && rain < 0.30f)
                        ? new Color32(192, 174, 118, 255)
                        : (temp > 0.58f ? new Color32(82, 148, 72, 255) : new Color32(74, 126, 68, 255));
                    coreCol = new Color32(116, 148, 86, 255);
                }

                AppendFractalMicroIsland(mesh, mode, verts, normals, uvs, cols, tris, isl, i, scaleMult: 1.07f, coastRim, GlobeRadius + 0.017f);
                AppendFractalMicroIsland(mesh, mode, verts, normals, uvs, cols, tris, isl, i, scaleMult: 1.00f, landCol, GlobeRadius + 0.020f);

                // Tropical volcanic islets often form classic turquoise coral atoll lagoons!
                bool isCoralAtoll = (isl.Archetype == 1 || isl.Archetype == 3) && temp > 0.58f && ((i * 73 + isl.CellId) % 3 == 0);
                if (isCoralAtoll)
                {
                    AppendFractalMicroIsland(mesh, mode, verts, normals, uvs, cols, tris, isl, i + 11, scaleMult: 0.54f, lagoonCol, GlobeRadius + 0.022f);
                }
                else if (isl.Elevation > 0.14f)
                {
                    AppendFractalMicroIsland(mesh, mode, verts, normals, uvs, cols, tris, isl, i + 17, scaleMult: 0.52f, coreCol, GlobeRadius + 0.022f);
                }
            }
        }

        // 0b. Deterministic Fractal-Subdivided Coastlines (crisp hand-drawn shoreline ink at high zoom!)
        if (options.ShowCoastlines && data.EdgeIsCoastline != null)
        {
            Color32 coastShore = new Color32(14, 34, 58, 175);
            for (int e = 0; e < mesh.NumEdges; e++)
            {
                if (!data.EdgeIsCoastline[e]) continue;
                if (maskPoles)
                {
                    mesh.GetEdgeCells(e, out int cA, out int cB);
                    if (cordoned[cA] && cordoned[cB]) continue;
                }
                mesh.GetEdgeTriangles(e, out int tA, out int tB);
                if (tB < 0) continue;

                Point2D a = mesh.TriangleCentroids[tA];
                Point2D b = mesh.TriangleCentroids[tB];
                AppendProjectedFractalStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b,
                    ampFraction: 0.16f, subdivisions: 2, pixelWidth: 1.35f, coastShore);
            }
        }

        // 0c. Polar Cordon Perimeter Line (clean border separating playable map cells from consolidated impassable polar caps)
        if (maskPoles)
        {
            Color32 cordonCase = new Color32(28, 48, 72, 190);
            Color32 cordonEdge = new Color32(168, 216, 244, 225);
            for (int e = 0; e < mesh.NumEdges; e++)
            {
                mesh.GetEdgeCells(e, out int cA, out int cB);
                if (cordoned[cA] == cordoned[cB]) continue;

                mesh.GetEdgeTriangles(e, out int tA, out int tB);
                if (tB < 0) continue;

                Point2D a = mesh.TriangleCentroids[tA];
                Point2D b = mesh.TriangleCentroids[tB];
                AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b, pixelWidth: 2.6f, cordonCase);
                AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b, pixelWidth: 1.3f, cordonEdge);
            }
        }

        // 1. Voronoi wireframe (always crisp 0.9 px wide at any zoom!)
        if (options.ShowCellWireframe)
        {
            Color32 wireCol = new Color32(255, 255, 255, 58);
            for (int e = 0; e < mesh.NumEdges; e++)
            {
                if (maskPoles)
                {
                    mesh.GetEdgeCells(e, out int cA, out int cB);
                    if (cordoned[cA] && cordoned[cB]) continue;
                }
                mesh.GetEdgeTriangles(e, out int tA, out int tB);
                if (tB < 0) continue;
                Point2D a = mesh.TriangleCentroids[tA];
                Point2D b = mesh.TriangleCentroids[tB];
                AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b, pixelWidth: 0.9f, wireCol);
            }
        }

        // 2. Zoom-LOD Winding Paradox-style Voronoi-Edge Rivers & Tributary Creeks (Strahler Stream Orders!)
        if (options.ShowRivers && data.NumRiverEdges > 0)
        {
            float invSqrtMax = 1.0f / Mathf.Sqrt(Mathf.Max(1f, data.MaxRiverFlux));
            Color32 majorCase = new Color32(10, 42, 86, 215);
            Color32 majorCore = WorldMapOverlayRenderer.ColorRiver;
            Color32 tribCase = new Color32(14, 54, 102, 165);
            Color32 tribCore = new Color32(60, 174, 252, 232);
            Color32 creekCore = new Color32(82, 190, 255, 205);

            for (int e = 0; e < mesh.NumEdges; e++)
            {
                float flux = data.EdgeRiverFlux[e];
                if (flux <= 0f) continue;

                byte ord = data.EdgeRiverOrder != null ? data.EdgeRiverOrder[e] : (byte)3;
                if (ord < 3 && !options.ShowMinorRivers) continue;

                if (maskPoles)
                {
                    mesh.GetEdgeCells(e, out int cA, out int cB);
                    if (cordoned[cA] && cordoned[cB]) continue;
                }

                mesh.GetEdgeTriangles(e, out int tA, out int tB);
                if (tB < 0) continue;

                Point2D a = mesh.TriangleCentroids[tA];
                Point2D b = mesh.TriangleCentroids[tB];
                float t = Mathf.Clamp01(Mathf.Sqrt(flux) * invSqrtMax);

                if (ord >= 3)
                {
                    float widthPx = 1.35f + t * 3.55f;
                    AppendProjectedFractalStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b,
                        ampFraction: 0.14f, subdivisions: 2, pixelWidth: widthPx + 1.05f, majorCase, minZoom: 0f);
                    AppendProjectedFractalStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b,
                        ampFraction: 0.14f, subdivisions: 2, pixelWidth: widthPx, majorCore, minZoom: 0f);
                }
                else if (ord == 2)
                {
                    // Mid-tier tributaries fade in smoothly via GPU _Zoom01 starting around 14% zoom
                    float widthPx = 1.05f + t * 1.45f;
                    AppendProjectedFractalStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b,
                        ampFraction: 0.14f, subdivisions: 2, pixelWidth: widthPx + 0.70f, tribCase, minZoom: 0.14f);
                    AppendProjectedFractalStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b,
                        ampFraction: 0.14f, subdivisions: 2, pixelWidth: widthPx, tribCore, minZoom: 0.14f);
                }
                else
                {
                    // Fine Order-1 headwater creeks fade in smoothly when zoomed into valleys & provinces
                    float widthPx = 0.85f + t * 0.75f;
                    AppendProjectedFractalStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b,
                        ampFraction: 0.14f, subdivisions: 2, pixelWidth: widthPx, creekCore, minZoom: 0.34f);
                }
            }
        }

        // 2b. Paradox-Style Strategic Maritime Straits (dashed red/gold crossing links + shore anchor ticks)
        if (options.ShowStraits && data.Straits != null && data.Straits.Length > 0)
        {
            Color32 straitCase = new Color32(20, 8, 8, 240);
            Color32 straitDash = new Color32(255, 76, 68, 255);
            Color32 straitAnchor = new Color32(255, 226, 98, 255);
            double halfW = mesh.WorldWidth * 0.5;

            for (int s = 0; s < data.Straits.Length; s++)
            {
                MaritimeStrait st = data.Straits[s];
                Point2D a = st.PosA;
                Point2D b = st.PosB;

                // Unwrap b relative to a for clean dashed interpolation
                double dx = b.X - a.X;
                if (mesh.IsCylindrical)
                {
                    if (dx > halfW) dx -= mesh.WorldWidth;
                    else if (dx < -halfW) dx += mesh.WorldWidth;
                }
                double dy = b.Y - a.Y;

                const int dashCount = 5;
                for (int d = 0; d < dashCount; d++)
                {
                    double t0 = (d + 0.08) / dashCount;
                    double t1 = (d + 0.62) / dashCount;
                    Point2D p0 = WrapX(mesh, a.X + dx * t0, a.Y + dy * t0);
                    Point2D p1 = WrapX(mesh, a.X + dx * t1, a.Y + dy * t1);

                    AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, p0, p1, pixelWidth: 4.4f, straitCase);
                    AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, p0, p1, pixelWidth: 2.4f, straitDash);
                }

                // Crisp shore crossing anchor markers on both banks
                AppendProjectedDiamond(mesh, mode, verts, normals, uvs, cols, tris, a, pixelRadius: 5.0f, straitCase);
                AppendProjectedDiamond(mesh, mode, verts, normals, uvs, cols, tris, a, pixelRadius: 3.2f, straitAnchor);
                AppendProjectedDiamond(mesh, mode, verts, normals, uvs, cols, tris, b, pixelRadius: 5.0f, straitCase);
                AppendProjectedDiamond(mesh, mode, verts, normals, uvs, cols, tris, b, pixelRadius: 3.2f, straitAnchor);
            }
        }

        // 2c. Hierarchical Political Borders (Province -> State -> Realm) + Golden Realm Capital Markers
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
                if (maskPoles && cordoned[cA] && cordoned[cB]) continue;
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
                    AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b, pixelWidth: 3.4f, realmCase);
                    AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b, pixelWidth: 1.5f, realmEdge);
                }
                else if (sA != sB && (sA > 0 || sB > 0))
                {
                    AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b, pixelWidth: 1.85f, stateBorder);
                }
                else if (bothSea)
                {
                    AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b, pixelWidth: 0.85f, seaZoneBorder);
                }
                else
                {
                    AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b, pixelWidth: 1.05f, provBorder);
                }
            }

            if (data.Realms != null)
            {
                Color32 capDark = new Color32(18, 14, 10, 250);
                Color32 capGold = new Color32(255, 220, 68, 255);
                Color32 capCore = new Color32(255, 252, 232, 255);
                for (int r = 0; r < data.Realms.Length; r++)
                {
                    Point2D cp = data.Realms[r].CapitalPos;
                    AppendProjectedDiamond(mesh, mode, verts, normals, uvs, cols, tris, cp, pixelRadius: 9.2f, capDark);
                    AppendProjectedDiamond(mesh, mode, verts, normals, uvs, cols, tris, cp, pixelRadius: 6.8f, capGold);
                    AppendProjectedSquare(mesh, mode, verts, normals, uvs, cols, tris, cp, pixelRadius: 3.2f, capCore);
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
                AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b, pixelWidth: 2.2f, WorldMapOverlayRenderer.ColorAncientSuture);
            }
        }

        // 4. Bold, high-contrast color-coded tectonic plate boundaries + directional subduction sawtooth barbs
        if (options.ShowPlateBoundaries)
        {
            Color32 darkCasing = new Color32(12, 14, 20, 215);
            int subBarbCounter = 0;

            for (int e = 0; e < mesh.NumEdges; e++)
            {
                PlateBoundaryType bType = data.EdgePlateBoundary[e];
                if (bType == PlateBoundaryType.None) continue;
                if (maskPoles)
                {
                    mesh.GetEdgeCells(e, out int cA, out int cB);
                    if (cordoned[cA] && cordoned[cB]) continue;
                }

                mesh.GetEdgeTriangles(e, out int tA, out int tB);
                if (tB < 0) continue;

                Point2D a = mesh.TriangleCentroids[tA];
                Point2D b = mesh.TriangleCentroids[tB];
                Color32 color = WorldMapOverlayRenderer.GetBoundaryColor(bType);

                float strokePx = (bType == PlateBoundaryType.ConvergentSubduction ||
                                  bType == PlateBoundaryType.ConvergentOceanicArc ||
                                  bType == PlateBoundaryType.ConvergentCollision) ? 3.2f : 2.7f;

                AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b, pixelWidth: strokePx + 1.8f, darkCasing);
                AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b, pixelWidth: strokePx, color);

                if (bType == PlateBoundaryType.ConvergentSubduction || bType == PlateBoundaryType.ConvergentOceanicArc)
                {
                    subBarbCounter++;
                    int stride = mesh.NumCells >= 40000 ? 3 : 2;
                    if (subBarbCounter % stride == 0)
                    {
                        int overCell = data.EdgeOverridingCell[e];
                        if (overCell >= 0)
                        {
                            AppendProjectedSubductionBarb(mesh, mode, verts, normals, uvs, cols, tris, a, b, mesh.CellSites[overCell], darkCasing, color);
                        }
                    }
                }
            }
        }

        // 4b. Volcanic hotspots & trailing island/seamount chains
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
                        AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, p0, p1, pixelWidth: 2.2f, new Color32(255, 165, 60, alpha));
                        AppendProjectedDiamond(mesh, mode, verts, normals, uvs, cols, tris, p1, pixelRadius: 3.5f + 2.5f * fade, new Color32(255, 140, 50, alpha));
                    }
                }

                AppendProjectedDiamond(mesh, mode, verts, normals, uvs, cols, tris, track.PlumePosition, pixelRadius: 8.5f, new Color32(15, 10, 22, 240));
                AppendProjectedDiamond(mesh, mode, verts, normals, uvs, cols, tris, track.PlumePosition, pixelRadius: 5.8f, WorldMapOverlayRenderer.ColorHotspotPlume);
            }
        }

        // 5. Spherical Euler-pole plate direction arrows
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

                    AppendProjectedArrow(mesh, mode, verts, normals, uvs, cols, tris, center, dir, pxLen + 4f, stemPxWidth: 4.8f, new Color32(12, 16, 24, 225));
                    AppendProjectedArrow(mesh, mode, verts, normals, uvs, cols, tris, center, dir, pxLen, stemPxWidth: 2.4f, new Color32(250, 252, 255, 245));
                }
            }
        }

        // 5b. Ocean Currents Overlay (Warm Western-Boundary Gulf Stream vs Cold Eastern-Boundary Humboldt Gyres!)
        if (options.ShowOceanCurrents && data.CellCurrentX != null)
        {
            int colsGrid = 18;
            int rowsGrid = 9;
            Color32 warmCol = new Color32(255, 112, 58, 240);
            Color32 coldCol = new Color32(72, 212, 255, 240);
            Color32 neutralCol = new Color32(180, 214, 238, 200);
            Color32 caseCol = new Color32(8, 16, 28, 205);

            for (int r = 0; r < rowsGrid; r++)
            {
                double y = ((r + 0.5) / rowsGrid) * mesh.WorldHeight;
                for (int c = 0; c < colsGrid; c++)
                {
                    double x = ((c + 0.5) / colsGrid) * mesh.WorldWidth;
                    int cellId = mesh.FindNearestCell(new Point2D(x, y));
                    if (cellId < 0 || data.CellIsLand[cellId]) continue;

                    float cx = data.CellCurrentX[cellId];
                    float cy = data.CellCurrentY[cellId];
                    float mag = Mathf.Sqrt(cx * cx + cy * cy);
                    if (mag < 0.08f) continue;

                    Vector2 dir = new Vector2(cx / mag, cy / mag);
                    float anom = data.CellSeaTempAnomaly[cellId];
                    Color32 col = anom > 0.015f ? warmCol : (anom < -0.015f ? coldCol : neutralCol);
                    float pxLen = 22f + Mathf.Clamp01(Mathf.Abs(anom) * 7f) * 9f;

                    Point2D center = new Point2D(x, y);
                    AppendProjectedArrow(mesh, mode, verts, normals, uvs, cols, tris, center, dir, pxLen + 3.2f, stemPxWidth: 4.0f, caseCol);
                    AppendProjectedArrow(mesh, mode, verts, normals, uvs, cols, tris, center, dir, pxLen, stemPxWidth: 2.1f, col);
                }
            }
        }

        // 6. Optional Prevailing Planetary Wind Arrows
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
                    AppendProjectedArrow(mesh, mode, verts, normals, uvs, cols, tris, center, dir, totalPxLen: 22f, stemPxWidth: 3.2f, new Color32(10, 24, 34, 180));
                    AppendProjectedArrow(mesh, mode, verts, normals, uvs, cols, tris, center, dir, totalPxLen: 19f, stemPxWidth: 1.7f, new Color32(145, 240, 255, 230));
                }
            }
        }

        // 7. Meteoric Impact Crater Rings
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

                AppendProjectedCraterRing(mesh, mode, verts, normals, uvs, cols, tris, cr.Position, cr.RadiusWorld, segs, widthPx + 1.4f, darkCase, dashed: cr.AgeTier == CraterAgeTier.AncientGiant);
                AppendProjectedCraterRing(mesh, mode, verts, normals, uvs, cols, tris, cr.Position, cr.RadiusWorld, segs, widthPx, ringCol, dashed: cr.AgeTier == CraterAgeTier.AncientGiant);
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
                    AppendProjectedDiamond(mesh, mode, verts, normals, uvs, cols, tris, v.Position, pixelRadius: 6.8f, darkCase);
                    AppendProjectedDiamond(mesh, mode, verts, normals, uvs, cols, tris, v.Position, pixelRadius: 4.5f, new Color32(185, 105, 255, 255));
                }
                else
                {
                    Color32 vCol = v.Type == VolcanoType.HotspotShield
                        ? new Color32(255, 75, 195, 255)
                        : (v.Type == VolcanoType.RiftVolcano ? new Color32(255, 140, 45, 255) : new Color32(255, 58, 32, 255));
                    AppendProjectedTriangleMarker(mesh, mode, verts, normals, uvs, cols, tris, v.Position, pixelRadius: 7.8f, darkCase);
                    AppendProjectedTriangleMarker(mesh, mode, verts, normals, uvs, cols, tris, v.Position, pixelRadius: 5.4f, vCol);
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
                        AppendProjectedDiamond(mesh, mode, verts, normals, uvs, cols, tris, dep.Position, pixelRadius: r + 2.2f, darkCase);
                        AppendProjectedDiamond(mesh, mode, verts, normals, uvs, cols, tris, dep.Position, pixelRadius: r, col);
                        break;

                    case ResourceCategory.DomesticableFauna:
                        AppendProjectedTriangleMarker(mesh, mode, verts, normals, uvs, cols, tris, dep.Position, pixelRadius: r + 2.2f, darkCase);
                        AppendProjectedTriangleMarker(mesh, mode, verts, normals, uvs, cols, tris, dep.Position, pixelRadius: r, col);
                        break;

                    default:
                        AppendProjectedSquare(mesh, mode, verts, normals, uvs, cols, tris, dep.Position, pixelRadius: r + 1.8f, darkCase);
                        AppendProjectedSquare(mesh, mode, verts, normals, uvs, cols, tris, dep.Position, pixelRadius: r - 0.2f, col);
                        break;
                }
            }
        }

        return FinalizeVectorMesh(verts, normals, uvs, cols, tris, mesh.WorldWidth, mesh.WorldHeight, mode, "DualMesh_VectorOverlays");
    }

    private static Mesh BuildVectorSelectionMesh(WorldMapData data, int selectedCellId, MapProjectionMode mode)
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
            AppendVectorCellHighlight(mesh, mode, neighbors[i], verts, normals, uvs, cols, tris, nbFill, nbBorder, borderPx: 2.0f);
        }

        Color32 selFill = new Color32(255, 210, 35, 165);
        Color32 selBorder = new Color32(255, 55, 45, 255);
        AppendVectorCellHighlight(mesh, mode, selectedCellId, verts, normals, uvs, cols, tris, selFill, selBorder, borderPx: 3.0f);

        return FinalizeVectorMesh(verts, normals, uvs, cols, tris, mesh.WorldWidth, mesh.WorldHeight, mode, "DualMesh_VectorSelection");
    }

    #endregion

    #region Projection-Aware Geometry Primitives

    private static Point2D WrapX(DualMesh mesh, double x, double y)
    {
        if (mesh.IsCylindrical)
        {
            x %= mesh.WorldWidth;
            if (x < 0.0) x += mesh.WorldWidth;
        }
        y = Math.Max(0.0, Math.Min(mesh.WorldHeight, y));
        return new Point2D(x, y);
    }

    /// <summary>
    /// 16-vertex multi-harmonic fractal micro-island polygon (zero overlaps guaranteed by simulation spatial hash).
    /// </summary>
    private static void AppendFractalMicroIsland(
        DualMesh mesh, MapProjectionMode mode,
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        MicroIsland isl, int indexSeed, float scaleMult, Color32 color, float sphereRadius)
    {
        const int sides = 16;
        Span<Point2D> poly = stackalloc Point2D[sides];
        float cosA = Mathf.Cos(isl.AngleRad);
        float sinA = Mathf.Sin(isl.AngleRad);
        float rx = isl.RadiusX * scaleMult;
        float ry = isl.RadiusY * scaleMult;

        float ph2 = ((indexSeed * 37 + isl.CellId * 13) & 255) * 0.02454f;
        float ph3 = ((indexSeed * 71 + isl.CellId * 29) & 255) * 0.02454f;
        float ph5 = ((indexSeed * 113 + isl.CellId * 43) & 255) * 0.02454f;

        for (int i = 0; i < sides; i++)
        {
            float theta = (i / (float)sides) * Mathf.PI * 2f;
            float lobe = 0.86f
                       + 0.14f * Mathf.Sin(theta * 2f + ph2)
                       + 0.10f * Mathf.Sin(theta * 3f + ph3)
                       + 0.05f * Mathf.Sin(theta * 5f + ph5);
            float lx = Mathf.Cos(theta) * rx * lobe;
            float ly = Mathf.Sin(theta) * ry * lobe;
            double wx = isl.Center.X + (lx * cosA - ly * sinA);
            double wy = Math.Max(0.5, Math.Min(mesh.WorldHeight - 0.5, isl.Center.Y + (lx * sinA + ly * cosA)));
            poly[i] = new Point2D(wx, wy);
        }

        AppendProjectedFilledPoly(mesh, mode, verts, normals, uvs, cols, tris, poly, sides, color, sphereRadius);
    }

    private static void AppendProjectedFilledPoly(
        DualMesh mesh, MapProjectionMode mode,
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Span<Point2D> poly, int count, Color32 color, float sphereRadius)
    {
        double w = mesh.WorldWidth;
        double h = mesh.WorldHeight;

        if (mode == MapProjectionMode.Globe3D)
        {
            int baseIdx = verts.Count;
            for (int i = 0; i < count; i++)
            {
                MapProjection.MapToSphere(poly[i].X, poly[i].Y, w, h, sphereRadius, out double sx, out double sy, out double sz);
                verts.Add(new Vector3((float)sx, (float)sy, (float)sz));
                normals.Add(Vector3.zero);
                uvs.Add(Vector2.zero);
                cols.Add(color);
            }
            for (int j = 1; j < count - 1; j++)
            {
                tris.Add(baseIdx);
                tris.Add(baseIdx + j + 1);
                tris.Add(baseIdx + j);
            }
            return;
        }

        if (mode == MapProjectionMode.Equirectangular)
        {
            AppendMapSpaceFilledPoly(verts, normals, uvs, cols, tris, poly, count, 0.0, color);
            if (mesh.IsCylindrical)
            {
                double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
                for (int i = 0; i < count; i++)
                {
                    if (poly[i].X < minX) minX = poly[i].X;
                    if (poly[i].X > maxX) maxX = poly[i].X;
                }
                if (minX < 0.0)
                    AppendMapSpaceFilledPoly(verts, normals, uvs, cols, tris, poly, count, w, color);
                else if (maxX > w)
                    AppendMapSpaceFilledPoly(verts, normals, uvs, cols, tris, poly, count, -w, color);
            }
            return;
        }

        // EqualEarth or GoodeHomolosine: verify polygon does not straddle seam/cut before projecting
        Span<Point2D> proj = stackalloc Point2D[count];
        int lobe0 = -1;
        for (int i = 0; i < count; i++)
        {
            if (poly[i].X < 0.0 || poly[i].X > w) return;
            if (mode == MapProjectionMode.GoodeHomolosine)
            {
                int l = MapProjection.GetGoodeLobe(poly[i].X, poly[i].Y, w, h);
                if (i == 0) lobe0 = l;
                else if (l != lobe0) return;
            }
            proj[i] = MapProjection.Forward2D(poly[i].X, poly[i].Y, w, h, mode);
        }
        AppendMapSpaceFilledPoly(verts, normals, uvs, cols, tris, proj, count, 0.0, color);
    }

    /// <summary>
    /// Deterministic fractal midpoint displacement along a map edge (endpoints stay pinned so connected
    /// coastline & river networks stay 100% crack-free while looking organic and hand-drawn at high zoom!).
    /// </summary>
    private static void AppendProjectedFractalStroke(
        DualMesh mesh, MapProjectionMode mode,
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D a, Point2D b, float ampFraction, int subdivisions, float pixelWidth, Color32 color, float minZoom = 0f)
    {
        double halfW = mesh.WorldWidth * 0.5;
        bool wrapsX = mesh.IsCylindrical && Math.Abs(a.X - b.X) > halfW;

        if (wrapsX)
        {
            // Keep seam edges straight so both wrap copies match seamlessly
            AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b, pixelWidth, color, minZoom: minZoom);
            return;
        }

        if (mode != MapProjectionMode.Equirectangular && mode != MapProjectionMode.Globe3D &&
            MapProjection.CrossesProjectionSeam(a, b, mesh.WorldWidth, mesh.WorldHeight, mode))
        {
            return;
        }

        // Canonical endpoint ordering so displacement hash is invariant to edge traversal direction (A->B == B->A)
        bool flip = (a.X > b.X) || (Math.Abs(a.X - b.X) < 1e-6 && a.Y > b.Y);
        Point2D pStart = flip ? b : a;
        Point2D pEnd = flip ? a : b;

        // 2 subdivisions -> 5 points (4 organic sub-segments per Voronoi edge)
        Span<Point2D> pts = stackalloc Point2D[5];
        pts[0] = pStart;
        pts[4] = pEnd;

        pts[2] = DisplaceMidpoint(pStart, pEnd, ampFraction, levelSalt: 1);
        if (subdivisions >= 2)
        {
            pts[1] = DisplaceMidpoint(pts[0], pts[2], ampFraction * 0.65f, levelSalt: 2);
            pts[3] = DisplaceMidpoint(pts[2], pts[4], ampFraction * 0.65f, levelSalt: 3);
            for (int i = 0; i < 4; i++)
                AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, pts[i], pts[i + 1], pixelWidth, color, minZoom: minZoom);
        }
        else
        {
            AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, pts[0], pts[2], pixelWidth, color, minZoom: minZoom);
            AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, pts[2], pts[4], pixelWidth, color, minZoom: minZoom);
        }
    }

    private static Point2D DisplaceMidpoint(Point2D a, Point2D b, float ampFraction, int levelSalt)
    {
        double dx = b.X - a.X;
        double dy = b.Y - a.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-5) return new Point2D((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);

        // Deterministic coordinate hash in [-1, +1]
        int hx = (int)Math.Round((a.X + b.X) * 31.7) * 73856093;
        int hy = (int)Math.Round((a.Y + b.Y) * 31.7) * 19349663;
        uint h = (uint)(hx ^ hy ^ (levelSalt * 83492791));
        h ^= h >> 13;
        h *= 0x5bd1e995u;
        h ^= h >> 15;
        double signedRand = ((h & 0xFFFF) / 32767.5) - 1.0;

        double nx = -dy / len;
        double ny = dx / len;
        double offset = signedRand * len * ampFraction;
        return new Point2D((a.X + b.X) * 0.5 + nx * offset, (a.Y + b.Y) * 0.5 + ny * offset);
    }

    private static void AppendProjectedStroke(
        DualMesh mesh, MapProjectionMode mode,
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D a, Point2D b, float pixelWidth, Color32 color, float sphereRadius = GlobeRadius + GlobeOverlayLift, float minZoom = 0f)
    {
        double w = mesh.WorldWidth;
        double h = mesh.WorldHeight;
        double halfW = w * 0.5;

        if (mode == MapProjectionMode.Globe3D)
        {
            MapProjection.MapToSphere(a.X, a.Y, w, h, sphereRadius, out double ax, out double ay, out double az);
            MapProjection.MapToSphere(b.X, b.Y, w, h, sphereRadius, out double bx, out double by, out double bz);
            Vector3 va = new Vector3((float)ax, (float)ay, (float)az);
            Vector3 vb = new Vector3((float)bx, (float)by, (float)bz);
            AppendSphereStroke(verts, normals, uvs, cols, tris, va, vb, pixelWidth, color, minZoom);
            return;
        }

        if (mode == MapProjectionMode.Equirectangular)
        {
            if (mesh.IsCylindrical && Math.Abs(a.X - b.X) > halfW)
            {
                Point2D bNearA = a.X < b.X ? new Point2D(b.X - w, b.Y) : new Point2D(b.X + w, b.Y);
                Point2D aNearB = b.X < a.X ? new Point2D(a.X - w, a.Y) : new Point2D(a.X + w, a.Y);
                AppendScreenStroke2D(verts, normals, uvs, cols, tris, a, bNearA, pixelWidth, color, minZoom);
                AppendScreenStroke2D(verts, normals, uvs, cols, tris, aNearB, b, pixelWidth, color, minZoom);
            }
            else
            {
                AppendScreenStroke2D(verts, normals, uvs, cols, tris, a, b, pixelWidth, color, minZoom);
            }
            return;
        }

        // EqualEarth / GoodeHomolosine
        if (MapProjection.CrossesProjectionSeam(a, b, w, h, mode))
            return;

        Point2D pa = MapProjection.Forward2D(Math.Max(0.0, Math.Min(w, a.X)), a.Y, w, h, mode);
        Point2D pb = MapProjection.Forward2D(Math.Max(0.0, Math.Min(w, b.X)), b.Y, w, h, mode);
        AppendScreenStroke2D(verts, normals, uvs, cols, tris, pa, pb, pixelWidth, color, minZoom);
    }

    private static void AppendSphereStroke(
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Vector3 va, Vector3 vb, float pixelWidth, Color32 color, float minZoom = 0f)
    {
        Vector3 diff = vb - va;
        if (diff.sqrMagnitude < 1e-8f) return;

        Vector3 radial = (va + vb).normalized;
        Vector3 side = Vector3.Cross(radial, diff.normalized);
        if (side.sqrMagnitude < 1e-6f) return;
        side = side.normalized * (pixelWidth * 0.5f);

        Vector2 mode = new Vector2(1f, minZoom);
        int idx = verts.Count;
        verts.Add(va); normals.Add(side); uvs.Add(mode); cols.Add(color);
        verts.Add(va); normals.Add(-side); uvs.Add(mode); cols.Add(color);
        verts.Add(vb); normals.Add(-side); uvs.Add(mode); cols.Add(color);
        verts.Add(vb); normals.Add(side); uvs.Add(mode); cols.Add(color);

        tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
        tris.Add(idx); tris.Add(idx + 3); tris.Add(idx + 2);
    }

    private static void AppendProjectedCraterRing(
        DualMesh mesh, MapProjectionMode mode,
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D center, float radius, int segments, float pixelWidth, Color32 color, bool dashed)
    {
        for (int i = 0; i < segments; i++)
        {
            if (dashed && (i & 1) == 1) continue;
            double a0 = (i / (double)segments) * Math.PI * 2.0;
            double a1 = ((i + 1) / (double)segments) * Math.PI * 2.0;

            Point2D p0 = WrapX(mesh, center.X + Math.Cos(a0) * radius, center.Y + Math.Sin(a0) * radius);
            Point2D p1 = WrapX(mesh, center.X + Math.Cos(a1) * radius, center.Y + Math.Sin(a1) * radius);
            AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, p0, p1, pixelWidth, color);
        }
    }

    private static void GetProjectedPointAndBasis(
        DualMesh mesh, MapProjectionMode mode, Point2D center, float sphereRadius,
        out Vector3 anchor, out Vector3 eastVec, out Vector3 northVec)
    {
        double w = mesh.WorldWidth;
        double h = mesh.WorldHeight;

        if (mode == MapProjectionMode.Globe3D)
        {
            MapProjection.MapToSphereBasis(center.X, center.Y, w, h,
                out double nx, out double ny, out double nz,
                out double ex, out double ey, out double ez,
                out double ux, out double uy, out double uz);
            anchor = new Vector3((float)(nx * sphereRadius), (float)(ny * sphereRadius), (float)(nz * sphereRadius));
            eastVec = new Vector3((float)ex, (float)ey, (float)ez);
            northVec = new Vector3((float)ux, (float)uy, (float)uz);
            return;
        }

        Point2D p = MapProjection.Forward2D(center.X, center.Y, w, h, mode);
        anchor = new Vector3((float)p.X, (float)p.Y, 0f);
        eastVec = Vector3.right;
        northVec = Vector3.up;
    }

    private static void AppendProjectedDiamond(
        DualMesh mesh, MapProjectionMode mode,
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D center, float pixelRadius, Color32 color)
    {
        GetProjectedPointAndBasis(mesh, mode, center, GlobeRadius + GlobeOverlayLift + 0.006f, out Vector3 c, out Vector3 e, out Vector3 u);
        Vector2 uvMode = new Vector2(1f, 0f);

        int idx = verts.Count;
        verts.Add(c); normals.Add(u * pixelRadius); uvs.Add(uvMode); cols.Add(color);
        verts.Add(c); normals.Add(e * pixelRadius); uvs.Add(uvMode); cols.Add(color);
        verts.Add(c); normals.Add(-u * pixelRadius); uvs.Add(uvMode); cols.Add(color);
        verts.Add(c); normals.Add(-e * pixelRadius); uvs.Add(uvMode); cols.Add(color);

        tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
        tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
    }

    private static void AppendProjectedSquare(
        DualMesh mesh, MapProjectionMode mode,
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D center, float pixelRadius, Color32 color)
    {
        GetProjectedPointAndBasis(mesh, mode, center, GlobeRadius + GlobeOverlayLift + 0.007f, out Vector3 c, out Vector3 e, out Vector3 u);
        Vector2 uvMode = new Vector2(1f, 0f);
        float r = pixelRadius * 0.85f;

        int idx = verts.Count;
        verts.Add(c); normals.Add((-e + u) * r); uvs.Add(uvMode); cols.Add(color);
        verts.Add(c); normals.Add((e + u) * r); uvs.Add(uvMode); cols.Add(color);
        verts.Add(c); normals.Add((e - u) * r); uvs.Add(uvMode); cols.Add(color);
        verts.Add(c); normals.Add((-e - u) * r); uvs.Add(uvMode); cols.Add(color);

        tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
        tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
    }

    private static void AppendProjectedTriangleMarker(
        DualMesh mesh, MapProjectionMode mode,
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D center, float pixelRadius, Color32 color)
    {
        GetProjectedPointAndBasis(mesh, mode, center, GlobeRadius + GlobeOverlayLift + 0.006f, out Vector3 c, out Vector3 e, out Vector3 u);
        Vector2 uvMode = new Vector2(1f, 0f);

        int idx = verts.Count;
        verts.Add(c); normals.Add(u * (pixelRadius * 1.15f)); uvs.Add(uvMode); cols.Add(color);
        verts.Add(c); normals.Add(e * (pixelRadius * 0.95f) - u * (pixelRadius * 0.75f)); uvs.Add(uvMode); cols.Add(color);
        verts.Add(c); normals.Add(-e * (pixelRadius * 0.95f) - u * (pixelRadius * 0.75f)); uvs.Add(uvMode); cols.Add(color);

        tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
    }

    private static void AppendProjectedArrow(
        DualMesh mesh, MapProjectionMode mode,
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D center, Vector2 dir2D, float totalPxLen, float stemPxWidth, Color32 color)
    {
        GetProjectedPointAndBasis(mesh, mode, center, GlobeRadius + GlobeOverlayLift + 0.008f, out Vector3 c, out Vector3 e, out Vector3 u);

        Vector3 dir;
        Vector3 perp;
        if (mode == MapProjectionMode.Globe3D)
        {
            dir = (e * dir2D.x + u * dir2D.y).normalized;
            perp = (-e * dir2D.y + u * dir2D.x).normalized;
        }
        else if (mode == MapProjectionMode.EqualEarth || mode == MapProjectionMode.GoodeHomolosine)
        {
            // Rotate 2D vector cleanly along local projected meridians/parallels
            double eps = 4.0;
            Point2D p0 = MapProjection.Forward2D(center.X, center.Y, mesh.WorldWidth, mesh.WorldHeight, mode);
            Point2D p1 = MapProjection.Forward2D(
                Math.Max(0.0, Math.Min(mesh.WorldWidth, center.X + dir2D.x * eps)),
                Math.Max(0.0, Math.Min(mesh.WorldHeight, center.Y + dir2D.y * eps)),
                mesh.WorldWidth, mesh.WorldHeight, mode);
            Vector2 pd = new Vector2((float)(p1.X - p0.X), (float)(p1.Y - p0.Y));
            if (pd.sqrMagnitude < 1e-6f) pd = dir2D;
            else pd.Normalize();
            dir = new Vector3(pd.x, pd.y, 0f);
            perp = new Vector3(-pd.y, pd.x, 0f);
        }
        else
        {
            dir = new Vector3(dir2D.x, dir2D.y, 0f);
            perp = new Vector3(-dir2D.y, dir2D.x, 0f);
        }

        Vector2 uvMode = new Vector2(1f, 0f);
        float halfLen = totalPxLen * 0.5f;
        float headLen = totalPxLen * 0.38f;
        float stemHalf = stemPxWidth * 0.5f;
        float headHalf = stemPxWidth * 1.95f;

        Vector3 tail = -dir * halfLen;
        Vector3 headBase = dir * (halfLen - headLen);
        Vector3 tip = dir * halfLen;

        int idx = verts.Count;
        verts.Add(c); normals.Add(tail + perp * stemHalf); uvs.Add(uvMode); cols.Add(color);
        verts.Add(c); normals.Add(tail - perp * stemHalf); uvs.Add(uvMode); cols.Add(color);
        verts.Add(c); normals.Add(headBase - perp * stemHalf); uvs.Add(uvMode); cols.Add(color);
        verts.Add(c); normals.Add(headBase + perp * stemHalf); uvs.Add(uvMode); cols.Add(color);

        tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
        tris.Add(idx); tris.Add(idx + 3); tris.Add(idx + 2);

        int hIdx = verts.Count;
        verts.Add(c); normals.Add(headBase + perp * headHalf); uvs.Add(uvMode); cols.Add(color);
        verts.Add(c); normals.Add(headBase - perp * headHalf); uvs.Add(uvMode); cols.Add(color);
        verts.Add(c); normals.Add(tip); uvs.Add(uvMode); cols.Add(color);

        tris.Add(hIdx); tris.Add(hIdx + 2); tris.Add(hIdx + 1);
    }

    private static void AppendProjectedSubductionBarb(
        DualMesh mesh, MapProjectionMode mode,
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D a, Point2D b, Point2D overridingSite, Color32 outlineColor, Color32 fillColor)
    {
        double halfW = mesh.WorldWidth * 0.5;
        if (mesh.IsCylindrical && Math.Abs(a.X - b.X) > halfW)
            return;
        if (mode != MapProjectionMode.Equirectangular && mode != MapProjectionMode.Globe3D &&
            MapProjection.CrossesProjectionSeam(a, b, mesh.WorldWidth, mesh.WorldHeight, mode))
            return;

        Point2D mid = new Point2D((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);
        double tx = b.X - a.X;
        double ty = b.Y - a.Y;
        double tLen = Math.Sqrt(tx * tx + ty * ty);
        if (tLen < 1e-5) return;
        tx /= tLen;
        ty /= tLen;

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

        GetProjectedPointAndBasis(mesh, mode, mid, GlobeRadius + GlobeOverlayLift + 0.004f, out Vector3 c, out Vector3 e, out Vector3 u);
        Vector3 tan = (e * (float)tx + u * (float)ty).normalized;
        Vector3 nrm = (e * (float)nx + u * (float)ny).normalized;

        AppendBarbTriangle3D(verts, normals, uvs, cols, tris, c, tan, nrm, baseHalfPx: 5.2f, heightPx: 9.8f, outlineColor);
        AppendBarbTriangle3D(verts, normals, uvs, cols, tris, c, tan, nrm, baseHalfPx: 3.7f, heightPx: 7.4f, fillColor);
    }

    private static void AppendBarbTriangle3D(
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Vector3 anchor, Vector3 tan, Vector3 nrm, float baseHalfPx, float heightPx, Color32 color)
    {
        Vector2 uvMode = new Vector2(1f, 0f);
        Vector3 p0 = -tan * baseHalfPx + nrm * 0.8f;
        Vector3 p1 = tan * baseHalfPx + nrm * 0.8f;
        Vector3 tip = nrm * (heightPx + 0.8f);

        int idx = verts.Count;
        verts.Add(anchor); normals.Add(p0); uvs.Add(uvMode); cols.Add(color);
        verts.Add(anchor); normals.Add(p1); uvs.Add(uvMode); cols.Add(color);
        verts.Add(anchor); normals.Add(tip); uvs.Add(uvMode); cols.Add(color);

        tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
        tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
    }

    private static void AppendVectorCellHighlight(
        DualMesh mesh, MapProjectionMode mode, int cellId,
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Color32 fillColor, Color32 borderColor, float borderPx)
    {
        if (mode == MapProjectionMode.Globe3D && mesh.IsSpherical)
        {
            Span<Point3D> poly3 = stackalloc Point3D[64];
            int c3 = mesh.GetCellPolygon3D(cellId, poly3);
            if (c3 < 3 || c3 > poly3.Length) return;

            float fillR = GlobeRadius + GlobeSelectionLift - 0.008f;
            float strokeR = GlobeRadius + GlobeSelectionLift;

            int centerIdx = verts.Count;
            verts.Add(mesh.CellSites3D[cellId].ToVector3(fillR));
            normals.Add(Vector3.zero); uvs.Add(Vector2.zero); cols.Add(fillColor);

            int ringStart = verts.Count;
            for (int i = 0; i < c3; i++)
            {
                verts.Add(poly3[i].ToVector3(fillR));
                normals.Add(Vector3.zero); uvs.Add(Vector2.zero); cols.Add(fillColor);
            }
            for (int i = 0; i < c3; i++)
            {
                int i0 = ringStart + i;
                int i1 = ringStart + ((i + 1) % c3);
                tris.Add(centerIdx); tris.Add(i1); tris.Add(i0);
                tris.Add(centerIdx); tris.Add(i0); tris.Add(i1);
                AppendSphereStroke(verts, normals, uvs, cols, tris,
                    poly3[i].ToVector3(strokeR), poly3[(i + 1) % c3].ToVector3(strokeR), borderPx, borderColor);
            }
            return;
        }

        Span<Point2D> poly = stackalloc Point2D[64];
        int count = mesh.GetCellPolygon(cellId, poly);
        if (count < 3 || count > poly.Length) return;

        AppendProjectedFilledPoly(mesh, mode, verts, normals, uvs, cols, tris, poly, count, fillColor, GlobeRadius + GlobeSelectionLift - 0.008f);
        for (int i = 0; i < count; i++)
        {
            Point2D a = poly[i];
            Point2D b = poly[(i + 1) % count];
            AppendProjectedStroke(mesh, mode, verts, normals, uvs, cols, tris, a, b, borderPx, borderColor, GlobeRadius + GlobeSelectionLift);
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
            uvs.Add(Vector2.zero);
            cols.Add(color);
        }
        for (int j = 1; j < count - 1; j++)
        {
            tris.Add(baseIdx);
            tris.Add(baseIdx + j + 1);
            tris.Add(baseIdx + j);
        }
    }

    private static void AppendScreenStroke2D(
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        Point2D a, Point2D b, float pixelWidth, Color32 color, float minZoom = 0f)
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
        Vector2 mode = new Vector2(1f, minZoom);

        int idx = verts.Count;
        verts.Add(va); normals.Add(nPos); uvs.Add(mode); cols.Add(color);
        verts.Add(va); normals.Add(nNeg); uvs.Add(mode); cols.Add(color);
        verts.Add(vb); normals.Add(nNeg); uvs.Add(mode); cols.Add(color);
        verts.Add(vb); normals.Add(nPos); uvs.Add(mode); cols.Add(color);

        tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
        tris.Add(idx); tris.Add(idx + 3); tris.Add(idx + 2);
    }

    private static Mesh FinalizeVectorMesh(
        List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs, List<Color32> cols, List<int> tris,
        double worldWidth, double worldHeight, MapProjectionMode mode, string name)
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

        if (mode == MapProjectionMode.Globe3D)
        {
            float d = GlobeRadius * 2.4f;
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(d, d, d));
        }
        else
        {
            mesh.bounds = new Bounds(
                new Vector3((float)(worldWidth * 0.5), (float)(worldHeight * 0.5), 0f),
                new Vector3((float)worldWidth * 1.2f, (float)worldHeight * 1.2f, 10f));
        }
        return mesh;
    }

    #endregion
}
