using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ProceduralWorldGen.DualMesh
{
    /// <summary>
    /// Flat, index-based Barycentric Dual Mesh (Delaunay triangulation + dual Voronoi diagram).
    ///
    /// Design principles:
    /// - Zero object-per-node heap graphs: all topology is stored in flat primitive arrays.
    /// - Domain payloads (elevation, plates, continents, moisture, biomes, rivers, provinces)
    ///   can be stored externally as parallel arrays indexed directly by cellId (0..NumCells-1),
    ///   triangleId (0..NumTriangles-1), or edgeId (0..NumEdges-1).
    /// - Supports both planar maps and seamless cylindrical X wrap-around maps.
    /// - Zero-allocation Span-based traversal helpers for hot simulation loops.
    /// </summary>
    public sealed class DualMesh
    {
        /// <summary>World bounds width (used for cylindrical X wrapping and spatial lookup).</summary>
        public double WorldWidth { get; }

        /// <summary>World bounds height.</summary>
        public double WorldHeight { get; }

        /// <summary>True when the East/West edges are topologically welded into a cylinder (or closed sphere).</summary>
        public bool IsCylindrical { get; }

        /// <summary>True when the dual mesh has closed spherical topology (V - E + F = 2) with exact 3D unit-sphere coordinates.</summary>
        public bool IsSpherical { get; }

        /// <summary>Site (Delaunay vertex / Voronoi cell generator) positions in canonical 2D map space, length = NumCells.</summary>
        public Point2D[] CellSites { get; }

        /// <summary>Exact unit-sphere 3D cell sites when <see cref="IsSpherical"/> is true; null otherwise.</summary>
        public Point3D[] CellSites3D { get; }

        /// <summary>True if a cell touches an open boundary (planar hull or North/South cylinder rim). Always false when spherical.</summary>
        public bool[] CellIsBoundary { get; }

        /// <summary>
        /// One outgoing half-edge per cell. For boundary cells, points to the CW-most outgoing
        /// boundary half-edge (HalfEdges[e] == -1) so CCW circulation visits every incident triangle
        /// and neighbor in contiguous order.
        /// </summary>
        public int[] CellFirstHalfEdge { get; }

        /// <summary>Barycentric dual vertices (centroid of each Delaunay triangle) in 2D map space, length = NumTriangles.</summary>
        public Point2D[] TriangleCentroids { get; }

        /// <summary>Exact unit-sphere 3D triangle centroids when <see cref="IsSpherical"/> is true; null otherwise.</summary>
        public Point3D[] TriangleCentroids3D { get; }

        /// <summary>True if a triangle has at least one open boundary half-edge.</summary>
        public bool[] TriangleIsBoundary { get; }

        /// <summary>CCW triangle vertex indices (length = 3 * NumTriangles).</summary>
        public int[] Triangles { get; }

        /// <summary>Opposite (twin) half-edge index, or -1 for open boundary half-edges (length = 3 * NumTriangles).</summary>
        public int[] HalfEdges { get; }

        /// <summary>
        /// Horizontal seam wrap delta for each half-edge e (from OriginCell(e) to DestCell(e)):
        ///  0 = no wrap, +1 = crosses right seam (+WorldWidth), -1 = crosses left seam (-WorldWidth).
        /// Always 0 for planar meshes.
        /// </summary>
        public sbyte[] HalfEdgeWrapX { get; }

        /// <summary>Maps each half-edge index (0..NumHalfEdges-1) to its undirected edge ID (0..NumEdges-1).</summary>
        public int[] HalfEdgeToEdge { get; }

        /// <summary>Canonical representative half-edge for each undirected edge (0..NumEdges-1).</summary>
        public int[] EdgeHalfEdge { get; }

        public int NumCells => CellSites.Length;
        public int NumTriangles => Triangles.Length / 3;
        public int NumHalfEdges => Triangles.Length;
        public int NumEdges => EdgeHalfEdge.Length;

        // Lightweight uniform grid accelerator for O(1) spatial seed lookup
        private int _gridCols;
        private int _gridRows;
        private int[] _gridSeedCells;

        /// <summary>
        /// Reconstructs a <see cref="DualMesh"/> directly from serialized canonical topology arrays
        /// without re-running triangulation (used by binary .pworld save/load).
        /// </summary>
        public static DualMesh FromSerializedTopology(
            double worldWidth,
            double worldHeight,
            bool isCylindrical,
            Point2D[] cellSites,
            int[] triangles,
            int[] halfEdges,
            sbyte[] halfEdgeWrapX,
            Point2D[] triangleCentroids,
            Point3D[] cellSites3D = null,
            Point3D[] triangleCentroids3D = null)
        {
            return new DualMesh(
                worldWidth,
                worldHeight,
                isCylindrical,
                cellSites,
                triangles,
                halfEdges,
                halfEdgeWrapX,
                triangleCentroids,
                cellSites3D,
                triangleCentroids3D);
        }

        internal DualMesh(
            double worldWidth,
            double worldHeight,
            bool isCylindrical,
            Point2D[] cellSites,
            int[] triangles,
            int[] halfEdges,
            sbyte[] halfEdgeWrapX,
            Point2D[] triangleCentroids,
            Point3D[] cellSites3D = null,
            Point3D[] triangleCentroids3D = null)
        {
            WorldWidth = worldWidth;
            WorldHeight = worldHeight;
            IsCylindrical = isCylindrical;
            IsSpherical = cellSites3D != null && triangleCentroids3D != null;
            CellSites = cellSites;
            CellSites3D = cellSites3D;
            Triangles = triangles;
            HalfEdges = halfEdges;
            HalfEdgeWrapX = halfEdgeWrapX;
            TriangleCentroids = triangleCentroids;
            TriangleCentroids3D = triangleCentroids3D;

            int numCells = cellSites.Length;
            int numHalfEdges = triangles.Length;
            int numTriangles = numHalfEdges / 3;

            CellFirstHalfEdge = new int[numCells];
            CellIsBoundary = new bool[numCells];
            TriangleIsBoundary = new bool[numTriangles];
            HalfEdgeToEdge = new int[numHalfEdges];

            for (int i = 0; i < numCells; i++)
                CellFirstHalfEdge[i] = -1;

            int edgeCount = 0;
            for (int e = 0; e < numHalfEdges; e++)
            {
                int cell = triangles[e];
                int twin = halfEdges[e];

                // For boundary cells, prefer the outgoing half-edge whose twin is -1 (CW-most edge)
                if (CellFirstHalfEdge[cell] == -1 || twin == -1)
                {
                    CellFirstHalfEdge[cell] = e;
                }

                if (twin == -1)
                {
                    CellIsBoundary[cell] = true;
                    CellIsBoundary[triangles[NextHalfEdge(e)]] = true;
                    TriangleIsBoundary[e / 3] = true;
                }

                if (twin == -1 || e < twin)
                {
                    HalfEdgeToEdge[e] = edgeCount;
                    if (twin != -1)
                    {
                        HalfEdgeToEdge[twin] = edgeCount;
                    }
                    edgeCount++;
                }
            }

            EdgeHalfEdge = new int[edgeCount];
            for (int e = 0; e < numHalfEdges; e++)
            {
                int twin = halfEdges[e];
                if (twin == -1 || e < twin)
                {
                    EdgeHalfEdge[HalfEdgeToEdge[e]] = e;
                }
            }

            BuildSpatialSeedGrid();
        }

        #region Half-Edge Primitives

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int NextHalfEdge(int e) => (e % 3 == 2) ? e - 2 : e + 1;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int PrevHalfEdge(int e) => (e % 3 == 0) ? e + 2 : e - 1;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int TriangleOfEdge(int e) => e / 3;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int OriginCell(int e) => Triangles[e];

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int DestCell(int e) => Triangles[NextHalfEdge(e)];

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int TwinHalfEdge(int e) => HalfEdges[e];

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int EdgeOfHalfEdge(int e) => HalfEdgeToEdge[e];

        #endregion

        #region Triangle & Edge Queries

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void GetTriangleCells(int triId, out int c0, out int c1, out int c2)
        {
            int b = triId * 3;
            c0 = Triangles[b];
            c1 = Triangles[b + 1];
            c2 = Triangles[b + 2];
        }

        /// <summary>
        /// Writes up to 3 neighboring triangle IDs (dual Voronoi edges from this Voronoi vertex)
        /// into <paramref name="buffer"/> and returns the count written.
        /// </summary>
        public int GetTriangleNeighbors(int triId, Span<int> buffer)
        {
            int b = triId * 3;
            int count = 0;
            for (int i = 0; i < 3; i++)
            {
                int twin = HalfEdges[b + i];
                if (twin != -1)
                {
                    buffer[count++] = twin / 3;
                }
            }
            return count;
        }

        /// <summary>Gets the two cells (Delaunay vertices) connected by an undirected edge.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void GetEdgeCells(int edgeId, out int cellA, out int cellB)
        {
            int e = EdgeHalfEdge[edgeId];
            cellA = Triangles[e];
            cellB = Triangles[NextHalfEdge(e)];
        }

        /// <summary>
        /// Gets the two Delaunay triangles (Voronoi vertices) connected by the dual of an undirected edge.
        /// <paramref name="triB"/> is -1 if this edge lies on an open map boundary.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void GetEdgeTriangles(int edgeId, out int triA, out int triB)
        {
            int e = EdgeHalfEdge[edgeId];
            int twin = HalfEdges[e];
            triA = e / 3;
            triB = twin == -1 ? -1 : twin / 3;
        }

        #endregion

        #region Zero-Allocation Cell Traversal (CCW Order)

        /// <summary>
        /// Writes all outgoing half-edges around <paramref name="cellId"/> in CCW order.
        /// Returns the number of half-edges written.
        /// </summary>
        public int GetCellOutgoingHalfEdges(int cellId, Span<int> buffer)
        {
            int start = CellFirstHalfEdge[cellId];
            if (start == -1) return 0;

            int count = 0;
            int e = start;
            int guard = 0;
            do
            {
                if (count < buffer.Length)
                    buffer[count] = e;
                count++;

                int prev = PrevHalfEdge(e);
                e = HalfEdges[prev];
                if (e == -1) break;
                if (++guard > 256) break;
            } while (e != start);

            return count;
        }

        /// <summary>
        /// Writes all neighboring cell IDs of <paramref name="cellId"/> in CCW order.
        /// For cylindrical worlds, seam neighbors are seamlessly included.
        /// </summary>
        public int GetCellNeighbors(int cellId, Span<int> buffer)
        {
            int start = CellFirstHalfEdge[cellId];
            if (start == -1) return 0;

            int count = 0;
            int e = start;
            int lastE = start;
            int guard = 0;
            bool closed = false;

            while (true)
            {
                int dest = Triangles[NextHalfEdge(e)];
                if (count < buffer.Length)
                    buffer[count] = dest;
                count++;
                lastE = e;

                int prev = PrevHalfEdge(e);
                int nextOut = HalfEdges[prev];
                if (nextOut == -1) break;
                if (nextOut == start)
                {
                    closed = true;
                    break;
                }
                e = nextOut;
                if (++guard > 256) break;
            }

            // On an open boundary fan, the final CCW incoming edge has no twin, so its origin is one extra neighbor
            if (!closed)
            {
                int lastNeighbor = Triangles[PrevHalfEdge(lastE)];
                if (count < buffer.Length)
                    buffer[count] = lastNeighbor;
                count++;
            }

            return count;
        }

        /// <summary>Appends neighboring cell IDs of <paramref name="cellId"/> into <paramref name="results"/> (clears list first).</summary>
        public void GetCellNeighbors(int cellId, List<int> results)
        {
            results.Clear();
            Span<int> stack = stackalloc int[64];
            int count = GetCellNeighbors(cellId, stack);
            if (count <= stack.Length)
            {
                for (int i = 0; i < count; i++) results.Add(stack[i]);
            }
            else
            {
                int[] heap = new int[count];
                GetCellNeighbors(cellId, heap);
                results.AddRange(heap);
            }
        }

        /// <summary>
        /// Writes all incident Delaunay triangle IDs (i.e. Voronoi cell vertices) around <paramref name="cellId"/>
        /// in CCW order.
        /// </summary>
        public int GetCellTriangles(int cellId, Span<int> buffer)
        {
            int start = CellFirstHalfEdge[cellId];
            if (start == -1) return 0;

            int count = 0;
            int e = start;
            int guard = 0;
            do
            {
                if (count < buffer.Length)
                    buffer[count] = e / 3;
                count++;

                int prev = PrevHalfEdge(e);
                e = HalfEdges[prev];
                if (e == -1) break;
                if (++guard > 256) break;
            } while (e != start);

            return count;
        }

        /// <summary>
        /// Writes all undirected edge IDs incident to <paramref name="cellId"/> in CCW order.
        /// </summary>
        public int GetCellEdges(int cellId, Span<int> buffer)
        {
            int start = CellFirstHalfEdge[cellId];
            if (start == -1) return 0;

            int count = 0;
            int e = start;
            int lastE = start;
            int guard = 0;
            bool closed = false;

            while (true)
            {
                if (count < buffer.Length)
                    buffer[count] = HalfEdgeToEdge[e];
                count++;
                lastE = e;

                int prev = PrevHalfEdge(e);
                int nextOut = HalfEdges[prev];
                if (nextOut == -1) break;
                if (nextOut == start)
                {
                    closed = true;
                    break;
                }
                e = nextOut;
                if (++guard > 256) break;
            }

            if (!closed)
            {
                int finalEdge = HalfEdgeToEdge[PrevHalfEdge(lastE)];
                if (count < buffer.Length)
                    buffer[count] = finalEdge;
                count++;
            }

            return count;
        }

        /// <summary>
        /// Writes the ordered CCW Voronoi polygon vertices (triangle centroids) of <paramref name="cellId"/>.
        /// On cylindrical worlds, vertices are unwrapped relative to <c>CellSites[cellId]</c> so seam
        /// cells form clean, compact local polygons that never stretch across the map.
        /// </summary>
        public int GetCellPolygon(int cellId, Span<Point2D> outVertices)
        {
            int start = CellFirstHalfEdge[cellId];
            if (start == -1) return 0;

            Point2D site = CellSites[cellId];
            double halfW = WorldWidth * 0.5;

            int count = 0;
            int e = start;
            int guard = 0;
            do
            {
                if (count < outVertices.Length)
                {
                    Point2D v = TriangleCentroids[e / 3];
                    if (IsCylindrical)
                    {
                        double dx = v.X - site.X;
                        if (dx > halfW) v = new Point2D(v.X - WorldWidth, v.Y);
                        else if (dx < -halfW) v = new Point2D(v.X + WorldWidth, v.Y);
                    }
                    outVertices[count] = v;
                }
                count++;

                int prev = PrevHalfEdge(e);
                e = HalfEdges[prev];
                if (e == -1) break;
                if (++guard > 256) break;
            } while (e != start);

            return count;
        }

        /// <summary>
        /// Writes the ordered CCW unit-sphere 3D Voronoi polygon vertices of <paramref name="cellId"/>.
        /// Only valid when <see cref="IsSpherical"/> is true.
        /// </summary>
        public int GetCellPolygon3D(int cellId, Span<Point3D> outVertices)
        {
            if (!IsSpherical) return 0;
            int start = CellFirstHalfEdge[cellId];
            if (start == -1) return 0;

            int count = 0;
            int e = start;
            int guard = 0;
            do
            {
                if (count < outVertices.Length)
                    outVertices[count] = TriangleCentroids3D[e / 3];
                count++;

                int prev = PrevHalfEdge(e);
                e = HalfEdges[prev];
                if (e == -1) break;
                if (++guard > 256) break;
            } while (e != start);

            return count;
        }

        /// <summary>
        /// Computes the signed area of a closed cell's Voronoi polygon (positive for CCW).
        /// Returns 0 for cells with fewer than 3 dual vertices.
        /// </summary>
        public double ComputeCellPolygonArea(int cellId)
        {
            Span<Point2D> poly = stackalloc Point2D[64];
            int count = GetCellPolygon(cellId, poly);
            if (count < 3 || count > poly.Length) return 0.0;

            double area2 = 0.0;
            for (int i = 0; i < count; i++)
            {
                Point2D a = poly[i];
                Point2D b = poly[(i + 1) % count];
                area2 += (a.X * b.Y - b.X * a.Y);
            }
            return 0.5 * area2;
        }

        #endregion

        #region Fast Spatial Picking (No KD-Tree Required)

        /// <summary>
        /// Computes squared distance between two points, respecting cylindrical X wrap-around if enabled.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public double DistanceSquared(Point2D a, Point2D b)
        {
            double dx = Math.Abs(a.X - b.X);
            if (IsCylindrical && dx > WorldWidth * 0.5)
                dx = WorldWidth - dx;
            double dy = a.Y - b.Y;
            return dx * dx + dy * dy;
        }

        /// <summary>
        /// Finds the cell whose site is nearest to <paramref name="query"/> using an O(1) uniform-grid seed
        /// followed by a greedy walk on the Delaunay graph (which is exact for Delaunay triangulations).
        /// For spherical meshes, performs an exact 3D great-circle dot-product walk across both poles and seams.
        /// </summary>
        public int FindNearestCell(Point2D query, int startCell = -1)
        {
            if (NumCells == 0) return -1;

            if (IsCylindrical && WorldWidth > 0.0)
            {
                double wx = query.X % WorldWidth;
                if (wx < 0.0) wx += WorldWidth;
                query = new Point2D(wx, query.Y);
            }

            if (IsSpherical)
            {
                MapProjection.MapToSphere(query.X, query.Y, WorldWidth, WorldHeight, 1.0, out double sx, out double sy, out double sz);
                int seed = (startCell >= 0 && startCell < NumCells) ? startCell : LookupGridSeed(query);
                return FindNearestCell3D(new Point3D(sx, sy, sz), seed);
            }

            int current = startCell;
            if (current < 0 || current >= NumCells)
            {
                current = LookupGridSeed(query);
            }

            double bestDistSq = DistanceSquared(CellSites[current], query);
            Span<int> neighbors = stackalloc int[64];

            for (int step = 0; step < NumCells; step++)
            {
                int nCount = GetCellNeighbors(current, neighbors);
                int limit = Math.Min(nCount, neighbors.Length);
                int nextBest = -1;

                for (int i = 0; i < limit; i++)
                {
                    int nb = neighbors[i];
                    double dSq = DistanceSquared(CellSites[nb], query);
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        nextBest = nb;
                    }
                }

                if (nextBest == -1)
                    break;

                current = nextBest;
            }

            return current;
        }

        /// <summary>
        /// Exact 3D spherical nearest-cell lookup by maximizing dot product with unit vector <paramref name="unitDir"/>.
        /// </summary>
        public int FindNearestCell3D(Point3D unitDir, int startCell = -1)
        {
            if (NumCells == 0) return -1;
            Point3D q = unitDir.Normalized();

            if (!IsSpherical)
            {
                Point2D mapPt = MapProjection.SphereToMap(q.X, q.Y, q.Z, WorldWidth, WorldHeight);
                return FindNearestCell(mapPt, startCell);
            }

            int current = startCell;
            if (current < 0 || current >= NumCells)
            {
                Point2D mapPt = MapProjection.SphereToMap(q.X, q.Y, q.Z, WorldWidth, WorldHeight);
                current = LookupGridSeed(mapPt);
            }

            double bestDot = Point3D.Dot(CellSites3D[current], q);
            Span<int> neighbors = stackalloc int[64];

            for (int step = 0; step < NumCells; step++)
            {
                int nCount = GetCellNeighbors(current, neighbors);
                int limit = Math.Min(nCount, neighbors.Length);
                int nextBest = -1;

                for (int i = 0; i < limit; i++)
                {
                    int nb = neighbors[i];
                    double d = Point3D.Dot(CellSites3D[nb], q);
                    if (d > bestDot)
                    {
                        bestDot = d;
                        nextBest = nb;
                    }
                }

                if (nextBest == -1)
                    break;

                current = nextBest;
            }

            return current;
        }

        private void BuildSpatialSeedGrid()
        {
            if (NumCells == 0 || WorldWidth <= 0.0 || WorldHeight <= 0.0)
            {
                _gridCols = 0;
                _gridRows = 0;
                _gridSeedCells = Array.Empty<int>();
                return;
            }

            double aspect = WorldWidth / WorldHeight;
            int targetBins = Math.Max(4, Math.Min(NumCells, 4096));
            _gridCols = Math.Max(1, (int)Math.Round(Math.Sqrt(targetBins * aspect)));
            _gridRows = Math.Max(1, (int)Math.Round(targetBins / (double)_gridCols));
            _gridSeedCells = new int[_gridCols * _gridRows];

            for (int i = 0; i < _gridSeedCells.Length; i++)
                _gridSeedCells[i] = -1;

            for (int c = 0; c < NumCells; c++)
            {
                int gx = Clamp((int)(CellSites[c].X / WorldWidth * _gridCols), 0, _gridCols - 1);
                int gy = Clamp((int)(CellSites[c].Y / WorldHeight * _gridRows), 0, _gridRows - 1);
                int idx = gy * _gridCols + gx;
                if (_gridSeedCells[idx] == -1)
                    _gridSeedCells[idx] = c;
            }

            // Fill empty bins from nearest filled neighbor bin so LookupGridSeed always returns a valid nearby seed
            int fallback = 0;
            for (int i = 0; i < _gridSeedCells.Length; i++)
            {
                if (_gridSeedCells[i] != -1) fallback = _gridSeedCells[i];
                else _gridSeedCells[i] = fallback;
            }
            for (int i = _gridSeedCells.Length - 1; i >= 0; i--)
            {
                if (_gridSeedCells[i] == -1) _gridSeedCells[i] = fallback;
                else fallback = _gridSeedCells[i];
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int LookupGridSeed(Point2D p)
        {
            if (_gridSeedCells == null || _gridSeedCells.Length == 0)
                return 0;

            int gx = Clamp((int)(p.X / WorldWidth * _gridCols), 0, _gridCols - 1);
            int gy = Clamp((int)(p.Y / WorldHeight * _gridRows), 0, _gridRows - 1);
            return _gridSeedCells[gy * _gridCols + gx];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        #endregion
    }
}
