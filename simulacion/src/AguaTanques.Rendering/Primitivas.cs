using System.Numerics;

namespace AguaTanques.Rendering;

/// <summary>
/// Formas básicas del prototipo, con el eje Y hacia arriba y medidas en metros. Todas se generan por código
/// (no hay archivos de modelo), igual que en el proyecto del mando.
/// </summary>
internal static class Primitivas
{
    /// <summary>Cilindro de radio 1 entre y = 0 e y = 1 (se escala con la matriz de la pieza).</summary>
    public static Mesh Cilindro(int segmentos = 64, bool tapaAbajo = true, bool tapaArriba = true, double desde = 0, double hasta = Math.Tau)
    {
        var b = new MeshBuilder();
        var parcial = hasta - desde < Math.Tau - 1e-6;
        int? anteriorAbajo = null, anteriorArriba = null;
        for (var s = 0; s <= segmentos; s++)
        {
            var a = desde + (hasta - desde) * s / segmentos;
            var (sin, cos) = Math.SinCos(a);
            var normal = new Vec3(cos, 0, sin);
            var u = (double)s / segmentos;
            var abajo = b.Add(new Vec3(cos, 0, sin), normal, new Vec2(u, 1));
            var arriba = b.Add(new Vec3(cos, 1, sin), normal, new Vec2(u, 0));
            if (anteriorAbajo is { } pa && anteriorArriba is { } pr) b.Quad(pa, abajo, arriba, pr);
            (anteriorAbajo, anteriorArriba) = (abajo, arriba);
        }
        if (tapaAbajo) Tapa(b, 0, -1, segmentos, desde, hasta);
        if (tapaArriba) Tapa(b, 1, 1, segmentos, desde, hasta);
        if (parcial)
        {
            // Caras planas del corte, para ver el interior en la vista "en corte".
            foreach (var a in new[] { desde, hasta })
            {
                var (sin, cos) = Math.SinCos(a);
                var lado = a == desde ? -1 : 1;
                var normal = new Vec3(-sin * lado, 0, cos * lado);
                b.Quad(b.Add(new Vec3(0, 0, 0), normal), b.Add(new Vec3(cos, 0, sin), normal),
                       b.Add(new Vec3(cos, 1, sin), normal), b.Add(new Vec3(0, 1, 0), normal));
            }
        }
        return b.Build();
    }

    private static void Tapa(MeshBuilder b, double y, double ny, int segmentos, double desde, double hasta)
    {
        var normal = new Vec3(0, ny, 0);
        var centro = b.Add(new Vec3(0, y, 0), normal, new Vec2(.5, .5));
        int? anterior = null;
        for (var s = 0; s <= segmentos; s++)
        {
            var a = desde + (hasta - desde) * s / segmentos;
            var (sin, cos) = Math.SinCos(a);
            var actual = b.Add(new Vec3(cos, y, sin), normal, new Vec2(.5 + cos / 2, .5 - sin / 2));
            if (anterior is { } p) b.Triangle(centro, p, actual);
            anterior = actual;
        }
    }

    /// <summary>Tubo hueco (anillo con espesor) de radio exterior 1 e interior <paramref name="interior"/>, entre y = 0 e y = 1.</summary>
    public static Mesh Anillo(double interior, int segmentos = 64)
    {
        var b = new MeshBuilder();
        for (var s = 0; s < segmentos; s++)
        {
            var (s0, c0) = Math.SinCos(Math.Tau * s / segmentos);
            var (s1, c1) = Math.SinCos(Math.Tau * (s + 1) / segmentos);
            // Exterior, interior, arriba y abajo.
            b.Quad(b.Add(new(c0, 0, s0), new(c0, 0, s0)), b.Add(new(c1, 0, s1), new(c1, 0, s1)), b.Add(new(c1, 1, s1), new(c1, 0, s1)), b.Add(new(c0, 1, s0), new(c0, 0, s0)));
            b.Quad(b.Add(new(c0 * interior, 0, s0 * interior), new(-c0, 0, -s0)), b.Add(new(c0 * interior, 1, s0 * interior), new(-c0, 0, -s0)),
                   b.Add(new(c1 * interior, 1, s1 * interior), new(-c1, 0, -s1)), b.Add(new(c1 * interior, 0, s1 * interior), new(-c1, 0, -s1)));
            var up = new Vec3(0, 1, 0);
            b.Quad(b.Add(new(c0, 1, s0), up), b.Add(new(c1, 1, s1), up), b.Add(new(c1 * interior, 1, s1 * interior), up), b.Add(new(c0 * interior, 1, s0 * interior), up));
            var down = new Vec3(0, -1, 0);
            b.Quad(b.Add(new(c0, 0, s0), down), b.Add(new(c0 * interior, 0, s0 * interior), down), b.Add(new(c1 * interior, 0, s1 * interior), down), b.Add(new(c1, 0, s1), down));
        }
        return b.Build();
    }

