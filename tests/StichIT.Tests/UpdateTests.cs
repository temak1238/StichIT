using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using StichIT.App;

namespace StichIT.Tests;

/// <summary>Update gegen ein nachgestelltes GitHub und einen Programmordner zum Wegwerfen.</summary>
public sealed class UpdateTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("stichit-update-test").FullName;
    private string Program => Path.Combine(_dir, "programm");
    private string Exe => Path.Combine(Program, Updater.ExeName);
    private static Version New => Updater.AppVersion;

    public UpdateTests()
    {
        Directory.CreateDirectory(Path.Combine(Program, "eigenes"));
        File.WriteAllText(Exe, "alt");
        File.WriteAllText(Path.Combine(Program, "gleich.txt"), "gleich");
        File.WriteAllText(Path.Combine(Program, "eigenes", "blume.old"), "bleibt");
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private sealed class GitHub(string release, byte[] zip, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int Downloads;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            bool api = request.RequestUri!.Host == "api.github.com";
            if (!api) Downloads++;
            return Task.FromResult(new HttpResponseMessage(api ? status : HttpStatusCode.OK) { Content = api ? new StringContent(release) : new ByteArrayContent(zip) });
        }
    }

    /// <summary>Paket wie aus Build-Package.ps1: alles in einem Ordner. Als Programm dient eine DLL mit echter Versionsangabe.</summary>
    private static byte[] Package(Action<ZipArchive>? more = null)
    {
        using var mem = new MemoryStream();
        using (var zip = new ZipArchive(mem, ZipArchiveMode.Create, true))
        {
            string root = $"StichIT-{New.ToString(3)}-win-x64/";
            zip.CreateEntryFromFile(typeof(Updater).Assembly.Location, root + Updater.ExeName);
            void Add(string name, string text) { using var w = new StreamWriter(zip.CreateEntry(root + name).Open()); w.Write(text); }
            Add("gleich.txt", "gleich");
            Add("neu/datei.txt", "neu");
            more?.Invoke(zip);
        }
        return mem.ToArray();
    }

    private static string Release(byte[] zip, string? tag = null, string? sha = null, string? url = null)
    {
        string name = $"StichIT-{New.ToString(3)}-win-x64.zip";
        return JsonSerializer.Serialize(new
        {
            tag_name = tag ?? "v" + New.ToString(3), body = "**Neu**\r\n\r\n- Erstens\r\n- Zweitens\r\n\r\n**Android:** Obtainium",
            assets = new object[]
            {
                new { name = "StichIT.apk", browser_download_url = "https://github.com/temak1238/StichIT/releases/download/v1/StichIT.apk", size = 5 },
                new { name, browser_download_url = url ?? $"https://github.com/temak1238/StichIT/releases/download/v1/{name}", size = zip.Length, digest = "sha256:" + (sha ?? Convert.ToHexStringLower(SHA256.HashData(zip))) },
            },
        });
    }

    private Updater Old(HttpMessageHandler h) => new(Program, new Version(0, 1, 0), h);

    private void AssertUntouched()
    {
        Assert.Equal("alt", File.ReadAllText(Exe));
        Assert.Equal(3, Directory.GetFiles(Program, "*", SearchOption.AllDirectories).Length);
    }

    [Theory]
    [InlineData("v0.7.2", "0.7.2")]
    [InlineData("0.8", "0.8.0")]
    [InlineData("1.2.3+abc", "1.2.3")]
    [InlineData("neu", null)]
    [InlineData(null, null)]
    public void Version_lesen(string? text, string? expected) => Assert.Equal(expected, Updater.ParseVersion(text)?.ToString());

    [Fact]
    public async Task Findet_nur_neuere_Versionen_und_nur_Pakete_aus_dem_eigenen_Repo()
    {
        var zip = Package();
        var info = await Old(new GitHub(Release(zip), zip)).CheckAsync();
        Assert.Equal(New, info!.Version);
        Assert.Equal(zip.Length, info.Package!.Size);
        Assert.Equal("Neu\n\n• Erstens\n• Zweitens", Updater.ShortNotes(info.Notes));
        Assert.Null(await new Updater(Program, New, new GitHub(Release(zip), zip)).CheckAsync());
        Assert.Null(await new Updater(Program, new Version(99, 0, 0), new GitHub(Release(zip), zip)).CheckAsync());
        Assert.Null((await Old(new GitHub(Release(zip, url: "https://example.com/StichIT.zip"), zip)).CheckAsync())!.Package);
        await Assert.ThrowsAsync<HttpRequestException>(() => Old(new GitHub("", zip, HttpStatusCode.Forbidden)).CheckAsync());
        await Assert.ThrowsAsync<InvalidDataException>(() => Old(new GitHub("<html>", zip)).CheckAsync());
    }

    [Fact]
    public async Task Ersetzt_auch_offene_Programmdateien_und_lässt_eigene_Dateien_in_Ruhe()
    {
        var zip = Package();
        var updater = Old(new GitHub(Release(zip), zip));
        var info = (await updater.CheckAsync())!;
        string file = await updater.DownloadAsync(info.Package!, null, default);
        using (new FileStream(Exe, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))   // wie ein laufendes Programm
            Assert.Equal(2, updater.Install(file, info.Version));
        File.Delete(file);
        Assert.Equal(File.ReadAllBytes(typeof(Updater).Assembly.Location), File.ReadAllBytes(Exe));
        Assert.Equal("neu", File.ReadAllText(Path.Combine(Program, "neu", "datei.txt")));
        updater.CleanUp();
        Assert.Equal(["blume.old", "datei.txt", "gleich.txt", Updater.ExeName], Directory.GetFiles(Program, "*", SearchOption.AllDirectories).Select(f => Path.GetFileName(f)!).Order(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Beschädigte_und_falsche_Pakete_ändern_nichts()
    {
        var zip = Package();
        var updater = Old(new GitHub(Release(zip, sha: new string('0', 64)), zip));
        await Assert.ThrowsAsync<InvalidDataException>(async () => await updater.DownloadAsync((await updater.CheckAsync())!.Package!, null, default));
        updater = Old(new GitHub(Release(zip), zip[..^10]));
        await Assert.ThrowsAsync<InvalidDataException>(async () => await updater.DownloadAsync((await updater.CheckAsync())!.Package!, null, default));

        string file = Path.Combine(_dir, "paket.zip");
        File.WriteAllBytes(file, zip);
        Assert.Throws<InvalidDataException>(() => updater.Install(file, new Version(9, 9, 9)));
        AssertUntouched();
        // Pfad aus dem Paket heraus
        File.WriteAllBytes(file, Package(z => z.CreateEntry("../../böse.txt")));
        Assert.ThrowsAny<IOException>(() => updater.Install(file, New));
        AssertUntouched();
    }

    [Fact]
    public void Gesperrte_Datei_stellt_die_alte_Version_wieder_her()
    {
        string file = Path.Combine(_dir, "paket.zip"), locked = Path.Combine(Program, "zuletzt.txt");
        File.WriteAllBytes(file, Package(z => { using var w = new StreamWriter(z.CreateEntry($"StichIT-{New.ToString(3)}-win-x64/zuletzt.txt").Open()); w.Write("neu"); }));
        File.WriteAllText(locked, "alt!");
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read))   // ohne Delete: lässt sich nicht umbenennen
            Assert.ThrowsAny<IOException>(() => Old(new GitHub("", [])).Install(file, New));
        Assert.Equal("alt!", File.ReadAllText(locked));
        File.Delete(locked);
        AssertUntouched();
    }

    [Fact]
    public Task Dialog_überspringen_einspielen_und_neu_starten() => ViewTests.Run(async () =>
    {
        var zip = Package();
        var hub = new GitHub(Release(zip), zip);
        var store = new StateStore(Path.Combine(_dir, "stand"));
        var main = new MainView(store);
        var win = new Window { Width = 1280, Height = 800, Content = main };
        win.Show();
        T Get<T>(string name) where T : Control => main.FindControl<T>(name)!;
        void Click(string name) => Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await main.SearchUpdateAsync(true);
        Assert.False(Get<Button>("UpdateSearch").IsVisible);   // Tablet: kein Eintrag, keine Suche
        Assert.False(Get<Border>("UpdatePanel").IsVisible);

        main.UseUpdater(Old(hub));
        Assert.True(Get<Button>("UpdateSearch").IsVisible);
        await main.SearchUpdateAsync(false);
        Assert.True(Get<Border>("UpdatePanel").IsVisible);
        ViewTests.Shot(win, "40-update");
        Click("UpdateLater");
        Assert.False(Get<Border>("UpdatePanel").IsVisible);
        await main.SearchUpdateAsync(false);
        Click("UpdateSkip");
        await main.SearchUpdateAsync(false);
        Assert.False(Get<Border>("UpdatePanel").IsVisible);    // übersprungen
        await main.SearchUpdateAsync(true);
        Assert.True(Get<Border>("UpdatePanel").IsVisible);     // von Hand trotzdem
        AssertUntouched();

        await main.OpenAsync(new MemoryStream(ViewTests.TestImage()), "blume.png");
        var restarted = new TaskCompletionSource();
        main.RestartRequested += () =>
        {
            Assert.NotNull(new StateStore(Path.Combine(_dir, "stand")).Load());   // Muster ist vorher gesichert
            restarted.TrySetResult();
        };
        Click("UpdateStart");
        await restarted.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.False(main.Installing);
        Assert.Equal(1, hub.Downloads);
        Assert.Equal(File.ReadAllBytes(typeof(Updater).Assembly.Location), File.ReadAllBytes(Exe));

        main.UseUpdater(new Updater(Program, New, hub));
        await main.SearchUpdateAsync(true);
        Assert.Contains("aktuell", Get<TextBlock>("Status").Text);
        main.UseUpdater(Old(new GitHub("", [], HttpStatusCode.ServiceUnavailable)));
        await main.SearchUpdateAsync(true);
        Assert.Contains("503", Get<TextBlock>("Status").Text);
        win.Close();
    });
}
