using System;
using System.Collections.Generic;
using ProceduralWorldGen.DualMesh;

namespace ProceduralWorldGen.Simulation
{
    /// <summary>
    /// Deterministic, engine-agnostic hierarchical spatial consolidation &amp; emergent civilization simulator:
    /// 1. Consolidates fine <see cref="DualMesh"/> cells into adaptive natural-border <b>Provinces</b> &amp; <b>Sea Zones</b>
    ///    (smaller &amp; denser in fertile river valleys/coasts/islands; larger in deserts, tundra, and open ocean;
    ///    snapping cleanly along coastlines, major Voronoi rivers, mountain ridges, and biome boundaries).
    /// 2. Aggregates Provinces into natural <b>States / Duchies</b> and macro <b>Regions / Super-Regions</b>.
    /// 3. Seeds <b>"Guns, Germs, &amp; Steel"</b> Civilization Cradles based on soil fertility, alluvial rivers,
    ///    continental domesticable megafauna (Horses/Cattle/Sheep/Camels/Elephants/Llamas), and Bronze/Iron metallurgy,
    ///    then expands early sovereign <b>Realms</b> preferentially along East-West latitude corridors.
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class PoliticalGeographyGenerator
    {
        private static readonly string[] PrefixSyllables =
        {
            "Val", "Kor", "Aur", "Ost", "Bel", "Syr", "Tar", "Mar", "Cal", "Vor",
            "Eld", "Nor", "Sol", "Kar", "Drak", "Al", "Ar", "Ber", "Cae", "Dor",
            "Fal", "Gal", "Hal", "Il", "Jor", "Kel", "Lor", "Mor", "Nar", "Oth",
            "Pel", "Qar", "Rav", "Sal", "Tor", "Ul", "Ver", "Wyr", "Xan", "Zor"
        };

        private static readonly string[] MidSyllables =
        {
            "a", "e", "i", "o", "an", "or", "en", "ar", "el", "is",
            "on", "ur", "al", "in", "os", "ra", "la", "na", "va", "th"
        };

        private static readonly string[] ProvinceSuffixes =
        {
            "ia", "land", "mark", "vale", "hold", "ford", "haven", "stead", "shire", "reach",
            "fell", "moor", "wood", "port", "wick", "gard", "burg", "dale", "crest", "ton"
        };

        private static readonly string[] StateSuffixes =
        {
            "Duchy", "March", "Province", "Principality", "Heartland", "Lowlands", "Highlands", "Coast", "Basin", "Reach"
        };

        private static readonly string[] RegionSuffixes =
        {
            "Realm", "Expanse", "Dominion", "Subcontinent", "Territories", "Frontier", "Peninsula", "Steppe", "Isles", "Marches"
        };

        private static readonly string[] RealmTitles =
        {
            "Kingdom of", "Empire of", "Republic of", "Grand Duchy of", "Sultanate of",
            "Khanate of", "Commonwealth of", "Principality of", "Confederacy of", "Dominion of"
        };

        private static readonly string[] StraitSuffixes =
        {
            "Strait", "Narrows", "Sound", "Channel", "Passage", "Crossing", "Belt", "Gate"
        };

        public static void RunProvincesAndRealmsStage(WorldMapData data)
        {
            var rng = new Random(unchecked(data.Config.Seed * 524287 + 7901));

            float cordonLat = data.Config.PolarCordonLatitude > 0.1f ? data.Config.PolarCordonLatitude : 0.85f;
            data.RecomputePolarCordon(data.Config.ConsolidatePolarCaps, cordonLat);

            BuildProvincesAndSeaZones(data, rng);
            DetectStrategicMaritimeStraits(data, rng);
            BuildStates(data, rng);
            BuildRegions(data, rng);
            BuildCivilizationsAndRealms(data, rng);
        }

        #region 1. Natural-Border Province & Sea-Zone Consolidation

        private static void BuildProvincesAndSeaZones(WorldMapData data, Random rng)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            int numEdges = mesh.NumEdges;
            Span<int> neighbors = stackalloc int[64];
            Span<int> cellEdges = stackalloc int[64];

            Array.Clear(data.CellProvinceId, 0, numCells);

            // Precompute strongest adjacent river flux per cell
            var cellRiver = new float[numCells];
            float invSqrtMaxFlux = data.MaxRiverFlux > 1f ? 1.0f / (float)Math.Sqrt(data.MaxRiverFlux) : 0f;
            for (int e = 0; e < numEdges; e++)
            {
                float rf = data.EdgeRiverFlux[e];
                if (rf <= 0f) continue;
                mesh.GetEdgeCells(e, out int cA, out int cB);
                float norm = Clamp01((float)Math.Sqrt(rf) * invSqrtMaxFlux);
                if (norm > cellRiver[cA]) cellRiver[cA] = norm;
                if (norm > cellRiver[cB]) cellRiver[cB] = norm;
            }

            // Compute strategic habitability weight per cell:
            // High habitability -> denser, smaller provinces (Europe/India/China/Japan feel)
            // Low habitability -> sweeping, large provinces (Sahara/Siberia/Ocean feel)
            var cellWeight = new float[numCells];
            var landPool = new List<int>(numCells / 3);
            var seaPool = new List<int>((numCells * 2) / 3);

            for (int c = 0; c < numCells; c++)
            {
                // Cordoned polar cap cells are consolidated into dedicated impassable polar cap regions below
                if (data.CellIsPolarCordoned[c])
                {
                    cellWeight[c] = 0.05f;
                    continue;
                }

                if (data.CellIsLand[c] && !data.CellIsLake[c])
                {
                    float f = data.CellSoilFertility[c];
                    float riverW = cellRiver[c] > 0f ? (0.75f + cellRiver[c] * 1.10f) : 0f;
                    float coastW = (data.CellCoastDistance[c] >= 1 && data.CellCoastDistance[c] <= 3) ? 0.65f : 0f;
                    float resW = data.CellDepositIndex[c] >= 0 ? 0.85f : 0f;
                    float icePen = data.CellModernIce[c] >= 0.35f ? 0.18f : 1.0f;
                    float desertPen = data.CellBiomeId[c] == (byte)BiomeType.Desert ? 0.42f : 1.0f;

                    float w = (0.35f + f * 2.40f + riverW + coastW + resW) * icePen * desertPen;
                    cellWeight[c] = Math.Max(0.14f, w);
                    landPool.Add(c);
                }
                else if (!data.CellIsLand[c])
                {
                    // Coastal shelves & archipelago waters get smaller tactical sea zones than deep abyssal ocean
                    float shelfW = data.CellCrustType[c] == CrustType.Continental ? 1.45f : 0.48f;
                    float archW = data.CellArchipelagoDensity[c] > 0.15f ? 0.75f : 0f;
                    cellWeight[c] = shelfW + archW;
                    seaPool.Add(c);
                }
                else
                {
                    // Inland lake
                    cellWeight[c] = 1.0f;
                }
            }

            int targetLandProvs = Math.Max(24, Math.Min(Math.Max(24, landPool.Count / 6), data.Config.TargetLandProvinces > 0 ? data.Config.TargetLandProvinces : 320));
            int targetSeaZones = Math.Max(24, Math.Min(Math.Max(24, seaPool.Count / 25), targetLandProvs / 3));

            var seedCells = new List<int>(targetLandProvs + targetSeaZones + 32);
            var seedIsSea = new List<bool>(targetLandProvs + targetSeaZones + 32);
            var usedSeeds = new HashSet<int>();

            // 1. Guarantee every Continent & MajorIsland receives at least 1 land province seed
            if (data.Landmasses != null)
            {
                for (int i = 0; i < data.Landmasses.Length && seedCells.Count < targetLandProvs; i++)
                {
                    LandmassInfo lm = data.Landmasses[i];
                    if (lm.Category != LandmassCategory.Continent && lm.Category != LandmassCategory.MajorIsland)
                        continue;
                    int sc = lm.SeedCell;
                    if (sc >= 0 && sc < numCells && !data.CellIsPolarCordoned[sc] && data.CellIsLand[sc] && !data.CellIsLake[sc] && usedSeeds.Add(sc))
                    {
                        seedCells.Add(sc);
                        seedIsSea.Add(false);
                    }
                }
            }

            // 2. Fill remaining land province seeds via habitability-weighted well-spaced sampling
            double avgLandAreaPerProv = (mesh.WorldWidth * mesh.WorldHeight * Math.Max(0.05, data.ComputeActualLandFraction())) / Math.Max(1, targetLandProvs);
            double baseLandSpacing = Math.Sqrt(avgLandAreaPerProv) * 0.72;
            AddWeightedSpacedSeeds(mesh, landPool, cellWeight, seedCells, seedIsSea, usedSeeds, targetLandProvs, baseLandSpacing, isSea: false, rng);
            int numLandSeeds = seedCells.Count;

            // 3. Seed Sea Zones across oceans (denser on coastal shelves)
            double avgSeaAreaPerZone = (mesh.WorldWidth * mesh.WorldHeight * Math.Max(0.05, 1.0 - data.ComputeActualLandFraction())) / Math.Max(1, targetSeaZones);
            double baseSeaSpacing = Math.Sqrt(avgSeaAreaPerZone) * 0.72;
            AddWeightedSpacedSeeds(mesh, seaPool, cellWeight, seedCells, seedIsSea, usedSeeds, numLandSeeds + targetSeaZones, baseSeaSpacing, isSea: true, rng);

            // 4. Multi-source Natural-Barrier Dijkstra Flood
            var cellProv = data.CellProvinceId;
            var bestCost = new float[numCells];
            for (int c = 0; c < numCells; c++) bestCost[c] = float.PositiveInfinity;

            var heap = new MinFloatIntIntHeap(numCells * 2);
            for (int i = 0; i < seedCells.Count; i++)
            {
                int sc = seedCells[i];
                int provId = i + 1; // 1-based
                cellProv[sc] = provId;
                bestCost[sc] = 0f;
                heap.Push(sc, provId, 0f);
            }

            double halfW = mesh.WorldWidth * 0.5;

            while (heap.Count > 0)
            {
                heap.Pop(out int cur, out int provId, out float curCost);
                if (curCost > bestCost[cur] + 1e-5f) continue;

                bool curLand = data.CellIsLand[cur];
                bool curLake = data.CellIsLake[cur];
                float curElev = data.CellElevation[cur];
                byte curBiome = data.CellBiomeId[cur];
                Point2D curPt = mesh.CellSites[cur];

                int ec = mesh.GetCellOutgoingHalfEdges(cur, cellEdges);
                int lim = Math.Min(ec, cellEdges.Length);

                for (int k = 0; k < lim; k++)
                {
                    int he = cellEdges[k];
                    int nb = mesh.DestCell(he);

                    // Strictly respect coastlines, inland lakes, and the polar cordon boundary!
                    if (data.CellIsPolarCordoned[nb] || data.CellIsLand[nb] != curLand || data.CellIsLake[nb] != curLake)
                        continue;

                    int edgeId = mesh.EdgeOfHalfEdge(he);
                    Point2D nbPt = mesh.CellSites[nb];
                    double dx = nbPt.X - curPt.X;
                    if (mesh.IsCylindrical)
                    {
                        if (dx > halfW) dx -= mesh.WorldWidth;
                        else if (dx < -halfW) dx += mesh.WorldWidth;
                    }
                    double dy = nbPt.Y - curPt.Y;
                    float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (dist < 1e-4f) dist = 1e-4f;

                    float stepCost;
                    if (curLand)
                    {
                        // Habitability scaling: fertile cells accumulate cost faster -> smaller, denser provinces!
                        float habFactor = 0.55f + (float)Math.Sqrt(cellWeight[nb]) * 0.70f;

                        // Major Voronoi River Barrier -> rivers naturally become Paradox province borders!
                        float rf = data.EdgeRiverFlux[edgeId];
                        float riverBarrier = rf > 0f
                            ? (3.2f + 3.0f * Clamp01((float)Math.Sqrt(rf) * invSqrtMaxFlux))
                            : 1.0f;

                        // Mountain Slope & Ridge Barrier -> mountain crests separate provinces cleanly!
                        float dElev = Math.Abs(data.CellElevation[nb] - curElev);
                        float ridgePen = data.CellElevation[nb] > 0.50f ? (data.CellElevation[nb] - 0.50f) * 6.5f : 0f;
                        float terrainBarrier = 1.0f + dElev * 13.5f + ridgePen;

                        // Biome shift preference -> borders naturally hug forest/desert/tundra transitions
                        float biomeBarrier = (data.CellBiomeId[nb] != curBiome) ? 1.42f : 1.0f;

                        stepCost = dist * habFactor * riverBarrier * terrainBarrier * biomeBarrier;
                    }
                    else
                    {
                        // Sea zone step cost: denser on shallow continental shelves, wider in open ocean
                        float shelfFactor = data.CellCrustType[nb] == CrustType.Continental ? 1.35f : 0.72f;
                        float coastCross = (data.CellCrustType[nb] != data.CellCrustType[cur]) ? 1.85f : 1.0f;
                        stepCost = dist * shelfFactor * coastCross;
                    }

                    float nextCost = curCost + stepCost;
                    if (nextCost < bestCost[nb])
                    {
                        bestCost[nb] = nextCost;
                        cellProv[nb] = provId;
                        heap.Push(nb, provId, nextCost);
                    }
                }
            }

            // 5. Assign any remaining disconnected small islands or inland lakes cleanly via BFS
            int nextProvId = seedCells.Count + 1;
            var lakeOrIslandIsSea = new Dictionary<int, (bool isSea, bool isLake, int seedCell)>();
            var bfsQ = new Queue<int>(128);

            // 5. Consolidate cordoned North & South Polar Caps into clean impassable cap provinces
            //    (preserving land vs sea separation so provinces never mix land & ocean)
            int northPolarLandId = 0, northPolarSeaId = 0, southPolarLandId = 0, southPolarSeaId = 0;
            for (int c = 0; c < numCells; c++)
            {
                if (!data.CellIsPolarCordoned[c]) continue;
                bool isNorth = data.CellLatitude[c] >= 0f;
                bool isLand = data.CellIsLand[c] && !data.CellIsLake[c];
                if (isNorth)
                {
                    if (isLand)
                    {
                        if (northPolarLandId == 0) northPolarLandId = nextProvId++;
                        cellProv[c] = northPolarLandId;
                    }
                    else
                    {
                        if (northPolarSeaId == 0) northPolarSeaId = nextProvId++;
                        cellProv[c] = northPolarSeaId;
                    }
                }
                else
                {
                    if (isLand)
                    {
                        if (southPolarLandId == 0) southPolarLandId = nextProvId++;
                        cellProv[c] = southPolarLandId;
                    }
                    else
                    {
                        if (southPolarSeaId == 0) southPolarSeaId = nextProvId++;
                        cellProv[c] = southPolarSeaId;
                    }
                }
            }

            // 5b. Assign remaining disconnected playable islands & inland lakes to their own provinces
            for (int c = 0; c < numCells; c++)
            {
                if (cellProv[c] != 0) continue;

                // Try absorbing tiny 1-2 cell lakes into an adjacent land province, or give connected lake/island its own province
                bool isLand = data.CellIsLand[c];
                bool isLake = data.CellIsLake[c];
                int assignedId = nextProvId++;
                lakeOrIslandIsSea[assignedId] = (!isLand, isLake, c);

                cellProv[c] = assignedId;
                bfsQ.Enqueue(c);
                while (bfsQ.Count > 0)
                {
                    int cur = bfsQ.Dequeue();
                    int nc = mesh.GetCellNeighbors(cur, neighbors);
                    int lim = Math.Min(nc, neighbors.Length);
                    for (int k = 0; k < lim; k++)
                    {
                        int nb = neighbors[k];
                        if (cellProv[nb] != 0) continue;
                        if (data.CellIsLand[nb] != isLand || data.CellIsLake[nb] != isLake) continue;
                        cellProv[nb] = assignedId;
                        bfsQ.Enqueue(nb);
                    }
                }
            }

            // 6. Compact province IDs (1..totalProvs) and compute full ProvinceInfo & neighbor graph
            int rawMax = nextProvId - 1;
            var rawCellCount = new int[rawMax + 1];
            for (int c = 0; c < numCells; c++)
            {
                int p = cellProv[c];
                if (p > 0 && p <= rawMax) rawCellCount[p]++;
            }

            var remap = new int[rawMax + 1];
            int totalProvs = 0;
            for (int p = 1; p <= rawMax; p++)
            {
                if (rawCellCount[p] > 0) remap[p] = ++totalProvs;
            }
            for (int c = 0; c < numCells; c++)
                cellProv[c] = remap[cellProv[c]];

            var provCells = new int[totalProvs + 1];
            var provFertSum = new float[totalProvs + 1];
            var provElevSum = new float[totalProvs + 1];
            var provIceSum = new float[totalProvs + 1];
            var provHasRiver = new bool[totalProvs + 1];
            var provHasCoast = new bool[totalProvs + 1];
            var provIsSea = new bool[totalProvs + 1];
            var provIsLake = new bool[totalProvs + 1];
            var provIsPolarCap = new bool[totalProvs + 1];
            var provIsNorthPolar = new bool[totalProvs + 1];
            var provLandmass = new int[totalProvs + 1];
            var provBestCapCell = new int[totalProvs + 1];
            var provBestCapScore = new float[totalProvs + 1];
            var provBestRes = new ResourceType[totalProvs + 1];
            var provBestResRich = new int[totalProvs + 1];
            var provBiomeVotes = new int[totalProvs + 1, 16];

            for (int p = 1; p <= totalProvs; p++)
            {
                provBestCapCell[p] = -1;
                provBestCapScore[p] = -1f;
            }

            for (int c = 0; c < numCells; c++)
            {
                int p = cellProv[c];
                if (p <= 0) continue;

                provCells[p]++;
                provFertSum[p] += data.CellSoilFertility[c];
                provElevSum[p] += data.CellElevation[c];
                provIceSum[p] += data.CellModernIce[c];
                if (cellRiver[c] > 0f) provHasRiver[p] = true;
                if (data.CellCoastDistance[c] == 1) provHasCoast[p] = true;

                if (!data.CellIsLand[c]) provIsSea[p] = true;
                else if (data.CellIsLake[c]) provIsLake[p] = true;
                else provLandmass[p] = data.CellContinentId[c];

                if (data.CellIsPolarCordoned[c])
                {
                    provIsPolarCap[p] = true;
                    if (data.CellLatitude[c] >= 0f) provIsNorthPolar[p] = true;
                }

                byte b = data.CellBiomeId[c];
                if (b < 16) provBiomeVotes[p, b]++;

                // Pick province capital: highest fertility + river + coastal + deposit cell!
                float capScore = data.CellSoilFertility[c] * 2.0f + cellRiver[c] * 1.2f +
                                 (data.CellCoastDistance[c] == 1 ? 0.5f : 0f) +
                                 (data.CellDepositIndex[c] >= 0 ? 0.6f : 0f) -
                                 Math.Abs(data.CellElevation[c] - 0.16f) * 0.5f;
                if (capScore > provBestCapScore[p])
                {
                    provBestCapScore[p] = capScore;
                    provBestCapCell[p] = c;
                }

                int depIdx = data.CellDepositIndex[c];
                if (depIdx >= 0 && depIdx < data.NumResourceDeposits)
                {
                    ResourceDeposit dep = data.ResourceDeposits[depIdx];
                    int rank = dep.Richness * 10 + (dep.Category == ResourceCategory.PreciousMetal || dep.Category == ResourceCategory.FantasyOre ? 5 : 0);
                    if (rank > provBestResRich[p])
                    {
                        provBestResRich[p] = rank;
                        provBestRes[p] = dep.Type;
                    }
                }
            }

            // Build Province Adjacency Graph
            var adjSets = new HashSet<int>[totalProvs + 1];
            for (int p = 1; p <= totalProvs; p++) adjSets[p] = new HashSet<int>();

            for (int e = 0; e < numEdges; e++)
            {
                mesh.GetEdgeCells(e, out int cA, out int cB);
                int pA = cellProv[cA];
                int pB = cellProv[cB];
                if (pA > 0 && pB > 0 && pA != pB)
                {
                    adjSets[pA].Add(pB);
                    adjSets[pB].Add(pA);
                }
            }

            var usedNames = new HashSet<string>();
            var provinces = new ProvinceInfo[totalProvs];
            int landProvCount = 0;
            int seaZoneCount = 0;

            for (int p = 1; p <= totalProvs; p++)
            {
                int cc = Math.Max(1, provCells[p]);
                float avgFert = provFertSum[p] / cc;
                float avgElev = provElevSum[p] / cc;
                float avgIce = provIceSum[p] / cc;

                BiomeType domBiome = BiomeType.Ocean;
                int bestVote = -1;
                for (int b = 0; b < 16; b++)
                {
                    if (provBiomeVotes[p, b] > bestVote)
                    {
                        bestVote = provBiomeVotes[p, b];
                        domBiome = (BiomeType)b;
                    }
                }

                bool isSea = provIsSea[p];
                bool isLake = provIsLake[p];
                bool isPolarCap = provIsPolarCap[p];
                bool isImpassable = isPolarCap || (!isSea && !isLake && (avgIce >= 0.55f || avgElev >= 0.78f));

                if (isSea) seaZoneCount++;
                else if (!isLake) landProvCount++;

                float dev = 0f;
                if (!isSea && !isLake && !isImpassable)
                {
                    dev = 4f + avgFert * 46f + (provHasRiver[p] ? 16f : 0f) + (provHasCoast[p] ? 10f : 0f) +
                          (provBestRes[p] != ResourceType.None ? 14f : 0f);
                    dev = Math.Max(1f, Math.Min(100f, dev));
                }

                int capCell = provBestCapCell[p] >= 0 ? provBestCapCell[p] : 0;
                var nbs = new int[adjSets[p].Count];
                adjSets[p].CopyTo(nbs);

                string pName;
                if (isPolarCap)
                {
                    string hemi = provIsNorthPolar[p] ? "North" : "South";
                    pName = isSea ? $"{hemi} Polar Ice Sea" : $"{hemi} Polar Wasteland";
                }
                else
                {
                    pName = isSea
                        ? GenerateUniqueName(rng, usedNames, "Sea")
                        : (isLake ? GenerateUniqueName(rng, usedNames, "Lake") : GenerateUniqueName(rng, usedNames, null));
                }

                provinces[p - 1] = new ProvinceInfo
                {
                    Id = p,
                    Name = pName,
                    IsSeaZone = isSea,
                    IsLake = isLake,
                    IsImpassable = isImpassable,
                    IsPolarCap = isPolarCap,
                    LandmassId = provLandmass[p],
                    StateId = 0,
                    RegionId = 0,
                    RealmId = 0,
                    CapitalCell = capCell,
                    CapitalPos = mesh.CellSites[capCell],
                    CellCount = cc,
                    AvgFertility = avgFert,
                    AvgElevation = avgElev,
                    Development = dev,
                    CradleScore = 0f,
                    DominantBiome = domBiome,
                    TradeGood = provBestRes[p],
                    HasRiver = provHasRiver[p],
                    HasCoast = provHasCoast[p],
                    NeighborProvinceIds = nbs
                };
            }

            data.Provinces = provinces;
            data.NumLandProvinces = landProvCount;
            data.NumSeaZones = seaZoneCount;
        }

