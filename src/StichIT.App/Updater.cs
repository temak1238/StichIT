using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace StichIT.App;

/// <param name="Sha256">Prüfsumme laut GitHub, klein geschrieben; null = keine angegeben.</param>
public sealed record UpdatePackage(string Name, string Url, long Size, string? Sha256);

/// <summary>Neuestes Release auf GitHub.</summary>
/// <param name="Package">Windows-Paket; null = fehlt im Release.</param>
public sealed record UpdateInfo(Version Version, string Notes, string PageUrl, UpdatePackage? Package);

/// <summary>Update des Windows-Programms aus dem GitHub-Release (auf dem Tablet macht das Obtainium). Laufende Dateien
/// werden umbenannt und beim nächsten Start gelöscht. Andere Dateien im Programmordner bleiben unberührt.</summary>
/// <param name="folder">Programmordner.</param>
/// <param name="handler">Für Tests; null = echtes Netz.</param>
public sealed class Updater(string folder, Version current, HttpMessageHandler? handler = null)
{
    public const string ExeName = "StichIT.exe";
    private const string Repo = "temak1238/StichIT";
    private const string DownloadPrefix = "https://github.com/" + Repo + "/releases/download/";
    // Eigene Endung, damit beim Aufräumen nie fremde Dateien verschwinden
    private const string OldSuffix = ".stichit-alt";

    private readonly HttpClient _http = CreateClient(handler);

    public Version Current => current;
    public string Folder => folder;

    public static Version AppVersion => Normalize(typeof(Updater).Assembly.GetName().Version ?? new(0, 0, 0));

    /// <summary>Nur für das ausgelieferte Windows-Programm.</summary>
    public static Updater? ForApp() =>
        OperatingSystem.IsWindows() && Environment.ProcessPath is { } exe && Path.GetFileName(exe).Equals(ExeName, StringComparison.OrdinalIgnoreCase)
            ? new Updater(Path.GetDirectoryName(exe)!, AppVersion) : null;

