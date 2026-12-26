using System;
using ProceduralWorldGen.DualMesh;
using ProceduralWorldGen.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

/// <summary>
/// Interactive Local Regional Map &amp; 3D Eroded Terrain Preview controller.
/// Re-projects any selected location on the globe (including exact North/South Poles!) onto a
/// distortion-free Lambert Azimuthal Equal-Area local patch, and renders either:
/// - Distortion-free Flat 2D Regional Atlas (ideal for D&amp;D regional maps &amp; polar inspection)
/// - 3D Interactive Terrain Preview displaced &amp; shaded with Runevision's Fast &amp; Gorgeous Erosion Filter
///   (Phacelle Noise + Stacked Fading multi-octave branching gullies &amp; analytical normals).
/// </summary>
public class RegionalMapPreviewController : MonoBehaviour
{
    private const float TerrainWorldSize = 24f;
    private const int MeshGridResolution = 220;
    private const int SampleTextureResolution = 256;

    public bool IsActive { get; private set; }
    public bool Is3DMode { get; private set; } = true;
    public int CenterCellId { get; private set; } = -1;
    public float AngularRadiusDeg { get; private set; } = 18f;
    public RegionalHeightfieldData CurrentPatch { get; private set; }

    // Live Runevision erosion & lighting controls
    public float ErosionStrength { get; private set; } = 0.58f;
    public float GullyScale { get; private set; } = 11.0f;
    public float ErosionDetail { get; private set; } = 1.25f;
    public float RidgeRounding { get; private set; } = 0.25f;
    public float HeightScale { get; private set; } = 2.3f;
    public float SunAzimuthDeg { get; private set; } = 42f;

    private GameObject _terrainRoot;
    private MeshFilter _meshFilter;
    private MeshRenderer _meshRenderer;
    private Mesh _gridMesh;
    private Material _erosionMaterial;
    private Texture2D _heightTex;
    private Texture2D _biomeTex;
    private Texture2D _auxTex;

    private Camera _camera;
    private PlayerController _playerController;
    private VectorWorldMapRenderer _globalMapRenderer;

    // Saved global camera state restored cleanly on exit
    private bool _savedOrtho;
    private float _savedOrthoSize;
    private float _savedFov;
    private float _savedNear;
    private float _savedFar;
    private Vector3 _savedCamPos;
    private Quaternion _savedCamRot;
    private bool _savedGlobalVisible;

    // 3D Orbit / 2D Flat Regional camera state
    private Vector3 _focusTarget = Vector3.zero;
    private float _yawDeg = 32f;
    private float _pitchDeg = 36f;
    private float _distance = 25f;
    private Vector2 _lastMousePos;
    private bool _isOrbiting;
    private bool _isPanning;

    public void OpenRegion(WorldMapData data, int centerCellId, bool startIn3D = true, float angularRadiusDeg = 18f, EMapViewMode viewMode = EMapViewMode.Biomes)
    {
        if (data == null || data.Mesh == null || centerCellId < 0 || centerCellId >= data.NumCells)
            return;

        EnsureInitialized();

        if (!IsActive)
        {
            SaveGlobalCameraAndHideGlobalMap();
        }

        IsActive = true;
        Is3DMode = startIn3D;
        CenterCellId = centerCellId;
        AngularRadiusDeg = Mathf.Clamp(angularRadiusDeg, 5f, 55f);

        RebuildRegionalPatch(data, viewMode);

        _focusTarget = Vector3.zero;
        if (Is3DMode)
        {
            _yawDeg = 32f;
            _pitchDeg = 36f;
            _distance = 25f;
        }
        else
        {
            _yawDeg = 0f;
            _pitchDeg = 89.5f;
            _distance = 29f;
        }

        ApplyCameraModeSettings();
        ApplyMaterialProperties();
        _terrainRoot.SetActive(true);
    }

    public void CloseRegion()
    {
        if (!IsActive) return;

        IsActive = false;
        if (_terrainRoot != null)
            _terrainRoot.SetActive(false);

        RestoreGlobalCameraAndShowGlobalMap();
    }

    public void Set3DMode(bool enable3D)
    {
        if (!IsActive) return;
        Is3DMode = enable3D;
        if (Is3DMode)
        {
            if (_pitchDeg > 80f) _pitchDeg = 38f;
            _yawDeg = 32f;
            _distance = Mathf.Clamp(_distance, 8f, 40f);
        }
        else
        {
            _yawDeg = 0f;
            _pitchDeg = 89.5f;
            _distance = 29f;
        }
        ApplyCameraModeSettings();
        ApplyMaterialProperties();
    }