        /// <summary>
        /// Detects Paradox-style strategic maritime straits (1-2 ocean cells wide) connecting distinct
        /// landmasses/islands or opposite peninsula shores (Gibraltar / Bosphorus / English Channel / Malacca),
        /// and registers them as navigable strait crossings in the Province graph!
        /// </summary>
        private static void DetectStrategicMaritimeStraits(WorldMapData data, Random rng)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            ProvinceInfo[] provs = data.Provinces;
            if (provs == null || provs.Length == 0)
            {
                data.Straits = Array.Empty<MaritimeStrait>();
                return;
            }

            Span<int> nb1 = stackalloc int[64];
            Span<int> nb2 = stackalloc int[64];
            Span<int> nb3 = stackalloc int[64];

            // Map each distinct landmass pair (minLm, maxLm) -> best shortest crossing
            var bestByPair = new Dictionary<long, (int cA, int cB, double distSq, byte width)>();

            for (int cA = 0; cA < numCells; cA++)
            {
                if (!data.CellIsLand[cA] || data.CellIsLake[cA]) continue;
                if (data.CellCoastDistance[cA] != 1) continue;
                if (data.CellModernIce[cA] >= 0.55f) continue;

                int lmA = data.CellContinentId[cA];
                int pA = data.CellProvinceId[cA];
                if (lmA <= 0 || pA <= 0) continue;

                Point2D posA = mesh.CellSites[cA];

                // Step 1: adjacent ocean cell w1
                int cnt1 = mesh.GetCellNeighbors(cA, nb1);
                int lim1 = Math.Min(cnt1, nb1.Length);
                for (int i = 0; i < lim1; i++)
                {
                    int w1 = nb1[i];
                    if (data.CellIsLand[w1]) continue;

                    // Step 2: check neighbors of w1 (width = 1 ocean cell -> immediate strait!)
                    int cnt2 = mesh.GetCellNeighbors(w1, nb2);
                    int lim2 = Math.Min(cnt2, nb2.Length);
                    for (int j = 0; j < lim2; j++)
                    {
                        int c2 = nb2[j];
                        if (c2 == cA) continue;

                        if (data.CellIsLand[c2] && !data.CellIsLake[c2] && !data.CellIsPolarCordoned[c2] && data.CellModernIce[c2] < 0.55f)
                        {
                            int lmB = data.CellContinentId[c2];
                            int pB = data.CellProvinceId[c2];
                            if (lmB > 0 && pB > 0 && lmA != lmB)
                            {
                                RecordStraitCandidate(mesh, bestByPair, cA, c2, lmA, lmB, posA, width: 1);
                            }
                        }
                        else if (!data.CellIsLand[c2] && !data.CellIsPolarCordoned[c2])
                        {
                            // Step 3: width = 2 ocean cells (e.g. English Channel / Gibraltar scale)
                            int cnt3 = mesh.GetCellNeighbors(c2, nb3);
                            int lim3 = Math.Min(cnt3, nb3.Length);
                            for (int k = 0; k < lim3; k++)
                            {
                                int c3 = nb3[k];
                                if (!data.CellIsLand[c3] || data.CellIsLake[c3] || data.CellIsPolarCordoned[c3] || data.CellModernIce[c3] >= 0.55f) continue;
                                int lmB = data.CellContinentId[c3];
                                int pB = data.CellProvinceId[c3];
                                if (lmB > 0 && pB > 0 && lmA != lmB)
                                {
                                    RecordStraitCandidate(mesh, bestByPair, cA, c3, lmA, lmB, posA, width: 2);
                                }
                            }
                        }
                    }
                }
            }

