namespace AguaTanques.Domain;

/// <summary>
/// Motor de simulación del prototipo (escenario A). Paso fijo de 10 s (informe 5.3.2), independiente del dibujado.
/// Separa la verdad física (nivel real, rebose) de lo que mide el sistema (sensor + firmware) y usa las ecuaciones (1)–(6).
/// No es seguro entre hilos: llamar siempre desde el mismo hilo (el de la interfaz).
/// </summary>
public sealed class Simulador
{
    public const double PasoS = 10;
    /// <summary>Δt de la ec. (4): el caudal neto se calcula sobre una ventana de 5 min para reducir el ruido del sensor.</summary>
    public const double VentanaCaudalMin = 5;
    /// <summary>Nivel inicial como fracción de h_max (antes 0,85 m fijos, que no sirve para el tanque de laboratorio).</summary>
    public const double FraccionNivelInicial = 0.67;
    /// <summary>Capacidad del tanque de referencia con el que se generaron los datos (L), si no hay modelo.</summary>
    public const double CapacidadReferenciaPorDefectoL = 997.5;
    private const int MaxMuestras = 7 * 24 * 60;
    private const int MaxHistorialHoras = 24 * 8;

    private static readonly string[] PinesValidos =
        { "D0", "D1", "D2", "D3", "D4", "D5", "D6", "D7", "D8", "D9", "D10", "D11", "D12", "D13", "A0", "A1", "A2", "A3", "A4", "A5" };

    private static readonly double[] PerfilSemana = Normalizar(new[]
        { 0.2, 0.1, 0.1, 0.1, 0.3, 1.2, 3.0, 4.0, 3.0, 1.5, 1.0, 1.2, 2.0, 1.5, 1.0, 1.0, 1.2, 2.0, 3.0, 3.5, 3.0, 2.0, 1.0, 0.5 });
    // Fin de semana: el mismo perfil desplazado 2 h más tarde (picos 8–11 h y 20–24 h).
    private static readonly double[] PerfilFinSemana = Desplazar(PerfilSemana, 2);

    private static double[] Normalizar(double[] w) { double s = w.Sum(); return w.Select(x => x / s).ToArray(); }
    private static double[] Desplazar(double[] w, int h) { var r = new double[24]; for (int i = 0; i < 24; i++) r[(i + h) % 24] = w[i]; return r; }

    /// <summary>Fracción del consumo diario que ocurre en la hora de t (perfil doméstico supuesto, sintético).</summary>
    public static double FraccionConsumoHora(DateTime t) =>
        (((int)t.DayOfWeek + 6) % 7 >= 5 ? PerfilFinSemana : PerfilSemana)[t.Hour];

    private ParametrosTanque _p;
    private Escenario _e;
    private readonly ModeloConsumo? _modelo;
    private DateTime _inicio;
    private readonly int _semilla;
    private Random _rng = new(42);
    private double _acum;
    private int _horasAprendidas;
    private readonly HashSet<Componente> _presentes = new();
    private readonly List<Conexion> _conexiones = new();
    private HorarioAbastecimiento _horario = HorarioAbastecimiento.SinServicio();
    private FiltroDistancia _filtro;
    private ControlBomba _control = new();
    private double _volReal;
    private readonly List<double> _consumoHora = new();
    private readonly List<Muestra> _historial = new();
    private readonly List<double?> _ventanaV = new();
    private double _factorRuido = 1;
    private int _horaRuido = -1, _horaAnterior, _minutoAnterior;
    private bool _horaParcial;
    private double _ingresoHoraL;
    private double? _vMedInicioHora;
    private bool _tiemposSucios = true, _realSucio = true;
    private readonly double[] _lecturas = new double[5];
    private readonly List<string> _avisos = new();

    public Simulador(ParametrosTanque p, Escenario e, ModeloConsumo? modelo, DateTime inicio, int semilla = 42)
    {
        _p = p; _e = e; _modelo = modelo; _inicio = inicio; _semilla = semilla;
        _filtro = new FiltroDistancia(p.Alfa);
        Reiniciar();
    }

