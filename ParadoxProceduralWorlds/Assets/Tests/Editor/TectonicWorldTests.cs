using System;
using System.Diagnostics;
using NUnit.Framework;
using ProceduralWorldGen.DualMesh;
using ProceduralWorldGen.Simulation;

namespace ProceduralWorldGen.DualMesh.Tests
{
    [TestFixture]
    public class TectonicWorldTests
    {
        [Test]
        public void EarthLikePreset_HasPowerLawPlates_GranularContinents_AndEmergentIslands()
        {
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 42);
            Assert.That(config.TargetNumCells, Is.EqualTo(50000));
            Assert.That(config.NumTectonicPlates, Is.EqualTo(16));
            Assert.That(config.NumContinents, Is.EqualTo(7));
            Assert.That(config.ContinentDistribution, Is.EqualTo(ContinentDistributionMode.Eurasia));

            // Run at 10,000 cells to verify plate hierarchy, major islands, and coastlines
            config.TargetNumCells = 10000;
            WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);

            Assert.That(data.NumPlates, Is.EqualTo(16));
            Assert.That(data.MajorContinentId, Is.EqualTo(1));
            Assert.That(data.NumContinents, Is.GreaterThanOrEqualTo(3));

            // Verify Earth-like hierarchical plate size variance (Major plates significantly larger than Microplates)
            int maxPlate = 0;
            int minPlate = int.MaxValue;
            int majorCount = 0, minorCount = 0, microCount = 0;
            for (int p = 0; p < data.NumPlates; p++)
            {
                int cc = data.Plates[p].CellCount;
                if (cc > maxPlate) maxPlate = cc;
                if (cc < minPlate) minPlate = cc;
                if (data.Plates[p].SizeTier == PlateSizeTier.Major) majorCount++;
                else if (data.Plates[p].SizeTier == PlateSizeTier.Minor) minorCount++;
                else microCount++;
            }
            Assert.That(majorCount, Is.GreaterThanOrEqualTo(4));
            Assert.That(microCount, Is.GreaterThanOrEqualTo(2));
            Assert.That((double)maxPlate / Math.Max(1, minPlate), Is.GreaterThan(3.5),
                $"Expected strong Earth-like plate size hierarchy, got max={maxPlate}, min={minPlate}.");

            // Exact sea-level calibration hits target LandToWaterRatio closely (glacial fjords may shave ~1-2% along high-lat coasts)
            float actualLand = data.ComputeActualLandFraction();
            Assert.That(actualLand, Is.EqualTo(config.LandToWaterRatio).Within(0.045f));

            // Emergent islands (shelf islands, volcanic island arcs, rifted microcontinents, hotspots) must appear naturally
            Assert.That(data.NumMajorIslands + data.NumSmallIslands, Is.GreaterThan(5),
                $"Expected emergent islands & archipelagos, got MajorIslands={data.NumMajorIslands}, SmallIslands={data.NumSmallIslands}.");

