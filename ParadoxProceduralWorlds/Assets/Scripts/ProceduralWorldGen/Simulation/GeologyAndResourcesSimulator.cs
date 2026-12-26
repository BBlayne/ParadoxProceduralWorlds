using System;
using System.Collections.Generic;
using ProceduralWorldGen.DualMesh;

namespace ProceduralWorldGen.Simulation
{
    /// <summary>
    /// Deterministic, engine-agnostic simulator for:
    /// 1. Meteoric Impact Craters (Ancient extinction-level astroblemes weathered by erosion + crisp Recent impacts).
    /// 2. Volcanism intensity &amp; discrete Volcano / Caldera / Kimberlite pipe sites.
    /// 3. Sub-cell Micro-Island Archipelagos (shelf islets, volcanic atolls, fjord skerries, hotspot islets).
    /// 4. Natural Soil Fertility ("Guns, Germs, &amp; Steel" breadbaskets: Chernozem black earth, alluvial rivers, volcanic ash, loess).
    /// 5. Geologically- and climatically-driven Mineral, Fuel, Peat, Fantasy Ore, &amp; Domesticable Fauna distribution.
    /// </summary>
    public static class GeologyAndResourcesSimulator
    {
        #region 1. Meteoric Impact Craters (Ancient Giant + Recent Major/Minor)

        /// <summary>
        /// Applies ancient extinction-level / giant astrobleme craters BEFORE erosion and glaciation so
        /// rivers, glaciers, and coastlines weather them into realistic scars (Sudbury / Chicxulub / Manicouagan).
        /// </summary>
        public static void ApplyAncientImpactCraters(WorldMapData data)
        {
            float freq = Clamp01(data.Config.ImpactCraterFrequency);
            if (freq < 0.05f)
            {
                data.ImpactCraters = Array.Empty<ImpactCrater>();
                return;
            }

            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            var rng = new Random(unchecked(data.Config.Seed * 73856093 + 9103));

            int count = Math.Max(1, (int)Math.Round(freq * 3.2f)); // ~2 at default 0.55, up to 3-4 at 1.0
            var craters = new List<ImpactCrater>(count + 6);

            // Prefer continental crust or shallow shelf away from polar rim so ancient scars are memorable
            var candidates = new List<int>(numCells / 3);
            for (int c = 0; c < numCells; c++)
            {
                if (mesh.CellIsBoundary[c]) continue;
                float absLat = Math.Abs(data.CellLatitude[c]);
                if (absLat > 0.78f) continue;
                if (data.CellCrustType[c] == CrustType.Continental)
                    candidates.Add(c);
            }
            if (candidates.Count < count)
            {
                for (int c = 0; c < numCells; c++)
                    if (!mesh.CellIsBoundary[c]) candidates.Add(c);
            }

            double minSpacingSq = Math.Pow(mesh.WorldWidth * 0.22, 2.0);
            int rimNoiseSeed = data.Config.Seed + 61091;

            for (int i = 0; i < count && candidates.Count > 0; i++)
            {
                int centerCell = PickSpacedCandidate(mesh, candidates, craters, minSpacingSq, rng);
                if (centerCell < 0) break;

                Point2D centerPos = mesh.CellSites[centerCell];
                float radius = (float)(mesh.WorldWidth * (0.032 + rng.NextDouble() * 0.024)); // ~65..115 units on 2048 map
                bool isOceanic = !data.CellIsLand[centerCell];

                var crater = new ImpactCrater
                {
                    Id = craters.Count,
                    CenterCell = centerCell,
                    Position = centerPos,
                    RadiusWorld = radius,
                    AgeTier = CraterAgeTier.AncientGiant,
                    IsOceanic = isOceanic,
                    MineralEnrichment = 0.85f + (float)rng.NextDouble() * 0.15f
                };
                craters.Add(crater);

                StampCraterOntoTerrain(data, crater, basinDepth: 0.26f, rimBoost: 0.20f, centralPeak: 0.13f, rimNoiseSeed + i * 313);
            }

            data.ImpactCraters = craters.ToArray();
            if (craters.Count > 0)
            {
                TectonicLandmassGenerator.RefreshLandmassesCoastlinesAndClimate(data);
            }
        }

        /// <summary>
        /// Applies younger Recent Major and Minor meteoric impacts AFTER fluvial erosion &amp; glaciation
        /// (and right before final river/lake routing) so their rims stay visibly crisp and can capture crater lakes.
        /// </summary>
        public static void ApplyRecentImpactCraters(WorldMapData data)
        {
            float freq = Clamp01(data.Config.ImpactCraterFrequency);
            if (freq < 0.05f) return;

            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            var rng = new Random(unchecked(data.Config.Seed * 19349663 + 4409));

            var craters = new List<ImpactCrater>(data.ImpactCraters ?? Array.Empty<ImpactCrater>());

            int recentMajor = Math.Max(1, (int)Math.Round(freq * 2.6f));
            int minorCount = Math.Max(1, (int)Math.Round(freq * 4.5f));

            var landCandidates = new List<int>(numCells / 3);
            for (int c = 0; c < numCells; c++)
            {
                if (!data.CellIsLand[c] || mesh.CellIsBoundary[c]) continue;
                if (data.CellModernIce[c] > 0.55f) continue;
                landCandidates.Add(c);
            }
            if (landCandidates.Count == 0) return;

            double minMajorSq = Math.Pow(mesh.WorldWidth * 0.14, 2.0);
            double minMinorSq = Math.Pow(mesh.WorldWidth * 0.07, 2.0);
            int rimNoiseSeed = data.Config.Seed + 71233;

            for (int i = 0; i < recentMajor; i++)
            {
                int centerCell = PickSpacedCandidate(mesh, landCandidates, craters, minMajorSq, rng);
                if (centerCell < 0) break;

                float radius = (float)(mesh.WorldWidth * (0.013 + rng.NextDouble() * 0.009)); // crisp ~26..45 unit ring
                var crater = new ImpactCrater
                {
                    Id = craters.Count,
                    CenterCell = centerCell,
                    Position = mesh.CellSites[centerCell],
                    RadiusWorld = radius,
                    AgeTier = CraterAgeTier.RecentMajor,
                    IsOceanic = false,
                    MineralEnrichment = 0.65f + (float)rng.NextDouble() * 0.25f
                };
                craters.Add(crater);

                StampCraterOntoTerrain(data, crater, basinDepth: 0.20f, rimBoost: 0.16f, centralPeak: 0.07f, rimNoiseSeed + i * 211);
            }

            for (int i = 0; i < minorCount; i++)
            {
                int centerCell = PickSpacedCandidate(mesh, landCandidates, craters, minMinorSq, rng);
                if (centerCell < 0) break;

                float radius = (float)(mesh.WorldWidth * (0.0065 + rng.NextDouble() * 0.0045));
                var crater = new ImpactCrater
                {
                    Id = craters.Count,
                    CenterCell = centerCell,
                    Position = mesh.CellSites[centerCell],
                    RadiusWorld = radius,
                    AgeTier = CraterAgeTier.Minor,
                    IsOceanic = false,
                    MineralEnrichment = 0.40f + (float)rng.NextDouble() * 0.25f
                };
                craters.Add(crater);

                StampCraterOntoTerrain(data, crater, basinDepth: 0.12f, rimBoost: 0.10f, centralPeak: 0.0f, rimNoiseSeed + 900 + i * 137);
            }

            data.ImpactCraters = craters.ToArray();
            TectonicLandmassGenerator.RefreshLandmassesCoastlinesAndClimate(data);
        }