    // ---------------- Interacción ----------------
    public ParametrosTanque Parametros
    {
        get => _p;
        set
        {
            double capAntes = Fisica.VolumenUtil(_p);
            _p = value;
            // El consumo se escala con la capacidad del tanque: lo aprendido también, para no mezclar litros de dos tanques.
            double r = capAntes > 0 ? Fisica.VolumenUtil(_p) / capAntes : 1;
            for (int i = 0; i < _consumoHora.Count; i++) _consumoHora[i] *= r;
            Aprender();
            _filtro = new FiltroDistancia(_p.Alfa);
            _volReal = Math.Min(_volReal, Fisica.Volumen(_p, _p.AlturaTanqueM));
            _ventanaV.Clear(); _vMedInicioHora = null;
            Refrescar(true);
        }
    }

    public Escenario Escenario
    {
        get => _e;
        set { AplicarEscenario(value); Refrescar(true); }
    }

    public double TemperaturaAireC { get; set; }
    public double RuidoSensorCm { get; set; }
    /// <summary>Lo que gasta esta casa al día en este tanque [L/día] = consumo del escenario × <see cref="FactorHogar"/>.</summary>
    public double ConsumoDiarioL { get => _consumoBase * FactorHogar; set => FactorHogar = _consumoBase > 0 ? value / _consumoBase : 1; }
    private double _consumoBase;
    /// <summary>Cuánto gasta esta casa respecto a la casa típica del escenario (1 = igual). La IA no lo conoce: lo aprende midiendo.</summary>
    public double FactorHogar
    {
        get => _factorHogar;
        set { _factorHogar = Math.Max(0, value); _tiemposSucios = true; _realSucio = true; }
    }
    private double _factorHogar = 1;
    /// <summary>Relé pegado cerrado (la bomba no corta). Lo fija el escenario "Falla del relé" y se puede cambiar a mano.</summary>
    public bool FallaRele { get; set; }

    /// <summary>El usuario sube o baja el agua. Reinicia filtro, caudal y consumo horario en curso.</summary>
    public void FijarNivel(double nivelM)
    {
        _volReal = Math.Min(Fisica.Volumen(_p, Math.Max(0, nivelM)), Fisica.Volumen(_p, _p.AlturaTanqueM));
        _filtro.Reiniciar();
        _ventanaV.Clear(); _vMedInicioHora = null; _ingresoHoraL = 0; CaudalNetoLmin = 0;
        Refrescar(true);
    }

    public bool Presente(Componente c) => _presentes.Contains(c);
    public void Quitar(Componente c) { if (_presentes.Remove(c)) { Cambio(); } }
    public void Agregar(Componente c) { if (_presentes.Add(c)) { Cambio(); } }
    private void Cambio() { _filtro.Reiniciar(); _control.ForzarApagado(); Refrescar(true); }

    public IReadOnlyList<Conexion> Conexiones => _conexiones;
    public static IReadOnlyList<string> Pines => PinesValidos;

    /// <summary>Mueve el cable de una señal a otro pin (D0–D13, A0–A5). Lanza ArgumentException si el pin o la señal no existen.</summary>
    public void Conectar(Componente c, string senal, string pin)
    {
        string pinN = pin.Trim().ToUpperInvariant();
        if (!PinesValidos.Contains(pinN)) throw new ArgumentException($"Pin no válido: {pin}.", nameof(pin));
        int i = _conexiones.FindIndex(x => x.Componente == c && string.Equals(x.Senal, senal, StringComparison.OrdinalIgnoreCase));
        if (i < 0) throw new ArgumentException($"{c} no tiene la señal {senal}.", nameof(senal));
        _conexiones[i] = _conexiones[i] with { PinActual = pinN };
        Cambio();
    }

