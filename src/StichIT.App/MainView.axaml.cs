using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using SkiaSharp;
using StichIT.Core;
using Thread = StichIT.Core.Thread;

namespace StichIT.App;

/// <summary>Zeile der Garnliste; die Stichzahl ändert sich beim Abhaken und Malen.</summary>
/// <param name="slot">Platz in <see cref="Pattern.Colors"/>.</param>
public sealed class ColorRow(int slot, IBrush brush, IBrush ink, string symbol, string name) : INotifyPropertyChanged
{
    private string _count = "";
    public int Slot => slot;
    public IBrush Brush => brush;
    /// <summary>Symbolfarbe, auf dem Garnton lesbar.</summary>
    public IBrush Ink => ink;
    public string Symbol => symbol;
    public string Name => name;
    public string Count
    {
        get => _count;
        set { if (_count != value) { _count = value; PropertyChanged?.Invoke(this, new(nameof(Count))); } }
    }
    private bool _finished;
    /// <summary>Alle Stiche abgehakt.</summary>
    public bool Finished
    {
        get => _finished;
        set { if (_finished != value) { _finished = value; PropertyChanged?.Invoke(this, new(nameof(Finished))); } }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Zeile der Garnauswahl.</summary>
public sealed record ThreadRow(Thread Thread, IBrush Brush, string Name, string Note);

public enum Step { Photo, Pattern, Stitch }

public partial class MainView : UserControl
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private static readonly double[] FabricCounts = [11, 14, 16, 18, 20];

    private RgbaImage? _image;
    /// <summary>Ganzes Foto und die zugeschnittene Fassung zum aktuellen Muster.</summary>
    private SKImage? _photo, _photoShown;
    private PhotoAdjust? _adjust;
    private byte[]? _packedPhoto;
    private Pattern? _pattern;
    private PatternEditor? _editor;
    /// <summary>Schon vor dem Öffnen von Hand bearbeitet, also nicht mehr rückgängig zu machen.</summary>
    private bool _editedBefore;
    private ColorRow[] _rows = [];
    private int _rowsVersion = -1;
    // Hand/Abhaken und Malen merken sich ihre Farbe getrennt: Die eine hebt hervor, die andere malt
    private int _markSlot = -1, _paintSlot = -1;
    private bool _syncing;

    private string _name = "Muster";
    private IStorageFile? _file;
    private string? _bookmark;
    private bool _unsaved;
    /// <summary>Das Muster steht genau so in einer Datei.</summary>
    private bool _inFile;
    private bool _sideHidden;
    private double _scale = 1;
    private readonly DispatcherTimer _statusDelay = new();
    private readonly StateStore? _store;
    private int _stateNumber;
    private bool _stateChanged;

    private enum Answer { Primary, Secondary, Cancel }
    private TaskCompletionSource<Answer>? _asking;
    private TaskCompletionSource<Thread?>? _picking;
    private ThreadRow[] _pickRows = [];

    private CancellationTokenSource? _running;
    private readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _stateDelay = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>Läuft gerade eine Umwandlung (oder steht eine an)?</summary>
    public bool IsBusy => _delay.IsEnabled || Busy.IsVisible;
    public Pattern? Current => _pattern;
    public PatternEditor? Editor => _editor;
    /// <summary>Änderungen, die noch in keiner Datei stehen.</summary>
    public bool Unsaved => _unsaved;
    /// <summary>Name und ob „Speichern“ ohne Nachfrage in eine bekannte Datei schreibt.</summary>
    public (string Name, bool HasFile) SaveTarget => (_name, _file != null || _bookmark != null);

    public Step Step { get; private set; } = Step.Photo;
    private bool Edited => _editedBefore || _editor is { CanUndo: true };
    /// <summary>Neu umwandeln würde Haken oder Änderungen verwerfen.</summary>
    private bool Locked => Edited || _editor is { Done: > 0 };

    public MainView() : this(null) { }

    /// <param name="store">Ablage für den Arbeitsstand; null = nichts sichern.</param>
    public MainView(StateStore? store)
    {
        _store = store;
        InitializeComponent();
        Fabric.ItemsSource = FabricCounts.Select(c => $"Aida {c:0} · {(c / 2.54).ToString("0.0", De)}/cm").ToArray();
        Fabric.SelectedIndex = 1;
        UpdateTexts();

        _delay.Tick += (_, _) => { _delay.Stop(); _ = ConvertAsync(); };
        _statusDelay.Tick += (_, _) => { _statusDelay.Stop(); StatusPill.IsVisible = false; };

        foreach (var (button, step) in new[] { (StepPhoto, Step.Photo), (StepPattern, Step.Pattern), (StepStitch, Step.Stitch) })
            button.IsCheckedChanged += (_, _) => { if (button.IsChecked == true) GoTo(step); };
        NextStep.Click += (_, _) => StepPattern.IsChecked = true;
        DesignBox.SelectedIndex = _store?.DarkTheme switch { false => 1, true => 2, _ => 0 };
        DesignBox.SelectionChanged += (_, _) => UseDesign(DesignBox.SelectedIndex switch { 1 => false, 2 => true, _ => null });
        ScaleInput.ValueChanged += SetScale;
        ScaleInput.Value = _store?.Scale ?? 100;
        ((PopupFlyoutBase)MenuButton.Flyout!).Opening += (_, _) => MenuOpening();
        MenuButton.Flyout!.Closed += (_, _) => MenuClosed();
        ActualThemeVariantChanged += (_, _) => ShowTheme();
        ShowTheme();
        InitUpdate();
        // Nach der Wahl im Menü schließt es sich
        foreach (var b in new[] { OpenImage, OpenPattern, Save, SaveAs, Print, ToggleSide, ResetProgress }) b.Click += (_, _) => MenuButton.Flyout?.Hide();
        _stateDelay.Tick += (_, _) => SaveState();
        WidthInput.ValueChanged += _ => OptionsChanged();
        ColorsInput.ValueChanged += _ => OptionsChanged();
        Smooth.IsCheckedChanged += (_, _) => OptionsChanged();
        Fabric.SelectionChanged += (_, _) => UpdateTexts();

        foreach (var b in new[] { OpenImage, WelcomeImage }) b.Click += async (_, _) => await PickFileAsync("Bild öffnen", [FilePickerFileTypes.ImageAll]);
        foreach (var b in new[] { OpenPattern, WelcomePattern }) b.Click += async (_, _) => await PickFileAsync("Muster öffnen", OperatingSystem.IsAndroid() ? [FilePickerFileTypes.All] : [PatternType]);
        Save.Click += async (_, _) => await SaveAsync(false);
        SaveAs.Click += async (_, _) => await SaveAsync(true);
        Reconvert.Click += async (_, _) => await ReconvertAsync();
        AskPrimary.Click += (_, _) => _asking?.TrySetResult(Answer.Primary);
        AskSecondary.Click += (_, _) => _asking?.TrySetResult(Answer.Secondary);
        AskCancel.Click += (_, _) => _asking?.TrySetResult(Answer.Cancel);

        foreach (var (button, tool) in new[] { (ToolHand, Tool.Hand), (ToolMark, Tool.Mark), (ToolPaint, Tool.Paint), (ToolLine, Tool.Line), (ToolErase, Tool.Erase), (ToolFill, Tool.Fill), (ToolPick, Tool.Pick) })
            button.IsCheckedChanged += (_, _) => { if (button.IsChecked == true) UseTool(tool); };
        Undo.Click += (_, _) => _editor?.Undo();
        Redo.Click += (_, _) => _editor?.Redo();
        ResetProgress.Click += (_, _) => { _editor?.ClearDone(); Say("Alle Haken entfernt. „Rückgängig“ holt sie zurück."); };
        ModeBox.SelectionChanged += (_, _) => { View.Mode = (ViewMode)Math.Max(0, ModeBox.SelectedIndex); MenuButton.Flyout?.Hide(); };
        FitButton.Click += (_, _) => View.Fit();
        ToggleSide.Click += (_, _) => { _sideHidden = !_sideHidden; Arrange(); };
        ShapeBox.SelectionChanged += (_, _) => { View.Shape = (StitchShape)Math.Max(0, ShapeBox.SelectedIndex); ShowHint(); };
        EraseBox.SelectionChanged += (_, _) => { View.EraseLines = EraseBox.SelectedIndex == 1; ShowHint(); };
        SnapBox.SelectionChanged += (_, _) => View.SnapToHalf = SnapBox.SelectedIndex == 1;
        ColorList.SelectionChanged += (_, _) => { if (!_syncing) SelectSlot((ColorList.SelectedItem as ColorRow)?.Slot ?? -1); };
        ColorList.SizeChanged += (_, _) => Dispatcher.UIThread.Post(() => { if (ColorList.ItemsPanelRoot is WrapPanel w && ColorList.Bounds.Width > 0) w.ItemWidth = Column(ColorList.Bounds.Width - 2, 215); }, DispatcherPriority.Loaded);
        View.CellTapped += CellTapped;

        Print.Click += (_, _) => { if (_editor != null) { UpdatePrintInfo(); PrintPanel.IsVisible = true; } };
        PrintCancel.Click += (_, _) => PrintPanel.IsVisible = false;
        PrintStart.Click += async (_, _) => await PrintAsync();
        PrintContent.SelectionChanged += (_, _) => UpdatePrintInfo();
        PrintSize.SelectionChanged += (_, _) => UpdatePrintInfo();

        AdjustReset.Click += (_, _) => { ShowAdjust(new PhotoAdjust()); OptionsChanged(); };
        BrightnessInput.ValueChanged += v => { Crop.Adjust = Crop.Adjust with { Brightness = v }; OptionsChanged(); };
        ContrastInput.ValueChanged += v => { Crop.Adjust = Crop.Adjust with { Contrast = v }; OptionsChanged(); };
        Crop.CropChanged += OptionsChanged;

        AddThread.Click += async (_, _) => await AddThreadAsync();
        ReplaceThread.Click += async (_, _) => await ReplaceThreadAsync();
        PickCancel.Click += (_, _) => _picking?.TrySetResult(null);
        PickSearch.TextChanged += (_, _) => FilterPick();
        PickList.SelectionChanged += (_, _) => { if (PickList.SelectedItem is ThreadRow r) _picking?.TrySetResult(r.Thread); };
    }

    private static FilePickerFileType PatternType => new("StichIT-Muster") { Patterns = ["*" + PatternFile.Extension], MimeTypes = ["application/octet-stream"] };
    private static string N(int n) => n.ToString("N0", De);
    private static IBrush BrushOf(Thread t) => new SolidColorBrush(t.Rgb | 0xFF000000);

    // ------------------------------------------------------------------ Schritte und Anordnung

    private void GoTo(Step step)
    {
        Step = step;
        bool open = _pattern != null;
        Welcome.IsVisible = !open;
        PhotoMain.IsVisible = open && step == Step.Photo;
        WorkMain.IsVisible = WorkButtons.IsEnabled = open && step != Step.Photo;
        // Platz behalten, damit die Schritte daneben nicht verrutschen
        WorkButtons.Opacity = WorkMain.IsVisible ? 1 : 0;
        PhotoSide.IsVisible = step == Step.Photo; ThreadSide.IsVisible = step != Step.Photo;
        PatternHead.IsVisible = step == Step.Pattern; ProgressPanel.IsVisible = step == Step.Stitch;
        ToolMark.IsVisible = step == Step.Stitch;
        foreach (var t in new[] { ToolPaint, ToolLine, ToolErase, ToolFill, ToolPick }) t.IsVisible = step == Step.Pattern;
        // Jeder Schritt beginnt mit der Hand, damit nichts versehentlich geändert wird
        ToolHand.IsChecked = true;
        Arrange();
        if (_editor != null) UpdateEditor();
        StatusPill.IsVisible = false;
    }

    /// <summary>Quer steht die Seitenleiste links, hochkant unter dem Muster.</summary>
    private void Arrange()
    {
        // Platz in Maßen der skalierten Bedienung
        double width = Bounds.Width / _scale;
        bool portrait = width > 0 && Bounds.Width < Bounds.Height;
        // Im Foto-Schritt stehen dort die Einstellungen, die braucht man immer
        bool side = _pattern != null && (Step == Step.Photo || !_sideHidden);
        Side.IsVisible = side;
        ToggleSideText.Text = _sideHidden ? "Garnliste einblenden" : "Garnliste ausblenden";
        // Spalten einzeln ändern: Eine neue Liste misst Avalonia nicht neu, automatische Spalten hätten dann Breite 0
        Columns(Body, portrait || !side ? "*,0" : "276,*");
        Rows(Body, portrait && side ? $"*,{(Step == Step.Photo ? 330 : 320)}" : "*,0");
        Grid.SetColumn(Main, portrait || !side ? 0 : 1);
        Grid.SetRow(Side, portrait ? 1 : 0);

        // Schmal: Die Schritte rücken nach links, damit rechts alle Knöpfe Platz haben
        Columns(Header, width is > 0 and < 860 ? "*,Auto,Auto" : "*,Auto,*");

        // Regler hochkant nebeneinander, mit Luft dazwischen
        Options.ItemWidth = portrait ? Column(width - 40, 220) : 240;
        foreach (var c in Options.Children) c.Margin = new Thickness(0, c.Margin.Top, portrait ? 24 : 4, c.Margin.Bottom);

        // Foto und Vorschau: breite Fotos hochkant übereinander, sonst nebeneinander
        bool stacked = portrait && _photo is { } f && f.Width >= f.Height;
        Columns(PhotoPair, stacked ? "*,0,0" : "*,16,*");
        Rows(PhotoPair, stacked ? "*,10,*" : "*,0,0");
        Grid.SetColumn(PreviewCard, stacked ? 0 : 2);
        Grid.SetRow(PreviewCard, stacked ? 2 : 0);
    }

    private static void Columns(Grid g, string sizes)
    {
        var l = GridLength.ParseLengths(sizes).ToArray();
        for (int i = 0; i < l.Length; i++) g.ColumnDefinitions[i].Width = l[i];
    }

    private static void Rows(Grid g, string sizes)
    {
        var l = GridLength.ParseLengths(sizes).ToArray();
        for (int i = 0; i < l.Length; i++) g.RowDefinitions[i].Height = l[i];
    }

    /// <summary>Spaltenbreite, wenn so viele Spalten wie möglich nebeneinander stehen.</summary>
    private static double Column(double available, double min) => Math.Floor(available / Math.Max(1, Math.Floor(available / min)));

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        // Erst nach diesem Layoutdurchgang: Änderungen mittendrin übergeht Avalonia, z. B. beim Drehen des Tablets
        Dispatcher.UIThread.Post(Arrange, DispatcherPriority.Loaded);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ShowTheme();
    }

