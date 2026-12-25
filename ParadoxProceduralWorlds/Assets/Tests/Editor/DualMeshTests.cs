using System;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;

namespace ProceduralWorldGen.DualMesh.Tests
{
    [TestFixture]
    public class DualMeshTests
    {
        [Test]
        public void Delaunator_SimpleSquare_ProducesValidCcwTopology()
        {
            var sites = new[]
            {
                new Point2D(0, 0),
                new Point2D(10, 0),
                new Point2D(10, 10),
                new Point2D(0, 10)
            };

            var triangulator = new DelaunatorTriangulator();
            DelaunayTopology topo = triangulator.Triangulate(sites);

            Assert.That(topo.IsValid, Is.True);
            Assert.That(topo.NumTriangles, Is.EqualTo(2));
            Assert.That(topo.Hull.Length, Is.EqualTo(4));
            AssertValidTriangulation(sites, topo);
        }

        [Test]
        public void Delaunator_HandlesCollinearAndDuplicatePointsGracefully()
        {
            var collinear = new[]
            {
                new Point2D(0, 0),
                new Point2D(5, 5),
                new Point2D(10, 10),
                new Point2D(20, 20)
            };

            var triangulator = new DelaunatorTriangulator();
            DelaunayTopology collinearTopo = triangulator.Triangulate(collinear);
            Assert.That(collinearTopo.NumTriangles, Is.EqualTo(0));

            var withDuplicates = new[]
            {
                new Point2D(0, 0),
                new Point2D(10, 0),
                new Point2D(10, 0), // exact duplicate
                new Point2D(10, 10),
                new Point2D(0, 10),
                new Point2D(5, 5),
                new Point2D(5, 5) // exact duplicate
            };

            DelaunayTopology dupTopo = triangulator.Triangulate(withDuplicates);
            Assert.That(dupTopo.NumTriangles, Is.EqualTo(4));
            AssertValidTriangulation(withDuplicates, dupTopo);
        }

        [Test]
        public void PlanarDualMesh_RandomSites_SatisfiesDelaunayAndEulerInvariants()
        {
            Point2D[] sites = SiteDistributor.UniformRandom(500, 1000.0, 600.0, seed: 42, padding: 10.0);
            var triangulator = new DelaunatorTriangulator();
            DelaunayTopology topo = triangulator.Triangulate(sites);
            AssertValidTriangulation(sites, topo);

            DualMesh mesh = DualMeshBuilder.Build(sites, DualMeshBuildOptions.Planar(1000.0, 600.0), triangulator);

            // Planar disk Euler characteristic: V - E + F == 1
            Assert.That(mesh.NumCells - mesh.NumEdges + mesh.NumTriangles, Is.EqualTo(1));
            AssertValidDualMesh(mesh);
        }