    /// <summary>Vuelve al estado inicial; con <paramref name="inicio"/> el reloj empieza en esa fecha.</summary>
    public void Reiniciar(DateTime? inicio = null)
    {
        _inicio = inicio ?? _inicio;
        _rng = new Random(_semilla);
        _acum = 0; Reloj = _inicio;
        _presentes.Clear();
        foreach (var c in Enum.GetValues<Componente>()) _presentes.Add(c);
        _conexiones.Clear();
        _conexiones.AddRange(new[]
        {
            new Conexion(Componente.SensorUltrasonico, "TRIG", "D9", "D9"), new Conexion(Componente.SensorUltrasonico, "ECHO", "D10", "D10"),
            new Conexion(Componente.Ds18b20, "DATA", "D2", "D2"), new Conexion(Componente.Rele, "IN", "D7", "D7"),
            new Conexion(Componente.Buzzer, "SENAL", "D8", "D8"), new Conexion(Componente.LedVerde, "ANODO", "D3", "D3"),
            new Conexion(Componente.LedAmbar, "ANODO", "D5", "D5"), new Conexion(Componente.LedRojo, "ANODO", "D6", "D6"),
            new Conexion(Componente.Lcd, "SDA", "A4", "A4"), new Conexion(Componente.Lcd, "SCL", "A5", "A5"),
            new Conexion(Componente.Esp32, "RX2", "D1", "D1"), // RX2 del ESP32 ← TX (D1) del Arduino, con divisor de tensión
            new Conexion(Componente.Esp32, "TX2", "D0", "D0"), // TX2 del ESP32 → RX (D0) del Arduino: devuelve la predicción para el LCD
        });
        _filtro = new FiltroDistancia(_p.Alfa);
        _control = new ControlBomba();
        _volReal = Fisica.Volumen(_p, _p.HMaxM * FraccionNivelInicial);
        ReboseL = 0; CaudalNetoLmin = 0;
        _historial.Clear(); _ventanaV.Clear(); _consumoHora.Clear();
        _factorRuido = 1; _horaRuido = -1; _ingresoHoraL = 0; _vMedInicioHora = null;
        _horaAnterior = Reloj.Hour; _minutoAnterior = Reloj.Minute;
        _horaParcial = Reloj.Minute != 0 || Reloj.Second != 0;
        AplicarEscenario(_e);
        // 24 h previas de una casa típica, para poder predecir desde el inicio: todavía no se sabe nada de esta casa.
        var h0 = new DateTime(Reloj.Year, Reloj.Month, Reloj.Day, Reloj.Hour, 0, 0);
        for (int k = 24; k >= 1; k--) _consumoHora.Add(_consumoBase * FraccionConsumoHora(h0.AddHours(-k)));
        _horasAprendidas = 0;
        Aprender();
        BombaEncendida = false; TiempoBaselineH = TiempoMLH = TiempoSinRedH = TiempoRealH = null;
        Refrescar(true);
    }

    private void AplicarEscenario(Escenario e)
    {
        _e = e;
        // El consumo del escenario está pensado para el tanque de referencia (~1000 L): se escala a este tanque.
        _consumoBase = e.ConsumoDiarioL * EscalaCapacidad; TemperaturaAireC = e.TemperaturaMediaC; RuidoSensorCm = e.RuidoSensorCm;
        FallaRele = e.FallaRele;
        _horario = e.HorasSinServicioDesdeInicio > 0
            ? e.Horario.ConCorte(Reloj, Reloj.AddHours(e.HorasSinServicioDesdeInicio)) : e.Horario;
        _tiemposSucios = true; _realSucio = true;
    }

