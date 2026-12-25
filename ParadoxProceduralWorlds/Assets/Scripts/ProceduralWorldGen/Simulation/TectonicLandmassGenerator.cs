using System;
using System.Collections.Generic;
using ProceduralWorldGen.DualMesh;

namespace ProceduralWorldGen.Simulation
{
    /// <summary>
    /// Deterministic, emergent tectonic &amp; landmass generator operating directly on <see cref="DualMesh"/>.
    ///
    /// Geological model:
    /// 1. Rigid tectonic plates with spherical Euler-pole rotation (<c>v = omega x r</c> projected to local East/North tangents).
    /// 2. Individual per-cell crust type (Continental vs Oceanic), allowing a single plate to span both continents,
    ///    submerged continental shelves, and deep oceanic basins.
    /// 3. Crust-aware boundary physics: Continental-Continental collision (Himalayas), Oceanic-Continental subduction (Andes),
    ///    Oceanic-Oceanic island arcs (Japan), Divergent mid-ocean ridges &amp; continental rifts, and Transform faults.
    /// 4. Multi-epoch coarse paleo-tectonic simulations generating eroded ancient craton mountain belts (Urals / Appalachians).
    /// 5. Stationary mantle plume hotspots tracing volcanic island / seamount chains along plate motion (Hawaiian chains).
    /// </summary>
    public static class TectonicLandmassGenerator
    {
        public static WorldMapData GenerateWorld(WorldGenerationConfig config, IDelaunayTriangulator triangulator = null)
        {
            Point2D[] sites = GenerateSites(config);
            DualMesh.DualMesh mesh = DualMeshBuilder.Build(sites, config.ToDualMeshBuildOptions(), triangulator);
            return GenerateOnMesh(mesh, config, triangulator);
        }

        public static WorldMapData GenerateOnMesh(
            DualMesh.DualMesh mesh,
            WorldGenerationConfig config,
            IDelaunayTriangulator triangulator = null)
        {
            var data = new WorldMapData(mesh, config);
            var rng = new Random(config.Seed);

            // 1. Modern tectonic plates + spherical Euler pole velocity field
            GenerateTectonicPlates(data, rng);
            ComputeCellPlateVelocities(data);

            // 2. Continents & landmasses (with randomly selected Eurasia ~50% + decreasing sizes),
            //    followed by per-cell crust assignment (Continental land + shelves vs Oceanic basins)
            GenerateContinents(data, rng);
            AssignPerCellCrustAndCoastlines(data);

            // 3. Classify modern plate boundaries using BOTH Euler velocity and per-cell crust types
            ClassifyPlateBoundaries(data);

            // 4. Coarse paleo-tectonic epochs -> ancient eroded craton mountain sutures (Urals / Appalachians)
            GenerateAncientOrogeny(data, rng, triangulator);

            // 5. Mantle plume hotspots & volcanic island/seamount tracks
            GenerateHotspots(data, rng);

            // 6. Emergent elevation (shelves, active orogeny, trenches, ridges, rifts, ancient ranges, hotspots, periodic fBM)
            //    + latitude/altitude temperature
            GenerateElevationAndClimate(data);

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

        #region 1. Tectonic Plates & Spherical Euler-Pole Rotation

        private static void GenerateTectonicPlates(WorldMapData data, Random rng)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            int numPlates = Math.Max(2, Math.Min(Math.Max(2, data.Config.NumTectonicPlates), numCells));

            int[] seedCells = PickWellSpacedSeedCells(mesh, numPlates, rng, preferredFilter: null);
            var plates = new TectonicPlate[numPlates];
            int numContinental = Math.Max(1, Math.Min(numPlates - 1, (int)Math.Round(numPlates * data.Config.ContinentalPlateRatio)));

            int[] plateOrder = new int[numPlates];
            for (int i = 0; i < numPlates; i++) plateOrder[i] = i;
            Shuffle(plateOrder, rng);
            var isContinentalPlate = new bool[numPlates];
            for (int i = 0; i < numContinental; i++) isContinentalPlate[plateOrder[i]] = true;

            for (int p = 0; p < numPlates; p++)
            {
                // Uniformly distributed unit Euler rotation pole on the sphere
                SampleUnitSphere(rng, out double px, out double py, out double pz);
                // Angular speed (signed for CW vs CCW rotation around Euler pole)
                double omega = (0.45 + rng.NextDouble() * 0.65) * (rng.Next(2) == 0 ? 1.0 : -1.0);
                bool continental = isContinentalPlate[p];

                Point2D seedPt = mesh.CellSites[seedCells[p]];
                EvaluateSphericalVelocity(seedPt, mesh.WorldWidth, mesh.WorldHeight, px, py, pz, omega, out double vx, out double vy);

                plates[p] = new TectonicPlate
                {
                    Id = p,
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
                    BaseElevation = continental ? 0.10f : -0.52f
                };
            }

            // Organic priority flood-fill across the dual mesh (seamlessly crosses cylindrical seam)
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

                    float stepCost = 0.35f + (float)(rng.NextDouble() * 1.45);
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

        /// <summary>
        /// Projects rigid-body spherical rotation <c>v = (omega * pole) x r</c> at equirectangular point
        /// <paramref name="pt"/> onto local East (+X) and North (+Y) tangent vectors.
        /// </summary>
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
            // Clamp latitude slightly inside poles so tangent basis remains well-defined
            double lat = ((pt.Y / height) - 0.5) * Math.PI * 0.96;

            double cosLat = Math.Cos(lat);
            double sinLat = Math.Sin(lat);
            double cosLon = Math.Cos(lon);
            double sinLon = Math.Sin(lon);

            // Unit position vector on sphere
            double rx = cosLat * cosLon;
            double ry = cosLat * sinLon;
            double rz = sinLat;

            // v = (omega * pole) x r
            double wx = poleX * omega;
            double wy = poleY * omega;
            double wz = poleZ * omega;

            double vx = wy * rz - wz * ry;
            double vy = wz * rx - wx * rz;
            double vz = wx * ry - wy * rx;

            // Local East unit tangent = (-sinLon, cosLon, 0)
            velEast = vx * (-sinLon) + vy * cosLon;

            // Local North unit tangent = (-sinLat * cosLon, -sinLat * sinLon, cosLat)
            velNorth = vx * (-sinLat * cosLon) + vy * (-sinLat * sinLon) + vz * cosLat;
        }

