namespace AguaTanques.Rendering;

/// <summary>
/// Texturas de las placas y de la protoboard, dibujadas con Direct2D a una escala fija de píxeles por milímetro, de modo que cada
/// pin, rótulo y agujero cae exactamente donde la escena 3D engancha el cable (medidas en <see cref="Uno"/>, <see cref="Proto"/> y otras).
/// El arte sigue las fotos de los módulos reales (Arduino UNO R3, ESP32 DevKit, JSN-SR04T, relé SRD-05VDC, LCD 1602 con I2C).
/// </summary>
internal static class TexturasCircuito
{
    private static readonly Rgb Blanco = new(236, 240, 244);
    private static readonly Rgb Estano = new(196, 198, 202);
    private static readonly Rgb Oro = new(214, 178, 84);
    private static readonly Rgb Ambar = new(255, 190, 50);

    private static Rgb C(int r, int g, int b) => new((byte)r, (byte)g, (byte)b);

    /// <summary>Trazado SVG "M x,y L x,y ..." con punto decimal (independiente del idioma de Windows).</summary>
    private static string Ruta(params double[] xy)
    {
        var s = new System.Text.StringBuilder();
        for (var i = 0; i < xy.Length; i += 2)
            s.Append(i == 0 ? "M " : " L ").Append(xy[i].ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(xy[i + 1].ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        return s.ToString();
    }

    // ---- Arduino UNO -------------------------------------------------------------------------------------------------

    private const double SU = 15; // píxeles por milímetro

    /// <summary>Arduino UNO R3 visto desde arriba. Los rótulos de los pines en uso salen en ámbar.</summary>
    public static Drawing Arduino(IReadOnlySet<string> usados) => new((int)(Uno.Ancho * SU), (int)(Uno.Alto * SU), p =>
    {
        double W = Uno.Ancho * SU, H = Uno.Alto * SU;
        double X(double mm) => mm * SU;
        p.Box(0, 0, W, H, C(0, 78, 148).With(), 22);
        p.Box(5, 5, W - 10, H - 10, C(0, 102, 184).With(), 20);
        // Agujeros de fijación.
        foreach (var (x, z) in new[] { (14.0, 2.5), (15.3, 50.7), (66.1, 12.3), (66.1, 35.5) })
        {
            p.Circle(X(x), X(z), 2.6 * SU * .72, C(214, 214, 206).With());
            p.Circle(X(x), X(z), 1.5 * SU * .72, C(12, 30, 46).With());
        }
        // Botón de reinicio.
        p.Box(X(2.8), X(1.4), X(6.2), X(5.6), C(150, 152, 156).With(), 6);
        p.Circle(X(5.9), X(4.2), X(1.5), C(150, 90, 80).With());
        p.Text("RESET", X(6), X(8.6), 15, Blanco.With(.85), "Bahnschrift", center: true);
        // ICSP del ATmega16U2 y microcontrolador USB.
        p.Box(X(14.8), X(9.8), X(8), X(4.6), C(24, 24, 28).With(), 3);
        for (var i = 0; i < 3; i++) for (var j = 0; j < 2; j++) p.Circle(X(16.8 + i * 2.54), X(10.85 + j * 2.54), 7, Oro.With());
        p.Box(X(17.6), X(16.2), X(5.2), X(5.0), C(26, 28, 34).With(), 3);
        p.Box(X(13.6), X(23.9), X(6.4), X(2.6), Estano.With(), 10);
        p.Text("ATmega16U2", X(20.2), X(22.5), 15, Blanco.With(.85), "Bahnschrift", center: true);
        // Regulador, capacitores electrolíticos y diodo.
        p.Box(X(4), X(32.5), X(8), X(6.5), C(28, 28, 32).With(), 3);
        foreach (var cx in new[] { 18.8, 26.0 })
        {
            p.Circle(X(cx), X(43.4), X(3.3), C(10, 10, 12).With());
            p.Circle(X(cx), X(43.4), X(3.1), C(190, 194, 200).With());
            p.Text("47", X(cx), X(43.4), 22, C(40, 44, 50).With(), "Bahnschrift", center: true, bold: true);
        }
        p.Box(X(18.6), X(50.2), X(7.6), X(2.4), C(30, 30, 34).With(), 3);
        // LED L, TX, RX y ON.
        foreach (var (z, t) in new[] { (10.5, "L"), (16.6, "TX"), (18.9, "RX") })
        {
            p.Box(X(27.2), X(z - .9), X(3.2), X(1.8), (t == "L" ? C(255, 190, 70) : C(255, 170, 40)).With(), 3);
            p.Text(t, X(24.8), X(z), 15, Blanco.With(.9), "Bahnschrift", center: true);
        }
        p.Box(X(60.6), X(15.7), X(2.8), X(1.8), C(110, 230, 120).With(), 3);
        p.Text("ON", X(65.2), X(16.6), 15, Blanco.With(.9), "Bahnschrift", center: true);
        // ICSP del ATmega328P.
        p.Box(X(62.7), X(21.6), X(5), X(7.7), C(24, 24, 28).With(), 3);
        for (var i = 0; i < 2; i++) for (var j = 0; j < 3; j++) p.Circle(X(64.4 + i * 2.54), X(23.2 + j * 2.54), 7, Oro.With());
        p.Text("ICSP", X(65.2), X(20.6), 16, Blanco.With(.9), "Bahnschrift", center: true);
        // Microcontrolador ATmega328P (DIP-28).
        p.Box(X(29.6), X(31.4), X(38), X(9.9), C(26, 26, 30).With(), 4);
        for (var i = 0; i < 14; i++)
        {
            var px = X(31.5 + i * 2.54);
            p.Box(px - 5, X(31.1), 10, X(1.3), Estano.With());
            p.Box(px - 5, X(42.2) - 2, 10, X(1.3), Estano.With());
        }
        p.Circle(X(33), X(37.2), X(1.1), C(10, 10, 12).With());
        p.Circle(X(64.4), X(37.2), X(1.1), C(10, 10, 12).With());
        p.Text("ATMEGA328P-PU", X(48.6), X(36.4), 26, C(178, 180, 186).With(), "Bahnschrift", center: true);
        // Rótulos impresos: ARDUINO, símbolo infinito y UNO.
        p.Circle(X(36.4), X(15.6), X(2.9), Blanco.With(), 11);
        p.Circle(X(42.4), X(15.6), X(2.9), Blanco.With(), 11);
        p.Box(X(35.0), X(15.2), X(2.8), 8, Blanco.With());
        p.Box(X(41.0), X(15.2), X(2.8), 8, Blanco.With());
        p.Box(X(42.1), X(14.0), 8, X(2.8), Blanco.With());
        p.Text("ARDUINO", X(39.4), X(21.4), 33, Blanco.With(), "Bahnschrift", center: true, bold: true);
        p.Box(X(47.2), X(11.4), X(12.6), X(5.8), Blanco.With(.9), 28);
        p.Box(X(47.2) + 5, X(11.4) + 5, X(12.6) - 10, X(5.8) - 10, C(0, 102, 184).With(), 24);
        p.Text("UNO", X(53.5), X(14.3), 58, Blanco.With(), "Bahnschrift", center: true);
        p.Text("WWW.ARDUINO.CC - MADE IN ITALY", X(44.5), X(29.9), 14, Blanco.With(.9), "Bahnschrift");
        // Líneas y títulos de los grupos de pines.
        p.Box(X(34), X(9.3), X(29), 3, Blanco.With());
        p.Text("DIGITAL (PWM~)", X(53), X(10.5), 22, Blanco.With(), "Bahnschrift", center: true, bold: true);
        p.Box(X(36.4), X(43.55), X(12), 2, Blanco.With());
        p.Text("POWER", X(42.4), X(44.45), 20, Blanco.With(), "Bahnschrift", center: true, bold: true);
        p.Box(X(52.0), X(43.55), X(15), 2, Blanco.With());
        p.Text("ANALOG IN", X(59.6), X(44.45), 20, Blanco.With(), "Bahnschrift", center: true, bold: true);

        // Rótulos de los pines, girados como en la placa real.
        foreach (var h in Uno.Headers)
            for (var i = 0; i < h.Pines.Length; i++)
            {
                var pin = h.Pines[i];
                var texto = Uno.Rotulo(pin);
                if (texto.Length == 0) continue;
                var pwm = pin is "D3" or "D5" or "D6" or "D9" or "D10" or "D11";
                if (pin == "D1") texto = "TX→1";
                if (pin == "D0") texto = "RX←0";
                if (pwm) texto = "~" + texto;
                var usado = usados.Contains(pin) || (pin is "5V" && usados.Contains("5V"));
                var x = X(h.X0 + i * Uno.Paso);
                var z = h.Z < Uno.Alto / 2 ? X(Uno.Borde + 4.3) : X(Uno.Alto - Uno.Borde - 3.55);
                p.Label(texto, x, z, -90, texto.Length > 4 ? 18 : 22, (usado ? Ambar : Blanco).With());
            }
    }) { Escala = 4 };

    /// <summary>Cara superior de un bloque de pines hembra: agujeros cuadrados; los pines en uso llevan un aro ámbar.</summary>
    public static Drawing Hembra(string[] rotulos, bool[] usado) => new(rotulos.Length * 64, 64, p =>
    {
        var n = rotulos.Length;
        p.Box(0, 0, n * 64, 64, C(24, 24, 27).With());
        for (var i = 0; i < n; i++)
        {
            p.Box(i * 64 + 15, 4, 34, 30, C(52, 52, 58).With(), 3);
            p.Box(i * 64 + 20, 9, 24, 20, C(4, 4, 5).With(), 2);
            if (usado[i]) p.Circle(i * 64 + 32, 19, 20, Ambar.With(), 4);
            p.Text(rotulos[i], i * 64 + 32, 48, rotulos[i].Length switch { <= 2 => 30, 3 => 28, 4 => 24, _ => 20 }, (usado[i] ? Ambar : Blanco).With(), "Bahnschrift", center: true, bold: true);
        }
    }) { Escala = 3 };

    // ---- Protoboard --------------------------------------------------------------------------------------------------

    private const double SP = 10;

    /// <summary>Protoboard de 830 puntos con rieles rojo y azul, canal central y numeración.</summary>
    public static Drawing Protoboard() => new((int)(Proto.Largo * SP), (int)(Proto.Ancho * SP), p =>
    {
        double W = Proto.Largo * SP, H = Proto.Ancho * SP;
        double X(double x) => (x + Proto.Largo / 2) * SP;
        double Z(double z) => (z + Proto.Ancho / 2) * SP;
        p.Box(0, 0, W, H, C(236, 234, 224).With(), 14);
        // Canal central.
        p.Box(0, Z(-2.5), W, 5 * SP * .5, C(206, 204, 192).With());
        void Agujero(double x, double z) => p.Box(X(x) - 4.2, Z(z) - 4.2, 8.4, 8.4, C(58, 58, 62).With(), 1.5);
        for (var i = 0; i < Proto.Columnas; i++)
            for (var k = 0; k < 5; k++)
            {
                Agujero(Proto.ColX(i), Proto.FilaZ(true, k));
                Agujero(Proto.ColX(i), Proto.FilaZ(false, k));
            }
        foreach (var atras in new[] { true, false })
            for (var j = 0; j < Proto.AgujerosRiel; j++)
            {
                Agujero(Proto.RielX(j), Proto.RielZ(atras, true));
                Agujero(Proto.RielX(j), Proto.RielZ(atras, false));
            }
        // Líneas de color de los rieles y signos.
        foreach (var atras in new[] { true, false })
        {
            var zr = Proto.RielZ(atras, true);
            var zb = Proto.RielZ(atras, false);
            var lado = atras ? -1 : 1;
            p.Box(X(-75), Z(zr + lado * 2.1) - 1.5, 75 * 2 * SP + 20, 3, C(220, 50, 50).With());
            p.Box(X(-75), Z(zb - lado * 2.1) - 1.5, 75 * 2 * SP + 20, 3, C(50, 90, 220).With());
            p.Text("+", X(-79.5), Z(zr), 26, C(220, 50, 50).With(), "Bahnschrift", center: true, bold: true);
            p.Text("−", X(-79.5), Z(zb), 26, C(50, 90, 220).With(), "Bahnschrift", center: true, bold: true);
        }
        // Letras de filas y números de columna.
        for (var k = 0; k < 5; k++)
        {
            p.Text("abcde"[k].ToString(), X(-83) + 4, Z(Proto.FilaZ(true, k)), 17, C(90, 90, 96).With(), "Bahnschrift", center: true);
            p.Text("fghij"[k].ToString(), X(-83) + 4, Z(Proto.FilaZ(false, k)), 17, C(90, 90, 96).With(), "Bahnschrift", center: true);
        }
        for (var i = 4; i < Proto.Columnas; i += 5)
        {
            p.Text($"{i + 1}", X(Proto.ColX(i)), Z(-2.4 - 0.2), 15, C(90, 90, 96).With(), "Bahnschrift", center: true);
        }
    }) { Escala = 4 };

    // ---- ESP32 -------------------------------------------------------------------------------------------------------

    private const double SE = 20;

    /// <summary>ESP32 DevKit (30 pines) visto desde arriba: antena arriba, USB abajo, rótulos de pines a los lados.</summary>
    public static Drawing Esp32() => new((int)(Esp32Placa.Ancho * SE), (int)(Esp32Placa.Largo * SE), p =>
    {
        double W = Esp32Placa.Ancho * SE, H = Esp32Placa.Largo * SE;
        double X(double mm) => mm * SE;
        p.Box(0, 0, W, H, C(22, 22, 26).With(), 10);
        // Módulo ESP-WROOM-32: antena impresa arriba y blindaje metálico.
        p.Box(X(5.1), X(.6), X(18.1), X(6), C(30, 30, 34).With(), 4);
        p.Stroke(Ruta(X(6.5), X(5.2), X(6.5), X(1.8), X(9), X(1.8), X(9), X(5.2), X(11.5), X(5.2), X(11.5), X(1.8), X(14), X(1.8), X(14), X(5.2), X(16.5), X(5.2), X(16.5), X(1.8), X(19), X(1.8), X(19), X(5.2), X(21.5), X(5.2)), C(214, 178, 84).With(), 5);
        p.Box(X(5.1), X(6.6), X(18.1), X(19.4), C(186, 188, 192).With(), 4);
        p.Text("ESP-WROOM-32", X(14.15), X(11), 32, C(70, 72, 78).With(), "Bahnschrift", center: true, bold: true);
        p.Text("CE", X(10), X(15), 28, C(70, 72, 78).With(), "Bahnschrift", center: true);
        p.Text("FCC ID", X(17.5), X(15), 24, C(70, 72, 78).With(), "Bahnschrift", center: true);
        p.Text("circuits4you", X(14.15), X(22), 26, C(90, 92, 98).With(), "Bahnschrift", center: true);
        // Regulador, chip USB-serie y componentes.
        p.Box(X(9.5), X(29.8), X(9.3), X(5.6), C(40, 40, 46).With(), 3);
        p.Box(X(9.0), X(36.4), X(10.3), X(5.4), C(30, 30, 36).With(), 3);
        for (var i = 0; i < 5; i++) p.Box(X(8 + i * 2.5), X(28.4), X(1.4), X(.9), C(210, 170, 70).With());
        p.Box(X(10.4), X(24.8), X(7.6), X(1.2), C(210, 170, 70).With());
        // Botones EN y BOOT.
        p.Box(X(4.2), X(44.6), X(5.4), X(3.8), Estano.With(), 4);
        p.Box(X(18.6), X(44.6), X(5.4), X(3.8), Estano.With(), 4);
        p.Text("EN", X(6.9), X(49.6), 24, Blanco.With(.9), "Bahnschrift", center: true);
        p.Text("BOOT", X(21.3), X(49.6), 24, Blanco.With(.9), "Bahnschrift", center: true);
        // Pines y rótulos.
        var izq = (Esp32Placa.Ancho - Esp32Placa.SepFilas) / 2;
        for (var i = 0; i < 15; i++)
        {
            var z = Esp32Placa.Z0 + i * Uno.Paso;
            foreach (var (x, nombre, lado) in new[] { (izq, Esp32Placa.Izquierda[i], 1), (izq + Esp32Placa.SepFilas, Esp32Placa.Derecha[i], -1) })
            {
                p.Circle(X(x), X(z), X(.95), Oro.With());
                p.Circle(X(x), X(z), X(.45), C(30, 30, 34).With());
                var usado = nombre is "RX2" or "TX2" or "GND";
                const double letra = 22;
                var ancho = nombre.Length * letra * .56;
                p.Text(nombre, X(x) + lado * (X(1.5) + ancho / 2), X(z), letra, (usado ? Ambar : Blanco).With(.95), "Bahnschrift", center: true);
            }
        }
    }) { Escala = 3 };

    // ---- JSN-SR04T ---------------------------------------------------------------------------------------------------

    public const float JsnAncho = 42f, JsnFondo = 31f;
    private const double SJ = 20;

    /// <summary>Placa del JSN-SR04T (azul, con cristal, capacitores y rótulos 5V Trig Echo GND junto al encabezado).</summary>
    public static Drawing Jsn() => new((int)(JsnAncho * SJ), (int)(JsnFondo * SJ), p =>
    {
        double W = JsnAncho * SJ, H = JsnFondo * SJ;
        double X(double mm) => mm * SJ;
        p.Box(0, 0, W, H, C(10, 70, 140).With(), 12);
        p.Box(4, 4, W - 8, H - 8, C(16, 96, 176).With(), 10);
        foreach (var (x, z) in new[] { (2.6, 2.6), (39.4, 2.6), (2.6, 28.4), (39.4, 28.4) })
        {
            p.Circle(X(x), X(z), X(1.15), C(222, 222, 214).With());
            p.Circle(X(x), X(z), X(.7), C(10, 26, 42).With());
        }
        // Chips (TSSOP y SOIC) y cristal.
        p.Box(X(15), X(12.4), X(8.6), X(5), C(24, 24, 28).With(), 2);
        p.Box(X(21), X(19.6), X(8), X(5.4), C(24, 24, 28).With(), 2);
        for (var i = 0; i < 10; i++) { p.Box(X(15.4 + i * .85), X(11.6), 5, X(.8), Estano.With()); p.Box(X(15.4 + i * .85), X(17.4), 5, X(.8), Estano.With()); }
        for (var i = 0; i < 7; i++) { p.Box(X(21.5 + i * 1.1), X(18.8), 6, X(.8), Estano.With()); p.Box(X(21.5 + i * 1.1), X(25), 6, X(.8), Estano.With()); }
        p.Box(X(4), X(21.8), X(7), X(3.2), Estano.With(), 12);
        p.Circle(X(23.5), X(5.4), X(1.9), C(20, 24, 40).With());
        p.Circle(X(23.5), X(5.4), X(1.7), C(190, 194, 200).With());
        p.Circle(X(28), X(5.8), X(2.1), C(10, 70, 40).With());
        p.Circle(X(28), X(5.8), X(1.9), C(30, 130, 70).With());
        // Resistencias y capacitores SMD.
        for (var i = 0; i < 18; i++)
        {
            var (x, z) = (10 + (i % 6) * 2.2, 7 + (i / 6) * 1.7 + (i % 2) * .5);
            p.Box(X(x), X(z), X(1.5), X(.8), C(30, 30, 34).With());
            p.Box(X(x), X(z), X(.35), X(.8), Estano.With());
            p.Box(X(x + 1.15), X(z), X(.35), X(.8), Estano.With());
        }
        for (var i = 0; i < 14; i++)
        {
            var (x, z) = (24.8 + (i % 4) * 1.9, 11.2 + (i / 4) * 1.8);
            p.Box(X(x), X(z), X(1.5), X(.8), C(38, 30, 26).With());
        }
        // Rótulos de los pines (el encabezado va en el borde derecho; z = 15,5 ± 1,27 · 2,54).
        string[] nombres = ["5V", "TRIG", "ECHO", "GND"];
        for (var i = 0; i < 4; i++)
        {
            var z = 15.5 + (-1.5 + i) * 2.54;
            p.Text(nombres[i], X(35.6), X(z), 30, Blanco.With(.95), "Bahnschrift", center: true, bold: true);
        }
        p.Text("JSN-SR04T", X(11), X(28), 32, Blanco.With(.85), "Bahnschrift", center: true);
        p.Text("TRANSDUCTOR", X(8.3), X(14), 20, Blanco.With(.8), "Bahnschrift", center: true);
        p.Text("↓", X(8.3), X(17), 17, Blanco.With(.8), "Bahnschrift", center: true);
    }) { Escala = 3 };

    // ---- Relé --------------------------------------------------------------------------------------------------------

    public const float ReleAncho = 50f, ReleFondo = 26f;
    private const double SR = 20;

    /// <summary>Módulo de relé de 1 canal: PCB azul con optoacoplador, rótulos IN/GND/VCC y NO/COM/NC.</summary>
    public static Drawing Rele() => new((int)(ReleAncho * SR), (int)(ReleFondo * SR), p =>
    {
        double W = ReleAncho * SR, H = ReleFondo * SR;
        double X(double mm) => mm * SR;
        p.Box(0, 0, W, H, C(18, 70, 150).With(), 10);
        p.Box(4, 4, W - 8, H - 8, C(26, 92, 184).With(), 8);
        foreach (var (x, z) in new[] { (2.2, 2.2), (47.8, 2.2), (2.2, 23.8), (47.8, 23.8) })
        {
            p.Circle(X(x), X(z), X(1.0), C(222, 222, 214).With());
            p.Circle(X(x), X(z), X(.6), C(10, 26, 50).With());
        }
        // Optoacoplador, transistor, diodo y resistencias.
        p.Box(X(31.4), X(2.2), X(5.6), X(4), C(24, 24, 28).With(), 2);
        for (var i = 0; i < 2; i++) { p.Box(X(32 + i * 3.8), X(1.5), 10, X(.8), Estano.With()); p.Box(X(32 + i * 3.8), X(6.1), 10, X(.8), Estano.With()); }
        p.Text("PC817", X(34.2), X(4.2), 30, C(178, 180, 186).With(), "Bahnschrift", center: true);
        p.Box(X(32.4), X(20.6), X(3.4), X(2.6), C(24, 24, 28).With(), 2);
        p.Box(X(24), X(21.6), X(3.4), X(1.6), C(210, 170, 60).With(), 2);
        for (var i = 0; i < 3; i++) p.Box(X(16 + i * 2.8), X(2.4), X(1.5), X(.8), C(30, 30, 34).With());
        // Rótulos: encabezado (IN, GND, VCC) y bornera (NO, COM, NC).
        string[] ent = ["IN", "GND", "VCC"];
        for (var i = 0; i < 3; i++)
            p.Text(ent[i], X(6.4), X(13 + (i - 1) * 2.54), 30, Blanco.With(.95), "Bahnschrift", bold: true);
        string[] sal = ["NO", "COM", "NC"];
        for (var i = 0; i < 3; i++)
            p.Text(sal[i], X(35.2), X(13 + (i - 1) * 5), 30, Blanco.With(.95), "Bahnschrift", center: true, bold: true);
    }) { Escala = 3 };

    /// <summary>Tapa del relé SRD-05VDC-SL-C (azul, con leyendas).</summary>
    public static Drawing ReleCubo() => new(380, 310, p =>
    {
        p.Box(0, 0, 380, 310, C(26, 100, 200).With());
        p.Box(6, 6, 368, 298, C(30, 110, 214).With(), 6);
        p.Text("SONGLE", 190, 62, 46, Blanco.With(), "Bahnschrift", center: true, bold: true);
        p.Text("SRD-05VDC-SL-C", 190, 128, 34, Blanco.With(), "Bahnschrift", center: true, bold: true);
        p.Text("10A 250VAC  10A 30VDC", 190, 186, 25, Blanco.With(.9), "Bahnschrift", center: true);
        p.Text("10A 125VAC  10A 28VDC", 190, 222, 25, Blanco.With(.9), "Bahnschrift", center: true);
        p.Text("UL  CQC  TUV", 190, 270, 22, Blanco.With(.75), "Bahnschrift", center: true);
    }) { Escala = 3 };

    /// <summary>Cara superior de la bornera de tres tornillos (NO, COM, NC de atrás hacia adelante).</summary>
    public static Drawing Bornera() => new(200, 600, p =>
    {
        p.Box(0, 0, 200, 600, C(26, 96, 190).With());
        for (var i = 0; i < 3; i++)
        {
            double y = 100 + i * 200;
            p.Circle(100, y, 70, C(20, 70, 140).With());
            p.Circle(100, y, 58, C(200, 202, 206).With());
            p.Box(48, y - 7, 104, 14, C(60, 62, 68).With(), 3);
        }
    }) { Escala = 2 };

    // ---- Fuente de 12 V ----------------------------------------------------------------------------------------------

    public const float FuenteAncho = 70f, FuenteFondo = 40f;

    public static Drawing Fuente() => new((int)(FuenteAncho * 10), (int)(FuenteFondo * 10), p =>
    {
        p.Box(0, 0, 700, 400, C(34, 36, 42).With(), 24);
        p.Box(130, 40, 520, 320, C(218, 220, 224).With(), 10);
        p.Text("FUENTE 12 V DC", 390, 110, 50, C(30, 32, 38).With(), "Bahnschrift", center: true, bold: true);
        p.Text("ENTRADA 100-240 V AC", 390, 190, 32, C(60, 62, 68).With(), "Bahnschrift", center: true);
        p.Text("SALIDA 12 V  2 A", 390, 250, 32, C(60, 62, 68).With(), "Bahnschrift", center: true);
        p.Text("Alimenta la bomba", 390, 310, 28, C(90, 92, 98).With(), "Bahnschrift", center: true);
        p.Text("+", 60, 90, 60, C(240, 70, 70).With(), "Bahnschrift", center: true, bold: true);
        p.Text("−", 60, 310, 60, C(220, 224, 230).With(), "Bahnschrift", center: true, bold: true);
    }) { Escala = 4 };

    // ---- LCD ---------------------------------------------------------------------------------------------------------

    /// <summary>Placa verde del LCD 1602 con sus cuatro agujeros dorados y los rótulos del conector de 16 pines.</summary>
    public static Drawing LcdPlaca() => new(800, 360, p =>
    {
        p.Box(0, 0, 800, 360, C(24, 130, 56).With(), 12);
        p.Box(8, 8, 784, 344, C(30, 154, 66).With(), 10);
        foreach (var (x, y) in new[] { (30, 30), (770, 30), (30, 330), (770, 330) })
        {
            p.Circle(x, y, 22, Oro.With());
            p.Circle(x, y, 12, C(14, 60, 28).With());
        }
        string[] n = ["VSS", "VDD", "V0", "RS", "RW", "E", "D0", "D1", "D2", "D3", "D4", "D5", "D6", "D7", "A", "K"];
        for (var i = 0; i < 16; i++)
        {
            p.Circle(116 + i * 25.4, 20, 7, Oro.With());
            p.Circle(116 + i * 25.4, 20, 3, C(14, 60, 28).With());
            p.Label(n[i], 116 + i * 25.4, 52, -90, 13, Blanco.With(.9));
        }
    }) { Escala = 4 };

    /// <summary>Placa trasera I2C (PCF8574) con el potenciómetro azul; solo se ve al girar la vista.</summary>
    public static Drawing LcdI2c() => new(420, 190, p =>
    {
        p.Box(0, 0, 420, 190, C(24, 24, 28).With(), 8);
        p.Box(130, 46, 110, 100, C(10, 10, 12).With(), 3);
        p.Text("PCF8574T", 185, 96, 16, C(130, 132, 138).With(), "Bahnschrift", center: true);
        p.Box(300, 50, 54, 54, C(40, 90, 210).With(), 4);
        p.Circle(327, 77, 18, C(220, 222, 226).With());
        p.Text("GND VCC SDA SCL", 340, 160, 14, Blanco.With(.9), "Bahnschrift", center: true);
        p.Text("LED", 40, 28, 13, Blanco.With(.9), "Bahnschrift", center: true);
    }) { Escala = 4 };

    // ---- Etiquetas de cable ------------------------------------------------------------------------------------------

    /// <summary>Banderita de cable: fondo del color del cable y texto con el pin y el destino.</summary>
    public static Drawing Etiqueta(string texto, Rgb color, float anchoMm)
    {
        var w = (int)(anchoMm * 10);
        var tinta = color.R * .3 + color.G * .6 + color.B * .1 > 140 ? C(12, 12, 16) : Blanco;
        return new(w, 68, p =>
        {
            p.Box(0, 0, w, 68, color.With());
            p.Box(3, 3, w - 6, 3, tinta.With(.7));
            p.Text(texto, w / 2.0, 35, Math.Min(44, (w - 8) / (texto.Length * .7)), tinta.With(), "Bahnschrift", center: true, bold: true);
        }) { Escala = 5 };
    }

    // ---- Resistencias ------------------------------------------------------------------------------------------------

    /// <summary>Resistencia de 4 bandas (cuerpo beige). Las bandas van a lo largo del eje, que es la coordenada v de la malla.</summary>
    public static Drawing Resistencia(Rgb b1, Rgb b2, Rgb b3) => new(32, 256, p =>
    {
        p.Box(0, 0, 32, 256, C(214, 186, 128).With());
        p.Box(0, 0, 32, 30, C(196, 168, 112).With());
        p.Box(0, 226, 32, 30, C(196, 168, 112).With());
        p.Box(0, 52, 32, 16, b1.With());
        p.Box(0, 84, 32, 16, b2.With());
        p.Box(0, 116, 32, 16, b3.With());
        p.Box(0, 180, 32, 16, C(212, 175, 55).With());
    }) { Escala = 2 };

    /// <summary>Plaquita con el valor en ohmios, junto a la resistencia.</summary>
    public static Drawing ValorResistencia(string valor) => new(148, 48, p =>
    {
        p.Box(0, 0, 148, 48, C(18, 22, 30).With());
        p.Text(valor, 74, 25, 38, C(255, 214, 90).With(), "Bahnschrift", center: true, bold: true);
    }) { Escala = 5 };

    public static readonly Rgb Negro = new(20, 20, 22), Marron = new(120, 64, 20), Rojo = new(210, 30, 30), Amarillo = new(240, 210, 30), Violeta = new(130, 50, 170);
}
