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
        public void EarthLikePreset_HasRequestedDefaults_AndEurasiaApproxHalfOfLandmass()
        {
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 42);
            Assert.That(config.TargetNumCells, Is.EqualTo(50000));
            Assert.That(config.NumTectonicPlates, Is.EqualTo(16));
            Assert.That(config.NumContinents, Is.EqualTo(7));
            Assert.That(config.ContinentDistribution, Is.EqualTo(ContinentDistributionMode.Eurasia));

            // Run at 4,000 cells for fast unit test validation
            config.TargetNumCells = 4000;
            WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);

            Assert.That(data.NumPlates, Is.EqualTo(16));
            Assert.That(data.NumContinents, Is.EqualTo(7));
            Assert.That(data.MajorContinentId, Is.GreaterThanOrEqualTo(1));
            Assert.That(data.MajorContinentId, Is.LessThanOrEqualTo(7));

            var contCounts = new int[data.NumContinents + 1];
            int totalLand = 0;
            for (int c = 0; c < data.NumCells; c++)
            {
                int cid = data.CellContinentId[c];
                if (cid > 0)
                {
                    contCounts[cid]++;
                    totalLand++;
                }
            }

            float eurasiaShare = (float)contCounts[data.MajorContinentId] / Math.Max(1, totalLand);
            Assert.That(eurasiaShare, Is.GreaterThan(0.38f), $"Eurasia share ({eurasiaShare:F2}) should be ~50% of landmass.");
            Assert.That(eurasiaShare, Is.LessThan(0.62f), $"Eurasia share ({eurasiaShare:F2}) should be ~50% of landmass.");

            // Eurasia must be the largest continent
            for (int cid = 1; cid <= data.NumContinents; cid++)
            {
                if (cid == data.MajorContinentId) continue;
                Assert.That(contCounts[data.MajorContinentId], Is.GreaterThanOrEqualTo(contCounts[cid]));
            }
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
                var config = WorldGenerationConfig.FromPreset(preset, seed: 42, targetCells: 2500, width: 1024.0, height: 512.0);
                WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);

                Assert.That(data.NumCells, Is.GreaterThan(2000));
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
                Assert.That(actualLand, Is.GreaterThan(config.LandToWaterRatio * 0.70f), $"{preset} land ratio too low ({actualLand:F3}).");
                Assert.That(actualLand, Is.LessThan(Math.Min(0.99f, config.LandToWaterRatio * 1.25f)), $"{preset} land ratio too high ({actualLand:F3}).");

                int ancientCells = 0;
                int hotspotCells = 0;
                for (int c = 0; c < data.NumCells; c++)
                {
                    Assert.That(data.CellPlateId[c], Is.GreaterThanOrEqualTo(0));
                    Assert.That(data.CellPlateId[c], Is.LessThan(data.NumPlates));

                    if (data.CellIsLand[c])
                    {
                        Assert.That(data.CellElevation[c], Is.GreaterThan(0f));
                        if (data.CellAncientOrogeny[c] > 0.05f) ancientCells++;
                    }
                    else
                    {
                        Assert.That(data.CellElevation[c], Is.LessThan(0f));
                        // Ancient orogeny only survives on continental crust (never deep oceanic crust)
                        if (data.CellCrustType[c] == CrustType.Oceanic)
                            Assert.That(data.CellAncientOrogeny[c], Is.EqualTo(0f));
                    }

                    if (data.CellHotspotIntensity[c] > 0.1f) hotspotCells++;
                    Assert.That(data.CellTemperature[c], Is.GreaterThanOrEqualTo(0f));
                    Assert.That(data.CellTemperature[c], Is.LessThanOrEqualTo(1f));
                }

                Assert.That(ancientCells, Is.GreaterThan(0), $"Expected ancient craton orogeny cells in {preset}.");
                Assert.That(hotspotCells, Is.GreaterThan(0), $"Expected volcanic hotspot cells in {preset}.");

                int boundaryEdges = 0;
                for (int e = 0; e < data.NumEdges; e++)
                {
                    data.Mesh.GetEdgeCells(e, out int cA, out int cB);
                    bool diffPlate = data.CellPlateId[cA] != data.CellPlateId[cB];
                    if (diffPlate)
                    {
                        boundaryEdges++;
                        Assert.That(data.EdgePlateBoundary[e], Is.Not.EqualTo(PlateBoundaryType.None));
                    }
                    else
                    {
                        Assert.That(data.EdgePlateBoundary[e], Is.EqualTo(PlateBoundaryType.None));
                    }
                }
                Assert.That(boundaryEdges, Is.GreaterThan(0));
            }
        }

        [Test]
        public void ConvergentPlateBoundaries_ProduceHigherLandElevationThanInteriorAverage()
        {
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 101, targetCells: 4000);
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
            var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 98765, targetCells: 2500);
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

                Assert.That(data.Mesh.NumCells - data.Mesh.NumEdges + data.Mesh.NumTriangles, Is.EqualTo(0));
                TestContext.WriteLine(
                    $"[Full World EarthLike] {data.NumCells,6} cells | {data.NumPlates,2} plates | " +
                    $"Land={data.ComputeActualLandFraction() * 100f:F1}% | Hotspots={data.NumHotspots} | Total: {sw.ElapsedMilliseconds,4} ms");
            }
        }
    }
}
