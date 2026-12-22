using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using AguaTanques.Application;
using AguaTanques.Infrastructure;
using Microsoft.UI.Dispatching;

namespace AguaTanques.Desktop;

public enum UpdateState { Idle, UpToDate, Available, Failed }

/// <summary>
/// Estado único de las actualizaciones (versión, estado, última comprobación) para la ventana y el diálogo.
/// Todo se usa desde el hilo de interfaz.
/// </summary>
public sealed class UpdateManager
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(6);
    private static readonly string VersionFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AguaTanques", "version.txt");

    private readonly IUpdateService _service;
    private readonly DispatcherQueueTimer _timer;
    private UpdateState _state = UpdateState.Idle;
    private AppRelease? _release;
    private DateTime? _lastChecked;
    private bool _checking;

    /// <summary>Cambió el estado: hay que volver a pintar la tarjeta y el aviso.</summary>
    public event Action? Cambio;

    public UpdateManager()
    {
        var assembly = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
        CurrentVersion = new Version(assembly.Major, assembly.Minor, Math.Max(0, assembly.Build));

        // AGUA_UPDATE_URL solo admite direcciones de este mismo equipo: sirve para probar el actualizador sin publicar nada.
        _service = new GitHubReleaseUpdateService(apiUrl:
            Uri.TryCreate(Environment.GetEnvironmentVariable("AGUA_UPDATE_URL"), UriKind.Absolute, out var url) ? url : null);

        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = CheckEvery;
        _timer.IsRepeating = true;
        _timer.Tick += async (_, _) => await CheckAsync(manual: false);
    }

    public IUpdateService Service => _service;
    public Version CurrentVersion { get; }
    public string CurrentVersionText => $"v{CurrentVersion}";
    public UpdateState State => _state;
    public AppRelease? Release => _release;
    public DateTime? LastChecked => _lastChecked;
    public bool IsChecking => _checking;
    public bool HasUpdate => _state == UpdateState.Available && _release is not null;
    public string UpdateActionText => _release is null ? "Actualizar" : $"Actualizar a v{_release.Version}";

    public string StatusText => _checking ? "Buscando…" : _state switch
    {
        UpdateState.UpToDate => $"Estás al día · Comprobado {WhenText(_lastChecked)}",
        UpdateState.Available => $"Hay una versión nueva: v{_release?.Version}",
        UpdateState.Failed => "No se pudo comprobar. Revisa tu conexión.",
        _ => "Aún sin comprobar"
    };

    /// <summary>Comprueba ahora y repite cada 6 horas mientras la app esté abierta.</summary>
    public void Start()
    {
        _ = Task.Run(DeleteOldInstallers);
        _timer.Start();
        _ = CheckAsync(manual: false);
    }

    /// <summary>Busca una versión nueva. Nunca muestra diálogos: el resultado queda en el estado y, si falla, en el registro.</summary>
    public async Task CheckAsync(bool manual)
    {
        if (IsChecking) return;
        var previous = _state;
        _checking = true;
        SetState(_state, _release, checking: true);
        try
        {
            var result = await _service.CheckForUpdateAsync(CurrentVersion);
            _lastChecked = DateTime.Now;
            switch (result.Status)
            {
                case UpdateCheckStatus.Available:
                    SetState(UpdateState.Available, result.Release);
                    break;
                case UpdateCheckStatus.UpToDate:
                    SetState(UpdateState.UpToDate, null);
                    break;
                default:
                    ErrorLog.Write(manual ? "Buscar actualizaciones" : "Buscar actualizaciones (automático)", new InvalidOperationException(result.Error));
                    // Si ya se conocía una versión nueva, un fallo puntual no la oculta.
                    SetState(previous == UpdateState.Available ? UpdateState.Available : UpdateState.Failed, _release);
                    break;
            }
        }
        catch (Exception exception)
        {
            ErrorLog.Write("Buscar actualizaciones", exception);
            SetState(previous == UpdateState.Available ? UpdateState.Available : UpdateState.Failed, _release);
        }
    }

    public async Task<string> DownloadAsync(AppRelease release, IProgress<double> progress, CancellationToken cancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), $"AguaTanquesSetup-{release.Version}.exe");
        await _service.DownloadInstallerAsync(release, path, progress, cancellationToken);
        return path;
    }

    /// <summary>Lanza el instalador en silencio y cierra la app; al terminar, el instalador la vuelve a abrir (/UPDATE).</summary>
    public void Install(string installerPath)
    {
        var startInfo = new ProcessStartInfo { FileName = installerPath, UseShellExecute = true };
        foreach (var argument in new[] { "/UPDATE", "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CURRENTUSER" })
            startInfo.ArgumentList.Add(argument);
        using var installer = Process.Start(startInfo) ?? throw new InvalidOperationException("No se pudo iniciar el instalador.");

        _timer.Stop();
        Microsoft.UI.Xaml.Application.Current.Exit();
        // El instalador espera a que desaparezca el mutex: si Exit no termina el proceso, se fuerza.
        _ = Task.Delay(4000).ContinueWith(_ => Environment.Exit(0));
    }

    /// <summary>Devuelve la versión actual si es la primera vez que se ejecuta tras actualizar; guarda la versión ejecutada.</summary>
    public string? TakeUpdatedNotice()
    {
        try
        {
            var current = CurrentVersion.ToString();
            string? previous = File.Exists(VersionFile) ? File.ReadAllText(VersionFile).Trim() : null;
            if (previous == current) return null;
            Directory.CreateDirectory(Path.GetDirectoryName(VersionFile)!);
            File.WriteAllText(VersionFile, current);
            return previous is not null && Version.TryParse(previous, out var old) && old < CurrentVersion ? CurrentVersionText : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write("Versión ejecutada", exception);
            return null;
        }
    }

    /// <summary>Cada instalador ocupa unos 70 MB: los descargados en actualizaciones anteriores ya no hacen falta.</summary>
    private static void DeleteOldInstallers()
    {
        foreach (var path in Directory.EnumerateFiles(Path.GetTempPath(), "AguaTanquesSetup-*.exe*"))
            try { File.Delete(path); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { } // Sigue en uso: otra vez será.
    }

    private void SetState(UpdateState state, AppRelease? release, bool checking = false)
    {
        _state = state;
        _checking = checking;
        _release = release;
        Cambio?.Invoke();
    }

    private static string WhenText(DateTime? time)
    {
        if (time is not { } t) return string.Empty;
        var day = t.Date == DateTime.Today ? "hoy" : t.Date == DateTime.Today.AddDays(-1) ? "ayer" : $"el {t:dd/MM}";
        return $"{day} a las {t:HH:mm}";
    }

    public static string FormatMegabytes(double bytes) => (bytes / 1048576.0).ToString("0.0", CultureInfo.CurrentCulture);
}
