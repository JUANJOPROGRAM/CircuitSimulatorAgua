namespace AguaTanques.Rendering;

/// <summary>
/// Medidas reales (en milímetros) de las placas y de la protoboard. Las usan tanto las texturas como la escena 3D,
/// de modo que cada pin dibujado coincide con el punto donde se engancha el cable.
/// </summary>
internal static class Uno
{
    public const float Ancho = 68.58f, Alto = 53.34f, Paso = 2.54f;
    /// <summary>Distancia del centro de los pines al borde de la placa.</summary>
    public const float Borde = 2.5f;

    /// <summary>Bloque de pines: posición del primer pin (x desde el borde izquierdo, z desde el borde de atrás) y rótulos.</summary>
    public sealed record Header(string Id, float X0, float Z, string[] Pines);

    public static readonly Header[] Headers =
    [
        new("dig1", 19.3f, Borde, ["SCL", "SDA", "AREF", "GND_D", "D13", "D12", "D11", "D10", "D9", "D8"]),
        new("dig2", 48.4f, Borde, ["D7", "D6", "D5", "D4", "D3", "D2", "D1", "D0"]),
        new("pot", 29.3f, Alto - Borde, ["NC", "IOREF", "RESET", "3V3", "5V", "GND", "GND2", "VIN"]),
        new("ana", 52.9f, Alto - Borde, ["A0", "A1", "A2", "A3", "A4", "A5"])
    ];

    /// <summary>Posición (x, z) de cada pin respecto a la esquina de atrás-izquierda de la placa.</summary>
    public static readonly IReadOnlyDictionary<string, (float X, float Z)> Pin = Headers
        .SelectMany(h => h.Pines.Select((p, i) => (p, (h.X0 + i * Paso, h.Z)))).ToDictionary(t => t.p, t => t.Item2);

    /// <summary>Rótulo impreso en la placa para cada pin.</summary>
    public static string Rotulo(string pin) => pin switch
    {
        "GND_D" or "GND" or "GND2" => "GND",
        "NC" => "",
        _ when pin.StartsWith('D') && char.IsDigit(pin[1]) => pin[1..],
        _ => pin
    };

    /// <summary>Convierte el nombre que usa el simulador ("D9", "A4", "5V", "GND"...) en el nombre de pin de la placa, o null si no existe.</summary>
    public static string? Normalizar(string? pin)
    {
        if (string.IsNullOrWhiteSpace(pin)) return null;
        pin = pin.Trim().ToUpperInvariant();
        if (pin == "GND") return "GND";
        if (pin is "3.3V" or "3V3") return "3V3";
        if (pin is "VIN") return "VIN";
        return Pin.ContainsKey(pin) ? pin : null;
    }
}

/// <summary>ESP32 DevKit de 30 pines: dos filas de 15 pines separadas 25,4 mm.</summary>
internal static class Esp32Placa
{
    public const float Ancho = 28.3f, Largo = 51.5f, SepFilas = 25.4f, Z0 = 4.4f;
    public static readonly string[] Izquierda = ["EN", "VP", "VN", "D34", "D35", "D32", "D33", "D25", "D26", "D27", "D14", "D12", "D13", "GND", "VIN"];
    public static readonly string[] Derecha = ["D23", "D22", "TX0", "RX0", "D21", "D19", "D18", "D5", "TX2", "RX2", "D4", "D2", "D15", "GND", "3V3"];
}

/// <summary>Protoboard de 830 puntos: 63 columnas de 2,54 mm, dos bloques de 5 filas y rieles en los bordes largos.</summary>
internal static class Proto
{
    public const float Largo = 165.1f, Ancho = 55f, Alto = 8.5f, Paso = 2.54f;
    public const int Columnas = 63;

    public static float ColX(int col) => -80f + Paso * col;
    /// <summary>Fila del bloque delantero (frente = hacia el usuario) o trasero; k = 0 junto al canal central.</summary>
    public static float FilaZ(bool frente, int k) => (frente ? 1 : -1) * (3.81f + Paso * k);
    /// <summary>z de los rieles: atrás (+ afuera, − adentro) y adelante (igual).</summary>
    public static float RielZ(bool atras, bool positivo) => (atras ? -1 : 1) * (positivo ? 23.495f : 20.955f);
    public static float RielX(int j) => -73.66f + Paso * (j + j / 5);
    public const int AgujerosRiel = 50;
}