        private static void StampCraterOntoTerrain(
            WorldMapData data,
            ImpactCrater crater,
            float basinDepth,
            float rimBoost,
            float centralPeak,
            int noiseSeed)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            double maxR = crater.RadiusWorld * 1.38;
            double maxRSq = maxR * maxR;
            double invR = 1.0 / Math.Max(1.0, crater.RadiusWorld);
            double halfW = mesh.WorldWidth * 0.5;

            // BFS outward from CenterCell strictly inside maxR -> O(affected cells), ultra-fast!
            var visited = new HashSet<int>();
            var queue = new Queue<int>(256);
            Span<int> neighbors = stackalloc int[64];

            visited.Add(crater.CenterCell);
            queue.Enqueue(crater.CenterCell);

            while (queue.Count > 0)
            {
                int c = queue.Dequeue();
                Point2D pt = mesh.CellSites[c];
                double dx = pt.X - crater.Position.X;
                if (mesh.IsCylindrical)
                {
                    if (dx > halfW) dx -= mesh.WorldWidth;
                    else if (dx < -halfW) dx += mesh.WorldWidth;
                }
                double dy = pt.Y - crater.Position.Y;
                double distSq = dx * dx + dy * dy;
                if (distSq > maxRSq) continue;

                double rNorm = Math.Sqrt(distSq) * invR;
                // Modulate rim radius slightly so craters look fractured and organic
                float rimVar = (float)TectonicLandmassGenerator.PeriodicValueNoise2D(
                    (pt.X / mesh.WorldWidth) * 28.0,
                    (pt.Y / mesh.WorldHeight) * 14.0,
                    28,
                    noiseSeed);
                double rAdj = rNorm * (0.90 + rimVar * 0.20);

                float delta = 0f;
                float melt = 0f;

                if (rAdj < 0.78)
                {
                    // Parabolic crater bowl + optional central rebound peak (complex crater!)
                    float bowlT = (float)(1.0 - Math.Pow(rAdj / 0.78, 2.0));
                    delta = -basinDepth * bowlT;
                    if (centralPeak > 0f && rAdj < 0.28)
                    {
                        float pk = (float)Math.Cos((rAdj / 0.28) * Math.PI * 0.5);
                        delta += centralPeak * pk * pk;
                    }
                    melt = crater.MineralEnrichment * (0.45f + 0.55f * (float)Math.Sin((rAdj / 0.78) * Math.PI));
                }
                else if (rAdj < 1.25)
                {
                    // Uplifted arcuate crater rim + ejecta blanket
                    float rimT = (float)Math.Sin(((rAdj - 0.78) / 0.47) * Math.PI);
                    delta = rimBoost * rimT * (0.70f + 0.60f * rimVar);
                    melt = crater.MineralEnrichment * 0.65f * rimT;
                }

                if (melt > data.CellImpactIntensity[c])
                    data.CellImpactIntensity[c] = Clamp01(melt);

                if (Math.Abs(delta) > 1e-4f)
                {
                    float newElev = data.CellElevation[c] + delta;
                    if (data.CellIsLand[c])
                    {
                        // Ancient giant coastal impacts can carve Chicxulub-style semicircular bays below sea level!
                        if (crater.AgeTier == CraterAgeTier.AncientGiant && newElev < -0.02f && data.CellCoastDistance[c] <= 8)
                        {
                            data.CellIsLand[c] = false;
                            data.CellElevation[c] = Math.Max(-0.45f, newElev);
                        }
                        else
                        {
                            data.CellElevation[c] = Math.Max(0.012f, Math.Min(1.0f, newElev));
                        }
                    }
                    else
                    {
                        // Oceanic rim uplift can poke above sea level as a ring atoll/island on shallow shelves
                        if (newElev > 0.02f && data.CellCrustType[c] == CrustType.Continental)
                        {
                            data.CellIsLand[c] = true;
                            data.CellElevation[c] = Math.Min(0.45f, newElev);
                        }
                        else
                        {
                            data.CellElevation[c] = Math.Max(-1.0f, Math.Min(-0.01f, newElev));
                        }
                    }
                }

                int nCount = mesh.GetCellNeighbors(c, neighbors);
                int limit = Math.Min(nCount, neighbors.Length);
                for (int k = 0; k < limit; k++)
                {
                    int nb = neighbors[k];
                    if (visited.Add(nb))
                        queue.Enqueue(nb);
                }
            }
        }

        private static int PickSpacedCandidate(
            DualMesh.DualMesh mesh,
            List<int> candidates,
            List<ImpactCrater> existing,
            double minSpacingSq,
            Random rng)
        {
            for (int attempt = 0; attempt < 160; attempt++)
            {
                int cell = candidates[rng.Next(candidates.Count)];
                Point2D pos = mesh.CellSites[cell];
                bool ok = true;
                for (int i = 0; i < existing.Count; i++)
                {
                    if (mesh.DistanceSquared(pos, existing[i].Position) < minSpacingSq)
                    {
                        ok = false;
                        break;
                    }
                }
                if (ok) return cell;
            }
            return -1;
        }

        #endregion

        #region 2. Volcanism Layer, Sub-Cell Micro-Islands, Natural Soils & Resources (Stage 7)

        public static void RunGeologyAndResourcesStage(WorldMapData data)
        {
            ComputeVolcanismAndVolcanoes(data);
            GenerateSubCellMicroIslands(data);
            ComputeSoilFertility(data);
            DistributeGeologicalResources(data);
        }

        private static void ComputeVolcanismAndVolcanoes(WorldMapData data)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            int numEdges = mesh.NumEdges;
            Span<int> neighbors = stackalloc int[64];

            Array.Clear(data.CellVolcanism, 0, numCells);

