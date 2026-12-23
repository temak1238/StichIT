using System.Text.Json;
using System.Text.Json.Serialization;
using StichIT.Core;

namespace StichIT.App;

/// <param name="Bookmark">Merkzeichen der zuletzt gespeicherten Datei, um ohne Nachfrage weiterzuspeichern.</param>
/// <param name="Unsaved">Fortschritt, der noch in keiner Datei steht.</param>
public sealed record StateInfo(string Name, string? Bookmark, bool Unsaved);

[JsonSerializable(typeof(StateInfo))]
internal sealed partial class StateJson : JsonSerializerContext;

/// <summary>Sichert den Arbeitsstand im Datenordner der App, damit beim Beenden nichts verloren geht.</summary>
public sealed class StateStore(string folder)
{
    private readonly object _lock = new();
    private int _written;
    private string PatternPath => Path.Combine(folder, "stand" + PatternFile.Extension);
    private string InfoPath => Path.Combine(folder, "stand.json");

    public static StateStore ForApp() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "StichIT"));

    /// <param name="number">Laufende Nummer; ein älterer Stand überschreibt nie einen neueren.</param>
    public void Save(byte[] pattern, StateInfo info, int number)
    {
        lock (_lock)
        {
            if (number < _written) return;
            Directory.CreateDirectory(folder);
            Replace(PatternPath, pattern);
            Replace(InfoPath, JsonSerializer.SerializeToUtf8Bytes(info, StateJson.Default.StateInfo));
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
