using AguaTanques.Domain;

namespace AguaTanques.Tests;

/// <summary>Busca modelo/export/modelo_consumo.json subiendo desde la carpeta de pruebas.</summary>
public static class RutaModelo
{
    public static string? Buscar()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null)
        {
            var f = Path.Combine(d.FullName, "modelo", "export", "modelo_consumo.json");
            if (File.Exists(f)) return f;
            d = d.Parent;
        }
        return null;
    }
}

/// <summary>[Fact] que se omite (Skip) si el JSON del modelo de Python todavía no existe.</summary>
public sealed class FactSiExisteModeloAttribute : FactAttribute
{
    public FactSiExisteModeloAttribute()
    {
        if (RutaModelo.Buscar() is null) Skip = "Falta modelo/export/modelo_consumo.json (lo genera el entrenamiento en Python).";
    }
}

public static class Fabrica
{
    public static readonly DateTime LunesA0 = new(2026, 3, 2, 0, 0, 0); // lunes

    public static Simulador Crear(DateTime? inicio = null, Escenario? e = null, ModeloConsumo? modelo = null, ParametrosTanque? p = null, double ruidoCm = 0)
    {
        var esc = (e ?? Escenarios.Predefinidos[0]) with { RuidoSensorCm = ruidoCm };
        return new Simulador(p ?? new ParametrosTanque(), esc, modelo, inicio ?? LunesA0.AddHours(4));
    }
}