    // ---------------- Estado ----------------
    public DateTime Reloj { get; private set; }
    public double VolumenRealL => _volReal;
    public double NivelRealM => Fisica.NivelDeVolumen(_p, _volReal);
    public double ReboseL { get; private set; }
    /// <summary>Temperatura que usa el firmware: la del DS18B20, o 20 °C fijos si falta (o está mal cableado).</summary>
    public double TemperaturaMedidaC { get; private set; } = 20;
    public double? DistanciaMedidaM { get; private set; }
    public double? NivelMedidoM { get; private set; }
    public double? VolumenMedidoL { get; private set; }
    public double ErrorMedicionCm { get; private set; }
    public double CaudalNetoLmin { get; private set; }
    /// <summary>Bomba energizada (haya o no agua en la red).</summary>
    public bool BombaEncendida { get; private set; }
    public bool Abastecimiento { get; private set; }
    public EstadoAlarma Alarma { get; private set; } = EstadoAlarma.SinLectura;
    public bool BuzzerSonando { get; private set; }
    /// <summary>Nivel medido por encima de h_max + Δh: la bomba debió cortar y no lo hizo (riesgo de rebose).</summary>
    public bool Sobrellenado { get; private set; }
    public bool LedVerde { get; private set; }
    public bool LedAmbar { get; private set; }
    public bool LedRojo { get; private set; }
    public string[] LineasLcd { get; private set; } = Array.Empty<string>();
    public double? TiempoBaselineH { get; private set; }
    public double? TiempoMLH { get; private set; }
    /// <summary>
    /// Autonomía según la IA: misma ec. (6), pero sin ingreso de la red (ê = 0). Solo se calcula cuando, con el horario previsto, el
    /// tanque no llega a vaciarse (<see cref="TiempoMLH"/> null); así siempre hay una fecha que mostrar.
    /// </summary>
    public double? TiempoSinRedH { get; private set; }
    /// <summary>Vaciado "real": se simula hacia adelante la verdad física con el escenario (sin ruido). Se recalcula como mucho 1 vez por hora simulada.</summary>
    public double? TiempoRealH { get; private set; }
    public bool EcoFalso { get; private set; }
    public bool EnZonaCiega { get; private set; }
    public IReadOnlyList<string> Avisos => _avisos;
    public IReadOnlyList<Muestra> Historial => _historial;
    /// <summary>Consumo horario estimado por el sistema [L/h] (entrada del baseline y del ML).</summary>
    public IReadOnlyList<double> ConsumoHorario => _consumoHora;
    /// <summary>Lo aprendido del consumo de esta casa; se actualiza al cerrar cada hora.</summary>
    public PerfilUsuario Perfil { get; private set; } = new(0, new double[24], 0);
    public int ConmutacionesBomba => _control.Conmutaciones;
    /// <summary>Capacidad útil de este tanque dividida por la del tanque de referencia del modelo (datos escalados, como dice el informe).</summary>
    public double EscalaCapacidad => Fisica.VolumenUtil(_p) / (_modelo is { CapacidadReferenciaL: > 0 } m ? m.CapacidadReferenciaL : CapacidadReferenciaPorDefectoL);
    public double VMinL => _p.VMinFraccion * Fisica.VolumenUtil(_p);

    // ---------------- Avance ----------------
    public void Avanzar(double segundosSimulados)
    {
        if (segundosSimulados <= 0) return;
        _acum += segundosSimulados;
        while (_acum >= PasoS - 1e-9) { _acum -= PasoS; Paso(); }
    }

    private void Paso()
    {
        Reloj = Reloj.AddSeconds(PasoS);
        Abastecimiento = _horario.HayServicio(Reloj);
        if (Reloj.Hour != _horaRuido) { _horaRuido = Reloj.Hour; _factorRuido = Math.Clamp(1 + 0.1 * Gauss(), 0.7, 1.3); }

        // Física: consumo (limitado al agua disponible) e ingreso de la bomba.
        double demanda = ConsumoDiarioL * FraccionConsumoHora(Reloj) * _factorRuido * PasoS / 3600.0;
        double consumo = Math.Min(demanda, _volReal);
        double ingreso = BombaEncendida && Abastecimiento ? _p.CaudalBombaLh * PasoS / 3600.0 : 0;
        _volReal += ingreso - consumo;
        double tope = Fisica.Volumen(_p, _p.AlturaTanqueM);
        if (_volReal > tope) { ReboseL += _volReal - tope; _volReal = tope; }
        _ingresoHoraL += ingreso;

        Medir();
        Controlar();
        Salidas();

        if (Reloj.Hour != _horaAnterior) { CerrarHora(); _horaAnterior = Reloj.Hour; }
        if (Reloj.Minute != _minutoAnterior) { _minutoAnterior = Reloj.Minute; CerrarMinuto(); }
    }

    private void Refrescar(bool recalcularTiempos)
    {
        Medir(); Controlar(); Salidas();
        if (recalcularTiempos) { _tiemposSucios = true; _realSucio = true; RecalcularTiempos(); }
    }

    // ---------------- Medición ----------------
    private bool ConexionesOk(Componente c) => _conexiones.All(x => x.Componente != c || x.Correcta);
    private bool Operativo(Componente c) => Presente(c) && ConexionesOk(c);
    private bool ArduinoOk => Presente(Componente.Arduino);
    private bool SensorOk => ArduinoOk && Operativo(Componente.SensorUltrasonico);
    private bool SenalOk(string senal) => _conexiones.All(x => x.Componente != Componente.Esp32 || x.Senal != senal || x.Correcta);
    /// <summary>El ESP32 recibe los datos (RX2) y puede predecir. El cable de vuelta (TX2) solo afecta al LCD.</summary>
    public bool Esp32Ok => Presente(Componente.Esp32) && SenalOk("RX2");

