using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Handles clicking on the world map RawImage to select a cell, highlight the cell and its
/// neighbors, and populate the Play-Mode Cell Debug Inspector.
/// Distinguishes clean clicks from click-and-hold panning drags via <see cref="PlayerController.IsDraggingOrDragged"/>.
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

        // Trigger selection on Left-Click RELEASE only when the user clicked without panning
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

        Vector2 screenPos = Mouse.current.position.ReadValue();
        var pointerData = new PointerEventData(eventSystem) { position = screenPos };
        _raycastResults.Clear();
        eventSystem.RaycastAll(pointerData, _raycastResults);

        RawImage mapImg = mapDisplay != null ? mapDisplay.MapDisplayImgTarget : null;
        if (mapImg == null || _raycastResults.Count == 0)
            return;

        // If a HUD control (settings panel, inspector button, slider, etc.) is on top of the map, do not pick a cell
        RaycastResult topHit = _raycastResults[0];
        if (topHit.gameObject != mapImg.gameObject)
            return;

        if (!MapUtils.ScreenToUV(mapImg, topHit.screenPosition, targetCamera, out Vector2 uv))
            return;

        var worldGen = WorldGenerator.WorldGeneratorInstance;
        if (worldGen != null && worldGen.CurrentWorld != null && worldGen.CurrentWorld.DualMesh != null)
        {
            int cellId = worldGen.GetDualMeshCellFromUV(uv);
            if (cellId >= 0)
            {
                worldGen.SelectCell(cellId);
            }
        }
    }
}
