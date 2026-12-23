using System.Numerics;

namespace AguaTanques.Rendering;

/// <summary>
/// Escena 3D del prototipo: tanque con agua, sensor ultrasónico con su haz, sonda de temperatura, caja del circuito
/// (Arduino, ESP32, relé, LCD, LED y buzzer) y la minibomba en su cisterna. Mantiene la cámara (giro, zoom y vistas),
/// la selección con el mouse y el arrastre de piezas. No depende de la interfaz ni de la tarjeta gráfica.
/// Las medidas están en metros, con Y hacia arriba; la escena se normaliza a unas 3 unidades de alto para la cámara.
/// </summary>
public sealed partial class EscenaTanque
{
    internal const float CameraDistance = 13;
    private const float AltoNormalizado = 3f;
    private static readonly Rgb SelectedColor = new(231, 60, 78);
    private static readonly Rgb HoverColor = new(112, 120, 136);
    private static readonly Rgb AguaColor = new(38, 120, 215);
    private static readonly Rgb CableMal = new(225, 50, 50);

    private readonly Spring _yaw = new(-18, 90, 17), _pitch = new(14, 90, 17), _zoom = new(1, 110, 20);
    private readonly Spring _focoX = new(0, 90, 19), _focoY = new(0, 90, 19), _focoZ = new(0, 90, 19);
    private readonly List<Pieza> _piezas = [];
    private readonly Dictionary<string, Pieza> _nombres = [];
    private readonly Dictionary<string, Vector3> _resaltes = [];
    private Malla _m = null!;
    private EstadoVisual _estado = new();
    private string[] _lcdMostrado = ["?"];
    private bool _lcdEncendido;
    private float _nivelVisible;
    private double _tiempo;

    private EscenaTanque(GeometriaPrototipo geometria)
    {
        Geometria = geometria;
        Construir();
        ColocarInicial();
        CentrarCamara(inmediato: true);
    }

    /// <summary>Genera la escena. Es rápido, pero puede llamarse fuera del hilo de la interfaz.</summary>
    public static EscenaTanque Crear(GeometriaPrototipo? geometria = null) => new(geometria ?? GeometriaPrototipo.Laboratorio);

    public GeometriaPrototipo Geometria { get; private set; }

    /// <summary>Cambia cada vez que se rehacen las mallas (por ejemplo, al cambiar las medidas del tanque).</summary>
    public int VersionModelo { get; private set; }
    internal IReadOnlyList<Pieza> Piezas => _piezas;

    public float Width { get; private set; } = 1;
    public float Height { get; private set; } = 1;
    public float PixelsPerUnit { get; private set; } = 100;
    public float Escala { get; private set; } = 1;
    internal Matrix4x4 Pose { get; private set; } = Matrix4x4.Identity;
    internal float Tiempo => (float)_tiempo;

    public string? Selected { get; set; }
    public string? Hovered { get; set; }
    public bool Animated { get; set; } = true;

    /// <summary>Vista en corte: se recorta la mitad delantera del tanque y del agua.</summary>
    public bool Corte { get; set; }

    // ---- Posiciones (en metros, plano del piso) ----
    public Vector2 PosTanque { get; set; }
    public Vector2 PosCaja { get; set; }
    public Vector2 PosBomba { get; set; }
    /// <summary>Posición del sensor respecto al eje del tanque (X, Z).</summary>
    public Vector2 OffsetSensor { get; set; }

    /// <summary>Factor de tamaño de la electrónica: en tanques grandes se dibuja más grande para que se vea y se pueda elegir.</summary>
    private float K => (float)Math.Clamp(Geometria.AlturaTanqueM / .45, 1, 4);

    public void Resize(double width, double height) => (Width, Height) = ((float)Math.Max(1, width), (float)Math.Max(1, height));

    /// <summary>Rehace la escena con otras medidas, conservando las posiciones relativas.</summary>
    public void CambiarGeometria(GeometriaPrototipo geometria)
    {
        if (geometria == Geometria) return;
        var reubicar = Math.Abs(geometria.AlturaTanqueM - Geometria.AlturaTanqueM) > 1e-6 || Math.Abs(geometria.MedioX - Geometria.MedioX) > 1e-6;
        Geometria = geometria;
        Construir();
        if (reubicar) ColocarInicial();
        OffsetSensor = LimitarSensor(OffsetSensor);
        CentrarCamara(inmediato: false);
    }

    public void Actualizar(EstadoVisual estado) => _estado = estado;

    private void ColocarInicial()
    {
        var k = K;
        var mx = (float)Geometria.MedioX;
        PosTanque = Vector2.Zero;
        PosCaja = new Vector2(-(mx + MedioMesaX + .09f * k), .06f * k);
        PosBomba = new Vector2(mx + .24f * k, .10f * k);
    }

    // ---- Cámara --------------------------------------------------------------------------------------------------

