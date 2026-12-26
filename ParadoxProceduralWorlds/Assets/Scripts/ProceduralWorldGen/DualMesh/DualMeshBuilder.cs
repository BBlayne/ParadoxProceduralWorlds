using System;
using System.Collections.Generic;

namespace ProceduralWorldGen.DualMesh
{
    public enum DualVertexMode
    {
        /// <summary>Voronoi vertices placed at Delaunay triangle centroids (barycentric dual mesh; always inside triangles).</summary>
        BarycentricCentroid,
        /// <summary>Voronoi vertices placed at exact Delaunay triangle circumcenters (true Voronoi diagram).</summary>
        VoronoiCircumcenter
    }

    public struct DualMeshBuildOptions
    {
        public double WorldWidth;
        public double WorldHeight;
        public bool CylindricalWrapX;
        public int LloydRelaxationIterations;
        public DualVertexMode VertexMode;

        /// <summary>
        /// Fraction of WorldWidth duplicated on each side for cylindrical periodic triangulation.
        /// Set to 0 for automatic sizing based on site density.
        /// </summary>
        public double GhostBandFraction;

        public static DualMeshBuildOptions Planar(double width, double height, int relaxationIterations = 0) =>
            new DualMeshBuildOptions
            {
                WorldWidth = width,
                WorldHeight = height,
                CylindricalWrapX = false,
                LloydRelaxationIterations = relaxationIterations,
                VertexMode = DualVertexMode.BarycentricCentroid,
                GhostBandFraction = 0.0
            };

        public static DualMeshBuildOptions Cylindrical(double width, double height, int relaxationIterations = 0) =>
            new DualMeshBuildOptions
            {
                WorldWidth = width,
                WorldHeight = height,
                CylindricalWrapX = true,
                LloydRelaxationIterations = relaxationIterations,
                VertexMode = DualVertexMode.BarycentricCentroid,
                GhostBandFraction = 0.0
            };
    }

    /// <summary>
    /// Builds planar or seamlessly welded cylindrical <see cref="DualMesh"/> instances
    /// from any <see cref="IDelaunayTriangulator"/> backend, with optional Lloyd centroid relaxation.
    /// </summary>
    public static class DualMeshBuilder
    {
        public static DualMesh Build(Point2D[] sites, DualMeshBuildOptions options, IDelaunayTriangulator triangulator = null)
        {
            if (sites == null) throw new ArgumentNullException(nameof(sites));
            if (sites.Length < 3) throw new ArgumentException("At least 3 sites are required to build a DualMesh.", nameof(sites));
            if (options.WorldWidth <= 0.0 || options.WorldHeight <= 0.0)
                throw new ArgumentException("WorldWidth and WorldHeight must be positive.");

            triangulator ??= new DelaunatorTriangulator();

            Point2D[] currentSites = new Point2D[sites.Length];
            if (options.CylindricalWrapX)
            {
                for (int i = 0; i < sites.Length; i++)
                {
                    double wx = WrapX(sites[i].X, options.WorldWidth);
                    double wy = Clamp(sites[i].Y, 0.0, options.WorldHeight);
                    currentSites[i] = new Point2D(wx, wy);
                }
            }
            else
            {
                Array.Copy(sites, currentSites, sites.Length);
            }

            DualMesh mesh = BuildOnce(currentSites, options, triangulator);

            // Optional lightweight Lloyd relaxation passes
            int iterations = Math.Max(0, options.LloydRelaxationIterations);
            if (iterations > 0)
            {
                Span<Point2D> polyBuffer = stackalloc Point2D[64];
                Point2D[] nextSites = new Point2D[currentSites.Length];

                for (int iter = 0; iter < iterations; iter++)
                {
                    for (int c = 0; c < mesh.NumCells; c++)
                    {
                        // Keep open boundary cells anchored so the map bounds don't shrink
                        if (mesh.CellIsBoundary[c])
                        {
                            nextSites[c] = currentSites[c];
                            continue;
                        }

                        int vCount = mesh.GetCellPolygon(c, polyBuffer);
                        if (vCount < 3 || vCount > polyBuffer.Length)
                        {
                            nextSites[c] = currentSites[c];
                            continue;
                        }

                        Point2D centroid = ComputePolygonCentroid(polyBuffer, vCount, currentSites[c]);
                        double nx = options.CylindricalWrapX
                            ? WrapX(centroid.X, options.WorldWidth)
                            : Clamp(centroid.X, 0.0, options.WorldWidth);
                        double ny = Clamp(centroid.Y, 0.0, options.WorldHeight);
                        nextSites[c] = new Point2D(nx, ny);
                    }

                    Array.Copy(nextSites, currentSites, currentSites.Length);
                    mesh = BuildOnce(currentSites, options, triangulator);
                }
            }

            return mesh;
        }