        [Test]
        public void CylindricalDualMesh_JitteredGrid_WeldsSeamWithCylinderEulerCharacteristic()
        {
            const double width = 1024.0;
            const double height = 512.0;
            Point2D[] sites = SiteDistributor.JitteredGrid(
                targetCount: 1200,
                width: width,
                height: height,
                jitter: 0.75,
                seed: 1337,
                cylindricalX: true);

            DualMesh mesh = DualMeshBuilder.Build(sites, DualMeshBuildOptions.Cylindrical(width, height));

            // Cylinder (sphere minus 2 polar caps) Euler characteristic: V - E + F == 0
            Assert.That(mesh.NumCells - mesh.NumEdges + mesh.NumTriangles, Is.EqualTo(0));
            AssertValidDualMesh(mesh);

            // Verify seam actually has welded cross-seam edges.
            // Only the 2 polar-rim seam edges (top North rim and bottom South rim) may have twin == -1.
            int seamHalfEdges = 0;
            int openPolarSeamEdges = 0;
            for (int e = 0; e < mesh.NumHalfEdges; e++)
            {
                if (mesh.HalfEdgeWrapX[e] != 0)
                {
                    seamHalfEdges++;
                    int twin = mesh.HalfEdges[e];
                    if (twin == -1)
                    {
                        openPolarSeamEdges++;
                        Assert.That(mesh.CellIsBoundary[mesh.OriginCell(e)], Is.True);
                        Assert.That(mesh.CellIsBoundary[mesh.DestCell(e)], Is.True);
                    }
                    else
                    {
                        Assert.That(mesh.HalfEdgeWrapX[twin], Is.EqualTo((sbyte)(-mesh.HalfEdgeWrapX[e])));
                    }
                }
            }
            Assert.That(seamHalfEdges, Is.GreaterThan(0), "Expected cylindrical seam-crossing edges.");
            Assert.That(openPolarSeamEdges, Is.EqualTo(2), "A cylinder has exactly 2 open polar rim edges crossing the East-West seam.");

            // Verify non-polar cells near x=0 or x=width are NOT marked as boundary and form compact CCW polygons
            Span<Point2D> poly = stackalloc Point2D[64];
            int seamCellsChecked = 0;
            for (int c = 0; c < mesh.NumCells; c++)
            {
                Point2D s = mesh.CellSites[c];
                if (s.Y > height * 0.15 && s.Y < height * 0.85 && (s.X < width * 0.05 || s.X > width * 0.95))
                {
                    seamCellsChecked++;
                    Assert.That(mesh.CellIsBoundary[c], Is.False, $"Interior seam cell {c} at {s} should not be open boundary.");

                    int vCount = mesh.GetCellPolygon(c, poly);
                    Assert.That(vCount, Is.GreaterThanOrEqualTo(3));

                    double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
                    for (int i = 0; i < vCount; i++)
                    {
                        if (poly[i].X < minX) minX = poly[i].X;
                        if (poly[i].X > maxX) maxX = poly[i].X;
                    }
                    Assert.That(maxX - minX, Is.LessThan(width * 0.25), "Unwrapped seam polygon must not stretch across map width.");
                    Assert.That(mesh.ComputeCellPolygonArea(c), Is.GreaterThan(0.0), "Closed Voronoi cell polygon must have positive CCW area.");
                }
            }
            Assert.That(seamCellsChecked, Is.GreaterThan(0));
        }

        [Test]
        public void CylindricalDualMesh_PoissonDisc_WithLloydRelaxation_PreservesCylinderTopology()
        {
            const double width = 800.0;
            const double height = 400.0;
            Point2D[] sites = SiteDistributor.PoissonDisc(600, width, height, seed: 99, cylindricalX: true);

            DualMesh mesh = DualMeshBuilder.Build(sites, DualMeshBuildOptions.Cylindrical(width, height, relaxationIterations: 2));

            Assert.That(mesh.NumCells - mesh.NumEdges + mesh.NumTriangles, Is.EqualTo(0));
            AssertValidDualMesh(mesh);
        }

        [Test]
        public void SpatialPicking_FindNearestCell_MatchesBruteForcePlanarAndCylindrical()
        {
            var rng = new Random(2026);

            // Planar check
            Point2D[] planarSites = SiteDistributor.JitteredGrid(800, 1000.0, 600.0, 0.7, seed: 7, cylindricalX: false);
            DualMesh planarMesh = DualMeshBuilder.Build(planarSites, DualMeshBuildOptions.Planar(1000.0, 600.0));
            AssertSpatialLookupMatchesBruteForce(planarMesh, rng, 200);

            // Cylindrical check (including queries right next to x=0 and x=width seam)
            Point2D[] cylSites = SiteDistributor.JitteredGrid(800, 1000.0, 600.0, 0.7, seed: 8, cylindricalX: true);
            DualMesh cylMesh = DualMeshBuilder.Build(cylSites, DualMeshBuildOptions.Cylindrical(1000.0, 600.0));
            AssertSpatialLookupMatchesBruteForce(cylMesh, rng, 200);
        }

