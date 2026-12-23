using System.Numerics;
using AguaTanques.Desktop.Audio;
using AguaTanques.Desktop.Controles;
using AguaTanques.Domain;
using AguaTanques.Infrastructure;
using AguaTanques.Rendering;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;
using Windows.UI;

namespace AguaTanques.Desktop;

/// <summary>
/// Ventana principal. El simulador (Domain) avanza con paso fijo de 10 s simulados, separado del dibujo; la escena
/// 3D (Rendering) solo muestra su estado. No hay carga de archivos: el modelo entrenado va incrustado en la app.
/// </summary>
public sealed partial class MainWindow : Window
{
    private static readonly System.Globalization.CultureInfo Es = new("es-PE");
    private readonly ModeloConsumo _modelo;
    private readonly Simulador _sim;
    private readonly Dictionary<Componente, ToggleSwitch> _interruptores = [];
    private readonly Dictionary<(Componente, string), ComboBox> _pines = [];
    private readonly Dictionary<string, NumberBox> _parametros = [];
    private readonly Dictionary<Componente, TextBlock> _nombresComponente = [];
    private readonly AlarmaSonora _alarma = new();
    private readonly UpdateManager _actualizaciones = new();
    private ComboBox _forma = null!;
    /// <summary>La simulación sigue la hora de este equipo (1× y sin pausas desde que empezó).</summary>
    private bool _enVivo = true;
    private double _velocidad = 1, _ultimoRebose, _acumPanel;
    private bool _pausa, _sincronizando, _guiaMostrada;
    private string? _seleccion;

    public MainWindow()
    {
        InitializeComponent();
        Title = "Agua Tanques · Simulación del sistema inteligente (Cajamarca)";
        AppWindow.Resize(new SizeInt32(1500, 900));
        AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.Maximize();

        _modelo = new ModeloIncrustado().Cargar();
        _sim = new Simulador(Preajustes.Laboratorio, Escenarios.Predefinidos[0], _modelo, Ahora());
        ModeloText.Text = _modelo.Aviso ?? $"Modelo de IA incrustado: {NombreModelo(_modelo.Tipo)} " +
            $"({(_modelo.SuperaBaseline ? "supera al baseline" : "no supera al baseline")}), entrenado con datos sintéticos.";
        Closed += (_, _) => _alarma.Dispose();
        Codigo.Cerrar += (_, _) => Pestanas.SelectedItem = TabSimular;
        var ico = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(ico)) AppWindow.SetIcon(ico);

