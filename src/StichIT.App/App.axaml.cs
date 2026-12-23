using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace StichIT.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var view = new MainView(StateStore.ForApp());
            desktop.MainWindow = new Window { Title = "StichIT", Width = 1200, Height = 760, MinWidth = 700, MinHeight = 480, Content = view };
            view.Start(desktop.Args is [var file, ..] ? file : null);
            desktop.MainWindow.Closing += (_, _) => view.SaveState();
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
