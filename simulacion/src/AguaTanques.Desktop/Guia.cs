using AguaTanques.Desktop.Controles;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AguaTanques.Desktop;

/// <summary>
/// Guía "¿Cómo funciona?" para personas que no conocen el proyecto: el objetivo del prototipo en 5 pasos
/// y qué probar en la app. Se muestra la primera vez que se abre la app y con el botón de la barra lateral.
/// </summary>
public static class Guia
{
    private static readonly string Marca = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AguaTanques", "guia_vista.txt");

    public static bool YaVista => File.Exists(Marca);

    private static readonly (string Icono, string Color, string Titulo, string Texto)[] Pasos =
    [
        ("sensor", "#36D1DC", "1. Mide el agua",
            "Un sensor ultrasónico en la tapa lanza un sonido hacia el agua y mide cuánto tarda el eco en volver. Con eso sabe a qué distancia está el agua y calcula el nivel. Un termómetro (DS18B20) corrige la medida, porque el sonido viaja más rápido con calor."),
        ("gota", "#3B9EFF", "2. Calcula cuánta agua queda",
            "Con el nivel y la forma del tanque calcula los litros que quedan y si el tanque se está gastando o llenando (caudal neto). Lo muestra en la pantalla LCD y en las tarjetas de arriba."),
        ("campana", "#FFB020", "3. Avisa antes de que se acabe",
            "Si queda menos del 25 % se enciende el LED ámbar y el buzzer pita lento. Si queda menos del 10 %, LED rojo y pitidos rápidos. Con agua suficiente, LED verde."),
        ("bomba", "#3DDC84", "4. Llena el tanque sin que rebose",
            "Cuando llega agua de la red, el Arduino enciende la minibomba a través del relé y la apaga sola al llegar al nivel máximo. Si el relé falla, el tanque rebosa: puedes probarlo quitándolo."),
        ("ia", "#B07CFF", "5. Predice cuándo se vaciará",
            "El ESP32 envía los datos y un modelo de inteligencia artificial aprende cuánta agua gasta esta casa y a qué horas. Con eso estima en cuánto tiempo se acabará el agua, y lo recalcula cada vez que el tanque se llena. Lo ves en la tarjeta morada «¿Cuándo se acaba el agua?» y en la pantalla LCD."),
    ];

    private static readonly string[] Pruebas =
    [
        "Baja el nivel con el deslizador «Nivel de agua»: verás el LED ámbar o rojo y oirás la alarma.",
        "Apaga el «Módulo relé» en Componentes: la bomba ya no corta y el tanque rebosa.",
        "Elige el escenario «Corte de servicio» y sube la velocidad: la IA adelanta la fecha de vaciado porque sabe que no llegará agua.",
        "Cambia «¿Cuánta agua gasta la casa?» a «Gasta mucho» y acelera: verás cómo la IA va aprendiendo el consumo nuevo y corrige la estimación.",
        "Gira el modelo arrastrando el fondo, desplázate con clic derecho + arrastrar y acerca con la rueda del mouse hacia la pieza que quieras ver.",
    ];

    public static async Task MostrarAsync(XamlRoot raiz)
    {
        var contenido = new StackPanel { Spacing = 14, MaxWidth = 620 };
        contenido.Children.Add(new TextBlock
        {
            Text = "Este prototipo vigila el tanque de agua de una casa en Cajamarca, donde el agua de la red llega solo en ciertas horas. Su objetivo es que la familia sepa con tiempo cuándo se quedará sin agua.",
            TextWrapping = TextWrapping.Wrap, Opacity = .9
        });

        foreach (var (icono, color, titulo, texto) in Pasos)
        {
            var fila = new Grid { ColumnSpacing = 14 };
            fila.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            fila.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var marco = new Border
            {
                Width = 44, Height = 44, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Top,
                Background = Brocha("#2E" + color[1..]), Child = new Icono(icono, Brocha(color), 22)
                { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            var textos = new StackPanel { Spacing = 2 };
            textos.Children.Add(new TextBlock { Text = titulo, FontWeight = FontWeights.SemiBold, FontSize = 15, Foreground = Brocha(color) });
            textos.Children.Add(new TextBlock { Text = texto, TextWrapping = TextWrapping.Wrap, FontSize = 13, Opacity = .85 });
            Grid.SetColumn(textos, 1);
            fila.Children.Add(marco);
            fila.Children.Add(textos);
            contenido.Children.Add(fila);
        }

        var probar = new StackPanel { Spacing = 4 };
        probar.Children.Add(new TextBlock { Text = "Prueba esto en la app", FontWeight = FontWeights.SemiBold, FontSize = 15, Margin = new Thickness(0, 6, 0, 0) });
        foreach (var p in Pruebas)
            probar.Children.Add(new TextBlock { Text = "•  " + p, TextWrapping = TextWrapping.Wrap, FontSize = 13, Opacity = .85 });
        contenido.Children.Add(new Border
        {
            Background = Brocha("#14FFFFFF"), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 14, 12), Child = probar
        });
        contenido.Children.Add(new TextBlock
        {
            Text = "Los consumos de la simulación son datos sintéticos (inventados de forma realista), no mediciones reales.",
            TextWrapping = TextWrapping.Wrap, FontSize = 11, Opacity = .6
        });

        var dialogo = new ContentDialog
        {
            XamlRoot = raiz,
            RequestedTheme = ElementTheme.Dark,
            Title = "¿Cómo funciona este prototipo?",
            Content = new ScrollViewer { Content = contenido, MaxHeight = 560, Padding = new Thickness(0, 0, 14, 0) },
            PrimaryButtonText = "Entendido, a probar",
            DefaultButton = ContentDialogButton.Primary
        };
        await dialogo.ShowAsync();
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Marca)!);
            File.WriteAllText(Marca, DateTime.Now.ToString("O"));
        }
        catch (IOException) { /* si no se puede guardar, se volverá a mostrar: no es grave */ }
    }

    private static SolidColorBrush Brocha(string hex)
    {
        var v = Convert.ToUInt32(hex.TrimStart('#'), 16);
        return hex.Length == 9
            ? new SolidColorBrush(Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v))
            : new SolidColorBrush(Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v));
    }
}