        /// <summary>
        /// Builds a true closed 3D spherical <see cref="DualMesh"/> (Euler characteristic V - E + F = 2,
        /// zero boundary cells, zero polar pinching) via exact stereographic projection + Delaunay triangulation,
        /// with optional spherical Lloyd centroid relaxation.
        /// Site 0 must sit at the North Pole (0, +1, 0) (as generated by <see cref="SiteDistributor.FibonacciSphere"/>).
        /// </summary>
        public static DualMesh BuildSpherical(
            Point3D[] sphereSites,
            double worldWidth,
            double worldHeight,
            int relaxationIterations = 1,
            IDelaunayTriangulator triangulator = null)
        {
            if (sphereSites == null) throw new ArgumentNullException(nameof(sphereSites));
            if (sphereSites.Length < 4) throw new ArgumentException("At least 4 spherical sites are required.", nameof(sphereSites));
            if (worldWidth <= 0.0 || worldHeight <= 0.0)
                throw new ArgumentException("WorldWidth and WorldHeight must be positive.");

            triangulator ??= new DelaunatorTriangulator();

            var currentSites = new Point3D[sphereSites.Length];
            currentSites[0] = new Point3D(0.0, 1.0, 0.0);
            for (int i = 1; i < sphereSites.Length; i++)
                currentSites[i] = sphereSites[i].Normalized();

            DualMesh mesh = BuildSphericalOnce(currentSites, worldWidth, worldHeight, triangulator);

            int iterations = Math.Max(0, relaxationIterations);
            if (iterations > 0)
            {
                Span<Point3D> poly3 = stackalloc Point3D[64];
                var nextSites = new Point3D[currentSites.Length];

                for (int iter = 0; iter < iterations; iter++)
                {
                    // Keep site 0 anchored at exact North Pole (0, +1, 0) for stereographic projection
                    nextSites[0] = new Point3D(0.0, 1.0, 0.0);

                    for (int c = 1; c < mesh.NumCells; c++)
                    {
                        int vCount = mesh.GetCellPolygon3D(c, poly3);
                        if (vCount < 3 || vCount > poly3.Length)
                        {
                            nextSites[c] = currentSites[c];
                            continue;
                        }

                        double sx = 0.0, sy = 0.0, sz = 0.0;
                        for (int i = 0; i < vCount; i++)
                        {
                            sx += poly3[i].X;
                            sy += poly3[i].Y;
                            sz += poly3[i].Z;
                        }
                        Point3D relaxed = new Point3D(sx, sy, sz).Normalized();
                        // Guard against drifting onto exact North Pole projection singularity
                        if (relaxed.Y > 0.99995)
                            relaxed = currentSites[c];
                        nextSites[c] = relaxed;
                    }

                    Array.Copy(nextSites, currentSites, currentSites.Length);
                    mesh = BuildSphericalOnce(currentSites, worldWidth, worldHeight, triangulator);
                }
            }

            return mesh;
        }

