using System;
using ProceduralWorldGen.DualMesh;

namespace ProceduralWorldGen.Simulation
{
    /// <summary>
    /// Smoothly resampled regional patch extracted from the global spherical <see cref="DualMesh"/>
    /// via distortion-free local Lambert Azimuthal Equal-Area re-projection (works identically at the
    /// Equator and directly over the North/South Poles).
    /// Feeds both the 2D Flat Regional Map view and the 3D Eroded Terrain Preview (Runevision filter).
    /// </summary>
    public sealed class RegionalHeightfieldData
    {
        public int Resolution { get; }
        public int CenterCellId { get; }
        public double CenterLonDeg { get; }
        public double CenterLatDeg { get; }
        public float AngularRadiusDeg { get; }
        public MapProjection.LocalTangentFrame Frame { get; }
        public double HalfExtent { get; }

        /// <summary>Continuous barycentric elevation in [-1..+1] (sea level = 0), length = Resolution * Resolution.</summary>
        public float[] Height { get; }

        /// <summary>Smoothed continuous elevation used for clean macro slope gradients in Runevision's erosion filter.</summary>
        public float[] SmoothHeight { get; }

        /// <summary>Rasterized Voronoi river &amp; lake mask in [0..1] (0 = dry, 1 = major river/lake).</summary>
        public float[] RiverMask { get; }

        /// <summary>Continuous moisture [0..1] for lush valley vegetation vs arid desert shading.</summary>
        public float[] Moisture { get; }

        /// <summary>Continuous temperature [0..1] (0 = freezing/glacial, 1 = tropical).</summary>
        public float[] Temperature { get; }

        /// <summary>Continuous snow / ice cover [0..1] (combining polar ice sheets and high alpine snowline).</summary>
        public float[] SnowCover { get; }

        /// <summary>Continuous wetland / marsh saturation [0..1] for floodplain deltas and bogs.</summary>
        public float[] Wetland { get; }

        /// <summary>Nearest DualMesh cell ID at each pixel (for clicking/picking &amp; categorical layer lookup).</summary>
        public int[] NearestCellId { get; }

        public RegionalHeightfieldData(
            int resolution,
            int centerCellId,
            double centerLonDeg,
            double centerLatDeg,
            float angularRadiusDeg,
            MapProjection.LocalTangentFrame frame,
            double halfExtent)
        {
            Resolution = resolution;
            CenterCellId = centerCellId;
            CenterLonDeg = centerLonDeg;
            CenterLatDeg = centerLatDeg;
            AngularRadiusDeg = angularRadiusDeg;
            Frame = frame;
            HalfExtent = halfExtent;

            int count = resolution * resolution;
            Height = new float[count];
            SmoothHeight = new float[count];
            RiverMask = new float[count];
            Moisture = new float[count];
            Temperature = new float[count];
            SnowCover = new float[count];
            Wetland = new float[count];
            NearestCellId = new int[count];
        }
    }

