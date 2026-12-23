using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace AguaTanques.Desktop.Controles;

/// <summary>
/// Icono vectorial de trazo (como un SVG de 24×24 con stroke): se dibuja con un Path de WinUI, escala sin perder
/// calidad y toma el color que se le indique. Los trazados son propios del proyecto (no son emojis ni imágenes).
/// Uso en XAML: &lt;c:Icono Nombre="gota" Color="{StaticResource AguaBrush}" Tamano="20"/&gt;
/// </summary>
public sealed partial class Icono : UserControl
{
    /// <summary>Trazados en una cuadrícula de 24×24 (sintaxis de rutas de XAML/SVG).</summary>
    public static readonly IReadOnlyDictionary<string, string> Trazos = new Dictionary<string, string>
    {
        ["gota"] = "M12,3 C12,3 6,10 6,14.5 A6,6 0 0 0 18,14.5 C18,10 12,3 12,3 Z M9,15 A3,3 0 0 0 12,18",
        ["nivel"] = "M6,4 V19 A1,1 0 0 0 7,20 H17 A1,1 0 0 0 18,19 V4 M6,13 C8,11.5 10,14.5 12,13 C14,11.5 16,14.5 18,13",
        ["caudal"] = "M4,8 H18 M15,5 L18,8 L15,11 M20,16 H6 M9,13 L6,16 L9,19",
        ["campana"] = "M6,16 V11 A6,6 0 0 1 18,11 V16 L19.5,18 H4.5 Z M10,21 H14",
        ["silencio"] = "M6,16 V11 A6,6 0 0 1 18,11 V16 L19.5,18 H4.5 Z M10,21 H14 M3,3 L21,21",
        ["arena"] = "M7,3 H17 M7,21 H17 M8,3 V6 C8,9 12,10.5 12,12 C12,13.5 8,15 8,18 V21 M16,3 V6 C16,9 12,10.5 12,12 C12,13.5 16,15 16,18 V21 M10,18.5 H14",
        ["chip"] = "M8,8 H16 V16 H8 Z M10,3 V8 M14,3 V8 M10,16 V21 M14,16 V21 M3,10 H8 M3,14 H8 M16,10 H21 M16,14 H21",
        ["wifi"] = "M4,10 A11,11 0 0 1 20,10 M7.5,13.5 A6,6 0 0 1 16.5,13.5 M12,18 L12,18.01",
        ["sensor"] = "M3,15 A3,3 0 1 0 9,15 A3,3 0 1 0 3,15 Z M15,15 A3,3 0 1 0 21,15 A3,3 0 1 0 15,15 Z M7.5,6.5 A6.5,6.5 0 0 1 16.5,6.5 M10,9.5 A3,3 0 0 1 14,9.5",
        ["termometro"] = "M10,14 V5 A2,2 0 0 1 14,5 V14 A4,4 0 1 1 10,14 Z M12,9 V17",
        ["rele"] = "M3,17 H7 L16,10 M17,17 H21 M7,17 L7,17.01 M17,17 L17,17.01 M5,5 H13 M9,5 V9",
        ["bomba"] = "M5,12 A7,7 0 1 0 19,12 A7,7 0 1 0 5,12 Z M12,12 L12,6 M12,12 L17,15 M12,12 L7,15 M19,12 H22",
        ["altavoz"] = "M4,9 H8 L13,5 V19 L8,15 H4 Z M16.5,9.5 A3.5,3.5 0 0 1 16.5,14.5 M19,7 A7,7 0 0 1 19,17",
        ["led"] = "M8,14 V9 A4,4 0 0 1 16,9 V14 Z M6,14 H18 M10,14 V20 M14,14 V18",
        ["lcd"] = "M3,6 H21 V18 H3 Z M6,10 H15 M6,14 H11",
        ["ajustes"] = "M4,7 H20 M4,17 H20 M9,4 V10 M15,14 V20",
        ["enchufe"] = "M9,3 V8 M15,3 V8 M6,8 H18 V11 A6,6 0 0 1 6,11 Z M12,17 V21",
        ["nube"] = "M7,18 H17 A4,4 0 0 0 16.4,10 A5,5 0 0 0 6.6,11.2 A3.4,3.4 0 0 0 7,18 Z",
        ["reloj"] = "M3,12 A9,9 0 1 0 21,12 A9,9 0 1 0 3,12 Z M12,7 V12 L15.5,14",
        ["ia"] = "M12,3 L13.6,9.4 L20,11 L13.6,12.6 L12,19 L10.4,12.6 L4,11 L10.4,9.4 Z M19,16 L19.6,17.9 L21.5,18.5 L19.6,19.1 L19,21 L18.4,19.1 L16.5,18.5 L18.4,17.9 Z",
        ["calendario"] = "M4,6 H20 V20 H4 Z M4,10 H20 M8,3 V7 M16,3 V7 M8,14 H10 M14,14 H16",
        ["piezas"] = "M4,4 H10 V10 H4 Z M14,4 H20 V10 H14 Z M4,14 H10 V20 H4 Z M14,14 H20 V20 H14 Z",
        ["grafico"] = "M4,4 V20 H20 M7,15 L11,10 L14,13 L20,6",
        ["alerta"] = "M12,3 L22,20 H2 Z M12,9.5 V14 M12,17 L12,17.01",
        ["check"] = "M3,12 A9,9 0 1 0 21,12 A9,9 0 1 0 3,12 Z M8,12 L11,15 L16,9",
        ["ayuda"] = "M3,12 A9,9 0 1 0 21,12 A9,9 0 1 0 3,12 Z M9.5,9.5 A2.5,2.5 0 1 1 13,11.8 C12.3,12.2 12,12.7 12,13.5 M12,17 L12,17.01",
        ["mouse"] = "M7,9 A5,5 0 0 1 17,9 V15 A5,5 0 0 1 7,15 Z M12,4 V9",
        ["objetivo"] = "M3,12 A9,9 0 1 0 21,12 A9,9 0 1 0 3,12 Z M7,12 A5,5 0 1 0 17,12 A5,5 0 1 0 7,12 Z M11,12 A1,1 0 1 0 13,12 A1,1 0 1 0 11,12 Z",
        ["red"] = "M12,3 V9 M8,9 H16 V13 H8 Z M12,13 V17 C12,19 14,19 14,21 M10,21 A2,2 0 0 0 14,21",
        ["descarga"] = "M12,3 V14 M7.5,10 L12,14.5 L16.5,10 M4,17 V20 H20 V17",
        ["resistencia"] = "M2,12 H5 L7,7 L10,17 L13,7 L16,17 L18,12 H22",
        ["play"] = "M7,4 L19,12 L7,20 Z",
    };

