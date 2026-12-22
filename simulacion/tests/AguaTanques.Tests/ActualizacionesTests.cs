using System.Net;
using System.Security.Cryptography;
using AguaTanques.Application;
using AguaTanques.Infrastructure;

namespace AguaTanques.Tests;

public class ActualizacionesTests
{
    private static readonly byte[] Instalador = [1, 2, 3, 4, 5];
    private static readonly string Huella = Convert.ToHexString(SHA256.HashData(Instalador)).ToLowerInvariant();
    private static readonly Version Actual = new(1, 1, 0);

    private sealed class Respuesta(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c) => Task.FromResult(f(r));
    }

    private static GitHubReleaseUpdateService Servicio(string json, HttpStatusCode codigo = HttpStatusCode.OK) =>
        new(new Respuesta(r => r.RequestUri!.Host == "api.github.com"
            ? new(codigo) { Content = new StringContent(json) }
            : new(HttpStatusCode.OK) { Content = new ByteArrayContent(Instalador) }));

    private static string Json(string version, string? nombre = null, string origen = "https://github.com/x", string? huella = null) => $$"""
        {"tag_name":"v{{version}}","html_url":"https://github.com/x","body":"Novedades","assets":[
        {"name":"{{nombre ?? $"AguaTanquesSetup-{version}.exe"}}","size":5,"digest":"{{huella ?? "sha256:" + Huella}}","browser_download_url":"{{origen}}/a.exe"}]}
        """;

    [Theory]
    [InlineData("1.2.0", UpdateCheckStatus.Available)]
    [InlineData("1.10.0", UpdateCheckStatus.Available)]
    [InlineData("1.1.0", UpdateCheckStatus.UpToDate)]
    [InlineData("1.0.0", UpdateCheckStatus.UpToDate)]
    public async Task Solo_ofrece_versiones_mas_nuevas(string version, UpdateCheckStatus esperado) =>
        Assert.Equal(esperado, (await Servicio(Json(version)).CheckForUpdateAsync(Actual)).Status);

    [Fact]
    public async Task Rechaza_instalador_de_otro_nombre_origen_o_sin_huella()
    {
        foreach (var json in new[] { Json("1.2.0", nombre: "otro.exe"), Json("1.2.0", origen: "https://ejemplo.com"), Json("1.2.0", huella: "") })
            Assert.Equal(UpdateCheckStatus.Failed, (await Servicio(json).CheckForUpdateAsync(Actual)).Status);
    }

    [Fact]
    public async Task Un_fallo_de_GitHub_no_lanza_excepcion() =>
        Assert.Equal(UpdateCheckStatus.Failed, (await Servicio("{}", HttpStatusCode.Forbidden).CheckForUpdateAsync(Actual)).Status);

    [Fact]
    public async Task Descarga_y_descarta_si_la_huella_no_coincide()
    {
        var ruta = Path.Combine(Path.GetTempPath(), $"prueba-{Guid.NewGuid():N}.exe");
        try
        {
            var buena = Servicio(Json("1.2.0"));
            await buena.DownloadInstallerAsync((await buena.CheckForUpdateAsync(Actual)).Release!, ruta);
            Assert.Equal(Instalador, File.ReadAllBytes(ruta));
            File.Delete(ruta);

            var mala = Servicio(Json("1.2.0", huella: "sha256:" + new string('0', 64)));
            var release = (await mala.CheckForUpdateAsync(Actual)).Release!;
            await Assert.ThrowsAsync<InvalidDataException>(() => mala.DownloadInstallerAsync(release, ruta));
            Assert.False(File.Exists(ruta) || File.Exists(ruta + ".part"));
        }
        finally { File.Delete(ruta); }
    }
}
