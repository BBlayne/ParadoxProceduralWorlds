using System;

namespace ProceduralWorldGen.DualMesh
{
    public enum MapProjectionMode
    {
        Equirectangular = 0,
        EqualEarth = 1,
        GoodeHomolosine = 2,
        Globe3D = 3
    }

    /// <summary>
    /// Engine-agnostic forward and inverse cartographic projections mapping canonical dual-mesh
    /// world coordinates [0..WorldWidth, 0..WorldHeight] (longitude [-pi..+pi], latitude [-pi/2..+pi/2])
    /// onto:
    /// - Equirectangular 2D (cylindrical)
    /// - Equal Earth 2D (Šavrič et al. 2018 continuous equal-area pseudocylindrical)
    /// - Goode Homolosine 2D (interrupted equal-area Sinusoidal + Mollweide preserving continent shapes)
    /// - 3D Sphere / Interactive Globe (North = +Y, East = +X, Prime Meridian facing -Z)
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class MapProjection
    {
        // Equal Earth (Šavrič et al., 2018) constants
        private const double EE_A1 = 1.340264;
        private const double EE_A2 = -0.081106;
        private const double EE_A3 = 0.000893;
        private const double EE_A4 = 0.003796;
        private const double EE_M = 0.86602540378443864676; // sqrt(3) / 2
        private const double EE_MAX_THETA = 1.04719755119659774615; // asin(sqrt(3)/2) = pi/3
        private const double EE_MAX_X = 2.704282361630106; // (2*sqrt(3)*pi) / (3*A1)
        private const double EE_MAX_Y = 1.3173627591574;   // EE_Y(pi/3)

        // Goode Homolosine (Sinusoidal |lat| <= 40°44'11.8", Mollweide above)
        private const double GH_LAT_JOIN = 0.710987989993; // 40°44'11.8" in rad
        private const double GH_DY = 0.0528035274542;      // vertical offset aligning Mollweide & Sinusoidal
        private const double GH_SQRT2 = 1.4142135623730950488;
        private const double GH_MAX_X = Math.PI;
        private const double GH_MAX_Y = GH_SQRT2 - GH_DY;  // ~1.36141

        private const double DegToRad = Math.PI / 180.0;

        // Standard Goode Homolosine interrupted ocean lobes:
        // North (lat >= 0): 2 lobes split at -40° (Atlantic)
        // South (lat <  0): 4 lobes split at -100°, -20°, +80° (Pacific, Atlantic, Indian)
        private static readonly double[] GoodeNorthBreaks = { -Math.PI, -40.0 * DegToRad, Math.PI };
        private static readonly double[] GoodeNorthCM = { -100.0 * DegToRad, 30.0 * DegToRad };

        private static readonly double[] GoodeSouthBreaks = { -Math.PI, -100.0 * DegToRad, -20.0 * DegToRad, 80.0 * DegToRad, Math.PI };
        private static readonly double[] GoodeSouthCM = { -160.0 * DegToRad, -60.0 * DegToRad, 20.0 * DegToRad, 140.0 * DegToRad };

        public static void MapToLonLat(double x, double y, double worldW, double worldH, out double lon, out double lat)
        {
            double u = worldW > 0.0 ? (x / worldW) : 0.5;
            double v = worldH > 0.0 ? (y / worldH) : 0.5;
            lon = (u - 0.5) * (Math.PI * 2.0);
            lat = Clamp((v - 0.5) * Math.PI, -Math.PI * 0.4999, Math.PI * 0.4999);
        }

        public static void LonLatToMap(double lon, double lat, double worldW, double worldH, out double x, out double y)
        {
            double u = (lon / (Math.PI * 2.0)) + 0.5;
            double v = (lat / Math.PI) + 0.5;
            x = u * worldW;
            y = v * worldH;
        }

        /// <summary>
        /// Returns the Goode Homolosine lobe index (0..1 North, 2..5 South) for a canonical map point.
        /// Used to avoid connecting polygons or strokes across interrupted ocean cuts.
        /// </summary>
        public static int GetGoodeLobe(double x, double y, double worldW, double worldH)
        {
            MapToLonLat(x, y, worldW, worldH, out double lon, out double lat);
            return GetGoodeLobeFromLonLat(lon, lat);
        }

        public static int GetGoodeLobeFromLonLat(double lon, double lat)
        {
            if (lat >= 0.0)
            {
                return lon < GoodeNorthBreaks[1] ? 0 : 1;
            }
            if (lon < GoodeSouthBreaks[1]) return 2;
            if (lon < GoodeSouthBreaks[2]) return 3;
            if (lon < GoodeSouthBreaks[3]) return 4;
            return 5;
        }

        /// <summary>
        /// Projects canonical 2D map coordinates into projected 2D map coordinates inside [0..worldW, 0..worldH].
        /// </summary>
        public static Point2D Forward2D(double x, double y, double worldW, double worldH, MapProjectionMode mode)
        {
            switch (mode)
            {
                case MapProjectionMode.EqualEarth:
                    return ForwardEqualEarth(x, y, worldW, worldH);
                case MapProjectionMode.GoodeHomolosine:
                    return ForwardGoodeHomolosine(x, y, worldW, worldH);
                default:
                    return new Point2D(x, y);
            }
        }

        /// <summary>
        /// Inverse-projects a 2D projected map coordinate back into canonical map coordinates [0..worldW, 0..worldH].
        /// Returns false if the point lies outside the projected globe boundary or inside a Goode ocean interruption.
        /// </summary>
        public static bool Inverse2D(double px, double py, double worldW, double worldH, MapProjectionMode mode, out Point2D mapPos)
        {
            switch (mode)
            {
                case MapProjectionMode.EqualEarth:
                    return InverseEqualEarth(px, py, worldW, worldH, out mapPos);
                case MapProjectionMode.GoodeHomolosine:
                    return InverseGoodeHomolosine(px, py, worldW, worldH, out mapPos);
                default:
                    if (px < 0.0 || px > worldW || py < 0.0 || py > worldH)
                    {
                        mapPos = default;
                        return false;
                    }
                    mapPos = new Point2D(px, py);
                    return true;
            }
        }

        public static Point2D ForwardEqualEarth(double x, double y, double worldW, double worldH)
        {
            MapToLonLat(x, y, worldW, worldH, out double lon, out double lat);
            lon = Clamp(lon, -Math.PI, Math.PI);

            double sinTheta = Clamp(EE_M * Math.Sin(lat), -1.0, 1.0);
            double theta = Math.Asin(sinTheta);
            double t2 = theta * theta;
            double t6 = t2 * t2 * t2;

            double denom = 3.0 * (EE_A1 + 3.0 * EE_A2 * t2 + t6 * (7.0 * EE_A3 + 9.0 * EE_A4 * t2));
            double xRaw = (2.0 * Math.Sqrt(3.0) * lon * Math.Cos(theta)) / denom;
            double yRaw = theta * (EE_A1 + EE_A2 * t2 + t6 * (EE_A3 + EE_A4 * t2));

            GetEqualEarthScale(worldW, worldH, out double scale, out double cx, out double cy);
            return new Point2D(cx + xRaw * scale, cy + yRaw * scale);
        }

        public static bool InverseEqualEarth(double px, double py, double worldW, double worldH, out Point2D mapPos)
        {
            GetEqualEarthScale(worldW, worldH, out double scale, out double cx, out double cy);
            double xRaw = (px - cx) / scale;
            double yRaw = (py - cy) / scale;

            if (Math.Abs(yRaw) > EE_MAX_Y * 1.0001)
            {
                mapPos = default;
                return false;
            }

            double theta = Clamp(yRaw / EE_A1, -EE_MAX_THETA, EE_MAX_THETA);
            for (int iter = 0; iter < 8; iter++)
            {
                double t2 = theta * theta;
                double t6 = t2 * t2 * t2;
                double f = theta * (EE_A1 + EE_A2 * t2 + t6 * (EE_A3 + EE_A4 * t2)) - yRaw;
                double df = EE_A1 + 3.0 * EE_A2 * t2 + t6 * (7.0 * EE_A3 + 9.0 * EE_A4 * t2);
                double delta = f / df;
                theta = Clamp(theta - delta, -EE_MAX_THETA, EE_MAX_THETA);
                if (Math.Abs(delta) < 1e-11) break;
            }

            double t2Final = theta * theta;
            double t6Final = t2Final * t2Final * t2Final;
            double dfFinal = EE_A1 + 3.0 * EE_A2 * t2Final + t6Final * (7.0 * EE_A3 + 9.0 * EE_A4 * t2Final);
            double cosTheta = Math.Cos(theta);
            if (cosTheta < 1e-8)
            {
                mapPos = default;
                return false;
            }

            double lon = (3.0 * xRaw * dfFinal) / (2.0 * Math.Sqrt(3.0) * cosTheta);
            if (Math.Abs(lon) > Math.PI * 1.0005)
            {
                mapPos = default;
                return false;
            }
            lon = Clamp(lon, -Math.PI, Math.PI);

            double sinLat = Clamp(Math.Sin(theta) / EE_M, -1.0, 1.0);
            double lat = Math.Asin(sinLat);
            LonLatToMap(lon, lat, worldW, worldH, out double mx, out double my);
            mapPos = new Point2D(mx, my);
            return true;
        }

        public static Point2D ForwardGoodeHomolosine(double x, double y, double worldW, double worldH)
        {
            MapToLonLat(x, y, worldW, worldH, out double lon, out double lat);
            lon = Clamp(lon, -Math.PI, Math.PI);

            int lobe = GetGoodeLobeFromLonLat(lon, lat);
            double cm = lobe < 2 ? GoodeNorthCM[lobe] : GoodeSouthCM[lobe - 2];

            double xRaw, yRaw;
            if (Math.Abs(lat) <= GH_LAT_JOIN)
            {
                xRaw = cm + (lon - cm) * Math.Cos(lat);
                yRaw = lat;
            }
            else
            {
                double theta = SolveMollweideTheta(lat);
                xRaw = cm + (2.0 * GH_SQRT2 / Math.PI) * (lon - cm) * Math.Cos(theta);
                yRaw = GH_SQRT2 * Math.Sin(theta) - (lat >= 0.0 ? GH_DY : -GH_DY);
            }

            GetGoodeScale(worldW, worldH, out double scale, out double cx, out double cy);
            return new Point2D(cx + xRaw * scale, cy + yRaw * scale);
        }

        public static bool InverseGoodeHomolosine(double px, double py, double worldW, double worldH, out Point2D mapPos)
        {
            GetGoodeScale(worldW, worldH, out double scale, out double cx, out double cy);
            double xRaw = (px - cx) / scale;
            double yRaw = (py - cy) / scale;

            if (Math.Abs(yRaw) > GH_MAX_Y * 1.0001 || Math.Abs(xRaw) > GH_MAX_X * 1.0001)
            {
                mapPos = default;
                return false;
            }

            bool isNorth = yRaw >= 0.0;
            double lat;
            double xFactor;

            if (Math.Abs(yRaw) <= GH_LAT_JOIN)
            {
                lat = yRaw;
                xFactor = Math.Cos(lat);
            }
            else
            {
                double sinTheta = (Math.Abs(yRaw) + GH_DY) / GH_SQRT2;
                if (sinTheta > 1.0)
                {
                    mapPos = default;
                    return false;
                }
                double theta = Math.Asin(sinTheta) * (isNorth ? 1.0 : -1.0);
                double sinLat = Clamp((2.0 * theta + Math.Sin(2.0 * theta)) / Math.PI, -1.0, 1.0);
                lat = Math.Asin(sinLat);
                xFactor = (2.0 * GH_SQRT2 / Math.PI) * Math.Cos(theta);
            }

            if (Math.Abs(xFactor) < 1e-7)
            {
                mapPos = default;
                return false;
            }

            double[] breaks = isNorth ? GoodeNorthBreaks : GoodeSouthBreaks;
            double[] cms = isNorth ? GoodeNorthCM : GoodeSouthCM;

            for (int i = 0; i < cms.Length; i++)
            {
                double cm = cms[i];
                double lon = cm + (xRaw - cm) / xFactor;
                if (lon >= breaks[i] - 1e-6 && lon <= breaks[i + 1] + 1e-6)
                {
                    lon = Clamp(lon, -Math.PI, Math.PI);
                    LonLatToMap(lon, lat, worldW, worldH, out double mx, out double my);
                    mapPos = new Point2D(mx, my);
                    return true;
                }
            }

            mapPos = default;
            return false;
        }

        /// <summary>
        /// Maps canonical 2D map coordinates onto a 3D sphere of radius <paramref name="radius"/>
        /// centered at the origin (North = +Y, East = +X, Prime Meridian at -Z facing default camera).
        /// </summary>
        public static void MapToSphere(
            double x, double y, double worldW, double worldH, double radius,
            out double sx, out double sy, out double sz)
        {
            MapToLonLat(x, y, worldW, worldH, out double lon, out double lat);
            double cosLat = Math.Cos(lat);
            sx = radius * cosLat * Math.Sin(lon);
            sy = radius * Math.Sin(lat);
            sz = -radius * cosLat * Math.Cos(lon);
        }

        /// <summary>
        /// Maps any 3D point on (or direction from the center of) the globe back to canonical 2D map coordinates.
        /// </summary>
        public static Point2D SphereToMap(double sx, double sy, double sz, double worldW, double worldH)
        {
            double len = Math.Sqrt(sx * sx + sy * sy + sz * sz);
            if (len < 1e-12) return new Point2D(worldW * 0.5, worldH * 0.5);

            double nx = sx / len;
            double ny = Clamp(sy / len, -1.0, 1.0);
            double nz = sz / len;

            double lat = Math.Asin(ny);
            double lon = Math.Atan2(nx, -nz);
            LonLatToMap(lon, lat, worldW, worldH, out double mx, out double my);
            return new Point2D(mx, my);
        }

        /// <summary>
        /// Computes local East and North unit tangent vectors on the 3D sphere at canonical map coordinates (x, y).
        /// </summary>
        public static void MapToSphereBasis(
            double x, double y, double worldW, double worldH,
            out double nx, out double ny, out double nz,
            out double ex, out double ey, out double ez,
            out double ux, out double uy, out double uz)
        {
            MapToLonLat(x, y, worldW, worldH, out double lon, out double lat);
            double cosLat = Math.Cos(lat);
            double sinLat = Math.Sin(lat);
            double cosLon = Math.Cos(lon);
            double sinLon = Math.Sin(lon);

            // Outward radial normal
            nx = cosLat * sinLon;
            ny = sinLat;
            nz = -cosLat * cosLon;

            // Local East (+lon derivative)
            ex = cosLon;
            ey = 0.0;
            ez = sinLon;

            // Local North (+lat derivative)
            ux = -sinLat * sinLon;
            uy = cosLat;
            uz = sinLat * cosLon;
        }

        /// <summary>
        /// Orthonormal local tangent frame on the unit sphere for distortion-free regional
        /// Lambert Azimuthal Equal-Area re-projection (works identically at the Equator and exact Poles).
        /// </summary>
        public readonly struct LocalTangentFrame
        {
            public readonly Point3D Center;
            public readonly Point3D East;
            public readonly Point3D North;

            public LocalTangentFrame(Point3D center, Point3D east, Point3D north)
            {
                Center = center;
                East = east;
                North = north;
            }
        }

        /// <summary>
        /// Builds an orthonormal tangent frame centered at any 3D unit-sphere point (including exact North/South Poles).
        /// </summary>
        public static LocalTangentFrame BuildLocalTangentFrame(Point3D centerUnit)
        {
            double len = Math.Sqrt(centerUnit.X * centerUnit.X + centerUnit.Y * centerUnit.Y + centerUnit.Z * centerUnit.Z);
            Point3D c = len > 1e-12
                ? new Point3D(centerUnit.X / len, centerUnit.Y / len, centerUnit.Z / len)
                : new Point3D(0.0, 0.0, -1.0);

            Point3D east;
            if (Math.Abs(c.Y) > 0.999)
            {
                // Singularity-free frame right at the North or South Pole
                east = new Point3D(1.0, 0.0, 0.0);
            }
            else
            {
                // Local East = normalize(cross(c, +Y)) -> wait: for c=(0,0,-1), (+Y x c) = (-1,0,0), so (c x +Y) = (+1,0,0)!
                double ex = -c.Z;
                double ez = c.X;
                double eLen = Math.Sqrt(ex * ex + ez * ez);
                east = eLen > 1e-12 ? new Point3D(ex / eLen, 0.0, ez / eLen) : new Point3D(1.0, 0.0, 0.0);
            }

            // Local North = cross(east, c) -> for c=(0,0,-1) & east=(1,0,0): (1,0,0) x (0,0,-1) = (0,1,0)!
            double nx = east.Y * c.Z - east.Z * c.Y;
            double ny = east.Z * c.X - east.X * c.Z;
            double nz = east.X * c.Y - east.Y * c.X;
            double nLen = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            Point3D north = nLen > 1e-12
                ? new Point3D(nx / nLen, ny / nLen, nz / nLen)
                : new Point3D(0.0, 1.0, 0.0);

            return new LocalTangentFrame(c, east, north);
        }

        /// <summary>
        /// Projects a unit-sphere point onto the local Lambert Azimuthal Equal-Area plane centered at <paramref name="frame"/>.
        /// Coordinates are in unit-sphere chord lengths (max radius = 2 * sin(angularRadius / 2)).
        /// Returns false near the exact antipode.
        /// </summary>
        public static bool SphereToLocalLambertAzimuthal(Point3D pUnit, in LocalTangentFrame frame, out double lx, out double ly)
        {
            double dotC = Clamp(pUnit.X * frame.Center.X + pUnit.Y * frame.Center.Y + pUnit.Z * frame.Center.Z, -1.0, 1.0);
            if (dotC <= -0.999999)
            {
                lx = 0.0;
                ly = 0.0;
                return false;
            }
            double k = Math.Sqrt(2.0 / (1.0 + dotC));
            double dotE = pUnit.X * frame.East.X + pUnit.Y * frame.East.Y + pUnit.Z * frame.East.Z;
            double dotN = pUnit.X * frame.North.X + pUnit.Y * frame.North.Y + pUnit.Z * frame.North.Z;
            lx = k * dotE;
            ly = k * dotN;
            return true;
        }

        /// <summary>
        /// Exact inverse Lambert Azimuthal Equal-Area projection from local tangent plane coordinates back to the unit sphere.
        /// Returns false if (lx, ly) lies outside the valid hemisphere/globe disk (rho &gt; 2).
        /// </summary>
        public static bool LocalLambertAzimuthalToSphere(double lx, double ly, in LocalTangentFrame frame, out Point3D pUnit)
        {
            double rho2 = lx * lx + ly * ly;
            if (rho2 > 4.0)
            {
                pUnit = default;
                return false;
            }
            double cosTheta = 1.0 - 0.5 * rho2;
            double factor = Math.Sqrt(Math.Max(0.0, 1.0 - 0.25 * rho2));
            double px = cosTheta * frame.Center.X + factor * (lx * frame.East.X + ly * frame.North.X);
            double py = cosTheta * frame.Center.Y + factor * (lx * frame.East.Y + ly * frame.North.Y);
            double pz = cosTheta * frame.Center.Z + factor * (lx * frame.East.Z + ly * frame.North.Z);
            double len = Math.Sqrt(px * px + py * py + pz * pz);
            if (len < 1e-12)
            {
                pUnit = frame.Center;
                return true;
            }
            pUnit = new Point3D(px / len, py / len, pz / len);
            return true;
        }

        /// <summary>
        /// Returns true if two points straddle a discontinuity cut in the chosen 2D projection
        /// (e.g. East/West antimeridian in Equal Earth, or a lobe cut in Goode Homolosine).
        /// </summary>
        public static bool CrossesProjectionSeam(Point2D a, Point2D b, double worldW, double worldH, MapProjectionMode mode)
        {
            double halfW = worldW * 0.5;
            if (Math.Abs(a.X - b.X) > halfW)
                return true;

            if (mode == MapProjectionMode.GoodeHomolosine)
            {
                if (GetGoodeLobe(a.X, a.Y, worldW, worldH) != GetGoodeLobe(b.X, b.Y, worldW, worldH))
                    return true;
            }
            return false;
        }

        private static double SolveMollweideTheta(double lat)
        {
            double target = Math.PI * Math.Sin(lat);
            double theta = lat;
            for (int iter = 0; iter < 8; iter++)
            {
                double f = 2.0 * theta + Math.Sin(2.0 * theta) - target;
                double df = 2.0 + 2.0 * Math.Cos(2.0 * theta);
                if (Math.Abs(df) < 1e-10) break;
                double d = f / df;
                theta -= d;
                if (Math.Abs(d) < 1e-11) break;
            }
            return Clamp(theta, -Math.PI * 0.5, Math.PI * 0.5);
        }

        private static void GetEqualEarthScale(double worldW, double worldH, out double scale, out double cx, out double cy)
        {
            double sx = (worldW * 0.492) / EE_MAX_X;
            double sy = (worldH * 0.492) / EE_MAX_Y;
            scale = Math.Min(sx, sy);
            cx = worldW * 0.5;
            cy = worldH * 0.5;
        }

        private static void GetGoodeScale(double worldW, double worldH, out double scale, out double cx, out double cy)
        {
            double sx = (worldW * 0.492) / GH_MAX_X;
            double sy = (worldH * 0.492) / GH_MAX_Y;
            scale = Math.Min(sx, sy);
            cx = worldW * 0.5;
            cy = worldH * 0.5;
        }

        private static double Clamp(double v, double min, double max) => v < min ? min : (v > max ? max : v);
    }
}