        [Test]
        public void Determinism_SameSeedProducesBitIdenticalMesh()
        {
            Point2D[] sitesA = SiteDistributor.JitteredGrid(1000, 1000.0, 500.0, 0.8, seed: 12345, cylindricalX: true);
            Point2D[] sitesB = SiteDistributor.JitteredGrid(1000, 1000.0, 500.0, 0.8, seed: 12345, cylindricalX: true);

            DualMesh meshA = DualMeshBuilder.Build(sitesA, DualMeshBuildOptions.Cylindrical(1000.0, 500.0, relaxationIterations: 1));
            DualMesh meshB = DualMeshBuilder.Build(sitesB, DualMeshBuildOptions.Cylindrical(1000.0, 500.0, relaxationIterations: 1));

            Assert.That(meshA.CellSites, Is.EqualTo(meshB.CellSites));
            Assert.That(meshA.Triangles, Is.EqualTo(meshB.Triangles));
            Assert.That(meshA.HalfEdges, Is.EqualTo(meshB.HalfEdges));
            Assert.That(meshA.HalfEdgeWrapX, Is.EqualTo(meshB.HalfEdgeWrapX));
        }

        [Test]
        public void Benchmark_DelaunatorScalesToParadoxMapSizes()
        {
            var triangulator = new DelaunatorTriangulator();
            int[] sizes = { 1000, 10000, 50000 };

            foreach (int count in sizes)
            {
                Point2D[] sites = SiteDistributor.JitteredGrid(count, 4096.0, 2048.0, 0.75, seed: 42, cylindricalX: true);

                var sw = Stopwatch.StartNew();
                DualMesh mesh = DualMeshBuilder.Build(sites, DualMeshBuildOptions.Cylindrical(4096.0, 2048.0), triangulator);
                sw.Stop();

                Assert.That(mesh.NumCells - mesh.NumEdges + mesh.NumTriangles, Is.EqualTo(0));
                TestContext.WriteLine($"[DualMesh Cylindrical] {mesh.NumCells,6} cells | {mesh.NumTriangles,6} tris | {mesh.NumEdges,6} edges | {sw.ElapsedMilliseconds,4} ms");
            }
        }

        #if UNITY_5_3_OR_NEWER
        [Test]
        public void BurstDelaunator_MatchesManagedDelaunatorTopology()
        {
            Point2D[] sites = SiteDistributor.JitteredGrid(2000, 1000.0, 500.0, 0.75, seed: 777, cylindricalX: false);
            var managed = new DelaunatorTriangulator().Triangulate(sites);
            var burst = new BurstDelaunatorTriangulator().Triangulate(sites);

            Assert.That(burst.IsValid, Is.True);
            Assert.That(burst.NumTriangles, Is.EqualTo(managed.NumTriangles));
            AssertValidTriangulation(sites, burst);
        }
        #endif

