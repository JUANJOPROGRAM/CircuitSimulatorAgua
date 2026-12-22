namespace AguaTanques.Application;

public sealed record AppRelease(
    Version Version, string TagName, Uri PageUri, Uri InstallerUri, string ReleaseNotes,
    DateTimeOffset? PublishedAt = null, long SizeBytes = 0, string? Sha256 = null);

public enum UpdateCheckStatus { UpToDate, Available, Failed }

/// <summary>Resultado de buscar actualizaciones: al día, versión nueva o «no se pudo comprobar».</summary>
public sealed record UpdateCheckResult(UpdateCheckStatus Status, AppRelease? Release = null, string? Error = null)
{
    public static UpdateCheckResult UpToDate { get; } = new(UpdateCheckStatus.UpToDate);
    public static UpdateCheckResult Found(AppRelease release) => new(UpdateCheckStatus.Available, release);
    public static UpdateCheckResult Failed(string error) => new(UpdateCheckStatus.Failed, null, error);
}

public interface IUpdateService
{
    /// <summary>No lanza por fallos de red o de datos: devuelve Failed. Solo propaga la cancelación pedida.</summary>
    Task<UpdateCheckResult> CheckForUpdateAsync(Version currentVersion, CancellationToken cancellationToken = default);

    /// <summary>Descarga y verifica el instalador; progress va de 0 a 1.</summary>
    Task DownloadInstallerAsync(AppRelease release, string destinationPath, IProgress<double>? progress = null, CancellationToken cancellationToken = default);
}
