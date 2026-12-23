using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace StichIT.App;

public partial class App : Application
{
    /// <summary>Gezeigtes Design (true = dunkel), für Teile außerhalb von Avalonia wie die Android-Statusleiste.</summary>
    public static event Action<bool>? DarkChanged;
    public static bool IsDark { get; private set; }
    internal static void ReportTheme(bool dark) { IsDark = dark; DarkChanged?.Invoke(dark); }

    /// <summary>null = wie das Gerät (Tablet oder Windows), auch wenn es später umschaltet.</summary>
    internal static ThemeVariant ThemeOf(bool? dark) => dark switch { true => ThemeVariant.Dark, false => ThemeVariant.Light, _ => ThemeVariant.Default };

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        RequestedThemeVariant = ThemeOf(StateStore.ForApp().DarkTheme);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var view = new MainView(StateStore.ForApp());
            desktop.MainWindow = new Window { Title = "StichIT", Width = 1200, Height = 760, MinWidth = 860, MinHeight = 560, Content = view };
            view.Start(desktop.Args is [var file, ..] ? file : null);
            // Mitten im Update zu enden, ließe ein halb ersetztes Programm zurück
            desktop.MainWindow.Closing += (_, e) => { if (view.Installing) e.Cancel = true; else view.SaveState(); };
            if (Updater.ForApp() is { } updater)
            {
                updater.CleanUp();
                view.UseUpdater(updater);
                view.RestartRequested += () => { updater.StartNew(); desktop.Shutdown(); };
                desktop.MainWindow.Opened += async (_, _) => { await Task.Delay(1500); await view.SearchUpdateAsync(false); };
            }
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime activity)
            activity.MainViewFactory = () => Mobile();
        else if (ApplicationLifetime is ISingleViewApplicationLifetime single)
            single.MainView = Mobile();
        base.OnFrameworkInitializationCompleted();
    }

    private MainView Mobile()
    {
        var view = new MainView(StateStore.ForApp());
        // Android darf Apps im Hintergrund jederzeit beenden
        if (this.TryGetFeature<IActivatableLifetime>() is { } life) life.Deactivated += (_, _) => view.SaveState();
        view.Start(null);
        return view;
    }
}
