using AguaTanques.Domain;
using AguaTanques.Infrastructure;
using Xunit.Abstractions;

namespace AguaTanques.Tests;

public class PerfilUsuarioTests(ITestOutputHelper o)
{
    private static readonly ModeloConsumo Modelo = new ModeloIncrustado().Cargar();
    // El tanque de laboratorio con el que abre la app.
    private static readonly ParametrosTanque Lab = new() { RadioM = .15, AlturaTanqueM = .45, HsM = .65, HMaxM = .38, DeltaHM = .02, CaudalBombaLh = 120 };

    [Fact]
    public void Coste_por_hora_simulada_en_la_casa_que_menos_gasta()
    {
        var s = new Simulador(Lab, Escenarios.Predefinidos[0], Modelo, Fabrica.LunesA0.AddHours(12)) { FactorHogar = 100.0 / 550 };
        s.Avanzar(60);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        s.Avanzar(2 * 3600);
        o.WriteLine($"coste ×: {sw.ElapsedMilliseconds / 2} ms por hora simulada");
        Assert.True(sw.ElapsedMilliseconds / 2 < 700);
    }

    /// <summary>Horas reales hasta V_min sin agua de la red, con la demanda de la casa (sin ruido).</summary>
    private static double Verdad(double v, double vMin, double diario, DateTime t, Func<DateTime, double> fraccion)
    {
        int min = 0;
        while (v > vMin) { v -= diario * fraccion(t.AddMinutes(min)) / 60; min++; }
        return min / 60.0;
    }

    [Theory]
    [InlineData(0.4)]
    [InlineData(1.0)]
    [InlineData(2.5)]
    public void Aprende_cuanto_gasta_cada_casa(double factor)
    {
        var s = new Simulador(Lab, Escenarios.Predefinidos[0], null, Fabrica.LunesA0) { FactorHogar = factor };
        double antes = s.Perfil.ConsumoDiarioL;
        for (int dia = 1; dia <= 5; dia++)
        {
            s.Avanzar(24 * 3600);
            o.WriteLine($"×{factor} día {dia}: aprendido {s.Perfil.ConsumoDiarioL:F2} de {s.ConsumoDiarioL:F2} L/día (casa típica {antes:F2})");
        }
        Assert.InRange(s.Perfil.ConsumoDiarioL / s.ConsumoDiarioL, 0.85, 1.15);

        double cap = Fisica.VolumenUtil(s.Parametros), esc = s.EscalaCapacidad, vMin = s.VMinL, errN = 0, errV = 0, errB = 0;
        for (int h = 0; h < 24; h++)
        {
            s.Avanzar(3600);
            double real = Verdad(cap, vMin, s.ConsumoDiarioL, s.Reloj, Simulador.FraccionConsumoHora);
            double? T(PerfilUsuario? p) => Prediccion.TiempoML(Modelo, s.Reloj, cap, vMin, cap, s.ConsumoHorario, _ => false, 600, esc, 720, p);
            errN += Math.Abs(T(s.Perfil)!.Value - real) / 24; errV += Math.Abs(T(null)!.Value - real) / 24;
            errB += Math.Abs(Prediccion.TiempoBaseline(cap, vMin, s.ConsumoHorario)!.Value - real) / 24;
        }
        o.WriteLine($"×{factor} error medio con el tanque lleno: con perfil {errN:F1} h · modelo sin perfil {errV:F1} h · método simple {errB:F1} h");
        Assert.True(errN <= errV + 0.5, $"con perfil {errN:F1} h, sin perfil {errV:F1} h");
    }

    [Fact]
    public void Aprende_el_horario_propio_de_la_casa()
    {
        // Casa que solo gasta de 22 a 24 h.
        var hist = Enumerable.Range(0, 7 * 24).Select(i => i % 24 >= 22 ? 5.0 : 0.0).ToList();
        var p = PerfilUsuario.Aprender(hist, 0, 7);
        Assert.Equal(10, p.ConsumoDiarioL, 6);
        Assert.Equal(5, p.PorHoraL[23], 6); Assert.Equal(0, p.PorHoraL[12], 6);
        Assert.Equal(0.7, p.Confianza, 6);
        Assert.Equal(0, PerfilUsuario.Aprender(hist, 0, 0).Confianza);
    }

    [Fact]
    public void Lo_reciente_pesa_mas_y_el_reinicio_olvida()
    {
        var hist = Enumerable.Repeat(1.0, 24).Concat(Enumerable.Repeat(2.0, 24)).ToList();
        Assert.InRange(PerfilUsuario.Aprender(hist, 5, 2).ConsumoDiarioL, 36.1, 47.9);

        var s = new Simulador(Lab, Escenarios.Predefinidos[0], null, Fabrica.LunesA0) { FactorHogar = 2 };
        s.Avanzar(48 * 3600);
        Assert.True(s.Perfil.DiasAprendidos > 1.8);
        var hoy = new DateTime(2026, 12, 23, 10, 15, 0);
        s.Reiniciar(hoy);
        Assert.Equal(hoy, s.Reloj); Assert.Equal(0, s.Perfil.DiasAprendidos);
        Assert.Equal(s.ConsumoDiarioL / 2, s.Perfil.ConsumoDiarioL, 1);
    }
}

public class TipoHogarTests
{
    [Fact]
    public void Los_rangos_son_contiguos_y_el_tipico_cae_dentro()
    {
        for (int i = 0; i < TipoHogar.Todos.Count; i++)
        {
            var h = TipoHogar.Todos[i];
            Assert.InRange(h.TipicoL, h.MinL, h.MaxL);
            Assert.Equal(i, TipoHogar.IndiceDe(h.TipicoL));
            if (i > 0) Assert.Equal(TipoHogar.Todos[i - 1].MaxL, h.MinL);
        }
    }

    [Fact]
    public void Al_llenarse_el_tanque_la_estimacion_sube_y_el_escenario_conserva_la_casa()
    {
        var s = new Simulador(new ParametrosTanque(), Escenarios.Predefinidos[0], new ModeloIncrustado().Cargar(), Fabrica.LunesA0.AddHours(12)) { FactorHogar = 2 };
        s.FijarNivel(0.4);
        double? T() => s.TiempoMLH ?? s.TiempoSinRedH;
        var bajo = T();
        s.FijarNivel(s.Parametros.HMaxM);
        Assert.True(T() > bajo);
        s.Escenario = Escenarios.Predefinidos[1];
        Assert.Equal(2, s.FactorHogar); Assert.Equal(1100, s.ConsumoDiarioL, 0);
    }
}