    public static class RegionalHeightfieldSampler
    {
        /// <summary>
        /// Samples a square distortion-free Lambert Azimuthal patch centered on <paramref name="centerCellId"/>.
        /// Uses smooth barycentric interpolation across the enclosing Delaunay triangle (no hexagonal stair-stepping),
        /// rasterizes Voronoi river channels, and prepares a silky-smooth macro elevation field for GPU erosion filtering.
        /// </summary>
        public static RegionalHeightfieldData SampleRegion(
            WorldMapData data,
            int centerCellId,
            float angularRadiusDeg = 18f,
            int resolution = 256)
        {
            if (data == null || data.Mesh == null)
                throw new ArgumentNullException(nameof(data));

            DualMesh.DualMesh mesh = data.Mesh;
            int numCells = mesh.NumCells;
            centerCellId = Math.Max(0, Math.Min(numCells - 1, centerCellId));
            angularRadiusDeg = Math.Max(4f, Math.Min(65f, angularRadiusDeg));
            resolution = Math.Max(64, Math.Min(512, resolution));

            Point3D centerUnit;
            if (mesh.IsSpherical && mesh.CellSites3D != null)
            {
                centerUnit = mesh.CellSites3D[centerCellId];
            }
            else
            {
                Point2D cp = mesh.CellSites[centerCellId];
                MapProjection.MapToSphere(cp.X, cp.Y, mesh.WorldWidth, mesh.WorldHeight, 1.0, out double sx, out double sy, out double sz);
                centerUnit = new Point3D(sx, sy, sz);
            }

            Point2D centerMap = mesh.CellSites[centerCellId];
            MapProjection.MapToLonLat(centerMap.X, centerMap.Y, mesh.WorldWidth, mesh.WorldHeight, out double cLon, out double cLat);
            var frame = MapProjection.BuildLocalTangentFrame(centerUnit);

            double radiusRad = angularRadiusDeg * (Math.PI / 180.0);
            double halfExtent = 2.0 * Math.Sin(radiusRad * 0.5);

            var patch = new RegionalHeightfieldData(
                resolution,
                centerCellId,
                cLon * (180.0 / Math.PI),
                cLat * (180.0 / Math.PI),
                angularRadiusDeg,
                frame,
                halfExtent);

            bool spherical = mesh.IsSpherical && mesh.CellSites3D != null;
            Span<int> triBuf = stackalloc int[64];

            int hintCell = centerCellId;
            double invDenom = 1.0 / (resolution - 1);

            for (int iy = 0; iy < resolution; iy++)
            {
                double v = iy * invDenom;
                double ly = (v * 2.0 - 1.0) * halfExtent;
                int rowHint = hintCell;

                for (int ix = 0; ix < resolution; ix++)
                {
                    double u = ix * invDenom;
                    double lx = (u * 2.0 - 1.0) * halfExtent;
                    int idx = iy * resolution + ix;

                    MapProjection.LocalLambertAzimuthalToSphere(lx, ly, frame, out Point3D pUnit);
                    Point2D mapPt = MapProjection.SphereToMap(pUnit.X, pUnit.Y, pUnit.Z, mesh.WorldWidth, mesh.WorldHeight);
                    int nearest = mesh.FindNearestCell(mapPt, rowHint);
                    rowHint = nearest;
                    if (ix == 0) hintCell = nearest;

                    patch.NearestCellId[idx] = nearest;

                    // Locate enclosing Delaunay triangle around 'nearest' in local tangent-plane space for smooth barycentric interpolation
                    int tc = mesh.GetCellTriangles(nearest, triBuf);
                    int tLim = Math.Min(tc, triBuf.Length);

                    int bestA = nearest, bestB = nearest, bestC = nearest;
                    float wA = 1f, wB = 0f, wC = 0f;
                    bool foundTri = false;

                    for (int k = 0; k < tLim; k++)
                    {
                        int t = triBuf[k];
                        mesh.GetTriangleCells(t, out int a, out int b, out int c);

                        Point3D pa = GetCellUnit3D(mesh, a, spherical);
                        Point3D pb = GetCellUnit3D(mesh, b, spherical);
                        Point3D pc = GetCellUnit3D(mesh, c, spherical);

                        if (!MapProjection.SphereToLocalLambertAzimuthal(pa, frame, out double ax, out double ay)) continue;
                        if (!MapProjection.SphereToLocalLambertAzimuthal(pb, frame, out double bx, out double by)) continue;
                        if (!MapProjection.SphereToLocalLambertAzimuthal(pc, frame, out double cx, out double cy)) continue;

                        if (TryBarycentric(lx, ly, ax, ay, bx, by, cx, cy, out double wa, out double wb, out double wc))
                        {
                            bestA = a; bestB = b; bestC = c;
                            wA = (float)wa; wB = (float)wb; wC = (float)wc;
                            foundTri = true;
                            break;
                        }
                    }

                    if (!foundTri)
                    {
                        // Smooth inverse-distance fallback around 'nearest'
                        bestA = nearest;
                        wA = 1f; wB = 0f; wC = 0f;
                    }

                    float h = wA * data.CellElevation[bestA] + wB * data.CellElevation[bestB] + wC * data.CellElevation[bestC];
                    float moist = wA * data.CellMoisture[bestA] + wB * data.CellMoisture[bestB] + wC * data.CellMoisture[bestC];
                    float temp = wA * data.CellTemperature[bestA] + wB * data.CellTemperature[bestB] + wC * data.CellTemperature[bestC];
                    float ice = wA * data.CellModernIce[bestA] + wB * data.CellModernIce[bestB] + wC * data.CellModernIce[bestC];
                    float wet = data.CellWetlandIntensity != null
                        ? (wA * data.CellWetlandIntensity[bestA] + wB * data.CellWetlandIntensity[bestB] + wC * data.CellWetlandIntensity[bestC])
                        : 0f;

                    // Mark lakes cleanly in RiverMask
                    float lakeVal = (data.CellIsLake[bestA] ? wA : 0f) +
                                    (data.CellIsLake[bestB] ? wB : 0f) +
                                    (data.CellIsLake[bestC] ? wC : 0f);

                    // Alpine snow cover rises smoothly with altitude and polar cold
                    float snow = ice;
                    if (h > 0.02f)
                    {
                        float snowLine = 0.42f + temp * 0.42f;
                        float altSnow = Clamp01((h - snowLine) / 0.16f);
                        if (altSnow > snow) snow = altSnow;
                    }

                    patch.Height[idx] = h;
                    patch.Moisture[idx] = Clamp01(moist);
                    patch.Temperature[idx] = Clamp01(temp);
                    patch.SnowCover[idx] = Clamp01(snow);
                    patch.Wetland[idx] = Clamp01(wet);
                    patch.RiverMask[idx] = Clamp01(lakeVal * 1.25f);
                }
            }

            // Rasterize Voronoi river channels onto patch.RiverMask (with gentle valley carving into Height!)
            RasterizeRiversOntoPatch(data, patch, frame, halfExtent, spherical);

            // Build silky-smooth macro heightfield (2 separable 3x3 Gaussian passes) so Runevision's
            // slope-aligned erosion filter gets clean, artifact-free macro derivatives even on coarse cells
            ComputeSmoothHeightfield(patch.Height, patch.SmoothHeight, resolution, passes: 3);

            return patch;
        }

