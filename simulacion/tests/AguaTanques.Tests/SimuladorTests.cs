using AguaTanques.Domain;
using Xunit.Abstractions;

namespace AguaTanques.Tests;

public class SimuladorTests
{
    private readonly ITestOutputHelper _o;
    public SimuladorTests(ITestOutputHelper o) { _o = o; }

    [Fact]
    public void P3_corte_de_llenado_10_ciclos_sin_rebose_ni_rebotes()
    {
        var e = Escenarios.Predefinidos[0] with { Horario = HorarioAbastecimiento.Diario(0, 24), ConsumoDiarioL = 6000 };
        var s = Fabrica.Crear(e: e, inicio: Fabrica.LunesA0);
        bool previa = s.BombaEncendida; int pasosDesdeCambio = 0, minPasos = int.MaxValue, cambios = 0; double nivelMax = 0;
        for (int i = 0; i < 48 * 360; i++)
        {
            s.Avanzar(Simulador.PasoS);
            nivelMax = Math.Max(nivelMax, s.NivelRealM);
            pasosDesdeCambio++;
            if (s.BombaEncendida != previa)
            {
                if (cambios > 0) minPasos = Math.Min(minPasos, pasosDesdeCambio);
                cambios++; pasosDesdeCambio = 0; previa = s.BombaEncendida;
            }
        }
        int ciclos = cambios / 2;
        _o.WriteLine($"ciclos={ciclos}, conmutaciones={cambios}, permanencia mínima={minPasos * 10} s, nivel máx={nivelMax:F3} m");
        Assert.True(ciclos >= 10, $"ciclos = {ciclos}");
        Assert.Equal(0, s.ReboseL);
        Assert.True(nivelMax < s.Parametros.HMaxM + 0.02);
        Assert.True(minPasos * 10 >= 120, "la bomba rebota (conmutaciones muy seguidas)");
        Assert.InRange(s.ConmutacionesBomba, cambios - 1, cambios + 1);
    }

    [Fact]
    public void Con_rele_no_hay_rebose_sin_rele_si()
    {
        var con = Fabrica.Crear(); con.Avanzar(8 * 3600);
        Assert.Equal(0, con.ReboseL);
        var sin = Fabrica.Crear(); sin.Quitar(Componente.Rele); sin.Avanzar(8 * 3600);
        _o.WriteLine($"rebose sin relé = {sin.ReboseL:F0} L");
        Assert.True(sin.ReboseL > 0);
        Assert.Contains(sin.Avisos, a => a.Contains("Sin relé"));
        var falla = Fabrica.Crear(e: Escenarios.Predefinidos[3]); falla.Avanzar(8 * 3600);
        Assert.True(falla.ReboseL > 0);
    }

    [Fact]
    public void Sin_DS18B20_a_35C_hay_error_de_temperatura()
    {
        var con = Fabrica.Crear(); con.TemperaturaAireC = 35; con.FijarNivel(0.5); con.Avanzar(60);
        var sin = Fabrica.Crear(); sin.TemperaturaAireC = 35; sin.Quitar(Componente.Ds18b20); sin.FijarNivel(0.5); sin.Avanzar(60);
        _o.WriteLine($"error con DS18B20 = {con.ErrorMedicionCm:F3} cm, sin DS18B20 = {sin.ErrorMedicionCm:F3} cm");
        Assert.True(Math.Abs(sin.ErrorMedicionCm) > 0.5);
        Assert.True(Math.Abs(con.ErrorMedicionCm) < 0.1);
        Assert.Equal(20, sin.TemperaturaMedidaC);
        Assert.Contains(sin.Avisos, a => a.Contains("Sin DS18B20"));
    }

    [Fact]
    public void Sin_sensor_bomba_OFF_y_SinLectura()
    {
        var s = Fabrica.Crear(); s.FijarNivel(0.3);
        s.Quitar(Componente.SensorUltrasonico);
        s.Avanzar(8 * 3600);     // incluye la ventana de abastecimiento: aun así no debe encender
        Assert.False(s.BombaEncendida);
        Assert.Equal(EstadoAlarma.SinLectura, s.Alarma);
        Assert.Null(s.NivelMedidoM);
        Assert.Null(s.TiempoMLH); Assert.False(s.LedVerde);
    }

    [Fact]
    public void Rele_en_pin_equivocado_la_bomba_nunca_enciende()
    {
        var s = Fabrica.Crear(); s.FijarNivel(0.3);
        s.Conectar(Componente.Rele, "IN", "D4");
        double v0 = s.VolumenRealL;
        for (int i = 0; i < 8 * 360; i++) { s.Avanzar(10); Assert.False(s.BombaEncendida); }
        Assert.True(s.VolumenRealL < v0);   // solo consumo, nunca ingreso
        Assert.Contains(s.Avisos, a => a.Contains("Relé en D4") && a.Contains("D7"));
        s.Conectar(Componente.Rele, "IN", "D7");
        Assert.DoesNotContain(s.Avisos, a => a.Contains("Relé en"));
    }

