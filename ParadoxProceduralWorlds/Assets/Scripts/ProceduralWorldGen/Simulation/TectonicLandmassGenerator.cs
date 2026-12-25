using System;
using System.Collections.Generic;
using ProceduralWorldGen.DualMesh;

namespace ProceduralWorldGen.Simulation
{
    /// <summary>
    /// Deterministic, rule-based world landmass &amp; tectonics generator operating directly on <see cref="DualMesh"/>.
    /// Combines top-down presets (continent counts, size distributions, land/water ratio) with
    /// bottom-up emergent plate tectonics, convergent/divergent boundary stress, and coastal elevation profiles.
    /// </summary>
    public static class TectonicLandmassGenerator
    {
        /// <summary>
        /// End-to-end helper: distributes sites, builds the DualMesh using the chosen triangulator backend,
        /// and runs tectonic plates, continents, coastlines, elevation, and latitude/temperature passes.
        /// </summary>
        public static WorldMapData GenerateWorld(WorldGenerationConfig config, IDelaunayTriangulator triangulator = null)
        {
            Point2D[] sites = GenerateSites(config);
            DualMesh.DualMesh mesh = DualMeshBuilder.Build(sites, config.ToDualMeshBuildOptions(), triangulator);
            return GenerateOnMesh(mesh, config);
        }

        /// <summary>
        /// Runs the tectonic plates, continents, coastlines, elevation, and basic climate passes
        /// onto an existing <see cref="DualMesh"/>.
        /// </summary>
        public static WorldMapData GenerateOnMesh(DualMesh.DualMesh mesh, WorldGenerationConfig config)
        {
            var data = new WorldMapData(mesh, config);
            var rng = new Random(config.Seed);

            GenerateTectonicPlates(data, rng);
            ClassifyPlateBoundaries(data);
            GenerateContinents(data, rng);
            ComputeCoastlinesAndDistances(data);
            GenerateElevationAndClimate(data, rng);

            return data;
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

        private static void GenerateTectonicPlates(WorldMapData data, Random rng)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            int numPlates = Math.Max(2, Math.Min(configPlateCount(data.Config), numCells));

            int[] seedCells = PickWellSpacedSeedCells(mesh, numPlates, rng, preferredPlateFilter: null);
            var plates = new TectonicPlate[numPlates];
            int numContinental = Math.Max(1, Math.Min(numPlates - 1, (int)Math.Round(numPlates * data.Config.ContinentalPlateRatio)));

            // Shuffle which plate IDs are continental so distribution across the map is organic
            int[] plateOrder = new int[numPlates];
            for (int i = 0; i < numPlates; i++) plateOrder[i] = i;
            Shuffle(plateOrder, rng);
            var isContinentalPlate = new bool[numPlates];
            for (int i = 0; i < numContinental; i++) isContinentalPlate[plateOrder[i]] = true;

            for (int p = 0; p < numPlates; p++)
            {
                double angle = rng.NextDouble() * Math.PI * 2.0;
                float speed = 0.4f + (float)(rng.NextDouble() * 0.6);
                bool continental = isContinentalPlate[p];

                plates[p] = new TectonicPlate
                {
                    Id = p,
                    IsContinental = continental,
                    SeedCell = seedCells[p],
                    CellCount = 0,
                    DriftX = Math.Cos(angle) * speed,
                    DriftY = Math.Sin(angle) * speed,
                    Speed = speed,
                    BaseElevation = continental ? 0.12f : -0.45f
                };
            }

            // Organic priority flood-fill across the dual mesh (naturally wraps across cylindrical seam)
            var visited = new bool[numCells];
            var heap = new MinFloatHeap(numCells * 2);
            Span<int> neighbors = stackalloc int[64];

            for (int p = 0; p < numPlates; p++)
            {
                int seed = seedCells[p];
                visited[seed] = true;
                data.CellPlateId[seed] = p;
                plates[p].CellCount = 1;
                heap.Push(seed, p, 0f);
            }

            while (heap.Count > 0)
            {
                heap.Pop(out int cell, out int plateId, out float dist);

                int nCount = mesh.GetCellNeighbors(cell, neighbors);
                int limit = Math.Min(nCount, neighbors.Length);
                for (int i = 0; i < limit; i++)
                {
                    int nb = neighbors[i];
                    if (visited[nb]) continue;

                    visited[nb] = true;
                    data.CellPlateId[nb] = plateId;
                    plates[plateId].CellCount++;

                    // Randomized step cost gives natural jagged plate boundaries
                    float stepCost = 0.4f + (float)(rng.NextDouble() * 1.4);
                    heap.Push(nb, plateId, dist + stepCost);
                }
            }

            data.Plates = plates;
        }

