using System;

namespace ProceduralWorldGen.DualMesh
{
    /// <summary>
    /// Canonical flat-buffer output of any 2D Delaunay triangulation backend.
    ///
    /// Winding convention (standard 2D math, +X right, +Y up):
    /// - Every triangle (Triangles[3*t], Triangles[3*t+1], Triangles[3*t+2]) is Counter-Clockwise (CCW).
    /// - Half-edge e belongs to triangle (e / 3), originates at Triangles[e], and ends at Triangles[next(e)].
    /// - HalfEdges[e] is the opposite/twin half-edge index, or -1 if e lies on the convex hull boundary.
    /// </summary>
    public readonly struct DelaunayTopology
    {
        public readonly int[] Triangles;
        public readonly int[] HalfEdges;
        public readonly int[] Hull;

        public int NumTriangles => Triangles != null ? Triangles.Length / 3 : 0;
        public int NumHalfEdges => Triangles != null ? Triangles.Length : 0;
        public bool IsValid => Triangles != null && HalfEdges != null && Triangles.Length == HalfEdges.Length && (Triangles.Length % 3) == 0;

        public DelaunayTopology(int[] triangles, int[] halfEdges, int[] hull = null)
        {
            Triangles = triangles ?? Array.Empty<int>();
            HalfEdges = halfEdges ?? Array.Empty<int>();
            Hull = hull ?? Array.Empty<int>();
        }

        public static DelaunayTopology Empty => new DelaunayTopology(Array.Empty<int>(), Array.Empty<int>(), Array.Empty<int>());
    }

    /// <summary>
    /// Narrow backend contract for 2D Delaunay triangulation.
    /// Implement this interface to plug in or benchmark any solver (Delaunator, Burst Delaunator, Triangle.NET, etc.)
    /// without coupling dual-mesh construction or world simulation to library-specific types.
    /// </summary>
    public interface IDelaunayTriangulator
    {
        string Name { get; }
        DelaunayTopology Triangulate(Point2D[] sites);
    }
}