    private double Gauss()
    {
        double u1 = 1.0 - _rng.NextDouble(), u2 = _rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }

    private void Medir()
    {
        bool ds = ArduinoOk && Operativo(Componente.Ds18b20);
        TemperaturaMedidaC = ds ? TemperaturaAireC + 0.1 * Gauss() : 20.0;
        double nivelReal = NivelRealM;
        double dReal = Math.Max(0, _p.HsM - nivelReal);
        EcoFalso = false; EnZonaCiega = false;
        if (!SensorOk)
        {
            _filtro.Reiniciar();
            DistanciaMedidaM = null; NivelMedidoM = null; VolumenMedidoL = null; ErrorMedicionCm = 0;
            return;
        }
        EnZonaCiega = dReal < _p.ZonaCiegaM;

        // Distancia horizontal a la pared más cercana (modelo simplificado de eco falso).
        double w;
        if (_p.Forma == FormaTanque.Cilindrico)
            w = _p.RadioM - Math.Sqrt(_p.SensorOffsetXM * _p.SensorOffsetXM + _p.SensorOffsetZM * _p.SensorOffsetZM);
        else
            w = Math.Min(_p.LargoM / 2 - Math.Abs(_p.SensorOffsetXM), _p.AnchoM / 2 - Math.Abs(_p.SensorOffsetZM));
        w = Math.Max(0, w);
        double semiAng = _p.AnguloEcoParedGrados * Math.PI / 360.0;
        double limite = dReal * Math.Tan(semiAng);
        EcoFalso = !EnZonaCiega && w < limite;
        double probEco = EcoFalso && limite > 0 ? 1.0 - w / limite : 0;
        double dOblicua = w / Math.Sin(semiAng);

        double sigma = RuidoSensorCm / 100.0;
        for (int i = 0; i < _lecturas.Length; i++)
        {
            double d = dReal;
            if (probEco > 0 && _rng.NextDouble() < probEco) d = Math.Min(d, dOblicua);
            double lectura;
            if (d < _p.ZonaCiegaM)
                lectura = _p.ZonaCiegaM + Math.Abs(Gauss()) * 0.08; // el JSN-SR04T devuelve valores erráticos en la zona ciega
            else
            {
                // Tiempo de vuelo con la temperatura real; el firmware lo convierte con la temperatura medida (ec. 1 y 2).
                double t = Fisica.TiempoDeVuelo(d, TemperaturaAireC);
                lectura = Fisica.DistanciaDesdeTiempo(t, TemperaturaMedidaC) + sigma * Gauss();
            }
            _lecturas[i] = Math.Clamp(lectura, 0, _p.AlcanceMaxM);
        }
        double dFiltrada = _filtro.Agregar(_lecturas);
        DistanciaMedidaM = dFiltrada;
        NivelMedidoM = Fisica.Nivel(_p.HsM, dFiltrada);
        VolumenMedidoL = Fisica.Volumen(_p, NivelMedidoM.Value);
        ErrorMedicionCm = (NivelMedidoM.Value - nivelReal) * 100.0;
    }

    private void Controlar()
    {
        if (!ArduinoOk || NivelMedidoM is not double n) _control.ForzarApagado();
        else _control.Actualizar(n, _p.HMaxM, _p.DeltaHM);

        bool bypass = !Presente(Componente.Rele) || FallaRele;           // sin relé o pegado: la bomba queda conectada directo
        bool releOk = Presente(Componente.Rele) && ConexionesOk(Componente.Rele) && !FallaRele;
        BombaEncendida = Presente(Componente.Bomba) && (bypass || (releOk && ArduinoOk && _control.Encendida));
    }

    private bool BombaPuedeLlenar()
    {
        bool bypass = !Presente(Componente.Rele) || FallaRele;
        bool releOk = Presente(Componente.Rele) && ConexionesOk(Componente.Rele) && !FallaRele;
        return Presente(Componente.Bomba) && (bypass || (releOk && ArduinoOk && NivelMedidoM != null));
    }