            TestContext.WriteLine(
                $"[EarthLike 10k] Plates: max={maxPlate}, min={minPlate} (ratio {(double)maxPlate / minPlate:F1}x, tiers {majorCount}/{minorCount}/{microCount}) | " +
                $"Continents={data.NumContinents} (Largest={data.Landmasses[0].ShareOfTotalLand * 100f:F1}%), MajIslands={data.NumMajorIslands}, SmallIslands={data.NumSmallIslands}");
        }

        [Test]
        public void Presets_GenerateValidPlatesCrustBoundariesAncientOrogenyAndHotspots()
        {
            WorldPreset[] presets =
            {
                WorldPreset.EarthLike,
                WorldPreset.Pangaea,
                WorldPreset.TwinContinents,
                WorldPreset.Archipelago
            };

            foreach (WorldPreset preset in presets)
            {
                var config = WorldGenerationConfig.FromPreset(preset, seed: 42, targetCells: 3000, width: 1024.0, height: 512.0);
                WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);

                Assert.That(data.NumCells, Is.GreaterThan(2500));
                Assert.That(data.NumPlates, Is.EqualTo(config.NumTectonicPlates));
                Assert.That(data.NumHotspots, Is.EqualTo(config.NumHotspots));

                int plateCountSum = 0;
                int mixedCrustPlates = 0;
                for (int p = 0; p < data.NumPlates; p++)
                {
                    Assert.That(data.Plates[p].CellCount, Is.GreaterThan(0), $"Plate {p} in {preset} has 0 cells.");
                    plateCountSum += data.Plates[p].CellCount;
                    if (data.Plates[p].ContinentalCellFraction > 0.05f && data.Plates[p].ContinentalCellFraction < 0.95f)
                        mixedCrustPlates++;
                }
                Assert.That(plateCountSum, Is.EqualTo(data.NumCells));
                Assert.That(mixedCrustPlates, Is.GreaterThan(0), $"Expected plates spanning both continental and oceanic cells in {preset}.");

                float actualLand = data.ComputeActualLandFraction();
                Assert.That(actualLand, Is.EqualTo(config.LandToWaterRatio).Within(0.045f));

                int ancientCells = 0;
                int hotspotCells = 0;
                for (int c = 0; c < data.NumCells; c++)
                {
                    Assert.That(data.CellPlateId[c], Is.GreaterThanOrEqualTo(0));
                    Assert.That(data.CellPlateId[c], Is.LessThan(data.NumPlates));

                    if (data.CellIsLand[c])
                    {
                        Assert.That(data.CellElevation[c], Is.GreaterThan(0f));
                        Assert.That(data.CellContinentId[c], Is.GreaterThan(0));
                        if (data.CellAncientOrogeny[c] > 0.05f) ancientCells++;
                    }
                    else
                    {
                        Assert.That(data.CellElevation[c], Is.LessThan(0f));
                        Assert.That(data.CellContinentId[c], Is.EqualTo(WorldMapData.OceanContinentId));
                        if (data.CellCrustType[c] == CrustType.Oceanic)
                            Assert.That(data.CellAncientOrogeny[c], Is.EqualTo(0f));
                    }

                    if (data.CellHotspotIntensity[c] > 0.1f) hotspotCells++;
                    Assert.That(data.CellTemperature[c], Is.GreaterThanOrEqualTo(0f));
                    Assert.That(data.CellTemperature[c], Is.LessThanOrEqualTo(1f));
                }

                Assert.That(ancientCells, Is.GreaterThan(0), $"Expected ancient craton orogeny cells in {preset}.");
                Assert.That(hotspotCells, Is.GreaterThan(0), $"Expected volcanic hotspot cells in {preset}.");
            }
        }

        [Test]
        public void ConvergentPlateBoundaries_ProduceHigherLandElevationThanInteriorAverage()
        {
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 101, targetCells: 5000);
            WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);

            double convergentSum = 0.0;
            int convergentCount = 0;
            double allLandSum = 0.0;
            int allLandCount = 0;

            var isConvergentLand = new bool[data.NumCells];
            for (int e = 0; e < data.NumEdges; e++)
            {
                if (!WorldMapData.IsConvergent(data.EdgePlateBoundary[e])) continue;
                data.Mesh.GetEdgeCells(e, out int cA, out int cB);
                if (data.CellIsLand[cA]) isConvergentLand[cA] = true;
                if (data.CellIsLand[cB]) isConvergentLand[cB] = true;
            }

            for (int c = 0; c < data.NumCells; c++)
            {
                if (!data.CellIsLand[c]) continue;
                allLandSum += data.CellElevation[c];
                allLandCount++;
                if (isConvergentLand[c])
                {
                    convergentSum += data.CellElevation[c];
                    convergentCount++;
                }
            }

            Assert.That(convergentCount, Is.GreaterThan(0), "Expected convergent plate boundaries intersecting land.");
            double avgConvergent = convergentSum / convergentCount;
            double avgLand = allLandSum / allLandCount;
            Assert.That(avgConvergent, Is.GreaterThan(avgLand),
                $"Convergent boundary land ({avgConvergent:F3}) should be elevated above average land ({avgLand:F3}).");
        }

        [Test]
        public void EndToEndWorldGeneration_IsBitIdenticalForSameSeed()
        {
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 98765, targetCells: 3000);
            WorldMapData a = TectonicLandmassGenerator.GenerateWorld(config);
            WorldMapData b = TectonicLandmassGenerator.GenerateWorld(config);

            Assert.That(a.MajorContinentId, Is.EqualTo(b.MajorContinentId));
            Assert.That(a.CellPlateId, Is.EqualTo(b.CellPlateId));
            Assert.That(a.CellCrustType, Is.EqualTo(b.CellCrustType));
            Assert.That(a.CellContinentId, Is.EqualTo(b.CellContinentId));
            Assert.That(a.CellElevation, Is.EqualTo(b.CellElevation));
            Assert.That(a.CellAncientOrogeny, Is.EqualTo(b.CellAncientOrogeny));
            Assert.That(a.CellHotspotIntensity, Is.EqualTo(b.CellHotspotIntensity));
            Assert.That(a.EdgePlateBoundary, Is.EqualTo(b.EdgePlateBoundary));
            Assert.That(a.CellRainfall, Is.EqualTo(b.CellRainfall));
            Assert.That(a.CellPaleoIce, Is.EqualTo(b.CellPaleoIce));
            Assert.That(a.EdgeRiverFlux, Is.EqualTo(b.EdgeRiverFlux));
            Assert.That(a.CellBiomeId, Is.EqualTo(b.CellBiomeId));
        }

        [Test]
        public void ClimateHydrologyGlaciationAndSubductionBarbs_ProduceEmergentGeography()
        {
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 42, targetCells: 10000);
            WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);

            // 1. Subduction edges & overriding-plate barb targets exist
            int subductionEdges = 0;
            int validBarbs = 0;
            for (int e = 0; e < data.NumEdges; e++)
            {
                PlateBoundaryType bt = data.EdgePlateBoundary[e];
                if (bt == PlateBoundaryType.ConvergentSubduction || bt == PlateBoundaryType.ConvergentOceanicArc)
                {
                    subductionEdges++;
                    if (data.EdgeOverridingCell[e] >= 0) validBarbs++;
                }
            }
            Assert.That(subductionEdges, Is.GreaterThan(20), "Expected clearly classified subduction zones.");
            Assert.That(validBarbs, Is.EqualTo(subductionEdges), "Every subduction edge must identify its overriding plate cell.");

            // 2. Orographic rainfall has clear arid-to-humid contrast on land
            float minRain = 1f, maxRain = 0f;
            int paleoIceCells = 0, modernIceCells = 0, erodedCells = 0;
            var biomeMask = new bool[16];
            for (int c = 0; c < data.NumCells; c++)
            {
                if (!data.CellIsLand[c]) continue;
                float r = data.CellRainfall[c];
                if (r < minRain) minRain = r;
                if (r > maxRain) maxRain = r;
                if (data.CellPaleoIce[c] > 0.25f) paleoIceCells++;
                if (data.CellModernIce[c] > 0.35f) modernIceCells++;
                if (Math.Abs(data.CellErosionDelta[c]) > 0.005f) erodedCells++;
                biomeMask[data.CellBiomeId[c]] = true;
            }
            int distinctLandBiomes = 0;
            for (int i = 1; i < biomeMask.Length; i++) if (biomeMask[i]) distinctLandBiomes++;

            Assert.That(maxRain - minRain, Is.GreaterThan(0.55f), "Expected strong rain-shadow vs humid rainfall contrast.");
            Assert.That(paleoIceCells, Is.GreaterThan(100), "Expected Pleistocene glaciation extent.");
            Assert.That(modernIceCells, Is.GreaterThan(20), "Expected polar/alpine permanent ice caps.");
            Assert.That(erodedCells, Is.GreaterThan(100), "Expected fluvial erosion & glacial sculpting deltas.");
            Assert.That(data.NumRiverEdges, Is.GreaterThan(40), "Expected Voronoi-edge river network.");
            Assert.That(data.NumWatersheds, Is.GreaterThan(10), "Expected multiple drainage watersheds.");
            Assert.That(distinctLandBiomes, Is.GreaterThanOrEqualTo(6), "Expected diverse emergent biomes.");

            // Verify no visible river edge ever cuts across a lake interior, lake shore, or ocean cell,
            // and verify Strahler stream orders (Order 1 creeks, Order 2 tributaries, Order 3+ major rivers) exist
            int ord1 = 0, ord2 = 0, ord3Plus = 0;
            for (int e = 0; e < data.NumEdges; e++)
            {
                if (data.EdgeRiverFlux[e] <= 0f) continue;
                data.Mesh.GetEdgeCells(e, out int cA, out int cB);
                Assert.That(data.CellIsLand[cA] && data.CellIsLand[cB], Is.True, "River edge must lie between two land cells.");
                Assert.That(data.CellIsLake[cA] || data.CellIsLake[cB], Is.False, "River edge must not overlap a lake interior or lake rim.");
                byte ord = data.EdgeRiverOrder[e];
                Assert.That((int)ord, Is.GreaterThanOrEqualTo(1));
                if (ord == 1) ord1++;
                else if (ord == 2) ord2++;
                else ord3Plus++;
            }
            Assert.That(ord1, Is.GreaterThan(40), "Expected fine Order-1 headwater creeks for high-zoom LOD.");
            Assert.That(ord2, Is.GreaterThan(20), "Expected Order-2 minor tributaries for mid-zoom LOD.");
            Assert.That(ord3Plus, Is.GreaterThan(40), "Expected Order-3+ major rivers visible zoomed out.");
            Assert.That(data.NumWetlandCells, Is.GreaterThan(5), "Expected emergent floodplain & delta wetlands.");

            TestContext.WriteLine(
                $"[Hydro/Climate/Glac 10k] SubductionEdges={subductionEdges}, Rain=[{minRain:F2}..{maxRain:F2}], " +
                $"Rivers={ord3Plus} major + {ord2} trib + {ord1} creek (maxFlux={data.MaxRiverFlux:F1}), " +
                $"Deltas={data.NumDeltaMouths}, Wetlands={data.NumWetlandCells}, Lakes={data.NumLakes}, " +
                $"Watersheds={data.NumWatersheds}, PaleoIce={paleoIceCells}, ModernIce={modernIceCells}, Biomes={distinctLandBiomes}");
        }

        [Test]
        public void CratersVolcanismMicroIslandsSoilFertilityAndResources_EmergentAndToggleable()
        {
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 42, targetCells: 10000);
            config.IncludeFantasyResources = true;
            WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);

            Assert.That(data.NumImpactCraters, Is.GreaterThanOrEqualTo(4), "Expected ancient giant + recent meteoric craters.");
            Assert.That(data.NumVolcanoes, Is.GreaterThanOrEqualTo(8), "Expected active volcanoes & kimberlite pipes.");
            Assert.That(data.NumMicroIslands, Is.GreaterThan(50), "Expected sub-cell archipelago micro-islands.");
            Assert.That(data.NumResourceDeposits, Is.GreaterThan(80), "Expected rich geological & fauna deposits.");

            float maxSoil = 0f, minLandSoil = 1f;
            int fertileCells = 0, volcanicCells = 0, impactCells = 0;
            for (int c = 0; c < data.NumCells; c++)
            {
                if (data.CellVolcanism[c] > 0.35f) volcanicCells++;
                if (data.CellImpactIntensity[c] > 0.30f) impactCells++;
                if (!data.CellIsLand[c] || data.CellIsLake[c]) continue;
                float s = data.CellSoilFertility[c];
                if (s > maxSoil) maxSoil = s;
                if (s < minLandSoil) minLandSoil = s;
                if (s >= 0.72f) fertileCells++;
            }

            Assert.That(maxSoil, Is.GreaterThan(0.80f), "Expected prime Chernozem / Alluvial / Volcanic breadbasket soils.");
            Assert.That(fertileCells, Is.GreaterThan(50), "Expected fertile agricultural corridors.");
            Assert.That(volcanicCells, Is.GreaterThan(100), "Expected volcanic belts.");
            Assert.That(impactCells, Is.GreaterThan(20), "Expected meteoric impact melt & rim zones.");

            int fantasyCount = 0, faunaCount = 0, peatCount = 0;
            for (int i = 0; i < data.NumResourceDeposits; i++)
            {
                var dep = data.ResourceDeposits[i];
                if (dep.Category == ResourceCategory.FantasyOre) fantasyCount++;
                if (dep.Category == ResourceCategory.DomesticableFauna) faunaCount++;
                if (dep.Type == ResourceType.Peat) peatCount++;
            }
            Assert.That(fantasyCount, Is.GreaterThan(0), "Expected fantasy ores when IncludeFantasyResources=true.");
            Assert.That(faunaCount, Is.GreaterThan(10), "Expected domesticable fauna regional deposits.");
            Assert.That(peatCount, Is.GreaterThan(0), "Expected boreal/temperate peat bogs.");

            // Verify realistic mode cleanly omits fantasy ores
            config.IncludeFantasyResources = false;
            WorldMapData realistic = TectonicLandmassGenerator.GenerateWorld(config);
            for (int i = 0; i < realistic.NumResourceDeposits; i++)
                Assert.That(realistic.ResourceDeposits[i].Category, Is.Not.EqualTo(ResourceCategory.FantasyOre));

            TestContext.WriteLine(
                $"[Geo/Res 10k] Craters={data.NumImpactCraters}, Volcanoes={data.NumVolcanoes}, MicroIslands={data.NumMicroIslands}, " +
                $"Deposits={data.NumResourceDeposits} (Fantasy={fantasyCount}, Fauna={faunaCount}, Peat={peatCount}), PrimeSoilCells={fertileCells} (max={maxSoil:F2})");
        }

        [Test]
        public void PoliticalConsolidationAndGgsRealms_BuildValidHierarchyAndNaturalBorders()
        {
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 42, targetCells: 10000);
            config.TargetLandProvinces = 200;
            config.NumCivilizations = 12;
            WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);

            Assert.That(data.NumLandProvinces, Is.GreaterThanOrEqualTo(60), "Expected consolidated land provinces.");
            Assert.That(data.NumSeaZones, Is.GreaterThanOrEqualTo(20), "Expected consolidated sea zones.");
            Assert.That(data.NumStates, Is.GreaterThanOrEqualTo(10), "Expected States/Duchies.");
            Assert.That(data.NumRegions, Is.GreaterThanOrEqualTo(3), "Expected macro Regions.");
            Assert.That(data.NumRealms, Is.GreaterThanOrEqualTo(6), "Expected emergent GGS sovereign realms.");

            // Every single cell must belong to a valid 1-based province, and land/sea must never mix inside a province!
            for (int c = 0; c < data.NumCells; c++)
            {
                int pid = data.CellProvinceId[c];
                Assert.That(pid, Is.GreaterThan(0));
                Assert.That(pid, Is.LessThanOrEqualTo(data.NumProvinces));
                ProvinceInfo p = data.Provinces[pid - 1];
                Assert.That(p.IsSeaZone, Is.EqualTo(!data.CellIsLand[c]), "Province must never mix land and ocean cells.");
                if (!p.IsSeaZone && !p.IsLake)
                {
                    Assert.That(data.CellStateId[c], Is.GreaterThan(0));
                    Assert.That(data.CellRegionId[c], Is.GreaterThan(0));
                }
            }

            // Realms must own multiple provinces & carry meaningful GGS cradle summaries
            int colonizedProvs = 0;
            for (int r = 0; r < data.NumRealms; r++)
            {
                Assert.That(data.Realms[r].ProvinceCount, Is.GreaterThanOrEqualTo(1));
                Assert.That(string.IsNullOrEmpty(data.Realms[r].Name), Is.False);
                Assert.That(string.IsNullOrEmpty(data.Realms[r].CradleSummary), Is.False);
                colonizedProvs += data.Realms[r].ProvinceCount;
            }
            Assert.That(colonizedProvs, Is.GreaterThan(30));

            TestContext.WriteLine(
                $"[Political 10k] Provinces={data.NumLandProvinces} land + {data.NumSeaZones} sea | " +
                $"States={data.NumStates} | Regions={data.NumRegions} | Realms={data.NumRealms} (colonized={colonizedProvs} provs) | " +
                $"TopRealm=\"{data.Realms[0].Name}\" ({data.Realms[0].ProvinceCount} provs, {data.Realms[0].CradleSummary})");
        }

        [Test]
        public void MicroIslands_NeverOverlapEachOther_AndStayOffMainland()
        {
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 42, targetCells: 10000);
            config.ArchipelagoDensity = 0.85f;
            WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);

            Assert.That(data.NumMicroIslands, Is.GreaterThan(40), "Expected abundant non-overlapping sub-cell micro-islands.");

            double worldW = data.Mesh.WorldWidth;
            double halfW = worldW * 0.5;
            int overlapCount = 0;

            for (int i = 0; i < data.NumMicroIslands; i++)
            {
                MicroIsland a = data.MicroIslands[i];
                Assert.That(data.CellIsLand[a.CellId], Is.False, "Micro-island must reside in an ocean cell.");
                float ra = Math.Max(a.RadiusX, a.RadiusY) * 1.15f;

                for (int j = i + 1; j < data.NumMicroIslands; j++)
                {
                    MicroIsland b = data.MicroIslands[j];
                    double dx = Math.Abs(a.Center.X - b.Center.X);
                    if (data.Mesh.IsCylindrical && dx > halfW) dx = worldW - dx;
                    double dy = a.Center.Y - b.Center.Y;
                    float rb = Math.Max(b.RadiusX, b.RadiusY) * 1.15f;
                    double minSep = ra + rb;
                    if (dx * dx + dy * dy < minSep * minSep)
                        overlapCount++;
                }
            }

            Assert.That(overlapCount, Is.EqualTo(0), "Micro-islands must never overlap or clip into each other.");
            TestContext.WriteLine($"[MicroIslands 10k] Count={data.NumMicroIslands}, PairwiseOverlaps={overlapCount}");
        }

        [Test]
        public void OceanCurrentsAndStrategicStraits_AreGeneratedAndWiredIntoProvinces()
        {
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 42, targetCells: 10000);
            WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);

            int warmOcean = 0, coldOcean = 0, movingOcean = 0;
            for (int c = 0; c < data.NumCells; c++)
            {
                if (data.CellIsLand[c]) continue;
                float speedSq = data.CellCurrentX[c] * data.CellCurrentX[c] + data.CellCurrentY[c] * data.CellCurrentY[c];
                if (speedSq > 0.01f) movingOcean++;
                if (data.CellSeaTempAnomaly[c] > 0.015f) warmOcean++;
                if (data.CellSeaTempAnomaly[c] < -0.015f) coldOcean++;
            }

            Assert.That(movingOcean, Is.GreaterThan(1000), "Expected widespread ocean gyre circulation.");
            Assert.That(warmOcean, Is.GreaterThan(20), "Expected warm western-boundary ocean currents (Gulf Stream / Kuroshio).");
            Assert.That(coldOcean, Is.GreaterThan(20), "Expected cold eastern-boundary currents (Humboldt / Benguela).");

            Assert.That(data.NumStraits, Is.GreaterThanOrEqualTo(1), "Expected at least one strategic maritime strait crossing.");
            for (int s = 0; s < data.NumStraits; s++)
            {
                MaritimeStrait st = data.Straits[s];
                Assert.That(string.IsNullOrEmpty(st.Name), Is.False);
                Assert.That(data.CellIsLand[st.CellA], Is.True);
                Assert.That(data.CellIsLand[st.CellB], Is.True);
                Assert.That(st.LandmassA, Is.Not.EqualTo(st.LandmassB));
                Assert.That(st.ProvinceA, Is.GreaterThan(0));
                Assert.That(st.ProvinceB, Is.GreaterThan(0));

                // Verify bidirectional cross-strait wiring in the Province adjacency graph!
                ProvinceInfo pA = data.Provinces[st.ProvinceA - 1];
                ProvinceInfo pB = data.Provinces[st.ProvinceB - 1];
                Assert.That(Array.IndexOf(pA.NeighborProvinceIds, st.ProvinceB), Is.GreaterThanOrEqualTo(0), "Strait must link ProvinceA -> ProvinceB.");
                Assert.That(Array.IndexOf(pB.NeighborProvinceIds, st.ProvinceA), Is.GreaterThanOrEqualTo(0), "Strait must link ProvinceB -> ProvinceA.");
            }

            TestContext.WriteLine(
                $"[Currents & Straits 10k] WarmOcean={warmOcean}, ColdOcean={coldOcean}, Straits={data.NumStraits} " +
                $"(e.g. \"{data.Straits[0].Name}\": Prov #{data.Straits[0].ProvinceA} <-> #{data.Straits[0].ProvinceB})");
        }

        [Test]
        public void MapProjection_ForwardAndInverseRoundTrip_AccurateAcrossAllModes()
        {
            const double w = 2048.0;
            const double h = 1024.0;
            var samples = new[]
            {
                new Point2D(256.0, 256.0),
                new Point2D(1024.0, 512.0),
                new Point2D(1580.0, 740.0),
                new Point2D(420.0, 820.0),
                new Point2D(1850.0, 190.0)
            };

            foreach (Point2D pt in samples)
            {
                // Equal Earth round-trip
                Point2D ee = MapProjection.ForwardEqualEarth(pt.X, pt.Y, w, h);
                bool okEE = MapProjection.InverseEqualEarth(ee.X, ee.Y, w, h, out Point2D backEE);
                Assert.That(okEE, Is.True);
                Assert.That(Math.Abs(backEE.X - pt.X), Is.LessThan(1e-3), "Equal Earth X round-trip mismatch");
                Assert.That(Math.Abs(backEE.Y - pt.Y), Is.LessThan(1e-3), "Equal Earth Y round-trip mismatch");

                // Goode Homolosine round-trip
                Point2D gh = MapProjection.ForwardGoodeHomolosine(pt.X, pt.Y, w, h);
                bool okGH = MapProjection.InverseGoodeHomolosine(gh.X, gh.Y, w, h, out Point2D backGH);
                Assert.That(okGH, Is.True);
                Assert.That(Math.Abs(backGH.X - pt.X), Is.LessThan(1e-2), "Goode Homolosine X round-trip mismatch");
                Assert.That(Math.Abs(backGH.Y - pt.Y), Is.LessThan(1e-2), "Goode Homolosine Y round-trip mismatch");

                // 3D Globe Sphere round-trip
                MapProjection.MapToSphere(pt.X, pt.Y, w, h, 12.0, out double sx, out double sy, out double sz);
                Assert.That(Math.Abs(Math.Sqrt(sx * sx + sy * sy + sz * sz) - 12.0), Is.LessThan(1e-6));
                Point2D backSphere = MapProjection.SphereToMap(sx, sy, sz, w, h);
                Assert.That(Math.Abs(backSphere.X - pt.X), Is.LessThan(1e-4), "Globe3D X round-trip mismatch");
                Assert.That(Math.Abs(backSphere.Y - pt.Y), Is.LessThan(1e-4), "Globe3D Y round-trip mismatch");
            }

            // Corner outside the Equal Earth oval must cleanly return false
            Assert.That(MapProjection.InverseEqualEarth(10.0, 10.0, w, h, out _), Is.False);
            Assert.That(MapProjection.InverseGoodeHomolosine(10.0, 10.0, w, h, out _), Is.False);
        }

        [Test]
        public void Globe3D_SphericalFibonacciDualMesh_ProducesExactWatertightEqualAreaSphere()
        {
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 42, targetCells: 10000);
            DualMesh mesh = TectonicLandmassGenerator.BuildMesh(config, new DelaunatorTriangulator());

            Assert.That(mesh.IsSpherical, Is.True, "Expected true spherical Fibonacci dual mesh.");
            Assert.That(mesh.NumCells - mesh.NumEdges + mesh.NumTriangles, Is.EqualTo(2), "Closed sphere must satisfy Euler V - E + F = 2.");

            // Zero open boundary half-edges and zero boundary cells anywhere on the closed sphere
            for (int e = 0; e < mesh.NumHalfEdges; e++)
                Assert.That(mesh.HalfEdges[e], Is.GreaterThanOrEqualTo(0), "Spherical dual mesh must have zero open boundary edges.");

            // Exact North Pole cell (0) must be a normal compact 5-7 sided polygon, NOT 300+ pinched wedges!
            Span<Point3D> poly3 = stackalloc Point3D[64];
            int northPoleSides = mesh.GetCellPolygon3D(0, poly3);
            Assert.That(northPoleSides, Is.GreaterThanOrEqualTo(4));
            Assert.That(northPoleSides, Is.LessThanOrEqualTo(9));

            const double r = 12.0;
            double totalArea = 0.0;
            double minCellArea = double.PositiveInfinity, maxCellArea = 0.0;

            for (int c = 0; c < mesh.NumCells; c++)
            {
                int count = mesh.GetCellPolygon3D(c, poly3);
                Assert.That(count, Is.GreaterThanOrEqualTo(3));
                Point3D center = mesh.CellSites3D[c] * r;
                double cellArea = 0.0;

                for (int i = 0; i < count; i++)
                {
                    Point3D a = poly3[i] * r;
                    Point3D b = poly3[(i + 1) % count] * r;
                    cellArea += TriArea3D(center.X, center.Y, center.Z, a.X, a.Y, a.Z, b.X, b.Y, b.Z);
                }

                totalArea += cellArea;
                if (cellArea < minCellArea) minCellArea = cellArea;
                if (cellArea > maxCellArea) maxCellArea = cellArea;
            }

            double exactSphereArea = 4.0 * Math.PI * r * r;
            double ratio = totalArea / exactSphereArea;
            Assert.That(ratio, Is.GreaterThan(0.995), $"Expected watertight sphere surface area (~1.000), got {ratio:F5}");
            Assert.That(ratio, Is.LessThan(1.005), $"Expected watertight sphere surface area (~1.000), got {ratio:F5}");
            // Equal-area check: max/min cell area stays well-behaved (equirectangular grid had >100x polar distortion!)
            Assert.That(maxCellArea / minCellArea, Is.LessThan(8.0), "Expected near-equal-area cells across entire globe.");

            TestContext.WriteLine(
                $"[Spherical DualMesh 10k] Euler=2, NorthPoleSides={northPoleSides}, " +
                $"Area={totalArea:F2}/{exactSphereArea:F2} ({ratio:F5}), CellAreaRatio(max/min)={maxCellArea / minCellArea:F2}x");
        }

        [Test]
        public void PolarTectonicPlates_ReserveUnifiedNorthAndSouthPolarCaps_WithZeroPolarBoundaryPinching()
        {
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 42, targetCells: 10000);
            WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);
            DualMesh mesh = data.Mesh;

            int southCapCells = 0, northCapCells = 0;
            for (int c = 0; c < data.NumCells; c++)
            {
                float lat = data.CellLatitude[c];
                if (lat < -0.94f) // below ~84.6 deg S
                {
                    southCapCells++;
                    Assert.That(data.CellPlateId[c], Is.EqualTo(0), "South polar cap must belong to reserved Plate #0.");
                }
                else if (lat > 0.94f) // above ~84.6 deg N
                {
                    northCapCells++;
                    Assert.That(data.CellPlateId[c], Is.EqualTo(1), "North polar cap must belong to reserved Plate #1.");
                }
            }

            int polarBoundaryEdges = 0;
            for (int e = 0; e < mesh.NumEdges; e++)
            {
                if (data.EdgePlateBoundary[e] == PlateBoundaryType.None) continue;
                mesh.GetEdgeCells(e, out int cA, out int cB);
                if (Math.Abs(data.CellLatitude[cA]) > 0.94f && Math.Abs(data.CellLatitude[cB]) > 0.94f)
                    polarBoundaryEdges++;
            }

            Assert.That(southCapCells, Is.GreaterThan(10));
            Assert.That(northCapCells, Is.GreaterThan(10));
            Assert.That(polarBoundaryEdges, Is.EqualTo(0), "No plate boundaries should pinch into either geographic pole.");
            TestContext.WriteLine(
                $"[Polar Plates 10k] SouthPlate#0={data.Plates[0].CellCount} cells ({southCapCells} cap), " +
                $"NorthPlate#1={data.Plates[1].CellCount} cells ({northCapCells} cap), PolarBoundaryPinchEdges={polarBoundaryEdges}");
        }

        [Test]
        public void PolarCordon_ConsolidatesExtremePolesIntoImpassableCaps_WhilePreservingUnderlyingData()
        {
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 42, targetCells: 10000);
            config.ConsolidatePolarCaps = true;
            config.PolarCordonLatitude = 0.85f;
            WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);

            Assert.That(data.PolarCordonedCellCount, Is.GreaterThan(50), "Expected polar cells poleward of +-76.5 deg to be cordoned.");

            int polarCapProvs = 0;
            for (int i = 0; i < data.NumProvinces; i++)
            {
                if (data.Provinces[i].IsPolarCap)
                {
                    polarCapProvs++;
                    Assert.That(data.Provinces[i].IsImpassable, Is.True);
                }
            }
            Assert.That(polarCapProvs, Is.GreaterThanOrEqualTo(2));
            Assert.That(polarCapProvs, Is.LessThanOrEqualTo(4), "All cordoned polar cells must consolidate into at most 4 cap provinces (N/S land & ice sea).");

            // Underlying cells retain full tectonic & geographic data for debug or regional polar maps
            for (int c = 0; c < data.NumCells; c++)
            {
                if (!data.CellIsPolarCordoned[c]) continue;
                Assert.That(data.CellPlateId[c], Is.GreaterThanOrEqualTo(0));
                int pid = data.CellProvinceId[c];
                Assert.That(data.Provinces[pid - 1].IsPolarCap, Is.True);
            }

            // No strategic straits inside cordoned polar caps
            for (int s = 0; s < data.NumStraits; s++)
            {
                Assert.That(data.CellIsPolarCordoned[data.Straits[s].CellA], Is.False);
                Assert.That(data.CellIsPolarCordoned[data.Straits[s].CellB], Is.False);
            }

            TestContext.WriteLine(
                $"[Polar Cordon 10k] CordonedCells={data.PolarCordonedCellCount}, ConsolidatedCapProvs={polarCapProvs}");
        }

        [Test]
        public void ContinentalRifts_StayTerrestrialInInteriors_AndNeverCarveAbyssalTrenches()
        {
            int[] seeds = { 42, 13724, 45545, 48123 };
            int totalRiftEdges = 0;
            int landRiftEdges = 0;
            int abyssalRiftEdges = 0;
            float worstRiftElev = 1.0f;

            for (int i = 0; i < seeds.Length; i++)
            {
                var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: seeds[i], targetCells: 15000);
                WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);
                DualMesh mesh = data.Mesh;

                for (int e = 0; e < mesh.NumEdges; e++)
                {
                    if (data.EdgePlateBoundary[e] != PlateBoundaryType.DivergentRift) continue;
                    totalRiftEdges++;
                    mesh.GetEdgeCells(e, out int cA, out int cB);
                    float eMin = Math.Min(data.CellElevation[cA], data.CellElevation[cB]);
                    if (eMin < worstRiftElev) worstRiftElev = eMin;
                    if (data.CellIsLand[cA] || data.CellIsLand[cB])
                        landRiftEdges++;
                    else if (eMin < -0.58f)
                        abyssalRiftEdges++;
                }
            }

            Assert.That(totalRiftEdges, Is.GreaterThan(20), "Expected continental rift boundaries across EarthLike seeds.");
            float landRatio = (float)landRiftEdges / totalRiftEdges;
            float abyssalRatio = (float)abyssalRiftEdges / totalRiftEdges;
            Assert.That(landRatio, Is.GreaterThan(0.35f),
                "Most interior continental rifts should remain terrestrial valleys rather than flooding entire continents.");
            Assert.That(abyssalRatio, Is.LessThan(0.05f),
                "Continental rifts must not carve deep abyssal Mariana-trench canals across continents.");

            TestContext.WriteLine(
                $"[Continental Rifts 4x15k] TotalEdges={totalRiftEdges}, Land={landRiftEdges} ({landRatio:P0}), " +
                $"Abyssal<-0.58={abyssalRiftEdges} ({abyssalRatio:P1}), WorstElev={worstRiftElev:F2}");
        }

        [Test]
        public void WorldMapSerializer_SaveAndLoad_PreservesFullWorldBitAccurately()
        {
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 13724, targetCells: 6000);
            WorldMapData original = TectonicLandmassGenerator.GenerateWorld(config);

            using (var ms = new System.IO.MemoryStream())
            {
                WorldMapSerializer.SaveToStream(ms, original, "GoonV2_Test");
                long byteSize = ms.Length;
                ms.Position = 0;

                WorldMapData loaded = WorldMapSerializer.LoadFromStream(ms, out string loadedSeed);
                Assert.That(loadedSeed, Is.EqualTo("GoonV2_Test"));
                Assert.That(loaded.NumCells, Is.EqualTo(original.NumCells));
                Assert.That(loaded.NumEdges, Is.EqualTo(original.NumEdges));
                Assert.That(loaded.NumTriangles, Is.EqualTo(original.NumTriangles));
                Assert.That(loaded.Mesh.IsSpherical, Is.EqualTo(original.Mesh.IsSpherical));
                Assert.That(loaded.NumPlates, Is.EqualTo(original.NumPlates));
                Assert.That(loaded.NumProvinces, Is.EqualTo(original.NumProvinces));
                Assert.That(loaded.NumStraits, Is.EqualTo(original.NumStraits));
                Assert.That(loaded.NumMicroIslands, Is.EqualTo(original.NumMicroIslands));
                Assert.That(loaded.NumResourceDeposits, Is.EqualTo(original.NumResourceDeposits));

                for (int c = 0; c < original.NumCells; c++)
                {
                    Assert.That(loaded.CellElevation[c], Is.EqualTo(original.CellElevation[c]));
                    Assert.That(loaded.CellBiomeId[c], Is.EqualTo(original.CellBiomeId[c]));
                    Assert.That(loaded.CellProvinceId[c], Is.EqualTo(original.CellProvinceId[c]));
                    Assert.That(loaded.CellIsPolarCordoned[c], Is.EqualTo(original.CellIsPolarCordoned[c]));
                }
                for (int e = 0; e < original.NumEdges; e++)
                {
                    Assert.That(loaded.EdgeRiverFlux[e], Is.EqualTo(original.EdgeRiverFlux[e]));
                    Assert.That(loaded.EdgeRiverOrder[e], Is.EqualTo(original.EdgeRiverOrder[e]));
                    Assert.That(loaded.EdgePlateBoundary[e], Is.EqualTo(original.EdgePlateBoundary[e]));
                }

                TestContext.WriteLine(
                    $"[Serializer 6k] Round-trip exact ({byteSize / 1024.0:F1} KB GZip, Provs={loaded.NumProvinces}, Straits={loaded.NumStraits})");
            }
        }

        [Test]
        public void MapEditEngine_SculptingUndoRedoAndReSimulation_WorksCleanly()
        {
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 42, targetCells: 6000);
            WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);
            var editor = new MapEditEngine();

            // Find an ocean cell to sculpt into a mountain island, and a land cell to paint biome
            int oceanCell = -1;
            int landCell = -1;
            for (int c = 0; c < data.NumCells; c++)
            {
                if (oceanCell < 0 && !data.CellIsLand[c] && Math.Abs(data.CellLatitude[c]) < 0.5f)
                    oceanCell = c;
                if (landCell < 0 && data.CellIsLand[c] && !data.CellIsLake[c] && Math.Abs(data.CellLatitude[c]) < 0.5f)
                    landCell = c;
                if (oceanCell >= 0 && landCell >= 0) break;
            }
            Assert.That(oceanCell, Is.GreaterThanOrEqualTo(0));
            Assert.That(landCell, Is.GreaterThanOrEqualTo(0));

            float origOceanElev = data.CellElevation[oceanCell];

            // Stroke 1: Raise a new mountain island out of the ocean
            var mtnBrush = new MapBrushSettings
            {
                Tool = MapBrushTool.PaintMountain,
                RadiusWorld = 60f,
                Strength = 0.85f
            };
            int sculpted = editor.ApplyBrush(data, oceanCell, mtnBrush);
            Assert.That(sculpted, Is.GreaterThan(5));
            Assert.That(data.CellIsLand[oceanCell], Is.True);
            Assert.That(data.CellElevation[oceanCell], Is.GreaterThan(0.5f));
            Assert.That(editor.CanUndo, Is.True);

            // Undo restores exact pre-stroke ocean state
            Assert.That(editor.Undo(data), Is.True);
            Assert.That(data.CellIsLand[oceanCell], Is.False);
            Assert.That(data.CellElevation[oceanCell], Is.EqualTo(origOceanElev).Within(1e-5f));
            Assert.That(editor.CanRedo, Is.True);

            // Redo re-applies the mountain island
            Assert.That(editor.Redo(data), Is.True);
            Assert.That(data.CellIsLand[oceanCell], Is.True);

            // Stroke 2: Paint a custom biome override & verify RecomputeGeography preserves it
            var biomeBrush = new MapBrushSettings
            {
                Tool = MapBrushTool.PaintBiome,
                RadiusWorld = 35f,
                Strength = 1.0f,
                TargetBiome = BiomeType.Mediterranean
            };
            editor.ApplyBrush(data, landCell, biomeBrush);
            Assert.That(data.CellBiomeId[landCell], Is.EqualTo((byte)BiomeType.Mediterranean));

            editor.RecomputeGeography(data, preserveManualBiomes: true);
            Assert.That(data.CellIsLand[oceanCell], Is.True);
            Assert.That(data.CellBiomeId[landCell], Is.EqualTo((byte)BiomeType.Mediterranean));
            Assert.That(editor.IsDirtySinceResim, Is.False);

            TestContext.WriteLine(
                $"[MapEditEngine 6k] Sculpted={sculpted} cells, Undo/Redo exact, Re-Sim Land={data.ComputeActualLandFraction() * 100f:F1}%");
        }

        [Test]
        public void RegionalLambertAzimuthal_ReProjectionAndHeightfieldSampler_WorkAtEquatorAndExactPoles()
        {
            // Verify exact singularity-free forward/inverse Lambert Azimuthal Equal-Area at Equator, Mid-Lat, North Pole & South Pole
            Point3D[] centers =
            {
                new Point3D(0.0, 0.0, -1.0),
                new Point3D(0.5, 0.6, -0.6244998),
                new Point3D(0.0, 1.0, 0.0),
                new Point3D(0.0, -1.0, 0.0)
            };

            for (int i = 0; i < centers.Length; i++)
            {
                var frame = MapProjection.BuildLocalTangentFrame(centers[i]);
                double[] testL = { -0.45, -0.12, 0.0, 0.21, 0.42 };
                for (int ix = 0; ix < testL.Length; ix++)
                {
                    for (int iy = 0; iy < testL.Length; iy++)
                    {
                        bool okInv = MapProjection.LocalLambertAzimuthalToSphere(testL[ix], testL[iy], frame, out Point3D pUnit);
                        Assert.That(okInv, Is.True);
                        bool okFwd = MapProjection.SphereToLocalLambertAzimuthal(pUnit, frame, out double rx, out double ry);
                        Assert.That(okFwd, Is.True);
                        Assert.That(rx, Is.EqualTo(testL[ix]).Within(1e-9));
                        Assert.That(ry, Is.EqualTo(testL[iy]).Within(1e-9));
                    }
                }
            }

            // Sample both an equatorial region and a polar cap region from a spherical DualMesh
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 42, targetCells: 6000);
            WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);

            int polarCell = 0;
            float maxLat = -1f;
            for (int c = 0; c < data.NumCells; c++)
            {
                if (data.CellLatitude[c] > maxLat) { maxLat = data.CellLatitude[c]; polarCell = c; }
            }

            RegionalHeightfieldData polarPatch = RegionalHeightfieldSampler.SampleRegion(data, polarCell, angularRadiusDeg: 18f, resolution: 96);
            Assert.That(polarPatch.Height.Length, Is.EqualTo(96 * 96));
            float minH = 10f, maxH = -10f;
            for (int i = 0; i < polarPatch.Height.Length; i++)
            {
                float h = polarPatch.Height[i];
                Assert.That(float.IsNaN(h), Is.False);
                Assert.That(float.IsInfinity(h), Is.False);
                if (h < minH) minH = h;
                if (h > maxH) maxH = h;
            }

            TestContext.WriteLine(
                $"[Regional Lambert] NorthPole cell #{polarCell} ({polarPatch.CenterLatDeg:F1} deg N) sampled 96x96 cleanly: H=[{minH:F2}..{maxH:F2}]");
        }

        private static double TriArea3D(
            double x0, double y0, double z0,
            double x1, double y1, double z1,
            double x2, double y2, double z2)
        {
            double ux = x1 - x0, uy = y1 - y0, uz = z1 - z0;
            double vx = x2 - x0, vy = y2 - y0, vz = z2 - z0;
            double cx = uy * vz - uz * vy;
            double cy = uz * vx - ux * vz;
            double cz = ux * vy - uy * vx;
            return 0.5 * Math.Sqrt(cx * cx + cy * cy + cz * cz);
        }

        [Test]
        public void Benchmark_FullEndToEndWorldGenerationScale()
        {
            int[] sizes = { 10000, 50000, 100000 };
            foreach (int count in sizes)
            {
                var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 42, targetCells: count, width: 2048.0, height: 1024.0);
                var sw = Stopwatch.StartNew();
                WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);
                sw.Stop();

                int expectedEuler = data.Mesh.IsSpherical ? 2 : 0;
                Assert.That(data.Mesh.NumCells - data.Mesh.NumEdges + data.Mesh.NumTriangles, Is.EqualTo(expectedEuler));
                TestContext.WriteLine(
                    $"[Full World EarthLike] {data.NumCells,6} cells | {data.NumPlates,2} plates | " +
                    $"Land={data.ComputeActualLandFraction() * 100f:F1}% | Cont={data.NumContinents}, MajIsl={data.NumMajorIslands}, " +
                    $"Rivers={data.NumRiverEdges}, Lakes={data.NumLakes} | Total: {sw.ElapsedMilliseconds,4} ms");
            }
        }
    }
}
