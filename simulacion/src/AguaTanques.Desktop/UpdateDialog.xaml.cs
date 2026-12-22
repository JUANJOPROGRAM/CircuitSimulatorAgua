using AguaTanques.Application;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AguaTanques.Desktop;

/// <summary>Novedades de la versión nueva; descarga el instalador con progreso, lo lanza y cierra la app.</summary>
public sealed partial class UpdateDialog : ContentDialog
{
    private readonly UpdateManager _updates;
    private readonly AppRelease _release;
    private CancellationTokenSource? _cts;
    private string? _installerPath;
    private bool _busy;

    public UpdateDialog(UpdateManager updates)
    {
        _updates = updates;
        _release = updates.Release!;
        InitializeComponent();

        HeadlineText.Text = $"Agua Tanques {updates.CurrentVersionText} → v{_release.Version}";
        var details = new List<string>();
        if (_release.PublishedAt is { } date) details.Add($"Publicada el {date.LocalDateTime:d 'de' MMMM 'de' yyyy}");
        if (_release.SizeBytes > 0) details.Add($"{UpdateManager.FormatMegabytes(_release.SizeBytes)} MB");
        DetailText.Text = string.Join(" · ", details);
        DetailText.Visibility = details.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var notes = string.IsNullOrWhiteSpace(_release.ReleaseNotes)
            ? "Esta versión incluye mejoras y correcciones."
            : _release.ReleaseNotes.Trim();
        if (notes.Length > 1500) notes = notes[..1500] + "…";
        NotesText.Text = notes;
    }

    // Mientras se descarga o se instala no se puede cerrar el diálogo.
    private void Dialog_Closing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        if (_busy) args.Cancel = true;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private async void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        if (_busy) return;
        var deferral = args.GetDeferral();
        _busy = true;
        ErrorBar.IsOpen = false;
        RestartText.Visibility = Visibility.Collapsed;
        NotesPanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        CancelButton.Visibility = Visibility.Visible;
        Bar.IsIndeterminate = false;
        Bar.Value = 0;
        ProgressText.Text = "Descargando… 0 %";
        IsPrimaryButtonEnabled = false;
        CloseButtonText = string.Empty;
        _cts = new CancellationTokenSource();

        try
        {
            // Si ya se descargó y verificó (reintento tras un fallo al instalar), no se baja otra vez.
            if (_installerPath is null || !File.Exists(_installerPath))
            {
                var lastPercent = -1;
                var progress = new Progress<double>(value =>
                {
                    var percent = (int)Math.Round(value * 100);
                    if (percent == lastPercent) return;
                    lastPercent = percent;
                    Bar.Value = percent;
                    ProgressText.Text = _release.SizeBytes > 0
                        ? $"Descargando… {percent} % · {UpdateManager.FormatMegabytes(value * _release.SizeBytes)} de {UpdateManager.FormatMegabytes(_release.SizeBytes)} MB"
                        : $"Descargando… {percent} %";
                });
                _installerPath = await _updates.DownloadAsync(_release, progress, _cts.Token);
            }

            CancelButton.Visibility = Visibility.Collapsed;
            Bar.IsIndeterminate = true;
            ProgressText.Text = "Instalando… Agua Tanques se cerrará y se volverá a abrir.";
            _updates.Install(_installerPath);
        }
        catch (OperationCanceledException)
        {
            ResetView();
        }
        catch (Exception exception)
        {
            ErrorLog.Write("Actualización", exception);
            ResetView();
            ErrorBar.Message = exception.Message;
            ErrorBar.IsOpen = true;
            PrimaryButtonText = "Reintentar";
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            deferral.Complete();
        }
    }

    /// <summary>Vuelve al estado previo a pulsar «Actualizar ahora».</summary>
    private void ResetView()
    {
        _busy = false;
        ProgressPanel.Visibility = Visibility.Collapsed;
        NotesPanel.Visibility = Visibility.Visible;
        RestartText.Visibility = Visibility.Visible;
        IsPrimaryButtonEnabled = true;
        CloseButtonText = "Cerrar";
    }
}
