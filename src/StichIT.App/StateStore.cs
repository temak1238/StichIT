using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using StichIT.Core;

namespace StichIT.App;

/// <param name="Bookmark">Merkzeichen der zuletzt gespeicherten Datei, um ohne Nachfrage weiterzuspeichern.</param>
/// <param name="Unsaved">Fortschritt, der noch in keiner Datei steht.</param>
/// <param name="InFile">Der Stand steht genau so in einer Datei.</param>
/// <param name="PhotoFile">Datei mit dem Foto daneben, damit es nicht bei jedem Haken neu geschrieben wird.</param>
public sealed record StateInfo(string Name, string? Bookmark, bool Unsaved, string? PhotoFile = null, ConvertOptions? Options = null, bool Edited = false, bool InFile = false);

[JsonSerializable(typeof(StateInfo))]
internal sealed partial class StateJson : JsonSerializerContext;

/// <summary>Sichert den Arbeitsstand im Datenordner der App, damit beim Beenden nichts verloren geht.</summary>
public sealed class StateStore(string folder)
{
    private readonly object _lock = new();
    private int _written;
    private byte[]? _photo;
    private string? _photoFile;
    private string PatternPath => Path.Combine(folder, "stand" + PatternFile.Extension);
    private string InfoPath => Path.Combine(folder, "stand.json");

    public static StateStore ForApp() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "StichIT"));

    /// <summary>Gewähltes Design: true = dunkel, false = hell, null = wie das Gerät.</summary>
    public bool? DarkTheme
    {
        get => ReadSetting("design.txt") switch { "dunkel" => true, "hell" => false, _ => null };
        set => WriteSetting("design.txt", value switch { true => "dunkel", false => "hell", _ => "" });
    }

    /// <summary>Größe der Bedienung in Prozent.</summary>
    public int Scale
    {
        get => int.TryParse(ReadSetting("groesse.txt"), out int v) ? v : 100;
        set => WriteSetting("groesse.txt", value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Version, die nicht mehr von selbst angeboten wird.</summary>
    public string? SkippedUpdate
    {
        get => ReadSetting("update.txt");
        set => WriteSetting("update.txt", value ?? "");
    }

    private string? ReadSetting(string file)
    {
        try { return File.ReadAllText(Path.Combine(folder, file)).Trim(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private void WriteSetting(string file, string value)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, file), value);
    }

    /// <param name="number">Laufende Nummer; ein älterer Stand überschreibt nie einen neueren.</param>
    public void Save(byte[] pattern, StateInfo info, PatternSource? source, int number)
    {
        lock (_lock)
        {
            if (number < _written) return;
            Directory.CreateDirectory(folder);
            if (!ReferenceEquals(_photo, source?.Photo))
            {
                // Eigener Name je Foto: Das alte bleibt liegen, bis der neue Stand vollständig ist
                _photoFile = source == null ? null : $"foto-{Convert.ToHexString(SHA256.HashData(source.Photo))[..16]}";
                if (_photoFile != null && !File.Exists(Path.Combine(folder, _photoFile))) Replace(Path.Combine(folder, _photoFile), source!.Photo);
                _photo = source?.Photo;
            }
            info = info with { PhotoFile = _photoFile, Options = source?.Options, Edited = source?.Edited ?? false };
            Replace(PatternPath, pattern);
            Replace(InfoPath, JsonSerializer.SerializeToUtf8Bytes(info, StateJson.Default.StateInfo));
            foreach (var f in Directory.EnumerateFiles(folder, "foto-*")) if (Path.GetFileName(f) != _photoFile) File.Delete(f);
            _written = number;
        }
    }

    public (Pattern Pattern, StateInfo Info)? Load()
    {
        lock (_lock)
        {
            if (!File.Exists(PatternPath)) return null;
            using var s = File.OpenRead(PatternPath);
            var p = PatternFile.Load(s);
            // Ohne lesbare Angaben gilt der Stand als ungespeichert, damit vor dem Verwerfen gefragt wird
            StateInfo info = new("Muster", null, true);
            try { info = JsonSerializer.Deserialize(File.ReadAllBytes(InfoPath), StateJson.Default.StateInfo) ?? info; }
            catch (Exception e) when (e is IOException or JsonException) { }
            if (info is { PhotoFile: { } name, Options: { } options } && Path.GetFileName(name) == name && File.Exists(Path.Combine(folder, name)))
            {
                p.Source = new PatternSource(File.ReadAllBytes(Path.Combine(folder, name)), options, info.Edited);
                _photo = p.Source.Photo; _photoFile = name;
            }
            return (p, info);
        }
    }

    // Erst daneben schreiben, dann tauschen: Ein Abbruch lässt den alten Stand heil
    private static void Replace(string path, byte[] data)
    {
        File.WriteAllBytes(path + ".neu", data);
        File.Move(path + ".neu", path, overwrite: true);
    }
}