    /// <summary>Design umstellen und merken; „Automatisch“ richtet sich nach Tablet oder Windows.</summary>
    private void UseDesign(bool? dark)
    {
        if (Application.Current is not { } app) return;
        app.RequestedThemeVariant = App.ThemeOf(dark);
        try { if (_store != null) _store.DarkTheme = dark; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // dann gilt die Wahl nur bis zum Beenden
    }

    private static ScaleTransform? Zoom(double scale) => scale == 1 ? null : new(scale, scale);

    /// <summary>Vergrößert oder verkleinert die Bedienung, nicht das Muster. Das offene Menü folgt erst beim nächsten Öffnen:
    /// Sein Regler würde sonst unter dem Finger wegrutschen.</summary>
    private void SetScale(int percent)
    {
        _scale = percent / 100.0;
        Scaler.LayoutTransform = Zoom(_scale);
        View.UiScale = Preview.UiScale = _scale;
        Dispatcher.UIThread.Post(Arrange, DispatcherPriority.Loaded);
    }

    private void MenuOpening()
    {
        MenuScaler.LayoutTransform = Zoom(_scale);
        // Auf niedrigen Bildschirmen rollt das Menü
        MenuScaler.MaxHeight = Math.Max(200, Bounds.Height - 64 * _scale - 40);
    }

    private void MenuClosed()
    {
        try { if (_store != null && _store.Scale != ScaleInput.Value) _store.Scale = ScaleInput.Value; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private void ShowTheme()
    {
        bool dark = ActualThemeVariant == ThemeVariant.Dark;
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        App.ReportTheme(dark);
        // Auf Android liegt dieser Grund unter der Statusleiste
        if (this.TryFindResource("Panel", ActualThemeVariant, out var brush) && brush is IBrush b) top.Background = b;
    }

    /// <summary>Hinweis über der Werkzeugleiste, verschwindet von selbst.</summary>
    private void Say(string text, int seconds = 5)
    {
        Status.Text = text;
        StatusPill.IsVisible = true;
        _statusDelay.Stop();
        _statusDelay.Interval = TimeSpan.FromSeconds(seconds);
        _statusDelay.Start();
    }

    // ------------------------------------------------------------------ Werkzeuge und Garnliste

    private static bool IsEditing(Tool t) => t is Tool.Paint or Tool.Line or Tool.Erase or Tool.Fill or Tool.Pick;

    private void UseTool(Tool tool)
    {
        View.Tool = tool;
        ShapeBox.IsVisible = tool == Tool.Paint; EraseBox.IsVisible = tool == Tool.Erase; SnapBox.IsVisible = tool == Tool.Line;
        ExtraBar.IsVisible = tool is Tool.Paint or Tool.Erase or Tool.Line;
        if (tool is Tool.Paint or Tool.Line or Tool.Fill && _paintSlot < 0 && _rows.Length > 0) _paintSlot = _markSlot >= 0 ? _markSlot : _rows[0].Slot;
        ApplySelection();
        ShowHint();
    }

    private void SelectSlot(int slot)
    {
        if (IsEditing(View.Tool)) _paintSlot = slot; else _markSlot = slot;
        ApplySelection();
        ShowHint();
    }

    /// <summary>Auswahl der Liste und Farbe der Ansicht passend zum Werkzeug setzen.</summary>
    private void ApplySelection()
    {
        bool editing = IsEditing(View.Tool);
        int slot = editing ? _paintSlot : _markSlot;
        _syncing = true;
        try { ColorList.SelectedItem = _rows.FirstOrDefault(r => r.Slot == slot); }
        finally { _syncing = false; }
        View.PaintColor = _paintSlot;
        // Beim Malen nichts abdunkeln, sonst sieht man das Muster nicht
        View.Highlight = editing ? -1 : _markSlot;
        ReplaceThread.IsEnabled = ColorList.SelectedItem != null;
        MarkText.Text = _markSlot >= 0 && _pattern != null ? $"Abhaken: nur {_pattern.Colors[_markSlot].Thread.Id}" : "Abhaken";
    }

    private void CellTapped(int x, int y)
    {
        if (_editor == null || _pattern == null) return;
        byte c = _pattern[x, y];
        switch (View.Tool)
        {
            case Tool.Fill when View.Mode != ViewMode.Photo:
                if (_paintSlot < 0) { ShowHint(); return; }
                int n = _editor.Fill(x, y, _paintSlot);
                Say(n > 0 ? $"{N(n)} Stiche gefüllt." : "Die Fläche hat schon diese Farbe.");
                return;
            case Tool.Pick when c != Pattern.Empty || _editor.PartsAt(x, y).Count > 0:
                _paintSlot = c != Pattern.Empty ? c : _editor.PartsAt(x, y)[^1].Color;
                ToolPaint.IsChecked = true;
                ColorList.ScrollIntoView(ColorList.SelectedIndex);
                return;
        }
        string Describe(int slot) => $"DMC {_pattern.Colors[slot].Thread.DisplayId}, Symbol {_pattern.Colors[slot].Symbol}";
        var parts = _editor.PartsAt(x, y);
        string what = c != Pattern.Empty ? Describe(c) : parts.Count == 0 ? "leer"
            : string.Join(" · ", parts.Select(s => (s.Kind is PartKind.HalfUp or PartKind.HalfDown ? "halb " : "viertel ") + Describe(s.Color)));
        Say($"Spalte {x + 1}, Reihe {y + 1}: {what}");
    }

    private void ShowHint()
    {
        if (_pattern == null || Step == Step.Photo) return;
        string Name(int slot) => "DMC " + _pattern.Colors[slot].Thread.DisplayId;
        Say(View.Tool switch
        {
            Tool.Mark when _markSlot >= 0 => $"Es wird nur {Name(_markSlot)} abgehakt. Zwei Finger verschieben und zoomen.",
            Tool.Mark => "Über die Stiche streichen hakt ab, bei erledigten entfernt es den Haken. Zwei Finger verschieben und zoomen.",
            Tool.Paint or Tool.Line or Tool.Fill when _paintSlot < 0 => "Erst ein Garn in der Liste wählen.",
            Tool.Line => $"Linie von Punkt zu Punkt ziehen, Garn: {Name(_paintSlot)}.",
            Tool.Paint when View.Shape == StitchShape.Quarter => $"Malt Viertelstiche mit {Name(_paintSlot)}: die passende Ecke im Kästchen treffen.",
            Tool.Paint => $"Malt mit {Name(_paintSlot)}. Anderes Garn in der Liste wählen oder mit der Pipette aufnehmen.",
            Tool.Fill => $"Fläche antippen, um sie mit {Name(_paintSlot)} zu füllen.",
            Tool.Erase when View.EraseLines => "Über Rückstiche streichen entfernt sie, die Kreuzstiche bleiben.",
            Tool.Erase => "Über die Stiche streichen entfernt sie, Rückstiche bleiben.",
            Tool.Pick => "Kästchen antippen, um mit seinem Garn zu malen.",
            _ => "Garn antippen: Farbe hervorheben. Kästchen antippen: Garn anzeigen.",
        });
    }

    private async Task AddThreadAsync()
    {
        if (_editor is not { } ed || await PickThreadAsync("Garn ins Muster aufnehmen", null) is not { } t || _editor != ed) return;
        int slot = ed.AddThread(t);
        if (slot < 0) { Say($"Ein Muster hat höchstens {Pattern.MaxColors} Garne. Erst zwei zusammenlegen („Ersetzen“)."); return; }
        _paintSlot = slot;
        if (View.Tool is Tool.Paint or Tool.Line or Tool.Fill) { ApplySelection(); ShowHint(); } else ToolPaint.IsChecked = true;
        ColorList.ScrollIntoView(ColorList.SelectedIndex);
    }

    private async Task ReplaceThreadAsync()
    {
        if (_editor is not { } ed || _pattern is not { } p || ColorList.SelectedItem is not ColorRow row) return;
        var old = p.Colors[row.Slot].Thread;
        if (await PickThreadAsync($"DMC {old.DisplayId} überall ersetzen durch …", old) is not { } t || _editor != ed) return;
        int stitches = ed.TotalByColor[row.Slot] + ed.LinesByColor[row.Slot];
        // Vorher merken: Beim Zusammenlegen verschwindet der alte Platz aus der Liste
        bool paint = _paintSlot == row.Slot, mark = _markSlot == row.Slot;
        int slot = ed.ReplaceThread(row.Slot, t);
        if (paint) _paintSlot = slot;
        if (mark) _markSlot = slot;
        ApplySelection();
        Say($"{N(stitches)} Stiche: DMC {old.DisplayId} → DMC {t.DisplayId}");
    }

    /// <param name="like">Ähnliche Farben zuerst; null = Reihenfolge der Garnkarte.</param>
    private async Task<Thread?> PickThreadAsync(string title, Thread? like)
    {
        if (_picking != null || _editor is not { } ed) return null;
        var used = ed.Pattern.Colors.Where(c => !c.Hidden).Select(c => c.Thread).ToHashSet();
        IEnumerable<Thread> threads = like == null ? Dmc.Threads : Dmc.Threads.Where(t => t != like).OrderBy(t => t.Lab.DistanceSquared(like.Lab));
        _pickRows = threads.Select(t => new ThreadRow(t, BrushOf(t), "DMC " + t.DisplayId, used.Contains(t) ? "im Muster" : "")).ToArray();
        PickTitle.Text = title;
        PickSearch.Text = "";
        FilterPick();
        _picking = new();
        PickPanel.IsVisible = true;
        try { return await _picking.Task; }
        finally { PickPanel.IsVisible = false; _picking = null; PickList.ItemsSource = null; _pickRows = []; }
    }

    private void FilterPick()
    {
        string s = PickSearch.Text?.Trim() ?? "";
        PickList.ItemsSource = s.Length == 0 ? _pickRows : _pickRows.Where(r => r.Thread.DisplayId.Contains(s, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(r => r.Thread.Id.StartsWith(s, StringComparison.OrdinalIgnoreCase)).ThenBy(r => r.Thread.Id.Length).ToArray();
    }

    // ------------------------------------------------------------------ Umwandeln

    private void OptionsChanged()
    {
        if (_syncing || _image == null || Locked) return;
        _adjust = Crop.Adjust.IsNeutral ? null : Crop.Adjust;
        FitOptions();
        _delay.Stop();
        _delay.Start();
    }

    private void UpdateTexts()
    {
        double count = FabricCounts[Math.Max(0, Fabric.SelectedIndex)];
        if (_pattern == null) return;
        InfoStitches.Text = $"{_pattern.Width} × {_pattern.Height}";
        InfoThreads.Text = _rows.Length.ToString(De);
        SizeText.Text =
            $"{Pattern.SizeCm(_pattern.Width, count).ToString("0.0", De)} × {Pattern.SizeCm(_pattern.Height, count).ToString("0.0", De)} cm";
    }

    // ------------------------------------------------------------------ Foto anpassen

    /// <summary>Foto mit Rahmen und Reglern auf diesen Stand bringen, ohne eine Umwandlung auszulösen.</summary>
    private void ShowAdjust(PhotoAdjust a)
    {
        _syncing = true;
        try
        {
            Crop.Adjust = a;
            BrightnessInput.Value = a.Brightness; ContrastInput.Value = a.Contrast;
        }
        finally { _syncing = false; }
    }

    private void ShowPhoto()
    {
        Crop.Show(_photo == null ? null : ImageLoader.Preview(_photo, 1600), _adjust ?? new());
        ShowAdjust(_adjust ?? new());
        NoPhoto.IsVisible = _photo == null;
        Arrange();
    }

    private void CancelConversion() { _delay.Stop(); _running?.Cancel(); _running = null; }

    private async Task ConvertAsync()
    {
        if (_image is not { } img || _packedPhoto is not { } packed || _photo is not { } photo) return;
        CancelConversion();
        var cts = _running = new CancellationTokenSource();
        var options = new ConvertOptions(WidthInput.Value, ColorsInput.Value, Smooth.IsChecked == true, _adjust);
        Busy.IsVisible = true;
        try
        {
            var (p, shown) = await Task.Run(() => (PatternConverter.Convert(img, options, cts.Token), ImageLoader.Adjusted(photo, options.Adjust)), cts.Token);
            // Wurde inzwischen etwas geändert, bleibt das bisherige Muster
            if (cts.IsCancellationRequested || Locked) return;
            p.Source = new PatternSource(packed, options, false);
            _photoShown = shown;
            Show(p);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { ShowError(e); }
        finally { if (_running == cts) { _running = null; Busy.IsVisible = false; } }
    }

    private async Task ReconvertAsync()
    {
        if (_image == null) return;
        const string what = "Größe und Farben ändern heißt, das Muster neu aus dem Foto zu erzeugen, ohne Haken und eigene Änderungen.";
        if (_unsaved)
        {
            var a = await AskAsync(what + " Das bisherige Muster ist noch nicht vollständig gespeichert.", "Vorher speichern", "Verwerfen");
            if (a == Answer.Cancel || a == Answer.Primary && !await SaveAsync(false)) return;
        }
        else if (await AskAsync(what + " Die gespeicherte Datei bleibt, wie sie ist.", "Neu erzeugen", null) != Answer.Primary) return;
        // Das neue Muster darf die Datei mit den Haken nicht überschreiben: „Speichern“ fragt wieder nach einem Namen
        if (_file != null || _bookmark != null) _name = PatternFile.NextName(_name);
        _file = null; _bookmark = null;
        Release();
        await ConvertAsync();
    }

    /// <summary>Altes Muster loslassen, damit es nicht mehr geändert wird, während das neue entsteht.</summary>
    private void Release()
    {
        _editor = null; _editedBefore = false;
        View.Show(null, null, null);
        Preview.Show(null, null, null);
    }

    // ------------------------------------------------------------------ Öffnen

    private async Task PickFileAsync(string title, FilePickerFileType[] types)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        try
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = types });
            if (files.Count == 0) return;
            await using var s = await files[0].OpenReadAsync();
            await OpenAsync(s, files[0].Name, files[0]);
        }
        catch (Exception e) { ShowError(e); }
    }

    /// <summary>Letzten Arbeitsstand holen, danach die beim Programmstart übergebene Datei öffnen (Öffnen mit …).</summary>
    public async void Start(string? path)
    {
        try { await RestoreAsync(); }
        catch (Exception e) { ShowError(e); }
        if (path == null) return;
        try
        {
            await using var s = File.OpenRead(path);
            await OpenAsync(s, Path.GetFileName(path));
        }
        catch (Exception e) { ShowError(e); }
    }

    /// <summary>Bild oder Muster öffnen; was es ist, entscheidet der Inhalt.</summary>
    public async Task OpenAsync(Stream source, string name, IStorageFile? file = null)
    {
        if (!await MayReplaceAsync()) return;
        Busy.IsVisible = true;
        try
        {
            using var mem = new MemoryStream();
            await source.CopyToAsync(mem);
            mem.Position = 0;
            bool isPattern = mem.Length > 2 && mem.GetBuffer()[0] == 0x1F && mem.GetBuffer()[1] == 0x8B;   // gzip
            if (isPattern)
            {
                var p = await Task.Run(() => PatternFile.Load(mem));
                CancelConversion();
                await UsePhotoAsync(p.Source);
                Remember(name);
                _file = file;
                Show(p);
                _inFile = true;
                await RememberFileAsync();
                Enter(p);
            }
            else
            {
                var (pixels, photo, packed) = await Task.Run(() =>
                {
                    var (px, img) = ImageLoader.Load(mem);
                    return (px, img, ImageLoader.Pack(px, img));
                });
                CancelConversion();
                (_image, _photo, _photoShown, _packedPhoto, _adjust) = (pixels, photo, photo, packed, null);
                Remember(name);
                Release();
                SetOptions(null);
                ShowPhoto();
                await ConvertAsync();
                StepPhoto.IsChecked = true;
                GoTo(Step.Photo);
            }
        }
        finally { Busy.IsVisible = false; }
    }

    /// <summary>Foto und Einstellungen eines geöffneten Musters übernehmen. Ein defektes Foto verhindert das Öffnen nicht.</summary>
    private async Task UsePhotoAsync(PatternSource? source)
    {
        (_image, _photo, _photoShown, _packedPhoto, _adjust) = (null, null, null, null, null);
        _editedBefore = source?.Edited ?? false;
        if (source == null) { ShowPhoto(); return; }
        try
        {
            (_image, _photo, _photoShown) = await Task.Run(() =>
            {
                var (px, img) = ImageLoader.Load(new MemoryStream(source.Photo));
                return (px, img, ImageLoader.Adjusted(img, source.Options.Adjust));
            });
            _adjust = source.Options.Adjust;
            _packedPhoto = source.Photo;
            SetOptions(source.Options);
        }
        catch (InvalidDataException) { }
        ShowPhoto();
    }

    /// <summary>Geöffnetes Muster dort zeigen, wo es weitergeht.</summary>
    private void Enter(Pattern p)
    {
        var step = _editor is { Done: > 0 } ? Step.Stitch : Step.Pattern;
        (step == Step.Stitch ? StepStitch : StepPattern).IsChecked = true;
        GoTo(step);
    }

    /// <summary>Regler ans Foto anpassen, ohne eine Umwandlung auszulösen.</summary>
    private void SetOptions(ConvertOptions? o)
    {
        _syncing = true;
        try
        {
            FitOptions();
            if (o == null) return;
            WidthInput.Value = o.Width; ColorsInput.Value = o.Colors; Smooth.IsChecked = o.Smooth;
        }
        finally { _syncing = false; }
    }

    /// <summary>Größte Breite richtet sich nach dem Seitenverhältnis des Ausschnitts.</summary>
    private void FitOptions() => WidthInput.Maximum = Math.Max(WidthInput.Minimum, PatternConverter.MaxWidth(_image!, _adjust));

    private void Show(Pattern p)
    {
        _pattern = p;
        Save.IsEnabled = SaveAs.IsEnabled = Print.IsEnabled = StepPattern.IsEnabled = StepStitch.IsEnabled = TitlePanel.IsVisible = true;
        _editor = new PatternEditor(p);
        _editor.Changed += EditorChanged;
        _unsaved = _inFile = false;
        _markSlot = _paintSlot = -1; _rowsVersion = -1;
        ModePhoto.IsEnabled = _image != null;
        if (_image == null && ModeBox.SelectedIndex == (int)ViewMode.Photo) ModeBox.SelectedIndex = (int)ViewMode.Both;
        View.Show(p, _editor, _photoShown);
        Preview.Show(p, null, null);
        UpdateEditor();
        ApplySelection();
        UpdateTexts();
        GoTo(Step);
        StateChanged();
    }

    private void EditorChanged()
    {
        _unsaved = true; _inFile = false;
        UpdateEditor();
        View.InvalidateVisual();
        StateChanged();
    }

    /// <summary>Garnliste, Fortschritt und Knöpfe auf den Stand des Musters bringen.</summary>
    private void UpdateEditor()
    {
        var (ed, p) = (_editor!, _pattern!);
        if (_rowsVersion != ed.PaletteVersion)
        {
            _rowsVersion = ed.PaletteVersion;
            _rows = p.Colors.Select((c, i) => (c, i)).Where(x => !x.c.Hidden)
                .Select(x => new ColorRow(x.i, BrushOf(x.c.Thread), new SKColor(x.c.Thread.Rgb).ToLuma() < 0.5f ? Brushes.White : Brushes.Black, x.c.Symbol.ToString(), x.c.Thread.DisplayId)).ToArray();
            if (_rows.All(r => r.Slot != _markSlot)) _markSlot = -1;
            if (_rows.All(r => r.Slot != _paintSlot)) _paintSlot = -1;
            _syncing = true;
            try { ColorList.ItemsSource = _rows; }
            finally { _syncing = false; }
            ApplySelection();
        }
        foreach (var r in _rows)
        {
            int done = ed.DoneByColor[r.Slot], total = ed.TotalByColor[r.Slot];
            r.Finished = Step == Step.Stitch && total > 0 && done == total;
            r.Count = total == 0 && ed.LinesByColor[r.Slot] > 0 ? "Rückstich" : done == 0 || Step != Step.Stitch ? N(total) : done == total ? "fertig" : $"{N(done)} / {N(total)}";
        }
        ListHead.Text = $"{_rows.Length} Garne"; ListTotal.Text = $"{N(ed.Total)} Stiche";
        Undo.IsEnabled = ed.CanUndo; Redo.IsEnabled = ed.CanRedo;

        ResetProgress.IsEnabled = ed.Done > 0;
        ShowTitle();

        // Foto-Schritt sperren, sobald am Muster gearbeitet wurde
        bool locked = Locked;
        LockedPanel.IsVisible = locked || _image == null;
        LockedText.Text = _image == null ? "Ohne Foto lassen sich Größe und Farben nicht mehr ändern."
            : "Am Muster wurde schon gearbeitet. Ändern erzeugt es neu aus dem Foto, ohne Haken und eigene Änderungen.";
        Reconvert.IsVisible = _image != null;
        Options.IsEnabled = Crop.IsEnabled = CropHint.IsVisible = !locked && _image != null;
        // Abgerundet, damit 100 % wirklich fertig heißt
        double share = ed.Total == 0 ? 0 : ed.Done / (double)ed.Total;
        ProgressLine.Value = share;
        ProgressPercent.Text = $"{(Math.Floor(share * 1000) / 10).ToString("0.0", De)} %";
        ProgressText.Text = $"{N(ed.Done)} von {N(ed.Total)}";
    }

    private void ShowTitle()
    {
        TitleText.Text = _name;
        SavedText.Text = _inFile ? "gespeichert" : "ungespeichert";
    }

    // ------------------------------------------------------------------ Sichern und Speichern

    public async Task RestoreAsync()
    {
        if (_store == null || await Task.Run(_store.Load) is not var (p, info) || _pattern != null) return;
        await UsePhotoAsync(p.Source);
        _name = PatternFile.BaseName(info.Name + PatternFile.Extension); _bookmark = info.Bookmark;
        Show(p);
        _unsaved = info.Unsaved; _inFile = info.InFile;
        Enter(p);
        _stateDelay.Stop(); _stateChanged = false;
    }

    /// <summary>Herkunft mit aktuellem Bearbeitungsstand, wie sie gespeichert wird.</summary>
    private PatternSource? CurrentSource() => _pattern?.Source is { } s ? s with { Edited = Edited } : null;

    /// <summary>Arbeitsstand sofort sichern, falls sich etwas geändert hat.</summary>
    public void SaveState()
    {
        _stateDelay.Stop();
        if (_store == null || _pattern is not { } p || _editor == null || !_stateChanged) return;
        try
        {
            using var mem = new MemoryStream();
            // Das Foto liegt als eigene Datei daneben
            var source = CurrentSource();
            p.Source = null;
            try { PatternFile.Save(p, mem); }
            finally { p.Source = source; }
            _store.Save(mem.ToArray(), new StateInfo(_name, _bookmark, _unsaved, InFile: _inFile), source, ++_stateNumber);
            _stateChanged = false;
        }
        catch (Exception e) { ShowError(e); }
    }

    private void StateChanged()
    {
        _stateChanged = true;
        if (!_stateDelay.IsEnabled) _stateDelay.Start();
    }

    /// <summary>Vor dem Ersetzen des Musters: ungespeicherte Arbeit nicht stillschweigend verwerfen.</summary>
    private async Task<bool> MayReplaceAsync()
    {
        if (!_unsaved || !Locked) return true;
        var a = await AskAsync("Die letzten Änderungen an diesem Muster sind noch in keiner Datei gespeichert. Vorher speichern?", "Speichern", "Verwerfen");
        return a == Answer.Secondary || a == Answer.Primary && await SaveAsync(false);
    }

    private async Task<Answer> AskAsync(string text, string primary, string? secondary)
    {
        if (_asking != null) return Answer.Cancel;
        AskText.Text = text; AskPrimary.Content = primary; AskSecondary.Content = secondary; AskSecondary.IsVisible = secondary != null;
        _asking = new();
        AskPanel.IsVisible = true;
        try { return await _asking.Task; }
        finally { AskPanel.IsVisible = false; _asking = null; }
    }

    private void Remember(string name)
    {
        _name = PatternFile.BaseName(name);
        _file = null; _bookmark = null;
    }

    /// <summary>Merkzeichen der Datei holen, damit „Speichern“ sie auch nach einem Neustart wiederfindet.</summary>
    private async Task RememberFileAsync()
    {
        try { _bookmark = _file is { CanBookmark: true } f ? await f.SaveBookmarkAsync() : null; }
        catch (Exception) { _bookmark = null; }   // dann fragt „Speichern“ nach dem Neustart eben nach
        StateChanged();
    }

    /// <returns>Wurde gespeichert?</returns>
    private async Task<bool> SaveAsync(bool ask)
    {
        if (_pattern is not { } p || _editor == null || TopLevel.GetTopLevel(this) is not { } top) return false;
        try
        {
            var file = ask ? null : _file;
            if (file == null && !ask && _bookmark != null)
                try { file = await top.StorageProvider.OpenFileBookmarkAsync(_bookmark); } catch (Exception) { file = null; }
            if (file != null)
                try { await WriteAsync(p, file); return true; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { }   // verschoben oder gesperrt: neu fragen
            file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                // Ohne Endung vorschlagen: Der Dialog hängt DefaultExtension selbst an
                Title = "Muster speichern", SuggestedFileName = _name,
                DefaultExtension = PatternFile.Extension.TrimStart('.'), FileTypeChoices = [PatternType],
            });
            if (file == null) return false;
            await WriteAsync(p, file);
            return true;
        }
        catch (Exception e) { ShowError(e); return false; }
    }

    private async Task WriteAsync(Pattern p, IStorageFile file)
    {
        // Erst vollständig im Speicher packen, damit ein Fehler keine halbe Datei hinterlässt
        using var mem = new MemoryStream();
        p.Source = CurrentSource();
        PatternFile.Save(p, mem);
        var ed = _editor!;
        var version = (ed.Version, ed.PaletteVersion);
        mem.Position = 0;
        await using (var s = await file.OpenWriteAsync())
        {
            if (s.CanSeek) s.SetLength(0);
            await mem.CopyToAsync(s);
        }
        if (_editor != ed) return;
        _file = file;
        _name = PatternFile.BaseName(file.Name);
        if ((ed.Version, ed.PaletteVersion) == version) { _unsaved = false; _inFile = true; }
        ShowTitle();
        await RememberFileAsync();
        Say($"Gespeichert: {file.Name}");
    }

    // ------------------------------------------------------------------ PDF

    private PrintOptions CurrentPrint() => new(_name, PrintColor.SelectedIndex != 1, PrintSize.SelectedIndex switch { 0 => 2.5, 2 => 4.4, _ => 3.3 },
        FabricCounts[Math.Max(0, Fabric.SelectedIndex)], PrintStrands.Value, PrintContent.SelectedIndex == 1);

    private void UpdatePrintInfo()
    {
        if (_pattern == null) return;
        var o = CurrentPrint();
        PrintColor.IsEnabled = PrintSize.IsEnabled = !o.ListOnly;
        int pages = new PatternPrint(_pattern, o).PageCount;
        PrintInfo.Text = $"{pages} {(pages == 1 ? "Seite" : "Seiten")} A4, Stoff Aida {o.Count:0}. Den Stoff stellst du unter „Foto“ ein.";
    }

    private async Task PrintAsync()
    {
        if (_pattern is not { } p || TopLevel.GetTopLevel(this) is not { } top) return;
        PrintPanel.IsVisible = false;
        try
        {
            var o = CurrentPrint();
            var copy = p.Clone();
            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "PDF speichern", SuggestedFileName = o.ListOnly ? _name + " Garnliste" : _name, DefaultExtension = "pdf", FileTypeChoices = [FilePickerFileTypes.Pdf],
            });
            if (file == null) return;
            Busy.IsVisible = true;
            using var mem = new MemoryStream();
            await Task.Run(() => new PatternPrint(copy, o).WritePdf(mem));
            mem.Position = 0;
            await using (var s = await file.OpenWriteAsync())
            {
                if (s.CanSeek) s.SetLength(0);
                await mem.CopyToAsync(s);
            }
            Say($"PDF gespeichert: {file.Name}");
        }
        catch (Exception e) { ShowError(e); }
        finally { Busy.IsVisible = false; }
    }

    private void ShowError(Exception e) => Say("Fehler: " + e.Message, 12);
}
