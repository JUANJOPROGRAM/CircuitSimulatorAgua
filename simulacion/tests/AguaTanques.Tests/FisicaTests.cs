using AguaTanques.Domain;

namespace AguaTanques.Tests;

public class FisicaTests
{
    [Fact]
    public void VelocidadSonido_a_20C_es_343_42()
        => Assert.Equal(343.42, Fisica.VelocidadSonido(20), 6);

    [Fact]
    public void Distancia_y_tiempo_de_vuelo_son_inversas()
    {
        Assert.Equal(1.7171, Fisica.DistanciaDesdeTiempo(0.01, 20), 6);       // 343.42 * 0.01 / 2
        double t = Fisica.TiempoDeVuelo(0.8, 25);
        Assert.Equal(0.8, Fisica.DistanciaDesdeTiempo(t, 25), 9);
    }

    [Fact]
    public void Volumen_cilindro_r05_h127_es_997_46_L()
    {
        var p = new ParametrosTanque();
        Assert.Equal(Math.PI * 0.25 * 1.27 * 1000, Fisica.Volumen(p, 1.27), 6);
        Assert.Equal(997.46, Fisica.Volumen(p, 1.27), 2);
        Assert.Equal(Fisica.Volumen(p, 1.27), Fisica.VolumenUtil(p), 9);
    }

    [Fact]
    public void Volumen_prisma_y_recorte_de_nivel()
    {
        var p = new ParametrosTanque { Forma = FormaTanque.Prismatico, LargoM = 1.0, AnchoM = 0.8 };
        Assert.Equal(1.0 * 0.8 * 1.0 * 1000, Fisica.Volumen(p, 1.0), 9);
        Assert.Equal(0, Fisica.Volumen(p, -0.3), 9);
        Assert.Equal(Fisica.Volumen(p, p.AlturaTanqueM), Fisica.Volumen(p, 5), 9);
        Assert.Equal(0.5, Fisica.NivelDeVolumen(p, 400), 9);
    }

    [Fact]
    public void Nivel_y_caudal_neto()
    {
        Assert.Equal(1.55 - 0.28, Fisica.Nivel(1.55, 0.28), 9);
        Assert.Equal(-2.0, Fisica.CaudalNeto(980, 990, 5), 9);   // consumo neto
        Assert.Equal(10.0, Fisica.CaudalNeto(600, 500, 10), 9);   // llenado
    }

    [Fact]
    public void Filtro_mediana_de_5_mas_EMA()
    {
        var f = new FiltroDistancia(0.3);
        Assert.Null(f.Valor);
        Assert.Equal(3.0, f.Agregar(new[] { 1.0, 9.0, 2.0, 3.0, 100.0 }), 9);   // mediana = 3 (rechaza el atípico 100)
        Assert.Equal(0.3 * 4 + 0.7 * 3, f.Agregar(new[] { 4.0, 4, 4, 4, 4 }), 9);
        f.Reiniciar();
        Assert.Null(f.Valor);
    }

    [Fact]
    public void Histeresis_no_conmuta_dentro_de_la_banda()
    {
        var c = new ControlBomba();
        Assert.False(c.Actualizar(1.24, 1.27, 0.05));   // dentro de la banda, estado inicial OFF
        Assert.True(c.Actualizar(1.21, 1.27, 0.05));    // h < h_max − Δh → ON
        Assert.True(c.Actualizar(1.24, 1.27, 0.05));    // en la banda mantiene ON
        Assert.True(c.Actualizar(1.269, 1.27, 0.05));
        Assert.False(c.Actualizar(1.27, 1.27, 0.05));   // h ≥ h_max → OFF
        Assert.False(c.Actualizar(1.24, 1.27, 0.05));   // en la banda mantiene OFF
        Assert.Equal(2, c.Conmutaciones);
    }

    [Fact]
    public void Alarmas_P2_cruces_de_25_y_10_por_ciento()
    {
        var p = new ParametrosTanque();
        double util = Fisica.VolumenUtil(p);
        EstadoAlarma A(double fraccion)
        {
            double v = fraccion * util;
            return Alarmas.Evaluar(v, Fisica.NivelDeVolumen(p, v), p);
        }
        Assert.Equal(EstadoAlarma.Normal, A(0.50));
        Assert.Equal(EstadoAlarma.Normal, A(0.2501));
        Assert.Equal(EstadoAlarma.Bajo, A(0.2499));
        Assert.Equal(EstadoAlarma.Bajo, A(0.1001));
        Assert.Equal(EstadoAlarma.Critico, A(0.0999));
        Assert.Equal(EstadoAlarma.Critico, A(0.0));
        Assert.Equal(EstadoAlarma.Alto, Alarmas.Evaluar(util, p.HMaxM, p));
    }

    [Fact]
    public void Horario_ventanas_cortes_y_dias_alternos()
    {
        var h = HorarioAbastecimiento.Diario(5, 10);
        var lunes = new DateTime(2026, 3, 2);
        Assert.False(h.HayServicio(lunes.AddHours(4).AddMinutes(59)));
        Assert.True(h.HayServicio(lunes.AddHours(5)));
        Assert.False(h.HayServicio(lunes.AddHours(10)));
        var conCorte = h.ConCorte(lunes, lunes.AddHours(48));
        Assert.False(conCorte.HayServicio(lunes.AddHours(6)));
        Assert.True(conCorte.HayServicio(lunes.AddHours(48 + 6)));
        var alt = HorarioAbastecimiento.DiasAlternos(5, 10);
        Assert.True(alt.HayServicio(lunes.AddHours(6)));
        Assert.False(alt.HayServicio(lunes.AddDays(1).AddHours(6)));
        Assert.True(alt.HayServicio(lunes.AddDays(2).AddHours(6)));
    }

    [Fact]
    public void Caracteristicas_orden_y_rezagos()
    {
        var hist = Enumerable.Range(1, 30).Select(i => (double)i).ToList();
        var x = ModeloConsumo.Caracteristicas(new DateTime(2026, 3, 7, 6, 0, 0), hist, 800, true); // sábado 06:00
        Assert.Equal(10, x.Length);
        Assert.Equal(1.0, x[0], 9);            // sin(2π·6/24)
        Assert.Equal(0.0, x[1], 9);            // cos
        Assert.Equal(5, x[2]);                 // sábado = 5 (lunes=0)
        Assert.Equal(1, x[3]);                 // fin de semana
        Assert.Equal(new[] { 30.0, 29, 28, 7 }, x[4..8]);   // lag1, lag2, lag3, lag24
        Assert.Equal(800, x[8]); Assert.Equal(1, x[9]);
    }

    [Fact]
    public void Baseline_y_TiempoML_con_modelo_constante()
    {
        Assert.Equal(18.0, Prediccion.TiempoBaseline(1000, 100, Enumerable.Repeat(50.0, 24).ToList())!.Value, 9);
        Assert.Null(Prediccion.TiempoBaseline(1000, 100, new[] { 0.0 }));
        var coef = new double[10];
        var m = new ModeloConsumo("lineal", true, new string[10], 1000, 600, 100, 100, coef);   // siempre 100 L/h
        var t = Prediccion.TiempoML(m, new DateTime(2026, 3, 2), 1000, 100, 1000, new double[24], _ => false, 600);
        Assert.Equal(9.0, t!.Value);
        // Con abastecimiento permanente y 600 L/h de ingreso nunca se vacía.
        Assert.Null(Prediccion.TiempoML(m, new DateTime(2026, 3, 2), 1000, 100, 1000, new double[24], _ => true, 600));
    }
}
