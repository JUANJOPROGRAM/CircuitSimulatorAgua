using System.Numerics;

namespace AguaTanques.Rendering;

/// <summary>Acumula vértices y triángulos, orientando cada cara según sus normales.</summary>
internal sealed class MeshBuilder
{
    private readonly List<Vec3> _positions = [];
    private readonly List<Vec3> _normals = [];
    private readonly List<Vec2> _textures = [];
    private readonly List<int> _indices = [];

    public int Add(Vec3 position, Vec3 normal, Vec2 texture = default)
    {
        if (normal.LengthSquared > 1e-12) normal = normal.Normalized(); else normal = new Vec3(0, 0, 1);
        _positions.Add(position);
        _normals.Add(normal);
        _textures.Add(texture);
        return _positions.Count - 1;
    }

    public Vec3 Posicion(int i) => _positions[i];

    public void Triangle(int a, int b, int c)
    {
        var face = Vec3.Cross(_positions[b] - _positions[a], _positions[c] - _positions[a]);
        if (face.LengthSquared < 1e-16) return;
        var facing = Vec3.Dot(face, _normals[a] + _normals[b] + _normals[c]) >= 0;
        _indices.Add(a);
        _indices.Add(facing ? b : c);
        _indices.Add(facing ? c : b);
    }

    public void Quad(int a, int b, int c, int d) { Triangle(a, b, c); Triangle(a, c, d); }

    public Mesh Build() => new(
        [.. _positions.Select((p, i) => new Vertex(p, _normals[i], new Vector2((float)_textures[i].X, (float)_textures[i].Y)))], [.. _indices]);
}

/// <summary>Primitivas con las que se construyen las piezas del mando.</summary>
internal static class MeshTools
{
    /// <summary>Sólido de revolución alrededor de Z. El perfil (radio, altura) va de la base exterior al centro superior.</summary>
    public static Mesh Lathe(IReadOnlyList<Vec2> profile, int segments, double textureRadius = 1, Func<double, int, double>? radius = null)
    {
        var builder = new MeshBuilder();
        var faces = new Vec2[profile.Count - 1];
        for (var i = 0; i < faces.Length; i++)
        {
            var tangent = profile[i + 1] - profile[i];
            faces[i] = new Vec2(tangent.Y, -tangent.X);
            if (faces[i].LengthSquared > 1e-12) faces[i] = faces[i].Normalized();
        }

        for (var i = 0; i < faces.Length; i++)
        {
            var lower = i > 0 && Vec2.Dot(faces[i - 1], faces[i]) > .6 ? faces[i - 1] + faces[i] : faces[i];
            var upper = i < faces.Length - 1 && Vec2.Dot(faces[i + 1], faces[i]) > .6 ? faces[i + 1] + faces[i] : faces[i];
            var previous = (-1, -1);
            for (var s = 0; s <= segments; s++)
            {
                var angle = Math.Tau * s / segments;
                var current = (Vertex(i, lower, angle), Vertex(i + 1, upper, angle));
                if (s > 0) builder.Quad(previous.Item1, current.Item1, current.Item2, previous.Item2);
                previous = current;
            }
        }
        return builder.Build();

        int Vertex(int index, Vec2 normal, double angle)
        {
            var r = profile[index].X * (radius?.Invoke(angle, index) ?? 1);
            var (sin, cos) = Math.SinCos(angle);
            return builder.Add(
                new Vec3(r * cos, r * sin, profile[index].Y),
                new Vec3(normal.X * cos, normal.X * sin, normal.Y),
                new Vec2(.5 + r * cos / textureRadius / 2, .5 - r * sin / textureRadius / 2));
        }
    }

