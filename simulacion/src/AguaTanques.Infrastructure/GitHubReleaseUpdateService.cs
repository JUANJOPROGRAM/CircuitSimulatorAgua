using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using AguaTanques.Application;

namespace AguaTanques.Infrastructure;

public sealed class GitHubReleaseUpdateService : IUpdateService
{
    private const string LatestReleaseUrl = "https://api.github.com/repos/JUANJOPROGRAM/CircuitSimulatorAgua/releases/latest";
    private const int BufferSize = 131072;
    private static readonly HttpClient SharedClient = new() { Timeout = Timeout.InfiniteTimeSpan };

    private readonly HttpClient _client;
    private readonly Uri _apiUrl = new(LatestReleaseUrl);
    private readonly Uri? _localUrl;

    /// <param name="handler">Para pruebas; si es null se usa el cliente compartido.</param>
    /// <param name="apiUrl">Solo se acepta http://127.0.0.1 o http://localhost (pruebas); cualquier otro valor se ignora.</param>
    public GitHubReleaseUpdateService(HttpMessageHandler? handler = null, Uri? apiUrl = null)
    {
        _client = handler is null ? SharedClient : new HttpClient(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
        if (apiUrl is { IsAbsoluteUri: true, Scheme: "http" } && (apiUrl.Host is "127.0.0.1" or "localhost"))
        {
            _apiUrl = apiUrl;
            _localUrl = apiUrl;
        }
    }

    public async Task<UpdateCheckResult> CheckForUpdateAsync(Version currentVersion, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(7));

        using var request = new HttpRequestMessage(HttpMethod.Get, _apiUrl);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("AguaTanques", Normalize(currentVersion).ToString()));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        try
        {
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            // Sin versiones publicadas: no hay nada que instalar, así que está al día.
            if (response.StatusCode == HttpStatusCode.NotFound) return UpdateCheckResult.UpToDate;
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                return UpdateCheckResult.Failed("GitHub limitó las peticiones; inténtalo más tarde.");
            if (!response.IsSuccessStatusCode) return UpdateCheckResult.Failed($"GitHub respondió {(int)response.StatusCode}.");

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
            return Parse(document.RootElement, currentVersion);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return UpdateCheckResult.Failed("Tiempo de espera agotado."); }
        catch (HttpRequestException exception) { return UpdateCheckResult.Failed(exception.Message); }
        catch (JsonException) { return UpdateCheckResult.Failed("La respuesta de GitHub no es válida."); }
    }

    private UpdateCheckResult Parse(JsonElement root, Version currentVersion)
    {
        if (root.ValueKind != JsonValueKind.Object) return UpdateCheckResult.Failed("La respuesta de GitHub no es válida.");
        var tagName = Str(root, "tag_name");
        if (string.IsNullOrWhiteSpace(tagName) || !Version.TryParse(tagName.TrimStart('v', 'V'), out var parsed))
            return UpdateCheckResult.Failed("La versión publicada no tiene un número válido.");

        var releaseVersion = Normalize(parsed);
        if (releaseVersion <= Normalize(currentVersion)) return UpdateCheckResult.UpToDate;

        if (!Uri.TryCreate(Str(root, "html_url"), UriKind.Absolute, out var pageUri))
            return UpdateCheckResult.Failed("La versión publicada no tiene página.");
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return UpdateCheckResult.Failed($"La versión {tagName} no incluye instalador.");

        var installer = assets.EnumerateArray().FirstOrDefault(asset =>
            asset.ValueKind == JsonValueKind.Object &&
            string.Equals(Str(asset, "name"), $"AguaTanquesSetup-{releaseVersion}.exe", StringComparison.OrdinalIgnoreCase));
        if (installer.ValueKind != JsonValueKind.Object ||
            !Uri.TryCreate(Str(installer, "browser_download_url"), UriKind.Absolute, out var installerUri))
            return UpdateCheckResult.Failed($"La versión {tagName} no incluye instalador.");
        if (!IsAllowedInstaller(installerUri)) return UpdateCheckResult.Failed("El instalador no viene de un origen permitido.");

        long size = installer.TryGetProperty("size", out var sizeProperty) && sizeProperty.TryGetInt64(out var s) ? s : 0;
        DateTimeOffset? published = DateTimeOffset.TryParse(Str(root, "published_at"), out var date) ? date : null;
        var digest = Str(installer, "digest");
        string? sha = null;
        if (digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            var hex = digest[7..].Trim();
            if (hex.Length == 64 && hex.All(Uri.IsHexDigit)) sha = hex.ToLowerInvariant();
        }

        // Sin huella no se puede comprobar que la descarga sea la publicada: no se ofrece.
        if (sha is null) return UpdateCheckResult.Failed($"El instalador de {tagName} no trae huella SHA-256.");

        return UpdateCheckResult.Found(new AppRelease(releaseVersion, tagName, pageUri, installerUri, Str(root, "body") ?? string.Empty, published, size, sha));
    }

    public async Task DownloadInstallerAsync(AppRelease release, string destinationPath, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        if (!IsAllowedInstaller(release.InstallerUri))
            throw new InvalidOperationException("El instalador no viene de un origen permitido.");

        var partPath = destinationPath + ".part";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));

            using var response = await _client.GetAsync(release.InstallerUri, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? (release.SizeBytes > 0 ? release.SizeBytes : 0);

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long received = 0;
            progress?.Report(0);
            await using (var source = await response.Content.ReadAsStreamAsync(timeout.Token))
            await using (var destination = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
            {
                var buffer = new byte[BufferSize];
                int read;
                while ((read = await source.ReadAsync(buffer, timeout.Token)) > 0)
                {
                    await destination.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                    hash.AppendData(buffer, 0, read);
                    received += read;
                    if (total > 0) progress?.Report(Math.Min(1, (double)received / total));
                }
                await destination.FlushAsync(timeout.Token);
            }

            if ((response.Content.Headers.ContentLength is long length && received != length) ||
                (release.SizeBytes > 0 && received != release.SizeBytes))
                throw new IOException("La descarga del instalador quedó incompleta. Inténtalo de nuevo.");
            if (release.Sha256 is not null &&
                !string.Equals(Convert.ToHexString(hash.GetHashAndReset()), release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("El instalador descargado no coincide con el publicado (huella SHA-256 distinta). Se descartó por seguridad.");

            File.Move(partPath, destinationPath, overwrite: true);
            progress?.Report(1);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryDelete(partPath);
            throw new IOException("Se agotó el tiempo de la descarga. Revisa tu conexión.");
        }
        catch (HttpRequestException exception)
        {
            TryDelete(partPath);
            throw new IOException("No se pudo descargar el instalador. Revisa tu conexión.", exception);
        }
        catch
        {
            TryDelete(partPath);
            throw;
        }
    }

    // Solo https desde github.com (las redirecciones a su CDN las sigue HttpClient); en pruebas, también el host local.
    private bool IsAllowedInstaller(Uri uri) =>
        (uri.Scheme == Uri.UriSchemeHttps && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)) ||
        (_localUrl is not null && uri.Scheme == Uri.UriSchemeHttp && uri.Host.Equals(_localUrl.Host, StringComparison.OrdinalIgnoreCase));

    private static string? Str(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static Version Normalize(Version version) => new(version.Major, Math.Max(0, version.Minor), Math.Max(0, version.Build));
}