            // Filter & sort candidates by strategic importance (connecting Continents & Major Islands first, well-spaced)
            var candidates = new List<(int cA, int cB, int lmA, int lmB, double distSq, byte width, float priority)>(bestByPair.Count);
            foreach (var kvp in bestByPair)
            {
                var v = kvp.Value;
                int lmA = data.CellContinentId[v.cA];
                int lmB = data.CellContinentId[v.cB];
                LandmassCategory catA = data.CellLandmassCategory[v.cA];
                LandmassCategory catB = data.CellLandmassCategory[v.cB];

                // Skip tiny 2-cell islets unless bridging to a Continent or MajorIsland
                if (catA == LandmassCategory.Islet && catB == LandmassCategory.Islet) continue;

                float prio = (catA == LandmassCategory.Continent ? 3.0f : (catA == LandmassCategory.MajorIsland ? 2.0f : 0.8f)) +
                             (catB == LandmassCategory.Continent ? 3.0f : (catB == LandmassCategory.MajorIsland ? 2.0f : 0.8f)) -
                             v.width * 0.45f;
                candidates.Add((v.cA, v.cB, lmA, lmB, v.distSq, v.width, prio));
            }

            candidates.Sort((a, b) =>
            {
                int cmp = b.priority.CompareTo(a.priority);
                return cmp != 0 ? cmp : a.distSq.CompareTo(b.distSq);
            });