        #endregion

        #region 2. Continents, Randomly Selected Eurasia, & Per-Cell Crust

        private static void GenerateContinents(WorldMapData data, Random rng)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            float landRatio = Clamp01(data.Config.LandToWaterRatio);
            int targetTotalLand = Math.Max(1, Math.Min(numCells - 1, (int)Math.Round(numCells * landRatio)));
            int numContinents = Math.Max(1, Math.Min(data.Config.NumContinents, targetTotalLand));
            data.NumContinents = numContinents;

            int[] sortedBudgets = ComputeContinentBudgets(targetTotalLand, numContinents, data.Config.ContinentDistribution, rng);

            // Randomly choose which continent slot gets the major "Eurasia" budget (~50% of landmass),
            // with remaining continents assigned in decreasing size order across the other slots.
            int majorSlot = 0;
            if (data.Config.ContinentDistribution == ContinentDistributionMode.Eurasia ||
                data.Config.ContinentDistribution == ContinentDistributionMode.Megacontinent)
            {
                majorSlot = rng.Next(numContinents);
                data.MajorContinentId = majorSlot + 1;
            }
            else
            {
                data.MajorContinentId = 0;
            }

            var budgetsBySlot = new int[numContinents];
            budgetsBySlot[majorSlot] = sortedBudgets[0];
            int rank = 1;
            for (int slot = 0; slot < numContinents; slot++)
            {
                if (slot == majorSlot) continue;
                budgetsBySlot[slot] = sortedBudgets[rank++];
            }

            // Prefer seeding continents on predominantly continental plates
            var onContinentalPlate = new bool[numCells];
            int contPlateCells = 0;
            for (int c = 0; c < numCells; c++)
            {
                int p = data.CellPlateId[c];
                if (p >= 0 && data.Plates[p].IsContinental)
                {
                    onContinentalPlate[c] = true;
                    contPlateCells++;
                }
            }

            int[] seedCells = PickWellSpacedSeedCells(
                mesh,
                numContinents,
                rng,
                preferredFilter: contPlateCells >= numContinents ? onContinentalPlate : null);

            var claimed = new bool[numCells];
            var groupCount = new int[numContinents + 1];
            var seedPlate = new int[numContinents + 1];
            var heap = new MinFloatHeap(numCells * 2);
            Span<int> neighbors = stackalloc int[64];

            for (int slot = 0; slot < numContinents; slot++)
            {
                int continentId = slot + 1; // 0 reserved for Ocean
                int seed = seedCells[slot];
                claimed[seed] = true;
                data.CellContinentId[seed] = continentId;
                data.CellIsLand[seed] = true;
                groupCount[continentId] = 1;
                seedPlate[continentId] = data.CellPlateId[seed];
                heap.Push(seed, continentId, 0f);
            }