    [Fact]
    public void Zona_ciega_cuando_el_agua_esta_a_menos_de_20_cm_del_sensor()
    {
        var s = Fabrica.Crear(); // Hs = 1.55 m
        s.FijarNivel(1.38);      // d = 0.17 m < 0.20
        Assert.True(s.EnZonaCiega);
        Assert.Contains(s.Avisos, a => a.Contains("Zona ciega"));
        s.Avanzar(30);
        Assert.True(s.NivelMedidoM < s.NivelRealM + 1e-9 || s.NivelMedidoM!.Value < 1.40);
        s.FijarNivel(1.0);
        Assert.False(s.EnZonaCiega);
    }

    [Fact]
    public void Eco_falso_cerca_de_la_pared()
    {
        var centro = Fabrica.Crear(); centro.FijarNivel(0.5);
        Assert.False(centro.EcoFalso);
        var p = new ParametrosTanque { SensorOffsetXM = 0.45 };
        var pared = Fabrica.Crear(p: p); pared.FijarNivel(0.5);
        Assert.True(pared.EcoFalso);
    }

    [Fact]
    public void Si_la_red_rellena_el_tanque_la_IA_da_la_autonomia_sin_red()
    {
        // Consumo previsto constante de 30 L/h: con servicio diario nunca llega a V_min; sin red, a los (V - V_min)/30 h.
        var m = new ModeloConsumo("lineal", true, new string[10], 1000, 600, 100, 30, new double[10]);
        var s = Fabrica.Crear(modelo: m); s.FijarNivel(1.0); s.Avanzar(120);
        Assert.Null(s.TiempoMLH);
        double q = 30 * s.EscalaCapacidad;
        Assert.Equal(Math.Ceiling((s.VolumenMedidoL!.Value - s.VMinL) / q), s.TiempoSinRedH!.Value);
        // Con un consumo que la red no alcanza a cubrir, manda la predicción con el horario previsto.
        var alto = Fabrica.Crear(modelo: new ModeloConsumo("lineal", true, new string[10], 1000, 600, 100, 100, new double[10]));
        alto.FijarNivel(1.0); alto.Avanzar(120);
        Assert.NotNull(alto.TiempoMLH); Assert.Null(alto.TiempoSinRedH);
        s.Quitar(Componente.Esp32);
        Assert.Null(s.TiempoSinRedH);
    }

    [Fact]
    public void Sin_ESP32_no_hay_tiempo_al_vaciado_pero_el_control_sigue()
    {
        var m = new ModeloConsumo("lineal", true, new string[10], 1000, 600, 100, 300, new double[10]);
        var s = Fabrica.Crear(modelo: m); s.Avanzar(120);
        Assert.NotNull(s.TiempoBaselineH); Assert.NotNull(s.TiempoMLH);
        s.Quitar(Componente.Esp32);
        Assert.Null(s.TiempoBaselineH); Assert.Null(s.TiempoMLH);
        Assert.Contains(s.Avisos, a => a.Contains("Sin ESP32"));
        s.Agregar(Componente.Esp32);
        Assert.NotNull(s.TiempoBaselineH);
    }

    [Fact]
    public void Sin_Arduino_la_bomba_queda_apagada()
    {
        var s = Fabrica.Crear(); s.FijarNivel(0.3); s.Quitar(Componente.Arduino); s.Avanzar(8 * 3600);
        Assert.False(s.BombaEncendida);
        Assert.Equal(EstadoAlarma.SinLectura, s.Alarma);
    }

    [Fact]
    public void Salidas_alarma_leds_buzzer_y_LCD()
    {
        var s = Fabrica.Crear(); s.FijarNivel(0.9); s.Avanzar(10);
        Assert.Equal(EstadoAlarma.Normal, s.Alarma); Assert.True(s.LedVerde); Assert.False(s.LedRojo); Assert.False(s.BuzzerSonando);
        s.FijarNivel(0.05); s.Avanzar(10);
        Assert.Equal(EstadoAlarma.Critico, s.Alarma); Assert.True(s.LedRojo); Assert.True(s.BuzzerSonando);
        s.FijarNivel(0.2); s.Avanzar(10);
        Assert.Equal(EstadoAlarma.Bajo, s.Alarma); Assert.True(s.LedAmbar); Assert.True(s.BuzzerSonando);
        s.FijarNivel(1.29); s.Avanzar(10);
        Assert.Equal(EstadoAlarma.Alto, s.Alarma); Assert.False(s.Sobrellenado); Assert.False(s.BuzzerSonando);
        s.FijarNivel(1.34); s.Avanzar(10);
        Assert.True(s.Sobrellenado); Assert.True(s.BuzzerSonando);
        Assert.Equal(2, s.LineasLcd.Length); Assert.All(s.LineasLcd, l => Assert.Equal(16, l.Length));
        s.Quitar(Componente.Lcd); Assert.Empty(s.LineasLcd);
        s.Quitar(Componente.Buzzer); Assert.False(s.BuzzerSonando);
    }