    // ---------------- Salidas (alarma, LEDs, LCD, avisos) ----------------
    private void Salidas()
    {
        Alarma = NivelMedidoM is double n && VolumenMedidoL is double v ? Alarmas.Evaluar(v, n, _p) : EstadoAlarma.SinLectura;
        bool ard = ArduinoOk;
        LedVerde = ard && Operativo(Componente.LedVerde) && Alarma == EstadoAlarma.Normal;
        LedAmbar = ard && Operativo(Componente.LedAmbar) && Alarma == EstadoAlarma.Bajo;
        LedRojo = ard && Operativo(Componente.LedRojo) && (Alarma is EstadoAlarma.Critico or EstadoAlarma.Alto or EstadoAlarma.SinLectura);
        // El buzzer avisa en cada límite: reserva baja (25 %), crítica (10 %) y nivel alto (h_max); el patrón de pitidos cambia según el estado.
        // En h_max la bomba corta (operación normal): solo pita si el nivel pasa h_max + Δh, es decir, si el control falló.
        Sobrellenado = NivelMedidoM is double nm && nm >= _p.HMaxM + _p.DeltaHM;
        BuzzerSonando = ard && Operativo(Componente.Buzzer) && (Alarma is EstadoAlarma.Bajo or EstadoAlarma.Critico || (Alarma == EstadoAlarma.Alto && Sobrellenado));
        ActualizarLcd();
        ConstruirAvisos();
    }

    /// <summary>Pantalla 16×2, igual que en el firmware: arriba los litros y el estado; abajo, cuándo se acaba el agua según el ESP32.</summary>
    private void ActualizarLcd()
    {
        if (!ArduinoOk || !Operativo(Componente.Lcd)) { LineasLcd = Array.Empty<string>(); return; }
        string litros = VolumenMedidoL is not double v ? "-- L" : v < 10000 ? $"{v:F0} L" : $"{v / 1000:F0} m3";
        string estado = Alarma switch
        {
            EstadoAlarma.Normal => "NORMAL", EstadoAlarma.Bajo => "POCA AGUA", EstadoAlarma.Critico => "CRITICO",
            EstadoAlarma.Alto => Sobrellenado ? "REBOSE!" : "LLENO", _ => "SIN LECTURA"
        };
        LineasLcd = new[] { litros + estado.PadLeft(16 - litros.Length), Ajustar16(TextoVaciado()) };
    }

    private string TextoVaciado()
    {
        if (!Esp32Ok || !SenalOk("TX2") || _modelo is null || VolumenMedidoL is null) return "Sin prediccion";
        if ((TiempoMLH ?? TiempoSinRedH) is not double horas) return "Acaba en +30 d";
        if (horas <= 0) return "Agua acabada";
        int h = Prediccion.HorasRestantes(Reloj, horas);
        return h < 1 ? "Acaba en <1 h" : h < 24 ? $"Acaba en {h} h" : $"Acaba en {h / 24}d {h % 24}h";
    }

    private static string Ajustar16(string s) => (s.Length > 16 ? s[..16] : s).PadRight(16);

