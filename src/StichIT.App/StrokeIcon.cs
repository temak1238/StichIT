using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace StichIT.App;

/// <summary>Liniensymbol in der Textfarbe seiner Umgebung, gezeichnet auf 24 × 24.</summary>
public sealed class StrokeIcon : Control
{
    public static readonly StyledProperty<string> KindProperty = AvaloniaProperty.Register<StrokeIcon, string>(nameof(Kind), "");
    public string Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }

    private static readonly Dictionary<string, Geometry> Shapes = new Dictionary<string, string>
    {
        ["menu"] = "M4 6H20M4 12H20M4 18H20",
        ["hand"] = "M8 13V5.5A1.5 1.5 0 0 1 11 5.5V12M11 5.5V3.5A1.5 1.5 0 0 1 14 3.5V12M14 5.5A1.5 1.5 0 0 1 17 5.5V12M17 7.5A1.5 1.5 0 0 1 20 7.5V16A6 6 0 0 1 14 22H12A6 6 0 0 1 7 19.3L3.3 14A1.5 1.5 0 0 1 5.7 12.2L8 14.5",
        ["check"] = "M4 12.5L9 17.5L20 6.5",
        ["pen"] = "M4 20L5 16L16.5 4.5A2.1 2.1 0 0 1 19.5 7.5L8 19ZM14.5 6.5L17.5 9.5",
        ["line"] = "M6.4 17.6L17.6 6.4M3 19A2 2 0 1 0 7 19A2 2 0 1 0 3 19M17 5A2 2 0 1 0 21 5A2 2 0 1 0 17 5",
        ["erase"] = "M19 20H9L4 15A2 2 0 0 1 4 12.2L12.2 4A2 2 0 0 1 15 4L20 9A2 2 0 0 1 20 11.8L12 20M8 8L16 16",
        ["fill"] = "M4 12L11 5L18 12L11 19ZM11 5L8.5 2.5M4 12H18M20.5 15.5S22 17.5 22 18.5A1.5 1.5 0 0 1 19 18.5C19 17.5 20.5 15.5 20.5 15.5Z",
        ["drop"] = "M11 7L17 13M13.7 6.3L4 16V20H8L17.7 10.3M13.7 6.3L15.7 4.3A2.8 2.8 0 0 1 19.7 8.3L17.7 10.3",
        ["undo"] = "M9 14L4 9L9 4M4 9H14.5A5.5 5.5 0 0 1 14.5 20H11",
        ["redo"] = "M15 14L20 9L15 4M20 9H9.5A5.5 5.5 0 0 0 9.5 20H13",
        ["eye"] = "M2 12S5.6 5 12 5S22 12 22 12S18.4 19 12 19S2 12 2 12ZM9 12A3 3 0 1 0 15 12A3 3 0 1 0 9 12",
        ["fit"] = "M4 9V4H9M20 9V4H15M4 15V20H9M20 15V20H15",
        ["sun"] = "M8 12A4 4 0 1 0 16 12A4 4 0 1 0 8 12M12 3V4.5M12 19.5V21M3 12H4.5M19.5 12H21M5.6 5.6L6.7 6.7M17.3 17.3L18.4 18.4M5.6 18.4L6.7 17.3M17.3 6.7L18.4 5.6",
        ["moon"] = "M20 14.5A8.5 8.5 0 0 1 9.5 4A8.5 8.5 0 1 0 20 14.5Z",
        ["plus"] = "M12 5V19M5 12H19",
        ["swap"] = "M4 8H18L14.5 4.5M20 16H6L9.5 19.5",
        ["photo"] = "M4 5H20V19H4ZM4 16L9 11L13 15L16 12L20 16M15.5 9.4V9.6",
        ["grid"] = "M4 4H20V20H4ZM4 9.3H20M4 14.7H20M9.3 4V20M14.7 4V20",
        ["save"] = "M5 4H16L20 8V20H4V5A1 1 0 0 1 5 4ZM8 4V9H15V4M8 20V14H16V20",
        ["pdf"] = "M6 3H14L19 8V21H6ZM14 3V8H19M9 13H16M9 17H16",
        ["side"] = "M4 5H20V19H4ZM10 5V19",
        ["clear"] = "M6 6L18 18M18 6L6 18",
    }.ToDictionary(k => k.Key, k => (Geometry)Geometry.Parse(k.Value));

    static StrokeIcon() => AffectsRender<StrokeIcon>(KindProperty, TextElement.ForegroundProperty);

    public StrokeIcon() { Width = Height = 22; IsHitTestVisible = false; }

    public override void Render(DrawingContext context)
    {
        if (!Shapes.TryGetValue(Kind, out var shape)) return;
        double s = Math.Min(Bounds.Width, Bounds.Height) / 24;
        var pen = new Pen(TextElement.GetForeground(this), Kind == "check" ? 2.4 : 1.8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        using (context.PushTransform(Matrix.CreateScale(s, s))) context.DrawGeometry(null, pen, shape);
    }
}