    public void ShowView(VistaPredefinida vista)
    {
        var (yaw, pitch, zoom) = vista switch
        {
            VistaPredefinida.Superior => (0d, 78d, 1d),
            VistaPredefinida.Corte => (0d, 8d, 1.15d),
            VistaPredefinida.Circuito => (0d, 56d, 2.9d),
            _ => (-18d, 14d, 1d)
        };
        Corte = vista == VistaPredefinida.Corte;
        _yaw.Target = yaw + 360 * Math.Round((_yaw.Target - yaw) / 360);
        _pitch.Target = pitch;
        _zoom.Target = zoom;
        if (vista == VistaPredefinida.Circuito)
        {
            // Encuadra la mesa completa vista desde arriba (con algo de inclinación) para que se lean los pines y los cables.
            _zoom.Target = ZoomParaMesa(pitch);
            (_focoX.Target, _focoY.Target, _focoZ.Target) = (PosCaja.X, AlturaMesa + .012f * K, PosCaja.Y + .015f * K);
        }
        else CentrarCamara(false);
    }

    /// <summary>Zoom con el que la mesa del circuito llena la vista sin salirse (según el tamaño actual de la ventana).</summary>
    private double ZoomParaMesa(double pitch)
    {
        var escala = AltoNormalizado / (float)(Geometria.HsM + .12);
        var ancho = (Math.Max(PosBomba.X + .16f * K, PosTanque.X + (float)Geometria.MedioX) - Math.Min(PosCaja.X - MedioMesaX - .02f * K, PosTanque.X - (float)Geometria.MedioX)) * escala;
        var baseP = Math.Min(Width / (ancho * 1.12f), Height / (AltoNormalizado * 1.3f));
        var p = pitch * Math.PI / 180;
        var anchoMesa = MesaAncho * UMesa * escala;
        var altoMesa = (MesaFondo * Math.Sin(p) + 45 * Math.Cos(p)) * UMesa * escala;
        var z = Math.Min(.94 * Width / (anchoMesa * baseP), .92 * Height / (altoMesa * baseP));
        return Math.Clamp(z, .6, 8);
    }

    private void CentrarCamara(bool inmediato)
    {
        var (minX, maxX) = (Math.Min(PosCaja.X - MedioMesaX, PosTanque.X - (float)Geometria.MedioX), Math.Max(PosBomba.X + .15f * K, PosTanque.X + (float)Geometria.MedioX));
        var cx = (minX + maxX) / 2;
        var cy = (float)Geometria.HsM * .48f;
        (_focoX.Target, _focoY.Target, _focoZ.Target) = (cx, cy, PosTanque.Y);
        if (inmediato) { _focoX.Value = cx; _focoY.Value = cy; _focoZ.Value = PosTanque.Y; }
    }

    public void BeginEntrance() => (_yaw.Value, _zoom.Value) = (-52, .86);

    public void Turn(double yaw, double pitch)
    {
        _yaw.Target += yaw;
        _pitch.Target = Math.Clamp(_pitch.Target + pitch, -10, 88);
    }

    public void Zoom(double steps) => _zoom.Target = Math.Clamp(_zoom.Target * Math.Pow(1.12, steps), .6, 12);

    /// <summary>
    /// Zoom hacia el punto que está bajo el cursor (x, y en píxeles de la vista). Se busca el punto 3D P (pieza visible o, si no hay,
    /// el plano del foco perpendicular a la vista) y se mueve el foco: foco' = P + (foco - P)·(zoom_viejo / zoom_nuevo), de modo que
    /// P queda casi fijo en pantalla. Se aplica sobre los objetivos de los muelles para que siga siendo suave.
    /// </summary>
    public void ZoomEn(double steps, double x, double y)
    {
        var antes = _zoom.Target;
        var despues = Math.Clamp(antes * Math.Pow(1.12, steps), .6, 12);
        _zoom.Target = despues;
        if (Math.Abs(despues - antes) < 1e-9 || PuntoBajoCursor(x, y) is not { } p) return;
        // La distancia efectiva a la escena es inversamente proporcional al zoom.
        var razon = (float)(antes / despues);
        var foco = new Vector3((float)_focoX.Target, (float)_focoY.Target, (float)_focoZ.Target);
        FijarFoco(p + (foco - p) * razon);
    }

    /// <summary>Desplaza el foco en el plano de la pantalla (paneo). dx, dy en píxeles: la escena sigue al cursor.</summary>
    public void Pan(double dx, double dy)
    {
        if (!Matrix4x4.Invert(Rotation(_yaw.Value, _pitch.Value), out var inversa)) return;
        // Desplazamiento en la cámara (la escena se mueve con el cursor, así que el foco va al revés), proporcional al zoom.
        var camara = new Vector3((float)(-dx / PixelsPerUnit), (float)(dy / PixelsPerUnit), 0) / Escala;
        var delta = Vector3.TransformNormal(camara, inversa);
        FijarFoco(new Vector3((float)_focoX.Target, (float)_focoY.Target, (float)_focoZ.Target) + delta);
    }