    public void SetAngularRadius(WorldMapData data, float angularRadiusDeg, EMapViewMode viewMode)
    {
        AngularRadiusDeg = Mathf.Clamp(angularRadiusDeg, 5f, 55f);
        if (IsActive && data != null && CenterCellId >= 0)
        {
            RebuildRegionalPatch(data, viewMode);
        }
    }

    public void RefreshPatchColors(WorldMapData data, EMapViewMode viewMode)
    {
        if (!IsActive || data == null || CurrentPatch == null) return;
        UploadBiomeTexture(data, CurrentPatch, viewMode);
    }

    public void SetErosionParameters(
        float erosionStrength,
        float gullyScale,
        float erosionDetail,
        float ridgeRounding,
        float heightScale,
        float sunAzimuthDeg)
    {
        ErosionStrength = Mathf.Clamp(erosionStrength, 0f, 1.2f);
        GullyScale = Mathf.Clamp(gullyScale, 3f, 32f);
        ErosionDetail = Mathf.Clamp(erosionDetail, 0.2f, 3.0f);
        RidgeRounding = Mathf.Clamp01(ridgeRounding);
        HeightScale = Mathf.Clamp(heightScale, 0.2f, 6.0f);
        SunAzimuthDeg = sunAzimuthDeg;
        ApplyMaterialProperties();
    }

    private void EnsureInitialized()
    {
        if (_camera == null) _camera = Camera.main;
        if (_playerController == null) _playerController = FindAnyObjectByType<PlayerController>();
        if (_globalMapRenderer == null) _globalMapRenderer = FindAnyObjectByType<VectorWorldMapRenderer>();

        if (_terrainRoot != null) return;

        _terrainRoot = new GameObject("RegionalTerrainPreviewRoot");
        _terrainRoot.transform.SetParent(transform, false);
        _terrainRoot.transform.position = Vector3.zero;

        _meshFilter = _terrainRoot.AddComponent<MeshFilter>();
        _meshRenderer = _terrainRoot.AddComponent<MeshRenderer>();

        Shader shader = Shader.Find("Unlit/RegionalTerrainErosion");
        if (shader == null) shader = Resources.Load<Shader>("Shaders/RegionalTerrainErosion");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");

        _erosionMaterial = new Material(shader);
        _meshRenderer.sharedMaterial = _erosionMaterial;
        _meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        _meshRenderer.receiveShadows = false;

        _gridMesh = BuildGridMesh(MeshGridResolution, TerrainWorldSize);
        _meshFilter.sharedMesh = _gridMesh;
        _terrainRoot.SetActive(false);
    }

