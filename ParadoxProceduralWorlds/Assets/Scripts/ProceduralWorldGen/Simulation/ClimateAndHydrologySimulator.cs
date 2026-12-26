using System;
using System.Collections.Generic;
using ProceduralWorldGen.DualMesh;

namespace ProceduralWorldGen.Simulation
{
    /// <summary>
    /// Deterministic, engine-agnostic climate, orographic rainfall, paleoclimate glaciation,
    /// stream-power fluvial erosion, Priority-Flood hydrology (Voronoi-edge rivers &amp; lakes),
    /// and emergent biome simulator operating directly on <see cref="DualMesh"/>.
    /// </summary>
    public static class ClimateAndHydrologySimulator
    {
        #region Stage 4: Prevailing Planetary Winds & Orographic Rainfall

        /// <summary>
        /// Computes 3-cell planetary wind belts (Trades, Westerlies, Polar Easterlies) and advects
        /// oceanic moisture across the dual mesh with orographic mountain lift and leeward rain shadows.
        /// </summary>
        public static void RunClimateAndRainfall(WorldMapData data)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            double halfW = mesh.WorldWidth * 0.5;
            Span<int> neighbors = stackalloc int[64];

            // 1. Latitude & altitude-adjusted base temperature + smooth 3-cell prevailing wind field
            for (int c = 0; c < numCells; c++)
            {
                float lat = (float)((mesh.CellSites[c].Y / mesh.WorldHeight) * 2.0 - 1.0);
                data.CellLatitude[c] = lat;
                float absLat = Math.Abs(lat);
                float signLat = lat >= 0f ? 1f : -1f;

                // Earth-like insolation curve: warm tropics (0..32 deg), broad temperate (33..56 deg),
                // boreal (56..71 deg), tundra/polar ice (>72 deg)
                float latTemp = Clamp01(1.0f - (float)Math.Pow(absLat, 1.15));
                float altCooling = data.CellIsLand[c] ? Math.Max(0f, data.CellElevation[c]) * 0.48f : 0f;
                data.CellTemperature[c] = Clamp01(latTemp - altCooling);

                // Smooth planetary zonal wind:
                // 0..30 deg (Trades): blow West (-X), equatorward
                // 30..60 deg (Westerlies): blow East (+X), poleward
                // 60..90 deg (Polar Easterlies): blow West (-X), equatorward
                double zonal = -Math.Cos(absLat * 3.0 * Math.PI);
                double meridional = -signLat * Math.Sin(absLat * 3.0 * Math.PI) * 0.34;
                double wLen = Math.Sqrt(zonal * zonal + meridional * meridional);
                if (wLen < 1e-4)
                {
                    data.CellWindX[c] = -1f;
                    data.CellWindY[c] = 0f;
                }
                else
                {
                    data.CellWindX[c] = (float)(zonal / wLen);
                    data.CellWindY[c] = (float)(meridional / wLen);
                }
            }

            // 2. O(N) longitude bucket ordering so alternating Gauss-Seidel sweeps carry moisture
            //    all the way across Eurasia-scale continents in 8 sweeps regardless of cell count (10k..100k)!
            const int numBuckets = 256;
            var bucketCount = new int[numBuckets];
            var cellBucket = new int[numCells];
            double invW = numBuckets / Math.Max(1.0, mesh.WorldWidth);
            for (int c = 0; c < numCells; c++)
            {
                int b = (int)(mesh.CellSites[c].X * invW);
                if (b < 0) b = 0;
                else if (b >= numBuckets) b = numBuckets - 1;
                cellBucket[c] = b;
                bucketCount[b]++;
            }

            var bucketStart = new int[numBuckets + 1];
            for (int b = 0; b < numBuckets; b++)
                bucketStart[b + 1] = bucketStart[b] + bucketCount[b];

            var bucketCursor = new int[numBuckets];
            Array.Copy(bucketStart, bucketCursor, numBuckets);
            var westToEastOrder = new int[numCells];
            for (int c = 0; c < numCells; c++)
                westToEastOrder[bucketCursor[cellBucket[c]]++] = c;

            // 2b. Simulate Ocean Gyre Currents (Warm Western Boundary / Gulf Stream vs Cold Eastern Boundary / Humboldt)
            //     and apply coastal thermal feedback BEFORE evaporation & rainfall advection!
            ComputeOceanCurrentsAndThermalAnomaly(data, westToEastOrder, halfW, neighbors);

            // Scale per-hop flat-land decay by physical world distance so 10k, 50k, and 100k maps produce identical climates!
            double aspect = mesh.WorldWidth / Math.Max(1.0, mesh.WorldHeight);
            float gridCols = (float)Math.Sqrt(Math.Max(100.0, numCells * aspect));
            float hopScale = Math.Min(1.5f, 140.0f / Math.Max(60.0f, gridCols));

            var vapor = new float[numCells];
            var oroLiftAccum = new float[numCells];

            for (int c = 0; c < numCells; c++)
            {
                if (!data.CellIsLand[c])
                {
                    float sstBoost = data.CellSeaTempAnomaly[c] * 0.16f;
                    vapor[c] = Clamp01(0.44f + 0.56f * data.CellTemperature[c] + sstBoost);
                }
                else
                {
                    vapor[c] = 0.45f;
                }
            }

            const int totalSweeps = 8; // 4 full W->E + 4 full E->W passes -> multiple globe revolutions
            for (int sweep = 0; sweep < totalSweeps; sweep++)
            {
                bool reverse = (sweep & 1) == 1;
                bool recordSteady = sweep >= totalSweeps - 2;

                for (int idx = 0; idx < numCells; idx++)
                {
                    int c = westToEastOrder[reverse ? (numCells - 1 - idx) : idx];
                    Point2D pt = mesh.CellSites[c];
                    float wx = data.CellWindX[c];
                    float wy = data.CellWindY[c];

                    int nCount = mesh.GetCellNeighbors(c, neighbors);
                    int limit = Math.Min(nCount, neighbors.Length);

                    float upwindVaporSum = 0f;
                    float upwindElevSum = 0f;
                    float upwindWeight = 0f;
                    float diffVaporSum = 0f;

                    for (int i = 0; i < limit; i++)
                    {
                        int nb = neighbors[i];
                        Point2D nPt = mesh.CellSites[nb];
                        double dx = pt.X - nPt.X; // vector FROM neighbor TO current cell
                        if (mesh.IsCylindrical)
                        {
                            if (dx > halfW) dx -= mesh.WorldWidth;
                            else if (dx < -halfW) dx += mesh.WorldWidth;
                        }
                        double dy = pt.Y - nPt.Y;
                        double len = Math.Sqrt(dx * dx + dy * dy);
                        if (len < 1e-6) continue;

                        float align = (float)((dx * wx + dy * wy) / len);
                        diffVaporSum += vapor[nb];

                        if (align > 0.05f)
                        {
                            float w = align * align;
                            upwindVaporSum += vapor[nb] * w;
                            upwindElevSum += Math.Max(0f, data.CellElevation[nb]) * w;
                            upwindWeight += w;
                        }
                    }

                    float avgNbVapor = limit > 0 ? diffVaporSum / limit : vapor[c];
                    float incoming = upwindWeight > 1e-4f
                        ? (upwindVaporSum / upwindWeight) * 0.85f + avgNbVapor * 0.15f
                        : avgNbVapor;

                    if (!data.CellIsLand[c])
                    {
                        // Oceans continuously recharge atmospheric vapor proportional to sea surface temperature + ocean current anomaly
                        float oceanEvap = Clamp01(0.44f + 0.56f * data.CellTemperature[c] + data.CellSeaTempAnomaly[c] * 0.16f);
                        vapor[c] = incoming * 0.35f + oceanEvap * 0.65f;
                    }
                    else
                    {
                        float absLat = Math.Abs(data.CellLatitude[c]);
                        float curElev = Math.Max(0f, data.CellElevation[c]);
                        float prevElev = upwindWeight > 1e-4f ? (upwindElevSum / upwindWeight) : curElev;
                        float uphill = Math.Max(0f, curElev - prevElev);

                        // Subtropical descending dry belt (~20..34 deg latitude -> Sahara/Arabia/Outback)
                        float subtropDry = (float)Math.Exp(-Math.Pow((absLat - 0.30) / 0.095, 2.0));

                        // Resolution-invariant flat-land decay with green evapotranspiration recycling
                        float flatLoss = (0.0095f + 0.0175f * subtropDry) * hopScale;

                        // True orographic condensation ONLY on real highlands & mountains (curElev > 0.24f),
                        // preventing noisy lowland fBM ripples from draining vapor on flat plains!
                        float mountainMask = Clamp01((curElev - 0.22f) / 0.22f);
                        float effectiveUphill = Math.Max(0f, uphill - 0.010f) * mountainMask;
                        float oroLoss = Math.Min(0.50f, effectiveUphill * 2.55f + Math.Max(0f, curElev - 0.40f) * 0.055f * hopScale);

                        float nextVapor = incoming * Math.Max(0.26f, 1.0f - flatLoss - oroLoss);
                        vapor[c] = Math.Max(0.02f, nextVapor);

                        if (recordSteady)
                        {
                            oroLiftAccum[c] += incoming * Math.Min(0.45f, effectiveUphill * 3.4f);
                        }
                    }
                }
            }