    /// <summary>Fija el foco objetivo dentro de una caja alrededor de todas las piezas (para no perderse).</summary>
    private void FijarFoco(Vector3 f)
    {
        var (minX, maxX) = (Math.Min(Math.Min(PosCaja.X - MedioMesaX - .05f * K, PosTanque.X - (float)Geometria.MedioX), PosBomba.X - .15f * K), Math.Max(PosBomba.X + .15f * K, PosTanque.X + (float)Geometria.MedioX));
        var (minZ, maxZ) = (Math.Min(Math.Min(PosCaja.Y - MedioMesaZ, PosTanque.Y - (float)Geometria.MedioZ), PosBomba.Y - .15f * K),
                            Math.Max(Math.Max(PosCaja.Y + MedioMesaZ, PosTanque.Y + (float)Geometria.MedioZ), PosBomba.Y + .15f * K));
        var alto = (float)Math.Max(Geometria.AlturaTanqueM, Geometria.HsM) + .1f * K;
        var margen = .25f * Math.Max(maxX - minX, Math.Max(maxZ - minZ, alto));
        _focoX.Target = Math.Clamp(f.X, minX - margen, maxX + margen);
        _focoY.Target = Math.Clamp(f.Y, -margen * .25f, alto + margen);
        _focoZ.Target = Math.Clamp(f.Z, minZ - margen, maxZ + margen);
    }

