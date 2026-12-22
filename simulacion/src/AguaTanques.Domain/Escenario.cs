namespace AguaTanques.Domain;

/// <summary>
/// Escenario "qué pasa si". Los valores numéricos (consumo, temperatura) son supuestos de simulación, no mediciones de Cajamarca.
/// </summary>
public sealed record Escenario(
    string Nombre, string Descripcion, double ConsumoDiarioL, HorarioAbastecimiento Horario,
    double TemperaturaMediaC, double RuidoSensorCm, bool FallaRele /*relé pegado cerrado*/,
    double HorasSinServicioDesdeInicio = 0);

public static class Escenarios
{
    public static IReadOnlyList<Escenario> Predefinidos { get; } = new[]
    {
        new Escenario("Día normal", "Servicio de 5 a 10 h todos los días; consumo doméstico típico (supuesto sintético).",
            550, HorarioAbastecimiento.Diario(5, 10), 15, 0.3, false),
        new Escenario("Estiaje", "La ventana de abastecimiento se reduce a la mitad (5:00 a 7:30).",
            550, HorarioAbastecimiento.Diario(5, 7.5), 15, 0.3, false),
        new Escenario("Corte de servicio", "Sin servicio durante 48 h desde el inicio de la simulación; luego horario normal.",
            550, HorarioAbastecimiento.Diario(5, 10), 15, 0.3, false, 48),
        new Escenario("Falla del relé", "Relé pegado cerrado: la bomba no corta al llegar a h_max y el tanque puede rebosar.",
            550, HorarioAbastecimiento.Diario(5, 10), 15, 0.3, true),
    };
}
