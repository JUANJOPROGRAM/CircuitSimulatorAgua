using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using Rect = Vortice.Mathematics.Rect;

namespace AguaTanques.Rendering;

/// <summary>Color sRGB de 8 bits por canal.</summary>
internal readonly record struct Rgb(byte R, byte G, byte B)
{
    public static Rgb Hex(int value) => new((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    public Color4 With(double alpha = 1) => new(R / 255f, G / 255f, B / 255f, (float)alpha);
    public Vector3 Linear() => new(Linear(R), Linear(G), Linear(B));
    private static float Linear(byte value) => MathF.Pow(value / 255f, 2.2f);
}

/// <summary>Imagen que se dibuja por código en la tarjeta gráfica.</summary>
internal sealed record Drawing(int Width, int Height, Action<Painter> Paint)
{
    /// <summary>Píxeles reales por unidad de dibujo. El arte es vectorial: a mayor escala, letras más nítidas con el mismo diseño.</summary>
    public int Escala { get; init; } = 1;
}

/// <summary>Dibujo vectorial con Direct2D: trazados en notación SVG, degradados y texto.</summary>
internal sealed partial class Painter(ID2D1Factory factory, IDWriteFactory text, ID2D1RenderTarget target) : IDisposable
{
    private readonly ID2D1StrokeStyle _round = factory.CreateStrokeStyle(new StrokeStyleProperties
    {
        StartCap = CapStyle.Round, EndCap = CapStyle.Round, DashCap = CapStyle.Round, LineJoin = LineJoin.Round, MiterLimit = 4
    });
    private Matrix3x2 _transform = Matrix3x2.Identity;

    public void With(Matrix3x2 transform, Action draw)
    {
        var previous = _transform;
        target.Transform = _transform = transform * previous;
        draw();
        target.Transform = _transform = previous;
    }

    public void Fill(string path, Color4 color)
    {
        using var geometry = Parse(path);
        using var brush = target.CreateSolidColorBrush(color);
        target.FillGeometry(geometry, brush);
    }

    public void Stroke(string path, Color4 color, double width, bool round = false)
    {
        using var geometry = Parse(path);
        using var brush = target.CreateSolidColorBrush(color);
        target.DrawGeometry(geometry, brush, (float)width, round ? _round : null);
    }

    /// <summary>Rellena un trazado con una trama de rombos.</summary>
    public void Hatch(string path, Color4 color, double spacing, double width)
    {
        using var geometry = Parse(path);
        using var brush = target.CreateSolidColorBrush(color);
        using var layer = target.CreateLayer();
        target.PushLayer(new LayerParameters
        {
            ContentBounds = new Rect(-5000, -5000, 10000, 10000), GeometricMask = geometry,
            MaskTransform = Matrix3x2.Identity, Opacity = 1
        }, layer);
        for (var x = -1300d; x < 1600; x += spacing)
        {
            target.DrawLine(new Vector2((float)x, -60), new Vector2((float)x + 1160, 1100), brush, (float)width);
            target.DrawLine(new Vector2((float)x + 1160, -60), new Vector2((float)x, 1100), brush, (float)width);
        }
        target.PopLayer();
    }

    public void Gradient(double left, double top, double width, double height, Color4 from, Color4 to)
    {
        using var stops = target.CreateGradientStopCollection([new GradientStop(0, from), new GradientStop(1, to)]);
        using var brush = target.CreateLinearGradientBrush(
            new LinearGradientBrushProperties(new Vector2(0, (float)top), new Vector2(0, (float)(top + height))), stops);
        target.FillRectangle(new Rect((float)left, (float)top, (float)width, (float)height), brush);
    }

    /// <summary>Sombra circular que se desvanece hacia fuera.</summary>
    public void Shade(double x, double y, double radius, Color4 color)
    {
        using var stops = target.CreateGradientStopCollection(
            [new GradientStop(0, color), new GradientStop(.6f, new Color4(color.R, color.G, color.B, color.A * .9f)), new GradientStop(1, new Color4(color.R, color.G, color.B, 0))]);
        using var brush = target.CreateRadialGradientBrush(
            new RadialGradientBrushProperties(new Vector2((float)x, (float)y), Vector2.Zero, (float)radius, (float)radius), stops);
        target.FillEllipse(new Ellipse(new Vector2((float)x, (float)y), (float)radius, (float)radius), brush);
    }

    public void Circle(double x, double y, double radius, Color4 color, double stroke = 0)
    {
        using var brush = target.CreateSolidColorBrush(color);
        var ellipse = new Ellipse(new Vector2((float)x, (float)y), (float)radius, (float)radius);
        if (stroke > 0) target.DrawEllipse(ellipse, brush, (float)stroke); else target.FillEllipse(ellipse, brush);
    }

    public void Label(string value, double x, double y, double degrees, double size, Color4 color)
    {
        using var format = text.CreateTextFormat("Bahnschrift", null, FontWeight.SemiBold, FontStyle.Normal, FontStretch.Normal, (float)size, "es");
        format.TextAlignment = TextAlignment.Center;
        format.ParagraphAlignment = ParagraphAlignment.Center;
        using var brush = target.CreateSolidColorBrush(color);
        With(Matrix3x2.CreateRotation((float)(degrees * Math.PI / 180), new Vector2((float)x, (float)y)),
            () => target.DrawText(value, format, new Rect((float)x - 300, (float)y - 60, 600, 120), brush));
    }

    /// <summary>Texto alineado a la izquierda (o centrado), con la fuente indicada. Se usa en la pantalla LCD y en las placas.</summary>
    public void Text(string value, double x, double y, double size, Color4 color, string font = "Consolas", bool center = false, bool bold = false)
    {
        using var format = text.CreateTextFormat(font, null, bold ? FontWeight.Bold : FontWeight.Normal, FontStyle.Normal, FontStretch.Normal, (float)size, "es");
        format.TextAlignment = center ? TextAlignment.Center : TextAlignment.Leading;
        format.ParagraphAlignment = ParagraphAlignment.Center;
        format.WordWrapping = WordWrapping.NoWrap;
        using var brush = target.CreateSolidColorBrush(color);
        var left = center ? (float)x - 400 : (float)x;
        target.DrawText(value, format, new Rect(left, (float)y - 60, 800, 120), brush);
    }

    /// <summary>Rectángulo relleno, con esquinas redondeadas opcionales.</summary>
    public void Box(double x, double y, double width, double height, Color4 color, double radius = 0)
    {
        using var brush = target.CreateSolidColorBrush(color);
        var rect = new Rect((float)x, (float)y, (float)width, (float)height);
        if (radius > 0) target.FillRoundedRectangle(new RoundedRectangle(new System.Drawing.RectangleF((float)x, (float)y, (float)width, (float)height), (float)radius, (float)radius), brush);
        else target.FillRectangle(rect, brush);
    }

    private ID2D1PathGeometry Parse(string path)
    {
        var geometry = factory.CreatePathGeometry();
        using var sink = geometry.Open();
        var tokens = Tokens().Matches(path).Select(m => m.Value).ToArray();
        var open = false;
        var command = 'M';
        for (var i = 0; i < tokens.Length;)
        {
            if (char.IsLetter(tokens[i][0])) command = tokens[i++][0];
            switch (command)
            {
                case 'M':
                    if (open) sink.EndFigure(FigureEnd.Open);
                    sink.BeginFigure(Next(), FigureBegin.Filled);
                    open = true;
                    break;
                case 'L': sink.AddLine(Next()); break;
                case 'C': sink.AddBezier(new BezierSegment(Next(), Next(), Next())); break;
                case 'Z': sink.EndFigure(FigureEnd.Closed); open = false; break;
                default: throw new FormatException($"Orden de trazado desconocida: {command}");
            }

            Vector2 Next() => new(float.Parse(tokens[i++], CultureInfo.InvariantCulture), float.Parse(tokens[i++], CultureInfo.InvariantCulture));
        }
        if (open) sink.EndFigure(FigureEnd.Open);
        sink.Close();
        return geometry;
    }

    public void Dispose() => _round.Dispose();

    [GeneratedRegex(@"[A-Z]|-?\d+(?:\.\d+)?")]
    private static partial Regex Tokens();
}
