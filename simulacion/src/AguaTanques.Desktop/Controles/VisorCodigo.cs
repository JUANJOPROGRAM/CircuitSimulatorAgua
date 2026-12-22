using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AguaTanques.Desktop.Controles;

/// <summary>
/// Visor del código del circuito (firmware del Arduino UNO y del ESP32), incrustado en la app al compilar.
/// A la izquierda, las secciones explicadas en lenguaje sencillo (líneas "// @seccion Título :: explicación");
/// a la derecha, el código con colores y números de línea. Al elegir una sección, el código salta a ella.
/// </summary>
public sealed partial class VisorCodigo : UserControl
{
    private const double AltoLinea = 19;

    private static readonly (string Recurso, string Titulo, string Subtitulo)[] Archivos =
    [
        ("arduino_uno.ino", "Arduino UNO", "Control local: mide, calcula, alarma, bomba y LCD"),
        ("esp32.ino", "ESP32", "Pasarela Wi-Fi/MQTT y predicción del vaciado"),
    ];

    private static readonly HashSet<string> PalabrasClave =
    [
        "void", "int", "float", "double", "bool", "boolean", "char", "byte", "long", "unsigned", "const", "static", "struct", "enum",
        "if", "else", "for", "while", "do", "return", "break", "continue", "switch", "case", "default", "true", "false",
        "uint8_t", "uint16_t", "uint32_t", "int16_t", "int32_t", "size_t", "String", "HIGH", "LOW", "INPUT", "OUTPUT", "INPUT_PULLUP",
        "nullptr", "NULL", "sizeof", "constexpr", "class", "public", "private", "auto"
    ];

    private static readonly Regex Token = new(
        @"(?<com>//.*$)|(?<str>""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)')|(?<pre>^\s*#\w+)|(?<num>\b\d+(?:\.\d+)?(?:[eE][-+]?\d+)?[fFuUlL]*\b|\b0x[0-9A-Fa-f]+\b)|(?<id>\b[A-Za-z_]\w*\b)",
        RegexOptions.Compiled);

    private readonly TextBlock _numeros = new()
    {
        FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, LineHeight = AltoLinea,
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight, TextAlignment = TextAlignment.Right,
        Foreground = Brocha("#55FFFFFF"), Padding = new Thickness(10, 10, 12, 10)
    };

    private readonly RichTextBlock _codigo = new()
    {
        FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, LineHeight = AltoLinea,
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight, TextWrapping = TextWrapping.NoWrap,
        IsTextSelectionEnabled = true, Padding = new Thickness(4, 10, 24, 10)
    };

