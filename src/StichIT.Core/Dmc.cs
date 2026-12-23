using System.Globalization;

namespace StichIT.Core;

/// <summary>Ein Garn: Nummer auf der Banderole, Bildschirmfarbe (0xRRGGBB, nur Näherung), frühere Nummer oder "".</summary>
public sealed record Thread(string Id, uint Rgb, string FormerId)
{
    public Oklab Lab { get; } = Oklab.FromRgb(Rgb);
    public string DisplayId => FormerId.Length > 0 ? $"{Id} ({FormerId})" : Id;
}

/// <summary>DMC Mouliné (Art. 117), einfarbige Garne. Die Farbwerte sind selbst von einer Farbkarte gemessen
/// (tools/ThreadColors).</summary>
public static class Dmc
{
    public static IReadOnlyList<Thread> Threads { get; } = Load();
    private static readonly Dictionary<string, Thread> ById = Index();

    public static Thread? Find(string id) => ById.GetValueOrDefault(id.Trim().ToUpperInvariant());

    private static Dictionary<string, Thread> Index()
    {
        var map = Threads.ToDictionary(t => t.Id);
        foreach (var t in Threads.Where(t => t.FormerId.Length > 0)) map.TryAdd(t.FormerId, t);
        return map;
    }

    private static List<Thread> Load()
    {
        using var stream = typeof(Dmc).Assembly.GetManifestResourceStream("dmc.tsv")!;
        using var reader = new StreamReader(stream);
        var list = new List<Thread>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var f = line.Split('\t');
            list.Add(new Thread(f[0], uint.Parse(f[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture), f.Length > 2 ? f[2] : ""));
        }
        return list;
    }
}