            var straits = new List<MaritimeStrait>(32);
            var usedNames = new HashSet<string>();
            double minStraitSpacingSq = Math.Pow(mesh.WorldWidth * 0.035, 2.0);
            int maxStraits = 28;

            for (int i = 0; i < candidates.Count && straits.Count < maxStraits; i++)
            {
                var cand = candidates[i];
                Point2D posA = mesh.CellSites[cand.cA];
                Point2D posB = mesh.CellSites[cand.cB];
                Point2D mid = new Point2D((posA.X + posB.X) * 0.5, (posA.Y + posB.Y) * 0.5);

                bool tooClose = false;
                for (int s = 0; s < straits.Count; s++)
                {
                    Point2D exMid = new Point2D((straits[s].PosA.X + straits[s].PosB.X) * 0.5, (straits[s].PosA.Y + straits[s].PosB.Y) * 0.5);
                    if (mesh.DistanceSquared(mid, exMid) < minStraitSpacingSq)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (tooClose) continue;

                int pA = data.CellProvinceId[cand.cA];
                int pB = data.CellProvinceId[cand.cB];

                straits.Add(new MaritimeStrait
                {
                    Id = straits.Count + 1,
                    Name = GenerateUniqueName(rng, usedNames, StraitSuffixes[rng.Next(StraitSuffixes.Length)]),
                    CellA = cand.cA,
                    CellB = cand.cB,
                    PosA = posA,
                    PosB = posB,
                    ProvinceA = pA,
                    ProvinceB = pB,
                    LandmassA = cand.lmA,
                    LandmassB = cand.lmB,
                    WaterCellsWide = cand.width
                });

                // Wire strait crossing directly into the Province adjacency graph so land units / realms can cross!
                if (pA > 0 && pB > 0 && pA != pB)
                {
                    AddProvinceNeighborLink(ref provs[pA - 1], pB);
                    AddProvinceNeighborLink(ref provs[pB - 1], pA);
                }
            }

            data.Straits = straits.ToArray();
        }

