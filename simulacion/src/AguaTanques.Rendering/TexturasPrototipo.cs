namespace AguaTanques.Rendering;

/// <summary>
/// Dibujos de la pantalla LCD y de la regla del tanque, hechos con Direct2D por código (como las texturas del mando).
/// Las placas del circuito (Arduino, ESP32, relé, JSN-SR04T, protoboard) están en <see cref="TexturasCircuito"/>.
/// </summary>
internal static class TexturasPrototipo
{
    private static readonly Rgb Blanco = new(236, 240, 244);

    /// <summary>Pantalla LCD 16×2 con retroiluminación azul y letras blancas. Muestra las dos líneas del firmware.</summary>
    public static Drawing Lcd(string[] lineas, bool encendida) => new(512, 200, p =>
    {
        p.Box(0, 0, 512, 200, new Rgb(14, 14, 18).With());
        var fondo = encendida ? new Rgb(28, 70, 214) : new Rgb(22, 30, 62);
        p.Box(26, 34, 460, 132, fondo.With(), 4);
        var tinta = encendida ? new Rgb(238, 244, 255) : new Rgb(40, 52, 96);
        // Celdas de 5×8 puntos de cada carácter, apenas marcadas.
        for (var fila = 0; fila < 2; fila++)
            for (var col = 0; col < 16; col++)
                p.Box(38 + col * 27.5, 48 + fila * 56, 24, 46, (encendida ? new Rgb(22, 58, 190) : new Rgb(26, 36, 72)).With());
        for (var fila = 0; fila < Math.Min(2, lineas.Length); fila++)
        {
            var texto = (lineas[fila] ?? "").PadRight(16)[..16];
            for (var col = 0; col < 16; col++)
                p.Text(texto[col].ToString(), 38 + col * 27.5 + 12, 71 + fila * 56, 40, tinta.With(), "Consolas", center: true, bold: true);
        }
    }) { Escala = 4 };

    /// <summary>Etiqueta de la escala de nivel pegada al tanque.</summary>
    public static Drawing Regla(double alturaM) => new(64, 512, p =>
    {
        p.Box(0, 0, 64, 512, Blanco.With(.9));
        var pasos = (int)Math.Round(alturaM * 100);
        for (var cm = 0; cm <= pasos; cm++)
        {
            var y = 512 - cm / (double)pasos * 512;
            var largo = cm % 10 == 0 ? 40 : cm % 5 == 0 ? 26 : 14;
            if (pasos > 200 && cm % 5 != 0) continue;
            p.Box(0, y - 1, largo, 2, new Rgb(30, 34, 40).With());
        }
    });
}