        private static void ClassifyPlateBoundaries(WorldMapData data)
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
                    continue;
                }

                // Unit vector from cA -> cB respecting cylindrical X wrap-around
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

                TectonicPlate plateA = data.Plates[pA];
                TectonicPlate plateB = data.Plates[pB];

                // Relative velocity of A toward B along normal (positive = converging, negative = diverging)
                double rvx = plateA.DriftX - plateB.DriftX;
                double rvy = plateA.DriftY - plateB.DriftY;
                double convergence = rvx * nx + rvy * ny;
                double shear = Math.Abs(rvx * ny - rvy * nx);

                data.EdgeBoundaryStress[edgeId] = (float)convergence;

                if (convergence > 0.25 && convergence >= shear * 0.65)
                {
                    data.EdgePlateBoundary[edgeId] = PlateBoundaryType.Convergent;
                }
                else if (convergence < -0.25 && -convergence >= shear * 0.65)
                {
                    data.EdgePlateBoundary[edgeId] = PlateBoundaryType.Divergent;
                }
                else
                {
                    data.EdgePlateBoundary[edgeId] = PlateBoundaryType.Transform;
                }
            }
        }

        private static void GenerateContinents(WorldMapData data, Random rng)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            float landRatio = Clamp01(data.Config.LandToWaterRatio);
            int targetTotalLand = Math.Max(1, Math.Min(numCells - 1, (int)Math.Round(numCells * landRatio)));
            int numContinents = Math.Max(1, Math.Min(data.Config.NumContinents, targetTotalLand));
            data.NumContinents = numContinents;

            int[] continentBudgets = ComputeContinentBudgets(targetTotalLand, numContinents, data.Config.ContinentDistribution, rng);

            // Prefer seeding continents on continental plates (falls back cleanly if more continents than continental cells)
            bool[] isContinentalCell = new bool[numCells];
            int continentalCellCount = 0;
            for (int c = 0; c < numCells; c++)
            {
                int p = data.CellPlateId[c];
                if (p >= 0 && data.Plates[p].IsContinental)
                {
                    isContinentalCell[c] = true;
                    continentalCellCount++;
                }
            }

            int[] seedCells = PickWellSpacedSeedCells(
                mesh,
                numContinents,
                rng,
                preferredPlateFilter: continentalCellCount >= numContinents ? isContinentalCell : null);

            var claimed = new bool[numCells];
            var groupCount = new int[numContinents + 1];
            var seedPlate = new int[numContinents + 1];
            var heap = new MinFloatHeap(numCells * 2);
            Span<int> neighbors = stackalloc int[64];

            for (int i = 0; i < numContinents; i++)
            {
                int continentId = i + 1; // 0 is reserved for Ocean
                int seed = seedCells[i];
                claimed[seed] = true;
                data.CellContinentId[seed] = continentId;
                data.CellIsLand[seed] = true;
                groupCount[continentId] = 1;
                seedPlate[continentId] = data.CellPlateId[seed];
                heap.Push(seed, continentId, 0f);
            }

            float plateBias = Clamp01(data.Config.PlateCohesionBias);
            int totalLandClaimed = numContinents;

            while (heap.Count > 0 && totalLandClaimed < targetTotalLand)
            {
                heap.Pop(out int cell, out int continentId, out float cost);

                if (groupCount[continentId] >= continentBudgets[continentId - 1])
                    continue;

                int nCount = mesh.GetCellNeighbors(cell, neighbors);
                int limit = Math.Min(nCount, neighbors.Length);
                for (int i = 0; i < limit; i++)
                {
                    int nb = neighbors[i];
                    if (claimed[nb]) continue;

                    // Softly discourage continents from gluing into the polar map edges unless necessary
                    if (mesh.CellIsBoundary[nb] && rng.NextDouble() < 0.75)
                        continue;

                    if (groupCount[continentId] >= continentBudgets[continentId - 1])
                        break;

                    claimed[nb] = true;
                    data.CellContinentId[nb] = continentId;
                    data.CellIsLand[nb] = true;
                    groupCount[continentId]++;
                    totalLandClaimed++;

                    // Emergent cohesion: staying on the same tectonic plate (and on continental crust)
                    // is cheaper, so coastlines naturally respect tectonic geology without rigid cutoffs.
                    float step = 0.25f + (float)(rng.NextDouble() * 1.25);
                    int nbPlate = data.CellPlateId[nb];
                    if (nbPlate != seedPlate[continentId])
                    {
                        step += plateBias * 1.2f;
                    }
                    if (nbPlate >= 0 && !data.Plates[nbPlate].IsContinental)
                    {
                        step += plateBias * 0.8f;
                    }

                    // Slight noise modulation for fractal-like peninsulas and bays
                    Point2D pt = mesh.CellSites[nb];
                    float nVal = PeriodicFbm(pt.X, pt.Y, mesh.WorldWidth, mesh.WorldHeight, data.Config.Seed + 101, octaves: 3);
                    step += (0.5f - nVal) * 0.7f;

                    heap.Push(nb, continentId, cost + Math.Max(0.05f, step));
                }
            }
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
                    for (int i = 1; i < numContinents; i++)
                        weights[i] = 0.28 / (numContinents - 1) * (0.7 + rng.NextDouble() * 0.6);
                    break;

                case ContinentDistributionMode.Eurasia:
                    // Decreasing power-law sizes inspired by Earth's continents
                    weights[0] = 0.44;
                    double remaining = 0.56;
                    for (int i = 1; i < numContinents; i++)
                    {
                        double frac = i == numContinents - 1 ? 1.0 : (0.42 + rng.NextDouble() * 0.16);
                        weights[i] = remaining * frac;
                        remaining -= weights[i];
                    }
                    break;

                case ContinentDistributionMode.Archipelago:
                    for (int i = 0; i < numContinents; i++)
                        weights[i] = 0.5 + rng.NextDouble() * 1.2;
                    break;

                case ContinentDistributionMode.Balanced:
                default:
                    for (int i = 0; i < numContinents; i++)
                        weights[i] = 0.85 + rng.NextDouble() * 0.30;
                    break;
            }

            double weightSum = 0.0;
            for (int i = 0; i < numContinents; i++) weightSum += weights[i];

            int assigned = 0;
            for (int i = 0; i < numContinents; i++)
            {
                budgets[i] = Math.Max(1, (int)Math.Floor((weights[i] / weightSum) * totalLand));
                assigned += budgets[i];
            }

            // Assign rounding remainder to largest continent
            int diff = totalLand - assigned;
            budgets[0] = Math.Max(1, budgets[0] + diff);
            return budgets;
        }

        private static void ComputeCoastlinesAndDistances(WorldMapData data)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            int numEdges = mesh.NumEdges;

            var queue = new Queue<int>(numCells);
            var visited = new bool[numCells];

            for (int edgeId = 0; edgeId < numEdges; edgeId++)
            {
                mesh.GetEdgeCells(edgeId, out int cA, out int cB);
                bool isCoast = data.CellIsLand[cA] != data.CellIsLand[cB];
                data.EdgeIsCoastline[edgeId] = isCoast;

                if (isCoast)
                {
                    if (!visited[cA])
                    {
                        visited[cA] = true;
                        data.CellCoastDistance[cA] = data.CellIsLand[cA] ? 1 : -1;
                        queue.Enqueue(cA);
                    }
                    if (!visited[cB])
                    {
                        visited[cB] = true;
                        data.CellCoastDistance[cB] = data.CellIsLand[cB] ? 1 : -1;
                        queue.Enqueue(cB);
                    }
                }
            }

            Span<int> neighbors = stackalloc int[64];
            while (queue.Count > 0)
            {
                int cell = queue.Dequeue();
                bool cellLand = data.CellIsLand[cell];
                int curDist = data.CellCoastDistance[cell];
                int nextDist = cellLand ? curDist + 1 : curDist - 1;

                int nCount = mesh.GetCellNeighbors(cell, neighbors);
                int limit = Math.Min(nCount, neighbors.Length);
                for (int i = 0; i < limit; i++)
                {
                    int nb = neighbors[i];
                    if (visited[nb] || data.CellIsLand[nb] != cellLand)
                        continue;

                    visited[nb] = true;
                    data.CellCoastDistance[nb] = nextDist;
                    queue.Enqueue(nb);
                }
            }
        }

        private static void GenerateElevationAndClimate(WorldMapData data, Random rng)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            int numEdges = mesh.NumEdges;

            // Propagate tectonic stress inward from plate boundaries via decaying multi-ring BFS
            var tectonicUplift = new float[numCells];
            var stressQueue = new Queue<int>(numCells / 4);
            var inQueue = new bool[numCells];

            for (int edgeId = 0; edgeId < numEdges; edgeId++)
            {
                PlateBoundaryType bType = data.EdgePlateBoundary[edgeId];
                if (bType == PlateBoundaryType.None) continue;

                mesh.GetEdgeCells(edgeId, out int cA, out int cB);
                float stress = Math.Abs(data.EdgeBoundaryStress[edgeId]);

                float deltaA = 0f;
                float deltaB = 0f;

                if (bType == PlateBoundaryType.Convergent)
                {
                    // Continent-continent collision -> high mountains on both sides;
                    // Ocean-continent subduction -> coastal cordillera on land side, deep trench on ocean side.
                    bool landA = data.CellIsLand[cA];
                    bool landB = data.CellIsLand[cB];

                    if (landA && landB)
                    {
                        deltaA = stress * 0.95f;
                        deltaB = stress * 0.95f;
                    }
                    else if (landA && !landB)
                    {
                        deltaA = stress * 0.80f;
                        deltaB = -stress * 0.45f; // subduction trench
                    }
                    else if (!landA && landB)
                    {
                        deltaA = -stress * 0.45f;
                        deltaB = stress * 0.80f;
                    }
                    else
                    {
                        // Oceanic-oceanic island arc / trench pair
                        deltaA = stress * 0.25f;
                        deltaB = -stress * 0.30f;
                    }
                }
                else if (bType == PlateBoundaryType.Divergent)
                {
                    // Mid-ocean ridges on ocean floor; rift valleys on continents
                    deltaA = data.CellIsLand[cA] ? -stress * 0.25f : stress * 0.28f;
                    deltaB = data.CellIsLand[cB] ? -stress * 0.25f : stress * 0.28f;
                }

                if (Math.Abs(deltaA) > Math.Abs(tectonicUplift[cA]))
                {
                    tectonicUplift[cA] = deltaA;
                    if (!inQueue[cA]) { inQueue[cA] = true; stressQueue.Enqueue(cA); }
                }
                if (Math.Abs(deltaB) > Math.Abs(tectonicUplift[cB]))
                {
                    tectonicUplift[cB] = deltaB;
                    if (!inQueue[cB]) { inQueue[cB] = true; stressQueue.Enqueue(cB); }
                }
            }

            // Diffuse uplift across ~3-4 cell rings with exponential decay to form foothills & mountain belts
            Span<int> neighbors = stackalloc int[64];
            var nextUplift = new float[numCells];
            Array.Copy(tectonicUplift, nextUplift, numCells);

            for (int pass = 0; pass < 3; pass++)
            {
                for (int c = 0; c < numCells; c++)
                {
                    float cur = tectonicUplift[c];
                    if (Math.Abs(cur) < 0.04f) continue;

                    float propagated = cur * 0.58f;
                    int nCount = mesh.GetCellNeighbors(c, neighbors);
                    int limit = Math.Min(nCount, neighbors.Length);
                    for (int i = 0; i < limit; i++)
                    {
                        int nb = neighbors[i];
                        if (data.CellIsLand[nb] != data.CellIsLand[c]) continue;
                        if (Math.Abs(propagated) > Math.Abs(nextUplift[nb]))
                        {
                            nextUplift[nb] = propagated;
                        }
                    }
                }
                Array.Copy(nextUplift, tectonicUplift, numCells);
            }

            // Combine coastal profile + tectonic orogeny + periodic fBM noise
            int maxInlandDist = 1;
            int maxOceanDepthDist = 1;
            for (int c = 0; c < numCells; c++)
            {
                int d = data.CellCoastDistance[c];
                if (d > maxInlandDist) maxInlandDist = d;
                if (-d > maxOceanDepthDist) maxOceanDepthDist = -d;
            }

            float mountainScale = data.Config.PlateBoundaryMountainStrength;
            float noiseAmp = data.Config.ElevationNoiseAmplitude;
            int noiseSeed = data.Config.Seed + 7919;

            for (int c = 0; c < numCells; c++)
            {
                Point2D pt = mesh.CellSites[c];
                float fbm = PeriodicFbm(pt.X, pt.Y, mesh.WorldWidth, mesh.WorldHeight, noiseSeed, octaves: 4);
                float signedNoise = (fbm - 0.5f) * 2.0f * noiseAmp;

                float elev;
                if (data.CellIsLand[c])
                {
                    float inlandT = Math.Min(1f, (float)data.CellCoastDistance[c] / Math.Max(4f, maxInlandDist));
                    float baseLand = 0.04f + 0.32f * (float)Math.Sqrt(inlandT);
                    elev = baseLand + tectonicUplift[c] * mountainScale + signedNoise;
                    elev = Math.Max(0.01f, Math.Min(1.0f, elev));
                }
                else
                {
                    float depthT = Math.Min(1f, (float)(-data.CellCoastDistance[c]) / Math.Max(3f, maxOceanDepthDist));
                    float baseOcean = -0.05f - 0.65f * (float)Math.Sqrt(depthT);
                    elev = baseOcean + tectonicUplift[c] * (mountainScale * 0.5f) + signedNoise * 0.5f;
                    elev = Math.Max(-1.0f, Math.Min(-0.01f, elev));
                }

                data.CellElevation[c] = elev;

                // Latitude in [-1, +1] and temperature in [0, 1] with altitude lapse rate
                float lat = (float)((pt.Y / mesh.WorldHeight) * 2.0 - 1.0);
                data.CellLatitude[c] = lat;
                float latTemp = 1.0f - Math.Abs(lat);
                float altitudeCooling = data.CellIsLand[c] ? Math.Max(0f, elev) * 0.45f : 0f;
                data.CellTemperature[c] = Clamp01(latTemp - altitudeCooling);
            }

            // Compute dual triangle (Voronoi vertex) elevations as average of their 3 bounding cells
            int numTris = mesh.NumTriangles;
            for (int t = 0; t < numTris; t++)
            {
                mesh.GetTriangleCells(t, out int c0, out int c1, out int c2);
                data.TriangleElevation[t] = (data.CellElevation[c0] + data.CellElevation[c1] + data.CellElevation[c2]) / 3.0f;
            }
        }

        /// <summary>
        /// Deterministic farthest-point sampling over existing mesh cells (respecting cylindrical X distance)
        /// so tectonic plates and continent seeds are naturally spread across the globe.
        /// </summary>
        private static int[] PickWellSpacedSeedCells(
            DualMesh.DualMesh mesh,
            int count,
            Random rng,
            bool[] preferredPlateFilter)
        {
            int numCells = mesh.NumCells;
            var candidates = new List<int>(numCells);
            for (int c = 0; c < numCells; c++)
            {
                if (preferredPlateFilter != null && !preferredPlateFilter[c])
                    continue;
                if (!mesh.CellIsBoundary[c])
                    candidates.Add(c);
            }

            if (candidates.Count < count)
            {
                candidates.Clear();
                for (int c = 0; c < numCells; c++)
                {
                    if (preferredPlateFilter == null || preferredPlateFilter[c])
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

            // Pick first seed randomly among candidates
            int firstIdx = rng.Next(candidates.Count);
            seeds[0] = candidates[firstIdx];

            // For each subsequent seed, sample a deterministic pool or pick farthest with slight jitter
            for (int s = 1; s < count; s++)
            {
                Point2D prevPos = mesh.CellSites[seeds[s - 1]];
                double bestScore = -1.0;
                int bestCandIdx = 0;

                for (int i = 0; i < candidates.Count; i++)
                {
                    int cell = candidates[i];
                    double dSq = mesh.DistanceSquared(mesh.CellSites[cell], prevPos);
                    if (dSq < minDistSq[i]) minDistSq[i] = dSq;

                    // Small random multiplier keeps spacing natural without looking grid-locked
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
        /// Deterministic horizontally periodic fBM value noise in [0, 1] (zero seam discontinuity across x=0/Width).
        /// </summary>
        private static float PeriodicFbm(double x, double y, double worldWidth, double worldHeight, int seed, int octaves)
        {
            double nx = x / worldWidth;
            double ny = y / worldHeight;
            double total = 0.0;
            double amplitude = 0.5;
            double norm = 0.0;
            int periodX = 6;
            int periodY = 4;

            for (int o = 0; o < octaves; o++)
            {
                total += amplitude * PeriodicValueNoise2D(nx * periodX, ny * periodY, periodX, seed + o * 1013);
                norm += amplitude;
                amplitude *= 0.5;
                periodX *= 2;
                periodY *= 2;
            }

            return (float)(total / norm);
        }

        private static double PeriodicValueNoise2D(double x, double y, int periodX, int seed)
        {
            int x0 = (int)Math.Floor(x);
            int y0 = (int)Math.Floor(y);
            double fx = x - x0;
            double fy = y - y0;

            // Quintic smoothstep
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

        private static int configPlateCount(WorldGenerationConfig cfg) => Math.Max(2, cfg.NumTectonicPlates);

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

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

        /// <summary>Compact zero-object-allocation binary min-heap for flood-fill passes.</summary>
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
    }
}
