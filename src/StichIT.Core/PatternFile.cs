using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StichIT.Core;

/// <summary>Eigenes Dateiformat .stichit: gzip-gepacktes JSON, gleich auf PC und Tablet.</summary>
public static class PatternFile
{
    public const string Extension = ".stichit";
    /// <summary>Name ohne Endung; auch eine doppelte (Fehler bis 0.4.0) fällt weg.</summary>
    public static string BaseName(string fileName)
    {
        string name = Path.GetFileNameWithoutExtension(fileName);
        while (name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) name = name[..^Extension.Length];
        return name.Trim() is { Length: > 0 } n ? n : "Muster";
    }

    /// <summary>Name für eine weitere Fassung: „Blume“ → „Blume 2“ → „Blume 3“.</summary>
    public static string NextName(string name)
    {
        int space = name.LastIndexOf(' ');
        return space > 0 && int.TryParse(name.AsSpan(space + 1), System.Globalization.NumberStyles.None, null, out int n) && n is >= 2 and < 1000
            ? $"{name[..space]} {n + 1}" : name + " 2";
    }

    // 1: Muster; 2: dazu der Fortschritt; 3: dazu das Foto; 4: Teil- und Rückstiche; 5: Foto mit Zuschnitt oder Tonwerten. Geschrieben wird die kleinste passende,
    // damit ältere Versionen möglichst viele Dateien lesen.
    private const int CurrentVersion = 5;
    private const long MaxJson = 64 * 1024 * 1024;

    public static void Save(Pattern p, Stream target)
    {
        // Verborgene Plätze weglassen, die übrigen rücken auf
        var map = new byte[256];
        Array.Fill(map, Pattern.Empty);
        byte next = 0;
        for (int i = 0; i < p.Colors.Count; i++) if (!p.Colors[i].Hidden) map[i] = next++;
        var dto = new FileDto(p.Source?.Options.Adjust != null ? 5 : p.PartStitches.Count + p.BackStitches.Count > 0 ? 4 : p.Source != null ? 3 : p.Done.Contains(true) ? 2 : 1, p.Width, p.Height,
            p.Colors.Where(c => !c.Hidden).Select(c => new ColorDto(c.Thread.Id, c.Symbol.ToString())).ToArray(),
            Array.ConvertAll(p.Cells, c => map[c]),
            p.PartStitches.Select(s => s with { Color = map[s.Color] }).ToArray(), p.BackStitches.Select(s => s with { Color = map[s.Color] }).ToArray(), PackDone(p), p.Source);
        using var gz = new GZipStream(target, CompressionLevel.Optimal, leaveOpen: true);
        JsonSerializer.Serialize(gz, dto, FileJson.Default.FileDto);
    }

    public static Pattern Load(Stream source)
    {
        FileDto dto;
        try
        {
            using var gz = new GZipStream(source, CompressionMode.Decompress, leaveOpen: true);
            using var json = new MemoryStream();
            var buffer = new byte[81920];
            for (int n; (n = gz.Read(buffer)) > 0;)
            {
                json.Write(buffer, 0, n);
                if (json.Length > MaxJson) throw new InvalidDataException("Die Datei ist zu groß.");
            }
            json.Position = 0;
            dto = JsonSerializer.Deserialize(json, FileJson.Default.FileDto) ?? throw new InvalidDataException("Die Datei ist leer.");
        }
        catch (JsonException e) { throw new InvalidDataException("Das ist kein StichIT-Muster.", e); }
        if (dto.Version > CurrentVersion) throw new InvalidDataException("Das Muster stammt aus einer neueren StichIT-Version.");
        if (dto.Colors is null || dto.Cells is null) throw new InvalidDataException("Das Muster ist unvollständig.");

        var colors = dto.Colors.Select(c => new PatternColor(
            Dmc.Find(c.Dmc) ?? throw new InvalidDataException($"Unbekannte DMC-Farbe {c.Dmc}."),
            c.Symbol.Length == 1 ? c.Symbol[0] : throw new InvalidDataException("Ungültiges Symbol."))).ToArray();
        Pattern p;
        try { p = new Pattern(dto.Width, dto.Height, dto.Cells, colors); }
        catch (ArgumentException e) { throw new InvalidDataException(e.Message, e); }
        foreach (var s in dto.Parts ?? [])
        {
            if (s.X < 0 || s.Y < 0 || s.X >= p.Width || s.Y >= p.Height || s.Color < 0 || s.Color >= colors.Length || !Enum.IsDefined(s.Kind))
                throw new InvalidDataException("Ungültiger Teilstich.");
            p.PartStitches.Add(s);
        }
        foreach (var s in dto.Backs ?? [])
        {
            if (Math.Min(s.X1, s.X2) < 0 || Math.Min(s.Y1, s.Y2) < 0 || Math.Max(s.X1, s.X2) > 2 * p.Width || Math.Max(s.Y1, s.Y2) > 2 * p.Height || s.Color < 0 || s.Color >= colors.Length)
                throw new InvalidDataException("Ungültiger Rückstich.");
            p.BackStitches.Add(s);
        }
        if (dto.Done is { } done)
        {
            if (done.Length != (p.Cells.Length + 7) / 8) throw new InvalidDataException("Der Fortschritt passt nicht zum Muster.");
            for (int i = 0; i < p.Done.Length; i++) p.Done[i] = (done[i / 8] >> i % 8 & 1) != 0 && p.Cells[i] != Pattern.Empty;
        }
        p.Source = dto.Source;
        return p;
    }

    /// <summary>Ein Bit je Kästchen; null ohne Fortschritt.</summary>
    private static byte[]? PackDone(Pattern p)
    {
        if (!p.Done.Contains(true)) return null;
        var bits = new byte[(p.Done.Length + 7) / 8];
        for (int i = 0; i < p.Done.Length; i++) if (p.Done[i]) bits[i / 8] |= (byte)(1 << i % 8);
        return bits;
    }
}

internal sealed record ColorDto(string Dmc, string Symbol);
internal sealed record FileDto(int Version, int Width, int Height, ColorDto[] Colors, byte[] Cells, PartStitch[]? Parts, BackStitch[]? Backs, byte[]? Done, PatternSource? Source);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, RespectNullableAnnotations = true)]
[JsonSerializable(typeof(FileDto))]
internal sealed partial class FileJson : JsonSerializerContext;