    [Fact]
    public void LCD_muestra_litros_estado_y_cuando_se_acaba_el_agua()
    {
        var m = new AguaTanques.Infrastructure.ModeloIncrustado().Cargar();
        var s = new Simulador(new ParametrosTanque(), Escenarios.Predefinidos[0], m, Fabrica.LunesA0.AddHours(12));
        void Lcd(string estado, string abajo)
        {
            Assert.All(s.LineasLcd, l => Assert.Equal(16, l.Length));
            Assert.Matches(@"^\d+ L +" + estado + "$", s.LineasLcd[0]);
            Assert.Matches("^" + abajo + " *$", s.LineasLcd[1]);
        }
        s.FijarNivel(0.9); Lcd("NORMAL", @"Acaba en (\d+d )?\d+ ?h");
        s.FijarNivel(1.29); s.Avanzar(10); Lcd("LLENO", @"Acaba en .+");
        s.FijarNivel(1.34); s.Avanzar(10); Lcd("REBOSE!", @"Acaba en .+");
        s.FijarNivel(0.2); s.Avanzar(10); Lcd("POCA AGUA", @"Acaba en .+");
        s.FijarNivel(0.05); s.Avanzar(10); Lcd("CRITICO", "Agua acabada");
        s.FijarNivel(0.9); s.Avanzar(60);
        s.Conectar(Componente.Esp32, "TX2", "D4"); s.Avanzar(60);
        Lcd("NORMAL", "Sin prediccion"); Assert.NotNull(s.TiempoMLH ?? s.TiempoSinRedH); // la app sí la tiene: solo falla el cable de vuelta
        s.Conectar(Componente.Esp32, "TX2", "D0"); s.Conectar(Componente.Esp32, "RX2", "D4"); s.Avanzar(60);
        Lcd("NORMAL", "Sin prediccion"); Assert.Null(s.TiempoMLH ?? s.TiempoSinRedH);
    }

    [Fact]
    public void Corte_de_servicio_sin_agua_las_primeras_48_h()
    {
        var s = Fabrica.Crear(e: Escenarios.Predefinidos[2], inicio: Fabrica.LunesA0);
        s.Avanzar(6 * 3600); Assert.False(s.Abastecimiento);
        s.Avanzar(24 * 3600); Assert.False(s.Abastecimiento);       // día 2 a las 6:00
        s.Avanzar(24 * 3600); Assert.True(s.Abastecimiento);        // día 3 a las 6:00
    }

    [Fact]
    public void Historial_una_muestra_por_minuto_y_reinicio()
    {
        var s = Fabrica.Crear(); s.Avanzar(3600);
        Assert.InRange(s.Historial.Count, 59, 61);
        s.Reiniciar();
        Assert.Empty(s.Historial); Assert.Equal(Fabrica.LunesA0.AddHours(4), s.Reloj); Assert.Equal(0, s.ReboseL);
    }

    [Fact]
    public void Conectar_pin_invalido_lanza()
    {
        var s = Fabrica.Crear();
        Assert.Throws<ArgumentException>(() => s.Conectar(Componente.Rele, "IN", "D99"));
        Assert.Throws<ArgumentException>(() => s.Conectar(Componente.Rele, "XX", "D4"));
    }

    [Fact]
    public void Coste_de_TiempoML_con_bosque_de_200_arboles()
    {
        // Bosque sintético completo de profundidad 6 (solo para medir coste; los valores no tienen significado).
        var rng = new Random(1);
        ArbolRegresion Arbol()
        {
            int n = (1 << 7) - 1; var f = new int[n]; var u = new double[n]; var l = new int[n]; var r = new int[n]; var v = new double[n];
            for (int i = 0; i < n; i++)
            {
                bool hoja = i >= (1 << 6) - 1;
                f[i] = hoja ? -1 : rng.Next(0, 10); u[i] = rng.NextDouble() * 2 - 1;
                l[i] = hoja ? -1 : 2 * i + 1; r[i] = hoja ? -1 : 2 * i + 2; v[i] = hoja ? rng.NextDouble() * 40 : 0;
            }
            return new ArbolRegresion(f, u, l, r, v);
        }
        var arboles = Enumerable.Range(0, 200).Select(_ => Arbol()).ToList();
        var m = new ModeloConsumo("random_forest", true, new string[10], 1000, 600, 100, 0, new double[10], arboles, 0, 1.0 / 200);
        var s = Fabrica.Crear(modelo: m); s.Avanzar(120);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        const int n = 200;
        for (int i = 0; i < n; i++)
            Prediccion.TiempoML(m, Fabrica.LunesA0, 900, 100, 997, s.ConsumoHorario, _ => false, 600, 1.0);
        double ms = sw.Elapsed.TotalMilliseconds / n;
        _o.WriteLine($"TiempoML (200 árboles, horizonte 168 h): {ms:F3} ms por llamada");
        Assert.True(ms < 50);
    }
}