        private static void RecordStraitCandidate(
            DualMesh.DualMesh mesh,
            Dictionary<long, (int cA, int cB, double distSq, byte width)> bestByPair,
            int cA, int cB, int lmA, int lmB, Point2D posA, byte width)
        {
            int lo = lmA < lmB ? lmA : lmB;
            int hi = lmA < lmB ? lmB : lmA;
            long key = ((long)lo << 32) | (uint)hi;
            double dSq = mesh.DistanceSquared(posA, mesh.CellSites[cB]);

            if (!bestByPair.TryGetValue(key, out var cur) || width < cur.width || (width == cur.width && dSq < cur.distSq))
            {
                bestByPair[key] = (cA, cB, dSq, width);
            }
        }

        private static void AddProvinceNeighborLink(ref ProvinceInfo prov, int targetProvId)
        {
            int[] arr = prov.NeighborProvinceIds;
            if (arr == null)
            {
                prov.NeighborProvinceIds = new[] { targetProvId };
                return;
            }
            for (int i = 0; i < arr.Length; i++)
                if (arr[i] == targetProvId) return;

            var next = new int[arr.Length + 1];
            Array.Copy(arr, next, arr.Length);
            next[arr.Length] = targetProvId;
            prov.NeighborProvinceIds = next;
        }

        private static void AddWeightedSpacedSeeds(
            DualMesh.DualMesh mesh,
            List<int> pool,
            float[] cellWeight,
            List<int> seedCells,
            List<bool> seedIsSea,
            HashSet<int> usedSeeds,
            int targetTotalSeeds,
            double baseSpacing,
            bool isSea,
            Random rng)
        {
            if (pool.Count == 0) return;

            int startIdx = isSea ? seedCells.Count : 0;
            int maxAttempts = Math.Max(4000, targetTotalSeeds * 45);
            double spacingScale = 1.0;

            for (int round = 0; round < 3 && seedCells.Count < targetTotalSeeds; round++)
            {
                int attempts = maxAttempts / (round + 1);
                for (int a = 0; a < attempts && seedCells.Count < targetTotalSeeds; a++)
                {
                    int cand = pool[rng.Next(pool.Count)];
                    if (usedSeeds.Contains(cand)) continue;

                    // Habitability/shelf weight controls local seed density: rich areas allow tighter spacing!
                    float w = cellWeight[cand];
                    double acceptProb = Math.Min(1.0, 0.25 + w * 0.32);
                    if (round == 0 && rng.NextDouble() > acceptProb) continue;

                    double localMinDist = (baseSpacing * spacingScale) / Math.Sqrt(Math.Max(0.25, w));
                    double localMinDistSq = localMinDist * localMinDist;

                    Point2D pos = mesh.CellSites[cand];
                    bool tooClose = false;
                    for (int i = startIdx; i < seedCells.Count; i++)
                    {
                        if (mesh.DistanceSquared(pos, mesh.CellSites[seedCells[i]]) < localMinDistSq)
                        {
                            tooClose = true;
                            break;
                        }
                    }
                    if (tooClose) continue;

                    usedSeeds.Add(cand);
                    seedCells.Add(cand);
                    seedIsSea.Add(isSea);
                }
                spacingScale *= 0.68;
            }
        }

        #endregion

        #region 2. State / Duchy & Macro Region Consolidation

        private static void BuildStates(WorldMapData data, Random rng)
        {
            ProvinceInfo[] provs = data.Provinces;
            int totalProvs = provs.Length;
            Array.Clear(data.CellStateId, 0, data.NumCells);

            var landProvIds = new List<int>(totalProvs);
            for (int i = 0; i < totalProvs; i++)
            {
                if (!provs[i].IsSeaZone && !provs[i].IsLake)
                    landProvIds.Add(provs[i].Id);
            }

            if (landProvIds.Count == 0)
            {
                data.States = Array.Empty<StateInfo>();
                return;
            }

            // Target ~5 provinces per State / Duchy
            int targetStates = Math.Max(4, landProvIds.Count / 5);
            landProvIds.Sort((a, b) => provs[b - 1].Development.CompareTo(provs[a - 1].Development));

            var stateSeeds = new List<int>(targetStates + 16);
            double minDistSq = Math.Pow(data.Mesh.WorldWidth * 0.055, 2.0);
            var provState = new int[totalProvs + 1];

            for (int pass = 0; pass < 2 && stateSeeds.Count < targetStates; pass++)
            {
                double thresh = pass == 0 ? minDistSq : minDistSq * 0.35;
                for (int i = 0; i < landProvIds.Count && stateSeeds.Count < targetStates; i++)
                {
                    int pid = landProvIds[i];
                    if (provState[pid] != 0) continue;
                    Point2D pos = provs[pid - 1].CapitalPos;
                    bool far = true;
                    for (int s = 0; s < stateSeeds.Count; s++)
                    {
                        if (data.Mesh.DistanceSquared(pos, provs[stateSeeds[s] - 1].CapitalPos) < thresh)
                        {
                            far = false;
                            break;
                        }
                    }
                    if (!far) continue;

                    stateSeeds.Add(pid);
                    provState[pid] = stateSeeds.Count;
                }
            }

            // Multi-source Dijkstra over the Province Graph (respecting landmass, mountain & biome barriers!)
            var bestCost = new float[totalProvs + 1];
            for (int p = 1; p <= totalProvs; p++) bestCost[p] = float.PositiveInfinity;
            var heap = new MinFloatIntIntHeap(totalProvs * 4);

            for (int s = 0; s < stateSeeds.Count; s++)
            {
                int pid = stateSeeds[s];
                bestCost[pid] = 0f;
                heap.Push(pid, s + 1, 0f);
            }

            while (heap.Count > 0)
            {
                heap.Pop(out int pid, out int stId, out float cost);
                if (cost > bestCost[pid] + 1e-5f) continue;

                ProvinceInfo cur = provs[pid - 1];
                int[] nbs = cur.NeighborProvinceIds;
                for (int i = 0; i < nbs.Length; i++)
                {
                    int npid = nbs[i];
                    ProvinceInfo nb = provs[npid - 1];
                    if (nb.IsSeaZone || nb.IsLake) continue;
                    if (nb.LandmassId != cur.LandmassId) continue;

                    float dist = (float)Math.Sqrt(data.Mesh.DistanceSquared(cur.CapitalPos, nb.CapitalPos));
                    float elevPen = 1.0f + Math.Abs(nb.AvgElevation - cur.AvgElevation) * 6.0f;
                    float biomePen = nb.DominantBiome != cur.DominantBiome ? 1.35f : 1.0f;
                    float impPen = nb.IsImpassable != cur.IsImpassable ? 2.5f : 1.0f;

                    float nextCost = cost + dist * elevPen * biomePen * impPen;
                    if (nextCost < bestCost[npid])
                    {
                        bestCost[npid] = nextCost;
                        provState[npid] = stId;
                        heap.Push(npid, stId, nextCost);
                    }
                }
            }

            // Give any isolated island provinces (no land neighbor to any state seed) their own maritime State
            int nextStateId = stateSeeds.Count + 1;
            var islandQueue = new Queue<int>();
            for (int i = 0; i < landProvIds.Count; i++)
            {
                int pid = landProvIds[i];
                if (provState[pid] != 0) continue;

                int stId = nextStateId++;
                provState[pid] = stId;
                islandQueue.Enqueue(pid);
                while (islandQueue.Count > 0)
                {
                    int cur = islandQueue.Dequeue();
                    int[] nbs = provs[cur - 1].NeighborProvinceIds;
                    for (int k = 0; k < nbs.Length; k++)
                    {
                        int np = nbs[k];
                        if (provState[np] != 0 || provs[np - 1].IsSeaZone || provs[np - 1].IsLake) continue;
                        provState[np] = stId;
                        islandQueue.Enqueue(np);
                    }
                }
            }

            // Build StateInfo array & stamp back onto Provinces and Cells
            int numStates = nextStateId - 1;
            var stProvCount = new int[numStates + 1];
            var stCellCount = new int[numStates + 1];
            var stDev = new float[numStates + 1];
            var stCapProv = new int[numStates + 1];
            var stCapDev = new float[numStates + 1];
            for (int s = 1; s <= numStates; s++) stCapDev[s] = -1f;

            for (int i = 0; i < totalProvs; i++)
            {
                int st = provState[i + 1];
                provs[i].StateId = st;
                if (st <= 0) continue;

                stProvCount[st]++;
                stCellCount[st] += provs[i].CellCount;
                stDev[st] += provs[i].Development;
                if (provs[i].Development > stCapDev[st])
                {
                    stCapDev[st] = provs[i].Development;
                    stCapProv[st] = provs[i].Id;
                }
            }

            var usedNames = new HashSet<string>();
            var states = new StateInfo[numStates];
            for (int s = 1; s <= numStates; s++)
            {
                int capP = stCapProv[s] > 0 ? stCapProv[s] : 1;
                states[s - 1] = new StateInfo
                {
                    Id = s,
                    Name = GenerateUniqueName(rng, usedNames, StateSuffixes[rng.Next(StateSuffixes.Length)]),
                    RegionId = 0,
                    CapitalProvinceId = capP,
                    CapitalPos = provs[capP - 1].CapitalPos,
                    ProvinceCount = stProvCount[s],
                    CellCount = stCellCount[s],
                    TotalDevelopment = stDev[s]
                };
            }

            data.States = states;

            for (int c = 0; c < data.NumCells; c++)
            {
                int p = data.CellProvinceId[c];
                if (p > 0 && p <= totalProvs)
                    data.CellStateId[c] = provs[p - 1].StateId;
            }
        }