    private void RebuildRegionalPatch(WorldMapData data, EMapViewMode viewMode)
    {
        CurrentPatch = RegionalHeightfieldSampler.SampleRegion(
            data,
            CenterCellId,
            AngularRadiusDeg,
            SampleTextureResolution);

        int res = CurrentPatch.Resolution;

        if (_heightTex == null || _heightTex.width != res)
        {
            if (_heightTex != null) Destroy(_heightTex);
            _heightTex = new Texture2D(res, res, TextureFormat.RGFloat, mipChain: false, linear: true)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
        }

        if (_auxTex == null || _auxTex.width != res)
        {
            if (_auxTex != null) Destroy(_auxTex);
            _auxTex = new Texture2D(res, res, TextureFormat.RGBA32, mipChain: false, linear: true)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
        }

        var hColors = new Color[res * res];
        var auxColors = new Color32[res * res];
        for (int i = 0; i < res * res; i++)
        {
            hColors[i] = new Color(CurrentPatch.Height[i], CurrentPatch.SmoothHeight[i], 0f, 1f);
            auxColors[i] = new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(CurrentPatch.RiverMask[i] * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(CurrentPatch.Moisture[i] * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(CurrentPatch.SnowCover[i] * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(CurrentPatch.Temperature[i] * 255f), 0, 255));
        }

        _heightTex.SetPixels(hColors);
        _heightTex.Apply(false, false);

        _auxTex.SetPixels32(auxColors);
        _auxTex.Apply(false, false);

        UploadBiomeTexture(data, CurrentPatch, viewMode);

        // Deterministic UV offset from world seed + center cell so Phacelle gullies stay coherent for each region
        float ox = ((data.Config.Seed * 0.00137f) % 100f) + (float)(CurrentPatch.CenterLonDeg * 0.01);
        float oy = ((data.Config.Seed * 0.00291f) % 100f) + (float)(CurrentPatch.CenterLatDeg * 0.01);

        _erosionMaterial.SetTexture("_HeightTex", _heightTex);
        _erosionMaterial.SetTexture("_AuxTex", _auxTex);
        _erosionMaterial.SetVector("_SeedOffset", new Vector4(ox, oy, 0f, 0f));
    }

    private void UploadBiomeTexture(WorldMapData data, RegionalHeightfieldData patch, EMapViewMode viewMode)
    {
        int res = patch.Resolution;
        if (_biomeTex == null || _biomeTex.width != res)
        {
            if (_biomeTex != null) Destroy(_biomeTex);
            _biomeTex = new Texture2D(res, res, TextureFormat.RGBA32, mipChain: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
        }

        // Always allow viewing polar cell colors in Regional Preview (never mask them out as flat white caps!)
        Color32[] palette = WorldMapOverlayRenderer.BuildCellPalette(data, viewMode, hidePolarCaps: false);
        var pixels = new Color32[res * res];
        for (int i = 0; i < res * res; i++)
        {
            int c = patch.NearestCellId[i];
            pixels[i] = (c >= 0 && c < palette.Length) ? palette[c] : new Color32(40, 80, 120, 255);
        }

        // Gentle 1-pass 3x3 box blur on biome albedo so transitions across Voronoi cell edges look organic in 3D
        var smoothPx = new Color32[res * res];
        for (int y = 0; y < res; y++)
        {
            int ym = y > 0 ? y - 1 : 0;
            int yp = y < res - 1 ? y + 1 : res - 1;
            for (int x = 0; x < res; x++)
            {
                int xm = x > 0 ? x - 1 : 0;
                int xp = x < res - 1 ? x + 1 : res - 1;
                Color32 c00 = pixels[ym * res + xm];
                Color32 c10 = pixels[ym * res + x];
                Color32 c20 = pixels[ym * res + xp];
                Color32 c01 = pixels[y * res + xm];
                Color32 c11 = pixels[y * res + x];
                Color32 c21 = pixels[y * res + xp];
                Color32 c02 = pixels[yp * res + xm];
                Color32 c12 = pixels[yp * res + x];
                Color32 c22 = pixels[yp * res + xp];

                int r = (c00.r + c10.r + c20.r + c01.r + c11.r * 2 + c21.r + c02.r + c12.r + c22.r) / 10;
                int g = (c00.g + c10.g + c20.g + c01.g + c11.g * 2 + c21.g + c02.g + c12.g + c22.g) / 10;
                int b = (c00.b + c10.b + c20.b + c01.b + c11.b * 2 + c21.b + c02.b + c12.b + c22.b) / 10;
                smoothPx[y * res + x] = new Color32((byte)r, (byte)g, (byte)b, 255);
            }
        }

        _biomeTex.SetPixels32(smoothPx);
        _biomeTex.Apply(false, false);
        _erosionMaterial.SetTexture("_BiomeTex", _biomeTex);
    }

    private void ApplyMaterialProperties()
    {
        if (_erosionMaterial == null) return;
        _erosionMaterial.SetFloat("_Is3DMode", Is3DMode ? 1f : 0f);
        _erosionMaterial.SetFloat("_HeightScale", HeightScale);
        _erosionMaterial.SetFloat("_MeshSize", TerrainWorldSize);
        _erosionMaterial.SetFloat("_ErosionStrength", ErosionStrength);
        _erosionMaterial.SetFloat("_GullyScale", GullyScale);
        _erosionMaterial.SetFloat("_ErosionDetail", ErosionDetail);
        _erosionMaterial.SetFloat("_RidgeRounding", RidgeRounding);

        float rad = SunAzimuthDeg * Mathf.Deg2Rad;
        float elevRad = (Is3DMode ? 34f : 48f) * Mathf.Deg2Rad;
        Vector3 sun = new Vector3(
            Mathf.Cos(elevRad) * Mathf.Sin(rad),
            Mathf.Sin(elevRad),
            -Mathf.Cos(elevRad) * Mathf.Cos(rad)).normalized;
        _erosionMaterial.SetVector("_SunDir", new Vector4(sun.x, sun.y, sun.z, 0f));
    }

    private void SaveGlobalCameraAndHideGlobalMap()
    {
        if (_camera != null)
        {
            _savedOrtho = _camera.orthographic;
            _savedOrthoSize = _camera.orthographicSize;
            _savedFov = _camera.fieldOfView;
            _savedNear = _camera.nearClipPlane;
            _savedFar = _camera.farClipPlane;
            _savedCamPos = _camera.transform.position;
            _savedCamRot = _camera.transform.rotation;
        }

        if (_globalMapRenderer != null)
        {
            _savedGlobalVisible = _globalMapRenderer.gameObject.activeSelf;
            _globalMapRenderer.gameObject.SetActive(false);
        }
    }

    private void RestoreGlobalCameraAndShowGlobalMap()
    {
        if (_globalMapRenderer != null)
            _globalMapRenderer.gameObject.SetActive(_savedGlobalVisible);

        if (_camera != null)
        {
            _camera.orthographic = _savedOrtho;
            _camera.orthographicSize = _savedOrthoSize;
            _camera.fieldOfView = _savedFov;
            _camera.nearClipPlane = _savedNear;
            _camera.farClipPlane = _savedFar;
            _camera.transform.position = _savedCamPos;
            _camera.transform.rotation = _savedCamRot;
        }
    }

    private void ApplyCameraModeSettings()
    {
        if (_camera == null) return;
        _camera.orthographic = false;
        _camera.fieldOfView = Is3DMode ? 45f : 38f;
        _camera.nearClipPlane = 0.15f;
        _camera.farClipPlane = 200f;
        UpdateCameraTransform();
    }

    private void Update()
    {
        if (!IsActive || _camera == null || Mouse.current == null)
            return;

        Vector2 mousePos = Mouse.current.position.ReadValue();
        bool overUI = _playerController != null && _playerController.IsPointerOverControlUI(mousePos);

        // Keyboard WASD pan + Q/E rotate
        if (Keyboard.current != null)
        {
            if (Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                CloseRegion();
                return;
            }

            Vector2 move = Vector2.zero;
            if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed) move.y += 1f;
            if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed) move.y -= 1f;
            if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed) move.x -= 1f;
            if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) move.x += 1f;

