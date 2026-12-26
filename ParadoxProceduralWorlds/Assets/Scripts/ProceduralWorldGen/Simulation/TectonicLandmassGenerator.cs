using System;
using System.Collections.Generic;
using ProceduralWorldGen.DualMesh;

namespace ProceduralWorldGen.Simulation
{
    /// <summary>
    /// Deterministic, emergent tectonic &amp; landmass generator operating directly on <see cref="DualMesh"/>.
    ///
    /// Geological pipeline (Continuous Crustal Heightfield -> Tectonic Physics -> Sea-Level Calibration):
    /// 1. 3-tier Earth-like tectonic plate hierarchy (Major / Minor / Microplates) grown with coherent domain-warped costs.
    /// 2. Spherical Euler-pole rigid rotation (<c>v = omega x r</c>) projected to local East/North tangents per cell.
    /// 3. Accreted multi-craton continental crust + submerged continental shelves (instead of single-seed round blobs).
    /// 4. Crust-aware boundary physics: Cont-Cont collisions, Ocean-Cont subduction + cordilleras, Ocean-Ocean
    ///    volcanic island arcs (Japan/Indonesia/Aleutians), microplate margin islands (Sicily/Cuba/Crete),
    ///    continental rifts calving microcontinents (New Zealand/Madagascar), and mid-ocean ridges.
    /// 5. Multi-epoch coarse paleo-tectonic simulations imprinting eroded ancient craton belts (Urals/Appalachians/UK shelf highs).
    /// 6. Stationary mantle plume hotspots tracing Hawaiian-style volcanic island chains (and Iceland-style ridge plumes).
    /// 7. Domain-warped periodic fBM + ridged multifractal terrain relief -> exact O(N) percentile sea-level solve ->
    ///    connected-component classification into Continents, Major Islands, Islands, and Islets.
    /// </summary>
    public static class TectonicLandmassGenerator
    {
        public static WorldMapData GenerateWorld(WorldGenerationConfig config, IDelaunayTriangulator triangulator = null)
        {
            DualMesh.DualMesh mesh = BuildMesh(config, triangulator);
            return GenerateOnMesh(mesh, config, triangulator);
        }

        public static DualMesh.DualMesh BuildMesh(WorldGenerationConfig config, IDelaunayTriangulator triangulator = null)
        {
            if (config.SphericalGlobe && config.CylindricalWrapX)
            {
                Point3D[] sphereSites = SiteDistributor.FibonacciSphere(config.TargetNumCells, config.SiteJitter, config.Seed);
                return DualMeshBuilder.BuildSpherical(
                    sphereSites,
                    config.WorldWidth,
                    config.WorldHeight,
                    config.LloydRelaxationIterations,
                    triangulator);
            }

            Point2D[] sites = GenerateSites(config);
            return DualMeshBuilder.Build(sites, config.ToDualMeshBuildOptions(), triangulator);
        }

        public static WorldMapData GenerateOnMesh(
            DualMesh.DualMesh mesh,
            WorldGenerationConfig config,
            IDelaunayTriangulator triangulator = null)
        {
            var data = new WorldMapData(mesh, config);

            // Stage 1: 3-tier plates & Euler-pole spherical drift
            RunTectonicPlatesStage(data);

            // Stage 2: Accreted cratons, crust-aware boundaries (with subduction barbs), ancient orogeny, hotspots, ancient impacts & sea-level solve
            RunContinentsAndOrogenyStage(data, triangulator);

            // Stage 3: Prevailing planetary wind belts & orographic rainfall (windward rain + rain shadows)
            RunClimateAndRainfallStage(data);

            // Stage 4: Paleoclimate glaciation (fjords & glacial scour) + stream-power fluvial erosion
            RunGlaciationAndErosionStage(data);

            // Stage 5: Recent impact craters, final Priority-Flood lakes, Voronoi-edge rivers, watersheds, & biomes
            RunHydrologyAndBiomesStage(data);

            // Stage 6: Volcanism, sub-cell micro-island archipelagos, natural soil fertility & geological resources
            RunGeologyAndResourcesStage(data);

            // Stage 7: Natural-border Provinces -> States -> Regions consolidation & Guns, Germs, & Steel realms
            RunProvincesAndRealmsStage(data);

            return data;
        }

        public static void RunTectonicPlatesStage(WorldMapData data)
        {
            var rng = new Random(data.Config.Seed);
            GenerateHierarchicalTectonicPlates(data, rng);
            ComputeCellPlateVelocities(data);
        }

        public static void RunContinentsAndOrogenyStage(WorldMapData data, IDelaunayTriangulator triangulator = null)
        {
            var rng = new Random(unchecked(data.Config.Seed * 16777619 + 101));
            float[] baseCrustField = GenerateAccretedContinentalCrust(data, rng);
            ClassifyPlateBoundaries(data, baseCrustField);
            GenerateAncientOrogeny(data, rng, triangulator);
            GenerateHotspots(data, rng);
            GenerateContinuousElevationAndSliceSeaLevel(data, baseCrustField);
            RefreshLandmassesCoastlinesAndClimate(data);
            RefineOceanBathymetryAndShelves(data);
            // Apply ancient extinction-class giant meteoric impacts before erosion/glaciation so they weather naturally
            GeologyAndResourcesSimulator.ApplyAncientImpactCraters(data);
        }

        public static void RunClimateAndRainfallStage(WorldMapData data)
        {
            ClimateAndHydrologySimulator.RunClimateAndRainfall(data);
        }

        public static void RunGlaciationAndErosionStage(WorldMapData data)
        {
            ClimateAndHydrologySimulator.RunGlaciationAndErosion(data);
        }

        public static void RunHydrologyAndBiomesStage(WorldMapData data)
        {
            // Apply younger recent impacts after erosion so rims remain crisp and can capture crater lakes
            GeologyAndResourcesSimulator.ApplyRecentImpactCraters(data);
            ClimateAndHydrologySimulator.RunHydrologyAndBiomes(data);
        }

        public static void RunGeologyAndResourcesStage(WorldMapData data)
        {
            GeologyAndResourcesSimulator.RunGeologyAndResourcesStage(data);
        }

        public static void RunProvincesAndRealmsStage(WorldMapData data)
        {
            PoliticalGeographyGenerator.RunProvincesAndRealmsStage(data);
        }

        private static Point2D[] GenerateSites(WorldGenerationConfig config)
        {
            switch (config.SiteLayout)
            {
                case SiteLayoutMode.PoissonDisc:
                    return SiteDistributor.PoissonDisc(
                        config.TargetNumCells,
                        config.WorldWidth,
                        config.WorldHeight,
                        config.Seed,
                        config.CylindricalWrapX);

                case SiteLayoutMode.UniformRandom:
                    return SiteDistributor.UniformRandom(
                        config.TargetNumCells,
                        config.WorldWidth,
                        config.WorldHeight,
                        config.Seed);

                case SiteLayoutMode.JitteredGrid:
                default:
                    return SiteDistributor.JitteredGrid(
                        config.TargetNumCells,
                        config.WorldWidth,
                        config.WorldHeight,
                        config.SiteJitter,
                        config.Seed,
                        config.CylindricalWrapX,
                        includePoleRows: true);
            }
        }

        #region 1. 3-Tier Hierarchical Tectonic Plates & Spherical Euler-Pole Rotation

        private static void GenerateHierarchicalTectonicPlates(WorldMapData data, Random rng)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            int numPlates = Math.Max(2, Math.Min(Math.Max(2, data.Config.NumTectonicPlates), numCells));
            float variance = Clamp01(data.Config.PlateSizeVariance);

            // Partition plates into Earth-like Major (~40%), Minor (~35%), and Microplate (~25%) tiers.
            // When numPlates >= 6, reserve Plate 0 (South Polar / Antarctic-class) and Plate 1 (North Polar / Boreal-class)
            // as cohesive polar caps so plate boundaries & subduction zones never pinch into starbursts at the 3D poles.
            bool reservePolarPlates = numPlates >= 6 && mesh.IsCylindrical;
            int numMajor = Math.Max(reservePolarPlates ? 3 : 2, (int)Math.Round(numPlates * 0.42f));
            int numMicro = numPlates >= 6 ? Math.Max(1, (int)Math.Round(numPlates * 0.25f)) : 0;
            int numMinor = Math.Max(0, numPlates - numMajor - numMicro);

            var tiers = new PlateSizeTier[numPlates];
            var growthCostScale = new float[numPlates];

            for (int p = 0; p < numPlates; p++)
            {
                if (reservePolarPlates && p < 2)
                {
                    tiers[p] = PlateSizeTier.Major;
                    // Cohesive polar cap (~60..72 deg latitude radius like the Antarctic plate)
                    float t = 0.80f + (float)(rng.NextDouble() * 0.18);
                    growthCostScale[p] = Lerp(1.0f, t, variance);
                }
                else if (p < numMajor)
                {
                    tiers[p] = PlateSizeTier.Major;
                    // Fast expansion -> large Pacific / Eurasian / African scale plates
                    float t = 0.52f + (float)(rng.NextDouble() * 0.24);
                    growthCostScale[p] = Lerp(1.0f, t, variance);
                }
                else if (p < numMajor + numMinor)
                {
                    tiers[p] = PlateSizeTier.Minor;
                    // Medium expansion -> Nazca / Arabian / Philippine / Caribbean scale plates
                    float t = 1.10f + (float)(rng.NextDouble() * 0.45);
                    growthCostScale[p] = Lerp(1.0f, t, variance);
                }
                else
                {
                    tiers[p] = PlateSizeTier.Microplate;
                    // Slow expansion -> Anatolian / Adriatic / Juan de Fuca / Scotia scale microplates
                    float t = 2.05f + (float)(rng.NextDouble() * 1.15);
                    growthCostScale[p] = Lerp(1.0f, t, variance);
                }
            }

            double w = mesh.WorldWidth;
            double h = mesh.WorldHeight;
            double halfW = w * 0.5;

            var seedCells = new int[numPlates];
            int majorStartIdx = 0;

            if (reservePolarPlates)
            {
                // Pick representative South Pole and North Pole anchor cells (all rim cells will also seed simultaneously)
                int southAnchor = 0, northAnchor = 0;
                double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
                for (int c = 0; c < numCells; c++)
                {
                    double cy = mesh.CellSites[c].Y;
                    if (cy < minY) { minY = cy; southAnchor = c; }
                    if (cy > maxY) { maxY = cy; northAnchor = c; }
                }
                seedCells[0] = southAnchor;
                seedCells[1] = northAnchor;
                majorStartIdx = 2;

                // Seed remaining Major plates cleanly across non-polar latitudes (|lat| <= ~65 deg)
                var nonPolarFilter = new bool[numCells];
                for (int c = 0; c < numCells; c++)
                {
                    double ny = mesh.CellSites[c].Y / h;
                    nonPolarFilter[c] = ny >= 0.14 && ny <= 0.86;
                }
                int nonPolarMajorCount = Math.Max(1, numMajor - 2);
                int[] midMajorSeeds = PickWellSpacedSeedCells(mesh, nonPolarMajorCount, rng, preferredFilter: nonPolarFilter);
                for (int i = 0; i < nonPolarMajorCount; i++)
                    seedCells[2 + i] = midMajorSeeds[i];
            }
            else
            {
                int[] majorSeeds = PickWellSpacedSeedCells(mesh, numMajor, rng, preferredFilter: null);
                for (int i = 0; i < numMajor; i++) seedCells[i] = majorSeeds[i];
            }

            if (numMinor + numMicro > 0)
            {
                // Locate inter-plate seam/triple-junction zones among non-polar Major plates
                var seamCandidates = new List<int>(numCells / 4);
                var gapCandidates = new List<int>(numCells / 2);

                for (int c = 0; c < numCells; c++)
                {
                    if (mesh.CellIsBoundary[c]) continue;
                    double ny = mesh.CellSites[c].Y / h;
                    if (reservePolarPlates && (ny < 0.13 || ny > 0.87)) continue;

                    double d1 = double.PositiveInfinity, d2 = double.PositiveInfinity;
                    Point2D pt = mesh.CellSites[c];
                    for (int m = majorStartIdx; m < numMajor; m++)
                    {
                        double d = mesh.DistanceSquared(pt, mesh.CellSites[seedCells[m]]);
                        if (d < d1) { d2 = d1; d1 = d; }
                        else if (d < d2) { d2 = d; }
                    }
                    double ratio = d1 / Math.Max(1e-6, d2);
                    if (ratio > 0.72) seamCandidates.Add(c);
                    else if (ratio > 0.45) gapCandidates.Add(c);
                }

                var used = new HashSet<int>();
                for (int i = 0; i < numMajor; i++) used.Add(seedCells[i]);

                // Seed minor plates in gaps/margins away from major centers
                for (int i = 0; i < numMinor; i++)
                {
                    int picked = PickFarthestFromSet(mesh, gapCandidates.Count > 20 ? gapCandidates : seamCandidates, used, rng);
                    seedCells[numMajor + i] = picked;
                    used.Add(picked);
                }
                // Seed microplates directly along major plate collision/triple-junction seams
                for (int i = 0; i < numMicro; i++)
                {
                    int picked = PickFarthestFromSet(mesh, seamCandidates.Count > 10 ? seamCandidates : gapCandidates, used, rng);
                    seedCells[numMajor + numMinor + i] = picked;
                    used.Add(picked);
                }
            }

