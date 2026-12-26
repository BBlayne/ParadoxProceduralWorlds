using System.Collections.Generic;
using ProceduralWorldGen.DualMesh;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Handles clicking on the world map across all 4 projection modes (Equirectangular 2D,
/// Equal Earth 2D, Goode Homolosine 2D, and 3D Interactive Globe) to select a cell,
/// highlight the cell and its neighbors, and populate the Play-Mode Cell Debug Inspector.
/// Distinguishes clean clicks from click-and-hold panning/orbiting via <see cref="PlayerController.IsDraggingOrDragged"/>.
/// </summary>
public class MapCellDebugHighlight : MonoBehaviour
{
    public MapDisplay mapDisplay;
    public Material material;

    [SerializeField] private GraphicRaycaster raycaster;
    [SerializeField] private EventSystem eventSystem;

    public List<Vector2> polygon;

    [Header("Raycast")]
    [SerializeField] private Camera targetCamera;

    [Header("Texture Info")]
    [SerializeField] private Texture2D sourceTexture;

    private bool _bActive;
    private bool _isSculptStrokeActive;
    private int _lastSculptCell = -1;
    private float _nextSculptStampTime;
    private readonly List<RaycastResult> _raycastResults = new List<RaycastResult>(16);

    private void OnEnable()
    {
        WorldEvents.OnWorldMapGenerationFinished += HandleWorldGenerated;
    }

    private void OnDisable()
    {
        WorldEvents.OnWorldMapGenerationFinished -= HandleWorldGenerated;
    }

    private void HandleWorldGenerated()
    {
        _bActive = true;
    }

    private void Start()
    {
        polygon = new List<Vector2>();

        if (material == null && mapDisplay != null)
        {
            material = mapDisplay.MapUIMaterial;
            if (material != null)
            {
                material.SetVectorArray("_Polygon", new Vector4[32]);
                material.SetInt("_VertexCount", 0);
                material.SetFloat("_HasSelection", 0f);
            }
        }

        if (targetCamera == null)
            targetCamera = Camera.main;

        if (eventSystem == null)
            eventSystem = EventSystem.current;
    }

    private void OnDestroy()
    {
        if (material != null)
        {
            material.SetInt("_VertexCount", 0);
            material.SetFloat("_HasSelection", 0f);
            material.SetFloat("_HasOverlay", 0f);
        }
    }

    private void Update()
    {
        if (!_bActive || Mouse.current == null)
            return;

        var worldGen = WorldGenerator.WorldGeneratorInstance;
        if (worldGen == null || worldGen.CurrentWorld == null || worldGen.CurrentWorld.DualMesh == null)
            return;

        if (worldGen.RegionalPreview != null && worldGen.RegionalPreview.IsActive)
        {
            if (_isSculptStrokeActive)
            {
                worldGen.EndBrushStroke();
                _isSculptStrokeActive = false;
            }
            return;
        }

        // Interactive Sculpt / Paint Brush mode (Left-drag paints; Right/Middle-drag pans)
        if (worldGen.IsSculptingToolActive)
        {
            if (Mouse.current.leftButton.wasPressedThisFrame)
            {
                int cell = PickCellUnderMouse(worldGen);
                if (cell >= 0)
                {
                    worldGen.BeginBrushStroke();
                    _isSculptStrokeActive = true;
                    worldGen.ApplyBrushAtCell(cell);
                    _lastSculptCell = cell;
                    _nextSculptStampTime = Time.unscaledTime + 0.045f;
                }
            }
            else if (_isSculptStrokeActive && Mouse.current.leftButton.isPressed)
            {
                int cell = PickCellUnderMouse(worldGen);
                if (cell >= 0 && (cell != _lastSculptCell || Time.unscaledTime >= _nextSculptStampTime))
                {
                    worldGen.ApplyBrushAtCell(cell);
                    _lastSculptCell = cell;
                    _nextSculptStampTime = Time.unscaledTime + 0.045f;
                }
            }
            else if (_isSculptStrokeActive && !Mouse.current.leftButton.isPressed)
            {
                worldGen.EndBrushStroke();
                _isSculptStrokeActive = false;
                _lastSculptCell = -1;
            }
            return;
        }

        if (_isSculptStrokeActive)
        {
            worldGen.EndBrushStroke();
            _isSculptStrokeActive = false;
        }

        // Trigger selection on Left-Click RELEASE only when the user clicked without panning/orbiting
        if (Mouse.current.leftButton.wasReleasedThisFrame && !PlayerController.IsDraggingOrDragged)
        {
            int picked = PickCellUnderMouse(worldGen);
            if (picked >= 0)
                worldGen.SelectCell(picked);
        }
    }

    private int PickCellUnderMouse(WorldGenerator worldGen)
    {
        if (eventSystem == null)
            eventSystem = EventSystem.current;
        if (eventSystem == null)
            return -1;

        if (targetCamera == null)
            targetCamera = Camera.main;
        if (targetCamera == null)
            return -1;

        Vector2 screenPos = Mouse.current.position.ReadValue();
        var pointerData = new PointerEventData(eventSystem) { position = screenPos };
        _raycastResults.Clear();
        eventSystem.RaycastAll(pointerData, _raycastResults);

        RawImage mapImg = mapDisplay != null ? mapDisplay.MapDisplayImgTarget : null;

        // Block picking if any HUD panel/control is under the cursor
        for (int i = 0; i < _raycastResults.Count; i++)
        {
            GameObject go = _raycastResults[i].gameObject;
            if (go == null) continue;
            if (mapImg != null && go == mapImg.gameObject)
                break;
            return -1;
        }

        // 3D Interactive Globe picking via analytical ray-sphere intersection!
        if (worldGen.ProjectionMode == MapProjectionMode.Globe3D)
        {
            Ray ray = targetCamera.ScreenPointToRay(new Vector3(screenPos.x, screenPos.y, 0f));
            float r = VectorWorldMapRenderer.GlobeRadius;
            float b = Vector3.Dot(ray.origin, ray.direction);
            float c = Vector3.Dot(ray.origin, ray.origin) - r * r;
            float disc = b * b - c;
            if (disc < 0f) return -1;

            float t = -b - Mathf.Sqrt(disc);
            if (t <= 0f) return -1;

            Vector3 hit = ray.origin + ray.direction * t;
            DualMesh mesh = worldGen.CurrentWorld.DualMesh;
            return mesh.IsSpherical
                ? mesh.FindNearestCell3D(new Point3D(hit.x, hit.y, hit.z))
                : mesh.FindNearestCell(MapProjection.SphereToMap(hit.x, hit.y, hit.z, mesh.WorldWidth, mesh.WorldHeight));
        }

        // 2D Map picking (Equirectangular, Equal Earth, Goode Homolosine)
        if (mapImg == null || _raycastResults.Count == 0)
            return -1;

        if (!MapUtils.ScreenToUV(mapImg, screenPos, targetCamera, out Vector2 uv))
            return -1;

        return worldGen.GetDualMeshCellFromUV(uv);
    }
}
