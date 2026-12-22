using System.Numerics;

namespace AguaTanques.Rendering;

/// <summary>
/// Constructor de mallas sueltas para la electrónica: cajas, cilindros, tubos (cables, patas) y cabezas de conector, todo en un
/// solo búfer. Las medidas pueden ir en cualquier unidad (milímetros del plano de la mesa o metros del mundo).
/// </summary>
internal sealed class Forma
{
    private readonly MeshBuilder _b = new();

    private static Vec3 V(Vector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>Caja alineada con los ejes.</summary>
    public Forma Caja(Vector3 centro, Vector3 tam)
    {
        var (hx, hy, hz) = (tam.X / 2, tam.Y / 2, tam.Z / 2);
        Cara(centro, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, hx, hy, hz);
        return this;
    }

    private void Cara(Vector3 c, Vector3 ex, Vector3 ey, Vector3 ez, float hx, float hy, float hz)
    {
        // Seis caras planas de una caja con ejes (ex, ey, ez) y semiejes (hx, hy, hz).
        void Q(Vector3 n, Vector3 u, Vector3 v, float hu, float hv, float hn)
        {
            var centro = c + n * hn;
            var (a, b, cc, d) = (centro - u * hu - v * hv, centro + u * hu - v * hv, centro + u * hu + v * hv, centro - u * hu + v * hv);
            _b.Quad(_b.Add(V(a), V(n)), _b.Add(V(b), V(n)), _b.Add(V(cc), V(n)), _b.Add(V(d), V(n)));
        }
        Q(ex, ey, ez, hy, hz, hx); Q(-ex, ey, ez, hy, hz, hx);
        Q(ey, ex, ez, hx, hz, hy); Q(-ey, ex, ez, hx, hz, hy);
        Q(ez, ex, ey, hx, hy, hz); Q(-ez, ex, ey, hx, hy, hz);
    }

    /// <summary>Caja que nace en <paramref name="baseCentro"/> y se extiende <paramref name="largo"/> en la dirección <paramref name="dir"/> (cabeza de conector).</summary>
    public Forma CajaEje(Vector3 baseCentro, Vector3 dir, float largo, float ancho)
    {
        dir = Vector3.Normalize(dir);
        var aux = MathF.Abs(dir.Y) > .9f ? Vector3.UnitX : Vector3.UnitY;
        var u = Vector3.Normalize(Vector3.Cross(aux, dir));
        var w = Vector3.Cross(dir, u);
        Cara(baseCentro + dir * largo / 2, u, dir, w, ancho / 2, largo / 2, ancho / 2);
        return this;
    }

    /// <summary>Cilindro vertical (eje Y) con tapas.</summary>
    public Forma Cilindro(Vector3 baseCentro, float radio, float alto, int lados = 14)
    {
        var puntos = new List<Vector3> { baseCentro, baseCentro + new Vector3(0, alto, 0) };
        return Tubo(puntos, radio, lados);
    }

    /// <summary>Tubo de sección circular a lo largo de una polilínea (con tapas planas).</summary>
    public Forma Tubo(IReadOnlyList<Vector3> pts, float radio, int lados = 6, bool tapas = true)
    {
        if (pts.Count < 2) return this;
        var anillos = new int[pts.Count][];
        var normal = Vector3.Zero;
        for (var i = 0; i < pts.Count; i++)
        {
            var t = pts[Math.Min(i + 1, pts.Count - 1)] - pts[Math.Max(i - 1, 0)];
            if (t.LengthSquared() < 1e-12f) t = Vector3.UnitY;
            t = Vector3.Normalize(t);
            if (i == 0)
            {
                var aux = MathF.Abs(t.Y) > .9f ? Vector3.UnitX : Vector3.UnitY;
                normal = Vector3.Normalize(Vector3.Cross(aux, t));
            }
            else
            {
                normal -= t * Vector3.Dot(normal, t);
                normal = normal.LengthSquared() < 1e-12f ? Vector3.Normalize(Vector3.Cross(Vector3.UnitY, t)) : Vector3.Normalize(normal);
            }
            var binormal = Vector3.Cross(t, normal);
            anillos[i] = new int[lados];
            for (var s = 0; s < lados; s++)
            {
                var a = Math.Tau * s / lados;
                var dir = normal * (float)Math.Cos(a) + binormal * (float)Math.Sin(a);
                anillos[i][s] = _b.Add(V(pts[i] + dir * radio), V(dir));
            }
        }
        for (var i = 0; i < pts.Count - 1; i++)
            for (var s = 0; s < lados; s++)
            {
                var n = (s + 1) % lados;
                _b.Quad(anillos[i][s], anillos[i][n], anillos[i + 1][n], anillos[i + 1][s]);
            }
        if (tapas)
        {
            Tapa(pts[0], Vector3.Normalize(pts[0] - pts[1]), anillos[0]);
            Tapa(pts[^1], Vector3.Normalize(pts[^1] - pts[^2]), anillos[^1]);
        }
        return this;

        void Tapa(Vector3 centro, Vector3 n, int[] anillo)
        {
            var c = _b.Add(V(centro), V(n));
            for (var s = 0; s < anillo.Length; s++)
            {
                var (a, b) = (_b.Add(_vertexPos(anillo[s]), V(n)), _b.Add(_vertexPos(anillo[(s + 1) % anillo.Length]), V(n)));
                _b.Triangle(c, a, b);
            }
        }
    }

    private Vec3 _vertexPos(int i) => _b.Posicion(i);

    public Mesh Construir() => _b.Build();

    /// <summary>Malla mínima (un triángulo diminuto) para piezas cuya forma se genera después.</summary>
    public static Mesh Vacia() => new Forma().Caja(Vector3.Zero, new Vector3(1e-4f)).Construir();

    // ---- Rutas -------------------------------------------------------------------------------------------------------

    /// <summary>Polilínea con los codos redondeados (curva cuadrática de radio <paramref name="radio"/> en cada esquina).</summary>
    public static List<Vector3> Codos(IReadOnlyList<Vector3> pts, float radio, int n = 6)
    {
        var limpios = new List<Vector3> { pts[0] };
        foreach (var p in pts.Skip(1))
            if (Vector3.Distance(p, limpios[^1]) > radio * .05f) limpios.Add(p);
        var r = new List<Vector3> { limpios[0] };
        for (var i = 1; i < limpios.Count - 1; i++)
        {
            var (antes, p, despues) = (limpios[i - 1], limpios[i], limpios[i + 1]);
            var (d1, d2) = (p - antes, despues - p);
            var corte = MathF.Min(radio, MathF.Min(d1.Length(), d2.Length()) / 2);
            var a = p - Vector3.Normalize(d1) * corte;
            var b = p + Vector3.Normalize(d2) * corte;
            for (var s = 0; s <= n; s++)
            {
                var t = s / (float)n;
                r.Add((1 - t) * (1 - t) * a + 2 * (1 - t) * t * p + t * t * b);
            }
        }
        r.Add(limpios[^1]);
        return r;
    }
}
