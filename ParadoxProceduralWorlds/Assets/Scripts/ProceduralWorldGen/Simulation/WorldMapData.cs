using System;
using ProceduralWorldGen.DualMesh;

namespace ProceduralWorldGen.Simulation
{
    public enum PlateBoundaryType : byte
    {
        None = 0,
        Convergent = 1,
        Divergent = 2,
        Transform = 3
    }

    public struct TectonicPlate
    {
        public int Id;
        public bool IsContinental;
        public int SeedCell;
        public int CellCount;
        public double DriftX;
        public double DriftY;
        public float Speed;
        public float BaseElevation;
    }

    /// <summary>
    /// Flat, cache-friendly geographical data layers attached to a <see cref="DualMesh"/>.
    /// Every layer is a parallel primitive array indexed by cellId (0..NumCells-1),
    /// edgeId (0..NumEdges-1), or triangleId (0..NumTriangles-1), making simulation passes,
    /// rendering, serialization, and downstream Paradox / RPG exporters simple and fast.
    /// </summary>
    public sealed class WorldMapData
    {
        public const int OceanContinentId = 0;

        public DualMesh.DualMesh Mesh { get; }
        public WorldGenerationConfig Config { get; }

        // Per-plate metadata
        public TectonicPlate[] Plates { get; internal set; }
        public int NumContinents { get; internal set; }

        // Per-cell layers (length = Mesh.NumCells)
        public int[] CellPlateId { get; }
        public int[] CellContinentId { get; }
        public bool[] CellIsLand { get; }
        public int[] CellCoastDistance { get; }
        public float[] CellElevation { get; }
        public float[] CellLatitude { get; }
        public float[] CellTemperature { get; }
        public float[] CellMoisture { get; }
        public byte[] CellBiomeId { get; }

        // Per-edge layers (length = Mesh.NumEdges)
        public PlateBoundaryType[] EdgePlateBoundary { get; }
        public float[] EdgeBoundaryStress { get; }
        public bool[] EdgeIsCoastline { get; }
        public float[] EdgeRiverFlux { get; }

        // Per-triangle / Voronoi-vertex layers (length = Mesh.NumTriangles)
        public float[] TriangleElevation { get; }

        public int NumCells => Mesh.NumCells;
        public int NumEdges => Mesh.NumEdges;
        public int NumTriangles => Mesh.NumTriangles;
        public int NumPlates => Plates != null ? Plates.Length : 0;

        public WorldMapData(DualMesh.DualMesh mesh, WorldGenerationConfig config)
        {
            Mesh = mesh ?? throw new ArgumentNullException(nameof(mesh));
            Config = config;

            int numCells = mesh.NumCells;
            int numEdges = mesh.NumEdges;
            int numTris = mesh.NumTriangles;

            CellPlateId = new int[numCells];
            CellContinentId = new int[numCells];
            CellIsLand = new bool[numCells];
            CellCoastDistance = new int[numCells];
            CellElevation = new float[numCells];
            CellLatitude = new float[numCells];
            CellTemperature = new float[numCells];
            CellMoisture = new float[numCells];
            CellBiomeId = new byte[numCells];

            EdgePlateBoundary = new PlateBoundaryType[numEdges];
            EdgeBoundaryStress = new float[numEdges];
            EdgeIsCoastline = new bool[numEdges];
            EdgeRiverFlux = new float[numEdges];

            TriangleElevation = new float[numTris];

            for (int i = 0; i < numCells; i++)
            {
                CellPlateId[i] = -1;
                CellContinentId[i] = OceanContinentId;
            }
        }

        public float ComputeActualLandFraction()
        {
            if (NumCells == 0) return 0f;
            int land = 0;
            for (int i = 0; i < NumCells; i++)
            {
                if (CellIsLand[i]) land++;
            }
            return (float)land / NumCells;
        }
    }
}
