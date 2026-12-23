using System.ComponentModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SkiaSharp;
using StichIT.Core;

namespace StichIT.App;

/// <summary>Zeile der Garnliste; die Stichzahl ändert sich beim Abhaken.</summary>
public sealed class ColorRow(IBrush brush, string symbol, string name) : INotifyPropertyChanged
{
    private string _count = "";
    public IBrush Brush => brush;
    public string Symbol => symbol;
    public string Name => name;
    public string Count
    {
        get => _count;
        set { if (_count != value) { _count = value; PropertyChanged?.Invoke(this, new(nameof(Count))); } }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class MainView : UserControl
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private static readonly double[] FabricCounts = [11, 14, 16, 18, 20];

    private RgbaImage? _image;
    private SKImage? _photo;
    private Pattern? _pattern;
    private StitchProgress? _progress;
    private ColorRow[] _rows = [];
    private int[] _totals = [];
    private string _name = "Muster";
    private IStorageFile? _file;
    private string? _bookmark;
    private bool _unsaved;
    private readonly StateStore? _store;
    private int _stateNumber;
    private bool _stateChanged;
    private TaskCompletionSource<Answer>? _asking;
    private enum Answer { Save, Discard, Cancel }
    private readonly DispatcherTimer _stateDelay = new() { Interval = TimeSpan.FromSeconds(1) };
    private CancellationTokenSource? _running;
    private readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(250) };

    /// <summary>Läuft gerade eine Umwandlung (oder steht eine an)?</summary>
    public bool IsBusy => _delay.IsEnabled || Busy.IsVisible;
    public Pattern? Current => _pattern;
    public StitchProgress? Progress => _progress;
    /// <summary>Fortschritt, der noch in keiner Datei steht.</summary>
    public bool Unsaved => _unsaved;

    public MainView() : this(null) { }

    /// <param name="store">Ablage für den Arbeitsstand; null = nichts sichern.</param>
    public MainView(StateStore? store)
    {
        _store = store;
        InitializeComponent();
        Fabric.ItemsSource = FabricCounts.Select(c => $"Aida {c:0} ({(c / 2.54).ToString("0.0", De)} Stiche/cm)").ToArray();
        Fabric.SelectedIndex = 1;
        UpdateTexts();

        _delay.Tick += (_, _) => { _delay.Stop(); _ = ConvertAsync(); };
        _stateDelay.Tick += (_, _) => SaveState();
        WidthInput.ValueChanged += _ => Changed();
        ColorsInput.ValueChanged += _ => Changed();
        Smooth.IsCheckedChanged += (_, _) => Changed();
        Fabric.SelectionChanged += (_, _) => UpdateTexts();

        OpenImage.Click += async (_, _) => await PickAsync("Bild öffnen", [FilePickerFileTypes.ImageAll]);
        OpenPattern.Click += async (_, _) => await PickAsync("Muster öffnen", OperatingSystem.IsAndroid() ? [FilePickerFileTypes.All] : [PatternType]);
        Save.Click += async (_, _) => await SaveAsync(false);
        SaveAs.Click += async (_, _) => await SaveAsync(true);
        AskSave.Click += (_, _) => _asking?.TrySetResult(Answer.Save);
        AskDiscard.Click += (_, _) => _asking?.TrySetResult(Answer.Discard);
        AskCancel.Click += (_, _) => _asking?.TrySetResult(Answer.Cancel);

        ToolMark.IsCheckedChanged += (_, _) => { View.Tool = ToolMark.IsChecked == true ? Tool.Mark : Tool.Hand; ShowHint(); };
        Undo.Click += (_, _) => { _progress?.Undo(); View.InvalidateVisual(); };
        Redo.Click += (_, _) => { _progress?.Redo(); View.InvalidateVisual(); };
        ResetProgress.Click += (_, _) => { _progress?.Clear(); View.InvalidateVisual(); Status.Text = "Alle Haken entfernt. „Rückgängig“ holt sie zurück."; };

        ModeColor.IsCheckedChanged += (_, _) => SetMode();
        ModeSymbol.IsCheckedChanged += (_, _) => SetMode();
        ModeBoth.IsCheckedChanged += (_, _) => SetMode();
        ModePhoto.IsCheckedChanged += (_, _) => SetMode();
        FitButton.Click += (_, _) => View.Fit();
        ToggleSide.Click += (_, _) => Side.IsVisible = !Side.IsVisible;
        ColorList.SelectionChanged += (_, _) => { View.Highlight = ColorList.SelectedIndex; ShowHint(); };
        View.CellTapped += ShowCell;
        View.SpeedMeasured += fps => Speed.Text = $"{fps:0} Bilder/s";
    }