        private static void BuildRegions(WorldMapData data, Random rng)
        {
            StateInfo[] states = data.States;
            ProvinceInfo[] provs = data.Provinces;
            int numStates = states.Length;
            Array.Clear(data.CellRegionId, 0, data.NumCells);

            if (numStates == 0)
            {
                data.Regions = Array.Empty<RegionInfo>();
                return;
            }

            // Build State adjacency graph
            var stateAdj = new HashSet<int>[numStates + 1];
            for (int s = 1; s <= numStates; s++) stateAdj[s] = new HashSet<int>();
            for (int i = 0; i < provs.Length; i++)
            {
                int stA = provs[i].StateId;
                if (stA <= 0) continue;
                int[] nbs = provs[i].NeighborProvinceIds;
                for (int k = 0; k < nbs.Length; k++)
                {
                    int stB = provs[nbs[k] - 1].StateId;
                    if (stB > 0 && stB != stA)
                    {
                        stateAdj[stA].Add(stB);
                        stateAdj[stB].Add(stA);
                    }
                }
            }

            // Target ~4 States per Region (~14-22 macro regions globally)
            int targetRegions = Math.Max(3, Math.Min(28, numStates / 4));
            var stateOrder = new int[numStates];
            for (int i = 0; i < numStates; i++) stateOrder[i] = i + 1;
            Array.Sort(stateOrder, (a, b) => states[b - 1].TotalDevelopment.CompareTo(states[a - 1].TotalDevelopment));

            var regSeeds = new List<int>(targetRegions + 8);
            var stateReg = new int[numStates + 1];
            double minDistSq = Math.Pow(data.Mesh.WorldWidth * 0.12, 2.0);

            for (int pass = 0; pass < 2 && regSeeds.Count < targetRegions; pass++)
            {
                double thresh = pass == 0 ? minDistSq : minDistSq * 0.35;
                for (int i = 0; i < numStates && regSeeds.Count < targetRegions; i++)
                {
                    int sid = stateOrder[i];
                    if (stateReg[sid] != 0) continue;
                    Point2D pos = states[sid - 1].CapitalPos;
                    bool far = true;
                    for (int r = 0; r < regSeeds.Count; r++)
                    {
                        if (data.Mesh.DistanceSquared(pos, states[regSeeds[r] - 1].CapitalPos) < thresh)
                        {
                            far = false;
                            break;
                        }
                    }
                    if (!far) continue;

                    regSeeds.Add(sid);
                    stateReg[sid] = regSeeds.Count;
                }
            }

            var bestCost = new float[numStates + 1];
            for (int s = 1; s <= numStates; s++) bestCost[s] = float.PositiveInfinity;
            var heap = new MinFloatIntIntHeap(numStates * 4);
            for (int r = 0; r < regSeeds.Count; r++)
            {
                int sid = regSeeds[r];
                bestCost[sid] = 0f;
                heap.Push(sid, r + 1, 0f);
            }

            while (heap.Count > 0)
            {
                heap.Pop(out int sid, out int rid, out float cost);
                if (cost > bestCost[sid] + 1e-5f) continue;

                foreach (int nsid in stateAdj[sid])
                {
                    float dist = (float)Math.Sqrt(data.Mesh.DistanceSquared(states[sid - 1].CapitalPos, states[nsid - 1].CapitalPos));
                    float nextCost = cost + dist;
                    if (nextCost < bestCost[nsid])
                    {
                        bestCost[nsid] = nextCost;
                        stateReg[nsid] = rid;
                        heap.Push(nsid, rid, nextCost);
                    }
                }
            }

            // Assign isolated island states to nearest macro Region by geographic proximity (archipelago regions!)
            for (int s = 1; s <= numStates; s++)
            {
                if (stateReg[s] != 0) continue;
                int bestR = 1;
                double bestD = double.PositiveInfinity;
                Point2D pos = states[s - 1].CapitalPos;
                for (int r = 0; r < regSeeds.Count; r++)
                {
                    double d = data.Mesh.DistanceSquared(pos, states[regSeeds[r] - 1].CapitalPos);
                    if (d < bestD) { bestD = d; bestR = r + 1; }
                }
                stateReg[s] = bestR;
            }

            int numRegions = regSeeds.Count;
            var regStates = new int[numRegions + 1];
            var regProvs = new int[numRegions + 1];
            var regCells = new int[numRegions + 1];
            var usedNames = new HashSet<string>();

            for (int s = 0; s < numStates; s++)
            {
                int rid = stateReg[s + 1];
                states[s].RegionId = rid;
                if (rid > 0 && rid <= numRegions)
                {
                    regStates[rid]++;
                    regProvs[rid] += states[s].ProvinceCount;
                    regCells[rid] += states[s].CellCount;
                }
            }

            for (int i = 0; i < provs.Length; i++)
            {
                int st = provs[i].StateId;
                if (st > 0 && st <= numStates)
                    provs[i].RegionId = states[st - 1].RegionId;
            }

            var regions = new RegionInfo[numRegions];
            for (int r = 1; r <= numRegions; r++)
            {
                int capSt = regSeeds[r - 1];
                int capProv = states[capSt - 1].CapitalProvinceId;
                regions[r - 1] = new RegionInfo
                {
                    Id = r,
                    Name = GenerateUniqueName(rng, usedNames, RegionSuffixes[rng.Next(RegionSuffixes.Length)]),
                    LandmassId = provs[capProv - 1].LandmassId,
                    CapitalStateId = capSt,
                    CapitalPos = states[capSt - 1].CapitalPos,
                    StateCount = regStates[r],
                    ProvinceCount = regProvs[r],
                    CellCount = regCells[r]
                };
            }

            data.Regions = regions;

            for (int c = 0; c < data.NumCells; c++)
            {
                int p = data.CellProvinceId[c];
                if (p > 0 && p <= provs.Length)
                    data.CellRegionId[c] = provs[p - 1].RegionId;
            }
        }

        #endregion

