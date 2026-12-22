namespace AguaTanques.Domain;

/// <summary>Ecuaciones del informe (sección 5.2.3). Funciones puras, las mismas que usa el firmware.</summary>
public static class Fisica
{
    /// <summary>Ec. (1): c(T) = 331.3 + 0.606·T  [m/s].</summary>
    public static double VelocidadSonido(double tC) => 331.3 + 0.606 * tC;

    /// <summary>Ec. (2): d = c(T)·t/2  [m] (t en s).</summary>
    public static double DistanciaDesdeTiempo(double tiempoS, double tC) => VelocidadSonido(tC) * tiempoS / 2.0;

    /// <summary>Inversa de la ec. (2): t = 2d/c(T)  [s].</summary>
    public static double TiempoDeVuelo(double distanciaM, double tC) => 2.0 * distanciaM / VelocidadSonido(tC);

    /// <summary>Nivel h = Hs − d̃  [m].</summary>
    public static double Nivel(double hsM, double distanciaM) => hsM - distanciaM;

    /// <summary>Área de la base [m²].</summary>
    public static double AreaBase(ParametrosTanque p) =>
        p.Forma == FormaTanque.Cilindrico ? Math.PI * p.RadioM * p.RadioM : p.LargoM * p.AnchoM;

    /// <summary>Volumen [L]: cilindro V = π r² h, prisma V = L·A·h (×1000 para litros). Nivel recortado a [0, AlturaTanque].</summary>
    public static double Volumen(ParametrosTanque p, double nivelM)
    {
        double h = Math.Clamp(nivelM, 0, p.AlturaTanqueM);
        return AreaBase(p) * h * 1000.0;
    }

    /// <summary>Nivel [m] que corresponde a un volumen en litros (inversa de <see cref="Volumen"/>, sin recorte superior).</summary>
    public static double NivelDeVolumen(ParametrosTanque p, double litros)
    {
        double area = AreaBase(p);
        return area <= 0 ? 0 : Math.Max(0, litros) / 1000.0 / area;
    }

    /// <summary>Volumen útil = V(h_max) [L]; base de los porcentajes de alarma.</summary>
    public static double VolumenUtil(ParametrosTanque p) => Volumen(p, p.HMaxM);

    /// <summary>Ec. (4): Qk = (Vk − Vk−1)/Δt  [L/min] (negativo = consumo neto).</summary>
    public static double CaudalNeto(double v1, double v0, double dtMin) => (v1 - v0) / dtMin;
}

/// <summary>Ec. (3): mediana de 5 lecturas + media móvil exponencial d̃k = α·mediana + (1−α)·d̃k−1.</summary>
public sealed class FiltroDistancia
{
    private readonly double _alfa;
    public FiltroDistancia(double alfa) { _alfa = Math.Clamp(alfa, 0.0, 1.0); }

    /// <summary>Último valor filtrado (null hasta la primera lectura).</summary>
    public double? Valor { get; private set; }

    public double Agregar(IReadOnlyList<double> lecturas)
    {
        if (lecturas.Count == 0) throw new ArgumentException("Se necesita al menos una lectura.", nameof(lecturas));
        var orden = new double[lecturas.Count];
        for (int i = 0; i < orden.Length; i++) orden[i] = lecturas[i];
        Array.Sort(orden);
        double mediana = orden[orden.Length / 2];
        Valor = Valor is double previo ? _alfa * mediana + (1 - _alfa) * previo : mediana;
        return Valor.Value;
    }

    public void Reiniciar() => Valor = null;
}

/// <summary>On-off con histéresis: OFF si h ≥ h_max; vuelve a ON si h &lt; h_max − Δh; dentro de la banda mantiene el estado.</summary>
public sealed class ControlBomba
{
    public bool Encendida { get; private set; }
    public int Conmutaciones { get; private set; }

    public bool Actualizar(double nivelM, double hMax, double deltaH)
    {
        bool nuevo = Encendida;
        if (nivelM >= hMax) nuevo = false;
        else if (nivelM < hMax - deltaH) nuevo = true;
        if (nuevo != Encendida) { Encendida = nuevo; Conmutaciones++; }
        return Encendida;
    }

    /// <summary>Modo seguro (sin lectura): apaga la bomba.</summary>
    public void ForzarApagado()
    {
        if (Encendida) { Encendida = false; Conmutaciones++; }
    }

    public void Reiniciar() { Encendida = false; Conmutaciones = 0; }
}

/// <summary>Alarmas por % del volumen útil: bajo &lt; 25 %, crítico &lt; 10 %; alto si h ≥ h_max.</summary>
public static class Alarmas
{
    public static EstadoAlarma Evaluar(double volumenL, double nivelM, ParametrosTanque p)
    {
        if (nivelM >= p.HMaxM) return EstadoAlarma.Alto;
        double util = Fisica.VolumenUtil(p);
        double fraccion = util > 0 ? volumenL / util : 0;
        if (fraccion < p.UmbralCritico) return EstadoAlarma.Critico;
        if (fraccion < p.UmbralBajo) return EstadoAlarma.Bajo;
        return EstadoAlarma.Normal;
    }
}