    /// <summary>Punto 3D (metros) bajo un punto de la vista: la pieza visible más cercana o, si no hay, el plano del foco.</summary>
    private Vector3? PuntoBajoCursor(double x, double y)
    {
        if (!Matrix4x4.Invert(Pose, out var inversa)) return null;
        var (eye, ray) = Rayo(x, y);
        var impactos = Impactos(eye, ray);
        if (impactos.Count > 0)
        {
            var dentro = impactos.Where(c => c.Key is "Agua" or "SensorUltrasonico" or "Ds18b20").OrderBy(c => c.Value).ToList();
            var primero = impactos.MinBy(c => c.Value);
            var t = primero.Key == "Tanque" && dentro.Count > 0 ? dentro[0].Value : primero.Value;
            return Vector3.Transform(eye + ray * t, inversa);
        }
        // Sin pieza: plano que pasa por el foco actual y es perpendicular a la dirección de vista.
        var o = Vector3.Transform(eye, inversa);
        var d = Vector3.TransformNormal(ray, inversa);
        var normal = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, inversa));
        var den = Vector3.Dot(d, normal);
        if (Math.Abs(den) < 1e-6) return null;
        var foco = new Vector3((float)_focoX.Value, (float)_focoY.Value, (float)_focoZ.Value);
        var tp = Vector3.Dot(foco - o, normal) / den;
        return tp < 0 ? null : o + d * tp;
    }

    // ---- Animación -----------------------------------------------------------------------------------------------

    /// <summary>Avanza la animación. El agua siempre se mueve, así que siempre hay algo que dibujar.</summary>
    public void Advance(double elapsed)
    {
        _tiempo += elapsed;
        foreach (var spring in new[] { _yaw, _pitch, _zoom, _focoX, _focoY, _focoZ }) spring.Advance(elapsed, Animated);

        // El nivel visible sigue al real con suavidad (sin saltos cuando la simulación va muy rápida).
        var objetivo = (float)Math.Clamp(_estado.NivelRealM, 0, Geometria.AlturaTanqueM);
        _nivelVisible = Animated ? float.Lerp(_nivelVisible, objetivo, 1 - MathF.Exp((float)-elapsed * 10)) : objetivo;

        Escala = AltoNormalizado / (float)(Geometria.HsM + .12);
        var ancho = (Math.Max(PosBomba.X + .16f * K, PosTanque.X + (float)Geometria.MedioX) - Math.Min(PosCaja.X - MedioMesaX - .02f * K, PosTanque.X - (float)Geometria.MedioX)) * Escala;
        PixelsPerUnit = Math.Max(1, Math.Min(Width / (ancho * 1.12f), Height / (AltoNormalizado * 1.3f)) * (float)_zoom.Value);
        var foco = new Vector3((float)_focoX.Value, (float)_focoY.Value, (float)_focoZ.Value);
        Pose = Matrix4x4.CreateTranslation(-foco) * Matrix4x4.CreateScale(Escala) * Rotation(_yaw.Value, _pitch.Value);

        var amount = Animated ? 1 - MathF.Exp((float)-elapsed * 22) : 1;
        foreach (var componente in _resaltes.Keys.ToArray())
        {
            var target = (componente == Selected ? SelectedColor : componente == Hovered ? HoverColor : (Rgb?)null)?.Linear() ?? Vector3.Zero;
            _resaltes[componente] = Vector3.Lerp(_resaltes[componente], target, amount);
        }
        Colocar();
    }

    internal Matrix4x4 ViewProjection
    {
        get
        {
            const float near = 8, far = 19;
            var view = Matrix4x4.CreateLookAt(new Vector3(0, 0, CameraDistance), Vector3.Zero, Vector3.UnitY);
            var scale = near / CameraDistance / PixelsPerUnit;
            return view * Matrix4x4.CreatePerspective(Width * scale, Height * scale, near, far);
        }
    }

    /// <summary>Plano de la vista en corte, ya transformado a coordenadas de la cámara.</summary>
    internal Vector4 PlanoCorte
    {
        get
        {
            if (!Corte) return new Vector4(0, 0, 0, -1);
            // Plano vertical que pasa por el eje del tanque y mira hacia la cámara (+Z del modelo).
            var punto = Vector3.Transform(new Vector3(PosTanque.X, 0, PosTanque.Y), Pose);
            var normal = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, Pose));
            return new Vector4(normal, -Vector3.Dot(normal, punto));
        }
    }

    // ---- Selección y arrastre ------------------------------------------------------------------------------------

    /// <summary>Componente (o "Tanque" / "Agua") bajo un punto de la vista.</summary>
    public string? ComponenteEn(double x, double y)
    {
        var (eye, ray) = Rayo(x, y);
        var cercanos = Impactos(eye, ray);
        if (cercanos.Count == 0) return null;
        // La pared del tanque no tapa lo que hay dentro: el agua, el sensor y la sonda se eligen a través del acrílico.
        var dentro = cercanos.Where(c => c.Key is "Agua" or "SensorUltrasonico" or "Ds18b20").OrderBy(c => c.Value).ToList();
        var primero = cercanos.MinBy(c => c.Value);
        return primero.Key == "Tanque" && dentro.Count > 0 ? dentro[0].Key : primero.Key;
    }

    /// <summary>Distancia (parámetro del rayo) al impacto más cercano de cada componente visible.</summary>
    private Dictionary<string, float> Impactos(Vector3 eye, Vector3 ray)
    {
        var cercanos = new Dictionary<string, float>();
        foreach (var pieza in _piezas)
        {
            if (pieza.Componente is not { } componente || !pieza.Visible) continue;
            if (!Matrix4x4.Invert(pieza.Mundo, out var inverse)) continue;
            // El parámetro del rayo es el mismo en el espacio de la pieza y en el de la cámara.
            var distance = (pieza.MallaSeleccion ?? pieza.Mesh).Hit(Vector3.Transform(eye, inverse), Vector3.TransformNormal(ray, inverse));
            if (float.IsInfinity(distance)) continue;
            if (!cercanos.TryGetValue(componente, out var antes) || distance < antes) cercanos[componente] = distance;
        }
        return cercanos;
    }

    /// <summary>Qué se mueve al arrastrar un componente: el tanque, el sensor, la caja, la bomba o el nivel del agua.</summary>
    public static string? GrupoDe(string? componente) => componente switch
    {
        "Tanque" => "Tanque",
        "Agua" => "Agua",
        "SensorUltrasonico" => "SensorUltrasonico",
        "Bomba" => "Bomba",
        "Arduino" or "Esp32" or "Rele" or "Lcd" or "LedVerde" or "LedAmbar" or "LedRojo" or "Buzzer" => "Caja",
        not null when componente.StartsWith("res_") => "Caja",
        _ => null
    };

    /// <summary>Punto del modelo (metros) donde el rayo del mouse corta el plano horizontal y = <paramref name="altura"/>.</summary>
    public Vector2? PuntoEnPlano(double x, double y, double altura)
    {
        if (!Matrix4x4.Invert(Pose, out var inversa)) return null;
        var (eye, ray) = Rayo(x, y);
        var o = Vector3.Transform(eye, inversa);
        var d = Vector3.TransformNormal(ray, inversa);
        if (Math.Abs(d.Y) < 1e-6) return null;
        var t = ((float)altura - o.Y) / d.Y;
        if (t < 0) return null;
        var p = o + d * t;
        return new Vector2(p.X, p.Z);
    }

    /// <summary>Altura (metros) del punto del eje del tanque que queda bajo el mouse: sirve para arrastrar el agua.</summary>
    public double? AlturaEnEje(double x, double y)
    {
        if (!Matrix4x4.Invert(Pose, out var inversa)) return null;
        var (eye, ray) = Rayo(x, y);
        var o = Vector3.Transform(eye, inversa);
        var d = Vector3.TransformNormal(ray, inversa);
        // Plano vertical por el eje del tanque, de frente a la cámara.
        var normal = Vector3.TransformNormal(Vector3.UnitZ, inversa);
        normal = Vector3.Normalize(new Vector3(normal.X, 0, normal.Z));
        var centro = new Vector3(PosTanque.X, 0, PosTanque.Y);
        var den = Vector3.Dot(d, normal);
        if (Math.Abs(den) < 1e-6) return null;
        var t = Vector3.Dot(centro - o, normal) / den;
        return (o + d * t).Y;
    }

    /// <summary>Mantiene el sensor sobre la tapa del tanque.</summary>
    public Vector2 LimitarSensor(Vector2 offset)
    {
        var margen = .015f * K;
        if (Geometria.Cilindrico)
        {
            var max = (float)Geometria.RadioM - margen;
            return offset.Length() > max ? Vector2.Normalize(offset) * max : offset;
        }
        return new Vector2(Math.Clamp(offset.X, -(float)Geometria.MedioX + margen, (float)Geometria.MedioX - margen),
                           Math.Clamp(offset.Y, -(float)Geometria.MedioZ + margen, (float)Geometria.MedioZ - margen));
    }

    /// <summary>Dónde se ve un componente en la pantalla, para la etiqueta flotante.</summary>
    public Vector2? Locate(string componente)
    {
        var pieza = _piezas.FirstOrDefault(p => p.Componente == componente && p.Visible);
        if (pieza is null) return null;
        var centro = (pieza.Mesh.Low + pieza.Mesh.High) / 2;
        var punto = Vector3.Transform(Vector3.Transform(centro, pieza.Mundo), Matrix4x4.Identity);
        var scale = PixelsPerUnit * CameraDistance / (CameraDistance - punto.Z);
        return new Vector2(Width / 2 + punto.X * scale, Height / 2 - punto.Y * scale);
    }

    private (Vector3 Eye, Vector3 Ray) Rayo(double x, double y)
    {
        var eye = new Vector3(0, 0, CameraDistance);
        var ray = new Vector3(((float)x - Width / 2) / PixelsPerUnit, (Height / 2 - (float)y) / PixelsPerUnit, 0) - eye;
        return (eye, ray);
    }

    // ---- Construcción de las piezas ------------------------------------------------------------------------------

    /// <summary>Mallas compartidas (todas de tamaño unidad: la matriz de cada pieza las lleva a su medida).</summary>
    private sealed class Malla
    {
        public required Mesh Pared, Solido, Tapa, Cilindro, Caja, CajaFrente, Cono, Esfera, Aro;
        public required bool Prisma;
    }

    private Pieza Nueva(string nombre, Mesh mesh, Rgb color, double brillo = .3, string? componente = null, double opacidad = 1,
                        bool agua = false, Rgb? emisivo = null, Drawing? superficie = null, Drawing? luz = null, double piso = 0, bool dinamica = false)
    {
        var pieza = new Pieza(nombre, mesh, color, brillo)
        {
            Componente = componente, Opacidad = opacidad, EsAgua = agua, Emisivo = emisivo, Superficie = superficie, Luz = luz, RadioPiso = piso, Dinamica = dinamica
        };
        _piezas.Add(pieza);
        _nombres[nombre] = pieza;
        if (componente is not null) _resaltes.TryAdd(componente, Vector3.Zero);
        return pieza;
    }

    private Pieza P(string nombre) => _nombres[nombre];

    private void Construir()
    {
        _piezas.Clear();
        _nombres.Clear();
        var prisma = !Geometria.Cilindrico;
        var lados = prisma ? 4 : 72;
        var inicio = prisma ? Math.PI / 4 : 0;
        _m = new Malla
        {
            Prisma = prisma,
            Pared = Primitivas.Cilindro(lados, false, false, inicio, inicio + Math.Tau),
            Solido = Primitivas.Cilindro(lados, true, true, inicio, inicio + Math.Tau),
            Tapa = Primitivas.Cilindro(lados, true, true, inicio, inicio + Math.Tau),
            Cilindro = Primitivas.Cilindro(32),
            Caja = Primitivas.Caja(.18),
            CajaFrente = Primitivas.Caja(.1, new Vec3(0, 0, 1)),
            Cono = Primitivas.Cono(),
            Esfera = Primitivas.Esfera(24),
            Aro = Primitivas.Anillo(.9, 72)
        };

        // Piso (solo recibe la sombra).
        Nueva("piso", _m.Cilindro, new Rgb(46, 50, 58), .2, piso: 1);

        // Tanque de acrílico, agua y marcas de nivel.
        Nueva("tanque_fondo", _m.Solido, new Rgb(64, 70, 80), .35, "Tanque");
        Nueva("tanque_pared", _m.Pared, new Rgb(214, 232, 245), .9, "Tanque", opacidad: .13);
        Nueva("tanque_tapa", _m.Tapa, new Rgb(214, 232, 245), .8, "Tanque", opacidad: .22);
        if (!prisma)
        {
            Nueva("tanque_aro_abajo", _m.Aro, new Rgb(70, 76, 86), .45, "Tanque");
            Nueva("tanque_aro_arriba", _m.Aro, new Rgb(70, 76, 86), .45, "Tanque");
        }
        Nueva("marca_hmax", _m.Pared, new Rgb(235, 70, 70), .3, emisivo: new Rgb(235, 70, 70));
        Nueva("marca_baja", _m.Pared, new Rgb(245, 170, 40), .3, emisivo: new Rgb(245, 170, 40));
        Nueva("marca_critica", _m.Pared, new Rgb(200, 40, 40), .3, emisivo: new Rgb(200, 40, 40));
        Nueva("agua", _m.Solido, AguaColor, .95, "Agua", opacidad: .5, agua: true);
        Nueva("chorro_entrada", _m.Cilindro, new Rgb(110, 170, 235), .9, opacidad: .45);
        Nueva("rebose", _m.Pared, AguaColor, .95, opacidad: .28);
        Nueva("charco", _m.Cilindro, AguaColor, .95, opacidad: .35, agua: true);

        // Grifo de salida (consumo).
        Nueva("grifo_tubo", _m.Cilindro, new Rgb(190, 194, 200), .8);
        Nueva("grifo_llave", _m.Caja, new Rgb(200, 50, 50), .4);
        Nueva("chorro_salida", _m.Cilindro, new Rgb(110, 170, 235), .9, opacidad: .45);

        // Sensor ultrasónico JSN-SR04T en su soporte, con el haz (hoja de datos) y el lóbulo efectivo.
        Nueva("sensor_sonda", _m.Cilindro, new Rgb(26, 26, 30), .35, "SensorUltrasonico");
        Nueva("sensor_cara", _m.Cilindro, new Rgb(90, 94, 100), .6, "SensorUltrasonico");
        Nueva("sensor_poste", _m.Cilindro, new Rgb(150, 154, 160), .7, "SensorUltrasonico");
        Nueva("sensor_brazo", _m.Caja, new Rgb(150, 154, 160), .7, "SensorUltrasonico");
        Nueva("haz_hoja", _m.Cono, new Rgb(120, 200, 255), .1, opacidad: .045);
        Nueva("haz_eco", _m.Cono, new Rgb(80, 220, 160), .1, opacidad: .16, emisivo: new Rgb(80, 220, 160));
        Nueva("haz_huella", _m.Cilindro, new Rgb(120, 255, 200), .1, opacidad: .5, emisivo: new Rgb(120, 255, 200));

        // Sonda DS18B20 (temperatura del aire dentro del depósito).
        Nueva("ds18b20", _m.Cilindro, new Rgb(200, 204, 210), .85, "Ds18b20");
        Nueva("ds_prensa", _m.Cilindro, new Rgb(30, 30, 34), .4, "Ds18b20");

        // Onda del buzzer (la mesa y todo el circuito están en EscenaTanque.Circuito.cs).
        Nueva("buzzer_onda", _m.Aro, new Rgb(255, 210, 120), .2, opacidad: .5, emisivo: new Rgb(255, 210, 120));

        // Cisterna con la minibomba sumergible.
        Nueva("cisterna_fondo", _m.Cilindro, new Rgb(60, 66, 74), .3, "Bomba");
        Nueva("cisterna_pared", _m.Cilindro, new Rgb(214, 232, 245), .9, "Bomba", opacidad: .14);
        Nueva("cisterna_agua", _m.Cilindro, AguaColor, .95, opacidad: .45, agua: true);
        Nueva("bomba_cuerpo", _m.Cilindro, new Rgb(44, 50, 60), .5, "Bomba", emisivo: new Rgb(60, 140, 255));
        Nueva("bomba_tapa", _m.Cilindro, new Rgb(70, 76, 86), .5, "Bomba");
        for (var i = 0; i < 12; i++) Nueva($"manguera_{i}", _m.Cilindro, new Rgb(210, 225, 230), .8, opacidad: .5);

        // Mesa, protoboard, placas y cables con sus conexiones reales.
        ConstruirCircuito();
        VersionModelo++;
    }

    // ---- Colocación de cada cuadro -------------------------------------------------------------------------------

    private void Colocar()
    {
        var g = Geometria;
        var k = K;
        var (mx, mz) = ((float)g.MedioX, (float)g.MedioZ);
        var radialX = _m.Prisma ? mx * MathF.Sqrt(2) : mx;
        var radialZ = _m.Prisma ? mz * MathF.Sqrt(2) : mz;
        var alto = (float)g.AlturaTanqueM;
        var hs = (float)g.HsM;
        var t = new Vector3(PosTanque.X, 0, PosTanque.Y);
        var ausentes = _estado.Ausentes;
        foreach (var pieza in _piezas)
        {
            pieza.Visible = true;
            pieza.Encendido = 0;
            pieza.OpacidadActual = (float)pieza.Opacidad;
            pieza.Resalte = pieza.Componente is { } comp && _resaltes.TryGetValue(comp, out var r) ? r : Vector3.Zero;
        }

        Matrix4x4 Cil(float rx, float rz, float y0, float y1, Vector3 en) => Matrix4x4.CreateScale(rx, Math.Max(1e-4f, y1 - y0), rz) * Matrix4x4.CreateTranslation(en + new Vector3(0, y0, 0));
        Matrix4x4 Bloque(Vector3 tam, Vector3 centro) => Matrix4x4.CreateScale(tam) * Matrix4x4.CreateTranslation(centro);
        void Pon(string nombre, Matrix4x4 m) => P(nombre).Mundo = m * Pose;
        void Ocultar(string nombre) => P(nombre).Visible = false;

        // Piso.
        Pon("piso", Cil(3.2f / Escala, 3.2f / Escala, -.002f, 0, new Vector3((float)_focoX.Value, 0, (float)_focoZ.Value)));

        // Tanque.
        Pon("tanque_fondo", Cil(radialX, radialZ, -.012f * k, 0, t));
        Pon("tanque_pared", Cil(radialX, radialZ, 0, alto, t));
        Pon("tanque_tapa", Cil(radialX * 1.01f, radialZ * 1.01f, alto, alto + .006f * k, t));
        if (!_m.Prisma)
        {
            Pon("tanque_aro_abajo", Cil(radialX * 1.02f, radialZ * 1.02f, 0, .015f * k, t));
            Pon("tanque_aro_arriba", Cil(radialX * 1.02f, radialZ * 1.02f, alto - .015f * k, alto, t));
        }
        var hmax = (float)g.HMaxM;
        Pon("marca_hmax", Cil(radialX * 1.004f, radialZ * 1.004f, hmax - .0015f * k, hmax + .0015f * k, t));
        Pon("marca_baja", Cil(radialX * 1.004f, radialZ * 1.004f, hmax * (float)g.UmbralBajo - .0015f * k, hmax * (float)g.UmbralBajo + .0015f * k, t));
        Pon("marca_critica", Cil(radialX * 1.004f, radialZ * 1.004f, hmax * (float)g.UmbralCritico - .0015f * k, hmax * (float)g.UmbralCritico + .0015f * k, t));
        foreach (var marca in new[] { "marca_hmax", "marca_baja", "marca_critica" }) P(marca).Encendido = .35f;

        // Agua.
        var nivel = _nivelVisible;
        var agua = P("agua");
        agua.Visible = nivel > .0005f;
        agua.Mundo = Cil(radialX * .985f, radialZ * .985f, 0, nivel, t) * Pose;

        // Entrada de agua desde la manguera.
        var haciaBomba = new Vector3(PosBomba.X - PosTanque.X, 0, PosBomba.Y - PosTanque.Y);
        haciaBomba = haciaBomba.LengthSquared() > 1e-6 ? Vector3.Normalize(haciaBomba) : Vector3.UnitX;
        var entrada = t + haciaBomba * new Vector3(mx * .62f, 0, mz * .62f);
        var chorro = P("chorro_entrada");
        chorro.Visible = _estado.Llenando;
        chorro.Mundo = Cil(.006f * k, .006f * k, nivel, alto - .01f * k, entrada) * Pose;

        // Rebose: lámina de agua por fuera y charco en el piso.
        P("rebose").Visible = _estado.Rebosando;
        P("rebose").Mundo = Cil(radialX * 1.03f, radialZ * 1.03f, 0, alto, t) * Pose;
        P("charco").Visible = _estado.Rebosando;
        P("charco").Mundo = Cil(radialX * 1.5f, radialZ * 1.5f, 0, .003f, t) * Pose;

        // Grifo de salida al frente, abajo.
        var grifo = t + new Vector3(0, .04f * k, mz);
        Pon("grifo_tubo", Primitivas.Segmento(grifo, grifo + new Vector3(0, 0, .07f * k), .007f * k));
        Pon("grifo_llave", Bloque(new Vector3(.03f, .012f, .012f) * k, grifo + new Vector3(0, .012f * k, .05f * k)));
        var salida = P("chorro_salida");
        salida.Visible = _estado.ConsumoLh > .01 && nivel > .001f;
        var grosor = (float)Math.Clamp(Math.Sqrt(_estado.ConsumoLh / Math.Max(1, ConsumoReferenciaLh)) * .004 * k, .0015 * k, .008 * k);
        salida.Mundo = Cil(grosor, grosor, 0, grifo.Y, grifo + new Vector3(0, 0, .07f * k)) * Pose;

        // Sensor.
        var sensorPos = t + new Vector3(OffsetSensor.X, hs, OffsetSensor.Y);
        Pon("sensor_cara", Cil(.0115f * k, .0115f * k, 0, .003f * k, sensorPos));
        Pon("sensor_sonda", Cil(.0115f * k, .0115f * k, .003f * k, .028f * k, sensorPos));
        var poste = new Vector3(sensorPos.X + .03f * k, 0, sensorPos.Z);
        Pon("sensor_poste", Primitivas.Segmento(poste + new Vector3(0, alto, 0), poste + new Vector3(0, hs + .03f * k, 0), .003f * k));
        Pon("sensor_brazo", Bloque(new Vector3(.04f, .004f, .012f) * k, sensorPos + new Vector3(.015f * k, .03f * k, 0)));

        var distanciaReal = Math.Max(.001f, hs - nivel);
        var sinSensor = ausentes.Contains("SensorUltrasonico") || ausentes.Contains("Arduino");
        var mostrarHaz = !sinSensor && !_estado.SinLectura;
        var medio = (float)(g.AnguloHazGrados / 2 * Math.PI / 180);
        var medioEco = (float)(g.AnguloEcoGrados / 2 * Math.PI / 180);
        // El haz se dibuja hasta el agua (o el fondo); la huella marca dónde rebota el eco.
        var radioHaz = Math.Min(distanciaReal * MathF.Tan(medio), Math.Min(mx, mz) * .97f);
        var altoHaz = Math.Min(distanciaReal, radioHaz / MathF.Tan(medio));
        P("haz_hoja").Visible = mostrarHaz;
        P("haz_hoja").Mundo = Matrix4x4.CreateScale(radioHaz, altoHaz, radioHaz) * Matrix4x4.CreateTranslation(sensorPos) * Pose;
        var eco = P("haz_eco");
        eco.Visible = mostrarHaz;
        var radioEco = distanciaReal * MathF.Tan(medioEco);
        eco.Mundo = Matrix4x4.CreateScale(radioEco, distanciaReal, radioEco) * Matrix4x4.CreateTranslation(sensorPos) * Pose;
        var colorHaz = _estado.EcoFalso ? new Rgb(255, 70, 70) : _estado.EnZonaCiega ? new Rgb(255, 176, 30) : new Rgb(80, 220, 160);
        eco.Color = colorHaz;
        var pulso = .55f + .45f * MathF.Sin((float)_tiempo * 9);
        eco.Encendido = .5f * pulso;
        var huella = P("haz_huella");
        huella.Visible = mostrarHaz;
        huella.Color = colorHaz;
        huella.Encendido = pulso;
        huella.OpacidadActual = .35f + .3f * pulso;
        huella.Mundo = Cil(radioEco, radioEco, nivel + .001f, nivel + .003f, new Vector3(sensorPos.X, 0, sensorPos.Z)) * Pose;

        // Sonda DS18B20 bajo la tapa.
        var sonda = t + new Vector3(-mx * .55f, 0, -mz * .45f);
        Pon("ds18b20", Cil(.0035f * k, .0035f * k, alto - .05f * k, alto - .015f * k, sonda));
        Pon("ds_prensa", Cil(.0065f * k, .0065f * k, alto + .004f * k, alto + .02f * k, sonda));

        // Cisterna y bomba.
        var b = new Vector3(PosBomba.X, 0, PosBomba.Y);
        var (rc, hc) = (.10f * k, .16f * k);
        Pon("cisterna_fondo", Cil(rc, rc, -.006f * k, 0, b));
        Pon("cisterna_pared", Cil(rc, rc, 0, hc, b));
        Pon("cisterna_agua", Cil(rc * .97f, rc * .97f, 0, hc * .72f, b));
        var vibra = _estado.BombaEncendida && Animated ? new Vector3(MathF.Sin((float)_tiempo * 90) * .0006f * k, 0, 0) : Vector3.Zero;
        Pon("bomba_cuerpo", Cil(.02f * k, .02f * k, .004f * k, .05f * k, b + vibra));
        Pon("bomba_tapa", Cil(.006f * k, .006f * k, .05f * k, .065f * k, b + vibra));
        P("bomba_cuerpo").Encendido = _estado.BombaEncendida ? .25f + .1f * pulso : 0;

        // Manguera: de la bomba, sube, cruza y entra al tanque por la tapa.
        var desde = b + new Vector3(0, .065f * k, 0);
        var arriba = b + new Vector3(0, hc + .05f * k, 0);
        var sobre = entrada + new Vector3(0, alto + .06f * k, 0) - new Vector3(0, entrada.Y, 0);
        var hasta = new Vector3(entrada.X, alto - .01f * k, entrada.Z);
        var ruta = new List<Vector3> { desde };
        ruta.AddRange(Primitivas.Curva(arriba, new Vector3((arriba.X + sobre.X) / 2, Math.Max(arriba.Y, sobre.Y) + .12f * k, (arriba.Z + sobre.Z) / 2), sobre, 9));
        ruta.Add(hasta);
        var conAgua = _estado.BombaEncendida && _estado.Llenando;
        for (var i = 0; i < 12; i++)
        {
            var tramo = P($"manguera_{i}");
            if (i + 1 >= ruta.Count) { tramo.Visible = false; continue; }
            tramo.Mundo = Primitivas.Segmento(ruta[i], ruta[i + 1], .006f * k) * Pose;
            tramo.Color = conAgua ? new Rgb(90, 160, 235) : new Rgb(210, 225, 230);
            tramo.OpacidadActual = conAgua ? .7f : .45f;
            tramo.Visible = true;
        }

        // Mesa, protoboard, placas y cables (el circuito completo con sus conexiones reales).
        ColocarCircuito(new Ctx
        {
            C = new Vector3(PosCaja.X, 0, PosCaja.Y), Tanque = t, Bomba = b, Sensor = sensorPos, Sonda = sonda, BombaTop = desde,
            Alto = alto, Hs = hs, Rc = rc, Hc = hc, RadZ = radialZ
        }, pulso);

        // Componentes quitados: quedan como fantasmas que se pueden pulsar para volver a agregarlos.
        foreach (var pieza in _piezas)
        {
            if ((pieza.Dueno ?? pieza.Componente) is not { } componente || !ausentes.Contains(componente)) continue;
            pieza.OpacidadActual = .12f;
            pieza.Encendido = 0;
        }
        P("haz_hoja").Visible &= !ausentes.Contains("SensorUltrasonico");
        P("bomba_cuerpo").Encendido = ausentes.Contains("Bomba") ? 0 : P("bomba_cuerpo").Encendido;
    }

    /// <summary>Consumo de referencia para el grosor del chorro de salida (L/h).</summary>
    public double ConsumoReferenciaLh { get; set; } = 1;

    private void ActualizarLcd(bool encendida)
    {
        var lineas = encendida ? _estado.Lcd : [];
        if (encendida == _lcdEncendido && lineas.SequenceEqual(_lcdMostrado)) return;
        (_lcdMostrado, _lcdEncendido) = (lineas.ToArray(), encendida);
        var pantalla = P("lcd_pantalla");
        pantalla.Superficie = TexturasPrototipo.Lcd(_lcdMostrado, encendida);
        pantalla.Luz = encendida ? pantalla.Superficie : null;
        pantalla.VersionTextura++;
    }

    private static Matrix4x4 Rotation(double yaw, double pitch) =>
        Matrix4x4.CreateRotationY(Radians(yaw)) * Matrix4x4.CreateRotationX(Radians(pitch));

    private static float Radians(double degrees) => (float)(degrees * Math.PI / 180);

    /// <summary>Muelle amortiguado (igual que en el proyecto del mando): da inercia al giro y al zoom.</summary>
    private sealed class Spring(double value, double stiffness, double damping)
    {
        private double _velocity;
        public double Value { get; set; } = value;
        public double Target { get; set; } = value;

        public bool Advance(double elapsed, bool animated)
        {
            if (!animated) { Value = Target; _velocity = 0; return false; }
            const double step = 1 / 240d;
            for (var left = elapsed; left > 0; left -= step)
            {
                var dt = Math.Min(step, left);
                _velocity += ((Target - Value) * stiffness - _velocity * damping) * dt;
                Value += _velocity * dt;
            }
            if (Math.Abs(Target - Value) > .0015 || Math.Abs(_velocity) > .01) return true;
            Value = Target;
            _velocity = 0;
            return false;
        }
    }
}