    /// <summary>Extruye un contorno convexo con el canto superior redondeado.</summary>
    public static Mesh Extrude(IReadOnlyList<Vec2> outline, double bottom, double top, double bevel, double dome = 0)
    {
        const int steps = 5;
        var builder = new MeshBuilder();
        var count = outline.Count;
        var normals = OutlineNormals(outline);
        var center = new Vec2(outline.Average(p => p.X), outline.Average(p => p.Y));
        var half = Math.Max(outline.Max(p => Math.Abs(p.X - center.X)), outline.Max(p => Math.Abs(p.Y - center.Y)));

        var rings = new List<(double Inset, double Z, double Tilt)> { (0, bottom, 0) };
        for (var i = 0; i <= steps; i++)
        {
            var angle = Math.PI / 2 * i / steps;
            rings.Add((bevel * (1 - Math.Cos(angle)), top - bevel + bevel * Math.Sin(angle), angle));
        }

        var previous = new int[count];
        for (var r = 0; r < rings.Count; r++)
        {
            var current = new int[count];
            for (var i = 0; i < count; i++)
            {
                var point = outline[i] - normals[i] * rings[r].Inset;
                current[i] = builder.Add(
                    new Vec3(point.X, point.Y, rings[r].Z),
                    new Vec3(normals[i].X * Math.Cos(rings[r].Tilt), normals[i].Y * Math.Cos(rings[r].Tilt), Math.Sin(rings[r].Tilt)),
                    Texture(point));
            }
            if (r > 0)
                for (var i = 0; i < count; i++)
                    builder.Quad(previous[i], previous[(i + 1) % count], current[(i + 1) % count], current[i]);
            previous = current;
        }

        var middle = builder.Add(new Vec3(center.X, center.Y, top + dome), new Vec3(0, 0, 1), Texture(center));
        for (var i = 0; i < count; i++) builder.Triangle(previous[i], previous[(i + 1) % count], middle);
        return builder.Build();

        Vec2 Texture(Vec2 p) => new(.5 + (p.X - center.X) / half / 2, .5 - (p.Y - center.Y) / half / 2);
    }

    /// <summary>
    /// Recorre un camino en el plano XY con una sección cerrada (normal del camino, Z) y extremos redondeados.
    /// Con <paramref name="straighten"/> cerca de 1 la sección se mantiene vertical, para que las piezas anchas no se plieguen.
    /// <paramref name="deform"/> retoca cada punto para afinar o inclinar la pieza.
    /// </summary>
    public static Mesh Sweep(IReadOnlyList<Vec2> path, IReadOnlyList<Vec2> section, double roundLength, double straighten = 0, Func<Vec3, Vec3>? deform = null)
    {
        var rows = path.Count;
        var columns = section.Count;
        var center = new Vec2(section.Average(p => p.X), section.Average(p => p.Y));
        var lengths = new double[rows];
        for (var i = 1; i < rows; i++) lengths[i] = lengths[i - 1] + (path[i] - path[i - 1]).Length;
        var total = lengths[^1];
        var grid = new Vec3[rows, columns];
        var axis = new Vec3[rows];
        for (var i = 0; i < rows; i++)
        {
            var tangent = path[Math.Min(i + 1, rows - 1)] - path[Math.Max(i - 1, 0)];
            tangent = tangent.Normalized();
            var normal = new Vec2(-tangent.Y, tangent.X);
            if (normal.Y < 0) normal = -normal;
            normal = normal * (1 - straighten) + new Vec2(0, straighten);
            normal = normal.Normalized();
            var edge = Math.Min(lengths[i], total - lengths[i]) / roundLength;
            var size = edge >= 1 ? 1 : Math.Max(.03, Math.Sqrt(1 - (1 - edge) * (1 - edge)));
            axis[i] = new Vec3(path[i].X + normal.X * center.X, path[i].Y + normal.Y * center.X, center.Y);
            for (var j = 0; j < columns; j++)
            {
                var n = center.X + (section[j].X - center.X) * size;
                var z = center.Y + (section[j].Y - center.Y) * size;
                grid[i, j] = new Vec3(path[i].X + normal.X * n, path[i].Y + normal.Y * n, z);
                if (deform is not null) grid[i, j] = deform(grid[i, j]);
            }
            if (deform is not null) axis[i] = deform(axis[i]);
        }

        var orientation = 0d;
        var normals = new Vec3[rows, columns];
        for (var i = 0; i < rows; i++)
            for (var j = 0; j < columns; j++)
            {
                var along = grid[Math.Min(i + 1, rows - 1), j] - grid[Math.Max(i - 1, 0), j];
                var around = grid[i, (j + 1) % columns] - grid[i, (j + columns - 1) % columns];
                normals[i, j] = Vec3.Cross(along, around);
                if (normals[i, j].LengthSquared > 0) normals[i, j] = normals[i, j].Normalized();
                orientation += Vec3.Dot(normals[i, j], grid[i, j] - axis[i]);
            }

        var builder = new MeshBuilder();
        for (var i = 0; i < rows; i++)
            for (var j = 0; j < columns; j++)
                builder.Add(grid[i, j], orientation < 0 ? -normals[i, j] : normals[i, j], new Vec2((double)i / rows, (double)j / columns));
        for (var i = 0; i < rows - 1; i++)
            for (var j = 0; j < columns; j++)
            {
                var next = (j + 1) % columns;
                builder.Quad(i * columns + j, (i + 1) * columns + j, (i + 1) * columns + next, i * columns + next);
            }
        return builder.Build();
    }

