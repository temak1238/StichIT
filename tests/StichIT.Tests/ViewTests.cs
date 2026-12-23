using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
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
        main.FindControl<NumberSlider>("WidthInput")!.Value = 60;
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
        view.Show(new Pattern(100, 100, new byte[10000], [new(Dmc.Find("310")!, 'X')]), null, null);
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

    private static (Window, PatternView, StitchProgress) MarkView(params byte[] cells)
    {
        var p = new Pattern(10, 10, cells.Length > 0 ? cells : new byte[100], [new(Dmc.Find("310")!, 'X'), new(Dmc.Find("666")!, 'O')]);
        var progress = new StitchProgress(p);
        var view = new PatternView();
        var win = new Window { Width = 600, Height = 600, Content = view };
        win.Show();
        view.Show(p, progress, null);
        return (win, view, progress);
    }

    private static Point Cell(PatternView v, int x, int y)
    {
        // Lage wie in PatternView.Fit
        double s = v.CellSize, ox = 34 + (v.Bounds.Width - 42 - 10 * s) / 2, oy = 26 + (v.Bounds.Height - 34 - 10 * s) / 2;
        return new Point(ox + (x + 0.5) * s, oy + (y + 0.5) * s);
    }

    private static void Raise(PatternView view, Pointer p, Point at, RoutedEvent e)
    {
        var win = (Window)TopLevel.GetTopLevel(view)!;
        var props = new PointerPointProperties(e == InputElement.PointerReleasedEvent ? RawInputModifiers.None : RawInputModifiers.LeftMouseButton,
            e == InputElement.PointerPressedEvent ? PointerUpdateKind.LeftButtonPressed : e == InputElement.PointerReleasedEvent ? PointerUpdateKind.LeftButtonReleased : PointerUpdateKind.Other);
        view.RaiseEvent(e == InputElement.PointerPressedEvent ? new PointerPressedEventArgs(view, p, win, at, 0, props, KeyModifiers.None)
            : e == InputElement.PointerReleasedEvent ? new PointerReleasedEventArgs(view, p, win, at, 0, props, KeyModifiers.None, MouseButton.Left)
            : new PointerEventArgs(e, view, p, win, at, 0, props, KeyModifiers.None));
    }

    [Theory]
    [InlineData(PointerType.Pen)]
    [InlineData(PointerType.Touch)]
    [InlineData(PointerType.Mouse)]
    public Task Hand_verschiebt_nur_und_Stiftwerkzeug_hakt_mit_jedem_Zeiger_ab(PointerType type) => Run(() =>
    {
        var (win, view, progress) = MarkView();
        Assert.Equal(StichIT.App.Tool.Hand, view.Tool);
        var a = new Pointer(7, type, true);
        void Swipe()
        {
            Raise(view, a, Cell(view, 1, 2), InputElement.PointerPressedEvent);
            Raise(view, a, Cell(view, 8, 2), InputElement.PointerMovedEvent);
            Raise(view, a, Cell(view, 8, 2), InputElement.PointerReleasedEvent);
        }
        Swipe();
        Assert.Equal(0, progress.Done);
        view.Fit();
        view.Tool = StichIT.App.Tool.Mark;
        Swipe();
        Assert.Equal(8, progress.Done);
        Assert.True(progress.Pattern.Done[21] && progress.Pattern.Done[28] && !progress.Pattern.Done[29]);
        Swipe();   // derselbe Weg noch einmal entfernt die Haken
        Assert.Equal(0, progress.Done);
        win.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task Zweiter_Finger_macht_aus_Abhaken_eine_Zoomgeste_aber_Handballen_stört_den_Stift_nicht() => Run(() =>
    {
        var (win, view, progress) = MarkView();
        view.Tool = StichIT.App.Tool.Mark;
        double before = view.CellSize;
        Pointer a = new(1, PointerType.Touch, true), b = new(2, PointerType.Touch, false), pen = new(3, PointerType.Pen, true);
        Raise(view, a, new(200, 300), InputElement.PointerPressedEvent);
        Assert.Equal(1, progress.Done);
        Raise(view, b, new(300, 300), InputElement.PointerPressedEvent);
        Assert.Equal(0, progress.Done);
        Raise(view, b, new(400, 300), InputElement.PointerMovedEvent);
        Assert.True(view.CellSize > before * 1.5);
        Raise(view, b, new(400, 300), InputElement.PointerReleasedEvent);
        Raise(view, a, new(200, 300), InputElement.PointerReleasedEvent);
        Assert.Equal(0, progress.Done);
        Assert.False(progress.CanUndo);

        view.Fit();
        Raise(view, a, Cell(view, 9, 9), InputElement.PointerPressedEvent);   // Handballen zuerst
        Raise(view, pen, Cell(view, 0, 0), InputElement.PointerPressedEvent);
        Raise(view, b, Cell(view, 5, 9), InputElement.PointerPressedEvent);
        Raise(view, pen, Cell(view, 3, 0), InputElement.PointerMovedEvent);
        Raise(view, pen, Cell(view, 3, 0), InputElement.PointerReleasedEvent);
        Assert.Equal(4, progress.Done);
        Assert.Equal(before, view.CellSize, 3);
        win.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task Zahlenfeld_und_Regler_bleiben_gleich() => Run(() =>
    {
        var n = new NumberSlider { Minimum = 20, Maximum = 999, SliderMaximum = 400, Value = 150 };
        var win = new Window { Content = n };
        win.Show();
        var slider = n.GetVisualDescendants().OfType<Slider>().Single();
        var field = n.GetVisualDescendants().OfType<NumericUpDown>().Single();
        var seen = new List<int>();
        n.ValueChanged += seen.Add;
        slider.Value = 200; Assert.Equal(200m, field.Value);
        field.Value = 87; Assert.Equal(87, slider.Value);
        field.Value = 620; Assert.Equal((620, 400.0), (n.Value, slider.Value));   // über das Reglerende hinaus
        field.Value = null; Assert.Equal(620, n.Value);
        n.Maximum = 300; Assert.Equal((300, 300.0), (n.Value, slider.Value));
        Assert.Equal([200, 87, 620], seen);

        // Eintippen und Enter
        n.Maximum = 999;
        var box = field.GetVisualDescendants().OfType<TextBox>().First();
        box.Focus(); box.SelectAll();
        win.KeyTextInput("245");
        win.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal((245, 245.0), (n.Value, slider.Value));
        win.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task Fortschritt_übersteht_Neustart_und_wird_nicht_ungefragt_verworfen() => Run(async () =>
    {
        var dir = Directory.CreateTempSubdirectory("stichit-test").FullName;
        try
        {
            var main = new MainView(new StateStore(dir));
            var win = new Window { Width = 1280, Height = 800, Content = main };
            win.Show();
            await main.OpenAsync(new MemoryStream(TestImage()), "blume.png");
            main.FindControl<ListBox>("ColorList")!.SelectedIndex = 0;
            main.FindControl<RadioButton>("ToolMark")!.IsChecked = true;
            var pr = main.Progress!;
            for (int y = 0; y < main.Current!.Height * 2 / 3; y++) { pr.Begin(0, y, y % 2 == 0 ? 0 : -1, true); pr.Extend(main.Current.Width - 1, y); pr.End(); }
            int done = pr.Done;
            Assert.True(done > 0 && main.Unsaved);
            Assert.False(main.FindControl<StackPanel>("Options")!.IsVisible);
            Shot(win, "5-abhaken");
            // Die Garnliste rückt nach, wenn die Regler verschwinden
            var list = main.FindControl<ListBox>("ColorList")!;
            var first = list.ContainerFromIndex(0)!;
            Assert.InRange(first.TranslatePoint(default, main)!.Value.Y, 300, 400);
            var view = main.FindControl<PatternView>("View")!;
            main.FindControl<ListBox>("ColorList")!.SelectedIndex = -1;
            for (int i = 0; i < 9; i++) win.MouseWheel(new Point(790, 420), new Vector(0, 1));
            Shot(win, "6-abhaken-nah");

            // Neues Bild: erst fragen, bei „Abbrechen“ bleibt alles
            var open = main.OpenAsync(new MemoryStream(TestImage()), "neu.png");
            Assert.True(main.FindControl<Border>("AskPanel")!.IsVisible);
            Shot(win, "7-frage");
            main.FindControl<Button>("AskCancel")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await open;
            Assert.Same(pr, main.Progress);
            main.SaveState();
            win.Close();

            var again = new MainView(new StateStore(dir));
            await again.RestoreAsync();
            Assert.Equal(done, again.Progress!.Done);
            Assert.True(again.Unsaved);

            open = again.OpenAsync(new MemoryStream(TestImage()), "neu.png");
            again.FindControl<Button>("AskDiscard")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await open;
            Assert.Equal(0, again.Progress!.Done);
            again.SaveState();
        }
        finally { Directory.Delete(dir, true); }
    });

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
