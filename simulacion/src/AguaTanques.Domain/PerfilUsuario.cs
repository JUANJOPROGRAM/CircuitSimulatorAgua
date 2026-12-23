namespace AguaTanques.Domain;

/// <summary>
/// Lo que el sistema aprende de una casa a partir de su consumo medido: cuánto gasta al día y a qué horas.
/// El modelo entrenado solo conoce una casa típica; con este perfil se ajusta a la que está usando el tanque.
/// </summary>
public sealed record PerfilUsuario(double ConsumoDiarioL, IReadOnlyList<double> PorHoraL, double DiasAprendidos)
{
    /// <summary>Cada día anterior pesa esta fracción del siguiente: si la casa cambia de costumbres, en unos 2 días se nota.</summary>
    public const double PesoDiaAnterior = 0.4;
    /// <summary>Con estos días de datos, el horario propio de la casa pesa lo mismo que el del modelo general.</summary>
    public const double DiasMitadConfianza = 3;

    /// <summary>Peso del horario propio frente al del modelo general: 0 sin datos, crece con los días y no pasa de 0,7.</summary>
    public double Confianza => Math.Min(0.7, DiasAprendidos / (DiasAprendidos + DiasMitadConfianza));

    /// <summary>
    /// Media ponderada de los últimos días completos (hasta 7). <paramref name="siguienteHora"/> es la hora (0–23) que sigue al
    /// último valor del historial. Al usar bloques de 24 h, ninguna hora del día queda contada de más.
    /// </summary>
    public static PerfilUsuario Aprender(IReadOnlyList<double> historial, int siguienteHora, double diasAprendidos)
    {
        var porHora = new double[24];
        double pesos = 0, peso = 1;
        for (int dia = 0; dia < 7 && historial.Count >= 24 * (dia + 1); dia++, peso *= PesoDiaAnterior)
        {
            pesos += peso;
            for (int k = 1; k <= 24; k++)
                porHora[((siguienteHora - k) % 24 + 24) % 24] += peso * historial[historial.Count - 24 * dia - k];
        }
        if (pesos > 0) for (int h = 0; h < 24; h++) porHora[h] /= pesos;
        return new PerfilUsuario(porHora.Sum(), porHora, diasAprendidos);
    }
}
