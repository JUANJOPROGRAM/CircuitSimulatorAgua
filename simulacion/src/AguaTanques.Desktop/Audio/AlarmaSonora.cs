using System.Runtime.InteropServices;
using AguaTanques.Domain;

namespace AguaTanques.Desktop.Audio;

/// <summary>
/// Sonido del buzzer. Los pitidos se generan en código (ondas WAV en memoria, sin archivos) y se reproducen en bucle
/// con <c>PlaySound</c> de Windows. Cada límite tiene su propio patrón, como un buzzer real controlado por el Arduino:
/// reserva baja (25 %) = dos pitidos lentos; crítica (10 %) = pitidos rápidos; nivel alto (h_max) = sirena de dos tonos.
/// </summary>
public sealed class AlarmaSonora : IDisposable
{
    private const int Frecuencia = 22050;
    private const uint SndAsync = 0x1, SndNoDefault = 0x2, SndMemory = 0x4, SndLoop = 0x8;

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", SetLastError = false)]
    private static extern bool PlaySound(IntPtr sonido, IntPtr modulo, uint banderas);

    private readonly Dictionary<EstadoAlarma, (byte[] Datos, GCHandle Fijado)> _sonidos = [];
    private readonly (byte[] Datos, GCHandle Fijado) _prueba;
    private EstadoAlarma? _actual;
    private bool _silenciada;

    public AlarmaSonora()
    {
        _sonidos[EstadoAlarma.Bajo] = Fijar(Patron([(2000, .16), (0, .12), (2000, .16), (0, 2.2)]));
        _sonidos[EstadoAlarma.Critico] = Fijar(Patron([(2900, .10), (0, .07), (2900, .10), (0, .07), (2900, .10), (0, .07), (2900, .10), (0, .30)]));
        _sonidos[EstadoAlarma.Alto] = Fijar(Patron([(1600, .30), (1150, .30), (1600, .30), (1150, .30), (0, .35)]));
        _prueba = Fijar(Patron([(2000, .12), (0, .08), (2900, .12)]));
    }

    /// <summary>True si el usuario apagó el sonido (los LEDs y el 3D siguen avisando).</summary>
    public bool Silenciada
    {
        get => _silenciada;
        set
        {
            _silenciada = value;
            var estado = _actual;
            _actual = null;
            Actualizar(estado is not null, estado ?? EstadoAlarma.Normal);
        }
    }

    /// <summary>Llamar en cada refresco: suena solo si el buzzer del simulador está sonando, con el patrón de su estado.</summary>
    public void Actualizar(bool buzzerSonando, EstadoAlarma estado)
    {
        EstadoAlarma? deseado = buzzerSonando && _sonidos.ContainsKey(estado) ? estado : null;
        if (deseado == _actual) return;
        _actual = deseado;
        if (deseado is { } e && !_silenciada)
            PlaySound(_sonidos[e].Fijado.AddrOfPinnedObject(), IntPtr.Zero, SndAsync | SndMemory | SndLoop | SndNoDefault);
        else
            Detener();
    }

    /// <summary>Un pitido corto para comprobar que el audio funciona.</summary>
    public void Probar()
    {
        _actual = null;
        PlaySound(_prueba.Fijado.AddrOfPinnedObject(), IntPtr.Zero, SndAsync | SndMemory | SndNoDefault);
    }

    public void Detener() => PlaySound(IntPtr.Zero, IntPtr.Zero, 0);

    public void Dispose()
    {
        Detener();
        foreach (var (_, f) in _sonidos.Values) f.Free();
        _prueba.Fijado.Free();
        _sonidos.Clear();
    }

    // El búfer debe quedar fijo en memoria: PlaySound asíncrono lo sigue leyendo después de volver.
    private static (byte[], GCHandle) Fijar(byte[] datos) => (datos, GCHandle.Alloc(datos, GCHandleType.Pinned));

    /// <summary>Genera un WAV PCM de 16 bits, mono. Cada tramo es (frecuencia en Hz, duración en s); 0 Hz = silencio.</summary>
    private static byte[] Patron((double Hz, double Segundos)[] tramos)
    {
        var muestras = new List<short>();
        foreach (var (hz, seg) in tramos)
        {
            var n = (int)(seg * Frecuencia);
            for (var i = 0; i < n; i++)
            {
                if (hz <= 0) { muestras.Add(0); continue; }
                var t = (double)i / Frecuencia;
                // Envolvente de 6 ms para evitar chasquidos al inicio y al final de cada pitido.
                var env = Math.Min(1, Math.Min(t, seg - t) / .006);
                // Tono de piezo: fundamental con algo de 3.er armónico (más "metálico", como un buzzer real).
                var s = Math.Sin(2 * Math.PI * hz * t) + .28 * Math.Sin(2 * Math.PI * 3 * hz * t);
                muestras.Add((short)(s / 1.28 * env * .42 * short.MaxValue));
            }
        }

        var datos = muestras.Count * 2;
        using var ms = new MemoryStream(44 + datos);
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + datos); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(Frecuencia); w.Write(Frecuencia * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(datos);
        foreach (var m in muestras) w.Write(m);
        return ms.ToArray();
    }
}