            // Assign initial continental tendency (major & minor plates more likely to carry continental cratons)
            var plates = new TectonicPlate[numPlates];
            int numContinental = Math.Max(1, Math.Min(numPlates - 1, (int)Math.Round(numPlates * data.Config.ContinentalPlateRatio)));
            var isContinentalPlate = new bool[numPlates];
            int[] plateOrder = new int[numPlates];
            for (int i = 0; i < numPlates; i++) plateOrder[i] = i;
            Shuffle(plateOrder, rng);
            // Bias slightly so at least 2 major plates carry continents
            int assignedCont = 0;
            for (int i = 0; i < Math.Min(2, numMajor) && assignedCont < numContinental; i++)
            {
                isContinentalPlate[i] = true;
                assignedCont++;
            }
            for (int i = 0; i < numPlates && assignedCont < numContinental; i++)
            {
                int idx = plateOrder[i];
                if (!isContinentalPlate[idx])
                {
                    isContinentalPlate[idx] = true;
                    assignedCont++;
                }
            }

            for (int p = 0; p < numPlates; p++)
            {
                SampleUnitSphere(rng, out double px, out double py, out double pz);
                // Smaller plates often drift slightly faster (like Nazca/Cocos/Indian plates)
                double speedBoost = tiers[p] == PlateSizeTier.Major ? 0.85 : (tiers[p] == PlateSizeTier.Minor ? 1.05 : 1.15);
                double omega = (0.42 + rng.NextDouble() * 0.62) * speedBoost * (rng.Next(2) == 0 ? 1.0 : -1.0);
                bool continental = isContinentalPlate[p];

                Point2D seedPt = mesh.CellSites[seedCells[p]];
                EvaluateSphericalVelocity(seedPt, mesh.WorldWidth, mesh.WorldHeight, px, py, pz, omega, out double vx, out double vy);

                plates[p] = new TectonicPlate
                {
                    Id = p,
                    SizeTier = tiers[p],
                    DominantCrust = continental ? CrustType.Continental : CrustType.Oceanic,
                    SeedCell = seedCells[p],
                    CellCount = 0,
                    EulerPoleX = px,
                    EulerPoleY = py,
                    EulerPoleZ = pz,
                    AngularVelocity = omega,
                    DriftX = vx,
                    DriftY = vy,
                    Speed = (float)Math.Sqrt(vx * vx + vy * vy),
                    BaseElevation = continental ? 0.10f : -0.55f
                };
            }

            // Precompute coherent domain-warped noise cost per cell so plate boundaries bend organically
            // instead of forming straight Voronoi polygons
            int warpSeed = data.Config.Seed + 313;
            var cellNoiseCost = new float[numCells];
            for (int c = 0; c < numCells; c++)
            {
                Point2D pt = mesh.CellSites[c];
                float fbm = PeriodicDomainWarpedFbm(pt.X, pt.Y, mesh.WorldWidth, mesh.WorldHeight, warpSeed, octaves: 3, warpAmp: 0.045);
                cellNoiseCost[c] = 0.35f + fbm * 1.65f;
            }

            var visited = new bool[numCells];
            var heap = new MinFloatHeap(numCells * 2);
            Span<int> neighbors = stackalloc int[64];

            if (reservePolarPlates)
            {
                if (mesh.IsSpherical)
                {
                    // On a true spherical Fibonacci mesh, seeding the exact pole cells grows 100% isotropic round polar plates!
                    visited[seedCells[0]] = true;
                    data.CellPlateId[seedCells[0]] = 0;
                    plates[0].CellCount++;
                    heap.Push(seedCells[0], 0, 0f);

                    visited[seedCells[1]] = true;
                    data.CellPlateId[seedCells[1]] = 1;
                    plates[1].CellCount++;
                    heap.Push(seedCells[1], 1, 0f);
                }
                else
                {
                    // Cylindrical fallback: initialize the full North & South rims at dist = 0
                    double southBand = h * 0.022;
                    double northBand = h * 0.978;
                    for (int c = 0; c < numCells; c++)
                    {
                        double cy = mesh.CellSites[c].Y;
                        if (cy <= southBand || (mesh.CellIsBoundary[c] && cy < h * 0.5))
                        {
                            visited[c] = true;
                            data.CellPlateId[c] = 0;
                            plates[0].CellCount++;
                            heap.Push(c, 0, 0f);
                        }
                        else if (cy >= northBand || (mesh.CellIsBoundary[c] && cy >= h * 0.5))
                        {
                            visited[c] = true;
                            data.CellPlateId[c] = 1;
                            plates[1].CellCount++;
                            heap.Push(c, 1, 0f);
                        }
                    }
                }
            }

            for (int p = 0; p < numPlates; p++)
            {
                int seed = seedCells[p];
                if (visited[seed]) continue;
                visited[seed] = true;
                data.CellPlateId[seed] = p;
                plates[p].CellCount = 1;
                heap.Push(seed, p, 0f);
            }

            while (heap.Count > 0)
            {
                heap.Pop(out int cell, out int plateId, out float dist);

                float pScale = growthCostScale[plateId];
                Point2D pCur = mesh.CellSites[cell];
                int nCount = mesh.GetCellNeighbors(cell, neighbors);
                int limit = Math.Min(nCount, neighbors.Length);

                for (int i = 0; i < limit; i++)
                {
                    int nb = neighbors[i];
                    if (visited[nb]) continue;

                    visited[nb] = true;
                    data.CellPlateId[nb] = plateId;
                    plates[plateId].CellCount++;

                    float arcStep;
                    if (mesh.IsSpherical)
                    {
                        arcStep = (float)Math.Sqrt(Point3D.DistanceSquared(mesh.CellSites3D[cell], mesh.CellSites3D[nb]));
                    }
                    else
                    {
                        Point2D pNb = mesh.CellSites[nb];
                        double dx = pNb.X - pCur.X;
                        if (mesh.IsCylindrical)
                        {
                            if (dx > halfW) dx -= w;
                            else if (dx < -halfW) dx += w;
                        }
                        double dy = pNb.Y - pCur.Y;
                        double midLat = (((pCur.Y + pNb.Y) * 0.5) / h - 0.5) * Math.PI;
                        double cosLat = Math.Max(0.08, Math.Cos(midLat));
                        double physDx = (dx / w) * 2.0 * cosLat;
                        double physDy = dy / h;
                        arcStep = (float)Math.Sqrt(physDx * physDx + physDy * physDy);
                    }

                    float stepCost = arcStep * cellNoiseCost[nb] * pScale * (0.88f + (float)(rng.NextDouble() * 0.24));
                    heap.Push(nb, plateId, dist + stepCost);
                }
            }

            data.Plates = plates;
        }

        private static void ComputeCellPlateVelocities(WorldMapData data)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            double w = mesh.WorldWidth;
            double h = mesh.WorldHeight;