        private static void AssertValidTriangulation(Point2D[] sites, DelaunayTopology topo)
        {
            Assert.That(topo.IsValid, Is.True);
            int numHalfEdges = topo.NumHalfEdges;

            for (int t = 0; t < topo.NumTriangles; t++)
            {
                int b = t * 3;
                Point2D a = sites[topo.Triangles[b]];
                Point2D p = sites[topo.Triangles[b + 1]];
                Point2D c = sites[topo.Triangles[b + 2]];

                double orient = DelaunatorTriangulator.Orient2D(a.X, a.Y, p.X, p.Y, c.X, c.Y);
                Assert.That(orient, Is.GreaterThan(0.0), $"Triangle {t} is not CCW (orient={orient}).");
            }

            for (int e = 0; e < numHalfEdges; e++)
            {
                int twin = topo.HalfEdges[e];
                if (twin == -1) continue;

                Assert.That(topo.HalfEdges[twin], Is.EqualTo(e), $"Half-edge {e} twin reciprocity broken.");
                Assert.That(topo.Triangles[e], Is.EqualTo(topo.Triangles[DualMesh.NextHalfEdge(twin)]), $"Half-edge {e} origin mismatch with twin dest.");
                Assert.That(topo.Triangles[DualMesh.NextHalfEdge(e)], Is.EqualTo(topo.Triangles[twin]), $"Half-edge {e} dest mismatch with twin origin.");

                // Delaunay empty-circumcircle invariant on interior edge e (CCW triangle (a,b,c) vs opposite vertex d)
                int aIdx = topo.Triangles[e];
                int bIdx = topo.Triangles[DualMesh.NextHalfEdge(e)];
                int cIdx = topo.Triangles[DualMesh.PrevHalfEdge(e)];
                int dIdx = topo.Triangles[DualMesh.PrevHalfEdge(twin)];

                // InCircleCw expects CW order, so pass (a, c, b) for CCW triangle (a, b, c)
                bool violatesDelaunay = DelaunatorTriangulator.InCircleCw(
                    sites[aIdx].X, sites[aIdx].Y,
                    sites[cIdx].X, sites[cIdx].Y,
                    sites[bIdx].X, sites[bIdx].Y,
                    sites[dIdx].X, sites[dIdx].Y);
                Assert.That(violatesDelaunay, Is.False, $"Interior half-edge {e} violates Delaunay empty-circumcircle condition.");
            }
        }

        private static void AssertValidDualMesh(DualMesh mesh)
        {
            // Verify half-edge reciprocity and neighbor symmetry
            var neighborSets = new HashSet<int>[mesh.NumCells];
            Span<int> buf = stackalloc int[64];

            for (int c = 0; c < mesh.NumCells; c++)
            {
                Assert.That(mesh.CellFirstHalfEdge[c], Is.GreaterThanOrEqualTo(0), $"Cell {c} has no incident half-edge.");
                int count = mesh.GetCellNeighbors(c, buf);
                Assert.That(count, Is.GreaterThanOrEqualTo(2));
                var set = new HashSet<int>();
                for (int i = 0; i < count; i++)
                {
                    Assert.That(buf[i], Is.Not.EqualTo(c), $"Cell {c} cannot be its own neighbor.");
                    Assert.That(set.Add(buf[i]), Is.True, $"Cell {c} listed duplicate neighbor {buf[i]}.");
                }
                neighborSets[c] = set;
            }

            for (int c = 0; c < mesh.NumCells; c++)
            {
                foreach (int nb in neighborSets[c])
                {
                    Assert.That(neighborSets[nb].Contains(c), Is.True, $"Asymmetric adjacency between {c} and {nb}.");
                }
            }
        }

        private static void AssertSpatialLookupMatchesBruteForce(DualMesh mesh, Random rng, int numQueries)
        {
            for (int q = 0; q < numQueries; q++)
            {
                // Include seam-adjacent queries when cylindrical
                double x = (q < 20)
                    ? (q % 2 == 0 ? rng.NextDouble() * 5.0 : mesh.WorldWidth - rng.NextDouble() * 5.0)
                    : rng.NextDouble() * mesh.WorldWidth;
                double y = rng.NextDouble() * mesh.WorldHeight;
                var query = new Point2D(x, y);

                int found = mesh.FindNearestCell(query);
                double foundDist = mesh.DistanceSquared(mesh.CellSites[found], query);

                double bruteBest = double.PositiveInfinity;
                for (int c = 0; c < mesh.NumCells; c++)
                {
                    double d = mesh.DistanceSquared(mesh.CellSites[c], query);
                    if (d < bruteBest) bruteBest = d;
                }

                Assert.That(foundDist, Is.EqualTo(bruteBest).Within(1e-9), $"Spatial lookup returned suboptimal cell for query {query}.");
            }
        }
    }
}
