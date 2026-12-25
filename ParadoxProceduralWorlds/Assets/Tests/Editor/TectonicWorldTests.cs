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
        public void Presets_GenerateValidPlatesContinentsCoastlinesAndElevation()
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
                var config = WorldGenerationConfig.FromPreset(preset, seed: 42, targetCells: 2000, width: 1024.0, height: 512.0);
                WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);

                Assert.That(data.NumCells, Is.GreaterThan(1500));
                Assert.That(data.NumPlates, Is.EqualTo(config.NumTectonicPlates));

                // Every cell belongs to a valid plate and plate cell counts sum to NumCells
                int plateCountSum = 0;
                for (int p = 0; p < data.NumPlates; p++)
                {
                    Assert.That(data.Plates[p].CellCount, Is.GreaterThan(0), $"Plate {p} in {preset} has 0 cells.");
                    plateCountSum += data.Plates[p].CellCount;
                }
                Assert.That(plateCountSum, Is.EqualTo(data.NumCells));

                // Land fraction should be close to requested LandToWaterRatio
                float actualLand = data.ComputeActualLandFraction();
                Assert.That(actualLand, Is.GreaterThan(config.LandToWaterRatio * 0.70f), $"{preset} land ratio too low ({actualLand:F3}).");
                Assert.That(actualLand, Is.LessThan(Math.Min(0.99f, config.LandToWaterRatio * 1.15f)), $"{preset} land ratio too high ({actualLand:F3}).");

                // Validate per-cell elevation, coast distance sign, latitude, and temperature
                for (int c = 0; c < data.NumCells; c++)
                {
                    Assert.That(data.CellPlateId[c], Is.GreaterThanOrEqualTo(0));
                    Assert.That(data.CellPlateId[c], Is.LessThan(data.NumPlates));

                    if (data.CellIsLand[c])
                    {
                        Assert.That(data.CellContinentId[c], Is.GreaterThan(0));
                        Assert.That(data.CellElevation[c], Is.GreaterThan(0f));
                        Assert.That(data.CellCoastDistance[c], Is.GreaterThan(0));
                    }
                    else
                    {
                        Assert.That(data.CellContinentId[c], Is.EqualTo(WorldMapData.OceanContinentId));
                        Assert.That(data.CellElevation[c], Is.LessThan(0f));
                        Assert.That(data.CellCoastDistance[c], Is.LessThan(0));
                    }

                    Assert.That(data.CellLatitude[c], Is.GreaterThanOrEqualTo(-1.001f));
                    Assert.That(data.CellLatitude[c], Is.LessThanOrEqualTo(1.001f));
                    Assert.That(data.CellTemperature[c], Is.GreaterThanOrEqualTo(0f));
                    Assert.That(data.CellTemperature[c], Is.LessThanOrEqualTo(1f));
                }

                // Validate plate boundaries and coastlines on edges
                int boundaryEdges = 0;
                int coastEdges = 0;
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

                    bool isCoast = data.CellIsLand[cA] != data.CellIsLand[cB];
                    Assert.That(data.EdgeIsCoastline[e], Is.EqualTo(isCoast));
                    if (isCoast) coastEdges++;
                }

                Assert.That(boundaryEdges, Is.GreaterThan(0));
                Assert.That(coastEdges, Is.GreaterThan(0));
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
                if (data.EdgePlateBoundary[e] != PlateBoundaryType.Convergent) continue;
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

            Assert.That(a.CellPlateId, Is.EqualTo(b.CellPlateId));
            Assert.That(a.CellContinentId, Is.EqualTo(b.CellContinentId));
            Assert.That(a.CellElevation, Is.EqualTo(b.CellElevation));
            Assert.That(a.CellTemperature, Is.EqualTo(b.CellTemperature));
            Assert.That(a.EdgePlateBoundary, Is.EqualTo(b.EdgePlateBoundary));
        }

        [Test]
        public void Benchmark_FullEndToEndWorldGenerationScale()
        {
            int[] sizes = { 4000, 10000, 50000 };
            foreach (int count in sizes)
            {
                var config = WorldGenerationConfig.FromPreset(WorldPreset.EarthLike, seed: 42, targetCells: count, width: 4096.0, height: 2048.0);
                var sw = Stopwatch.StartNew();
                WorldMapData data = TectonicLandmassGenerator.GenerateWorld(config);
                sw.Stop();

                Assert.That(data.Mesh.NumCells - data.Mesh.NumEdges + data.Mesh.NumTriangles, Is.EqualTo(0));
                TestContext.WriteLine(
                    $"[Full World EarthLike] {data.NumCells,6} cells | {data.NumPlates,2} plates | " +
                    $"Land={data.ComputeActualLandFraction() * 100f:F1}% | Total: {sw.ElapsedMilliseconds,4} ms");
            }
        }
    }
}
