using Microsoft.Maui.Graphics;
using JPL.Services;
using Font = Microsoft.Maui.Graphics.Font;

namespace JPL.Controls;

/// <summary>
/// Chart colours by innings order, one set per theme. Each set was checked for colour-blind
/// separation and contrast on its card colour; keep the order.
/// </summary>
public static class ChartColors
{
    private static readonly string[] Light = ["#1D5FD0", "#C77700", "#0B8A6A", "#A23BA8"];
    private static readonly string[] Dark = ["#5B93F0", "#C98500", "#1FA37F", "#C268C8"];

    public static Color ForInnings(int index)
    {
        var set = Theme.Palette.IsDark ? Dark : Light;
        return Color.FromArgb(set[Math.Clamp(index, 0, set.Length - 1)]);
    }
}

/// <summary>Shared by the match charts: axis, grid, tooltip, and touch or mouse selection.</summary>
public abstract class MatchChartBase : GraphicsView, IDrawable
{
    /// <summary>Where the finger or mouse is, or null.</summary>
    protected PointF? Pointer { get; private set; }

    protected MatchChartBase()
    {
        Drawable = this;
        BackgroundColor = Colors.Transparent;
        SizeChanged += (_, _) => Invalidate();
        StartInteraction += (_, e) => Point(e);
        DragInteraction += (_, e) => Point(e);
        StartHoverInteraction += (_, e) => Point(e);
        MoveHoverInteraction += (_, e) => Point(e);
        EndHoverInteraction += (_, _) => Clear();
    }

    private void Point(TouchEventArgs e)
    {
        if (e.Touches.Length == 0)
            return;
        Pointer = e.Touches[0];
        Invalidate();
    }

    protected void Clear()
    {
        Pointer = null;
        Invalidate();
    }

    public abstract void Draw(ICanvas canvas, RectF dirty);

    protected static Color Ink => Theme.Palette.Get("TextPrimary");
    protected static Color Muted => Theme.Palette.Get("TextSecondary");
    protected static Color Surface => Theme.Palette.Get("CardBackground");

    protected static void DrawEmpty(ICanvas canvas, RectF area, string text)
    {
        canvas.FontColor = Muted;
        canvas.FontSize = 13;
        canvas.DrawString(text, area, HorizontalAlignment.Center, VerticalAlignment.Center);
    }

    /// <summary>A round step (1, 2, 5, 10, 20, 50…) that gives about <paramref name="parts"/> parts.</summary>
    protected static double NiceStep(double range, int parts)
    {
        var raw = Math.Max(range, 1) / Math.Max(parts, 1);
        var power = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var n = raw / power;
        return Math.Max(1, (n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10) * power);
    }

    protected static void DrawYLabel(ICanvas canvas, RectF plot, float y, double value)
    {
        canvas.FontColor = Muted;
        canvas.FontSize = 11;
        canvas.DrawString($"{value:0}", 0, y - 8, plot.Left - 6, 16, HorizontalAlignment.Right, VerticalAlignment.Center);
    }

    protected static void DrawGridLine(ICanvas canvas, RectF plot, float y, bool baseline)
    {
        canvas.StrokeColor = Theme.Palette.Get(baseline ? "OutlineStrong" : "Outline");
        canvas.StrokeSize = 1;
        canvas.DrawLine(plot.Left, y, plot.Right, y);
    }

    protected static void DrawTooltip(ICanvas canvas, RectF plot, float anchorX, string title, IReadOnlyList<(Color? Mark, string Text)> lines)
    {
        const float row = 17f;
        var width = canvas.GetStringSize(title, Font.Default, 12).Width;
        foreach (var (_, text) in lines)
            width = Math.Max(width, canvas.GetStringSize(text, Font.Default, 12).Width + 14);
        width = Math.Min(width + 24, plot.Width);
        var height = row * (lines.Count + 1) + 12;
        var x = anchorX + 10 + width <= plot.Right ? anchorX + 10 : anchorX - 10 - width;
        x = Math.Clamp(x, plot.Left, Math.Max(plot.Left, plot.Right - width));
        var y = plot.Top;

        canvas.FillColor = Theme.Palette.Get("NightCard");
        canvas.FillRoundedRectangle(x, y, width, height, 8);
        canvas.FontSize = 12;
        canvas.FontColor = Theme.Palette.Get("NightMuted");
        canvas.DrawString(title, x + 10, y + 6, width - 14, row, HorizontalAlignment.Left, VerticalAlignment.Center);
        for (var i = 0; i < lines.Count; i++)
        {
            var top = y + 6 + row * (i + 1);
            var left = x + 10;
            if (lines[i].Mark is Color mark)
            {
                canvas.FillColor = mark;
                canvas.FillCircle(left + 4, top + row / 2, 4);
                left += 14;
            }
            canvas.FontColor = Colors.White;
            canvas.DrawString(lines[i].Text, left, top, x + width - left - 4, row, HorizontalAlignment.Left, VerticalAlignment.Center);
        }
    }
}

