using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using AguaTanques.Rendering;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using SharpGen.Runtime;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace AguaTanques.Desktop.Vista3D;

/// <summary>
/// Prototipo en 3D (adaptado de la vista del mando): se gira arrastrando el fondo, se acerca con la rueda, cada
/// componente se elige con un clic y el tanque, el sensor, la caja del circuito, la bomba y el agua se arrastran.
/// Se dibuja en cada cuadro (~60 fps) porque el agua y el haz del sensor siempre se mueven.
/// </summary>
public sealed partial class VistaTanque3D : UserControl
{
    private const int MaxRecoveries = 3;

    private readonly SwapChainPanel _panel = new();
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Grid _root = new() { Background = new SolidColorBrush(Colors.Transparent) };
    private readonly Etiqueta3D _selectedCallout = new(Color.FromArgb(255, 72, 166, 255));
    private readonly Etiqueta3D _hoverCallout = new(Color.FromArgb(255, 150, 156, 168));
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly UISettings _settings = new();

    private EscenaTanque? _scene;
    private RenderizadorTanque? _renderer;
    private Point _dragStart, _dragLast;
    private bool _dragging, _dragMoved, _running, _loading, _resized = true, _rightDrag, _panDrag;
    private string? _arrastrando;
    private Vector2 _agarre;
    private int _recoveries;
    private TimeSpan _lastFrame;

    public VistaTanque3D()
    {
        _hoverCallout.AddTo(_overlay);
        _selectedCallout.AddTo(_overlay);
        _root.Children.Add(_panel);
        _root.Children.Add(_overlay);
        Content = _root;
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        AutomationProperties.SetName(this, "Prototipo en 3D. Flechas para girar, más y menos para acercar, Inicio para la vista frontal.");

        Loaded += async (_, _) => await LoadAsync();
        Unloaded += (_, _) => Stop();
        SizeChanged += (_, e) =>
        {
            _root.Clip = new RectangleGeometry { Rect = new Rect(new Point(), e.NewSize) };
            _resized = true;
        };
        _panel.CompositionScaleChanged += (_, _) => _resized = true;
    }

    /// <summary>Se pulsó un componente (o "Tanque" / "Agua").</summary>
    public event EventHandler<string>? ComponenteClic;
    /// <summary>El usuario arrastró la superficie del agua: nuevo nivel en metros.</summary>
    public event EventHandler<double>? NivelArrastrado;
    /// <summary>El usuario movió el sensor sobre la tapa: nueva posición respecto al eje (X, Z) en metros.</summary>
    public event EventHandler<Vector2>? SensorMovido;
    /// <summary>Se dibuja cada cuadro: la ventana aprovecha para avanzar la simulación (paso fijo, separado del dibujo).</summary>
    public event EventHandler<double>? Cuadro;

    public EscenaTanque? Escena => _scene;
    public string? Seleccionado { get => _scene?.Selected; set { if (_scene is not null) _scene.Selected = value; } }

    /// <summary>Texto de cada componente para la etiqueta flotante.</summary>
    public Func<string, (string Titulo, string? Detalle)>? Describir { get; set; }

    public void Actualizar(EstadoVisual estado) => _scene?.Actualizar(estado);

    public void CambiarGeometria(GeometriaPrototipo geometria) => _scene?.CambiarGeometria(geometria);

    public void MostrarVista(VistaPredefinida vista) => _scene?.ShowView(vista);

    public bool Corte { get => _scene?.Corte ?? false; set { if (_scene is not null) _scene.Corte = value; } }

    // ---- Preparación ---------------------------------------------------------------------------------------------

    private async Task LoadAsync()
    {
        if (_renderer is not null) { _resized = true; Wake(); return; }
        if (_loading) return;
        _loading = true;
        try
        {
            var first = _scene is null;
            var scene = _scene ?? await Task.Run(() => EscenaTanque.Crear());
            var renderer = await Task.Run(() => new RenderizadorTanque(scene));
            Attach(renderer.CreateSwapChain(1, 1));
            (_scene, _renderer, _resized) = (scene, renderer, true);
            if (first && _settings.AnimationsEnabled) scene.BeginEntrance();
            Listo?.Invoke(this, EventArgs.Empty);
            Wake();
        }
        catch (Exception exception)
        {
            ErrorLog.Write("Vista 3D", exception);
            ShowFailure();
        }
        finally { _loading = false; }
    }

    /// <summary>La escena ya existe (se puede configurar con los parámetros del simulador).</summary>
    public event EventHandler? Listo;

