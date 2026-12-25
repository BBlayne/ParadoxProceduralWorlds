using System;
using System.Collections.Generic;

namespace ProceduralWorldGen.DualMesh
{
    /// <summary>
    /// Deterministic, engine-agnostic 2D site distribution generators for world map dual meshes.
    /// Uses explicit seeded <see cref="Random"/> instances (never global UnityEngine.Random state).
    /// </summary>
    public static class SiteDistributor
    {
        /// <summary>
        /// Generates a fast, evenly spaced jittered grid (Mapgen4-style).
        /// Naturally avoids skinny triangles and needs 0-1 relaxation passes even at 50k+ sites.
        /// </summary>
        /// <param name="targetCount">Approximate number of sites to generate.</param>
        /// <param name="width">World width.</param>
        /// <param name="height">World height.</param>
        /// <param name="jitter">Jitter amount in [0, 1]. Recommended: 0.5 - 0.85.</param>
        /// <param name="seed">Deterministic RNG seed.</param>
        /// <param name="cylindricalX">If true, distributes columns evenly around [0, width) with no seam gap.</param>
        /// <param name="includePoleRows">If true, adds slightly jittered top/bottom rows at y=0 and y=height to cleanly bound the map.</param>
        public static Point2D[] JitteredGrid(
            int targetCount,
            double width,
            double height,
            double jitter,
            int seed,
            bool cylindricalX = false,
            bool includePoleRows = true)
        {
            if (targetCount < 3) throw new ArgumentOutOfRangeException(nameof(targetCount));
            if (width <= 0.0 || height <= 0.0) throw new ArgumentException("Width and height must be positive.");

            jitter = Math.Max(0.0, Math.Min(0.95, jitter));
            var rng = new Random(seed);

            double aspect = width / height;
            int cols = Math.Max(3, (int)Math.Round(Math.Sqrt(targetCount * aspect)));
            int rows = Math.Max(2, (int)Math.Round(targetCount / (double)cols));

            double dx = width / cols;
            double dy = includePoleRows ? height / (rows - 1) : height / rows;

            var points = new Point2D[cols * rows];
            int idx = 0;

            for (int r = 0; r < rows; r++)
            {
                bool isPole = includePoleRows && (r == 0 || r == rows - 1);
                double baseY = includePoleRows ? r * dy : (r + 0.5) * dy;

                for (int c = 0; c < cols; c++)
                {
                    double baseX = (c + 0.5) * dx;
                    double jx = (rng.NextDouble() - 0.5) * dx * jitter;
                    double jy = isPole ? 0.0 : (rng.NextDouble() - 0.5) * dy * jitter;

                    double x = baseX + jx;
                    if (cylindricalX)
                    {
                        x %= width;
                        if (x < 0.0) x += width;
                    }
                    else
                    {
                        if (!includePoleRows || (c > 0 && c < cols - 1))
                            x = Math.Max(0.0, Math.Min(width, x));
                        else
                            x = c == 0 ? 0.0 : width;
                    }

                    double y = isPole
                        ? (r == 0 ? 0.0 : height)
                        : Math.Max(1e-4, Math.Min(height - 1e-4, baseY + jy));

                    points[idx++] = new Point2D(x, y);
                }
            }

            return points;
        }

