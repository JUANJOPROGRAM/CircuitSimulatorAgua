using AguaTanques.Domain;

namespace AguaTanques.Desktop;

/// <summary>Prototipos predefinidos (incrustados en la app: no se cargan archivos).</summary>
public static class Preajustes
{
    /// <summary>
    /// Escenario A a escala de laboratorio: depósito cilíndrico de 30 cm de diámetro (~27 L útiles). El sensor va en un
    /// soporte 22 cm por encima de h_max para respetar la zona ciega de ~20 cm del JSN-SR04T. Medidas de diseño propuestas.
    /// </summary>
    public static ParametrosTanque Laboratorio { get; } = new()
    {
        Forma = FormaTanque.Cilindrico, RadioM = .15, LargoM = .30, AnchoM = .24, AlturaTanqueM = .45, HsM = .65, HMaxM = .38,
        DeltaHM = .02, CaudalBombaLh = 120
    };

    /// <summary>Escenario A real: tanque de ~1000 L (mínimo de la norma IS.010 citada en el informe). Valores por defecto del simulador.</summary>
    public static ParametrosTanque Vivienda { get; } = new();
}

/// <summary>Nombres y explicaciones de cada componente (Tabla VI del informe).</summary>
public static class Descripciones
{
    public static string Nombre(Componente c) => c switch
    {
        Componente.Arduino => "Arduino UNO R3",
        Componente.Esp32 => "ESP32 DevKit",
        Componente.SensorUltrasonico => "Sensor JSN-SR04T",
        Componente.Ds18b20 => "Sonda DS18B20",
        Componente.Rele => "Módulo relé",
        Componente.Bomba => "Minibomba",
        Componente.Buzzer => "Buzzer",
        Componente.LedVerde => "LED verde",
        Componente.LedAmbar => "LED ámbar",
        Componente.LedRojo => "LED rojo",
        Componente.Lcd => "LCD 16×2 I2C",
        _ => c.ToString()
    };

    public static string Funcion(Componente c) => c switch
    {
        Componente.Arduino => "Control local: mide, filtra, calcula el volumen, decide las alarmas y enciende o apaga la bomba.",
        Componente.Esp32 => "Pasarela Wi-Fi/MQTT: publica los datos y recibe el tiempo al vaciado estimado.",
        Componente.SensorUltrasonico => "Mide la distancia al agua por tiempo de vuelo (ec. 1 y 2). Rango 20–600 cm, zona ciega ~20 cm, haz de 75°. Arrástralo sobre la tapa.",
        Componente.Ds18b20 => "Mide la temperatura del aire para corregir la velocidad del sonido: c(T) = 331,3 + 0,606·T.",
        Componente.Rele => "Conmuta la minibomba con la histéresis: OFF si h ≥ h_max y ON de nuevo si h < h_max − Δh.",
        Componente.Bomba => "Llena el tanque desde la cisterna, solo cuando hay abastecimiento de la red.",
        Componente.Buzzer => "Pita en cada límite: reserva baja (25 %, pitido lento), crítica (10 %, pitido rápido) y sobrellenado sobre h_max + Δh (sirena).",
        Componente.LedVerde => "Reserva normal.",
        Componente.LedAmbar => "Reserva baja (por debajo del 25 % del volumen útil).",
        Componente.LedRojo => "Reserva crítica (por debajo del 10 %) o falla de lectura.",
        Componente.Lcd => "Muestra lo más importante: los litros que quedan, el estado del tanque y en cuánto tiempo se acaba el agua.",
        _ => ""
    };

    public static string SiFalta(Componente c) => c switch
    {
        Componente.Arduino => "no hay lectura ni control; la bomba queda apagada.",
        Componente.Esp32 => "no se publica nada ni se calcula el tiempo al vaciado; el control local sigue.",
        Componente.SensorUltrasonico => "no hay lectura; el firmware entra en modo seguro y apaga la bomba.",
        Componente.Ds18b20 => "se asume 20 °C y aparece un error de nivel que crece con la diferencia de temperatura.",
        Componente.Rele => "la bomba queda conectada directo y no corta en h_max: el tanque puede rebosar.",
        Componente.Bomba => "no entra agua: el tanque solo se vacía.",
        Componente.Buzzer => "las alarmas no suenan (solo se ven en los LEDs y el LCD).",
        Componente.LedVerde or Componente.LedAmbar or Componente.LedRojo => "ese indicador queda apagado.",
        Componente.Lcd => "no hay lectura local en pantalla.",
        _ => ""
    };
}