        private static void RasterizeRiversOntoPatch(
            WorldMapData data,
            RegionalHeightfieldData patch,
            in MapProjection.LocalTangentFrame frame,
            double halfExtent,
            bool spherical)
        {
            DualMesh.DualMesh mesh = data.Mesh;
            int res = patch.Resolution;
            float maxFlux = Math.Max(1f, data.MaxRiverFlux);
            double maxDotBound = Math.Cos(Math.Min(Math.PI * 0.9, (patch.AngularRadiusDeg * 1.55) * (Math.PI / 180.0)));
            double invSpan = 0.5 / Math.Max(1e-6, halfExtent);

            for (int e = 0; e < mesh.NumEdges; e++)
            {
                float flux = data.EdgeRiverFlux[e];
                if (flux <= 0.01f) continue;

                mesh.GetEdgeTriangles(e, out int tA, out int tB);
                if (tA < 0 || tB < 0) continue;

                Point3D pA = GetTriUnit3D(mesh, tA, spherical);
                double dotA = pA.X * frame.Center.X + pA.Y * frame.Center.Y + pA.Z * frame.Center.Z;
                if (dotA < maxDotBound) continue;

                Point3D pB = GetTriUnit3D(mesh, tB, spherical);
                if (!MapProjection.SphereToLocalLambertAzimuthal(pA, frame, out double ax, out double ay)) continue;
                if (!MapProjection.SphereToLocalLambertAzimuthal(pB, frame, out double bx, out double by)) continue;

                double u0 = ax * invSpan + 0.5;
                double v0 = ay * invSpan + 0.5;
                double u1 = bx * invSpan + 0.5;
                double v1 = by * invSpan + 0.5;

                if ((u0 < -0.05 && u1 < -0.05) || (u0 > 1.05 && u1 > 1.05) ||
                    (v0 < -0.05 && v1 < -0.05) || (v0 > 1.05 && v1 > 1.05))
                    continue;

                float normFlux = (float)(Math.Log(1.0 + flux) / Math.Log(1.0 + maxFlux));
                byte order = data.EdgeRiverOrder != null ? data.EdgeRiverOrder[e] : (byte)2;
                float intensity = Clamp01(0.35f + normFlux * 0.65f);
                // Crisp narrow water channel sitting cleanly inside a broader gently-incised river valley
                float waterRadiusPx = order >= 4 ? 1.65f : (order == 3 ? 1.25f : (order == 2 ? 0.90f : 0.65f));
                float valleyRadiusPx = waterRadiusPx * 3.0f + 1.2f;

                double px0 = u0 * (res - 1);
                double py0 = v0 * (res - 1);
                double px1 = u1 * (res - 1);
                double py1 = v1 * (res - 1);

                double segLen = Math.Sqrt((px1 - px0) * (px1 - px0) + (py1 - py0) * (py1 - py0));
                int steps = Math.Max(1, (int)Math.Ceiling(segLen * 1.5));
                int rCeil = (int)Math.Ceiling(valleyRadiusPx);

                for (int s = 0; s <= steps; s++)
                {
                    double t = (double)s / steps;
                    double cx = px0 + (px1 - px0) * t;
                    double cy = py0 + (py1 - py0) * t;

                    int minX = Math.Max(0, (int)Math.Floor(cx) - rCeil);
                    int maxX = Math.Min(res - 1, (int)Math.Ceiling(cx) + rCeil);
                    int minY = Math.Max(0, (int)Math.Floor(cy) - rCeil);
                    int maxY = Math.Min(res - 1, (int)Math.Ceiling(cy) + rCeil);

                    for (int y = minY; y <= maxY; y++)
                    {
                        double dy = y - cy;
                        for (int x = minX; x <= maxX; x++)
                        {
                            double dx = x - cx;
                            float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                            if (dist > valleyRadiusPx) continue;

                            int idx = y * res + x;
                            float vw = 1.0f - (dist / Math.Max(0.5f, valleyRadiusPx));
                            vw = vw * vw * (3f - 2f * vw);

                            // Gently incise a real U/V valley trough so rivers sit at valley bottoms instead of tilted hillsides
                            if (patch.Height[idx] > 0.015f)
                            {
                                float carve = vw * (0.024f + 0.032f * intensity);
                                patch.Height[idx] = Math.Max(0.008f, patch.Height[idx] - carve);
                            }

                            if (dist <= waterRadiusPx)
                            {
                                float w = 1.0f - (dist / Math.Max(0.25f, waterRadiusPx));
                                w = w * w * (3f - 2f * w);
                                float rv = w * intensity;
                                if (rv > patch.RiverMask[idx])
                                    patch.RiverMask[idx] = rv;
                            }
                        }
                    }
                }
            }
        }