    private static FilePickerFileType PatternType => new("StichIT-Muster") { Patterns = ["*" + PatternFile.Extension], MimeTypes = ["application/octet-stream"] };

    private void SetMode() => View.Mode =
        ModeColor.IsChecked == true ? ViewMode.Color : ModeSymbol.IsChecked == true ? ViewMode.Symbol :
        ModePhoto.IsChecked == true ? ViewMode.Photo : ViewMode.Both;

    private void Changed()
    {
        UpdateTexts();
        if (_image == null || _progress is { Done: > 0 }) return;
        _delay.Stop();
        _delay.Start();
    }

    private void UpdateTexts()
    {
        HeightText.Text = _image != null ? $"Höhe: {PatternConverter.HeightFor(_image, WidthInput.Value)} Stiche" : "";
        double count = FabricCounts[Math.Max(0, Fabric.SelectedIndex)];
        SizeText.Text = _pattern == null ? "" :
            $"Gestickt {Pattern.SizeCm(_pattern.Width, count).ToString("0.0", De)} × {Pattern.SizeCm(_pattern.Height, count).ToString("0.0", De)} cm";
    }

    private async Task PickAsync(string title, FilePickerFileType[] types)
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

    public async Task RestoreAsync()
    {
        if (_store == null || await Task.Run(_store.Load) is not var (p, info) || _pattern != null) return;
        _name = info.Name; _bookmark = info.Bookmark;
        Show(p);
        _unsaved = info.Unsaved;
        _stateDelay.Stop(); _stateChanged = false;
    }

    /// <summary>Arbeitsstand sofort sichern, falls sich etwas geändert hat.</summary>
    public void SaveState()
    {
        _stateDelay.Stop();
        if (_store == null || _pattern == null || !_stateChanged) return;
        try
        {
            using var mem = new MemoryStream();
            PatternFile.Save(_pattern, mem);
            _store.Save(mem.ToArray(), new StateInfo(_name, _bookmark, _unsaved), ++_stateNumber);
            _stateChanged = false;
        }
        catch (Exception e) { ShowError(e); }
    }

    private void StateChanged()
    {
        _stateChanged = true;
        if (!_stateDelay.IsEnabled) _stateDelay.Start();
    }

