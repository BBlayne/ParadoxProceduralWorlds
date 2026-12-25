using System;
using System.Runtime.CompilerServices;

namespace ProceduralWorldGen.DualMesh
{
    /// <summary>
    /// Fast, flat-array C# implementation of Mapbox's sweep-hull Delaunator algorithm
    /// with Shewchuk adaptive exact Orient2D predicate fallback.
    ///
    /// Produces canonical CCW triangles and opposite half-edge indices with minimal allocations.
    /// </summary>
    public sealed class DelaunatorTriangulator : IDelaunayTriangulator
    {
        private const double Epsilon = 2.2204460492503131e-16; // 2^-52
        private const double CcwErrBoundA = 3.3306690738754716e-16; // (3 + 16 * eps) * eps
        private const double CcwErrBoundB = 2.2204460492503131e-16; // (2 + 12 * eps) * eps
        private const double CcwErrBoundC = 1.1093356479670487e-31; // (9 + 64 * eps) * eps * eps
        private const double ResultErrBound = 3.3306690738754716e-16;
        private const double Splitter = 134217729.0; // 2^27 + 1

        public string Name => "Delaunator (Managed C#)";

        public DelaunayTopology Triangulate(Point2D[] sites)
        {
            if (sites == null)
                throw new ArgumentNullException(nameof(sites));

            int n = sites.Length;
            if (n < 3)
                return DelaunayTopology.Empty;

            int maxTriangles = Math.Max(2 * n - 5, 0);
            int[] triangles = new int[maxTriangles * 3];
            int[] halfedges = new int[maxTriangles * 3];

            int hashSize = (int)Math.Ceiling(Math.Sqrt(n));
            int[] hullPrev = new int[n];
            int[] hullNext = new int[n];
            int[] hullTri = new int[n];
            int[] hullHash = new int[hashSize];
            int[] ids = new int[n];
            double[] dists = new double[n];
            int[] edgeStack = new int[512];

            // Compute bounding box
            double minX = double.PositiveInfinity;
            double minY = double.PositiveInfinity;
            double maxX = double.NegativeInfinity;
            double maxY = double.NegativeInfinity;

            for (int i = 0; i < n; i++)
            {
                double x = sites[i].X;
                double y = sites[i].Y;
                if (x < minX) minX = x;
                if (y < minY) minY = y;
                if (x > maxX) maxX = x;
                if (y > maxY) maxY = y;
                ids[i] = i;
            }

            double cx = (minX + maxX) * 0.5;
            double cy = (minY + maxY) * 0.5;

            // Pick seed point i0 closest to center
            double minDist = double.PositiveInfinity;
            int i0 = 0;
            for (int i = 0; i < n; i++)
            {
                double d = DistSq(cx, cy, sites[i].X, sites[i].Y);
                if (d < minDist)
                {
                    i0 = i;
                    minDist = d;
                }
            }

            double i0x = sites[i0].X;
            double i0y = sites[i0].Y;

            // Find point i1 closest to seed i0
            minDist = double.PositiveInfinity;
            int i1 = -1;
            for (int i = 0; i < n; i++)
            {
                if (i == i0) continue;
                double d = DistSq(i0x, i0y, sites[i].X, sites[i].Y);
                if (d < minDist && d > 0.0)
                {
                    i1 = i;
                    minDist = d;
                }
            }

            if (i1 < 0)
                return DelaunayTopology.Empty;

            double i1x = sites[i1].X;
            double i1y = sites[i1].Y;

            // Find third point i2 forming smallest circumcircle with i0 and i1
            double minRadius = double.PositiveInfinity;
            int i2 = -1;
            for (int i = 0; i < n; i++)
            {
                if (i == i0 || i == i1) continue;
                double r = CircumradiusSq(i0x, i0y, i1x, i1y, sites[i].X, sites[i].Y);
                if (r < minRadius)
                {
                    i2 = i;
                    minRadius = r;
                }
            }

            // All points collinear or coincident
            if (minRadius == double.PositiveInfinity || i2 < 0)
            {
                return HandleCollinear(sites, ids, dists, n);
            }

            double i2x = sites[i2].X;
            double i2y = sites[i2].Y;

            // Orient seed triangle CW in standard y-up coordinates (matches Mapbox Delaunator internals)
            if (Orient2D(i0x, i0y, i1x, i1y, i2x, i2y) > 0.0)
            {
                int tmp = i1; i1 = i2; i2 = tmp;
                double tx = i1x; i1x = i2x; i2x = tx;
                double ty = i1y; i1y = i2y; i2y = ty;
            }

            Circumcenter(i0x, i0y, i1x, i1y, i2x, i2y, out double centerX, out double centerY);

            // Compute squared distance from seed circumcenter and radially sort points
            for (int i = 0; i < n; i++)
            {
                dists[i] = DistSq(sites[i].X, sites[i].Y, centerX, centerY);
            }
            Quicksort(ids, dists, 0, n - 1);

            // Initialize convex hull linked list & angular hash
            int hullStart = i0;
            int hullCount = 3;

            hullNext[i0] = hullPrev[i2] = i1;
            hullNext[i1] = hullPrev[i0] = i2;
            hullNext[i2] = hullPrev[i1] = i0;

            hullTri[i0] = 0;
            hullTri[i1] = 1;
            hullTri[i2] = 2;

            for (int i = 0; i < hashSize; i++) hullHash[i] = -1;
            hullHash[HashKey(i0x, i0y, centerX, centerY, hashSize)] = i0;
            hullHash[HashKey(i1x, i1y, centerX, centerY, hashSize)] = i1;
            hullHash[HashKey(i2x, i2y, centerX, centerY, hashSize)] = i2;

            int trianglesLen = 0;
            AddTriangle(triangles, halfedges, ref trianglesLen, i0, i1, i2, -1, -1, -1);

            double xp = double.NaN;
            double yp = double.NaN;

            for (int k = 0; k < n; k++)
            {
                int i = ids[k];
                double x = sites[i].X;
                double y = sites[i].Y;

                // Skip near-duplicate points
                if (k > 0 && Math.Abs(x - xp) <= Epsilon && Math.Abs(y - yp) <= Epsilon)
                    continue;
                xp = x;
                yp = y;

                // Skip seed triangle points
                if (i == i0 || i == i1 || i == i2)
                    continue;

                // Find a visible edge on the convex hull using angular edge hash
                int start = 0;
                int key = HashKey(x, y, centerX, centerY, hashSize);
                for (int j = 0; j < hashSize; j++)
                {
                    start = hullHash[(key + j) % hashSize];
                    if (start != -1 && start != hullNext[start])
                        break;
                }

                start = hullPrev[start];
                int e = start;
                int q;
                while (true)
                {
                    q = hullNext[e];
                    if (Orient2D(x, y, sites[e].X, sites[e].Y, sites[q].X, sites[q].Y) > 0.0)
                        break;
                    e = q;
                    if (e == start)
                    {
                        e = -1;
                        break;
                    }
                }

                // Point is inside hull or duplicate; skip
                if (e == -1)
                    continue;

                // Add the first triangle from the point to the visible edge
                int t = AddTriangle(triangles, halfedges, ref trianglesLen, e, i, hullNext[e], -1, -1, hullTri[e]);

                // Recursively flip triangles from the point until Delaunay condition holds
                hullTri[i] = Legalize(t + 2, sites, triangles, halfedges, hullPrev, hullTri, ref hullStart, ref edgeStack);
                hullTri[e] = t;
                hullCount++;

                // Walk forward through the hull, adding more triangles and flipping recursively
                int next = hullNext[e];
                while (true)
                {
                    q = hullNext[next];
                    if (Orient2D(x, y, sites[next].X, sites[next].Y, sites[q].X, sites[q].Y) <= 0.0)
                        break;
                    t = AddTriangle(triangles, halfedges, ref trianglesLen, next, i, q, hullTri[i], -1, hullTri[next]);
                    hullTri[i] = Legalize(t + 2, sites, triangles, halfedges, hullPrev, hullTri, ref hullStart, ref edgeStack);
                    hullNext[next] = next; // mark as removed
                    hullCount--;
                    next = q;
                }

                // Walk backward from the other side, adding more triangles and flipping
                if (e == start)
                {
                    while (true)
                    {
                        q = hullPrev[e];
                        if (Orient2D(x, y, sites[q].X, sites[q].Y, sites[e].X, sites[e].Y) <= 0.0)
                            break;
                        t = AddTriangle(triangles, halfedges, ref trianglesLen, q, i, e, -1, hullTri[e], hullTri[q]);
                        Legalize(t + 2, sites, triangles, halfedges, hullPrev, hullTri, ref hullStart, ref edgeStack);
                        hullTri[q] = t;
                        hullNext[e] = e; // mark as removed
                        hullCount--;
                        e = q;
                    }
                }

                // Update hull indices
                hullStart = hullPrev[i] = e;
                hullNext[e] = hullPrev[next] = i;
                hullNext[i] = next;

                // Save two new edges in the hash table
                hullHash[HashKey(x, y, centerX, centerY, hashSize)] = i;
                hullHash[HashKey(sites[e].X, sites[e].Y, centerX, centerY, hashSize)] = e;
            }

            // Build canonical CCW hull array (reverse internal CW hull)
            int[] hull = new int[hullCount];
            int hNode = hullStart;
            for (int i = hullCount - 1; i >= 0; i--)
            {
                hull[i] = hNode;
                hNode = hullNext[hNode];
            }

            // Trim and convert from internal CW to canonical CCW winding
            int[] outTriangles = new int[trianglesLen];
            int[] outHalfEdges = new int[trianglesLen];
            ConvertCwToCcw(triangles, halfedges, trianglesLen, outTriangles, outHalfEdges);

            return new DelaunayTopology(outTriangles, outHalfEdges, hull);
        }