    /// <summary>Asocia la superficie de dibujo al panel mediante su interfaz nativa (igual que en el proyecto del mando).</summary>
    private unsafe void Attach(nint swapChain)
    {
        var id = new Guid("63aad0b8-7c24-40ff-85a8-640d944cc325"); // ISwapChainPanelNative de WinUI 3
        var panel = ((WinRT.IWinRTObject)_panel).NativeObject.ThisPtr;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(panel, in id, out var native));
        try
        {
            var setSwapChain = (delegate* unmanaged[Stdcall]<nint, nint, int>)(*(void***)native)[3];
            Marshal.ThrowExceptionForHR(setSwapChain(native, swapChain));
        }
        finally { Marshal.Release(native); }
    }

    /// <summary>Si la tarjeta gráfica se reinicia, se vuelve a crear todo.</summary>
    private async void Recover()
    {
        Stop();
        Attach(0);
        _renderer?.Dispose();
        _renderer = null;
        if (++_recoveries > MaxRecoveries) { ShowFailure(); return; }
        await Task.Delay(400);
        await LoadAsync();
    }

    private void ShowFailure()
    {
        _hoverCallout.Hide();
        _selectedCallout.Hide();
        _root.Children.Add(new TextBlock
        {
            Text = "No se pudo mostrar el prototipo en 3D. La simulación y los controles de la barra lateral siguen funcionando.",
            Foreground = new SolidColorBrush(Color.FromArgb(255, 170, 174, 182)), FontSize = 13, TextWrapping = TextWrapping.Wrap,
            MaxWidth = 360, TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        });
    }

    // ---- Bucle de dibujo -----------------------------------------------------------------------------------------

    private void Wake()
    {
        if (_running || _renderer is null || !IsLoaded) return;
        _running = true;
        _lastFrame = _clock.Elapsed;
        CompositionTarget.Rendering += OnFrame;
    }

    private void Stop()
    {
        if (!_running) return;
        _running = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, object e)
    {
        var now = _clock.Elapsed;
        var elapsed = Math.Min((now - _lastFrame).TotalSeconds, .1);
        _lastFrame = now;
        if (_scene is null || _renderer is null) { Stop(); return; }
        Cuadro?.Invoke(this, elapsed);
        if (ActualWidth < 1 || ActualHeight < 1) return;

        _scene.Animated = _settings.AnimationsEnabled;
        _scene.Resize(ActualWidth, ActualHeight);
        _scene.Advance(elapsed);
        try
        {
            if (_resized)
            {
                _resized = false;
                var (x, y) = (_panel.CompositionScaleX, _panel.CompositionScaleY);
                _renderer.Resize((int)Math.Ceiling(ActualWidth * x), (int)Math.Ceiling(ActualHeight * y), x, y);
            }
            _renderer.Present();
        }
        catch (SharpGenException exception)
        {
            ErrorLog.Write("Dibujo 3D", exception);
            Recover();
            return;
        }

        PlaceCallout(_selectedCallout, _scene.Selected);
        var hovered = _scene.Hovered;
        PlaceCallout(_hoverCallout, hovered == _scene.Selected ? null : hovered);
    }

    private void PlaceCallout(Etiqueta3D callout, string? componente)
    {
        if (componente is null || _arrastrando is not null || _scene!.Locate(componente) is not { } place || Describir is null) { callout.Hide(); return; }
        var (titulo, detalle) = Describir(componente);
        callout.Show(new Point(place.X, place.Y), new Size(ActualWidth, ActualHeight), _scene.PixelsPerUnit * .3, titulo, detalle, 1);
    }

    // ---- Interacción ---------------------------------------------------------------------------------------------

    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        var left = point.Properties.IsLeftButtonPressed;
        var middle = point.Properties.IsMiddleButtonPressed;
        if (!left && !middle && !point.Properties.IsRightButtonPressed) return;
        Focus(FocusState.Pointer);
        e.Handled = true;
        _dragMoved = false;
        _rightDrag = !left;
        _panDrag = !left; // clic derecho o botón central = desplazarse (paneo) sin girar ni acercar
        _dragStart = _dragLast = point.Position;
        _dragging = CapturePointer(e.Pointer);
        _arrastrando = null;
        if (left && _scene is not null)
        {
            // Si se pulsa sobre una pieza que se puede mover, el arrastre la mueve en vez de girar la cámara.
            var grupo = EscenaTanque.GrupoDe(_scene.ComponenteEn(point.Position.X, point.Position.Y));
            if (grupo is not null)
            {
                _arrastrando = grupo;
                _agarre = grupo switch
                {
                    "SensorUltrasonico" => (_scene.PuntoEnPlano(point.Position.X, point.Position.Y, _scene.Geometria.HsM) ?? Vector2.Zero) - (_scene.PosTanque + _scene.OffsetSensor),
                    "Agua" => Vector2.Zero,
                    _ => (_scene.PuntoEnPlano(point.Position.X, point.Position.Y, 0) ?? Vector2.Zero) - Posicion(grupo)
                };
            }
            // Shift + arrastre del fondo (sin pieza movible) = paneo.
            else if ((e.KeyModifiers & VirtualKeyModifiers.Shift) != 0) _panDrag = true;
        }
    }

    private Vector2 Posicion(string grupo) => grupo switch
    {
        "Tanque" => _scene!.PosTanque,
        "Caja" => _scene!.PosCaja,
        "Bomba" => _scene!.PosBomba,
        _ => Vector2.Zero
    };

    protected override void OnPointerMoved(PointerRoutedEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetCurrentPoint(this).Position;
        if (!_dragging) { Hover(_scene?.ComponenteEn(position.X, position.Y)); return; }

        if (!_dragMoved && Math.Abs(position.X - _dragStart.X) + Math.Abs(position.Y - _dragStart.Y) < 6) return;
        _dragMoved = true;
        if (_arrastrando is { } grupo && _scene is not null && !_rightDrag) Mover(grupo, position);
        else if (_panDrag) _scene?.Pan(position.X - _dragLast.X, position.Y - _dragLast.Y);
        else _scene?.Turn((position.X - _dragLast.X) * .42, (position.Y - _dragLast.Y) * .36);
        _dragLast = position;
    }

    private void Mover(string grupo, Point position)
    {
        var s = _scene!;
        switch (grupo)
        {
            case "Agua":
                if (s.AlturaEnEje(position.X, position.Y) is { } h) NivelArrastrado?.Invoke(this, Math.Clamp(h, 0, s.Geometria.AlturaTanqueM));
                break;
            case "SensorUltrasonico":
                if (s.PuntoEnPlano(position.X, position.Y, s.Geometria.HsM) is { } ps)
                {
                    s.OffsetSensor = s.LimitarSensor(ps - _agarre - s.PosTanque);
                    SensorMovido?.Invoke(this, s.OffsetSensor);
                }
                break;
            default:
                if (s.PuntoEnPlano(position.X, position.Y, 0) is { } p)
                {
                    var destino = p - _agarre;
                    if (destino.Length() > 4) destino = Vector2.Normalize(destino) * 4;
                    if (grupo == "Tanque") s.PosTanque = destino;
                    else if (grupo == "Caja") s.PosCaja = destino;
                    else if (grupo == "Bomba") s.PosBomba = destino;
                }
                break;
        }
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        var moved = _dragMoved;
        _dragging = false;
        _panDrag = false;
        _arrastrando = null;
        ReleasePointerCapture(e.Pointer);
        if (moved || _rightDrag || _scene is null) return;
        var p = e.GetCurrentPoint(this).Position;
        if (_scene.ComponenteEn(p.X, p.Y) is { } componente)
        {
            _scene.Selected = componente;
            ComponenteClic?.Invoke(this, componente);
        }
    }

    protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = false;
        _arrastrando = null;
    }

    protected override void OnPointerExited(PointerRoutedEventArgs e)
    {
        base.OnPointerExited(e);
        if (!_dragging) Hover(null);
    }

    protected override void OnDoubleTapped(DoubleTappedRoutedEventArgs e)
    {
        base.OnDoubleTapped(e);
        var p = e.GetPosition(this);
        if (_scene?.ComponenteEn(p.X, p.Y) is null) _scene?.ShowView(VistaPredefinida.Frontal);
    }

    protected override void OnPointerWheelChanged(PointerRoutedEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var punto = e.GetCurrentPoint(this);
        // Zoom hacia el punto bajo el cursor (no hacia el centro de la escena).
        _scene?.ZoomEn(punto.Properties.MouseWheelDelta / 120d, punto.Position.X, punto.Position.Y);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.Key)
        {
            case VirtualKey.Left: _scene?.Turn(-15, 0); break;
            case VirtualKey.Right: _scene?.Turn(15, 0); break;
            case VirtualKey.Up: _scene?.Turn(0, -12); break;
            case VirtualKey.Down: _scene?.Turn(0, 12); break;
            case VirtualKey.Add or (VirtualKey)187: _scene?.Zoom(1); break;
            case VirtualKey.Subtract or (VirtualKey)189: _scene?.Zoom(-1); break;
            case VirtualKey.Home: _scene?.ShowView(VistaPredefinida.Frontal); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Hover(string? componente)
    {
        if (_scene is null) return;
        var forma = componente is null ? InputSystemCursorShape.SizeAll
            : EscenaTanque.GrupoDe(componente) is not null ? InputSystemCursorShape.Hand : InputSystemCursorShape.Arrow;
        ProtectedCursor = InputSystemCursor.Create(forma);
        _scene.Hovered = componente;
    }
}
