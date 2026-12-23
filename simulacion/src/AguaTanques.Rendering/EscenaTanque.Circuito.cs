using System.Numerics;

namespace AguaTanques.Rendering;

/// <summary>
/// Mesa del circuito con todas las conexiones reales: Arduino UNO, protoboard con rieles, ESP32, JSN-SR04T, relé, fuente de 12 V,
/// LCD con módulo I2C, LEDs, buzzer y resistencias, unidos por cables tipo dupont que salen del pin correcto de cada placa.
/// Todo se modela en milímetros dentro del plano de la mesa ("local") y se lleva al mundo con una sola matriz, así que al mover la
/// caja se mueve el circuito completo. Los cables que salen de la mesa (transductor, sonda, bomba, USB) se rehacen en el mundo.
/// </summary>
public sealed partial class EscenaTanque
{
    // ---- Medidas del plano de la mesa (milímetros) -----------------------------------------------------------------------
    /// <summary>Factor con que se agranda la electrónica respecto al tamaño real para que se lean los pines.</summary>
    private const float E = 1.6f;
    private const float MesaAncho = 400, MesaFondo = 250, MesaEsp = 12;
    private const float PcbY = 2f, PcbT = 1.6f, YPcb = PcbY + PcbT;
    private const float AltoHembra = 8.5f, AltoMacho = 2.5f;

    private static readonly Vector2 ArdC = new(-40, -20), ProtoC = new(10, -85), JsnC = new(-140, -72), EspC = new(150, -88), ReleC = new(130, 10);
    private static readonly Vector2 FuenteC = new(160, 95), LcdC = new(-25, 106), Empalme = new(70, -47);
    private const float LcdTilt = 58f;

    private static readonly Rgb Negro = new(28, 28, 32), Rojo = new(222, 48, 48), Gris = new(170, 172, 178), Oro = new(214, 178, 84);

    /// <summary>Pin del Arduino al que va cada señal en el montaje original (el del firmware).</summary>
    private static readonly Dictionary<string, string> PinesEsperados = new()
    {
        ["SensorUltrasonico.TRIG"] = "D9", ["SensorUltrasonico.ECHO"] = "D10", ["Ds18b20.DATA"] = "D2", ["Rele.IN"] = "D7",
        ["Buzzer.SENAL"] = "D8", ["LedVerde.ANODO"] = "D3", ["LedAmbar.ANODO"] = "D5", ["LedRojo.ANODO"] = "D6",
        ["Lcd.SDA"] = "A4", ["Lcd.SCL"] = "A5", ["Esp32.RX2"] = "D1", ["Esp32.TX2"] = "D0"
    };

    private enum Ext { Dupont, Jumper, Terminal, Hilo }

    private delegate Vector3[] Ruta(Vector3 a, Vector3 b);

    private sealed class CableDef
    {
        public required string Id, Componente;
        public required Pieza Pieza;
        public string[] Requiere = [];
        public Rgb Color;
        public Vector3 A, DirA = Vector3.UnitY, B, DirB = Vector3.UnitY;
        public Ext TA = Ext.Dupont, TB = Ext.Dupont;
        public float Radio = .7f;
        /// <summary>Puntos intermedios de la ruta ortogonal, a partir de los extremos de las dos cabezas.</summary>
        public Ruta? Via;
        /// <summary>Banderita con el pin y el destino (null en los cables sin etiqueta).</summary>
        public Pieza? Etiqueta;
        public Matrix4x4 EtiquetaM;
        public string Destino = "", EtiquetaMostrada = "";
        /// <summary>Si no es null, el extremo A va a un pin del Arduino (clave "Componente.SENAL" de <see cref="EstadoVisual.Pines"/>).</summary>
        public string? ClavePin;
        /// <summary>Tipo de ruta en el mundo (Transductor, Sonda, BombaMas, BombaMenos, Usb) o null si el cable vive en el plano de la mesa.</summary>
        public string? Mundo;
        public bool Sucio = true;
        public string? PinMostrado;
        public float[]? Huella;
    }

    private readonly List<(Pieza P, Matrix4x4 M)> _fijas = [];
    private readonly List<CableDef> _cables = [];
    private readonly HashSet<int>[] _rielUsado = [[], []];
    private string _pinesClave = "";
    private float _u = 1, _yMesa;
    private Matrix4x4 _tab = Matrix4x4.Identity, _lcdM = Matrix4x4.Identity;
    private float _ardIzq, _ardAtras;
    private Pieza _ardPieza = null!;
    private readonly Dictionary<string, Pieza> _ardHeaders = [];

    /// <summary>Metros por milímetro local: la electrónica crece con el tanque (factor K).</summary>
    private float UMesa => E * K * .001f;
    private float MedioMesaX => MesaAncho / 2 * UMesa;
    private float MedioMesaZ => MesaFondo / 2 * UMesa;
    private float AlturaPata => (float)Math.Max(.18, Geometria.AlturaTanqueM * .55);
    /// <summary>Altura (m) de la cara superior de la mesa.</summary>
    private float AlturaMesa => AlturaPata + MesaEsp * UMesa;

    // ---- Posiciones en la protoboard -------------------------------------------------------------------------------------

    /// <summary>Fila de banderitas de los cables: delante de los LEDs y las resistencias, para no taparlos ni quitarles el clic.</summary>
    private const float ZEtiquetas = -45f, YEtiquetas = 36f;

    private static Vector3 Hoyo(int col, bool frente, int k) => new(ProtoC.X + Proto.ColX(col), Proto.Alto, ProtoC.Y + Proto.FilaZ(frente, k));

    private Vector3 Riel(bool positivo, float xDeseado)
    {
        // Agujero libre más cercano al x pedido (sin pegarse a otro cable del mismo riel).
        var usados = _rielUsado[positivo ? 0 : 1];
        var j = Enumerable.Range(0, Proto.AgujerosRiel).Where(i => usados.All(u => Math.Abs(u - i) > 1))
            .MinBy(i => Math.Abs(ProtoC.X + Proto.RielX(i) - xDeseado));
        usados.Add(j);
        return new Vector3(ProtoC.X + Proto.RielX(j), Proto.Alto, ProtoC.Y + Proto.RielZ(true, positivo));
    }

    private Vector3 PinUno(string pin)
    {
        var (x, z) = Uno.Pin[pin];
        return new Vector3(_ardIzq + x, YPcb + AltoHembra, _ardAtras + z);
    }

    // ---- Construcción ----------------------------------------------------------------------------------------------------

    private Pieza Fija(string nombre, Mesh mesh, Rgb color, double brillo, string? comp, Matrix4x4 m, Drawing? tex = null, double opac = 1, Rgb? emi = null, Drawing? luz = null)
    {
        var p = Nueva(nombre, mesh, color, brillo, comp, opac, emisivo: emi, superficie: tex, luz: luz);
        _fijas.Add((p, m));
        return p;
    }

    private static Matrix4x4 Bx(Vector3 centro, Vector3 tam) => Matrix4x4.CreateScale(tam) * Matrix4x4.CreateTranslation(centro);

    /// <summary>Cilindro (eje Y) de radio r que va de y0 a y0 + h, en el plano de la mesa.</summary>
    private static Matrix4x4 Cl(Vector3 baseCentro, float r, float h) => Matrix4x4.CreateScale(r, h, r) * Matrix4x4.CreateTranslation(baseCentro);