    private void ConstruirAvisos()
    {
        var a = _avisos; a.Clear();
        if (!ArduinoOk) a.Add("Sin Arduino: no hay control ni lectura. La bomba queda apagada (el relé sin señal está abierto).");
        if (ArduinoOk && !Presente(Componente.SensorUltrasonico))
            a.Add("Sin sensor ultrasónico: no hay lectura. El firmware entra en modo seguro (bomba OFF) y la alarma pasa a SIN LECTURA.");
        else if (ArduinoOk && !ConexionesOk(Componente.SensorUltrasonico))
        {
            foreach (var c in _conexiones.Where(x => x.Componente == Componente.SensorUltrasonico && !x.Correcta))
                a.Add($"Sensor: {c.Senal} en {c.PinActual}, el firmware lee {c.PinCorrecto}. No hay lectura: modo seguro (bomba OFF).");
        }
        if (SensorOk)
        {
            if (EnZonaCiega)
                a.Add($"Zona ciega: el agua está a menos de {_p.ZonaCiegaM * 100:F0} cm del sensor. La lectura no es válida, el nivel medido queda por debajo del real y el tanque puede rebosar.");
            if (EcoFalso)
                a.Add("Eco falso: el sensor está tan cerca de la pared que parte de los ecos rebotan en ella y miden una distancia más corta (modelo simplificado).");
        }
        if (!Presente(Componente.Ds18b20))
            a.Add($"Sin DS18B20: se asume 20 °C; con aire a {TemperaturaAireC:F1} °C el error de nivel es {ErrorMedicionCm:F2} cm.");
        else if (!ConexionesOk(Componente.Ds18b20))
            a.Add($"DS18B20 en {PinActual(Componente.Ds18b20)}, el firmware lee D2: se asume 20 °C (error de nivel {ErrorMedicionCm:F2} cm).");
        if (!Presente(Componente.Rele))
            a.Add("Sin relé: la bomba queda conectada directamente y no corta al llegar a h_max; el tanque puede rebosar.");
        else if (FallaRele)
            a.Add("Relé pegado cerrado: la bomba no corta al llegar a h_max; el tanque puede rebosar.");
        else if (!ConexionesOk(Componente.Rele))
            a.Add($"Relé en {PinActual(Componente.Rele)}: el Arduino activa D7, la bomba nunca enciende.");
        if (!Presente(Componente.Bomba)) a.Add("Sin bomba: no hay ingreso de agua al tanque.");
        if (!Presente(Componente.Esp32))
            a.Add("Sin ESP32: no se publica ni se predice en el servidor (no hay tiempo al vaciado). El control local sigue funcionando.");
        else if (Esp32Ok && !SenalOk("TX2"))
            a.Add($"ESP32 con TX2 en {_conexiones.First(x => x.Senal == "TX2").PinActual}: la predicción no llega al Arduino (se espera D0) y el LCD no la muestra.");
        else if (!Esp32Ok)
            a.Add($"ESP32 con RX2 en {PinActual(Componente.Esp32)}: no recibe los datos del Arduino (se espera D1); no hay predicción.");
        if (!Presente(Componente.Buzzer)) a.Add("Sin buzzer: las alarmas no suenan, solo se ven en los LEDs y el LCD.");
        else if (!ConexionesOk(Componente.Buzzer)) a.Add($"Buzzer en {PinActual(Componente.Buzzer)}: el Arduino usa D8, no suena.");
        foreach (var (c, nombre, pin) in new[] { (Componente.LedVerde, "verde", "D3"), (Componente.LedAmbar, "ámbar", "D5"), (Componente.LedRojo, "rojo", "D6") })
        {
            if (!Presente(c)) a.Add($"Sin LED {nombre}: ese indicador queda apagado.");
            else if (!ConexionesOk(c)) a.Add($"LED {nombre} en {PinActual(c)}: el Arduino usa {pin}, queda apagado.");
        }
        if (!Presente(Componente.Lcd)) a.Add("Sin LCD: no hay lectura local en pantalla.");
        else if (!ConexionesOk(Componente.Lcd)) a.Add("LCD con SDA/SCL mal conectados: la pantalla no muestra nada.");
        if (ReboseL > 0) a.Add($"Rebose acumulado: {ReboseL:F0} L.");
    }

    private string PinActual(Componente c) => string.Join("/", _conexiones.Where(x => x.Componente == c && !x.Correcta).Select(x => x.PinActual));

    // ---------------- Bookkeeping de hora y minuto ----------------
    private void Aprender() => Perfil = PerfilUsuario.Aprender(_consumoHora, Reloj.Hour, _horasAprendidas / 24.0);

    private void CerrarHora()
    {
        // Consumo estimado = Σ(ingreso estimado − variación de volumen medido) ≥ 0. El ingreso se toma del flujo real de la
        // bomba (en el hardware se estimaría con el caudal nominal y el estado del relé).
        double? c = null;
        if (!_horaParcial && _vMedInicioHora is double v0 && VolumenMedidoL is double v1)
            c = Math.Max(0, _ingresoHoraL - (v1 - v0));
        // Hora sin medida válida (nivel movido a mano, sin sensor): se asume lo habitual de la casa a esa hora y no cuenta como aprendida.
        // Con el tanque vacío se mide 0 aunque la casa quiera gastar: tampoco enseña nada.
        double habitual = Perfil.PorHoraL[_horaAnterior];
        bool vacio = VolumenMedidoL is double vf && vf < 0.02 * Fisica.VolumenUtil(_p);
        if (c is double medido && !(vacio && medido < habitual)) { _consumoHora.Add(medido); _horasAprendidas++; }
        else _consumoHora.Add(habitual);
        if (_consumoHora.Count > MaxHistorialHoras) _consumoHora.RemoveRange(0, _consumoHora.Count - MaxHistorialHoras);
        Aprender();
        _vMedInicioHora = VolumenMedidoL; _ingresoHoraL = 0; _horaParcial = false;
        _realSucio = true; _tiemposSucios = true;
    }

