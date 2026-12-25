using System;
using System.Collections.Generic;
using ProceduralWorldGen.DualMesh;
using ProceduralWorldGen.Simulation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class MapCellDebugHighlight : MonoBehaviour
{
	public MapDisplay mapDisplay;

	public Material material;

    [SerializeField] private GraphicRaycaster raycaster;
    [SerializeField] private EventSystem eventSystem;

	    // UV-space polygon
    public List<Vector2> polygon;

    [Header("Raycast")]
    [SerializeField] private Camera targetCamera;

    [Header("Texture Info")]
    [SerializeField] private Texture2D sourceTexture;

	bool bActive = false;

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
        Debug.Log("PolygonPicker received world generation finished event.");

        bActive = true;
    }

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        polygon = new List<Vector2>();

		if (material == null)
		{
			material = mapDisplay.MapUIMaterial;
			Vector4[] verts = new Vector4[32];
			material.SetVectorArray("_Polygon", verts); 
		}

		targetCamera = Camera.main;
    }

	void OnDestroy()
	{
		if (material != null)
		{
			material.SetInt("_VertexCount", 0);

		}
	}

    // Update is called once per frame
    void Update()
    {
		if (!bActive)
			return;

        if (Mouse.current.leftButton.wasPressedThisFrame)
        {
            TryPickPolygon();
        }      
    }

    private void TryPickPolygon()
    {
		polygon.Clear();

		PointerEventData pointerData = new PointerEventData(eventSystem);

        pointerData.position = Mouse.current.position.ReadValue();

        List<RaycastResult> results = new List<RaycastResult>();

        raycaster.Raycast(pointerData, results);

        foreach (RaycastResult result in results)
        {
            Debug.Log("UI Hit: " + result.gameObject.name);

            RawImage rawImage = result.gameObject.GetComponent<RawImage>();

            if (rawImage != null)
            {
                Debug.Log("Clicked RawImage!");

                // UV coordinate on mesh
                Vector2 uv;
                if (!MapUtils.ScreenToUV(rawImage, result.screenPosition, targetCamera, out uv))
                    continue;

                sourceTexture = mapDisplay.CurrentDisplayTex;

                var worldGen = WorldGenerator.WorldGeneratorInstance;
                if (worldGen != null && worldGen.CurrentWorld != null && worldGen.CurrentWorld.DualMesh != null)
                {
                    int cellId = worldGen.GetDualMeshCellFromUV(uv);
                    if (cellId >= 0)
                    {
                        WorldMapData data = worldGen.CurrentWorld.worldData;
                        DualMesh mesh = data.Mesh;
                        Debug.Log(
                            $"Selected cell #{cellId} | Land={data.CellIsLand[cellId]} | " +
                            $"Continent={data.CellContinentId[cellId]} | Plate={data.CellPlateId[cellId]} | " +
                            $"Elev={data.CellElevation[cellId]:F2} | Temp={data.CellTemperature[cellId]:F2}");

                        Span<Point2D> poly = stackalloc Point2D[64];
                        int vertCount = mesh.GetCellPolygon(cellId, poly);
                        int limit = Math.Min(vertCount, 32);
                        for (int i = 0; i < limit; i++)
                        {
                            polygon.Add(new Vector2(
                                (float)(poly[i].X / mesh.WorldWidth),
                                (float)(poly[i].Y / mesh.WorldHeight)));
                        }

                        HighlightCell();
                    }
                    continue;
                }

                // Legacy fallback when using old PolygonalNodeGraph
                VCell cell = GetNearestPolygon(uv);

                if (cell != null)
                {
                    for (int i = 0; i < cell.Vertices.Length; i++)
                    {
                        polygon.Add(MapUtils.PixelToUV(cell.Vertices[i].Coords, sourceTexture));
                    }

                    HighlightCell();
                }
            }
        }
    }

	private void HighlightCell()
	{
		if (material == null)
			return;

        material.SetInt("_VertexCount", polygon.Count);

        Vector4[] verts = new Vector4[32];

        for (int i = 0; i < polygon.Count; i++)
        {
            verts[i] = new Vector4(
                polygon[i].x,
                polygon[i].y,
                0,
                0
            );
        }

        material.SetVectorArray("_Polygon", verts);  
	}

    private Vector2Int UVToPixel(Vector2 uv, Texture2D tex)
    {
        int x = Mathf.FloorToInt(uv.x * tex.width);
        int y = Mathf.FloorToInt(uv.y * tex.height);

        // Clamp in case UVs land exactly on edge
        x = Mathf.Clamp(x, 0, tex.width - 1);
        y = Mathf.Clamp(y, 0, tex.height - 1);

        return new Vector2Int(x, y);
    }

    // =========================================================
    // Stub for future implementation
    // =========================================================
    private VCell GetNearestPolygon(Vector2 uv)
    {
        if (WorldGenerator.WorldGeneratorInstance != null)
        {
            return WorldGenerator.WorldGeneratorInstance.GetCellFromUV(uv);
        }

        return null;
    }
}