        ConstruirBarraLateral();
        _actualizaciones.Cambio += MostrarActualizacion;
        MostrarActualizacion();
        if (_actualizaciones.TakeUpdatedNotice() is { } version)
        {
            AvisoVersion.Severity = InfoBarSeverity.Success;
            AvisoVersion.Title = $"Actualizada a la {version}";
            AvisoVersion.Message = "Ya estás usando la versión nueva.";
            AvisoVersionBoton.Visibility = Visibility.Collapsed;
            AvisoVersion.IsOpen = true;
        }
        _actualizaciones.Start();
        Vista.Describir = Describir;
        Vista.Listo += async (_, _) =>
        {
            Vista.CambiarGeometria(Geometria(_sim.Parametros));
            EnviarEstado();
            // La primera vez que se abre la app se explica qué es el prototipo.
            if (!_guiaMostrada && !Guia.YaVista) { _guiaMostrada = true; await Guia.MostrarAsync(Content.XamlRoot); }
        };
        Vista.Cuadro += (_, elapsed) => Avanzar(elapsed);
        Vista.ComponenteClic += (_, componente) => Seleccionar(componente);
        Vista.NivelArrastrado += (_, nivel) => { _sim.FijarNivel(nivel); RefrescarPanel(); };
        Vista.SensorMovido += (_, offset) =>
            _sim.Parametros = _sim.Parametros with { SensorOffsetXM = offset.X, SensorOffsetZM = offset.Y };
        GraficoNivel.SizeChanged += (_, _) => DibujarGraficos();
        GraficoTiempo.SizeChanged += (_, _) => DibujarGraficos();
        Velocidad_Changed(null, null);
    }

    private static string NombreModelo(string tipo) => tipo switch
    {
        "random_forest" => "Random Forest",
        "gradient_boosting" => "Gradient Boosting",
        _ => "regresión lineal"
    };

    // ---- Bucle: avanza la simulación en cada cuadro --------------------------------------------------------------

    private void Avanzar(double elapsed)
    {
        if (_pausa || _velocidad != 1) _enVivo = false;
        if (_enVivo)
        {
            // En tiempo real se sigue el reloj del equipo, también tras minimizar o suspender. Se avanza por pasos completos del
            // simulador (10 s) y como mucho 1 h por cuadro, para no congelar la ventana al ponerse al día.
            var atraso = Math.Min(3600, (DateTime.Now - _sim.Reloj).TotalSeconds);
            if (atraso >= Simulador.PasoS) _sim.Avanzar(Math.Floor(atraso / Simulador.PasoS) * Simulador.PasoS);
        }
        else if (!_pausa) _sim.Avanzar(elapsed * _velocidad);
        EnviarEstado();
        _acumPanel += elapsed;
        if (_acumPanel >= .12)
        {
            _acumPanel = 0;
            RefrescarPanel();
        }
    }

    private void EnviarEstado()
    {
        var presentes = Enum.GetValues<Componente>().Where(c => !_sim.Presente(c)).Select(c => c.ToString()).ToHashSet();
        var mal = _sim.Conexiones.Where(c => !c.Correcta).Select(c => c.Componente.ToString()).ToHashSet();
        var rebosando = _sim.ReboseL > _ultimoRebose + 1e-6;
        _ultimoRebose = _sim.ReboseL;
        var consumoLh = _sim.ConsumoDiarioL * Simulador.FraccionConsumoHora(_sim.Reloj);
        if (Vista.Escena is { } escena) escena.ConsumoReferenciaLh = Math.Max(.01, _sim.ConsumoDiarioL / 24);
        Vista.Actualizar(new EstadoVisual
        {
            NivelRealM = _sim.NivelRealM,
            DistanciaMedidaM = _sim.DistanciaMedidaM,
            BombaEncendida = _sim.BombaEncendida && _sim.Presente(Componente.Bomba),
            Llenando = _sim.BombaEncendida && _sim.Abastecimiento && _sim.Presente(Componente.Bomba),
            ConsumoLh = _sim.VolumenRealL > .01 ? consumoLh : 0,
            Rebosando = rebosando,
            LedVerde = _sim.LedVerde, LedAmbar = _sim.LedAmbar, LedRojo = _sim.LedRojo,
            BuzzerSonando = _sim.BuzzerSonando,
            ReleActivo = _sim.BombaEncendida && _sim.Presente(Componente.Rele),
            Lcd = _sim.LineasLcd,
            EcoFalso = _sim.EcoFalso, EnZonaCiega = _sim.EnZonaCiega,
            SinLectura = _sim.Alarma == EstadoAlarma.SinLectura,
            Ausentes = presentes, MalConectados = mal,
            Pines = _sim.Conexiones.ToDictionary(c => $"{c.Componente}.{c.Senal}", c => c.PinActual)
        });
    }

    // ---- Panel de indicadores ------------------------------------------------------------------------------------

    private void RefrescarPanel()
    {
        var p = _sim.Parametros;
        var util = Fisica.VolumenUtil(p);
        NivelText.Text = _sim.NivelMedidoM is { } h ? $"{h * 100:F1} cm" : "sin lectura";
        NivelRealText.Text = $"real {_sim.NivelRealM * 100:F1} cm · error {_sim.ErrorMedicionCm:+0.00;-0.00} cm";
        VolumenText.Text = _sim.VolumenMedidoL is { } v ? $"{v:F1} L" : "—";
        VolumenBar.Value = _sim.VolumenMedidoL is { } vv ? Math.Clamp(vv / util * 100, 0, 100) : 0;
        var caudal = Math.Round(_sim.CaudalNetoLmin, 2);
        CaudalText.Text = caudal == 0 ? "0.00 L/min" : $"{caudal:+0.00;-0.00} L/min";
        BombaText.Text = _sim.BombaEncendida ? (_sim.Abastecimiento ? "bomba ON · llenando" : "bomba ON · sin agua en la red") : "bomba OFF";
        AbastText.Text = (_sim.Abastecimiento ? "con abastecimiento" : "sin abastecimiento") + (_sim.ReboseL > 0 ? $" · rebose {_sim.ReboseL:F1} L" : "");
        VolumenPctText.Text = _sim.VolumenMedidoL is { } vp ? $"{Math.Clamp(vp / util * 100, 0, 999):F0} %" : "";
        NivelValorText.Text = $"{_sim.NivelRealM * 100:F1} cm";
        MostrarAlarma();
        MostrarPronostico();
        RelojText.Text = _sim.Reloj.ToString("dddd d MMM · HH:mm", Es) + (_pausa ? " · en pausa" : _enVivo ? " · tiempo real" : $" · simulado {VelocidadText.Text}");

        if (!NivelSlider.FocusState.HasFlag(FocusState.Pointer))
        {
            _sincronizando = true;
            NivelSlider.Value = Math.Round(_sim.NivelRealM * 100, 1);
            _sincronizando = false;
        }
        MostrarAvisos();
        DibujarGraficos();
    }

    // ---- Pronóstico: fecha y hora en que se vaciará el tanque (IA, método simple y real simulado) ------------------

    private void MostrarPronostico()
    {
        // Sin ESP32 (o mal conectado) no hay predicción. Si con el horario de la red el tanque no llega a vaciarse, se muestra
        // la autonomía que calcula la IA: cuándo se vaciaría si dejara de llegar agua. Así siempre hay una fecha.
        var hayPrediccion = _sim.TiempoBaselineH is not null || _sim.Esp32Ok;
        if (!hayPrediccion)
        {
            TMlFecha.Text = "Sin predicción";
            TMlText.Text = "falta el ESP32 o está mal conectado";
            TMlSupuesto.Text = "";
        }
        else if (_sim.TiempoMLH is { } ml)
        {
            (TMlFecha.Text, TMlText.Text) = FechaIa(ml);
            TMlSupuesto.Text = ml <= 0 ? "Solo queda la reserva mínima" : "Contando el agua que llegará de la red";
        }
        else if (_sim.TiempoSinRedH is { } sinRed)
        {
            (TMlFecha.Text, TMlText.Text) = FechaIa(sinRed);
            TMlSupuesto.Text = "Con el agua de ahora, si no llega más";
        }
        else
        {
            TMlFecha.Text = "Más de 30 días";
            TMlText.Text = "casi no se está gastando agua";
            TMlSupuesto.Text = "";
        }

        // Lo que la IA ha aprendido de esta casa, o qué acaba de cambiar la estimación.
        var perfil = _sim.Perfil;
        var horas = (int)Math.Round(perfil.DiasAprendidos * 24);
        TMlGasto.Text = horas == 0 ? "Aún no conoce esta casa: usa una típica" : $"Esta casa gasta unos {Litros(perfil.ConsumoDiarioL)} L al día";
        TMlEstado.Text = _sim.Alarma == EstadoAlarma.Alto ? "Tanque lleno: estimación recalculada"
            : _sim.BombaEncendida && _sim.Abastecimiento && _sim.Presente(Componente.Bomba) ? "Llenándose: el tiempo va subiendo"
            : horas == 0 ? "Empieza a aprender en la primera hora"
            : horas < 48 ? $"Aprendiendo: {horas} h de consumo medido" : $"Aprendido de {horas / 24} días de consumo";
        TRefText.Text = $"● Método simple: {Horas(_sim.TiempoBaselineH)}";
        TIaText.Text = $"● IA: {Horas(_sim.TiempoMLH ?? _sim.TiempoSinRedH)}";
    }

    /// <summary>La IA predice por horas completas: la fecha se cuenta desde el inicio de la hora actual, sin minutos inventados.</summary>
    private (string Falta, string Fecha) FechaIa(double horas)
    {
        if (horas <= 0) return ("Ya se acabó", "");
        var fin = _sim.Reloj.Date.AddHours(_sim.Reloj.Hour + horas);
        var falta = Prediccion.HorasRestantes(_sim.Reloj, horas);
        var texto = falta switch
        {
            < 1 => "En menos de 1 hora",
            1 => "En 1 hora",
            < 24 => $"En {falta} horas",
            _ => $"En {falta / 24} {(falta / 24 == 1 ? "día" : "días")}" + (falta % 24 == 0 ? "" : $" y {falta % 24} h")
        };
        return (texto, fin.ToString("dddd d 'de' MMMM, HH:mm", Es));
    }

    private static string Litros(double l) => l.ToString(l < 100 ? "0.#" : "0", Es);

    /// <summary>Fecha y hora de este equipo, al minuto.</summary>
    private static DateTime Ahora() => DateTime.Now is var n ? new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0) : default;

    private void ReiniciarSimulacion()
    {
        _sim.Reiniciar(Ahora());
        _enVivo = true;
        _ultimoRebose = 0;
    }

    // ---- Alarma: colores de la tarjeta, aviso grande sobre el 3D y sonido del buzzer -----------------------------------

    private void MostrarAlarma()
    {
        var p = _sim.Parametros;
        var (texto, color, icono, titulo, detalle) = _sim.Alarma switch
        {
            EstadoAlarma.Normal => ("Normal", "#3DDC84", "campana", "", ""),
            EstadoAlarma.Bajo => ("Reserva baja", "#FFB020", "alerta", "RESERVA BAJA",
                $"El volumen bajó del {p.UmbralBajo * 100:F0} % del volumen útil · LED ámbar"),
            EstadoAlarma.Critico => ("Crítica", "#FF4D4D", "alerta", "RESERVA CRÍTICA",
                $"El volumen bajó del {p.UmbralCritico * 100:F0} % · LED rojo · el tanque está por vaciarse"),
            EstadoAlarma.Alto when _sim.Sobrellenado => ("Sobrellenado", "#FF4D4D", "alerta", "SOBRELLENADO · RIESGO DE REBOSE",
                $"El nivel pasó h_max + Δh = {(p.HMaxM + p.DeltaHM) * 100:F0} cm · la bomba no cortó"),
            EstadoAlarma.Alto => ("Tanque lleno", "#3B9EFF", "check", "TANQUE LLENO",
                $"Se alcanzó h_max = {p.HMaxM * 100:F0} cm · la bomba cortó (histéresis), sin pitido"),
            _ => ("Sin lectura", "#FF4D4D", "ayuda", "SIN LECTURA DEL SENSOR", "No hay nivel medido: no se pueden evaluar los umbrales")
        };
        var sonando = _sim.BuzzerSonando && !_pausa;
        _alarma.Actualizar(sonando, _sim.Alarma);

        AlarmaText.Text = texto;
        AlarmaDot.Fill = Brocha(color);
        AlarmaIconoDibujo.Nombre = sonando ? (_alarma.Silenciada ? "silencio" : "altavoz") : icono;
        AlarmaIconoDibujo.Color = Brocha(color);
        var normal = _sim.Alarma == EstadoAlarma.Normal;
        AlarmaIcono.Background = Brocha("#2E" + color[1..]);
        AlarmaCard.BorderBrush = normal ? (Brush)Microsoft.UI.Xaml.Application.Current.Resources["LineBrush"] : Brocha("#AA" + color[1..]);
        AlarmaCard.Background = normal ? (Brush)Microsoft.UI.Xaml.Application.Current.Resources["TarjetaBrush"] : Brocha("#33" + color[1..]);

        // "Tanque lleno" es operación normal: se indica en la tarjeta de alarma, sin aviso grande que tape el modelo.
        var lleno = _sim.Alarma == EstadoAlarma.Alto && !_sim.Sobrellenado;
        AlarmaBanner.Visibility = normal || lleno ? Visibility.Collapsed : Visibility.Visible;
        if (normal || lleno) return;
        AlarmaBanner.Background = Brocha("#E6" + (_sim.Alarma == EstadoAlarma.Bajo ? "3A2A08" : color == "#3B9EFF" ? "0E2240" : "3A0E10"));
        AlarmaBanner.BorderBrush = Brocha(color);
        AlarmaBannerIcono.Nombre = icono;
        AlarmaBannerIcono.Color = Brocha(color);
        AlarmaBannerTitulo.Text = titulo;
        AlarmaBannerTitulo.Foreground = Brocha(color);
        AlarmaBannerTexto.Text = detalle + (sonando
            ? (_alarma.Silenciada ? " · buzzer silenciado" : " · buzzer sonando")
            : _sim.Presente(Componente.Buzzer) ? "" : " · sin buzzer: no suena");
        // La crítica y el nivel alto parpadean (como el LED rojo); la reserva baja queda fija.
        var parpadea = (_sim.Alarma == EstadoAlarma.Critico || _sim.Sobrellenado) && !_pausa;
        AlarmaBanner.Opacity = parpadea && DateTime.Now.Millisecond < 450 ? .55 : 1;
    }

    private async void ComoFunciona_Click(object sender, RoutedEventArgs e) => await Guia.MostrarAsync(Content.XamlRoot);

    // ---- Actualizaciones ------------------------------------------------------------------------------------------

    private void MostrarActualizacion()
    {
        VersionText.Text = $"Versión instalada: {_actualizaciones.CurrentVersion}";
        VersionEstadoText.Text = _actualizaciones.StatusText;
        BuscarVersionBoton.IsEnabled = !_actualizaciones.IsChecking;
        ActualizarBoton.Content = _actualizaciones.UpdateActionText;
        ActualizarBoton.Visibility = _actualizaciones.HasUpdate ? Visibility.Visible : Visibility.Collapsed;
        // Mientras se comprueba no se toca el aviso: si el usuario lo cerró, no reaparece hasta la siguiente comprobación.
        if (!_actualizaciones.HasUpdate || _actualizaciones.IsChecking) return;
        AvisoVersion.Severity = InfoBarSeverity.Informational;
        AvisoVersion.Title = $"Versión {_actualizaciones.Release!.Version} disponible";
        AvisoVersion.Message = "";
        AvisoVersionBoton.Visibility = Visibility.Visible;
        AvisoVersion.IsOpen = true;
    }

    private async void BuscarVersion_Click(object sender, RoutedEventArgs e) => await _actualizaciones.CheckAsync(manual: true);

    private async void Actualizar_Click(object sender, RoutedEventArgs e)
    {
        if (!_actualizaciones.HasUpdate) return;
        try { await new UpdateDialog(_actualizaciones) { XamlRoot = Content.XamlRoot, RequestedTheme = ElementTheme.Dark }.ShowAsync(); }
        catch (Exception exception) { ErrorLog.Write("Diálogo de actualización", exception); } // Ya había otro diálogo abierto.
    }

    private void VerCodigo_Click(object sender, RoutedEventArgs e) => Pestanas.SelectedItem = TabCodigo;

    // Barra lateral en pestañas: Simular · Piezas · Código · Ajustes. La de código abre el visor sobre el modelo 3D.
    private void Pestanas_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var item = sender.SelectedItem;
        PanelSimular.Visibility = item == TabSimular ? Visibility.Visible : Visibility.Collapsed;
        PanelComponentes.Visibility = item == TabComponentes ? Visibility.Visible : Visibility.Collapsed;
        PanelCodigo.Visibility = item == TabCodigo ? Visibility.Visible : Visibility.Collapsed;
        PanelAjustes.Visibility = item == TabAjustes ? Visibility.Visible : Visibility.Collapsed;
        Codigo.Visibility = item == TabCodigo ? Visibility.Visible : Visibility.Collapsed;
        PanelScroll.ChangeView(null, 0, null, true);
    }

    private void CodigoArduino_Click(object sender, RoutedEventArgs e) { Codigo.Mostrar(0); Codigo.Visibility = Visibility.Visible; }
    private void CodigoEsp32_Click(object sender, RoutedEventArgs e) { Codigo.Mostrar(1); Codigo.Visibility = Visibility.Visible; }
    private void VolverAl3D_Click(object sender, RoutedEventArgs e) => Pestanas.SelectedItem = TabSimular;

    private void Sonido_Click(object sender, RoutedEventArgs e) => SonidoSwitch.IsOn = !SonidoSwitch.IsOn;

    private void SonidoSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        _alarma.Silenciada = !SonidoSwitch.IsOn;
        SonidoIcon.Glyph = SonidoSwitch.IsOn ? "\uE767" : "\uE74F";
        if (_sim is not null) MostrarAlarma();
    }

    private void ProbarSonido_Click(object sender, RoutedEventArgs e) => _alarma.Probar();

    private static string Horas(double? h) => h switch
    {
        null => "—",
        < 1 => $"{h.Value * 60:F0} min",
        < 72 => $"{h.Value:F1} h",
        _ => $"{h.Value / 24:F1} d"
    };

    private string _avisosMostrados = "";

    private void MostrarAvisos()
    {
        var clave = string.Join("|", _sim.Avisos);
        if (clave == _avisosMostrados) return;
        _avisosMostrados = clave;
        AvisosPanel.Children.Clear();
        foreach (var aviso in _sim.Avisos.Take(5))
        {
            var grave = aviso.Contains("rebos", StringComparison.OrdinalIgnoreCase) || aviso.StartsWith("Sin sensor") || aviso.StartsWith("Sin Arduino");
            AvisosPanel.Children.Add(new InfoBar
            {
                IsOpen = true, IsClosable = false, Message = aviso,
                Severity = grave ? InfoBarSeverity.Error : InfoBarSeverity.Warning
            });
        }
    }

    // ---- Gráficos en vivo (Polyline nativas de WinUI, sin bibliotecas externas) ------------------------------------

    private bool _graficosAbiertos, _graficosAmpliados;

    private void Graficos_Click(object sender, RoutedEventArgs e) { _graficosAbiertos = !_graficosAbiertos; AjustarGraficos(); }
    private void AmpliarGraficos_Click(object sender, RoutedEventArgs e) { _graficosAmpliados = !_graficosAmpliados; AjustarGraficos(); }

    /// <summary>Panel inferior: plegado (solo la barra), abierto o ampliado a media ventana. Plegado, el modelo 3D usa ese espacio.</summary>
    private void AjustarGraficos()
    {
        GraficosContenido.Visibility = AmpliarBoton.Visibility = _graficosAbiertos ? Visibility.Visible : Visibility.Collapsed;
        GraficosContenido.Height = _graficosAmpliados ? Math.Max(170, Content.ActualSize.Y * .5) : 170;
        GraficosFlecha.Glyph = _graficosAbiertos ? "\uE70D" : "\uE70E";
        GraficosAccion.Text = _graficosAbiertos ? "Ocultar" : "Mostrar";
        AmpliarTexto.Text = _graficosAmpliados ? "Reducir" : "Ampliar";
        AmpliarIcono.Glyph = _graficosAmpliados ? "\uE73F" : "\uE740";
    }

    private void DibujarGraficos()
    {
        if (!_graficosAbiertos) return;
        var desde = _sim.Reloj.AddHours(-24);
        var muestras = _sim.Historial.Where(m => m.Reloj >= desde).ToList();
        if (muestras.Count > 400) muestras = muestras.Where((_, i) => i % (muestras.Count / 400 + 1) == 0).ToList();
        var p = _sim.Parametros;

        // Nivel: real (con área), medido, zonas de bomba y franjas/líneas de los umbrales.
        GraficoNivel.Children.Clear();
        var (w, h) = (GraficoNivel.ActualWidth, GraficoNivel.ActualHeight);
        if (w < 10 || h < 30) return;
        const double eje = 14; // espacio inferior para las horas
        var hg = h - eje;
        var maxCm = p.AlturaTanqueM * 100;
        double X(DateTime t) => (t - desde).TotalHours / 24 * w;
        double Y(double cm) => hg - Math.Clamp(cm / maxCm, 0, 1.05) * hg;
        Cuadricula(GraficoNivel, w, hg, desde);
        var y25 = Y(p.HMaxM * p.UmbralBajo * 100);
        var y10 = Y(p.HMaxM * p.UmbralCritico * 100);
        GraficoNivel.Children.Add(Rect(0, y25, w, Math.Max(0, y10 - y25), "#14FFB020"));
        GraficoNivel.Children.Add(Rect(0, y10, w, Math.Max(0, hg - y10), "#18FF4D4D"));
        Linea(GraficoNivel, 0, Y(p.HMaxM * 100), w, Y(p.HMaxM * 100), "#AAFF4D4D", "h_max");
        Linea(GraficoNivel, 0, y25, w, y25, "#AAFFB020", $"{p.UmbralBajo * 100:F0} %");
        Linea(GraficoNivel, 0, y10, w, y10, "#AAFF4D4D", $"{p.UmbralCritico * 100:F0} %");
        for (var i = 1; i < muestras.Count; i++)
            if (muestras[i].Bomba)
                GraficoNivel.Children.Add(Rect(X(muestras[i - 1].Reloj), 0, Math.Max(1, X(muestras[i].Reloj) - X(muestras[i - 1].Reloj)), hg, "#223DDC84"));
        var real = muestras.Select(m => (X(m.Reloj), (double?)Y(m.NivelRealM * 100))).ToList();
        GraficoNivel.Children.Add(Area(real, hg, "#3B9EFF"));
        GraficoNivel.Children.Add(Serie(muestras.Select(m => (X(m.Reloj), m.NivelMedidoM is { } nm ? Y(nm * 100) : (double?)null)), "#B0E6E6E6", 1.2));
        GraficoNivel.Children.Add(Serie(real, "#3B9EFF", 2.4));
        Punto(GraficoNivel, real, "#3B9EFF");

        // Tiempo al vaciado: baseline vs ML.
        GraficoTiempo.Children.Clear();
        (w, h) = (GraficoTiempo.ActualWidth, GraficoTiempo.ActualHeight);
        if (w < 10 || h < 30) return;
        hg = h - eje;
        var valores = muestras.SelectMany(m => new[] { m.TiempoBaselineH, m.TiempoMLH ?? m.TiempoSinRedH }).OfType<double>().ToList();
        var maxH = valores.Count > 0 ? Math.Clamp(valores.Max() * 1.1, 6, 200) : 48;
        double Yt(double horas) => hg - Math.Clamp(horas / maxH, 0, 1) * hg;
        Cuadricula(GraficoTiempo, w, hg, desde);
        Texto(GraficoTiempo, 4, 2, $"{maxH:F0} h");
        Texto(GraficoTiempo, 4, hg / 2 + 2, $"{maxH / 2:F0} h");
        var baseline = muestras.Select(m => (X(m.Reloj), m.TiempoBaselineH is { } b ? Yt(b) : (double?)null)).ToList();
        var ml = muestras.Select(m => (X(m.Reloj), (m.TiempoMLH ?? m.TiempoSinRedH) is { } t ? Yt(t) : (double?)null)).ToList();
        GraficoTiempo.Children.Add(Area(ml, hg, "#B07CFF"));
        GraficoTiempo.Children.Add(Serie(baseline, "#FFB020", 1.8));
        GraficoTiempo.Children.Add(Serie(ml, "#B07CFF", 2.4));
        Punto(GraficoTiempo, baseline, "#FFB020");
        Punto(GraficoTiempo, ml, "#B07CFF");
    }

    /// <summary>Líneas guía horizontales y marcas de hora cada 6 h (−24 h … ahora).</summary>
    private static void Cuadricula(Canvas canvas, double w, double hg, DateTime desde)
    {
        for (var k = 1; k <= 3; k++)
            canvas.Children.Add(new Line { X1 = 0, X2 = w, Y1 = hg * k / 4, Y2 = hg * k / 4, Stroke = Brocha("#14FFFFFF"), StrokeThickness = 1 });
        canvas.Children.Add(new Line { X1 = 0, X2 = w, Y1 = hg, Y2 = hg, Stroke = Brocha("#33FFFFFF"), StrokeThickness = 1 });
        for (var k = 0; k <= 4; k++)
        {
            var x = w * k / 4;
            if (k is > 0 and < 4)
                canvas.Children.Add(new Line { X1 = x, X2 = x, Y1 = 0, Y2 = hg, Stroke = Brocha("#0FFFFFFF"), StrokeThickness = 1 });
            var etiqueta = k == 4 ? "ahora" : $"{desde.AddHours(6 * k):HH}:00";
            Texto(canvas, Math.Clamp(x - (k == 4 ? 30 : 14), 0, w - 30), hg + 1, etiqueta);
        }
    }

    /// <summary>Área bajo la curva con degradado vertical (color translúcido arriba, transparente abajo).</summary>
    private static Polygon Area(List<(double X, double? Y)> puntos, double hg, string color)
    {
        var v = Convert.ToUInt32(color.TrimStart('#'), 16);
        var (r, g, b) = ((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        var degradado = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(0, 1) };
        degradado.GradientStops.Add(new GradientStop { Color = Color.FromArgb(90, r, g, b), Offset = 0 });
        degradado.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, r, g, b), Offset = 1 });
        var area = new Polygon { Fill = degradado };
        var validos = puntos.Where(q => q.Y is not null).ToList();
        if (validos.Count < 2) return area;
        area.Points.Add(new Windows.Foundation.Point(validos[0].X, hg));
        foreach (var (x, y) in validos) area.Points.Add(new Windows.Foundation.Point(x, y!.Value));
        area.Points.Add(new Windows.Foundation.Point(validos[^1].X, hg));
        return area;
    }

    /// <summary>Punto brillante en el último valor de la serie.</summary>
    private static void Punto(Canvas canvas, List<(double X, double? Y)> puntos, string color)
    {
        var ultimo = puntos.LastOrDefault(q => q.Y is not null);
        if (ultimo.Y is not { } y) return;
        var halo = new Ellipse { Width = 14, Height = 14, Fill = Brocha("#40" + color[1..]) };
        var punto = new Ellipse { Width = 7, Height = 7, Fill = Brocha(color), Stroke = Brocha("#FFFFFF"), StrokeThickness = 1 };
        Canvas.SetLeft(halo, ultimo.X - 7); Canvas.SetTop(halo, y - 7);
        Canvas.SetLeft(punto, ultimo.X - 3.5); Canvas.SetTop(punto, y - 3.5);
        canvas.Children.Add(halo);
        canvas.Children.Add(punto);
    }

    private static Polyline Serie(IEnumerable<(double X, double? Y)> puntos, string color, double grosor)
    {
        var linea = new Polyline { Stroke = Brocha(color), StrokeThickness = grosor, StrokeLineJoin = PenLineJoin.Round };
        foreach (var (x, y) in puntos) if (y is { } yy) linea.Points.Add(new Windows.Foundation.Point(x, yy));
        return linea;
    }

    private static void Linea(Canvas canvas, double x1, double y1, double x2, double y2, string color, string etiqueta)
    {
        canvas.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = Brocha(color), StrokeThickness = 1, StrokeDashArray = [4, 3] });
        Texto(canvas, x2 - 40, y1 - 15, etiqueta);
    }

    private static void Texto(Canvas canvas, double x, double y, string texto)
    {
        var t = new TextBlock { Text = texto, FontSize = 10, Opacity = .7 };
        Canvas.SetLeft(t, x);
        Canvas.SetTop(t, y);
        canvas.Children.Add(t);
    }

    private static Rectangle Rect(double x, double y, double w, double h, string color)
    {
        var r = new Rectangle { Width = w, Height = h, Fill = Brocha(color) };
        Canvas.SetLeft(r, x);
        Canvas.SetTop(r, y);
        return r;
    }

    private static SolidColorBrush Brocha(string hex)
    {
        var v = Convert.ToUInt32(hex.TrimStart('#'), 16);
        return hex.Length == 9
            ? new SolidColorBrush(Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v))
            : new SolidColorBrush(Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v));
    }

    // ---- Barra lateral -------------------------------------------------------------------------------------------

    private void ConstruirBarraLateral()
    {
        _sincronizando = true;
        foreach (var e in Escenarios.Predefinidos) EscenarioCombo.Items.Add(e.Nombre);
        EscenarioCombo.SelectedIndex = 0;
        foreach (var h in TipoHogar.Todos) HogarCombo.Items.Add($"{h.Nombre} · {h.MinL:F0} a {h.MaxL:F0} L al día");
        _sincronizando = false;

        foreach (var c in Enum.GetValues<Componente>())
        {
            // Fila: icono de color · nombre · interruptor (el nombre se atenúa y tacha cuando se quita).
            var fila = new Grid { ColumnSpacing = 10, Padding = new Thickness(6, 2, 0, 2), CornerRadius = new CornerRadius(8) };
            fila.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            fila.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fila.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var (trazo, tono) = IconoDe(c);
            var icono = new Icono(trazo, Brocha(tono), 18) { VerticalAlignment = VerticalAlignment.Center };
            var nombre = new TextBlock { Text = Descripciones.Nombre(c), VerticalAlignment = VerticalAlignment.Center };
            var interruptor = new ToggleSwitch { IsOn = true, OnContent = "", OffContent = "", MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(nombre, 1);
            Grid.SetColumn(interruptor, 2);
            fila.Children.Add(icono);
            fila.Children.Add(nombre);
            fila.Children.Add(interruptor);
            interruptor.Toggled += (_, _) =>
            {
                EstiloComponente(c);
                if (_sincronizando) return;
                if (interruptor.IsOn) _sim.Agregar(c); else _sim.Quitar(c);
                MostrarSeleccion();
            };
            _interruptores[c] = interruptor;
            _nombresComponente[c] = nombre;
            ComponentesPanel.Children.Add(fila);
        }

        foreach (var r in InfoResistencia.Todas) ResistenciasPanel.Children.Add(FilaResistencia(r));

        foreach (var conexion in _sim.Conexiones)
        {
            var combo = new ComboBox { Header = $"{Descripciones.Nombre(conexion.Componente)} · {conexion.Senal} (correcto: {conexion.PinCorrecto})", HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var pin in Simulador.Pines) combo.Items.Add(pin);
            combo.SelectedItem = conexion.PinActual;
            var (comp, senal) = (conexion.Componente, conexion.Senal);
            combo.SelectionChanged += (_, _) =>
            {
                if (_sincronizando || combo.SelectedItem is not string pin) return;
                _sim.Conectar(comp, senal, pin);
                MarcarPin(combo, pin == conexion.PinCorrecto);
            };
            _pines[(comp, senal)] = combo;
            ConexionesPanel.Children.Add(combo);
        }

        PresetCombo.Items.Add("Laboratorio (cilindro de ~27 L)");
        PresetCombo.Items.Add("Vivienda (tanque de ~1000 L)");
        _forma = new ComboBox { Header = "Forma", HorizontalAlignment = HorizontalAlignment.Stretch };
        _forma.Items.Add("Cilíndrico");
        _forma.Items.Add("Prismático");
        ParametrosPanel.Children.Add(_forma);
        foreach (var (clave, etiqueta, min, max) in new (string, string, double, double)[]
        {
            ("RadioM", "Radio r (m)", .05, 3), ("LargoM", "Largo L (m, prismático)", .05, 5), ("AnchoM", "Ancho A (m, prismático)", .05, 5),
            ("AlturaTanqueM", "Altura del tanque (m)", .1, 10), ("HsM", "Altura del sensor Hs (m)", .1, 12), ("HMaxM", "Nivel máximo h_max (m)", .05, 10),
            ("DeltaHM", "Histéresis Δh (m)", .005, 2), ("UmbralBajo", "Umbral reserva baja (fracción)", .01, .9), ("UmbralCritico", "Umbral crítico (fracción)", .01, .9),
            ("Alfa", "α del filtro EMA (ec. 3)", .01, 1), ("VMinFraccion", "V_min (fracción del volumen útil)", 0, .9), ("CaudalBombaLh", "Caudal de la bomba (L/h)", 1, 20000)
        })
        {
            var caja = new NumberBox { Header = etiqueta, Minimum = min, Maximum = max, SmallChange = .01, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
            _parametros[clave] = caja;
            ParametrosPanel.Children.Add(caja);
        }
        _sincronizando = true;
        PresetCombo.SelectedIndex = 0;
        _sincronizando = false;
        MostrarParametros(_sim.Parametros);
        SincronizarCondiciones();
    }

    private static (string, string) IconoDe(Componente c) => c switch
    {
        Componente.Arduino => ("chip", "#3B9EFF"),
        Componente.Esp32 => ("wifi", "#36D1DC"),
        Componente.SensorUltrasonico => ("sensor", "#36D1DC"),
        Componente.Ds18b20 => ("termometro", "#FF8A65"),
        Componente.Rele => ("rele", "#B0BEC5"),
        Componente.Bomba => ("bomba", "#3B9EFF"),
        Componente.Buzzer => ("altavoz", "#FFB020"),
        Componente.LedVerde => ("led", "#3DDC84"),
        Componente.LedAmbar => ("led", "#FFB020"),
        Componente.LedRojo => ("led", "#FF4D4D"),
        _ => ("lcd", "#9CCC65")
    };

    private void EstiloComponente(Componente c)
    {
        if (!_nombresComponente.TryGetValue(c, out var nombre)) return;
        var on = _interruptores[c].IsOn;
        nombre.Opacity = on ? 1 : .45;
        nombre.TextDecorations = on ? Windows.UI.Text.TextDecorations.None : Windows.UI.Text.TextDecorations.Strikethrough;
        var presentes = _interruptores.Values.Count(s => s.IsOn);
        ComponentesConteo.Text = $"{presentes} de {_interruptores.Count} conectados";
    }

    private static void MarcarPin(ComboBox combo, bool correcto)
    {
        combo.BorderBrush = correcto ? null : new SolidColorBrush(Color.FromArgb(255, 255, 77, 77));
        combo.BorderThickness = new Thickness(correcto ? 1 : 2);
    }

    private void SincronizarCondiciones()
    {
        _sincronizando = true;
        var e = _sim.Escenario;
        EscenarioDescripcion.Text = e.Descripcion + " Los consumos son supuestos sintéticos, escalados a la capacidad de este tanque.";
        ConsumoBox.Value = Math.Round(_sim.ConsumoDiarioL, 2);
        SincronizarHogar();
        TemperaturaSlider.Value = _sim.TemperaturaAireC;
        RuidoSlider.Value = _sim.RuidoSensorCm;
        var (ini, fin) = VentanaDe(e.Horario);
        AbastInicioBox.Value = ini;
        AbastFinBox.Value = fin;
        NivelSlider.Maximum = Math.Round(_sim.Parametros.AlturaTanqueM * 100, 1);
        foreach (var (c, s) in _interruptores) { s.IsOn = _sim.Presente(c); EstiloComponente(c); }
        foreach (var conexion in _sim.Conexiones)
        {
            if (!_pines.TryGetValue((conexion.Componente, conexion.Senal), out var combo)) continue;
            combo.SelectedItem = conexion.PinActual;
            MarcarPin(combo, conexion.Correcta);
        }
        _sincronizando = false;
    }

    /// <summary>Primera ventana de servicio de un día laboral (para mostrarla en la barra lateral).</summary>
    private static (double, double) VentanaDe(HorarioAbastecimiento horario)
    {
        var dia = new DateTime(2026, 9, 7);
        double? ini = null, fin = null;
        for (var m = 0; m < 24 * 60; m += 15)
        {
            var hay = horario.SinCortes().HayServicio(dia.AddMinutes(m));
            if (hay && ini is null) ini = m / 60.0;
            if (!hay && ini is not null && fin is null) fin = m / 60.0;
        }
        return (ini ?? 0, fin ?? (ini is null ? 0 : 24));
    }

    private void MostrarParametros(ParametrosTanque p)
    {
        _forma.SelectedIndex = p.Forma == FormaTanque.Cilindrico ? 0 : 1;
        foreach (var (clave, caja) in _parametros)
            caja.Value = (double)typeof(ParametrosTanque).GetProperty(clave)!.GetValue(p)!;
    }

    private ParametrosTanque LeerParametros()
    {
        var p = _sim.Parametros with { Forma = _forma.SelectedIndex == 1 ? FormaTanque.Prismatico : FormaTanque.Cilindrico };
        double V(string clave) => double.IsNaN(_parametros[clave].Value) ? (double)typeof(ParametrosTanque).GetProperty(clave)!.GetValue(p)! : _parametros[clave].Value;
        return p with
        {
            RadioM = V("RadioM"), LargoM = V("LargoM"), AnchoM = V("AnchoM"), AlturaTanqueM = V("AlturaTanqueM"), HsM = V("HsM"),
            HMaxM = Math.Min(V("HMaxM"), V("AlturaTanqueM")), DeltaHM = V("DeltaHM"), UmbralBajo = V("UmbralBajo"), UmbralCritico = V("UmbralCritico"),
            Alfa = V("Alfa"), VMinFraccion = V("VMinFraccion"), CaudalBombaLh = V("CaudalBombaLh"), SensorOffsetXM = 0, SensorOffsetZM = 0
        };
    }

    private void AplicarParametros(ParametrosTanque p)
    {
        _sim.Parametros = p;
        // El consumo del escenario se vuelve a escalar a la nueva capacidad.
        _sim.Escenario = _sim.Escenario;
        Vista.CambiarGeometria(Geometria(p));
        if (Vista.Escena is { } escena) escena.OffsetSensor = new Vector2((float)p.SensorOffsetXM, (float)p.SensorOffsetZM);
        MostrarParametros(p);
        SincronizarCondiciones();
    }

    public static GeometriaPrototipo Geometria(ParametrosTanque p) => new(
        p.Forma == FormaTanque.Cilindrico, p.RadioM, p.LargoM, p.AnchoM, p.AlturaTanqueM, p.HsM, p.HMaxM,
        p.UmbralBajo, p.UmbralCritico, p.AnguloHazGrados, p.AnguloEcoParedGrados);

    // ---- Selección de componentes --------------------------------------------------------------------------------

    private (string, string?) Describir(string componente)
    {
        if (InfoResistencia.Buscar(componente) is { } r) return (r.Titulo, r.Funcion);
        if (Enum.TryParse<Componente>(componente, out var c))
            return (Descripciones.Nombre(c) + (_sim.Presente(c) ? "" : " · quitado"), _sim.Presente(c) ? Descripciones.Funcion(c) : "Clic para ver cómo volver a agregarlo.");
        return componente == "Agua"
            ? ("Agua", $"Nivel real {_sim.NivelRealM * 100:F1} cm · arrástrala para subir o bajar el nivel")
            : ("Tanque", "Depósito de prueba de acrílico · arrástralo para moverlo");
    }

    private void Seleccionar(string componente)
    {
        _seleccion = componente;
        if (Enum.TryParse<Componente>(componente, out _) || InfoResistencia.Buscar(componente) is not null) Pestanas.SelectedItem = TabComponentes; // la ficha de la pieza está en «Piezas»
        MostrarSeleccion();
    }

    /// <summary>Fila de la lista de resistencias: sus bandas de color, el valor y dónde va. Al pulsarla se resalta en el 3D.</summary>
    private Button FilaResistencia(InfoResistencia r)
    {
        var bandas = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        foreach (var color in r.Colores) bandas.Children.Add(new Border { Width = 4, Height = 14, Background = new SolidColorBrush(color) });
        var cuerpo = new Border { Background = Brocha("#D6BA80"), CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 0, 6, 0), Height = 14, Child = bandas, VerticalAlignment = VerticalAlignment.Center };
        var fila = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        fila.Children.Add(cuerpo);
        fila.Children.Add(new TextBlock { Text = r.Valor, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, MinWidth = 48 });
        fila.Children.Add(new TextBlock { Text = r.Lugar, Opacity = .8 });
        var boton = new Button { Content = fila, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0), Padding = new Thickness(6, 6, 6, 6) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(boton, r.Titulo);
        boton.Click += (_, _) =>
        {
            Vista.Seleccionado = r.Id;
            Seleccionar(r.Id);
            PanelScroll.ChangeView(null, 0, null);
        };
        return boton;
    }

    private void MostrarSeleccion()
    {
        if (InfoResistencia.Buscar(_seleccion) is { } r)
        {
            SeleccionCard.Visibility = Visibility.Visible;
            SeleccionTitulo.Text = r.Titulo;
            SeleccionDetalle.Text = $"Valor: {r.Valor} (±5 %)\nColores: {r.Bandas}\n\n{r.Funcion}\n\nSi falta: {r.SiFalta}";
            SeleccionBoton.Visibility = Visibility.Collapsed;
            return;
        }
        if (_seleccion is null || !Enum.TryParse<Componente>(_seleccion, out var c))
        {
            SeleccionCard.Visibility = _seleccion is null ? Visibility.Collapsed : Visibility.Visible;
            if (_seleccion is not null)
            {
                var (t, d) = Describir(_seleccion);
                SeleccionTitulo.Text = t;
                SeleccionDetalle.Text = d ?? "";
                SeleccionBoton.Visibility = Visibility.Collapsed;
            }
            return;
        }
        SeleccionCard.Visibility = Visibility.Visible;
        SeleccionBoton.Visibility = Visibility.Visible;
        var presente = _sim.Presente(c);
        SeleccionTitulo.Text = Descripciones.Nombre(c);
        SeleccionDetalle.Text = Descripciones.Funcion(c) + "\n\nSi falta: " + Descripciones.SiFalta(c);
        SeleccionBoton.Content = presente ? "Quitar del circuito" : "Volver a agregar";
        _sincronizando = true;
        _interruptores[c].IsOn = presente;
        _sincronizando = false;
    }

    private void SeleccionBoton_Click(object sender, RoutedEventArgs e)
    {
        if (_seleccion is null || !Enum.TryParse<Componente>(_seleccion, out var c)) return;
        if (_sim.Presente(c)) _sim.Quitar(c); else _sim.Agregar(c);
        MostrarSeleccion();
    }

    // ---- Eventos de la barra lateral -----------------------------------------------------------------------------

    private void Pausa_Click(object sender, RoutedEventArgs e)
    {
        _pausa = !_pausa;
        PausaIcon.Glyph = _pausa ? "\uE768" : "\uE769";
        MostrarAlarma();
    }

    private void Velocidad_Changed(object? sender, RangeBaseValueChangedEventArgs? e)
    {
        if (VelocidadText is null) return;
        // Escala logarítmica de 1× a 3600× (una hora simulada por segundo).
        _velocidad = Math.Round(Math.Pow(3600, VelocidadSlider.Value / 100));
        VelocidadText.Text = $"{_velocidad:F0}×";
    }

    private void Escenario_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_sim is null || _sincronizando || EscenarioCombo.SelectedIndex < 0) return;
        _sim.Escenario = Escenarios.Predefinidos[EscenarioCombo.SelectedIndex];
        SincronizarCondiciones();
    }

    private void Reiniciar_Click(object sender, RoutedEventArgs e)
    {
        _sim.Escenario = Escenarios.Predefinidos[Math.Max(0, EscenarioCombo.SelectedIndex)];
        ReiniciarSimulacion();
        if (Vista.Escena is { } escena) escena.OffsetSensor = new Vector2((float)_sim.Parametros.SensorOffsetXM, (float)_sim.Parametros.SensorOffsetZM);
        SincronizarCondiciones();
        MostrarSeleccion();
    }

    private void Nivel_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_sim is null || _sincronizando) return;
        _sim.FijarNivel(e.NewValue / 100);
    }

    private void Condiciones_Changed(object sender, object e)
    {
        if (_sim is null || _sincronizando) return;
        if (!double.IsNaN(ConsumoBox.Value) && Math.Abs(ConsumoBox.Value - _sim.ConsumoDiarioL) > .01)
        {
            _sim.ConsumoDiarioL = ConsumoBox.Value;
            SincronizarHogar();
        }
        _sim.TemperaturaAireC = TemperaturaSlider.Value;
        _sim.RuidoSensorCm = RuidoSlider.Value;
    }

    // ---- Tipo de casa: litros al día de una casa real; el simulador los escala a este tanque ---------------------------

    private void Hogar_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_sim is null || _sincronizando || HogarCombo.SelectedIndex < 0) return;
        FijarHogar(TipoHogar.Todos[HogarCombo.SelectedIndex].TipicoL);
    }

    private void HogarLitros_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_sim is null || _sincronizando) return;
        FijarHogar(e.NewValue);
    }

    private void FijarHogar(double litrosDia)
    {
        _sim.FactorHogar = litrosDia / _sim.Escenario.ConsumoDiarioL;
        SincronizarHogar(HogarCombo.SelectedIndex);
        var antes = _sincronizando;
        _sincronizando = true;
        ConsumoBox.Value = Math.Round(_sim.ConsumoDiarioL, 2);
        _sincronizando = antes;
    }

    /// <param name="tipo">Tipo elegido por el usuario; si es null se deduce del consumo.</param>
    private void SincronizarHogar(int? tipo = null)
    {
        var antes = _sincronizando;
        _sincronizando = true;
        var litros = _sim.FactorHogar * _sim.Escenario.ConsumoDiarioL;
        var i = tipo ?? TipoHogar.IndiceDe(litros);
        var h = TipoHogar.Todos[i];
        HogarCombo.SelectedIndex = i;
        // Primero se abre el rango: si no, el deslizador recortaría el valor al rango anterior.
        HogarSlider.Minimum = 0;
        HogarSlider.Maximum = h.MaxL;
        HogarSlider.Minimum = h.MinL;
        HogarSlider.Value = Math.Clamp(litros, h.MinL, h.MaxL);
        HogarLitrosText.Text = $"{litros:F0} L al día";
        HogarText.Text = (Math.Abs(_sim.EscalaCapacidad - 1) < .02 ? "" : $"En este tanque a escala equivale a {Litros(_sim.ConsumoDiarioL)} L al día. ") +
            "La IA no recibe este dato: lo aprende midiendo el tanque. Rangos supuestos para la simulación.";
        _sincronizando = antes;
    }

    private void Horario_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_sim is null || _sincronizando || double.IsNaN(AbastInicioBox.Value) || double.IsNaN(AbastFinBox.Value)) return;
        var (consumo, temp, ruido) = (_sim.ConsumoDiarioL, _sim.TemperaturaAireC, _sim.RuidoSensorCm);
        _sim.Escenario = _sim.Escenario with { Horario = HorarioAbastecimiento.Diario(AbastInicioBox.Value, AbastFinBox.Value), HorasSinServicioDesdeInicio = 0 };
        (_sim.ConsumoDiarioL, _sim.TemperaturaAireC, _sim.RuidoSensorCm) = (consumo, temp, ruido);
    }

    private void Preset_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_sim is null || _sincronizando) return;
        AplicarParametros(PresetCombo.SelectedIndex == 1 ? Preajustes.Vivienda : Preajustes.Laboratorio);
        ReiniciarSimulacion();
        SincronizarCondiciones();
    }

    private void AplicarParametros_Click(object sender, RoutedEventArgs e) => AplicarParametros(LeerParametros());

    private void VistaFrontal_Click(object sender, RoutedEventArgs e) => Vista.MostrarVista(VistaPredefinida.Frontal);
    private void VistaSuperior_Click(object sender, RoutedEventArgs e) => Vista.MostrarVista(VistaPredefinida.Superior);
    private void VistaCorte_Click(object sender, RoutedEventArgs e) => Vista.MostrarVista(VistaPredefinida.Corte);
    private void VistaCircuito_Click(object sender, RoutedEventArgs e) => Vista.MostrarVista(VistaPredefinida.Circuito);
}


