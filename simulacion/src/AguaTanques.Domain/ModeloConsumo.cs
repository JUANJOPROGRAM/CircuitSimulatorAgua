namespace AguaTanques.Domain;

/// <summary>Árbol de regresión exportado desde scikit-learn. Hoja: Feature = -1. Va a Izq si x[f] &lt;= umbral.</summary>
public sealed class ArbolRegresion
{
    public int[] Feature { get; }
    public double[] Umbral { get; }
    public int[] Izq { get; }
    public int[] Der { get; }
    public double[] Valor { get; }

    public ArbolRegresion(int[] feature, double[] umbral, int[] izq, int[] der, double[] valor)
    { Feature = feature; Umbral = umbral; Izq = izq; Der = der; Valor = valor; }

    public double Evaluar(ReadOnlySpan<double> x)
    {
        int n = 0;
        while (Feature[n] >= 0) n = x[Feature[n]] <= Umbral[n] ? Izq[n] : Der[n];
        return Valor[n];
    }
}

/// <summary>Modelo de consumo de la hora siguiente (L/h), entrenado en Python y evaluado aquí.</summary>
public sealed class ModeloConsumo
{
    public const int NumCaracteristicas = 10;
    public string Tipo { get; }
    public bool SuperaBaseline { get; }
    public IReadOnlyList<string> Features { get; }
    public double CapacidadReferenciaL { get; }
    public double CaudalLlenadoLh { get; }
    public double VMinReferenciaL { get; }
    public double Intercepto { get; }
    public IReadOnlyList<double> Coeficientes { get; }
    public IReadOnlyList<ArbolRegresion>? Arboles { get; }
    public double BaseArboles { get; }
    public double EscalaArboles { get; }
    /// <summary>Consumo diario medio de la casa con la que se entrenó [L/día]; 0 si el JSON no lo trae.</summary>
    public double ConsumoDiarioReferenciaL { get; init; }
    /// <summary>Texto si el modelo es el de reserva (no se encontró el JSON incrustado).</summary>
    public string? Aviso { get; init; }

    public ModeloConsumo(string tipo, bool superaBaseline, IReadOnlyList<string> features, double capacidadReferenciaL,
        double caudalLlenadoLh, double vMinReferenciaL, double intercepto, IReadOnlyList<double> coeficientes,
        IReadOnlyList<ArbolRegresion>? arboles = null, double baseArboles = 0, double escalaArboles = 1)
    {
        if (coeficientes.Count != NumCaracteristicas)
            throw new ArgumentException($"Se esperaban {NumCaracteristicas} coeficientes.", nameof(coeficientes));
        Tipo = tipo; SuperaBaseline = superaBaseline; Features = features; CapacidadReferenciaL = capacidadReferenciaL;
        CaudalLlenadoLh = caudalLlenadoLh; VMinReferenciaL = vMinReferenciaL; Intercepto = intercepto;
        Coeficientes = coeficientes; Arboles = arboles; BaseArboles = baseArboles; EscalaArboles = escalaArboles;
    }

    /// <summary>Modelo lineal de reserva (coeficientes 0) cuando no hay JSON incrustado.</summary>
    public static ModeloConsumo Reserva(string aviso) => new("lineal", false,
        new[] { "hora_sin", "hora_cos", "dia_semana", "fin_semana", "lag1", "lag2", "lag3", "lag24", "volumen", "abastecimiento" },
        1000, 600, 100, 0, new double[NumCaracteristicas]) { Aviso = aviso };

    /// <summary>Predicción del modelo elegido (lineal o de árboles) [L/h, escala del modelo].</summary>
    public double Predecir(ReadOnlySpan<double> x)
    {
        if (Tipo == "lineal" || Arboles is null || Arboles.Count == 0) return PredecirLineal(x);
        double suma = 0;
        foreach (var a in Arboles) suma += a.Evaluar(x);
        return BaseArboles + EscalaArboles * suma;
    }

    public double PredecirLineal(ReadOnlySpan<double> x)
    {
        double y = Intercepto;
        for (int i = 0; i < NumCaracteristicas; i++) y += Coeficientes[i] * x[i];
        return y;
    }

    /// <summary>
    /// Vector de variables (orden fijo): hora_sin, hora_cos, dia_semana (lunes=0), fin_semana, lag1, lag2, lag3, lag24,
    /// volumen, abastecimiento. lagN = historial[^N] (historial[^1] = última hora completa). Si falta historial, 0.
    /// </summary>
    public static double[] Caracteristicas(DateTime hora, IReadOnlyList<double> historial, double volumenL, bool abastecimiento)
    {
        var x = new double[NumCaracteristicas];
        Llenar(x, hora, historial, volumenL, abastecimiento);
        return x;
    }

    /// <summary>Igual que <see cref="Caracteristicas"/> pero escribe en un búfer del llamador (sin reservar memoria).</summary>
    public static void Llenar(Span<double> x, DateTime hora, IReadOnlyList<double> historial, double volumenL, bool abastecimiento)
    {
        double ang = 2 * Math.PI * hora.Hour / 24.0;
        int dia = ((int)hora.DayOfWeek + 6) % 7;
        int n = historial.Count;
        x[0] = Math.Sin(ang); x[1] = Math.Cos(ang); x[2] = dia; x[3] = dia >= 5 ? 1.0 : 0.0;
        x[4] = n >= 1 ? historial[n - 1] : 0;
        x[5] = n >= 2 ? historial[n - 2] : 0;
        x[6] = n >= 3 ? historial[n - 3] : 0;
        x[7] = n >= 24 ? historial[n - 24] : 0;
        x[8] = volumenL; x[9] = abastecimiento ? 1.0 : 0.0;
    }
}