        /// <summary>
        /// Deterministic Bridson Poisson-disc sampling with optional horizontal cylindrical wrapping
        /// so minimum spacing holds cleanly across the East-West seam.
        /// </summary>
        public static Point2D[] PoissonDisc(
            int targetCount,
            double width,
            double height,
            int seed,
            bool cylindricalX = false,
            int maxCandidatesPerPoint = 30)
        {
            if (targetCount < 3) throw new ArgumentOutOfRangeException(nameof(targetCount));
            if (width <= 0.0 || height <= 0.0) throw new ArgumentException("Width and height must be positive.");

            var rng = new Random(seed);

            // Empirically tuned packing factor (~0.78) to hit near targetCount points
            double radius = Math.Sqrt((width * height * 0.78) / targetCount);
            double radiusSq = radius * radius;
            double cellSize = radius / Math.Sqrt(2.0);

            int gridW = Math.Max(1, (int)Math.Ceiling(width / cellSize));
            int gridH = Math.Max(1, (int)Math.Ceiling(height / cellSize));
            int[] grid = new int[gridW * gridH];
            for (int i = 0; i < grid.Length; i++) grid[i] = -1;

            var points = new List<Point2D>(targetCount);
            var active = new List<int>(targetCount);

            Point2D first = new Point2D(rng.NextDouble() * width, rng.NextDouble() * height);
            points.Add(first);
            active.Add(0);
            grid[GridIndex(first, cellSize, gridW, gridH)] = 0;

            double halfW = width * 0.5;

            while (active.Count > 0 && points.Count < targetCount)
            {
                int activeIdx = rng.Next(active.Count);
                Point2D origin = points[active[activeIdx]];
                bool accepted = false;

                for (int k = 0; k < maxCandidatesPerPoint; k++)
                {
                    double angle = rng.NextDouble() * Math.PI * 2.0;
                    double dist = radius * (1.0 + rng.NextDouble());
                    double cx = origin.X + Math.Cos(angle) * dist;
                    double cy = origin.Y + Math.Sin(angle) * dist;

                    if (cy < 0.0 || cy > height)
                        continue;

                    if (cylindricalX)
                    {
                        cx %= width;
                        if (cx < 0.0) cx += width;
                    }
                    else if (cx < 0.0 || cx > width)
                    {
                        continue;
                    }

                    Point2D candidate = new Point2D(cx, cy);
                    if (IsValidPoissonCandidate(candidate, points, grid, cellSize, gridW, gridH, radiusSq, cylindricalX, width, halfW))
                    {
                        int newIndex = points.Count;
                        points.Add(candidate);
                        active.Add(newIndex);
                        grid[GridIndex(candidate, cellSize, gridW, gridH)] = newIndex;
                        accepted = true;
                        break;
                    }
                }

                if (!accepted)
                {
                    int last = active.Count - 1;
                    active[activeIdx] = active[last];
                    active.RemoveAt(last);
                }
            }

            return points.ToArray();
        }

        /// <summary>
        /// Deterministic uniform random sites inside [padding, width-padding] x [padding, height-padding].
        /// </summary>
        public static Point2D[] UniformRandom(int count, double width, double height, int seed, double padding = 0.0)
        {
            if (count < 3) throw new ArgumentOutOfRangeException(nameof(count));
            var rng = new Random(seed);
            var points = new Point2D[count];
            double spanX = Math.Max(1e-6, width - 2.0 * padding);
            double spanY = Math.Max(1e-6, height - 2.0 * padding);

            for (int i = 0; i < count; i++)
            {
                points[i] = new Point2D(
                    padding + rng.NextDouble() * spanX,
                    padding + rng.NextDouble() * spanY);
            }

            return points;
        }

        private static int GridIndex(Point2D p, double cellSize, int gridW, int gridH)
        {
            int gx = Math.Max(0, Math.Min(gridW - 1, (int)(p.X / cellSize)));
            int gy = Math.Max(0, Math.Min(gridH - 1, (int)(p.Y / cellSize)));
            return gy * gridW + gx;
        }

        private static bool IsValidPoissonCandidate(
            Point2D candidate,
            List<Point2D> points,
            int[] grid,
            double cellSize,
            int gridW,
            int gridH,
            double radiusSq,
            bool cylindricalX,
            double width,
            double halfW)
        {
            int gx = Math.Max(0, Math.Min(gridW - 1, (int)(candidate.X / cellSize)));
            int gy = Math.Max(0, Math.Min(gridH - 1, (int)(candidate.Y / cellSize)));

            int minY = Math.Max(0, gy - 2);
            int maxY = Math.Min(gridH - 1, gy + 2);

            for (int y = minY; y <= maxY; y++)
            {
                for (int dxCell = -2; dxCell <= 2; dxCell++)
                {
                    int x = gx + dxCell;
                    if (cylindricalX)
                    {
                        x %= gridW;
                        if (x < 0) x += gridW;
                    }
                    else if (x < 0 || x >= gridW)
                    {
                        continue;
                    }

                    int ptIdx = grid[y * gridW + x];
                    if (ptIdx == -1) continue;

                    Point2D other = points[ptIdx];
                    double dx = Math.Abs(candidate.X - other.X);
                    if (cylindricalX && dx > halfW) dx = width - dx;
                    double dy = candidate.Y - other.Y;
                    if (dx * dx + dy * dy < radiusSq)
                        return false;
                }
            }

            return true;
        }
    }
}
