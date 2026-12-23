using Avalonia.Controls;

namespace StichIT.App;

/// <summary>Suche nach einer neuen Version und ihr Einspielen (nur Windows).</summary>
public partial class MainView
{
    private Updater? _updater;
    private UpdateInfo? _update;
    private CancellationTokenSource? _loading;

    /// <summary>Das Update ist eingespielt: neu starten.</summary>
    public event Action? RestartRequested;
    /// <summary>Dateien werden gerade ersetzt; jetzt darf das Programm nicht enden.</summary>
    public bool Installing { get; private set; }

    /// <summary>Update-Funktion einschalten, danach steht sie im Menü.</summary>
    public void UseUpdater(Updater updater)
    {
        _updater = updater;
        UpdateSearch.IsVisible = true;
    }

    private void InitUpdate()
    {
        VersionText.Text = "StichIT " + Updater.AppVersion.ToString(3);
        UpdateSearch.Click += async (_, _) => { MenuButton.Flyout?.Hide(); await SearchUpdateAsync(true); };
        UpdateStart.Click += async (_, _) => await InstallUpdateAsync();
        UpdateLater.Click += (_, _) => { if (_loading != null) _loading.Cancel(); else UpdatePanel.IsVisible = false; };
        UpdateSkip.Click += (_, _) =>
        {
            UpdatePanel.IsVisible = false;
            try { if (_store != null) _store.SkippedUpdate = _update?.Version.ToString(3); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // dann fragt der nächste Start noch einmal
        };
    }

    /// <param name="manual">Über das Menü: meldet auch „aktuell“ und Fehler und fragt trotz „Überspringen“.</param>
    public async Task SearchUpdateAsync(bool manual)
    {
        if (_updater is not { } updater || UpdatePanel.IsVisible) return;
        if (manual) Say("Suche nach Updates …", 25);
        UpdateInfo? found;
        try { found = await Task.Run(updater.CheckAsync); }
        catch (Exception e)
        {
            if (manual) Say("Die Suche nach Updates ist fehlgeschlagen: " + e.Message, 12);
            return;
        }
        if (found == null)
        {
            if (manual) Say($"StichIT ist aktuell (Version {updater.Current.ToString(3)}).");
            return;
        }
        // Beim Start nicht über eine andere Rückfrage legen
        if (!manual && (_store?.SkippedUpdate == found.Version.ToString(3) || AskPanel.IsVisible || PickPanel.IsVisible || PrintPanel.IsVisible)) return;
        if (UpdatePanel.IsVisible) return;
        _update = found;
        if (manual) StatusPill.IsVisible = false;
        UpdateTitle.Text = $"StichIT {found.Version.ToString(3)} ist da";
        UpdateNotes.Text = Updater.ShortNotes(found.Notes);
        ShowUpdateProgress(null);
        UpdatePanel.IsVisible = true;
    }

    /// <param name="text">Laufender Schritt; null = es läuft nichts.</param>
    private void ShowUpdateProgress(string? text, bool canCancel = true)
    {
        UpdateHint.Text = text ?? $"Installiert ist {_updater!.Current.ToString(3)}. Das Paket kommt von GitHub, danach startet StichIT neu. Dein Muster und die Einstellungen bleiben erhalten.";
        UpdateBar.IsVisible = text != null;
        UpdateBar.IsIndeterminate = !canCancel;
        UpdateStart.IsVisible = UpdateSkip.IsVisible = text == null;
        UpdateLater.Content = text == null ? "Später" : "Abbrechen";
        UpdateLater.IsEnabled = canCancel;
    }

    private async Task InstallUpdateAsync()
    {
        if (_updater is not { } updater || _update is not { } update || _loading != null) return;
        if (update.Package is not { } package || !updater.CanWrite())
        {
            UpdatePanel.IsVisible = false;
            Say(update.Package == null ? "Im Release fehlt das Windows-Paket. Bitte später noch einmal versuchen."
                : "In den Programmordner darf nicht geschrieben werden. Bitte das neue Paket von der Release-Seite selbst entpacken.", 15);
            if (TopLevel.GetTopLevel(this) is { } top) await top.Launcher.LaunchUriAsync(new Uri(update.PageUrl));
            return;
        }
        using var loading = _loading = new CancellationTokenSource();
        string? zip = null;
        try
        {
            UpdateBar.Value = 0;
            ShowUpdateProgress("Das Update wird geladen …");
            zip = await updater.DownloadAsync(package, new Progress<double>(v => UpdateBar.Value = v), loading.Token);
            Installing = true;
            ShowUpdateProgress("Das Update wird installiert …", canCancel: false);
            await Task.Run(() => updater.Install(zip, update.Version));
        }
        catch (OperationCanceledException) { ShowUpdateProgress(null); return; }
        catch (Exception e)
        {
            UpdatePanel.IsVisible = false;
            Say("Das Update ist fehlgeschlagen, die bisherige Version bleibt: " + e.Message, 15);
            return;
        }
        finally
        {
            Installing = false; _loading = null;
            if (zip != null) Updater.TryDelete(zip);
        }
        UpdatePanel.IsVisible = false;
        SaveState();
        // Ohne gesicherten Arbeitsstand nicht beenden, sonst wäre er weg
        if (_store != null && _stateChanged && _pattern != null) { Say("Das Update ist installiert, aber das Muster ließ sich nicht sichern. Bitte speichern und StichIT selbst neu starten.", 30); return; }
        try { RestartRequested?.Invoke(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { Say("Das Update ist installiert. Bitte StichIT einmal selbst neu starten.", 30); }
    }
}