    /// <summary>Vor dem Ersetzen des Musters: ungespeicherten Fortschritt nicht stillschweigend verwerfen.</summary>
    private async Task<bool> MayReplaceAsync()
    {
        if (!_unsaved || _progress is not { Done: > 0 }) return true;
        if (_asking != null) return false;
        _asking = new();
        AskPanel.IsVisible = true;
        Answer a;
        try { a = await _asking.Task; }
        finally { AskPanel.IsVisible = false; _asking = null; }
        return a == Answer.Discard || a == Answer.Save && await SaveAsync(false);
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
                Cancel();
                _image = null; _photo = null;
                Remember(name);
                _file = file;
                Show(p);
                await RememberFileAsync();
            }
            else
            {
                var (pixels, photo) = await Task.Run(() => ImageLoader.Load(mem));
                Cancel();
                _image = pixels; _photo = photo;
                Remember(name);
                WidthInput.Maximum = Math.Max(WidthInput.Minimum, PatternConverter.MaxWidth(pixels));
                // Das alte Muster darf nicht mehr abgehakt werden, während das neue entsteht
                _progress = null;
                View.Show(null, null, null);
                _delay.Stop();
                await ConvertAsync();
            }
            Options.IsEnabled = _image != null;
            ModePhoto.IsEnabled = _image != null;
            if (_image == null && ModePhoto.IsChecked == true) ModeBoth.IsChecked = true;
        }
        finally { Busy.IsVisible = false; }
    }

    private void Remember(string name)
    {
        _name = Path.GetFileNameWithoutExtension(name) is { Length: > 0 } n ? n : "Muster";
        _file = null; _bookmark = null;
    }

    /// <summary>Merkzeichen der Datei holen, damit „Speichern“ sie auch nach einem Neustart wiederfindet.</summary>
    private async Task RememberFileAsync()
    {
        try { _bookmark = _file is { CanBookmark: true } f ? await f.SaveBookmarkAsync() : null; }
        catch (Exception) { _bookmark = null; }   // dann fragt „Speichern“ nach dem Neustart eben nach
        StateChanged();
    }

    private void Cancel() { _running?.Cancel(); _running = null; }

    private async Task ConvertAsync()
    {
        if (_image is not { } img) return;
        Cancel();
        var cts = _running = new CancellationTokenSource();
        var options = new ConvertOptions(WidthInput.Value, ColorsInput.Value, Smooth.IsChecked == true);
        Busy.IsVisible = true;
        try
        {
            var p = await Task.Run(() => PatternConverter.Convert(img, options, cts.Token), cts.Token);
            // Wurde inzwischen abgehakt, bleibt das bisherige Muster
            if (!cts.IsCancellationRequested && _progress is not { Done: > 0 }) Show(p);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { ShowError(e); }
        finally { if (_running == cts) { _running = null; Busy.IsVisible = false; } }
    }

    private void Show(Pattern p)
    {
        _pattern = p;
        Hint.IsVisible = false;
        Save.IsEnabled = SaveAs.IsEnabled = true;
        _progress = new StitchProgress(p);
        _progress.Changed += ProgressChanged;
        _unsaved = false;
        _totals = p.CountStitches();
        ColorList.SelectedIndex = -1;
        _rows = p.Colors.Select(c => new ColorRow(new SolidColorBrush(c.Thread.Rgb | 0xFF000000), c.Symbol.ToString(), "DMC " + c.Thread.DisplayId)).ToArray();
        ColorList.ItemsSource = _rows;
        ListHead.Text = $"{p.Colors.Count} Garne, {_progress.Total.ToString("N0", De)} Stiche";
        View.Show(p, _progress, _photo);
        ShowHint();
        UpdateTexts();
        UpdateProgress();
        StateChanged();
    }

    private void ProgressChanged()
    {
        _unsaved = true;
        UpdateProgress();
        StateChanged();
    }

    private void UpdateProgress()
    {
        var pr = _progress!;
        bool started = pr.Done > 0;
        for (int i = 0; i < _rows.Length; i++)
        {
            int done = pr.DoneByColor[i];
            _rows[i].Count = done == 0 ? N(_totals[i]) : done == _totals[i] ? "fertig" : $"{N(done)} / {N(_totals[i])}";
        }
        Undo.IsEnabled = pr.CanUndo; Redo.IsEnabled = pr.CanRedo;
        if (ProgressPanel.IsVisible != started)
        {
            Options.IsVisible = !started; ProgressPanel.IsVisible = started;
            // Avalonia misst das Panel neu, ordnet es aber nicht neu an; die Garnliste bliebe sonst stehen
            SidePanel.InvalidateArrange();
        }
        // Abgerundet, damit 100 % wirklich fertig heißt
        double share = pr.Total == 0 ? 0 : pr.Done / (double)pr.Total;
        ProgressLine.Value = share;
        ProgressText.Text = $"Gestickt: {(Math.Floor(share * 1000) / 10).ToString("0.0", De)} % ({N(pr.Done)} von {N(pr.Total)})";
        static string N(int n) => n.ToString("N0", De);
    }

    private void ShowHint()
    {
        if (_pattern == null) return;
        Status.Text = View.Tool == Tool.Hand ? "Garn antippen: Farbe hervorheben. Kästchen antippen: Garn anzeigen."
            : View.Highlight >= 0 ? $"Es wird nur DMC {_pattern.Colors[View.Highlight].Thread.DisplayId} abgehakt. Zwei Finger verschieben und zoomen."
            : "Über die Stiche streichen hakt ab, bei erledigten entfernt es den Haken. Zwei Finger verschieben und zoomen.";
    }

    private void ShowCell(int x, int y)
    {
        byte c = _pattern![x, y];
        string what = c == Pattern.Empty ? "leer" : $"DMC {_pattern.Colors[c].Thread.DisplayId}, Symbol {_pattern.Colors[c].Symbol}";
        Status.Text = $"Spalte {x + 1}, Reihe {y + 1}: {what}";
    }

    /// <returns>Wurde gespeichert?</returns>
    private async Task<bool> SaveAsync(bool ask)
    {
        if (_pattern is not { } p || TopLevel.GetTopLevel(this) is not { } top) return false;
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
                Title = "Muster speichern", SuggestedFileName = _name + PatternFile.Extension,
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
        PatternFile.Save(p, mem);
        int version = _progress!.Version;
        mem.Position = 0;
        await using (var s = await file.OpenWriteAsync())
        {
            if (s.CanSeek) s.SetLength(0);
            await mem.CopyToAsync(s);
        }
        _file = file;
        _name = Path.GetFileNameWithoutExtension(file.Name) is { Length: > 0 } n ? n : _name;
        if (_pattern == p && _progress.Version == version) _unsaved = false;
        await RememberFileAsync();
        Status.Text = $"Gespeichert: {file.Name}";
    }

    private void ShowError(Exception e) => Status.Text = "Fehler: " + e.Message;
}
