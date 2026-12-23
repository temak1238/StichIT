using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StichIT.Core;

/// <summary>Eigenes Dateiformat .stichit: gzip-gepacktes JSON, gleich auf PC und Tablet.</summary>
public static class PatternFile
{
    public const string Extension = ".stichit";
    private const int CurrentVersion = 1;
    private const long MaxJson = 32 * 1024 * 1024;

    public static void Save(Pattern p, Stream target)
    {
        var dto = new FileDto(CurrentVersion, p.Width, p.Height,
            p.Colors.Select(c => new ColorDto(c.Thread.Id, c.Symbol.ToString())).ToArray(),
            p.Cells, p.PartStitches.ToArray(), p.BackStitches.ToArray());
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
        return p;
    }
}

internal sealed record ColorDto(string Dmc, string Symbol);
internal sealed record FileDto(int Version, int Width, int Height, ColorDto[] Colors, byte[] Cells, PartStitch[]? Parts, BackStitch[]? Backs);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true, RespectNullableAnnotations = true)]
[JsonSerializable(typeof(FileDto))]
internal sealed partial class FileJson : JsonSerializerContext;