            if (move.sqrMagnitude > 0f)
            {
                float yawRad = _yawDeg * Mathf.Deg2Rad;
                Vector3 fwd = new Vector3(-Mathf.Sin(yawRad), 0f, -Mathf.Cos(yawRad));
                Vector3 right = new Vector3(Mathf.Cos(yawRad), 0f, -Mathf.Sin(yawRad));
                float spd = _distance * 0.55f * Time.deltaTime;
                _focusTarget += (right * move.x - fwd * move.y) * spd;
                ClampFocusTarget();
            }

            if (Is3DMode)
            {
                if (Keyboard.current.qKey.isPressed) _yawDeg -= 55f * Time.deltaTime;
                if (Keyboard.current.eKey.isPressed) _yawDeg += 55f * Time.deltaTime;
            }
        }

        // Left-drag: orbit in 3D mode, pan in Flat 2D mode; Right/Middle-drag: pan in 3D mode
        bool leftDown = Mouse.current.leftButton.wasPressedThisFrame;
        bool rightOrMidDown = Mouse.current.rightButton.wasPressedThisFrame || Mouse.current.middleButton.wasPressedThisFrame;

        if ((leftDown || rightOrMidDown) && !overUI)
        {
            _lastMousePos = mousePos;
            if (Is3DMode)
            {
                _isOrbiting = leftDown;
                _isPanning = rightOrMidDown;
            }
            else
            {
                _isOrbiting = false;
                _isPanning = true;
            }
        }

        if (_isOrbiting && Mouse.current.leftButton.isPressed)
        {
            Vector2 delta = mousePos - _lastMousePos;
            _yawDeg += delta.x * 0.35f;
            _pitchDeg = Mathf.Clamp(_pitchDeg - delta.y * 0.30f, 10f, 84f);
            _lastMousePos = mousePos;
        }
        else if (_isPanning && (Mouse.current.rightButton.isPressed || Mouse.current.middleButton.isPressed || (!Is3DMode && Mouse.current.leftButton.isPressed)))
        {
            Vector2 delta = mousePos - _lastMousePos;
            float yawRad = _yawDeg * Mathf.Deg2Rad;
            Vector3 right = new Vector3(Mathf.Cos(yawRad), 0f, -Mathf.Sin(yawRad));
            Vector3 forward = new Vector3(Mathf.Sin(yawRad), 0f, Mathf.Cos(yawRad));
            float panScale = _distance * 0.0016f;
            _focusTarget -= (right * delta.x + forward * delta.y) * panScale;
            ClampFocusTarget();
            _lastMousePos = mousePos;
        }

        if (!Mouse.current.leftButton.isPressed) _isOrbiting = false;
        if (!Mouse.current.rightButton.isPressed && !Mouse.current.middleButton.isPressed && (Is3DMode || !Mouse.current.leftButton.isPressed))
            _isPanning = false;

        // Scrollwheel zoom
        float scrollY = Mouse.current.scroll.ReadValue().y;
        if (Mathf.Abs(scrollY) > 0.01f && !overUI)
        {
            float notches = Mathf.Clamp(scrollY / 120f, -3f, 3f);
            if (Mathf.Abs(notches) < 0.1f) notches = Mathf.Sign(scrollY);
            _distance = Mathf.Clamp(_distance * Mathf.Pow(0.86f, notches), 3.5f, 48f);
        }

        UpdateCameraTransform();
    }

    private void ClampFocusTarget()
    {
        float lim = TerrainWorldSize * 0.45f;
        _focusTarget.x = Mathf.Clamp(_focusTarget.x, -lim, lim);
        _focusTarget.z = Mathf.Clamp(_focusTarget.z, -lim, lim);
        _focusTarget.y = 0f;
    }

    private void UpdateCameraTransform()
    {
        if (_camera == null) return;
        float pitchRad = _pitchDeg * Mathf.Deg2Rad;
        float yawRad = _yawDeg * Mathf.Deg2Rad;

        // Place camera at orbit offset looking down at _focusTarget (North = +Z, East = +X, Up = +Y)
        float horiz = _distance * Mathf.Cos(pitchRad);
        Vector3 offset = new Vector3(
            -horiz * Mathf.Sin(yawRad),
            _distance * Mathf.Sin(pitchRad),
            -horiz * Mathf.Cos(yawRad));

        _camera.transform.position = _focusTarget + offset;
        _camera.transform.LookAt(_focusTarget, Vector3.up);
    }

    private static Mesh BuildGridMesh(int gridRes, float worldSize)
    {
        int vertsPerSide = gridRes;
        int vertCount = vertsPerSide * vertsPerSide;
        int quadCount = (vertsPerSide - 1) * (vertsPerSide - 1);

        var vertices = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        var triangles = new int[quadCount * 6];

        float half = worldSize * 0.5f;
        float inv = 1f / (vertsPerSide - 1);

        for (int z = 0; z < vertsPerSide; z++)
        {
            float v = z * inv;
            float pz = -half + v * worldSize;
            for (int x = 0; x < vertsPerSide; x++)
            {
                float u = x * inv;
                float px = -half + u * worldSize;
                int idx = z * vertsPerSide + x;
                vertices[idx] = new Vector3(px, 0f, pz);
                uvs[idx] = new Vector2(u, v);
            }
        }

        int ti = 0;
        for (int z = 0; z < vertsPerSide - 1; z++)
        {
            for (int x = 0; x < vertsPerSide - 1; x++)
            {
                int i00 = z * vertsPerSide + x;
                int i10 = i00 + 1;
                int i01 = i00 + vertsPerSide;
                int i11 = i01 + 1;

                triangles[ti++] = i00;
                triangles[ti++] = i01;
                triangles[ti++] = i11;

                triangles[ti++] = i00;
                triangles[ti++] = i11;
                triangles[ti++] = i10;
            }
        }

        var mesh = new Mesh
        {
            name = "RegionalErosionGridMesh",
            indexFormat = vertCount > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
        };
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        // Expand bounds generously to include max 3D vertical displacement so frustum culling never clips peaks
        mesh.bounds = new Bounds(new Vector3(0f, 3f, 0f), new Vector3(worldSize * 1.1f, 14f, worldSize * 1.1f));
        return mesh;
    }

    private void OnDestroy()
    {
        if (_gridMesh != null) Destroy(_gridMesh);
        if (_erosionMaterial != null) Destroy(_erosionMaterial);
        if (_heightTex != null) Destroy(_heightTex);
        if (_biomeTex != null) Destroy(_biomeTex);
        if (_auxTex != null) Destroy(_auxTex);
    }
}