    /// <summary>Suaviza una lista de puntos con una curva de Catmull-Rom.</summary>
    public static List<Vec2> Smooth(IReadOnlyList<Vec2> points, int steps, bool closed)
    {
        var result = new List<Vec2>();
        var count = points.Count;
        for (var i = 0; i < (closed ? count : count - 1); i++)
        {
            Vec2 At(int k) => closed ? points[(k + count) % count] : points[Math.Clamp(k, 0, count - 1)];
            var (a, b, c, d) = (At(i - 1), At(i), At(i + 1), At(i + 2));
            for (var s = 0; s < steps; s++)
            {
                var t = (double)s / steps;
                result.Add(new Vec2(Blend(a.X, b.X, c.X, d.X, t), Blend(a.Y, b.Y, c.Y, d.Y, t)));
            }
        }
        if (!closed) result.Add(points[^1]);
        return result;

        static double Blend(double a, double b, double c, double d, double t) =>
            .5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t);
    }

    /// <summary>Redondea las esquinas de un polígono convexo.</summary>
    public static List<Vec2> Round(IReadOnlyList<Vec2> corners, double radius, int steps = 6)
    {
        var result = new List<Vec2>();
        for (var i = 0; i < corners.Count; i++)
        {
            var corner = corners[i];
            var before = corners[(i + corners.Count - 1) % corners.Count] - corner;
            var after = corners[(i + 1) % corners.Count] - corner;
            var cut = Math.Min(radius, Math.Min(before.Length, after.Length) * .49);
            before = before.Normalized();
            after = after.Normalized();
            for (var s = 0; s <= steps; s++)
            {
                var t = (double)s / steps;
                result.Add(corner + before * (cut * (1 - t) * (1 - t)) + after * (cut * t * t));
            }
        }
        return result;
    }

    private static Vec2[] OutlineNormals(IReadOnlyList<Vec2> outline)
    {
        var count = outline.Count;
        var area = 0d;
        for (var i = 0; i < count; i++) area += Vec2.Cross(outline[i], outline[(i + 1) % count]);
        var normals = new Vec2[count];
        for (var i = 0; i < count; i++)
        {
            var tangent = outline[(i + 1) % count] - outline[(i + count - 1) % count];
            tangent = tangent.Normalized();
            normals[i] = area > 0 ? new Vec2(tangent.Y, -tangent.X) : new Vec2(-tangent.Y, tangent.X);
        }
        return normals;
    }
}
