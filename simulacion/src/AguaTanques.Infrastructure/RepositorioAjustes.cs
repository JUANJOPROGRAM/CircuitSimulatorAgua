using System.Text.Json;
using System.Text.Json.Serialization;
using AguaTanques.Application;
using AguaTanques.Domain;

namespace AguaTanques.Infrastructure;

/// <summary>Guarda los parámetros como JSON en %LOCALAPPDATA%\AguaTanques\ajustes.json.</summary>
public sealed class RepositorioAjustes : IRepositorioAjustes
{
    private static readonly JsonSerializerOptions Opciones = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _ruta;

    public RepositorioAjustes(string? ruta = null)
    {
        _ruta = ruta ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AguaTanques", "ajustes.json");
    }

    public ParametrosTanque? Cargar()
    {
        try
        {
            if (!File.Exists(_ruta)) return null;
            return JsonSerializer.Deserialize<ParametrosTanque>(File.ReadAllText(_ruta), Opciones);
        }
        catch { return null; }
    }

    public void Guardar(ParametrosTanque parametros)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_ruta)!);
        File.WriteAllText(_ruta, JsonSerializer.Serialize(parametros, Opciones));
    }
}