/// <summary>Runs or run rate over by over, one line per innings. Wicket points carry a ring.</summary>
public sealed class LineChartView : MatchChartBase
{
    public static readonly BindableProperty SeriesProperty = BindableProperty.Create(
        nameof(Series), typeof(IReadOnlyList<ChartSeriesData>), typeof(LineChartView),
        propertyChanged: static (b, _, _) => ((LineChartView)b).Clear());

    public IReadOnlyList<ChartSeriesData>? Series
    {
        get => (IReadOnlyList<ChartSeriesData>?)GetValue(SeriesProperty);
        set => SetValue(SeriesProperty, value);
    }

    /// <summary>Number format of the tooltip value.</summary>
    public string ValueFormat { get; set; } = "0";

    public LineChartView() => HeightRequest = 240;

    public override void Draw(ICanvas canvas, RectF dirty)
    {
        if (dirty.Width < 60 || dirty.Height < 60)
            return;
        var series = Series;
        if (series is null || series.All(s => s.Points.Count < 2))
        {
            DrawEmpty(canvas, dirty, "Not enough balls yet");
            return;
        }

        var legendBottom = DrawLegend(canvas, dirty, series);
        var plot = new RectF(34, legendBottom + 8, dirty.Width - 34 - 10, dirty.Height - legendBottom - 8 - 24);
        var maxX = Math.Max(1, series.SelectMany(s => s.Points).Max(p => p.X));
        var maxY = Math.Max(1, series.SelectMany(s => s.Points).Max(p => p.Y));
        var step = NiceStep(maxY, 4);
        maxY = Math.Ceiling(maxY / step) * step;

        float Px(double x) => plot.Left + (float)(plot.Width * x / maxX);
        float Py(double y) => plot.Bottom - (float)(plot.Height * y / maxY);

        for (var v = 0d; v <= maxY + 0.001; v += step)
        {
            DrawGridLine(canvas, plot, Py(v), v == 0);
            DrawYLabel(canvas, plot, Py(v), v);
        }

        canvas.FontColor = Muted;
        canvas.FontSize = 11;
        var xStep = NiceStep(maxX, plot.Width < 420 ? 5 : 10);
        for (var v = xStep; v <= maxX + 0.001; v += xStep)
            canvas.DrawString($"{v:0}", Px(v) - 20, plot.Bottom + 5, 40, 16, HorizontalAlignment.Center, VerticalAlignment.Center);

        for (var i = 0; i < series.Count; i++)
        {
            var points = series[i].Points;
            if (points.Count < 2)
                continue;
            var color = ChartColors.ForInnings(i);
            PathF path = new();
            path.MoveTo(Px(points[0].X), Py(points[0].Y));
            foreach (var p in points.Skip(1))
                path.LineTo(Px(p.X), Py(p.Y));
            canvas.StrokeColor = color;
            canvas.StrokeSize = 2;
            canvas.StrokeLineJoin = LineJoin.Round;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.DrawPath(path);
            foreach (var p in points.Where(p => p.IsWicket))
                Dot(canvas, Px(p.X), Py(p.Y), color, 4);
        }

        if (Pointer is not { } at || at.X < plot.Left - 12 || at.X > plot.Right + 12)
            return;

        var over = Math.Clamp((at.X - plot.Left) / plot.Width, 0, 1) * maxX;
        var lines = new List<(Color?, string)>();
        canvas.StrokeColor = Theme.Palette.Get("OutlineStrong");
        canvas.StrokeSize = 1;
        canvas.DrawLine(Px(over), plot.Top, Px(over), plot.Bottom);
        for (var i = 0; i < series.Count; i++)
        {
            // The last ball bowled by this point; an innings already over shows nothing.
            var points = series[i].Points;
            if (points.Count < 2 || over > points[^1].X + 0.5)
                continue;
            var p = points.LastOrDefault(q => q.X <= over + 0.001) ?? points[0];
            var color = ChartColors.ForInnings(i);
            Dot(canvas, Px(p.X), Py(p.Y), color, 5);
            lines.Add((color, $"{series[i].Label}: {p.Y.ToString(ValueFormat)}"));
        }
        if (lines.Count > 0)
            DrawTooltip(canvas, plot, Px(over), $"After {Overs(over)} overs", lines);
    }

    private static string Overs(double x)
    {
        var balls = (int)Math.Floor(x * 6 + 0.01);
        return $"{balls / 6}.{balls % 6}";
    }

    private static void Dot(ICanvas canvas, float x, float y, Color color, float radius)
    {
        canvas.FillColor = Surface;
        canvas.FillCircle(x, y, radius + 2);
        canvas.FillColor = color;
        canvas.FillCircle(x, y, radius);
    }

    private static float DrawLegend(ICanvas canvas, RectF area, IReadOnlyList<ChartSeriesData> series)
    {
        float x = 0, y = 0;
        canvas.FontSize = 12;
        for (var i = 0; i < series.Count; i++)
        {
            var width = canvas.GetStringSize(series[i].Label, Font.Default, 12).Width + 10;
            if (x > 0 && x + width + 14 > area.Width)
            {
                x = 0;
                y += 20;
            }
            canvas.FillColor = ChartColors.ForInnings(i);
            canvas.FillCircle(x + 5, y + 9, 5);
            canvas.FontColor = Ink;
            canvas.DrawString(series[i].Label, x + 15, y, Math.Min(width, area.Width - 15), 18, HorizontalAlignment.Left, VerticalAlignment.Center);
            x += width + 26;
        }
        return y + 18;
    }
}