            // 3. Convert steady-state atmospheric vapor + planetary circulation belts + orographic lift into CellRainfall [0..1]
            float rainScale = 0.44f + Clamp01(data.Config.RainfallIntensity) * 0.84f;
            int climateNoiseSeed = data.Config.Seed + 41117;

            for (int c = 0; c < numCells; c++)
            {
                if (!data.CellIsLand[c])
                {
                    data.CellRainfall[c] = Clamp01(0.45f + 0.45f * data.CellTemperature[c]);
                    data.CellMoisture[c] = 1.0f;
                    continue;
                }

                float absLat = Math.Abs(data.CellLatitude[c]);
                Point2D pt = mesh.CellSites[c];
                // Subtle regional monsoon / storm-track variation so climate belts look organic rather than ruler-straight
                float beltNoise = (float)TectonicLandmassGenerator.PeriodicValueNoise2D(
                    (pt.X / mesh.WorldWidth) * 6.0,
                    (pt.Y / mesh.WorldHeight) * 4.0,
                    6,
                    climateNoiseSeed);
                float adjLat = Clamp01(absLat + (beltNoise - 0.5f) * 0.09f);

                float steadyVapor = Clamp01(vapor[c]);

                // Planetary precipitation belts:
                // - Equatorial ITCZ rainforest belt (0..18 deg -> Amazon / Congo / SE Asia)
                // - Subtropical high-pressure dry belt (21..33 deg): hits continental interiors & offshore-wind west coasts
                //   hardest, while windward ocean-fed east coasts stay lush (Florida / South China / East Australia)!
                // - Mid-latitude cyclonic storm tracks (42..64 deg -> lush temperate & boreal belts)
                float itcz = (float)Math.Exp(-Math.Pow(adjLat / 0.17, 2.0));
                float subtropDry = (float)Math.Exp(-Math.Pow((adjLat - 0.29) / 0.095, 2.0));
                float stormTrack = (float)Math.Exp(-Math.Pow((adjLat - 0.54) / 0.18, 2.0));

                // Windward coastal air (steadyVapor > 0.72) resists subtropical drying; depleted/inland air dries out sharply
                float continentalDryness = Clamp01((0.78f - steadyVapor) / 0.45f);
                float effectiveSubtropSuppression = subtropDry * (0.18f + 0.42f * continentalDryness);

                float beltMultiplier = 0.72f + 0.44f * itcz + 0.30f * stormTrack - effectiveSubtropSuppression;
                beltMultiplier = Math.Max(0.14f, beltMultiplier);

                float oroBonus = Math.Min(0.45f, oroLiftAccum[c] * 1.15f);

                float rawRain = (steadyVapor * beltMultiplier + oroBonus) * rainScale;
                float rf = Clamp01((float)Math.Pow(Math.Max(0f, rawRain), 0.92));
                data.CellRainfall[c] = rf;
                data.CellMoisture[c] = rf;
            }
        }

        /// <summary>
        /// Simulates planetary ocean gyres (warm western-boundary Gulf Stream / Kuroshio currents sweeping
        /// poleward &amp; eastward onto northwest coasts; cold eastern-boundary Humboldt / Benguela currents
        /// sweeping equatorward along subtropical west coasts) and feeds thermal anomalies into coastal climates.
        /// </summary>
        private static void ComputeOceanCurrentsAndThermalAnomaly(
            WorldMapData data,
            int[] westToEastOrder,
            double halfW,
            Span<int> neighbors)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;

            Array.Clear(data.CellCurrentX, 0, numCells);
            Array.Clear(data.CellCurrentY, 0, numCells);
            Array.Clear(data.CellSeaTempAnomaly, 0, numCells);

            // Track proximity to western shore (east coast of a continent -> warm poleward boundary current!)
            // and eastern shore (west coast of a continent -> cold equatorward boundary current!)
            var warmProx = new float[numCells]; // strong just east of continents (western boundary of ocean basin)
            var coldProx = new float[numCells]; // strong just west of continents (eastern boundary of ocean basin)

            double aspect = mesh.WorldWidth / Math.Max(1.0, mesh.WorldHeight);
            float gridCols = (float)Math.Sqrt(Math.Max(100.0, numCells * aspect));
            float decay = 1.0f - Math.Min(0.18f, 12.0f / Math.Max(60.0f, gridCols));

