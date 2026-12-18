using Microsoft.Maui.Controls.Shapes;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace JPL.Controls;

/// <summary>Line icon drawn as a vector on a 24×24 grid, so it stays sharp and takes any colour.</summary>
public sealed class AppIcon : ContentView
{
    private const double Grid24 = 24;

    private static readonly Dictionary<string, string> Glyphs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["players"] = "M9 11 A4 4 0 1 0 9 3 A4 4 0 1 0 9 11 M2 21 V19 A4 4 0 0 1 6 15 H12 A4 4 0 0 1 16 19 V21 M16 3.2 A4 4 0 0 1 16 10.8 M22 21 V19 A4 4 0 0 0 19 15.2",
        ["teams"] = "M12 2 L20 5 V11 C20 16 16.5 20 12 22 C7.5 20 4 16 4 11 V5 Z M8.5 12 L11 14.5 L15.5 9.5",
        ["matches"] = "M12 22 A10 10 0 1 0 12 2 A10 10 0 1 0 12 22 M9 2.6 C12.5 7 12.5 17 9 21.4 M15 2.6 C11.5 7 11.5 17 15 21.4",
        ["nets"] = "M3 3 H21 V21 H3 Z M3 9 H21 M3 15 H21 M9 3 V21 M15 3 V21",
        ["tournaments"] = "M7 3 H17 V10 A5 5 0 0 1 7 10 Z M7 5 H3 V7 A4 4 0 0 0 7 11 M17 5 H21 V7 A4 4 0 0 1 17 11 M12 15 V19 M8 21 H16",
        ["series"] = "M12 2 L22 7 L12 12 L2 7 Z M2 12 L12 17 L22 12 M2 17 L12 22 L22 17",
        ["auctions"] = "M14 3 L21 10 M12 5 L19 12 M15.5 8.5 L5 19 M3 21 H12",
        ["venues"] = "M12 22 C12 22 20 15.5 20 10 A8 8 0 1 0 4 10 C4 15.5 12 22 12 22 M12 13 A3 3 0 1 0 12 7 A3 3 0 1 0 12 13",
        ["venuebookings"] = "M3 5 H21 V21 H3 Z M3 10 H21 M8 3 V7 M16 3 V7 M8.5 15.5 L11 18 L15.5 13.5",
        ["expenses"] = "M18 8 V5 H3 V20 H21 V8 H3 M16.5 14 H17",
        ["formats"] = "M4 6 H10 M14 6 H20 M4 12 H14 M18 12 H20 M4 18 H8 M12 18 H20 M12 4 V8 M16 10 V14 M10 16 V20",
        ["stats"] = "M4 21 V13 M10 21 V8 M16 21 V11 M22 21 V3",
        ["rankings"] = "M3 21 V14 H9 V21 M9 21 V8 H15 V21 M15 21 V12 H21 V21 Z M12 2 V5",
        ["halloffame"] = "M12 2.5 L14.9 8.6 L21.5 9.4 L16.6 14 L17.9 20.6 L12 17.3 L6.1 20.6 L7.4 14 L2.5 9.4 L9.1 8.6 Z",
        ["strengthmeter"] = "M3.5 18 A10 10 0 1 1 20.5 18 M12 14 L16.5 8.5 M12 15 A1 1 0 1 0 12 13 A1 1 0 1 0 12 15",
        ["users"] = "M12 11 A4 4 0 1 0 12 3 A4 4 0 1 0 12 11 M4 21 V19 A4 4 0 0 1 8 15 H16 A4 4 0 0 1 20 19 V21",
        ["leaguemanagement"] = "M4 21 V4 H15 L13.5 8 L15 12 H4",
        ["home"] = "M3 11 L12 3 L21 11 V21 H15 V14 H9 V21 H3 Z",
        ["logout"] = "M10 3 H4 V21 H10 M15 7 L20 12 L15 17 M20 12 H9",
        ["sync"] = "M20 11 A8 8 0 0 0 5.5 7 L4 8.5 M4 4 V8.5 H8.5 M4 13 A8 8 0 0 0 18.5 17 L20 15.5 M20 20 V15.5 H15.5",
        ["filter"] = "M3 6 H21 M6.5 12 H17.5 M10 18 H14",
        ["close"] = "M6 6 L18 18 M18 6 L6 18",
        ["chevron"] = "M6 9 L12 15 L18 9",
        ["more"] = "M5 12 H5.01 M12 12 H12.01 M19 12 H19.01",
        ["lock"] = "M5 11 H19 V21 H5 Z M8 11 V7 A4 4 0 0 1 16 7 V11",
        ["empty"] = "M4 13 L6.5 4 H17.5 L20 13 V20 H4 Z M4 13 H9 L10.5 16 H13.5 L15 13 H20",
    };

    public static readonly BindableProperty GlyphProperty = BindableProperty.Create(
        nameof(Glyph), typeof(string), typeof(AppIcon), propertyChanged: (b, _, _) => ((AppIcon)b).Redraw());

    public static readonly BindableProperty ColorProperty = BindableProperty.Create(
        nameof(Color), typeof(Color), typeof(AppIcon),
        propertyChanged: (b, _, v) => ((AppIcon)b)._path.Stroke = new SolidColorBrush(v as Color ?? Colors.Gray));

    public static readonly BindableProperty SizeProperty = BindableProperty.Create(
        nameof(Size), typeof(double), typeof(AppIcon), 20d, propertyChanged: (b, _, _) => ((AppIcon)b).Redraw());

    private readonly Path _path;

    public AppIcon()
    {
        _path = new Path
        {
            WidthRequest = Grid24,
            HeightRequest = Grid24,
            Aspect = Stretch.None,
            StrokeThickness = 2,
            StrokeLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Stroke = new SolidColorBrush(Theme.Palette.Get("TextSecondary")),
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        };
        InputTransparent = true;
        HorizontalOptions = LayoutOptions.Center;
        VerticalOptions = LayoutOptions.Center;
        Content = _path;
        Redraw();
    }

    public string? Glyph
    {
        get => (string?)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public Color? Color
    {
        get => (Color?)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    private void Redraw()
    {
        WidthRequest = Size;
        HeightRequest = Size;
        // The path keeps its 24×24 box and is scaled; the margin absorbs the difference.
        _path.Scale = Size / Grid24;
        _path.Margin = new Thickness((Size - Grid24) / 2);
        if (Glyph is { Length: > 0 } key && Glyphs.TryGetValue(key, out var data))
            _path.Data = (Geometry?)new PathGeometryConverter().ConvertFromInvariantString(data);
    }
}