/// <summary>One column per over. Wickets are red dots above the column.</summary>
public sealed class BarChartView : MatchChartBase
{
    public static readonly BindableProperty BarsProperty = BindableProperty.Create(
        nameof(Bars), typeof(IReadOnlyList<BarPoint>), typeof(BarChartView),
        propertyChanged: static (b, _, _) => ((BarChartView)b).Clear());

    public static readonly BindableProperty TintProperty = BindableProperty.Create(
        nameof(Tint), typeof(Color), typeof(BarChartView),
        propertyChanged: static (b, _, _) => ((BarChartView)b).Invalidate());

    public IReadOnlyList<BarPoint>? Bars
    {
        get => (IReadOnlyList<BarPoint>?)GetValue(BarsProperty);
        set => SetValue(BarsProperty, value);
    }

    /// <summary>Colour of every column; leave empty for green above zero and red below.</summary>
    public Color? Tint
    {
        get => (Color?)GetValue(TintProperty);
        set => SetValue(TintProperty, value);
    }

    public BarChartView() => HeightRequest = 220;

    public override void Draw(ICanvas canvas, RectF dirty)
    {
        if (dirty.Width < 60 || dirty.Height < 60)
            return;
        var bars = Bars;
        if (bars is null || bars.Count == 0)
        {
            DrawEmpty(canvas, dirty, "No overs yet");
            return;
        }

        var plot = new RectF(34, 12, dirty.Width - 34 - 6, dirty.Height - 12 - 24);
        var max = Math.Max(1, bars.Max(b => b.Value));
        var min = Math.Min(0, bars.Min(b => b.Value));
        var step = NiceStep(max - min, 4);
        max = Math.Ceiling(max / step) * step;
        min = Math.Floor(min / step) * step;
        // Room for the wicket dots over the tallest column.
        var most = Math.Min(3, bars.Max(b => b.Wickets));
        if (most > 0)
            plot = new RectF(plot.Left, plot.Top + most * 10, plot.Width, plot.Height - most * 10);

        float Py(double v) => plot.Bottom - (float)(plot.Height * (v - min) / (max - min));
        for (var v = min; v <= max + 0.001; v += step)
        {
            DrawGridLine(canvas, plot, Py(v), Math.Abs(v) < 0.001);
            DrawYLabel(canvas, plot, Py(v), v);
        }

        var slot = plot.Width / bars.Count;
        var width = Math.Clamp(slot - 2, 2, 24);
        var picked = Pointer is { } at && at.X >= plot.Left && at.X <= plot.Right
            ? Math.Clamp((int)((at.X - plot.Left) / slot), 0, bars.Count - 1)
            : -1;
        var labelEvery = Math.Max(1, (int)Math.Ceiling(22 / slot));
        for (var i = 0; i < bars.Count; i++)
        {
            var bar = bars[i];
            var center = plot.Left + slot * (i + 0.5f);
            var color = Tint ?? Theme.Palette.Get(bar.Value >= 0 ? "Success" : "Danger");
            canvas.Alpha = picked < 0 || picked == i ? 1f : 0.45f;
            canvas.FillColor = color;
            var zero = Py(0);
            var tip = Py(bar.Value);
            var r = Math.Min(4, Math.Min(width / 2, Math.Abs(zero - tip)));
            if (bar.Value > 0)
                canvas.FillRoundedRectangle(center - width / 2, tip, width, zero - tip, r, r, 0, 0);
            else if (bar.Value < 0)
                canvas.FillRoundedRectangle(center - width / 2, zero, width, tip - zero, 0, 0, r, r);

            canvas.FillColor = Theme.Palette.Get("Danger");
            for (var w = 0; w < Math.Min(bar.Wickets, 3); w++)
                canvas.FillCircle(center, Math.Min(zero, tip) - 7 - w * 10, 4);
            canvas.Alpha = 1f;

            if (i % labelEvery != 0)
                continue;
            canvas.FontColor = Muted;
            canvas.FontSize = 11;
            canvas.DrawString(bar.Label, center - 16, plot.Bottom + 5, 32, 16, HorizontalAlignment.Center, VerticalAlignment.Center);
        }

        if (picked < 0)
            return;
        var hit = bars[picked];
        var text = Tint is null
            ? $"{Math.Abs(hit.Value):0.#} runs {(hit.Value >= 0 ? "above" : "below")} the average over"
            : $"{hit.Value:0} run{(hit.Value == 1 ? "" : "s")}";
        var lines = new List<(Color?, string)> { (null, text) };
        if (hit.Wickets > 0)
            lines.Add((Theme.Palette.Get("Danger"), $"{hit.Wickets} wicket{(hit.Wickets == 1 ? "" : "s")}"));
        DrawTooltip(canvas, plot, plot.Left + slot * (picked + 0.5f), $"Over {hit.Label}", lines);
    }
}
