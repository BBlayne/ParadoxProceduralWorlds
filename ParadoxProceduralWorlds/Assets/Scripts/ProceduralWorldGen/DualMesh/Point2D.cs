using System;
using System.Runtime.CompilerServices;
#if UNITY_5_3_OR_NEWER
using UnityEngine;
#endif

namespace ProceduralWorldGen.DualMesh
{
    /// <summary>
    /// Engine-agnostic, blittable 2D double-precision point used by dual-mesh construction
    /// and geometric predicates. Compatible with Unity Burst jobs.
    /// </summary>
    public readonly struct Point2D : IEquatable<Point2D>
    {
        public readonly double X;
        public readonly double Y;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Point2D(double x, double y)
        {
            X = x;
            Y = y;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Point2D operator +(Point2D a, Point2D b) => new Point2D(a.X + b.X, a.Y + b.Y);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Point2D operator -(Point2D a, Point2D b) => new Point2D(a.X - b.X, a.Y - b.Y);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Point2D operator *(Point2D a, double s) => new Point2D(a.X * s, a.Y * s);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Point2D operator /(Point2D a, double s) => new Point2D(a.X / s, a.Y / s);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static double DistanceSquared(Point2D a, Point2D b)
        {
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            return dx * dx + dy * dy;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static double Distance(Point2D a, Point2D b) => Math.Sqrt(DistanceSquared(a, b));

        public bool Equals(Point2D other) => X.Equals(other.X) && Y.Equals(other.Y);
        public override bool Equals(object obj) => obj is Point2D other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                return (X.GetHashCode() * 397) ^ Y.GetHashCode();
            }
        }

        public override string ToString() => $"({X:F3}, {Y:F3})";

#if UNITY_5_3_OR_NEWER
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vector2 ToVector2() => new Vector2((float)X, (float)Y);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vector3 ToVector3(float z = 0f) => new Vector3((float)X, (float)Y, z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Point2D FromVector2(Vector2 v) => new Point2D(v.x, v.y);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Point2D FromVector3(Vector3 v) => new Point2D(v.x, v.y);
#endif
    }

    /// <summary>
    /// Engine-agnostic, blittable 3D double-precision point/unit vector used by true spherical dual meshes
    /// (North = +Y, East = +X, Prime Meridian = -Z).
    /// </summary>
    public readonly struct Point3D : IEquatable<Point3D>
    {
        public readonly double X;
        public readonly double Y;
        public readonly double Z;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Point3D(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Point3D operator +(Point3D a, Point3D b) => new Point3D(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Point3D operator -(Point3D a, Point3D b) => new Point3D(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Point3D operator *(Point3D a, double s) => new Point3D(a.X * s, a.Y * s, a.Z * s);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static double Dot(Point3D a, Point3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static double DistanceSquared(Point3D a, Point3D b)
        {
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            double dz = a.Z - b.Z;
            return dx * dx + dy * dy + dz * dz;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Point3D Normalized()
        {
            double len = Math.Sqrt(X * X + Y * Y + Z * Z);
            if (len < 1e-12) return new Point3D(0.0, 1.0, 0.0);
            double inv = 1.0 / len;
            return new Point3D(X * inv, Y * inv, Z * inv);
        }

        public bool Equals(Point3D other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);
        public override bool Equals(object obj) => obj is Point3D other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int h = X.GetHashCode();
                h = (h * 397) ^ Y.GetHashCode();
                return (h * 397) ^ Z.GetHashCode();
            }
        }

        public override string ToString() => $"({X:F4}, {Y:F4}, {Z:F4})";

#if UNITY_5_3_OR_NEWER
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vector3 ToVector3(float scale = 1f) => new Vector3((float)(X * scale), (float)(Y * scale), (float)(Z * scale));
#endif
    }
}