            float plateBias = Clamp01(data.Config.PlateCohesionBias);
            int totalLandClaimed = numContinents;
            int noiseSeed = data.Config.Seed + 101;

            while (heap.Count > 0 && totalLandClaimed < targetTotalLand)
            {
                heap.Pop(out int cell, out int continentId, out float cost);

                if (groupCount[continentId] >= budgetsBySlot[continentId - 1])
                    continue;

                int nCount = mesh.GetCellNeighbors(cell, neighbors);
                int limit = Math.Min(nCount, neighbors.Length);
                for (int i = 0; i < limit; i++)
                {
                    int nb = neighbors[i];
                    if (claimed[nb]) continue;

                    // Discourage continents from hard-gluing into the North/South map edges
                    if (mesh.CellIsBoundary[nb] && rng.NextDouble() < 0.80)
                        continue;

                    if (groupCount[continentId] >= budgetsBySlot[continentId - 1])
                        break;

                    claimed[nb] = true;
                    data.CellContinentId[nb] = continentId;
                    data.CellIsLand[nb] = true;
                    groupCount[continentId]++;
                    totalLandClaimed++;

                    float step = 0.25f + (float)(rng.NextDouble() * 1.25);
                    int nbPlate = data.CellPlateId[nb];
                    if (nbPlate != seedPlate[continentId])
                    {
                        step += plateBias * 1.15f;
                    }
                    if (nbPlate >= 0 && !data.Plates[nbPlate].IsContinental)
                    {
                        step += plateBias * 0.85f;
                    }

                    Point2D pt = mesh.CellSites[nb];
                    float nVal = PeriodicFbm(pt.X, pt.Y, mesh.WorldWidth, mesh.WorldHeight, noiseSeed, octaves: 3);
                    step += (0.5f - nVal) * 0.75f;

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
                    // (e.g. for 7 continents: ~50%, 16%, 12%, 9%, 6%, 4%, 3%)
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
                        // Ensure strict non-increasing order for slots 1..N-1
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

        /// <summary>
        /// Computes coastlines, signed coastal BFS distance, and individual per-cell crust type:
        /// - All landmass cells have Continental crust.
        /// - Shallow continental shelves (1-2 ocean rings off coastlines on continental-bearing plates)
        ///   also carry Continental crust (submerged granitic shelf), while deep oceans carry Oceanic crust.
        /// - Updates each plate's <c>ContinentalCellFraction</c> and <c>DominantCrust</c> from actual cells.
        /// </summary>
        private static void AssignPerCellCrustAndCoastlines(WorldMapData data)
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

            // Assign per-cell crust type: land + shallow continental shelf (-1..-2 rings) = Continental; deep ocean = Oceanic.
            int shelfRings = Math.Max(1, (int)Math.Round(Math.Sqrt(numCells / 4000.0)));
            var plateContCounts = new int[data.NumPlates];

            for (int c = 0; c < numCells; c++)
            {
                int p = data.CellPlateId[c];
                bool isShelf = !data.CellIsLand[c] && data.CellCoastDistance[c] >= -shelfRings && data.CellCoastDistance[c] < 0;
                bool isContCrust = data.CellIsLand[c] || (isShelf && p >= 0 && data.Plates[p].IsContinental);

                data.CellCrustType[c] = isContCrust ? CrustType.Continental : CrustType.Oceanic;
                if (isContCrust && p >= 0)
                    plateContCounts[p]++;
            }

            for (int p = 0; p < data.NumPlates; p++)
            {
                var plate = data.Plates[p];
                plate.ContinentalCellFraction = plate.CellCount > 0 ? (float)plateContCounts[p] / plate.CellCount : 0f;
                plate.DominantCrust = plate.ContinentalCellFraction >= 0.30f ? CrustType.Continental : CrustType.Oceanic;
                data.Plates[p] = plate;
            }
        }

        #endregion

        #region 3. Crust-Aware Plate Boundary Classification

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

                // Unit normal from cA -> cB respecting cylindrical X wrap-around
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

                // Use local spherical-Euler velocity at each cell across the boundary
                double rvx = data.CellPlateVelX[cA] - data.CellPlateVelX[cB];
                double rvy = data.CellPlateVelY[cA] - data.CellPlateVelY[cB];

                // Positive = converging toward boundary, Negative = diverging apart
                double convergence = rvx * nx + rvy * ny;
                double shear = Math.Abs(rvx * ny - rvy * nx);

                data.EdgeBoundaryStress[edgeId] = (float)convergence;

                bool contA = data.CellCrustType[cA] == CrustType.Continental;
                bool contB = data.CellCrustType[cB] == CrustType.Continental;

                if (convergence > 0.18 && convergence >= shear * 0.55)
                {
                    if (contA && contB)
                        data.EdgePlateBoundary[edgeId] = PlateBoundaryType.ConvergentCollision;
                    else if (contA != contB)
                        data.EdgePlateBoundary[edgeId] = PlateBoundaryType.ConvergentSubduction;
                    else
                        data.EdgePlateBoundary[edgeId] = PlateBoundaryType.ConvergentOceanicArc;
                }
                else if (convergence < -0.18 && -convergence >= shear * 0.55)
                {
                    data.EdgePlateBoundary[edgeId] = (contA && contB)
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

        #region 4. Multi-Epoch Coarse Paleo-Tectonic Ancient Orogeny (Urals / Appalachians)

        /// <summary>
        /// Runs 1-2 lightweight coarse-mesh tectonic simulations representing ancient geological epochs
        /// (hundreds of millions of years ago). Convergent collision sutures from those ancient plates
        /// are projected onto surviving continental cratons as broader, eroded inland mountain belts
        /// (like the Urals, Appalachians, and Caledonides).
        /// </summary>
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

                // Age erosion factor: older epochs are lower and wider than younger paleo-belts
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
                GenerateTectonicPlates(coarseData, epochRng);
                ComputeCellPlateVelocities(coarseData);

                // Project coarse convergent plate sutures onto the fine mesh's surviving continental crust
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

                    // Sample along the dual Voronoi boundary edge (between the two adjacent coarse triangle centroids)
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

                        // Ancient orogeny survives on continental cratons (oceanic crust is recycled)
                        if (data.CellCrustType[fineCell] == CrustType.Continental)
                        {
                            if (intensity > data.CellAncientOrogeny[fineCell])
                                data.CellAncientOrogeny[fineCell] = intensity;

                            if (prevFine >= 0 && prevFine != fineCell)
                            {
                                // Mark fine edge as ancient suture if directly adjacent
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

            // Smooth/widen ancient belts over several cell rings (reflecting hundreds of millions of years of erosion)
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

        #region 5. Mantle Plume Hotspots & Volcanic Island Chains (Hawaii / Yellowstone)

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

            // Keep hotspots away from extreme polar rim rows
            var interiorFilter = new bool[numCells];
            for (int c = 0; c < numCells; c++)
            {
                double yNorm = mesh.CellSites[c].Y / mesh.WorldHeight;
                interiorFilter[c] = !mesh.CellIsBoundary[c] && yNorm > 0.10 && yNorm < 0.90;
            }

            int[] plumeCells = PickWellSpacedSeedCells(mesh, count, rng, interiorFilter);
            var tracks = new HotspotTrack[count];
            Span<int> neighbors = stackalloc int[64];

            int chainSteps = 10;
            double stepDist = Math.Max(avgSpacing * 1.4, mesh.WorldWidth * 0.011);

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

                    // Stop chain if it crosses onto a different tectonic plate
                    if (s > 0 && data.CellPlateId[curCell] != plateId)
                        break;

                    if (trackCells.Count == 0 || trackCells[trackCells.Count - 1] != curCell)
                    {
                        trackCells.Add(curCell);
                        trackPositions.Add(curPos);

                        // Youngest plume head (s=0) is strongest; older islands subside along the track
                        float ageDecay = (float)Math.Exp(-s * 0.24);
                        if (ageDecay > data.CellHotspotIntensity[curCell])
                            data.CellHotspotIntensity[curCell] = ageDecay;

                        // Give volcanic shield a small 1-ring flank footprint
                        int nCount = mesh.GetCellNeighbors(curCell, neighbors);
                        int limit = Math.Min(nCount, neighbors.Length);
                        float flank = ageDecay * 0.45f;
                        for (int k = 0; k < limit; k++)
                        {
                            int nb = neighbors[k];
                            if (flank > data.CellHotspotIntensity[nb])
                                data.CellHotspotIntensity[nb] = flank;
                        }
                    }

                    // Advance downstream along local plate velocity vector (plate carries older volcanoes forward)
                    double vx = data.CellPlateVelX[curCell];
                    double vy = data.CellPlateVelY[curCell];
                    double vLen = Math.Sqrt(vx * vx + vy * vy);
                    if (vLen < 1e-4) break;

                    double nx = curPos.X + (vx / vLen) * stepDist;
                    double ny = curPos.Y + (vy / vLen) * stepDist;
                    if (ny <= mesh.WorldHeight * 0.03 || ny >= mesh.WorldHeight * 0.97)
                        break;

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
        }

        #endregion

        #region 6. Emergent Elevation & Climate

        private static void GenerateElevationAndClimate(WorldMapData data)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            int numEdges = mesh.NumEdges;

            var tectonicUplift = new float[numCells];

            for (int edgeId = 0; edgeId < numEdges; edgeId++)
            {
                PlateBoundaryType bType = data.EdgePlateBoundary[edgeId];
                if (bType == PlateBoundaryType.None) continue;

                mesh.GetEdgeCells(edgeId, out int cA, out int cB);
                float stress = Math.Min(1.5f, Math.Abs(data.EdgeBoundaryStress[edgeId]));

                float deltaA = 0f;
                float deltaB = 0f;

                switch (bType)
                {
                    case PlateBoundaryType.ConvergentCollision:
                        // Continental-continental collision (Himalayas): huge uplift on both sides
                        deltaA = stress * 1.05f;
                        deltaB = stress * 1.05f;
                        break;

                    case PlateBoundaryType.ConvergentSubduction:
                        // Oceanic-continental subduction (Andes): cordillera on continental side, deep trench on oceanic side
                        if (data.CellCrustType[cA] == CrustType.Continental)
                        {
                            deltaA = stress * 0.88f;
                            deltaB = -stress * 0.55f;
                        }
                        else
                        {
                            deltaA = -stress * 0.55f;
                            deltaB = stress * 0.88f;
                        }
                        break;

                    case PlateBoundaryType.ConvergentOceanicArc:
                        // Oceanic-oceanic subduction (Japan/Mariana): volcanic arc on faster/overriding side, trench on subducting side
                        if (data.Plates[data.CellPlateId[cA]].Speed >= data.Plates[data.CellPlateId[cB]].Speed)
                        {
                            deltaA = stress * 0.58f;
                            deltaB = -stress * 0.52f;
                        }
                        else
                        {
                            deltaA = -stress * 0.52f;
                            deltaB = stress * 0.58f;
                        }
                        break;

                    case PlateBoundaryType.DivergentRidge:
                        // Mid-ocean ridge elevates seafloor
                        deltaA = stress * 0.32f;
                        deltaB = stress * 0.32f;
                        break;

                    case PlateBoundaryType.DivergentRift:
                        // Continental rift valley drops elevation
                        deltaA = -stress * 0.28f;
                        deltaB = -stress * 0.28f;
                        break;

                    case PlateBoundaryType.Transform:
                        deltaA = stress * 0.16f;
                        deltaB = -stress * 0.10f;
                        break;
                }

                if (Math.Abs(deltaA) > Math.Abs(tectonicUplift[cA])) tectonicUplift[cA] = deltaA;
                if (Math.Abs(deltaB) > Math.Abs(tectonicUplift[cB])) tectonicUplift[cB] = deltaB;
            }

            // Diffuse active tectonic uplift/trenches across a scale-appropriate belt width
            int diffusionRings = Math.Max(3, Math.Min(8, (int)Math.Round(Math.Sqrt(numCells / 3000.0) * 2.2)));
            Span<int> neighbors = stackalloc int[64];
            var nextUplift = new float[numCells];
            Array.Copy(tectonicUplift, nextUplift, numCells);

            for (int pass = 0; pass < diffusionRings; pass++)
            {
                for (int c = 0; c < numCells; c++)
                {
                    float cur = tectonicUplift[c];
                    if (Math.Abs(cur) < 0.03f) continue;

                    float propagated = cur * 0.66f;
                    int nCount = mesh.GetCellNeighbors(c, neighbors);
                    int limit = Math.Min(nCount, neighbors.Length);
                    for (int i = 0; i < limit; i++)
                    {
                        int nb = neighbors[i];
                        if (data.CellCrustType[nb] != data.CellCrustType[c]) continue;
                        if (Math.Abs(propagated) > Math.Abs(nextUplift[nb]))
                            nextUplift[nb] = propagated;
                    }
                }
                Array.Copy(nextUplift, tectonicUplift, numCells);
            }

            int maxInlandDist = 1;
            int maxOceanDepthDist = 1;
            for (int c = 0; c < numCells; c++)
            {
                int d = data.CellCoastDistance[c];
                if (d > maxInlandDist) maxInlandDist = d;
                if (-d > maxOceanDepthDist) maxOceanDepthDist = -d;
            }

            float mountainScale = data.Config.PlateBoundaryMountainStrength;
            float ancientScale = data.Config.AncientOrogenyStrength;
            float noiseAmp = data.Config.ElevationNoiseAmplitude;
            int noiseSeed = data.Config.Seed + 7919;

            for (int c = 0; c < numCells; c++)
            {
                Point2D pt = mesh.CellSites[c];
                float fbm = PeriodicFbm(pt.X, pt.Y, mesh.WorldWidth, mesh.WorldHeight, noiseSeed, octaves: 4);
                float signedNoise = (fbm - 0.5f) * 2.0f * noiseAmp;
                float hotspotBoost = data.CellHotspotIntensity[c];
                float ancientBoost = data.CellAncientOrogeny[c] * ancientScale;

                float elev;
                if (data.CellIsLand[c])
                {
                    float inlandT = Math.Min(1f, (float)data.CellCoastDistance[c] / Math.Max(4f, maxInlandDist));
                    float baseLand = 0.04f + 0.24f * (float)Math.Sqrt(inlandT);
                    elev = baseLand
                         + tectonicUplift[c] * mountainScale
                         + ancientBoost
                         + hotspotBoost * 0.45f
                         + signedNoise;
                    elev = Math.Max(0.01f, Math.Min(1.0f, elev));
                }
                else
                {
                    float depthT = Math.Min(1f, (float)(-data.CellCoastDistance[c]) / Math.Max(3f, maxOceanDepthDist));
                    // Submerged continental shelf stays much shallower than abyssal oceanic crust
                    float baseOcean = (data.CellCrustType[c] == CrustType.Continental)
                        ? (-0.04f - 0.16f * (float)Math.Sqrt(depthT))
                        : (-0.28f - 0.52f * (float)Math.Sqrt(depthT));

                    elev = baseOcean
                         + tectonicUplift[c] * (mountainScale * 0.65f)
                         + hotspotBoost * 0.72f
                         + signedNoise * 0.45f;

                    // Strong active hotspot plumes or oceanic volcanic arcs can breach sea level as volcanic islands!
                    if (hotspotBoost > 0.58f && elev > 0.02f)
                    {
                        data.CellIsLand[c] = true;
                        elev = Math.Min(0.75f, elev);
                    }
                    else
                    {
                        elev = Math.Max(-1.0f, Math.Min(-0.01f, elev));
                    }
                }

                data.CellElevation[c] = elev;

                float lat = (float)((pt.Y / mesh.WorldHeight) * 2.0 - 1.0);
                data.CellLatitude[c] = lat;
                float latTemp = 1.0f - Math.Abs(lat);
                float altitudeCooling = data.CellIsLand[c] ? Math.Max(0f, elev) * 0.48f : 0f;
                data.CellTemperature[c] = Clamp01(latTemp - altitudeCooling);
            }

            // Refresh coastline edges in case hotspot volcanic islands breached sea level
            for (int e = 0; e < numEdges; e++)
            {
                mesh.GetEdgeCells(e, out int cA, out int cB);
                data.EdgeIsCoastline[e] = data.CellIsLand[cA] != data.CellIsLand[cB];
            }

            int numTris = mesh.NumTriangles;
            for (int t = 0; t < numTris; t++)
            {
                mesh.GetTriangleCells(t, out int c0, out int c1, out int c2);
                data.TriangleElevation[t] = (data.CellElevation[c0] + data.CellElevation[c1] + data.CellElevation[c2]) / 3.0f;
            }
        }

        #endregion

        #region Sampling, Noise, & Min-Heap Utilities

        private static void SampleUnitSphere(Random rng, out double x, out double y, out double z)
        {
            z = rng.NextDouble() * 2.0 - 1.0;
            double theta = rng.NextDouble() * Math.PI * 2.0;
            double r = Math.Sqrt(Math.Max(0.0, 1.0 - z * z));
            x = r * Math.Cos(theta);
            y = r * Math.Sin(theta);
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
                Point2D prevPos = mesh.CellSites[seeds[s - 1]];
                double bestScore = -1.0;
                int bestCandIdx = 0;

                for (int i = 0; i < candidates.Count; i++)
                {
                    int cell = candidates[i];
                    double dSq = mesh.DistanceSquared(mesh.CellSites[cell], prevPos);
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
