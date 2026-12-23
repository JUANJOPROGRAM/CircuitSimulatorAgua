using System.Reflection;
using System.Text.Json;
using AguaTanques.Application;
using AguaTanques.Domain;

namespace AguaTanques.Infrastructure;

/// <summary>Vector de prueba exportado por Python: entrada x y salida esperada y.</summary>
public sealed record VectorPrueba(double[] X, double Y);

/// <summary>Caso de tiempo al vaciado calculado por Python (para comprobar la paridad con C#).</summary>
public sealed record CasoTiempo(DateTime T0, double VActual, double[] Hist, bool[] Abast, double? TRef, double? TMl);

public sealed record DatosParidad(IReadOnlyList<VectorPrueba> Vectores, IReadOnlyList<CasoTiempo> Casos, double VMinL);

/// <summary>Lee el JSON del modelo entrenado, incrustado en el ensamblado como recurso "modelo_consumo.json".</summary>
public sealed class ModeloIncrustado : IProveedorModelo
{
    public const string NombreRecurso = "modelo_consumo.json";

    public ModeloConsumo Cargar() => Cargar(typeof(ModeloIncrustado).Assembly);

    /// <summary>Si el recurso no existe o está dañado devuelve un modelo lineal de reserva con aviso (no lanza).</summary>
    public static ModeloConsumo Cargar(Assembly ensamblado)
    {
        try
        {
            using var s = ensamblado.GetManifestResourceStream(NombreRecurso);
            if (s is null)
                return ModeloConsumo.Reserva("No se encontró el modelo entrenado incrustado; se usa un modelo de reserva con coeficientes 0.");
            using var r = new StreamReader(s);
            return CargarDesdeTexto(r.ReadToEnd());
        }
        catch (Exception ex)
        {
            return ModeloConsumo.Reserva("No se pudo leer el modelo entrenado incrustado (" + ex.Message + "); se usa un modelo de reserva.");
        }
    }

    public static ModeloConsumo CargarDesdeTexto(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var raiz = doc.RootElement;
        var features = raiz.GetProperty("features").EnumerateArray().Select(e => e.GetString() ?? "").ToArray();
        var lineal = raiz.GetProperty("lineal");
        var coef = lineal.GetProperty("coeficientes").EnumerateArray().Select(e => e.GetDouble()).ToArray();
        List<ArbolRegresion>? arboles = null; double baseA = 0, escalaA = 1;
        if (raiz.TryGetProperty("arboles", out var a) && a.ValueKind == JsonValueKind.Object)
        {
            baseA = a.GetProperty("base").GetDouble();
            escalaA = a.GetProperty("escala").GetDouble();
            arboles = new List<ArbolRegresion>();
            foreach (var t in a.GetProperty("arboles").EnumerateArray())
                arboles.Add(new ArbolRegresion(Enteros(t, "feature"), Reales(t, "umbral"), Enteros(t, "izq"), Enteros(t, "der"), Reales(t, "valor")));
        }
        return new ModeloConsumo(
            raiz.GetProperty("modelo_elegido").GetString() ?? "lineal",
            raiz.TryGetProperty("supera_baseline", out var sb) && sb.ValueKind == JsonValueKind.True,
            features,
            raiz.GetProperty("capacidad_referencia_l").GetDouble(),
            raiz.GetProperty("caudal_llenado_lh").GetDouble(),
            raiz.TryGetProperty("v_min_l", out var vm) ? vm.GetDouble() : 0,
            lineal.GetProperty("intercepto").GetDouble(), coef, arboles, baseA, escalaA)
        {
            ConsumoDiarioReferenciaL = raiz.TryGetProperty("consumo_diario_referencia_l", out var cd) ? cd.GetDouble() : 0
        };
    }

    /// <summary>Vectores de prueba y casos de tiempo del JSON (solo se usan en las pruebas de paridad).</summary>
    public static DatosParidad CargarParidad(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var raiz = doc.RootElement;
        var vectores = new List<VectorPrueba>();
        if (raiz.TryGetProperty("vectores_prueba", out var vp))
            foreach (var v in vp.EnumerateArray())
                vectores.Add(new VectorPrueba(Reales(v, "x"), v.GetProperty("y").GetDouble()));
        var casos = new List<CasoTiempo>();
        if (raiz.TryGetProperty("casos_tiempo", out var ct))
            foreach (var c in ct.EnumerateArray())
            {
                double? Nulable(string n) => c.TryGetProperty(n, out var e) && e.ValueKind == JsonValueKind.Number ? e.GetDouble() : null;
                var abast = c.GetProperty("abast").EnumerateArray().Select(e => e.ValueKind == JsonValueKind.True || (e.ValueKind == JsonValueKind.Number && e.GetDouble() != 0)).ToArray();
                casos.Add(new CasoTiempo(
                    DateTime.Parse(c.GetProperty("t0").GetString()!, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind),
                    c.GetProperty("v_actual").GetDouble(), Reales(c, "hist"), abast, Nulable("t_ref"), Nulable("t_ml")));
            }
        return new DatosParidad(vectores, casos, raiz.TryGetProperty("v_min_l", out var vm) ? vm.GetDouble() : 0);
    }

    private static double[] Reales(JsonElement e, string n) => e.GetProperty(n).EnumerateArray().Select(x => x.GetDouble()).ToArray();
    private static int[] Enteros(JsonElement e, string n) => e.GetProperty(n).EnumerateArray().Select(x => x.GetInt32()).ToArray();
}