        private static DelaunayTopology HandleCollinear(Point2D[] sites, int[] ids, double[] dists, int n)
        {
            double x0 = sites[0].X;
            double y0 = sites[0].Y;
            for (int i = 0; i < n; i++)
            {
                double dx = sites[i].X - x0;
                double dy = sites[i].Y - y0;
                dists[i] = dx != 0.0 ? dx : dy;
            }
            Quicksort(ids, dists, 0, n - 1);

            int[] hull = new int[n];
            int j = 0;
            double d0 = double.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                int id = ids[i];
                if (dists[id] > d0)
                {
                    hull[j++] = id;
                    d0 = dists[id];
                }
            }
            Array.Resize(ref hull, j);
            return new DelaunayTopology(Array.Empty<int>(), Array.Empty<int>(), hull);
        }

        /// <summary>
        /// Converts CW triangle/half-edge buffers to canonical CCW winding in a single O(T) pass.
        /// Swapping vertices (v0, v1, v2) -> (v0, v2, v1) maps edge slots (0, 1, 2) -> (2, 1, 0).
        /// </summary>
        internal static void ConvertCwToCcw(
            int[] srcTriangles,
            int[] srcHalfEdges,
            int length,
            int[] dstTriangles,
            int[] dstHalfEdges)
        {
            for (int t = 0; t < length; t += 3)
            {
                dstTriangles[t] = srcTriangles[t];
                dstTriangles[t + 1] = srcTriangles[t + 2];
                dstTriangles[t + 2] = srcTriangles[t + 1];

                dstHalfEdges[t] = RemapSwappedEdge(srcHalfEdges[t + 2]);
                dstHalfEdges[t + 1] = RemapSwappedEdge(srcHalfEdges[t + 1]);
                dstHalfEdges[t + 2] = RemapSwappedEdge(srcHalfEdges[t]);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int RemapSwappedEdge(int e)
        {
            if (e < 0) return -1;
            int mod = e % 3;
            if (mod == 0) return e + 2;
            if (mod == 2) return e - 2;
            return e;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int AddTriangle(
            int[] triangles,
            int[] halfedges,
            ref int trianglesLen,
            int i0,
            int i1,
            int i2,
            int a,
            int b,
            int c)
        {
            int t = trianglesLen;
            triangles[t] = i0;
            triangles[t + 1] = i1;
            triangles[t + 2] = i2;

            Link(halfedges, t, a);
            Link(halfedges, t + 1, b);
            Link(halfedges, t + 2, c);

            trianglesLen += 3;
            return t;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Link(int[] halfedges, int a, int b)
        {
            halfedges[a] = b;
            if (b != -1) halfedges[b] = a;
        }

        private static int Legalize(
            int a,
            Point2D[] sites,
            int[] triangles,
            int[] halfedges,
            int[] hullPrev,
            int[] hullTri,
            ref int hullStart,
            ref int[] edgeStack)
        {
            int stackTop = 0;
            int ar;

            while (true)
            {
                int b = halfedges[a];

                int a0 = a - (a % 3);
                ar = a0 + ((a + 2) % 3);

                if (b == -1) // convex hull edge
                {
                    if (stackTop == 0) break;
                    a = edgeStack[--stackTop];
                    continue;
                }

                int b0 = b - (b % 3);
                int al = a0 + ((a + 1) % 3);
                int bl = b0 + ((b + 2) % 3);

                int p0 = triangles[ar];
                int pr = triangles[a];
                int pl = triangles[al];
                int p1 = triangles[bl];

                bool illegal = InCircleCw(
                    sites[p0].X, sites[p0].Y,
                    sites[pr].X, sites[pr].Y,
                    sites[pl].X, sites[pl].Y,
                    sites[p1].X, sites[p1].Y);

                if (illegal)
                {
                    triangles[a] = p1;
                    triangles[b] = p0;

                    int hbl = halfedges[bl];

                    // Edge swapped on the other side of the hull (rare); fix the half-edge reference
                    if (hbl == -1)
                    {
                        int e = hullStart;
                        do
                        {
                            if (hullTri[e] == bl)
                            {
                                hullTri[e] = a;
                                break;
                            }
                            e = hullPrev[e];
                        } while (e != hullStart);
                    }

                    Link(halfedges, a, hbl);
                    Link(halfedges, b, halfedges[ar]);
                    Link(halfedges, ar, bl);

                    int br = b0 + ((b + 1) % 3);

                    if (stackTop >= edgeStack.Length)
                    {
                        Array.Resize(ref edgeStack, edgeStack.Length * 2);
                    }
                    edgeStack[stackTop++] = br;
                }
                else
                {
                    if (stackTop == 0) break;
                    a = edgeStack[--stackTop];
                }
            }

            return ar;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int HashKey(double x, double y, double cx, double cy, int hashSize)
        {
            return (int)(Math.Floor(PseudoAngleCw(x - cx, y - cy) * hashSize) % hashSize);
        }

        /// <summary>
        /// Monotonic pseudo-angle in [0, 1) advancing CW in standard y-up coordinates
        /// to match internal hullNext traversal order.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static double PseudoAngleCw(double dx, double dy)
        {
            double absSum = Math.Abs(dx) + Math.Abs(dy);
            if (absSum == 0.0) return 0.0;
            double p = dx / absSum;
            return (dy < 0.0 ? 3.0 - p : 1.0 + p) * 0.25;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static double DistSq(double ax, double ay, double bx, double by)
        {
            double dx = ax - bx;
            double dy = ay - by;
            return dx * dx + dy * dy;
        }

        /// <summary>
        /// Returns true if point p lies strictly inside the circumcircle of CW triangle (a, b, c) in y-up space.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool InCircleCw(
            double ax, double ay,
            double bx, double by,
            double cx, double cy,
            double px, double py)
        {
            double dx = ax - px;
            double dy = ay - py;
            double ex = bx - px;
            double ey = by - py;
            double fx = cx - px;
            double fy = cy - py;

            double ap = dx * dx + dy * dy;
            double bp = ex * ex + ey * ey;
            double cp = fx * fx + fy * fy;

            return dx * (ey * cp - bp * fy) -
                   dy * (ex * cp - bp * fx) +
                   ap * (ex * fy - ey * fx) < 0.0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static double CircumradiusSq(
            double ax, double ay,
            double bx, double by,
            double cx, double cy)
        {
            double dx = bx - ax;
            double dy = by - ay;
            double ex = cx - ax;
            double ey = cy - ay;

            double bl = dx * dx + dy * dy;
            double cl = ex * ex + ey * ey;
            double d = 0.5 / (dx * ey - dy * ex);

            double x = (ey * bl - dy * cl) * d;
            double y = (dx * cl - ex * bl) * d;

            return x * x + y * y;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void Circumcenter(
            double ax, double ay,
            double bx, double by,
            double cx, double cy,
            out double outX, out double outY)
        {
            double dx = bx - ax;
            double dy = by - ay;
            double ex = cx - ax;
            double ey = cy - ay;

            double bl = dx * dx + dy * dy;
            double cl = ex * ex + ey * ey;
            double d = 0.5 / (dx * ey - dy * ex);

            outX = ax + (ey * bl - dy * cl) * d;
            outY = ay + (dx * cl - ex * bl) * d;
        }

        /// <summary>
        /// Shewchuk adaptive exact 2D orientation predicate.
        /// Returns &gt; 0 if (a, b, c) is Counter-Clockwise (CCW) in standard y-up coordinates,
        /// &lt; 0 if Clockwise (CW), and 0 if strictly collinear.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static double Orient2D(double ax, double ay, double bx, double by, double cx, double cy)
        {
            double detLeft = (ax - cx) * (by - cy);
            double detRight = (ay - cy) * (bx - cx);
            double det = detLeft - detRight;

            double detSum;
            if (detLeft > 0.0)
            {
                if (detRight <= 0.0) return det;
                detSum = detLeft + detRight;
            }
            else if (detLeft < 0.0)
            {
                if (detRight >= 0.0) return det;
                detSum = -detLeft - detRight;
            }
            else
            {
                return det;
            }

            if (Math.Abs(det) >= CcwErrBoundA * detSum)
                return det;

            return Orient2DAdapt(ax, ay, bx, by, cx, cy, detSum);
        }

        private static double Orient2DAdapt(double ax, double ay, double bx, double by, double cx, double cy, double detSum)
        {
            double acx = ax - cx;
            double bcx = bx - cx;
            double acy = ay - cy;
            double bcy = by - cy;

            TwoProduct(acx, bcy, out double detLeft, out double detLeftTail);
            TwoProduct(acy, bcx, out double detRight, out double detRightTail);

            Span<double> B = stackalloc double[4];
            TwoTwoDiff(detLeft, detLeftTail, detRight, detRightTail, out B[3], out B[2], out B[1], out B[0]);

            double det = Estimate(B, 4);
            if (Math.Abs(det) >= CcwErrBoundB * detSum)
                return det;

            double acxTail = TwoDiffTail(ax, cx, acx);
            double bcxTail = TwoDiffTail(bx, cx, bcx);
            double acyTail = TwoDiffTail(ay, cy, acy);
            double bcyTail = TwoDiffTail(by, cy, bcy);

            if (acxTail == 0.0 && acyTail == 0.0 && bcxTail == 0.0 && bcyTail == 0.0)
                return det;

            double errBound = CcwErrBoundC * detSum + ResultErrBound * Math.Abs(det);
            det += (acx * bcyTail + bcy * acxTail) - (acy * bcxTail + bcx * acyTail);
            if (Math.Abs(det) >= errBound)
                return det;

            TwoProduct(acxTail, bcy, out double s1, out double s0);
            TwoProduct(acyTail, bcx, out double t1, out double t0);
            Span<double> u = stackalloc double[4];
            TwoTwoDiff(s1, s0, t1, t0, out u[3], out u[2], out u[1], out u[0]);
            Span<double> C1 = stackalloc double[8];
            int c1Len = ExpansionSum(B, 4, u, 4, C1);

            TwoProduct(acx, bcyTail, out s1, out s0);
            TwoProduct(acy, bcxTail, out t1, out t0);
            TwoTwoDiff(s1, s0, t1, t0, out u[3], out u[2], out u[1], out u[0]);
            Span<double> C2 = stackalloc double[12];
            int c2Len = ExpansionSum(C1, c1Len, u, 4, C2);

            TwoProduct(acxTail, bcyTail, out s1, out s0);
            TwoProduct(acyTail, bcxTail, out t1, out t0);
            TwoTwoDiff(s1, s0, t1, t0, out u[3], out u[2], out u[1], out u[0]);
            Span<double> D = stackalloc double[16];
            int dLen = ExpansionSum(C2, c2Len, u, 4, D);

            return D[dLen - 1];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static double TwoDiffTail(double a, double b, double x)
        {
            double bVirt = a - x;
            double aVirt = x + bVirt;
            double bRound = bVirt - b;
            double aRound = a - aVirt;
            return aRound + bRound;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void TwoSum(double a, double b, out double x, out double y)
        {
            x = a + b;
            double bVirt = x - a;
            double aVirt = x - bVirt;
            double bRound = b - bVirt;
            double aRound = a - aVirt;
            y = aRound + bRound;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void TwoDiff(double a, double b, out double x, out double y)
        {
            x = a - b;
            y = TwoDiffTail(a, b, x);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Split(double a, out double aHi, out double aLo)
        {
            double c = Splitter * a;
            double aBig = c - a;
            aHi = c - aBig;
            aLo = a - aHi;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void TwoProduct(double a, double b, out double x, out double y)
        {
            x = a * b;
            Split(a, out double aHi, out double aLo);
            Split(b, out double bHi, out double bLo);
            double err1 = x - (aHi * bHi);
            double err2 = err1 - (aLo * bHi);
            double err3 = err2 - (aHi * bLo);
            y = (aLo * bLo) - err3;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void TwoOneDiff(double a1, double a0, double b, out double x2, out double x1, out double x0)
        {
            TwoDiff(a0, b, out double i, out x0);
            TwoSum(a1, i, out x2, out x1);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void TwoTwoDiff(
            double a1, double a0, double b1, double b0,
            out double x3, out double x2, out double x1, out double x0)
        {
            TwoOneDiff(a1, a0, b0, out double j, out double r0, out x0);
            TwoOneDiff(j, r0, b1, out x3, out x2, out x1);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static double Estimate(Span<double> e, int len)
        {
            double q = e[0];
            for (int i = 1; i < len; i++) q += e[i];
            return q;
        }

        private static int ExpansionSum(Span<double> e, int eLen, Span<double> f, int fLen, Span<double> h)
        {
            double q, qNew, hh;
            int eIndex = 0, fIndex = 0, hIndex = 0;
            double eNow = e[0];
            double fNow = f[0];

            if ((fNow > eNow) == (fNow > -eNow))
            {
                q = eNow;
                eIndex++;
                if (eIndex < eLen) eNow = e[eIndex];
            }
            else
            {
                q = fNow;
                fIndex++;
                if (fIndex < fLen) fNow = f[fIndex];
            }

            if (eIndex < eLen && fIndex < fLen)
            {
                if ((fNow > eNow) == (fNow > -eNow))
                {
                    TwoSum(eNow, q, out qNew, out hh);
                    eIndex++;
                    if (eIndex < eLen) eNow = e[eIndex];
                }
                else
                {
                    TwoSum(fNow, q, out qNew, out hh);
                    fIndex++;
                    if (fIndex < fLen) fNow = f[fIndex];
                }
                q = qNew;
                if (hh != 0.0) h[hIndex++] = hh;

                while (eIndex < eLen && fIndex < fLen)
                {
                    if ((fNow > eNow) == (fNow > -eNow))
                    {
                        TwoSum(q, eNow, out qNew, out hh);
                        eIndex++;
                        if (eIndex < eLen) eNow = e[eIndex];
                    }
                    else
                    {
                        TwoSum(q, fNow, out qNew, out hh);
                        fIndex++;
                        if (fIndex < fLen) fNow = f[fIndex];
                    }
                    q = qNew;
                    if (hh != 0.0) h[hIndex++] = hh;
                }
            }

            while (eIndex < eLen)
            {
                TwoSum(q, eNow, out qNew, out hh);
                eIndex++;
                if (eIndex < eLen) eNow = e[eIndex];
                q = qNew;
                if (hh != 0.0) h[hIndex++] = hh;
            }

            while (fIndex < fLen)
            {
                TwoSum(q, fNow, out qNew, out hh);
                fIndex++;
                if (fIndex < fLen) fNow = f[fIndex];
                q = qNew;
                if (hh != 0.0) h[hIndex++] = hh;
            }

            if (q != 0.0 || hIndex == 0) h[hIndex++] = q;
            return hIndex;
        }

        private static void Quicksort(int[] ids, double[] dists, int left, int right)
        {
            while (right - left > 20)
            {
                int median = (left + right) >> 1;
                int i = left + 1;
                int j = right;
                Swap(ids, median, i);
                if (dists[ids[left]] > dists[ids[right]]) Swap(ids, left, right);
                if (dists[ids[i]] > dists[ids[right]]) Swap(ids, i, right);
                if (dists[ids[left]] > dists[ids[i]]) Swap(ids, left, i);

                int temp = ids[i];
                double tempDist = dists[temp];
                while (true)
                {
                    do i++; while (dists[ids[i]] < tempDist);
                    do j--; while (dists[ids[j]] > tempDist);
                    if (j < i) break;
                    Swap(ids, i, j);
                }
                ids[left + 1] = ids[j];
                ids[j] = temp;

                if (right - i + 1 >= j - left)
                {
                    Quicksort(ids, dists, i, right);
                    right = j - 1;
                }
                else
                {
                    Quicksort(ids, dists, left, j - 1);
                    left = i;
                }
            }

            // Insertion sort for small partitions
            for (int i = left + 1; i <= right; i++)
            {
                int temp = ids[i];
                double tempDist = dists[temp];
                int j = i - 1;
                while (j >= left && dists[ids[j]] > tempDist)
                {
                    ids[j + 1] = ids[j];
                    j--;
                }
                ids[j + 1] = temp;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Swap(int[] arr, int i, int j)
        {
            int tmp = arr[i];
            arr[i] = arr[j];
            arr[j] = tmp;
        }
    }
}