            // Seed volcanism from subduction arcs (overriding side!), continental rifts, mid-ocean ridges, and hotspots
            for (int e = 0; e < numEdges; e++)
            {
                PlateBoundaryType bt = data.EdgePlateBoundary[e];
                if (bt == PlateBoundaryType.None) continue;

                float stress = Math.Min(1.3f, Math.Abs(data.EdgeBoundaryStress[e]));
                mesh.GetEdgeCells(e, out int cA, out int cB);

                if (bt == PlateBoundaryType.ConvergentSubduction || bt == PlateBoundaryType.ConvergentOceanicArc)
                {
                    int over = data.EdgeOverridingCell[e];
                    if (over >= 0)
                    {
                        // Subduction arc volcanism erupts on the overriding plate just behind the trench
                        float v = Clamp01(0.55f + stress * 0.40f);
                        if (v > data.CellVolcanism[over]) data.CellVolcanism[over] = v;
                        int nCount = mesh.GetCellNeighbors(over, neighbors);
                        int limit = Math.Min(nCount, neighbors.Length);
                        for (int k = 0; k < limit; k++)
                        {
                            int nb = neighbors[k];
                            if (data.CellPlateId[nb] == data.CellPlateId[over])
                            {
                                float nv = v * 0.88f;
                                if (nv > data.CellVolcanism[nb]) data.CellVolcanism[nb] = nv;
                            }
                        }
                    }
                }
                else if (bt == PlateBoundaryType.DivergentRift)
                {
                    float v = Clamp01(0.45f + stress * 0.35f);
                    if (v > data.CellVolcanism[cA]) data.CellVolcanism[cA] = v;
                    if (v > data.CellVolcanism[cB]) data.CellVolcanism[cB] = v;
                }
                else if (bt == PlateBoundaryType.DivergentRidge)
                {
                    float v = Clamp01(0.32f + stress * 0.28f);
                    if (v > data.CellVolcanism[cA]) data.CellVolcanism[cA] = v;
                    if (v > data.CellVolcanism[cB]) data.CellVolcanism[cB] = v;
                }
            }

            // Mantle plume hotspots contribute strong localized shield volcanism
            for (int c = 0; c < numCells; c++)
            {
                float hs = data.CellHotspotIntensity[c];
                if (hs > 0.05f)
                {
                    float v = Clamp01(hs * 1.15f);
                    if (v > data.CellVolcanism[c]) data.CellVolcanism[c] = v;
                }
            }

            // Diffuse volcanic heat/ash belts outward smoothly (2-3 rings)
            int diffPasses = Math.Max(2, Math.Min(4, (int)Math.Round(Math.Sqrt(numCells / 12000.0) * 1.8)));
            var nextBuf = new float[numCells];
            for (int pass = 0; pass < diffPasses; pass++)
            {
                Array.Copy(data.CellVolcanism, nextBuf, numCells);
                for (int c = 0; c < numCells; c++)
                {
                    float cur = data.CellVolcanism[c];
                    if (cur < 0.10f) continue;
                    float spread = cur * 0.62f;
                    int nCount = mesh.GetCellNeighbors(c, neighbors);
                    int limit = Math.Min(nCount, neighbors.Length);
                    for (int k = 0; k < limit; k++)
                    {
                        int nb = neighbors[k];
                        if (spread > nextBuf[nb]) nextBuf[nb] = spread;
                    }
                }
                Array.Copy(nextBuf, data.CellVolcanism, numCells);
            }

            // Select discrete major Volcano / Caldera / Ancient Kimberlite Pipe landmarks
            var rng = new Random(unchecked(data.Config.Seed * 83492791 + 551));
            var volcanoes = new List<VolcanoSite>(64);
            double minVolcDistSq = Math.Pow(mesh.WorldWidth * 0.042, 2.0);

            // 1. Active Hotspot Shield Volcanoes (every plume head)
            if (data.Hotspots != null)
            {
                for (int h = 0; h < data.Hotspots.Length; h++)
                {
                    volcanoes.Add(new VolcanoSite
                    {
                        Id = volcanoes.Count,
                        CellId = data.Hotspots[h].PlumeCell,
                        Position = data.Hotspots[h].PlumePosition,
                        Type = VolcanoType.HotspotShield,
                        Activity = 1.0f
                    });
                }
            }

