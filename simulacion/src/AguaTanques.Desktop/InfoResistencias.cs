using Windows.UI;

namespace AguaTanques.Desktop;

/// <summary>Resistencias del circuito: valor, código de colores y para qué sirven. El id es el de la pieza en la escena 3D.</summary>
public sealed record InfoResistencia(string Id, string Valor, string Lugar, string Bandas, Color[] Colores, string Funcion, string SiFalta)
{
    private static readonly Color Rojo = Rgb(210, 30, 30), Marron = Rgb(120, 64, 20), Negro = Rgb(20, 20, 22), Amarillo = Rgb(240, 210, 30),
        Violeta = Rgb(130, 50, 170), Dorado = Rgb(212, 175, 55);

    private static Color Rgb(byte r, byte g, byte b) => Color.FromArgb(255, r, g, b);

    private static InfoResistencia DeLed(string id, string color) => new("res_" + id, "220 Ω", "LED " + color, "rojo · rojo · marrón · dorado",
        [Rojo, Rojo, Marron, Dorado], "Limita la corriente que pasa por el LED para que no se queme ni dañe el pin del Arduino.",
        "el LED recibiría demasiada corriente y podría quemarse, y también dañar el pin.");

    public static IReadOnlyList<InfoResistencia> Todas { get; } =
    [
        DeLed("verde", "verde"), DeLed("ambar", "ámbar"), DeLed("rojo", "rojo"),
        new("res_dsx", "4,7 kΩ", "sonda DS18B20", "amarillo · violeta · rojo · dorado", [Amarillo, Violeta, Rojo, Dorado],
            "Une el cable de datos con 5 V (pull-up) para que la sonda de temperatura pueda comunicarse.",
            "el Arduino no podría leer la temperatura."),
        new("res_r1", "1 kΩ", "divisor del ESP32 (R1)", "marrón · negro · rojo · dorado", [Marron, Negro, Rojo, Dorado],
            "Con la de 2 kΩ baja la señal de 5 V del Arduino a unos 3,3 V, que es lo que admite el ESP32.",
            "el ESP32 no recibiría los datos del Arduino."),
        new("res_r2", "2 kΩ", "divisor del ESP32 (R2)", "rojo · negro · rojo · dorado", [Rojo, Negro, Rojo, Dorado],
            "Va a tierra y completa el divisor: 5 V × 2 / (1 + 2) ≈ 3,3 V.",
            "llegarían 5 V al ESP32 y podría dañarse."),
    ];

    public static InfoResistencia? Buscar(string? id) => Todas.FirstOrDefault(r => r.Id == id);
    public string Titulo => $"Resistencia de {Valor} · {Lugar}";
}
