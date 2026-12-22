namespace AguaTanques.Domain;

/// <summary>Geometría del depósito (informe 5.2.3): cilíndrico o prismático.</summary>
public enum FormaTanque { Cilindrico, Prismatico }

/// <summary>Estado de alarma por umbrales (verde/ámbar/rojo en la interfaz).</summary>
public enum EstadoAlarma { Normal, Bajo, Critico, Alto, SinLectura }

/// <summary>Componentes del circuito que el usuario puede quitar o agregar.</summary>
public enum Componente { Arduino, Esp32, SensorUltrasonico, Ds18b20, Rele, Bomba, Buzzer, LedVerde, LedAmbar, LedRojo, Lcd }

/// <summary>Conexión de una señal de un componente a un pin del Arduino UNO.</summary>
public sealed record Conexion(Componente Componente, string Senal, string PinCorrecto, string PinActual)
{
    /// <summary>true si el cable está en el pin que espera el firmware.</summary>
    public bool Correcta => string.Equals(PinCorrecto, PinActual, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Una muestra por minuto simulado para los gráficos en vivo.</summary>
public sealed record Muestra(
    DateTime Reloj, double NivelRealM, double? NivelMedidoM, double VolumenRealL, double? VolumenMedidoL,
    double CaudalNetoLmin, bool Bomba, double? TiempoBaselineH, double? TiempoMLH, double? TiempoSinRedH = null);

/// <summary>Parámetros del tanque y del sistema. Todo es configurable (valores por defecto: escenario A, vivienda).</summary>
public sealed record ParametrosTanque
{
    public FormaTanque Forma { get; init; } = FormaTanque.Cilindrico;
    public double RadioM { get; init; } = 0.50;
    public double LargoM { get; init; } = 1.00;
    public double AnchoM { get; init; } = 0.80;
    public double AlturaTanqueM { get; init; } = 1.40;   // borde: por encima hay rebose
    public double HsM { get; init; } = 1.55;             // altura del sensor sobre el fondo
    public double HMaxM { get; init; } = 1.27;           // corte de la bomba
    public double DeltaHM { get; init; } = 0.05;
    public double UmbralBajo { get; init; } = 0.25;
    public double UmbralCritico { get; init; } = 0.10;
    public double Alfa { get; init; } = 0.30;
    public double VMinFraccion { get; init; } = 0.10;   // V_min = fracción del volumen útil
    public double CaudalBombaLh { get; init; } = 600;
    public double ZonaCiegaM { get; init; } = 0.20;     // JSN-SR04T
    public double AlcanceMaxM { get; init; } = 6.00;
    public double AnguloHazGrados { get; init; } = 75;  // hoja de datos JSN-SR04T
    /// <summary>Lóbulo efectivo para ecos de pared. Modelo simplificado propio (no es dato de la hoja de datos).</summary>
    public double AnguloEcoParedGrados { get; init; } = 30;
    public double SensorOffsetXM { get; init; } = 0;
    public double SensorOffsetZM { get; init; } = 0;     // posición del sensor respecto al eje del tanque
}
