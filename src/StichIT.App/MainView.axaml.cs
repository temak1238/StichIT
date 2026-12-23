using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SkiaSharp;
using StichIT.Core;

namespace StichIT.App;

/// <summary>Zeile der Garnliste.</summary>
public sealed record ColorRow(IBrush Brush, string Symbol, string Name, string Count);

public partial class MainView : UserControl
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private static readonly double[] FabricCounts = [11, 14, 16, 18, 20];

    private RgbaImage? _image;
    private SKImage? _photo;
    private Pattern? _pattern;
    private string _name = "Muster";
    private CancellationTokenSource? _running;
    private readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(250) };

    /// <summary>Läuft gerade eine Umwandlung (oder steht eine an)?</summary>
    public bool IsBusy => _delay.IsEnabled || Busy.IsVisible;
    public Pattern? Current => _pattern;

    public MainView()
    {
        InitializeComponent();
        Fabric.ItemsSource = FabricCounts.Select(c => $"Aida {c:0} ({(c / 2.54).ToString("0.0", De)} Stiche/cm)").ToArray();
        Fabric.SelectedIndex = 1;
        UpdateTexts();

        _delay.Tick += (_, _) => { _delay.Stop(); _ = ConvertAsync(); };
        WidthSlider.ValueChanged += (_, _) => Changed();
        ColorsSlider.ValueChanged += (_, _) => Changed();
        Smooth.IsCheckedChanged += (_, _) => Changed();
        Fabric.SelectionChanged += (_, _) => UpdateTexts();

        OpenImage.Click += async (_, _) => await PickAsync("Bild öffnen", [FilePickerFileTypes.ImageAll]);
        OpenPattern.Click += async (_, _) => await PickAsync("Muster öffnen", OperatingSystem.IsAndroid() ? [FilePickerFileTypes.All] : [PatternType]);
        Save.Click += async (_, _) => await SaveAsync();

        ModeColor.IsCheckedChanged += (_, _) => SetMode();
        ModeSymbol.IsCheckedChanged += (_, _) => SetMode();
        ModeBoth.IsCheckedChanged += (_, _) => SetMode();
        ModePhoto.IsCheckedChanged += (_, _) => SetMode();
        FitButton.Click += (_, _) => View.Fit();
        ToggleSide.Click += (_, _) => Side.IsVisible = !Side.IsVisible;
        ColorList.SelectionChanged += (_, _) => View.Highlight = ColorList.SelectedIndex;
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
        if (_image == null) return;
        _delay.Stop();
        _delay.Start();
    }

    private void UpdateTexts()
    {
        int w = (int)WidthSlider.Value, h = _image != null ? PatternConverter.HeightFor(_image, w) : 0;
        WidthText.Text = h > 0 ? $"Größe: {w} × {h} Stiche" : $"Breite: {w} Stiche";
        ColorsText.Text = $"Höchstens {(int)ColorsSlider.Value} Farben";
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
            await OpenAsync(s, files[0].Name);
        }
        catch (Exception e) { ShowError(e); }
    }

    /// <summary>Datei beim Programmstart (Öffnen mit …).</summary>
    public async void OpenPath(string path)
    {
        try
        {
            await using var s = File.OpenRead(path);
            await OpenAsync(s, Path.GetFileName(path));
        }
        catch (Exception e) { ShowError(e); }
    }

    /// <summary>Bild oder Muster öffnen; was es ist, entscheidet der Inhalt.</summary>
    public async Task OpenAsync(Stream source, string name)
    {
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
                Show(p);
            }
            else
            {
                var (pixels, photo) = await Task.Run(() => ImageLoader.Load(mem));
                Cancel();
                _image = pixels; _photo = photo;
                Remember(name);
                WidthSlider.Maximum = Math.Min(400, PatternConverter.MaxWidth(pixels));
                _delay.Stop();
                await ConvertAsync();
            }
            Options.IsEnabled = _image != null;
            ModePhoto.IsEnabled = _image != null;
            if (_image == null && ModePhoto.IsChecked == true) ModeBoth.IsChecked = true;
        }
        finally { Busy.IsVisible = false; }
    }

    private void Remember(string name) => _name = Path.GetFileNameWithoutExtension(name) is { Length: > 0 } n ? n : "Muster";

    private void Cancel() { _running?.Cancel(); _running = null; }

    private async Task ConvertAsync()
    {
        if (_image is not { } img) return;
        Cancel();
        var cts = _running = new CancellationTokenSource();
        var options = new ConvertOptions((int)WidthSlider.Value, (int)ColorsSlider.Value, Smooth.IsChecked == true);
        Busy.IsVisible = true;
        try
        {
            var p = await Task.Run(() => PatternConverter.Convert(img, options, cts.Token), cts.Token);
            if (!cts.IsCancellationRequested) Show(p);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { ShowError(e); }
        finally { if (_running == cts) { _running = null; Busy.IsVisible = false; } }
    }

    private void Show(Pattern p)
    {
        _pattern = p;
        Hint.IsVisible = false;
        Save.IsEnabled = true;
        var count = p.CountStitches();
        ColorList.SelectedIndex = -1;
        ColorList.ItemsSource = p.Colors.Select((c, i) => new ColorRow(
            new SolidColorBrush(c.Thread.Rgb | 0xFF000000), c.Symbol.ToString(), "DMC " + c.Thread.DisplayId, count[i].ToString("N0", De))).ToArray();
        ListHead.Text = $"{p.Colors.Count} Garne, {count.Sum().ToString("N0", De)} Stiche";
        View.Show(p, _photo);
        Status.Text = "Garn antippen: Farbe hervorheben. Kästchen antippen: Garn anzeigen.";
        UpdateTexts();
    }

    private void ShowCell(int x, int y)
    {
        byte c = _pattern![x, y];
        string what = c == Pattern.Empty ? "leer" : $"DMC {_pattern.Colors[c].Thread.DisplayId}, Symbol {_pattern.Colors[c].Symbol}";
        Status.Text = $"Spalte {x + 1}, Reihe {y + 1}: {what}";
    }

    private async Task SaveAsync()
    {
        if (_pattern is not { } p || TopLevel.GetTopLevel(this) is not { } top) return;
        try
        {
            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Muster speichern", SuggestedFileName = _name + PatternFile.Extension,
                DefaultExtension = PatternFile.Extension.TrimStart('.'), FileTypeChoices = [PatternType],
            });
            if (file == null) return;
            // Erst vollständig im Speicher packen, damit ein Fehler keine halbe Datei hinterlässt
            using var mem = new MemoryStream();
            PatternFile.Save(p, mem);
            mem.Position = 0;
            await using var s = await file.OpenWriteAsync();
            if (s.CanSeek) s.SetLength(0);
            await mem.CopyToAsync(s);
            Status.Text = $"Gespeichert: {file.Name}";
        }
        catch (Exception e) { ShowError(e); }
    }

    private void ShowError(Exception e) => Status.Text = "Fehler: " + e.Message;
}
