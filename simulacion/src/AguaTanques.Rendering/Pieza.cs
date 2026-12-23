using System.Numerics;

namespace AguaTanques.Rendering;

/// <summary>
/// Una pieza del prototipo. La forma (<see cref="Mesh"/>) se genera una vez; la escena ajusta en cada cuadro su
/// matriz, si se ve, su opacidad y cuánto brilla. El renderizador solo lee estos valores.
/// </summary>
internal sealed class Pieza(string nombre, Mesh mesh, Rgb color, double brillo = .3)
{
    public string Nombre { get; } = nombre;
    public Mesh Mesh { get; set; } = mesh;
    /// <summary>Forma que se rehace mientras la escena corre (cables). El renderizador vuelve a subirla cuando cambia <see cref="VersionMalla"/>.</summary>
    public bool Dinamica { get; init; }
    public int VersionMalla { get; set; }
    /// <summary>Forma más gruesa que se usa solo para elegir con el mouse (los cables finos serían imposibles de pulsar).</summary>
    public Mesh? MallaSeleccion { get; set; }
    public Rgb Color { get; set; } = color;
    /// <summary>De 0 (mate) a 1 (pulido).</summary>
    public double Brillo { get; } = brillo;

    /// <summary>Componente que se elige o se quita al pulsar la pieza (nombre del enum Componente), "Tanque" o "Agua".</summary>
    public string? Componente { get; init; }

    /// <summary>Componente del que depende la pieza cuando se elige por separado (la resistencia de un LED); null = <see cref="Componente"/>.</summary>
    public string? Dueno { get; set; }

    /// <summary>Opacidad propia del material: 1 opaco; el agua y el acrílico son translúcidos.</summary>
    public double Opacidad { get; init; } = 1;

    public bool EsAgua { get; init; }
    public double RadioPiso { get; init; }

    /// <summary>Color de la luz propia (LED, pantalla) cuando está encendida.</summary>
    public Rgb? Emisivo { get; init; }

    /// <summary>Dibujo que se pega a la cara con textura. Si cambia, se sube <see cref="VersionTextura"/>.</summary>
    public Drawing? Superficie { get; set; }
    public Drawing? Luz { get; set; }
    public int VersionTextura { get; set; }

    // ---- Estado de cada cuadro (lo escribe la escena) ----
    public Matrix4x4 Mundo { get; set; } = Matrix4x4.Identity;
    public bool Visible { get; set; } = true;
    public float OpacidadActual { get; set; } = 1;
    public float Encendido { get; set; }
    public Vector3 Resalte { get; set; }
}

/// <summary>Medidas del prototipo que importan para dibujarlo (vienen de los parámetros del simulador).</summary>
public sealed record GeometriaPrototipo(
    bool Cilindrico, double RadioM, double LargoM, double AnchoM, double AlturaTanqueM, double HsM, double HMaxM,
    double UmbralBajo, double UmbralCritico, double AnguloHazGrados, double AnguloEcoGrados)
{
    /// <summary>Prototipo de laboratorio por defecto (escenario A a escala).</summary>
    public static GeometriaPrototipo Laboratorio { get; } = new(true, .15, .30, .24, .45, .65, .38, .25, .10, 75, 30);

    /// <summary>Mitad del ancho del tanque en X (radio o medio largo).</summary>
    public double MedioX => Cilindrico ? RadioM : LargoM / 2;
    public double MedioZ => Cilindrico ? RadioM : AnchoM / 2;
}

/// <summary>Lo que la simulación le dice a la escena en cada momento. Todo es opcional salvo el nivel real.</summary>
public sealed record EstadoVisual
{
    public double NivelRealM { get; init; }
    /// <summary>Distancia que mide el sensor (o null si no hay lectura).</summary>
    public double? DistanciaMedidaM { get; init; }
    public bool BombaEncendida { get; init; }
    public bool Llenando { get; init; }
    public double ConsumoLh { get; init; }
    public bool Rebosando { get; init; }
    public bool LedVerde { get; init; }
    public bool LedAmbar { get; init; }
    public bool LedRojo { get; init; }
    public bool BuzzerSonando { get; init; }
    public bool ReleActivo { get; init; }
    public string[] Lcd { get; init; } = [];
    public bool EcoFalso { get; init; }
    public bool EnZonaCiega { get; init; }
    public bool SinLectura { get; init; }
    /// <summary>Componentes quitados (nombres del enum Componente): se dibujan como fantasmas.</summary>
    public IReadOnlySet<string> Ausentes { get; init; } = new HashSet<string>();
    /// <summary>Componentes con algún pin mal conectado: sus cables se ven rojos.</summary>
    public IReadOnlySet<string> MalConectados { get; init; } = new HashSet<string>();
    /// <summary>Pin del Arduino al que está conectada cada señal ahora mismo, con clave "Componente.SENAL" (p. ej. "SensorUltrasonico.TRIG" → "D9").
    /// Si el usuario cambia un pin en la barra lateral, el cable 3D debe llegar a ese pin del header.</summary>
    public IReadOnlyDictionary<string, string> Pines { get; init; } = new Dictionary<string, string>();
}

public enum VistaPredefinida { Frontal, Superior, Corte, Circuito }