        private static DualMesh BuildSphericalOnce(
            Point3D[] sphereSites,
            double worldWidth,
            double worldHeight,
            IDelaunayTriangulator triangulator)
        {
            int n = sphereSites.Length;
            int projCount = n - 1;
            var stereoPts = new Point2D[projCount];

            // Stereographic projection from North Pole (0, +1, 0):
            // u = sx / (1 - sy), v = -sz / (1 - sy) preserves all spherical circles AND matches East=+X, North=+Y CCW winding!
            for (int i = 0; i < projCount; i++)
            {
                Point3D p = sphereSites[i + 1];
                double denom = Math.Max(1e-7, 1.0 - p.Y);
                stereoPts[i] = new Point2D(p.X / denom, -p.Z / denom);
            }

            DelaunayTopology topo = triangulator.Triangulate(stereoPts);
            int innerTris = topo.NumTriangles;
            int innerHE = topo.NumHalfEdges;

            // Count outer convex-hull edges to cap cleanly with North Pole site 0
            int hullEdges = 0;
            for (int e = 0; e < innerHE; e++)
            {
                if (topo.HalfEdges[e] == -1) hullEdges++;
            }

            int totalTris = innerTris + hullEdges;
            int totalHE = totalTris * 3;
            var finalTriangles = new int[totalHE];
            var finalHalfEdges = new int[totalHE];
            var finalWrapX = new sbyte[totalHE];

            for (int i = 0; i < innerHE; i++)
            {
                finalTriangles[i] = topo.Triangles[i] + 1;
                finalHalfEdges[i] = topo.HalfEdges[i];
            }

            // Cap every outer hull edge (u -> v) with triangle (0, v, u) closing the exact North Pole fan!
            var edgeLookup = new Dictionary<long, int>(hullEdges * 3);
            int writeHe = innerHE;
            for (int e = 0; e < innerHE; e++)
            {
                if (topo.HalfEdges[e] != -1) continue;

                int u = topo.Triangles[e] + 1;
                int v = topo.Triangles[DualMesh.NextHalfEdge(e)] + 1;

                int b = writeHe;
                finalTriangles[b] = 0;
                finalTriangles[b + 1] = v;
                finalTriangles[b + 2] = u;

                // Edge (v -> u) at b + 1 is the exact twin of hull edge e (u -> v)!
                finalHalfEdges[b + 1] = e;
                finalHalfEdges[e] = b + 1;

                // Register spoke half-edges (0 -> v) and (u -> 0) for O(hull) twin matching
                edgeLookup[PackUndirectedOrDirectedPair(0, v)] = b;
                edgeLookup[PackUndirectedOrDirectedPair(u, 0)] = b + 2;
                finalHalfEdges[b] = -1;
                finalHalfEdges[b + 2] = -1;

                writeHe += 3;
            }

            // Weld spoke twins around site 0
            for (int he = innerHE; he < totalHE; he += 3)
            {
                int v = finalTriangles[he + 1];
                int u = finalTriangles[he + 2];

                if (edgeLookup.TryGetValue(PackUndirectedOrDirectedPair(v, 0), out int twin0))
                    finalHalfEdges[he] = twin0;
                if (edgeLookup.TryGetValue(PackUndirectedOrDirectedPair(0, u), out int twin2))
                    finalHalfEdges[he + 2] = twin2;
            }

            // Compute exact 3D unit-sphere triangle centroids + canonical 2D (lon, lat) map positions
            var sites3D = new Point3D[n];
            var sites2D = new Point2D[n];
            for (int c = 0; c < n; c++)
            {
                sites3D[c] = sphereSites[c];
                sites2D[c] = MapProjection.SphereToMap(sphereSites[c].X, sphereSites[c].Y, sphereSites[c].Z, worldWidth, worldHeight);
            }

            var centroids3D = new Point3D[totalTris];
            var centroids2D = new Point2D[totalTris];
            double halfW = worldWidth * 0.5;

            for (int t = 0; t < totalTris; t++)
            {
                int b = t * 3;
                int c0 = finalTriangles[b];
                int c1 = finalTriangles[b + 1];
                int c2 = finalTriangles[b + 2];

                Point3D p0 = sites3D[c0];
                Point3D p1 = sites3D[c1];
                Point3D p2 = sites3D[c2];
                Point3D c3 = new Point3D(p0.X + p1.X + p2.X, p0.Y + p1.Y + p2.Y, p0.Z + p1.Z + p2.Z).Normalized();
                centroids3D[t] = c3;
                centroids2D[t] = MapProjection.SphereToMap(c3.X, c3.Y, c3.Z, worldWidth, worldHeight);

                // Compute horizontal antimeridian wrap flags for 2D projections
                for (int k = 0; k < 3; k++)
                {
                    int a = finalTriangles[b + k];
                    int d = finalTriangles[b + ((k + 1) % 3)];
                    double dx = sites2D[d].X - sites2D[a].X;
                    if (dx > halfW) finalWrapX[b + k] = -1;
                    else if (dx < -halfW) finalWrapX[b + k] = 1;
                    else finalWrapX[b + k] = 0;
                }
            }

            return new DualMesh(
                worldWidth,
                worldHeight,
                isCylindrical: true,
                cellSites: sites2D,
                triangles: finalTriangles,
                halfEdges: finalHalfEdges,
                halfEdgeWrapX: finalWrapX,
                triangleCentroids: centroids2D,
                cellSites3D: sites3D,
                triangleCentroids3D: centroids3D);
        }

