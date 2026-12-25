using ProceduralWorldGen.DualMesh;
using ProceduralWorldGen.Simulation;
using UnityEngine;

public class World
{
    public WorldMapData worldData;
    public DualMesh DualMesh => worldData?.Mesh;

    // Legacy v2 object-graph reference kept temporarily for backward compatibility
    public PolygonalNodeGraph nodeGraph;
}