    private readonly Microsoft.UI.Xaml.Shapes.Rectangle _resalte = new() { Fill = Brocha("#1A36D1DC"), Visibility = Visibility.Collapsed };
    private readonly ScrollViewer _desplazador = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Auto };
    private readonly ListView _secciones = new() { SelectionMode = ListViewSelectionMode.Single };
    private readonly TextBlock _titulo = new() { FontSize = 20, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _subtitulo = new() { FontSize = 12, Opacity = .7 };
    private readonly StackPanel _pestanas = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private List<(int Linea, int Fin, string Titulo, string Texto)> _indice = [];

    public event EventHandler? Cerrar;

    public VisorCodigo()
    {
        var raiz = new Grid { Background = Brocha("#FF0B0F16"), RowSpacing = 0 };
        raiz.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        raiz.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Encabezado: título, pestañas (Arduino / ESP32) y botón de cerrar.
        var cabecera = new Grid { Padding = new Thickness(20, 14, 14, 12), ColumnSpacing = 14 };
        cabecera.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cabecera.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        cabecera.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cabecera.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icono = new Border
        {
            Width = 42, Height = 42, CornerRadius = new CornerRadius(12), Background = Brocha("#2E36D1DC"),
            Child = new Icono("chip", Brocha("#36D1DC"), 22) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        var textos = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        textos.Children.Add(_titulo);
        textos.Children.Add(_subtitulo);
        Grid.SetColumn(textos, 1);
        Grid.SetColumn(_pestanas, 2);
        _pestanas.VerticalAlignment = VerticalAlignment.Center;
        var cerrar = new Button { Content = new SymbolIcon(Symbol.Cancel), VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(cerrar, "Volver al modelo 3D");
        cerrar.Click += (_, _) => Cerrar?.Invoke(this, EventArgs.Empty);
        Grid.SetColumn(cerrar, 3);
        cabecera.Children.Add(icono);
        cabecera.Children.Add(textos);
        cabecera.Children.Add(_pestanas);
        cabecera.Children.Add(cerrar);
        raiz.Children.Add(cabecera);

        // Cuerpo: índice de secciones (izquierda) y código (derecha).
        var cuerpo = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 0, 14, 14) };
        cuerpo.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
        cuerpo.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(cuerpo, 1);

        var panelIndice = new Grid { RowSpacing = 6 };
        panelIndice.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panelIndice.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panelIndice.Children.Add(new TextBlock
        {
            Text = "Elige una parte para ver qué hace y saltar a su código:", FontSize = 12, Opacity = .75,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 0, 4)
        });
        Grid.SetRow(_secciones, 1);
        panelIndice.Children.Add(_secciones);
        _secciones.SelectionChanged += (_, _) => IrASeccion(_secciones.SelectedIndex);
        cuerpo.Children.Add(panelIndice);

        var lineas = new Grid();
        lineas.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        lineas.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var fondoNumeros = new Border { Background = Brocha("#0AFFFFFF"), Child = _numeros };
        var zonaCodigo = new Grid();
        zonaCodigo.Children.Add(new Canvas { Children = { _resalte }, IsHitTestVisible = false });
        zonaCodigo.Children.Add(_codigo);
        Grid.SetColumn(zonaCodigo, 1);
        lineas.Children.Add(fondoNumeros);
        lineas.Children.Add(zonaCodigo);
        _desplazador.Content = lineas;
        var marco = new Border
        {
            CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), BorderBrush = Brocha("#1FFFFFFF"),
            Background = Brocha("#FF0F141C"), Child = _desplazador
        };
        Grid.SetColumn(marco, 1);
        cuerpo.Children.Add(marco);
        raiz.Children.Add(cuerpo);

        Content = raiz;
        for (var i = 0; i < Archivos.Length; i++)
        {
            var indice = i;
            var boton = new ToggleButton { Content = Archivos[i].Titulo, CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 5, 14, 6) };
            boton.Click += (_, _) => Mostrar(indice);
            _pestanas.Children.Add(boton);
        }
        Mostrar(0);
    }

    /// <summary>Muestra el archivo n (0 = Arduino UNO, 1 = ESP32).</summary>
    public void Mostrar(int n)
    {
        for (var i = 0; i < _pestanas.Children.Count; i++) ((ToggleButton)_pestanas.Children[i]).IsChecked = i == n;
        var (recurso, titulo, subtitulo) = Archivos[n];
        _titulo.Text = "Código del circuito · " + titulo;
        _subtitulo.Text = subtitulo + " · el mismo programa que se carga en la placa real";
        var texto = Leer(recurso);
        var lineas = texto.Replace("\r\n", "\n").Split('\n');

        _numeros.Text = string.Join("\n", Enumerable.Range(1, lineas.Length));
        _codigo.Blocks.Clear();
        var parrafo = new Paragraph();
        _indice = [];
        for (var i = 0; i < lineas.Length; i++)
        {
            var linea = lineas[i];
            var marca = Regex.Match(linea, @"^\s*//\s*@seccion\s+(.+?)\s*::\s*(.+)$");
            if (marca.Success)
            {
                _indice.Add((i, lineas.Length - 1, marca.Groups[1].Value.Trim(), marca.Groups[2].Value.Trim()));
                parrafo.Inlines.Add(new Run { Text = linea, Foreground = Brocha("#36D1DC"), FontWeight = FontWeights.SemiBold });
            }
            else Colorear(parrafo, linea);
            if (i < lineas.Length - 1) parrafo.Inlines.Add(new LineBreak());
        }
        _codigo.Blocks.Add(parrafo);
        for (var k = 0; k < _indice.Count - 1; k++) _indice[k] = _indice[k] with { Fin = _indice[k + 1].Linea - 1 };

        _secciones.Items.Clear();
        for (var k = 0; k < _indice.Count; k++) _secciones.Items.Add(Tarjeta(k + 1, _indice[k].Titulo, _indice[k].Texto));
        _resalte.Visibility = Visibility.Collapsed;
        _desplazador.ChangeView(0, 0, null, true);
    }

    private static string Leer(string recurso)
    {
        using var flujo = Assembly.GetExecutingAssembly().GetManifestResourceStream(recurso);
        if (flujo is null)
            return "// @seccion Código no disponible :: Este archivo no se incluyó al compilar la app (falta en la carpeta firmware).\n";
        using var lector = new StreamReader(flujo);
        return lector.ReadToEnd();
    }

    private static Border Tarjeta(int numero, string titulo, string texto)
    {
        var panel = new StackPanel { Spacing = 3 };
        var cabeza = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        cabeza.Children.Add(new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Brocha("#3336D1DC"),
            Child = new TextBlock { Text = numero.ToString(), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Brocha("#36D1DC"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        });
        cabeza.Children.Add(new TextBlock { Text = titulo, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 260 });
        panel.Children.Add(cabeza);
        panel.Children.Add(new TextBlock { Text = texto, FontSize = 12, Opacity = .78, TextWrapping = TextWrapping.Wrap });
        return new Border { Padding = new Thickness(2, 8, 2, 8), Child = panel };
    }

    private void IrASeccion(int k)
    {
        if (k < 0 || k >= _indice.Count) return;
        var (inicio, fin, _, _) = _indice[k];
        var y = 10 + inicio * AltoLinea;
        _resalte.Width = 4000;
        _resalte.Height = (fin - inicio + 1) * AltoLinea;
        Canvas.SetTop(_resalte, y);
        _resalte.Visibility = Visibility.Visible;
        _desplazador.ChangeView(0, Math.Max(0, y - 12), null, false);
    }

    /// <summary>Resaltado de sintaxis sencillo para C/C++ de Arduino.</summary>
    private static void Colorear(Paragraph p, string linea)
    {
        var pos = 0;
        foreach (Match m in Token.Matches(linea))
        {
            if (m.Index > pos) p.Inlines.Add(Texto(linea[pos..m.Index], "#D4D9E1"));
            string color;
            if (m.Groups["com"].Success) color = "#6A9955";
            else if (m.Groups["str"].Success) color = "#E9A178";
            else if (m.Groups["pre"].Success) color = "#C586C0";
            else if (m.Groups["num"].Success) color = "#B5CEA8";
            else if (PalabrasClave.Contains(m.Value)) color = "#569CD6";
            else if (m.Index + m.Length < linea.Length && linea[(m.Index + m.Length)..].TrimStart().StartsWith('(')) color = "#DCDCAA";
            else if (m.Value.Length > 1 && m.Value.All(ch => char.IsUpper(ch) || char.IsDigit(ch) || ch == '_')) color = "#4FC1FF";
            else color = "#D4D9E1";
            p.Inlines.Add(Texto(m.Value, color));
            pos = m.Index + m.Length;
        }
        if (pos < linea.Length) p.Inlines.Add(Texto(linea[pos..], "#D4D9E1"));
    }

    private static Run Texto(string t, string color) => new() { Text = t, Foreground = Brocha(color) };

    private static SolidColorBrush Brocha(string hex)
    {
        var v = Convert.ToUInt32(hex.TrimStart('#'), 16);
        return hex.Length == 9
            ? new SolidColorBrush(Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v))
            : new SolidColorBrush(Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v));
    }
}