        private static long PackUndirectedOrDirectedPair(int u, int v)
        {
            return ((long)u << 32) | (uint)v;
        }

        private static DualMesh BuildOnce(Point2D[] sites, DualMeshBuildOptions options, IDelaunayTriangulator triangulator)
        {
            return options.CylindricalWrapX
                ? BuildCylindrical(sites, options, triangulator)
                : BuildPlanar(sites, options, triangulator);
        }

        private static DualMesh BuildPlanar(Point2D[] sites, DualMeshBuildOptions options, IDelaunayTriangulator triangulator)
        {
            DelaunayTopology topo = triangulator.Triangulate(sites);
            int numTris = topo.NumTriangles;
            int numHalfEdges = topo.NumHalfEdges;

            sbyte[] wrapX = new sbyte[numHalfEdges];
            Point2D[] dualVerts = new Point2D[numTris];

            for (int t = 0; t < numTris; t++)
            {
                int b = t * 3;
                Point2D a = sites[topo.Triangles[b]];
                Point2D p = sites[topo.Triangles[b + 1]];
                Point2D c = sites[topo.Triangles[b + 2]];

                dualVerts[t] = ComputeDualVertex(a, p, c, options.VertexMode);
            }

            Point2D[] siteCopy = new Point2D[sites.Length];
            Array.Copy(sites, siteCopy, sites.Length);

            return new DualMesh(
                options.WorldWidth,
                options.WorldHeight,
                false,
                siteCopy,
                topo.Triangles,
                topo.HalfEdges,
                wrapX,
                dualVerts);
        }

