namespace AguaTanques.Domain;

/// <summary>
/// Horario de abastecimiento (diferencial del proyecto): ventanas [inicio, fin) en horas decimales por día de la semana
/// (lunes=0 … domingo=6) y cortes de servicio (intervalos de fecha/hora sin agua). Objeto inmutable.
/// </summary>
public sealed class HorarioAbastecimiento
{
    private readonly (double Ini, double Fin)[][] _ventanas;
    private readonly (DateTime Inicio, DateTime Fin)[] _cortes;

    private HorarioAbastecimiento((double, double)[][] ventanas, (DateTime, DateTime)[] cortes)
    { _ventanas = ventanas; _cortes = cortes; }

    public IReadOnlyList<(DateTime Inicio, DateTime Fin)> Cortes => _cortes;

    /// <summary>Misma ventana todos los días, p. ej. Diario(5, 10).</summary>
    public static HorarioAbastecimiento Diario(double inicio, double fin) =>
        PorDia(Enumerable.Range(0, 7).Select(_ => new[] { (inicio, fin) }).ToArray());

    /// <summary>Un día sí y otro no: servicio en los días cuya distancia a <paramref name="primerDia"/> (lunes=0) es par.</summary>
    public static HorarioAbastecimiento DiasAlternos(double inicio, double fin, int primerDia = 0)
    {
        var v = new (double, double)[7][];
        for (int d = 0; d < 7; d++)
            v[d] = ((d - primerDia) % 2 + 2) % 2 == 0 ? new[] { (inicio, fin) } : Array.Empty<(double, double)>();
        return new HorarioAbastecimiento(v, Array.Empty<(DateTime, DateTime)>());
    }

    /// <summary>Ventanas distintas por día (7 listas, lunes=0).</summary>
    public static HorarioAbastecimiento PorDia(IReadOnlyList<(double Inicio, double Fin)[]> ventanasPorDia)
    {
        if (ventanasPorDia.Count != 7) throw new ArgumentException("Se necesitan 7 listas (lunes a domingo).");
        return new HorarioAbastecimiento(ventanasPorDia.Select(a => a.ToArray()).ToArray(), Array.Empty<(DateTime, DateTime)>());
    }

    public static HorarioAbastecimiento SinServicio() => PorDia(Enumerable.Range(0, 7).Select(_ => Array.Empty<(double, double)>()).ToArray());

    /// <summary>Copia con un corte de servicio adicional [inicio, fin).</summary>
    public HorarioAbastecimiento ConCorte(DateTime inicio, DateTime fin) =>
        new(_ventanas, _cortes.Append((inicio, fin)).ToArray());

    public HorarioAbastecimiento SinCortes() => new(_ventanas, Array.Empty<(DateTime, DateTime)>());

    /// <summary>true si hay agua de la red en el instante t (dentro de una ventana y fuera de los cortes).</summary>
    public bool HayServicio(DateTime t)
    {
        foreach (var (ini, fin) in _cortes) if (t >= ini && t < fin) return false;
        double h = t.Hour + t.Minute / 60.0 + t.Second / 3600.0;
        int dia = ((int)t.DayOfWeek + 6) % 7;
        foreach (var (a, b) in _ventanas[dia]) if (h >= a && h < b) return true;
        return false;
    }

    /// <summary>Horas de servicio programadas en un día (sin contar cortes).</summary>
    public double HorasDia(int dia) => _ventanas[dia].Sum(v => Math.Max(0, v.Fin - v.Ini));
}
