using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SkiaSharp;
using StichIT.App;
using StichIT.Core;
using Xunit.Abstractions;

namespace StichIT.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<StichIT.App.App>().UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont();
}

/// <summary>Oberfläche ohne Bildschirm. STICHIT_TESTBILD = eigenes Foto, STICHIT_BILDER = Ordner für Bildschirmfotos.</summary>
public class ViewTests(ITestOutputHelper log)
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));

    // Func<Task<T>> statt Func<Task>: sonst wartet Dispatch nicht auf das Ende und verschluckt Fehler
    private static Task Run(Func<Task> test) => Session.Dispatch(async () => { await test(); return true; }, CancellationToken.None);

    private static byte[] TestImage()
    {
        if (Environment.GetEnvironmentVariable("STICHIT_TESTBILD") is { Length: > 0 } path) return File.ReadAllBytes(path);
        using var bmp = new SKBitmap(600, 400);
        using (var c = new SKCanvas(bmp))
        using (var paint = new SKPaint { IsAntialias = true })
        {
            c.Clear(new SKColor(120, 180, 230));
            paint.Color = new SKColor(60, 140, 60); c.DrawRect(0, 280, 600, 120, paint);
            paint.Color = new SKColor(250, 205, 40); c.DrawCircle(470, 90, 55, paint);
            paint.Color = new SKColor(200, 30, 40); c.DrawCircle(220, 240, 90, paint);
        }
        using var data = bmp.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static void Shot(Window w, string name)
    {
        var frame = w.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("STICHIT_BILDER") is { Length: > 0 } dir) frame.Save(Path.Combine(dir, name + ".png"), new PngBitmapEncoderOptions());
    }

    [Fact]
    public Task Bild_öffnen_zoomen_antippen_hervorheben() => Run(async () =>
    {
        var main = new MainView();
        var win = new Window { Width = 1280, Height = 800, Content = main };
        win.Show();
        await main.OpenAsync(new MemoryStream(TestImage()), "test.png");
        Assert.NotNull(main.Current);
        var view = main.FindControl<PatternView>("View")!;
        Shot(win, "1-ganz");

        double before = view.CellSize;
        var center = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2), win)!.Value;
        for (int i = 0; i < 9; i++) win.MouseWheel(center, new Vector(0, 1));
        Assert.True(view.CellSize > before * 4);
        Shot(win, "2-nah");

        win.MouseDown(center, MouseButton.Left); win.MouseUp(center, MouseButton.Left);
        Assert.StartsWith("Spalte ", main.FindControl<TextBlock>("Status")!.Text);

        main.FindControl<ListBox>("ColorList")!.SelectedIndex = 0;
        Assert.Equal(0, view.Highlight);
        main.FindControl<RadioButton>("ModeSymbol")!.IsChecked = true;
        Shot(win, "3-symbole-hervorgehoben");

        win.Width = 800; win.Height = 1280;
        view.Fit();
        main.FindControl<ListBox>("ColorList")!.SelectedIndex = -1;
        main.FindControl<RadioButton>("ModeColor")!.IsChecked = true;
        Shot(win, "4-hochkant");
        win.Close();
    });

    [Fact]
    public Task Regler_rechnet_neu_und_Muster_lässt_sich_wieder_öffnen() => Run(async () =>
    {
        var main = new MainView();
        var win = new Window { Width = 1280, Height = 800, Content = main };
        win.Show();
        await main.OpenAsync(new MemoryStream(TestImage()), "test.png");
        main.FindControl<Slider>("WidthSlider")!.Value = 60;
        var sw = Stopwatch.StartNew();
        while ((main.IsBusy || main.Current!.Width != 60) && sw.Elapsed.TotalSeconds < 15) await Task.Delay(20);
        Assert.Equal(60, main.Current!.Width);

        using var file = new MemoryStream();
        PatternFile.Save(main.Current, file);
        var cells = main.Current.Cells;
        file.Position = 0;
        await main.OpenAsync(file, "test.stichit");
        Assert.Equal(cells, main.Current.Cells);
        Assert.False(main.FindControl<StackPanel>("Options")!.IsEnabled);
        win.Close();
    });

    [Fact]
    public Task Zwei_Finger_zoomen_um_die_Mitte() => Session.Dispatch(() =>
    {
        var view = new PatternView();
        var win = new Window { Width = 600, Height = 600, Content = view };
        win.Show();
        view.Show(new Pattern(100, 100, new byte[10000], [new(Dmc.Find("310")!, 'X')]), null);
        double before = view.CellSize;
        Pointer a = new(101, PointerType.Touch, true), b = new(102, PointerType.Touch, false);
        void Send(Pointer p, Point at, Avalonia.Interactivity.RoutedEvent e) => view.RaiseEvent(e == InputElement.PointerPressedEvent
            ? new PointerPressedEventArgs(view, p, win, at, 0, new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None)
            : new PointerEventArgs(e, view, p, win, at, 0, new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
        Send(a, new(250, 300), InputElement.PointerPressedEvent);
        Send(b, new(350, 300), InputElement.PointerPressedEvent);
        Send(a, new(200, 300), InputElement.PointerMovedEvent);
        Send(b, new(400, 300), InputElement.PointerMovedEvent);
        Assert.InRange(view.CellSize / before, 1.95, 2.05);
        win.Close();
    }, CancellationToken.None);

    [Fact]
    public void Großes_Muster_zeichnet_und_rechnet_schnell_genug()
    {
        var rnd = new Random(3);
        var px = new byte[3000 * 3000 * 4];
        rnd.NextBytes(px);
        for (int i = 3; i < px.Length; i += 4) px[i] = 255;
        var sw = Stopwatch.StartNew();
        var p = PatternConverter.Convert(new RgbaImage(3000, 3000, px), new ConvertOptions(300, 60));
        log.WriteLine($"Umwandlung 9 MP → 300 × 300, 60 Farben: {sw.ElapsedMilliseconds} ms");
        Assert.True(sw.Elapsed.TotalSeconds < 20);

        using var bmp = new SKBitmap(2560, 1600);
        using var canvas = new SKCanvas(bmp);
        var scene = new PatternScene(p, ViewMode.Both, -1, null);
        foreach (float s in new[] { 5f, 8f, 24f })
        {
            scene.Draw(canvas, 2560, 1600, s, 0, 0);
            sw.Restart();
            for (int i = 0; i < 5; i++) scene.Draw(canvas, 2560, 1600, s, -i, -i);
            log.WriteLine($"Zeichnen 2560 × 1600 (nur CPU), Kästchen {s}: {sw.ElapsedMilliseconds / 5.0:0} ms");
        }
    }
}