            for (int c = 0; c < numCells; c++)
            {
                int p = data.CellPlateId[c];
                if (p < 0) continue;
                TectonicPlate plate = data.Plates[p];
                EvaluateSphericalVelocity(
                    mesh.CellSites[c], w, h,
                    plate.EulerPoleX, plate.EulerPoleY, plate.EulerPoleZ, plate.AngularVelocity,
                    out double vx, out double vy);
                data.CellPlateVelX[c] = (float)vx;
                data.CellPlateVelY[c] = (float)vy;
            }
        }

        private static void EvaluateSphericalVelocity(
            Point2D pt,
            double width,
            double height,
            double poleX,
            double poleY,
            double poleZ,
            double omega,
            out double velEast,
            out double velNorth)
        {
            double lon = (pt.X / width) * Math.PI * 2.0;
            double lat = ((pt.Y / height) - 0.5) * Math.PI * 0.96;

            double cosLat = Math.Cos(lat);
            double sinLat = Math.Sin(lat);
            double cosLon = Math.Cos(lon);
            double sinLon = Math.Sin(lon);

            double rx = cosLat * cosLon;
            double ry = cosLat * sinLon;
            double rz = sinLat;

            double wx = poleX * omega;
            double wy = poleY * omega;
            double wz = poleZ * omega;

            double vx = wy * rz - wz * ry;
            double vy = wz * rx - wx * rz;
            double vz = wx * ry - wy * rx;

            velEast = vx * (-sinLon) + vy * cosLon;
            velNorth = vx * (-sinLat * cosLon) + vy * (-sinLat * sinLon) + vz * cosLat;
        }

        #endregion

        #region 2. Accreted Multi-Craton Continental Crust & Submerged Shelves

        /// <summary>
        /// Builds a continuous base crustal elevation field (<c>baseCrustField</c>) instead of a
        /// binary single-seed blob. Each continent is assembled from multiple accreted craton terranes
        /// with anisotropic elongation, domain-warped margins, and broad submerged continental shelves,
        /// allowing sea level + tectonics to carve realistic peninsulas, inland seas, and shelf islands.
        /// </summary>
        private static float[] GenerateAccretedContinentalCrust(WorldMapData data, Random rng)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            float landRatio = Clamp01(data.Config.LandToWaterRatio);
            int targetLandCells = Math.Max(10, Math.Min(numCells - 10, (int)Math.Round(numCells * landRatio)));
            int numContinents = Math.Max(1, Math.Min(data.Config.NumContinents, 16));

            // Allocate target craton cell budgets (Eurasia ~50% in a randomly chosen slot, others decreasing)
            int[] sortedBudgets = ComputeContinentBudgets(targetLandCells, numContinents, data.Config.ContinentDistribution, rng);
            int majorSlot = 0;
            if (data.Config.ContinentDistribution == ContinentDistributionMode.Eurasia ||
                data.Config.ContinentDistribution == ContinentDistributionMode.Megacontinent)
            {
                majorSlot = rng.Next(numContinents);
            }

            var budgetsBySlot = new int[numContinents];
            budgetsBySlot[majorSlot] = sortedBudgets[0];
            int rank = 1;
            for (int slot = 0; slot < numContinents; slot++)
            {
                if (slot == majorSlot) continue;
                budgetsBySlot[slot] = sortedBudgets[rank++];
            }

            // Prefer seeding continental cratons on continental-tending plates (while staying away from polar rims)
            var contPlateFilter = new bool[numCells];
            int contPlateCellCount = 0;
            for (int c = 0; c < numCells; c++)
            {
                double yNorm = mesh.CellSites[c].Y / mesh.WorldHeight;
                if (yNorm < 0.08 || yNorm > 0.92) continue;
                int p = data.CellPlateId[c];
                if (p >= 0 && data.Plates[p].IsContinental)
                {
                    contPlateFilter[c] = true;
                    contPlateCellCount++;
                }
            }

            int[] primarySeeds = PickWellSpacedSeedCells(
                mesh,
                numContinents,
                rng,
                preferredFilter: contPlateCellCount >= numContinents * 4 ? contPlateFilter : null);

            // Decompose each continent into multiple accreted craton terranes (Eurasia = 5-6 lobes, medium = 2-3, small = 1-2)
            // so continents form irregular chained super-structures with bays, peninsulas, and inland basins
            var terraneSeeds = new List<int>(numContinents * 4);
            var terraneContinent = new List<int>(numContinents * 4);
            var terraneBudget = new List<int>(numContinents * 4);
            var terraneDirX = new List<float>(numContinents * 4);
            var terraneDirY = new List<float>(numContinents * 4);

            double avgSpacing = Math.Sqrt((mesh.WorldWidth * mesh.WorldHeight) / Math.Max(1, numCells));
            double halfW = mesh.WorldWidth * 0.5;

            for (int slot = 0; slot < numContinents; slot++)
            {
                int totalBudget = budgetsBySlot[slot];
                float share = (float)totalBudget / Math.Max(1, targetLandCells);

                int lobeCount;
                if (share >= 0.35f) lobeCount = 6;       // Eurasia / supercontinent: 6 accreted cratons
                else if (share >= 0.14f) lobeCount = 3;  // Major continent: 3 cratons
                else if (share >= 0.06f) lobeCount = 2;  // Medium continent: 2 cratons
                else lobeCount = 1;

                // Chain lobes organically outward from primary seed so they weld into a complex shape
                Point2D anchor = mesh.CellSites[primarySeeds[slot]];
                double radiusEst = Math.Sqrt(totalBudget / Math.PI) * avgSpacing;
                double chainAngle = rng.NextDouble() * Math.PI * 2.0;

                int remainingBudget = totalBudget;
                for (int l = 0; l < lobeCount; l++)
                {
                    int lobeCells = (l == lobeCount - 1)
                        ? Math.Max(1, remainingBudget)
                        : Math.Max(1, (int)Math.Round(remainingBudget * (0.38 + rng.NextDouble() * 0.22) / (lobeCount - l) * 1.4));
                    lobeCells = Math.Min(lobeCells, remainingBudget);
                    remainingBudget = Math.Max(1, remainingBudget - lobeCells);

                    int seedCell;
                    if (l == 0)
                    {
                        seedCell = primarySeeds[slot];
                    }
                    else
                    {
                        // Step along a wandering geological chain (creates peninsulas, subcontinents like India/Arabia/Europe)
                        chainAngle += (rng.NextDouble() - 0.5) * 1.65;
                        double stepDist = radiusEst * (0.48 + rng.NextDouble() * 0.42);
                        double lx = anchor.X + Math.Cos(chainAngle) * stepDist;
                        double ly = Math.Max(mesh.WorldHeight * 0.08, Math.Min(mesh.WorldHeight * 0.92, anchor.Y + Math.Sin(chainAngle) * stepDist * 0.72));
                        if (mesh.IsCylindrical)
                        {
                            lx %= mesh.WorldWidth;
                            if (lx < 0.0) lx += mesh.WorldWidth;
                        }
                        else
                        {
                            lx = Math.Max(mesh.WorldWidth * 0.04, Math.Min(mesh.WorldWidth * 0.96, lx));
                        }
                        seedCell = mesh.FindNearestCell(new Point2D(lx, ly), primarySeeds[slot]);
                        // Drift anchor partway so subsequent lobes branch organically rather than clustering on one point
                        if (l % 2 == 1) anchor = mesh.CellSites[seedCell];
                    }

                    double elongAngle = rng.NextDouble() * Math.PI * 2.0;
                    terraneSeeds.Add(seedCell);
                    terraneContinent.Add(slot + 1);
                    terraneBudget.Add(lobeCells);
                    terraneDirX.Add((float)Math.Cos(elongAngle));
                    terraneDirY.Add((float)Math.Sin(elongAngle));
                }
            }

            // Precompute coherent domain-warped growth resistance field so craton edges are naturally indented & fractal
            int crustWarpSeed = data.Config.Seed + 997;
            var cellGrowthField = new float[numCells];
            for (int c = 0; c < numCells; c++)
            {
                Point2D pt = mesh.CellSites[c];
                float fbm = PeriodicDomainWarpedFbm(pt.X, pt.Y, mesh.WorldWidth, mesh.WorldHeight, crustWarpSeed, octaves: 4, warpAmp: 0.06);
                cellGrowthField[c] = fbm;
            }

            // Grow accreted continental crust cores via anisotropic domain-warped priority flood fill
            int numTerranes = terraneSeeds.Count;
            var ownerTerrane = new int[numCells];
            var crustDistanceCost = new float[numCells];
            for (int i = 0; i < numCells; i++)
            {
                ownerTerrane[i] = -1;
                crustDistanceCost[i] = float.PositiveInfinity;
            }

            var terraneCount = new int[numTerranes];
            var terranePlate = new int[numTerranes];
            var heap = new MinFloatHeap(numCells * 2);
            Span<int> neighbors = stackalloc int[64];
            Span<int> nb2 = stackalloc int[32];

            for (int t = 0; t < numTerranes; t++)
            {
                int seed = terraneSeeds[t];
                terranePlate[t] = data.CellPlateId[seed];
                if (ownerTerrane[seed] != -1) continue;
                ownerTerrane[seed] = t;
                crustDistanceCost[seed] = 0f;
                terraneCount[t] = 1;
                heap.Push(seed, t, 0f);
            }

            float plateBias = Clamp01(data.Config.PlateCohesionBias);
            float roughness = Clamp01(data.Config.CoastlineRoughness);

            // Grow continental crust to ~1.06x target land, with a 1-ring narrow-strait guard between
            // distinct continents so continents don't accidentally fuse into one giant blob unless tectonics weld them
            while (heap.Count > 0)
            {
                heap.Pop(out int cell, out int tIdx, out float cost);
                int maxBudget = (int)Math.Ceiling(terraneBudget[tIdx] * 1.06f);
                if (terraneCount[tIdx] >= maxBudget) continue;

                Point2D cellPt = mesh.CellSites[cell];
                float dirX = terraneDirX[tIdx];
                float dirY = terraneDirY[tIdx];
                int myCont = terraneContinent[tIdx];

                int nCount = mesh.GetCellNeighbors(cell, neighbors);
                int limit = Math.Min(nCount, neighbors.Length);

                for (int i = 0; i < limit; i++)
                {
                    int nb = neighbors[i];
                    if (ownerTerrane[nb] != -1) continue;
                    if (terraneCount[tIdx] >= maxBudget) break;

                    // Discourage fusing straight into North/South map rim
                    if (mesh.CellIsBoundary[nb] && rng.NextDouble() < 0.85) continue;

                    // Keep distinct continents separated by at least a narrow sea channel
                    bool touchesOtherContinent = false;
                    int n2Count = mesh.GetCellNeighbors(nb, nb2);
                    int n2Lim = Math.Min(n2Count, nb2.Length);
                    for (int k = 0; k < n2Lim; k++)
                    {
                        int otherT = ownerTerrane[nb2[k]];
                        if (otherT != -1 && terraneContinent[otherT] != myCont)
                        {
                            touchesOtherContinent = true;
                            break;
                        }
                    }
                    if (touchesOtherContinent) continue;

                    Point2D nbPt = mesh.CellSites[nb];
                    double dx = nbPt.X - cellPt.X;
                    if (mesh.IsCylindrical)
                    {
                        if (dx > halfW) dx -= mesh.WorldWidth;
                        else if (dx < -halfW) dx += mesh.WorldWidth;
                    }
                    double dy = nbPt.Y - cellPt.Y;
                    double len = Math.Sqrt(dx * dx + dy * dy);
                    float alignment = len > 1e-6 ? Math.Abs((float)((dx * dirX + dy * dirY) / len)) : 0.5f;

                    // Anisotropic stretch along terrane's principal axis + strong coherent domain-warped fBM cost
                    float anisoCost = 1.40f - 0.72f * alignment;
                    float noiseCost = Lerp(0.55f, 0.14f + (1.0f - cellGrowthField[nb]) * 2.40f, roughness);
                    float step = anisoCost * noiseCost;

                    int nbPlate = data.CellPlateId[nb];
                    if (nbPlate != terranePlate[tIdx])
                        step += plateBias * 1.05f;
                    if (nbPlate >= 0 && !data.Plates[nbPlate].IsContinental)
                        step += plateBias * 0.75f;

                    ownerTerrane[nb] = tIdx;
                    terraneCount[tIdx]++;
                    float nextCost = cost + Math.Max(0.04f, step);
                    crustDistanceCost[nb] = nextCost;
                    heap.Push(nb, tIdx, nextCost);
                }
            }

            // Compute smooth distance-from-craton-edge to build a realistic continuous crust thickness profile:
            // Craton core (+0.26..+0.38) -> platform (+0.04..+0.24) -> submerged continental shelf (-0.02..-0.22) -> deep ocean (-0.52..-0.78)
            var cratonCoreMask = new bool[numCells];
            for (int c = 0; c < numCells; c++)
                cratonCoreMask[c] = ownerTerrane[c] != -1;

            int shelfRings = Math.Max(3, (int)Math.Round(Math.Sqrt(numCells / 1500.0) * 1.35));
            var shelfRingDist = ComputeSignedRingDistance(mesh, cratonCoreMask, maxOutwardRings: shelfRings * 2 + 4);

            var baseCrustField = new float[numCells];
            var plateContCounts = new int[data.NumPlates];
            int shelfWaveSeed = data.Config.Seed + 2027;
            int shelfWidthSeed = data.Config.Seed + 6421;

            for (int c = 0; c < numCells; c++)
            {
                int ring = shelfRingDist[c];
                float elev;

                if (ring > 0)
                {
                    // Inside continental platform: gentle cratonic shield profile
                    float inwardT = Math.Min(1.0f, (float)ring / Math.Max(4.0f, shelfRings * 2.2f));
                    elev = 0.04f + 0.22f * (float)Math.Sqrt(inwardT);
                    data.CellCrustType[c] = CrustType.Continental;
                }
                else
                {
                    int outDist = -ring;
                    Point2D pt = mesh.CellSites[c];
                    // Domain-warped 3D spherical modulation varies shelf width organically (wide shallow bays vs steep narrow margins)
                    float widthNoise = PeriodicDomainWarpedFbm(pt.X, pt.Y, mesh.WorldWidth, mesh.WorldHeight, shelfWidthSeed, octaves: 3, warpAmp: 0.05);
                    float localShelfWidth = Math.Max(1.6f, shelfRings * (0.28f + widthNoise * 1.22f));

                    if (outDist <= localShelfWidth)
                    {
                        // Organic shallow continental shelf with 3D spherical banks & submerged ridges
                        float shelfT = (float)outDist / (localShelfWidth + 0.5f);
                        float smoothT = shelfT * shelfT * (3f - 2f * shelfT);
                        float majorShelfRidge = (float)SphericalValueNoise(pt.X, pt.Y, mesh.WorldWidth, mesh.WorldHeight, freq: 6.5, shelfWaveSeed);
                        float fineShelfRidge = (float)SphericalValueNoise(pt.X, pt.Y, mesh.WorldWidth, mesh.WorldHeight, freq: 14.0, shelfWaveSeed + 71);
                        float ridge = majorShelfRidge * 0.65f + fineShelfRidge * 0.35f;
                        float straitDip = (outDist <= 2) ? -0.04f : 0.015f;
                        elev = -0.01f - 0.20f * smoothT + straitDip + (ridge - 0.45f) * 0.30f;
                        data.CellCrustType[c] = CrustType.Continental;
                    }
                    else
                    {
                        // Smooth continuous continental slope dropping into abyssal basaltic seafloor (no abrupt ring cliff!)
                        float slopeSpan = Math.Max(2.5f, localShelfWidth * 0.75f + 2.0f);
                        float slopeT = Math.Min(1.0f, (outDist - localShelfWidth) / slopeSpan);
                        float smoothSlope = slopeT * slopeT * (3f - 2f * slopeT);
                        float abyssalVar = (float)SphericalValueNoise(pt.X, pt.Y, mesh.WorldWidth, mesh.WorldHeight, freq: 4.5, shelfWaveSeed + 193);
                        elev = -0.21f - 0.44f * smoothSlope + (abyssalVar - 0.5f) * 0.12f;
                        data.CellCrustType[c] = CrustType.Oceanic;
                    }
                }

                baseCrustField[c] = elev;
                int p = data.CellPlateId[c];
                if (data.CellCrustType[c] == CrustType.Continental && p >= 0)
                    plateContCounts[p]++;
            }

            // Update plate metadata with true per-cell continental crust fraction
            for (int p = 0; p < data.NumPlates; p++)
            {
                var plate = data.Plates[p];
                plate.ContinentalCellFraction = plate.CellCount > 0 ? (float)plateContCounts[p] / plate.CellCount : 0f;
                plate.DominantCrust = plate.ContinentalCellFraction >= 0.30f ? CrustType.Continental : CrustType.Oceanic;
                data.Plates[p] = plate;
            }

            return baseCrustField;
        }

        private static int[] ComputeSignedRingDistance(DualMesh.DualMesh mesh, bool[] insideMask, int maxOutwardRings)
        {
            int numCells = mesh.NumCells;
            var dist = new int[numCells];
            var visited = new bool[numCells];
            var queue = new Queue<int>(numCells);
            Span<int> neighbors = stackalloc int[64];

            // Seed boundary cells on both sides of the craton margin
            for (int e = 0; e < mesh.NumEdges; e++)
            {
                mesh.GetEdgeCells(e, out int cA, out int cB);
                if (insideMask[cA] == insideMask[cB]) continue;

                if (!visited[cA])
                {
                    visited[cA] = true;
                    dist[cA] = insideMask[cA] ? 1 : -1;
                    queue.Enqueue(cA);
                }
                if (!visited[cB])
                {
                    visited[cB] = true;
                    dist[cB] = insideMask[cB] ? 1 : -1;
                    queue.Enqueue(cB);
                }
            }

            while (queue.Count > 0)
            {
                int cell = queue.Dequeue();
                bool isIn = insideMask[cell];
                int cur = dist[cell];
                if (!isIn && -cur >= maxOutwardRings) continue;

                int next = isIn ? cur + 1 : cur - 1;
                int nCount = mesh.GetCellNeighbors(cell, neighbors);
                int limit = Math.Min(nCount, neighbors.Length);
                for (int i = 0; i < limit; i++)
                {
                    int nb = neighbors[i];
                    if (visited[nb] || insideMask[nb] != isIn) continue;
                    visited[nb] = true;
                    dist[nb] = next;
                    queue.Enqueue(nb);
                }
            }

            for (int c = 0; c < numCells; c++)
            {
                if (!visited[c])
                    dist[c] = insideMask[c] ? 16 : -(maxOutwardRings + 2);
            }

            return dist;
        }

        private static int[] ComputeContinentBudgets(int totalLand, int numContinents, ContinentDistributionMode mode, Random rng)
        {
            var budgets = new int[numContinents];
            if (numContinents == 1)
            {
                budgets[0] = totalLand;
                return budgets;
            }

            var weights = new double[numContinents];
            switch (mode)
            {
                case ContinentDistributionMode.Megacontinent:
                    weights[0] = 0.72;
                    {
                        double rem = 0.28;
                        for (int i = 1; i < numContinents; i++)
                        {
                            double frac = (i == numContinents - 1) ? 1.0 : 0.55;
                            weights[i] = rem * frac;
                            rem -= weights[i];
                        }
                    }
                    break;

                case ContinentDistributionMode.Eurasia:
                    // Eurasia = ~50% of total landmass; remaining continents strictly decreasing
                    weights[0] = 0.50;
                    {
                        double rem = 0.50;
                        double decay = 0.34;
                        for (int i = 1; i < numContinents; i++)
                        {
                            if (i == numContinents - 1)
                            {
                                weights[i] = rem;
                            }
                            else
                            {
                                double jitter = 0.94 + rng.NextDouble() * 0.12;
                                double share = rem * Math.Min(0.65, decay * jitter);
                                weights[i] = share;
                                rem -= share;
                                decay = Math.Min(0.60, decay * 1.08);
                            }
                        }
                        Array.Sort(weights, 1, numContinents - 1);
                        Array.Reverse(weights, 1, numContinents - 1);
                    }
                    break;

                case ContinentDistributionMode.Archipelago:
                    for (int i = 0; i < numContinents; i++)
                        weights[i] = 0.45 + rng.NextDouble() * 1.15;
                    Array.Sort(weights);
                    Array.Reverse(weights);
                    break;

                case ContinentDistributionMode.Balanced:
                default:
                    for (int i = 0; i < numContinents; i++)
                        weights[i] = 0.88 + rng.NextDouble() * 0.24;
                    Array.Sort(weights);
                    Array.Reverse(weights);
                    break;
            }

            double sum = 0.0;
            for (int i = 0; i < numContinents; i++) sum += weights[i];

            int assigned = 0;
            for (int i = 0; i < numContinents; i++)
            {
                budgets[i] = Math.Max(1, (int)Math.Floor((weights[i] / sum) * totalLand));
                assigned += budgets[i];
            }
            budgets[0] = Math.Max(1, budgets[0] + (totalLand - assigned));
            return budgets;
        }

        #endregion

        #region 3. Crust-Aware Plate Boundary Classification

        private static void ClassifyPlateBoundaries(WorldMapData data, float[] baseCrustField)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numEdges = mesh.NumEdges;
            double halfW = mesh.WorldWidth * 0.5;

            for (int edgeId = 0; edgeId < numEdges; edgeId++)
            {
                mesh.GetEdgeCells(edgeId, out int cA, out int cB);
                int pA = data.CellPlateId[cA];
                int pB = data.CellPlateId[cB];

                if (pA == pB || pA < 0 || pB < 0)
                {
                    data.EdgePlateBoundary[edgeId] = PlateBoundaryType.None;
                    data.EdgeBoundaryStress[edgeId] = 0f;
                    data.EdgeOverridingCell[edgeId] = -1;
                    continue;
                }

                Point2D posA = mesh.CellSites[cA];
                Point2D posB = mesh.CellSites[cB];
                double dx = posB.X - posA.X;
                if (mesh.IsCylindrical)
                {
                    if (dx > halfW) dx -= mesh.WorldWidth;
                    else if (dx < -halfW) dx += mesh.WorldWidth;
                }
                double dy = posB.Y - posA.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1e-9) continue;

                double nx = dx / len;
                double ny = dy / len;

                double rvx = data.CellPlateVelX[cA] - data.CellPlateVelX[cB];
                double rvy = data.CellPlateVelY[cA] - data.CellPlateVelY[cB];

                double convergence = rvx * nx + rvy * ny;
                double shear = Math.Abs(rvx * ny - rvy * nx);

                data.EdgeBoundaryStress[edgeId] = (float)convergence;
                data.EdgeOverridingCell[edgeId] = -1;

                // Treat deep submerged outer-shelf margins on dominantly oceanic plates as subducting oceanic lithosphere
                // so Andes/Cascades-style coastal subduction zones aren't misclassified as Cont-Cont collision!
                bool coreContA = data.CellCrustType[cA] == CrustType.Continental &&
                                 (baseCrustField[cA] > -0.02f || data.Plates[pA].DominantCrust == CrustType.Continental);
                bool coreContB = data.CellCrustType[cB] == CrustType.Continental &&
                                 (baseCrustField[cB] > -0.02f || data.Plates[pB].DominantCrust == CrustType.Continental);

                if (convergence > 0.14 && convergence >= shear * 0.48)
                {
                    if (coreContA && coreContB)
                    {
                        data.EdgePlateBoundary[edgeId] = PlateBoundaryType.ConvergentCollision;
                    }
                    else if (coreContA != coreContB)
                    {
                        data.EdgePlateBoundary[edgeId] = PlateBoundaryType.ConvergentSubduction;
                        // Buoyant continental crust always overrides dense subducting oceanic lithosphere
                        data.EdgeOverridingCell[edgeId] = coreContA ? cA : cB;
                    }
                    else
                    {
                        data.EdgePlateBoundary[edgeId] = PlateBoundaryType.ConvergentOceanicArc;
                        // Slower/younger oceanic plate overrides the faster/denser subducting slab
                        bool aOverriding = data.Plates[pA].Speed <= data.Plates[pB].Speed;
                        data.EdgeOverridingCell[edgeId] = aOverriding ? cA : cB;
                    }
                }
                else if (convergence < -0.15 && -convergence >= shear * 0.50)
                {
                    data.EdgePlateBoundary[edgeId] = (coreContA && coreContB)
                        ? PlateBoundaryType.DivergentRift
                        : PlateBoundaryType.DivergentRidge;
                }
                else
                {
                    data.EdgePlateBoundary[edgeId] = PlateBoundaryType.Transform;
                }
            }
        }

        #endregion

        #region 4. Multi-Epoch Coarse Paleo-Tectonic Ancient Orogeny (Urals / Appalachians / Shelf Ridges)

        private static void GenerateAncientOrogeny(WorldMapData data, Random rng, IDelaunayTriangulator triangulator)
        {
            int epochs = Math.Max(0, Math.Min(4, data.Config.AncientOrogenyEpochs));
            if (epochs == 0 || data.Config.AncientOrogenyStrength <= 0.001f)
                return;

            DualMesh.DualMesh fineMesh = data.Mesh;
            int numFineCells = fineMesh.NumCells;
            int coarseTarget = Math.Max(220, Math.Min(750, numFineCells / 12));
            var coarseTri = triangulator ?? new DelaunatorTriangulator();
            Span<int> neighbors = stackalloc int[64];

            for (int epoch = 0; epoch < epochs; epoch++)
            {
                int epochSeed = data.Config.Seed + 4999 * (epoch + 1);
                var epochRng = new Random(epochSeed);
                float epochWeight = 1.0f / (1.0f + 0.45f * epoch);

                Point2D[] coarseSites = SiteDistributor.JitteredGrid(
                    coarseTarget,
                    fineMesh.WorldWidth,
                    fineMesh.WorldHeight,
                    jitter: 0.78,
                    seed: epochSeed,
                    cylindricalX: fineMesh.IsCylindrical,
                    includePoleRows: true);

                var coarseOpts = new DualMeshBuildOptions
                {
                    WorldWidth = fineMesh.WorldWidth,
                    WorldHeight = fineMesh.WorldHeight,
                    CylindricalWrapX = fineMesh.IsCylindrical,
                    LloydRelaxationIterations = 0,
                    VertexMode = DualVertexMode.BarycentricCentroid
                };
                DualMesh.DualMesh coarseMesh = DualMeshBuilder.Build(coarseSites, coarseOpts, coarseTri);

                int coarsePlates = Math.Max(6, Math.Min(12, data.Config.NumTectonicPlates - 2));
                var coarseCfg = data.Config;
                coarseCfg.Seed = epochSeed;
                coarseCfg.NumTectonicPlates = coarsePlates;

                var coarseData = new WorldMapData(coarseMesh, coarseCfg);
                GenerateHierarchicalTectonicPlates(coarseData, epochRng);
                ComputeCellPlateVelocities(coarseData);

                double halfW = fineMesh.WorldWidth * 0.5;
                int hintCell = 0;

                for (int e = 0; e < coarseMesh.NumEdges; e++)
                {
                    coarseMesh.GetEdgeCells(e, out int cA, out int cB);
                    int pA = coarseData.CellPlateId[cA];
                    int pB = coarseData.CellPlateId[cB];
                    if (pA == pB || pA < 0 || pB < 0) continue;

                    Point2D posA = coarseMesh.CellSites[cA];
                    Point2D posB = coarseMesh.CellSites[cB];
                    double dx = posB.X - posA.X;
                    if (coarseMesh.IsCylindrical)
                    {
                        if (dx > halfW) dx -= fineMesh.WorldWidth;
                        else if (dx < -halfW) dx += fineMesh.WorldWidth;
                    }
                    double dy = posB.Y - posA.Y;
                    double len = Math.Sqrt(dx * dx + dy * dy);
                    if (len < 1e-9) continue;

                    double nx = dx / len;
                    double ny = dy / len;
                    double rvx = coarseData.CellPlateVelX[cA] - coarseData.CellPlateVelX[cB];
                    double rvy = coarseData.CellPlateVelY[cA] - coarseData.CellPlateVelY[cB];
                    double convergence = rvx * nx + rvy * ny;
                    if (convergence < 0.35) continue;

                    coarseMesh.GetEdgeTriangles(e, out int tA, out int tB);
                    if (tB < 0) continue;

                    Point2D vA = coarseMesh.TriangleCentroids[tA];
                    Point2D vB = coarseMesh.TriangleCentroids[tB];
                    double sdx = vB.X - vA.X;
                    if (coarseMesh.IsCylindrical)
                    {
                        if (sdx > halfW) sdx -= fineMesh.WorldWidth;
                        else if (sdx < -halfW) sdx += fineMesh.WorldWidth;
                    }
                    double sdy = vB.Y - vA.Y;
                    double segLen = Math.Sqrt(sdx * sdx + sdy * sdy);
                    double fineSpacing = Math.Sqrt((fineMesh.WorldWidth * fineMesh.WorldHeight) / Math.Max(1, numFineCells));
                    int steps = Math.Max(2, Math.Min(32, (int)Math.Ceiling(segLen / Math.Max(1.0, fineSpacing * 0.85))));

                    float intensity = Math.Min(1.0f, (float)convergence * 0.85f) * epochWeight;
                    int prevFine = -1;

                    for (int s = 0; s <= steps; s++)
                    {
                        double t = (double)s / steps;
                        double sx = vA.X + sdx * t;
                        double sy = Math.Max(0.0, Math.Min(fineMesh.WorldHeight, vA.Y + sdy * t));
                        if (fineMesh.IsCylindrical)
                        {
                            sx %= fineMesh.WorldWidth;
                            if (sx < 0.0) sx += fineMesh.WorldWidth;
                        }

                        int fineCell = fineMesh.FindNearestCell(new Point2D(sx, sy), hintCell);
                        hintCell = fineCell;

                        // Ancient orogeny survives on continental crust (including shelves -> Caledonide/UK-like shelf islands!)
                        if (data.CellCrustType[fineCell] == CrustType.Continental)
                        {
                            if (intensity > data.CellAncientOrogeny[fineCell])
                                data.CellAncientOrogeny[fineCell] = intensity;

                            if (prevFine >= 0 && prevFine != fineCell)
                            {
                                int nCount = fineMesh.GetCellOutgoingHalfEdges(prevFine, neighbors);
                                int limit = Math.Min(nCount, neighbors.Length);
                                for (int k = 0; k < limit; k++)
                                {
                                    int he = neighbors[k];
                                    if (fineMesh.DestCell(he) == fineCell)
                                    {
                                        data.EdgeIsAncientSuture[fineMesh.EdgeOfHalfEdge(he)] = true;
                                        break;
                                    }
                                }
                            }
                            prevFine = fineCell;
                        }
                        else
                        {
                            prevFine = -1;
                        }
                    }
                }
            }

            int erodePasses = Math.Max(3, Math.Min(7, (int)Math.Round(Math.Sqrt(numFineCells / 2500.0) * 2.5)));
            var nextBuf = new float[numFineCells];
            Array.Copy(data.CellAncientOrogeny, nextBuf, numFineCells);

            for (int pass = 0; pass < erodePasses; pass++)
            {
                for (int c = 0; c < numFineCells; c++)
                {
                    float cur = data.CellAncientOrogeny[c];
                    if (cur < 0.05f) continue;

                    float spread = cur * 0.68f;
                    int nCount = fineMesh.GetCellNeighbors(c, neighbors);
                    int limit = Math.Min(nCount, neighbors.Length);
                    for (int i = 0; i < limit; i++)
                    {
                        int nb = neighbors[i];
                        if (data.CellCrustType[nb] != CrustType.Continental) continue;
                        if (spread > nextBuf[nb]) nextBuf[nb] = spread;
                    }
                }
                Array.Copy(nextBuf, data.CellAncientOrogeny, numFineCells);
            }
        }

        #endregion

        #region 5. Mantle Plume Hotspots & Volcanic Island Chains (Hawaii / Iceland / Canaries)

        private static void GenerateHotspots(WorldMapData data, Random rng)
        {
            int count = Math.Max(0, Math.Min(32, data.Config.NumHotspots));
            if (count == 0)
            {
                data.Hotspots = Array.Empty<HotspotTrack>();
                return;
            }

            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            double avgSpacing = Math.Sqrt((mesh.WorldWidth * mesh.WorldHeight) / Math.Max(1, numCells));

            var interiorFilter = new bool[numCells];
            for (int c = 0; c < numCells; c++)
            {
                double yNorm = mesh.CellSites[c].Y / mesh.WorldHeight;
                interiorFilter[c] = !mesh.CellIsBoundary[c] && yNorm > 0.10 && yNorm < 0.90;
            }

            int[] plumeCells = PickWellSpacedSeedCells(mesh, count, rng, interiorFilter);
            var tracks = new HotspotTrack[count];
            Span<int> neighbors = stackalloc int[64];

            int chainSteps = 11;
            double stepDist = Math.Max(avgSpacing * 1.4, mesh.WorldWidth * 0.011);
            int shieldRings = Math.Max(1, (int)Math.Round(Math.Sqrt(numCells / 12000.0)));

            for (int h = 0; h < count; h++)
            {
                int plumeCell = plumeCells[h];
                Point2D curPos = mesh.CellSites[plumeCell];
                int plateId = data.CellPlateId[plumeCell];

                var trackCells = new List<int>(chainSteps + 1);
                var trackPositions = new List<Point2D>(chainSteps + 1);
                int curCell = plumeCell;

                for (int s = 0; s <= chainSteps; s++)
                {
                    if (curCell < 0 || curCell >= numCells) break;
                    if (s > 0 && data.CellPlateId[curCell] != plateId) break;

                    if (trackCells.Count == 0 || trackCells[trackCells.Count - 1] != curCell)
                    {
                        trackCells.Add(curCell);
                        trackPositions.Add(curPos);

                        // Active plume head & young islands rise steeply above ocean floor; older seamounts subside
                        float ageDecay = (float)Math.Exp(-s * 0.22);
                        // Discrete pulse modulation so chains break into distinct islands (like the Hawaiian archipelago)
                        float pulse = (s == 0) ? 1.0f : (0.72f + 0.28f * (float)Math.Sin(s * 1.9 + h));
                        float peak = ageDecay * pulse;

                        if (peak > data.CellHotspotIntensity[curCell])
                            data.CellHotspotIntensity[curCell] = peak;

                        int nCount = mesh.GetCellNeighbors(curCell, neighbors);
                        int limit = Math.Min(nCount, neighbors.Length);
                        float flank = peak * (shieldRings > 1 ? 0.65f : 0.48f);
                        for (int k = 0; k < limit; k++)
                        {
                            int nb = neighbors[k];
                            if (flank > data.CellHotspotIntensity[nb])
                                data.CellHotspotIntensity[nb] = flank;
                        }
                    }

                    double vx = data.CellPlateVelX[curCell];
                    double vy = data.CellPlateVelY[curCell];
                    double vLen = Math.Sqrt(vx * vx + vy * vy);
                    if (vLen < 1e-4) break;

                    double nx = curPos.X + (vx / vLen) * stepDist;
                    double ny = curPos.Y + (vy / vLen) * stepDist;
                    if (ny <= mesh.WorldHeight * 0.03 || ny >= mesh.WorldHeight * 0.97) break;

                    if (mesh.IsCylindrical)
                    {
                        nx %= mesh.WorldWidth;
                        if (nx < 0.0) nx += mesh.WorldWidth;
                    }
                    else if (nx < 0.0 || nx > mesh.WorldWidth)
                    {
                        break;
                    }

                    curPos = new Point2D(nx, ny);
                    curCell = mesh.FindNearestCell(curPos, curCell);
                }

                tracks[h] = new HotspotTrack
                {
                    Id = h,
                    PlumeCell = plumeCell,
                    PlumePosition = mesh.CellSites[plumeCell],
                    PlateId = plateId,
                    IsOceanic = data.CellCrustType[plumeCell] == CrustType.Oceanic,
                    TrackCells = trackCells.ToArray(),
                    TrackPositions = trackPositions.ToArray()
                };
            }

            data.Hotspots = tracks;

            // Secondary Intraplate Oceanic Volcanic Swells (Bermuda, Canary Islands, Cape Verde, Madeira, Reunion, Mauritius):
            // Compact deep-ocean volcanic swells scattered across pelagic basins (breaching as isolated islands & atoll banks).
            float arcDial = Clamp01(data.Config.IslandArcStrength);
            int swellCount = Math.Max(4, (int)Math.Round((8 + arcDial * 12) * Math.Max(0.5f, 1.0f - data.Config.LandToWaterRatio)));
            var deepOceanFilter = new bool[numCells];
            int oceanCandidates = 0;
            for (int c = 0; c < numCells; c++)
            {
                double yNorm = mesh.CellSites[c].Y / mesh.WorldHeight;
                if (!mesh.CellIsBoundary[c] && yNorm > 0.14 && yNorm < 0.86 &&
                    data.CellCrustType[c] == CrustType.Oceanic && data.CellHotspotIntensity[c] < 0.20f)
                {
                    deepOceanFilter[c] = true;
                    oceanCandidates++;
                }
            }

            if (oceanCandidates >= swellCount * 4)
            {
                int[] swellSeeds = PickWellSpacedSeedCells(mesh, swellCount, rng, deepOceanFilter);
                for (int i = 0; i < swellSeeds.Length; i++)
                {
                    int sc = swellSeeds[i];
                    // ~60% breach sea level cleanly (Bermuda/Canaries/Cape Verde), ~40% form shallow atoll seamount banks
                    float peak = 0.56f + (float)(rng.NextDouble() * 0.40);
                    if (peak > data.CellHotspotIntensity[sc])
                        data.CellHotspotIntensity[sc] = peak;

                    // Occasional 2-3 island mini-cluster (like Canary / Cape Verde / Azores clusters)
                    int nc = mesh.GetCellNeighbors(sc, neighbors);
                    int lim = Math.Min(nc, neighbors.Length);
                    int clusterNeighbor = rng.Next(Math.Max(1, lim));
                    for (int k = 0; k < lim; k++)
                    {
                        int nb = neighbors[k];
                        if (data.CellCrustType[nb] != CrustType.Oceanic) continue;
                        float flank = (k == clusterNeighbor && rng.NextDouble() < 0.55) ? peak * 0.84f : peak * 0.52f;
                        if (flank > data.CellHotspotIntensity[nb])
                            data.CellHotspotIntensity[nb] = flank;
                    }
                }
            }
        }

        #endregion

        #region 6. Continuous Crustal Heightfield + Tectonic Islands + Exact Sea-Level Solve

        private static void GenerateContinuousElevationAndSliceSeaLevel(WorldMapData data, float[] baseCrustField)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            int numEdges = mesh.NumEdges;

            float mountainScale = data.Config.PlateBoundaryMountainStrength;
            float arcScale = Clamp01(data.Config.IslandArcStrength);
            float roughness = Clamp01(data.Config.CoastlineRoughness);
            float ancientScale = data.Config.AncientOrogenyStrength;
            float noiseAmp = data.Config.ElevationNoiseAmplitude;

            var tectonicDelta = new float[numCells];
            var arcSeeds = new float[numCells];
            var riftAxisDepth = new float[numCells];
            var backArcSeeds = new float[numCells];
            var ridgeIslandSeeds = new float[numCells];
            Span<int> neighbors = stackalloc int[64];
            int arcNoiseSeed = data.Config.Seed + 12347;
            int backArcSeed = data.Config.Seed + 24781;
            int ridgeIslandSeed = data.Config.Seed + 39113;

            // Identify connected proto-continents & per-plate cell shares BEFORE boundary physics so continental
            // rifts can distinguish bisecting a major continent (kept as terrestrial rift valley + rift lakes)
            // from calving off a smaller outer flank/peninsula (< 22% of the continent, like Madagascar / Baja / NZ).
            int numPlates = Math.Max(1, data.NumPlates);
            var protoContId = new int[numCells];
            var protoContSizes = new List<int> { 0 };
            var protoQ = new Queue<int>(1024);
            for (int c = 0; c < numCells; c++)
            {
                if (protoContId[c] != 0 || baseCrustField[c] < 0.03f) continue;
                int cid = protoContSizes.Count;
                int size = 0;
                protoContId[c] = cid;
                protoQ.Enqueue(c);
                while (protoQ.Count > 0)
                {
                    int cur = protoQ.Dequeue();
                    size++;
                    int nc = mesh.GetCellNeighbors(cur, neighbors);
                    int lim = Math.Min(nc, neighbors.Length);
                    for (int i = 0; i < lim; i++)
                    {
                        int nb = neighbors[i];
                        if (protoContId[nb] == 0 && baseCrustField[nb] >= 0.03f)
                        {
                            protoContId[nb] = cid;
                            protoQ.Enqueue(nb);
                        }
                    }
                }
                protoContSizes.Add(size);
            }

            var protoContPlateCounts = new int[protoContSizes.Count * numPlates];
            for (int c = 0; c < numCells; c++)
            {
                int cid = protoContId[c];
                int pid = data.CellPlateId[c];
                if (cid > 0 && pid >= 0 && pid < numPlates)
                    protoContPlateCounts[cid * numPlates + pid]++;
            }

            for (int edgeId = 0; edgeId < numEdges; edgeId++)
            {
                PlateBoundaryType bType = data.EdgePlateBoundary[edgeId];
                if (bType == PlateBoundaryType.None) continue;

                mesh.GetEdgeCells(edgeId, out int cA, out int cB);
                float stress = Math.Min(1.5f, Math.Abs(data.EdgeBoundaryStress[edgeId]));

                int pA = data.CellPlateId[cA];
                int pB = data.CellPlateId[cB];
                bool microInvolved = (pA >= 0 && data.Plates[pA].SizeTier == PlateSizeTier.Microplate) ||
                                     (pB >= 0 && data.Plates[pB].SizeTier == PlateSizeTier.Microplate);

                float deltaA = 0f;
                float deltaB = 0f;

                switch (bType)
                {
                    case PlateBoundaryType.ConvergentCollision:
                        // Cont-Cont collision (Himalayas/Alps) or microplate shelf compression (Sicily/Crete/Corsica)
                        deltaA = stress * (microInvolved ? 0.82f : 0.96f);
                        deltaB = stress * (microInvolved ? 0.82f : 0.96f);
                        break;

                    case PlateBoundaryType.ConvergentSubduction:
                    {
                        // Ocean-Cont subduction: produces BOTH Andes-style coastal cordilleras AND (where trench rollback
                        // opens a back-arc basin) Japan / Kuril / Ryukyu detached island arcs separated by a marginal sea!
                        bool aOverriding = data.EdgeOverridingCell[edgeId] == cA ||
                            (data.EdgeOverridingCell[edgeId] < 0 && data.CellCrustType[cA] == CrustType.Continental);
                        int overrideCell = aOverriding ? cA : cB;
                        int subductCell = aOverriding ? cB : cA;

                        if (aOverriding)
                        {
                            deltaA = stress * 0.88f;
                            deltaB = -stress * 0.58f;
                        }
                        else
                        {
                            deltaA = -stress * 0.58f;
                            deltaB = stress * 0.88f;
                        }

                        // Coherent low-frequency rollback zone: detaches Japan/Philippines-like arcs via back-arc sea rifting
                        if (arcScale > 0.25f)
                        {
                            Point2D ovPt = mesh.CellSites[overrideCell];
                            float rollback = (float)SphericalValueNoise(ovPt.X, ovPt.Y, mesh.WorldWidth, mesh.WorldHeight, freq: 3.2, backArcSeed);
                            if (rollback > (microInvolved ? 0.44f : 0.55f))
                            {
                                float baStrength = Clamp01((rollback - 0.44f) / 0.48f) * arcScale;
                                if (baStrength > backArcSeeds[overrideCell])
                                    backArcSeeds[overrideCell] = baStrength;
                                // Keep the detached volcanic arc front itself boldly uplifted
                                float frontArc = Math.Max(0.55f, stress) * arcScale * 0.95f;
                                if (frontArc > arcSeeds[overrideCell]) arcSeeds[overrideCell] = frontArc;
                            }
                        }
                        break;
                    }

                    case PlateBoundaryType.ConvergentOceanicArc:
                    {
                        // Ocean-Ocean subduction (Japan / Indonesia / Philippines / New Guinea / Aleutians / Antilles):
                        // Deep trench on subducting side, multi-scale volcanic island arc & complex clusters on overriding side!
                        bool aOverriding = data.EdgeOverridingCell[edgeId] >= 0
                            ? data.EdgeOverridingCell[edgeId] == cA
                            : data.Plates[pA].Speed <= data.Plates[pB].Speed;
                        int overrideCell = aOverriding ? cA : cB;
                        int subductCell = aOverriding ? cB : cA;

                        if (aOverriding) deltaB = -stress * 0.62f;
                        else deltaA = -stress * 0.62f;

                        // Two-scale 3D spherical noise: broad platform swells (Indonesia/Philippines/Japan) + crisp straits between islands
                        Point2D ovPt = mesh.CellSites[overrideCell];
                        float arcSwell = (float)SphericalValueNoise(ovPt.X, ovPt.Y, mesh.WorldWidth, mesh.WorldHeight, freq: 5.5, arcNoiseSeed + 503);
                        float arcBreakup = (float)SphericalValueNoise(ovPt.X, ovPt.Y, mesh.WorldWidth, mesh.WorldHeight, freq: 16.5, arcNoiseSeed);
                        float combinedArc = arcSwell * 0.55f + arcBreakup * 0.45f;

                        // Microplate & near-shelf collisions build giant Indonesia / New Guinea / Philippines / Borneo scale arcs!
                        bool nearShelf = baseCrustField[overrideCell] > -0.34f;
                        float clusterBoost = (microInvolved ? 1.24f : 1.0f) * (nearShelf ? 1.18f : 1.0f);
                        float threshold = (microInvolved || nearShelf) ? 0.24f : 0.30f;

                        if (combinedArc > threshold && arcScale > 0.05f)
                        {
                            float normArc = (combinedArc - threshold) / (1.0f - threshold);
                            float arcLift = Math.Max(0.54f, stress) * arcScale * clusterBoost * (0.92f + 0.64f * normArc);
                            // Push arc crest 1 ring inward onto overriding plate behind the trench
                            int nCount = mesh.GetCellNeighbors(overrideCell, neighbors);
                            int limit = Math.Min(nCount, neighbors.Length);
                            for (int i = 0; i < limit; i++)
                            {
                                int nb = neighbors[i];
                                if (data.CellPlateId[nb] == data.CellPlateId[overrideCell] && nb != subductCell)
                                {
                                    if (arcLift > arcSeeds[nb]) arcSeeds[nb] = arcLift;
                                }
                            }
                        }
                        break;
                    }

                    case PlateBoundaryType.DivergentRidge:
                    {
                        // Mid-ocean spreading ridge (elevates abyssal seafloor; hot spreading segments breach as Iceland / Ascension / St. Helena!)
                        deltaA = stress * 0.30f;
                        deltaB = stress * 0.30f;

                        Point2D pPt = mesh.CellSites[cA];
                        float ridgeHot = (float)SphericalValueNoise(pPt.X, pPt.Y, mesh.WorldWidth, mesh.WorldHeight, freq: 11.5, ridgeIslandSeed);
                        if (ridgeHot > 0.74f && data.CellCrustType[cA] == CrustType.Oceanic)
                        {
                            float rLift = (0.68f + (ridgeHot - 0.74f) * 1.15f) * (0.65f + 0.35f * arcScale);
                            if (rLift > ridgeIslandSeeds[cA]) ridgeIslandSeeds[cA] = rLift;
                            if (rLift * 0.85f > ridgeIslandSeeds[cB]) ridgeIslandSeeds[cB] = rLift * 0.85f;
                        }
                        break;
                    }

                    case PlateBoundaryType.DivergentRift:
                    {
                        // Continental rift:
                        // - Across a major continental interior (both sides >= 22% of the continent), form a gentle
                        //   terrestrial rift valley & freshwater rift lakes (East African Rift / Baikal) WITHOUT flooding it.
                        // - Only when a rift cuts across a smaller outer portion (< 22% of the continent) or coastal margin
                        //   does it gently calve a narrow shallow rift sea (Red Sea / Mozambique Channel / Gulf of California).
                        int contA = protoContId[cA];
                        int contB = protoContId[cB];
                        bool isSmallOuterPortion = false;
                        if (contA > 0 && contA == contB)
                        {
                            int total = protoContSizes[contA];
                            int sideA = (pA >= 0 && pA < numPlates) ? protoContPlateCounts[contA * numPlates + pA] : 0;
                            int sideB = (pB >= 0 && pB < numPlates) ? protoContPlateCounts[contA * numPlates + pB] : 0;
                            float smallerFrac = (float)Math.Min(sideA, sideB) / Math.Max(1, total);
                            isSmallOuterPortion = smallerFrac < 0.22f;
                        }
                        else if (contA == 0 || contB == 0)
                        {
                            isSmallOuterPortion = true;
                        }

                        if (isSmallOuterPortion)
                        {
                            // Narrow shallow-sea calving along smaller continental flanks / peninsulas
                            float sub = Math.Min(0.18f, stress * 0.14f);
                            deltaA = -sub;
                            deltaB = -sub;

                            float marginalCalve = Math.Min(0.28f, Math.Max(0.16f, stress * 0.22f)) * (microInvolved ? 1.12f : 1.0f);
                            if (marginalCalve > riftAxisDepth[cA]) riftAxisDepth[cA] = marginalCalve;
                            if (marginalCalve > riftAxisDepth[cB]) riftAxisDepth[cB] = marginalCalve;
                        }
                        else
                        {
                            // Terrestrial continental rift valley (stays above sea level; Priority-Flood fills natural rift lakes)
                            float valleyDip = Math.Min(0.10f, stress * 0.08f);
                            deltaA = -valleyDip;
                            deltaB = -valleyDip;
                        }
                        break;
                    }

                    case PlateBoundaryType.Transform:
                        // Transform faults create sharp local ridges/islands along margins (e.g. Cuba / Hispaniola / South Island NZ)
                        float tBoost = microInvolved ? 0.38f : 0.18f;
                        deltaA = stress * tBoost;
                        deltaB = -stress * (tBoost * 0.6f);
                        break;
                }

                if (Math.Abs(deltaA) > Math.Abs(tectonicDelta[cA])) tectonicDelta[cA] = deltaA;
                if (Math.Abs(deltaB) > Math.Abs(tectonicDelta[cB])) tectonicDelta[cB] = deltaB;
            }

            // Oceanic Triple Junctions (3 distinct plates meeting on oceanic crust -> Azores / Galapagos / Bouvet volcanic island clusters!)
            int numTris = mesh.NumTriangles;
            for (int t = 0; t < numTris; t++)
            {
                mesh.GetTriangleCells(t, out int c0, out int c1, out int c2);
                int p0 = data.CellPlateId[c0];
                int p1 = data.CellPlateId[c1];
                int p2 = data.CellPlateId[c2];
                if (p0 == p1 || p1 == p2 || p2 == p0) continue;

                if (data.CellCrustType[c0] == CrustType.Oceanic &&
                    data.CellCrustType[c1] == CrustType.Oceanic &&
                    data.CellCrustType[c2] == CrustType.Oceanic &&
                    Math.Abs(data.CellLatitude[c0]) < 0.82f)
                {
                    float tjLift = 0.78f + 0.18f * arcScale;
                    if (tjLift > ridgeIslandSeeds[c0]) ridgeIslandSeeds[c0] = tjLift;
                    if (tjLift > ridgeIslandSeeds[c1]) ridgeIslandSeeds[c1] = tjLift;
                    if (tjLift > ridgeIslandSeeds[c2]) ridgeIslandSeeds[c2] = tjLift;
                }
            }

            // Diffuse active tectonic uplift/rifts across crust-consistent belt widths
            int diffusionRings = Math.Max(3, Math.Min(8, (int)Math.Round(Math.Sqrt(numCells / 3000.0) * 2.2)));
            var nextDelta = new float[numCells];
            Array.Copy(tectonicDelta, nextDelta, numCells);

            for (int pass = 0; pass < diffusionRings; pass++)
            {
                for (int c = 0; c < numCells; c++)
                {
                    float cur = tectonicDelta[c];
                    if (Math.Abs(cur) < 0.025f) continue;

                    // Keep continental rift valleys crisp and narrow (0.42 decay) while mountain ranges stay broad (0.65)
                    float decay = (cur < 0f && data.CellCrustType[c] == CrustType.Continental) ? 0.42f : 0.65f;
                    float propagated = cur * decay;
                    int nCount = mesh.GetCellNeighbors(c, neighbors);
                    int limit = Math.Min(nCount, neighbors.Length);
                    for (int i = 0; i < limit; i++)
                    {
                        int nb = neighbors[i];
                        if (data.CellCrustType[nb] != data.CellCrustType[c]) continue;
                        if (Math.Abs(propagated) > Math.Abs(nextDelta[nb]))
                            nextDelta[nb] = propagated;
                    }
                }
                Array.Copy(nextDelta, tectonicDelta, numCells);
            }

            // Narrow shallow-sea calving trough (ONLY seeded where a rift splits off a smaller outer portion < 22% of a continent)
            var riftDist = new int[numCells];
            for (int c = 0; c < numCells; c++) riftDist[c] = -1;
            var riftQ = new Queue<int>(256);
            for (int c = 0; c < numCells; c++)
            {
                if (riftAxisDepth[c] > 0.12f)
                {
                    riftDist[c] = 0;
                    riftQ.Enqueue(c);
                }
            }
            int riftMaxRing = Math.Max(2, (int)Math.Round(Math.Sqrt(numCells / 20000.0) * 1.4));
            int riftTroughRings = Math.Max(1, riftMaxRing / 2);
            while (riftQ.Count > 0)
            {
                int cur = riftQ.Dequeue();
                int d = riftDist[cur];
                if (d >= riftMaxRing) continue;
                int nc = mesh.GetCellNeighbors(cur, neighbors);
                int lim = Math.Min(nc, neighbors.Length);
                for (int i = 0; i < lim; i++)
                {
                    int nb = neighbors[i];
                    if (riftDist[nb] != -1) continue;
                    riftDist[nb] = d + 1;
                    riftAxisDepth[nb] = riftAxisDepth[cur];
                    riftQ.Enqueue(nb);
                }
            }

            // Back-Arc Basin Subsidence (opens Sea of Japan / Banda Sea / South China Sea behind rollback subduction arcs!)
            var backArcDist = new int[numCells];
            for (int c = 0; c < numCells; c++) backArcDist[c] = -1;
            var baQ = new Queue<int>(256);
            for (int c = 0; c < numCells; c++)
            {
                if (backArcSeeds[c] > 0.15f)
                {
                    backArcDist[c] = 0;
                    baQ.Enqueue(c);
                }
            }
            int baInnerRing = Math.Max(2, (int)Math.Round(Math.Sqrt(numCells / 14000.0) * 1.3));
            int baOuterRing = baInnerRing + Math.Max(2, (int)Math.Round(Math.Sqrt(numCells / 14000.0) * 1.5));
            while (baQ.Count > 0)
            {
                int cur = baQ.Dequeue();
                int d = backArcDist[cur];
                if (d >= baOuterRing) continue;
                int nc = mesh.GetCellNeighbors(cur, neighbors);
                int lim = Math.Min(nc, neighbors.Length);
                for (int i = 0; i < lim; i++)
                {
                    int nb = neighbors[i];
                    if (backArcDist[nb] != -1 || data.CellPlateId[nb] != data.CellPlateId[cur]) continue;
                    backArcDist[nb] = d + 1;
                    backArcSeeds[nb] = backArcSeeds[cur];
                    baQ.Enqueue(nb);
                }
            }

            // Give volcanic island arcs a robust elongated 3-4 ring archipelago footprint (Japan/Philippines/Indonesia/New Guinea)
            int arcRings = Math.Max(2, (int)Math.Round(Math.Sqrt(numCells / 10000.0) * 1.75));
            var nextArc = new float[numCells];
            Array.Copy(arcSeeds, nextArc, numCells);
            for (int pass = 0; pass < arcRings; pass++)
            {
                for (int c = 0; c < numCells; c++)
                {
                    float cur = arcSeeds[c];
                    if (cur < 0.08f) continue;
                    float spread = cur * 0.76f;
                    int nCount = mesh.GetCellNeighbors(c, neighbors);
                    int limit = Math.Min(nCount, neighbors.Length);
                    for (int i = 0; i < limit; i++)
                    {
                        int nb = neighbors[i];
                        if (data.CellPlateId[nb] != data.CellPlateId[c]) continue;
                        if (spread > nextArc[nb]) nextArc[nb] = spread;
                    }
                }
                Array.Copy(nextArc, arcSeeds, numCells);
            }

            // Diffuse mid-ocean ridge & triple-junction volcanic island swells (1-2 rings -> Azores / Iceland / Ascension)
            int ridgeIslRings = Math.Max(1, (int)Math.Round(Math.Sqrt(numCells / 18000.0)));
            var nextRidgeIsl = new float[numCells];
            Array.Copy(ridgeIslandSeeds, nextRidgeIsl, numCells);
            for (int pass = 0; pass < ridgeIslRings; pass++)
            {
                for (int c = 0; c < numCells; c++)
                {
                    float cur = ridgeIslandSeeds[c];
                    if (cur < 0.12f) continue;
                    float spread = cur * 0.68f;
                    int nCount = mesh.GetCellNeighbors(c, neighbors);
                    int limit = Math.Min(nCount, neighbors.Length);
                    for (int i = 0; i < limit; i++)
                    {
                        int nb = neighbors[i];
                        if (spread > nextRidgeIsl[nb]) nextRidgeIsl[nb] = spread;
                    }
                }
                Array.Copy(nextRidgeIsl, ridgeIslandSeeds, numCells);
            }

            // Sum continuous raw elevation field BEFORE sea-level slicing!
            int noiseSeed = data.Config.Seed + 7919;
            int ridgeSeed = data.Config.Seed + 15991;
            var rawElev = new float[numCells];

            float warpAmp = 0.025f + roughness * 0.055f;
            float effectiveNoiseAmp = noiseAmp * (0.55f + roughness * 0.95f);

            for (int c = 0; c < numCells; c++)
            {
                Point2D pt = mesh.CellSites[c];
                float warpedFbm = PeriodicDomainWarpedFbm(pt.X, pt.Y, mesh.WorldWidth, mesh.WorldHeight, noiseSeed, octaves: 5, warpAmp: warpAmp);
                float ridged = PeriodicRidgedFbm(pt.X, pt.Y, mesh.WorldWidth, mesh.WorldHeight, ridgeSeed, octaves: 4);

                float terrainNoise = ((warpedFbm - 0.5f) * 2.0f) * effectiveNoiseAmp
                                   + ((ridged - 0.45f) * 0.55f) * effectiveNoiseAmp;

                // Boost noise slightly near continental shelves so peninsulas, straits, and shelf islands (UK/Sicily/Balearics) carve crisply
                if (baseCrustField[c] > -0.24f && baseCrustField[c] < 0.16f)
                {
                    terrainNoise *= 1.32f;
                }

                float hotspotLift = data.CellHotspotIntensity[c] * (data.CellCrustType[c] == CrustType.Oceanic ? 1.02f : 0.44f);
                float ancientLift = data.CellAncientOrogeny[c] * ancientScale;
                float tectonicLift = tectonicDelta[c] * mountainScale;
                float volcanicArcLift = arcSeeds[c] * 0.98f;
                float ridgeIslandLift = ridgeIslandSeeds[c];

                // Apply narrow shallow-sea calving only where a rift splits off a smaller outer portion (< 22% of a continent)
                float riftEffect = 0f;
                int rd = riftDist[c];
                if (rd >= 0)
                {
                    if (rd <= riftTroughRings)
                    {
                        float tNorm = 1.0f - (float)rd / (riftTroughRings + 1.0f);
                        riftEffect = -riftAxisDepth[c] * (0.35f + 0.45f * tNorm);
                    }
                    else if (data.CellCrustType[c] == CrustType.Continental)
                    {
                        riftEffect = riftAxisDepth[c] * 0.10f;
                    }
                }

                // Apply moderate marginal-sea back-arc rifting behind rollback subduction arcs (Sea of Japan / Okhotsk,
                // restricted to thinner continental margins so it never gouges deep trenches into thick craton interiors)
                float backArcEffect = 0f;
                int bad = backArcDist[c];
                if (bad >= baInnerRing && bad <= baOuterRing && data.CellCrustType[c] == CrustType.Continental && baseCrustField[c] < 0.18f)
                {
                    float mid = 0.5f * (baInnerRing + baOuterRing);
                    float halfSpan = Math.Max(1.0f, 0.5f * (baOuterRing - baInnerRing) + 0.5f);
                    float bell = Math.Max(0f, 1.0f - Math.Abs(bad - mid) / halfSpan);
                    backArcEffect = -backArcSeeds[c] * bell * 0.30f;
                }

                rawElev[c] = baseCrustField[c] + tectonicLift + volcanicArcLift + ridgeIslandLift +
                             ancientLift + hotspotLift + riftEffect + backArcEffect + terrainNoise;
            }

            // Exact O(N) percentile sea-level solve so the emergent coastline hits Config.LandToWaterRatio cleanly!
            float seaLevel = FindPercentileThreshold(rawElev, 1.0f - Clamp01(data.Config.LandToWaterRatio));

            float maxLandAbove = 0.01f;
            float maxOceanBelow = 0.01f;
            for (int c = 0; c < numCells; c++)
            {
                float rel = rawElev[c] - seaLevel;
                if (rel >= 0f)
                {
                    data.CellIsLand[c] = true;
                    if (rel > maxLandAbove) maxLandAbove = rel;
                }
                else
                {
                    data.CellIsLand[c] = false;
                    if (-rel > maxOceanBelow) maxOceanBelow = -rel;
                }
            }

            // Normalize land to [+0.01, +1.0] (with mild gamma so mountains peak vividly while lowlands remain broad)
            // and ocean to [-1.0, -0.01]
            for (int c = 0; c < numCells; c++)
            {
                float rel = rawElev[c] - seaLevel;
                if (data.CellIsLand[c])
                {
                    float norm = Clamp01(rel / maxLandAbove);
                    data.CellElevation[c] = Math.Max(0.01f, (float)Math.Pow(norm, 0.88));
                    // Emergent volcanic islands or land cells carry continental/volcanic crust above sea level
                    if (data.CellCrustType[c] == CrustType.Oceanic && data.CellElevation[c] > 0.15f)
                    {
                        // Keep oceanic volcanic islands tagged as Oceanic crust so user can distinguish volcanic islands from shelf islands!
                    }
                }
                else
                {
                    float norm = Clamp01(-rel / maxOceanBelow);
                    data.CellElevation[c] = Math.Min(-0.01f, -(float)Math.Pow(norm, 0.85));
                }
            }
        }

        /// <summary>
        /// Harmonizes final ocean bathymetry and continental shelf tags with the ACTUAL post-sea-level coastline:
        /// - Gives emergent islands & volcanic arcs a natural narrow coastal shallows apron (unless right inside a subduction trench).
        /// - Smooths out phantom floating shelf bubbles far from any real landmass while preserving real submarine plateaus & mid-ocean ridges.
        /// </summary>
        private static void RefineOceanBathymetryAndShelves(WorldMapData data)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            int maxShelfReach = Math.Max(4, (int)Math.Round(Math.Sqrt(numCells / 1500.0) * 1.45));

            // 1. Ensure actual coastlines have realistic littoral shallows (respecting steep subduction trenches)
            for (int c = 0; c < numCells; c++)
            {
                if (data.CellIsLand[c]) continue;

                int cd = data.CellCoastDistance[c];
                float e = data.CellElevation[c];

                // Active subduction trenches stay deep right up to the arc/cordillera coast
                bool isTrench = e < -0.68f;
                if (!isTrench && cd >= 1 && cd <= 3)
                {
                    float targetCoastalDepth = cd == 1 ? -0.055f : (cd == 2 ? -0.13f : -0.22f);
                    float blend = cd == 1 ? 0.62f : (cd == 2 ? 0.38f : 0.20f);
                    if (e < targetCoastalDepth)
                        e = Lerp(e, targetCoastalDepth, blend);
                }

                // Smoothly sink phantom detached shelf patches far out in deep pelagic ocean
                if (cd > maxShelfReach && data.CellCrustType[c] == CrustType.Continental && data.CellHotspotIntensity[c] < 0.25f)
                {
                    float farT = Clamp01((cd - maxShelfReach) / (float)Math.Max(3, maxShelfReach));
                    e = Lerp(e, Math.Min(e, -0.46f), farT * 0.72f);
                    if (e < -0.28f)
                        data.CellCrustType[c] = CrustType.Oceanic;
                }

                // Sync CrustType with true shallow shelf bathymetry so CrustType view & micro-islands match actual seas
                if (cd >= 1 && cd <= 2 && e > -0.22f)
                    data.CellCrustType[c] = CrustType.Continental;

                data.CellElevation[c] = Math.Min(-0.01f, Math.Max(-1.0f, e));
            }

            // 2. Single gentle ocean-only bathymetric smoothing pass to remove harsh shelf stair-stepping
            //    while keeping trenches and mid-ocean ridges crisp
            var smoothed = new float[numCells];
            Array.Copy(data.CellElevation, smoothed, numCells);
            Span<int> neighbors = stackalloc int[64];

            for (int c = 0; c < numCells; c++)
            {
                if (data.CellIsLand[c]) continue;
                float cur = data.CellElevation[c];
                if (cur < -0.74f) continue; // preserve sharp abyssal trenches

                int nc = mesh.GetCellNeighbors(c, neighbors);
                int lim = Math.Min(nc, neighbors.Length);
                float sum = cur * 2.0f;
                float wSum = 2.0f;
                for (int i = 0; i < lim; i++)
                {
                    int nb = neighbors[i];
                    if (data.CellIsLand[nb]) continue;
                    sum += data.CellElevation[nb];
                    wSum += 1.0f;
                }
                smoothed[c] = Math.Min(-0.01f, sum / wSum);
            }

            for (int c = 0; c < numCells; c++)
            {
                if (!data.CellIsLand[c])
                    data.CellElevation[c] = smoothed[c];
            }
        }

        private static float FindPercentileThreshold(float[] values, float percentile01)
        {
            int n = values.Length;
            if (n == 0) return 0f;

            float min = float.PositiveInfinity;
            float max = float.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                float v = values[i];
                if (v < min) min = v;
                if (v > max) max = v;
            }
            if (max - min < 1e-6f) return min;

            const int bins = 2048;
            var hist = new int[bins];
            float invSpan = (bins - 1) / (max - min);
            for (int i = 0; i < n; i++)
            {
                int b = (int)((values[i] - min) * invSpan);
                if (b < 0) b = 0;
                else if (b >= bins) b = bins - 1;
                hist[b]++;
            }

            int targetIdx = Math.Max(0, Math.Min(n - 1, (int)Math.Round(percentile01 * n)));
            int accum = 0;
            for (int b = 0; b < bins; b++)
            {
                accum += hist[b];
                if (accum >= targetIdx)
                {
                    return min + ((b + 0.5f) / bins) * (max - min);
                }
            }
            return max;
        }

        #endregion

        #region 7. Connected-Component Landmass & Island Classification + Coastlines + Climate

        internal static void RefreshLandmassesCoastlinesAndClimate(WorldMapData data)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            int numEdges = mesh.NumEdges;
            Span<int> neighbors = stackalloc int[64];

            // 1. Connected-component BFS over all land cells (seamlessly wraps across East-West cylinder seam)
            var rawCompId = new int[numCells];
            for (int i = 0; i < numCells; i++) rawCompId[i] = -1;

            var compCounts = new List<int>();
            var compSeeds = new List<int>();
            var queue = new Queue<int>(numCells / 4);
            int totalLandCells = 0;

            for (int c = 0; c < numCells; c++)
            {
                if (!data.CellIsLand[c] || rawCompId[c] != -1) continue;

                int cid = compCounts.Count;
                int count = 0;
                rawCompId[c] = cid;
                queue.Enqueue(c);

                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    count++;
                    totalLandCells++;

                    int nCount = mesh.GetCellNeighbors(cur, neighbors);
                    int limit = Math.Min(nCount, neighbors.Length);
                    for (int i = 0; i < limit; i++)
                    {
                        int nb = neighbors[i];
                        if (!data.CellIsLand[nb] || rawCompId[nb] != -1) continue;
                        rawCompId[nb] = cid;
                        queue.Enqueue(nb);
                    }
                }

                compCounts.Add(count);
                compSeeds.Add(c);
            }

            // Sort connected landmasses largest -> smallest (ID 1 = largest continent)
            int numRaw = compCounts.Count;
            var order = new int[numRaw];
            for (int i = 0; i < numRaw; i++) order[i] = i;
            Array.Sort(order, (a, b) => compCounts[b].CompareTo(compCounts[a]));

            var rawToFinalId = new int[numRaw];
            var landmasses = new LandmassInfo[numRaw];

            int continentCount = 0;
            int majorIslandCount = 0;
            int smallIslandCount = 0;

            for (int rank = 0; rank < numRaw; rank++)
            {
                int rawIdx = order[rank];
                int finalId = rank + 1;
                rawToFinalId[rawIdx] = finalId;

                int cells = compCounts[rawIdx];
                float landShare = totalLandCells > 0 ? (float)cells / totalLandCells : 0f;

                LandmassCategory cat;
                if (landShare >= 0.032f || (rank < Math.Min(2, numRaw) && landShare >= 0.015f))
                {
                    cat = LandmassCategory.Continent;
                    continentCount++;
                }
                else if (landShare >= 0.0018f && cells >= 10)
                {
                    // UK, Japan, Sicily, Cuba, New Zealand, Madagascar, Iceland scale!
                    cat = LandmassCategory.MajorIsland;
                    majorIslandCount++;
                }
                else if (cells >= 4)
                {
                    cat = LandmassCategory.Island;
                    smallIslandCount++;
                }
                else
                {
                    cat = LandmassCategory.Islet;
                    smallIslandCount++;
                }

                bool isMajor = (rank == 0) &&
                    (data.Config.ContinentDistribution == ContinentDistributionMode.Eurasia ||
                     data.Config.ContinentDistribution == ContinentDistributionMode.Megacontinent);

                landmasses[rank] = new LandmassInfo
                {
                    Id = finalId,
                    Category = cat,
                    CellCount = cells,
                    ShareOfTotalLand = landShare,
                    SeedCell = compSeeds[rawIdx],
                    IsMajorContinent = isMajor
                };
            }

            data.Landmasses = landmasses;
            data.NumContinents = continentCount;
            data.NumMajorIslands = majorIslandCount;
            data.NumSmallIslands = smallIslandCount;
            data.MajorContinentId = (numRaw > 0 && landmasses[0].IsMajorContinent) ? 1 : 0;

            for (int c = 0; c < numCells; c++)
            {
                if (rawCompId[c] >= 0)
                {
                    int finalId = rawToFinalId[rawCompId[c]];
                    data.CellContinentId[c] = finalId;
                    data.CellLandmassCategory[c] = landmasses[finalId - 1].Category;
                }
                else
                {
                    data.CellContinentId[c] = WorldMapData.OceanContinentId;
                    data.CellLandmassCategory[c] = LandmassCategory.Ocean;
                }
            }

            // 2. Final coastline edges & signed coastal BFS distance
            var coastQueue = new Queue<int>(numCells);
            var coastVisited = new bool[numCells];

            for (int edgeId = 0; edgeId < numEdges; edgeId++)
            {
                mesh.GetEdgeCells(edgeId, out int cA, out int cB);
                bool isCoast = data.CellIsLand[cA] != data.CellIsLand[cB];
                data.EdgeIsCoastline[edgeId] = isCoast;

                if (isCoast)
                {
                    if (!coastVisited[cA])
                    {
                        coastVisited[cA] = true;
                        data.CellCoastDistance[cA] = data.CellIsLand[cA] ? 1 : -1;
                        coastQueue.Enqueue(cA);
                    }
                    if (!coastVisited[cB])
                    {
                        coastVisited[cB] = true;
                        data.CellCoastDistance[cB] = data.CellIsLand[cB] ? 1 : -1;
                        coastQueue.Enqueue(cB);
                    }
                }
            }

            while (coastQueue.Count > 0)
            {
                int cell = coastQueue.Dequeue();
                bool isLand = data.CellIsLand[cell];
                int nextDist = isLand ? data.CellCoastDistance[cell] + 1 : data.CellCoastDistance[cell] - 1;

                int nCount = mesh.GetCellNeighbors(cell, neighbors);
                int limit = Math.Min(nCount, neighbors.Length);
                for (int i = 0; i < limit; i++)
                {
                    int nb = neighbors[i];
                    if (coastVisited[nb] || data.CellIsLand[nb] != isLand) continue;
                    coastVisited[nb] = true;
                    data.CellCoastDistance[nb] = nextDist;
                    coastQueue.Enqueue(nb);
                }
            }

            // 3. Latitude, altitude-adjusted temperature, and Voronoi-vertex (triangle) elevations
            for (int c = 0; c < numCells; c++)
            {
                float lat = (float)((mesh.CellSites[c].Y / mesh.WorldHeight) * 2.0 - 1.0);
                data.CellLatitude[c] = lat;
                float latTemp = Clamp01(1.0f - (float)Math.Pow(Math.Abs(lat), 1.15));
                float altitudeCooling = data.CellIsLand[c] ? Math.Max(0f, data.CellElevation[c]) * 0.48f : 0f;
                data.CellTemperature[c] = Clamp01(latTemp - altitudeCooling);
            }

            int numTris = mesh.NumTriangles;
            for (int t = 0; t < numTris; t++)
            {
                mesh.GetTriangleCells(t, out int c0, out int c1, out int c2);
                data.TriangleElevation[t] = (data.CellElevation[c0] + data.CellElevation[c1] + data.CellElevation[c2]) / 3.0f;
            }
        }

        #endregion

        #region Sampling, Domain-Warped Noise, & Min-Heap Utilities

        private static void SampleUnitSphere(Random rng, out double x, out double y, out double z)
        {
            z = rng.NextDouble() * 2.0 - 1.0;
            double theta = rng.NextDouble() * Math.PI * 2.0;
            double r = Math.Sqrt(Math.Max(0.0, 1.0 - z * z));
            x = r * Math.Cos(theta);
            y = r * Math.Sin(theta);
        }

        private static int PickFarthestFromSet(DualMesh.DualMesh mesh, List<int> pool, HashSet<int> existing, Random rng)
        {
            if (pool == null || pool.Count == 0)
            {
                int fallback = rng.Next(mesh.NumCells);
                while (existing.Contains(fallback)) fallback = (fallback + 1) % mesh.NumCells;
                return fallback;
            }

            // Evaluate a random subset of candidates for O(1) speed at 50k-100k cells
            int samples = Math.Min(pool.Count, 128);
            int bestCell = pool[rng.Next(pool.Count)];
            double bestMinDist = -1.0;

            for (int s = 0; s < samples; s++)
            {
                int cand = pool[rng.Next(pool.Count)];
                if (existing.Contains(cand)) continue;

                Point2D pt = mesh.CellSites[cand];
                double minDist = double.PositiveInfinity;
                foreach (int ex in existing)
                {
                    double d = mesh.DistanceSquared(pt, mesh.CellSites[ex]);
                    if (d < minDist) minDist = d;
                }

                double score = minDist * (0.80 + rng.NextDouble() * 0.40);
                if (score > bestMinDist)
                {
                    bestMinDist = score;
                    bestCell = cand;
                }
            }

            return bestCell;
        }

        private static int[] PickWellSpacedSeedCells(
            DualMesh.DualMesh mesh,
            int count,
            Random rng,
            bool[] preferredFilter)
        {
            int numCells = mesh.NumCells;
            var candidates = new List<int>(numCells);
            for (int c = 0; c < numCells; c++)
            {
                if (preferredFilter != null && !preferredFilter[c])
                    continue;
                if (!mesh.CellIsBoundary[c])
                    candidates.Add(c);
            }

            if (candidates.Count < count)
            {
                candidates.Clear();
                for (int c = 0; c < numCells; c++)
                {
                    if (preferredFilter == null || preferredFilter[c])
                        candidates.Add(c);
                }
            }

            if (candidates.Count < count)
            {
                candidates.Clear();
                for (int c = 0; c < numCells; c++) candidates.Add(c);
            }

            var seeds = new int[count];
            var minDistSq = new double[candidates.Count];
            for (int i = 0; i < minDistSq.Length; i++) minDistSq[i] = double.PositiveInfinity;

            int firstIdx = rng.Next(candidates.Count);
            seeds[0] = candidates[firstIdx];

            for (int s = 1; s < count; s++)
            {
                int prevCell = seeds[s - 1];
                Point2D prevPos = mesh.CellSites[prevCell];
                Point3D prevPos3 = mesh.IsSpherical ? mesh.CellSites3D[prevCell] : default;
                double bestScore = -1.0;
                int bestCandIdx = 0;

                for (int i = 0; i < candidates.Count; i++)
                {
                    int cell = candidates[i];
                    double dSq = mesh.IsSpherical
                        ? Point3D.DistanceSquared(mesh.CellSites3D[cell], prevPos3)
                        : mesh.DistanceSquared(mesh.CellSites[cell], prevPos);
                    if (dSq < minDistSq[i]) minDistSq[i] = dSq;

                    double score = minDistSq[i] * (0.85 + rng.NextDouble() * 0.30);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestCandIdx = i;
                    }
                }

                seeds[s] = candidates[bestCandIdx];
                minDistSq[bestCandIdx] = 0.0;
            }

            return seeds;
        }

        /// <summary>
        /// True 3D spherical domain-warped fBM value noise in [0, 1].
        /// Evaluating on the unit sphere guarantees 100% seamless East/West wrapping AND completely
        /// eliminates polar pinching/crimping on coastlines, plate boundaries, and mountain ranges in 3D Globe view.
        /// </summary>
        private static float PeriodicDomainWarpedFbm(
            double x, double y, double worldWidth, double worldHeight, int seed, int octaves, double warpAmp)
        {
            MapToUnitSphere(x, y, worldWidth, worldHeight, out double sx, out double sy, out double sz);

            double warpScale = warpAmp * 3.8;
            double wx = (ValueNoise3D(sx * 2.2, sy * 2.2, sz * 2.2, seed + 331) - 0.5) * 2.0 * warpScale;
            double wy = (ValueNoise3D(sx * 2.2, sy * 2.2, sz * 2.2, seed + 617) - 0.5) * 2.0 * warpScale;
            double wz = (ValueNoise3D(sx * 2.2, sy * 2.2, sz * 2.2, seed + 947) - 0.5) * 2.0 * warpScale;

            double qx = sx + wx;
            double qy = sy + wy;
            double qz = sz + wz;

            double total = 0.0;
            double amplitude = 0.5;
            double norm = 0.0;
            double freq = 2.6;

            for (int o = 0; o < octaves; o++)
            {
                total += amplitude * ValueNoise3D(qx * freq, qy * freq, qz * freq, seed + o * 1013);
                norm += amplitude;
                amplitude *= 0.52;
                freq *= 2.0;
            }

            return (float)(total / norm);
        }

        /// <summary>True 3D spherical ridged multifractal noise in [0, 1] for crisp mountain spines &amp; rocky coasts.</summary>
        private static float PeriodicRidgedFbm(double x, double y, double worldWidth, double worldHeight, int seed, int octaves)
        {
            MapToUnitSphere(x, y, worldWidth, worldHeight, out double sx, out double sy, out double sz);

            double total = 0.0;
            double amplitude = 0.5;
            double norm = 0.0;
            double freq = 3.0;

            for (int o = 0; o < octaves; o++)
            {
                double v = ValueNoise3D(sx * freq, sy * freq, sz * freq, seed + o * 1451);
                double ridge = 1.0 - Math.Abs(v * 2.0 - 1.0);
                ridge *= ridge;
                total += amplitude * ridge;
                norm += amplitude;
                amplitude *= 0.5;
                freq *= 2.0;
            }

            return (float)(total / norm);
        }

        internal static double SphericalValueNoise(double x, double y, double worldWidth, double worldHeight, double freq, int seed)
        {
            MapToUnitSphere(x, y, worldWidth, worldHeight, out double sx, out double sy, out double sz);
            return ValueNoise3D(sx * freq, sy * freq, sz * freq, seed);
        }

        private static void MapToUnitSphere(
            double x, double y, double worldWidth, double worldHeight,
            out double sx, out double sy, out double sz)
        {
            double lon = (x / worldWidth) * (Math.PI * 2.0);
            double lat = ((y / worldHeight) - 0.5) * Math.PI;
            double cosLat = Math.Cos(lat);
            sx = cosLat * Math.Cos(lon);
            sy = Math.Sin(lat);
            sz = cosLat * Math.Sin(lon);
        }

        private static double ValueNoise3D(double x, double y, double z, int seed)
        {
            int x0 = (int)Math.Floor(x);
            int y0 = (int)Math.Floor(y);
            int z0 = (int)Math.Floor(z);
            double fx = x - x0;
            double fy = y - y0;
            double fz = z - z0;

            double u = fx * fx * fx * (fx * (fx * 6.0 - 15.0) + 10.0);
            double v = fy * fy * fy * (fy * (fy * 6.0 - 15.0) + 10.0);
            double w = fz * fz * fz * (fz * (fz * 6.0 - 15.0) + 10.0);

            double c000 = Hash01_3D(x0, y0, z0, seed);
            double c100 = Hash01_3D(x0 + 1, y0, z0, seed);
            double c010 = Hash01_3D(x0, y0 + 1, z0, seed);
            double c110 = Hash01_3D(x0 + 1, y0 + 1, z0, seed);
            double c001 = Hash01_3D(x0, y0, z0 + 1, seed);
            double c101 = Hash01_3D(x0 + 1, y0, z0 + 1, seed);
            double c011 = Hash01_3D(x0, y0 + 1, z0 + 1, seed);
            double c111 = Hash01_3D(x0 + 1, y0 + 1, z0 + 1, seed);

            double x00 = c000 + u * (c100 - c000);
            double x10 = c010 + u * (c110 - c010);
            double x01 = c001 + u * (c101 - c001);
            double x11 = c011 + u * (c111 - c011);

            double y0v = x00 + v * (x10 - x00);
            double y1v = x01 + v * (x11 - x01);
            return y0v + w * (y1v - y0v);
        }

        private static double Hash01_3D(int x, int y, int z, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + z * 2147483647 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0x00FFFFFFu) / 16777215.0;
            }
        }

        internal static double PeriodicValueNoise2D(double x, double y, int periodX, int seed)
        {
            int x0 = (int)Math.Floor(x);
            int y0 = (int)Math.Floor(y);
            double fx = x - x0;
            double fy = y - y0;

            double u = fx * fx * fx * (fx * (fx * 6.0 - 15.0) + 10.0);
            double v = fy * fy * fy * (fy * (fy * 6.0 - 15.0) + 10.0);

            int ix0 = Mod(x0, periodX);
            int ix1 = Mod(x0 + 1, periodX);

            double n00 = Hash01(ix0, y0, seed);
            double n10 = Hash01(ix1, y0, seed);
            double n01 = Hash01(ix0, y0 + 1, seed);
            double n11 = Hash01(ix1, y0 + 1, seed);

            double nx0 = n00 + u * (n10 - n00);
            double nx1 = n01 + u * (n11 - n01);
            return nx0 + v * (nx1 - nx0);
        }

        private static double Hash01(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0x00FFFFFFu) / 16777215.0;
            }
        }

        private static int Mod(int a, int m)
        {
            int r = a % m;
            return r < 0 ? r + m : r;
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;

        private static void Shuffle(int[] arr, Random rng)
        {
            for (int i = arr.Length - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                int tmp = arr[i];
                arr[i] = arr[j];
                arr[j] = tmp;
            }
        }

        private struct MinFloatHeap
        {
            private int[] _cells;
            private int[] _groups;
            private float[] _keys;
            public int Count { get; private set; }

            public MinFloatHeap(int capacity)
            {
                int cap = Math.Max(16, capacity);
                _cells = new int[cap];
                _groups = new int[cap];
                _keys = new float[cap];
                Count = 0;
            }

            public void Push(int cell, int group, float key)
            {
                if (Count >= _cells.Length)
                {
                    int nextCap = _cells.Length * 2;
                    Array.Resize(ref _cells, nextCap);
                    Array.Resize(ref _groups, nextCap);
                    Array.Resize(ref _keys, nextCap);
                }

                int i = Count++;
                while (i > 0)
                {
                    int parent = (i - 1) >> 1;
                    if (_keys[parent] <= key) break;
                    _cells[i] = _cells[parent];
                    _groups[i] = _groups[parent];
                    _keys[i] = _keys[parent];
                    i = parent;
                }

                _cells[i] = cell;
                _groups[i] = group;
                _keys[i] = key;
            }

            public void Pop(out int cell, out int group, out float key)
            {
                cell = _cells[0];
                group = _groups[0];
                key = _keys[0];

                int last = --Count;
                if (last == 0) return;

                int c = _cells[last];
                int g = _groups[last];
                float k = _keys[last];

                int i = 0;
                int half = last >> 1;
                while (i < half)
                {
                    int child = (i << 1) + 1;
                    int right = child + 1;
                    if (right < last && _keys[right] < _keys[child])
                        child = right;

                    if (k <= _keys[child]) break;
                    _cells[i] = _cells[child];
                    _groups[i] = _groups[child];
                    _keys[i] = _keys[child];
                    i = child;
                }

                _cells[i] = c;
                _groups[i] = g;
                _keys[i] = k;
            }
        }

        #endregion
    }
}