    private static HttpClient CreateClient(HttpMessageHandler? handler)
    {
        var h = handler == null ? new HttpClient() : new HttpClient(handler);
        h.Timeout = Timeout.InfiniteTimeSpan;
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("StichIT-Updater", "1.0"));
        return h;
    }

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>„v0.7.2“ → 0.7.2, immer drei Stellen.</summary>
    public static Version? ParseVersion(string? text)
    {
        string t = (text ?? "").Trim().TrimStart('v', 'V').Split('-', '+', ' ')[0];
        return Version.TryParse(t, out var v) ? Normalize(v) : null;
    }

    /// <summary>Neueres Release oder null. Wirft bei Netz- und API-Fehlern.</summary>
    public async Task<UpdateInfo?> CheckAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases/latest");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        try
        {
            using var response = await _http.SendAsync(request, limit.Token);
            if (!response.IsSuccessStatusCode) throw new HttpRequestException($"GitHub antwortet mit {(int)response.StatusCode}.");
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(limit.Token));
            var root = json.RootElement;
            var version = ParseVersion(Text(root, "tag_name")) ?? throw new InvalidDataException("Unerwartete Antwort von GitHub.");
            if (version <= Normalize(current)) return null;
            UpdatePackage? package = null;
            if (root.TryGetProperty("assets", out var assets))
                foreach (var a in assets.EnumerateArray())
                {
                    string name = Text(a, "name"), url = Text(a, "browser_download_url"), digest = Text(a, "digest");
                    if (name != $"StichIT-{version.ToString(3)}-win-x64.zip" || !url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) continue;
                    package = new(name, url, a.TryGetProperty("size", out var size) ? size.GetInt64() : 0,
                        digest.StartsWith("sha256:", StringComparison.Ordinal) ? digest[7..].ToLowerInvariant() : null);
                }
            return new(version, Text(root, "body"), $"https://github.com/{Repo}/releases/latest", package);
        }
        catch (OperationCanceledException) { throw new HttpRequestException("GitHub antwortet nicht."); }
        catch (JsonException) { throw new InvalidDataException("Unerwartete Antwort von GitHub."); }
    }

    private static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    /// <summary>Neuerungen ohne Auszeichnung und ohne die Hinweise zum Installieren.</summary>
    public static string ShortNotes(string notes)
    {
        string t = notes.Replace("\r", "");
        int cut = t.IndexOf("**Android:**", StringComparison.Ordinal);
        return (cut >= 0 ? t[..cut] : t).Replace("**", "").Replace("\n- ", "\n• ").Trim();
    }

    public bool CanWrite()
    {
        try
        {
            string probe = Path.Combine(folder, $"schreibtest-{Guid.NewGuid():N}{OldSuffix}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Paket in eine neue temporäre Datei laden und Größe und Prüfsumme prüfen.</summary>
    public async Task<string> DownloadAsync(UpdatePackage package, IProgress<double>? progress, CancellationToken cancel)
    {
        string path = Path.Combine(Path.GetTempPath(), $"StichIT-{Guid.NewGuid():N}.zip");
        try
        {
            using var response = await _http.GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead, cancel);
            response.EnsureSuccessStatusCode();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long done = 0;
            await using (var source = await response.Content.ReadAsStreamAsync(cancel))
            await using (var target = File.Create(path))
            {
                var buffer = new byte[1 << 16];
                double shown = 0;
                while (true)
                {
                    // Eine stehende Verbindung soll nicht ewig warten
                    using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    stall.CancelAfter(TimeSpan.FromSeconds(60));
                    int n;
                    try { n = await source.ReadAsync(buffer, stall.Token); }
                    catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new IOException("Die Verbindung ist abgebrochen."); }
                    if (n == 0) break;
                    await target.WriteAsync(buffer.AsMemory(0, n), cancel);
                    hash.AppendData(buffer, 0, n);
                    done += n;
                    if (package.Size > 0 && (double)done / package.Size - shown >= 0.01) progress?.Report(shown = (double)done / package.Size);
                }
            }
            if (package.Size > 0 && done != package.Size) throw new InvalidDataException("Der Download ist unvollständig.");
            if (package.Sha256 != null && Convert.ToHexStringLower(hash.GetHashAndReset()) != package.Sha256) throw new InvalidDataException("Die Prüfsumme des Pakets stimmt nicht.");
            return path;
        }
        catch { TryDelete(path); throw; }
    }

    /// <summary>Paket einspielen. Bei einem Fehler kommen alle schon ersetzten Dateien zurück.</summary>
    /// <returns>Zahl der ersetzten Dateien.</returns>
    public int Install(string zip, Version expected)
    {
        string stage = Directory.CreateTempSubdirectory("StichIT-Update-").FullName;
        var replaced = new List<(string Target, string? Old)>();
        try
        {
            ZipFile.ExtractToDirectory(zip, stage);   // lehnt Pfade außerhalb des Ziels ab
            // Im Paket liegt alles in einem Ordner mit der Version im Namen
            string root = File.Exists(Path.Combine(stage, ExeName)) ? stage : Directory.GetDirectories(stage) is [var only] ? only : stage;
            string exe = Path.Combine(root, ExeName);
            if (!File.Exists(exe)) throw new InvalidDataException($"{ExeName} fehlt im Paket.");
            if (ParseVersion(FileVersionInfo.GetVersionInfo(exe).ProductVersion) is var got && got != expected) throw new InvalidDataException($"Das Paket enthält Version {got} statt {expected}.");

            foreach (string source in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(folder, Path.GetRelativePath(root, source));
                string? old = null;
                if (File.Exists(target))
                {
                    if (Same(source, target)) continue;
                    old = target + OldSuffix;
                    File.Delete(old);
                    File.Move(target, old);   // geht auch bei Dateien des laufenden Programms
                }
                replaced.Add((target, old));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(source, target);
            }
            return replaced.Count;
        }
        catch
        {
            foreach (var (target, old) in Enumerable.Reverse(replaced))
            {
                TryDelete(target);
                try { if (old != null) File.Move(old, target, overwrite: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            throw;
        }
        finally
        {
            try { Directory.Delete(stage, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Reste des letzten Updates entfernen; was noch gesperrt ist, geht beim nächsten Start.</summary>
    public void CleanUp()
    {
        try { foreach (string f in Directory.GetFiles(folder, "*" + OldSuffix, SearchOption.AllDirectories)) TryDelete(f); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void StartNew() => Process.Start(new ProcessStartInfo(Path.Combine(folder, ExeName)) { UseShellExecute = false, WorkingDirectory = folder });

    internal static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static bool Same(string a, string b)
    {
        if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
        using var x = File.OpenRead(a);
        using var y = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return SHA256.HashData(x).AsSpan().SequenceEqual(SHA256.HashData(y));
    }
}
