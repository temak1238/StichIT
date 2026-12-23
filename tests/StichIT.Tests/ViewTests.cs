using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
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
    internal static Task Run(Func<Task> test) => Session.Dispatch(async () => { await test(); return true; }, CancellationToken.None);

    internal static byte[] TestImage()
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

    private static void Go(MainView main, Step step) => main.FindControl<RadioButton>("Step" + step)!.IsChecked = true;

    internal static void Shot(Window w, string name)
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
        Assert.Equal(Step.Photo, main.Step);
        Shot(win, "0-foto");
        Go(main, Step.Pattern);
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
        main.FindControl<ListBox>("ModeBox")!.SelectedIndex = 1;
        Shot(win, "3-symbole-hervorgehoben");

        win.Width = 800; win.Height = 1280;
        view.Fit();
        main.FindControl<ListBox>("ColorList")!.SelectedIndex = -1;
        main.FindControl<ListBox>("ModeBox")!.SelectedIndex = 0;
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
        // Das Foto kam mit: Größe lässt sich weiter ändern, ohne es neu zu öffnen
        Assert.True(main.FindControl<WrapPanel>("Options")!.IsEnabled);
        Assert.Equal(60, main.FindControl<NumberSlider>("WidthInput")!.Value);
        Assert.False(main.IsBusy);
        main.FindControl<NumberSlider>("WidthInput")!.Value = 45;
        sw.Restart();
        while ((main.IsBusy || main.Current!.Width != 45) && sw.Elapsed.TotalSeconds < 15) await Task.Delay(20);
        Assert.Equal(45, main.Current!.Width);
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

    private static (Window, PatternView, PatternEditor) MarkView(params byte[] cells)
    {
        var p = new Pattern(10, 10, cells.Length > 0 ? cells : new byte[100], [new(Dmc.Find("310")!, 'X'), new(Dmc.Find("666")!, 'O')]);
        var progress = new PatternEditor(p);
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
            Go(main, Step.Stitch);
            main.FindControl<ListBox>("ColorList")!.SelectedIndex = 0;
            main.FindControl<RadioButton>("ToolMark")!.IsChecked = true;
            var pr = main.Editor!;
            for (int y = 0; y < main.Current!.Height * 2 / 3; y++) { pr.Begin(StrokeKind.Mark, 0, y, y % 2 == 0 ? 0 : -1, true); pr.Extend(main.Current.Width - 1, y); pr.End(); }
            int done = pr.Done;
            Assert.True(done > 0 && main.Unsaved);
            Assert.False(main.FindControl<WrapPanel>("Options")!.IsEnabled);
            Shot(win, "5-abhaken");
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
            Assert.Same(pr, main.Editor);
            main.SaveState();
            win.Close();

            var again = new MainView(new StateStore(dir));
            await again.RestoreAsync();
            Assert.Equal(done, again.Editor!.Done);
            Assert.True(again.Unsaved);
            Assert.Equal(Step.Stitch, again.Step);   // dort weiter, wo man aufgehört hat
            Assert.True(again.FindControl<ListBoxItem>("ModePhoto")!.IsEnabled);
            Assert.True(again.FindControl<Button>("Reconvert")!.IsVisible);
            Assert.Single(Directory.GetFiles(dir, "foto-*"));

            open = again.OpenAsync(new MemoryStream(TestImage()), "neu.png");
            again.FindControl<Button>("AskSecondary")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await open;
            Assert.Equal(0, again.Editor!.Done);
            again.SaveState();
        }
        finally { Directory.Delete(dir, true); }
    });

    [Fact]
    public Task Malen_Füllen_Pipette_und_Garnauswahl() => Run(async () =>
    {
        var main = new MainView();
        var win = new Window { Width = 1280, Height = 800, Content = main };
        win.Show();
        await main.OpenAsync(new MemoryStream(TestImage()), "blume.png");
        Go(main, Step.Pattern);
        var view = main.FindControl<PatternView>("View")!;
        var ed = main.Editor!;
        var p = main.Current!;
        var list = main.FindControl<ListBox>("ColorList")!;
        void Click(string name) => main.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (int i = 0; i < 9; i++) win.MouseWheel(new Point(790, 420), new Vector(0, 1));
        Shot(win, "8-vorher");

        // Neues Garn über die Suche, danach ist Malen aktiv und das Garn gewählt
        Click("AddThread");
        main.FindControl<TextBox>("PickSearch")!.Text = "70";
        Shot(win, "9-garnauswahl");
        var pick = main.FindControl<ListBox>("PickList")!;
        pick.SelectedItem = pick.Items.OfType<ThreadRow>().First(r => r.Thread.Id == "704");
        await Task.Delay(50);
        Assert.Equal(StichIT.App.Tool.Paint, view.Tool);
        int slot = view.PaintColor;
        Assert.Equal("704", p.Colors[slot].Thread.Id);
        Assert.Equal(-1, view.Highlight);

        win.MouseDown(new Point(600, 300), MouseButton.Left);
        win.MouseMove(new Point(900, 520)); win.MouseUp(new Point(900, 520), MouseButton.Left);
        int painted = ed.TotalByColor[slot];
        Assert.InRange(painted, 10, 60);
        Shot(win, "10-gemalt");

        main.FindControl<RadioButton>("ToolErase")!.IsChecked = true;
        win.MouseDown(new Point(600, 600), MouseButton.Left);
        win.MouseMove(new Point(900, 600)); win.MouseUp(new Point(900, 600), MouseButton.Left);
        Assert.True(ed.Total < p.Cells.Length);

        // Füllen wirkt beim Antippen, Ziehen verschiebt nur
        main.FindControl<RadioButton>("ToolFill")!.IsChecked = true;
        int version = ed.Version;
        win.MouseDown(new Point(700, 600), MouseButton.Left);
        win.MouseMove(new Point(740, 600)); win.MouseMove(new Point(700, 600)); win.MouseUp(new Point(700, 600), MouseButton.Left);
        Assert.Equal(version, ed.Version);
        win.MouseDown(new Point(700, 600), MouseButton.Left); win.MouseUp(new Point(700, 600), MouseButton.Left);
        Assert.Equal(p.Cells.Length, ed.Total);
        Shot(win, "11-gefüllt");

        // Abhaken filtert nicht versehentlich nach der Malfarbe
        Go(main, Step.Stitch);
        main.FindControl<RadioButton>("ToolMark")!.IsChecked = true;
        Assert.Equal(-1, view.Highlight);
        Go(main, Step.Pattern);
        Assert.Equal(StichIT.App.Tool.Hand, view.Tool);
        main.FindControl<RadioButton>("ToolPick")!.IsChecked = true;
        win.MouseDown(new Point(1000, 300), MouseButton.Left); win.MouseUp(new Point(1000, 300), MouseButton.Left);
        Assert.Equal(StichIT.App.Tool.Paint, view.Tool);
        Assert.NotEqual(slot, view.PaintColor);

        // Ersetzen durch ein vorhandenes Garn legt zusammen
        int rows = list.ItemCount;
        Click("ReplaceThread");
        Shot(win, "12-ersetzen");
        pick.SelectedItem = pick.Items.OfType<ThreadRow>().First(r => r.Thread.Id == "704");
        await Task.Delay(50);
        Assert.Equal(rows - 1, list.ItemCount);
        Assert.Equal(slot, view.PaintColor);
        while (ed.CanUndo) Click("Undo");
        Assert.True(main.FindControl<WrapPanel>("Options")!.IsEnabled);

        // Neu umwandeln fragt nach und verwirft
        ed.Fill(0, 0, view.PaintColor >= 0 ? view.PaintColor : p.Colors.Count - 1);
        Assert.False(main.FindControl<WrapPanel>("Options")!.IsEnabled);
        Click("Reconvert");
        Click("AskSecondary");   // Verwerfen
        var sw = Stopwatch.StartNew();
        while ((main.IsBusy || main.Editor == null || main.Editor == ed) && sw.Elapsed.TotalSeconds < 15) await Task.Delay(20);
        Assert.False(main.Editor!.CanUndo);
        Assert.True(main.FindControl<WrapPanel>("Options")!.IsEnabled);
        win.Close();
    });

    [Fact]
    public Task Teil_und_Rückstiche_zeichnen_und_Menüknopf_bleibt_links() => Run(async () =>
    {
        var main = new MainView();
        var win = new Window { Width = 1280, Height = 800, Content = main };
        win.Show();
        await main.OpenAsync(new MemoryStream(TestImage()), "blume.png");
        Go(main, Step.Pattern);
        var view = main.FindControl<PatternView>("View")!;
        var ed = main.Editor!;
        var p = main.Current!;
        T Get<T>(string name) where T : Control => main.FindControl<T>(name)!;
        for (int i = 0; i < 13; i++) win.MouseWheel(new Point(790, 420), new Vector(0, 1));
        void Drag(double x1, double y1, double x2, double y2)
        {
            win.MouseDown(new Point(x1, y1), MouseButton.Left); win.MouseMove(new Point((x1 + x2) / 2, (y1 + y2) / 2));
            win.MouseMove(new Point(x2, y2)); win.MouseUp(new Point(x2, y2), MouseButton.Left);
        }

        Get<RadioButton>("ToolPaint").IsChecked = true;
        Assert.True(Get<ListBox>("ShapeBox").IsVisible);
        var pale = ed.AddThread(Dmc.Find("444")!); var red = ed.AddThread(Dmc.Find("666")!);
        void Choose(int slot) => Get<ListBox>("ColorList").SelectedItem = Get<ListBox>("ColorList").Items.OfType<ColorRow>().First(r => r.Slot == slot);
        Choose(pale);
        Get<ListBox>("ShapeBox").SelectedIndex = (int)StitchShape.HalfUp; Drag(500, 250, 800, 250);
        Get<ListBox>("ShapeBox").SelectedIndex = (int)StitchShape.HalfDown; Drag(500, 320, 800, 320);
        Choose(red);
        Get<ListBox>("ShapeBox").SelectedIndex = (int)StitchShape.Quarter; Drag(500, 180, 800, 180); Drag(500, 390, 800, 390);   // eigene Reihen, sonst verdrängen sie die halben Stiche
        Assert.Contains(p.PartStitches, s => s.Kind == PartKind.HalfUp && s.Color == pale);
        Assert.Contains(p.PartStitches, s => s.Kind == PartKind.HalfDown);
        Assert.Contains(p.PartStitches, s => s.Kind is >= PartKind.QuarterTopLeft && s.Color == red);

        Get<RadioButton>("ToolLine").IsChecked = true;
        Assert.True(Get<ListBox>("SnapBox").IsVisible && !Get<ListBox>("ShapeBox").IsVisible);
        Drag(500, 480, 800, 480); Drag(800, 480, 900, 640); Drag(900, 640, 500, 480);
        Assert.Equal(3, p.BackStitches.Count);
        Assert.All(p.BackStitches, l => Assert.Equal(0, l.X1 % 2 + l.Y1 % 2 + l.X2 % 2 + l.Y2 % 2));
        Assert.Equal(3, p.BackStitches.SelectMany(l => new[] { (l.X1, l.Y1), (l.X2, l.Y2) }).Distinct().Count());   // Dreieck schließt sich
        win.MouseDown(new Point(1000, 300), MouseButton.Left); win.MouseMove(new Point(1100, 560));
        Assert.Equal(3, p.BackStitches.Count);
        Shot(win, "13-teil-und-rückstiche");
        win.MouseUp(new Point(1100, 560), MouseButton.Left);

        Get<Button>("Print").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Contains("Seiten A4", Get<TextBlock>("PrintInfo").Text);
        Shot(win, "17-pdf-dialog");
        Get<Button>("PrintCancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Get<ListBox>("ModeBox").SelectedIndex = 1;
        Shot(win, "14-nur-symbole");
        Get<ListBox>("ModeBox").SelectedIndex = 2;

        // Rückstiche radieren lässt die Stiche darunter stehen
        Get<RadioButton>("ToolErase").IsChecked = true;
        Get<ListBox>("EraseBox").SelectedIndex = 1;
        int total = ed.Total;
        Drag(1050, 300, 1050, 560);
        Assert.Equal((3, total), (p.BackStitches.Count, ed.Total));

        // ☰ bleibt an derselben Stelle ganz links, auch ohne Garnliste und hochkant
        var menu = Get<Button>("MenuButton");
        Rect Area(Control c) => new(c.TranslatePoint(default, main)!.Value, c.Bounds.Size);
        win.CaptureRenderedFrame();
        var open = Area(menu);
        Assert.InRange(open.X, 0, 20);
        Get<Button>("ToggleSide").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        win.CaptureRenderedFrame();
        Assert.False(Get<Border>("Side").IsVisible);
        Assert.Equal(open, Area(menu));
        Shot(win, "15-liste-zu");
        Get<Button>("ToggleSide").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        // Übliche Größen eines 11-Zoll-Tablets je nach Skalierung: nichts ragt hinaus oder überlappt
        foreach (var (w, h) in new[] { (800, 1280), (711, 1138), (1138, 711), (1280, 800) })
        {
            win.Width = w; win.Height = h;
            await Task.Delay(30);   // Die Fenstergröße kommt erst mit der nächsten Nachricht an
            Assert.Equal((w, h), (main.Bounds.Width, main.Bounds.Height));
            Go(main, Step.Pattern);
            Get<RadioButton>("ToolPaint").IsChecked = true;
            win.CaptureRenderedFrame();
            Shot(win, $"16-muster-{w}x{h}");
            Assert.Equal(open, Area(menu));
            Assert.Equal(w < h ? w : w - 276, view.Bounds.Width);
            Rect Seen(Control c)
            {
                var a = c.TranslatePoint(default, main)!.Value; var b = c.TranslatePoint(new Point(c.Bounds.Width, c.Bounds.Height), main)!.Value;
                return new Rect(a, b);
            }
            foreach (var name in new[] { "Toolbar", "ShapeBox", "FitButton", "ColorList", "Undo", "StepPhoto" })
            {
                var a = Seen(Get<Control>(name));
                Assert.True(a.X >= 0 && a.Right <= w + 0.5 && a.Bottom <= h + 0.5, $"{w} × {h} {name}: {a}");
            }
            Assert.True(Seen(Get<Control>("StepStitch")).Right < Seen(Get<Control>("Undo")).X, $"{w} × {h}: Schritte liegen auf den Knöpfen");
            Go(main, Step.Photo);
            win.CaptureRenderedFrame();
            Shot(win, $"17-foto-{w}x{h}");
            Assert.True(Seen(Get<Control>("NextStep")).Right <= w);
        }
        win.Close();
    });

    [Theory]
    [InlineData(4)]
    [InlineData(20)]
    public void Abgehakt_ist_auf_jeder_Garnfarbe_zu_erkennen(int cell)
    {
        foreach (var t in Dmc.Threads)
        {
            var p = new Pattern(20, 10, new byte[200], [new(t, 'X')]);
            for (int i = 0; i < 200; i++) p.Done[i] = i % 20 < 10;
            using var bmp = new SKBitmap(20 * cell, 10 * cell);
            using (var c = new SKCanvas(bmp)) new PatternScene(p, ViewMode.Color, -1, null).Draw(c, bmp.Width, bmp.Height, cell, 0, 0, PatternScene.DoneMask(p));
            // Hell- und Dunkelanteile zweier Felder vergleichen, abseits der Lineale
            (double Mean, double Spread) Look(int x0)
            {
                var v = new List<double>();
                for (int y = 8 * cell; y < 9 * cell; y++) for (int x = x0 * cell; x < (x0 + 1) * cell; x++) v.Add(bmp.GetPixel(x, y).ToLuma());
                return (v.Average(), v.Max() - v.Min());
            }
            // 30 Punkte Lineal links: mit kleinen Kästchen erst dahinter messen
            var done = Look(9); var open = Look(15);
            Assert.True(Math.Abs(done.Mean - open.Mean) > 0.12 || done.Spread - open.Spread > 0.2, $"DMC {t.Id}: {done} / {open}");
        }
    }

    [Fact]
    public void PDF_hat_Übersicht_Garnliste_und_alle_Musterseiten()
    {
        var (img, _) = ImageLoader.Load(new MemoryStream(TestImage()));
        var p = PatternConverter.Convert(img, new ConvertOptions(120, 40));
        var ed = new PatternEditor(p);
        ed.Begin(StrokeKind.Paint, 5, 5, 1, null, StitchShape.HalfUp); ed.Extend(15, 5); ed.End();
        ed.Begin(StrokeKind.Paint, 10, 14, 2, null, StitchShape.Quarter); ed.Extend(30, 14); ed.End();
        ed.AddLine(new BackStitch(10, 20, 40, 60, 3)); ed.AddLine(new BackStitch(90, 30, 120, 30, 3));   // läuft über den Seitenrand
        ed.Begin(StrokeKind.Mark, 0, 0); ed.Extend(119, 0); ed.End();

        var o = new PrintOptions("Blumenwiese am Morgen", true, 3.3, 14, 2, false);
        var print = new PatternPrint(p.Clone(), o);
        Assert.Equal((50, 70), (print.Columns, print.Rows));
        int charts = 3 * ((p.Height + 69) / 70), lists = (p.Colors.Count + 33) / 34;
        Assert.Equal(1 + lists + charts, print.PageCount);
        using var pdf = new MemoryStream();
        var sw = Stopwatch.StartNew();
        print.WritePdf(pdf);
        log.WriteLine($"PDF: {print.PageCount} Seiten, {pdf.Length / 1024} KB, {sw.ElapsedMilliseconds} ms");
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf.ToArray(), 0, 4));
        Assert.Equal(1, new PatternPrint(p, o with { ListOnly = true }).PageCount - (lists - 1));

        if (Environment.GetEnvironmentVariable("STICHIT_BILDER") is not { Length: > 0 } dir) return;
        File.WriteAllBytes(Path.Combine(dir, "probe.pdf"), pdf.ToArray());
        void Page(PatternPrint pr, int n, string name)
        {
            using var bmp = new SKBitmap(1190, 1684);
            using (var c = new SKCanvas(bmp)) { c.Clear(SKColors.White); c.Scale(2); pr.Draw(c, n); }
            using var data = bmp.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), data.ToArray());
        }
        Page(print, 0, "pdf-1-übersicht"); Page(print, 1, "pdf-2-garnliste"); Page(print, 1 + lists, "pdf-3-muster");
        Page(new PatternPrint(p, o with { Color = false }), 1 + lists, "pdf-4-schwarzweiß");
    }

    [Fact]
    public Task Neu_erzeugen_überschreibt_die_gespeicherte_Datei_nicht() => Run(async () =>
    {
        var dir = Directory.CreateTempSubdirectory("stichit-test").FullName;
        try
        {
            var main = new MainView();
            var win = new Window { Width = 1280, Height = 800, Content = main };
            win.Show();
            await main.OpenAsync(new MemoryStream(TestImage()), "blume.png");
            var path = Path.Combine(dir, "blume.stichit");
            using (var f = File.Create(path)) PatternFile.Save(main.Current!, f);
            var file = await win.StorageProvider.TryGetFileFromPathAsync(path);
            Assert.NotNull(file);
            await main.OpenAsync(new MemoryStream(File.ReadAllBytes(path)), "blume.stichit", file);
            Assert.Equal(("blume", true), main.SaveTarget);

            void Click(string name) => main.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            async Task New(PatternEditor old)
            {
                var sw = Stopwatch.StartNew();
                while ((main.IsBusy || main.Editor == null || main.Editor == old) && sw.Elapsed.TotalSeconds < 15) await Task.Delay(20);
                Assert.NotSame(old, main.Editor);
            }
            var ed = main.Editor!;
            ed.Begin(StrokeKind.Mark, 0, 0); ed.Extend(20, 0); ed.End();

            Click("Reconvert");
            Click("AskCancel");
            await Task.Delay(50);
            Assert.Same(ed, main.Editor);
            Assert.True(main.SaveTarget.HasFile);

            Click("Reconvert");
            Assert.Equal("Vorher speichern", main.FindControl<Button>("AskPrimary")!.Content);
            Click("AskPrimary");
            await New(ed);
            Assert.Equal(0, main.Editor!.Done);
            Assert.Equal(("blume 2", false), main.SaveTarget);
            using (var f = File.OpenRead(path)) Assert.Equal(21, PatternFile.Load(f).Done.Count(d => d));   // Haken stehen in der alten Datei
            win.Close();
        }
        finally { Directory.Delete(dir, true); }
    });

    [Fact]
    public void Foto_Ansicht_zeigt_dieselben_Farben_wie_die_Umwandlung_sieht()
    {
        var (img, photo) = ImageLoader.Load(new MemoryStream(TestImage()));
        var a = new PhotoAdjust(0.2, 0.1, 0.5, 0.6, 25, 30);
        var expected = a.Apply(img);
        using var bmp = SKBitmap.FromImage(ImageLoader.Adjusted(photo, a));
        Assert.Equal((expected.Width, expected.Height), (bmp.Width, bmp.Height));
        for (int i = 0; i < 500; i++)
        {
            int x = i * 7919 % bmp.Width, y = i * 104729 % bmp.Height, at = (y * bmp.Width + x) * 4;
            var c = bmp.GetPixel(x, y);
            Assert.InRange(Math.Abs(c.Red - expected.Pixels[at]) + Math.Abs(c.Green - expected.Pixels[at + 1]) + Math.Abs(c.Blue - expected.Pixels[at + 2]), 0, 6);
        }
    }

    [Fact]
    public Task Foto_anpassen_zuschneiden_und_wieder_öffnen() => Run(async () =>
    {
        var dir = Directory.CreateTempSubdirectory("stichit-test").FullName;
        try
        {
            var main = new MainView(new StateStore(dir));
            var win = new Window { Width = 1280, Height = 800, Content = main };
            win.Show();
            await main.OpenAsync(new MemoryStream(TestImage()), "blume.png");
            T Get<T>(string name) where T : Control => main.FindControl<T>(name)!;
            void Click(string name) => Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            async Task Wait(Pattern old)
            {
                var sw = Stopwatch.StartNew();
                while ((main.IsBusy || main.Current == old) && sw.Elapsed.TotalSeconds < 15) await Task.Delay(20);
                Assert.NotSame(old, main.Current);
            }
            var before = main.Current!;
            var first = before;
            var crop = Get<CropView>("Crop");
            win.CaptureRenderedFrame();
            Point At(double x, double y) => crop.TranslatePoint(new Point(crop.PhotoArea.X + x * crop.PhotoArea.Width, crop.PhotoArea.Y + y * crop.PhotoArea.Height), win)!.Value;
            void Drag(Point a, Point b) { win.MouseDown(a, MouseButton.Left); win.MouseMove(b); win.MouseUp(b, MouseButton.Left); }
            Drag(At(0, 0), At(0.2, 0.1));
            Drag(At(1, 1), At(0.8, 0.6));
            var a = crop.Adjust;
            Assert.Equal((0.2, 0.1, 0.6, 0.5), (Math.Round(a.X, 2), Math.Round(a.Y, 2), Math.Round(a.Width, 2), Math.Round(a.Height, 2)));
            Drag(At(0.5, 0.35), At(0.9, 0.35));   // verschieben stößt am Rand an, die Größe bleibt
            Assert.Equal((0.4, 0.6), (Math.Round(crop.Adjust.X, 2), Math.Round(crop.Adjust.Width, 2)));
            Drag(At(0.7, 0.1), At(0.7, 2));       // Kante über die andere hinweg: ein kleiner Rest bleibt
            Assert.True(crop.Adjust.Height >= 0.049);
            crop.Adjust = a;
            before = main.Current!;
            Get<NumberSlider>("BrightnessInput").Value = 20; Get<NumberSlider>("ContrastInput").Value = 25;
            var stop = Stopwatch.StartNew();
            while ((main.IsBusy || main.Current!.Source!.Options.Adjust is not { Contrast: 25 }) && stop.Elapsed.TotalSeconds < 15) await Task.Delay(20);
            Shot(win, "18-foto-anpassen");
            var p = main.Current!;
            Assert.Equal((20, 25), (p.Source!.Options.Adjust!.Brightness, p.Source.Options.Adjust.Contrast));
            Assert.NotEqual(first.Height, p.Height);
            Go(main, Step.Pattern);
            Shot(win, "19-nach-anpassen");
            Get<ListBox>("ModeBox").SelectedIndex = 3;
            Shot(win, "20-foto-ansicht");
            Get<ListBox>("ModeBox").SelectedIndex = 2;

            // Zurücksetzen und wieder einstellen
            Go(main, Step.Photo);
            Click("AdjustReset");
            await Wait(p);
            Assert.Null(main.Current!.Source!.Options.Adjust);
            Assert.Equal(first.Cells, main.Current.Cells);
            p = main.Current;
            Get<NumberSlider>("BrightnessInput").Value = 20;
            await Wait(p);
            p = main.Current!;

            // Nach dem Abhaken ist das Foto gesperrt
            main.Editor!.Begin(StrokeKind.Mark, 0, 0); main.Editor.End();
            Assert.False(crop.IsEffectivelyEnabled);
            Get<NumberSlider>("BrightnessInput").Value = 50;
            await Task.Delay(400);
            Assert.Same(p, main.Current);
            Shot(win, "22-foto-gesperrt");
            main.Editor.Undo();
            Assert.True(crop.IsEffectivelyEnabled);

            // Nach dem Neustart geht es mit denselben Einstellungen weiter
            main.SaveState();
            win.Close();
            var again = new MainView(new StateStore(dir));
            var win2 = new Window { Width = 800, Height = 1280, Content = again };
            win2.Show();
            await again.RestoreAsync();
            Assert.Equal(p.Cells, again.Current!.Cells);
            Assert.Equal(Step.Pattern, again.Step);
            Go(again, Step.Photo);
            Assert.Equal(p.Source!.Options.Adjust, again.FindControl<CropView>("Crop")!.Adjust);
            Shot(win2, "21-anpassen-hochkant");
            win2.Close();
        }
        finally { Directory.Delete(dir, true); }
    });

    [Fact]
    public Task Hell_und_dunkel_umschalten_und_merken() => Run(async () =>
    {
        var dir = Directory.CreateTempSubdirectory("stichit-test").FullName;
        var app = Application.Current!;
        try
        {
            var store = new StateStore(dir);
            Assert.Null(store.DarkTheme);
            app.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            var main = new MainView(store);
            var win = new Window { Width = 1280, Height = 800, Content = main };
            win.Show();
            Shot(win, "23-start-dunkel");
            main.FindControl<ListBox>("DesignBox")!.SelectedIndex = 1;
            Assert.False(new StateStore(dir).DarkTheme);
            Shot(win, "24-start-hell");
            await main.OpenAsync(new MemoryStream(TestImage()), "blume.png");
            Shot(win, "25-foto-hell");
            Go(main, Step.Pattern);
            main.FindControl<RadioButton>("ToolPaint")!.IsChecked = true;
            Shot(win, "26-muster-hell");
            Go(main, Step.Stitch);
            Shot(win, "27-sticken-hell");
            using (var frame = win.CaptureRenderedFrame()!)
            using (var mem = new MemoryStream())
            {
                frame.Save(mem, new PngBitmapEncoderOptions()); mem.Position = 0;
                using var bmp = SKBitmap.Decode(mem);
                Assert.True(bmp.GetPixel(140, 780).ToLuma() > 0.9f);   // Seitenleiste
                Assert.True(bmp.GetPixel(290, 700).ToLuma() > 0.8f);   // Grund neben dem Muster
            }
            main.FindControl<ListBox>("DesignBox")!.SelectedIndex = 2;
            Assert.True(new StateStore(dir).DarkTheme);
            Shot(win, "28-sticken-dunkel");
            Go(main, Step.Pattern);
            main.FindControl<RadioButton>("ToolPaint")!.IsChecked = true;
            Shot(win, "29-muster-dunkel");
            Go(main, Step.Photo);
            Shot(win, "30-foto-dunkel");
            // Zurück auf „Automatisch“: wieder wie das Gerät, auch nach einem Neustart
            main.FindControl<ListBox>("DesignBox")!.SelectedIndex = 0;
            Assert.Equal(Avalonia.Styling.ThemeVariant.Default, app.RequestedThemeVariant);
            Assert.Null(new StateStore(dir).DarkTheme);
            win.Close();
        }
        finally { app.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark; Directory.Delete(dir, true); }
    });

    [Fact]
    public Task Menü_öffnet_sich_und_schließt_nach_der_Wahl() => Run(async () =>
    {
        var main = new MainView();
        var win = new Window { Width = 1280, Height = 800, Content = main };
        win.Show();
        await main.OpenAsync(new MemoryStream(TestImage()), "blume.png");
        Go(main, Step.Pattern);
        T Get<T>(string name) where T : Control => main.FindControl<T>(name)!;
        foreach (var (item, shot) in new[] { ("SaveAs", "31-menü"), ("ModeBox", "32-menü-ohne-liste") })
        {
            var flyout = Get<Button>("MenuButton").Flyout!;
            flyout.ShowAt(Get<Button>("MenuButton"));
            await Task.Delay(50);
            Assert.True(flyout.IsOpen);
            Assert.True(Get<Control>(item).IsEffectivelyEnabled);
            var popup = TopLevel.GetTopLevel(Get<Control>(item))!;
            var frame = popup.CaptureRenderedFrame();
            if (frame != null && Environment.GetEnvironmentVariable("STICHIT_BILDER") is { Length: > 0 } dir) frame.Save(Path.Combine(dir, shot + ".png"), new PngBitmapEncoderOptions());
            if (item == "ModeBox") Get<ListBox>("ModeBox").SelectedIndex = 0;
            else Get<Button>("ToggleSide").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(50);
            Assert.False(flyout.IsOpen);
        }
        Assert.Equal(ViewMode.Color, Get<PatternView>("View").Mode);
        Assert.False(Get<Border>("Side").IsVisible);
        win.Close();
    });

    [Fact]
    public Task Größe_der_Bedienung_einstellen_und_merken() => Run(async () =>
    {
        var dir = Directory.CreateTempSubdirectory("stichit-test").FullName;
        try
        {
            var main = new MainView(new StateStore(dir));
            var win = new Window { Width = 1280, Height = 800, Content = main };
            win.Show();
            await main.OpenAsync(new MemoryStream(TestImage()), "blume.png");
            T Get<T>(string name) where T : Control => main.FindControl<T>(name)!;
            Rect Seen(string name)
            {
                var c = Get<Control>(name);
                return new Rect(c.TranslatePoint(default, main)!.Value, c.TranslatePoint(new Point(c.Bounds.Width, c.Bounds.Height), main)!.Value);
            }
            var view = Get<PatternView>("View");
            foreach (var (w, h) in new[] { (1280, 800), (800, 1280), (711, 1138), (1138, 711) })
                foreach (int scale in new[] { 60, 80, 130 })
                {
                    win.Width = w; win.Height = h;
                    Get<NumberSlider>("ScaleInput").Value = scale;
                    await Task.Delay(30);
                    Go(main, Step.Pattern);
                    Get<RadioButton>("ToolPaint").IsChecked = true;
                    view.Fit();
                    Shot(win, $"33-größe-{scale}-{w}x{h}");
                    Assert.Equal(48 * scale / 100.0, Seen("MenuButton").Width, 0.6);
                    foreach (var name in new[] { "MenuButton", "StepPhoto", "StepStitch", "Undo", "FitButton", "Toolbar", "ShapeBox", "ColorList" })
                    {
                        var a = Seen(name);
                        Assert.True(a.X >= 0 && a.Right <= w + 1.5 && a.Bottom <= h + 1.5, $"{w} × {h}, {scale} %, {name}: {a}");
                    }
                    Assert.True(Seen("MenuButton").Right <= Seen("StepPhoto").X && Seen("StepStitch").Right < Seen("Undo").X, $"{w} × {h}, {scale} %: Schritte liegen auf den Knöpfen");
                    Go(main, Step.Photo);
                    Shot(win, $"34-größe-foto-{scale}-{w}x{h}");
                    Assert.True(Seen("NextStep").Right <= w && Seen("NextStep").Bottom <= h && Seen("Preview").Height > 60, $"{w} × {h}, {scale} %: {Seen("NextStep")} {Seen("Preview")}");

                    var menu = Get<Button>("MenuButton").Flyout!;
                    menu.ShowAt(Get<Button>("MenuButton"));
                    await Task.Delay(30);
                    var top = TopLevel.GetTopLevel(Get<Control>("DesignBox"))!;
                    using (var frame = top.CaptureRenderedFrame())
                        if (frame != null && Environment.GetEnvironmentVariable("STICHIT_BILDER") is { Length: > 0 } shots) frame.Save(Path.Combine(shots, $"35-größe-menü-{scale}-{w}x{h}.png"), new PngBitmapEncoderOptions());
                    Assert.True(top.Bounds.Height <= h, $"{w} × {h}, {scale} %: Menü {top.Bounds.Height} hoch");
                    menu.Hide();
                    await Task.Delay(30);
                    Assert.Equal(scale, new StateStore(dir).Scale);
                }

            // Verkleinert trifft der Stift weiter genau das Kästchen darunter
            win.Width = 1280; win.Height = 800;
            Get<NumberSlider>("ScaleInput").Value = 75;
            await Task.Delay(30);
            Go(main, Step.Stitch);
            view.Fit();
            Get<RadioButton>("ToolMark").IsChecked = true;
            win.CaptureRenderedFrame();
            // Mitte des Musters neben den Randzahlen
            var middle = view.TranslatePoint(new Point(view.Bounds.Width / 2 + 13 / 0.75, (view.Bounds.Height - view.BottomSpace) / 2 + 9 / 0.75), win)!.Value;
            win.MouseDown(middle, MouseButton.Left); win.MouseUp(middle, MouseButton.Left);
            var p = main.Current!;
            int cell = Array.IndexOf(p.Done, true);
            Assert.Equal(1, main.Editor!.Done);
            Assert.InRange(cell % p.Width, p.Width / 2 - 1, p.Width / 2 + 1);
            Assert.InRange(cell / p.Width, p.Height / 2 - 1, p.Height / 2 + 1);

            // Das Muster selbst bleibt beim Verstellen gleich groß
            view.Zoom(3, new Point(400, 300));
            double shown = view.CellSize * 0.75;
            Get<NumberSlider>("ScaleInput").Value = 120;
            Assert.Equal(shown, view.CellSize * 1.2, 0.001);
            // Zahl von Hand eintippen
            var field = Get<NumberSlider>("ScaleInput").GetLogicalDescendants().OfType<NumericUpDown>().Single();
            field.Text = "90";
            Assert.Equal(90, Get<NumberSlider>("ScaleInput").Value);
            win.Close();

            // Nach dem Neustart gilt die Größe wieder
            new StateStore(dir).Scale = 80;
            Assert.Equal(80, new MainView(new StateStore(dir)).FindControl<NumberSlider>("ScaleInput")!.Value);
            // Unbrauchbarer Inhalt schadet nicht
            File.WriteAllText(Path.Combine(dir, "groesse.txt"), "5000");
            Assert.Equal(130, new MainView(new StateStore(dir)).FindControl<NumberSlider>("ScaleInput")!.Value);
            Assert.Equal(100, new StateStore(Path.Combine(dir, "leer")).Scale);
        }
        finally { Directory.Delete(dir, true); }
    });

    [Fact]
    public async Task Arbeitsstand_der_Version_0_2_0_lässt_sich_noch_öffnen()
    {
        var dir = Directory.CreateTempSubdirectory("stichit-test").FullName;
        try
        {
            using (var f = File.Create(Path.Combine(dir, "stand.stichit"))) PatternFile.Save(new Pattern(1, 1, [0], [new(Dmc.Find("310")!, 'X')]), f);
            await File.WriteAllTextAsync(Path.Combine(dir, "stand.json"), """{"Name":"alt","Bookmark":null,"Unsaved":true}""");
            var (p, info) = new StateStore(dir).Load()!.Value;
            Assert.Null(p.Source);
            Assert.Equal(("alt", true), (info.Name, info.Unsaved));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Schrittweise_gezeichnet_sieht_aus_wie_neu_gezeichnet()
    {
        var rnd = new Random(9);
        var cells = new byte[300 * 300];
        for (int i = 0; i < cells.Length; i++) cells[i] = (byte)rnd.Next(40);
        var ed = new PatternEditor(new Pattern(300, 300, cells, Dmc.Threads.Take(40).Select((t, i) => new PatternColor(t, Symbols.Get(i))).ToArray()));
        byte[] Pixels(PatternScene s)
        {
            using var bmp = new SKBitmap(800, 600);
            using (var c = new SKCanvas(bmp)) s.Draw(c, 800, 600, 9, -500, -400);
            return bmp.Bytes;
        }
        var scene = new PatternScene(ed.Pattern, ViewMode.Both, -1, null);
        Pixels(scene);
        ed.TakeDirty();
        var sw = Stopwatch.StartNew();
        const int steps = 40;
        for (int i = 0; i < steps; i++)
        {
            ed.Begin(StrokeKind.Paint, 60 + i, 50 + i, i % 40); ed.Extend(60 + i + 5, 50 + i); ed.End();
            scene = scene.With(ed.Pattern, ed.TakeDirty()!);
        }
        log.WriteLine($"Vorbereitung je Malschritt bei 300 × 300: {sw.Elapsed.TotalMilliseconds / steps:0.0} ms");
        Assert.Equal(Pixels(new PatternScene(ed.Pattern, ViewMode.Both, -1, null)), Pixels(scene));
    }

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