        /// <summary>
        /// Builds a topologically exact cylindrical dual mesh by mirroring a periodic ghost band
        /// on both sides of [0, WorldWidth), running the triangulation backend once, deduplicating
        /// seam triangles combinatorially, and welding opposite half-edges across the seam.
        /// </summary>
        private static DualMesh BuildCylindrical(Point2D[] sites, DualMeshBuildOptions options, IDelaunayTriangulator triangulator)
        {
            int n = sites.Length;
            double width = options.WorldWidth;
            double height = options.WorldHeight;

            // Compute a generous ghost band so no seam triangle's circumcircle can reach the strip boundary
            double avgSpacing = Math.Sqrt((width * height) / Math.Max(1, n));
            double bandWidth = options.GhostBandFraction > 0.0
                ? width * Math.Min(0.49, options.GhostBandFraction)
                : Math.Min(width * 0.45, Math.Max(6.0 * avgSpacing, width * 0.15));

            var expandedSites = new List<Point2D>(n + n / 2);
            var sourceCell = new List<int>(n + n / 2);
            var shiftX = new List<sbyte>(n + n / 2);

            // Real sites (indices 0 .. n-1)
            for (int i = 0; i < n; i++)
            {
                expandedSites.Add(sites[i]);
                sourceCell.Add(i);
                shiftX.Add(0);
            }

            // Left ghosts (from right side of world, shifted by -width)
            double rightThreshold = width - bandWidth;
            for (int i = 0; i < n; i++)
            {
                if (sites[i].X >= rightThreshold)
                {
                    expandedSites.Add(new Point2D(sites[i].X - width, sites[i].Y));
                    sourceCell.Add(i);
                    shiftX.Add(-1);
                }
            }

            // Right ghosts (from left side of world, shifted by +width)
            for (int i = 0; i < n; i++)
            {
                if (sites[i].X <= bandWidth)
                {
                    expandedSites.Add(new Point2D(sites[i].X + width, sites[i].Y));
                    sourceCell.Add(i);
                    shiftX.Add(1);
                }
            }

            // Periodic ghost polar-fence points just outside y=0 and y=height.
            // These block long convex-hull concavity chords across uneven North/South rims
            // (e.g. Poisson-disc or uniform random sites without explicit pole rows) so the
            // seam welding remains 100% periodic and free of phantom rim triangles.
            int fenceCols = Math.Max(8, (int)Math.Round(width / Math.Max(1e-3, 1.5 * avgSpacing)));
            double fenceStep = width / fenceCols;
            double fenceMargin = Math.Max(1.0, 1.5 * avgSpacing);
            int extraFenceCols = (int)Math.Ceiling(bandWidth / fenceStep) + 1;

            for (int k = -extraFenceCols; k <= fenceCols + extraFenceCols; k++)
            {
                double fx = k * fenceStep;
                expandedSites.Add(new Point2D(fx, -fenceMargin));
                sourceCell.Add(-1);
                shiftX.Add(0);

                expandedSites.Add(new Point2D(fx, height + fenceMargin));
                sourceCell.Add(-1);
                shiftX.Add(0);
            }

            Point2D[] expandedArr = expandedSites.ToArray();
            DelaunayTopology raw = triangulator.Triangulate(expandedArr);
            int rawTriCount = raw.NumTriangles;

            // Combinatorially keep exactly one canonical copy of every real triangle:
            // - Drop any triangle touching a ghost polar-fence point (sourceCell == -1).
            // - Keep iff min(shiftX of 3 vertices) == 0 and max(shiftX) <= 1.
            //   * Interior triangles have shifts (0,0,0) -> kept.
            //   * Seam triangles appear at (-1,0,0)/(-1,-1,0) [dropped] and (0,+1,+1)/(0,0,+1) [kept].
            //   * Pure ghost triangles have min == -1 or min == +1 [dropped].
            var keptTriangles = new List<int>(rawTriCount * 3);
            var keptWrapX = new List<sbyte>(rawTriCount * 3);
            var keptDualVerts = new List<Point2D>(rawTriCount);

            // Map directed half-edge key -> new half-edge index for exact O(1) twin welding
            var edgeLookup = new Dictionary<long, int>(rawTriCount * 3);

            for (int t = 0; t < rawTriCount; t++)
            {
                int b = t * 3;
                int v0 = raw.Triangles[b];
                int v1 = raw.Triangles[b + 1];
                int v2 = raw.Triangles[b + 2];

                int c0 = sourceCell[v0];
                int c1 = sourceCell[v1];
                int c2 = sourceCell[v2];
                if (c0 < 0 || c1 < 0 || c2 < 0)
                    continue;

                sbyte s0 = shiftX[v0];
                sbyte s1 = shiftX[v1];
                sbyte s2 = shiftX[v2];

                int minShift = Math.Min(s0, Math.Min(s1, s2));
                int maxShift = Math.Max(s0, Math.Max(s1, s2));
                if (minShift != 0 || maxShift > 1)
                    continue;

                // Guard against degenerate self-triangles if site count is tiny
                if (c0 == c1 || c1 == c2 || c2 == c0)
                    continue;

                int newBase = keptTriangles.Count;
                keptTriangles.Add(c0);
                keptTriangles.Add(c1);
                keptTriangles.Add(c2);

                sbyte w0 = (sbyte)(s1 - s0);
                sbyte w1 = (sbyte)(s2 - s1);
                sbyte w2 = (sbyte)(s0 - s2);
                keptWrapX.Add(w0);
                keptWrapX.Add(w1);
                keptWrapX.Add(w2);

                Point2D dualPt = ComputeDualVertex(expandedArr[v0], expandedArr[v1], expandedArr[v2], options.VertexMode);
                keptDualVerts.Add(new Point2D(WrapX(dualPt.X, width), dualPt.Y));

                edgeLookup[PackDirectedEdgeKey(c0, c1, w0)] = newBase;
                edgeLookup[PackDirectedEdgeKey(c1, c2, w1)] = newBase + 1;
                edgeLookup[PackDirectedEdgeKey(c2, c0, w2)] = newBase + 2;
            }

            int finalHalfEdgeCount = keptTriangles.Count;
            int[] finalTriangles = keptTriangles.ToArray();
            sbyte[] finalWrapX = keptWrapX.ToArray();
            int[] finalHalfEdges = new int[finalHalfEdgeCount];

            for (int e = 0; e < finalHalfEdgeCount; e++)
            {
                int u = finalTriangles[e];
                int v = finalTriangles[DualMesh.NextHalfEdge(e)];
                sbyte w = finalWrapX[e];

                long twinKey = PackDirectedEdgeKey(v, u, (sbyte)(-w));
                finalHalfEdges[e] = edgeLookup.TryGetValue(twinKey, out int twin) ? twin : -1;
            }

            Point2D[] siteCopy = new Point2D[n];
            Array.Copy(sites, siteCopy, n);

            return new DualMesh(
                width,
                height,
                true,
                siteCopy,
                finalTriangles,
                finalHalfEdges,
                finalWrapX,
                keptDualVerts.ToArray());
        }

