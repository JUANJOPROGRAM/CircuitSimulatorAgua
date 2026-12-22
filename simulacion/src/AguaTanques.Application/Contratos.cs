using AguaTanques.Domain;

namespace AguaTanques.Application;

/// <summary>Entrega el modelo entrenado que viene incrustado en la aplicación (no hay carga de archivos).</summary>
public interface IProveedorModelo
{
    ModeloConsumo Cargar();
}

/// <summary>Guarda y recupera los parámetros del usuario en %LOCALAPPDATA%\AguaTanques (opcional).</summary>
public interface IRepositorioAjustes
{
    /// <summary>null si no hay ajustes guardados o el archivo está dañado.</summary>
    ParametrosTanque? Cargar();
    void Guardar(ParametrosTanque parametros);
}