        private static void ComputeSmoothHeightfield(float[] src, float[] dst, int res, int passes)
        {
            var tmp = new float[src.Length];
            Array.Copy(src, dst, src.Length);

            for (int p = 0; p < passes; p++)
            {
                // Horizontal 3-tap [0.25, 0.5, 0.25]
                for (int y = 0; y < res; y++)
                {
                    int row = y * res;
                    for (int x = 0; x < res; x++)
                    {
                        int xm = x > 0 ? x - 1 : 0;
                        int xp = x < res - 1 ? x + 1 : res - 1;
                        tmp[row + x] = 0.25f * dst[row + xm] + 0.50f * dst[row + x] + 0.25f * dst[row + xp];
                    }
                }
                // Vertical 3-tap [0.25, 0.5, 0.25]
                for (int y = 0; y < res; y++)
                {
                    int ym = (y > 0 ? y - 1 : 0) * res;
                    int yc = y * res;
                    int yp = (y < res - 1 ? y + 1 : res - 1) * res;
                    for (int x = 0; x < res; x++)
                    {
                        dst[yc + x] = 0.25f * tmp[ym + x] + 0.50f * tmp[yc + x] + 0.25f * tmp[yp + x];
                    }
                }
            }
        }

        private static bool TryBarycentric(
            double px, double py,
            double ax, double ay,
            double bx, double by,
            double cx, double cy,
            out double wa, out double wb, out double wc)
        {
            double v0x = bx - ax, v0y = by - ay;
            double v1x = cx - ax, v1y = cy - ay;
            double v2x = px - ax, v2y = py - ay;

            double denom = v0x * v1y - v1x * v0y;
            if (Math.Abs(denom) < 1e-12)
            {
                wa = wb = wc = 0.0;
                return false;
            }
            double invD = 1.0 / denom;
            wb = (v2x * v1y - v1x * v2y) * invD;
            wc = (v0x * v2y - v2x * v0y) * invD;
            wa = 1.0 - wb - wc;

            const double eps = -1e-4;
            if (wa >= eps && wb >= eps && wc >= eps)
            {
                wa = Math.Max(0.0, wa);
                wb = Math.Max(0.0, wb);
                wc = Math.Max(0.0, wc);
                double sum = wa + wb + wc;
                if (sum > 1e-12)
                {
                    wa /= sum; wb /= sum; wc /= sum;
                }
                return true;
            }
            return false;
        }

        private static Point3D GetCellUnit3D(DualMesh.DualMesh mesh, int cellId, bool spherical)
        {
            if (spherical) return mesh.CellSites3D[cellId];
            Point2D p = mesh.CellSites[cellId];
            MapProjection.MapToSphere(p.X, p.Y, mesh.WorldWidth, mesh.WorldHeight, 1.0, out double sx, out double sy, out double sz);
            return new Point3D(sx, sy, sz);
        }

        private static Point3D GetTriUnit3D(DualMesh.DualMesh mesh, int triId, bool spherical)
        {
            if (spherical && mesh.TriangleCentroids3D != null) return mesh.TriangleCentroids3D[triId];
            Point2D p = mesh.TriangleCentroids[triId];
            MapProjection.MapToSphere(p.X, p.Y, mesh.WorldWidth, mesh.WorldHeight, 1.0, out double sx, out double sy, out double sz);
            return new Point3D(sx, sy, sz);
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
