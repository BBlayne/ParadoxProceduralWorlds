#if UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProceduralWorldGen.DualMesh
{
    /// <summary>
    /// Fast, O(N) Unity <see cref="Mesh"/> builders for <see cref="DualMesh"/>.
    /// Converts canonical 2D CCW geometry into Unity's left-handed XY plane (front-facing toward -Z)
    /// and automatically enables 32-bit indices when meshes exceed 65,535 vertices.
    /// </summary>
    public static class DualMeshUnityMeshBuilder
    {
        /// <summary>
        /// Builds a filled Voronoi cell mesh where each cell's vertices share a lookup UV
        /// <c>(u = (cellId + 0.5f) / numCells, v = 0.5f)</c> suitable for 1D palette/data textures.
        /// For cylindrical meshes, cells crossing the East/West seam can optionally be emitted on
        /// both sides so the rendered map wraps cleanly across [0, WorldWidth].
        /// </summary>
        public static Mesh BuildVoronoiFilledMesh(DualMesh mesh, bool duplicateSeamCells = true, float z = 0f)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));

            int numCells = mesh.NumCells;
            var vertices = new List<Vector3>(numCells * 6);
            var uvs = new List<Vector2>(numCells * 6);
            var indices = new List<int>(numCells * 12);

            Span<Point2D> poly = stackalloc Point2D[64];

            for (int c = 0; c < numCells; c++)
            {
                int count = mesh.GetCellPolygon(c, poly);
                if (count < 3 || count > poly.Length)
                    continue;

                Vector2 uv = new Vector2((c + 0.5f) / numCells, 0.5f);
                AppendPolygonFan(poly, count, 0.0, z, uv, vertices, uvs, indices);

                if (mesh.IsCylindrical && duplicateSeamCells)
                {
                    double minX = double.PositiveInfinity;
                    double maxX = double.NegativeInfinity;
                    for (int i = 0; i < count; i++)
                    {
                        if (poly[i].X < minX) minX = poly[i].X;
                        if (poly[i].X > maxX) maxX = poly[i].X;
                    }

                    if (minX < 0.0)
                    {
                        AppendPolygonFan(poly, count, mesh.WorldWidth, z, uv, vertices, uvs, indices);
                    }
                    else if (maxX > mesh.WorldWidth)
                    {
                        AppendPolygonFan(poly, count, -mesh.WorldWidth, z, uv, vertices, uvs, indices);
                    }
                }
            }

            var unityMesh = new Mesh { name = "DualMesh_VoronoiFilled" };
            if (vertices.Count > 65535)
                unityMesh.indexFormat = IndexFormat.UInt32;

            unityMesh.SetVertices(vertices);
            unityMesh.SetUVs(0, uvs);
            unityMesh.SetTriangles(indices, 0);
            unityMesh.RecalculateNormals();
            unityMesh.RecalculateBounds();
            return unityMesh;
        }

        /// <summary>
        /// Builds a deduplicated Voronoi wireframe line mesh (each interior Voronoi edge emitted once).
        /// Skips seam-wrapping lines that would otherwise stretch across the entire map width.
        /// </summary>
        public static Mesh BuildVoronoiWireframeMesh(DualMesh mesh, float z = 0f)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));

            int numEdges = mesh.NumEdges;
            var vertices = new List<Vector3>(numEdges * 2);
            var indices = new List<int>(numEdges * 2);
            double halfW = mesh.WorldWidth * 0.5;

            for (int edgeId = 0; edgeId < numEdges; edgeId++)
            {
                mesh.GetEdgeTriangles(edgeId, out int tA, out int tB);
                if (tB == -1) continue;

                Point2D a = mesh.TriangleCentroids[tA];
                Point2D b = mesh.TriangleCentroids[tB];

                if (mesh.IsCylindrical && Math.Abs(a.X - b.X) > halfW)
                {
                    // Emit clipped seam copies on both sides rather than stretching across the map
                    Point2D bLocal = a.X < b.X ? new Point2D(b.X - mesh.WorldWidth, b.Y) : new Point2D(b.X + mesh.WorldWidth, b.Y);
                    Point2D aLocal = b.X < a.X ? new Point2D(a.X - mesh.WorldWidth, a.Y) : new Point2D(a.X + mesh.WorldWidth, a.Y);

                    int idx0 = vertices.Count;
                    vertices.Add(a.ToVector3(z));
                    vertices.Add(bLocal.ToVector3(z));
                    indices.Add(idx0);
                    indices.Add(idx0 + 1);

                    int idx1 = vertices.Count;
                    vertices.Add(aLocal.ToVector3(z));
                    vertices.Add(b.ToVector3(z));
                    indices.Add(idx1);
                    indices.Add(idx1 + 1);
                }
                else
                {
                    int idx = vertices.Count;
                    vertices.Add(a.ToVector3(z));
                    vertices.Add(b.ToVector3(z));
                    indices.Add(idx);
                    indices.Add(idx + 1);
                }
            }

            var unityMesh = new Mesh { name = "DualMesh_VoronoiWire" };
            if (vertices.Count > 65535)
                unityMesh.indexFormat = IndexFormat.UInt32;

            unityMesh.SetVertices(vertices);
            unityMesh.SetIndices(indices, MeshTopology.Lines, 0);
            unityMesh.RecalculateBounds();
            return unityMesh;
        }

        /// <summary>
        /// Builds a Unity triangle mesh for the Delaunay triangulation in O(N) time (no IndexOf lookups).
        /// Skips seam-wrapping triangles on cylindrical meshes so edges do not stretch across the map.
        /// </summary>
        public static Mesh BuildDelaunayMesh(DualMesh mesh, float z = 0f)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));

            int numCells = mesh.NumCells;
            int numTris = mesh.NumTriangles;
            var vertices = new Vector3[numCells];
            for (int i = 0; i < numCells; i++)
            {
                vertices[i] = mesh.CellSites[i].ToVector3(z);
            }

            var indices = new List<int>(numTris * 3);
            for (int t = 0; t < numTris; t++)
            {
                int b = t * 3;
                if (mesh.IsCylindrical &&
                    (mesh.HalfEdgeWrapX[b] != 0 || mesh.HalfEdgeWrapX[b + 1] != 0 || mesh.HalfEdgeWrapX[b + 2] != 0))
                {
                    continue;
                }

                // Reverse CCW -> CW so triangle faces -Z (towards default 2D Unity camera)
                indices.Add(mesh.Triangles[b]);
                indices.Add(mesh.Triangles[b + 2]);
                indices.Add(mesh.Triangles[b + 1]);
            }

            var unityMesh = new Mesh { name = "DualMesh_Delaunay" };
            if (vertices.Length > 65535)
                unityMesh.indexFormat = IndexFormat.UInt32;

            unityMesh.SetVertices(vertices);
            unityMesh.SetTriangles(indices, 0);
            unityMesh.RecalculateNormals();
            unityMesh.RecalculateBounds();
            return unityMesh;
        }

        private static void AppendPolygonFan(
            Span<Point2D> poly,
            int count,
            double shiftX,
            float z,
            Vector2 uv,
            List<Vector3> vertices,
            List<Vector2> uvs,
            List<int> indices)
        {
            int baseVert = vertices.Count;
            for (int i = 0; i < count; i++)
            {
                vertices.Add(new Vector3((float)(poly[i].X + shiftX), (float)poly[i].Y, z));
                uvs.Add(uv);
            }

            // Poly is CCW in XY; reverse fan indices (0, j+1, j) to CW for Unity front faces toward -Z
            for (int j = 1; j < count - 1; j++)
            {
                indices.Add(baseVert);
                indices.Add(baseVert + j + 1);
                indices.Add(baseVert + j);
            }
        }
    }
}
#endif