    public static readonly DependencyProperty NombreProperty = DependencyProperty.Register(
        nameof(Nombre), typeof(string), typeof(Icono), new PropertyMetadata("gota", (d, _) => ((Icono)d).Dibujar()));

    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
        nameof(Color), typeof(Brush), typeof(Icono), new PropertyMetadata(null, (d, _) => ((Icono)d).Dibujar()));

    public static readonly DependencyProperty TamanoProperty = DependencyProperty.Register(
        nameof(Tamano), typeof(double), typeof(Icono), new PropertyMetadata(20.0, (d, _) => ((Icono)d).Dibujar()));

    public static readonly DependencyProperty GrosorProperty = DependencyProperty.Register(
        nameof(Grosor), typeof(double), typeof(Icono), new PropertyMetadata(1.9, (d, _) => ((Icono)d).Dibujar()));

    public string Nombre { get => (string)GetValue(NombreProperty); set => SetValue(NombreProperty, value); }
    public Brush? Color { get => (Brush?)GetValue(ColorProperty); set => SetValue(ColorProperty, value); }
    public double Tamano { get => (double)GetValue(TamanoProperty); set => SetValue(TamanoProperty, value); }
    public double Grosor { get => (double)GetValue(GrosorProperty); set => SetValue(GrosorProperty, value); }

    private readonly Path _trazo = new()
    {
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
    };

    public Icono()
    {
        // El lienzo fijo de 24×24 dentro de un Viewbox conserva las proporciones de cada icono (como el viewBox de un SVG).
        var lienzo = new Canvas { Width = 24, Height = 24 };
        lienzo.Children.Add(_trazo);
        Content = new Viewbox { Stretch = Stretch.Uniform, Child = lienzo };
        IsTabStop = false;
        Dibujar();
    }

    public Icono(string nombre, Brush color, double tamano = 20) : this()
    {
        Nombre = nombre;
        Color = color;
        Tamano = tamano;
    }

    private void Dibujar()
    {
        Width = Height = Tamano;
        _trazo.StrokeThickness = Grosor;
        _trazo.Stroke = Color ?? new SolidColorBrush(Microsoft.UI.Colors.White);
        var datos = Trazos.TryGetValue(Nombre ?? "", out var d) ? d : Trazos["gota"];
        // Cada icono crea su propia geometría (una Geometry de WinUI no se puede compartir entre elementos).
        _trazo.Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), datos);
    }
}
