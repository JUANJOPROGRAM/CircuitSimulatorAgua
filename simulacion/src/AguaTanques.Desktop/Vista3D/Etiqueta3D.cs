using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace AguaTanques.Desktop.Vista3D;

/// <summary>Etiqueta flotante unida a un componente del prototipo por una línea.</summary>
internal sealed class Etiqueta3D
{
    private readonly Polyline _line;
    private readonly Ellipse _dot;
    private readonly Border _box;
    private readonly TextBlock _title = new()
    {
        FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = new SolidColorBrush(Colors.White)
    };
    private readonly TextBlock _detail = new()
    {
        FontSize = 12, Margin = new Thickness(0, 1, 0, 0), TextWrapping = TextWrapping.Wrap,
        Foreground = new SolidColorBrush(Color.FromArgb(255, 182, 186, 194))
    };

    public Etiqueta3D(Color color)
    {
        var brush = new SolidColorBrush(color);
        _line = new Polyline { Stroke = brush, StrokeThickness = 1.5 };
        _dot = new Ellipse { Width = 9, Height = 9, Fill = brush, Stroke = new SolidColorBrush(Colors.White), StrokeThickness = 1.5 };
        _box = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(240, 18, 19, 22)), BorderBrush = brush, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(11, 6, 11, 7), MaxWidth = 220,
            Child = new StackPanel { Children = { _title, _detail } }
        };
        Hide();
    }

    public void AddTo(Canvas canvas)
    {
        canvas.Children.Add(_line);
        canvas.Children.Add(_dot);
        canvas.Children.Add(_box);
    }

    public void Hide() => _line.Visibility = _dot.Visibility = _box.Visibility = Visibility.Collapsed;

    public void Show(Point anchor, Size area, double scale, string title, string? detail, double opacity)
    {
        if (opacity < .01) { Hide(); return; }
        _line.Visibility = _dot.Visibility = _box.Visibility = Visibility.Visible;
        _line.Opacity = _dot.Opacity = _box.Opacity = opacity;
        _title.Text = title;
        _detail.Text = detail ?? string.Empty;
        _detail.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
        _box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _box.DesiredSize;

        var side = anchor.X < area.Width / 2 ? -1 : 1;
        var x = Math.Clamp(anchor.X + side * scale * .75 - (side < 0 ? size.Width : 0), 12, Math.Max(12, area.Width - size.Width - 12));
        // Hacia arriba en la mitad superior y hacia abajo en la inferior, para no tapar otros botones.
        var lift = anchor.Y < area.Height * .43 ? -.85 : .75;
        var y = Math.Clamp(anchor.Y + scale * lift - size.Height / 2, 12, Math.Max(12, area.Height - size.Height - 12));
        Canvas.SetLeft(_box, x);
        Canvas.SetTop(_box, y);
        Canvas.SetLeft(_dot, anchor.X - 4.5);
        Canvas.SetTop(_dot, anchor.Y - 4.5);
        var end = new Point(side < 0 ? x + size.Width : x, y + size.Height / 2);
        _line.Points = [anchor, new Point(end.X - side * 16, end.Y), end];
    }
}
