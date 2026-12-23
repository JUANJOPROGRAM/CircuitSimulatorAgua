namespace AguaTanques.Domain;

/// <summary>Tiempo hasta el vaciado: método de referencia (ec. 5) y modelo de ML (ec. 6).</summary>
public static class Prediccion
{
    /// <summary>La IA predice por horas completas desde el inicio de la hora actual: horas que faltan contadas desde el reloj.</summary>
    public static int HorasRestantes(DateTime reloj, double horas) => (int)Math.Round((reloj.Date.AddHours(reloj.Hour + horas) - reloj).TotalHours);

    /// <summary>Ec. (5): t_ref = (V_actual − V_min)/q̄ [h]; q̄ = media de las últimas 24 h del historial [L/h]. null si q̄ ≤ 0.</summary>
    public static double? TiempoBaseline(double vActual, double vMin, IReadOnlyList<double> historial24h)
    {
        if (historial24h.Count == 0) return null;
        int n = Math.Min(24, historial24h.Count);
        double suma = 0;
        for (int i = historial24h.Count - n; i < historial24h.Count; i++) suma += historial24h[i];
        double q = suma / n;
        if (q <= 0) return null;
        return Math.Max(0, vActual - vMin) / q;
    }

    /// <summary>
    /// Ec. (6) como simulación horaria con tope de capacidad. Devuelve el menor k (horas) con V ≤ V_min, o null si no se
    /// vacía en el horizonte. <paramref name="escala"/> = capacidad del tanque / capacidad de referencia del modelo:
    /// las variables de entrada se escalan al tamaño con el que se entrenó el modelo y la salida se reescala.
    /// Con <paramref name="perfil"/>, el consumo se escala según lo que gasta esa casa (no según el tanque) y el horario del modelo
    /// se mezcla con el horario aprendido de la casa.
    /// </summary>
    public static double? TiempoML(ModeloConsumo m, DateTime t0, double vActual, double vMin, double capacidad,
        IReadOnlyList<double> historial, Func<DateTime, bool> abastecimiento, double caudalLlenadoLh,
        double escala = 1, int horizonte = 168, PerfilUsuario? perfil = null)
    {
        if (escala <= 0) escala = 1;
        if (vActual <= vMin) return 0;
        double escalaC = escala, w = 0;
        if (perfil is not null && m.ConsumoDiarioReferenciaL > 0)
        {
            if (perfil.ConsumoDiarioL <= 1e-6) return null; // la casa no gasta agua
            escalaC = perfil.ConsumoDiarioL / m.ConsumoDiarioReferenciaL;
            w = perfil.Confianza;
        }
        // Historial en la escala del modelo (se amplía hora a hora con la predicción).
        var hist = new List<double>(historial.Count + horizonte);
        foreach (var h in historial) hist.Add(h / escalaC);
        Span<double> x = stackalloc double[ModeloConsumo.NumCaracteristicas];
        double v = vActual;
        for (int k = 1; k <= horizonte; k++)
        {
            var hora = t0.AddHours(k - 1);
            bool abast = abastecimiento(hora);
            ModeloConsumo.Llenar(x, hora, hist, v / escala, abast);
            double q = Math.Max(0, m.Predecir(x)) * escalaC;
            if (w > 0) q = (1 - w) * q + w * perfil!.PorHoraL[hora.Hour];
            double e = abast ? caudalLlenadoLh : 0;
            v = Math.Min(capacidad, v - q + e);
            hist.Add(q / escalaC);
            if (v <= vMin) return k;
        }
        return null;
    }
}
