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

        // Trigger selection on Left-Click RELEASE only when the user clicked without panning/orbiting
        if (Mouse.current.leftButton.wasReleasedThisFrame && !PlayerController.IsDraggingOrDragged)
        {
            TryPickCell();
        }
    }

    private void TryPickCell()
    {
        if (eventSystem == null)
            eventSystem = EventSystem.current;
        if (eventSystem == null)
            return;

        var worldGen = WorldGenerator.WorldGeneratorInstance;
        if (worldGen == null || worldGen.CurrentWorld == null || worldGen.CurrentWorld.DualMesh == null)
            return;

        if (targetCamera == null)
            targetCamera = Camera.main;
        if (targetCamera == null)
            return;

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
            return;
        }

        // 3D Interactive Globe picking via analytical ray-sphere intersection!
        if (worldGen.ProjectionMode == MapProjectionMode.Globe3D)
        {
            Ray ray = targetCamera.ScreenPointToRay(new Vector3(screenPos.x, screenPos.y, 0f));
            float r = VectorWorldMapRenderer.GlobeRadius;
            float b = Vector3.Dot(ray.origin, ray.direction);
            float c = Vector3.Dot(ray.origin, ray.origin) - r * r;
            float disc = b * b - c;
            if (disc < 0f) return;

            float t = -b - Mathf.Sqrt(disc);
            if (t <= 0f) return;

            Vector3 hit = ray.origin + ray.direction * t;
            DualMesh mesh = worldGen.CurrentWorld.DualMesh;
            int cellId = mesh.IsSpherical
                ? mesh.FindNearestCell3D(new Point3D(hit.x, hit.y, hit.z))
                : mesh.FindNearestCell(MapProjection.SphereToMap(hit.x, hit.y, hit.z, mesh.WorldWidth, mesh.WorldHeight));
            if (cellId >= 0)
                worldGen.SelectCell(cellId);
            return;
        }

        // 2D Map picking (Equirectangular, Equal Earth, Goode Homolosine)
        if (mapImg == null || _raycastResults.Count == 0)
            return;

        if (!MapUtils.ScreenToUV(mapImg, screenPos, targetCamera, out Vector2 uv))
            return;

        int picked = worldGen.GetDualMeshCellFromUV(uv);
        if (picked >= 0)
            worldGen.SelectCell(picked);
    }
}
