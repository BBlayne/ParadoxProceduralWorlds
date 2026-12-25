#if UNITY_5_3_OR_NEWER
using System;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;

namespace ProceduralWorldGen.DualMesh
{
    /// <summary>
    /// Burst-compiled Unity Job implementation of Mapbox's sweep-hull Delaunator algorithm.
    /// Uses flat NativeArrays with zero managed allocations inside the Burst kernel and
    /// implements the same <see cref="IDelaunayTriangulator"/> contract as <see cref="DelaunatorTriangulator"/>.
    /// </summary>
    public sealed class BurstDelaunatorTriangulator : IDelaunayTriangulator
    {
        public string Name => "Delaunator (Unity Burst)";

        public DelaunayTopology Triangulate(Point2D[] sites)
        {
            if (sites == null)
                throw new ArgumentNullException(nameof(sites));

            int n = sites.Length;
            if (n < 3)
                return DelaunayTopology.Empty;

            int maxTriangles = Math.Max(2 * n - 5, 0);
            int maxIndices = maxTriangles * 3;
            int hashSize = (int)Math.Ceiling(Math.Sqrt(n));

            var nativeSites = new NativeArray<Point2D>(sites, Allocator.TempJob);
            var triangles = new NativeArray<int>(maxIndices, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            var halfedges = new NativeArray<int>(maxIndices, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            var outTriangles = new NativeArray<int>(maxIndices, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            var outHalfEdges = new NativeArray<int>(maxIndices, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            var hull = new NativeArray<int>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            var counts = new NativeArray<int>(2, Allocator.TempJob); // [0] = trianglesLen, [1] = hullCount

            var hullPrev = new NativeArray<int>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            var hullNext = new NativeArray<int>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            var hullTri = new NativeArray<int>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            var hullHash = new NativeArray<int>(hashSize, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            var ids = new NativeArray<int>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            var dists = new NativeArray<double>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            var edgeStack = new NativeArray<int>(Math.Max(1024, maxIndices), Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            var sortStack = new NativeArray<int>(128, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);

            try
            {
                var job = new DelaunatorBurstJob
                {
                    Sites = nativeSites,
                    Triangles = triangles,
                    HalfEdges = halfedges,
                    OutTriangles = outTriangles,
                    OutHalfEdges = outHalfEdges,
                    Hull = hull,
                    Counts = counts,
                    HullPrev = hullPrev,
                    HullNext = hullNext,
                    HullTri = hullTri,
                    HullHash = hullHash,
                    Ids = ids,
                    Dists = dists,
                    EdgeStack = edgeStack,
                    SortStack = sortStack
                };

                job.Run();

                int triLen = counts[0];
                int hullLen = counts[1];

                int[] managedTris = new int[triLen];
                int[] managedHalfEdges = new int[triLen];
                int[] managedHull = new int[hullLen];

                if (triLen > 0)
                {
                    NativeArray<int>.Copy(outTriangles, 0, managedTris, 0, triLen);
                    NativeArray<int>.Copy(outHalfEdges, 0, managedHalfEdges, 0, triLen);
                }

                if (hullLen > 0)
                {
                    NativeArray<int>.Copy(hull, 0, managedHull, 0, hullLen);
                }

                return new DelaunayTopology(managedTris, managedHalfEdges, managedHull);
            }
            finally
            {
                nativeSites.Dispose();
                triangles.Dispose();
                halfedges.Dispose();
                outTriangles.Dispose();
                outHalfEdges.Dispose();
                hull.Dispose();
                counts.Dispose();
                hullPrev.Dispose();
                hullNext.Dispose();
                hullTri.Dispose();
                hullHash.Dispose();
                ids.Dispose();
                dists.Dispose();
                edgeStack.Dispose();
                sortStack.Dispose();
            }
        }

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict)]
        private struct DelaunatorBurstJob : IJob
        {
            private const double Epsilon = 2.2204460492503131e-16;

            [ReadOnly] public NativeArray<Point2D> Sites;
            public NativeArray<int> Triangles;
            public NativeArray<int> HalfEdges;
            public NativeArray<int> OutTriangles;
            public NativeArray<int> OutHalfEdges;
            public NativeArray<int> Hull;
            public NativeArray<int> Counts;

            public NativeArray<int> HullPrev;
            public NativeArray<int> HullNext;
            public NativeArray<int> HullTri;
            public NativeArray<int> HullHash;
            public NativeArray<int> Ids;
            public NativeArray<double> Dists;
            public NativeArray<int> EdgeStack;
            public NativeArray<int> SortStack;

            public void Execute()
            {
                int n = Sites.Length;
                int hashSize = HullHash.Length;

                double minX = double.PositiveInfinity;
                double minY = double.PositiveInfinity;
                double maxX = double.NegativeInfinity;
                double maxY = double.NegativeInfinity;

                for (int i = 0; i < n; i++)
                {
                    double x = Sites[i].X;
                    double y = Sites[i].Y;
                    if (x < minX) minX = x;
                    if (y < minY) minY = y;
                    if (x > maxX) maxX = x;
                    if (y > maxY) maxY = y;
                    Ids[i] = i;
                }

                double cx = (minX + maxX) * 0.5;
                double cy = (minY + maxY) * 0.5;

                double minDist = double.PositiveInfinity;
                int i0 = 0;
                for (int i = 0; i < n; i++)
                {
                    double d = DistSq(cx, cy, Sites[i].X, Sites[i].Y);
                    if (d < minDist)
                    {
                        i0 = i;
                        minDist = d;
                    }
                }

                double i0x = Sites[i0].X;
                double i0y = Sites[i0].Y;

                minDist = double.PositiveInfinity;
                int i1 = -1;
                for (int i = 0; i < n; i++)
                {
                    if (i == i0) continue;
                    double d = DistSq(i0x, i0y, Sites[i].X, Sites[i].Y);
                    if (d < minDist && d > 0.0)
                    {
                        i1 = i;
                        minDist = d;
                    }
                }

                if (i1 < 0)
                {
                    Counts[0] = 0;
                    Counts[1] = 0;
                    return;
                }

                double i1x = Sites[i1].X;
                double i1y = Sites[i1].Y;

                double minRadius = double.PositiveInfinity;
                int i2 = -1;
                for (int i = 0; i < n; i++)
                {
                    if (i == i0 || i == i1) continue;
                    double r = CircumradiusSq(i0x, i0y, i1x, i1y, Sites[i].X, Sites[i].Y);
                    if (r < minRadius)
                    {
                        i2 = i;
                        minRadius = r;
                    }
                }

                if (minRadius == double.PositiveInfinity || i2 < 0)
                {
                    Counts[0] = 0;
                    Counts[1] = 0;
                    return;
                }

                double i2x = Sites[i2].X;
                double i2y = Sites[i2].Y;

                if (Orient2DFast(i0x, i0y, i1x, i1y, i2x, i2y) > 0.0)
                {
                    int tmp = i1; i1 = i2; i2 = tmp;
                    double tx = i1x; i1x = i2x; i2x = tx;
                    double ty = i1y; i1y = i2y; i2y = ty;
                }

                Circumcenter(i0x, i0y, i1x, i1y, i2x, i2y, out double centerX, out double centerY);

                for (int i = 0; i < n; i++)
                {
                    Dists[i] = DistSq(Sites[i].X, Sites[i].Y, centerX, centerY);
                }

                QuicksortIterative(0, n - 1);

                int hullStart = i0;
                int hullCount = 3;

                HullNext[i0] = i1; HullPrev[i2] = i1;
                HullNext[i1] = i2; HullPrev[i0] = i2;
                HullNext[i2] = i0; HullPrev[i1] = i0;

                HullTri[i0] = 0;
                HullTri[i1] = 1;
                HullTri[i2] = 2;

                for (int i = 0; i < hashSize; i++) HullHash[i] = -1;
                HullHash[HashKey(i0x, i0y, centerX, centerY, hashSize)] = i0;
                HullHash[HashKey(i1x, i1y, centerX, centerY, hashSize)] = i1;
                HullHash[HashKey(i2x, i2y, centerX, centerY, hashSize)] = i2;

                int trianglesLen = 0;
                AddTriangle(ref trianglesLen, i0, i1, i2, -1, -1, -1);

                double xp = double.NaN;
                double yp = double.NaN;

                for (int k = 0; k < n; k++)
                {
                    int i = Ids[k];
                    double x = Sites[i].X;
                    double y = Sites[i].Y;

                    if (k > 0 && Math.Abs(x - xp) <= Epsilon && Math.Abs(y - yp) <= Epsilon)
                        continue;
                    xp = x;
                    yp = y;

                    if (i == i0 || i == i1 || i == i2)
                        continue;

                    int start = 0;
                    int key = HashKey(x, y, centerX, centerY, hashSize);
                    for (int j = 0; j < hashSize; j++)
                    {
                        start = HullHash[(key + j) % hashSize];
                        if (start != -1 && start != HullNext[start])
                            break;
                    }

                    start = HullPrev[start];
                    int e = start;
                    int q;
                    while (true)
                    {
                        q = HullNext[e];
                        if (Orient2DFast(x, y, Sites[e].X, Sites[e].Y, Sites[q].X, Sites[q].Y) > 0.0)
                            break;
                        e = q;
                        if (e == start)
                        {
                            e = -1;
                            break;
                        }
                    }

                    if (e == -1)
                        continue;

                    int t = AddTriangle(ref trianglesLen, e, i, HullNext[e], -1, -1, HullTri[e]);
                    HullTri[i] = Legalize(t + 2, ref hullStart);
                    HullTri[e] = t;
                    hullCount++;

                    int next = HullNext[e];
                    while (true)
                    {
                        q = HullNext[next];
                        if (Orient2DFast(x, y, Sites[next].X, Sites[next].Y, Sites[q].X, Sites[q].Y) <= 0.0)
                            break;
                        t = AddTriangle(ref trianglesLen, next, i, q, HullTri[i], -1, HullTri[next]);
                        HullTri[i] = Legalize(t + 2, ref hullStart);
                        HullNext[next] = next;
                        hullCount--;
                        next = q;
                    }

                    if (e == start)
                    {
                        while (true)
                        {
                            q = HullPrev[e];
                            if (Orient2DFast(x, y, Sites[q].X, Sites[q].Y, Sites[e].X, Sites[e].Y) <= 0.0)
                                break;
                            t = AddTriangle(ref trianglesLen, q, i, e, -1, HullTri[e], HullTri[q]);
                            Legalize(t + 2, ref hullStart);
                            HullTri[q] = t;
                            HullNext[e] = e;
                            hullCount--;
                            e = q;
                        }
                    }

                    hullStart = e;
                    HullPrev[i] = e;
                    HullNext[e] = i;
                    HullPrev[next] = i;
                    HullNext[i] = next;

                    HullHash[HashKey(x, y, centerX, centerY, hashSize)] = i;
                    HullHash[HashKey(Sites[e].X, Sites[e].Y, centerX, centerY, hashSize)] = e;
                }

                // Reverse CW hull into CCW order
                int hNode = hullStart;
                for (int i = hullCount - 1; i >= 0; i--)
                {
                    Hull[i] = hNode;
                    hNode = HullNext[hNode];
                }

                // Convert CW -> canonical CCW
                for (int t = 0; t < trianglesLen; t += 3)
                {
                    OutTriangles[t] = Triangles[t];
                    OutTriangles[t + 1] = Triangles[t + 2];
                    OutTriangles[t + 2] = Triangles[t + 1];

                    OutHalfEdges[t] = RemapSwappedEdge(HalfEdges[t + 2]);
                    OutHalfEdges[t + 1] = RemapSwappedEdge(HalfEdges[t + 1]);
                    OutHalfEdges[t + 2] = RemapSwappedEdge(HalfEdges[t]);
                }

                Counts[0] = trianglesLen;
                Counts[1] = hullCount;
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
            private int AddTriangle(ref int trianglesLen, int i0, int i1, int i2, int a, int b, int c)
            {
                int t = trianglesLen;
                Triangles[t] = i0;
                Triangles[t + 1] = i1;
                Triangles[t + 2] = i2;

                Link(t, a);
                Link(t + 1, b);
                Link(t + 2, c);

                trianglesLen += 3;
                return t;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private void Link(int a, int b)
            {
                HalfEdges[a] = b;
                if (b != -1) HalfEdges[b] = a;
            }

            private int Legalize(int a, ref int hullStart)
            {
                int stackTop = 0;
                int ar;

                while (true)
                {
                    int b = HalfEdges[a];
                    int a0 = a - (a % 3);
                    ar = a0 + ((a + 2) % 3);

                    if (b == -1)
                    {
                        if (stackTop == 0) break;
                        a = EdgeStack[--stackTop];
                        continue;
                    }

                    int b0 = b - (b % 3);
                    int al = a0 + ((a + 1) % 3);
                    int bl = b0 + ((b + 2) % 3);

                    int p0 = Triangles[ar];
                    int pr = Triangles[a];
                    int pl = Triangles[al];
                    int p1 = Triangles[bl];

                    if (InCircleCw(
                        Sites[p0].X, Sites[p0].Y,
                        Sites[pr].X, Sites[pr].Y,
                        Sites[pl].X, Sites[pl].Y,
                        Sites[p1].X, Sites[p1].Y))
                    {
                        Triangles[a] = p1;
                        Triangles[b] = p0;

                        int hbl = HalfEdges[bl];
                        if (hbl == -1)
                        {
                            int e = hullStart;
                            do
                            {
                                if (HullTri[e] == bl)
                                {
                                    HullTri[e] = a;
                                    break;
                                }
                                e = HullPrev[e];
                            } while (e != hullStart);
                        }

                        Link(a, hbl);
                        Link(b, HalfEdges[ar]);
                        Link(ar, bl);

                        int br = b0 + ((b + 1) % 3);
                        EdgeStack[stackTop++] = br;
                    }
                    else
                    {
                        if (stackTop == 0) break;
                        a = EdgeStack[--stackTop];
                    }
                }

                return ar;
            }

            private void QuicksortIterative(int left, int right)
            {
                int top = 0;
                SortStack[top++] = left;
                SortStack[top++] = right;

                while (top > 0)
                {
                    right = SortStack[--top];
                    left = SortStack[--top];

                    while (right - left > 20)
                    {
                        int median = (left + right) >> 1;
                        int i = left + 1;
                        int j = right;
                        SwapIds(median, i);
                        if (Dists[Ids[left]] > Dists[Ids[right]]) SwapIds(left, right);
                        if (Dists[Ids[i]] > Dists[Ids[right]]) SwapIds(i, right);
                        if (Dists[Ids[left]] > Dists[Ids[i]]) SwapIds(left, i);

                        int temp = Ids[i];
                        double tempDist = Dists[temp];
                        while (true)
                        {
                            do i++; while (Dists[Ids[i]] < tempDist);
                            do j--; while (Dists[Ids[j]] > tempDist);
                            if (j < i) break;
                            SwapIds(i, j);
                        }
                        Ids[left + 1] = Ids[j];
                        Ids[j] = temp;

                        if (right - i + 1 >= j - left)
                        {
                            SortStack[top++] = i;
                            SortStack[top++] = right;
                            right = j - 1;
                        }
                        else
                        {
                            SortStack[top++] = left;
                            SortStack[top++] = j - 1;
                            left = i;
                        }
                    }

                    for (int i = left + 1; i <= right; i++)
                    {
                        int temp = Ids[i];
                        double tempDist = Dists[temp];
                        int j = i - 1;
                        while (j >= left && Dists[Ids[j]] > tempDist)
                        {
                            Ids[j + 1] = Ids[j];
                            j--;
                        }
                        Ids[j + 1] = temp;
                    }
                }
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private void SwapIds(int i, int j)
            {
                int tmp = Ids[i];
                Ids[i] = Ids[j];
                Ids[j] = tmp;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static int HashKey(double x, double y, double cx, double cy, int hashSize)
            {
                double dx = x - cx;
                double dy = y - cy;
                double absSum = Math.Abs(dx) + Math.Abs(dy);
                double pa = absSum == 0.0 ? 0.0 : (dy < 0.0 ? 3.0 - (dx / absSum) : 1.0 + (dx / absSum)) * 0.25;
                return (int)(Math.Floor(pa * hashSize) % hashSize);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static double DistSq(double ax, double ay, double bx, double by)
            {
                double dx = ax - bx;
                double dy = ay - by;
                return dx * dx + dy * dy;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static double Orient2DFast(double ax, double ay, double bx, double by, double cx, double cy)
            {
                return (ax - cx) * (by - cy) - (ay - cy) * (bx - cx);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static bool InCircleCw(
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
            private static double CircumradiusSq(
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
            private static void Circumcenter(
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
        }
    }
}
#endif