    private Mesh Merge(Action<Forma> f) { var forma = new Forma(); f(forma); return forma.Construir(); }

    /// <summary>Pines macho de un encabezado: base de plástico negro y pines dorados.</summary>
    private void PinesMacho(string nombre, string comp, Vector3 primero, Vector3 paso, int n, float alto = 11.5f)
    {
        var baseM = Merge(f => { for (var i = 0; i < n; i++) f.Caja(primero + paso * i + new Vector3(0, AltoMacho / 2, 0), new Vector3(2.54f, AltoMacho, 2.54f)); });
        var pinM = Merge(f => { for (var i = 0; i < n; i++) f.Caja(primero + paso * i + new Vector3(0, alto / 2, 0), new Vector3(.64f, alto, .64f)); });
        Fija(nombre + "_base", baseM, new Rgb(24, 24, 27), .35, comp, Matrix4x4.Identity);
        Fija(nombre + "_pines", pinM, Oro, .8, comp, Matrix4x4.Identity);
    }

    /// <summary>Resistencia con su valor escrito al lado. Se elige sola (id = <paramref name="nombre"/>), pero se atenúa si falta <paramref name="comp"/>.</summary>
    private void Resistencia(string nombre, string comp, Vector3 a, Vector3 b, string valor, Rgb b1, Rgb b2, Rgb b3)
    {
        var yc = Proto.Alto + 2.4f;
        var med = (a + b) / 2;
        var dir = Math.Sign(b.X - a.X) == 0 ? 1f : Math.Sign(b.X - a.X);
        var patas = Merge(f =>
        {
            f.Tubo([a, new Vector3(a.X, yc, a.Z), new Vector3(med.X - dir * 3.15f, yc, med.Z)], .32f, 5);
            f.Tubo([b, new Vector3(b.X, yc, b.Z), new Vector3(med.X + dir * 3.15f, yc, med.Z)], .32f, 5);
        });
        var cuerpo = Matrix4x4.CreateScale(1.25f, 6.3f, 1.25f) * Matrix4x4.CreateTranslation(0, -3.15f, 0) * Matrix4x4.CreateRotationZ(-MathF.PI / 2) * Matrix4x4.CreateTranslation(med.X, yc, med.Z);
        // El cuerpo va primero: la etiqueta flotante se coloca sobre la primera pieza del componente.
        var res = Fija(nombre, _m.Cilindro, new Rgb(255, 255, 255), .4, nombre, cuerpo, TexturasCircuito.Resistencia(b1, b2, b3));
        res.MallaSeleccion = Merge(f => f.Caja(new Vector3(0, .5f, 0), new Vector3(4.4f, 1.3f, 4.4f))); // mide 2,5 mm: sin margen sería difícil pulsarla
        res.Dueno = comp;
        Fija(nombre + "_patas", patas, Gris, .85, nombre, Matrix4x4.Identity).Dueno = comp;
        var z = med.Z + 2.7f; // delante del cuerpo, para que no lo tape
        Fija(nombre + "_valor", _m.Caja, new Rgb(255, 255, 255), .1, nombre, Bx(new Vector3(med.X, Proto.Alto + .3f, z), new Vector3(7.4f, .5f, 2.4f)), TexturasCircuito.ValorResistencia(valor)).Dueno = comp;
    }

