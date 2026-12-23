namespace AguaTanques.Domain;

/// <summary>
/// Tipo de casa según lo que gasta al día. Litros de una casa real con tanque de ~1000 L; en otros tanques se escalan con la capacidad.
/// Los rangos son supuestos de simulación, no mediciones ni cifras oficiales.
/// </summary>
public sealed record TipoHogar(string Nombre, double MinL, double MaxL, double TipicoL)
{
    public static IReadOnlyList<TipoHogar> Todos { get; } =
    [
        new("Gasta poco", 100, 350, 250),
        new("Gasta normal", 350, 750, 550),
        new("Gasta mucho", 750, 1500, 1100),
    ];

    /// <summary>Índice del tipo al que corresponde un consumo; fuera de los rangos se toma el extremo más cercano.</summary>
    public static int IndiceDe(double litrosDia) => litrosDia < Todos[0].MaxL ? 0 : litrosDia <= Todos[1].MaxL ? 1 : 2;
}