            // 2. Subduction Stratovolcanoes & Rift Volcanoes on elevated volcanic belts
            var stratCandidates = new List<int>(numCells / 16);
            var kimberliteCandidates = new List<int>(numCells / 16);
            for (int c = 0; c < numCells; c++)
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) continue;
                if (data.CellVolcanism[c] > 0.52f && data.CellElevation[c] > 0.22f)
                    stratCandidates.Add(c);
                else if (data.CellAncientOrogeny[c] > 0.35f && data.CellVolcanism[c] < 0.15f && data.CellCoastDistance[c] >= 4)
                    kimberliteCandidates.Add(c);
            }

            stratCandidates.Sort((a, b) => (data.CellVolcanism[b] + data.CellElevation[b]).CompareTo(data.CellVolcanism[a] + data.CellElevation[a]));
            int maxStrats = 24;
            int addedStrats = 0;
            for (int i = 0; i < stratCandidates.Count && addedStrats < maxStrats; i++)
            {
                int c = stratCandidates[i];
                Point2D pos = mesh.CellSites[c];
                if (!IsFarFromVolcanoes(mesh, pos, volcanoes, minVolcDistSq)) continue;

                // Determine if rift-driven or subduction-driven
                VolcanoType vType = VolcanoType.SubductionStratovolcano;
                Span<int> cEdges = stackalloc int[64];
                int ec = mesh.GetCellEdges(c, cEdges);
                for (int k = 0; k < Math.Min(ec, cEdges.Length); k++)
                {
                    if (data.EdgePlateBoundary[cEdges[k]] == PlateBoundaryType.DivergentRift)
                    {
                        vType = VolcanoType.RiftVolcano;
                        break;
                    }
                }

                volcanoes.Add(new VolcanoSite
                {
                    Id = volcanoes.Count,
                    CellId = c,
                    Position = pos,
                    Type = vType,
                    Activity = Clamp01(data.CellVolcanism[c])
                });
                addedStrats++;
            }

            // 3. Ancient Craton Kimberlite Pipes (deep extinct volcanic diamond pipes!)
            int maxKimberlites = 8;
            int addedKimb = 0;
            double minKimbDistSq = Math.Pow(mesh.WorldWidth * 0.08, 2.0);
            for (int attempt = 0; attempt < 200 && kimberliteCandidates.Count > 0 && addedKimb < maxKimberlites; attempt++)
            {
                int c = kimberliteCandidates[rng.Next(kimberliteCandidates.Count)];
                Point2D pos = mesh.CellSites[c];
                if (!IsFarFromVolcanoes(mesh, pos, volcanoes, minKimbDistSq)) continue;

                volcanoes.Add(new VolcanoSite
                {
                    Id = volcanoes.Count,
                    CellId = c,
                    Position = pos,
                    Type = VolcanoType.AncientKimberlitePipe,
                    Activity = 0.15f
                });
                addedKimb++;
            }

            data.Volcanoes = volcanoes.ToArray();
        }

        private static bool IsFarFromVolcanoes(DualMesh.DualMesh mesh, Point2D pos, List<VolcanoSite> list, double minDistSq)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (mesh.DistanceSquared(pos, list[i].Position) < minDistSq)
                    return false;
            }
            return true;
        }

        private static void GenerateSubCellMicroIslands(WorldMapData data)
        {
            float archDial = Clamp01(data.Config.ArchipelagoDensity);
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            Array.Clear(data.CellArchipelagoDensity, 0, numCells);

            if (archDial < 0.04f)
            {
                data.MicroIslands = Array.Empty<MicroIsland>();
                return;
            }

            int archNoiseSeed = data.Config.Seed + 88177;
            var rng = new Random(unchecked(data.Config.Seed * 41231 + 17));
            float avgSpacing = (float)Math.Sqrt((mesh.WorldWidth * mesh.WorldHeight) / Math.Max(1, numCells));
            var candidateCells = new List<(int cell, float score, byte archetype)>(numCells / 12);

            for (int c = 0; c < numCells; c++)
            {
                if (data.CellIsLand[c] || mesh.CellIsBoundary[c]) continue;
                if (data.CellModernIce[c] >= 0.35f) continue; // Keep open sea-ice pack clear

                Point2D pt = mesh.CellSites[c];
                float clusterNoise = (float)TectonicLandmassGenerator.PeriodicValueNoise2D(
                    (pt.X / mesh.WorldWidth) * 18.0,
                    (pt.Y / mesh.WorldHeight) * 9.0,
                    18,
                    archNoiseSeed);
                float fineNoise = (float)TectonicLandmassGenerator.PeriodicValueNoise2D(
                    (pt.X / mesh.WorldWidth) * 44.0,
                    (pt.Y / mesh.WorldHeight) * 22.0,
                    44,
                    archNoiseSeed + 97);
                float patch = clusterNoise * 0.65f + fineNoise * 0.35f;

                float density = 0f;
                byte archetype = 0;

                // 1. Volcanic Island Arcs & Submerged Seamount Atolls (Marianas / Aleutians / Indonesia)
                if (data.CellVolcanism[c] > 0.28f && data.CellElevation[c] > -0.58f && patch > 0.44f)
                {
                    density = Clamp01((data.CellVolcanism[c] - 0.20f) * 1.15f * ((patch - 0.44f) / 0.56f)) * archDial;
                    archetype = 1;
                }
                // 2. Hotspot Trailing Atoll / Volcanic Islets (Hawaii / French Polynesia / Canaries)
                else if (data.CellHotspotIntensity[c] > 0.14f && patch > 0.34f)
                {
                    density = Clamp01(data.CellHotspotIntensity[c] * 1.4f) * archDial;
                    archetype = 3;
                }
                // 3. Glaciated Fjord Coastal Skerries (Norway / Scotland / Patagonia / Alaska)
                else if (data.CellPaleoIce[c] > 0.22f && data.CellCoastDistance[c] >= -3 && data.CellCoastDistance[c] <= -1 && patch > 0.48f)
                {
                    density = Clamp01(data.CellPaleoIce[c] * ((patch - 0.48f) / 0.52f) * 1.35f) * archDial;
                    archetype = 2;
                }
                // 4. Shallow Continental Shelf Archipelagos (Aegean / Bahamas / Florida Keys / Indonesia)
                else if (data.CellCrustType[c] == CrustType.Continental && data.CellElevation[c] > -0.17f &&
                         data.CellCoastDistance[c] >= -5 && patch > 0.56f)
                {
                    float shallowT = Clamp01((data.CellElevation[c] + 0.17f) / 0.16f);
                    density = Clamp01(shallowT * ((patch - 0.56f) / 0.44f) * 1.45f) * archDial;
                    archetype = 0;
                }

                if (density > 0.14f)
                {
                    data.CellArchipelagoDensity[c] = density;
                    candidateCells.Add((c, density, archetype));
                }
            }

            // Cap total rendered archipelago cells cleanly (~600 cells) so archipelagos cluster naturally without clutter
            int maxArchCells = Math.Max(120, Math.Min(640, (int)Math.Round((numCells / 50000.0) * 520.0 * archDial)));
            if (candidateCells.Count > maxArchCells)
            {
                candidateCells.Sort((a, b) => b.score.CompareTo(a.score));
                candidateCells.RemoveRange(maxArchCells, candidateCells.Count - maxArchCells);
            }

            // Build spatial hash grid for O(1) pairwise non-overlap clearance checks across neighboring cells!
            const int hashCols = 128;
            const int hashRows = 64;
            var spatialGrid = new List<int>[hashCols * hashRows];
            double invCellW = hashCols / Math.Max(1.0, mesh.WorldWidth);
            double invCellH = hashRows / Math.Max(1.0, mesh.WorldHeight);
            double halfW = mesh.WorldWidth * 0.5;
            Span<int> neighbors = stackalloc int[64];

            var islands = new List<MicroIsland>(candidateCells.Count * 2);

            for (int i = 0; i < candidateCells.Count; i++)
            {
                var (cell, score, archetype) = candidateCells[i];
                Point2D site = mesh.CellSites[cell];

                // Compute safe local inscribed radius from nearest neighboring cell (especially land cells!)
                float minNbDist = avgSpacing;
                float minLandDist = avgSpacing * 2.5f;
                double coastDirX = 1.0, coastDirY = 0.0;
                bool foundLandNb = false;

                int nCount = mesh.GetCellNeighbors(cell, neighbors);
                int nLim = Math.Min(nCount, neighbors.Length);
                for (int k = 0; k < nLim; k++)
                {
                    int nb = neighbors[k];
                    Point2D nPt = mesh.CellSites[nb];
                    double dx = nPt.X - site.X;
                    if (mesh.IsCylindrical)
                    {
                        if (dx > halfW) dx -= mesh.WorldWidth;
                        else if (dx < -halfW) dx += mesh.WorldWidth;
                    }
                    double dy = nPt.Y - site.Y;
                    float d = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (d < minNbDist) minNbDist = d;
                    if (data.CellIsLand[nb] && d < minLandDist)
                    {
                        minLandDist = d;
                        // Align fjord skerries & coastal islets parallel to the shoreline!
                        if (d > 1e-4f) { coastDirX = -dy / d; coastDirY = dx / d; foundLandNb = true; }
                    }
                }

                // Keep islets comfortably inside open water (never clipping into mainland shores!)
                float maxAllowedExtent = Math.Min(minNbDist * 0.44f, minLandDist * 0.34f);
                if (maxAllowedExtent < avgSpacing * 0.14f) continue;

                // Spawn 1..3 cleanly separated sub-cell mini-islands inside this cell's safe water zone
                int targetCount = score > 0.65f ? 3 : (score > 0.35f ? 2 : 1);

                for (int k = 0; k < targetCount; k++)
                {
                    for (int attempt = 0; attempt < 8; attempt++)
                    {
                        double ang = (k * 2.3999632) + rng.NextDouble() * 1.45;
                        double offsetR = maxAllowedExtent * (0.12 + rng.NextDouble() * 0.56);
                        double ix = site.X + Math.Cos(ang) * offsetR;
                        double iy = Math.Max(4.0, Math.Min(mesh.WorldHeight - 4.0, site.Y + Math.Sin(ang) * offsetR));
                        if (mesh.IsCylindrical)
                        {
                            ix %= mesh.WorldWidth;
                            if (ix < 0.0) ix += mesh.WorldWidth;
                        }

                        // Compact, realistic islet sizing so reef halo (1.26x) stays crisp and separated
                        float baseR = Math.Min(maxAllowedExtent * 0.42f, avgSpacing * (0.10f + (float)rng.NextDouble() * 0.11f) * (0.78f + 0.32f * score));
                        float aspect = (archetype == 1 || archetype == 2)
                            ? (1.28f + (float)rng.NextDouble() * 0.55f)
                            : (1.05f + (float)rng.NextDouble() * 0.40f);
                        float rx = baseR * aspect;
                        float ry = baseR / (float)Math.Sqrt(aspect);
                        float boundR = Math.Max(rx, ry) * 1.32f; // includes reef halo + breathing gap!

                        // Check strict clearance against nearby land cells
                        bool hitsLand = false;
                        for (int n = 0; n < nLim; n++)
                        {
                            int nb = neighbors[n];
                            if (!data.CellIsLand[nb]) continue;
                            double dSq = mesh.DistanceSquared(new Point2D(ix, iy), mesh.CellSites[nb]);
                            double minShore = minNbDist * 0.52 + boundR;
                            if (dSq < minShore * minShore) { hitsLand = true; break; }
                        }
                        if (hitsLand) continue;

                        // Check strict pairwise clearance against ALL already-placed micro-islands via spatial hash!
                        int gx = Math.Max(0, Math.Min(hashCols - 1, (int)(ix * invCellW)));
                        int gy = Math.Max(0, Math.Min(hashRows - 1, (int)(iy * invCellH)));
                        bool overlaps = false;
                        for (int dyCell = -1; dyCell <= 1 && !overlaps; dyCell++)
                        {
                            int ny = gy + dyCell;
                            if (ny < 0 || ny >= hashRows) continue;
                            for (int dxCell = -1; dxCell <= 1 && !overlaps; dxCell++)
                            {
                                int nx = gx + dxCell;
                                if (mesh.IsCylindrical)
                                {
                                    if (nx < 0) nx += hashCols;
                                    else if (nx >= hashCols) nx -= hashCols;
                                }
                                else if (nx < 0 || nx >= hashCols) continue;

                                var bucket = spatialGrid[ny * hashCols + nx];
                                if (bucket == null) continue;
                                for (int b = 0; b < bucket.Count; b++)
                                {
                                    MicroIsland other = islands[bucket[b]];
                                    float otherBound = Math.Max(other.RadiusX, other.RadiusY) * 1.32f;
                                    double minClear = boundR + otherBound;
                                    if (mesh.DistanceSquared(new Point2D(ix, iy), other.Center) < minClear * minClear)
                                    {
                                        overlaps = true;
                                        break;
                                    }
                                }
                            }
                        }
                        if (overlaps) continue;

                        // Orient fjord skerries parallel to coast, volcanic arcs gently along local flow, others organic
                        float orientAngle = foundLandNb && (archetype == 2 || archetype == 0)
                            ? (float)(Math.Atan2(coastDirY, coastDirX) + (rng.NextDouble() - 0.5) * 0.55)
                            : (float)(rng.NextDouble() * Math.PI);

                        int idx = islands.Count;
                        islands.Add(new MicroIsland
                        {
                            CellId = cell,
                            Center = new Point2D(ix, iy),
                            RadiusX = rx,
                            RadiusY = ry,
                            AngleRad = orientAngle,
                            Elevation = 0.06f + score * 0.22f,
                            Archetype = archetype
                        });

                        int bucketIdx = gy * hashCols + gx;
                        if (spatialGrid[bucketIdx] == null) spatialGrid[bucketIdx] = new List<int>(4);
                        spatialGrid[bucketIdx].Add(idx);
                        break;
                    }
                }
            }

            data.MicroIslands = islands.ToArray();
        }

        private static void ComputeSoilFertility(WorldMapData data)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            int numEdges = mesh.NumEdges;
            Span<int> neighbors = stackalloc int[64];

            Array.Clear(data.CellSoilFertility, 0, numCells);

            // Precompute strongest adjacent Voronoi-edge river discharge per cell (alluvial floodplains!)
            var cellAdjRiver = new float[numCells];
            float invSqrtMax = data.MaxRiverFlux > 1f ? 1.0f / (float)Math.Sqrt(data.MaxRiverFlux) : 0f;
            for (int e = 0; e < numEdges; e++)
            {
                float rf = data.EdgeRiverFlux[e];
                if (rf <= 0f) continue;
                mesh.GetEdgeCells(e, out int cA, out int cB);
                float norm = Clamp01((float)Math.Sqrt(rf) * invSqrtMax);
                if (norm > cellAdjRiver[cA]) cellAdjRiver[cA] = norm;
                if (norm > cellAdjRiver[cB]) cellAdjRiver[cB] = norm;
            }

            // Diffuse alluvial floodplain fertility 1 ring outward from major rivers
            var alluvialBonus = new float[numCells];
            for (int c = 0; c < numCells; c++)
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) continue;
                float r = cellAdjRiver[c];
                if (r > 0f)
                {
                    alluvialBonus[c] = 0.24f + r * 0.34f;
                }
                else
                {
                    int nCount = mesh.GetCellNeighbors(c, neighbors);
                    int limit = Math.Min(nCount, neighbors.Length);
                    float maxNb = 0f;
                    for (int k = 0; k < limit; k++)
                    {
                        float nbR = cellAdjRiver[neighbors[k]];
                        if (nbR > maxNb) maxNb = nbR;
                    }
                    if (maxNb > 0.12f)
                        alluvialBonus[c] = maxNb * 0.26f;
                }
            }

            for (int c = 0; c < numCells; c++)
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c] || data.CellModernIce[c] >= 0.35f)
                {
                    data.CellSoilFertility[c] = 0f;
                    continue;
                }

                float t = data.CellTemperature[c];
                float m = data.CellMoisture[c];
                float e = data.CellElevation[c];
                BiomeType biome = (BiomeType)data.CellBiomeId[c];

                // 1. Base climate-biome soil richness (Chernozem black-earth temperate grasslands/steppes like Ukraine shine!)
                float baseSoil = 0.22f;
                switch (biome)
                {
                    case BiomeType.TemperateGrassland: baseSoil = 0.72f; break; // Chernozem / Prairie breadbasket!
                    case BiomeType.TemperateForest: baseSoil = 0.58f; break;    // Rich deciduous brown earth
                    case BiomeType.Mediterranean: baseSoil = 0.54f; break;
                    case BiomeType.Savanna: baseSoil = 0.44f; break;
                    case BiomeType.TropicalDryForest: baseSoil = 0.42f; break;
                    case BiomeType.ColdSteppe: baseSoil = 0.40f; break;
                    case BiomeType.TemperateRainforest: baseSoil = 0.46f; break;
                    case BiomeType.TropicalRainforest: baseSoil = 0.30f; break; // Realistic leached tropical laterite (unless volcanic/alluvial!)
                    case BiomeType.BorealForest: baseSoil = 0.24f; break;       // Acidic podzol
                    case BiomeType.Tundra: baseSoil = 0.08f; break;
                    case BiomeType.Desert: baseSoil = 0.04f; break;
                    case BiomeType.AlpineMountain: baseSoil = 0.07f; break;
                }

                // 2. Alluvial River Valley & Delta Fertility (Nile, Mesopotamia, Ganges, Yangtze!)
                float lowlandFactor = Clamp01(1.0f - Math.Max(0f, e - 0.10f) / 0.36f);
                float riverSoil = alluvialBonus[c] * (0.45f + 0.55f * lowlandFactor);
                if (data.CellErosionDelta[c] > 0.002f)
                    riverSoil += Math.Min(0.14f, data.CellErosionDelta[c] * 10f); // Alluvial silt deposition!

                // 3. Volcanic Ash Andosol Bonus (Java, Sicily, Campania, Japan, Andes!)
                float volcanicSoil = (data.CellVolcanism[c] > 0.12f && m > 0.22f)
                    ? Clamp01(data.CellVolcanism[c]) * 0.36f * Clamp01((m - 0.15f) / 0.40f)
                    : 0f;

                // 4. Glacial Loess Outwash Plain Bonus (Northern Europe / Midwest / Huang He!)
                float loessSoil = (data.CellPaleoIce[c] > 0.06f && data.CellPaleoIce[c] < 0.52f && t > 0.30f && e < 0.30f)
                    ? 0.15f
                    : 0f;

                // 5. Steep altitude & extreme cold penalties
                float slopePenalty = e > 0.40f ? Clamp01(1.0f - (e - 0.40f) / 0.45f) : 1.0f;
                float coldPenalty = t < 0.26f ? Clamp01(t / 0.26f) : 1.0f;

                float total = (baseSoil + riverSoil + volcanicSoil + loessSoil) * slopePenalty * coldPenalty;
                data.CellSoilFertility[c] = Clamp01(total);
            }
        }

        private static void DistributeGeologicalResources(WorldMapData data)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            int numEdges = mesh.NumEdges;
            var rng = new Random(unchecked(data.Config.Seed * 92821 + 3307));

            Array.Clear(data.CellPrimaryResource, 0, numCells);
            for (int c = 0; c < numCells; c++) data.CellDepositIndex[c] = -1;

            // Precompute quick per-cell boundary proximity tags
            var nearSubduction = new bool[numCells];
            var nearCollision = new bool[numCells];
            var nearRift = new bool[numCells];
            var adjRiverFlux = new float[numCells];

            for (int e = 0; e < numEdges; e++)
            {
                mesh.GetEdgeCells(e, out int cA, out int cB);
                PlateBoundaryType bt = data.EdgePlateBoundary[e];
                if (bt == PlateBoundaryType.ConvergentSubduction || bt == PlateBoundaryType.ConvergentOceanicArc)
                {
                    nearSubduction[cA] = true;
                    nearSubduction[cB] = true;
                }
                else if (bt == PlateBoundaryType.ConvergentCollision)
                {
                    nearCollision[cA] = true;
                    nearCollision[cB] = true;
                }
                else if (bt == PlateBoundaryType.DivergentRift)
                {
                    nearRift[cA] = true;
                    nearRift[cB] = true;
                }

                float rf = data.EdgeRiverFlux[e];
                if (rf > adjRiverFlux[cA]) adjRiverFlux[cA] = rf;
                if (rf > adjRiverFlux[cB]) adjRiverFlux[cB] = rf;
            }

            // Expand boundary tags 2 rings so mineralized belts have realistic width
            Span<int> neighbors = stackalloc int[64];
            ExpandMask(mesh, nearSubduction, 2, neighbors);
            ExpandMask(mesh, nearCollision, 2, neighbors);
            ExpandMask(mesh, nearRift, 2, neighbors);

            // Identify kimberlite cells
            var isKimberlite = new bool[numCells];
            if (data.Volcanoes != null)
            {
                for (int v = 0; v < data.Volcanoes.Length; v++)
                {
                    if (data.Volcanoes[v].Type == VolcanoType.AncientKimberlitePipe)
                        isKimberlite[data.Volcanoes[v].CellId] = true;
                }
            }

            // Assign Guns, Germs, & Steel regional continental fauna affinities so continents have authentic asymmetry!
            int maxCont = Math.Max(1, data.NumLandmasses);
            var contHasHorses = new bool[maxCont + 1];
            var contHasCattle = new bool[maxCont + 1];
            var contHasElephants = new bool[maxCont + 1];
            var contHasLlamas = new bool[maxCont + 1];
            for (int cid = 1; cid <= maxCont; cid++)
            {
                bool isEurasia = cid == data.MajorContinentId || cid == 1;
                contHasHorses[cid] = isEurasia || rng.NextDouble() < 0.35;
                contHasCattle[cid] = isEurasia || rng.NextDouble() < 0.55;
                contHasElephants[cid] = isEurasia || rng.NextDouble() < 0.45;
                contHasLlamas[cid] = !isEurasia || rng.NextDouble() < 0.35;
            }

            var deposits = new List<ResourceDeposit>(256);
            var usedCells = new HashSet<int>();
            double worldScale = mesh.WorldWidth;

            void PlaceResource(
                ResourceType type,
                int targetCount,
                double minDistFraction,
                Func<int, (float score, string origin)> evaluator)
            {
                if (targetCount <= 0) return;

                var scored = new List<(int cell, float score, string origin)>(256);
                for (int c = 0; c < numCells; c++)
                {
                    if (usedCells.Contains(c) || mesh.CellIsBoundary[c]) continue;
                    var (sc, orig) = evaluator(c);
                    if (sc > 0.25f)
                    {
                        // Small deterministic jitter prevents grid-aligned clumping while keeping top geological sites dominant
                        float jittered = sc * (0.86f + (float)rng.NextDouble() * 0.28f);
                        scored.Add((c, jittered, orig));
                    }
                }

                if (scored.Count == 0) return;
                scored.Sort((a, b) => b.score.CompareTo(a.score));

                double minDistSq = Math.Pow(worldScale * minDistFraction, 2.0);
                var placedOfType = new List<Point2D>(targetCount);
                ResourceCategory cat = WorldMapData.GetResourceCategory(type);

                for (int i = 0; i < scored.Count && placedOfType.Count < targetCount; i++)
                {
                    var (cell, score, origin) = scored[i];
                    Point2D pos = mesh.CellSites[cell];

                    bool tooClose = false;
                    for (int p = 0; p < placedOfType.Count; p++)
                    {
                        if (mesh.DistanceSquared(pos, placedOfType[p]) < minDistSq)
                        {
                            tooClose = true;
                            break;
                        }
                    }
                    if (tooClose) continue;

                    byte richness = score >= 0.88f ? (byte)3 : (score >= 0.58f ? (byte)2 : (byte)1);
                    int depIdx = deposits.Count;
                    deposits.Add(new ResourceDeposit
                    {
                        Id = depIdx,
                        CellId = cell,
                        Position = pos,
                        Type = type,
                        Category = cat,
                        Richness = richness,
                        Origin = origin
                    });
                    data.CellPrimaryResource[cell] = type;
                    data.CellDepositIndex[cell] = depIdx;
                    usedCells.Add(cell);
                    placedOfType.Add(pos);
                }
            }

            // --- Industrial & Strategic Metals ---
            PlaceResource(ResourceType.Iron, 20, 0.065, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                if (data.CellImpactIntensity[c] > 0.45f)
                    return (0.75f + data.CellImpactIntensity[c] * 0.35f, "Impact-Excavated Iron Belt");
                float score = data.CellAncientOrogeny[c] * 0.85f + (data.CellElevation[c] > 0.28f ? 0.28f : 0.08f);
                return (score, data.CellAncientOrogeny[c] > 0.30f ? "Craton Banded Iron Formation" : "Highland Magnetite");
            });

            PlaceResource(ResourceType.Copper, 14, 0.075, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                float score = (nearSubduction[c] ? 0.55f : 0f) + data.CellVolcanism[c] * 0.60f + data.CellAncientOrogeny[c] * 0.25f;
                return (score, nearSubduction[c] ? "Subduction Porphyry Copper" : "Volcanic Hydrothermal Copper");
            });

            PlaceResource(ResourceType.Tin, 9, 0.095, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                float score = data.CellAncientOrogeny[c] * 0.75f + (nearCollision[c] ? 0.42f : 0f) + (data.CellElevation[c] > 0.30f ? 0.18f : 0f);
                return (score, "Ancient Granitic Greisen Belt");
            });

            PlaceResource(ResourceType.Aluminium, 11, 0.085, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                // Bauxite forms in hot, wet, gently sloped tropical laterite weathering zones!
                if (data.CellTemperature[c] < 0.62f || data.CellRainfall[c] < 0.42f || data.CellElevation[c] > 0.38f) return (0f, null);
                float score = (data.CellTemperature[c] - 0.50f) * 1.1f + (data.CellRainfall[c] - 0.30f) * 0.9f;
                return (score, "Tropical Laterite Bauxite");
            });

            PlaceResource(ResourceType.Chromium, 8, 0.10, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                float imp = data.CellImpactIntensity[c];
                float score = imp * 0.95f + (nearRift[c] ? 0.52f : 0f) + (nearCollision[c] ? 0.45f : 0f);
                return (score, imp > 0.35f ? "Impact Ultramafic Intrusion" : (nearRift[c] ? "Rift Layered Igneous Complex" : "Ophiolite Collision Suture"));
            });

            PlaceResource(ResourceType.Uranium, 7, 0.11, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                if (data.CellAncientOrogeny[c] < 0.25f) return (0f, null);
                float aridity = 1.0f - data.CellRainfall[c];
                float score = data.CellAncientOrogeny[c] * 0.75f + aridity * 0.40f;
                return (score, aridity > 0.55f ? "Arid Shield Sandstone Basin" : "Ancient Craton Granite");
            });

            // --- Precious Metals & Gems ---
            PlaceResource(ResourceType.Gold, 11, 0.085, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                if (data.CellImpactIntensity[c] > 0.45f)
                    return (0.80f + data.CellImpactIntensity[c] * 0.35f, "Ancient Impact Dome Gold");
                if (adjRiverFlux[c] > 15f && data.CellElevation[c] > 0.12f && data.CellElevation[c] < 0.42f)
                    return (0.62f + Math.Min(0.35f, adjRiverFlux[c] / 120f), "Alluvial River Placer Gold");
                float score = (nearSubduction[c] || nearCollision[c] ? 0.48f : 0f) + data.CellVolcanism[c] * 0.45f + data.CellAncientOrogeny[c] * 0.35f;
                return (score, "Orogenic Hydrothermal Gold Lode");
            });

            PlaceResource(ResourceType.Silver, 10, 0.085, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                if (data.CellElevation[c] < 0.28f) return (0f, null);
                float score = (nearSubduction[c] ? 0.55f : 0f) + data.CellVolcanism[c] * 0.55f + (data.CellElevation[c] - 0.20f) * 0.45f;
                return (score, nearSubduction[c] ? "Subduction Cordillera Silver" : "Volcanic Epithermal Silver");
            });

            PlaceResource(ResourceType.Platinum, 6, 0.12, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                float imp = data.CellImpactIntensity[c];
                float score = imp * 1.15f + (nearRift[c] ? 0.45f : 0f) + (nearCollision[c] ? 0.35f : 0f);
                return (score, imp > 0.35f ? "Meteoric Impact Melt Sheet (Sudbury-type)" : "Deep Mantle Rift Intrusion");
            });

            PlaceResource(ResourceType.Gems, 9, 0.095, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                if (isKimberlite[c]) return (1.05f, "Kimberlite Diamond Pipe");
                if (data.CellImpactIntensity[c] > 0.50f) return (0.88f, "Meteoric Impact Diamond Field");
                if (nearCollision[c] && data.CellElevation[c] > 0.45f) return (0.72f + data.CellElevation[c] * 0.25f, "High-Pressure Collision Gem Belt");
                return (0f, null);
            });

            // --- Energy & Industrial Minerals ---
            PlaceResource(ResourceType.Coal, 14, 0.075, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                if (data.CellElevation[c] > 0.35f || data.CellTemperature[c] < 0.26f) return (0f, null);
                float score = data.CellMoisture[c] * 0.55f + data.CellAncientOrogeny[c] * 0.45f + (0.35f - data.CellElevation[c]);
                return (score, "Carboniferous Sedimentary Coal Basin");
            });

            PlaceResource(ResourceType.Oil, 12, 0.085, c =>
            {
                // Continental shelves (offshore oil!) + arid/coastal sedimentary foreland basins
                if (!data.CellIsLand[c] && data.CellCrustType[c] == CrustType.Continental && data.CellElevation[c] > -0.22f && data.CellModernIce[c] < 0.35f)
                    return (0.75f + (data.CellElevation[c] + 0.22f) * 1.2f, "Offshore Continental Shelf Reservoir");
                if (data.CellIsLand[c] && !data.CellIsLake[c] && data.CellElevation[c] < 0.22f && data.CellCoastDistance[c] <= 8)
                {
                    float desertBonus = data.CellBiomeId[c] == (byte)BiomeType.Desert ? 0.35f : 0.05f;
                    return (0.48f + desertBonus, "Coastal Foreland Oil Basin");
                }
                return (0f, null);
            });

            PlaceResource(ResourceType.Salt, 10, 0.085, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                if (data.CellRainfall[c] > 0.34f) return (0f, null);
                float aridity = 1.0f - data.CellRainfall[c];
                float riftOrCoast = (nearRift[c] || data.CellCoastDistance[c] <= 2) ? 0.35f : 0.10f;
                return (aridity * 0.72f + riftOrCoast, nearRift[c] ? "Evaporated Rift Salt Flat" : "Arid Evaporite Halite Basin");
            });

            PlaceResource(ResourceType.Saltpeter, 6, 0.115, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                // Hyper-arid rain-shadow deserts (Atacama style!)
                if (data.CellRainfall[c] > 0.20f || data.CellTemperature[c] < 0.45f) return (0f, null);
                float score = (0.22f - data.CellRainfall[c]) * 3.8f + (nearSubduction[c] ? 0.35f : 0.10f);
                return (score, "Hyper-Arid Rain-Shadow Nitrate");
            });

            PlaceResource(ResourceType.Peat, 10, 0.080, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c] || data.CellModernIce[c] >= 0.35f) return (0f, null);
                // Cool, wet, flat/glaciated boreal & temperate bogs (Ireland / Scotland / Finland / West Siberia!)
                if (data.CellTemperature[c] > 0.50f || data.CellTemperature[c] < 0.18f || data.CellMoisture[c] < 0.45f || data.CellElevation[c] > 0.26f)
                    return (0f, null);
                float score = data.CellMoisture[c] * 0.65f + data.CellPaleoIce[c] * 0.45f + (0.26f - data.CellElevation[c]);
                return (score, data.CellPaleoIce[c] > 0.15f ? "Post-Glacial Boreal Peat Bog" : "Cool Coastal Peat Moorland");
            });

            // --- Optional Fantasy Ores (D&D / Project Crow toggle!) ---
            if (data.Config.IncludeFantasyResources)
            {
                PlaceResource(ResourceType.Mithril, 5, 0.13, c =>
                {
                    if (!data.CellIsLand[c] || data.CellElevation[c] < 0.58f) return (0f, null);
                    float score = (data.CellElevation[c] - 0.45f) * 1.3f + data.CellAncientOrogeny[c] * 0.55f + (nearCollision[c] ? 0.35f : 0f);
                    return (score, "Deep Mountain Mithril Vein");
                });

                PlaceResource(ResourceType.Adamantite, 4, 0.14, c =>
                {
                    if (!data.CellIsLand[c] || data.CellVolcanism[c] < 0.50f) return (0f, null);
                    float score = data.CellVolcanism[c] * 0.90f + (nearRift[c] ? 0.30f : 0.15f);
                    return (score, "Deep Volcanic Magma Forge");
                });

                PlaceResource(ResourceType.StarMetal, 4, 0.10, c =>
                {
                    if (data.CellImpactIntensity[c] < 0.45f) return (0f, null);
                    return (data.CellImpactIntensity[c] * 1.15f, "Meteoric Starfall Core");
                });
            }

            // --- Guns, Germs, & Steel Domesticable Megafauna Regional Seeds ---
            PlaceResource(ResourceType.Horses, 8, 0.095, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                int cid = data.CellContinentId[c];
                if (cid <= 0 || cid > maxCont || !contHasHorses[cid]) return (0f, null);
                BiomeType b = (BiomeType)data.CellBiomeId[c];
                if (b != BiomeType.TemperateGrassland && b != BiomeType.ColdSteppe) return (0f, null);
                return (0.55f + data.CellSoilFertility[c] * 0.45f, "Open Steppe Wild Horse Range");
            });

            PlaceResource(ResourceType.Cattle, 9, 0.095, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                int cid = data.CellContinentId[c];
                if (cid <= 0 || cid > maxCont || !contHasCattle[cid]) return (0f, null);
                BiomeType b = (BiomeType)data.CellBiomeId[c];
                if (b != BiomeType.TemperateGrassland && b != BiomeType.TemperateForest && b != BiomeType.Savanna) return (0f, null);
                return (0.50f + data.CellSoilFertility[c] * 0.50f, "Fertile Aurochs / Cattle Heartland");
            });

            PlaceResource(ResourceType.Sheep, 8, 0.095, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                BiomeType b = (BiomeType)data.CellBiomeId[c];
                if (b != BiomeType.Mediterranean && b != BiomeType.TemperateGrassland && b != BiomeType.ColdSteppe) return (0f, null);
                if (data.CellElevation[c] < 0.14f || data.CellElevation[c] > 0.50f) return (0f, null);
                return (0.60f + data.CellElevation[c] * 0.45f, "Upland Mouflon / Sheep Foothills");
            });

            PlaceResource(ResourceType.Camels, 6, 0.11, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                if (data.CellBiomeId[c] != (byte)BiomeType.Desert && data.CellBiomeId[c] != (byte)BiomeType.ColdSteppe) return (0f, null);
                return (0.65f + (1f - data.CellRainfall[c]) * 0.35f, "Arid Desert Caravan Fauna");
            });

            PlaceResource(ResourceType.Elephants, 5, 0.12, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                int cid = data.CellContinentId[c];
                if (cid <= 0 || cid > maxCont || !contHasElephants[cid]) return (0f, null);
                BiomeType b = (BiomeType)data.CellBiomeId[c];
                if (b != BiomeType.Savanna && b != BiomeType.TropicalDryForest && b != BiomeType.TropicalRainforest) return (0f, null);
                return (0.65f + data.CellMoisture[c] * 0.30f, "Tropical Megafauna Range");
            });

            PlaceResource(ResourceType.Llamas, 5, 0.12, c =>
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c]) return (0f, null);
                int cid = data.CellContinentId[c];
                if (cid <= 0 || cid > maxCont || !contHasLlamas[cid]) return (0f, null);
                if (data.CellElevation[c] < 0.42f || data.CellModernIce[c] >= 0.35f) return (0f, null);
                return (0.55f + data.CellElevation[c] * 0.45f, "High-Altitude Camelid Plateau");
            });

            data.ResourceDeposits = deposits.ToArray();
        }

        private static void ExpandMask(DualMesh.DualMesh mesh, bool[] mask, int rings, Span<int> neighbors)
        {
            int n = mesh.NumCells;
            var next = new bool[n];
            for (int r = 0; r < rings; r++)
            {
                Array.Copy(mask, next, n);
                for (int c = 0; c < n; c++)
                {
                    if (!mask[c]) continue;
                    int cnt = mesh.GetCellNeighbors(c, neighbors);
                    int lim = Math.Min(cnt, neighbors.Length);
                    for (int k = 0; k < lim; k++)
                        next[neighbors[k]] = true;
                }
                Array.Copy(next, mask, n);
            }
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

        #endregion
    }
}