    private void ConstruirCircuito()
    {
        _fijas.Clear();
        _cables.Clear();
        _rielUsado[0].Clear();
        _rielUsado[1].Clear();
        _ardHeaders.Clear();
        _pinesClave = "";
        _u = UMesa;
        _ardIzq = ArdC.X - Uno.Ancho / 2;
        _ardAtras = ArdC.Y - Uno.Alto / 2;

        // ---- Mesa ----
        var madera = new Rgb(120, 98, 76);
        Fija("mesa_tapa", _m.Caja, madera, .25, null, Bx(new Vector3(0, -MesaEsp / 2, 0), new Vector3(MesaAncho, MesaEsp, MesaFondo)));
        var altoPata = AlturaPata / _u;
        var k = 0;
        foreach (var (sx, sz) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
            Fija($"mesa_pata_{k++}", _m.Caja, new Rgb(92, 76, 60), .25, null, Bx(new Vector3(sx * (MesaAncho / 2 - 12), -MesaEsp - altoPata / 2, sz * (MesaFondo / 2 - 12)), new Vector3(14, altoPata, 14)));

        // ---- Protoboard ----
        Fija("protoboard", _m.Caja, new Rgb(255, 255, 255), .3, null, Bx(new Vector3(ProtoC.X, Proto.Alto / 2, ProtoC.Y), new Vector3(Proto.Largo, Proto.Alto, Proto.Ancho)), TexturasCircuito.Protoboard());

        // ---- Arduino UNO ----
        var ardCentro = new Vector3(ArdC.X, PcbY + PcbT / 2, ArdC.Y);
        _ardPieza = Fija("arduino", _m.Caja, new Rgb(255, 255, 255), .35, "Arduino", Bx(ardCentro, new Vector3(Uno.Ancho, PcbT, Uno.Alto)), TexturasCircuito.Arduino(new HashSet<string>()));
        foreach (var h in Uno.Headers)
        {
            var largo = h.Pines.Length * Uno.Paso;
            var centro = new Vector3(_ardIzq + h.X0 - Uno.Paso / 2 + largo / 2, YPcb + AltoHembra / 2, _ardAtras + h.Z);
            _ardHeaders[h.Id] = Fija($"ard_{h.Id}", _m.Caja, new Rgb(255, 255, 255), .3, "Arduino", Bx(centro, new Vector3(largo, AltoHembra, Uno.Paso)), TexturasCircuito.Hembra([.. h.Pines.Select(Uno.Rotulo)], new bool[h.Pines.Length]));
        }
        Fija("ard_usb", _m.Caja, new Rgb(188, 190, 194), .85, "Arduino", Bx(new Vector3(_ardIzq + 1.5f, YPcb + 5.5f, _ardAtras + 15), new Vector3(16.5f, 11f, 12.2f)));
        Fija("ard_jack", _m.Caja, new Rgb(24, 24, 27), .35, "Arduino", Bx(new Vector3(_ardIzq + 3f, YPcb + 5.5f, _ardAtras + 45.5f), new Vector3(18f, 11f, 13f)));

        // ---- JSN-SR04T (placa) ----
        var jsnIzq = JsnC.X - TexturasCircuito.JsnAncho / 2;
        var jsnAtras = JsnC.Y - TexturasCircuito.JsnFondo / 2;
        Fija("jsn_placa", _m.Caja, new Rgb(255, 255, 255), .35, "SensorUltrasonico", Bx(new Vector3(JsnC.X, PcbY + PcbT / 2, JsnC.Y), new Vector3(TexturasCircuito.JsnAncho, PcbT, TexturasCircuito.JsnFondo)), TexturasCircuito.Jsn());
        var jsnPin0 = new Vector3(jsnIzq + 39f, YPcb, jsnAtras + 15.5f - 1.5f * Uno.Paso);
        PinesMacho("jsn", "SensorUltrasonico", jsnPin0, new Vector3(0, 0, Uno.Paso), 4);
        var conector = new Vector3(jsnIzq + 8f, YPcb, jsnAtras + 7.5f);
        Fija("jsn_conector", _m.Caja, new Rgb(190, 192, 196), .85, "SensorUltrasonico", Bx(conector + new Vector3(0, 4.5f, 0), new Vector3(11, 9, 10)));
        Fija("jsn_conector_tapa", _m.Cilindro, new Rgb(20, 20, 22), .4, "SensorUltrasonico", Cl(conector + new Vector3(0, 9, 0), 3.6f, 2f));

        // ---- Fuente de 12 V ----
        Fija("fuente", _m.Caja, new Rgb(255, 255, 255), .3, null, Bx(new Vector3(FuenteC.X, 14, FuenteC.Y), new Vector3(TexturasCircuito.FuenteAncho, 28, TexturasCircuito.FuenteFondo)), TexturasCircuito.Fuente());
        var fuenteIzq = FuenteC.X - TexturasCircuito.FuenteAncho / 2;
        var fuenteAtras = FuenteC.Y - TexturasCircuito.FuenteFondo / 2;
        var postePos = new Vector3(fuenteIzq + 6, 28, fuenteAtras + 9);
        var posteNeg = new Vector3(fuenteIzq + 6, 28, fuenteAtras + 31);
        Fija("fuente_pos", _m.Cilindro, new Rgb(214, 40, 40), .5, null, Cl(postePos, 3f, 5f));
        Fija("fuente_neg", _m.Cilindro, new Rgb(30, 30, 34), .5, null, Cl(posteNeg, 3f, 5f));

        // ---- Relé de 1 canal ----
        var releIzq = ReleC.X - TexturasCircuito.ReleAncho / 2;
        var releAtras = ReleC.Y - TexturasCircuito.ReleFondo / 2;
        Fija("rele_placa", _m.Caja, new Rgb(255, 255, 255), .35, "Rele", Bx(new Vector3(ReleC.X, PcbY + PcbT / 2, ReleC.Y), new Vector3(TexturasCircuito.ReleAncho, PcbT, TexturasCircuito.ReleFondo)), TexturasCircuito.Rele());
        Fija("rele_cubo", _m.Caja, new Rgb(255, 255, 255), .45, "Rele", Bx(new Vector3(releIzq + 20.5f, YPcb + 7.75f, releAtras + 13), new Vector3(19, 15.5f, 15.5f)), TexturasCircuito.ReleCubo());
        Fija("rele_bornera", _m.Caja, new Rgb(255, 255, 255), .4, "Rele", Bx(new Vector3(releIzq + 43f, YPcb + 5, releAtras + 13), new Vector3(10, 10, 15)), TexturasCircuito.Bornera());
        var relePin0 = new Vector3(releIzq + 3f, YPcb, releAtras + 13 - Uno.Paso);
        PinesMacho("rele", "Rele", relePin0, new Vector3(0, 0, Uno.Paso), 3);
        Fija("rele_led_pot", _m.Esfera, new Rgb(120, 20, 20), .8, "Rele", Matrix4x4.CreateScale(1.5f, .9f, 1.5f) * Matrix4x4.CreateTranslation(releIzq + 7.5f, YPcb + .6f, releAtras + 4), emi: new Rgb(255, 40, 40));
        Fija("rele_led", _m.Esfera, new Rgb(20, 90, 30), .8, "Rele", Matrix4x4.CreateScale(1.5f, .9f, 1.5f) * Matrix4x4.CreateTranslation(releIzq + 7.5f, YPcb + .6f, releAtras + 22), emi: new Rgb(60, 255, 90));
        var bornNO = new Vector3(releIzq + 43f, YPcb + 10.2f, releAtras + 13 - 5);
        var bornCOM = new Vector3(releIzq + 43f, YPcb + 10.2f, releAtras + 13);

        // ---- ESP32 DevKit ----
        var espIzq = EspC.X - Esp32Placa.Ancho / 2;
        var espAtras = EspC.Y - Esp32Placa.Largo / 2;
        Fija("esp32", _m.Caja, new Rgb(255, 255, 255), .35, "Esp32", Bx(new Vector3(EspC.X, PcbY + PcbT / 2, EspC.Y), new Vector3(Esp32Placa.Ancho, PcbT, Esp32Placa.Largo)), TexturasCircuito.Esp32());
        var espXIzq = espIzq + (Esp32Placa.Ancho - Esp32Placa.SepFilas) / 2;
        var espXDer = espXIzq + Esp32Placa.SepFilas;
        PinesMacho("esp32_izq", "Esp32", new Vector3(espXIzq, YPcb, espAtras + Esp32Placa.Z0), new Vector3(0, 0, Uno.Paso), 15);
        PinesMacho("esp32_der", "Esp32", new Vector3(espXDer, YPcb, espAtras + Esp32Placa.Z0), new Vector3(0, 0, Uno.Paso), 15);
        Fija("esp32_usb", _m.Caja, new Rgb(188, 190, 194), .85, "Esp32", Bx(new Vector3(EspC.X, YPcb + 1.4f, EspC.Y + Esp32Placa.Largo / 2 - 2.4f), new Vector3(7.5f, 2.8f, 5.6f)));
        var espRx2 = new Vector3(espXDer, YPcb + AltoMacho, espAtras + Esp32Placa.Z0 + 9 * Uno.Paso);
        var espGnd = new Vector3(espXIzq, YPcb + AltoMacho, espAtras + Esp32Placa.Z0 + 13 * Uno.Paso);
        var espPlug = new Vector3(EspC.X, YPcb + 1.4f, EspC.Y + Esp32Placa.Largo / 2 + 1.5f);
        Fija("esp32_plug", _m.Caja, new Rgb(26, 26, 30), .4, "Esp32", Bx(espPlug + new Vector3(0, 1.2f, 6), new Vector3(11, 5.6f, 14)));

        // ---- Buzzer en la protoboard ----
        var bzMas = Hoyo(4, true, 0);
        var bzMenos = Hoyo(4, false, 0);
        var bzC = new Vector3(bzMas.X, Proto.Alto + 3.5f, (bzMas.Z + bzMenos.Z) / 2);
        Fija("buzzer", _m.Cilindro, new Rgb(22, 22, 26), .45, "Buzzer", Cl(bzC, 6f, 9.5f));
        Fija("buzzer_patas", Merge(f => { f.Tubo([bzMas, bzC + new Vector3(0, 0, bzMas.Z - bzC.Z)], .35f, 5); f.Tubo([bzMenos, bzC + new Vector3(0, 0, bzMenos.Z - bzC.Z)], .35f, 5); }), Gris, .85, "Buzzer", Matrix4x4.Identity);
        Fija("buzzer_hueco", _m.Cilindro, new Rgb(4, 4, 5), .3, "Buzzer", Cl(bzC + new Vector3(2f, 9.52f, 0), 1.2f, .05f));
        _bzTop = bzC + new Vector3(0, 9.5f, 0);

        // ---- LEDs de 5 mm con su resistencia de 220 Ω ----
        var r220 = (TexturasCircuito.Rojo, TexturasCircuito.Rojo, TexturasCircuito.Marron);
        var leds = new[]
        {
            (Id: "rojo", Comp: "LedRojo", Col0: 18, Cuerpo: new Rgb(150, 30, 30), Domo: new Rgb(120, 20, 20), Emi: new Rgb(255, 40, 40), Cable: new Rgb(255, 110, 170), Clave: "LedRojo.ANODO", Canal: -58.5f, Destino: "ROJO"),
            (Id: "ambar", Comp: "LedAmbar", Col0: 25, Cuerpo: new Rgb(150, 100, 14), Domo: new Rgb(120, 80, 10), Emi: new Rgb(255, 176, 20), Cable: new Rgb(150, 90, 50), Clave: "LedAmbar.ANODO", Canal: -56f, Destino: "AMBAR"),
            (Id: "verde", Comp: "LedVerde", Col0: 32, Cuerpo: new Rgb(30, 120, 54), Domo: new Rgb(30, 110, 50), Emi: new Rgb(60, 255, 110), Cable: new Rgb(70, 205, 90), Clave: "LedVerde.ANODO", Canal: -53.5f, Destino: "VERDE")
        };
        foreach (var l in leds)
        {
            var anodo = Hoyo(l.Col0 + 4, true, 4);
            var catodo = Hoyo(l.Col0 + 5, true, 4);
            var cx = (anodo.X + catodo.X) / 2;
            var baseY = Proto.Alto + 4f;
            Fija($"ledcuerpo_{l.Id}", _m.Cilindro, l.Cuerpo, .8, l.Comp, Cl(new Vector3(cx, baseY, anodo.Z), 2.5f, 5.8f), emi: l.Emi);
            Fija($"led_{l.Id}", _m.Esfera, l.Domo, .85, l.Comp, Matrix4x4.CreateScale(2.5f) * Matrix4x4.CreateTranslation(cx, baseY + 5.8f, anodo.Z), emi: l.Emi);
            Fija($"ledpatas_{l.Id}", Merge(f => { f.Tubo([anodo, new Vector3(anodo.X, baseY + .5f, anodo.Z)], .32f, 5); f.Tubo([catodo, new Vector3(catodo.X, baseY + .5f, catodo.Z)], .32f, 5); }), Gris, .85, l.Comp, Matrix4x4.Identity);
            Resistencia($"res_{l.Id}", l.Comp, Hoyo(l.Col0, true, 2), Hoyo(l.Col0 + 4, true, 2), "220 Ω", r220.Item1, r220.Item2, r220.Item3);
            // Del pin del Arduino al hoyo del resistor y del cátodo al riel de tierra.
            NuevoCable($"{l.Id}_senal", l.Comp, ["Arduino"], l.Cable, default, Ext.Dupont, Hoyo(l.Col0, true, 0), Ext.Jumper, Canal(25, l.Canal), clave: l.Clave,
                etiqueta: (new Vector3(Hoyo(l.Col0, true, 0).X, YEtiquetas, ZEtiquetas), l.Destino, 16.6f));
            NuevoCable($"{l.Id}_gnd", l.Comp, [], Negro, Hoyo(l.Col0 + 5, true, 1), Ext.Jumper, Riel(false, Hoyo(l.Col0 + 5, true, 1).X), Ext.Jumper, Plano);
        }

        // ---- DS18B20: pull-up de 4,7 kΩ y empalme del cable de la sonda ----
        var amarilloDupont = new Rgb(245, 214, 30);
        Resistencia("res_dsx", "Ds18b20", Hoyo(39, true, 2), Hoyo(43, true, 2), "4,7 kΩ", TexturasCircuito.Amarillo, TexturasCircuito.Violeta, TexturasCircuito.Rojo);
        NuevoCable("ds_senal", "Ds18b20", ["Arduino"], amarilloDupont, default, Ext.Dupont, Hoyo(39, true, 0), Ext.Jumper, Canal(25, -51), clave: "Ds18b20.DATA",
            etiqueta: (new Vector3(Hoyo(39, true, 0).X, YEtiquetas, ZEtiquetas), "DQ", 16.6f));
        NuevoCable("ds_pullup", "Ds18b20", [], Rojo, Hoyo(43, true, 1), Ext.Jumper, Riel(true, Hoyo(43, true, 1).X), Ext.Jumper, Plano);
        var emp = new Vector3(Empalme.X, 0, Empalme.Y);
        Fija("ds_empalme", _m.Cilindro, new Rgb(20, 20, 22), .4, "Ds18b20", Cl(emp, 3f, 6f));
        var empTop = emp + new Vector3(0, 6, 0);
        NuevoCable("ds_hilo_amarillo", "Ds18b20", [], new Rgb(244, 210, 30), empTop, Ext.Hilo, Hoyo(39, true, 4), Ext.Hilo, XLuegoZ(18), radio: .5f);
        NuevoCable("ds_hilo_rojo", "Ds18b20", [], Rojo, empTop + new Vector3(0, 0, -1.6f), Ext.Hilo, Riel(true, Hoyo(44, true, 4).X), Ext.Hilo, XLuegoZ(22), radio: .5f);
        NuevoCable("ds_hilo_negro", "Ds18b20", [], new Rgb(26, 26, 30), empTop + new Vector3(0, 0, 1.6f), Ext.Hilo, Riel(false, Hoyo(37, true, 4).X), Ext.Hilo, XLuegoZ(26), radio: .5f);
        NuevoCableMundo("ds_cable", "Ds18b20", "Sonda", 1.5f, new Rgb(20, 20, 22));

        // ---- Divisor de tensión 1 kΩ / 2 kΩ para RX2 del ESP32 ----
        Resistencia("res_r1", "Esp32", Hoyo(46, true, 2), Hoyo(50, true, 2), "1 kΩ", TexturasCircuito.Marron, TexturasCircuito.Negro, TexturasCircuito.Rojo);
        Resistencia("res_r2", "Esp32", Hoyo(50, true, 3), Hoyo(54, true, 3), "2 kΩ", TexturasCircuito.Rojo, TexturasCircuito.Negro, TexturasCircuito.Rojo);
        NuevoCable("esp_tx", "Esp32", ["Arduino"], new Rgb(150, 230, 60), default, Ext.Dupont, Hoyo(46, true, 0), Ext.Jumper, Canal(25, -48.5f), clave: "Esp32.RX2",
            etiqueta: (new Vector3(Hoyo(46, true, 0).X, YEtiquetas, ZEtiquetas), "1k", 16.6f));
        NuevoCable("esp_rx2", "Esp32", [], new Rgb(30, 170, 140), Hoyo(50, true, 0), Ext.Jumper, espRx2, Ext.Dupont, ZLuegoX(31),
            etiqueta: (new Vector3(118, 33, espRx2.Z), "1k/2k→RX2", 26));
        // Vuelta: la predicción del ESP32 llega al Arduino (RX, D0) para mostrarla en el LCD. 3,3 V bastan como nivel alto del UNO.
        NuevoCable("esp_tx2", "Esp32", ["Arduino"], new Rgb(240, 90, 200), default, Ext.Dupont, espRx2 - new Vector3(0, 0, Uno.Paso), Ext.Dupont,
            (a, b) => [new(a.X, 29, a.Z), new(a.X, 29, -39.5f), new(174, 29, -39.5f), new(174, 29, b.Z), new(b.X, 29, b.Z)], clave: "Esp32.TX2",
            etiqueta: (new Vector3(118, 31, -39.5f), "TX2", 19));
        NuevoCable("esp_gnd_div", "Esp32", [], Negro, Hoyo(54, true, 2), Ext.Jumper, Riel(false, Hoyo(54, true, 2).X), Ext.Jumper, Plano);
        NuevoCable("esp_gnd", "Esp32", [], Negro, espGnd, Ext.Dupont, Riel(false, 75), Ext.Jumper, XLuegoZ(27));
        NuevoCableMundo("esp_usb", "Esp32", "Usb", 1.6f, new Rgb(20, 20, 22));

        // ---- Arduino a los rieles ----
        NuevoCable("ard_5v", "Arduino", [], Rojo, PinUno("5V"), Ext.Dupont, Riel(true, -45), Ext.Jumper, PorIzquierda(31, 12, -88, -100));
        NuevoCable("ard_gnd", "Arduino", [], Negro, PinUno("GND"), Ext.Dupont, Riel(false, -40), Ext.Jumper, PorIzquierda(31, 16, -92, -97));

        // ---- JSN-SR04T ----
        NuevoCable("jsn_5v", "SensorUltrasonico", [], Rojo, jsnPin0 + new Vector3(0, AltoMacho, 0), Ext.Dupont, Riel(true, -70), Ext.Jumper, Canal(31, -99));
        NuevoCable("jsn_gnd", "SensorUltrasonico", [], Negro, jsnPin0 + new Vector3(0, AltoMacho, 3 * Uno.Paso), Ext.Dupont, Riel(false, -66), Ext.Jumper,
            (a, b) => [new(a.X, 31, a.Z), new(-117, 31, a.Z), new(-117, 31, -94), new(b.X, 31, -94), new(b.X, 31, b.Z)]);
        NuevoCable("jsn_trig", "SensorUltrasonico", ["Arduino"], new Rgb(255, 130, 30), default, Ext.Dupont, jsnPin0 + new Vector3(0, AltoMacho, Uno.Paso), Ext.Dupont, HaciaJsn(-51, -106), clave: "SensorUltrasonico.TRIG",
            etiqueta: (new Vector3(-104, 27, -57), "TRIG", 19));
        NuevoCable("jsn_echo", "SensorUltrasonico", ["Arduino"], new Rgb(160, 90, 230), default, Ext.Dupont, jsnPin0 + new Vector3(0, AltoMacho, 2 * Uno.Paso), Ext.Dupont, HaciaJsn(-48.5f, -110), clave: "SensorUltrasonico.ECHO",
            etiqueta: (new Vector3(-104, 29, -41), "ECHO", 19));
        _jsnConector = conector + new Vector3(0, 11, 0);
        NuevoCableMundo("jsn_cable", "SensorUltrasonico", "Transductor", 1.7f, new Rgb(20, 20, 22));

        // ---- Relé ----
        NuevoCable("rele_vcc", "Rele", [], Rojo, relePin0 + new Vector3(0, AltoMacho, 2 * Uno.Paso), Ext.Dupont, Riel(true, 70), Ext.Jumper, DelRele(39, 88, -101));
        NuevoCable("rele_gnd", "Rele", [], Negro, relePin0 + new Vector3(0, AltoMacho, Uno.Paso), Ext.Dupont, Riel(false, 72), Ext.Jumper, DelRele(35, 92, -98));
        NuevoCable("rele_in", "Rele", ["Arduino"], new Rgb(50, 120, 235), default, Ext.Dupont, relePin0 + new Vector3(0, AltoMacho, 0), Ext.Dupont,
            (a, b) => [new(a.X, 31, a.Z), new(a.X, 31, -52), new(96, 31, -52), new(96, 31, b.Z), new(b.X, 31, b.Z)], clave: "Rele.IN",
            etiqueta: (new Vector3(80, YEtiquetas, ZEtiquetas), "IN", 16.6f));
        NuevoCable("rele_com", "Rele", [], Rojo, postePos + new Vector3(0, 5, 0), Ext.Terminal, bornCOM, Ext.Terminal, XLuegoZ(42), radio: 1.25f);
        _bornNO = bornNO;
        _posteNeg = posteNeg + new Vector3(0, 5, 0);
        NuevoCableMundo("bomba_mas", "Bomba", "BombaMas", 1.25f, new Rgb(214, 40, 40), ["Rele"]);
        NuevoCableMundo("bomba_menos", "Bomba", "BombaMenos", 1.25f, new Rgb(30, 30, 34));

        // ---- Buzzer ----
        NuevoCable("buz_senal", "Buzzer", ["Arduino"], new Rgb(236, 236, 240), default, Ext.Dupont, Hoyo(4, true, 3), Ext.Jumper, Canal(25, -54), clave: "Buzzer.SENAL",
            etiqueta: (new Vector3(Hoyo(4, true, 3).X, 27, -64), "BUZ", 19));
        NuevoCable("buz_gnd", "Buzzer", [], Negro, Hoyo(4, false, 3), Ext.Jumper, Riel(false, bzMenos.X), Ext.Jumper, Plano);

        // ---- LCD 16x2 con módulo I2C ----
        ConstruirLcd();

        VersionCircuito++;
        ActualizarTexturasArduino(true);
    }

    private Vector3 _bzTop, _jsnConector, _bornNO, _posteNeg, _lcdPines;
    private Pieza _lcdPantalla = null!;

    /// <summary>LCD inclinado sobre un soporte, con el módulo I2C soldado detrás (GND, VCC, SDA, SCL).</summary>
    private void ConstruirLcd()
    {
        var phi = LcdTilt * MathF.PI / 180;
        _lcdM = Matrix4x4.CreateRotationX(phi) * Matrix4x4.CreateTranslation(LcdC.X, .6f, LcdC.Y);
        // Módulo (x derecha, y arriba de la placa, z negativo hacia el borde de atrás), con el origen en el centro del borde delantero.
        Fija("lcd_marco", _m.Caja, new Rgb(255, 255, 255), .3, "Lcd", Bx(new Vector3(0, .8f, -18), new Vector3(80, PcbT, 36)) * _lcdM, TexturasCircuito.LcdPlaca());
        Fija("lcd_bisel", _m.Caja, new Rgb(16, 16, 20), .35, "Lcd", Bx(new Vector3(0, PcbT + 2.8f, -19), new Vector3(76, 5.6f, 28.5f)) * _lcdM);
        _lcdPantalla = Fija("lcd_pantalla", _m.Caja, new Rgb(255, 255, 255), .5, "Lcd", Bx(new Vector3(0, PcbT + 5.8f, -19), new Vector3(71, .4f, 26)) * _lcdM, TexturasPrototipo.Lcd([], false));
        // Placa I2C detrás y su conector de 4 pines que sale hacia la derecha.
        Fija("lcd_i2c", _m.Caja, new Rgb(22, 22, 26), .35, "Lcd", Bx(new Vector3(18, -2.4f, -26), new Vector3(42, PcbT, 19)) * _lcdM);
        Fija("lcd_i2c_pot", _m.Caja, new Rgb(40, 90, 210), .5, "Lcd", Bx(new Vector3(32, -5.2f, -22), new Vector3(8, 4, 8)) * _lcdM);
        var z0 = -26 - 1.5f * Uno.Paso;
        Fija("lcd_i2c_base", Merge(f => { for (var i = 0; i < 4; i++) f.Caja(new Vector3(40.2f, -4.4f, z0 + i * Uno.Paso), new Vector3(2.5f, 2.54f, 2.54f)); }), new Rgb(24, 24, 27), .35, "Lcd", _lcdM);
        Fija("lcd_i2c_pines", Merge(f => { for (var i = 0; i < 4; i++) f.Caja(new Vector3(44f, -4.4f, z0 + i * Uno.Paso), new Vector3(11.5f, .64f, .64f)); }), Oro, .8, "Lcd", _lcdM);
        // Soporte trasero.
        var atras = Vector3.Transform(new Vector3(0, 0, -36), _lcdM);
        Fija("lcd_soporte", _m.Caja, new Rgb(40, 40, 44), .3, "Lcd", Bx(new Vector3(LcdC.X, atras.Y / 2 - .2f, atras.Z - 1.6f), new Vector3(44, atras.Y, 3)));

        var pin0 = Vector3.Transform(new Vector3(41.8f, -4.4f, z0), _lcdM);
        var paso = Vector3.TransformNormal(new Vector3(0, 0, Uno.Paso), _lcdM);
        _lcdPines = pin0;
        var dir = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, _lcdM));
        var colores = new[] { Negro, Rojo, new Rgb(40, 200, 215), new Rgb(165, 165, 175) };
        for (var i = 0; i < 4; i++)
        {
            var a = pin0 + paso * i;
            switch (i)
            {
                case 0: NuevoCable("lcd_gnd", "Lcd", [], colores[i], a, dir, Ext.Dupont, Riel(false, 80), Vector3.UnitY, Ext.Jumper, DesdeLcd(33, 42, -97)); break;
                case 1: NuevoCable("lcd_vcc", "Lcd", [], colores[i], a, dir, Ext.Dupont, Riel(true, 76), Vector3.UnitY, Ext.Jumper, DesdeLcd(37, 46, -99)); break;
                case 2: NuevoCable("lcd_sda", "Lcd", ["Arduino"], colores[i], default, Ext.Dupont, a, Ext.Dupont, HaciaLcd(28, 30, 13), clave: "Lcd.SDA", dirB: dir, etiqueta: (new Vector3(11, 30, 17.5f), "SDA", 21)); break;
                default: NuevoCable("lcd_scl", "Lcd", ["Arduino"], colores[i], default, Ext.Dupont, a, Ext.Dupont, HaciaLcd(28, 34, 9), clave: "Lcd.SCL", dirB: dir, etiqueta: (new Vector3(11, 30, 4.5f), "SCL", 21)); break;
            }
        }
    }

    // ---- Rutas ortogonales -----------------------------------------------------------------------------------------------
    // Todas reciben los extremos de las dos cabezas (a, b) y devuelven los puntos intermedios: se sube, se recorre un "canal"
    // propio (z o x fijos) y se baja. Los cables que van juntos usan canales vecinos, separados unos milímetros.

    /// <summary>Sube, retrocede hasta el canal z, avanza en x y entra al destino.</summary>
    private static Ruta Canal(float y, float z) => (a, b) => [new(a.X, y, a.Z), new(a.X, y, z), new(b.X, y, z), new(b.X, y, b.Z)];
    private static Ruta XLuegoZ(float y) => (a, b) => [new(a.X, y, a.Z), new(b.X, y, a.Z), new(b.X, y, b.Z)];
    private static Ruta ZLuegoX(float y) => (a, b) => [new(a.X, y, a.Z), new(a.X, y, b.Z), new(b.X, y, b.Z)];
    /// <summary>Puente corto y plano, pegado a la protoboard.</summary>
    private static readonly Ruta Plano = (a, b) => [new(a.X, 15.5f, a.Z), new(a.X, 15.5f, b.Z + 4), new(b.X, 15.5f, b.Z + 4), new(b.X, 15.5f, b.Z)];
    /// <summary>Alimentación del Arduino: rodea la placa por la izquierda hasta los rieles.</summary>
    private static Ruta PorIzquierda(float y, float zSalida, float x, float zFondo) => (a, b) =>
        [new(a.X, y, a.Z), new(a.X, y, zSalida), new(x, y, zSalida), new(x, y, zFondo), new(b.X, y, zFondo), new(b.X, y, b.Z)];
    private static Ruta HaciaJsn(float zCanal, float xGiro) => (a, b) =>
        [new(a.X, 25, a.Z), new(a.X, 25, zCanal), new(xGiro, 25, zCanal), new(xGiro, 25, b.Z), new(b.X, 25, b.Z)];
    private static Ruta DelRele(float y, float xGiro, float zFondo) => (a, b) =>
        [new(a.X, y, a.Z), new(xGiro, y, a.Z), new(xGiro, y, zFondo), new(b.X, y, zFondo), new(b.X, y, b.Z)];
    private static Ruta DesdeLcd(float y, float xGiro, float zFondo) => (a, b) =>
        [new(xGiro, a.Y, a.Z), new(xGiro, y, a.Z), new(xGiro, y, zFondo), new(b.X, y, zFondo), new(b.X, y, b.Z)];
    private static Ruta HaciaLcd(float y, float xGiro, float zCanal) => (a, b) =>
        [new(a.X, y, a.Z), new(a.X, y, zCanal), new(xGiro, y, zCanal), new(xGiro, y, b.Z), new(xGiro, b.Y, b.Z)];

    // ---- Cables ----------------------------------------------------------------------------------------------------------

    private void NuevoCable(string id, string comp, string[] requiere, Rgb color, Vector3 a, Ext ta, Vector3 b, Ext tb, Ruta via, string? clave = null, float radio = .7f,
                            Vector3? dirB = null, (Vector3 Pos, string Destino, float Ancho)? etiqueta = null)
        => NuevoCable(id, comp, requiere, color, a, Vector3.UnitY, ta, b, dirB ?? Vector3.UnitY, tb, via, clave, radio, etiqueta);

    private void NuevoCable(string id, string comp, string[] requiere, Rgb color, Vector3 a, Vector3 dirA, Ext ta, Vector3 b, Vector3 dirB, Ext tb, Ruta via,
                            string? clave = null, float radio = .7f, (Vector3 Pos, string Destino, float Ancho)? etiqueta = null)
    {
        var def = new CableDef
        {
            Id = id, Componente = comp, Pieza = Nueva($"cable_{id}", Forma.Vacia(), color, .4, comp, dinamica: true), Requiere = requiere, Color = color,
            A = a, DirA = dirA, TA = ta, B = b, DirB = dirB, TB = tb, Via = via, Radio = radio, ClavePin = clave
        };
        if (etiqueta is { } e)
        {
            def.Etiqueta = Nueva($"etiqueta_{id}", _m.Caja, new Rgb(255, 255, 255), .2, comp);
            def.EtiquetaM = Bx(e.Pos, new Vector3(e.Ancho, 1.2f, 6.8f));
            def.Destino = e.Destino;
        }
        _cables.Add(def);
    }

    private void NuevoCableMundo(string id, string comp, string ruta, float radioMm, Rgb color, string[]? requiere = null)
    {
        var pieza = Nueva($"cable_{id}", Forma.Vacia(), color, .4, comp, dinamica: true);
        _cables.Add(new CableDef { Id = id, Componente = comp, Pieza = pieza, Requiere = requiere ?? [], Color = color, Mundo = ruta, Radio = radioMm });
    }

    private static float LargoExt(Ext e) => e switch { Ext.Dupont => 9f, Ext.Jumper => 5f, Ext.Terminal => 1.4f, _ => 3.5f };

    /// <summary>Genera el cable (tubo + cabezas) y una malla más gruesa que solo sirve para elegirlo con el mouse.</summary>
    private static (Mesh Malla, Mesh Seleccion) ConstruirTubo(CableDef d, Vector3 a, Vector3 b)
    {
        var f = new Forma();
        var sel = new Forma();
        var (la, lb) = (LargoExt(d.TA), LargoExt(d.TB));
        AgregarExtremo(f, a, d.DirA, d.TA, la);
        AgregarExtremo(f, b, d.DirB, d.TB, lb);
        var a2 = a + d.DirA * la;
        var b2 = b + d.DirB * lb;
        var ruta = Forma.Codos([a2, .. d.Via!(a2, b2), b2], 3.2f);
        f.Tubo(ruta, d.Radio, 12, false);
        sel.Tubo(ruta, MathF.Max(d.Radio * 2.2f, 1.6f), 5, false);
        AgregarExtremo(sel, a, d.DirA, d.TA, la);
        AgregarExtremo(sel, b, d.DirB, d.TB, lb);
        return (f.Construir(), sel.Construir());
    }

    private static void AgregarExtremo(Forma f, Vector3 p, Vector3 dir, Ext e, float largo)
    {
        switch (e)
        {
            case Ext.Dupont: f.CajaEje(p, dir, largo, 2.7f); break;
            case Ext.Jumper: f.CajaEje(p, dir, largo, 2.7f); break;
            case Ext.Terminal: f.Cilindro(p, 2.6f, largo, 12); break;
            default: f.Tubo([p, p + dir * largo], .35f, 4); break;
        }
    }

    // ---- Texturas dependientes de los pines elegidos ---------------------------------------------------------------------

    private void ActualizarTexturasArduino(bool inicial = false)
    {
        var usados = new HashSet<string> { "5V", "GND" };
        foreach (var (clave, esperado) in PinesEsperados)
        {
            var actual = !inicial && _estado.Pines.TryGetValue(clave, out var v) ? v : esperado;
            usados.Add(Uno.Normalizar(actual) ?? Uno.Normalizar(esperado)!);
        }
        _ardPieza.Superficie = TexturasCircuito.Arduino(usados);
        _ardPieza.VersionTextura++;
        foreach (var h in Uno.Headers)
        {
            var pieza = _ardHeaders[h.Id];
            pieza.Superficie = TexturasCircuito.Hembra([.. h.Pines.Select(Uno.Rotulo)], [.. h.Pines.Select(usados.Contains)]);
            pieza.VersionTextura++;
        }
    }

    public int VersionCircuito { get; private set; }

    // ---- Colocación en cada cuadro ---------------------------------------------------------------------------------------

    private struct Ctx
    {
        public Vector3 C, Tanque, Bomba, Sensor, Sonda, BombaTop;
        public float Alto, Hs, Rc, Hc, RadZ;
    }

    private Vector3 W(Vector3 l) => new(_c.X + l.X * _u, _yMesa + l.Y * _u, _c.Z + l.Z * _u);
    private Vector3 _c;

    private void ColocarCircuito(in Ctx x, float pulso)
    {
        var ausentes = _estado.Ausentes;
        _u = UMesa;
        _c = x.C;
        _yMesa = AlturaMesa;
        _tab = Matrix4x4.CreateScale(_u) * Matrix4x4.CreateTranslation(_c.X, _yMesa, _c.Z);
        var local = _tab * Pose;
        foreach (var (p, m) in _fijas) p.Mundo = m * local;

        // Estado de los indicadores.
        P("rele_led").Encendido = _estado.ReleActivo ? 1 : 0;
        P("rele_led_pot").Encendido = ausentes.Contains("Rele") || ausentes.Contains("Arduino") ? 0 : .7f;
        foreach (var (id, enc) in new[] { ("verde", _estado.LedVerde), ("ambar", _estado.LedAmbar), ("rojo", _estado.LedRojo) })
        {
            P($"led_{id}").Encendido = enc ? 1 : .02f;
            P($"ledcuerpo_{id}").Encendido = enc ? .45f : 0;
        }
        var onda = P("buzzer_onda");
        onda.Visible = _estado.BuzzerSonando;
        var fase = (float)(_tiempo * 2.2 % 1);
        onda.OpacidadActual = .6f * (1 - fase);
        onda.Encendido = 1 - fase;
        var radioOnda = 8 + 30 * fase;
        onda.Mundo = Matrix4x4.CreateScale(radioOnda, 1.2f, radioOnda) * Matrix4x4.CreateTranslation(_bzTop + new Vector3(0, .3f, 0)) * local;

        ActualizarLcd(!ausentes.Contains("Lcd") && !ausentes.Contains("Arduino"));
        _lcdPantalla.Encendido = _lcdEncendido ? .35f : 0;

        // Pines elegidos por el usuario.
        var clave = string.Join('|', _estado.Pines.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value));
        var cambioPines = clave != _pinesClave;
        if (cambioPines) { _pinesClave = clave; ActualizarTexturasArduino(); }

        foreach (var d in _cables)
        {
            var pin = "";
            if (d.ClavePin is { } cp)
            {
                var esperado = PinesEsperados[cp];
                var actual = _estado.Pines.TryGetValue(cp, out var v) ? v : esperado;
                pin = Uno.Normalizar(actual) ?? Uno.Normalizar(esperado)!;
            }
            if (d.Mundo is null)
            {
                if (d.Sucio || (d.ClavePin is not null && pin != d.PinMostrado))
                {
                    var a = d.ClavePin is null ? d.A : PinUno(pin);
                    var (malla, sel) = ConstruirTubo(d, a, d.B);
                    Asignar(d.Pieza, malla, sel);
                    d.PinMostrado = pin;
                    d.Sucio = false;
                }
                d.Pieza.Mundo = local;
            }
            else
            {
                var huella = HuellaMundo(x);
                if (d.Sucio || d.Huella is null || !huella.AsSpan().SequenceEqual(d.Huella))
                {
                    var (malla, sel) = TuboMundo(d, x);
                    Asignar(d.Pieza, malla, sel);
                    d.Huella = huella;
                    d.Sucio = false;
                }
                d.Pieza.Mundo = Pose;
            }

            var visible = !ausentes.Contains(d.Componente) && d.Requiere.All(r => !ausentes.Contains(r));
            if (d.ClavePin is not null && ausentes.Contains("Arduino")) visible = false;
            d.Pieza.Visible = visible;
            var mal = d.ClavePin is { } k2 && PinIncorrecto(k2, d.Componente);
            d.Pieza.Color = mal ? CableMal : d.Color;
            d.Pieza.Encendido = mal ? .4f * pulso : 0;
            if (d.Etiqueta is { } e)
            {
                e.Mundo = d.EtiquetaM * local;
                e.Visible = visible;
                var texto = d.ClavePin is null ? d.Destino : $"{pin}→{d.Destino}";
                var marca = mal ? texto + "!" : texto;
                if (marca != d.EtiquetaMostrada)
                {
                    e.Superficie = TexturasCircuito.Etiqueta(texto, mal ? CableMal : d.Color, d.EtiquetaM.M11);
                    e.VersionTextura++;
                    d.EtiquetaMostrada = marca;
                }
            }
        }
    }

    private static void Asignar(Pieza p, Mesh malla, Mesh sel)
    {
        p.Mesh = malla;
        p.MallaSeleccion = sel;
        p.VersionMalla++;
    }

    /// <summary>Un cable de señal es incorrecto si su pin actual no es el del montaje original o si el simulador marca el componente como mal conectado.</summary>
    private bool PinIncorrecto(string clave, string componente)
    {
        var esperado = PinesEsperados[clave];
        var actual = _estado.Pines.TryGetValue(clave, out var v) ? v : esperado;
        if (!string.Equals(Uno.Normalizar(actual) ?? actual, Uno.Normalizar(esperado), StringComparison.Ordinal)) return true;
        if (!_estado.MalConectados.Contains(componente)) return false;
        // El simulador lo marca mal por otro motivo: si ninguna señal del componente cambió de pin, se marcan todas.
        foreach (var (k, esp) in PinesEsperados)
            if (k.StartsWith(componente + ".", StringComparison.Ordinal) && _estado.Pines.TryGetValue(k, out var act) && !string.Equals(Uno.Normalizar(act) ?? act, esp, StringComparison.Ordinal)) return false;
        return true;
    }


    /// <summary>Todo lo que mueve a los cables del mundo: si no cambia, no se rehacen.</summary>
    private float[] HuellaMundo(in Ctx x)
    {
        var h = new float[17];
        (h[0], h[1], h[2]) = (x.C.X, x.C.Z, x.Tanque.X);
        (h[3], h[4], h[5]) = (x.Tanque.Z, x.Bomba.X, x.Bomba.Z);
        (h[6], h[7], h[8]) = (x.Sensor.X, x.Sensor.Y, x.Sensor.Z);
        (h[9], h[10], h[11]) = (x.Sonda.X, x.Sonda.Z, x.Alto);
        (h[12], h[13], h[14]) = (x.Hs, _u, _yMesa);
        (h[15], h[16]) = (x.RadZ, x.Rc);
        return h;
    }

    private (Mesh, Mesh) TuboMundo(CableDef d, in Ctx x)
    {
        var k = K;
        var radio = d.Radio * _u;
        List<Vector3> pts = d.Mundo switch
        {
            "Transductor" => RutaTransductor(x, k),
            "Sonda" => RutaSonda(x, k),
            "BombaMas" => RutaBomba(_bornNO, x, k, true, radio),
            "BombaMenos" => RutaBomba(_posteNeg, x, k, false, radio),
            _ => RutaUsb(k, radio)
        };
        var ruta = Forma.Codos(pts, .016f * k);
        return (new Forma().Tubo(ruta, radio, 7, true).Construir(), new Forma().Tubo(ruta, MathF.Max(radio * 2.4f, .0035f), 5, false).Construir());
    }

    /// <summary>Del conector de la placa sube por encima del poste y del tanque, y baja al transductor desde arriba.</summary>
    private List<Vector3> RutaTransductor(in Ctx x, float k)
    {
        var s = W(_jsnConector);
        var arriba = x.Sensor + new Vector3(0, .028f * k, 0);
        var yh = MathF.Max(x.Hs + .075f * k, x.Alto + .16f * k);
        return [s, new(s.X, yh, s.Z), new(s.X, yh, arriba.Z), new(arriba.X, yh, arriba.Z), arriba];
    }

    /// <summary>Sube desde el empalme, pasa por encima de la tapa y entra por un prensaestopa hasta la sonda.</summary>
    private List<Vector3> RutaSonda(in Ctx x, float k)
    {
        var s = W(new Vector3(Empalme.X, 6, Empalme.Y));
        var yh = x.Alto + .055f * k;
        return [s, new(s.X, yh, s.Z), new(s.X, yh, x.Sonda.Z), new(x.Sonda.X, yh, x.Sonda.Z), new(x.Sonda.X, x.Alto - .015f * k, x.Sonda.Z)];
    }

    /// <summary>
    /// Cable de potencia: cruza la mesa hasta el borde derecho, baja por fuera, va apoyado sobre el piso por delante del tanque,
    /// sube por fuera de la cisterna, salta el borde y baja hasta la bomba. Los dos cables van en carriles paralelos sin cruzarse.
    /// </summary>
    private List<Vector3> RutaBomba(Vector3 inicioLocal, in Ctx x, float k, bool positivo, float radio)
    {
        var s = W(inicioLocal);
        var piso = radio + .0006f;
        var altoMesa = _yMesa + (positivo ? 46 : 42) * _u;
        var borde = _c.X + (MesaAncho / 2 + (positivo ? 9 : 4)) * _u;
        var zBorde = _c.Z + (positivo ? 114 : 100) * _u;
        var zCisterna = x.Bomba.Z + x.Rc + .006f * k;
        var carril = MathF.Max(MathF.Max(x.Tanque.Z + x.RadZ + .1f * k, zCisterna + .03f * k), _c.Z + .2f * k) + (positivo ? 0 : .012f * k);
        var bx = x.Bomba.X + (positivo ? -.009f : .009f) * k;
        List<Vector3> r = [s, new(s.X, altoMesa, s.Z), new(borde, altoMesa, s.Z), new(borde, altoMesa, zBorde), new(borde, piso, zBorde), new(borde, piso, carril)];
        // Si la bomba quedó detrás del tanque, se rodea por un costado en lugar de atravesarlo.
        if (zCisterna < x.Tanque.Z + x.RadZ && MathF.Abs(bx - x.Tanque.X) < x.RadZ + .04f * k)
        {
            var lado = x.Tanque.X + (bx < x.Tanque.X ? -1 : 1) * (x.RadZ + (positivo ? .05f : .062f) * k);
            r.Add(new(lado, piso, carril));
            r.Add(new(lado, piso, zCisterna + .02f * k));
            r.Add(new(bx, piso, zCisterna + .02f * k));
        }
        else r.Add(new(bx, piso, carril));
        r.Add(new(bx, piso, zCisterna));
        r.Add(new(bx, x.Hc + .022f * k, zCisterna));
        r.Add(new(bx, x.Hc + .022f * k, x.Bomba.Z));
        r.Add(new(bx, .048f * k, x.Bomba.Z));
        return r;
    }

    /// <summary>USB del ESP32: sale por el borde derecho, baja al piso y se va hacia atrás, lejos del tanque.</summary>
    private List<Vector3> RutaUsb(float k, float radio)
    {
        var s = W(new Vector3(EspC.X, YPcb + 3f, EspC.Y + Esp32Placa.Largo / 2 + 14));
        var piso = radio + .0006f;
        var borde = _c.X + (MesaAncho / 2 + 5) * _u;
        var z = s.Z + 14 * _u;
        return [s, new(s.X, s.Y, z), new(borde, s.Y, z), new(borde, piso, z), new(borde, piso, _c.Z - .34f * k)];
    }
}
