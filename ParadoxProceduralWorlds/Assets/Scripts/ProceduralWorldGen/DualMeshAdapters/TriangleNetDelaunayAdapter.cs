using System;
using System.Collections.Generic;
using ProceduralWorldGen.DualMesh;
using TriangleNet.Geometry;
using TriangleNet.Meshing;
using TMesh = TriangleNet.Mesh;
using TVertex = TriangleNet.Geometry.Vertex;

namespace ProceduralWorldGen.DualMeshAdapters
{
    /// <summary>
    /// Thin adapter plugging the existing Triangle.NET port into <see cref="IDelaunayTriangulator"/>.
    /// Kept outside <c>ProceduralWorldGen.DualMesh.asmdef</c> so core dual-mesh and simulation
    /// code has zero compile-time dependency on Triangle.NET.
    /// Useful for A/B benchmarking and regression verification against Delaunator / Burst backends.
    /// </summary>
    public sealed class TriangleNetDelaunayAdapter : IDelaunayTriangulator
    {
        public string Name => "Triangle.NET (Dwyer Adapter)";

        public DelaunayTopology Triangulate(Point2D[] sites)
        {
            if (sites == null)
                throw new ArgumentNullException(nameof(sites));

            int n = sites.Length;
            if (n < 3)
                return DelaunayTopology.Empty;

            var inputVerts = new TVertex[n];
            for (int i = 0; i < n; i++)
            {
                inputVerts[i] = new TVertex(sites[i].X, sites[i].Y);
            }

            var mesher = new GenericMesher();
            var mesh = (TMesh)mesher.Triangulate(inputVerts);
            mesh.Renumber();

            // Map Triangle.NET vertex IDs back to original input site indices in O(N)
            int maxVertexId = 0;
            for (int i = 0; i < n; i++)
            {
                if (inputVerts[i].ID > maxVertexId)
                    maxVertexId = inputVerts[i].ID;
            }

            var idToSiteIndex = new int[maxVertexId + 1];
            for (int i = 0; i < idToSiteIndex.Length; i++)
                idToSiteIndex[i] = -1;

            for (int i = 0; i < n; i++)
            {
                int id = inputVerts[i].ID;
                if (id >= 0 && id < idToSiteIndex.Length)
                    idToSiteIndex[id] = i;
            }

            int triCount = mesh.Triangles.Count;
            var triangles = new int[triCount * 3];
            var halfEdges = new int[triCount * 3];
            var edgeLookup = new Dictionary<long, int>(triCount * 3);

            int idx = 0;
            foreach (var tri in mesh.Triangles)
            {
                int c0 = idToSiteIndex[tri.GetVertexID(0)];
                int c1 = idToSiteIndex[tri.GetVertexID(1)];
                int c2 = idToSiteIndex[tri.GetVertexID(2)];

                // Ensure canonical CCW winding
                if (DelaunatorTriangulator.Orient2D(
                    sites[c0].X, sites[c0].Y,
                    sites[c1].X, sites[c1].Y,
                    sites[c2].X, sites[c2].Y) < 0.0)
                {
                    int tmp = c1;
                    c1 = c2;
                    c2 = tmp;
                }

                triangles[idx] = c0;
                triangles[idx + 1] = c1;
                triangles[idx + 2] = c2;

                edgeLookup[PackEdge(c0, c1)] = idx;
                edgeLookup[PackEdge(c1, c2)] = idx + 1;
                edgeLookup[PackEdge(c2, c0)] = idx + 2;

                idx += 3;
            }

            for (int e = 0; e < triangles.Length; e++)
            {
                int u = triangles[e];
                int v = triangles[DualMesh.DualMesh.NextHalfEdge(e)];
                halfEdges[e] = edgeLookup.TryGetValue(PackEdge(v, u), out int twin) ? twin : -1;
            }

            return new DelaunayTopology(triangles, halfEdges);
        }

        private static long PackEdge(int u, int v) => ((long)u << 32) | (uint)v;
    }
}