        private static Point2D ComputeDualVertex(Point2D a, Point2D b, Point2D c, DualVertexMode mode)
        {
            if (mode == DualVertexMode.VoronoiCircumcenter)
            {
                DelaunatorTriangulator.Circumcenter(a.X, a.Y, b.X, b.Y, c.X, c.Y, out double cx, out double cy);
                if (!double.IsNaN(cx) && !double.IsInfinity(cx) && !double.IsNaN(cy) && !double.IsInfinity(cy))
                {
                    return new Point2D(cx, cy);
                }
            }

            return new Point2D((a.X + b.X + c.X) / 3.0, (a.Y + b.Y + c.Y) / 3.0);
        }

        private static Point2D ComputePolygonCentroid(Span<Point2D> poly, int count, Point2D fallback)
        {
            double area2 = 0.0;
            double cx = 0.0;
            double cy = 0.0;

            for (int i = 0; i < count; i++)
            {
                Point2D p = poly[i];
                Point2D q = poly[(i + 1) % count];
                double cross = p.X * q.Y - q.X * p.Y;
                area2 += cross;
                cx += (p.X + q.X) * cross;
                cy += (p.Y + q.Y) * cross;
            }

            if (Math.Abs(area2) < 1e-12)
                return fallback;

            double inv = 1.0 / (3.0 * area2);
            return new Point2D(cx * inv, cy * inv);
        }

        private static long PackDirectedEdgeKey(int originCell, int destCell, sbyte wrapX)
        {
            // Supports up to 2^30 (~1 billion) cells per world + 2-bit wrap code (0, 1, 2)
            long w = (long)(wrapX + 1) & 0x3L;
            return ((long)originCell << 32) | ((long)destCell << 2) | w;
        }

        private static double WrapX(double x, double width)
        {
            double w = x % width;
            return w < 0.0 ? w + width : w;
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
