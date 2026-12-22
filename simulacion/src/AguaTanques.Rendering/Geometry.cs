using System.Numerics;

namespace AguaTanques.Rendering;

/// <summary>Vector de dos componentes en doble precisión, para construir las piezas.</summary>
internal readonly record struct Vec2(double X, double Y)
{
    public double LengthSquared => X * X + Y * Y;
    public double Length => Math.Sqrt(LengthSquared);
    public Vec2 Normalized() => Length > 1e-9 ? new(X / Length, Y / Length) : this;
    public static double Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;
    public static double Cross(Vec2 a, Vec2 b) => a.X * b.Y - a.Y * b.X;
    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec2 operator -(Vec2 a) => new(-a.X, -a.Y);
    public static Vec2 operator *(Vec2 a, double s) => new(a.X * s, a.Y * s);
}

/// <summary>Vector de tres componentes en doble precisión, para construir las piezas.</summary>
internal readonly record struct Vec3(double X, double Y, double Z)
{
    public double LengthSquared => X * X + Y * Y + Z * Z;
    public double Length => Math.Sqrt(LengthSquared);
    public Vec3 Normalized() => Length > 1e-9 ? this * (1 / Length) : this;
    public static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    public static Vec3 Cross(Vec3 a, Vec3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator -(Vec3 a) => new(-a.X, -a.Y, -a.Z);
    public static Vec3 operator *(Vec3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public static implicit operator Vector3(Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);
}

internal readonly record struct Vertex(Vector3 Position, Vector3 Normal, Vector2 Texture);

/// <summary>Malla de triángulos lista para la tarjeta gráfica.</summary>
internal sealed class Mesh(Vertex[] vertices, int[] indices)
{
    public Vertex[] Vertices { get; } = vertices;
    public int[] Indices { get; } = indices;
    private readonly Vector3 _low = vertices.Aggregate(new Vector3(float.MaxValue), (m, v) => Vector3.Min(m, v.Position));
    private readonly Vector3 _high = vertices.Aggregate(new Vector3(float.MinValue), (m, v) => Vector3.Max(m, v.Position));
    public Vector3 Low => _low;
    public Vector3 High => _high;

    /// <summary>Distancia a la que el rayo toca la malla, o infinito.</summary>
    public float Hit(Vector3 origin, Vector3 direction)
    {
        var a = (_low - origin) / direction;
        var b = (_high - origin) / direction;
        var (enter, exit) = (Vector3.Min(a, b), Vector3.Max(a, b));
        if (Math.Max(enter.X, Math.Max(enter.Y, enter.Z)) > Math.Min(exit.X, Math.Min(exit.Y, exit.Z))) return float.PositiveInfinity;

        var best = float.PositiveInfinity;
        for (var i = 0; i < Indices.Length; i += 3)
        {
            var corner = Vertices[Indices[i]].Position;
            var e1 = Vertices[Indices[i + 1]].Position - corner;
            var e2 = Vertices[Indices[i + 2]].Position - corner;
            var p = Vector3.Cross(direction, e2);
            var determinant = Vector3.Dot(e1, p);
            if (Math.Abs(determinant) < 1e-12f) continue;
            var t = origin - corner;
            var u = Vector3.Dot(t, p) / determinant;
            if (u is < 0 or > 1) continue;
            var q = Vector3.Cross(t, e1);
            var v = Vector3.Dot(direction, q) / determinant;
            if (v < 0 || u + v > 1) continue;
            var distance = Vector3.Dot(e2, q) / determinant;
            if (distance > 0 && distance < best) best = distance;
        }
        return best;
    }
}