        #region 3. "Guns, Germs, & Steel" Civilization Cradles & Sovereign Realms

        private static void BuildCivilizationsAndRealms(WorldMapData data, Random rng)
        {
            ProvinceInfo[] provs = data.Provinces;
            int totalProvs = provs.Length;
            Array.Clear(data.CellRealmId, 0, data.NumCells);

            int targetRealms = Math.Max(0, Math.Min(48, data.Config.NumCivilizations));
            if (targetRealms == 0 || totalProvs == 0)
            {
                data.Realms = Array.Empty<RealmInfo>();
                return;
            }

            // Compute continental domesticable fauna packages ("Guns, Germs, & Steel" continental advantage!)
            int maxLm = Math.Max(1, data.NumLandmasses);
            var lmHasHorses = new bool[maxLm + 1];
            var lmHasCattle = new bool[maxLm + 1];
            var lmHasSheep = new bool[maxLm + 1];
            var lmHasOtherFauna = new bool[maxLm + 1];
            var provHasMetal = new bool[totalProvs + 1];

            if (data.ResourceDeposits != null)
            {
                for (int i = 0; i < data.ResourceDeposits.Length; i++)
                {
                    ResourceDeposit dep = data.ResourceDeposits[i];
                    int lm = data.CellContinentId[dep.CellId];
                    int pid = data.CellProvinceId[dep.CellId];

                    if (lm > 0 && lm <= maxLm)
                    {
                        if (dep.Type == ResourceType.Horses) lmHasHorses[lm] = true;
                        else if (dep.Type == ResourceType.Cattle) lmHasCattle[lm] = true;
                        else if (dep.Type == ResourceType.Sheep) lmHasSheep[lm] = true;
                        else if (dep.Category == ResourceCategory.DomesticableFauna) lmHasOtherFauna[lm] = true;
                    }

                    if (pid > 0 && pid <= totalProvs &&
                        (dep.Type == ResourceType.Iron || dep.Type == ResourceType.Copper || dep.Type == ResourceType.Tin))
                    {
                        provHasMetal[pid] = true;
                    }
                }
            }

            // Score every habitable land province as a potential Civilization Cradle
            var candidateProvs = new List<int>(totalProvs);
            for (int i = 0; i < totalProvs; i++)
            {
                ProvinceInfo p = provs[i];
                if (p.IsSeaZone || p.IsLake || p.IsImpassable) continue;
                if (p.AvgFertility < 0.24f) continue; // Arid deserts / polar tundra rarely spawn primary cradles

                int lm = p.LandmassId;
                float faunaScore = 0f;
                if (lm > 0 && lm <= maxLm)
                {
                    if (lmHasHorses[lm]) faunaScore += 8f;
                    if (lmHasCattle[lm]) faunaScore += 7f;
                    if (lmHasSheep[lm]) faunaScore += 5f;
                    if (lmHasOtherFauna[lm]) faunaScore += 4f;
                }

                // Local or neighboring Bronze/Iron metallurgy access
                bool hasLocalMetal = provHasMetal[p.Id];
                if (!hasLocalMetal)
                {
                    for (int k = 0; k < p.NeighborProvinceIds.Length; k++)
                    {
                        if (provHasMetal[p.NeighborProvinceIds[k]]) { hasLocalMetal = true; break; }
                    }
                }

                // East-West Temperate/Subtropical diffusion belt bonus (20..52 deg)
                float absLat = Math.Abs(data.CellLatitude[p.CapitalCell]);
                float axisBonus = (absLat >= 0.18f && absLat <= 0.62f) ? 10f : 3f;

                float cradleScore = p.AvgFertility * 48f
                                  + (p.HasRiver ? 18f : 0f)
                                  + (p.HasCoast ? 9f : 0f)
                                  + (hasLocalMetal ? 14f : 0f)
                                  + faunaScore
                                  + axisBonus;

                provs[i].CradleScore = cradleScore;
                candidateProvs.Add(p.Id);
            }

            if (candidateProvs.Count == 0)
            {
                data.Realms = Array.Empty<RealmInfo>();
                return;
            }

            candidateProvs.Sort((a, b) => provs[b - 1].CradleScore.CompareTo(provs[a - 1].CradleScore));

            // Select top well-spaced Civilization Cradles
            var cradleProvs = new List<int>(targetRealms);
            double minCradleDistSq = Math.Pow(data.Mesh.WorldWidth * 0.085, 2.0);
            for (int pass = 0; pass < 3 && cradleProvs.Count < targetRealms; pass++)
            {
                double thresh = pass == 0 ? minCradleDistSq : (pass == 1 ? minCradleDistSq * 0.42 : minCradleDistSq * 0.15);
                for (int i = 0; i < candidateProvs.Count && cradleProvs.Count < targetRealms; i++)
                {
                    int pid = candidateProvs[i];
                    Point2D pos = provs[pid - 1].CapitalPos;
                    bool ok = true;
                    for (int c = 0; c < cradleProvs.Count; c++)
                    {
                        if (data.Mesh.DistanceSquared(pos, provs[cradleProvs[c] - 1].CapitalPos) < thresh)
                        {
                            ok = false;
                            break;
                        }
                    }
                    if (!ok) continue;
                    cradleProvs.Add(pid);
                }
            }

            int numRealms = cradleProvs.Count;
            var realmBudget = new int[numRealms + 1];
            var realmCount = new int[numRealms + 1];
            var realmCapitalLat = new float[numRealms + 1];
            var provRealm = new int[totalProvs + 1];
            var bestCost = new float[totalProvs + 1];
            for (int p = 1; p <= totalProvs; p++) bestCost[p] = float.PositiveInfinity;

            var heap = new MinFloatIntIntHeap(totalProvs * 4);
            float avgProvsPerRealm = Math.Max(4f, (float)data.NumLandProvinces / Math.Max(1, numRealms) * 0.78f);

            for (int r = 0; r < numRealms; r++)
            {
                int rId = r + 1;
                int capPid = cradleProvs[r];
                float powerNorm = Clamp01((provs[capPid - 1].CradleScore - 35f) / 65f);
                // Stronger GGS cradles (fertile + horses/cattle + iron) expand into larger empires!
                realmBudget[rId] = Math.Max(3, (int)Math.Round(avgProvsPerRealm * (0.52f + powerNorm * 1.15f)));
                realmCapitalLat[rId] = data.CellLatitude[provs[capPid - 1].CapitalCell];

                provRealm[capPid] = rId;
                realmCount[rId] = 1;
                bestCost[capPid] = 0f;
                heap.Push(capPid, rId, 0f);
            }

            // Expand Realms over the Province Graph with East-West latitude diffusion & natural barriers!
            while (heap.Count > 0)
            {
                heap.Pop(out int pid, out int rId, out float cost);
                if (cost > bestCost[pid] + 1e-5f) continue;
                if (realmCount[rId] >= realmBudget[rId]) continue;

                ProvinceInfo cur = provs[pid - 1];
                int[] nbs = cur.NeighborProvinceIds;

                for (int i = 0; i < nbs.Length; i++)
                {
                    int npid = nbs[i];
                    ProvinceInfo nb = provs[npid - 1];
                    if (nb.IsImpassable || nb.IsLake) continue;

                    // Allow coastal realms to hop across 1 coastal Sea Zone to settle nearby shelf islands!
                    if (nb.IsSeaZone)
                    {
                        if (!cur.HasCoast) continue;
                        int[] seaNbs = nb.NeighborProvinceIds;
                        for (int s = 0; s < seaNbs.Length; s++)
                        {
                            int islandPid = seaNbs[s];
                            ProvinceInfo isl = provs[islandPid - 1];
                            if (isl.IsSeaZone || isl.IsLake || isl.IsImpassable) continue;
                            if (isl.AvgFertility < 0.16f) continue;
                            if (provRealm[islandPid] != 0) continue;

                            float seaHopDist = (float)Math.Sqrt(data.Mesh.DistanceSquared(cur.CapitalPos, isl.CapitalPos));
                            float hopCost = cost + seaHopDist * 2.1f;
                            if (hopCost < bestCost[islandPid])
                            {
                                bestCost[islandPid] = hopCost;
                                provRealm[islandPid] = rId;
                                realmCount[rId]++;
                                heap.Push(islandPid, rId, hopCost);
                                if (realmCount[rId] >= realmBudget[rId]) break;
                            }
                        }
                        continue;
                    }

                    // Leave deep hyper-arid wastelands & frozen tundra uncolonized unless bordering directly
                    if (nb.AvgFertility < 0.12f && (nb.DominantBiome == BiomeType.Desert || nb.DominantBiome == BiomeType.Tundra))
                        continue;

                    if (provRealm[npid] != 0) continue;

                    float dist = (float)Math.Sqrt(data.Mesh.DistanceSquared(cur.CapitalPos, nb.CapitalPos));

                    // Jared Diamond East-West Axis: expanding along similar latitude is cheap; crossing climate zones is costly!
                    float latDiff = Math.Abs(data.CellLatitude[nb.CapitalCell] - realmCapitalLat[rId]);
                    float axisCost = 1.0f + latDiff * 3.4f;

                    // Mountain & State cohesion costs
                    float elevCost = 1.0f + Math.Abs(nb.AvgElevation - cur.AvgElevation) * 6.5f + (nb.AvgElevation > 0.55f ? 1.8f : 0f);
                    float stateBonus = nb.StateId == cur.StateId ? 0.72f : 1.0f;
                    float fertBonus = nb.AvgFertility > 0.55f ? 0.80f : 1.15f;

                    float nextCost = cost + dist * axisCost * elevCost * stateBonus * fertBonus;
                    if (nextCost < bestCost[npid])
                    {
                        bestCost[npid] = nextCost;
                        provRealm[npid] = rId;
                        realmCount[rId]++;
                        heap.Push(npid, rId, nextCost);
                        if (realmCount[rId] >= realmBudget[rId]) break;
                    }
                }
            }

            // Aggregate final RealmInfo records and stamp onto Provinces & Cells
            var rProvCnt = new int[numRealms + 1];
            var rCellCnt = new int[numRealms + 1];
            var rDevSum = new float[numRealms + 1];

            for (int i = 0; i < totalProvs; i++)
            {
                int rId = provRealm[i + 1];
                provs[i].RealmId = rId;
                if (rId > 0 && rId <= numRealms)
                {
                    rProvCnt[rId]++;
                    rCellCnt[rId] += provs[i].CellCount;
                    rDevSum[rId] += provs[i].Development;
                }
            }

            var usedNames = new HashSet<string>();
            var realms = new RealmInfo[numRealms];
            for (int r = 1; r <= numRealms; r++)
            {
                int capPid = cradleProvs[r - 1];
                ProvinceInfo cap = provs[capPid - 1];
                int lm = cap.LandmassId;

                var traits = new List<string>(4);
                if (cap.HasRiver && cap.AvgFertility >= 0.65f) traits.Add("Alluvial Breadbasket");
                else if (cap.AvgFertility >= 0.65f) traits.Add("Chernozem Breadbasket");
                else if (cap.HasCoast) traits.Add("Maritime Cradle");
                else traits.Add("Highland Cradle");

                if (lm > 0 && lm <= maxLm)
                {
                    if (lmHasHorses[lm] && lmHasCattle[lm]) traits.Add("Horses & Cattle");
                    else if (lmHasHorses[lm]) traits.Add("Horses");
                    else if (lmHasCattle[lm]) traits.Add("Cattle");
                    else if (lmHasOtherFauna[lm]) traits.Add("Regional Fauna");
                }
                if (cap.TradeGood != ResourceType.None)
                    traits.Add(cap.TradeGood.ToString());

                string baseName = GenerateUniqueName(rng, usedNames, null);
                string title = RealmTitles[rng.Next(RealmTitles.Length)];

                realms[r - 1] = new RealmInfo
                {
                    Id = r,
                    Name = $"{title} {baseName}",
                    CapitalProvinceId = capPid,
                    CapitalCell = cap.CapitalCell,
                    CapitalPos = cap.CapitalPos,
                    ProvinceCount = rProvCnt[r],
                    CellCount = rCellCnt[r],
                    TotalDevelopment = rDevSum[r],
                    GgsPowerScore = cap.CradleScore,
                    CradleSummary = string.Join(" • ", traits)
                };
            }

            data.Realms = realms;

            for (int c = 0; c < data.NumCells; c++)
            {
                int p = data.CellProvinceId[c];
                if (p > 0 && p <= totalProvs)
                    data.CellRealmId[c] = provs[p - 1].RealmId;
            }
        }