    /// <summary>Cono con la punta en y = 0 y la base de radio 1 en y = −1 (abierto: es un haz).</summary>
    public static Mesh Cono(int segmentos = 48)
    {
        var b = new MeshBuilder();
        for (var s = 0; s < segmentos; s++)
        {
            var (s0, c0) = Math.SinCos(Math.Tau * s / segmentos);
            var (s1, c1) = Math.SinCos(Math.Tau * (s + 1) / segmentos);
            var (sm, cm) = Math.SinCos(Math.Tau * (s + .5) / segmentos);
            b.Triangle(b.Add(new(0, 0, 0), new(cm, 1, sm)), b.Add(new(c0, -1, s0), new(c0, 1, s0)), b.Add(new(c1, -1, s1), new(c1, 1, s1)));
        }
        return b.Build();
    }

    /// <summary>
    /// Caja de 1 × 1 × 1 centrada en el origen. Solo la cara <paramref name="caraTextura"/> (por defecto la de arriba)
    /// lleva la textura completa; las demás toman el color de la esquina del dibujo.
    /// </summary>
    public static Mesh Caja(double bisel = 0, Vec3? caraTextura = null)
    {
        var textura = caraTextura ?? new Vec3(0, 1, 0);
        var b = new MeshBuilder();
        Cara(new(0, 0, 1), new(1, 0, 0), new(0, 1, 0));
        Cara(new(0, 0, -1), new(-1, 0, 0), new(0, 1, 0));
        Cara(new(1, 0, 0), new(0, 0, -1), new(0, 1, 0));
        Cara(new(-1, 0, 0), new(0, 0, 1), new(0, 1, 0));
        Cara(new(0, 1, 0), new(1, 0, 0), new(0, 0, -1));
        Cara(new(0, -1, 0), new(1, 0, 0), new(0, 0, 1));
        return b.Build();

        void Cara(Vec3 n, Vec3 u, Vec3 v)
        {
            var c = n * .5;
            // Normales ligeramente abiertas en las esquinas: dan un brillo de canto redondeado sin más geometría.
            Vec3 N(double su, double sv) => (n + (u * su + v * sv) * bisel).Normalized();
            var conTextura = Vec3.Dot(n, textura) > .99;
            Vec2 T(double x, double y) => conTextura ? new(x, y) : new(.004, .004);
            b.Quad(b.Add(c - u * .5 - v * .5, N(-1, -1), T(0, 1)), b.Add(c + u * .5 - v * .5, N(1, -1), T(1, 1)),
                   b.Add(c + u * .5 + v * .5, N(1, 1), T(1, 0)), b.Add(c - u * .5 + v * .5, N(-1, 1), T(0, 0)));
        }
    }

    /// <summary>Esfera de radio 1.</summary>
    public static Mesh Esfera(int segmentos = 32)
    {
        var b = new MeshBuilder();
        var anillos = segmentos / 2;
        for (var i = 0; i < anillos; i++)
            for (var s = 0; s < segmentos; s++)
            {
                Vec3 P(int a, int r)
                {
                    var (st, ct) = Math.SinCos(Math.PI * r / anillos);
                    var (sp, cp) = Math.SinCos(Math.Tau * a / segmentos);
                    return new Vec3(st * cp, ct, st * sp);
                }
                var (p0, p1, p2, p3) = (P(s, i), P(s + 1, i), P(s + 1, i + 1), P(s, i + 1));
                b.Quad(b.Add(p0, p0), b.Add(p1, p1), b.Add(p2, p2), b.Add(p3, p3));
            }
        return b.Build();
    }

    /// <summary>Matriz que lleva el cilindro unidad (eje Y de 0 a 1) al segmento entre <paramref name="a"/> y <paramref name="b"/>.</summary>
    public static Matrix4x4 Segmento(Vector3 a, Vector3 b, float radio)
    {
        var eje = b - a;
        var largo = eje.Length();
        if (largo < 1e-5f) return Matrix4x4.CreateScale(0);
        var dir = eje / largo;
        var giro = Vector3.Dot(dir, Vector3.UnitY) switch
        {
            > .9999f => Matrix4x4.Identity,
            < -.9999f => Matrix4x4.CreateRotationX(MathF.PI),
            _ => Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(Vector3.UnitY, dir)), MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.UnitY, dir), -1, 1)))
        };
        return Matrix4x4.CreateScale(radio, largo, radio) * giro * Matrix4x4.CreateTranslation(a);
    }

    /// <summary>Puntos de una curva de Bézier cuadrática: sirve para que los cables cuelguen.</summary>
    public static Vector3[] Curva(Vector3 a, Vector3 control, Vector3 b, int tramos)
    {
        var puntos = new Vector3[tramos + 1];
        for (var i = 0; i <= tramos; i++)
        {
            var t = i / (float)tramos;
            puntos[i] = (1 - t) * (1 - t) * a + 2 * (1 - t) * t * control + t * t * b;
        }
        return puntos;
    }
}