            // 2 sweeps W->E propagate western-boundary warmth eastward across gyres; 2 sweeps E->W propagate eastern-boundary cold westward
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < numCells; i++)
                {
                    int c = westToEastOrder[i];
                    if (data.CellIsLand[c]) { warmProx[c] = 1.0f; continue; }

                    Point2D pt = mesh.CellSites[c];
                    int nCount = mesh.GetCellNeighbors(c, neighbors);
                    int lim = Math.Min(nCount, neighbors.Length);
                    float maxW = 0f;
                    for (int k = 0; k < lim; k++)
                    {
                        int nb = neighbors[k];
                        double dx = pt.X - mesh.CellSites[nb].X;
                        if (mesh.IsCylindrical) { if (dx > halfW) dx -= mesh.WorldWidth; else if (dx < -halfW) dx += mesh.WorldWidth; }
                        if (dx > 0.0 && warmProx[nb] > maxW) maxW = warmProx[nb];
                    }
                    warmProx[c] = Math.Max(warmProx[c], maxW * decay);
                }

                for (int i = numCells - 1; i >= 0; i--)
                {
                    int c = westToEastOrder[i];
                    if (data.CellIsLand[c]) { coldProx[c] = 1.0f; continue; }

                    Point2D pt = mesh.CellSites[c];
                    int nCount = mesh.GetCellNeighbors(c, neighbors);
                    int lim = Math.Min(nCount, neighbors.Length);
                    float maxC = 0f;
                    for (int k = 0; k < lim; k++)
                    {
                        int nb = neighbors[k];
                        double dx = mesh.CellSites[nb].X - pt.X;
                        if (mesh.IsCylindrical) { if (dx > halfW) dx -= mesh.WorldWidth; else if (dx < -halfW) dx += mesh.WorldWidth; }
                        if (dx > 0.0 && coldProx[nb] > maxC) maxC = coldProx[nb];
                    }
                    coldProx[c] = Math.Max(coldProx[c], maxC * decay);
                }
            }

            // Compute gyre flow vector & sea-surface temperature anomaly per ocean cell
            for (int c = 0; c < numCells; c++)
            {
                if (data.CellIsLand[c]) continue;

                float lat = data.CellLatitude[c];
                float absLat = Math.Abs(lat);
                float signLat = lat >= 0f ? 1f : -1f;

                // Base wind-driven zonal drift: Westward near equator (<28 deg) & poles (>66 deg), Eastward in mid-latitudes (30..62 deg)
                double zonal = -Math.Cos(absLat * 2.85 * Math.PI);
                double meridional = 0.0;

                float wBound = Clamp01((warmProx[c] - 0.15f) / 0.85f);
                float cBound = Clamp01((coldProx[c] - 0.15f) / 0.85f);

                // Subtropical gyre (10..56 deg): warm poleward flow on western ocean margin (Gulf Stream / Kuroshio),
                // cold equatorward flow on eastern ocean margin (Humboldt / Benguela / California)!
                float subGyre = (float)Math.Exp(-Math.Pow((absLat - 0.36) / 0.24, 2.0));
                float driftBand = (float)Math.Exp(-Math.Pow((absLat - 0.56) / 0.16, 2.0)); // North Atlantic / Kuroshio warm eastward drift!

                meridional += signLat * wBound * subGyre * 1.15;
                meridional -= signLat * cBound * subGyre * 1.05;

                double len = Math.Sqrt(zonal * zonal + meridional * meridional);
                if (len > 1e-4)
                {
                    data.CellCurrentX[c] = (float)(zonal / len);
                    data.CellCurrentY[c] = (float)(meridional / len);
                }

                // Warm anomaly: western boundary currents + mid-latitude eastward drift warming NW continental coasts (Europe!)
                // Cold anomaly: eastern boundary upwelling currents cooling subtropical west coasts (Atacama / Namibia!)
                float warmSignal = wBound * subGyre * 0.85f + driftBand * 0.55f * (1.0f - cBound * 0.35f);
                float coldSignal = cBound * subGyre * 0.95f * (absLat < 0.48f ? 1.0f : 0.35f);
                float anomaly = Math.Max(-1f, Math.Min(1f, warmSignal - coldSignal));
                data.CellSeaTempAnomaly[c] = anomaly;
            }

            // Diffuse coastal sea-surface temperature anomaly 4 rings inland onto adjacent land cells!
            int coastalRings = Math.Max(3, Math.Min(6, (int)Math.Round(Math.Sqrt(numCells / 12000.0) * 2.4)));
            var nextAnom = new float[numCells];
            Array.Copy(data.CellSeaTempAnomaly, nextAnom, numCells);

            for (int pass = 0; pass < coastalRings; pass++)
            {
                for (int c = 0; c < numCells; c++)
                {
                    if (!data.CellIsLand[c]) continue;
                    int nCount = mesh.GetCellNeighbors(c, neighbors);
                    int lim = Math.Min(nCount, neighbors.Length);
                    float sum = 0f;
                    int cnt = 0;
                    for (int k = 0; k < lim; k++)
                    {
                        float a = data.CellSeaTempAnomaly[neighbors[k]];
                        if (Math.Abs(a) > 0.02f) { sum += a; cnt++; }
                    }
                    if (cnt > 0)
                    {
                        nextAnom[c] = (sum / cnt) * 0.72f;
                    }
                }
                Array.Copy(nextAnom, data.CellSeaTempAnomaly, numCells);
            }

            // Apply ocean current warmth/cooling directly to CellTemperature (e.g. Gulf Stream warms NW Europe by +8..10%!)
            for (int c = 0; c < numCells; c++)
            {
                float anom = data.CellSeaTempAnomaly[c];
                if (Math.Abs(anom) > 0.01f)
                {
                    float shift = data.CellIsLand[c] ? anom * 0.085f : anom * 0.11f;
                    data.CellTemperature[c] = Clamp01(data.CellTemperature[c] + shift);
                }
            }
        }

        #endregion

        #region Stage 5: Paleoclimate Glaciation (Fjords & Scour) + Fluvial Stream-Power Erosion

        /// <summary>
        /// Simulates Last Glacial Maximum ice sheets (carving high-latitude fjords and glacial scour basins),
        /// present-day permanent ice/alpine glaciers, and iterative stream-power fluvial erosion + alluvial deposition.
        /// </summary>
        public static void RunGlaciationAndErosion(WorldMapData data)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;

            var initialElev = new float[numCells];
            Array.Copy(data.CellElevation, initialElev, numCells);

            // 1. Paleoclimate Glaciation (LGM ice sheets + alpine glaciers -> fjords & glacial lake scours)
            SimulateGlaciationAndFjords(data);

            // 2. Iterative Fluvial Stream-Power Erosion & Alluvial Deposition
            SimulateFluvialErosion(data);

            // 3. Record net erosion/deposition delta and re-sync coastlines, landmasses, temperatures, & triangle elevations
            for (int c = 0; c < numCells; c++)
            {
                data.CellErosionDelta[c] = data.CellElevation[c] - initialElev[c];
            }

            TectonicLandmassGenerator.RefreshLandmassesCoastlinesAndClimate(data);
        }

        private static void SimulateGlaciationAndFjords(WorldMapData data)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            float glacStrength = Clamp01(data.Config.GlaciationIntensity);
            Span<int> neighbors = stackalloc int[64];

            // Present-day permanent land ice sheets (Greenland/Antarctica ~70-75 deg+), alpine glaciers,
            // AND organic Arctic/Antarctic polar sea-ice pack over freezing high-latitude oceans (~76-90 deg)!
            int seaIceSeed = data.Config.Seed + 51827;
            float seaIceEdgeLat = 0.89f - glacStrength * 0.065f; // ~74..80 deg latitude at default 0.62 glaciation

            for (int c = 0; c < numCells; c++)
            {
                float absLat = Math.Abs(data.CellLatitude[c]);
                Point2D pt = mesh.CellSites[c];
                float edgeWave = (float)TectonicLandmassGenerator.SphericalValueNoise(
                    pt.X, pt.Y, mesh.WorldWidth, mesh.WorldHeight, freq: 3.6, seaIceSeed);

                if (!data.CellIsLand[c])
                {
                    // Permanent Arctic / Antarctic pack ice over polar oceans (keeps CellIsLand=false & Biome=Ocean)
                    float localEdge = seaIceEdgeLat + (edgeWave - 0.5f) * 0.09f;
                    data.CellModernIce[c] = absLat > localEdge
                        ? Clamp01((absLat - localEdge) / 0.065f)
                        : 0f;
                    data.CellPaleoIce[c] = absLat > (localEdge - 0.12f * glacStrength)
                        ? Clamp01((absLat - (localEdge - 0.12f * glacStrength)) / 0.12f) * glacStrength
                        : 0f;
                    continue;
                }

                float t = data.CellTemperature[c];
                float r = data.CellRainfall[c];
                float e = data.CellElevation[c];

                // Land ice caps start around t < 0.19 (~75 deg at sea level, ~67 deg on Greenland-like plateaus)
                float localIceThresh = 0.19f + (edgeWave - 0.5f) * 0.03f;
                float polarIce = t < localIceThresh
                    ? Clamp01((localIceThresh - t) / 0.11f) * Clamp01(r * 1.4f + 0.45f)
                    : 0f;
                float alpineIce = (e > 0.68f && t < 0.30f)
                    ? Clamp01((e - 0.68f) / 0.24f) * Clamp01((0.30f - t) / 0.22f)
                    : 0f;
                data.CellModernIce[c] = Math.Max(polarIce, alpineIce);
            }

            if (glacStrength < 0.02f)
                return;

            // Last Glacial Maximum (LGM) ice-sheet accumulation: colder climate expands ice sheets to ~48-55 deg latitude + mountain ranges
            var ice = new float[numCells];
            var iceNext = new float[numCells];
            float lgmCoolShift = 0.12f + 0.19f * glacStrength;

            for (int c = 0; c < numCells; c++)
            {
                if (!data.CellIsLand[c]) continue;
                float lgmTemp = data.CellTemperature[c] - lgmCoolShift;
                if (lgmTemp < 0.24f && data.CellRainfall[c] > 0.10f)
                {
                    float coldFactor = Clamp01((0.24f - lgmTemp) / 0.26f);
                    float snowSupply = Clamp01((data.CellRainfall[c] - 0.08f) / 0.55f);
                    ice[c] = coldFactor * (0.45f + 0.55f * snowSupply) * glacStrength;
                }
            }

            // Downhill viscous glacier flow (10 passes): ice sheets flow from highland domes down valleys to the sea
            int flowPasses = Math.Max(8, Math.Min(16, (int)Math.Round(Math.Sqrt(numCells / 3000.0) * 3.0)));
            for (int pass = 0; pass < flowPasses; pass++)
            {
                Array.Copy(ice, iceNext, numCells);

                for (int c = 0; c < numCells; c++)
                {
                    float myIce = ice[c];
                    if (myIce < 0.04f) continue;

                    float mySurf = data.CellElevation[c] + myIce * 0.25f;
                    int bestNb = -1;
                    float bestDrop = 0f;

                    int nCount = mesh.GetCellNeighbors(c, neighbors);
                    int limit = Math.Min(nCount, neighbors.Length);
                    for (int i = 0; i < limit; i++)
                    {
                        int nb = neighbors[i];
                        float nbSurf = data.CellElevation[nb] + ice[nb] * 0.25f;
                        float drop = mySurf - nbSurf;
                        if (drop > bestDrop)
                        {
                            bestDrop = drop;
                            bestNb = nb;
                        }
                    }

                    if (bestNb >= 0 && bestDrop > 0.005f)
                    {
                        float transfer = myIce * Math.Min(0.32f, bestDrop * 1.4f);
                        if (data.CellIsLand[bestNb])
                        {
                            iceNext[bestNb] = Math.Min(1.0f, iceNext[bestNb] + transfer * 0.78f);
                            iceNext[c] = Math.Max(0f, iceNext[c] - transfer * 0.22f);
                        }
                        else
                        {
                            // Tidewater calving glacier reaches sea -> record tongue on ice sheet edge
                            iceNext[bestNb] = Math.Max(iceNext[bestNb], myIce * 0.45f);
                        }
                    }
                }

                float[] tmp = ice;
                ice = iceNext;
                iceNext = tmp;
            }

            // Apply glacial U-valley scouring, fjord carving along glaciated coasts, & inland glacial scour hollows
            int fjordSeed = data.Config.Seed + 31337;
            for (int c = 0; c < numCells; c++)
            {
                float g = Clamp01(ice[c]);
                data.CellPaleoIce[c] = g;
                if (!data.CellIsLand[c] || g < 0.12f) continue;

                Point2D pt = mesh.CellSites[c];
                // True 3D spherical noise prevents polar pinching of high-latitude fjord channels
                float fjordChannel = (float)TectonicLandmassGenerator.SphericalValueNoise(
                    pt.X, pt.Y, mesh.WorldWidth, mesh.WorldHeight, freq: 18.0, fjordSeed);

                int coastDist = data.CellCoastDistance[c];
                float elev = data.CellElevation[c];

                // 1. Coastal Fjord Carving (Norway / Patagonia / Scotland / Alaska):
                // Tidewater glaciers carve steep coastal incisions below sea level
                if (coastDist >= 1 && coastDist <= 4 && elev < 0.32f && g > 0.24f && fjordChannel > 0.58f)
                {
                    float channelFactor = (fjordChannel - 0.58f) / 0.42f;
                    float scour = g * glacStrength * channelFactor * 0.26f;
                    float newElev = elev - scour;

                    if (newElev <= 0.0f && coastDist <= 3)
                    {
                        // Carved below sea level -> genuine marine fjord!
                        data.CellIsLand[c] = false;
                        data.CellElevation[c] = Math.Max(-0.14f, Math.Min(-0.015f, newElev - 0.015f));
                        continue;
                    }
                    else
                    {
                        data.CellElevation[c] = Math.Max(0.01f, newElev);
                    }
                }
                else if (elev > 0.30f && g > 0.22f)
                {
                    // 2. Alpine Glacial Cirque & U-Valley Carving (sharper alpine ridges / gentler valley floors)
                    float alpineScour = g * glacStrength * 0.045f * (fjordChannel > 0.50f ? 1.4f : 0.35f);
                    data.CellElevation[c] = Math.Max(0.02f, elev - alpineScour);
                }
                else if (coastDist > 4 && g > 0.16f && g < 0.72f && elev > 0.04f && elev < 0.34f && fjordChannel > 0.64f)
                {
                    // 3. Receding Ice-Margin Glacial Scour Hollows -> Great Lakes / Finnish / Canadian Shield lakes!
                    float basinScour = g * glacStrength * ((fjordChannel - 0.64f) / 0.36f) * 0.075f;
                    data.CellElevation[c] = Math.Max(0.015f, elev - basinScour);
                }
            }
        }

        private static void SimulateFluvialErosion(WorldMapData data)
        {
            float strength = Clamp01(data.Config.FluvialErosionStrength);
            if (strength < 0.02f) return;

            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            double avgSpacing = Math.Sqrt((mesh.WorldWidth * mesh.WorldHeight) / Math.Max(1, numCells));
            Span<int> neighbors = stackalloc int[64];

            var filledElev = new float[numCells];
            var downstream = new int[numCells];
            var order = new int[numCells];
            var flux = new float[numCells];
            var nextElev = new float[numCells];

            const int iterations = 3;
            float streamPowerK = 0.022f * strength;
            float depositK = 0.008f * strength;
            float talusDiffK = 0.10f * strength;

            for (int iter = 0; iter < iterations; iter++)
            {
                int landCount = RunCellPriorityFlood(mesh, data.CellIsLand, data.CellElevation, filledElev, downstream, order);
                if (landCount == 0) break;

                // Accumulate upstream rainfall discharge in reverse topological order (highest -> sea)
                for (int c = 0; c < numCells; c++)
                    flux[c] = data.CellIsLand[c] ? (0.15f + data.CellRainfall[c] * 1.85f) : 0f;

                float maxFlux = 1f;
                for (int i = landCount - 1; i >= 0; i--)
                {
                    int c = order[i];
                    if (flux[c] > maxFlux) maxFlux = flux[c];
                    int ds = downstream[c];
                    if (ds >= 0 && data.CellIsLand[ds])
                    {
                        flux[ds] += flux[c];
                    }
                }

                float invSqrtMaxFlux = 1.0f / (float)Math.Sqrt(Math.Max(1.0f, maxFlux));
                Array.Copy(data.CellElevation, nextElev, numCells);

                // Stream power incision on upland valleys + alluvial deposition on flat floodplains
                for (int i = 0; i < landCount; i++)
                {
                    int c = order[i];
                    int ds = downstream[c];
                    if (ds < 0) continue;

                    float elevC = data.CellElevation[c];
                    float elevDs = data.CellIsLand[ds] ? data.CellElevation[ds] : 0f;
                    float drop = elevC - elevDs;
                    float qNorm = (float)Math.Sqrt(flux[c]) * invSqrtMaxFlux;

                    if (drop > 0.004f)
                    {
                        // Stream Power Law: E = K * Q^0.5 * S (wet mountains carve deep dendritic valleys!)
                        float rainFactor = 0.45f + 0.85f * data.CellRainfall[c];
                        float erode = streamPowerK * rainFactor * qNorm * (drop * 6.0f);
                        erode = Math.Min(erode, drop * 0.42f); // Never invert slope below downstream cell
                        nextElev[c] = Math.Max(0.01f, elevC - erode);
                    }
                    else if (elevC < 0.22f && qNorm > 0.08f)
                    {
                        // Alluvial fan / coastal delta deposition where big rivers flatten out
                        float dep = Math.Min(0.012f, depositK * qNorm);
                        nextElev[c] = Math.Min(0.24f, elevC + dep);
                    }
                }

                // Gentle thermal talus creep (widens carved river gorges into believable valley slopes)
                for (int i = 0; i < landCount; i++)
                {
                    int c = order[i];
                    float eC = nextElev[c];
                    int nCount = mesh.GetCellNeighbors(c, neighbors);
                    int limit = Math.Min(nCount, neighbors.Length);
                    float sumNb = 0f;
                    int landNb = 0;
                    for (int k = 0; k < limit; k++)
                    {
                        int nb = neighbors[k];
                        if (!data.CellIsLand[nb]) continue;
                        sumNb += nextElev[nb];
                        landNb++;
                    }
                    if (landNb > 0)
                    {
                        float avgNb = sumNb / landNb;
                        // Smooth valley flanks slightly without erasing mountain peaks
                        float diff = avgNb - eC;
                        data.CellElevation[c] = Math.Max(0.01f, Math.Min(1.0f, eC + diff * talusDiffK));
                    }
                    else
                    {
                        data.CellElevation[c] = eC;
                    }
                }
            }

            // Re-normalize peak land elevation cleanly into [0.01..1.0] if erosion lowered the highest summits
            float maxLand = 0.01f;
            for (int c = 0; c < numCells; c++)
            {
                if (data.CellIsLand[c] && data.CellElevation[c] > maxLand)
                    maxLand = data.CellElevation[c];
            }
            if (maxLand > 0.20f && maxLand < 0.92f)
            {
                float rescale = 0.96f / maxLand;
                for (int c = 0; c < numCells; c++)
                {
                    if (data.CellIsLand[c])
                        data.CellElevation[c] = Math.Min(1.0f, data.CellElevation[c] * rescale);
                }
            }
        }

        #endregion

        #region Stage 6: Final Hydrology (Lakes, Voronoi-Edge Rivers, Watersheds) & Emergent Biomes

        /// <summary>
        /// Routes final watersheds, detects endorheic &amp; glacial lakes, solves Paradox-compatible
        /// Voronoi-edge rivers (<see cref="WorldMapData.EdgeRiverFlux"/>), enriches riparian moisture,
        /// and classifies every cell into an emergent <see cref="BiomeType"/>.
        /// </summary>
        public static void RunHydrologyAndBiomes(WorldMapData data)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            int numEdges = mesh.NumEdges;
            int numTris = mesh.NumTriangles;
            Span<int> neighbors = stackalloc int[64];

            // Reset hydrology arrays
            Array.Clear(data.CellIsLake, 0, numCells);
            Array.Clear(data.CellRiverFlux, 0, numCells);
            Array.Clear(data.CellWatershedId, 0, numCells);
            Array.Clear(data.EdgeRiverFlux, 0, numEdges);
            for (int c = 0; c < numCells; c++) data.CellFlowDownstream[c] = -1;

            // 1. Final Cell-Level Priority-Flood for Lakes & Watersheds
            var filledElev = new float[numCells];
            var downstream = new int[numCells];
            var order = new int[numCells];
            int landCount = RunCellPriorityFlood(mesh, data.CellIsLand, data.CellElevation, filledElev, downstream, order);

            // Accumulate cell-level discharge
            for (int c = 0; c < numCells; c++)
                data.CellRiverFlux[c] = data.CellIsLand[c] ? (0.12f + data.CellRainfall[c] * 1.88f) : 0f;

            for (int i = landCount - 1; i >= 0; i--)
            {
                int c = order[i];
                int ds = downstream[c];
                data.CellFlowDownstream[c] = ds;
                if (ds >= 0 && data.CellIsLand[ds])
                    data.CellRiverFlux[ds] += data.CellRiverFlux[c];
            }

            // Detect genuine basins (rift valleys, glacial scours, interior depressions) as Freshwater/Endorheic Lakes
            var depressionDepth = new float[numCells];
            var candidateLakes = new List<int>(numCells / 32);
            for (int i = 0; i < landCount; i++)
            {
                int c = order[i];
                float depth = filledElev[c] - data.CellElevation[c];
                depressionDepth[c] = depth;
                // Only fill meaningful hollows with water supply (glacial basins, rifts, or fed endorheic depressions)
                float minDepth = data.CellPaleoIce[c] > 0.20f ? 0.014f : 0.022f;
                if (depth >= minDepth && (data.CellRainfall[c] > 0.14f || data.CellRiverFlux[c] > 6.0f))
                {
                    candidateLakes.Add(c);
                }
            }

            // Cap lake cells to at most ~2.2% of land (prioritizing deepest glacial/rift basins) so lakes look natural
            int maxLakeCells = Math.Max(4, (int)(landCount * 0.022f));
            if (candidateLakes.Count > maxLakeCells)
            {
                candidateLakes.Sort((a, b) => depressionDepth[b].CompareTo(depressionDepth[a]));
                candidateLakes.RemoveRange(maxLakeCells, candidateLakes.Count - maxLakeCells);
            }

            for (int i = 0; i < candidateLakes.Count; i++)
            {
                int c = candidateLakes[i];
                // Keep immediate coastal beach cells land so lakes stay inland behind a shoreline
                if (data.CellCoastDistance[c] <= 1) continue;
                data.CellIsLake[c] = true;
            }

            // Count distinct connected lakes
            int lakeCount = 0;
            var lakeVisited = new bool[numCells];
            var q = new Queue<int>(256);
            for (int c = 0; c < numCells; c++)
            {
                if (!data.CellIsLake[c] || lakeVisited[c]) continue;
                lakeCount++;
                lakeVisited[c] = true;
                q.Enqueue(c);
                while (q.Count > 0)
                {
                    int cur = q.Dequeue();
                    int nCount = mesh.GetCellNeighbors(cur, neighbors);
                    int limit = Math.Min(nCount, neighbors.Length);
                    for (int k = 0; k < limit; k++)
                    {
                        int nb = neighbors[k];
                        if (data.CellIsLake[nb] && !lakeVisited[nb])
                        {
                            lakeVisited[nb] = true;
                            q.Enqueue(nb);
                        }
                    }
                }
            }
            data.NumLakes = lakeCount;

            // Assign Watershed IDs (each coastal outlet starts a basin propagated upstream)
            int nextWatershed = 1;
            for (int i = 0; i < landCount; i++)
            {
                int c = order[i];
                int ds = data.CellFlowDownstream[c];
                if (ds < 0 || !data.CellIsLand[ds])
                {
                    data.CellWatershedId[c] = nextWatershed++;
                }
                else
                {
                    int parentWs = data.CellWatershedId[ds];
                    data.CellWatershedId[c] = parentWs > 0 ? parentWs : nextWatershed++;
                }
            }
            data.NumWatersheds = nextWatershed - 1;

            // 2. Voronoi-Edge Rivers with Strahler Stream Orders, Minor Tributary Creeks & Braided River Deltas!
            BuildVoronoiEdgeRivers(data);

            // 3. Riparian Moisture Boost near major & minor rivers & lakes (creates Nile-like fertile corridors!)
            var riparianBoost = new float[numCells];
            float riverBoostScale = data.MaxRiverFlux > 1f ? 1.0f / (float)Math.Sqrt(data.MaxRiverFlux) : 0f;

            for (int e = 0; e < numEdges; e++)
            {
                float rf = data.EdgeRiverFlux[e];
                if (rf <= 0f) continue;
                mesh.GetEdgeCells(e, out int cA, out int cB);
                float orderWeight = data.EdgeRiverOrder[e] >= 3 ? 0.55f : 0.28f;
                float boost = Math.Min(0.38f, (float)Math.Sqrt(rf) * riverBoostScale * orderWeight);
                if (boost > riparianBoost[cA]) riparianBoost[cA] = boost;
                if (boost > riparianBoost[cB]) riparianBoost[cB] = boost;
            }

            for (int c = 0; c < numCells; c++)
            {
                if (data.CellIsLake[c])
                {
                    riparianBoost[c] = 0.60f;
                    int nCount = mesh.GetCellNeighbors(c, neighbors);
                    int limit = Math.Min(nCount, neighbors.Length);
                    for (int k = 0; k < limit; k++)
                    {
                        if (0.30f > riparianBoost[neighbors[k]])
                            riparianBoost[neighbors[k]] = 0.30f;
                    }
                }
            }

            // Diffuse riparian moisture 1 ring outward so river valleys stay green
            for (int c = 0; c < numCells; c++)
            {
                if (!data.CellIsLand[c]) continue;
                float b = riparianBoost[c];
                if (b < 0.05f)
                {
                    int nCount = mesh.GetCellNeighbors(c, neighbors);
                    int limit = Math.Min(nCount, neighbors.Length);
                    for (int k = 0; k < limit; k++)
                    {
                        float nbB = riparianBoost[neighbors[k]] * 0.45f;
                        if (nbB > b) b = nbB;
                    }
                }
                data.CellMoisture[c] = Clamp01(data.CellRainfall[c] + b);
            }

            // 3b. Emergent Floodplain Wetlands, Marshes, Swamps & Coastal River Deltas
            ComputeFloodplainWetlands(data, riparianBoost);

            // 4. Emergent Whittaker-Inspired Biome Classification
            ClassifyBiomes(data);
        }

        private static void ComputeFloodplainWetlands(WorldMapData data, float[] riparianBoost)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            Span<int> neighbors = stackalloc int[64];
            int wetlandCount = 0;

            for (int c = 0; c < numCells; c++)
            {
                if (!data.CellIsLand[c] || data.CellIsLake[c] || data.CellModernIce[c] >= 0.30f)
                {
                    data.CellWetlandIntensity[c] = 0f;
                    continue;
                }

                float elev = data.CellElevation[c];
                float baseDelta = data.CellWetlandIntensity[c]; // pre-seeded by braided river deltas

                if (elev > 0.24f && baseDelta <= 0.05f)
                {
                    data.CellWetlandIntensity[c] = 0f;
                    continue;
                }

                // Measure local terrain flatness (wetlands pool in flat floodplains, lake basins, and low coastal plains)
                int nCount = mesh.GetCellNeighbors(c, neighbors);
                int limit = Math.Min(nCount, neighbors.Length);
                float maxSlope = 0f;
                bool touchesLake = false;
                for (int i = 0; i < limit; i++)
                {
                    int nb = neighbors[i];
                    if (data.CellIsLake[nb]) touchesLake = true;
                    float de = Math.Abs(data.CellElevation[nb] - elev);
                    if (de > maxSlope) maxSlope = de;
                }

                float flatness = Clamp01(1.0f - maxSlope / 0.075f);
                float lowland = Clamp01((0.18f - elev) / 0.17f);
                float moist = Clamp01((data.CellMoisture[c] - 0.44f) / 0.46f);
                float rip = Clamp01(riparianBoost[c] / 0.32f);
                float lakeBonus = touchesLake ? 0.30f : 0f;
                float coastLagoon = (data.CellCoastDistance[c] == 1 && elev < 0.055f && moist > 0.35f) ? 0.24f : 0f;

                float wetland = baseDelta + flatness * lowland * moist * (rip * 0.68f + lakeBonus + coastLagoon);
                wetland = Clamp01(wetland);
                data.CellWetlandIntensity[c] = wetland;

                if (wetland >= 0.56f && elev < 0.18f)
                    wetlandCount++;
            }

            data.NumWetlandCells = wetlandCount;
        }

        private static void BuildVoronoiEdgeRivers(WorldMapData data)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int numTris = mesh.NumTriangles;
            int numEdges = mesh.NumEdges;
            if (numTris == 0) return;

            Array.Clear(data.EdgeRiverFlux, 0, numEdges);
            Array.Clear(data.EdgeRiverOrder, 0, numEdges);
            Array.Clear(data.CellWetlandIntensity, 0, data.NumCells);

            // Identify ocean-touching Voronoi vertices (triangles with at least 1 ocean cell)
            var triIsOcean = new bool[numTris];
            var triElev = new float[numTris];
            var triRain = new float[numTris];

            for (int t = 0; t < numTris; t++)
            {
                int b = t * 3;
                int c0 = mesh.Triangles[b];
                int c1 = mesh.Triangles[b + 1];
                int c2 = mesh.Triangles[b + 2];

                bool land0 = data.CellIsLand[c0];
                bool land1 = data.CellIsLand[c1];
                bool land2 = data.CellIsLand[c2];

                float eAvg = (data.CellElevation[c0] + data.CellElevation[c1] + data.CellElevation[c2]) / 3f;
                data.TriangleElevation[t] = eAvg;
                triElev[t] = eAvg;

                if (!land0 || !land1 || !land2)
                {
                    triIsOcean[t] = true;
                    triRain[t] = 0f;
                }
                else
                {
                    triIsOcean[t] = false;
                    float lakeBonus = (data.CellIsLake[c0] || data.CellIsLake[c1] || data.CellIsLake[c2]) ? 0.55f : 0f;
                    float avgRain = (data.CellRainfall[c0] + data.CellRainfall[c1] + data.CellRainfall[c2]) / 3f;
                    // Snowmelt from modern glaciers feeds headwater rivers (Himalayas / Alps / Rockies!)
                    float melt = (data.CellModernIce[c0] + data.CellModernIce[c1] + data.CellModernIce[c2]) * 0.12f;
                    triRain[t] = Math.Max(0.02f, avgRain * 1.4f + lakeBonus + melt);
                }
            }

            // Priority-Flood on the Voronoi vertex graph (degree <= 3 per triangle -> very fast!)
            var visited = new bool[numTris];
            var filled = new float[numTris];
            var downTri = new int[numTris];
            var downEdge = new int[numTris];
            var order = new int[numTris];
            int orderCount = 0;

            for (int t = 0; t < numTris; t++)
            {
                downTri[t] = -1;
                downEdge[t] = -1;
            }

            var heap = new MinFloatIntHeap(numTris);
            for (int t = 0; t < numTris; t++)
            {
                if (!triIsOcean[t]) continue;
                visited[t] = true;
                filled[t] = Math.Min(0f, triElev[t]);
                heap.Push(t, filled[t]);
            }

            while (heap.Count > 0)
            {
                heap.Pop(out int t, out float curElev);
                if (!triIsOcean[t])
                    order[orderCount++] = t;

                int baseHe = t * 3;
                for (int k = 0; k < 3; k++)
                {
                    int he = baseHe + k;
                    int twin = mesh.HalfEdges[he];
                    if (twin < 0) continue;

                    int nbTri = twin / 3;
                    if (visited[nbTri]) continue;
                    visited[nbTri] = true;

                    float nbElev = triElev[nbTri];
                    float fElev = Math.Max(nbElev, curElev + 1e-5f);
                    filled[nbTri] = fElev;
                    downTri[nbTri] = t;
                    downEdge[nbTri] = mesh.EdgeOfHalfEdge(he);
                    heap.Push(nbTri, fElev);
                }
            }

            // Scale major & minor river thresholds cleanly with cell density so 10k, 50k, and 100k maps
            // have legible zoomed-out major rivers AND rich zoom-in tributary creek networks
            float densityScale = (float)Math.Sqrt(mesh.NumCells / 10000.0);
            float rainDial = 0.45f + Clamp01(data.Config.RainfallIntensity) * 0.90f;
            float majorThreshold = Math.Max(4.5f, (11.5f * densityScale) / rainDial);
            float midThreshold = Math.Max(2.2f, majorThreshold * 0.48f);
            float minorThreshold = Math.Max(1.25f, majorThreshold * 0.24f);

            // Accumulate Voronoi-vertex discharge AND true Strahler stream order in upstream -> mouth order
            var triFlux = new float[numTris];
            for (int i = 0; i < orderCount; i++)
            {
                int t = order[i];
                triFlux[t] = triRain[t];
            }

            var maxInOrder = new byte[numTris];
            var maxInCount = new byte[numTris];
            var rawEdgeFlux = new float[numEdges];
            var rawEdgeOrder = new byte[numEdges];

            for (int i = orderCount - 1; i >= 0; i--)
            {
                int t = order[i];
                float f = triFlux[t];
                int dTri = downTri[t];
                int dEdge = downEdge[t];

                byte streamOrder = 0;
                if (f >= minorThreshold)
                {
                    if (maxInCount[t] == 0) streamOrder = 1;
                    else if (maxInCount[t] >= 2) streamOrder = (byte)Math.Min(6, maxInOrder[t] + 1);
                    else streamOrder = maxInOrder[t];

                    if (dTri >= 0 && !triIsOcean[dTri])
                    {
                        if (streamOrder > maxInOrder[dTri])
                        {
                            maxInOrder[dTri] = streamOrder;
                            maxInCount[dTri] = 1;
                        }
                        else if (streamOrder == maxInOrder[dTri] && maxInCount[dTri] < 255)
                        {
                            maxInCount[dTri]++;
                        }
                    }
                }

                if (dEdge >= 0)
                {
                    rawEdgeFlux[dEdge] += f;
                    if (streamOrder > rawEdgeOrder[dEdge]) rawEdgeOrder[dEdge] = streamOrder;
                }
                if (dTri >= 0 && !triIsOcean[dTri])
                {
                    triFlux[dTri] += f;
                }
            }

            int riverEdges = 0;
            int majorEdges = 0;
            int minorEdges = 0;
            float visibleMaxFlux = 0f;

            for (int e = 0; e < numEdges; e++)
            {
                float f = rawEdgeFlux[e];
                if (f < minorThreshold) continue;

                // Keep Priority-Flood discharge flowing through lakes to their spillway outlet,
                // but never draw river channels across a lake interior, lake rim, or ocean cell:
                // inflow & outflow land-land edges still terminate pixel-perfectly on the lake shoreline vertex!
                mesh.GetEdgeCells(e, out int cA, out int cB);
                if (data.CellIsLake[cA] || data.CellIsLake[cB] || !data.CellIsLand[cA] || !data.CellIsLand[cB])
                    continue;

                byte ord = rawEdgeOrder[e];
                if (ord == 0) ord = 1;

                // Harmonize Strahler order with discharge tier so zoom-LOD visibility is always crisp & consistent:
                // Order 1 = headwater creek, Order 2 = medium tributary, Order 3+ = major river
                if (f >= majorThreshold * 7.0f) ord = Math.Max(ord, (byte)5);
                else if (f >= majorThreshold * 2.8f) ord = Math.Max(ord, (byte)4);
                else if (f >= majorThreshold) ord = Math.Max(ord, (byte)3);
                else if (f >= midThreshold) ord = (byte)Math.Min(2, Math.Max((int)ord, 2));
                else ord = 1;

                data.EdgeRiverFlux[e] = f;
                data.EdgeRiverOrder[e] = ord;
                if (f > visibleMaxFlux) visibleMaxFlux = f;
                riverEdges++;
                if (ord >= 3) majorEdges++;
                else minorEdges++;
            }

            // Braided River Deltas: where a major river hits a flat low coast, split 1-2 distributary mouths
            // and seed lush coastal alluvial delta wetlands!
            int deltaMouths = 0;
            float deltaMinFlux = majorThreshold * 1.45f;
            for (int i = 0; i < orderCount; i++)
            {
                int t = order[i];
                int dTri = downTri[t];
                if (dTri < 0 || !triIsOcean[dTri]) continue;
                if (triFlux[t] < deltaMinFlux || triElev[t] >= 0.16f) continue;

                int mainEdge = downEdge[t];
                if (mainEdge < 0 || data.EdgeRiverFlux[mainEdge] <= 0f) continue;

                // Boost wetland saturation on the flat delta fan cells around the river mouth
                mesh.GetTriangleCells(t, out int tc0, out int tc1, out int tc2);
                SeedDeltaWetland(data, tc0, 0.72f);
                SeedDeltaWetland(data, tc1, 0.72f);
                SeedDeltaWetland(data, tc2, 0.72f);

                int branchesAdded = 0;
                int baseHe = t * 3;
                for (int k = 0; k < 3 && branchesAdded < 2; k++)
                {
                    int he = baseHe + k;
                    int twin = mesh.HalfEdges[he];
                    if (twin < 0) continue;

                    int nbTri = twin / 3;
                    if (nbTri == dTri) continue;

                    int eId = mesh.EdgeOfHalfEdge(he);
                    if (data.EdgeRiverFlux[eId] > 0f) continue;

                    mesh.GetEdgeCells(eId, out int cA, out int cB);
                    if (!data.CellIsLand[cA] || !data.CellIsLand[cB] || data.CellIsLake[cA] || data.CellIsLake[cB])
                        continue;

                    // Case A: direct alternate ocean mouth touching vertex t
                    if (triIsOcean[nbTri])
                    {
                        float distFlux = triFlux[t] * 0.38f;
                        data.EdgeRiverFlux[eId] = distFlux;
                        data.EdgeRiverOrder[eId] = 3;
                        riverEdges++;
                        majorEdges++;
                        branchesAdded++;
                        SeedDeltaWetland(data, cA, 0.65f);
                        SeedDeltaWetland(data, cB, 0.65f);
                    }
                    else if (triElev[nbTri] < 0.14f)
                    {
                        // Case B: 2-edge braided distributary branching out to a neighboring coastal ocean vertex
                        int nbBase = nbTri * 3;
                        for (int j = 0; j < 3; j++)
                        {
                            int he2 = nbBase + j;
                            int twin2 = mesh.HalfEdges[he2];
                            if (twin2 < 0) continue;
                            int nbTri2 = twin2 / 3;
                            if (!triIsOcean[nbTri2] || nbTri2 == dTri) continue;

                            int eId2 = mesh.EdgeOfHalfEdge(he2);
                            if (data.EdgeRiverFlux[eId2] > 0f) continue;
                            mesh.GetEdgeCells(eId2, out int dA, out int dB);
                            if (!data.CellIsLand[dA] || !data.CellIsLand[dB] || data.CellIsLake[dA] || data.CellIsLake[dB])
                                continue;

                            float distFlux = triFlux[t] * 0.34f;
                            data.EdgeRiverFlux[eId] = distFlux;
                            data.EdgeRiverOrder[eId] = 3;
                            data.EdgeRiverFlux[eId2] = distFlux;
                            data.EdgeRiverOrder[eId2] = 3;
                            riverEdges += 2;
                            majorEdges += 2;
                            branchesAdded++;
                            SeedDeltaWetland(data, dA, 0.62f);
                            SeedDeltaWetland(data, dB, 0.62f);
                            break;
                        }
                    }
                }

                if (branchesAdded > 0)
                    deltaMouths++;
            }

            data.NumRiverEdges = riverEdges;
            data.NumMajorRiverEdges = majorEdges;
            data.NumMinorRiverEdges = minorEdges;
            data.NumDeltaMouths = deltaMouths;
            data.MaxRiverFlux = visibleMaxFlux;
        }

        private static void SeedDeltaWetland(WorldMapData data, int cellId, float amount)
        {
            if (cellId < 0 || cellId >= data.NumCells) return;
            if (!data.CellIsLand[cellId] || data.CellIsLake[cellId] || data.CellModernIce[cellId] >= 0.30f) return;
            if (data.CellElevation[cellId] > 0.18f) return;
            if (amount > data.CellWetlandIntensity[cellId])
                data.CellWetlandIntensity[cellId] = amount;
        }

        private static void ClassifyBiomes(WorldMapData data)
        {
            int numCells = data.NumCells;
            for (int c = 0; c < numCells; c++)
            {
                if (!data.CellIsLand[c])
                {
                    data.CellBiomeId[c] = (byte)BiomeType.Ocean;
                    continue;
                }

                if (data.CellIsLake[c])
                {
                    data.CellBiomeId[c] = (byte)BiomeType.Lake;
                    continue;
                }

                float t = data.CellTemperature[c];
                float m = data.CellMoisture[c];
                float e = data.CellElevation[c];

                if (data.CellModernIce[c] >= 0.35f)
                {
                    data.CellBiomeId[c] = (byte)BiomeType.IceCap;
                }
                else if (e >= 0.68f)
                {
                    data.CellBiomeId[c] = (byte)BiomeType.AlpineMountain;
                }
                else if (data.CellWetlandIntensity[c] >= 0.56f && e < 0.18f && t >= 0.22f)
                {
                    data.CellBiomeId[c] = (byte)BiomeType.Wetland;
                }
                else if (t < 0.25f)
                {
                    data.CellBiomeId[c] = m < 0.26f ? (byte)BiomeType.ColdSteppe : (byte)BiomeType.Tundra;
                }
                else if (t < 0.44f)
                {
                    if (m < 0.26f) data.CellBiomeId[c] = (byte)BiomeType.ColdSteppe;
                    else if (m < 0.42f) data.CellBiomeId[c] = (byte)BiomeType.TemperateGrassland;
                    else data.CellBiomeId[c] = (byte)BiomeType.BorealForest;
                }
                else if (t < 0.69f)
                {
                    if (m < 0.23f) data.CellBiomeId[c] = (byte)BiomeType.Desert;
                    else if (m < 0.40f) data.CellBiomeId[c] = (byte)BiomeType.TemperateGrassland;
                    else if (m < 0.50f && t > 0.55f) data.CellBiomeId[c] = (byte)BiomeType.Mediterranean;
                    else if (m < 0.74f) data.CellBiomeId[c] = (byte)BiomeType.TemperateForest;
                    else data.CellBiomeId[c] = (byte)BiomeType.TemperateRainforest;
                }
                else
                {
                    if (m < 0.27f) data.CellBiomeId[c] = (byte)BiomeType.Desert;
                    else if (m < 0.48f) data.CellBiomeId[c] = (byte)BiomeType.Savanna;
                    else if (m < 0.68f) data.CellBiomeId[c] = (byte)BiomeType.TropicalDryForest;
                    else data.CellBiomeId[c] = (byte)BiomeType.TropicalRainforest;
                }
            }
        }

        #endregion

        #region Priority-Flood Helpers (O(N log N))

        private static int RunCellPriorityFlood(
            DualMesh.DualMesh mesh,
            bool[] isLand,
            float[] elev,
            float[] filledElev,
            int[] downstream,
            int[] landOrder)
        {
            int numCells = mesh.NumCells;
            var visited = new bool[numCells];
            var heap = new MinFloatIntHeap(numCells);
            Span<int> neighbors = stackalloc int[64];

            for (int c = 0; c < numCells; c++)
            {
                downstream[c] = -1;
                if (!isLand[c])
                {
                    visited[c] = true;
                    filledElev[c] = Math.Min(0f, elev[c]);
                    heap.Push(c, filledElev[c]);
                }
            }

            // Fallback if a custom preset has 100% land: seed lowest map-boundary cell
            if (heap.Count == 0 && numCells > 0)
            {
                int lowest = 0;
                for (int c = 1; c < numCells; c++)
                {
                    if (elev[c] < elev[lowest]) lowest = c;
                }
                visited[lowest] = true;
                filledElev[lowest] = elev[lowest];
                heap.Push(lowest, filledElev[lowest]);
            }

            int orderCount = 0;
            while (heap.Count > 0)
            {
                heap.Pop(out int c, out float curElev);
                if (isLand[c])
                    landOrder[orderCount++] = c;

                int nCount = mesh.GetCellNeighbors(c, neighbors);
                int limit = Math.Min(nCount, neighbors.Length);
                for (int i = 0; i < limit; i++)
                {
                    int nb = neighbors[i];
                    if (visited[nb]) continue;
                    visited[nb] = true;

                    float nbElev = elev[nb];
                    float fElev = Math.Max(nbElev, curElev + 1e-5f);
                    filledElev[nb] = fElev;
                    downstream[nb] = c;
                    heap.Push(nb, fElev);
                }
            }

            return orderCount;
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

        private sealed class MinFloatIntHeap
        {
            private int[] _ids;
            private float[] _keys;
            public int Count { get; private set; }

            public MinFloatIntHeap(int capacity)
            {
                int cap = Math.Max(16, capacity);
                _ids = new int[cap];
                _keys = new float[cap];
            }

            public void Push(int id, float key)
            {
                if (Count == _ids.Length)
                {
                    int newCap = _ids.Length * 2;
                    Array.Resize(ref _ids, newCap);
                    Array.Resize(ref _keys, newCap);
                }
                int i = Count++;
                _ids[i] = id;
                _keys[i] = key;
                while (i > 0)
                {
                    int p = (i - 1) >> 1;
                    if (_keys[p] <= _keys[i]) break;
                    Swap(i, p);
                    i = p;
                }
            }

            public void Pop(out int id, out float key)
            {
                id = _ids[0];
                key = _keys[0];
                int last = --Count;
                if (last > 0)
                {
                    _ids[0] = _ids[last];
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

            private void Swap(int a, int b)
            {
                int ti = _ids[a]; _ids[a] = _ids[b]; _ids[b] = ti;
                float tk = _keys[a]; _keys[a] = _keys[b]; _keys[b] = tk;
            }
        }

        #endregion
    }
}