        #endregion

        #region Naming & Min-Heap Helpers

        private static string GenerateUniqueName(Random rng, HashSet<string> used, string suffixWord)
        {
            for (int attempt = 0; attempt < 40; attempt++)
            {
                string p1 = PrefixSyllables[rng.Next(PrefixSyllables.Length)];
                string p2 = MidSyllables[rng.Next(MidSyllables.Length)];
                string p3 = ProvinceSuffixes[rng.Next(ProvinceSuffixes.Length)];
                string core = rng.NextDouble() < 0.55 ? (p1 + p2 + p3) : (p1 + p3);
                string full = string.IsNullOrEmpty(suffixWord) ? core : $"{core} {suffixWord}";
                if (used.Add(full))
                    return full;
            }
            string fallback = $"Terra-{used.Count + 1}";
            used.Add(fallback);
            return fallback;
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

        private sealed class MinFloatIntIntHeap
        {
            private int[] _a;
            private int[] _b;
            private float[] _keys;
            public int Count { get; private set; }

            public MinFloatIntIntHeap(int capacity)
            {
                int cap = Math.Max(32, capacity);
                _a = new int[cap];
                _b = new int[cap];
                _keys = new float[cap];
            }

            public void Push(int a, int b, float key)
            {
                if (Count == _a.Length)
                {
                    int newCap = _a.Length * 2;
                    Array.Resize(ref _a, newCap);
                    Array.Resize(ref _b, newCap);
                    Array.Resize(ref _keys, newCap);
                }
                int i = Count++;
                _a[i] = a;
                _b[i] = b;
                _keys[i] = key;
                while (i > 0)
                {
                    int p = (i - 1) >> 1;
                    if (_keys[p] <= _keys[i]) break;
                    Swap(i, p);
                    i = p;
                }
            }

            public void Pop(out int a, out int b, out float key)
            {
                a = _a[0];
                b = _b[0];
                key = _keys[0];
                int last = --Count;
                if (last > 0)
                {
                    _a[0] = _a[last];
                    _b[0] = _b[last];
                    _keys[0] = _keys[last];
                    int i = 0;
                    while (true)
                    {
                        int l = (i << 1) + 1;
                        int r = l + 1;
                        int s = i;
                        if (l < last && _keys[l] < _keys[s]) s = l;
                        if (r < last && _keys[r] < _keys[s]) s = r;
                        if (s == i) break;
                        Swap(i, s);
                        i = s;
                    }
                }
            }

            private void Swap(int i, int j)
            {
                int ta = _a[i]; _a[i] = _a[j]; _a[j] = ta;
                int tb = _b[i]; _b[i] = _b[j]; _b[j] = tb;
                float tk = _keys[i]; _keys[i] = _keys[j]; _keys[j] = tk;
            }
        }

        #endregion
    }
}
