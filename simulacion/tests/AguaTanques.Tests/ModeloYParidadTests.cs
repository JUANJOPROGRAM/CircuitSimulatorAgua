using AguaTanques.Domain;
using AguaTanques.Infrastructure;

namespace AguaTanques.Tests;

public class ModeloYParidadTests
{
    private const string JsonMuestra = """
    { "features":["hora_sin","hora_cos","dia_semana","fin_semana","lag1","lag2","lag3","lag24","volumen","abastecimiento"],
      "capacidad_referencia_l": 1000, "v_min_l": 100, "caudal_llenado_lh": 600,
      "modelo_elegido": "random_forest", "supera_baseline": true, "campo_extra": 1,
      "lineal": {"intercepto": 5, "coeficientes":[0,0,0,0,1,0,0,0,0,0]},
      "arboles": {"tipo":"rf","base":10,"escala":0.5,
        "arboles":[{"feature":[4,-1,-1],"umbral":[20,0,0],"izq":[1,-1,-1],"der":[2,-1,-1],"valor":[0,8,40]}]} }
    """;

    [Fact]
    public void Carga_JSON_de_muestra_lineal_y_arboles()
    {
        var m = ModeloIncrustado.CargarDesdeTexto(JsonMuestra);
        Assert.Equal("random_forest", m.Tipo); Assert.True(m.SuperaBaseline);
        var x = new double[10]; x[4] = 15;
        Assert.Equal(10 + 0.5 * 8, m.Predecir(x), 9);      // lag1 ≤ 20 → hoja 8
        x[4] = 30;
        Assert.Equal(10 + 0.5 * 40, m.Predecir(x), 9);
        Assert.Equal(5 + 30, m.PredecirLineal(x), 9);
    }

    [Fact]
    public void Cargar_incrustado_nunca_lanza_y_devuelve_modelo()
    {
        var m = new ModeloIncrustado().Cargar();
        Assert.NotNull(m);
        Assert.Equal(10, m.Coeficientes.Count);
    }

    [FactSiExisteModelo]
    public void Paridad_vectores_de_prueba_con_Python()
    {
        string json = File.ReadAllText(RutaModelo.Buscar()!);
        var m = ModeloIncrustado.CargarDesdeTexto(json);
        var par = ModeloIncrustado.CargarParidad(json);
        Assert.NotEmpty(par.Vectores);
        foreach (var v in par.Vectores)
            Assert.True(Math.Abs(m.Predecir(v.X) - v.Y) < 1e-4, $"y={v.Y}, C#={m.Predecir(v.X)}");
    }

    [FactSiExisteModelo]
    public void Paridad_casos_de_tiempo_con_Python()
    {
        string json = File.ReadAllText(RutaModelo.Buscar()!);
        var m = ModeloIncrustado.CargarDesdeTexto(json);
        var par = ModeloIncrustado.CargarParidad(json);
        Assert.NotEmpty(par.Casos);
        double vMin = m.VMinReferenciaL;
        foreach (var c in par.Casos)
        {
            var tRef = Prediccion.TiempoBaseline(c.VActual, vMin, c.Hist);
            if (c.TRef is double er) { Assert.NotNull(tRef); Assert.Equal(er, tRef!.Value, 6); } else Assert.Null(tRef);
            var t0 = c.T0;
            var tMl = Prediccion.TiempoML(m, t0, c.VActual, vMin, m.CapacidadReferenciaL, c.Hist,
                h => c.Abast[Math.Clamp((int)Math.Round((h - t0).TotalHours), 0, c.Abast.Length - 1)], m.CaudalLlenadoLh);
            if (c.TMl is double em) { Assert.NotNull(tMl); Assert.Equal(em, tMl!.Value); } else Assert.Null(tMl);
        }
    }
}