    private void CerrarMinuto()
    {
        _ventanaV.Add(VolumenMedidoL);
        if (_ventanaV.Count > (int)VentanaCaudalMin + 1) _ventanaV.RemoveAt(0);
        if (_ventanaV.Count >= 2 && _ventanaV[0] is double a && _ventanaV[^1] is double b)
            CaudalNetoLmin = Fisica.CaudalNeto(b, a, _ventanaV.Count - 1); // ec. (4)
        else CaudalNetoLmin = 0;
        _tiemposSucios = true;
        RecalcularTiempos();
        _historial.Add(new Muestra(Reloj, NivelRealM, NivelMedidoM, _volReal, VolumenMedidoL, CaudalNetoLmin,
            BombaEncendida, TiempoBaselineH, TiempoMLH, TiempoSinRedH));
        if (_historial.Count > MaxMuestras) _historial.RemoveRange(0, _historial.Count - MaxMuestras);
    }

    // ---------------- Tiempo hasta el vaciado ----------------
    private const int HorizonteSinRedH = 30 * 24;

    private void RecalcularTiempos()
    {
        if (_tiemposSucios)
        {
            _tiemposSucios = false;
            TiempoSinRedH = null;
            if (!Esp32Ok || VolumenMedidoL is not double v) { TiempoBaselineH = null; TiempoMLH = null; }
            else
            {
                double vMin = VMinL;
                TiempoBaselineH = Prediccion.TiempoBaseline(v, vMin, _consumoHora);
                if (_modelo is null) TiempoMLH = null;
                else
                {
                    double cap = Fisica.VolumenUtil(_p);
                    double escala = _modelo.CapacidadReferenciaL > 0 ? cap / _modelo.CapacidadReferenciaL : 1;
                    var t0 = new DateTime(Reloj.Year, Reloj.Month, Reloj.Day, Reloj.Hour, 0, 0);
                    TiempoMLH = Prediccion.TiempoML(_modelo, t0, v, vMin, cap, _consumoHora, _horario.HayServicio,
                        _p.CaudalBombaLh, escala, perfil: Perfil);
                    if (TiempoMLH is null)
                        TiempoSinRedH = Prediccion.TiempoML(_modelo, t0, v, vMin, cap, _consumoHora, _ => false,
                            _p.CaudalBombaLh, escala, HorizonteSinRedH, Perfil);
                }
            }
        }
        if (_realSucio) { _realSucio = false; TiempoRealH = CalcularTiempoReal(); }
        ActualizarLcd();
    }

    /// <summary>Simula hacia adelante la verdad física (sin ruido) con el escenario hasta llegar a V_min; pasos de 1 min, hasta 7 días.</summary>
    private double? CalcularTiempoReal()
    {
        double vMin = VMinL, v = _volReal;
        if (v <= vMin) return 0;
        double cap = Fisica.VolumenUtil(_p);
        bool llena = BombaPuedeLlenar();
        var t = Reloj;
        for (int i = 1; i <= 7 * 24 * 60; i++)
        {
            t = t.AddMinutes(1);
            double ingreso = llena && _horario.HayServicio(t) && v < cap ? _p.CaudalBombaLh / 60.0 : 0;
            double demanda = ConsumoDiarioL * FraccionConsumoHora(t) / 60.0;
            double vn = Math.Min(Math.Max(cap, v), v - demanda + ingreso);
            if (vn <= vMin)
            {
                double frac = v - vn > 1e-12 ? (v - vMin) / (v - vn) : 1;
                return (i - 1 + frac) / 60.0;
            }
            v = vn;
        }
        return null;
    }
}
